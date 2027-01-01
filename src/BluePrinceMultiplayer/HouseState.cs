using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HarmonyLib;
using Il2Cpp;
using Il2CppHutongGames.PlayMaker.Actions;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Was es im Haus nur einmal gibt: die Sternbilder der Sternwarte, die eine Wahl im Drafting Studio, die Türen des
/// Vestibüls, die Zählung der Sicherheitszentrale und welche Hunde im Zwinger sind.
/// </summary>
internal sealed class HouseState
{
    private const byte Kind = 64;
    private const float Interval = 0.2f;
    private const int MaxText = 80;
    private const string Overlay = "UI OVERLAY CAM", StarField = "Star Field";
    private const string Studio = "Drafting Studio UI", StudioPick = "room name pick", StudioChosen = "State 1", StudioOpens = "Fade Out", StudioDone = "State 7", StudioOpen = "Fade In";
    private const string Vestibule = "_GAMEPLAY/Vestibule Gameplay", VestibuleIdle = "State 3", VestibuleClose = "State 4", VestibuleRoll = "Random Locked", VestibuleSignal = "vestibule";
    private const string Inventory = "Computer System/SECURITY - View Estate Inventory", InventoryOpens = "State 3", InventoryListed = "Shrink if too big";
    private static readonly Regex Keys = new("^KEY [A-E]$"), Coins = new(@"^(\d+) COINS?$"), Fruit = new("^(APPLE|APPLE WITH LEAF|GREEN APPLE|BANANA|ORANGE)$");

    private enum Part : byte { Star = 1, Studio = 2 }

    private static HouseState _active;

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly DaySync _day;
    private readonly ItemSync _items;
    private readonly PlayerSync _players;
    private readonly HashSet<(string Manager, string Message)> _own = new(), _peers = new();
    private readonly List<(PlayMakerFSM Fsm, int Tile)> _vestibules = new();
    private readonly HashSet<IntPtr> _held = new(); // Vestibüle, deren Türen offen bleiben, weil ein Mitspieler darin steht
    private readonly List<(Kennel_DogSwapper Swapper, int Tile)> _kennels = new();
    private bool _inEstate;
    private float _next;
    private string _ownPick = "", _peerPick = ""; // Wahl im Drafting Studio
    private bool _pickApplied;

    public HouseState(SteamSession session, RoomSync rooms, DaySync day, ItemSync items, PlayerSync players, HarmonyLib.Harmony harmony, MelonLogger.Instance log)
    {
        _active = this;
        _session = session;
        _day = day;
        _items = items;
        _players = players;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        rooms.PeerEntered += SendAll;
        rooms.RoomBuilt += (room, _) =>
        {
            var target = room.transform.Find(Vestibule);
            if (target != null && target.GetComponent<PlayMakerFSM>() is { } fsm) _vestibules.Add((fsm, RoomSync.TileAt(room.transform.position)));
            if (room.transform.Find(InnerWalls) is { } walls) PickLever(walls, RoomSync.TileAt(room.transform.position));
            if (room.transform.Find(Crank) is { } crank) _crank = crank.GetComponent<PlayMakerFSM>();
            if (room.GetComponentInChildren<Kennel_DogSwapper>(true) is { } dogs) _kennels.Add((dogs, RoomSync.TileAt(room.transform.position)));
        };
        harmony.Patch(AccessTools.Method(typeof(ConstellationManager), nameof(ConstellationManager.OnActivate)),
            prefix: new HarmonyMethod(typeof(HouseState).GetMethod(nameof(OnStar), BindingFlags.NonPublic | BindingFlags.Static)));
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _own.Clear();
        _peers.Clear();
        _vestibules.Clear();
        _held.Clear();
        _kennels.Clear();
        _crank = null;
        _ownPick = _peerPick = "";
        _pickApplied = false;
    }

    public void Update()
    {
        var now = Time.realtimeSinceStartup;
        if (!_inEstate || _day.Day == 0 || now < _next || !RoomBuilder.IsDayRunning) return;
        _next = now + Interval;
        ShowStars();
        UpdateStudio();
        WatchInventory();
        foreach (var (fsm, tile) in _vestibules) if (fsm != null) UpdateVestibule(fsm, tile);
        foreach (var (swapper, tile) in _kennels) if (swapper != null) UpdateDogs(swapper, tile);
        LowerElevator();
    }

