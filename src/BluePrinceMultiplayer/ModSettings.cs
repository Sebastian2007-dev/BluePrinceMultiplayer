using System;
using System.Text;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>Wo Gegenstände weitergegeben werden dürfen. Die Nummer geht über die Leitung.</summary>
internal enum TradeRule : byte { Off = 0, Anywhere = 1, CoatCheck = 2, Workshop = 3, Both = 4 }

/// <summary>Wann der Name über dem Mitspieler steht.</summary>
internal enum NameTags { Off = 0, InSight = 1, Always = 2 }

/// <summary>Was der Host für den Voice-Chat erlaubt. Die Nummer geht über die Leitung.</summary>
internal enum VoiceRule : byte { Off = 0, Proximity = 1, Everywhere = 2 }

/// <summary>Eigener Voice-Chat. Aus: nichts sprechen und nichts hören.</summary>
internal enum VoiceMode { Off = 0, Listen = 1, Push = 2, Open = 3 }

/// <summary>Regeln der Lobby, der Host legt sie fest.</summary>
internal readonly record struct LobbyRules(bool SharedSteps, bool Collision, TradeRule Trading, bool SharedInventory, bool SharedResources, VoiceRule Voice)
{
    public static readonly LobbyRules Default = new(false, true, TradeRule.Anywhere, false, false, VoiceRule.Proximity);
}

/// <summary>Einstellungen des Spielers, gespeichert in MelonPreferences.cfg.</summary>
internal static class ModSettings
{
    public const int MaxName = 20;
    private const KeyCode DefaultChatKey = KeyCode.T, DefaultTalkKey = KeyCode.V;
    public const int MaxVoiceVolume = 400, MinMicrophoneGain = 50, MaxMicrophoneGain = 400;

