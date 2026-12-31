using System;
using System.Collections.Generic;
using System.IO;
using Il2Cpp;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Wasserstände von Brunnen, Reservoir, Aquarium, Pool, Küche und Greenhouse samt der drei Tanks im Pump Room. Es rechnet nur,
/// wer die Hebel bedient; der andere bekommt die fertigen Stände. Danach verteilt das Spiel sie selbst an Räume und Gelände.
/// </summary>
internal sealed class WaterSync
{
    private const byte Kind = 67;
    private const float Interval = 0.3f;
    private const string Pump = "__SYSTEM/The Pump", Persistent = "Global Persitent Manager", PlacedPump = "Pump System";
    public const string PumpSystem = "PUMP ROOM system";

    // Name am Verteiler, im Pump Room und im Spielstand
    private static readonly (string Global, string Room, string Saved)[] Places =
    {
        ("Aquarium Level", "Level - Aquarium", "Aquarium Level"), ("Greenhouse level", "Level - Greenhouse", "Greenhouse Level"),
        ("Kitchen Level", "Level - Kitchen", "Kitchen Level"), ("Pool Level", "Level - Pool", "Pool Level"),
        ("Reservoir Level", "Level - Reservoir", "Reservoir Level"), ("Well Level", "Level - Well", "Well Level"),
        (null, "Tank 1", "Tank1 - PumpRoom"), (null, "Tank 2", "Tank2 - PumpRoom"), (null, "Tank 3", "Tank3- Pumproom"),
    };

    // Wer beim Verteiler angemeldet ist und auf seinen Wasserstand wartet
    private static readonly string[] Receivers = { "Aquarium", "The Pool", "Kitchen", "Greenhouse" };

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly DaySync _day;
    private readonly WorldSync _world;
    private bool _inEstate;
    private float _next;
    private int[] _known, _waiting;

    public WaterSync(SteamSession session, RoomSync rooms, DaySync day, WorldSync world, MelonLogger.Instance log)
    {
        _session = session;
        _day = day;
        _world = world;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        rooms.PeerEntered += () => { if (!_session.IsRunningAsGuest && _known != null) Send(_known); };
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _known = _waiting = null;
    }

    private static PlayMakerFSM Placed(PlayMakerFSM pump)
    {
        var room = pump.FsmVariables.FindFsmGameObject(PlacedPump)?.Value;
        return room == null ? null : room.GetComponent<PlayMakerFSM>();
    }

    private static int[] Read(PlayMakerFSM pump, PlayMakerFSM saved)
    {
        // Ein eben aufgestellter Pump Room hat seine Stände noch nicht geholt; bis dahin gilt der Verteiler.
        var room = Placed(pump);
        if (room != null && room.ActiveStateName is null or "" or "Get Water LEvels" or "Get Tank Levels") return null;
        var values = new int[Places.Length];
        for (var i = 0; i < values.Length; i++)
        {
            var (global, inRoom, inSave) = Places[i];
            var number = room != null ? room.FsmVariables.FindFsmInt(inRoom) : global != null ? pump.FsmVariables.FindFsmInt(global) : saved.FsmVariables.FindFsmInt(inSave);
            if (number == null) return null;
            values[i] = number.Value;
        }
        return values;
    }

    public void Update()
    {
        var now = Time.realtimeSinceStartup;
        if (!_inEstate || _day.Day == 0 || _session.IsSolo || now < _next || !RoomBuilder.IsDayRunning) return;
        _next = now + Interval;
        if (Fsms.Find(Pump) is not { } pump || Fsms.Find(Persistent) is not { } saved) return;
        if (Read(pump, saved) is not { } current) return;
        if (_waiting != null)
        {
            Apply(pump, saved, _waiting);
            _known = _waiting;
            _waiting = null;
            return;
        }
        if (_known == null) { _known = current; return; }
        if (current.AsSpan().SequenceEqual(_known)) return;
        _known = current;
        _log.Detail($"Wasserstände: {string.Join(" ", current)}");
        Send(current);
    }

    private void Send(int[] values)
    {
        if (!_session.IsLinked) return;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(Kind);
        writer.Write(_day.Day);
        foreach (var value in values) writer.Write((byte)Math.Clamp(value, 0, 255));
        _session.SendGameMessage(stream.ToArray());
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] != Kind || data.Length != 5 + Places.Length || !_inEstate || _session.IsSolo || _day.Day == 0 || BitConverter.ToInt32(data, 1) != _day.Day) return;
        var values = new int[Places.Length];
        for (var i = 0; i < values.Length; i++)
            if ((values[i] = data[5 + i]) > 20) return;
        _waiting = values;
    }

    private void Apply(PlayMakerFSM pump, PlayMakerFSM saved, int[] values)
    {
        var room = Placed(pump);
        for (var i = 0; i < values.Length; i++)
        {
            var (global, inRoom, inSave) = Places[i];
            if (global != null && pump.FsmVariables.FindFsmInt(global) is { } distributed) distributed.Value = values[i];
            if (saved.FsmVariables.FindFsmInt(inSave) is { } kept) kept.Value = values[i];
            if (room != null && room.FsmVariables.FindFsmInt(inRoom) is { } placed) placed.Value = values[i];
        }
        // Was im trockenen Pool liegt, legt der hin, der ihn geleert hat.
        foreach (var name in Receivers)
            if (pump.FsmVariables.FindFsmGameObject(name)?.Value is { } receiver && receiver != null) _world.Operated(receiver.transform, true);
        if (room != null && room.transform.parent is { } gameplay)
            foreach (var part in new[] { "L4 Water Levels", "L4 THE ACTUAL WATER" })
                if (gameplay.Find(part) is { } shown)
                    foreach (var fsm in shown.GetComponentsInChildren<PlayMakerFSM>()) fsm.SendEvent("Update");
        pump.SendEvent("Update");
        _log.Detail($"Wasserstände vom Mitspieler: {string.Join(" ", values)}");
    }

#if DEV
    public void LogState(string[] args)
    {
        if (Fsms.Find(Pump) is not { } pump || Fsms.Find(Persistent) is not { } saved) return;
        if (args.Length == 2)
        {
            var (global, inRoom, inSave) = Places[int.Parse(args[0])];
            var number = Placed(pump)?.FsmVariables.FindFsmInt(inRoom) ?? pump.FsmVariables.FindFsmInt(global) ?? saved.FsmVariables.FindFsmInt(inSave);
            number.Value = int.Parse(args[1]);
        }
        _log.Detail($"Wasser: {string.Join(" ", Read(pump, saved) ?? Array.Empty<int>())}, bekannt {string.Join(" ", _known ?? Array.Empty<int>())}, Verteiler {pump.ActiveStateName}, Pump Room {Placed(pump)?.ActiveStateName}");
        foreach (var name in new List<string>(Receivers) { "The Well", "Reservoir" })
            if (pump.FsmVariables.FindFsmGameObject(name)?.Value is { } go && go != null && go.GetComponent<PlayMakerFSM>() is { } fsm)
                _log.Detail($"Wasser bei {name}: {fsm.FsmVariables.FindFsmInt("Water Level")?.Value}, Zustand {fsm.ActiveStateName}, sichtbar {go.activeInHierarchy}");
    }
#endif
}
