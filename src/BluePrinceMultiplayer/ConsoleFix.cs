using System;
using System.Runtime.InteropServices;

namespace BluePrinceMultiplayer;

/// <summary>
/// Ein Klick in das MelonLoader-Fenster markiert dort Text. Windows hält dann jede Ausgabe an
/// und damit das ganze Spiel, bis die Verbindung abbricht. Deshalb wird das Markieren abgeschaltet.
/// </summary>
internal static class ConsoleFix
{
    private const uint QuickEdit = 0x40, ExtendedFlags = 0x80;
    private const uint ReadWrite = 0xC0000000, ShareReadWrite = 3, OpenExisting = 3;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll")] private static extern bool GetConsoleMode(IntPtr handle, out uint mode);
    [DllImport("kernel32.dll")] private static extern bool SetConsoleMode(IntPtr handle, uint mode);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);

    /// <summary>Falsch auch dann, wenn es kein Konsolenfenster gibt.</summary>
    public static bool Apply()
    {
        var input = CreateFileW("CONIN$", ReadWrite, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (input == new IntPtr(-1)) return false;
        var done = GetConsoleMode(input, out var mode) && SetConsoleMode(input, (mode | ExtendedFlags) & ~QuickEdit);
        CloseHandle(input);
        return done;
    }
}
