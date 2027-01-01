using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BluePrinceMultiplayer.Net;
using Il2CppSteamworks;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>Ein anderer Spieler in der Sitzung. Platz 0 ist der Host.</summary>
internal sealed class NetPlayer
{
    public const string Unknown = "Another player"; // bis er gemeldet hat, wie er heißen möchte

    public int Slot { get; init; }
    /// <summary>Steam-ID, 0: unbekannt.</summary>
    public ulong Id { get; init; }
    public string Name { get; set; } = Unknown;
    public bool IsNamed { get; set; }
    public bool IsHost => Slot == 0;
}

/// <summary>
/// Lobby und Verbindungen. Alle Gäste sind mit dem Host verbunden, <see cref="Router"/> reicht zwischen ihnen weiter.
/// Ein neuer Gast prüft die Verbindung zuerst mit Pings. Danach teilt ihm der Host einen Platz zu und nennt ihm die anderen.
/// Im Solo-Modus übernimmt ein einzelnes Spiel beide Rollen, dann ohne Lobby.
/// </summary>
internal sealed class SteamSession
{
    private const int VirtualPort = 0;
    public const int LobbySize = Router.Slots;
    private const int Pings = 40;
    private const float PingInterval = 0.05f;
    private const float WaitForLastPongs = 3f;
    private const float LobbyTimeout = 20f;
    private const float MemberGrace = 5f;
    private const float RosterTimeout = 10f;
    private const int RosterEntry = 9; // Platz, Steam-ID

    private enum Mode { Off, Solo, Host, Guest }

    private readonly MelonLogger.Instance _log;
    private SteamCallback _statusCallback;
    private SteamCallback _joinCallback;
    private SteamCallResult _pendingLobby;
    private float _lobbyDeadline;
    private Mode _mode;
    private int _run;
    private CSteamID _lobby;

    // Hostseite
    private sealed class Guest
    {
        public uint Connection;
        public ulong Id;
        public int Slot, Pings;
        public float Deadline;
        public bool Accepted, Linked;
    }

    private uint _listenSocket;
    private readonly List<Guest> _guests = new();
    private Router _hostRouter;

    // Gastseite
    private uint _guestConnection;
    private bool _guestConnected, _tested;
    private float _connectStarted, _nextPing, _rosterDeadline;
    private int _sent;
    private readonly bool[] _pongSeen = new bool[Pings];
    private int _reliablePongs, _unreliablePongs;
    private double _rttSum, _rttMax;
    private Router _guestRouter;

    private readonly List<NetPlayer> _others = new();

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
    /// <summary>Mindestens ein anderer ist da.</summary>
    public bool IsLinked => _others.Count > 0;
    /// <summary>Alle anderen, nach Platz geordnet.</summary>
    public IReadOnlyList<NetPlayer> Others => _others;
    public int OwnSlot { get; private set; }
    /// <summary>Von wem die Nachricht kommt, die gerade verarbeitet wird.</summary>
    public int Sender { get; private set; } = -1;
    public NetPlayer Find(int slot) => _others.Find(player => player.Slot == slot);
#if DEV
    private bool _fakeLink;
#endif
    private const int KickCode = 1001; // eigener Bereich von Steam: 1000 bis 1999
    private readonly HashSet<ulong> _kicked = new();
    private int? _only;

    public string NameOf(int slot) => Find(slot)?.Name ?? NetPlayer.Unknown;
    /// <summary>So heißt der Absender der laufenden Nachricht.</summary>
    public string SenderName => NameOf(Sender);
    public string HostName => NameOf(0);
    /// <summary>Alle anderen in einem Satz: "Anna, Ben and Carl".</summary>
    public string Names => List(_others.ConvertAll(player => player.Name));

    public static string List(List<string> names) => names.Count switch
    {
        0 => "",
        1 => names[0],
        _ => string.Join(", ", names.GetRange(0, names.Count - 1)) + " and " + names[^1],
    };

    /// <summary>Kennzeichen eines Spielers, das auch nach einem Neustart dasselbe ist.</summary>
    public ulong KeyOf(int slot) => slot != OwnSlot ? Find(slot) is { Id: not 0 } player ? player.Id : (ulong)slot + 1 :
#if DEV
        _fakeLink ? (ulong)slot + 1 :
#endif
        SteamUser.GetSteamID().m_SteamID;

