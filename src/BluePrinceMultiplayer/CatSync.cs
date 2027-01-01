using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Il2Cpp;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>Höchstens eine Katze am Tag, bei allen am selben Ort. Es gilt die, die zuerst erscheint; bei Gleichstand die des Hosts.</summary>
internal sealed class CatSync
{
    private const byte Kind = 69;
    private const float Interval = 1f;

    private static CatSync _active;
    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly DaySync _day;
    private readonly List<CatSpawner> _spawners = new();
    private bool _inEstate, _decided;
    private int _tile; // Raum der Katze
    private float _next;

    public CatSync(SteamSession session, RoomSync rooms, DaySync day, HarmonyLib.Harmony harmony, MelonLogger.Instance log)
    {
        _active = this;
        _session = session;
        _day = day;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        rooms.PeerEntered += () => { if (_decided) Send(); };
        try
        {
            harmony.Patch(AccessTools.Method(typeof(CatSpawner), nameof(CatSpawner.OnEnable)),
                postfix: new HarmonyMethod(typeof(CatSync).GetMethod(nameof(AfterEnable), BindingFlags.NonPublic | BindingFlags.Static)));
        }
        catch (Exception e) { _log.Unusual($"Katzen können nicht abgeglichen werden: {e.Message}"); }
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _spawners.RemoveAll(spawner => spawner == null); // die der Eingangshalle melden sich schon vorher
        _decided = false;
        _tile = 0;
    }

    private static void AfterEnable(CatSpawner __instance)
    {
        try
        {
            if (_active == null) return;
            foreach (var known in _active._spawners) if (known != null && known.Pointer == __instance.Pointer) return;
            _active._spawners.Add(__instance);
            _active._next = 0f;
        }
        catch (Exception e) { _active?._log.Unusual($"Katze: {e.Message}"); }
    }

    public void Update()
    {
        var now = Time.realtimeSinceStartup;
        if (!_inEstate || _day.Day == 0 || _session.IsSolo || !_session.IsLinked || now < _next || _spawners.Count == 0) return;
        _next = now + Interval;
        foreach (var spawner in _spawners)
        {
            if (spawner == null || spawner.TargetObject is not { } cat || cat == null) continue;
            var tile = RoomSync.TileAt(spawner.transform.position);
            if (tile == 0) continue; // Vorlage im Vorrat, noch kein Raum
            if (_decided)
            {
                if (cat.activeSelf != (tile == _tile)) cat.SetActive(tile == _tile);
            }
            else if (cat.activeSelf)
            {
                _decided = true;
                _tile = tile;
                _log.Detail($"Katze auf Feld {tile}");
                Send();
            }
        }
    }

    private void Send()
    {
        if (!_session.IsLinked) return;
        var message = new byte[6];
        message[0] = Kind;
        BitConverter.TryWriteBytes(new Span<byte>(message, 1, 4), _day.Day);
        message[5] = (byte)_tile;
        _session.SendGameMessage(message);
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] != Kind || data.Length != 6 || !_inEstate || _session.IsSolo || _day.Day == 0 || BitConverter.ToInt32(data, 1) != _day.Day) return;
        if (_decided && _session.Sender != 0)
        {
            if (!_session.IsRunningAsGuest && data[5] != _tile) Send(); // zwei gleichzeitig: Es gilt, was der Host zuerst wusste
            return;
        }
        _decided = true;
        _tile = data[5];
        _next = 0f;
        _log.Detail($"Katze beim Mitspieler auf Feld {_tile}");
    }

#if DEV
    public void LogState()
    {
        _log.Detail($"Katze: entschieden {_decided}, Feld {_tile}, Plätze {_spawners.Count}");
        foreach (var spawner in _spawners)
            if (spawner != null) _log.Detail($"Katzenplatz {FsmDump.PathOf(spawner.transform)} Feld {RoomSync.TileAt(spawner.transform.position)}, Chance {spawner.SpawnChance}, da {spawner.TargetObject?.activeSelf}");
    }
#endif
}
