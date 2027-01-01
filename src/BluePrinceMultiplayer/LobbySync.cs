using System;
using System.Collections.Generic;
using System.Text;
using Il2CppSteamworks;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>Ein Eintrag der Spielerliste.</summary>
internal readonly record struct LobbyPlayer(string Name, Texture2D Picture, bool IsHost);

/// <summary>
/// Wer in der Lobby ist und nach welchen Regeln gespielt wird. Jeder meldet seinen gewählten Namen und den
/// Streamer-Modus, der Host seine Regeln. Der Steam-Name eines Mitspielers erscheint erst, wenn feststeht, dass er darf.
/// </summary>
internal sealed class LobbySync
{
    private const byte ProfileKind = 70, RulesKind = 71;

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private bool _peerKnown, _peerStreams;
    private bool _hostRulesKnown;
    private LobbyRules _hostRules = LobbyRules.Default;

    /// <summary>Die Regeln oder ein Spieler haben sich geändert.</summary>
    public int Version { get; private set; }

    /// <summary>Als Erstes nach der Verbindung anlegen, damit der Name des Mitspielers vor allen anderen Teilen feststeht.</summary>
    public LobbySync(SteamSession session, MelonLogger.Instance log)
    {
        _session = session;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        _session.LinkChanged += OnLinkChanged;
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
        : ModSettings.StreamerMode ? NumberName(!_session.IsRunningAsGuest) : SteamFriends.GetPersonaName();

    public List<LobbyPlayer> Players()
    {
        var own = new LobbyPlayer(OwnName, ModSettings.StreamerMode ? Pictures.Portrait : Pictures.OfPlayer(SteamUser.GetSteamID().m_SteamID), !_session.IsRunningAsGuest);
        var players = new List<LobbyPlayer> { own };
        if (_session.IsLinked)
        {
            var hidden = !_peerKnown || _peerStreams || _session.PeerId == 0;
            players.Add(new LobbyPlayer(_session.PeerName, hidden ? Pictures.Portrait : Pictures.OfPlayer(_session.PeerId), _session.IsRunningAsGuest));
        }
        players.Sort((a, b) => b.IsHost.CompareTo(a.IsHost));
        return players;
    }

    private static string NumberName(bool host) => host ? "Player 1" : "Player 2";

    private void OnLinkChanged()
    {
        Version++;
        _peerKnown = _peerStreams = _hostRulesKnown = false;
        _hostRules = LobbyRules.Default;
        SendProfile();
        SendRules();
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
            _peerKnown = true;
            _peerStreams = data[1] != 0;
            var name = ModSettings.Clean(Encoding.UTF8.GetString(data, 2, data.Length - 2));
            if (name.Length == 0 && !_peerStreams && _session.PeerId != 0) name = ModSettings.Clean(SteamFriends.GetFriendPersonaName(new CSteamID(_session.PeerId)));
            _session.SetPeerName(name.Length > 0 ? name : NumberName(_session.IsRunningAsGuest));
            Version++;
        }
        else if (data[0] == RulesKind && data.Length == 7 && data[3] <= (byte)TradeRule.Both && data[6] <= (byte)VoiceRule.Everywhere && _session.IsRunningAsGuest)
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
