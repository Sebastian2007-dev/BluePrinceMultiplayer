using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Il2Cpp;
using Il2CppHutongGames.PlayMaker;
using Il2CppHutongGames.PlayMaker.Actions;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Was sich unter der Erde bewegt, solange jemand eine Taste hält: die Lore und die Schiebeblöcke im Basement. Dazu die
/// Hebebühnen und die drehbare Brücke im Gear Room. Klicks allein (WorldSync) reichen dafür nicht, es zählt die Stellung.
/// </summary>
internal sealed class Movers
{
    private const byte Kind = 74;
    private enum Part : byte { Track = 1, OnBridge = 2 }

    private const string Root = "UNDERGROUND", Track = "Track Positon", MovesUp = "Holdin Up", Persistent = "Global Persitent Manager"; // Schreibfehler stammen aus dem Spiel
    private const string Basement = "Basement/_CULLABLE - basement/_GAMEPLAY/Pullers and Lifters/";
    private const string Gears = "Gear Room/_CULLABLE - gear room/_GAMEPLAY/";
    private const float SendInterval = 0.08f, Heartbeat = 0.5f, Lost = 2f, SlowInterval = 0.25f;
    private const float Settles = 6f; // so lange nach dem Einschalten eines Bereichs setzt das Spiel selbst noch Stellungen

    private sealed class Mover
    {
        public string Path;
        public float Shown, Target, NextSend, LastSent, PeerAt, ActiveSince = -1f;
        public bool Mine, HasTarget;
        public int Holder = -1; // Platz des Mitspielers, der es gerade hält
        public Collider Blocked;
        public PlayMakerFSM Fsm => Fsms.Find(Root, Path);
    }

    private readonly Mover[] _movers =
    {
        new() { Path = "Rail Joint/_CULLABLE - railjoint/_GAMEPLAY/MineCart/PULLER OBJECT/Clicker/Cam Move" },
        new() { Path = Basement + "PULLER A - FIRST/PULLER OBJECT/Clicker/Cam Move" },
        new() { Path = Basement + "PULLER B - DINSTANCE/PULLER OBJECT/Clicker/Cam Move - \u0010Puller B" },
        new() { Path = Basement + "PULLER B - FINAL BRIDGE/PULLER OBJECT/Clicker/Cam Move - Final Bridge" },
        new() { Path = Basement + "LIFTER - DISTANCE/PULLER OBJECT/Clicker/Cam Move - Lifter 1" },
        new() { Path = Basement + "LIFTER - 2/PULLER OBJECT/Clicker/Cam Move - Lifter 2" },
    };
    private static readonly (string Path, string Flag)[] Lifts =
    {
        (Basement + "LIFTER - DISTANCE/PULLER OBJECT/Lifter/LIFT CODE", "LIFTER A - up"), (Basement + "LIFTER - 2/PULLER OBJECT/Lifter/LIFT CODE", "LIFTER B - up"),
    };
    private static readonly string[] Panels =
    {
        "Gear Panel A/GameObject/MASTER GEAR FULL", "Gear Panel A (3)/GameObject/MASTER GEAR FULL", "Gear Panel A (4)/GameObject/MASTER GEAR FULL",
        "Gear Panel B (1)/Gear Panel Lever", "Gear Panel B - cut/Gear Panel Lever",
    };

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly DaySync _day;
    private readonly PlayerSync _players;
    private bool _inEstate;
    private float _nextSlow;

    public Movers(SteamSession session, RoomSync rooms, DaySync day, PlayerSync players, MelonLogger.Instance log)
    {
        _session = session;
        _day = day;
        _players = players;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        _session.Left += player =>
        {
            foreach (var mover in _movers) if (mover.Holder == player.Slot) LetGo(mover);
            _peersOnBridge[player.Slot] = false;
        };
        rooms.PeerEntered += () => { if (_onBridge) SendBridge(); };
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        foreach (var mover in _movers)
        {
            mover.Mine = mover.HasTarget = false;
            mover.Holder = -1;
            mover.ActiveSince = -1f;
            mover.Blocked = null;
        }
        _onBridge = false;
        Array.Clear(_peersOnBridge, 0, _peersOnBridge.Length);
        _blocked.Clear();
        _bridgeMoved = _bridgeActive = _noticeUntil = 0f;
        _bridgeWasActive = false;
    }

    /// <summary>Schiebt der eigene Spieler gerade etwas? Er fährt dann mit.</summary>
    public bool IsMoving { get; private set; }

