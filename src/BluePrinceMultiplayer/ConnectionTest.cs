using System;
using System.Runtime.InteropServices;
using Il2CppSteamworks;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Phase-0-Test der P2P-Verbindung. Der Gast schickt Pings, der Host beantwortet sie.
/// Im Solo-Modus übernimmt ein einzelnes Spiel beide Rollen, dann ohne Lobby.
/// </summary>
internal sealed class ConnectionTest
{
    private const int VirtualPort = 0;
    private const int LobbySize = 2;
    private const int PingsPerMode = 50;
    private const float PingInterval = 0.1f;
    private const float WaitForLastPongs = 3f;
    private const float LobbyTimeout = 20f;
    private const float MemberGrace = 5f;
    private const int MessageSize = 14; // Typ, zuverlässig, Nummer (int), Zeitstempel (long)
    private const int MaxMessagesPerPoll = 32;

    private enum Mode { Off, Solo, Host, Guest }
    private enum Msg : byte { Ping = 1, Pong = 2, Done = 3 }

    private readonly MelonLogger.Instance _log;
    private readonly IntPtr[] _messages = new IntPtr[MaxMessagesPerPoll];
    private readonly byte[] _buffer = new byte[MessageSize];

    private SteamCallback _statusCallback;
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

    // Gastseite
    private uint _guestConnection;
    private bool _guestConnected;
    private float _connectStarted;
    private float _nextPing;
    private int _sent;
    private readonly bool[] _pongSeen = new bool[PingsPerMode * 2];
    private int _reliablePongs, _unreliablePongs;
    private double _rttSum, _rttMax;

    public ConnectionTest(MelonLogger.Instance log) => _log = log;

    public void ToggleSolo() => Toggle(Mode.Solo, StartSolo);
    public void ToggleHost() => Toggle(Mode.Host, StartHost);
    public void ToggleGuest() => Toggle(Mode.Guest, StartGuest);

    private void Toggle(Mode mode, Action start)
    {
        if (_mode != Mode.Off)
        {
            Stop($"{_mode} durch Tastendruck");
            return;
        }

        try
        {
            if (SteamAPI.GetHSteamUser().m_HSteamUser == 0)
            {
                _log.Warning("Verbindungstest: Steam ist noch nicht bereit.");
                return;
            }

            SteamCallResult.EnsureRegistered();
            _statusCallback ??= SteamCallback.Listen<SteamNetConnectionStatusChangedCallback_t>(OnStatusChanged);
            SteamNetworkingUtils.InitRelayNetworkAccess();

            _run++;
            _mode = mode;
            _log.Msg($"=== Verbindungstest gestartet: {mode} ===");
            start();
        }
        catch (Exception e)
        {
            Fail(e);
        }
    }

    private void StartSolo()
    {
        OpenListenSocket();
        Connect(SteamUser.GetSteamID().m_SteamID);
    }

