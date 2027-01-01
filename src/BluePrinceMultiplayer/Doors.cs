using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppHutongGames.PlayMaker;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Die Türen, hinter denen Räume gezogen werden. Sperrt sie, solange ein Mitspieler oder das Spiel an ihrem Feld arbeitet,
/// und öffnet sie, wenn dahinter ein Raum des Mitspielers steht.
/// </summary>
internal sealed class Doors
{
    private const string DoorObject = "Door Code";
    private const float SamePlace = 0.5f;
    private const string OpenEvent = "Open Sesame";
    private const string CheckEvent = "checkdoors"; // die Tür sieht selbst nach, ob hinter ihr ein Raum steht

    private sealed class Door
    {
        public PlayMakerFSM Fsm;
        // Jedes Mal neu suchen: Die Tür bekommt ihre Variablen aus einer Vorlage, wenn der Raum zum ersten Mal zu sehen ist.
        public FsmGameObject Target => Fsm.FsmVariables.FindFsmGameObject("TargetTile");
        public float OpenSince; // seit wann das Türblatt aufgehen soll
        public bool Repaired;
        public List<(PlayMakerFSM Leaf, Quaternion Closed)> Leaves;
        public Vector3 Position;
        public bool Outer; // die eine Tür draußen
        public bool Blocked;
        public float LostSince; // seit wann sie erledigt ist oder hängt, obwohl hinter ihr nichts steht
        public List<(FsmTransition Click, FsmState Normal, FsmState Wait)> Clicks;

        /// <summary>Feld hinter der Tür, 0: noch unbekannt.</summary>
        public int Tile => Outer ? RoomBuilder.OuterTile : Target?.Value is { } target && target != null && target.name.StartsWith("Tile ") && int.TryParse(target.name[5..], out var tile) ? tile : 0;
        public bool LeadsTo(int tile) => tile != 0 && Tile == tile;
    }

    private readonly List<Door> _doors = new();

    /// <summary>Beim Szenenwechsel: Die Türen gibt es nicht mehr.</summary>
    public void Forget() => _doors.Clear();

    public void Add(Room room)
    {
        foreach (var fsm in room.GetComponentsInChildren<PlayMakerFSM>(true))
        {
            if (fsm.gameObject.name != DoorObject) continue;
            var leaves = new List<(PlayMakerFSM, Quaternion)>();
            foreach (var part in fsm.GetComponentsInChildren<PlayMakerFSM>(true))
                if (part.gameObject != fsm.gameObject) leaves.Add((part, part.transform.localRotation));
            _doors.Add(new Door { Fsm = fsm, Position = fsm.transform.position, Leaves = leaves });
        }
    }

    /// <summary>Mehrfacher Aufruf ist unschädlich.</summary>
    public void AddOuter(PlayMakerFSM door)
    {
        if (door == null) return;
        foreach (var known in _doors)
            if (known.Outer && known.Fsm != null) return;
        _doors.Add(new Door { Fsm = door, Outer = true, Position = door.transform.position });
    }

    /// <summary>Gesperrte Türen führen den Klick in ihren Wartezustand zurück. Regelmäßig aufrufen, neue Türen kennen ihr Feld erst später.</summary>
    public void Block(HashSet<int> tiles, bool all)
    {
        for (var i = _doors.Count - 1; i >= 0; i--)
        {
            var door = _doors[i];
            if (door.Fsm == null) { _doors.RemoveAt(i); continue; }
            var blocked = all || tiles.Count > 0 && tiles.Contains(door.Tile);
            if (door.Clicks is { Count: > 0 } known && door.Fsm.Fsm.GetState(known[0].Normal.Name)?.Pointer != known[0].Normal.Pointer)
            {
                door.Clicks = null; // das Spiel hat den Automaten der Tür ausgetauscht
                door.Blocked = false;
            }
            if (blocked == door.Blocked) continue;
            if (door.Clicks == null)
            {
                var clicks = FindClicks(door.Fsm);
                if (clicks.Count == 0) continue; // noch ohne Vorlage
                door.Clicks = clicks;
            }
            foreach (var (click, normal, wait) in door.Clicks)
            {
                var state = blocked ? wait : normal;
                click.ToState = state.Name;
                click.ToFsmState = state;
            }
            door.Blocked = blocked;
        }
    }

