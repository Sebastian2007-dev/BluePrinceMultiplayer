using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppHutongGames.PlayMaker;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Die Türen, hinter denen Räume gezogen werden. Sperrt sie, solange der Mitspieler oder das Spiel an ihrem Feld arbeitet,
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
        public FsmGameObject Target;
        public Vector3 Position;
        public bool Outer; // die eine Tür draußen
        public bool Blocked;
        public List<(FsmTransition Click, FsmState Normal, FsmState Wait)> Clicks;

        public bool LeadsTo(int tile)
        {
            if (Outer) return tile == RoomBuilder.OuterTile;
            var target = Target.Value;
            return target != null && target.name == "Tile " + tile;
        }
    }

    private readonly List<Door> _doors = new();

    /// <summary>Beim Szenenwechsel: Die Türen gibt es nicht mehr.</summary>
    public void Forget() => _doors.Clear();

    public void Add(Room room)
    {
        foreach (var fsm in room.GetComponentsInChildren<PlayMakerFSM>(true))
        {
            if (fsm.gameObject.name != DoorObject) continue;
            var target = fsm.FsmVariables.FindFsmGameObject("TargetTile");
            if (target != null) _doors.Add(new Door { Fsm = fsm, Target = target, Position = fsm.transform.position });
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
    public void Block(int tile, bool all)
    {
        for (var i = _doors.Count - 1; i >= 0; i--)
        {
            var door = _doors[i];
            if (door.Fsm == null) { _doors.RemoveAt(i); continue; }
            var blocked = all || tile != 0 && door.LeadsTo(tile);
            if (blocked == door.Blocked) continue;
            door.Clicks ??= FindClicks(door.Fsm);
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
            if (door.Fsm != null && door.Fsm.ActiveStateName is "Lock Check" or "Lock Check 2" or "Foyer" or "Send Freeze" or "Security - Send Freeze 2") return true;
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
                case "State Hooper" or "Secret Hooper" or "Library Hooper" when idle:
                    door.Fsm.SendEvent(OpenEvent); // gibt auch den Spieler wieder frei
                    break;
            }
        }
        CloseLock(tile);
    }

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
}
