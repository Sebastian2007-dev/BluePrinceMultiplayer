using System;
using System.Diagnostics;
using System.Threading;
using BluePrinceMultiplayer.Net;

namespace BluePrinceMultiplayer.Voice;

/// <summary>
/// Nimmt auf und spielt ab, beides in eigenen Threads. Ein Ruckler im Spiel reißt so kein Loch in die Stimme.
/// Die Felder setzt das Spiel, gelesen werden sie von den Threads.
/// Solange ein Mikrofon läuft, rechnet Windows je nach Gerät sehr viel (gemessen: ein ganzer Prozessorkern). Mit Sprechtaste steht
/// es deshalb bereit, läuft aber nur beim Sprechen.
/// </summary>
internal sealed class VoiceEngine : IDisposable
{
    public const int Speakers = 4;
    private const int Self = Speakers; // der Mikrofontest spielt die eigene Stimme auf einem eigenen Platz
    private const int Block = VoiceProcessor.Block;
    private const int Retry = 1000, DeviceCheck = 2000;
    private const int Lead = AudioDevice.Rate / 50; // so viel Ton liegt in der Ausgabe bereit
    private const float SilenceSeconds = 6f;
    private const int WarmUp = 1000;     // nach dem Öffnen kommt erst eine halbe Sekunde Stille
    private const int Refresh = 25000, RefreshFor = 150; // nach langer Ruhe schläft manches Gerät ein
    private const int SlowStart = 220;   // startet es langsamer (etwa Bluetooth), bleibt es an
    private const int TailFrames = 200;  // so lange klingt der Hall höchstens nach

    private sealed class Speaker
    {
        public readonly VoiceBuffer Buffer = new();
        public readonly VoiceSpace Space = new();
        public volatile object Scene = VoiceScene.Direct; // verpackt, damit der andere Thread nie eine halbe Änderung liest
        public volatile float Volume = 1f, Heard;
        public int Tail;
    }

    private readonly Speaker[] _voices = new Speaker[Speakers + 1];
    private readonly Thread _microphone, _output;
    private volatile bool _run = true;
    private volatile bool _usesMicrophone, _listens, _sends, _key, _mayKey, _free, _echo = true, _test;
    private volatile int _noise = 1, _keyCode;
    private volatile float _level, _gain = 1f;
    private volatile string _device = "", _slowDevice;
    private volatile int _trouble;
    private volatile bool _isReady, _isOpen, _isTalking, _isFiltered;
    private volatile string _problem = "";

    /// <summary>Das Mikrofon ist vorbereitet und läuft, sobald es gebraucht wird.</summary>
    public bool IsReady => _isReady;
    /// <summary>Das Mikrofon nimmt gerade auf.</summary>
    public bool IsOpen => _isOpen;
    public bool IsTalking => _isTalking;
    public bool IsFiltered => _isFiltered;
    /// <summary>Dieses Mikrofon startet zu langsam und läuft deshalb durch.</summary>
    public bool StaysOpen => _slowDevice != null;
    public float Level => _level;
    public AudioTrouble Trouble => (AudioTrouble)_trouble;
    /// <summary>Technische Meldung für das Protokoll.</summary>
    public string Problem => _problem;
    public VoiceBuffer TestBuffer => _voices[Self].Buffer;
    public VoiceBuffer Buffer(int slot) => _voices[slot].Buffer;
    /// <summary>Lautstärke dieser Stimme, wie sie am Ohr ankommt.</summary>
    public float Heard(int slot) => _voices[slot].Heard;

