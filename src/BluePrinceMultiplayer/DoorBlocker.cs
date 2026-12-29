using System.Collections.Generic;
using Il2Cpp;
using Il2CppHutongGames.PlayMaker;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Sperrt die Türen zu einem Rasterfeld, solange der Mitspieler dort einen Raum auswählt.
/// Der Klick führt dann in den Wartezustand der Tür zurück, statt eine eigene Auswahl zu starten.
/// </summary>
internal sealed class DoorBlocker
{
    private const string DoorObject = "Door Code";
    private const string ClickEvent = "click";
    private const string WaitState = "Wait";

    private readonly List<(PlayMakerFSM Door, FsmTransition Click, FsmState Target)> _blocked = new();

    public int Tile { get; private set; }

    /// <summary>Feld 0 gibt alle Türen frei. Mehrfach aufrufen, wenn neue Türen dazukommen.</summary>
    public void Block(int tile)
    {
        if (tile != Tile) Release();
        Tile = tile;
        if (tile == 0) return;

        foreach (var door in Object.FindObjectsOfType<PlayMakerFSM>())
        {
            if (door.gameObject.name != DoorObject) continue;
            var target = door.FsmVariables.FindFsmGameObject("TargetTile")?.Value;
            if (target == null || target.name != "Tile " + tile) continue;

            FsmState wait = null;
            foreach (var state in door.FsmStates)
                if (state.Name == WaitState) wait = state;
            if (wait == null) continue;

            foreach (var state in door.FsmStates)
                foreach (var transition in state.Transitions)
                {
                    if (transition.EventName != ClickEvent || transition.ToState == WaitState) continue;
                    _blocked.Add((door, transition, transition.ToFsmState));
                    Redirect(transition, wait);
                }
        }
    }

    private void Release()
    {
        foreach (var (door, click, target) in _blocked)
            if (door != null) Redirect(click, target); // die Tür kann inzwischen weg sein
        _blocked.Clear();
    }

    private static void Redirect(FsmTransition transition, FsmState state)
    {
        transition.ToState = state.Name;
        transition.ToFsmState = state;
    }

    /// <summary>Beim Szenenwechsel: Die Türen gibt es nicht mehr.</summary>
    public void Forget()
    {
        _blocked.Clear();
        Tile = 0;
    }
}