    /// <summary>Platz, Position und wie viele Sekunden sie schon hier liegt.</summary>
    public event Action<int, PlayerPose, float> PoseReceived;
    /// <summary>Ein Stück Stimme, direkt aus dem Netz-Thread. Darf fehlen, doppelt kommen oder zu spät sein.</summary>
    public event Action<int, byte[]> VoiceReceived;
    /// <summary>Zuverlässige Nachricht des Spielabgleichs, mindestens ein Byte. Absender: <see cref="Sender"/>.</summary>
    public event Action<byte[]> GameMessageReceived;
    /// <summary>Jemand ist da, sein Name kommt gleich nach (<see cref="Named"/>).</summary>
    public event Action<int> Joined;
    /// <summary>Jemand ist gegangen. Zu finden ist er schon nicht mehr.</summary>
    public event Action<NetPlayer> Left;
    /// <summary>Ein neuer Spieler hat zum ersten Mal gemeldet, wie er heißt.</summary>
    public event Action<int> Named;
    public ulong LobbyId => _lobby.m_SteamID;
    public string Status { get; private set; } = "";
    /// <summary>null: noch kein Ergebnis.</summary>
    public bool? Success { get; private set; }
    /// <summary>Ergebnis ohne persönliche Daten, zum Weiterschicken.</summary>
    public string Report { get; private set; } = "";
    public float Progress => _mode is Mode.Guest or Mode.Solo ? _sent / (float)Pings : 0f;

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
        _hostRouter = Start(true);
    }

    private Router Start(bool host)
    {
        var router = new Router(new SteamTransport(), host) { OwnSlot = host ? 0 : 1 };
        router.VoiceReceived = (slot, packet) => { if (_mode != Mode.Solo) VoiceReceived?.Invoke(slot, packet); };
        return router;
    }

    private void Connect(ulong steamId)
    {
        _guestConnected = _tested = false;
        _sent = _reliablePongs = _unreliablePongs = 0;
        _rttSum = _rttMax = 0;
        Array.Clear(_pongSeen, 0, _pongSeen.Length);
        _connectStarted = Time.realtimeSinceStartup;

        var remote = SteamNative.Identity.FromSteamId(steamId);
        _guestConnection = SteamNative.ConnectP2P(SteamNative.Sockets, ref remote, VirtualPort, 0, IntPtr.Zero);
        if (_guestConnection == 0) throw new InvalidOperationException("Could not start the connection.");
        _guestRouter = Start(false);
        _guestRouter.Open(0, _guestConnection);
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
                _log.Detail($"[Gast] Verbunden nach {Time.realtimeSinceStartup - _connectStarted:0.0} s, sende {Pings} Pings ...");
                break;

            case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer:
            case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally:
                OnConnectionLost(connection, incoming, info.EndReason);
                break;
        }
    });

    private void OnIncoming(uint connection, SteamNative.ConnectionInfo info)
    {
        var slot = 1;
        while (_guests.Exists(guest => guest.Slot == slot)) slot++;
        if (!info.Remote.IsSteamId || slot >= LobbySize || _guests.Exists(guest => guest.Id == info.Remote.SteamId))
        {
            _log.Unusual("[Host] Verbindung abgelehnt (voll, doppelt oder ohne SteamID).");
            Close(connection, "rejected");
            return;
        }

        _guests.Add(new Guest { Connection = connection, Id = info.Remote.SteamId, Slot = slot, Deadline = Time.realtimeSinceStartup + MemberGrace });
        CheckCandidates();
    }

    /// <summary>Nur Lobby-Mitglieder annehmen. Steam meldet den Beitritt manchmal erst nach der Verbindung.</summary>
    private void CheckCandidates()
    {
        for (var i = _guests.Count - 1; i >= 0; i--)
        {
            var guest = _guests[i];
            if (guest.Accepted) continue;
            if (_kicked.Contains(guest.Id))
            {
                Close(guest.Connection, "kicked", KickCode);
                _guests.RemoveAt(i);
                continue;
            }
            if (!IsAllowed(guest.Id))
            {
                if (Time.realtimeSinceStartup <= guest.Deadline) continue;
                _log.Unusual("[Host] Verbindung abgelehnt: kein Lobby-Mitglied.");
                Close(guest.Connection, "not a lobby member");
                _guests.RemoveAt(i);
                continue;
            }

            var result = SteamNative.AcceptConnection(SteamNative.Sockets, guest.Connection);
            if (result != EResult.k_EResultOK)
            {
                _log.Fault($"[Host] Annehmen fehlgeschlagen: {result}");
                Close(guest.Connection, "accept failed");
                _guests.RemoveAt(i);
                continue;
            }

            guest.Accepted = true;
            _hostRouter.Open(guest.Slot, guest.Connection);
            if (_mode == Mode.Host && !IsLinked)
            {
                Success = null;
                Report = "";
                Status = "A player is joining ...";
            }
            _log.Detail($"[Host] Mitspieler angenommen, Platz {guest.Slot}.");
        }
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
            var guest = _guests.Find(known => known.Connection == connection);
            if (guest == null) return;
            var name = Find(guest.Slot)?.Name;
            Remove(guest);
            if (_mode != Mode.Host) return;
            Success = IsLinked ? true : null;
            Status = IsLinked ? LinkedStatus : name == null ? "The other player could not connect. Your lobby stays open." : $"The connection to {name} has ended. Your lobby stays open, so they can join again.";
            return;
        }

        var wasLinked = IsLinked;
        _guestConnection = 0;
        if (reason == KickCode)
        {
            Stop("removed by the host", "The host removed you from the lobby.");
            return;
        }
        Stop($"connection lost or not established (code {reason})",
            wasLinked ? $"The connection to {Find(0)?.Name ?? "the host"} has ended." : $"Could not connect to the host. Check that their lobby is still open and try again.");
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

            CheckCandidates();
            if (_hostRouter != null) Receive(_hostRouter);
            if (_guestRouter != null) Receive(_guestRouter);
            if (_guestConnected && !_tested) UpdateGuest(now);
            else if (_tested && _mode == Mode.Guest && !IsLinked && now > _rosterDeadline) Stop("host does not answer", "Could not connect to the host. Check that their lobby is still open and try again.");
        }
        catch (Exception e)
        {
            Fail(e);
        }
    }

    private void UpdateGuest(float now)
    {
        if (now < _nextPing) return;
        if (_sent < Pings)
        {
            // Abwechselnd zuverlässig und unzuverlässig.
            var ping = new byte[13];
            ping[0] = _sent % 2 == 0 ? (byte)1 : (byte)0;
            BitConverter.TryWriteBytes(new Span<byte>(ping, 1, 4), _sent);
            BitConverter.TryWriteBytes(new Span<byte>(ping, 5, 8), Router.Now);
            _guestRouter.Send(Msg.Ping, 0, ping, Lane.Game, _sent % 2 == 0);
            _sent++;
            _nextPing = now + (_sent == Pings ? 0f : PingInterval);
            if (_sent == Pings) _rosterDeadline = now + WaitForLastPongs;
            return;
        }
        if (_reliablePongs + _unreliablePongs == Pings || now > _rosterDeadline) FinishGuest();
    }

    private void OnPong(byte[] data, double at)
    {
        if (data.Length != 13) return;
        var number = BitConverter.ToInt32(data, 1);
        if (number < 0 || number >= _sent || _pongSeen[number]) return;
        _pongSeen[number] = true;
        if (number % 2 == 0) _reliablePongs++;
        else _unreliablePongs++;
        var ms = (at - BitConverter.ToDouble(data, 5)) * 1000.0;
        _rttSum += ms;
        _rttMax = Math.Max(_rttMax, ms);
    }

    private void FinishGuest()
    {
        _tested = true;
        var pongs = _reliablePongs + _unreliablePongs;
        var gotStatus = SteamNative.GetConnectionRealTimeStatus(SteamNative.Sockets, _guestConnection, out var status, 0, IntPtr.Zero) == EResult.k_EResultOK;
        SteamNative.GetConnectionInfo(SteamNative.Sockets, _guestConnection, out var info);
        var ok = _reliablePongs == Pings / 2 && _unreliablePongs > 0;

        var report = $"Blue Prince Multiplayer {ModInfo.Version}, connection test: {(ok ? "OK" : "FAILED")}\n" +
                     $"Reliable: {_reliablePongs}/{Pings / 2}, unreliable: {_unreliablePongs}/{Pings / 2}\n";
        if (pongs > 0) report += $"Response time: average {_rttSum / pongs:0} ms, maximum {_rttMax:0} ms\n";
        if (gotStatus) report += $"Steam-Ping: {status.Ping} ms, quality local/remote: {status.QualityLocal:0.00}/{status.QualityRemote:0.00}\n";
        report += $"Route: {(_mode == Mode.Solo ? "local (solo)" : info.IsRelayed ? "Steam relay" : "direct")}";
        foreach (var line in report.Split('\n')) _log.Detail(line);

        _guestRouter.Send(Msg.Done, 0, new[] { ok ? (byte)1 : (byte)0, (byte)pongs }, Lane.Game, true);
        if (ok)
        {
            Report = report;
            _rosterDeadline = Time.realtimeSinceStartup + RosterTimeout;
            _log.Detail("=== Verbindung geprüft, warte auf den Platz ===");
            return;
        }

        // Mit linger, damit die letzte Nachricht noch ankommt.
        _guestRouter.Close(0);
        SteamNative.CloseConnection(SteamNative.Sockets, _guestConnection, 0, "done", true);
        _guestConnection = 0;
        Stop("FAILED, messages missing", "The connection is not stable enough. Please try again.");
        Report = report;
    }

    // ---- Wer ist dabei?

    private void Link(Guest guest)
    {
        if (guest.Linked) return;
        guest.Linked = true;
        _hostRouter.Link(guest.Slot);
        if (_mode == Mode.Solo) { Join(new NetPlayer { Slot = guest.Slot, Id = guest.Id, Name = "yourself" }); return; }
        SendRoster();
        Join(new NetPlayer { Slot = guest.Slot, Id = guest.Id });
    }

    /// <summary>Jeder Gast erfährt so seinen eigenen Platz und wer sonst noch da ist.</summary>
    private void SendRoster()
    {
        var linked = _guests.FindAll(guest => guest.Linked);
        var roster = new byte[(linked.Count + 1) * RosterEntry];
        BitConverter.TryWriteBytes(new Span<byte>(roster, 1, 8), SteamUser.GetSteamID().m_SteamID); // Platz 0: der Host
        for (var i = 0; i < linked.Count; i++)
        {
            roster[(i + 1) * RosterEntry] = (byte)linked[i].Slot;
            BitConverter.TryWriteBytes(new Span<byte>(roster, (i + 1) * RosterEntry + 1, 8), linked[i].Id);
        }
        foreach (var guest in linked) _hostRouter.Send(Msg.Roster, guest.Slot, roster, Lane.Game, true);
    }

    private void OnRoster(int ownSlot, byte[] data)
    {
        if (!_tested || data.Length == 0 || data.Length % RosterEntry != 0 || ownSlot is < 1 or >= Router.Slots) return;
        OwnSlot = _guestRouter.OwnSlot = ownSlot;
        var now = new Dictionary<int, ulong>();
        for (var at = 0; at < data.Length; at += RosterEntry)
            if (data[at] < Router.Slots && data[at] != ownSlot) now[data[at]] = BitConverter.ToUInt64(data, at + 1);
        foreach (var gone in _others.FindAll(player => !now.TryGetValue(player.Slot, out var id) || id != player.Id)) Leave(gone.Slot);
        foreach (var (slot, id) in now)
            if (Find(slot) == null) Join(new NetPlayer { Slot = slot, Id = id });
        Success = true;
        Status = LinkedStatus;
    }

    private void Join(NetPlayer player)
    {
        _others.Add(player);
        _others.Sort((a, b) => a.Slot.CompareTo(b.Slot));
        if (_mode == Mode.Solo) Status = LinkedStatus;
        Joined?.Invoke(player.Slot);
    }

    private void Leave(int slot)
    {
        if (Find(slot) is not { } player) return;
        _others.Remove(player);
        Left?.Invoke(player);
    }

    private void Remove(Guest guest)
    {
        _guests.Remove(guest);
        _hostRouter.Close(guest.Slot);
        if (guest.Linked && _mode == Mode.Host) SendRoster();
        Leave(guest.Slot);
    }

    /// <summary>Ein Spieler hat gemeldet, wie er heißen möchte.</summary>
    public void SetName(int slot, string name)
    {
        if (Find(slot) is not { } player) return;
        var shown = Status == LinkedStatus;
        player.Name = name;
        if (shown) Status = LinkedStatus;
        if (player.IsNamed) return;
        player.IsNamed = true;
        Named?.Invoke(slot);
    }

    private static ELobbyType WantedLobbyType => ModSettings.FriendsCanJoin ? ELobbyType.k_ELobbyTypeFriendsOnly : ELobbyType.k_ELobbyTypeInvisible;

    /// <summary>Nach einer geänderten Einstellung aufrufen.</summary>
    public void UpdateLobbyType()
    {
        if (IsHost && LobbyId != 0) SteamMatchmaking.SetLobbyType(_lobby, WantedLobbyType);
    }

    /// <summary>Host: trennt einen Mitspieler. In diese Lobby kommt er nicht mehr zurück.</summary>
    public void Kick(int slot)
    {
        if (!IsHost || Find(slot) is not { } player) return;
        if (player.Id != 0) _kicked.Add(player.Id);
        if (_guests.Find(known => known.Slot == slot) is { } guest)
        {
            Remove(guest);
            Close(guest.Connection, "kicked", KickCode);
        }
        else Leave(slot);
        Status = IsLinked ? LinkedStatus : $"{player.Name} was removed. Your lobby stays open.";
        Success = IsLinked ? true : null;
        _log.Detail("[Host] Mitspieler entfernt.");
    }

    private string LinkedStatus => _mode == Mode.Solo
        ? "It works! Now load your profile. A figure in the estate will copy your movements."
        : IsRunningAsGuest
            ? $"Connected to {Find(0)?.Name ?? NetPlayer.Unknown}. You play in a copy of their profile, your own profiles stay as they are."
            : _others.Count == 1
                ? $"{Names} is here. Start the game when you are ready, {Names} comes along."
                : $"{Names} are here. Start the game when you are ready, they all come along.";

    /// <summary>Unzuverlässig: Die nächste Position ersetzt eine verlorene.</summary>
    public void SendPose(PlayerPose pose)
    {
        if (!IsLinked) return;
        Span<byte> data = stackalloc byte[PlayerPose.Size];
        pose.Write(data);
        Out?.Send(Msg.Pose, Router.All, data, Lane.Live, false);
    }

    /// <summary>Unzuverlässig, darf aus jedem Thread kommen.</summary>
    public void SendVoice(byte[] packet)
    {
        if (_mode == Mode.Solo || packet.Length is 0 or > Router.MaxVoice) return;
        Out?.Send(Msg.Voice, Router.All, packet, Lane.Live, false);
    }

    /// <summary>Host: Dieser Spieler will Stimmen hören.</summary>
    public void SetListens(int slot, bool listens) => _hostRouter?.SetListens(slot, listens);

    // Im Solo-Modus sendet nur die Gastseite, die Hostseite empfängt.
    private Router Out => _guestRouter ?? _hostRouter;