    private static List<(FsmTransition, FsmState, FsmState)> FindClicks(PlayMakerFSM fsm)
    {
        var clicks = new List<(FsmTransition, FsmState, FsmState)>();
        foreach (var state in fsm.FsmStates)
        {
            var (trigger, waitName) = state.Name switch
            {
                "Wait" or "Hover" => ("click", "Wait"),
                "Wait 2" or "Hover 2" => ("click", "Wait 2"),
                "Wait Security" => ("Open Security", "Wait Security"),
                _ => (null, null),
            };
            if (trigger == null) continue;
            FsmState wait = null;
            foreach (var other in fsm.FsmStates)
                if (other.Name == waitName || waitName == "Wait" && other.Name == "Off") wait = other; // "Off": die Tür draußen
            foreach (var transition in state.Transitions)
            {
                if (transition.EventName != trigger) continue;
                var normal = transition.ToFsmState;
                if (normal == null)
                    foreach (var other in fsm.FsmStates)
                        if (other.Name == transition.ToState) normal = other;
                if (normal != null && wait != null) clicks.Add((transition, normal, wait));
            }
        }
        return clicks;
    }

    /// <summary>Eine Tür wurde gerade angeklickt, die Raumauswahl öffnet sich im nächsten Bild.</summary>
    public bool IsClickPending()
    {
        foreach (var door in _doors)
            if (door.Fsm != null && door.Fsm.ActiveStateName is "Lock Check" or "Lock Check 2" or "Foyer" or "Send Freeze" or "Security - Send Freeze 2"
                or "Lock Animation" or "Locked" or "Secret Passage" or "Library" or "Secret Garden" or "Room 8") return true; // auch das Fenster am Schloss führt zur Auswahl
        return false;
    }

    /// <summary>Öffnet die Tür, durch die der Mitspieler den Raum gezogen hat, ohne die übliche Wartezeit.</summary>
    public void Open(Vector2 position)
    {
        foreach (var door in _doors)
        {
            if (door.Fsm == null || Mathf.Abs(door.Position.x - position.x) + Mathf.Abs(door.Position.z - position.y) > SamePlace) continue;
            foreach (var part in door.Fsm.GetComponentsInChildren<PlayMakerFSM>())
                if (part.gameObject != door.Fsm.gameObject) part.SendEvent(OpenEvent); // Türblatt; ein zweites Öffnen übergeht es
        }
    }

    /// <summary>
    /// Das Spiel ruft beim Bauen nur wartende Türen auf. Wer gerade am Schloss oder in der Raumauswahl stand,
    /// bliebe sonst vor einer geschlossenen Tür eingefroren.
    /// </summary>
    public void OpenMissed(int tile, bool idle)
    {
        foreach (var door in _doors)
        {
            if (door.Fsm == null || !door.LeadsTo(tile)) continue;
            switch (door.Fsm.ActiveStateName)
            {
                case "Wait" or "Hover" or "Wait 2" or "Hover 2" or "Wait Security":
                    door.Fsm.SendEvent(CheckEvent);
                    break;
                case Opening:
                    if (door.OpenSince == 0f) door.OpenSince = Time.realtimeSinceStartup;
                    else if (Time.realtimeSinceStartup - door.OpenSince > OpenSeconds) Force(door);
                    break;
                case "State Hooper" or "Secret Hooper" or "Library Hooper" when idle:
                    door.Fsm.SendEvent(OpenEvent); // gibt auch den Spieler wieder frei
                    break;
            }
        }
        CloseLock(tile);
    }

    private const string Opening = "Open z Door";
    private const float OpenSeconds = 4f;

    /// <summary>
    /// Steht hinter der Tür ein Raum, geht ihr Türblatt nach kurzer Zeit auf. War der Raum in genau diesem Moment
    /// ausgeblendet, ging das Signal verloren und die Tür bliebe für immer zu.
    /// </summary>
    private void Force(Door door)
    {
        if (door.Repaired || door.Leaves == null || !door.Fsm.gameObject.activeInHierarchy) return;
        foreach (var (leaf, closed) in door.Leaves)
        {
            // Ein ausgeblendetes Türblatt kommt dran, sobald es wieder zu sehen ist
            if (leaf == null || !leaf.gameObject.activeInHierarchy) continue;
            if (Quaternion.Angle(leaf.transform.localRotation, closed) > 5f) { door.Repaired = true; continue; }
            string open = null;
            foreach (var state in leaf.FsmStates)
                foreach (var way in state.Transitions)
                    if (way.EventName == OpenEvent) open = way.ToState;
            if (open == null) continue;
            leaf.Fsm.SetState(open);
            door.Repaired = true;
            Repairs++;
        }
    }

    // Endzustände einer geöffneten Tür und Prüfungen, die sonst sofort weiterlaufen
    private static readonly HashSet<string> Finished = new()
    {
        "Open Door", "Open Door 2", "Open Door 3", "Unfreeze", "State 13", "State 14", "Security 2", "State 7", "State 9", Opening,
        "CHECK DOORS 2", "sec check", "precheck", "Stall the Call 2", "State 11", "State 12", "Security", "State 4", "Boiler Door",
    };
    private const float LostSeconds = 3f;

