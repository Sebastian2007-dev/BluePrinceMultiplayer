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
/// Spielautomaten und Roulette im Casino. An jedem Gerät spielt immer nur einer; die anderen sehen Hebel, Walzen und Rad
/// laufen. Gerechnet und ausgezahlt wird nur bei dem, der spielt. Die Drehungen am Roulette zählen für alle zusammen.
/// </summary>
internal sealed class CasinoSync
{
    private const byte Kind = 76;
    private enum Part : byte { Use = 1, Wheel = 2, Turn = 3, Spins = 4, Prizes = 5 }

    private const string Wheel = "_GAMEPLAY/Roulette", Spins = "SPINS";
    private const float Interval = 0.1f, NoticeSeconds = 4f;
    private static readonly (string State, string Signal)[] Levels = { ("State 6", "Event 1"), ("State 7", "Event 2"), ("State 8", "Event 3") };

    private sealed class Table
    {
        public PlayMakerFSM Fsm;
        public SlotMachineBrain Brain; // null beim Roulette
        public SlotMachineWheel[] Reels = Array.Empty<SlotMachineWheel>(); // die Liste des Automaten füllt sich erst beim Spielen
        public Transform Turning; // Hebel oder Rad
        public string[] Free; // Zustände, in denen niemand spielt
        public bool Mine;
        public int Holder = -1; // Platz des Mitspielers, der hier spielt
        public float Sent;
        public Quaternion? Target;
        public readonly List<(FsmState State, Il2CppReferenceArray<FsmTransition> Transitions)> Blocked = new();
        public readonly List<(bool Spinning, SlotMachineSymbol Result)> Wheels = new();
    }

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly DaySync _day;
    private readonly List<Table> _tables = new();
    private readonly List<(int From, byte[] Data)> _waiting = new();
    private string _busy = ""; // wer an dem Gerät spielt, das man zuletzt angeklickt hat
    private bool _inEstate;
    private float _next, _noticeUntil;
    private int _spins;

    public CasinoSync(SteamSession session, RoomSync rooms, DaySync day, MelonLogger.Instance log)
    {
        _session = session;
        _day = day;
        _log = log;
        _session.GameMessageReceived += data => OnMessage(_session.Sender, data);
        _session.Left += player => { foreach (var table in _tables) if (table.Holder == player.Slot) Free(table); };
        rooms.RoomBuilt += (room, _) => Collect(room.transform);
        rooms.PeerEntered += () =>
        {
            if (_tables.Count > 0 && !_session.IsRunningAsGuest) Send(Part.Spins, 0, writer => writer.Write(_spins));
            for (var i = 0; i < _tables.Count; i++) if (_tables[i].Mine) Send(Part.Use, i, writer => writer.Write(true));
        };
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _tables.Clear();
        _waiting.Clear();
        _noticeUntil = 0f;
    }

    public string Notice => Time.realtimeSinceStartup < _noticeUntil ? $"{_busy} is playing here right now." : "";

    private void Collect(Transform room)
    {
        if (room.Find(Wheel) is not { } roulette || _tables.Count > 0) return;
        _tables.Add(new Table { Fsm = roulette.GetComponent<PlayMakerFSM>(), Turning = roulette.Find("Center"), Free = new[] { "Prestate", "State 3", "State 4", "State 6", "State 7", "State 8", "State 9" } });
        foreach (var brain in room.GetComponentsInChildren<SlotMachineBrain>(true).OrderBy(brain => brain.name))
        {
            var table = new Table { Fsm = brain.GetComponent<PlayMakerFSM>(), Brain = brain, Turning = brain.transform.Find("LEVER"), Free = new[] { "State 1", "State 2", "State 4" } };
            table.Reels = brain.GetComponentsInChildren<SlotMachineWheel>(true).OrderBy(reel => reel.name).ToArray();
            foreach (var _ in table.Reels) table.Wheels.Add((false, SlotMachineSymbol.UNDEFINED));
            _tables.Add(table);
        }
        _spins = Fsm(0)?.FsmVariables.FindFsmInt(Spins)?.Value ?? 0;
        _log.Detail($"Casino: {_tables.Count - 1} Automaten, {_spins} freie Drehungen.");
    }

    private PlayMakerFSM Fsm(int index) => _tables[index].Fsm;

