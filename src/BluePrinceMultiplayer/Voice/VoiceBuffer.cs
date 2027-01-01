using System;
using System.Collections.Generic;
using Concentus.Structs;

namespace BluePrinceMultiplayer.Voice;

/// <summary>
/// Bringt ankommende Pakete in die richtige Reihenfolge, füllt Lücken und hält den Abstand zum Sprecher klein.
/// Empfangen und Abspielen dürfen aus verschiedenen Threads kommen.
/// </summary>
internal sealed class VoiceBuffer
{
    private const int Frame = VoicePacket.Frame;
    private const int Least = 2, Most = 6;      // so viele Pakete warten, bevor es losgeht
    private const int Flood = 15;               // mehr hat sich aufgestaut, etwa nach einer Ladepause
    private const int GiveUp = 5;               // so viele fehlende Pakete in Folge beenden den Satz
    private const int MaxWaiting = 64;

    private readonly object _lock = new();
    private readonly SortedDictionary<int, byte[]> _waiting = new();
#pragma warning disable CS0618
    private readonly OpusDecoder _decoder = new(AudioDevice.Rate, 1);
#pragma warning restore CS0618
    private readonly float[] _next = new float[Frame], _extra = new float[Frame];
    private bool _playing;
    private int _at, _newest = -1, _missing, _idle;
    private double _lastArrival, _lastNumber, _jitter;
    private int _deep, _shallowest = int.MaxValue;
    private float _gain;

    public int Received { get; private set; }
    public int Lost { get; private set; }
    public int Repaired { get; private set; }
    /// <summary>Verlorene Pakete, die vollständig im nächsten steckten.</summary>
    public int Restored { get; private set; }
    public int Late { get; private set; }
    public int Skipped { get; private set; }
    /// <summary>So oft war der Puffer leer und wurde überbrückt.</summary>
    public int Stretched { get; private set; }
    /// <summary>So viele Pakete warten gerade, jedes 20 ms.</summary>
    public int Depth { get { lock (_lock) return _waiting.Count; } }
    public int Target { get; private set; } = Least;
    public bool IsPlaying => _playing;

    /// <param name="now">Sekunden einer gleichmäßigen Uhr.</param>
    public void Push(ReadOnlySpan<byte> packet, double now)
    {
        if (packet.Length is <= VoicePacket.Head or > VoicePacket.MaxSize || packet[2] >= packet.Length - VoicePacket.Head) return;
        var own = packet.Length - packet[2];
        lock (_lock)
        {
            var number = Unwrap(packet[0] | packet[1] << 8);
            Received++;
            // Schwankt die Ankunft, wartet der Puffer etwas länger
            if (_newest >= 0 && (packet[3] & VoicePacket.First) == 0 && number > _lastNumber && number - _lastNumber < 10)
            {
                var off = Math.Min(0.2, Math.Abs(now - _lastArrival - (number - _lastNumber) * 0.02));
                _jitter += (off - _jitter) * (off > _jitter ? 0.15 : 0.01);
                Target = Math.Clamp(Least + (int)(_jitter * 2 / 0.02), Least, Most);
            }
            _lastArrival = now;
            _lastNumber = number;
            if (_playing && number < _at || !_playing && number < _at && _at - number < 200) { Late++; return; }
            _waiting[number] = packet[3..own].ToArray();
            if (packet[2] > 1 && !_waiting.ContainsKey(number - 1) && (_playing ? number - 1 >= _at : number - 1 >= _at || _at - number > 200))
            {
                _waiting[number - 1] = packet[own..].ToArray();
                Restored++;
            }
            _newest = Math.Max(_newest, number);
            while (_waiting.Count > MaxWaiting) RemoveFirst();
        }
    }

    /// <summary>Die Nummer hat nur 16 Bit und fängt nach gut 20 Minuten Sprechen von vorn an.</summary>
    private int Unwrap(int number)
    {
        if (_newest < 0) return number + 65536;
        var near = (_newest & ~0xFFFF) + number;
        if (near - _newest > 32768) near -= 65536;
        else if (_newest - near > 32768) near += 65536;
        return near;
    }

    private int First() { foreach (var entry in _waiting) return entry.Key; return -1; }
    private void RemoveFirst() => _waiting.Remove(First());

