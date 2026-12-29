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

    public static void Forget() => Found.Clear();
}
