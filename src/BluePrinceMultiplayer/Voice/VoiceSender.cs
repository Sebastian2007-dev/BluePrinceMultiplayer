using System;
using System.Collections.Generic;
using Concentus.Enums;
using Concentus.Structs;

namespace BluePrinceMultiplayer.Voice;

/// <summary>
/// Aufbau eines Sprachpakets: Nummer (2), Länge des Anhangs (1), Merkmale (1), Opus, Anhang.
/// Der Anhang ist das vorige Paket (Merkmale, Opus) noch einmal: Geht eines verloren, steckt es vollständig im nächsten.
/// </summary>
internal static class VoicePacket
{
    public const int Head = 4, MaxSize = 400;
    public const int Frame = AudioDevice.Rate / 50; // 20 ms
    public const byte First = 1, Last = 2;
}

/// <summary>Macht aus dem Mikrofon Pakete, solange gesprochen wird. Ohne Geräte und ohne Spiel, damit es sich prüfen lässt.</summary>
internal sealed class VoiceSender : IDisposable
{
    private const int Before = 8;       // so viele Blöcke vor dem erkannten Anfang gehen mit, sonst fehlt die erste Silbe
    private const int BeforeKey = 3;    // die Taste drückt man vor dem Sprechen
    private const int AfterKey = 20;    // und lässt sie oft zu früh los
    private const int Bitrate = 28000;

    private readonly VoiceProcessor _processor;
    private readonly SpeechDetector _speech = new();
    private readonly OpusEncoder _encoder;
    private readonly Action<byte[]> _send;
    private readonly Queue<float[]> _waiting = new();
    private readonly float[] _frame = new float[VoicePacket.Frame];
    private readonly byte[] _packed = new byte[VoicePacket.MaxSize];
    private int _filled, _keyHold;
    private byte[] _previous = Array.Empty<byte>();
    private ushort _number;
    private bool _first, _fadeIn;

    public bool IsTalking { get; private set; }
    /// <summary>Lautstärke nach allen Filtern, 0 bis 1.</summary>
    public float Level => MathF.Min(1f, _speech.Level * Gain);
    /// <summary>Verstärkung vor dem Senden. Ob jemand spricht, entscheidet der Ton davor, sonst käme das Rauschen mit durch.</summary>
    public float Gain { get; set; } = 1f;
    public bool IsFiltered => _processor.IsReady;
    public string Problem => _processor.Problem;

    public VoiceSender(bool echo, NoiseFilter noise, Action<byte[]> send)
    {
        _send = send;
        _processor = new VoiceProcessor(echo, noise);
#pragma warning disable CS0618 // die Fabrik würde zuerst nach einer fremden Opus-DLL suchen
        _encoder = new OpusEncoder(AudioDevice.Rate, 1, OpusApplication.OPUS_APPLICATION_VOIP)
#pragma warning restore CS0618
        {
            Bitrate = Bitrate, Complexity = 3, UseInbandFEC = true, PacketLossPercent = 10, SignalType = OpusSignal.OPUS_SIGNAL_VOICE,
        };
    }

    /// <summary>Die nächsten 10 ms. Der Block wird dabei verändert.</summary>
    /// <param name="heard">Was die Lautsprecher spielen.</param>
    /// <param name="open">Darf überhaupt etwas hinaus?</param>
    /// <param name="key">Die Sprechtaste ist gedrückt. Null: freies Sprechen.</param>
    public void Push(float[] block, float[] heard, int delay, bool open, bool? key)
    {
        _processor.Heard(heard);
        _processor.Process(block, delay);
        _speech.Push(block);
        Amplify(block);
        _keyHold = key == true ? AfterKey : Math.Max(0, _keyHold - 1);
        var talk = open && (key == null ? _speech.IsSpeech : _keyHold > 0);

        if (talk && !IsTalking)
        {
            IsTalking = _first = _fadeIn = true;
            while (_waiting.Count > (key == null ? Before : BeforeKey)) _waiting.Dequeue();
            while (_waiting.Count > 0) Add(_waiting.Dequeue());
        }
        if (IsTalking)
        {
            if (!talk) { Finish(block, open); return; }
            Add(block);
            return;
        }
        if (!open) { _waiting.Clear(); return; }
        _waiting.Enqueue((float[])block.Clone());
        if (_waiting.Count > Before) _waiting.Dequeue();
    }

    /// <summary>Bis 0,7 unverändert lauter, darüber weich begrenzt statt abgeschnitten.</summary>
    private void Amplify(float[] block)
    {
        var from = _gain;
        _gain = Gain;
        if (from == 1f && _gain == 1f) return;
        for (var i = 0; i < block.Length; i++)
        {
            var value = block[i] * (from + (_gain - from) * (i + 1f) / block.Length);
            var size = MathF.Abs(value);
            block[i] = size <= 0.7f ? value : MathF.CopySign(0.7f + 0.3f * MathF.Tanh((size - 0.7f) / 0.3f), value);
        }
    }

    private float _gain = 1f;

    private void Add(float[] block)
    {
        Array.Copy(block, 0, _frame, _filled, block.Length);
        if (_fadeIn)
        {
            _fadeIn = false;
            for (var i = 0; i < 240; i++) _frame[_filled + i] *= i / 240f;
        }
        _filled += block.Length;
        if (_filled == _frame.Length) Pack(false);
    }

    /// <summary>Das letzte Paket klingt aus. Ist das Mikrofon zu, kommt kein Ton mehr dazu.</summary>
    private void Finish(float[] block, bool open)
    {
        if (open) Array.Copy(block, 0, _frame, _filled, block.Length);
        else Array.Clear(_frame, _filled, block.Length);
        _filled += block.Length;
        if (_filled < _frame.Length) Array.Clear(_frame, _filled, _frame.Length - _filled);
        for (var i = 0; i < block.Length; i++) _frame[_filled - block.Length + i] *= 1f - (i + 1f) / block.Length;
        Pack(true);
        IsTalking = false;
        _waiting.Clear();
    }

    private void Pack(bool last)
    {
        _filled = 0;
        var size = _encoder.Encode(new ReadOnlySpan<float>(_frame), _frame.Length, new Span<byte>(_packed), _packed.Length - VoicePacket.Head);
        if (size <= 0) return;
        var extra = _first || _previous.Length > byte.MaxValue || VoicePacket.Head + size + _previous.Length > VoicePacket.MaxSize ? 0 : _previous.Length;
        var packet = new byte[VoicePacket.Head + size + extra];
        packet[0] = (byte)_number;
        packet[1] = (byte)(_number >> 8);
        packet[2] = (byte)extra;
        packet[3] = (byte)((_first ? VoicePacket.First : 0) | (last ? VoicePacket.Last : 0));
        Array.Copy(_packed, 0, packet, VoicePacket.Head, size);
        Array.Copy(_previous, 0, packet, VoicePacket.Head + size, extra);
        _previous = packet[3..(VoicePacket.Head + size)];
        _number++;
        _first = false;
        _send(packet);
    }

    public void Dispose() => _processor.Dispose();
}
