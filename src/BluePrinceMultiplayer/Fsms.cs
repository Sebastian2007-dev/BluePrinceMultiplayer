using System.Collections.Generic;
using Il2Cpp;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>Findet PlayMaker-FSMs über ihren Pfad und merkt sie sich bis zum Szenenwechsel.</summary>
internal static class Fsms
{
    private static readonly Dictionary<string, PlayMakerFSM> Found = new();

    /// <summary>Das oberste Objekt muss aktiv sein, die Objekte darunter nicht.</summary>
    public static PlayMakerFSM Find(string root, string child = null)
    {
        var key = root + "|" + child;
        if (Found.TryGetValue(key, out var known) && known != null) return known;
        var go = GameObject.Find(root);
        var target = go == null ? null : child == null ? go.transform : go.transform.Find(child);
        var fsm = target == null ? null : target.GetComponent<PlayMakerFSM>();
        if (fsm != null) Found[key] = fsm;
        return fsm;
    }

    /// <summary>Führt einen Übergang woanders hin. Liefert false, wenn es ihn nicht gibt.</summary>
    public static bool Redirect(PlayMakerFSM fsm, string from, string signal, string to)
    {
        var target = fsm.Fsm.GetState(to);
        var state = fsm.Fsm.GetState(from);
        if (target == null || state?.Transitions == null) return false;
        var done = false;
        foreach (var transition in state.Transitions)
        {
            if (transition.EventName != signal) continue;
            transition.ToState = to;
            transition.ToFsmState = target;
            done = true;
        }
        return done;
    }

    /// <summary>Wohin ein Übergang führt, null ohne ihn.</summary>
    public static string Target(PlayMakerFSM fsm, string from, string signal)
    {
        foreach (var transition in fsm.Fsm.GetState(from)?.Transitions ?? new(0))
            if (transition.EventName == signal) return transition.ToState;
        return null;
    }

    public static void Forget() => Found.Clear();
}
