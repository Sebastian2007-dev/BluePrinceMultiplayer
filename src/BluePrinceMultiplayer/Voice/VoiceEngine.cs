using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;

namespace BluePrinceMultiplayer.Voice;

/// <summary>
/// Nimmt auf und spielt ab, beides in eigenen Threads. Ein Ruckler im Spiel reißt so kein Loch in die Stimme.
/// Die Felder setzt das Spiel, gelesen werden sie von den Threads.
/// </summary>
internal sealed class VoiceEngine : IDisposable
{
    private const int Block = VoiceProcessor.Block;
    private const int Retry = 1000, DeviceCheck = 2000;
    private const double Stale = 0.3; // ältere Pakete schickt niemand mehr ab
    private const int Lead = AudioDevice.Rate / 50; // so viel Ton liegt in der Ausgabe bereit
    private const float SilenceSeconds = 6f;

    private readonly ConcurrentQueue<(double At, byte[] Data)> _outgoing = new();
    private readonly Thread _microphone, _speakers;
    private readonly VoiceBuffer _buffer = new();
    private volatile bool _run = true;
    private volatile bool _usesMicrophone, _listens, _sends, _key, _free, _echo = true, _test;
    private volatile int _noise = 1;
    private volatile float _volume = 1f, _level, _heard;
    private volatile string _device = "";
    private volatile object _scene = VoiceScene.Direct; // verpackt, damit der andere Thread nie eine halbe Änderung liest
    private volatile int _trouble;
    private volatile bool _isOpen, _isTalking, _isFiltered;
    private volatile string _problem = "";

    /// <summary>Das Mikrofon ist geöffnet.</summary>
    public bool IsOpen => _isOpen;
    public bool IsTalking => _isTalking;
    public bool IsFiltered => _isFiltered;
    public float Level => _level;
    /// <summary>Lautstärke der Stimme des anderen, wie sie am Ohr ankommt.</summary>
    public float Heard => _heard;
    public AudioTrouble Trouble => (AudioTrouble)_trouble;
    /// <summary>Technische Meldung für das Protokoll.</summary>
    public string Problem => _problem;
    public VoiceBuffer Buffer => _buffer;

    public bool UsesMicrophone { set => _usesMicrophone = value; }
    public bool Listens { set => _listens = value; }
    /// <summary>Was gesprochen wird, geht an den Mitspieler.</summary>
    public bool Sends { set => _sends = value; }
    public bool Key { set => _key = value; }
    public bool Free { set => _free = value; }
    public bool Echo { set => _echo = value; }
    public NoiseFilter Noise { set => _noise = (int)value; }
    public string Device { set => _device = value ?? ""; }
    public float Volume { set => _volume = value; }
    public VoiceScene Scene { set => _scene = value; }
    /// <summary>Die eigene Stimme kommt mit etwas Verzögerung zurück, statt zum anderen zu gehen.</summary>
    public bool Test { get => _test; set => _test = value; }

    /// <summary>So oft wurde das Mikrofon geöffnet, auch nach einem Gerätewechsel.</summary>
    public int Openings { get; private set; }
    /// <summary>Aufgefüllte Lücken der Aufnahme in Millisekunden.</summary>
    public int Filled { get; private set; }
    /// <summary>Aufgenommene Blöcke von 10 ms, für das Protokoll.</summary>
    public int Blocks { get; private set; }
    /// <summary>Pakete, die das Spiel zu spät abgeholt hat.</summary>
    public int Dropped { get; private set; }

    public static double Now => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;

    public VoiceEngine()
    {
        _microphone = new Thread(() => Loop(RecordOnce, true)) { IsBackground = true, Name = "BPMP Mikrofon", Priority = ThreadPriority.AboveNormal };
        _speakers = new Thread(() => Loop(PlayOnce, false)) { IsBackground = true, Name = "BPMP Stimme", Priority = ThreadPriority.AboveNormal };
        _microphone.SetApartmentState(ApartmentState.MTA);
        _speakers.SetApartmentState(ApartmentState.MTA);
        _microphone.Start();
        _speakers.Start();
    }

