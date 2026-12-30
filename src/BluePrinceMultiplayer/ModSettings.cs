using System;
using System.Text;
using MelonLoader;

namespace BluePrinceMultiplayer;

/// <summary>Regeln der Lobby, der Host legt sie fest.</summary>
internal readonly record struct LobbyRules(bool SharedSteps, bool Collision)
{
    public static readonly LobbyRules Default = new(false, true);
}

/// <summary>Einstellungen des Spielers, gespeichert in MelonPreferences.cfg.</summary>
internal static class ModSettings
{
    public const int MaxName = 20;

    private static MelonPreferences_Category _category;
    private static MelonPreferences_Entry<string> _name;
    private static MelonPreferences_Entry<bool> _streamer, _sharedSteps, _collision, _friends;

    /// <summary>Etwas wurde geändert und gespeichert.</summary>
    public static event Action Changed;

    public static void Load()
    {
        _category = MelonPreferences.CreateCategory("BluePrinceMultiplayer", "Blue Prince Multiplayer");
        _name = _category.CreateEntry("Name", "", "Name shown to others (empty: Steam name)");
        _streamer = _category.CreateEntry("StreamerMode", false, "Hide the own Steam name and picture");
        _sharedSteps = _category.CreateEntry("SharedSteps", LobbyRules.Default.SharedSteps, "Host: split the steps of a day between the players");
        _collision = _category.CreateEntry("PlayerCollision", LobbyRules.Default.Collision, "Host: players block each other");
        _friends = _category.CreateEntry("FriendsCanJoin", false, "Host: Steam friends can join without an invite");
    }

    /// <summary>Selbst gewählter Name, leer: der Name aus Steam.</summary>
    public static string Name { get => Clean(_name.Value); set => Set(_name, Clean(value)); }
    public static bool StreamerMode { get => _streamer.Value; set => Set(_streamer, value); }
    public static bool FriendsCanJoin { get => _friends.Value; set => Set(_friends, value); }
    public static LobbyRules Rules
    {
        get => new(_sharedSteps.Value, _collision.Value);
        set
        {
            _sharedSteps.Value = value.SharedSteps;
            Set(_collision, value.Collision);
        }
    }

    private static void Set<T>(MelonPreferences_Entry<T> entry, T value)
    {
        entry.Value = value;
        _category.SaveToFile(false);
        Changed?.Invoke();
    }

    /// <summary>Kürzt und entfernt Steuerzeichen und Auszeichnungen. Auch für Namen, die von anderen kommen.</summary>
    public static string Clean(string name)
    {
        var text = new StringBuilder();
        foreach (var c in name ?? "")
        {
            if (char.IsControl(c) || char.IsSurrogate(c) || c is '<' or '>' or '\u2028' or '\u2029' || c is >= '\u200B' and <= '\u200F' or >= '\u202A' and <= '\u202E') continue;
            if (text.Length == 0 && char.IsWhiteSpace(c)) continue;
            text.Append(c);
            if (text.Length == MaxName) break;
        }
        return text.ToString().TrimEnd();
    }
}