    public bool UsesMicrophone { set => _usesMicrophone = value; }
    public bool Listens { set => _listens = value; }
    /// <summary>Was gesprochen wird, geht an die Mitspieler.</summary>
    public bool Sends { set => _sends = value; }
    /// <summary>Sprechtaste, vom Spiel gemeldet. Nur für Tasten, die Windows nicht kennt.</summary>
    public bool Key { set => _key = value; }
    /// <summary>Sprechtaste, direkt bei Windows abgefragt. 0: keine.</summary>
    public int KeyCode { set => _keyCode = value; }
    /// <summary>Falsch, solange jemand schreibt.</summary>
    public bool MayKey { set => _mayKey = value; }
    public bool Free { set => _free = value; }
    /// <summary>Verstärkung der eigenen Stimme, 1 ist unverändert.</summary>
    public float Gain { set => _gain = value; }
    public bool Echo { set => _echo = value; }
    public NoiseFilter Noise { set => _noise = (int)value; }
    public string Device { set => _device = value ?? ""; }
    /// <summary>Die eigene Stimme kommt mit etwas Verzögerung zurück, statt zu den anderen zu gehen.</summary>
    public bool Test { get => _test; set => _test = value; }
    /// <summary>Ein Stück der eigenen Stimme. Kommt aus dem Mikrofon-Thread.</summary>
    public Action<byte[]> Outgoing;

    public void Set(int slot, VoiceScene scene, float volume)
    {
        _voices[slot].Scene = scene;
        _voices[slot].Volume = volume;
    }

    /// <summary>So oft wurde das Mikrofon geöffnet, auch nach einem Gerätewechsel.</summary>
    public int Openings { get; private set; }
    /// <summary>So oft wurde es gestartet.</summary>
    public int Starts { get; private set; }
    /// <summary>Aufgefüllte Lücken der Aufnahme in Millisekunden.</summary>
    public int Filled { get; private set; }
    /// <summary>Aufgenommene Blöcke von 10 ms, für das Protokoll.</summary>
    public int Blocks { get; private set; }
    /// <summary>Vom Drücken der Taste bis zum ersten Ton, in Millisekunden.</summary>
    public int StartTook { get; private set; }

    public static double Now => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;

    public VoiceEngine()
    {
        for (var i = 0; i < _voices.Length; i++) _voices[i] = new Speaker();
        _microphone = new Thread(() => Loop(RecordOnce, true)) { IsBackground = true, Name = "BPMP Mikrofon", Priority = ThreadPriority.AboveNormal };
        _output = new Thread(() => Loop(PlayOnce, false)) { IsBackground = true, Name = "BPMP Stimme", Priority = ThreadPriority.AboveNormal };
        _microphone.SetApartmentState(ApartmentState.MTA);
        _output.SetApartmentState(ApartmentState.MTA);
        _microphone.Start();
        _output.Start();
    }

    /// <summary>Darf aus jedem Thread kommen.</summary>
    public void Receive(int slot, ReadOnlySpan<byte> packet)
    {
        if (_listens && !_test && slot is >= 0 and < Speakers) _voices[slot].Buffer.Push(packet, Now);
    }

    private void Loop(Action once, bool microphone)
    {
        while (_run)
        {
            try { once(); }
            catch (AudioDeviceException e)
            {
                _problem = $"{(microphone ? "Mikrofon" : "Ausgabe")}: {e.Message}";
                if (microphone) _trouble = (int)e.Trouble;
                Pause(Retry);
            }
            catch (Exception e)
            {
                _problem = $"{(microphone ? "Mikrofon" : "Ausgabe")}: {e.GetType().Name} {e.Message}";
                if (microphone) _trouble = (int)AudioTrouble.Other;
                Pause(Retry * 5);
            }
            finally
            {
                if (microphone) { _isReady = _isOpen = _isTalking = false; _level = 0f; }
                else foreach (var voice in _voices) voice.Heard = 0f;
            }
        }
    }

    private void Pause(int milliseconds)
    {
        for (var i = 0; i < milliseconds && _run; i += 50) Thread.Sleep(50);
    }

    private bool IsKeyDown => _mayKey && (_key || Hotkey.IsDown(_keyCode));

