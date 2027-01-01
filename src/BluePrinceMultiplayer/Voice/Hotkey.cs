using System;
using System.Runtime.InteropServices;

namespace BluePrinceMultiplayer.Voice;

/// <summary>Fragt die Sprechtaste direkt bei Windows ab. So wirkt sie sofort, auch wenn das Spiel gerade ruckelt oder lädt.</summary>
internal static class Hotkey
{
    private static readonly int Own = Environment.ProcessId;

    /// <summary>Gedrückt, während das Spiel im Vordergrund ist.</summary>
    public static bool IsDown(int key)
    {
        if (key == 0 || (GetAsyncKeyState(key) & 0x8000) == 0) return false;
        GetWindowThreadProcessId(GetForegroundWindow(), out var process);
        return process == Own;
    }

    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
}