    /// <summary>Die nächsten 20 ms. Falsch: Es gibt nichts zu hören.</summary>
    public bool Read(float[] into)
    {
        lock (_lock)
        {
            if (!_playing)
            {
                if (_waiting.Count == 0) { _idle = 0; return false; }
                // Ein ganz kurzer Satz erreicht die Zahl vielleicht nie
                var ends = false;
                foreach (var entry in _waiting) ends |= (entry.Value[0] & VoicePacket.Last) != 0;
                if (_waiting.Count < Target && !ends && ++_idle < Target + 1) return false;
                _idle = 0;
                _playing = true;
                _at = First();
                _missing = 0;
                _gain = 0f;
                _deep = 0;
                _shallowest = int.MaxValue;
            }
            if (_newest - _at > Flood)
            {
                // Stimme wird nie nachgeholt
                while (_waiting.Count > Target) { RemoveFirst(); Skipped++; }
                _at = First();
            }
            var ended = Take(into);
            if (!ended && CatchUp()) ended = Merge(into);
            if (ended) _playing = false;
            return true;
        }
    }

    /// <summary>Wartet dauerhaft mehr als nötig, wird ein Paket mit dem nächsten überblendet. Das gleicht auch ungleiche Uhren aus.</summary>
    private bool CatchUp()
    {
        _shallowest = Math.Min(_shallowest, _waiting.Count);
        if (++_deep < (_shallowest > Target + 2 ? 4 : 50)) return false;
        var catchUp = _shallowest > Target;
        _deep = 0;
        _shallowest = int.MaxValue;
        return catchUp && _waiting.ContainsKey(_at);
    }

    private bool Merge(float[] into)
    {
        var ended = Take(_extra);
        for (var i = 0; i < Frame; i++)
        {
            var t = (float)i / Frame;
            into[i] = into[i] * (1f - t) + _extra[i] * t;
        }
        Skipped++;
        return ended;
    }

    /// <summary>Packt das nächste Paket aus. Wahr: Damit endet der Satz.</summary>
    private bool Take(float[] into)
    {
        var last = false;
        if (_waiting.Remove(_at, out var packet))
        {
            last = (packet[0] & VoicePacket.Last) != 0;
            // Ein neuer Satz ohne Ende des alten: Das letzte Paket ging verloren
            _missing = 0;
            Decode(new ReadOnlySpan<byte>(packet, 1, packet.Length - 1), into, false);
            _gain = Ramp(into, _gain, 1f);
        }
        else if (_waiting.TryGetValue(_at + 1, out var after) && (after[0] & VoicePacket.First) == 0)
        {
            Lost++;
            Repaired++;
            _missing = 0;
            Decode(new ReadOnlySpan<byte>(after, 1, after.Length - 1), into, true); // steckt verkleinert im folgenden
            _gain = Ramp(into, _gain, 1f);
        }
        else if (_waiting.Count == 0)
        {
            // Noch nichts da: kurz überbrücken und auf dasselbe Paket warten. Wer hier weiterzählt, käme nie mehr nach.
            Stretched++;
            if (_missing++ == 0) // zu knapp bemessen: gleich etwas länger warten
            {
                _jitter = Math.Min(0.06, _jitter + 0.01);
                Target = Math.Clamp(Least + (int)(_jitter * 2 / 0.02), Least, Most);
            }
            Decode(default, into, false);
            _gain = Ramp(into, _gain, 1f - (float)_missing / GiveUp);
            return _missing >= GiveUp;
        }
        else
        {
            var first = First();
            if (first > _at && _waiting.TryGetValue(first, out var next) && (next[0] & VoicePacket.First) != 0)
            {
                // Der alte Satz ist zu Ende, der neue beginnt mit frischem Puffer
                Array.Clear(into, 0, Frame);
                return true;
            }
            Lost++;
            _missing++;
            Decode(default, into, false);
            _gain = Ramp(into, _gain, 1f - (float)_missing / GiveUp);
            last = _missing >= GiveUp;
        }
        _at++;
        return last;
    }

    private void Decode(ReadOnlySpan<byte> data, float[] into, bool repair)
    {
        try
        {
            var count = _decoder.Decode(data, new Span<float>(into), Frame, repair);
            if (count < Frame) Array.Clear(into, Math.Max(0, count), Frame - Math.Max(0, count));
        }
        catch (Exception) // beschädigtes Paket
        {
            Array.Clear(into, 0, Frame);
            _decoder.ResetState();
        }
    }

    private static float Ramp(float[] samples, float from, float to)
    {
        if (from == 1f && to == 1f) return to;
        const int Length = 240;
        for (var i = 0; i < samples.Length; i++) samples[i] *= i < Length ? from + (to - from) * i / Length : to;
        return to;
    }
}
