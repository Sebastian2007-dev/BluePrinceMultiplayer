using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace BluePrinceMultiplayer.Voice;

/// <summary>
/// Mikrofon, Tonausgabe und deren Mitschnitt direkt über Windows (WASAPI), immer mit 48 kHz. Windows rechnet selbst um.
/// Ein Gerät gehört dem Thread, der es geöffnet hat.
/// </summary>
internal sealed class AudioDevice : IDisposable
{
    public const int Rate = 48000;
    private const int Invalidated = unchecked((int)0x88890004), Denied = unchecked((int)0x80070005), NotFound = unchecked((int)0x80070490), BufferEmpty = 0x08890001;
    private const int Loopback = 0x20000, Event = 0x40000, AutoConvert = unchecked((int)0x80000000), GoodQuality = 0x08000000;
    private const int GapFlag = 1, SilentFlag = 2;
    private const int LongestGap = Rate / 5; // längere Lücken sind eine Pause und bleiben eine
    private const long Millisecond = 10000; // in Einheiten von Windows

    public enum Use { Microphone, Speakers, SpeakersHeard }

    private readonly IAudioClient _client;
    private readonly IAudioCaptureClient _capture;
    private readonly IAudioRenderClient _render;
    private readonly AutoResetEvent _ready;
    private readonly int _channels, _size;
    private float[] _samples = new float[Rate / 10];
    private readonly float[] _last = new float[960]; // das Ende des letzten Pakets, für Lücken
    private long _next; // Uhrzeit, zu der das nächste Paket beginnen müsste

    /// <summary>Unter Last lässt Windows Stücke aus. So viele Zeitpunkte wurden aufgefüllt.</summary>
    public int Filled { get; private set; }

    /// <summary>Kennung des geöffneten Geräts.</summary>
    public string Id { get; }

    /// <param name="id">Kennung eines Mikrofons, leer: das Standardgerät.</param>
    public AudioDevice(Use use, int channels, string id = "")
    {
        _channels = channels;
        var device = Find(use, id);
        try
        {
            device.GetId(out var found);
            Id = found;
            var iid = typeof(IAudioClient).GUID;
            Check(device.Activate(ref iid, 23, IntPtr.Zero, out var client));
            _client = (IAudioClient)client;
            var format = new Format { Tag = 3, Channels = (ushort)channels, Rate = Rate, Bytes = Rate * channels * 4, Block = (ushort)(channels * 4), Bits = 32 };
            var flags = AutoConvert | GoodQuality | (use == Use.SpeakersHeard ? Loopback : Event);
            Check(_client.Initialize(0, flags, (use == Use.Speakers ? 40 : 200) * Millisecond, 0, ref format, IntPtr.Zero));
            Check(_client.GetBufferSize(out _size));
            if (use != Use.SpeakersHeard)
            {
                _ready = new AutoResetEvent(false);
                Check(_client.SetEventHandle(_ready.SafeWaitHandle.DangerousGetHandle()));
            }
            iid = use == Use.Speakers ? typeof(IAudioRenderClient).GUID : typeof(IAudioCaptureClient).GUID;
            Check(_client.GetService(ref iid, out var service));
            if (use == Use.Speakers) _render = (IAudioRenderClient)service;
            else _capture = (IAudioCaptureClient)service;
            Check(_client.Start());
        }
        catch
        {
            Dispose();
            throw;
        }
        finally { Marshal.ReleaseComObject(device); }
    }

    /// <summary>Geöffnet wird das Gerät laufend. Angehalten kostet es nichts und ist in wenigen Millisekunden wieder da.</summary>
    public void Start() => Check(_client.Start());

    public void Stop()
    {
        Check(_client.Stop());
        Check(_client.Reset());
        _next = 0;
    }

    /// <summary>Wartet, bis das Gerät Ton hat oder braucht.</summary>
    public bool Wait(int milliseconds) => _ready.WaitOne(milliseconds);

    /// <summary>Holt alles Aufgenommene ab.</summary>
    public void Read(Action<float[], int> take)
    {
        while (true)
        {
            Check(_capture.GetNextPacketSize(out var waiting));
            if (waiting == 0) return;
            var result = _capture.GetBuffer(out var data, out var frames, out var flags, out _, out var clock);
            if (result == BufferEmpty) return;
            Check(result);
            var count = frames * _channels;
            if (_samples.Length < count) _samples = new float[count];
            if ((flags & SilentFlag) != 0) Array.Clear(_samples, 0, count);
            else Marshal.Copy(data, _samples, 0, count);
            Check(_capture.ReleaseBuffer(frames));
            if ((flags & GapFlag) != 0 && _next != 0 && _channels == 1) Bridge((int)((clock - _next) * Rate / 10000000), take);
            _next = clock + frames * 10000000L / Rate;
            take(_samples, count);
            if (count >= _last.Length) Array.Copy(_samples, count - _last.Length, _last, 0, _last.Length);
            else
            {
                Array.Copy(_last, count, _last, 0, _last.Length - count);
                Array.Copy(_samples, 0, _last, _last.Length - count, count);
            }
        }
    }

