using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;
using Il2Cpp;
using Il2CppHutongGames.PlayMaker;
using Il2CppHutongGames.PlayMaker.Actions;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Gleiche Türschlösser und Sicherheitstüren in allen Häusern. Wer den Raum zieht, würfelt; spätere Änderungen gelten für
/// alle. Bei den anderen würfelt das Spiel nicht: Es täte das erst, wenn der Raum eingeblendet wird, also lange nach der Nachricht.
/// Ob eine Tür wirklich abgeschlossen ist, entscheidet das Spiel erst beim ersten Anklicken. Dieses Ergebnis gilt ebenfalls für alle.
/// </summary>
internal sealed class LockSync
{
    private const string DoorPrefix = "Door Code";
    private const string LockVariable = "LOCKED", SecurityVariable = "Security";
    private const string RollState = "The Lock Check", AskLater = "Doors List Add 4", SecurityState = "Security Switch", SecurityDoor = "Security Door", SecurityCount = "Security Door Count";
    private static readonly string[] Rolls = { "lock", "1", "Open Security", "open", "fullopen" }; // "1": Flure würfeln an anderer Stelle weiter
    private const string AlwaysOpen = "Doors List Add 3", GreatHall = "The Great Hall", GreatHallLock = "Lock it up", ClosedExhibit = "Security List Add 2";
    private const string SecuritySignal = "Security Door";
    private const float ScanInterval = 0.5f;
    private const float SettleTime = 3f; // vorher würfelt das Spiel noch
    private const float SamePlace = 0.5f;
    private const int EntrySize = 9;
    private const byte LockedBit = 1, SecurityBit = 2;
    private const byte Kind = 30, VerdictKind = 31;
    private const int MaxName = 40;
    private static readonly Regex Ready = new("^(Wait|Hover)( 2)?$");

    private sealed class Door
    {
        public PlayMakerFSM Fsm;
        // Jedes Mal neu suchen: Die Tür bekommt ihre Variablen aus einer Vorlage, wenn der Raum zum ersten Mal zu sehen ist.
        public FsmBool Lock => Fsm.FsmVariables.FindFsmBool(LockVariable);
        public FsmBool Security => Fsm.FsmVariables.FindFsmBool(SecurityVariable);
        public Vector3 Position;
        public bool WantsSecurity; // beim Mitspieler eine Sicherheitstür, hier noch nicht getauscht
        public byte? Known; // zuletzt gemeinsamer Stand
        public byte State => (byte)((Lock?.Value == true ? LockedBit : 0) | (Security?.Value == true ? SecurityBit : 0));
    }

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly RoomSync _rooms;
    private readonly DaySync _day;
    private readonly List<(Room Room, bool Peers, float At)> _new = new();
    private readonly List<Door> _doors = new();
    private readonly List<(Vector3 Position, byte State)> _received = new();
    private readonly Dictionary<string, bool> _verdicts = new(); // Türen, die schon jemand angeklickt hat
    private static LockSync _active;
    private float _nextScan;
    private bool _inEstate;