    // ---- Great Hall

    private const string InnerWalls = "_GAMEPLAY/SubWalls", LeverPick = "EAST OR WEST";

    /// <summary>In der Great Hall wird gewürfelt, auf welcher Seite der Hebel für die Antechamber steht. Alle nehmen dieselbe.</summary>
    private void PickLever(Transform walls, int tile)
    {
        foreach (var fsm in walls.GetComponents<PlayMakerFSM>())
            foreach (var action in fsm.Fsm.GetState(LeverPick)?.Actions ?? new(0))
            {
                if (action?.TryCast<SendRandomEvent>() is not { } roll || roll.weights is not { Length: 2 } weights) continue;
                var east = ((_day.Day ^ tile) & 1) == 0;
                weights[0].Value = east ? 1f : 0f;
                weights[1].Value = east ? 0f : 1f;
                _log.Detail($"Great Hall: Hebel {(east ? "im Osten" : "im Westen")}.");
            }
    }

    // ---- Aufzug der Foundation

    private const string Crank = "_GAMEPLAY/Northside Secret/Lever", CrankCheck = "Get Elevator", ElevatorDown = "Foundation Elevator Down";
    private PlayMakerFSM _crank;

    /// <summary>
    /// Hat der Mitspieler den Aufzug heruntergelassen, steht er auch hier unten. Die Kurbel sieht nur am Morgen nach, ob das schon
    /// geschehen ist; hier tut sie es noch einmal, sobald sie zu sehen ist und niemand sie gerade dreht.
    /// </summary>
    private void LowerElevator()
    {
        if (_crank == null || !_crank.gameObject.activeInHierarchy || _crank.ActiveStateName is not ("State 1" or "State 4")) return;
        if (Fsms.Find("Global Persitent Manager")?.FsmVariables.FindFsmBool(ElevatorDown)?.Value != true) return;
        _crank.Fsm.SetState(CrankCheck);
        _log.Detail("Aufzug der Foundation heruntergelassen.");
    }

    // ---- Zwinger

    /// <summary>Welche Hunde wo sind, würfelt das Spiel immer wieder neu, solange niemand hinsieht. Zusammen steht es für den Tag fest.</summary>
    private void UpdateDogs(Kennel_DogSwapper swapper, int tile)
    {
        var shared = _session.IsLinked && !_session.IsSolo;
        if (swapper.enabled == !shared) return;
        swapper.enabled = !shared;
        var groups = swapper.Combinations;
        if (!shared || groups == null || groups.Length == 0) return;
        var chosen = (int)(((uint)_day.Day + (uint)tile * 7u) % (uint)groups.Length);
        for (var i = 0; i < groups.Length; i++) if (groups[i] != null && groups[i].activeSelf != (i == chosen)) groups[i].SetActive(i == chosen);
        swapper.CurrentIndex = chosen;
        _log.Detail($"Hunde im Zwinger: {groups[chosen]?.name}");
    }

    // ---- Sternbilder

    private static bool OnStar(ConstellationManager __instance, string message)
    {
        try { return _active?.Activate(__instance.name, message) != false; }
        catch (Exception e) { _active?._log.Unusual($"Sternbild: {e.Message}"); return true; }
    }

    /// <summary>Jedes Sternbild wirkt nur einmal am Tag, gleich wer es berührt.</summary>
    private bool Activate(string manager, string message)
    {
        if (!_inEstate || _day.Day == 0 || !_session.IsLinked || _session.IsSolo) return true;
        if (_peers.Contains((manager, message))) return false;
        if (_own.Add((manager, message))) Send(Part.Star, manager, message);
        _log.Detail($"Sternbild benutzt: {manager}, {message}");
        return true;
    }

    /// <summary>Was der Mitspieler benutzt hat, leuchtet auch hier und lässt sich nicht mehr anklicken.</summary>
    private void ShowStars()
    {
        if (_peers.Count == 0) return;
        var field = GameObject.Find($"{Overlay}/{StarField}");
        if (field == null) return;
        foreach (var manager in field.GetComponentsInChildren<ConstellationManager>())
        {
            var list = manager.instances;
            for (var i = 0; i < (list?.Count ?? 0); i++)
            {
                var star = list[i];
                if (star == null || star.isActivated || star.def == null || !_peers.Contains((manager.name, star.def.message))) continue;
                star.isActivated = true;
                star.TriggerAnimation();
            }
        }
    }

