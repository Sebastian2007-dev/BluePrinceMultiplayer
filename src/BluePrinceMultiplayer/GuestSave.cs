using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using HarmonyLib;
using Il2Cpp;
using Il2CppFuryStudios.FurySDK.StandalonePC;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppSteamworks;
using MelonLoader;

namespace BluePrinceMultiplayer;

/// <summary>
/// Lässt den Gast in einer Kopie des Host-Spielstands spielen. Das Spiel lädt jeden Tag aus einem Zwischenspeicher,
/// der hier ausgetauscht wird. Die Datei des Gasts wird nie angefasst: Speichern wird übersprungen, und falls doch
/// etwas schreiben will, landet es in einem eigenen Ordner.
/// </summary>
internal static class GuestSave
{
    public const string CacheName = "MtHollyBlueprint.es3";
    private const string SlotKey = "BluePrint"; // Platz 1, danach BluePrint2 bis 4
    private const string CurrentSlotKey = "CurrentSave";
    private const string Persistent = "Global Persitent Manager"; // Schreibfehler stammt aus dem Spiel
    private const string SaveEvent = "SAVE";
    private const string SavedState = "State 4"; // meldet nur noch "gespeichert"
    private const int MaxUnpacked = 32 * 1024 * 1024;

    private static MelonLogger.Instance _log;
    private static ES3File _own;
    private static string _normalSaveState;
    private static int _slot;

    /// <summary>Das Spiel läuft gerade mit der Kopie des Hosts.</summary>
    public static bool Active { get; private set; }
    /// <summary>Der Host hat ein neues Profil begonnen, es gibt noch keinen Stand zum Laden.</summary>
    public static bool IsNewGame { get; private set; }

    public static string KeyOf(int slot) => slot > 1 ? SlotKey + slot : SlotKey;

