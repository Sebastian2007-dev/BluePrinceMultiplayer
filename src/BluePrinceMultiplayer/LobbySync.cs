using System;
using System.Collections.Generic;
using System.Text;
using Il2CppSteamworks;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>Ein Eintrag der Spielerliste.</summary>
internal readonly record struct LobbyPlayer(string Name, Texture2D Picture, bool IsHost, int Slot);

/// <summary>
/// Wer in der Lobby ist und nach welchen Regeln gespielt wird. Jeder meldet seinen gewählten Namen und den
/// Streamer-Modus, der Host seine Regeln. Der Steam-Name eines Mitspielers erscheint erst, wenn feststeht, dass er darf.
/// </summary>
internal sealed class LobbySync
{
    private const byte ProfileKind = 70, RulesKind = 71;

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly bool[] _known = new bool[Net.Router.Slots], _streams = new bool[Net.Router.Slots]; // je Platz
    private bool _hostRulesKnown;
    private LobbyRules _hostRules = LobbyRules.Default;

    /// <summary>Die Regeln oder ein Spieler haben sich geändert.</summary>
    public int Version { get; private set; }

    /// <summary>Als Erstes nach der Verbindung anlegen, damit die Namen der Mitspieler vor allen anderen Teilen feststeht.</summary>
    public LobbySync(SteamSession session, MelonLogger.Instance log)
    {
        _session = session;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        _session.Joined += slot =>
        {
            Forget(slot);
            _session.OnlyTo(slot, () => { SendProfile(); SendRules(); });
        };
        _session.Left += player => Forget(player.Slot);
        ModSettings.Changed += () =>
        {
            Version++;
            SendProfile();
            SendRules();
            _session.UpdateLobbyType();
        };
    }

    /// <summary>Regeln dieser Sitzung: beim Gast die des Hosts.</summary>
    public LobbyRules Rules => _session.IsRunningAsGuest ? _hostRules : ModSettings.Rules;

    /// <summary>Als Gast erst wahr, wenn der Host seine Regeln geschickt hat.</summary>
    public bool RulesKnown => !_session.IsRunningAsGuest || _hostRulesKnown;

    /// <summary>So heißt der eigene Spieler, auch auf dem eigenen Bildschirm.</summary>
    public string OwnName => ModSettings.Name is { Length: > 0 } name ? name
        : ModSettings.StreamerMode ? NumberName(_session.OwnSlot) : SteamFriends.GetPersonaName();

    public List<LobbyPlayer> Players()
    {
        var own = new LobbyPlayer(OwnName, ModSettings.StreamerMode ? Pictures.Portrait : Pictures.OfPlayer(SteamUser.GetSteamID().m_SteamID), !_session.IsRunningAsGuest, _session.OwnSlot);
        var players = new List<LobbyPlayer> { own };
        foreach (var player in _session.Others)
        {
            var hidden = !_known[player.Slot] || _streams[player.Slot] || player.Id == 0;
            players.Add(new LobbyPlayer(player.Name, hidden ? Pictures.Portrait : Pictures.OfPlayer(player.Id), player.IsHost, player.Slot));
        }
        players.Sort((a, b) => a.Slot.CompareTo(b.Slot));
        return players;
    }

    private static string NumberName(int slot) => $"Player {slot + 1}";

    private void Forget(int slot)
    {
        Version++;
        _known[slot] = _streams[slot] = false;
        if (slot != 0) return;
        _hostRulesKnown = false;
        _hostRules = LobbyRules.Default;
    }

    private void SendProfile()
    {
        if (!_session.IsLinked) return;
        var name = Encoding.UTF8.GetBytes(ModSettings.Name);
        var message = new byte[name.Length + 2];
        message[0] = ProfileKind;
        message[1] = ModSettings.StreamerMode ? (byte)1 : (byte)0;
        name.CopyTo(message, 2);
        _session.SendGameMessage(message);
    }

    private void SendRules()
    {
        if (!_session.IsLinked || _session.IsRunningAsGuest) return;
        var rules = ModSettings.Rules;
        _session.SendGameMessage(new[] { RulesKind, rules.SharedSteps ? (byte)1 : (byte)0, rules.Collision ? (byte)1 : (byte)0, (byte)rules.Trading, rules.SharedInventory ? (byte)1 : (byte)0, rules.SharedResources ? (byte)1 : (byte)0, (byte)rules.Voice });
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] == ProfileKind && data.Length is >= 2 and <= 2 + ModSettings.MaxName * 4)
        {
            if (_session.Find(_session.Sender) is not { } sender) return;
            _known[sender.Slot] = true;
            _streams[sender.Slot] = data[1] != 0;
            var name = ModSettings.Clean(Encoding.UTF8.GetString(data, 2, data.Length - 2));
            if (name.Length == 0 && !_streams[sender.Slot] && sender.Id != 0) name = ModSettings.Clean(SteamFriends.GetFriendPersonaName(new CSteamID(sender.Id)));
            _session.SetName(sender.Slot, name.Length > 0 ? name : NumberName(sender.Slot));
            Version++;
        }
        else if (data[0] == RulesKind && data.Length == 7 && data[3] <= (byte)TradeRule.Both && data[6] <= (byte)VoiceRule.Everywhere && _session.IsRunningAsGuest && _session.Sender == 0)
        {
            _hostRules = new LobbyRules(data[1] != 0, data[2] != 0, (TradeRule)data[3], data[4] != 0, data[5] != 0, (VoiceRule)data[6]);
            _hostRulesKnown = true;
            _log.Detail($"Regeln des Hosts: {_hostRules}");
            Version++;
        }
    }

    /// <summary>Die Regeln in Worten, für die Anzeige beim Gast.</summary>
    public string Describe() =>
        $"Steps: {(Rules.SharedSteps ? "shared" : "full for everyone")}. Player collision: {(Rules.Collision ? "on" : "off")}. "
        + (Rules.SharedInventory ? "Inventory: shared." : Rules.Trading switch { TradeRule.Off => "No item trading.", TradeRule.Anywhere => "Items can be traded anywhere.", _ => $"Items can be traded in the {TradeSync.RoomNames(Rules.Trading)}." })
        + (Rules.SharedResources ? " Keys, gems and gold: shared." : "")
        + (Rules.Voice == VoiceRule.Off ? " No voice chat." : "");
}
