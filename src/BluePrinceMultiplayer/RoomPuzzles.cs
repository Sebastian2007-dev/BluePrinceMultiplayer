using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Il2Cpp;
using Il2CppHutongGames.PlayMaker;
using Il2CppHutongGames.PlayMaker.Actions;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Dartscheibe und Parlor: Jedes Spiel sucht sich das Rätsel eines neuen Raums selbst aus. Hier gilt das Rätsel dessen,
/// der den Raum gezogen hat. Löst es einer, ist es bei beiden gelöst, gezählt und belohnt wird es nur einmal.
/// </summary>
internal sealed class RoomPuzzles
{
    private const byte Kind = 63;
    private const float Interval = 0.25f;
    private const int MaxStages = 10, MaxCode = 40;
    private const string BoardPath = "_GAMEPLAY/Dartboard/Dartboard System", PuzzlesPath = "DartPuzzles", BoardView = "Darts - First Collider";
    private const string ParlorPath = "_GAMEPLAY/PARLOR GAME";
    private const string Persistent = "Global Persitent Manager"; // Schreibfehler stammt aus dem Spiel
    private static readonly string[] Tiers = { "ParlorA", "ParlorB", "ParlorC", "ParlorD" };

    private enum Part : byte { Darts = 1, DartStage = 2, Parlor = 3 }

    private sealed class Entry
    {
        public int Tile;
        public bool Peers; // der Mitspieler hat den Raum gezogen
        public PlayMakerFSM Board, Puzzles, Parlor;
        public bool Solved;
        public string[] Lineup; // eigener Raum: gemeldet, fremder Raum: übernommen
        public int[] Riddle;
        public int Reached; // zuletzt gelöste Scheibe
    }

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly DaySync _day;
    private readonly WorldSync _world;
    private readonly Dictionary<int, Entry> _entries = new();
    private readonly Dictionary<int, string[]> _lineups = new(); // vom Mitspieler, noch nicht übernommen
    private readonly Dictionary<int, int[]> _riddles = new();
    private readonly Dictionary<int, int> _stages = new();
    private bool _inEstate;
    private float _next;

    public RoomPuzzles(SteamSession session, RoomSync rooms, DaySync day, WorldSync world, MelonLogger.Instance log)
    {
        _session = session;
        _day = day;
        _world = world;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        rooms.RoomBuilt += OnBuilt;
        rooms.PeerEntered += SendAll;
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _entries.Clear();
        _lineups.Clear();
        _riddles.Clear();
        _stages.Clear();
    }

    private void OnBuilt(Room room, bool peers)
    {
        if (_day.Day == 0) return;
        var board = FsmAt(room.transform, BoardPath);
        var parlor = FsmAt(room.transform, ParlorPath);
        if (board == null && parlor == null) return;
        var entry = new Entry { Tile = RoomSync.TileAt(room.transform.position), Peers = peers, Board = board, Parlor = parlor };
        if (board != null)
        {
            entry.Puzzles = FsmAt(board.transform, PuzzlesPath);
            WorldSync.Watched[board.Fsm.Pointer] = state => OnBoard(entry, state);
        }
        if (parlor != null) WorldSync.Watched[parlor.Fsm.Pointer] = state => OnParlor(entry, state);
        _entries[entry.Tile] = entry;
    }

    private static PlayMakerFSM FsmAt(Transform root, string path)
    {
        var target = root.Find(path);
        return target == null ? null : target.GetComponent<PlayMakerFSM>();
    }

    public void Update()
    {
        var now = Time.realtimeSinceStartup;
        if (!_inEstate || _entries.Count == 0 || now < _next || _day.Day == 0) return;
        _next = now + Interval;
        foreach (var entry in _entries.Values)
        {
            if (entry.Puzzles != null) UpdateDarts(entry);
            if (entry.Parlor != null) UpdateParlor(entry);
        }
    }

    // ---- Dartscheibe