    private static string Folder => Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "BluePrinceMultiplayer-Gast");

    /// <summary>Ohne diese Sperren darf kein Gast spielen. Liefert false, wenn eine fehlt.</summary>
    public static bool Install(HarmonyLib.Harmony harmony, MelonLogger.Instance log)
    {
        _log = log;
        try
        {
            harmony.Patch(AccessTools.Method(typeof(StandalonePCStorageContainer), nameof(StandalonePCStorageContainer.GetFilePath)), postfix: Hook(nameof(RedirectPath)));
            harmony.Patch(AccessTools.Method(typeof(SteamUserStats), nameof(SteamUserStats.SetAchievement)), prefix: Hook(nameof(SkipAchievement)));
            return true;
        }
        catch (Exception e)
        {
            log.Fault($"Schutz für Gast-Spielstände nicht verfügbar, Beitritt gesperrt: {e}");
            return false;
        }
    }

    private static HarmonyMethod Hook(string name) => new(typeof(GuestSave).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static));

    private static void RedirectPath(ref string __result)
    {
        if (__result == null || !__result.EndsWith(".es3", StringComparison.OrdinalIgnoreCase)) return;
        var folder = Active ? Folder : MultiplayerSave.Active ? MultiplayerSave.Folder : null;
        if (folder == null) return;
        try
        {
            Directory.CreateDirectory(folder);
            _log.Detail($"Zugriff auf {Path.GetFileName(__result)} umgeleitet nach {Path.GetFileName(folder)}.");
            __result = Path.Combine(folder, Path.GetFileName(__result));
        }
        catch (Exception e) { _log.Fault($"Umleiten: {e}"); }
    }

    /// <summary>Der Fortschritt gehört dem Host, der Gast soll dafür keine Erfolge bekommen.</summary>
    private static bool SkipAchievement(ref bool __result)
    {
        if (!Active) return true;
        __result = true;
        return false;
    }

    /// <summary>Host: der Spielstand, mit dem der heutige Tag begann. Nur der geladene Platz, gepackt.</summary>
    public static byte[] Export()
    {
        var slot = Fsms.Find(Persistent)?.FsmVariables.GetFsmInt("SaveSlot").Value ?? 1;
        var key = KeyOf(slot);
        var cached = ES3File.cachedFiles[CacheName];
        var file = new ES3File(cached.LoadRawBytes(), cached.settings);
        var isNew = !file.KeyExists(key); // erster Tag eines neuen Profils
        if (isNew && !file.KeyExists(CurrentSlotKey)) throw new InvalidOperationException($"Speicherplatz {slot} nicht gefunden");
        foreach (var other in file.GetKeys())
            if (other != key && other != CurrentSlotKey) file.DeleteKey(other);
        file.settings = Plain();
        byte[] data = file.LoadRawBytes();

        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionLevel.Optimal, true)) gzip.Write(data, 0, data.Length);
        _log.Detail($"Spielstand für den Mitspieler: Platz {slot}{(isNew ? " (neues Spiel)" : "")}, {data.Length / 1024} KB, gepackt {packed.Length / 1024} KB");
        return packed.ToArray();
    }

    /// <summary>Gast: ab jetzt lädt das Spiel den Stand des Hosts und speichert nicht mehr.</summary>
    public static void Use(byte[] packed)
    {
        using var unpacked = new MemoryStream();
        using (var gzip = new GZipStream(new MemoryStream(packed), CompressionMode.Decompress))
        {
            var buffer = new byte[65536];
            for (int read; (read = gzip.Read(buffer, 0, buffer.Length)) > 0;)
            {
                if (unpacked.Length + read > MaxUnpacked) throw new InvalidDataException("Spielstand zu groß");
                unpacked.Write(buffer, 0, read);
            }
        }

        var file = new ES3File(new Il2CppStructArray<byte>(unpacked.ToArray()), Plain());
        if (file.GetKeys().Length == 0) throw new InvalidDataException("Spielstand leer");
        _slot = 0;
        for (var slot = 1; slot <= 4; slot++)
            if (file.KeyExists(KeyOf(slot))) _slot = slot;
        IsNewGame = _slot == 0;
        ES3Settings settings = null;
        if (ES3File.cachedFiles.TryGetValue(CacheName, out var current))
        {
            settings = current.settings;
            if (!Active) _own = current;
        }
        if (settings != null) file.settings = settings;
        Active = true;
        ES3File.cachedFiles[CacheName] = file;
        BlockSaving();
        _log.Detail("Gast: Kopie des Host-Spielstands geladen. Der eigene Spielstand bleibt unverändert.");
    }

    /// <summary>Regelmäßig aufrufen, solange die Kopie aktiv ist: Die Speicher-FSM entsteht erst mit dem Anwesen.</summary>
    public static void BlockSaving()
    {
        if (!Active) return;
        SetSaveTarget(SavedState);
        // Nach einem neuen Spiel steht hier noch der Platz des Gasts, der nächste Tag lädt aber den des Hosts.
        var current = Fsms.Find(Persistent)?.FsmVariables.GetFsmInt("SaveSlot");
        if (_slot != 0 && current != null && current.Value != _slot) current.Value = _slot;
    }

    /// <summary>Zurück zum eigenen Spielstand. Nur im Hauptmenü aufrufen.</summary>
    public static void Restore()
    {
        if (!Active) return;
        if (_own != null) ES3File.cachedFiles[CacheName] = _own;
        else ES3File.cachedFiles.Remove(CacheName);
        _own = null;
        if (_normalSaveState != null) SetSaveTarget(_normalSaveState);
        Active = IsNewGame = false;
        _log.Detail("Gast: eigener Spielstand ist wieder aktiv.");
    }

    private static void SetSaveTarget(string stateName)
    {
        var fsm = Fsms.Find(Persistent);
        if (fsm == null) return;
        foreach (var transition in fsm.FsmGlobalTransitions)
        {
            if (transition.EventName != SaveEvent || transition.ToState == stateName) continue;
            foreach (var state in fsm.FsmStates)
            {
                if (state.Name != stateName) continue;
                if (stateName == SavedState) _normalSaveState = transition.ToState;
                transition.ToState = state.Name;
                transition.ToFsmState = state;
            }
        }
    }

    private static ES3Settings Plain() => new(true)
    {
        path = "BluePrinceMultiplayer.es3",
        encryptionType = ES3.EncryptionType.None,
        compressionType = ES3.CompressionType.None,
    };
}