    private void StartHost()
    {
        var run = _run;
        // Unsichtbar statt privat: Beitritt per ID möglich, erscheint aber nicht bei Freunden.
        var call = SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypeInvisible, LobbySize);
        AwaitLobby(SteamCallResult.Listen<LobbyCreated_t>(call, p => OnLobbyCreated(run, p)));
    }

    private void StartGuest()
    {
        var text = (GUIUtility.systemCopyBuffer ?? "").Trim();
        if (!ulong.TryParse(text, out var id) || !new CSteamID(id).IsLobby())
        {
            Stop("keine gültige Lobby-ID in der Zwischenablage");
            return;
        }

        var run = _run;
        _log.Msg($"Trete Lobby {id} bei ...");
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
            Stop($"Lobby nicht erstellt: {result}");
            return;
        }

        _lobby = new CSteamID(id);
        SteamMatchmaking.SetLobbyData(_lobby, SteamLobby.VersionKey, ModInfo.Version);
        OpenListenSocket();
        GUIUtility.systemCopyBuffer = id.ToString();
        _log.Msg($"Lobby bereit. ID {id} ist in der Zwischenablage: an den Mitspieler schicken, der kopiert sie und drückt F11.");
    });

    private void OnLobbyEntered(int run, IntPtr p) => Guard(() =>
    {
        SteamLobby.ReadEntered(p, out var response, out var id);
        var ok = response == EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess;
        if (!IsCurrent(run, ok, id)) return;
        if (!ok)
        {
            Stop($"Beitritt abgelehnt: {response}");
            return;
        }

        _lobby = new CSteamID(id);
        var version = SteamMatchmaking.GetLobbyData(_lobby, SteamLobby.VersionKey);
        if (version != ModInfo.Version)
        {
            Stop($"andere Mod-Version: Host '{version}', hier '{ModInfo.Version}'");
            return;
        }

        var owner = SteamMatchmaking.GetLobbyOwner(_lobby).m_SteamID;
        if (owner == SteamUser.GetSteamID().m_SteamID)
        {
            Stop("der Host ist nicht mehr in der Lobby");
            return;
        }

        _log.Msg("Lobby beigetreten, verbinde per P2P ...");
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
        if (_listenSocket == 0) throw new InvalidOperationException("Listen-Socket konnte nicht geöffnet werden.");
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
        if (_guestConnection == 0) throw new InvalidOperationException("Verbindung konnte nicht gestartet werden.");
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
        _log.Msg($"[{side}] Verbindung: {info.State.ToString().Replace("k_ESteamNetworkingConnectionState_", "")}");

        switch (info.State)
        {
            case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting when incoming:
                OnIncoming(connection, info);
                break;

            case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected when !incoming && !_guestConnected: // Steam meldet den Zustand teils doppelt
                _guestConnected = true;
                _nextPing = Time.realtimeSinceStartup;
                _log.Msg($"[Gast] Verbunden nach {Time.realtimeSinceStartup - _connectStarted:0.0} s, sende {PingsPerMode * 2} Pings ...");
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
            _log.Warning("[Host] Verbindung abgelehnt (belegt oder ohne SteamID).");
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

        if (!IsAllowed(_candidateId))
        {
            if (Time.realtimeSinceStartup <= _candidateDeadline) return;
            _log.Warning("[Host] Verbindung abgelehnt: kein Lobby-Mitglied.");
            Close(_candidate, "not a lobby member");
            _candidate = 0;
            return;
        }

        var connection = _candidate;
        _candidate = 0;
        var result = SteamNative.AcceptConnection(SteamNative.Sockets, connection);
        if (result != EResult.k_EResultOK)
        {
            _log.Error($"[Host] Annehmen fehlgeschlagen: {result}");
            Close(connection, "accept failed");
            return;
        }

        _hostConnection = connection;
        _hostPings = 0;
        _log.Msg("[Host] Mitspieler angenommen.");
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
            if (connection == _candidate) _candidate = 0;
            if (connection == _hostConnection) _hostConnection = 0;
            _log.Msg($"[Host] Verbindung beendet (Code {reason}).");
            if (_mode == Mode.Host) _log.Msg("[Host] Lobby bleibt offen. F10 beendet den Test.");
            return;
        }

        _guestConnection = 0;
        Stop($"Verbindung verloren oder nicht zustande gekommen (Code {reason})");
    }

    public void Update()
    {
        if (_mode == Mode.Off) return;

        try
        {
            var now = Time.realtimeSinceStartup;
            if (_pendingLobby != null && now > _lobbyDeadline)
            {
                Stop("keine Lobby-Antwort von Steam");
                return;
            }

            CheckCandidate();
            if (_hostConnection != 0) Receive(_hostConnection, OnHostMessage);
            if (_guestConnection != 0) Receive(_guestConnection, OnGuestMessage);
            if (_guestConnected) UpdateGuest(now);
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

        _log.Msg($"Zuverlässig: {_reliablePongs}/{PingsPerMode}, unzuverlässig: {_unreliablePongs}/{PingsPerMode}");
        if (pongs > 0) _log.Msg($"Antwortzeit inkl. Framezeiten: Mittel {_rttSum / pongs:0} ms, Maximum {_rttMax:0} ms");
        if (gotStatus) _log.Msg($"Steam-Ping: {status.Ping} ms, Qualität lokal/entfernt: {status.QualityLocal:0.00}/{status.QualityRemote:0.00}");
        _log.Msg($"Weg: {(_mode == Mode.Solo ? "lokal (Solo)" : info.IsRelayed ? "Steam-Relay" : "direkt")}");

        Send(_guestConnection, Msg.Done, true, pongs, 0);
        // Mit linger, damit die letzte Nachricht noch ankommt.
        SteamNative.CloseConnection(SteamNative.Sockets, _guestConnection, 0, "done", true);
        _guestConnection = 0;
        Stop(ok ? "ERFOLGREICH" : "FEHLER, Nachrichten fehlen");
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
            _log.Msg($"[Host] Gast ist fertig: {_hostPings} Pings empfangen, {number} Antworten kamen an.");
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
        if (result != EResult.k_EResultOK) _log.Warning($"Senden fehlgeschlagen ({type} {number}): {result}");
    }

    private void Receive(uint connection, Action<Msg, bool, int, long> handler)
    {
        var count = SteamNative.ReceiveMessagesOnConnection(SteamNative.Sockets, connection, _messages, _messages.Length);
        for (var i = 0; i < count; i++)
        {
            var message = _messages[i];
            // SteamNetworkingMessage_t: Datenzeiger bei 0, Größe bei 8.
            var size = Marshal.ReadInt32(message, 8);
            var valid = size == MessageSize;
            var data = new byte[MessageSize];
            if (valid) Marshal.Copy(Marshal.ReadIntPtr(message), data, 0, MessageSize);
            SteamNative.ReleaseMessage(message);

            if (!valid)
            {
                _log.Warning($"Nachricht mit falscher Größe verworfen: {size} Bytes");
                continue;
            }

            handler((Msg)data[0], data[1] != 0, BitConverter.ToInt32(data, 2), BitConverter.ToInt64(data, 6));
        }
    }

    private static void Close(uint connection, string reason) =>
        SteamNative.CloseConnection(SteamNative.Sockets, connection, 0, reason, false);

    /// <summary>Beendet den Test und gibt Verbindungen, Socket und Lobby frei. Mehrfacher Aufruf ist unschädlich.</summary>
    public void Stop(string reason)
    {
        if (_mode == Mode.Off) return;
        _mode = Mode.Off;
        _pendingLobby = null;
        _guestConnected = false;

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

        _log.Msg($"=== Verbindungstest beendet: {reason} ===");
    }

    private void Guard(Action action)
    {
        // Läuft im Steam-Dispatcher des Spiels: Ausnahmen dürfen nicht dorthin gelangen.
        try { action(); }
        catch (Exception e) { Fail(e); }
    }

    private void Fail(Exception e)
    {
        _log.Error($"Verbindungstest: {e}");
        Stop("FEHLER");
    }

    private void Try(Action action)
    {
        try { action(); }
        catch (Exception e) { _log.Warning($"Aufräumen: {e.Message}"); }
    }
}
