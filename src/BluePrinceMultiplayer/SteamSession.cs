using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Il2CppSteamworks;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// P2P-Verbindung zu einem Mitspieler. Zuerst prüft der Gast sie mit Pings, die der Host beantwortet.
/// Danach bleibt sie offen und überträgt die Positionen beider Spieler.
/// Im Solo-Modus übernimmt ein einzelnes Spiel beide Rollen, dann ohne Lobby.
/// </summary>
internal sealed class SteamSession
{
    private const int VirtualPort = 0;
    public const int LobbySize = 2;
    private const int PingsPerMode = 50;
    private const float PingInterval = 0.1f;
    private const float WaitForLastPongs = 3f;
    private const float LobbyTimeout = 20f;
    private const float MemberGrace = 5f;
    private const int MessageSize = 14; // Typ, zuverlässig, Nummer (int), Zeitstempel (long)
    private const int PoseMessageSize = 1 + PlayerPose.Size;
    private const int MaxVoiceSize = 400; // ohne Typ
    private const int MaxGameMessageSize = 32 * 1024; // ohne Typ
    private const int MaxMessagesPerPoll = 32;
    private const int MaxPollsPerFrame = 8; // nach einer Ladepause warten viele Nachrichten

    private enum Mode { Off, Solo, Host, Guest }
    private enum Msg : byte { Ping = 1, Pong = 2, Done = 3, Pose = 4, Game = 5, Voice = 6 }

    private readonly MelonLogger.Instance _log;
    private readonly IntPtr[] _messages = new IntPtr[MaxMessagesPerPoll];
    private readonly byte[] _buffer = new byte[MessageSize];
    private readonly byte[] _poseBuffer = new byte[PoseMessageSize];

    private SteamCallback _statusCallback;
    private SteamCallback _joinCallback;
    private SteamCallResult _pendingLobby;
    private float _lobbyDeadline;
    private Mode _mode;
    private int _run;
    private CSteamID _lobby;

    // Hostseite
    private uint _listenSocket;
    private uint _hostConnection;
    private uint _candidate;
    private ulong _candidateId;
    private float _candidateDeadline;
    private int _hostPings;
    private bool _hostLinked;

    // Gastseite
    private uint _guestConnection;
    private bool _guestConnected, _guestLinked;
    private float _connectStarted;
    private float _nextPing;
    private int _sent;
    private readonly bool[] _pongSeen = new bool[PingsPerMode * 2];
    private int _reliablePongs, _unreliablePongs;
    private double _rttSum, _rttMax;

    public SteamSession(MelonLogger.Instance log)
    {
        _log = log;
        Invites = new SteamInvites(log);
    }

    // Anzeige für die Oberfläche
    public bool IsRunning => _mode != Mode.Off;
    public bool IsHost => _mode == Mode.Host;
    public bool IsSolo => _mode == Mode.Solo;
    /// <summary>Tritt einem Host bei. Allein, als Host und im Solo-Modus gilt das eigene Spiel.</summary>
    public bool IsRunningAsGuest => _mode == Mode.Guest;
    /// <summary>Verbindung geprüft und offen: Positionen werden übertragen.</summary>
    public bool IsLinked => _guestLinked || _hostLinked || _fakeLink;
    private bool _fakeLink; // nur für Tests im Entwickler-Build
    private const string UnknownPeer = "The other player"; // bis er gemeldet hat, wie er heißen möchte
    private const int KickCode = 1001; // eigener Bereich von Steam: 1000 bis 1999
    private readonly HashSet<ulong> _kicked = new();
    public string PeerName { get; private set; } = UnknownPeer;
    /// <summary>Steam-ID des Mitspielers, 0: unbekannt.</summary>
    public ulong PeerId { get; private set; }
    public event Action<PlayerPose> PoseReceived;
    /// <summary>Ein Stück Stimme des Mitspielers. Darf fehlen, doppelt kommen oder zu spät sein.</summary>
    public event Action<byte[]> VoiceReceived;
    /// <summary>Zuverlässige Nachricht des Spielabgleichs, mindestens ein Byte.</summary>
    public event Action<byte[]> GameMessageReceived;
    /// <summary>Eine Verbindung wurde geprüft oder beendet.</summary>
    public event Action LinkChanged;
    public ulong LobbyId => _lobby.m_SteamID;
    public string Status { get; private set; } = "";
    /// <summary>null: noch kein Ergebnis.</summary>
    public bool? Success { get; private set; }
    /// <summary>Ergebnis ohne persönliche Daten, zum Weiterschicken.</summary>
    public string Report { get; private set; } = "";
    public float Progress => _mode is Mode.Guest or Mode.Solo ? _sent / (PingsPerMode * 2f) : 0f;