#if DEV
    public void TestVoice(int slot, byte[] packet) => VoiceReceived?.Invoke(slot, packet);
    public void TestLeave(int slot) => Leave(slot);
    public void TestJoin(int slot) => Join(new NetPlayer { Slot = slot });

    private System.IO.StreamWriter _record;
    private readonly System.Collections.Generic.Queue<(float At, int From, byte[] Data)> _replay = new();

    /// <summary>
    /// Tut so, als wäre ein Mitspieler verbunden. Ausgehende Nachrichten landen in einer Datei und lassen sich
    /// später in der anderen Rolle abspielen. So prüft ein einzelner PC beide Seiten.
    /// </summary>
    public void StartFake(bool guest, string recordPath, int others = 1)
    {
        Stop("Testrolle");
        _record?.Dispose();
        _record = new System.IO.StreamWriter(recordPath) { AutoFlush = true };
        _mode = guest ? Mode.Guest : Mode.Host;
        _fakeLink = true;
        OwnSlot = guest ? 1 : 0;
        for (var slot = 0; _others.Count < others; slot++)
            if (slot != OwnSlot) Join(new NetPlayer { Slot = slot, Name = slot == 0 ? "Test-Host" : others == 1 ? "Test-Guest" : $"Test-Guest {slot}" });
        Status = LinkedStatus;
    }

    /// <summary>Spielt aufgezeichnete Zeilen im ursprünglichen Abstand ab. Eine dritte Spalte nennt den Platz des Absenders.</summary>
    public void Replay(string[] lines)
    {
        var first = -1f;
        foreach (var line in lines)
        {
            var parts = line.Split(' ');
            var at = DevCommands.Number(parts[0]);
            if (first < 0f) first = at;
            _replay.Enqueue((Time.realtimeSinceStartup + at - first, parts.Length > 2 ? int.Parse(parts[2]) : _others.Count > 0 ? _others[0].Slot : 0, Convert.FromHexString(parts[1].Trim())));
        }
    }

    public void UpdateFake()
    {
        while (_replay.Count > 0 && _replay.Peek().At <= Time.realtimeSinceStartup)
        {
            var (_, from, data) = _replay.Dequeue();
            Deliver(from, data);
        }
    }
