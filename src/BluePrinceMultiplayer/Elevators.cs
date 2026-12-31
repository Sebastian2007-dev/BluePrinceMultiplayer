using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppHutongGames.PlayMaker;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Der Aufzug der Foundation und die Alarmanlage der Closed Exhibit. Steht der andere mit auf dem Aufzug, fahren beide.
/// Sonst folgt der eigene Aufzug, sobald man weit genug weg ist: Das Spiel verschiebt dabei den ganzen Raum.
/// </summary>
internal sealed class Elevators
{
    private const byte Kind = 77;
    private enum Part : byte { Down = 1, Up = 2, Alarm = 3 }

    private const string Platform = "_GAMEPLAY/Northside Secret/L1 Elevator", Handle = Platform + "/L1 Lever.001/Handle/Handle Collider", Alarm = "_GAMEPLAY/ALARM SYSTEM";
    private const string Descends = "State 8", Ascends = "State 9", AlarmWaits = "State 1", AlarmRings = "State 2";
    private const float Interval = 0.2f, FarAway = 15f, AboardSeconds = 2f, Surface = -4f;

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly DaySync _day;
    private readonly PlayerSync _players;
    private bool _inEstate, _replaying;
    private float _next, _asked;
    private PlayMakerFSM _lever;
    private Part? _wanted;
    private readonly List<(PlayMakerFSM Fsm, int Tile)> _alarms = new();
    private readonly HashSet<int> _ringing = new();
    private readonly List<FsmStateAction> _muted = new();

    public Elevators(SteamSession session, RoomSync rooms, DaySync day, PlayerSync players, MelonLogger.Instance log)
    {
        _session = session;
        _day = day;
        _players = players;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        rooms.RoomBuilt += (room, _) =>
        {
            if (room.transform.Find(Handle) is { } handle) _lever = handle.GetComponent<PlayMakerFSM>();
            if (room.transform.Find(Alarm) is { } alarm && alarm.GetComponent<PlayMakerFSM>() is { } fsm) _alarms.Add((fsm, RoomSync.TileAt(room.transform.position)));
        };
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _lever = null;
        _wanted = null;
        _alarms.Clear();
        _ringing.Clear();
        _muted.Clear();
    }

    public void Update()
    {
        var now = Time.realtimeSinceStartup;
        if (!_inEstate || _day.Day == 0 || _session.IsSolo || now < _next || !RoomBuilder.IsDayRunning) return;
        _next = now + Interval;
        Watch(_lever, state =>
        {
            if (state is not (Descends or Ascends) || _replaying) return;
            _wanted = null;
            Send(state == Descends ? Part.Down : Part.Up);
        });
        foreach (var (fsm, tile) in _alarms)
        {
            if (fsm == null) continue;
            Watch(fsm, state => { if (state == AlarmRings && !_replaying) Send(Part.Alarm, (byte)tile); });
            if (!_ringing.Contains(tile) || !fsm.gameObject.activeInHierarchy || fsm.ActiveStateName != AlarmWaits) continue;
            _ringing.Remove(tile);
            Replay(fsm, AlarmRings);
            _log.Detail($"Alarm vom Mitspieler auf Feld {tile}.");
        }
        if (_wanted is { } ride && _lever != null) Follow(ride, now);
        else if (_muted.Count > 0 && _lever?.ActiveStateName == "State 1")
        {
            foreach (var action in _muted) action.Enabled = true;
            _muted.Clear();
        }
    }

    private static void Watch(PlayMakerFSM fsm, Action<string> entered)
    {
        if (fsm != null && !WorldSync.Watched.ContainsKey(fsm.Fsm.Pointer)) WorldSync.Watched[fsm.Fsm.Pointer] = entered;
    }

    private void Replay(PlayMakerFSM fsm, string state)
    {
        _replaying = true;
        try { fsm.Fsm.SetState(state); }
        finally { _replaying = false; }
    }

    private void Follow(Part ride, float now)
    {
        var state = _lever.ActiveStateName;
        if (!_lever.gameObject.activeInHierarchy || string.IsNullOrEmpty(state)) return;
        var down = ride == Part.Down;
        if (state is not ("State 1" or "State 3" or "State 4" or "State 2" or "State 5")) return; // fährt noch
        if (down == state is "State 2" or "State 5") { _wanted = null; return; }

        if (now - _asked < AboardSeconds && _players.Player != null && IsAboard(_lever))
        {
            _wanted = null;
            _log.Detail($"Fährt mit dem Mitspieler {(down ? "hinunter" : "hinauf")}.");
            Replay(_lever, down ? Descends : Ascends);
            return;
        }
        if (Vector3.Distance(_players.OwnPosition, _lever.transform.position) < FarAway) return;
        if (down) _lever.SendEvent("Event 1");
        else
        {
            if (_players.OwnPosition.y < Surface) return; // unten würde das Spiel den Keller ausblenden, in dem man steht
            foreach (var name in new[] { "State 11", "State 10" })
                foreach (var action in _lever.Fsm.GetState(name).Actions)
                {
                    var type = action?.GetIl2CppType().Name;
                    if (type is not ("SetParent" or "TrackSetLevelAction") && !(type == "SendEvent" && action.Cast<Il2CppHutongGames.PlayMaker.Actions.SendEvent>().sendEvent?.Name == "QuickUnfreezeFoundation") || !action.Enabled) continue;
                    action.Enabled = false;
                    _muted.Add(action);
                }
            Replay(_lever, "Elevator Going Up");
        }
        _wanted = null;
        _log.Detail($"Aufzug der Foundation fährt ohne eigenen Spieler {(down ? "hinunter" : "hinauf")}.");
    }

    private bool IsAboard(PlayMakerFSM lever) => Movers.Stands(_players.OwnPosition, lever.transform.parent.parent.parent);

    private void Send(Part part, byte tile = 0)
    {
        if (!_session.IsLinked) return;
        var message = new byte[7];
        message[0] = Kind;
        BitConverter.TryWriteBytes(new Span<byte>(message, 1, 4), _day.Day);
        (message[5], message[6]) = ((byte)part, tile);
        _session.SendGameMessage(message);
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] != Kind || data.Length != 7 || !_inEstate || _session.IsSolo || _day.Day == 0 || BitConverter.ToInt32(data, 1) != _day.Day) return;
        switch ((Part)data[5])
        {
            case Part.Alarm:
                _ringing.Add(data[6]);
                break;
            case Part.Down or Part.Up:
                _wanted = (Part)data[5];
                _asked = Time.realtimeSinceStartup;
                break;
        }
    }

#if DEV
    public void LogState() => _log.Detail($"Aufzug der Foundation: '{_lever?.ActiveStateName}' bei {_lever?.transform.position.ToString("0.0")}, gewünscht {_wanted}, drauf {(_lever != null && IsAboard(_lever))}; Alarmanlagen {_alarms.Count}, wartend {_ringing.Count}");
#endif
}