    public void StartSolo() => Start(Mode.Solo, "Testing the connection on this PC ...", BeginSolo);
    public void StartHost() => Start(Mode.Host, "Opening your lobby ...", BeginHost);
    public void StartGuest(ulong lobbyId) => Start(Mode.Guest, "Joining the lobby ...", () => BeginGuest(lobbyId));

    /// <summary>Löscht das letzte Ergebnis, damit die Oberfläche wieder den Startbildschirm zeigt.</summary>
    public void Reset()
    {
        if (IsRunning) return;
        Status = Report = "";
        Success = null;
    }

    public static bool TryParseLobbyId(string text, out ulong id) =>
        ulong.TryParse((text ?? "").Trim(), out id) && new CSteamID(id).IsLobby();

    public void InviteFriend() => SteamFriends.ActivateGameOverlayInviteDialog(_lobby);

    /// <summary>Erhaltene Einladungen, die noch gelten.</summary>
    public SteamInvites Invites { get; }

    /// <summary>Einmal aufrufen, sobald Steam bereit ist: nimmt Steam-Einladungen bei laufendem Spiel an.</summary>
    public void ListenForInvites()
    {
        if (_joinCallback != null) return;
        Invites.Listen();
        // GameLobbyJoinRequested_t: Lobby-ID bei 0.
        _joinCallback = SteamCallback.Listen<GameLobbyJoinRequested_t>(p => Guard(() =>
        {
            var id = unchecked((ulong)Marshal.ReadInt64(p));
            _log.Detail("Steam-Einladung angenommen.");
            if (id == LobbyId) return;
            Stop("accepted a new invite");
            StartGuest(id);
        }));
    }

    private void Start(Mode mode, string status, Action begin)
    {
        if (IsRunning) return;
        Reset();

        try
        {
            if (SteamAPI.GetHSteamUser().m_HSteamUser == 0)
            {
                Status = "Steam is not ready yet. Please wait a moment and try again.";
                Success = false;
                _log.Unusual("Verbindungstest: Steam ist noch nicht bereit.");
                return;
            }

            SteamCallResult.EnsureRegistered();
            _statusCallback ??= SteamCallback.Listen<SteamNetConnectionStatusChangedCallback_t>(OnStatusChanged);
            SteamNetworkingUtils.InitRelayNetworkAccess();

            _run++;
            _mode = mode;
            _sent = 0;
            Status = status;
            _log.Detail($"=== Verbindungstest gestartet: {mode} ===");
            begin();
        }
        catch (Exception e)
        {
            Fail(e);
        }
    }

    private void BeginSolo()
    {
        OpenListenSocket();
        Connect(SteamUser.GetSteamID().m_SteamID);
    }

    private void BeginHost()
    {
        var run = _run;
        // Unsichtbar statt privat: Beitritt per ID möglich, erscheint aber nicht bei Freunden.
        _kicked.Clear();
        PeerId = 0;
        var call = SteamMatchmaking.CreateLobby(WantedLobbyType, LobbySize);
        AwaitLobby(SteamCallResult.Listen<LobbyCreated_t>(call, p => OnLobbyCreated(run, p)));
    }

    private void BeginGuest(ulong id)
    {
        var run = _run;
        _log.Detail($"Trete Lobby {id} bei ...");
        var call = SteamMatchmaking.JoinLobby(new CSteamID(id));
        AwaitLobby(SteamCallResult.Listen<LobbyEnter_t>(call, p => OnLobbyEntered(run, p)));
    }