    public void Update()
    {
        if (!_inEstate || _day.Day == 0 || _session.IsSolo || _tables.Count == 0 || !RoomBuilder.IsDayRunning) return;
        if (_waiting.Count > 0)
        {
            var messages = _waiting.ToArray();
            _waiting.Clear();
            foreach (var (from, data) in messages) OnMessage(from, data);
        }
        var clicked = Input.GetMouseButtonDown(0);
        foreach (var table in _tables)
        {
            if (table.Fsm == null) return;
            if (clicked && table.Blocked.Any(entry => entry.State.Name == table.Fsm.ActiveStateName && entry.State.Name == "State 4")) (_busy, _noticeUntil) = (_session.NameOf(table.Holder), Time.realtimeSinceStartup + NoticeSeconds);
            if (table.Target is { } target && table.Turning != null && !table.Mine) table.Turning.localRotation = Quaternion.Slerp(table.Turning.localRotation, target, 1f - Mathf.Exp(-12f * Time.unscaledDeltaTime));
        }
        var now = Time.realtimeSinceStartup;
        if (now < _next || !_session.IsLinked) return;
        _next = now + Interval;
        for (var i = 0; i < _tables.Count; i++) Report(i, _tables[i], now);

        if (Fsm(0).FsmVariables.FindFsmInt(Spins) is { } spins && spins.Value != _spins)
        {
            _spins = spins.Value;
            Send(Part.Spins, 0, writer => writer.Write(_spins));
        }
        if (!WorldSync.Watched.ContainsKey(Fsm(0).Fsm.Pointer))
            WorldSync.Watched[Fsm(0).Fsm.Pointer] = state =>
            {
                var level = Array.FindIndex(Levels, entry => entry.State == state);
                if (level >= 0 && _tables[0].Mine) Send(Part.Prizes, 0, writer => writer.Write((byte)level));
            };
    }

    private void Report(int index, Table table, float now)
    {
        var state = table.Fsm.ActiveStateName;
        // Während die Preise wechseln, sitzt man noch am Tisch: Erst wenn die Kamera zurück ist, wird er frei.
        var mine = !string.IsNullOrEmpty(state) && (Array.IndexOf(table.Free, state) < 0 || index == 0 && table.Mine && Array.FindIndex(Levels, entry => entry.State == state) >= 0);
        if (mine != table.Mine)
        {
            table.Mine = mine;
            table.Target = null;
            Send(Part.Use, index, writer => writer.Write(mine));
        }
        if (!mine) return;
        if (table.Turning != null)
        {
            var angles = table.Turning.localEulerAngles;
            var sum = angles.x + angles.y * 2f + angles.z * 3f;
            if (Mathf.Abs(sum - table.Sent) > 0.2f)
            {
                table.Sent = sum;
                var turn = table.Turning.localRotation;
                Send(Part.Turn, index, writer => { writer.Write(turn.x); writer.Write(turn.y); writer.Write(turn.z); writer.Write(turn.w); });
            }
        }
        for (var i = 0; i < table.Wheels.Count; i++)
        {
            var wheel = table.Reels[i];
            var shown = (wheel.IsSpinning, wheel.WheelResult);
            if (shown == table.Wheels[i]) continue;
            table.Wheels[i] = shown;
            var number = (byte)i;
            Send(Part.Wheel, index, writer => { writer.Write(number); writer.Write(shown.IsSpinning); writer.Write((byte)shown.WheelResult); });
        }
    }

    // ---- Bei den anderen

    private static void Block(Table table)
    {
        if (table.Blocked.Count > 0) return;
        foreach (var state in table.Fsm.FsmStates)
        {
            if (state.Transitions == null || !state.Transitions.Any(way => way.EventName == "click")) continue;
            table.Blocked.Add((state, state.Transitions));
            state.Transitions = new Il2CppReferenceArray<FsmTransition>(state.Transitions.Where(way => way.EventName != "click").ToArray());
        }
    }

    private static void Free(Table table)
    {
        foreach (var (state, transitions) in table.Blocked) state.Transitions = transitions;
        table.Blocked.Clear();
        table.Holder = -1;
        for (var i = 0; i < table.Wheels.Count; i++)
            if (table.Reels[i] is { IsSpinning: true } wheel && !table.Mine) wheel.StopSpinning();
    }

