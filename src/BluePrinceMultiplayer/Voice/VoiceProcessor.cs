using System;
using System.Runtime.InteropServices;

namespace BluePrinceMultiplayer.Voice;

/// <summary>Wie stark der Rauschfilter eingreift.</summary>
internal enum NoiseFilter { Off = 0, Low = 1, High = 2 }

/// <summary>
/// Echo, Rauschen und Lautstärke des eigenen Mikrofons mit der WebRTC-Bibliothek. Arbeitet in Blöcken von 10 ms, einkanalig.
/// Ohne die Bibliothek bleibt der Ton, wie er ist.
/// </summary>
internal sealed class VoiceProcessor : IDisposable
{
    public const int Block = AudioDevice.Rate / 100;
    private const string Dll = "webrtc-apm";
    private const CallingConvention Cdecl = CallingConvention.Cdecl;

    private IntPtr _apm, _format;
    private readonly GCHandle _held;
    private readonly float[] _samples = new float[Block];
    private readonly IntPtr _channels; // Liste der Kanäle, hier nur einer

    public bool IsReady => _apm != IntPtr.Zero;
    /// <summary>Warum die Bibliothek fehlt, sonst leer.</summary>
    public string Problem { get; private set; } = "";

    public VoiceProcessor(bool echo, NoiseFilter noise)
    {
        _held = GCHandle.Alloc(_samples, GCHandleType.Pinned);
        _channels = Marshal.AllocHGlobal(IntPtr.Size);
        Marshal.WriteIntPtr(_channels, _held.AddrOfPinnedObject());
        try
        {
            _apm = webrtc_apm_create();
            _format = webrtc_apm_stream_config_create(AudioDevice.Rate, (UIntPtr)1);
            var config = webrtc_apm_config_create();
            webrtc_apm_config_set_echo_canceller(config, echo ? 1 : 0, 0);
            webrtc_apm_config_set_noise_suppression(config, noise == NoiseFilter.Off ? 0 : 1, noise == NoiseFilter.High ? 2 : 1);
            webrtc_apm_config_set_gain_controller1(config, 1, 1, 6, 9, 1); // gleicht selbst an, sanft und mit Begrenzer
            webrtc_apm_config_set_high_pass_filter(config, 1);
            var result = webrtc_apm_apply_config(_apm, config);
            webrtc_apm_config_destroy(config);
            if (result == 0) result = webrtc_apm_initialize(_apm);
            if (result == 0) return;
            Problem = $"WebRTC {result}";
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { Problem = e.Message; }
        Release();
    }

    /// <summary>Das spielen die Lautsprecher gerade. Vor dem Mikrofonblock derselben Zeit aufrufen.</summary>
    public void Heard(float[] block)
    {
        if (_apm == IntPtr.Zero) return;
        Array.Copy(block, _samples, Block);
        webrtc_apm_analyze_reverse_stream(_apm, _channels, _format);
    }

    public void Process(float[] block, int delay)
    {
        if (_apm == IntPtr.Zero) return;
        Array.Copy(block, _samples, Block);
        webrtc_apm_set_stream_delay_ms(_apm, delay);
        if (webrtc_apm_process_stream(_apm, _channels, _format, _format, _channels) == 0) Array.Copy(_samples, block, Block);
    }

    private void Release()
    {
        if (_format != IntPtr.Zero) webrtc_apm_stream_config_destroy(_format);
        if (_apm != IntPtr.Zero) webrtc_apm_destroy(_apm);
        _format = _apm = IntPtr.Zero;
    }

    public void Dispose()
    {
        Release();
        Marshal.FreeHGlobal(_channels);
        _held.Free();
    }

    [DllImport(Dll, CallingConvention = Cdecl)] private static extern IntPtr webrtc_apm_create();
    [DllImport(Dll, CallingConvention = Cdecl)] private static extern void webrtc_apm_destroy(IntPtr apm);
    [DllImport(Dll, CallingConvention = Cdecl)] private static extern IntPtr webrtc_apm_config_create();
    [DllImport(Dll, CallingConvention = Cdecl)] private static extern void webrtc_apm_config_destroy(IntPtr config);
    [DllImport(Dll, CallingConvention = Cdecl)] private static extern void webrtc_apm_config_set_echo_canceller(IntPtr config, int enabled, int mobile);
    [DllImport(Dll, CallingConvention = Cdecl)] private static extern void webrtc_apm_config_set_noise_suppression(IntPtr config, int enabled, int level);
    [DllImport(Dll, CallingConvention = Cdecl)] private static extern void webrtc_apm_config_set_gain_controller1(IntPtr config, int enabled, int mode, int targetLevel, int gain, int limiter);
    [DllImport(Dll, CallingConvention = Cdecl)] private static extern void webrtc_apm_config_set_high_pass_filter(IntPtr config, int enabled);
    [DllImport(Dll, CallingConvention = Cdecl)] private static extern int webrtc_apm_apply_config(IntPtr apm, IntPtr config);
    [DllImport(Dll, CallingConvention = Cdecl)] private static extern int webrtc_apm_initialize(IntPtr apm);
    [DllImport(Dll, CallingConvention = Cdecl)] private static extern IntPtr webrtc_apm_stream_config_create(int rate, UIntPtr channels);
    [DllImport(Dll, CallingConvention = Cdecl)] private static extern void webrtc_apm_stream_config_destroy(IntPtr config);
    [DllImport(Dll, CallingConvention = Cdecl)] private static extern int webrtc_apm_process_stream(IntPtr apm, IntPtr source, IntPtr input, IntPtr output, IntPtr target);
    [DllImport(Dll, CallingConvention = Cdecl)] private static extern int webrtc_apm_analyze_reverse_stream(IntPtr apm, IntPtr data, IntPtr config);
    [DllImport(Dll, CallingConvention = Cdecl)] private static extern void webrtc_apm_set_stream_delay_ms(IntPtr apm, int delay);
}
