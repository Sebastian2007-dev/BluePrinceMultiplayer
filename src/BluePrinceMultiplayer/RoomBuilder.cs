using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppHutongGames.PlayMaker;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>Ein gebauter Raum: Name des Raum-Objekts im Vorrat, Rasterfeld (1 bis 45), Drehung und Kartenbild.</summary>
internal readonly record struct RoomPlacement(string Room, int Tile, int Rotation, string MapTexture)
{
    public const int Columns = 5, Ranks = 9;

    public bool IsValid => Room is { Length: > 0 } && Tile is >= 1 and <= Columns * Ranks && Rotation % 90 == 0;
    public int Column => (Tile - 1) % Columns;
    public int Rank => (Tile - 1) / Columns; // 0 = Reihe der Eingangshalle
}

/// <summary>
/// Baut einen Raum ohne Auswahlmenü. Füllt dazu die Platzier-FSM des Spiels und lässt sie den Raum selbst bauen,
/// damit Zähler, Vorrat und Karte stimmen. Das Spiel nutzt denselben Weg für festgelegte Räume.
/// </summary>
internal static class RoomBuilder
{
    private const string PlanObject = "PLAN MANAGEMENT";
    private const string GridObject = "THE GRID";
    private const string DayObject = "DAY";
    private const string DayRunningState = "Wait for Reset"; // vorher bereitet das Spiel den Tag noch vor
    private const string TileTag = "Grid Tile";
    private const string IdleState = "State 1";
    private const string BuildState = "Floor Plan 1 "; // Leerzeichen stammt aus dem Spiel
    private const string DiscardMethod = "Record_DiscardedRoom";

    /// <summary>Das Spiel hat den Tag fertig vorbereitet.</summary>
    public static bool IsDayRunning => Find(DayObject)?.ActiveStateName == DayRunningState;

    /// <summary>Der Tag läuft und es ist keine Raumauswahl offen.</summary>
    public static bool IsReady => IsDayRunning && Find(PlanObject)?.ActiveStateName == IdleState;

    /// <summary>Feld, für das gerade ein Raum ausgewählt wird, sonst 0.</summary>
    public static int DraftTile
    {
        get
        {
            var plan = Find(PlanObject);
            if (plan == null || plan.ActiveStateName == IdleState || Find(DayObject)?.ActiveStateName != DayRunningState) return 0;
            var tile = Find(GridObject)?.FsmVariables.GetFsmInt("Target Tile").Value ?? 0;
            return tile is >= 1 and <= RoomPlacement.Columns * RoomPlacement.Ranks ? tile : 0;
        }
    }

    /// <summary>Liefert null bei Erfolg, sonst den Grund.</summary>
    public static string Build(RoomPlacement placement)
    {
        if (!placement.IsValid) return "ungültige Angaben";
        var plan = Find(PlanObject);
        var grid = Find(GridObject);
        var helper = UnityEngine.Object.FindObjectOfType<RoomDraftHelper>();
        if (plan == null || grid == null || helper == null) return "Anwesen nicht geladen";
        if (plan.ActiveStateName != IdleState) return $"Raumauswahl läuft gerade ({plan.ActiveStateName})";
        if (GridManager.Instance.GetRoom(placement.Column, placement.Rank) != null) return $"Feld {placement.Tile} ist schon belegt";

        var engine = FindEngine(helper, placement.Room);
        if (engine == null) return $"Raum '{placement.Room}' unbekannt";
        var room = engine.GetComponent<PlayMakerFSM>();
        var tile = FindTile(placement.Tile);
        if (tile == null) return $"Feld {placement.Tile} nicht gefunden";

        var target = grid.FsmVariables;
        target.GetFsmInt("Target Tile").Value = placement.Tile;
        target.GetFsmInt("Taret Rank").Value = placement.Rank + 1; // Schreibfehler stammt aus dem Spiel
        target.GetFsmGameObject("TargetTile-Gameobject").Value = tile;

        var variables = plan.FsmVariables;
        variables.GetFsmGameObject("CURRENT DOOR").Value = null; // Türen bleiben zu, bis sie jemand öffnet
        variables.GetFsmGameObject("PLAN1 - ENGINE").Value = engine;
        variables.GetFsmString("PLAN1 - ROOM NAME").Value = room.FsmVariables.GetFsmString("ROOM NAME").Value;
        variables.GetFsmInt("PLAN1 - GEM COST").Value = 0;
        variables.GetFsmInt("PLAN1 - ROTATION AMOUNT").Value = placement.Rotation;
        variables.GetFsmTexture("PLAN1 - MAP").Value = FindTexture(room, placement.MapTexture);

        // Es wurden keine anderen Pläne abgelehnt, also auch keine in die Statistik schreiben.
        var discards = SetDiscardStatistics(plan, false);
        try { plan.Fsm.SetState(BuildState); }
        finally { if (discards) SetDiscardStatistics(plan, true); }
        return null;
    }

    /// <summary>Der zuletzt vom Spiel gebaute Raum. Nur gültig, während die FSM nach dem Bauen aufräumt.</summary>
    public static RoomPlacement ReadCurrent()
    {
        var plan = Find(PlanObject);
        var grid = Find(GridObject);
        if (plan == null || grid == null) return default;
        var variables = plan.FsmVariables;
        var pick = variables.GetFsmInt("Pick").Value;
        var engine = variables.GetFsmGameObject("PLAN1 - ENGINE").Value; // steht nach jeder Wahl in Plan 1
        var map = variables.GetFsmTexture("PLAN4 - MAP").Value;
        return new RoomPlacement(engine == null ? "" : engine.name, grid.FsmVariables.GetFsmInt("Target Tile").Value,
            variables.GetFsmInt($"PLAN{pick} - ROTATION AMOUNT").Value, map == null ? "" : map.name);
    }

    private static bool SetDiscardStatistics(PlayMakerFSM plan, bool enabled)
    {
        var changed = false;
        foreach (var state in plan.FsmStates)
        {
            if (state.Name != BuildState) continue;
            foreach (var action in state.Actions)
            {
                var call = action.TryCast<Il2CppHutongGames.PlayMaker.Actions.CallMethod>();
                if (call == null || call.methodName?.Value != DiscardMethod) continue;
                action.Enabled = enabled;
                changed = true;
            }
        }
        return changed;
    }

    private static GameObject FindEngine(RoomDraftHelper helper, string name)
    {
        foreach (var transform in helper.RoomSources.GetComponentsInChildren<Transform>(true))
            if (transform.name == name && transform.GetComponent<PlayMakerFSM>() != null) return transform.gameObject;
        return null;
    }

    private static GameObject FindTile(int number)
    {
        foreach (var tile in GameObject.FindGameObjectsWithTag(TileTag))
            if (tile.name == "Tile " + number) return tile;
        return null;
    }

    private static Texture FindTexture(PlayMakerFSM room, string name)
    {
        Texture any = null;
        foreach (var variable in room.FsmVariables.TextureVariables)
        {
            if (variable.Value == null) continue;
            if (variable.Value.name == name) return variable.Value;
            any ??= variable.Value;
        }
        return any;
    }

    private static readonly Dictionary<string, PlayMakerFSM> Found = new();

    private static PlayMakerFSM Find(string name)
    {
        if (Found.TryGetValue(name, out var known) && known != null) return known;
        var go = GameObject.Find("__SYSTEM/" + name);
        if (go == null) go = GameObject.Find(name);
        var fsm = go == null ? null : go.GetComponent<PlayMakerFSM>();
        Found[name] = fsm;
        return fsm;
    }
}