    /// <summary>Nur das Bild der Walze. Ein echtes Ergebnis würde der Automat auch hier auszahlen.</summary>
    private static void ShowWheel(Table table, int index, bool spinning, SlotMachineSymbol result)
    {
        var wheel = table.Reels[index];
        if (spinning)
        {
            if (!wheel.IsSpinning) wheel.StartSpinning();
            return;
        }
        if (wheel.IsSpinning) wheel.StopSpinning();
        if (result == SlotMachineSymbol.UNDEFINED || wheel._targetMeshFilter == null || table.Brain.transform.Find("REELS")?.GetComponent<PlayMakerFSM>() is not { } reels) return;
        var name = result switch
        {
            SlotMachineSymbol.BAR => "Bar", SlotMachineSymbol.COIN => "Coin", SlotMachineSymbol.SNAKE => "Snake", SlotMachineSymbol.COIN_STACK => "CoinStack",
            SlotMachineSymbol.NET => "NET (Dice)", SlotMachineSymbol.TWO_X => "2x", SlotMachineSymbol.CLOVER => "Clover", _ => "Key",
        };
        foreach (var action in reels.Fsm.GetState(name)?.Actions ?? new(0))
            if (action?.TryCast<SetMesh>()?.meshObject?.Value?.TryCast<Mesh>() is { } mesh) wheel._targetMeshFilter.mesh = mesh;
    }

    // ---- Übertragung

    private void Send(Part part, int table, Action<BinaryWriter> content)
    {
        if (!_session.IsLinked) return;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(Kind);
        writer.Write(_day.Day);
        writer.Write((byte)part);
        writer.Write((byte)table);
        content(writer);
        _session.SendGameMessage(stream.ToArray());
    }

    private void OnMessage(int from, byte[] data)
    {
        if (data[0] != Kind || data.Length < 8 || !_inEstate || _session.IsSolo || _day.Day == 0 || BitConverter.ToInt32(data, 1) != _day.Day) return;
        if (_tables.Count == 0) { if (_waiting.Count < 200) _waiting.Add((from, data)); return; } // das Casino wird hier erst noch gebaut
        var index = data[6];
        if (index >= _tables.Count) return;
        var table = _tables[index];
        if (table.Fsm == null) return;
        switch ((Part)data[5])
        {
            case Part.Use:
                // Zwei zugleich: Das Gerät gehört dem mit dem niedrigeren Platz.
                if (data[7] == 0) { if (table.Holder == from) Free(table); }
                else if (!(table.Mine && _session.OwnSlot < from) && !(table.Holder >= 0 && table.Holder < from))
                {
                    table.Holder = from;
                    Block(table);
                }
                break;
            case Part.Turn when data.Length == 23 && !table.Mine && table.Holder == from:
                var turn = new Quaternion(BitConverter.ToSingle(data, 7), BitConverter.ToSingle(data, 11), BitConverter.ToSingle(data, 15), BitConverter.ToSingle(data, 19));
                if (float.IsFinite(turn.x + turn.y + turn.z + turn.w) && Mathf.Abs(Quaternion.Dot(turn, turn) - 1f) < 0.01f) table.Target = turn;
                break;
            case Part.Wheel when data.Length == 10 && table.Brain != null && !table.Mine && table.Holder == from && data[7] < table.Wheels.Count && data[9] <= (byte)SlotMachineSymbol.KEY:
                ShowWheel(table, data[7], data[8] != 0, (SlotMachineSymbol)data[9]);
                break;
            case Part.Spins when data.Length == 11 && index == 0:
                _spins = Math.Clamp(BitConverter.ToInt32(data, 7), 0, 99);
                if (table.Fsm.FsmVariables.FindFsmInt(Spins) is { } spins) spins.Value = _spins;
                break;
            case Part.Prizes when index == 0 && data[7] < Levels.Length && !table.Mine:
                for (var i = 0; i < Levels.Length; i++)
                    foreach (var action in table.Fsm.Fsm.GetState(Levels[data[7]].State).Actions)
                        if (action?.TryCast<ActivateGameObject>() is { } shows && shows.gameObject?.GameObject?.Value is { } prizes && prizes != null) prizes.SetActive(shows.activate.Value);
                break;
        }
    }

#if DEV
    public void LogState()
    {
        foreach (var table in _tables)
            _log.Detail($"Casino {table.Fsm?.name}: '{table.Fsm?.ActiveStateName}', selbst {table.Mine}, Mitspieler {table.Holder}, gesperrt {table.Blocked.Count}, Walzen {string.Join(" ", table.Wheels)} hier {string.Join(" ", table.Reels.Select(reel => reel.IsSpinning + "/" + reel._targetMeshFilter?.sharedMesh?.name))}, Drehung {table.Turning?.localEulerAngles.ToString("0")}");
        _log.Detail($"Casino: Drehungen {_spins}, Hinweis '{Notice}'");
    }
#endif
}