    public string Notice
    {
        get
        {
            if (Time.realtimeSinceStartup >= _noticeUntil) return "";
            var names = _session.Others.Where(player => _peersOnBridge[player.Slot]).Select(player => player.Name).ToList();
            return names.Count == 0 ? "" : $"{SteamSession.List(names)} {(names.Count == 1 ? "is" : "are")} standing on the bridge. It can't move right now.";
        }
    }

    public void Update()
    {
        if (!_inEstate || _day.Day == 0 || _session.IsSolo || !RoomBuilder.IsDayRunning) return;
        var now = Time.realtimeSinceStartup;
        IsMoving = false;
        for (var i = 0; i < _movers.Length; i++) Update(i, _movers[i], now);
        WatchClicks(now);
        if (now < _nextSlow) return;
        _nextSlow = now + SlowInterval;
        UpdateLifts();
        UpdateBridge(now);
    }

    // ---- Lore und Schiebeblöcke

    private void Update(int index, Mover mover, float now)
    {
        if (mover.Fsm is not { } fsm || !fsm.gameObject.activeInHierarchy || fsm.FsmVariables.FindFsmFloat(Track) is not { } track)
        {
            mover.ActiveSince = -1f;
            if (mover.Mine) { mover.Mine = false; Send(index, mover.LastSent, false); }
            return;
        }
        if (mover.ActiveSince < 0f) mover.ActiveSince = now;
        if (mover.Holder >= 0 && now - mover.PeerAt > Lost) LetGo(mover);

        // Alles außer Ruhe: Kamerafahrt, warten auf eine Taste, schieben und nachsehen, ob etwas im Weg steht.
        var mine = mover.Holder < 0 && fsm.ActiveStateName is not (null or "" or "State 1" or "State 2" or "State 5");
        if (mine) IsMoving = true;
        if (mine || mover.Mine)
        {
            var value = track.Value;
            var due = now >= mover.NextSend && (Mathf.Abs(value - mover.LastSent) > 0.0001f || now >= mover.NextSend + Heartbeat);
            if (mine != mover.Mine || due)
            {
                mover.NextSend = now + SendInterval;
                mover.LastSent = value;
                Send(index, value, mine);
            }
            mover.Mine = mine;
            mover.HasTarget = false;
            return;
        }
        if (!mover.HasTarget) return;
        var settled = now - mover.ActiveSince > Settles && mover.Holder < 0 && Mathf.Abs(mover.Shown - mover.Target) < 0.0002f;
        if (settled) { mover.HasTarget = false; Apply(fsm, MovesUp, track, mover.Target); return; }
        mover.Shown = now - mover.ActiveSince < 1f ? mover.Target : Mathf.Lerp(mover.Shown, mover.Target, 1f - Mathf.Exp(-12f * Time.unscaledDeltaTime));
        Apply(fsm, MovesUp, track, mover.Shown);
    }

    /// <summary>Setzt eine Stellung so, wie das Spiel es in diesem Zustand selbst tut.</summary>
    public static void Apply(PlayMakerFSM fsm, string state, FsmFloat variable, float value)
    {
        variable.Value = value;
        foreach (var action in fsm.Fsm.GetState(state)?.Actions ?? new(0))
        {
            if (action?.TryCast<SetProperty>()?.targetProperty is not { } property || property.FloatParameter?.Name != variable.Name) continue;
            property.SetValue();
        }
    }

    private static void LetGo(Mover mover)
    {
        mover.Holder = -1;
        if (mover.Blocked != null) mover.Blocked.enabled = true;
        mover.Blocked = null;
    }

    private void Send(int index, float value, bool holds)
    {
        if (!_session.IsLinked) return;
        using var stream = Message(Part.Track, out var writer);
        writer.Write((byte)index);
        writer.Write(value);
        writer.Write(holds);
        _session.SendGameMessage(stream.ToArray());
    }