    private void AwaitLobby(SteamCallResult pending)
    {
        _pendingLobby = pending;
        _lobbyDeadline = Time.realtimeSinceStartup + LobbyTimeout;
    }

    private void OnLobbyCreated(int run, IntPtr p) => Guard(() =>
    {
        SteamLobby.ReadCreated(p, out var result, out var id);
        if (!IsCurrent(run, result == EResult.k_EResultOK, id)) return;
        if (result != EResult.k_EResultOK)
        {
            Stop($"Lobby not created: {result}", "Steam could not create a lobby. Please try again.");
            return;
        }

        _lobby = new CSteamID(id);
        SteamMatchmaking.SetLobbyData(_lobby, SteamLobby.VersionKey, ModInfo.Version);
        OpenListenSocket();
        Status = "Your lobby is open. Invite a friend now.";
        _log.Detail($"Lobby bereit: {id}");
    });

    private void OnLobbyEntered(int run, IntPtr p) => Guard(() =>
    {
        SteamLobby.ReadEntered(p, out var response, out var id);
        var ok = response == EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess;
        if (!IsCurrent(run, ok, id)) return;
        if (!ok)
        {
            Stop($"Join refused: {response}", response switch
            {
                EChatRoomEnterResponse.k_EChatRoomEnterResponseDoesntExist => "This lobby no longer exists. Ask for a new invite.",
                EChatRoomEnterResponse.k_EChatRoomEnterResponseFull => "This lobby is already full.",
                _ => "Could not join the lobby. Ask for a new invite.",
            });
            return;
        }

        _lobby = new CSteamID(id);
        var version = SteamMatchmaking.GetLobbyData(_lobby, SteamLobby.VersionKey);
        if (version != ModInfo.Version)
        {
            Stop($"different mod version: host '{version}', here '{ModInfo.Version}'",
                version.Length == 0
                    ? "This lobby belongs to a different game."
                    : $"You need the same version of the mod: the host has {version}, you have {ModInfo.Version}.");
            return;
        }

        var owner = SteamMatchmaking.GetLobbyOwner(_lobby).m_SteamID;
        if (owner == SteamUser.GetSteamID().m_SteamID)
        {
            Stop("the host is no longer in the lobby", "The host has left. Ask for a new invite.");
            return;
        }

        Status = "Connecting to the host ...";
        _log.Detail("Lobby beigetreten, verbinde per P2P ...");
        PeerId = owner;
        PeerName = UnknownPeer;
        Connect(owner);
    });

    /// <summary>Verspätete Antworten eines abgebrochenen Laufs verwerfen, ohne eine Lobby zurückzulassen.</summary>
    private bool IsCurrent(int run, bool inLobby, ulong lobbyId)
    {
        if (run == _run && _mode != Mode.Off)
        {
            _pendingLobby = null;
            return true;
        }

        if (inLobby) SteamMatchmaking.LeaveLobby(new CSteamID(lobbyId));
        return false;
    }

    private void OpenListenSocket()
    {
        _listenSocket = SteamNative.CreateListenSocketP2P(SteamNative.Sockets, VirtualPort, 0, IntPtr.Zero);
        if (_listenSocket == 0) throw new InvalidOperationException("Could not open the listen socket.");
    }

    private void Connect(ulong steamId)
    {
        _guestConnected = false;
        _sent = _reliablePongs = _unreliablePongs = 0;
        _rttSum = _rttMax = 0;
        Array.Clear(_pongSeen, 0, _pongSeen.Length);
        _connectStarted = Time.realtimeSinceStartup;

        var remote = SteamNative.Identity.FromSteamId(steamId);
        _guestConnection = SteamNative.ConnectP2P(SteamNative.Sockets, ref remote, VirtualPort, 0, IntPtr.Zero);
        if (_guestConnection == 0) throw new InvalidOperationException("Could not start the connection.");
    }

