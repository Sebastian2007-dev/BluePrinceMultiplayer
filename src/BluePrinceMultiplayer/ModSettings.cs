using System;
using System.Text;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>Wo Gegenstände weitergegeben werden dürfen. Die Nummer geht über die Leitung.</summary>
internal enum TradeRule : byte { Off = 0, Anywhere = 1, CoatCheck = 2, Workshop = 3, Both = 4 }

/// <summary>Wann der Name über dem Mitspieler steht.</summary>
internal enum NameTags { Off = 0, InSight = 1, Always = 2 }

/// <summary>Regeln der Lobby, der Host legt sie fest.</summary>
internal readonly record struct LobbyRules(bool SharedSteps, bool Collision, TradeRule Trading, bool SharedInventory, bool SharedResources)
{
    public static readonly LobbyRules Default = new(false, true, TradeRule.Anywhere, false, false);
}

/// <summary>Einstellungen des Spielers, gespeichert in MelonPreferences.cfg.</summary>
internal static class ModSettings
{
    public const int MaxName = 20;
    private const KeyCode DefaultChatKey = KeyCode.T;

    private static MelonPreferences_Category _category;
    private static MelonPreferences_Entry<string> _name, _chatKey;
    private static MelonPreferences_Entry<bool> _streamer, _acoustics, _sharedSteps, _collision, _friends, _sharedInventory, _sharedResources;
    private static MelonPreferences_Entry<int> _trading, _nameTags;

    /// <summary>Etwas wurde geändert und gespeichert.</summary>
    public static event Action Changed;

    public static void Load()
    {
        _category = MelonPreferences.CreateCategory("BluePrinceMultiplayer", "Blue Prince Multiplayer");
        _name = _category.CreateEntry("Name", "", "Name shown to others (empty: Steam name)");
        _chatKey = _category.CreateEntry("ChatKey", DefaultChatKey.ToString(), "Key that opens the chat");
        _streamer = _category.CreateEntry("StreamerMode", false, "Hide the own Steam name and picture");
        _acoustics = _category.CreateEntry("RoomAcoustics", true, "Sounds of other players come through doors and walls and echo like the room");
        _nameTags = _category.CreateEntry("NameTags", (int)NameTags.Always, "Names above players: 0 off, 1 only in sight, 2 always");
        _sharedSteps = _category.CreateEntry("SharedSteps", LobbyRules.Default.SharedSteps, "Host: split the steps of a day between the players");
        _collision = _category.CreateEntry("PlayerCollision", LobbyRules.Default.Collision, "Host: players block each other");
        _trading = _category.CreateEntry("ItemTrading", (int)LobbyRules.Default.Trading, "Host: 0 off, 1 anywhere, 2 Coat Check, 3 Workshop, 4 both rooms");
        _sharedInventory = _category.CreateEntry("SharedInventory", LobbyRules.Default.SharedInventory, "Host: items one player picks up belong to everyone");
        _sharedResources = _category.CreateEntry("SharedResources", LobbyRules.Default.SharedResources, "Host: keys, gems and gold belong to everyone");
        _friends = _category.CreateEntry("FriendsCanJoin", false, "Host: Steam friends can join without an invite");
    }

    /// <summary>Selbst gewählter Name, leer: der Name aus Steam.</summary>
    public static string Name { get => Clean(_name.Value); set => Set(_name, Clean(value)); }
    public static KeyCode ChatKey
    {
        get => Enum.TryParse<KeyCode>(_chatKey.Value, true, out var key) && IsFree(key) ? key : DefaultChatKey;
        set => Set(_chatKey, value.ToString());
    }

    /// <summary>So steht die Taste auf der Tastatur.</summary>
    public static string ChatKeyName => ChatKey switch
    {
        >= KeyCode.Alpha0 and <= KeyCode.Alpha9 and var digit => ((char)digit).ToString(),
        var key => key.ToString(),
    };

    /// <summary>Buchstaben, Ziffern und F-Tasten, die weder das Spiel noch die Mod schon benutzt.</summary>
    public static bool IsFree(KeyCode key) =>
        key is >= KeyCode.A and <= KeyCode.Z or >= KeyCode.Alpha5 and <= KeyCode.Alpha9 or >= KeyCode.F1 and <= KeyCode.F11
        && key is not (KeyCode.F4 or KeyCode.F8 or KeyCode.F9)
        && key is not (KeyCode.W or KeyCode.A or KeyCode.S or KeyCode.D or KeyCode.E or KeyCode.R or KeyCode.O or KeyCode.U or KeyCode.X or KeyCode.B or KeyCode.C or KeyCode.Q);

    /// <summary>Töne des Mitspielers gehen durch Türen und Wände und hallen.</summary>
    public static bool RoomAcoustics { get => _acoustics.Value; set => Set(_acoustics, value); }
    public static bool StreamerMode { get => _streamer.Value; set => Set(_streamer, value); }
    public static NameTags NameTags { get => _nameTags.Value is >= 0 and <= (int)NameTags.Always ? (NameTags)_nameTags.Value : NameTags.Always; set => Set(_nameTags, (int)value); }
    public static bool FriendsCanJoin { get => _friends.Value; set => Set(_friends, value); }
    public static LobbyRules Rules
    {
        get => new(_sharedSteps.Value, _collision.Value, _trading.Value is >= 0 and <= (int)TradeRule.Both ? (TradeRule)_trading.Value : TradeRule.Off, _sharedInventory.Value, _sharedResources.Value);
        set
        {
            _sharedSteps.Value = value.SharedSteps;
            _collision.Value = value.Collision;
            _sharedInventory.Value = value.SharedInventory;
            _sharedResources.Value = value.SharedResources;
            Set(_trading, (int)value.Trading);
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
