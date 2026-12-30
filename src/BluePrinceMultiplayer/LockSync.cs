using System;
using System.Collections.Generic;
using System.IO;
using Il2Cpp;
using Il2CppHutongGames.PlayMaker;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>Gleiche Türschlösser in beiden Häusern. Wer den Raum zieht, würfelt; spätere Änderungen gelten für beide.</summary>
internal sealed class LockSync
{
    private const string DoorPrefix = "Door Code";
    private const string LockVariable = "LOCKED";
    private const float ScanInterval = 0.5f;
    private const float SettleTime = 3f; // vorher würfelt das Spiel noch
    private const float SamePlace = 0.5f;
    private const int EntrySize = 9;
    private const byte Kind = 30;

    private sealed class Door
    {
        public FsmBool Lock;
        public PlayMakerFSM Fsm;
        public Vector3 Position;
        public bool? Known; // zuletzt gemeinsamer Stand
    }

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly RoomSync _rooms;
    private readonly DaySync _day;
    private readonly List<(Room Room, bool Peers, float At)> _new = new();
    private readonly List<Door> _doors = new();
    private readonly List<(Vector3 Position, bool Locked)> _received = new();
    private float _nextScan;
    private bool _inEstate;

    public LockSync(SteamSession session, RoomSync rooms, DaySync day, MelonLogger.Instance log)
    {
        _session = session;
        _rooms = rooms;
        _day = day;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        _rooms.PeerEntered += SendAll;
        _rooms.RoomBuilt += (room, peers) => _new.Add((room, peers, 0f));
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _new.Clear();
        _doors.Clear();
        _received.Clear();
    }

    public void Update()
    {
        var now = Time.realtimeSinceStartup;
        if (!_inEstate || _day.Day == 0 || now < _nextScan || !RoomBuilder.IsDayRunning) return;
        _nextScan = now + ScanInterval;
        for (var i = _new.Count - 1; i >= 0; i--)
        {
            var (room, peers, at) = _new[i];
            if (at == 0f) _new[i] = (room, peers, now + SettleTime);
            else if (now >= at)
            {
                _new.RemoveAt(i);
                if (room != null) AddDoors(room, peers);
            }
        }

        List<Door> changed = null;
        for (var i = _doors.Count - 1; i >= 0; i--)
        {
            var door = _doors[i];
            if (door.Fsm == null) { _doors.RemoveAt(i); continue; }
            var locked = door.Lock.Value;
            if (door.Known == null || door.Known == locked) continue;
            door.Known = locked;
            (changed ??= new()).Add(door);
        }
        if (changed != null) Send(changed);
    }

    private void AddDoors(Room room, bool peers)
    {
        var added = new List<Door>();
        foreach (var fsm in room.GetComponentsInChildren<PlayMakerFSM>(true))
        {
            if (!fsm.gameObject.name.StartsWith(DoorPrefix, StringComparison.Ordinal)) continue;
            var locked = fsm.FsmVariables.FindFsmBool(LockVariable);
            if (locked == null) continue;
            var door = new Door { Fsm = fsm, Lock = locked, Position = fsm.transform.position };
            if (!peers) door.Known = locked.Value;
            foreach (var (position, value) in _received)
                if (Mathf.Abs(position.x - door.Position.x) + Mathf.Abs(position.z - door.Position.z) < SamePlace) Set(door, value); // der letzte Wert gilt
            added.Add(door);
        }
        _doors.AddRange(added);
        if (!peers) Send(added);
    }

    private static void Set(Door door, bool locked)
    {
        door.Lock.Value = locked;
        door.Known = locked;
    }

    private void SendAll() => Send(_doors);

    private void Send(List<Door> doors)
    {
        if (!_session.IsLinked || doors.Count == 0) return;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(Kind);
        writer.Write(_day.Day);
        foreach (var door in doors)
        {
            if (door.Known == null) continue;
            writer.Write(door.Position.x);
            writer.Write(door.Position.z);
            writer.Write(door.Known.Value);
        }
        if (stream.Length > 5) _session.SendGameMessage(stream.ToArray());
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] != Kind) return;
        if (!_inEstate || _session.IsSolo || _day.Day == 0 || data.Length < 5 || (data.Length - 5) % EntrySize != 0 || BitConverter.ToInt32(data, 1) != _day.Day) return;
        for (var i = 5; i < data.Length; i += EntrySize)
        {
            float x = BitConverter.ToSingle(data, i), z = BitConverter.ToSingle(data, i + 4);
            var locked = data[i + 8] != 0;
            Door match = null;
            foreach (var door in _doors)
                if (door.Fsm != null && Mathf.Abs(door.Position.x - x) + Mathf.Abs(door.Position.z - z) < SamePlace) match = door;
            if (match != null) Set(match, locked);
            _received.Add((new Vector3(x, 0f, z), locked)); // die Tür entsteht vielleicht erst noch
        }
    }

#if DEV
    public void LogDoors()
    {
        foreach (var door in _doors)
            if (door.Fsm != null) _log.Detail($"Tür Feld {RoomSync.TileAt(door.Position)} {door.Position.ToString()}: verschlossen {door.Lock.Value}, gemeinsam {door.Known?.ToString() ?? "?"}");
    }
#endif
}
