using System;
using Il2CppSteamworks;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Wartet, bis das Spiel selbst Steam initialisiert hat, und loggt den Status einmal.
/// Ruft bewusst weder SteamAPI.Init noch Shutdown oder RunCallbacks auf: das gehört dem Spiel.
/// </summary>
internal sealed class SteamProbe
{
    private const float Interval = 1f;
    private const float Timeout = 60f;

    private float _nextCheck;
    private float _startedAt = -1f;
    private bool _done;

    /// <summary>Steam ist vom Spiel initialisiert und kann benutzt werden.</summary>
    public bool IsReady { get; private set; }

    public void Update(MelonLogger.Instance log)
    {
        if (_done) return;

        var now = Time.realtimeSinceStartup;
        if (now < _nextCheck) return;
        _nextCheck = now + Interval;
        if (_startedAt < 0f) _startedAt = now;

        try
        {
            // 0 = in diesem Prozess noch nicht initialisiert; andere Aufrufe würden dann werfen.
            if (SteamAPI.GetHSteamUser().m_HSteamUser == 0)
            {
                if (now - _startedAt > Timeout)
                {
                    log.Unusual($"Steam nach {Timeout:0} s nicht initialisiert. Steam-Client läuft: {SteamAPI.IsSteamRunning()}");
                    _done = true;
                }
                return;
            }

            _done = true;
            IsReady = true;
            var id = SteamUser.GetSteamID();
            log.Detail($"Steam bereit: AppID {SteamUtils.GetAppID().m_AppId}, angemeldet: {SteamUser.BLoggedOn()}, " +
                    $"SteamID gültig: {id.IsValid()} (…{id.m_SteamID % 10000:0000})");
        }
        catch (Exception e)
        {
            _done = true;
            log.Fault($"Steam-Status konnte nicht gelesen werden: {e}");
        }
    }
}