    public LockSync(SteamSession session, RoomSync rooms, DaySync day, HarmonyLib.Harmony harmony, MelonLogger.Instance log)
    {
        _active = this;
        _session = session;
        _rooms = rooms;
        _day = day;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        _rooms.PeerEntered += SendAll;
        _rooms.RoomBuilt += (room, peers) =>
        {
            _new.Add((room, peers, 0f));
            if (!peers || _day.Day == 0 || _session.IsSolo) return;
            foreach (var fsm in room.GetComponentsInChildren<PlayMakerFSM>(true)) StopRolling(fsm, room);
        };
        try
        {
            harmony.Patch(AccessTools.Method(typeof(IsDoorLockedAction), nameof(IsDoorLockedAction.OnEnter)),
                postfix: new HarmonyMethod(typeof(LockSync).GetMethod(nameof(OnRolled), BindingFlags.NonPublic | BindingFlags.Static)));
        }
        catch (Exception e) { _log.Fault($"Türschlösser können nicht abgeglichen werden: {e.Message}"); }
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _new.Clear();
        _doors.Clear();
        _received.Clear();
        _verdicts.Clear();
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

    /// <summary>
    /// Das Spiel erkennt besondere Räume am zuletzt gezogenen Plan. Beim Mitspieler ist das oft ein anderer, deshalb entscheidet hier der Raum selbst:
    /// Flure sind immer offen, in der Great Hall ist fast alles verschlossen, in der Closed Exhibit sind alle Türen gesichert.
    /// </summary>
    private static void StopRolling(PlayMakerFSM fsm, Room room)
    {
        if (!IsDoor(fsm) || Fsms.Target(fsm, RollState, "lock") == null) return;
        var name = room.gameObject.name.ToUpperInvariant();
        var special = name.StartsWith("CORRIDOR") || name.StartsWith("CORRIYARD") ? AlwaysOpen
            : name.StartsWith("GREAT HALL") ? GreatHall
            : name.StartsWith("CLOSED EXHIBIT") ? ClosedExhibit : null;
        Fsms.Redirect(fsm, GreatHallLock, SecuritySignal, AlwaysOpen); // Sicherheitstüren würfelt nur, wer den Raum zieht
        foreach (var roll in Rolls)
            if (special != null) Fsms.Redirect(fsm, RollState, roll, special);
            else if (roll != "fullopen") Fsms.Redirect(fsm, RollState, roll, AskLater);
    }

    /// <summary>Eine Tür prüft, ob sie verschlossen sein soll. Beim Aufstellen war ihre Vorlage vielleicht noch nicht geladen.</summary>
    public void Rolling(Fsm fsm, FsmState state)
    {
        if (state.Name != RollState || _session.IsSolo || fsm.FsmComponent is not { } door || !IsDoor(door)) return;
        for (var parent = door.transform.parent; parent != null; parent = parent.parent)
        {
            if (parent.GetComponent<Room>() is not { } room) continue;
            if (_rooms.IsPeers(room)) StopRolling(door, room);
            return;
        }
    }

    /// <summary>Das Spiel hat beim Anklicken einer Tür entschieden, ob sie verschlossen ist.</summary>
    private static void OnRolled(IsDoorLockedAction __instance)
    {
        try { _active?.Rolled(__instance); }
        catch (Exception e) { _active?._log.Unusual($"Türschloss: {e.Message}"); }
    }

    private void Rolled(IsDoorLockedAction action)
    {
        if (!_inEstate || _day.Day == 0 || _session.IsSolo || action.storeResult is not { } result) return;
        var engine = action.Fsm.GetOwnerDefaultTarget(action.targetDoor);
        if (engine == null) return;
        var name = engine.name;
        if (_verdicts.TryGetValue(name, out var locked)) result.Value = locked;
        else
        {
            _verdicts[name] = locked = result.Value;
            SendVerdict(name, locked);
        }
        _log.Detail($"Tür {name}: {(locked ? "verschlossen" : "offen")}");
    }

    private void SendVerdict(string name, bool locked)
    {
        if (!_session.IsLinked) return;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(VerdictKind);
        writer.Write(_day.Day);
        writer.Write(locked);
        writer.Write(name);
        _session.SendGameMessage(stream.ToArray());
    }

    private void OnVerdict(byte[] data)
    {
        if (data.Length is < 7 or > 7 + MaxName) return;
        using var reader = new BinaryReader(new MemoryStream(data));
        reader.ReadByte();
        if (reader.ReadInt32() != _day.Day) return;
        var locked = reader.ReadBoolean();
        string name;
        try { name = reader.ReadString(); }
        catch (Exception) { return; }
        if (_session.Sender == 0 || !_verdicts.TryGetValue(name, out var known)) _verdicts[name] = locked;
        else if (!_session.IsRunningAsGuest && known != locked) SendVerdict(name, known); // zwei gleichzeitig: Es gilt, was der Host zuerst wusste
    }

    private void AddDoors(Room room, bool peers)
    {
        var added = new List<Door>();
        foreach (var fsm in room.GetComponentsInChildren<PlayMakerFSM>(true))
        {
            if (!IsDoor(fsm)) continue;
            if (fsm.FsmVariables.FindFsmBool(LockVariable) == null) continue;
            var door = new Door { Fsm = fsm, Position = fsm.transform.position };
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
        if (door.Lock is { } locked) locked.Value = (state & LockedBit) != 0;
        door.WantsSecurity = (state & SecurityBit) != 0 && door.Security is { Value: false };
        door.Known = door.State;
    }

    /// <summary>Tauscht die Tür gegen die Sicherheitstür, wie das Spiel es nach dem Würfeln täte.</summary>
    private static void MakeSecure(Door door)
    {
        if (!door.Fsm.gameObject.activeInHierarchy || !Ready.IsMatch(door.Fsm.ActiveStateName ?? "")) return; // der Raum ist ausgeblendet oder noch nicht bereit
        door.WantsSecurity = false;
        var child = door.Fsm.transform.Find(SecurityDoor);
        if (door.Security.Value || child == null || door.Fsm.Fsm.GetState(SecurityState) == null) return;
        door.Fsm.FsmVariables.GetFsmGameObject(SecurityDoor).Value = child.gameObject;
        door.Fsm.FsmVariables.GetFsmInt(SecurityCount).Value = Fsms.Find("Global Manager")?.FsmVariables.GetFsmInt(SecurityCount).Value ?? 0;
        door.Fsm.Fsm.SetState(SecurityState);
        door.Known = door.State;
    }

    private void SendAll()
    {
        Send(_doors);
        foreach (var (name, locked) in _verdicts) SendVerdict(name, locked);
    }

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
        if (data[0] is not (Kind or VerdictKind) || !_inEstate || _session.IsSolo || _day.Day == 0) return;
        if (data[0] == VerdictKind) { OnVerdict(data); return; }
        if (data.Length < 5 || (data.Length - 5) % EntrySize != 0 || BitConverter.ToInt32(data, 1) != _day.Day) return;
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
            if (door.Fsm != null) _log.Detail($"Tür Feld {RoomSync.TileAt(door.Position)} {door.Position.ToString()}: verschlossen {door.Lock.Value}/{door.Fsm.FsmVariables.FindFsmBool(LockVariable)?.Value}, sichtbar {door.Fsm.gameObject.activeInHierarchy}, Vorlage {door.Fsm.UsesTemplate}, Sicherheit {door.Security?.Value}, Zustand {door.Fsm.ActiveStateName}, gemeinsam {door.Known?.ToString() ?? "?"}");
    }
#endif
}