    private void RecordOnce()
    {
        if (!_usesMicrophone) { _trouble = 0; Thread.Sleep(30); return; }
        string device = _device;
        bool echo = _echo;
        int noise = _noise;
        using var rest = new ShortRest();
        using var input = new AudioDevice(AudioDevice.Use.Microphone, 1, device);
        AudioDevice output = null;
        if (echo)
            try { output = new AudioDevice(AudioDevice.Use.SpeakersHeard, 1); }
            catch (AudioDeviceException e) { _problem = $"Vergleichston: {e.Message}"; } // ohne Lautsprecher kein Echo
        try
        {
            using var sender = new VoiceSender(echo, (NoiseFilter)noise, Send);
            _isFiltered = sender.IsFiltered;
            if (!sender.IsFiltered) _problem = $"Filter: {sender.Problem}";
            var samples = new SampleQueue(AudioDevice.Rate);
            var heard = new SampleQueue(AudioDevice.Rate);
            float[] block = new float[Block], reference = new float[Block];
            var refilling = true;
            var silent = 0;
            var opened = Environment.TickCount64;
            long nextCheck = opened + DeviceCheck, until = opened + WarmUp, pressed = 0;
            _isReady = _isOpen = true;
            Openings++;
            Starts++;
            while (_run && _usesMicrophone && device == _device && echo == _echo && noise == _noise)
            {
                var now = Environment.TickCount64;
                var key = IsKeyDown;
                var needed = _free || _test || key || sender.IsTalking || _slowDevice == input.Id;
                if (!_isOpen)
                {
                    if (needed || now > until)
                    {
                        input.Start();
                        output?.Start();
                        _isOpen = true;
                        Starts++;
                        refilling = true;
                        samples.Drop(samples.Count);
                        heard.Drop(heard.Count);
                        pressed = key ? now : 0;
                        until = now + RefreshFor;
                    }
                    else rest.Wait(5);
                }
                else if (!needed && now > until)
                {
                    input.Stop();
                    output?.Stop();
                    _isOpen = false;
                    _level = 0f;
                    until = now + Refresh;
                }

                if (_isOpen)
                {
                    if (!input.Wait(200) && now - opened > 3000) _trouble = (int)AudioTrouble.Silent;
                    if (output != null)
                        try { output.Read(heard.Add); }
                        catch (AudioDeviceException) { output.Dispose(); output = null; nextCheck = 0; }
                    input.Read(samples.Add);
                    Filled = input.Filled / 48;
                }
                while (_isOpen && samples.Count >= Block)
                {
                    samples.Take(block);
                    // Spielt nichts, liefert Windows auch nichts. Nach einer Lücke zwei Blöcke Vorrat, sonst reißt es gleich wieder ab.
                    if (refilling && heard.Count >= Block * 2) refilling = false;
                    if (!refilling && heard.Count >= Block) heard.Take(reference);
                    else { refilling = true; Array.Clear(reference, 0, Block); }
                    if (heard.Count > Block * 10) heard.Drop(heard.Count - Block * 2);

                    var any = false;
                    foreach (var value in block) any |= value != 0f;
                    silent = any ? 0 : silent + 1;
                    if (any) _trouble = 0;
                    else if (silent > SilenceSeconds * 100) _trouble = (int)AudioTrouble.Silent; // gesperrt oder am Gerät stumm geschaltet
                    if (any && pressed != 0)
                    {
                        StartTook = (int)(Environment.TickCount64 - pressed);
                        if (StartTook > SlowStart) _slowDevice = input.Id;
                        pressed = 0;
                    }

                    Blocks++;
                    sender.Gain = _gain;
                    sender.Push(block, reference, 30, _sends || _test, _free || _test ? null : key);
                    _level = Math.Max(sender.Level, _level * 0.9f);
                    _isTalking = sender.IsTalking;
                }
                if (now < nextCheck) continue;
                nextCheck = now + DeviceCheck;
                if (device.Length == 0 && AudioDevice.DefaultId(AudioDevice.Use.Microphone) is { } wanted && wanted != input.Id) return; // neues Standardgerät
                if (echo && AudioDevice.DefaultId(AudioDevice.Use.SpeakersHeard) != output?.Id) return;
            }
            if (sender.IsTalking) { Array.Clear(block, 0, Block); sender.Push(block, block, 30, false, false); } // der Satz bekommt noch ein Ende
        }
        finally { output?.Dispose(); }
    }

