using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace BluePrinceMultiplayer.Net;

/// <summary>Kurze, genaue Pausen. Thread.Sleep rundet je nach Windows auf 15 ms auf, das hört man bei der Stimme. Gehört einem Thread.</summary>
internal sealed class ShortRest : IDisposable
{
    private const uint HighResolution = 2, AllAccess = 0x1F0003;
    private IntPtr _timer = CreateWaitableTimerExW(IntPtr.Zero, IntPtr.Zero, HighResolution, AllAccess); // 0 vor Windows 10 1803

    public void Wait(int milliseconds)
    {
        var due = -10000L * milliseconds;
        if (_timer == IntPtr.Zero || !SetWaitableTimer(_timer, ref due, 0, IntPtr.Zero, IntPtr.Zero, false)) Thread.Sleep(milliseconds);
        else WaitForSingleObject(_timer, 100);
    }

    public void Dispose()
    {
        if (_timer != IntPtr.Zero) CloseHandle(_timer);
        _timer = IntPtr.Zero;
    }

    [DllImport("kernel32.dll")] private static extern IntPtr CreateWaitableTimerExW(IntPtr security, IntPtr name, uint flags, uint access);
    [DllImport("kernel32.dll")] private static extern bool SetWaitableTimer(IntPtr timer, ref long due, int period, IntPtr done, IntPtr state, [MarshalAs(UnmanagedType.Bool)] bool resume);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}