    /// <summary>
    /// Eine Tür gilt als geöffnet oder hängt in einer Prüfung, hinter ihr steht aber kein Raum: Sie ließe sich nie wieder anklicken.
    /// Sie wird geschlossen und wartet wieder. Nur aufrufen, wenn gerade nichts ausgewählt oder gebaut wird.
    /// </summary>
    public string ReviveLost(Func<int, bool> isEmpty)
    {
        var now = Time.realtimeSinceStartup;
        foreach (var door in _doors)
        {
            if (door.Fsm == null || door.Outer) continue;
            var state = door.Fsm.ActiveStateName ?? "";
            if (!Finished.Contains(state) || !door.Fsm.gameObject.activeInHierarchy || door.Target?.Value is not { } target || target == null
                || !target.name.StartsWith("Tile ") || !int.TryParse(target.name[5..], out var tile) || !isEmpty(tile)) { door.LostSince = 0f; continue; }
            if (door.LostSince == 0f) door.LostSince = now;
            if (now - door.LostSince < LostSeconds) continue;
            door.LostSince = door.OpenSince = 0f;
            door.Repaired = false;
            foreach (var (leaf, closed) in door.Leaves ?? new())
            {
                if (leaf == null || Quaternion.Angle(leaf.transform.localRotation, closed) < 1f) continue;
                leaf.Fsm.SetState(leaf.Fsm.StartState);
                leaf.transform.localRotation = closed;
            }
            door.Fsm.Fsm.SetState(door.Fsm.FsmVariables.FindFsmBool("Security")?.Value == true ? "Wait Security" : "Wait 2");
            return $"door to tile {tile} was dead in '{state}', revived";
        }
        return null;
    }

    /// <summary>Hat dieser Klick eine gesperrte Tür getroffen? Null: Es ist keine dieser Türen.</summary>
    public (bool Blocked, string Place, int Tile)? Clicked(Fsm fsm)
    {
        foreach (var door in _doors)
            if (door.Fsm != null && door.Fsm.Fsm.Pointer == fsm.Pointer) return (door.Blocked, door.Outer ? "outside" : door.Target?.Value?.name ?? "?", door.Tile);
        return null;
    }

    /// <summary>So viele Türblätter mussten nachträglich geöffnet werden.</summary>
    public int Repairs { get; private set; }

    /// <summary>Schließt das Fenster "Tür verschlossen" vor diesem Feld und gibt den Spieler frei.</summary>
    public void CloseLock(int tile)
    {
        foreach (var door in _doors)
            if (door.Fsm != null && door.Fsm.ActiveStateName == "Locked" && door.LeadsTo(tile)) door.Fsm.SendEvent("disable");
    }

    /// <summary>Eine Tür wartet auf das Ende der Raumauswahl; solange ist der Spieler eingefroren.</summary>
    public bool IsAnyWaiting()
    {
        foreach (var door in _doors)
            if (door.Fsm != null && door.Fsm.ActiveStateName is "State Hooper" or "Secret Hooper" or "Library Hooper") return true;
        return false;
    }

    /// <summary>Nach einer abgebrochenen Raumauswahl: Die Tür wartet wieder und der Spieler kann sich bewegen.</summary>
    public void Reset()
    {
        foreach (var door in _doors)
            if (door.Fsm != null && door.Fsm.ActiveStateName is "State Hooper" or "Secret Hooper" or "Library Hooper")
            {
                if (!door.Outer) { door.Fsm.Fsm.SetState("Reset"); continue; }
                door.Fsm.Fsm.SetState("Off");
                Fsms.Find("__SYSTEM/FPS Home", "FPSController - Prince")?.SendEvent("UnFreeze");
            }
    }

#if DEV
    /// <summary>Wohin führt ein Klick auf jede Tür gerade, und kennt die Sperre noch denselben Automaten?</summary>
    public IEnumerable<string> Describe()
    {
        foreach (var door in _doors)
        {
            if (door.Fsm == null) continue;
            var ways = new List<string>();
            foreach (var (click, _, wait) in FindClicks(door.Fsm))
            {
                var known = door.Clicks?.Exists(entry => entry.Click.Pointer == click.Pointer) == true;
                ways.Add($"{click.ToState}{(click.ToFsmState?.Name is { } name && name != click.ToState ? "!" + name : "")}{(known ? "" : " fremd")}");
            }
            yield return $"Tür {door.Position.ToString("0.0")} nach {door.Target?.Value?.name}: {door.Fsm.ActiveStateName}, gesperrt {door.Blocked}, gemerkt {door.Clicks?.Count ?? -1}, Klick -> {string.Join(", ", ways)}";
        }
    }
#endif
}