    private void UpdateDarts(Entry entry)
    {
        if (entry.Board == null || entry.Solved || !entry.Board.gameObject.activeInHierarchy) return;
        var puzzles = entry.Puzzles.FsmVariables;
        // Nach der letzten Scheibe stolpert das Spiel über eine leere Liste und bleibt dabei stehen. Dann ist sie auch fertig.
        var ready = entry.Puzzles.ActiveStateName is "State 5" or "State 6" ||
                    entry.Puzzles.ActiveStateName == "State 3" && puzzles.GetFsmInt("PuzzleIndex").Value > 0 && string.IsNullOrEmpty(puzzles.GetFsmString("PuzzleLineup").Value);
        if (!ready || Lineup(entry) is not { } list) return;
        if (entry.Lineup == null)
        {
            if (!entry.Peers)
            {
                var own = new string[Math.Min(entry.Board.FsmVariables.GetFsmInt("PuzzleLength").Value, Math.Min(list.Count, MaxStages))];
                for (var i = 0; i < own.Length; i++) own[i] = list[i]?.ToString() ?? "";
                if (own.Length == 0) return;
                entry.Lineup = own;
                _log.Detail($"Dartscheibe auf Feld {entry.Tile}: {string.Join(", ", own)}");
                if (_session.IsLinked) SendLineup(entry);
            }
            else if (_lineups.TryGetValue(entry.Tile, out var peers) && Stage(entry.Board.ActiveStateName) == 0)
            {
                entry.Lineup = peers;
                for (var i = 0; i < peers.Length; i++)
                {
                    Il2CppSystem.Object code = (Il2CppSystem.String)peers[i];
                    if (i < list.Count) list[i] = code;
                    else list.Add(code);
                }
                entry.Board.FsmVariables.GetFsmInt("PuzzleLength").Value = peers.Length;
                entry.Puzzles.SendEvent("activate"); // zeigt die erste Scheibe neu
                _log.Detail($"Dartscheibe des Mitspielers auf Feld {entry.Tile}: {string.Join(", ", peers)}");
                return;
            }
        }
        if (entry.Lineup != null && _stages.TryGetValue(entry.Tile, out var stage) && !string.IsNullOrEmpty(entry.Board.ActiveStateName))
        {
            _stages.Remove(entry.Tile);
            Advance(entry, stage);
        }
    }

    private static Il2CppSystem.Collections.ArrayList Lineup(Entry entry)
    {
        foreach (var proxy in entry.Puzzles.GetComponents<PlayMakerArrayListProxy>())
            if (proxy.referenceName == "PuzzleLineUp") return proxy.arrayList;
        return null;
    }

    /// <summary>Wie viele Scheiben sind gelöst? "Holding 3" heißt drei, "4" prüft gerade die vierte.</summary>
    private static int Stage(string state)
    {
        if (state == "Holding") return 1;
        if (int.TryParse(state, out var checking)) return checking - 1;
        return state.StartsWith("Holding ") || state.StartsWith("Mid ") || state.StartsWith("Switch ") ? int.Parse(state[(state.IndexOf(' ') + 1)..]) : 0;
    }

    /// <summary>Der Mitspieler hat eine Scheibe gelöst oder sich vertan (0).</summary>
    private void Advance(Entry entry, int stage)
    {
        var current = Stage(entry.Board.ActiveStateName);
        if (stage == current || stage != 0 && stage < current) return;
        _world.Operated(entry.Board.transform, true);
        _world.LocalizeSounds(entry.Board.transform);
        entry.Puzzles.FsmVariables.GetFsmInt("Current Puzzle").Value = Math.Max(0, stage - 1); // das Spiel zählt selbst um eins weiter
        entry.Reached = stage;
        entry.Board.Fsm.SetState(stage == 0 ? "THE BIG RESET 2" : $"Switch {stage}");
        _log.Detail($"Dartscheibe auf Feld {entry.Tile}: Mitspieler hat {stage} von {entry.Lineup.Length}");
    }

    /// <summary>Läuft, bevor der Zustand beginnt.</summary>
    private void OnBoard(Entry entry, string state)
    {
        if (int.TryParse(state, out _)) _world.Operated(entry.Board.transform, false); // ein eigener Klick wird geprüft
        var peers = _world.IsPeersContent(entry.Board.transform);
        var solved = state == $"Switch {MaxStages}";
        if (solved) entry.Solved = true;
        if (!peers && (state.StartsWith("Switch ") || state == "THE BIG RESET"))
        {
            entry.Reached = solved ? MaxStages : Stage(state);
            if (_session.IsLinked) SendStage(entry);
        }
        var target = entry.Board.Fsm.GetState(state);
        if (target == null) return;
        var watching = FsmAt(entry.Board.transform, BoardView)?.ActiveStateName is "Wait for Exit 2" or "Camera Move 2";
        var far = peers && _world.IsOutOfEarshot(entry.Board.transform.position);
        foreach (var action in target.Actions)
        {
            if (action == null) continue;
            if (action.TryCast<SetFsmInt>() is { } number)
            {
                if (number.variableName?.Value == "Darts Solved") action.Enabled = !peers; // zählt schon der andere
                else if (number.variableName?.Value == "NewCursor") action.Enabled = !peers || watching;
            }
            else if (action.TryCast<PlaySound>() != null || action.TryCast<PlayRandomSound>() != null) action.Enabled = !far;
        }
    }

    // ---- Parlor