    private void OnStatusChanged(IntPtr p) => Guard(() =>
    {
        // Nur das Handle (Offset 0) lesen, den Rest frisch abfragen. Fremde Verbindungen ignorieren.
        if (_mode == Mode.Off || p == IntPtr.Zero) return;
        var connection = unchecked((uint)Marshal.ReadInt32(p));
        if (!SteamNative.GetConnectionInfo(SteamNative.Sockets, connection, out var info)) return;

        var incoming = _listenSocket != 0 && info.ListenSocket == _listenSocket;
        if (!incoming && connection != _guestConnection) return;

        var side = incoming ? "Host" : "Gast";
        _log.Detail($"[{side}] Verbindung: {info.State.ToString().Replace("k_ESteamNetworkingConnectionState_", "")}");

        switch (info.State)
        {
            case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting when incoming:
                OnIncoming(connection, info);
                break;

            case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected when !incoming && !_guestConnected: // Steam meldet den Zustand teils doppelt
                _guestConnected = true;
                _nextPing = Time.realtimeSinceStartup;
                Status = "Connecting to the host ...";
                _log.Detail($"[Gast] Verbunden nach {Time.realtimeSinceStartup - _connectStarted:0.0} s, sende {PingsPerMode * 2} Pings ...");
                break;

            case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer:
            case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally:
                OnConnectionLost(connection, incoming, info.EndReason);
                break;
        }
    });

    private void OnIncoming(uint connection, SteamNative.ConnectionInfo info)
    {
        if (!info.Remote.IsSteamId || _hostConnection != 0 || _candidate != 0)
        {
            _log.Unusual("[Host] Verbindung abgelehnt (belegt oder ohne SteamID).");
            Close(connection, "rejected");
            return;
        }

        _candidate = connection;
        _candidateId = info.Remote.SteamId;
        _candidateDeadline = Time.realtimeSinceStartup + MemberGrace;
        CheckCandidate();
    }

    /// <summary>Nur Lobby-Mitglieder annehmen. Steam meldet den Beitritt manchmal erst nach der Verbindung.</summary>
    private void CheckCandidate()
    {
        if (_candidate == 0) return;

        if (_kicked.Contains(_candidateId))
        {
            Close(_candidate, "kicked", KickCode);
            _candidate = 0;
            return;
        }
        if (!IsAllowed(_candidateId))
        {
            if (Time.realtimeSinceStartup <= _candidateDeadline) return;
            _log.Unusual("[Host] Verbindung abgelehnt: kein Lobby-Mitglied.");
            Close(_candidate, "not a lobby member");
            _candidate = 0;
            return;
        }

        var connection = _candidate;
        _candidate = 0;
        var result = SteamNative.AcceptConnection(SteamNative.Sockets, connection);
        if (result != EResult.k_EResultOK)
        {
            _log.Fault($"[Host] Annehmen fehlgeschlagen: {result}");
            Close(connection, "accept failed");
            return;
        }

        _hostConnection = connection;
        _hostPings = 0;
        PeerId = _candidateId;
        PeerName = _mode == Mode.Solo ? "yourself" : UnknownPeer;
        if (_mode == Mode.Host)
        {
            Success = null;
            Report = "";
            Status = $"{PeerName} is joining ...";
        }
        _log.Detail("[Host] Mitspieler angenommen.");
    }

    private bool IsAllowed(ulong steamId)
    {
        if (_mode == Mode.Solo) return steamId == SteamUser.GetSteamID().m_SteamID;

        var count = SteamMatchmaking.GetNumLobbyMembers(_lobby);
        for (var i = 0; i < count; i++)
            if (SteamMatchmaking.GetLobbyMemberByIndex(_lobby, i).m_SteamID == steamId) return true;
        return false;
    }

