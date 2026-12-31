using System.Collections.Generic;
using Il2Cpp;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Das Inventar des eigenen Spielers. Herausnehmen und Hineinlegen folgen der Garderobe des Spiels (Coat Check):
/// Gegenstand und Symbol stehen in getrennten Listen, dazu kommt die Liste der Dinge, die noch im Haus liegen.
/// </summary>
internal static class Inventory
{
    private const string Owned = "Inventory (PickedUp)/PickedUp", Icons = "Inventory/Inventory Icons";
    private const string AllItems = "InventoryGameobjects/InventoryGameobjects", AllIcons = "InventoryIconMeshes/InventoryIcons";
    private const string InHouse = "Inventory (EstateItems)/EstateItems", NotSpawned = "Inventory (PreSpawn)/PreSpawn";

    // Hängen an Zählern im Spielstand oder wirken sofort beim Besitzer. Die gehen nicht einfach von Hand zu Hand.
    private static readonly string[] Bound = { "SANCTUM KEY", "KEY 46", "UPGRADE DISK", "MICROCHIP", "STOPWATCH", "CURSED EFFIGY" };

    private static readonly Dictionary<string, PlayMakerArrayListProxy> Lists = new();

    /// <summary>Namen der Dinge, die heute zum Mitspieler gewandert sind.</summary>
    public static readonly HashSet<string> WithPeer = new();

    public static void Forget()
    {
        Lists.Clear();
        WithPeer.Clear();
    }

    private static Il2CppSystem.Collections.ArrayList List(string name)
    {
        if (!Lists.TryGetValue(name, out var proxy) || proxy == null)
        {
            Lists.Remove(name);
            foreach (var candidate in Resources.FindObjectsOfTypeAll<PlayMakerArrayListProxy>())
                if (candidate.gameObject.scene.IsValid() && candidate.gameObject.name + "/" + candidate.referenceName == name) Lists[name] = proxy = candidate;
        }
        return proxy == null ? null : proxy.arrayList;
    }

    /// <summary>Alle Listen sind da und der Tag läuft.</summary>
    public static bool IsReady => RoomBuilder.IsDayRunning && List(Owned) != null && List(Icons) != null && List(AllItems) != null && List(AllIcons) != null;

    private static List<GameObject> Read(string name)
    {
        var items = new List<GameObject>();
        var list = List(name);
        for (var i = 0; list != null && i < list.Count; i++)
            if (list[i]?.TryCast<GameObject>() is { } item && item != null) items.Add(item);
        return items;
    }

    /// <summary>Namen der Gegenstände, die abgegeben werden können.</summary>
    public static List<string> Tradable()
    {
        var names = new List<string>();
        foreach (var item in Read(Owned))
            if (CanMove(item.name) && !names.Contains(item.name)) names.Add(item.name);
        return names;
    }

    /// <summary>Alles, was es gibt, auch was nicht getauscht werden darf.</summary>
    public static List<string> AllNames()
    {
        var names = new List<string>();
        foreach (var item in Read(AllItems))
            if (!names.Contains(item.name)) names.Add(item.name);
        names.Sort();
        return names;
    }

    public static bool Has(string name) => Read(Owned).Exists(item => item.name == name);

    /// <summary>Das Spiel kennt den Gegenstand, und er darf den Besitzer wechseln.</summary>
    public static bool CanMove(string name)
    {
        foreach (var bound in Bound)
            if (name.Contains(bound)) return false;
        return Read(AllItems).Exists(item => item.name == name);
    }

    /// <param name="bound">Auch was sonst nicht den Besitzer wechselt.</param>
    public static bool Remove(string name, bool bound = false)
    {
        var item = Read(Owned).Find(entry => entry.name == name);
        if (item == null || !bound && !CanMove(name)) return false;
        List(Owned).Remove(item);
        if (IconOf(name) is { } icon) List(Icons).Remove(icon);
        // Er ist weiter im Haus, nur bei jemand anderem: So legt das Spiel keinen zweiten hin.
        if (List(InHouse) is { } house && !house.Contains(item)) house.Add(item);
        WithPeer.Add(name);
        Refresh();
        return true;
    }

    public static bool Add(string name)
    {
        var item = Read(AllItems).Find(entry => entry.name == name);
        if (item == null || Has(name)) return false;
        List(InHouse)?.Remove(item);
        List(NotSpawned)?.Remove(item);
        WithPeer.Remove(name);
        List(Owned).Add(item);
        if (IconOf(name) is { } icon) List(Icons).Add(icon);
        Refresh();
        return true;
    }

    /// <summary>Einmalige Gegenstände, die heute noch nirgends liegen und in keinem Laden verkauft sind. Null: Listen fehlen noch.</summary>
    public static HashSet<string> Unplaced()
    {
        if (!IsReady || List(NotSpawned) == null) return null;
        var names = new HashSet<string>();
        foreach (var item in Read(NotSpawned)) names.Add(item.name);
        return names;
    }

    public static bool MarkPlaced(string name)
    {
        var item = Read(NotSpawned).Find(entry => entry.name == name);
        if (item == null) return false;
        List(NotSpawned).Remove(item);
        if (List(InHouse) is { } house && !house.Contains(item) && !Has(name)) house.Add(item);
        return true;
    }

    public static bool MarkUnplaced(string name)
    {
        var item = Read(InHouse).Find(entry => entry.name == name);
        if (item == null || List(NotSpawned) is not { } free || free.Contains(item)) return false;
        List(InHouse).Remove(item);
        free.Add(item);
        return true;
    }

    /// <summary>Die gezeichnete Beschriftung des Gegenstands, wie auf dem Zettel der Garderobe. Null: keine.</summary>
    public static Mesh IconMesh(string name) => IconOf(name) is { } icon && icon.GetComponent<MeshFilter>() is { } filter && filter != null ? filter.sharedMesh : null;

    private static GameObject IconOf(string name)
    {
        // Beide Listen haben dieselbe Reihenfolge, Lücken eingeschlossen.
        var items = List(AllItems);
        var icons = List(AllIcons);
        for (var i = 0; i < items.Count && i < icons.Count; i++)
            if (items[i]?.TryCast<GameObject>() is { } item && item != null && item.name == name) return icons[i]?.TryCast<GameObject>();
        return null;
    }

    /// <summary>Wirkungen, die das Spiel nur beim Ändern des Inventars prüft.</summary>
    private static void Refresh() => Fsms.Find("__SYSTEM/RUN ENGINE/Running Engine")?.SendEvent("Update");
}