    private void UpdateParlor(Entry entry)
    {
        if (entry.Riddle != null || !entry.Parlor.gameObject.activeInHierarchy || entry.Parlor.ActiveStateName != "Waiting for selection") return;
        var progress = Fsms.Find(Persistent)?.FsmVariables;
        var selection = entry.Parlor.FsmVariables.GetFsmInt("Selection");
        if (progress == null) return;
        if (!entry.Peers)
        {
            entry.Riddle = new int[Tiers.Length + 1];
            entry.Riddle[0] = selection.Value;
            for (var i = 0; i < Tiers.Length; i++) entry.Riddle[i + 1] = progress.GetFsmInt(Tiers[i]).Value;
            _log.Detail($"Parlor auf Feld {entry.Tile}: Rätsel {selection.Value}");
            if (_session.IsLinked) SendRiddle(entry);
            return;
        }
        if (!_riddles.TryGetValue(entry.Tile, out var riddle)) return;
        entry.Riddle = riddle;
        for (var i = 0; i < Tiers.Length; i++) progress.GetFsmInt(Tiers[i]).Value = riddle[i + 1]; // beide haben weitergezählt, einmal genügt
        if (selection.Value != riddle[0])
        {
            selection.Value = riddle[0];
            entry.Parlor.Fsm.SetState("Pull Relevant Data");
        }
        _log.Detail($"Parlor des Mitspielers auf Feld {entry.Tile}: Rätsel {riddle[0]}");
    }

    /// <summary>Hat der Mitspieler die Kiste geöffnet, zählt nur sein Spiel das Ergebnis.</summary>
    private void OnParlor(Entry entry, string state)
    {
        if (!state.StartsWith("Correct") && !state.StartsWith("Incorrect")) return;
        var peers = _world.IsPeersContent(entry.Parlor.transform);
        var target = entry.Parlor.Fsm.GetState(state);
        if (target == null) return;
        foreach (var action in target.Actions)
            if (action?.TryCast<SetFsmInt>() is { } number && number.variableName?.Value?.StartsWith("Parlor") == true) action.Enabled = !peers;
    }

    // ---- Übertragung

    private void SendAll()
    {
        foreach (var entry in _entries.Values)
        {
            if (!entry.Peers && entry.Lineup != null) SendLineup(entry);
            if (!entry.Peers && entry.Riddle != null) SendRiddle(entry);
            if (entry.Reached != 0) SendStage(entry);
        }
    }

    private void SendLineup(Entry entry) => Send(entry, Part.Darts, writer =>
    {
        writer.Write((byte)entry.Lineup.Length);
        foreach (var code in entry.Lineup) writer.Write(code);
    });

    private void SendStage(Entry entry) => Send(entry, Part.DartStage, writer => writer.Write((byte)entry.Reached));

    private void SendRiddle(Entry entry) => Send(entry, Part.Parlor, writer =>
    {
        foreach (var number in entry.Riddle) writer.Write(number);
    });

    private void Send(Entry entry, Part part, Action<BinaryWriter> content)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8);
        writer.Write(Kind);
        writer.Write(_day.Day);
        writer.Write((byte)entry.Tile);
        writer.Write((byte)part);
        content(writer);
        _session.SendGameMessage(stream.ToArray());
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] != Kind || !_inEstate || _session.IsSolo || data.Length < 8 || _day.Day == 0 || BitConverter.ToInt32(data, 1) != _day.Day) return;
        try
        {
            using var reader = new BinaryReader(new MemoryStream(data, 5, data.Length - 5), Encoding.UTF8);
            int tile = reader.ReadByte();
            switch ((Part)reader.ReadByte())
            {
                case Part.Darts:
                    var codes = new string[reader.ReadByte()];
                    if (codes.Length is 0 or > MaxStages) return;
                    for (var i = 0; i < codes.Length; i++)
                    {
                        codes[i] = reader.ReadString();
                        if (codes[i].Length is 0 or > MaxCode) return;
                    }
                    _lineups[tile] = codes;
                    break;
                case Part.DartStage:
                    var stage = reader.ReadByte();
                    if (stage <= MaxStages) _stages[tile] = stage;
                    break;
                case Part.Parlor:
                    var riddle = new int[Tiers.Length + 1];
                    for (var i = 0; i < riddle.Length; i++)
                    {
                        riddle[i] = reader.ReadInt32();
                        if (riddle[i] is < 0 or > 1000) return;
                    }
                    _riddles[tile] = riddle;
                    break;
            }
        }
        catch (Exception e) when (e is IOException or FormatException or ArgumentException)
        {
            _log.Unusual("Unlesbares Rätsel verworfen.");
        }
    }

#if DEV
    public void LogState()
    {
        foreach (var entry in _entries.Values)
            _log.Detail($"Rätsel Feld {entry.Tile}, vom Mitspieler {entry.Peers}: Dart {entry.Board?.ActiveStateName}/{entry.Puzzles?.ActiveStateName} [{(entry.Lineup == null ? "" : string.Join(", ", entry.Lineup))}] gelöst {entry.Solved}, " +
                        $"Parlor {entry.Parlor?.ActiveStateName} {entry.Parlor?.FsmVariables.GetFsmInt("Selection").Value}, bekannt {entry.Riddle?[0]}");
        _log.Detail($"Rätsel: {_entries.Count}");
    }
#endif
}