    private void OnConnectionLost(uint connection, bool incoming, int reason)
    {
        Close(connection, "closed");
        if (incoming)
        {
            _log.Detail($"[Host] Verbindung beendet (Code {reason}).");
            if (connection == _candidate) _candidate = 0;
            if (connection != _hostConnection) return;
            _hostConnection = 0;
            SetHostLinked(false);
            if (_mode != Mode.Host) return;
            Success = null;
            Status = $"The connection to {PeerName} has ended. Your lobby stays open, so they can join again.";
            return;
        }

        var wasLinked = _guestLinked;
        _guestConnection = 0;
        if (reason == KickCode)
        {
            Stop("removed by the host", "The host removed you from the lobby.");
            return;
        }
        Stop($"connection lost or not established (code {reason})",
            wasLinked ? $"The connection to {PeerName} has ended." : $"Could not connect to the host. Check that their lobby is still open and try again.");
    }

    public void Update()
    {
        if (_mode == Mode.Off) return;

        try
        {
            var now = Time.realtimeSinceStartup;
            if (_pendingLobby != null && now > _lobbyDeadline)
            {
                Stop("no lobby response from Steam", "Steam is not responding. Check your internet connection and try again.");
                return;
            }

            CheckCandidate();
            if (_hostConnection != 0) Receive(_hostConnection, OnHostMessage);
            if (_guestConnection != 0) Receive(_guestConnection, OnGuestMessage);
            if (_guestConnected && !_guestLinked) UpdateGuest(now);
        }
        catch (Exception e)
        {
            Fail(e);
        }
    }

    private void UpdateGuest(float now)
    {
        var total = PingsPerMode * 2;
        if (now < _nextPing) return;

        if (_sent < total)
        {
            // Abwechselnd zuverlässig und unzuverlässig.
            Send(_guestConnection, Msg.Ping, _sent % 2 == 0, _sent, System.Diagnostics.Stopwatch.GetTimestamp());
            _sent++;
            _nextPing = now + (_sent == total ? WaitForLastPongs : PingInterval);
            return;
        }

        FinishGuest();
    }

    private void FinishGuest()
    {
        var pongs = _reliablePongs + _unreliablePongs;
        var gotStatus = SteamNative.GetConnectionRealTimeStatus(SteamNative.Sockets, _guestConnection, out var status, 0, IntPtr.Zero) == EResult.k_EResultOK;
        SteamNative.GetConnectionInfo(SteamNative.Sockets, _guestConnection, out var info);
        var ok = _reliablePongs == PingsPerMode && _unreliablePongs > 0;

        var report = $"Blue Prince Multiplayer {ModInfo.Version}, connection test: {(ok ? "OK" : "FAILED")}\n" +
                     $"Reliable: {_reliablePongs}/{PingsPerMode}, unreliable: {_unreliablePongs}/{PingsPerMode}\n";
        if (pongs > 0) report += $"Response time incl. frame times: average {_rttSum / pongs:0} ms, maximum {_rttMax:0} ms\n";
        if (gotStatus) report += $"Steam-Ping: {status.Ping} ms, quality local/remote: {status.QualityLocal:0.00}/{status.QualityRemote:0.00}\n";
        report += $"Route: {(_mode == Mode.Solo ? "local (solo)" : info.IsRelayed ? "Steam relay" : "direct")}";
        foreach (var line in report.Split('\n')) _log.Detail(line);

        Send(_guestConnection, Msg.Done, true, pongs, ok ? 1 : 0);

        if (ok)
        {
            Success = true;
            Status = LinkedStatus;
            Report = report;
            _guestLinked = true;
            _log.Detail("=== Verbindung geprüft, bleibt offen ===");
            LinkChanged?.Invoke();
            return;
        }

        // Mit linger, damit die letzte Nachricht noch ankommt.
        SteamNative.CloseConnection(SteamNative.Sockets, _guestConnection, 0, "done", true);
        _guestConnection = 0;
        Stop("FAILED, messages missing", "The connection is not stable enough. Please try again.");
        Report = report;
    }

    /// <summary>Der Mitspieler hat gemeldet, wie er heißen möchte.</summary>
    public void SetPeerName(string name)
    {
        var shown = Status == LinkedStatus;
        PeerName = name;
        if (shown) Status = LinkedStatus;
    }

    private static ELobbyType WantedLobbyType => ModSettings.FriendsCanJoin ? ELobbyType.k_ELobbyTypeFriendsOnly : ELobbyType.k_ELobbyTypeInvisible;