    /// <summary>Das nächste Paket für den Mitspieler. Zu alte fallen weg.</summary>
    public bool TryTake(out byte[] packet)
    {
        while (_outgoing.TryDequeue(out var next))
        {
            if (Now - next.At > Stale) { Dropped++; continue; }
            packet = next.Data;
            return true;
        }
        packet = null;
        return false;
    }

    public void Receive(ReadOnlySpan<byte> packet)
    {
        if (_listens && !_test) _buffer.Push(packet, Now);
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
                if (microphone) { _isOpen = _isTalking = false; _level = 0f; }
                else _heard = 0f;
            }
        }
    }

    private void Pause(int milliseconds)
    {
        for (var i = 0; i < milliseconds && _run; i += 50) Thread.Sleep(50);
    }

    private void RecordOnce()
    {
        if (!_usesMicrophone) { _trouble = 0; Thread.Sleep(30); return; }
        string device = _device;
        bool echo = _echo;
        int noise = _noise;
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
            var nextCheck = Environment.TickCount64 + DeviceCheck;
            var silent = 0;
            var opened = Environment.TickCount64;
            _isOpen = true;
            Openings++;
            while (_run && _usesMicrophone && device == _device && echo == _echo && noise == _noise)
            {
                if (!input.Wait(200) && Environment.TickCount64 - opened > 3000) _trouble = (int)AudioTrouble.Silent;
                if (output != null)
                    try { output.Read(heard.Add); }
                    catch (AudioDeviceException) { output.Dispose(); output = null; nextCheck = 0; }
                input.Read(samples.Add);
                Filled = input.Filled / 48;
                while (samples.Count >= Block)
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

                    Blocks++;
                    sender.Push(block, reference, 30, _sends || _test, _free || _test ? null : _key);
                    _level = Math.Max(sender.Level, _level * 0.9f);
                    _isTalking = sender.IsTalking;
                }
                if (Environment.TickCount64 < nextCheck) continue;
                nextCheck = Environment.TickCount64 + DeviceCheck;
                if (device.Length == 0 && AudioDevice.DefaultId(AudioDevice.Use.Microphone) is { } wanted && wanted != input.Id) return; // neues Standardgerät
                if (echo && AudioDevice.DefaultId(AudioDevice.Use.SpeakersHeard) != output?.Id) return;
            }
            if (sender.IsTalking) { Array.Clear(block, 0, Block); sender.Push(block, block, 30, false, false); } // der Satz bekommt noch ein Ende
        }
        finally { output?.Dispose(); }
    }

    private void Send(byte[] packet)
    {
        if (_test) _buffer.Push(packet, Now);
        else if (_sends) _outgoing.Enqueue((Now, packet));
    }

    private void PlayOnce()
    {
        if (!_listens && !_test) { Thread.Sleep(30); return; }
        using var output = new AudioDevice(AudioDevice.Use.Speakers, 2);
        var space = new VoiceSpace();
        float[] voice = new float[VoicePacket.Frame], mixed = new float[VoicePacket.Frame * 2];
        var nextCheck = Environment.TickCount64 + DeviceCheck;
        var lead = Math.Min(Lead, output.Capacity - VoicePacket.Frame);
        while (_run && (_listens || _test))
        {
            output.Wait(50);
            while (output.Queued <= lead)
            {
                if (!_buffer.Read(voice)) Array.Clear(voice, 0, voice.Length);
                space.Process(voice, voice.Length, _volume, _test ? VoiceScene.Direct : (VoiceScene)_scene, mixed);
                var sum = 0f;
                foreach (var value in mixed) sum += value * value;
                _heard = Math.Max(MathF.Sqrt(sum / mixed.Length), _heard * 0.8f);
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

#if DEV
    /// <summary>Für Tests: Alles läuft, aber es kommt kein Ton heraus.</summary>
    public volatile bool Mute = true;
#endif

    public void Dispose()
    {
        _run = false;
        _microphone.Join(500);
        _speakers.Join(500);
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