#endif

    /// <summary>An alle, zuverlässig und in Reihenfolge. Innerhalb von <see cref="OnlyTo"/> nur an diesen einen.</summary>
    public void SendGameMessage(byte[] payload) => SendTo(_only ?? Router.All, payload);

    /// <summary>Was hier verschickt wird, geht nur an einen Platz: Wer neu ist, bekommt den ganzen Stand, die anderen haben ihn schon.</summary>
    public void OnlyTo(int slot, Action send)
    {
        var before = _only;
        _only = slot;
        try { send(); }
        finally { _only = before; }
    }

    /// <summary>An einen Platz, zuverlässig und in Reihenfolge. Großes geht auf einer eigenen Spur, die alles andere vorlässt.</summary>
    public void SendTo(int slot, byte[] payload, bool large = false)
    {
#if DEV
        if (_fakeLink)
        {
            _record.WriteLine(Time.realtimeSinceStartup.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) + " " + Convert.ToHexString(payload) + (slot == Router.All ? "" : " " + slot));
            return;
        }
#endif
        if (!IsLinked) return;
        if (payload.Length is 0 or > Router.MaxGame) throw new ArgumentException($"Nachricht mit {payload.Length} Bytes");
        Out?.Send(Msg.Game, slot, payload, large ? Lane.Bulk : Lane.Game, true);
    }

    private void Receive(Router router)
    {
        if (router.Error is { } error) throw new InvalidOperationException("Netz-Thread", error);
        // Ein Handler kann die Verbindung beenden
        while ((router == _hostRouter || router == _guestRouter) && router.TryTake(out var message)) Handle(router, message);
    }

    private void Handle(Router router, Incoming message)
    {
        var data = message.Data;
        if (router == _hostRouter)
        {
            // Wer inzwischen gegangen ist, hat vielleicht noch etwas in der Schlange
            var guest = _guests.Find(known => known.Connection == message.Connection);
            if (guest == null) return;
            if (message.Type == Msg.Ping) { guest.Pings++; return; }
            if (message.Type == Msg.Done && data.Length == 2)
            {
                var ok = data[0] == 1;
                var summary = $"{guest.Pings}/{Pings} pings received, {data[1]} replies arrived";
                _log.Detail($"[Host] Gast ist fertig: {summary}");
                if (ok) Link(guest);
                if (_mode != Mode.Host) return;
                Success = ok || IsLinked ? true : false;
                Status = IsLinked ? LinkedStatus : "The connection to the other player is not stable enough. Please try again.";
                Report = $"Blue Prince Multiplayer {ModInfo.Version}, connection test (host): {(ok ? "OK" : "FAILED")}\n{summary}";
                return;
            }
        }
        else
        {
            if (message.Type == Msg.Pong) { OnPong(data, message.At); return; }
            if (message.Type == Msg.Roster) { if (_mode == Mode.Guest) OnRoster(message.To, data); return; }
        }
        if (Find(message.From) == null) return;
        if (message.Type == Msg.Game && data.Length > 0) Deliver(message.From, data);
        else if (message.Type == Msg.Pose && PlayerPose.TryRead(data, out var pose)) PoseReceived?.Invoke(message.From, pose, (float)(Router.Now - message.At));
    }

    private void Deliver(int from, byte[] data)
    {
        Sender = from;
        try { GameMessageReceived?.Invoke(data); }
        finally { Sender = -1; }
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
#if DEV
        _fakeLink = false;
#endif
        while (_others.Count > 0) Leave(_others[^1].Slot);
        OwnSlot = 0;

        var connections = _guests.ConvertAll(guest => guest.Connection);
        if (_guestConnection != 0) connections.Add(_guestConnection);
        var routers = new[] { _guestRouter, _hostRouter };
        var socket = _listenSocket;
        var lobby = _lobby;
        _guests.Clear();
        _guestRouter = _hostRouter = null;
        _guestConnected = _tested = false;
        _guestConnection = _listenSocket = 0;
        _lobby = default;

        Try(() =>
        {
            foreach (var router in routers) router?.Dispose(); // zuerst: Der Thread benutzt die Verbindungen noch
            foreach (var connection in connections) Close(connection, "stopped");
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