    /// <summary>Nach einer geänderten Einstellung aufrufen.</summary>
    public void UpdateLobbyType()
    {
        if (IsHost && LobbyId != 0) SteamMatchmaking.SetLobbyType(_lobby, WantedLobbyType);
    }

    /// <summary>Host: trennt den Mitspieler. In diese Lobby kommt er nicht mehr zurück.</summary>
    public void Kick()
    {
        if (!IsHost || !IsLinked) return;
        var connection = _hostConnection;
        _hostConnection = 0;
        if (PeerId != 0) _kicked.Add(PeerId);
        if (connection != 0) Close(connection, "kicked", KickCode);
        Status = $"{PeerName} was removed. Your lobby stays open.";
        Success = null;
        _log.Detail("[Host] Mitspieler entfernt.");
        _hostLinked = _fakeLink = false;
        LinkChanged?.Invoke();
    }

    private string LinkedStatus => _mode == Mode.Solo
        ? "It works! Now load your profile. A figure in the estate will copy your movements."
        : IsRunningAsGuest
            ? $"Connected to {PeerName}. You play in a copy of their profile, your own profiles stay as they are."
            : $"{PeerName} is here. Start the game when you are ready, {PeerName} comes along.";

    private void SetHostLinked(bool linked)
    {
        if (_hostLinked == linked) return;
        _hostLinked = linked;
        if (_mode != Mode.Solo) LinkChanged?.Invoke();
    }

    /// <summary>Unzuverlässig: Die nächste Position ersetzt eine verlorene.</summary>
    public void SendPose(PlayerPose pose)
    {
        // Im Solo-Modus sendet nur die Gastseite, die Hostseite empfängt.
        var connection = _guestLinked ? _guestConnection : _hostLinked ? _hostConnection : 0;
        if (connection == 0) return;
        _poseBuffer[0] = (byte)Msg.Pose;
        pose.Write(new Span<byte>(_poseBuffer, 1, PlayerPose.Size));
        // Fehler nicht melden: Bei einer sterbenden Verbindung kämen sie 20-mal pro Sekunde.
        SteamNative.SendMessageToConnection(SteamNative.Sockets, connection, _poseBuffer, PoseMessageSize, SteamNative.SendUnreliableNoNagle, IntPtr.Zero);
    }

    /// <summary>Unzuverlässig und ohne Warten: Ein verspätetes Stück Stimme nützt niemandem mehr.</summary>
    public void SendVoice(byte[] packet)
    {
        var connection = _mode == Mode.Solo ? 0 : _guestLinked ? _guestConnection : _hostLinked ? _hostConnection : 0;
        if (connection == 0 || packet.Length is 0 or > MaxVoiceSize) return;
        var data = new byte[packet.Length + 1];
        data[0] = (byte)Msg.Voice;
        packet.CopyTo(data, 1);
        SteamNative.SendMessageToConnection(SteamNative.Sockets, connection, data, (uint)data.Length, SteamNative.SendUnreliableNoDelay, IntPtr.Zero);
    }

#if DEV
    public void TestVoice(byte[] packet) => VoiceReceived?.Invoke(packet);

    private System.IO.StreamWriter _record;
    private readonly System.Collections.Generic.Queue<(float At, byte[] Data)> _replay = new();

    /// <summary>
    /// Tut so, als wäre ein Mitspieler verbunden. Ausgehende Nachrichten landen in einer Datei und lassen sich
    /// später in der anderen Rolle abspielen. So prüft ein einzelner PC beide Seiten.
    /// </summary>
    public void StartFake(bool guest, string recordPath)
    {
        Stop("Testrolle");
        _record?.Dispose();
        _record = new System.IO.StreamWriter(recordPath) { AutoFlush = true };
        _mode = guest ? Mode.Guest : Mode.Host;
        PeerName = guest ? "Test-Host" : "Test-Guest";
        Status = LinkedStatus;
        _fakeLink = true;
        LinkChanged?.Invoke();
    }