    // ---- Drafting Studio

    private void UpdateStudio()
    {
        var studio = Fsms.Find(Overlay, Studio);
        if (studio == null) return;
        if (!WorldSync.Watched.ContainsKey(studio.Fsm.Pointer)) WorldSync.Watched[studio.Fsm.Pointer] = state => { if (state == StudioChosen) OnStudioChosen(studio); };
        if (_peerPick.Length > 0 && !_pickApplied)
        {
            _pickApplied = true;
            studio.FsmVariables.GetFsmString(StudioPick).Value = _peerPick;
            // Wer jetzt noch zum Tisch geht, sieht wie nach einer eigenen Wahl nur noch das Ergebnis.
            foreach (var state in studio.FsmStates)
                foreach (var transition in state.Transitions)
                    if (transition.ToState == StudioOpens) Fsms.Redirect(studio, state.Name, transition.EventName, StudioDone);
            if (studio.ActiveStateName is StudioOpens or StudioOpen)
            {
                for (var i = 0; i < studio.transform.childCount; i++)
                    if (studio.transform.GetChild(i) is { } page && page.name != "BG" && page.gameObject.activeSelf) page.gameObject.SetActive(false);
                studio.SendEvent("deactivate");
            }
            _log.Detail($"Drafting Studio: Mitspieler hat {_peerPick} gewählt, in {RoomBuilder.AddToPool(_peerPick)} Vorratslisten aufgenommen.");
        }
    }

    private void OnStudioChosen(PlayMakerFSM studio)
    {
        var pick = studio.FsmVariables.GetFsmString(StudioPick).Value;
        if (_peerPick.Length > 0 || _ownPick.Length > 0 || string.IsNullOrEmpty(pick)) return;
        _ownPick = pick;
        if (_session.IsLinked) Send(Part.Studio, pick, "");
    }

    // ---- Vestibül

    /// <summary>Beim Betreten verschließt das Vestibül seine Türen neu. Nicht, solange der andere noch darin steht.</summary>
    private void UpdateVestibule(PlayMakerFSM fsm, int tile)
    {
        if (string.IsNullOrEmpty(fsm.ActiveStateName)) return;
        var occupied = !_session.IsSolo && _players.Poses.Any(peer => RoomSync.TileAt(peer.Pose.Position) == tile);
        if (occupied == _held.Contains(fsm.Pointer) || fsm.ActiveStateName is not (VestibuleIdle or VestibuleClose)) return;
        if (!Fsms.Redirect(fsm, VestibuleIdle, "enter", occupied ? VestibuleClose : VestibuleRoll)) return;
        foreach (var action in fsm.Fsm.GetState(VestibuleClose).Actions)
            if (action?.TryCast<SendEvent>() is { } send && send.sendEvent?.Name == VestibuleSignal) send.Enabled = !occupied;
        if (occupied) _held.Add(fsm.Pointer);
        else _held.Remove(fsm.Pointer);
    }

    // ---- Zählung am Computer der Sicherheitszentrale

    /// <summary>Das Spiel zählt mit, was es selbst hingelegt hat. Vor dem Anzeigen bekommen die Zähler, was in beiden Häusern liegt.</summary>
    private void WatchInventory()
    {
        var page = Fsms.Find(Overlay, Inventory);
        if (page == null || WorldSync.Watched.ContainsKey(page.Fsm.Pointer)) return;
        WorldSync.Watched[page.Fsm.Pointer] = state =>
        {
            if (!_session.IsLinked || _session.IsSolo) return;
            if (state == InventoryOpens) SetCounters(page);
            else if (state == InventoryListed) FilterList(page);
        };
    }

