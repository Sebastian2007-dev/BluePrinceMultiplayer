using System;
using System.Collections.Generic;
using System.IO;
using Il2Cpp;
using Il2CppHutongGames.PlayMaker;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Gleiche Türschlösser und Sicherheitstüren in beiden Häusern. Wer den Raum zieht, würfelt; spätere Änderungen gelten für
/// beide. Beim anderen würfelt das Spiel nicht: Es täte das erst, wenn der Raum eingeblendet wird, also lange nach der Nachricht.
/// </summary>
internal sealed class LockSync
{
    private const string DoorPrefix = "Door Code";
    private const string LockVariable = "LOCKED", SecurityVariable = "Security";
    private const string RollState = "The Lock Check", Unlocked = "open", SecurityState = "Security Switch", SecurityDoor = "Security Door", SecurityCount = "Security Door Count";
    private static readonly string[] Rolls = { "lock", "1" }; // verschlossen; Flure würfeln an anderer Stelle weiter
    private const float ScanInterval = 0.5f;
    private const float SettleTime = 3f; // vorher würfelt das Spiel noch
    private const float SamePlace = 0.5f;
    private const int EntrySize = 9;
    private const byte LockedBit = 1, SecurityBit = 2;
    private const byte Kind = 30;

    private sealed class Door
    {
        public FsmBool Lock, Security;
        public PlayMakerFSM Fsm;
        public Vector3 Position;
        public bool WantsSecurity; // beim Mitspieler eine Sicherheitstür, hier noch nicht getauscht
        public byte? Known; // zuletzt gemeinsamer Stand
        public byte State => (byte)((Lock.Value ? LockedBit : 0) | (Security?.Value == true ? SecurityBit : 0));
    }

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly RoomSync _rooms;
    private readonly DaySync _day;
    private readonly List<(Room Room, bool Peers, float At)> _new = new();
    private readonly List<Door> _doors = new();
    private readonly List<(Vector3 Position, byte State)> _received = new();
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
        _rooms.RoomBuilt += (room, peers) =>
        {
            _new.Add((room, peers, 0f));
            if (peers && _day.Day != 0 && !_session.IsSolo) StopRolling(room);
        };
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
            if (door.WantsSecurity) MakeSecure(door);
            var state = door.State;
            if (door.Known == null || door.Known == state) continue;
            door.Known = state;
            (changed ??= new()).Add(door);
        }
        if (changed != null) Send(changed);
    }

    private static bool IsDoor(PlayMakerFSM fsm) => fsm.gameObject.name.StartsWith(DoorPrefix, StringComparison.Ordinal);

    private static void StopRolling(Room room)
    {
        foreach (var fsm in room.GetComponentsInChildren<PlayMakerFSM>(true))
        {
            if (!IsDoor(fsm) || Fsms.Target(fsm, RollState, Unlocked) is not { } open) continue;
            foreach (var roll in Rolls) Fsms.Redirect(fsm, RollState, roll, open);
        }
    }

    private void AddDoors(Room room, bool peers)
    {
        var added = new List<Door>();
        foreach (var fsm in room.GetComponentsInChildren<PlayMakerFSM>(true))
        {
            if (!IsDoor(fsm)) continue;
            var locked = fsm.FsmVariables.FindFsmBool(LockVariable);
            if (locked == null) continue;
            var door = new Door { Fsm = fsm, Lock = locked, Security = fsm.FsmVariables.FindFsmBool(SecurityVariable), Position = fsm.transform.position };
            if (!peers) door.Known = door.State;
            foreach (var (position, value) in _received)
                if (Mathf.Abs(position.x - door.Position.x) + Mathf.Abs(position.z - door.Position.z) < SamePlace) Set(door, value); // der letzte Wert gilt
            added.Add(door);
        }
        _doors.AddRange(added);
        if (!peers) Send(added);
    }

    private static void Set(Door door, byte state)
    {
        door.Lock.Value = (state & LockedBit) != 0;
        door.WantsSecurity = (state & SecurityBit) != 0 && door.Security is { Value: false };
        door.Known = door.State;
    }

    /// <summary>Tauscht die Tür gegen die Sicherheitstür, wie das Spiel es nach dem Würfeln täte.</summary>
    private static void MakeSecure(Door door)
    {
        if (!door.Fsm.gameObject.activeInHierarchy || door.Fsm.ActiveStateName is not ("Wait" or "Hover")) return; // der Raum ist ausgeblendet oder noch nicht bereit
        door.WantsSecurity = false;
        var child = door.Fsm.transform.Find(SecurityDoor);
        if (door.Security.Value || child == null || door.Fsm.Fsm.GetState(SecurityState) == null) return;
        door.Fsm.FsmVariables.GetFsmGameObject(SecurityDoor).Value = child.gameObject;
        door.Fsm.FsmVariables.GetFsmInt(SecurityCount).Value = Fsms.Find("Global Manager")?.FsmVariables.GetFsmInt(SecurityCount).Value ?? 0;
        door.Fsm.Fsm.SetState(SecurityState);
        door.Known = door.State;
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
            var state = (byte)(data[i + 8] & (LockedBit | SecurityBit));
            Door match = null;
            foreach (var door in _doors)
                if (door.Fsm != null && Mathf.Abs(door.Position.x - x) + Mathf.Abs(door.Position.z - z) < SamePlace) match = door;
            if (match != null) Set(match, state);
            _received.Add((new Vector3(x, 0f, z), state)); // die Tür entsteht vielleicht erst noch
        }
    }

#if DEV
    public void LogDoors()
    {
        foreach (var door in _doors)
            if (door.Fsm != null) _log.Detail($"Tür Feld {RoomSync.TileAt(door.Position)} {door.Position.ToString()}: verschlossen {door.Lock.Value}, Sicherheit {door.Security?.Value}, Zustand {door.Fsm.ActiveStateName}, gemeinsam {door.Known?.ToString() ?? "?"}");
    }
#endif
}