    /// <summary>Spielt aufgezeichnete Zeilen im ursprünglichen Abstand ab.</summary>
    public void Replay(string[] lines)
    {
        var first = -1f;
        foreach (var line in lines)
        {
            var parts = line.Split(' ');
            var at = DevCommands.Number(parts[0]);
            if (first < 0f) first = at;
            _replay.Enqueue((Time.realtimeSinceStartup + at - first, Convert.FromHexString(parts[1])));
        }
    }

    public void UpdateFake()
    {
        while (_replay.Count > 0 && _replay.Peek().At <= Time.realtimeSinceStartup) GameMessageReceived?.Invoke(_replay.Dequeue().Data);
    }
#endif

    /// <summary>Zuverlässig und in Reihenfolge.</summary>
    public void SendGameMessage(byte[] payload)
    {
#if DEV
        if (_fakeLink)
        {
            _record.WriteLine(Time.realtimeSinceStartup.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) + " " + Convert.ToHexString(payload));
            return;
        }
#endif
        var connection = _guestLinked ? _guestConnection : _hostLinked ? _hostConnection : 0;
        if (connection == 0) return;
        if (payload.Length is 0 or > MaxGameMessageSize) throw new ArgumentException($"Nachricht mit {payload.Length} Bytes");
        var data = new byte[payload.Length + 1];
        data[0] = (byte)Msg.Game;
        payload.CopyTo(data, 1);
        var result = SteamNative.SendMessageToConnection(SteamNative.Sockets, connection, data, (uint)data.Length, SteamNative.SendReliableNoNagle, IntPtr.Zero);
        if (result != EResult.k_EResultOK) _log.Unusual($"Senden fehlgeschlagen (Spielabgleich): {result}");
    }

    private void OnHostMessage(Msg type, bool reliable, int number, long timestamp)
    {
        if (type == Msg.Ping)
        {
            _hostPings++;
            Send(_hostConnection, Msg.Pong, reliable, number, timestamp);
        }
        else if (type == Msg.Done)
        {
            var summary = $"{_hostPings}/{PingsPerMode * 2} pings received, {number} replies arrived";
            _log.Detail($"[Host] Gast ist fertig: {summary}");
            SetHostLinked(timestamp == 1);
            if (_mode != Mode.Host) return;
            Success = timestamp == 1;
            Status = Success.Value
                ? LinkedStatus
                : $"The connection to {PeerName} is not stable enough. Please try again.";
            Report = $"Blue Prince Multiplayer {ModInfo.Version}, connection test (host): {(Success.Value ? "OK" : "FAILED")}\n{summary}";
        }
    }

    private void OnGuestMessage(Msg type, bool reliable, int number, long timestamp)
    {
        if (type != Msg.Pong || number < 0 || number >= _sent || _pongSeen[number]) return;
        _pongSeen[number] = true;

        if (number % 2 == 0) _reliablePongs++;
        else _unreliablePongs++;

        var ms = (System.Diagnostics.Stopwatch.GetTimestamp() - timestamp) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        _rttSum += ms;
        _rttMax = Math.Max(_rttMax, ms);
    }

    private void Send(uint connection, Msg type, bool reliable, int number, long timestamp)
    {
        _buffer[0] = (byte)type;
        _buffer[1] = reliable ? (byte)1 : (byte)0;
        BitConverter.TryWriteBytes(new Span<byte>(_buffer, 2, 4), number);
        BitConverter.TryWriteBytes(new Span<byte>(_buffer, 6, 8), timestamp);

        var flags = reliable ? SteamNative.SendReliableNoNagle : SteamNative.SendUnreliableNoNagle;
        var result = SteamNative.SendMessageToConnection(SteamNative.Sockets, connection, _buffer, MessageSize, flags, IntPtr.Zero);
        if (result != EResult.k_EResultOK) _log.Unusual($"Senden fehlgeschlagen ({type} {number}): {result}");
    }

    private void Receive(uint connection, Action<Msg, bool, int, long> handler)
    {
        for (var poll = 0; poll < MaxPollsPerFrame; poll++)
        {
            // Ein Handler kann die Verbindung beenden.
            if (connection != _hostConnection && connection != _guestConnection) return;
            var count = SteamNative.ReceiveMessagesOnConnection(SteamNative.Sockets, connection, _messages, _messages.Length);
            if (count <= 0) return;
            Handle(count, handler);
        }
    }

    private void Handle(int count, Action<Msg, bool, int, long> handler)
    {
        for (var i = 0; i < count; i++)
        {
            var message = _messages[i];
            // SteamNetworkingMessage_t: Datenzeiger bei 0, Größe bei 8.
            var size = Marshal.ReadInt32(message, 8);
            var data = new byte[size is >= 1 and <= MaxGameMessageSize + 1 ? size : 0];
            if (data.Length > 0) Marshal.Copy(Marshal.ReadIntPtr(message), data, 0, size);
            SteamNative.ReleaseMessage(message);

            var type = data.Length > 0 ? (Msg)data[0] : 0;
            if (type == Msg.Game && size > 1)
            {
                if (IsLinked) GameMessageReceived?.Invoke(data[1..]);
                continue;
            }

            if (type == Msg.Voice && size is > 1 and <= MaxVoiceSize + 1)
            {
                if (IsLinked && _mode != Mode.Solo) VoiceReceived?.Invoke(data[1..]);
                continue;
            }

            if (size != (type == Msg.Pose ? PoseMessageSize : MessageSize))
            {
                _log.Unusual($"Nachricht mit falscher Größe verworfen: {size} Bytes");
                continue;
            }

            if (type == Msg.Pose)
            {
                if (PlayerPose.TryRead(new ReadOnlySpan<byte>(data, 1, PlayerPose.Size), out var pose)) PoseReceived?.Invoke(pose);
                continue;
            }

            handler(type, data[1] != 0, BitConverter.ToInt32(data, 2), BitConverter.ToInt64(data, 6));
        }
    }

    private static void Close(uint connection, string reason, int code = 0) =>
        SteamNative.CloseConnection(SteamNative.Sockets, connection, code, reason, code != 0);

    /// <summary>
    /// Beendet den Test und gibt Verbindungen, Socket und Lobby frei. Mehrfacher Aufruf ist unschädlich.
    /// Ohne <paramref name="message"/> zeigt die Oberfläche danach wieder den Startbildschirm.
    /// </summary>
    public void Stop(string reason, string message = null, bool success = false)
    {
        if (_mode == Mode.Off) return;
        _mode = Mode.Off;
        Status = message ?? "";
        Success = message == null ? null : success;
        Report = message == null ? "" : $"Blue Prince Multiplayer {ModInfo.Version}, connection test: {reason}";
        _pendingLobby = null;
        var wasLinked = IsLinked;
        _guestConnected = _guestLinked = _hostLinked = _fakeLink = false;
        if (wasLinked) LinkChanged?.Invoke();

        var connections = new[] { _guestConnection, _hostConnection, _candidate };
        var socket = _listenSocket;
        var lobby = _lobby;
        _guestConnection = _hostConnection = _candidate = _listenSocket = 0;
        _lobby = default;

        Try(() =>
        {
            foreach (var connection in connections)
                if (connection != 0) Close(connection, "stopped");
            if (socket != 0) SteamNative.CloseListenSocket(SteamNative.Sockets, socket);
        });
        Try(() =>
        {
            if (lobby.m_SteamID != 0) SteamMatchmaking.LeaveLobby(lobby);
        });

        _log.Detail($"=== Verbindungstest beendet: {reason} ===");
    }

    private void Guard(Action action)
    {
        // Läuft im Steam-Dispatcher des Spiels: Ausnahmen dürfen nicht dorthin gelangen.
        try { action(); }
        catch (Exception e) { Fail(e); }
    }

    private void Fail(Exception e)
    {
        _log.Fault($"Verbindungstest: {e}");
        Stop("ERROR: " + e.Message, "Something went wrong. Please try again.");
    }

    private void Try(Action action)
    {
        try { action(); }
        catch (Exception e) { _log.Unusual($"Aufräumen: {e.Message}"); }
    }
}
