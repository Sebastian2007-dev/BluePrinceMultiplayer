using System.Collections.Generic;
using Il2Cpp;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Gemeinsamer Raumvorrat. Gebaute Räume nimmt das Spiel in beiden Häusern selbst heraus. Karten, die der Mitspieler
/// gerade vor sich hat, hält diese Klasse so lange aus der eigenen Ziehung heraus.
/// </summary>
internal sealed class Pool
{
    private readonly HashSet<string> _held = new();
    private RoomDraftHelper _helper;

    public void Forget()
    {
        _held.Clear();
        _helper = null;
    }

    private RoomDraftHelper Helper
    {
        get
        {
            if (_helper == null) _helper = Object.FindObjectOfType<RoomDraftHelper>();
            return _helper;
        }
    }

    public void Hold(HashSet<string> rooms)
    {
        if (Helper == null) return;
        Renew();
        if (_held.SetEquals(rooms)) return;
        foreach (var name in new List<string>(_held))
        {
            if (rooms.Contains(name)) continue;
            _held.Remove(name);
            var engine = RoomBuilder.FindEngine(_helper, name);
            if (engine != null) _helper.UnignoreRoom(engine);
        }
        foreach (var name in rooms)
        {
            if (_held.Contains(name)) continue;
            var engine = RoomBuilder.FindEngine(_helper, name);
            if (engine == null) continue;
            _helper.IgnoreRoomFor(engine, Rounds);
            _held.Add(name);
        }
    }

    private const int Rounds = 1000;

    /// <summary>Das Spiel zählt die Sperre mit jeder eigenen Ziehung herunter. Wählt der andere lange, liefe sie ab und der Raum käme doppelt.</summary>
    private void Renew()
    {
        if (_held.Count == 0 || _helper._ignoredRooms is not { } ignored) return;
        foreach (var name in _held)
        {
            var engine = RoomBuilder.FindEngine(_helper, name);
            if (engine == null) continue;
            var there = false;
            for (var i = 0; i < ignored.Count && !there; i++)
                there = ignored[i] is { } entry && entry.TargetRoom != null && entry.TargetRoom.Pointer == engine.Pointer && entry.IgnoreRounds > 1;
            if (!there) _helper.IgnoreRoomFor(engine, Rounds);
        }
    }

    /// <summary>Gibt es den Raum nur ein einziges Mal? Flure und Ähnliches liegen mehrfach im Vorrat.</summary>
    public bool IsUnique(string name)
    {
        var engine = Helper == null ? null : RoomBuilder.FindEngine(_helper, name);
        if (engine == null) return false;
        var most = 0;
        foreach (var list in RoomBuilder.PlanLists())
        {
            var count = 0;
            for (var i = 0; i < list.Count; i++)
            {
                var entry = list[i]?.TryCast<GameObject>();
                if (entry != null && entry.Pointer == engine.Pointer) count++;
            }
            most = Mathf.Max(most, count);
        }
        return most <= 1;
    }

#if DEV
    public HashSet<string> AllRooms()
    {
        var all = new HashSet<string>();
        foreach (var fsm in Helper.RoomSources.GetComponentsInChildren<PlayMakerFSM>(true)) all.Add(fsm.name);
        return all;
    }

    /// <summary>Zählt die Sperren herunter wie das Spiel nach so vielen Ziehungen.</summary>
    public void CountDown(int draws)
    {
        while (draws-- > 0) Helper.StepIgnoreCount();
    }

    public string Describe()
    {
        var text = $"{_held.Count}: {string.Join(", ", System.Linq.Enumerable.Take(_held, 6))}";
        text += $"; Listen {Count(Helper.Common)}/{Count(Helper.CommonGems)}/{Count(Helper.Rare)}/{Count(Helper.RareGems)}, gesperrt {Helper._ignoredRooms?.Count}/{Helper._actualIgnoredRooms?.Count}";
        if (Helper._ignoredRooms is { Count: > 0 } ignored) text += $" (erster {ignored[0].TargetRoom?.name}, Runden {ignored[0].IgnoreRounds})";
        text += "; mehrfach im Vorrat:";
        foreach (var name in AllRooms())
            if (!IsUnique(name)) text += " " + name;
        return text;
    }

    private static string Count(PlayMakerArrayListProxy list) => list == null ? "-" : (list.arrayList?.Count ?? -1).ToString();
#endif
}
