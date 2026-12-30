#if DEV
using System;
using Il2CppSteamworks;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Phase-0-Test mit einem einzelnen Account: private Lobby erstellen, prüfen und verlassen,
/// danach die Verfügbarkeit des Steam-Relay-Netzwerks abfragen.
/// </summary>
internal sealed class LobbyTest
{
    private const int MaxMembers = 4;
    private const string VersionKey = SteamLobby.VersionKey;
    private const float CreateTimeout = 20f;
    private const float InspectDelay = 1f;
    private const float RelayTimeout = 30f;

    private enum Step { Idle, Creating, Inspecting, Relay }

    public string Summary { get; private set; } = "";
    public bool IsRunning => _step != Step.Idle;

    private readonly MelonLogger.Instance _log;
    private Step _step;
    private float _stepStarted;
    private CSteamID _lobby;
    private bool _lobbyOk;
    private int _run;
    private SteamCallResult _pending; // hält das Objekt am Leben, bis Steam antwortet
    private ESteamNetworkingAvailability _lastRelay;

    public LobbyTest(MelonLogger.Instance log) => _log = log;

    public void Start()
    {
        if (_step != Step.Idle)
        {
            _log.Msg("Lobby-Test läuft bereits.");
            return;
        }

        try
        {
            if (SteamAPI.GetHSteamUser().m_HSteamUser == 0)
            {
                _log.Warning("Lobby-Test: Steam ist noch nicht bereit.");
                return;
            }

            _log.Msg("=== Lobby-Test gestartet ===");
            _lobbyOk = false;
            SteamCallResult.EnsureRegistered();
            SteamNetworkingUtils.InitRelayNetworkAccess();

            var run = ++_run;
            var call = SteamMatchmaking.CreateLobby(ELobbyType.k_ELobbyTypePrivate, MaxMembers);
            _pending = SteamCallResult.Listen<LobbyCreated_t>(call, p =>
            {
                SteamLobby.ReadCreated(p, out var result, out var id);
                OnCreated(run, result, id);
            });
            Enter(Step.Creating);
        }
        catch (Exception e)
        {
            Abort(e);
        }
    }

    public void Update()
    {
        if (_step == Step.Idle) return;

        try
        {
            var elapsed = Time.realtimeSinceStartup - _stepStarted;
            switch (_step)
            {
                case Step.Creating when elapsed > CreateTimeout:
                    _log.Error($"Lobby: keine Antwort von Steam nach {CreateTimeout:0} s.");
                    EnterRelay();
                    break;
                case Step.Inspecting when elapsed > InspectDelay:
                    Inspect();
                    LeaveLobby();
                    EnterRelay();
                    break;
                case Step.Relay:
                    CheckRelay(elapsed);
                    break;
            }
        }
        catch (Exception e)
        {
            Abort(e);
        }
    }

    /// <summary>Verlässt eine noch offene Testlobby.</summary>
    public void LeaveLobby()
    {
        if (_lobby.m_SteamID == 0) return;
        var lobby = _lobby;
        _lobby = default;
        SteamMatchmaking.LeaveLobby(lobby);
        _log.Msg("Lobby verlassen.");
    }

    private void OnCreated(int run, EResult result, ulong id)
    {
        // Läuft innerhalb des Steam-Dispatchers des Spiels: Ausnahmen dürfen nicht dorthin gelangen.
        try
        {
            if (run != _run || _step != Step.Creating)
            {
                // Antwort kam nach dem Timeout: Lobby nicht verwaist zurücklassen.
                if (result == EResult.k_EResultOK) SteamMatchmaking.LeaveLobby(new CSteamID(id));
                _log.Warning($"Lobby: verspätete Antwort ({result}), Lobby wieder verlassen.");
                return;
            }

            _pending = null;
            if (result != EResult.k_EResultOK)
            {
                _log.Error($"Lobby konnte nicht erstellt werden: {result}");
                EnterRelay();
                return;
            }

            _lobby = new CSteamID(id);
            _log.Msg($"Lobby erstellt: {id}");
            if (!SteamMatchmaking.SetLobbyData(_lobby, VersionKey, ModInfo.Version))
                _log.Error("Lobbydaten konnten nicht gesetzt werden.");
            Enter(Step.Inspecting);
        }
        catch (Exception e)
        {
            Abort(e);
        }
    }

    private void Inspect()
    {
        var members = SteamMatchmaking.GetNumLobbyMembers(_lobby);
        var limit = SteamMatchmaking.GetLobbyMemberLimit(_lobby);
        var isOwner = SteamMatchmaking.GetLobbyOwner(_lobby).m_SteamID == SteamUser.GetSteamID().m_SteamID;
        var version = SteamMatchmaking.GetLobbyData(_lobby, VersionKey);

        _lobbyOk = members == 1 && limit == MaxMembers && isOwner && version == ModInfo.Version;
        _log.Msg($"Lobby gelesen: Mitglieder {members}/{limit}, Besitzer bin ich: {isOwner}, {VersionKey} = '{version}'");
    }

    private void EnterRelay()
    {
        _lastRelay = ESteamNetworkingAvailability.k_ESteamNetworkingAvailability_Unknown;
        Enter(Step.Relay);
    }

    private void CheckRelay(float elapsed)
    {
        var status = SteamNative.GetRelayStatus();
        if (status != _lastRelay)
        {
            _lastRelay = status;
            _log.Msg($"Relay-Netzwerk: {status}");
        }

        var ready = status == ESteamNetworkingAvailability.k_ESteamNetworkingAvailability_Current;
        if (!ready && elapsed <= RelayTimeout) return;

        _step = Step.Idle;
        Summary = $"Lobby {(_lobbyOk ? "OK" : "FEHLER")}, Relay {(ready ? "OK" : "FEHLER")}";
        _log.Msg($"=== Lobby-Test beendet: {Summary} ===");
    }

    private void Enter(Step step)
    {
        _step = step;
        _stepStarted = Time.realtimeSinceStartup;
    }

    private void Abort(Exception e)
    {
        _step = Step.Idle;
        _log.Error($"Lobby-Test abgebrochen: {e}");
        try { LeaveLobby(); }
        catch (Exception leave) { _log.Error($"Lobby konnte nicht verlassen werden: {leave.Message}"); }
    }
}
#endif
