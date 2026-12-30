using System;
using System.IO;
using Il2Cpp;
using MelonLoader;

namespace BluePrinceMultiplayer;

/// <summary>
/// Eigene Speicherdatei für die Multiplayer-Profile. Solange sie aktiv ist, liest und schreibt das Spiel dort,
/// die normalen Profile bleiben unberührt. Umgeschaltet wird nur im Hauptmenü.
/// </summary>
internal static class MultiplayerSave
{

    private static ES3File _normal;

    public static bool Active { get; private set; }
    public static string Folder => Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "BluePrinceMultiplayer-Profile");

    /// <summary>Wirft, wenn die Datei nicht lesbar ist. Dann bleiben die normalen Profile aktiv.</summary>
    public static void Activate(MelonLogger.Instance log)
    {
        if (Active || GuestSave.Active) return;
        ES3File.cachedFiles.TryGetValue(GuestSave.CacheName, out var normal);
        var settings = normal?.settings ?? throw new InvalidOperationException("Speicher des Spiels ist noch nicht bereit");

        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, GuestSave.CacheName);
        ES3File file;
        if (File.Exists(path) && new FileInfo(path).Length > 0)
        {
            file = new ES3File(File.ReadAllBytes(path), settings);
            if (file.GetKeys().Length == 0) throw new InvalidDataException("Multiplayer-Profile nicht lesbar");
        }
        else file = new ES3File(settings, false);

        _normal = normal;
        Active = true;
        ES3File.cachedFiles[GuestSave.CacheName] = file;
        log.Detail($"Multiplayer-Profile aktiv: {string.Join(", ", file.GetKeys())}");
    }

    public static void Deactivate(MelonLogger.Instance log)
    {
        if (!Active || GuestSave.Active) return;
        ES3File.cachedFiles[GuestSave.CacheName] = _normal;
        _normal = null;
        Active = false;
        log.Detail("Normale Profile wieder aktiv.");
    }

    public static bool HasProfile(int slot) =>
        ES3File.cachedFiles.TryGetValue(GuestSave.CacheName, out var file) && file.KeyExists(GuestSave.KeyOf(slot));
}