    private void Send(byte[] packet)
    {
        if (_test) _voices[Self].Buffer.Push(packet, Now);
        else if (_sends) Outgoing?.Invoke(packet);
    }

    private void PlayOnce()
    {
        if (!_listens && !_test) { Thread.Sleep(30); return; }
        using var output = new AudioDevice(AudioDevice.Use.Speakers, 2);
        float[] voice = new float[VoicePacket.Frame], placed = new float[VoicePacket.Frame * 2], mixed = new float[VoicePacket.Frame * 2];
        var nextCheck = Environment.TickCount64 + DeviceCheck;
        var lead = Math.Min(Lead, output.Capacity - VoicePacket.Frame);
        while (_run && (_listens || _test))
        {
            output.Wait(50);
            while (output.Queued <= lead)
            {
                Array.Clear(mixed, 0, mixed.Length);
                for (var slot = 0; slot < _voices.Length; slot++) Add(_voices[slot], slot == Self, voice, placed, mixed);
                for (var i = 0; i < mixed.Length; i++)
                    if (Math.Abs(mixed[i]) > 0.8f) mixed[i] = Math.Sign(mixed[i]) * (0.8f + 0.2f * MathF.Tanh((Math.Abs(mixed[i]) - 0.8f) * 5f)); // mehrere zugleich übersteuern sonst
#if DEV
                if (Mute) Array.Clear(mixed, 0, mixed.Length);
#endif
                output.Write(mixed, VoicePacket.Frame);
            }
            if (Environment.TickCount64 < nextCheck) continue;
            nextCheck = Environment.TickCount64 + DeviceCheck;
            if (AudioDevice.DefaultId(AudioDevice.Use.Speakers) != output.Id) return; // Kopfhörer angesteckt oder gewechselt
        }
    }

    /// <summary>Wer schweigt und ausgeklungen ist, kostet nichts.</summary>
    private void Add(Speaker from, bool self, float[] voice, float[] placed, float[] mixed)
    {
        if (self == _test && from.Buffer.Read(voice)) from.Tail = TailFrames;
        else if (from.Tail > 0) { from.Tail--; Array.Clear(voice, 0, voice.Length); }
        else { from.Heard = 0f; return; }
        from.Space.Process(voice, voice.Length, self ? 1f : from.Volume, self ? VoiceScene.Direct : (VoiceScene)from.Scene, placed);
        var sum = 0f;
        for (var i = 0; i < placed.Length; i++)
        {
            sum += placed[i] * placed[i];
            mixed[i] += placed[i];
        }
        from.Heard = Math.Max(MathF.Sqrt(sum / placed.Length), from.Heard * 0.8f);
    }

#if DEV
    /// <summary>Für Tests: Alles läuft, aber es kommt kein Ton heraus.</summary>
    public volatile bool Mute = true;
#endif

    public void Dispose()
    {
        _run = false;
        _microphone.Join(500);
        _output.Join(500);
    }
}

/// <summary>Reihe von Tonwerten fester Höchstlänge. Was nicht passt, verdrängt das Älteste.</summary>
internal sealed class SampleQueue
{
    private readonly float[] _data;
    private int _start;
    public int Count { get; private set; }

    public SampleQueue(int capacity) => _data = new float[capacity];

    public void Add(float[] samples, int count)
    {
        if (Count + count > _data.Length) Drop(Count + count - _data.Length);
        for (var i = 0; i < count; i++) _data[(_start + Count + i) % _data.Length] = samples[i];
        Count += count;
    }

    public void Take(float[] into)
    {
        for (var i = 0; i < into.Length; i++) into[i] = _data[(_start + i) % _data.Length];
        Drop(into.Length);
    }

    public void Drop(int count)
    {
        count = Math.Min(count, Count);
        _start = (_start + count) % _data.Length;
        Count -= count;
    }
}
