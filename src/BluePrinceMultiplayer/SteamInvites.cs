using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Il2CppSteamworks;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>Eine Einladung in die Lobby eines Freundes.</summary>
internal readonly record struct SteamInvite(ulong Lobby, ulong From);

/// <summary>Merkt sich Steam-Einladungen, die bei laufendem Spiel ankommen, und vergisst sie, sobald es ihre Lobby nicht mehr gibt.</summary>
internal sealed class SteamInvites
{
    public const int Shown = 4;
    private const float CheckInterval = 5f;

    private readonly MelonLogger.Instance _log;
    private readonly List<SteamInvite> _open = new();
    private SteamCallback _received, _data;
    private float _nextCheck;

    public SteamInvites(MelonLogger.Instance log) => _log = log;

    /// <summary>Neueste zuerst.</summary>
    public IReadOnlyList<SteamInvite> Open => _open;

    public static string NameOf(SteamInvite invite) =>
        ModSettings.Clean(SteamFriends.GetFriendPersonaName(new CSteamID(invite.From))) is { Length: > 0 } name ? name : "Unknown player";

    public void Listen()
    {
        // LobbyInvite_t: Absender bei 0, Lobby bei 8.
        _received = SteamCallback.Listen<LobbyInvite_t>(p => Guard(() => Add(unchecked((ulong)Marshal.ReadInt64(p, 8)), unchecked((ulong)Marshal.ReadInt64(p)))));
        // LobbyDataUpdate_t: Lobby bei 0, Erfolg bei 16. Ohne Erfolg gibt es die Lobby nicht mehr.
        _data = SteamCallback.Listen<LobbyDataUpdate_t>(p => Guard(() =>
        {
            if (Marshal.ReadByte(p, 16) == 0) Forget(unchecked((ulong)Marshal.ReadInt64(p)));
        }));
    }

    public void Add(ulong lobby, ulong from)
    {
        if (!new CSteamID(lobby).IsLobby()) return;
        _open.RemoveAll(invite => invite.From == from || invite.Lobby == lobby);
        _open.Insert(0, new SteamInvite(lobby, from));
        if (_open.Count > Shown) _open.RemoveAt(Shown);
        _nextCheck = 0f;
        _log.Detail("Steam-Einladung erhalten.");
    }

    public void Forget(ulong lobby)
    {
        if (_open.RemoveAll(invite => invite.Lobby == lobby) > 0) _log.Detail("Einladung gilt nicht mehr.");
    }

    /// <summary>Aufrufen, solange Einladungen zu sehen sind: fragt nach, ob es ihre Lobbys noch gibt.</summary>
    public void Check()
    {
        if (_open.Count == 0 || Time.realtimeSinceStartup < _nextCheck) return;
        _nextCheck = Time.realtimeSinceStartup + CheckInterval;
        foreach (var invite in _open) SteamMatchmaking.RequestLobbyData(new CSteamID(invite.Lobby));
    }

    private void Guard(Action action)
    {
        try { action(); }
        catch (Exception e) { _log.Fault($"Steam-Einladung: {e}"); }
    }
}