    private static MelonPreferences_Category _category;
    private static MelonPreferences_Entry<string> _name, _chatKey, _talkKey, _microphone, _playerVolumes;
    private static MelonPreferences_Entry<bool> _streamer, _acoustics, _sharedSteps, _collision, _friends, _sharedInventory, _sharedResources, _echoFilter;
    private static MelonPreferences_Entry<int> _trading, _nameTags, _voiceRule, _voiceMode, _voiceVolume, _microphoneGain, _noiseFilter;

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
        _voiceRule = _category.CreateEntry("VoiceRule", (int)LobbyRules.Default.Voice, "Host: voice chat 0 off, 1 proximity, 2 everywhere");
        _voiceMode = _category.CreateEntry("VoiceChat", (int)VoiceMode.Off, "Voice chat: 0 off, 1 only listen, 2 push to talk, 3 open microphone");
        _talkKey = _category.CreateEntry("TalkKey", DefaultTalkKey.ToString(), "Key to hold while talking");
        _microphone = _category.CreateEntry("Microphone", "", "Windows ID of the microphone (empty: default device)");
        _voiceVolume = _category.CreateEntry("VoiceVolume", 100, "Volume of all other voices in percent, 0 to 400");
        _microphoneGain = _category.CreateEntry("MicrophoneGain", 100, "Amplifies the own microphone for the others, in percent, 50 to 400");
        _playerVolumes = _category.CreateEntry("PlayerVolumes", "", "Volume of single players in percent, by Steam ID");
        _noiseFilter = _category.CreateEntry("NoiseFilter", (int)Voice.NoiseFilter.Low, "Noise filter of the own microphone: 0 off, 1 low, 2 high");
        _echoFilter = _category.CreateEntry("EchoFilter", true, "Remove the sound of the own speakers from the microphone");
        _friends = _category.CreateEntry("FriendsCanJoin", false, "Host: Steam friends can join without an invite");
    }

    /// <summary>Selbst gewählter Name, leer: der Name aus Steam.</summary>
    public static string Name { get => Clean(_name.Value); set => Set(_name, Clean(value)); }
    public static KeyCode ChatKey
    {
        get => Enum.TryParse<KeyCode>(_chatKey.Value, true, out var key) && IsFree(key) ? key : DefaultChatKey;
        set => Set(_chatKey, value.ToString());
    }

    /// <summary>Solange sie gedrückt ist, hört der andere mit.</summary>
    public static KeyCode TalkKey
    {
        get => Enum.TryParse<KeyCode>(_talkKey.Value, true, out var key) && IsFree(key) && key != ChatKey ? key : ChatKey == DefaultTalkKey ? KeyCode.G : DefaultTalkKey;
        set => Set(_talkKey, value.ToString());
    }

    public static VoiceMode VoiceMode { get => _voiceMode.Value is >= 0 and <= (int)VoiceMode.Open ? (VoiceMode)_voiceMode.Value : VoiceMode.Off; set => Set(_voiceMode, (int)value); }
    public static string Microphone { get => _microphone.Value ?? ""; set => Set(_microphone, value); }
    public static int VoiceVolume { get => Math.Clamp(_voiceVolume.Value, 0, MaxVoiceVolume); set => _voiceVolume.Value = value; }
    /// <summary>So stark wird das eigene Mikrofon für die anderen verstärkt.</summary>
    public static int MicrophoneGain { get => Math.Clamp(_microphoneGain.Value, MinMicrophoneGain, MaxMicrophoneGain); set => _microphoneGain.Value = value; }

    private static System.Collections.Generic.Dictionary<ulong, int> _volumes;

    private static System.Collections.Generic.Dictionary<ulong, int> Volumes()
    {
        if (_volumes != null) return _volumes;
        _volumes = new();
        foreach (var entry in (_playerVolumes.Value ?? "").Split(';'))
            if (entry.Split(':') is { Length: 2 } parts && ulong.TryParse(parts[0], out var id) && int.TryParse(parts[1], out var volume)) _volumes[id] = Math.Clamp(volume, 0, MaxVoiceVolume);
        return _volumes;
    }

    /// <summary>Lautstärke eines einzelnen Mitspielers, zusätzlich zu <see cref="VoiceVolume"/>.</summary>
    public static int VolumeOf(ulong player) => Volumes().TryGetValue(player, out var volume) ? volume : 100;

    public static void SetVolumeOf(ulong player, int volume)
    {
        if (volume == 100) Volumes().Remove(player);
        else Volumes()[player] = Math.Clamp(volume, 0, MaxVoiceVolume);
        _playerVolumes.Value = string.Join(";", System.Linq.Enumerable.Select(_volumes, entry => $"{entry.Key}:{entry.Value}"));
    }

    /// <summary>Lautstärken gelten sofort und gehen die anderen nichts an. Auf die Platte kommen sie erst hiermit, nicht bei jedem Schritt am Regler.</summary>
    public static void Save() => _category.SaveToFile(false);

    public static Voice.NoiseFilter NoiseFilter { get => _noiseFilter.Value is >= 0 and <= 2 ? (Voice.NoiseFilter)_noiseFilter.Value : Voice.NoiseFilter.Low; set => Set(_noiseFilter, (int)value); }
    public static bool EchoFilter { get => _echoFilter.Value; set => Set(_echoFilter, value); }

    /// <summary>So steht die Taste auf der Tastatur.</summary>
    public static string ChatKeyName => NameOf(ChatKey);
    public static string TalkKeyName => NameOf(TalkKey);

    /// <summary>So heißt eine Taste auf der Tastatur.</summary>
    public static string NameOf(KeyCode code) => code switch
    {
        >= KeyCode.Alpha0 and <= KeyCode.Alpha9 and var digit => ((char)digit).ToString(),
        var key => key.ToString(),
    };

    /// <summary>Buchstaben, Ziffern und F-Tasten, die weder das Spiel noch die Mod schon benutzt.</summary>
    public static bool IsFree(KeyCode key) =>
        key is >= KeyCode.A and <= KeyCode.Z or >= KeyCode.Alpha5 and <= KeyCode.Alpha9 or >= KeyCode.F1 and <= KeyCode.F11
        && key is not (KeyCode.F4 or KeyCode.F8 or KeyCode.F9 or KeyCode.F10)
        && key is not (KeyCode.W or KeyCode.A or KeyCode.S or KeyCode.D or KeyCode.E or KeyCode.R or KeyCode.O or KeyCode.U or KeyCode.X or KeyCode.B or KeyCode.C or KeyCode.Q);

    /// <summary>Töne des Mitspielers gehen durch Türen und Wände und hallen.</summary>
    public static bool RoomAcoustics { get => _acoustics.Value; set => Set(_acoustics, value); }
    public static bool StreamerMode { get => _streamer.Value; set => Set(_streamer, value); }
    public static NameTags NameTags { get => _nameTags.Value is >= 0 and <= (int)NameTags.Always ? (NameTags)_nameTags.Value : NameTags.Always; set => Set(_nameTags, (int)value); }
    public static bool FriendsCanJoin { get => _friends.Value; set => Set(_friends, value); }
    public static LobbyRules Rules
    {
        get => new(_sharedSteps.Value, _collision.Value, _trading.Value is >= 0 and <= (int)TradeRule.Both ? (TradeRule)_trading.Value : TradeRule.Off, _sharedInventory.Value, _sharedResources.Value, _voiceRule.Value is >= 0 and <= (int)VoiceRule.Everywhere ? (VoiceRule)_voiceRule.Value : VoiceRule.Off);
        set
        {
            _sharedSteps.Value = value.SharedSteps;
            _collision.Value = value.Collision;
            _sharedInventory.Value = value.SharedInventory;
            _sharedResources.Value = value.SharedResources;
            _voiceRule.Value = (int)value.Voice;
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