    private void SetCounters(PlayMakerFSM page)
    {
        int fruit = 0, gems = 0, keys = 0, coins = 0, trunks = 0;
        foreach (var name in _items.Lying)
        {
            if (name == ItemSync.TrunkPrefab) trunks++;
            else if (name.StartsWith("GEM ") && name != "GEM CROWN RUBY") gems++;
            else if (Keys.IsMatch(name)) keys++;
            else if (Fruit.IsMatch(name)) fruit++;
            else if (Coins.Match(name) is { Success: true } match) coins += int.Parse(match.Groups[1].Value);
        }
        foreach (var state in page.FsmStates)
            foreach (var action in state.Actions)
            {
                if (action?.TryCast<GetFsmInt>() is not { } read || read.gameObject?.GameObject?.Value is not { } holder) continue;
                int? count = read.variableName.Value switch
                {
                    "Fruit in House" => fruit, "Gems in House" => gems, "Keys in House" => keys, "Gold in House" => coins, "Trunks in House" => trunks, _ => null
                };
                if (count == null) continue;
                foreach (var fsm in holder.GetComponents<PlayMakerFSM>())
                {
                    if (fsm.FsmName != read.fsmName.Value || fsm.FsmVariables.FindFsmInt(read.variableName.Value) is not { } counter) continue;
                    if (counter.Value != count) _log.Detail($"Estate Inventory: {read.variableName.Value} {counter.Value} -> {count}");
                    counter.Value = count.Value;
                }
            }
    }

    /// <summary>Was der andere schon bei sich trägt, führt das eigene Spiel weiter als "im Haus".</summary>
    private static void FilterList(PlayMakerFSM page)
    {
        var list = page.FsmVariables.GetFsmString("inv SPECIAL list");
        var lines = new List<string>((list.Value ?? "").Split('\n'));
        foreach (var name in BluePrinceMultiplayer.Inventory.WithPeer)
        {
            // Diese beiden gibt es mehrfach, das Spiel kürzt ihre Namen.
            var shown = name.Contains("MICRO") ? "MICROCHIP" : name.Contains("CABINET") ? "CABINET KEY" : name;
            var at = lines.FindIndex(line => line.Trim() == "1 " + shown);
            if (at >= 0) lines.RemoveAt(at);
        }
        list.Value = string.Join("\n", lines);
    }

    // ---- Übertragung

    private void SendAll()
    {
        foreach (var (manager, message) in _own.Union(_peers)) Send(Part.Star, manager, message); // auch von jemandem, der nicht mehr da ist
        if ((_ownPick.Length > 0 ? _ownPick : _peerPick) is { Length: > 0 } pick) Send(Part.Studio, pick, "");
    }

    private void Send(Part part, string first, string second)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8);
        writer.Write(Kind);
        writer.Write(_day.Day);
        writer.Write((byte)part);
        writer.Write(first);
        writer.Write(second);
        _session.SendGameMessage(stream.ToArray());
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] != Kind || !_inEstate || _session.IsSolo || data.Length < 8 || _day.Day == 0 || BitConverter.ToInt32(data, 1) != _day.Day) return;
        try
        {
            using var reader = new BinaryReader(new MemoryStream(data, 5, data.Length - 5), Encoding.UTF8);
            var part = (Part)reader.ReadByte();
            string first = reader.ReadString(), second = reader.ReadString();
            if (first.Length is 0 or > MaxText || second.Length > MaxText) return;
            if (part == Part.Star)
            {
                if (!_own.Contains((first, second)) && _peers.Add((first, second))) _log.Detail($"Sternbild vom Mitspieler benutzt: {first}, {second}");
            }
            else if (part == Part.Studio && _peerPick.Length == 0 && _ownPick.Length == 0) _peerPick = first;
        }
        catch (Exception e) when (e is IOException or FormatException or ArgumentException)
        {
            _log.Unusual("Unlesbarer Hauszustand verworfen.");
        }
    }

#if DEV
    public void LogState() => _log.Detail($"Haus: Sterne eigen {_own.Count}, Mitspieler {_peers.Count}; Studio eigen '{_ownPick}', Mitspieler '{_peerPick}', Zustand {Fsms.Find(Overlay, Studio)?.ActiveStateName}; Vestibüle {_vestibules.Count}, offen gehalten {_held.Count}; Gegenstände: {string.Join(", ", _items.Lying)}");
    public void TestStar(string manager, string message) => _log.Detail($"Sternbild {manager}, {message}: {(Activate(manager, message) ? "wirkt" : "gesperrt")}");
#endif
}
