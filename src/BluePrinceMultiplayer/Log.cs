using System;
using System.IO;
using MelonLoader;

namespace BluePrinceMultiplayer;

/// <summary>
/// Technisches steht in einer Datei, nicht im Konsolenfenster des Spielers. Im Entwickler-Build erscheint alles auch dort.
/// </summary>
internal static class Log
{
    private const string FileName = "BluePrinceMultiplayer.log";
    private static StreamWriter _file;
    private static bool _tried, _told;

    /// <summary>Ablauf, zur Fehlersuche.</summary>
    public static void Detail(this MelonLogger.Instance log, string text)
    {
        Write("", text);
#if DEV
        log.Msg(text);
#endif
    }

    /// <summary>Etwas Ungewöhnliches, das Spiel geht weiter.</summary>
    public static void Unusual(this MelonLogger.Instance log, string text)
    {
        Write("WARNUNG ", text);
#if DEV
        log.Warning(text);
#endif
    }

    /// <summary>Ein Teil der Mod ist ausgefallen.</summary>
    public static void Fault(this MelonLogger.Instance log, string text)
    {
        Write("FEHLER ", text);
#if DEV
        log.Error(text);
#endif
        if (_told) return;
        _told = true;
        log.Warning($"Something went wrong. Details are in UserData\\{FileName}.");
    }

    private static void Write(string kind, string text)
    {
        if (!_tried)
        {
            _tried = true;
            try
            {
                var path = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, FileName);
                _file = new StreamWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite)) { AutoFlush = true };
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        try { _file?.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] {kind}{text}"); }
        catch (IOException) { _file = null; } // Datenträger voll
    }
}