    private MemoryStream Message(Part part, out BinaryWriter writer)
    {
        var stream = new MemoryStream();
        writer = new BinaryWriter(stream);
        writer.Write(Kind);
        writer.Write(_day.Day);
        writer.Write((byte)part);
        return stream;
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] != Kind || data.Length < 7 || !_inEstate || _session.IsSolo || _day.Day == 0 || BitConverter.ToInt32(data, 1) != _day.Day) return;
        switch ((Part)data[5])
        {
            case Part.Track when data.Length == 12 && data[6] < _movers.Length:
                var mover = _movers[data[6]];
                var value = BitConverter.ToSingle(data, 7);
                if (!float.IsFinite(value) || value is < -0.5f or > 1.5f) return;
                // Mehrere zugleich: Wer den niedrigeren Platz hat, behält es. Der andere lässt los, seine letzte Stellung zählt nicht.
                var from = _session.Sender;
                if (mover.Mine && _session.OwnSlot < from || mover.Holder >= 0 && (mover.Holder < from || data[11] == 0 && mover.Holder != from)) return;
                if (!mover.HasTarget) mover.Shown = mover.Fsm?.FsmVariables.FindFsmFloat(Track)?.Value ?? value;
                mover.Target = value;
                mover.HasTarget = true;
                mover.PeerAt = Time.realtimeSinceStartup;
                if (data[11] == 0) LetGo(mover);
                else if (mover.Holder != from)
                {
                    var taken = mover.Holder >= 0;
                    mover.Holder = from;
                    if (!taken && mover.Fsm?.transform.parent.GetComponent<Collider>() is { enabled: true } handle && handle != null)
                    {
                        handle.enabled = false; // solange er schiebt, kann man es ihm nicht aus der Hand nehmen
                        mover.Blocked = handle;
                    }
                }
                break;
            case Part.OnBridge:
                _peersOnBridge[_session.Sender] = data[6] != 0;
                break;
        }
    }

    // ---- Hebebühnen

    /// <summary>Während sie fährt, nimmt eine Bühne kein Signal an. Sobald sie wieder wartet, holt sie den gemeinsamen Stand nach.</summary>
    private static void UpdateLifts()
    {
        if (Fsms.Find(Persistent)?.FsmVariables is not { } saved) return;
        foreach (var (path, flag) in Lifts)
        {
            if (Fsms.Find(Root, path) is not { } lift || !lift.gameObject.activeInHierarchy || saved.FindFsmBool(flag) is not { } up) continue;
            if (lift.ActiveStateName == "Down Wait" && up.Value) lift.SendEvent("Event 2");
            else if (lift.ActiveStateName == "Up Wait" && !up.Value) lift.SendEvent("Event 1");
        }
    }

    // ---- Die Brücke im Gear Room

    private bool _onBridge, _bridgeWasActive;
    private readonly bool[] _peersOnBridge = new bool[Net.Router.Slots]; // je Platz
    private float _bridgeMoved, _bridgeActive, _noticeUntil, _knownTurn;
    private bool _knownUp;
    private readonly List<(PlayMakerFSM Fsm, FsmState State, Il2CppReferenceArray<FsmTransition> Transitions)> _blocked = new();

    private const float TurnSeconds = 5f, Reach = 2.5f, Raised = 6.85f;

    private void UpdateBridge(float now)
    {
        var bridge = Fsms.Find(Root, Gears + "GEARS");
        var active = bridge != null && bridge.gameObject.activeInHierarchy;
        if (active && !_bridgeWasActive) _bridgeActive = now;
        _bridgeWasActive = active;
        var on = active && _session.IsLinked && _players.Player != null && Stands(_players.OwnPosition, bridge.transform);
        if (on != _onBridge)
        {
            _onBridge = on;
            SendBridge();
        }
        if (!active) { if (_blocked.Count > 0) Unblock(); return; }

        if (!WorldSync.Watched.ContainsKey(bridge.Fsm.Pointer)) WorldSync.Watched[bridge.Fsm.Pointer] = _ => _bridgeMoved = Time.realtimeSinceStartup;
        if (Array.IndexOf(_peersOnBridge, true) >= 0) Block(); else if (_blocked.Count > 0) Unblock();
        Correct(bridge, now);
    }

    /// <summary>Steht jemand mit diesen Füßen auf dem Objekt oder etwas, das daran hängt?</summary>
    public static bool Stands(Vector3 feet, Transform bridge)
    {
        foreach (var hit in Physics.RaycastAll(feet + Vector3.up, Vector3.down, Reach, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            if (hit.transform.IsChildOf(bridge)) return true;
        return false;
    }

    /// <summary>Steht ein anderer auf der Brücke, bewegt sie sich nicht: Er fiele herunter oder stünde plötzlich in der Luft.</summary>
    private void Block()
    {
        if (_blocked.Count > 0) return;
        foreach (var panel in Panels)
        {
            if (Fsms.Find(Root, Gears + "Gear Room Panels/" + panel) is not { } fsm) continue;
            foreach (var state in fsm.FsmStates)
            {
                if (state.Transitions == null || !state.Transitions.Any(way => way.EventName == "click")) continue;
                _blocked.Add((fsm, state, state.Transitions));
                state.Transitions = new Il2CppReferenceArray<FsmTransition>(state.Transitions.Where(way => way.EventName != "click").ToArray());
            }
        }
    }

    private void Unblock()
    {
        foreach (var (_, state, transitions) in _blocked) state.Transitions = transitions;
        _blocked.Clear();
    }

    private void WatchClicks(float now)
    {
        if (_blocked.Count == 0 || !Input.GetMouseButtonDown(0)) return;
        foreach (var (fsm, state, _) in _blocked)
            if (fsm != null && fsm.ActiveStateName == state.Name && state.Name.StartsWith("Hover")) _noticeUntil = now + 4f;
    }

    /// <summary>
    /// Jeder Klick dreht die Brücke um 45 Grad weiter, gerechnet ab der Stellung im selben Moment. Klicken zwei zugleich oder
    /// fehlt einem ein Klick, stünde sie verschieden. Kommt sie zur Ruhe, gilt deshalb der gemeinsame Stand.
    /// </summary>
    private void Correct(PlayMakerFSM bridge, float now)
    {
        if (Fsms.Find(Persistent)?.FsmVariables is not { } saved || saved.FindFsmFloat("GEAR ROTATE") is not { } turn || saved.FindFsmBool("GEAR UP") is not { } up) return;
        if (!Mathf.Approximately(turn.Value, _knownTurn) || up.Value != _knownUp)
        {
            _knownTurn = turn.Value;
            _knownUp = up.Value;
            _bridgeMoved = Mathf.Max(_bridgeMoved, now - 1f);
        }
        if (now - _bridgeMoved < TurnSeconds || now - _bridgeActive < 2f || !_session.IsLinked) return;
        var target = Mathf.Round(turn.Value / 45f) * 45f;
        var place = bridge.transform;
        var height = up.Value ? Raised : 0f;
        var turned = Mathf.Abs(Mathf.DeltaAngle(place.eulerAngles.y, target)) > 0.5f;
        var lifted = Mathf.Abs(place.localPosition.y - height) > 0.05f;
        if (!turned && !lifted) return;
        _log.Detail($"Brücke im Gear Room angeglichen: {place.eulerAngles.y:0} -> {target:0}, Höhe {place.localPosition.y:0.0} -> {height:0.0}");
        place.rotation = Quaternion.Euler(0f, target, 0f);
        place.localPosition = new Vector3(place.localPosition.x, height, place.localPosition.z);
        if (bridge.FsmVariables.FindFsmBool("UP") is { } raised) raised.Value = up.Value;
        _bridgeMoved = now;
        // Die Wände an den Rändern stehen nur dort, wo die Brücke nicht anschließt.
        if (Fsms.Find(Root, Gears + "8 COlliders/Collider S")?.transform.parent is not { } walls) return;
        walls.gameObject.SetActive(true);
        for (var i = 0; i < walls.childCount; i++)
        {
            walls.GetChild(i).gameObject.SetActive(true);
            walls.GetChild(i).GetComponent<PlayMakerFSM>()?.SendEvent("Update");
        }
    }

    private void SendBridge()
    {
        if (!_session.IsLinked) return;
        using var stream = Message(Part.OnBridge, out var writer);
        writer.Write(_onBridge);
        _session.SendGameMessage(stream.ToArray());
    }

#if DEV
    public void LogState()
    {
        foreach (var mover in _movers)
            _log.Detail($"Schieber {mover.Path[(mover.Path.LastIndexOf('/') + 1)..]}: '{mover.Fsm?.ActiveStateName}' {mover.Fsm?.FsmVariables.FindFsmFloat(Track)?.Value:0.0000} bei {mover.Fsm?.transform.position.ToString("0.00")}, sichtbar {mover.Fsm?.gameObject.activeInHierarchy}, Mitspieler {mover.Holder} Ziel {mover.HasTarget} {mover.Target:0.0000}");
        foreach (var (path, flag) in Lifts) _log.Detail($"Bühne {flag}: '{Fsms.Find(Root, path)?.ActiveStateName}' {Fsms.Find(Persistent)?.FsmVariables.FindFsmBool(flag)?.Value}");
        var bridge = Fsms.Find(Root, Gears + "GEARS");
        _log.Detail($"Brücke: '{bridge?.ActiveStateName}' {bridge?.transform.eulerAngles.y:0.0} Höhe {bridge?.transform.localPosition.y:0.00}, gespeichert {Fsms.Find(Persistent)?.FsmVariables.FindFsmFloat("GEAR ROTATE")?.Value} {Fsms.Find(Persistent)?.FsmVariables.FindFsmBool("GEAR UP")?.Value}, darauf {_onBridge}/{string.Join(",", _peersOnBridge)}, gesperrt {_blocked.Count}, Hinweis '{Notice}'");
    }
#endif
}