    /// <summary>Füllt eine Lücke mit dem ausklingenden Ton davor, rückwärts und vorwärts gelesen, damit nichts knackt.</summary>
    private void Bridge(int missing, Action<float[], int> take)
    {
        if (missing is < Rate / 1000 or > LongestGap) return;
        var bridge = new float[missing];
        var at = _last.Length - 1;
        var step = -1;
        for (var i = 0; i < missing; i++)
        {
            bridge[i] = _last[at] * Math.Max(0f, 1f - i / 1920f); // nach 40 ms still
            if (at + step < 0 || at + step >= _last.Length) step = -step;
            at += step;
        }
        Filled += missing;
        take(bridge, missing);
    }

    /// <summary>So viele Zeitpunkte liegen bereit und wurden noch nicht gespielt.</summary>
    public int Queued
    {
        get { Check(_client.GetCurrentPadding(out var padding)); return padding; }
    }

    public int Capacity => _size;

    /// <summary>Spielt Ton ab, alle Kanäle verschränkt.</summary>
    public void Write(float[] samples, int frames)
    {
        Check(_render.GetBuffer(frames, out var data));
        Marshal.Copy(samples, 0, data, frames * _channels);
        Check(_render.ReleaseBuffer(frames, 0));
    }

    public void Dispose()
    {
        try { _client?.Stop(); } catch (Exception) { /* das Gerät ist schon weg */ }
        if (_capture != null) Marshal.ReleaseComObject(_capture);
        if (_render != null) Marshal.ReleaseComObject(_render);
        if (_client != null) Marshal.ReleaseComObject(_client);
        _ready?.Dispose();
    }

    /// <summary>Alle angeschlossenen Mikrofone mit Kennung und Namen.</summary>
    public static List<(string Id, string Name)> Microphones()
    {
        var list = new List<(string, string)>();
        var all = Enumerator();
        Check(all.EnumAudioEndpoints(1, 1, out var devices));
        Check(devices.GetCount(out var count));
        for (var i = 0; i < count; i++)
        {
            if (devices.Item(i, out var device) != 0) continue;
            device.GetId(out var id);
            list.Add((id, NameOf(device)));
            Marshal.ReleaseComObject(device);
        }
        Marshal.ReleaseComObject(devices);
        Marshal.ReleaseComObject(all);
        return list;
    }

    /// <summary>Kennung des Geräts, das Windows gerade vorsieht, null ohne eins.</summary>
    public static string DefaultId(Use use)
    {
        try
        {
            var device = Find(use, "");
            device.GetId(out var id);
            Marshal.ReleaseComObject(device);
            return id;
        }
        catch (Exception) { return null; }
    }

    private static string NameOf(IMMDevice device)
    {
        if (device.OpenPropertyStore(0, out var store) != 0) return "Microphone";
        var key = new PropertyKey { Group = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), Number = 14 };
        var name = store.GetValue(ref key, out var value) == 0 && value.Kind == 31 ? Marshal.PtrToStringUni(value.Text) : null;
        PropVariantClear(ref value);
        Marshal.ReleaseComObject(store);
        return string.IsNullOrWhiteSpace(name) ? "Microphone" : name;
    }

    private static IMMDeviceEnumerator Enumerator() => (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")));

    private static IMMDevice Find(Use use, string id)
    {
        var all = Enumerator();
        try
        {
            if (!string.IsNullOrEmpty(id) && all.GetDevice(id, out var wanted) == 0)
            {
                if (wanted.GetState(out var state) == 0 && state == 1) return wanted;
                Marshal.ReleaseComObject(wanted); // abgezogen, dann das Standardgerät
            }
            Check(all.GetDefaultAudioEndpoint(use == Use.Microphone ? 1 : 0, use == Use.Microphone ? 2 : 0, out var device));
            return device;
        }
        finally { Marshal.ReleaseComObject(all); }
    }

    private static void Check(int result)
    {
        if (result >= 0) return;
        throw new AudioDeviceException(result switch
        {
            Denied => AudioTrouble.Denied,
            NotFound => AudioTrouble.Missing,
            Invalidated => AudioTrouble.Unplugged,
            _ => AudioTrouble.Other,
        }, result);
    }

    // ---- Windows

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct Format { public ushort Tag, Channels; public int Rate, Bytes; public ushort Block, Bits, Extra; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey { public Guid Group; public int Number; }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropertyValue { [FieldOffset(0)] public ushort Kind; [FieldOffset(8)] public IntPtr Text; }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropertyValue value);

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int states, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int number, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object made);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int number, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropertyValue value);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int shareMode, int flags, long buffer, long period, ref Format format, IntPtr session);
        [PreserveSig] int GetBufferSize(out int frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out int frames);
        [PreserveSig] int IsFormatSupported(int shareMode, ref Format format, IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long normal, out long shortest);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out int frames, out int flags, out long position, out long clock);
        [PreserveSig] int ReleaseBuffer(int frames);
        [PreserveSig] int GetNextPacketSize(out int frames);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioRenderClient
    {
        [PreserveSig] int GetBuffer(int frames, out IntPtr data);
        [PreserveSig] int ReleaseBuffer(int frames, int flags);
    }
}

internal enum AudioTrouble { None, Denied, Missing, Unplugged, Silent, Other }

internal sealed class AudioDeviceException : Exception
{
    public AudioTrouble Trouble { get; }
    public AudioDeviceException(AudioTrouble trouble, int code) : base($"{trouble} (0x{code:X8})") => Trouble = trouble;
}
