using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppHutongGames.PlayMaker;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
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
    private const string DraftObject = "DRAFT UI";
    private const string DraftIdleState = "Listener";
    private const string DraftOpenState = "Animate In 2"; // bleibt so, bis ein Raum gewählt ist
    private const string PickState = "State 3"; // wartet auf die Wahl
    private const string OuterPickState = "Stand Alone Pick"; // ebenso, für den Raum draußen
    private const string PickerObject = "MASTER PICKER - OVERRIDE";
    private const string OuterDoorObject = "Standalone Door Code";
    private const string OuterSlotObject = "OUTER ROOM";
    private const string PlayerObject = "FPS Home/FPSController - Prince";
    private const string SelectorObject = "THE DRAFT/anchor/DRAFT UI/Draft Controller Selector";
    private const string OuterFlag = "Standalone";
    /// <summary>Kein Rasterfeld: der eine Raum draußen auf dem Gelände.</summary>
    public const int OuterTile = RoomPlacement.Columns * RoomPlacement.Ranks + 1;
    private const string BuildState = "Floor Plan 1 "; // Leerzeichen stammt aus dem Spiel
    private const string DiscardMethod = "Record_DiscardedRoom";

    /// <summary>Das Spiel hat den Tag fertig vorbereitet.</summary>
    public static bool IsDayRunning => Find(DayObject)?.ActiveStateName == DayRunningState;

    /// <summary>Der Tag läuft und es ist keine Raumauswahl offen.</summary>
    public static bool IsReady => IsDayRunning && IsPlanIdle && !IsDraftOpen;

    /// <summary>Gerade wird kein Raum ausgelost, gewählt oder gebaut.</summary>
    public static bool IsPlanIdle => Find(PlanObject)?.ActiveStateName == IdleState;

    /// <summary>Das Auswahlfenster öffnet sich, steht offen oder schließt sich. Es reagiert früher als die Platzier-FSM.</summary>
    public static bool IsDraftOpen => Find(DraftObject) is { } window && window.ActiveStateName != DraftIdleState;

    /// <summary>Alle Karten liegen, der Spieler kann wählen. Auch wahr, wenn die Platzier-FSM die Auswahl verpasst hat.</summary>
    public static bool IsDraftSettled => Find(DraftObject)?.ActiveStateName == DraftOpenState && Find(PlanObject)?.ActiveStateName is PickState or OuterPickState or IdleState;

    /// <summary>Feld, für das gerade ein Raum ausgewählt wird, sonst 0.</summary>
    public static int DraftTile
    {
        get
        {
            if (IsPlanIdle && !IsDraftOpen || !IsDayRunning) return 0;
            if (Find(PlanObject)?.FsmVariables.FindFsmBool(OuterFlag)?.Value == true) return OuterTile;
            var tile = Find(GridObject)?.FsmVariables.GetFsmInt("Target Tile").Value ?? 0;
            return tile is >= 1 and <= RoomPlacement.Columns * RoomPlacement.Ranks ? tile : 0;
        }
    }

    /// <summary>Schließt die eigene Auswahl ohne Wahl. Nur aufrufen, wenn <see cref="IsDraftSettled"/> gilt.</summary>
    public static void CancelDraft()
    {
        Find(PlanObject).Fsm.SetState(IdleState);
        Find(DraftObject).SendEvent("loop back");
        foreach (var name in new[] { PlanObject, PickerObject })
            if (Find(name)?.FsmVariables.FindFsmBool(OuterFlag) is { } outer) outer.Value = false;
    }

    /// <summary>
    /// Die drei Karten der offenen Auswahl, sonst null. Sie stehen schon fest, bevor sie auf dem Tisch liegen. So erfährt
    /// der Mitspieler früh, welche Räume er gerade nicht bekommen kann.
    /// </summary>
    private static readonly List<(FsmState State, Il2CppReferenceArray<FsmTransition> Transitions)> Locked = new();
    private static readonly HashSet<int> LockedCards = new();

    /// <summary>Macht eine Karte der offenen Auswahl unwählbar. Liefert ihre Nummer, 0 wenn sie es schon ist oder der Raum nicht dabei ist.</summary>
    public static int LockCard(string room)
    {
        if (!IsDraftSettled || Find(PlanObject) is not { } plan) return 0;
        for (var i = 1; i <= DraftOffer.Count; i++)
        {
            if (LockedCards.Contains(i) || plan.FsmVariables.FindFsmGameObject($"PLAN{i} - ENGINE")?.Value is not { } engine || engine.name != room || Find("DRAFT PLAN " + i) is not { } card) continue;
            foreach (var name in new[] { "Wait", "Hover" })
            {
                if (card.Fsm.GetState(name) is not { Transitions: { } ways } state) continue;
                Locked.Add((state, ways));
                state.Transitions = new Il2CppReferenceArray<FsmTransition>(System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Where(ways, way => way.EventName != "click")));
            }
            LockedCards.Add(i);
            return i;
        }
        return 0;
    }

    /// <summary>Nach der Auswahl, oder wenn neue Karten kommen.</summary>
    public static void UnlockCards()
    {
        foreach (var (state, ways) in Locked) state.Transitions = ways;
        Locked.Clear();
        LockedCards.Clear();
    }

    public static DraftOffer ReadOffer()
    {
        var plan = Find(PlanObject);
        if (plan == null || IsPlanIdle || !IsDraftOpen || !IsDayRunning) return null;
        var settled = IsDraftSettled;
        var variables = plan.FsmVariables;
        var cards = new DraftCard[DraftOffer.Count];
        for (var i = 1; i <= cards.Length; i++)
        {
            var engine = variables.FindFsmGameObject($"PLAN{i} - ENGINE")?.Value;
            var picture = variables.FindFsmTexture($"PLAN{i} - DRAFT")?.Value;
            var map = variables.FindFsmTexture($"PLAN{i} - MAP")?.Value;
            var cost = variables.FindFsmInt($"PLAN{i} - GEM COST") ?? variables.FindFsmInt($"PLAN{i} - GEMCOST"); // Schreibweise wechselt im Spiel
            cards[i - 1] = new DraftCard(engine == null ? "" : engine.name, picture == null ? "" : picture.name, map == null ? "" : map.name,
                variables.FindFsmString($"PLAN{i} - ROOM NAME")?.Value ?? "", (byte)Mathf.Clamp(cost?.Value ?? 0, 0, 99));
        }
        var hovered = 0;
        for (var i = 1; i <= cards.Length && settled; i++)
            if (Find("DRAFT PLAN " + i)?.ActiveStateName.StartsWith("Hover") == true) hovered = i;
        return new DraftOffer(cards, (byte)hovered);
    }

    /// <summary>Notausgang: beendet jede Auswahl in jedem Zustand und gibt den Spieler frei.</summary>
    public static void Unstick()
    {
        if (!IsDayRunning) return;
        if (Find(DraftObject) is { } window)
        {
            if (window.ActiveStateName == DraftOpenState) window.SendEvent("loop back");
            else if (window.ActiveStateName != DraftIdleState) window.Fsm.SetState(DraftIdleState);
            if (window.FsmVariables.FindFsmBool("are drafting") is { } drafting) drafting.Value = false; // sonst bleibt der Spieler eingefroren
        }
        if (Find(PlanObject) is { } plan && plan.ActiveStateName != IdleState) plan.Fsm.SetState(IdleState);
        foreach (var name in new[] { PlanObject, PickerObject })
            if (Find(name)?.FsmVariables.FindFsmBool(OuterFlag) is { } outer) outer.Value = false;
        Find(PlayerObject)?.SendEvent("UnFreeze");
    }

    /// <summary>Zustand der Raumauswahl für das Protokoll.</summary>
    public static string Describe()
    {
        var text = new System.Text.StringBuilder($"tile {DraftTile}");
        foreach (var name in new[] { DraftObject, PlanObject, PickerObject, "DRAFT PLAN 1", "DRAFT PLAN 2", "DRAFT PLAN 3", SelectorObject, PlayerObject })
        {
            var fsm = Find(name);
            text.Append($"; {name[(name.LastIndexOf('/') + 1)..]}: {(fsm == null ? "?" : fsm.ActiveStateName)}");
        }
        return text.ToString();
    }

    /// <summary>Der heute draußen gezogene Raum als Anzeigename und Raum-Objekt, sonst null.</summary>
    public static (string Title, string Engine)? OuterRoom
    {
        get
        {
            var door = Find(OuterDoorObject);
            if (door == null || door.FsmVariables.FindFsmBool("outer drafted")?.Value != true) return null;
            var title = door.FsmVariables.FindFsmString("Room Name")?.Value;
            var engine = Find(OuterSlotObject)?.FsmVariables.FindFsmGameObject("Room Engine")?.Value;
            return string.IsNullOrEmpty(title) ? null : (title, engine == null ? "" : engine.name);
        }
    }

    /// <summary>Stellt den Raum draußen auf und öffnet dessen Tür, wie nach einer eigenen Wahl.</summary>
    public static string BuildOuter(string title, string engineName)
    {
        var door = Find(OuterDoorObject);
        var slot = Find(OuterSlotObject);
        if (door == null) return "outer door not found";
        if (OuterRoom != null) return "an outer room is already there";
        var helper = UnityEngine.Object.FindObjectOfType<RoomDraftHelper>();
        var engine = helper == null ? null : FindEngine(helper, engineName);
        door.FsmVariables.GetFsmString("Room Name").Value = title;
        if (slot != null)
        {
            slot.FsmVariables.GetFsmString("ROOM NAME").Value = title;
            if (engine != null) slot.FsmVariables.GetFsmGameObject("Room Engine").Value = engine;
        }
        if (engine != null) ShowOuter(engine.GetComponent<PlayMakerFSM>());
        door.Fsm.SetState("State 10");
        return null;
    }

    private const string OuterMap = "UI OVERLAY CAM/MENU", OuterSign = "OUTER SIGN", OuterKnown = "?Outer Room", OuterSlot = "Blue Print /Tile Hovers/OUTER ROOM";

    /// <summary>Bild und Schild des Raums auf dem Hausplan. Das macht das Spiel sonst schon bei der Auswahl.</summary>
    private static void ShowOuter(PlayMakerFSM engine)
    {
        if (Fsms.Find("Global Persitent Manager")?.FsmVariables.FindFsmBool(OuterKnown) is { } known) known.Value = true;
        var menu = GameObject.Find(OuterMap);
        var picture = engine.FsmVariables.FindFsmTexture("NORTH")?.Value;
        if (menu == null) return;
        foreach (var part in menu.GetComponentsInChildren<Transform>(true))
        {
            if (part.name == OuterSign) part.gameObject.SetActive(true);
            else if (part.name == OuterSlotObject && picture != null && part.GetComponent<MeshRenderer>() is { } renderer)
            {
                renderer.material.mainTexture = picture;
                renderer.enabled = true;
            }
        }
    }

    /// <summary>Die Tür draußen, null solange das Gelände nicht geladen ist.</summary>
    public static PlayMakerFSM OuterDoor => Find(OuterDoorObject);

    /// <summary>Der Raum einer Karte, wie er auf dem Hausplan läge. Null, wenn es das Bild hier nicht gibt.</summary>
    public static Texture FindMap(DraftCard card)
    {
        var helper = UnityEngine.Object.FindObjectOfType<RoomDraftHelper>();
        var engine = helper == null ? null : FindEngine(helper, card.Room);
        var map = engine == null ? null : FindTexture(engine.GetComponent<PlayMakerFSM>(), card.Map);
        return map != null && map.name == card.Map ? map : null;
    }

    /// <summary>Wie der Raum draußen auf dem Hausplan liegt. Er hat nur eine Richtung.</summary>
    public static Texture FindOuterMap(string room)
    {
        var helper = UnityEngine.Object.FindObjectOfType<RoomDraftHelper>();
        var engine = helper == null ? null : FindEngine(helper, room);
        return engine == null ? null : engine.GetComponent<PlayMakerFSM>().FsmVariables.FindFsmTexture("NORTH")?.Value;
    }

    /// <summary>Der Platz des Raums draußen auf dem Hausplan.</summary>
    public static Transform FindOuterSlot() => GameObject.Find(OuterMap)?.transform.Find(OuterSlot);

    /// <summary>Das Bild eines Raums auf dem Hausplan, passend gedreht. Null, wenn es fehlt.</summary>
    public static Texture FindMap(RoomPlacement room) => FindMap(new DraftCard(room.Room, "", room.MapTexture, "", 0));

    /// <summary>Tür, durch die der zuletzt gezogene Raum gewählt wurde (x und z).</summary>
    public static Vector2? CurrentDoor
    {
        get
        {
            var door = Find(PlanObject)?.FsmVariables.GetFsmGameObject("CURRENT DOOR").Value;
            return door == null ? null : new Vector2(door.transform.position.x, door.transform.position.z);
        }
    }

    /// <summary>Liefert null bei Erfolg, sonst den Grund.</summary>
    public static string Build(RoomPlacement placement)
    {
        if (!placement.IsValid) return "invalid data";
        var plan = Find(PlanObject);
        var grid = Find(GridObject);
        var helper = UnityEngine.Object.FindObjectOfType<RoomDraftHelper>();
        if (plan == null || grid == null || helper == null) return "estate not loaded";
        if (plan.ActiveStateName != IdleState) return $"drafting in progress ({plan.ActiveStateName})";
        if (GridManager.Instance.GetRoom(placement.Column, placement.Rank) != null) return $"tile {placement.Tile} is already taken";

        var engine = FindEngine(helper, placement.Room);
        if (engine == null) return $"unknown room {placement.Room}";
        var room = engine.GetComponent<PlayMakerFSM>();
        var tile = FindTile(placement.Tile);
        if (tile == null) return $"tile {placement.Tile} not found";

        var target = grid.FsmVariables;
        target.GetFsmInt("Target Tile").Value = placement.Tile;
        target.GetFsmInt("Taret Rank").Value = placement.Rank + 1; // Schreibfehler stammt aus dem Spiel
        target.GetFsmGameObject("TargetTile-Gameobject").Value = tile;

        var variables = plan.FsmVariables;
        variables.GetFsmGameObject("CURRENT DOOR").Value = null; // die eigene letzte Tür hat damit nichts zu tun
        variables.GetFsmGameObject("PLAN1 - ENGINE").Value = engine;
        variables.GetFsmString("PLAN1 - ROOM NAME").Value = room.FsmVariables.GetFsmString("ROOM NAME").Value;
        variables.GetFsmInt("PLAN1 - GEM COST").Value = 0;
        variables.GetFsmInt("PLAN1 - ROTATION AMOUNT").Value = placement.Rotation;
        variables.GetFsmTexture("PLAN1 - MAP").Value = FindTexture(room, placement.MapTexture);

        // Es wurden keine anderen Pläne abgelehnt, also auch keine in die Statistik schreiben.
        SetMenuSignal(false);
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

    private const string MapState = "Map Update Code", MenuObject = "MENU", MenuSignal = "enable";
    private static bool _menuMuted;

    /// <summary>
    /// Nach jeder Wahl schaltet das Spiel das Kartenmenü wieder frei. Beim Raum des Mitspielers war es nie gesperrt: Ist die
    /// Karte dann offen, klappt sie zu, ohne den Spieler freizugeben, und er bleibt eingefroren.
    /// </summary>
    private static void SetMenuSignal(bool enabled)
    {
        var plan = Find(PlanObject);
        if (plan == null) return;
        foreach (var state in plan.FsmStates)
        {
            if (state.Name != MapState) continue;
            foreach (var action in state.Actions)
            {
                var send = action?.TryCast<Il2CppHutongGames.PlayMaker.Actions.SendEvent>();
                if (send?.sendEvent?.Name != MenuSignal || send.eventTarget?.gameObject?.GameObject?.Value?.name != MenuObject) continue;
                action.Enabled = enabled;
                _menuMuted = !enabled;
            }
        }
    }

    /// <summary>Ist der Raum des Mitspielers fertig, gilt für die eigene Wahl wieder der normale Ablauf. In jedem Bild aufrufen.</summary>
    public static void RestoreMenuSignal()
    {
        if (_menuMuted && IsPlanIdle) SetMenuSignal(true);
    }

    /// <summary>Neue Szene, neue Objekte.</summary>
    public static void SceneLoaded() => _menuMuted = false;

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

    private const string RemoveState = "Remove from Plan Categories";

    /// <summary>
    /// Die Vorratslisten nach Lage und Seltenheit, aus denen das Spiel zieht. Jeder gebaute Raum fällt je Liste einmal heraus,
    /// deshalb nennt der Schritt, der das tut, sie alle.
    /// </summary>
    public static List<Il2CppSystem.Collections.ArrayList> PlanLists()
    {
        var lists = new List<Il2CppSystem.Collections.ArrayList>();
        var plan = Find(PlanObject);
        if (plan == null) return lists;
        foreach (var state in plan.FsmStates)
        {
            if (state.Name != RemoveState) continue;
            foreach (var action in state.Actions)
            {
                var remove = action.TryCast<Il2CppHutongGames.PlayMaker.Actions.ArrayListRemove>();
                var holder = remove == null ? null : plan.Fsm.GetOwnerDefaultTarget(remove.gameObject);
                if (holder == null) continue;
                foreach (var proxy in holder.GetComponents<PlayMakerArrayListProxy>())
                    if (proxy.referenceName == remove.reference?.Value && proxy.arrayList != null) lists.Add(proxy.arrayList);
            }
        }
        return lists;
    }

    private const string PoolObject = "__SYSTEM/THE DRAFT/PLAN PICKER";

    /// <summary>
    /// Nimmt einen im Drafting Studio gewählten Raum noch heute in den Vorrat auf. Das Spiel hat dafür je Raum einen Schritt
    /// "Dormitory Add" in einer langen Kette. Die ganze Kette zählt aber auch Tage weiter, deshalb nur die Listen dieses Schritts.
    /// </summary>
    public static int AddToPool(string room)
    {
        var picker = Fsms.Find(PoolObject);
        if (picker == null) return 0;
        var count = 0;
        foreach (var state in picker.FsmStates)
        {
            if (!state.Name.Equals(room + " Add", StringComparison.OrdinalIgnoreCase)) continue;
            if (picker.FsmVariables.FindFsmBool(state.Name + "ed") is { } added)
            {
                if (added.Value) return 0; // war schon im Vorrat
                added.Value = true;
            }
            foreach (var action in state.Actions)
            {
                var add = action?.TryCast<Il2CppHutongGames.PlayMaker.Actions.ArrayListAdd>();
                var holder = add == null ? null : picker.Fsm.GetOwnerDefaultTarget(add.gameObject);
                if (holder == null) continue;
                var reference = add.reference?.Value ?? "";
                foreach (var proxy in holder.GetComponents<PlayMakerArrayListProxy>())
                {
                    if (reference.Length > 0 && proxy.referenceName != reference || proxy.arrayList == null) continue;
                    proxy.arrayList.Add((Il2CppSystem.String)room);
                    count++;
                    break;
                }
            }
        }
        return count;
    }

    public static GameObject FindEngine(RoomDraftHelper helper, string name)
    {
        foreach (var transform in helper.RoomSources.GetComponentsInChildren<Transform>(true))
            if (transform.name == name && transform.GetComponent<PlayMakerFSM>() != null) return transform.gameObject;
        return null;
    }

    private static PlayMakerFSM EngineOf(string name)
    {
        var helper = UnityEngine.Object.FindObjectOfType<RoomDraftHelper>();
        var engine = helper == null ? null : FindEngine(helper, name);
        return engine == null ? null : engine.GetComponent<PlayMakerFSM>();
    }

    /// <summary>Namen aller Räume, die das Spiel kennt.</summary>
    public static List<string> AllRooms()
    {
        var names = new List<string>();
        var helper = UnityEngine.Object.FindObjectOfType<RoomDraftHelper>();
        if (helper == null) return names;
        foreach (var fsm in helper.RoomSources.GetComponentsInChildren<PlayMakerFSM>(true))
            if (fsm.FsmVariables.FindFsmString("ROOM NAME") != null && !names.Contains(fsm.name)) names.Add(fsm.name);
        names.RemoveAll(name => char.IsDigit(name[^1]) && names.Contains(name.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9'))); // NURSERY10 neben NURSERY
        names.Sort();
        return names;
    }

    public static string TitleOf(string room) => EngineOf(room)?.FsmVariables.FindFsmString("ROOM NAME")?.Value;

    /// <summary>Die Vorlage des Raums, ungedreht.</summary>
    public static Room PrefabOf(string room) => EngineOf(room)?.FsmVariables.FindFsmGameObject("Room Prefab")?.Value is { } prefab && prefab != null ? prefab.GetComponent<Room>() : null;

    /// <summary>Name des Kartenbilds, passend gedreht.</summary>
    public static string MapOf(string room, int rotation) =>
        EngineOf(room)?.FsmVariables.FindFsmTexture(rotation switch { 90 => "EAST", 180 => "SOUTH", 270 => "WEST", _ => "NORTH" })?.Value is { } map && map != null ? map.name : "";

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
