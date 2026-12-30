using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using Il2Cpp;
using Il2CppHutongGames.PlayMaker;
using Il2CppHutongGames.PlayMaker.Actions;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Schreibt mit, was das Spiel beim Ziehen und Platzieren von Räumen tut. Greift nicht ein.
/// Rund um eine Raumauswahl werden zusätzlich alle Zustandswechsel der PlayMaker-FSMs festgehalten,
/// weil die Abläufe zwischen den C#-Methoden dort liegen.
/// </summary>
internal static class RoomObserver
{
    private const float TraceSeconds = 6f;
    private const int MaxTraceLines = 20000;

    private static MelonLogger.Instance _log;
    private static StreamWriter _file;
    private static bool _patched;
    private static float _traceUntil;
    private static int _traceLines;

    public static bool Enabled { get; private set; }

    public static void Toggle(HarmonyLib.Harmony harmony, MelonLogger.Instance log)
    {
        _log = log;
        if (Enabled)
        {
            Enabled = false;
            _file.Dispose();
            _log.Detail("Raum-Beobachter aus.");
            return;
        }

        try
        {
            var path = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "BluePrinceMultiplayer-raeume.log");
            _file = new StreamWriter(path) { AutoFlush = true };
            _traceLines = 0;
            if (!_patched) Patch(harmony);
            _patched = true;
            Enabled = true;
            _log.Detail($"Raum-Beobachter an: {path}");
            WriteGrid();
        }
        catch (Exception e)
        {
            _log.Fault($"Raum-Beobachter: {e}");
        }
    }

    private static void Patch(HarmonyLib.Harmony harmony)
    {
        Hook(harmony, typeof(RoomDraftHelper), nameof(RoomDraftHelper.StartDraft), nameof(OnStartDraft));
        Hook(harmony, typeof(RoomDraftHelper), nameof(RoomDraftHelper.StartRedraft), nameof(OnStartRedraft));
        Hook(harmony, typeof(RoomDraftHelper), nameof(RoomDraftHelper.RedraftSlot), nameof(OnRedraftSlot));
        Hook(harmony, typeof(RoomDraftContext), nameof(RoomDraftContext.PickRoomFromSlot), nameof(OnPick));
        Hook(harmony, typeof(BP_LoadRoom), nameof(BP_LoadRoom.OnEnter), nameof(OnLoadRoom));
        Hook(harmony, typeof(GridManager), nameof(GridManager.AutoRegisterRoom), nameof(OnRegister));
        Hook(harmony, typeof(RoomStats), nameof(RoomStats.RoomDrafted), nameof(OnDrafted));
        Hook(harmony, typeof(RoomStats), nameof(RoomStats.RoomDiscarded), nameof(OnDiscarded));
        Hook(harmony, typeof(Fsm), nameof(Fsm.EnterState), nameof(OnEnterState));
    }

    /// <summary>Ein fehlender Einhängepunkt soll die übrigen nicht verhindern.</summary>
    private static void Hook(HarmonyLib.Harmony harmony, Type type, string method, string postfix)
    {
        try
        {
            harmony.Patch(AccessTools.Method(type, method),
                postfix: new HarmonyMethod(typeof(RoomObserver).GetMethod(postfix, BindingFlags.NonPublic | BindingFlags.Static)));
        }
        catch (Exception e)
        {
            _log.Unusual($"Nicht beobachtbar: {type.Name}.{method}: {e.Message}");
        }
    }

    private static void OnStartDraft(RoomDraftHelper __instance) => Event(() => $"StartDraft, Rang {__instance._rankNum}", true);
    private static void OnStartRedraft() => Event(() => "StartRedraft", true);
    private static void OnRedraftSlot(int __0, RoomCostType __1, GameObject __result) => Event(() => $"RedraftSlot {__0} ({__1}) -> {Name(__result)}", true);

    private static void OnPick(int __0, RoomCostType __1, bool __2, bool __3, RoomCard __result) => Event(() =>
    {
        var room = __result?.Template;
        return $"PickRoomFromSlot {__0} ({__1}, mischen {__2}, Filter {__3}) -> " + (room == null
            ? "nichts"
            : $"{Name(room.SourceGameobject)}, Prefab {Name(room.Prefab)}, Edelsteine {room.GemCost}, Seltenheit {room.Rarity}, Vorrat {room.PoolCount}");
    }, true);

    private static void OnLoadRoom(BP_LoadRoom __instance) => Event(() =>
    {
        var target = __instance.spawnTransform?.Value;
        return $"LoadRoom '{__instance.reference?.Value}' bei {Name(target)} {(target == null ? "" : target.transform.position.ToString())}, " +
               $"Drehung {__instance.spawnRotationY?.Value}, warten {__instance.waitForLoaded}, FSM {Owner(__instance.Fsm)}";
    }, true);

    private static void OnRegister(GridManager __instance, Room __0, bool __1) => Event(() => $"Registriert (snap {__1}): {Describe(__instance, __0)}", true);
    private static void OnDrafted(int __0, int __1) => Event(() => $"Statistik: gebaut {(RoomID)__0}, Edelsteine {__1}", false);
    private static void OnDiscarded(int __0) => Event(() => $"Statistik: abgelehnt {(RoomID)__0}", false);

    private static void OnEnterState(Fsm __instance, FsmState __0)
    {
        if (!Enabled || Time.realtimeSinceStartup > _traceUntil || _traceLines >= MaxTraceLines) return;
        _traceLines++;
        Event(() => $"    FSM {Owner(__instance)} -> {__0?.Name}", false);
    }

    /// <summary>Läuft mitten im Spielcode: Ausnahmen dürfen nicht dorthin gelangen.</summary>
    private static void Event(Func<string> text, bool trace)
    {
        if (!Enabled) return;
        try
        {
            if (trace) _traceUntil = Time.realtimeSinceStartup + TraceSeconds;
            _file.WriteLine($"{Time.realtimeSinceStartup:0.000} [{Time.frameCount}] {text()}");
        }
        catch (Exception e)
        {
            _log.Unusual($"Raum-Beobachter: {e.Message}");
        }
    }

    private static void WriteGrid()
    {
        var grid = GridManager.Instance;
        if (grid == null) return;
        Event(() => $"Raster {grid.Cells.x}x{grid.Cells.y}, Raumgröße {grid.RoomSize}", false);
        foreach (var room in grid.InstantiatedRoomList) Event(() => "Vorhanden: " + Describe(grid, room), false);
    }

    public static string Describe(GridManager grid, Room room)
    {
        if (room == null) return "null";
        var transform = room.transform;
        var cell = grid.CalculateCell(transform.position);
        return $"{room.name}, Typ {room.RoomType}, Zelle {cell.x:0.##}/{cell.y:0.##}, Position {transform.position.ToString()}, " +
               $"Drehung {transform.eulerAngles.y:0}, unter {Name(transform.parent == null ? null : transform.parent.gameObject)}";
    }

    private static string Owner(Fsm fsm) => fsm == null ? "null" : $"{fsm.GameObjectName}/{fsm.Name}";
    private static string Name(GameObject go) => go == null ? "null" : go.name;
}
