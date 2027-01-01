using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Il2Cpp;
using Il2CppHutongGames.PlayMaker.Actions;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Läden haben für alle dasselbe Angebot, und was einer kauft, fehlt auch bei den anderen. Nur in der Küche isst jeder für sich. Das Angebot würfelt das Spiel
/// beim Bauen des Raums; es gilt das Ergebnis dessen, dem der Raum gehört. Einmalige Gegenstände laufen über die Liste
/// der noch nicht verteilten Dinge, nach der alle Läden und Fundstellen des Spiels gehen.
/// </summary>
internal sealed class ShopSync
{
    private const byte ShopKind = 90, PoolKind = 91;
    private const float Interval = 0.3f;
    private const float MenuSettles = 0.6f; // vorher richtet sich das Kaufmenü noch ein
    private const float UndrawnSeconds = 1.5f;
    private const int MaxNames = 200, MaxText = 200, MaxCount = 1000, MaxPlayers = 32;
    private const string Overlay = "UI OVERLAY CAM";

    /// <summary>Nicht einmalige Ware, die zur Neige geht: Zähler im Kaufmenü und Ereignis für die sichtbare Ware im Raum.</summary>
    private sealed class Counter
    {
        public string Variable, RoomEvent;
        public int Base = -1; // Stand am Morgen
        public int Shown;
        public readonly Dictionary<ulong, int> Bought = new(); // je Spieler, siehe SteamSession.KeyOf
        public int Total { get { var total = 0; foreach (var count in Bought.Values) total += count; return total; } }
    }

    private sealed class Shop
    {
        public string Room, Menu;
        public string Goods; // FSM im Raum, die die sichtbare Ware führt
        public Counter[] Counters = Array.Empty<Counter>();
        public Dictionary<string, string> Sales = new(); // Zustand im Kaufmenü -> Platz, der damit verkauft ist
        public readonly HashSet<string> Sold = new();
        public string Offer = ""; // Ergebnis des Würfelns
        public string PeerOffer = "";
        public bool FromPeer; // das Angebot eines Mitspielers gilt
        public bool Applied;
        public bool Changed;
        public Room Object;
        public PlayMakerFSM MenuFsm;
        public float OpenSince;
        public bool Marked, Recheck;
    }

    private const int Commissary = 0, Kitchen = 1, Showroom = 2, Armory = 3;

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly RoomSync _rooms;
    private readonly DaySync _day;
    private Shop[] _shops;
    private readonly HashSet<string> _pool = new(), _gone = new();
    private readonly Dictionary<string, float> _missing = new(), _takenByPeer = new();
    private readonly List<byte[]> _waiting = new();
    private bool _inEstate, _poolKnown, _sendAll;
    private float _next;

    public ShopSync(SteamSession session, RoomSync rooms, DaySync day, MelonLogger.Instance log)
    {
        _session = session;
        _rooms = rooms;
        _day = day;
        _log = log;
        _shops = Create();
        _session.GameMessageReceived += OnMessage;
        rooms.PeerEntered += () => _sendAll = true;
    }

    private static Shop[] Create() => new[]
    {
        new Shop
        {
            Room = "Commissary", Menu = "Commissary Menu", Goods = "_GAMEPLAY/Click Commissary Collider/RESOURCE DWINDLER",
            Counters = new[]
            {
                new Counter { Variable = "Gems Bought", RoomEvent = "Event 1" }, new Counter { Variable = "Gem Packs Bought", RoomEvent = "Event 2" },
                new Counter { Variable = "Keys Bought", RoomEvent = "Event 3" }, new Counter { Variable = "Bananas Bought", RoomEvent = "Event 4" },
            },
            Sales = { ["Upgrade Disk Purchase 2"] = "4" },
        },
        new Shop
        {
            Room = "Kitchen", Menu = "Kitchen Menu", Goods = "_GAMEPLAY/FOOD FOR SALE/Click Kitchen Collider",
            Counters = new[] { new Counter { Variable = "banana count", RoomEvent = "Event 0" } },
            Sales = { ["SANDWICH PURCHASE"] = "2", ["ITEM 3 PURCHASE"] = "3" },
        },
        new Shop { Room = "Showroom", Menu = "Showroom Menu", Sales = { ["State 1"] = "1", ["State 2"] = "2", ["State 3"] = "3", ["State 4"] = "4" } },
        new Shop { Room = "The Armory", Menu = "Armory Menu" },
        new Shop { Room = "Locksmith", Menu = "Locksmith Menu", Sales = { ["Special Key Owned"] = "3" } },
    };

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _shops = Create();
        WorldSync.Watched.Clear();
        _pool.Clear();
        _gone.Clear();
        _missing.Clear();
        _takenByPeer.Clear();
        _waiting.Clear();
        _poolKnown = _sendAll = false;
    }

    public void Update()
    {
        var now = Time.realtimeSinceStartup;
        if (!_inEstate || _day.Day == 0 || now < _next || !RoomBuilder.IsDayRunning) return;
        _next = now + Interval;
        if (!FindMenus()) return;
        if (_waiting.Count > 0)
        {
            var messages = _waiting.ToArray();
            _waiting.Clear();
            foreach (var message in messages) Apply(message);
        }
        UpdatePool();
        FindRooms();
        for (var i = 0; i < _shops.Length; i++)
        {
            var shop = _shops[i];
            UpdateCounters(shop);
            if (shop.Object != null) UpdateRoom(i, shop);
            UpdateMenu(shop, now);
            if (_session.IsLinked && (shop.Changed || _sendAll)) SendShop(i, shop);
        }
        if (_session.IsLinked && _sendAll) SendPool(_gone, Array.Empty<string>());
        if (_session.IsLinked) _sendAll = false;
    }

    // ---- Kaufmenüs

    private bool FindMenus()
    {
        if (_shops[0].MenuFsm != null) return true;
        foreach (var shop in _shops)
        {
            var menu = Fsms.Find(Overlay, shop.Menu);
            if (menu == null) return false;
            foreach (var counter in shop.Counters) counter.Base = menu.FsmVariables.GetFsmInt(counter.Variable).Value;
            var known = shop;
            WorldSync.Watched[menu.Fsm.Pointer] = state => Entered(known, state);
            shop.MenuFsm = menu;
        }
        return true;
    }

    /// <summary>Läuft bei jedem Zustand eines Kaufmenüs.</summary>
    private void Entered(Shop shop, string state)
    {
        string slot = null;
        if (shop.Menu == "Armory Menu")
        {
            if (state == "Purchased!") slot = shop.MenuFsm.FsmVariables.FindFsmGameObject("Item Clicked On")?.Value?.name;
        }
        else shop.Sales.TryGetValue(state, out slot);
        if (slot == null || !shop.Sold.Add(slot)) return;
        shop.Changed = true;
        _log.Detail($"Laden {shop.Room}: selbst gekauft, Platz {slot}");
    }

    private void UpdateCounters(Shop shop)
    {
        foreach (var counter in shop.Counters)
        {
            var bought = shop.MenuFsm.FsmVariables.GetFsmInt(counter.Variable).Value - counter.Base - counter.Total;
            if (bought <= 0) continue;
            var self = _session.KeyOf(_session.OwnSlot);
            counter.Bought[self] = counter.Bought.GetValueOrDefault(self) + bought;
            counter.Shown += bought; // den eigenen Kauf zeigt das Spiel selbst
            shop.Changed = true;
            _log.Detail($"Laden {shop.Room}: selbst gekauft, {counter.Variable} {counter.Total}");
        }
    }

    /// <summary>Geschlossene Menüs nehmen keine Ereignisse an. Darum wird Verkauftes bei jedem Öffnen markiert.</summary>
    private void UpdateMenu(Shop shop, float now)
    {
        if (!shop.MenuFsm.gameObject.activeInHierarchy)
        {
            shop.OpenSince = 0f;
            shop.Marked = false;
            return;
        }
        if (shop.OpenSince == 0f) shop.OpenSince = now;
        if (shop.Marked || now < shop.OpenSince + MenuSettles) return;
        shop.Marked = true;
        foreach (var slot in shop.Sold) Disable(shop, slot);
        if (shop == _shops[Kitchen] && shop.MenuFsm.FsmVariables.GetFsmInt("banana count").Value >= 10) Disable(shop, "1");
        // Der Commissary prüft Zähler und einmalige Ware selbst noch einmal, aber nur, während er auf eine Auswahl wartet.
        if (shop.Recheck && shop == _shops[Commissary] && shop.MenuFsm.ActiveStateName.Contains("Tags")) shop.MenuFsm.SendEvent("Update");
        shop.Recheck = false;
    }

    /// <summary>Ein gerade offener Laden zeigt den Kauf eines Mitspielers sofort.</summary>
    private static void Remark(Shop shop)
    {
        shop.Marked = false;
        shop.Recheck = shop.MenuFsm.gameObject.activeInHierarchy;
    }

    private static void Disable(Shop shop, string slot)
    {
        var button = shop.MenuFsm.transform.Find("Colliders/Collider " + slot);
        if (button == null) return;
        foreach (var fsm in button.GetComponents<PlayMakerFSM>()) fsm.SendEvent("disable");
    }

    // ---- Räume

    private void FindRooms()
    {
        var list = GridManager.Instance?.InstantiatedRoomList;
        for (var i = 0; list != null && i < list.Count; i++)
        {
            var room = list[i];
            if (room == null) continue;
            foreach (var shop in _shops)
                if (shop.Object == null && room.name.StartsWith(shop.Room, StringComparison.Ordinal)) shop.Object = room;
        }
    }

    private void UpdateRoom(int index, Shop shop)
    {
        // Es gilt das Angebot dessen, dem der Raum gehört. Ein einmal übernommenes bleibt, auch wenn der andere neu startet.
        if (shop.PeerOffer.Length > 0 && !shop.FromPeer && _rooms.IsPeers(RoomSync.TileAt(shop.Object.transform.position)))
        {
            shop.Offer = shop.PeerOffer;
            shop.FromPeer = true;
        }
        // Ferne Räume sind ausgeschaltet, dort bleibt alles liegen, bis jemand kommt.
        var actual = ReadOffer(index, shop);
        if (actual.Length > 0)
        {
            if (!shop.FromPeer && shop.Offer != actual && (index != Armory || shop.Offer.Length == 0))
            {
                shop.Offer = actual;
                shop.Changed = true;
                _log.Detail($"Laden {shop.Room}: Angebot {actual}");
            }
            else if (shop.FromPeer && !shop.MenuFsm.gameObject.activeInHierarchy && (index == Armory ? !shop.Applied : actual != shop.Offer))
            {
                ApplyOffer(index, shop);
                shop.Applied = true;
                _log.Detail($"Laden {shop.Room}: Angebot {actual} -> {ReadOffer(index, shop)} (vom Mitspieler: {shop.Offer})");
            }
        }

        if (index == Showroom && RoomFsm(shop, "_GAMEPLAY/Showroom Menu/Showroom Collider") is { } display)
            foreach (var slot in shop.Sold) Hide(display.FsmVariables.FindFsmGameObject("Item " + slot)?.Value);
        if (index == Armory)
            foreach (var name in shop.Sold) Hide(shop.Object.transform.Find("_CULLABLE/_NON STATIC/" + name)?.gameObject);

        if (shop.Goods == null || RoomFsm(shop, shop.Goods) is not { } goods) return;
        foreach (var counter in shop.Counters)
        {
            if (counter.Shown >= counter.Total || index == Kitchen && goods.ActiveStateName != "Prestate") continue;
            while (counter.Shown < counter.Total)
            {
                counter.Shown++;
                goods.SendEvent(counter.RoomEvent);
            }
            if (index == Kitchen) goods.Fsm.SetState("Prestate"); // sonst ließe sich die Theke nicht mehr anklicken
        }
    }

    private static void Hide(GameObject item)
    {
        if (item != null && item.activeSelf) item.SetActive(false);
    }

    private static PlayMakerFSM RoomFsm(Shop shop, string path)
    {
        var fsm = shop.Object.transform.Find(path)?.GetComponent<PlayMakerFSM>();
        return fsm != null && fsm.gameObject.activeInHierarchy && fsm.enabled && !string.IsNullOrEmpty(fsm.ActiveStateName) ? fsm : null;
    }

    /// <summary>Was das Spiel für diesen Raum gewürfelt hat, leer: steht noch nicht fest oder ist gerade nicht zu sehen.</summary>
    private static string ReadOffer(int index, Shop shop)
    {
        switch (index)
        {
            case Commissary:
                var stock = RoomFsm(shop, "_GAMEPLAY/ITEMS FOR SALE");
                return stock != null && IsStock(stock.ActiveStateName) ? stock.ActiveStateName : "";
            case Kitchen:
                var dish = RoomFsm(shop, "_GAMEPLAY/FOOD FOR SALE/Click Kitchen Collider");
                return dish != null && dish.FsmVariables.GetFsmInt("item 3").Value is >= 1 and <= 4 and var number ? number.ToString() : "";
            case Showroom:
                var display = RoomFsm(shop, "_GAMEPLAY/Showroom Menu/Showroom Collider");
                int a = display?.FsmVariables.GetFsmInt("showroom_items_int_A").Value ?? 0, b = display?.FsmVariables.GetFsmInt("showroom_items_int_B").Value ?? 0;
                return a is >= 1 and <= 3 && b is >= 1 and <= 3 ? $"{a}{b}" : "";
            case Armory:
                var wall = shop.Object.GetComponent<PlayMakerFSM>();
                if (wall == null || !wall.gameObject.activeInHierarchy || wall.ActiveStateName is not ("Sail Check" or "THE SAIL IS ON")) return "";
                var names = new List<string>();
                foreach (var item in ArmoryGoods(shop))
                    if (item.activeSelf) names.Add(item.name);
                return names.Count == 0 ? "-" : string.Join("|", names);
            default:
                return "";
        }
    }

    private static bool IsStock(string state) => state.TrimEnd().TrimEnd('1', '2', '3', '4', '5', '6', '7', '8', '9').TrimEnd().EndsWith(" items", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<GameObject> ArmoryGoods(Shop shop)
    {
        var parent = shop.Object.transform.Find("_CULLABLE/_NON STATIC");
        for (var i = 0; parent != null && i < parent.childCount; i++)
        {
            var item = parent.GetChild(i);
            if (item.name is "KNIGHTS SHIELD" or "MORNING STAR" or "TORCH" || item.name.StartsWith("THE AXE (", StringComparison.Ordinal)) yield return item.gameObject;
        }
    }

    private static void ApplyOffer(int index, Shop shop)
    {
        switch (index)
        {
            case Commissary:
                var stock = RoomFsm(shop, "_GAMEPLAY/ITEMS FOR SALE");
                if (!IsStock(shop.Offer) || stock.Fsm.GetState(shop.Offer) == null) return;
                foreach (var action in stock.Fsm.GetState(stock.ActiveStateName).Actions)
                    if (action?.TryCast<ActivateGameObject>() is { } shown) Hide(shown.gameObject?.GameObject?.Value);
                stock.Fsm.SetState(shop.Offer);
                break;
            case Kitchen:
                var dish = RoomFsm(shop, "_GAMEPLAY/FOOD FOR SALE/Click Kitchen Collider");
                if (dish.ActiveStateName != "Prestate") return;
                if (shop.Offer switch { "1" => "BACON & EGGS", "2" => "SALAD", "3" => "TOME TOG SOUP", "4" => "FLAN", _ => null } is { } state) dish.Fsm.SetState(state);
                break;
            case Showroom:
                var display = RoomFsm(shop, "_GAMEPLAY/Showroom Menu/Showroom Collider");
                if (display.ActiveStateName != "Prestate" || shop.Offer.Length != 2 || shop.Offer[0] is < '1' or > '3' || shop.Offer[1] is < '1' or > '3') return;
                // Die erste Hälfte würfelt die zweite gleich neu, darum erst die eine, dann die andere.
                for (var i = 1; i <= 4; i++) Hide(display.FsmVariables.FindFsmGameObject("Item " + i)?.Value);
                display.Fsm.SetState("State " + (shop.Offer[0] - '1' + 5));
                foreach (var i in new[] { 2, 4 }) Hide(display.FsmVariables.FindFsmGameObject("Item " + i)?.Value);
                display.Fsm.SetState("State " + (shop.Offer[1] - '1' + 8));
                break;
            case Armory:
                var names = new HashSet<string>(shop.Offer.Split('|'));
                foreach (var item in ArmoryGoods(shop)) item.SetActive(names.Contains(item.name) && !shop.Sold.Contains(item.name));
                break;
        }
    }

    // ---- Einmalige Gegenstände

    private void UpdatePool()
    {
        var names = Inventory.Unplaced();
        if (names == null) return;
        var now = Time.realtimeSinceStartup;
        if (!_poolKnown)
        {
            _poolKnown = true;
            _pool.UnionWith(names);
            foreach (var name in _gone) TakeFromPool(name);
            return;
        }
        List<string> taken = new(), returned = new();
        foreach (var name in _pool)
        {
            // Was nur gewürfelt, aber nicht hingelegt wurde, kommt nach einer Sekunde zurück (ItemSync).
            if (names.Contains(name)) _missing.Remove(name);
            else if (!_missing.TryAdd(name, now + UndrawnSeconds) && now >= _missing[name]) taken.Add(name);
        }
        foreach (var name in names)
        {
            if (_pool.Contains(name)) continue;
            if (_takenByPeer.TryGetValue(name, out var at) && now < at + 2 * UndrawnSeconds) Inventory.MarkPlaced(name);
            else returned.Add(name);
        }
        foreach (var name in taken) _missing.Remove(name);
        if (taken.Count + returned.Count == 0) return;
        _pool.ExceptWith(taken);
        _pool.UnionWith(returned);
        _gone.UnionWith(taken);
        _gone.ExceptWith(returned);
        if (_session.IsLinked) SendPool(taken, returned);
    }

    private bool TakeFromPool(string name)
    {
        _pool.Remove(name);
        _missing.Remove(name);
        _takenByPeer[name] = Time.realtimeSinceStartup;
        return Inventory.MarkPlaced(name);
    }

    // ---- Übertragung

    private void SendPool(ICollection<string> taken, ICollection<string> returned)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8);
        writer.Write(PoolKind);
        writer.Write(_day.Day);
        foreach (var names in new[] { taken, returned }) Write(writer, names);
        _session.SendGameMessage(stream.ToArray());
    }

    /// <summary>Immer der ganze Stand des Ladens, damit eine doppelte oder verspätete Nachricht nichts ändert.</summary>
    private void SendShop(int index, Shop shop)
    {
        shop.Changed = false;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8);
        writer.Write(ShopKind);
        writer.Write(_day.Day);
        writer.Write((byte)index);
        // Was hier für einen fremden Raum gewürfelt wurde, gilt nicht und darf bei einem Dritten nicht ankommen.
        writer.Write(shop.FromPeer || shop.Object != null && !_rooms.IsPeers(RoomSync.TileAt(shop.Object.transform.position)) ? shop.Offer : "");
        foreach (var counter in shop.Counters)
        {
            writer.Write((byte)Math.Min(counter.Bought.Count, MaxPlayers));
            var left = MaxPlayers;
            foreach (var (player, count) in counter.Bought)
            {
                if (left-- <= 0) break;
                writer.Write(player);
                writer.Write(count);
            }
        }
        Write(writer, shop.Sold);
        _session.SendGameMessage(stream.ToArray());
    }

    private static void Write(BinaryWriter writer, ICollection<string> names)
    {
        writer.Write((byte)Math.Min(names.Count, MaxNames));
        var left = MaxNames;
        foreach (var name in names)
            if (left-- > 0) writer.Write(name);
    }

    private static List<string> ReadNames(BinaryReader reader)
    {
        var names = new List<string>();
        for (var count = (int)reader.ReadByte(); count > 0; count--)
        {
            var name = reader.ReadString();
            if (name.Length is 0 or > MaxText) throw new FormatException();
            names.Add(name);
        }
        return names;
    }

    /// <summary>Angewendet wird erst in Update, wenn der Tag läuft.</summary>
    private void OnMessage(byte[] data)
    {
        if (data[0] is not (ShopKind or PoolKind) || !_inEstate || _session.IsSolo || data.Length < 7 || _day.Day == 0 || BitConverter.ToInt32(data, 1) != _day.Day) return;
        if (_waiting.Count < MaxNames) _waiting.Add(data);
    }

    private void Apply(byte[] data)
    {
        try
        {
            using var reader = new BinaryReader(new MemoryStream(data), Encoding.UTF8);
            reader.ReadBytes(5);
            if (data[0] == PoolKind) ApplyPool(ReadNames(reader), ReadNames(reader));
            else ApplyShop(reader);
        }
        catch (Exception e) when (e is IOException or FormatException or ArgumentException)
        {
            _log.Unusual("Unlesbare Ladennachricht verworfen.");
        }
    }

    private void ApplyPool(List<string> taken, List<string> returned)
    {
        foreach (var name in taken)
        {
            _gone.Add(name);
            if (_poolKnown && TakeFromPool(name)) _log.Detail($"Beim Mitspieler vergeben: {name}");
        }
        foreach (var name in returned)
        {
            _gone.Remove(name);
            if (!_poolKnown || !Inventory.MarkUnplaced(name)) continue;
            _pool.Add(name);
            _log.Detail($"Beim Mitspieler wieder frei: {name}");
        }
        Remark(_shops[Commissary]); // ein offener Laden prüft seine Ware neu
    }

    private void ApplyShop(BinaryReader reader)
    {
        int index = reader.ReadByte();
        if (index >= _shops.Length) return;
        var shop = _shops[index];
        var offer = reader.ReadString();
        if (offer.Length > MaxText) return;
        var numbers = new List<(Counter Counter, ulong Player, int Count)>();
        foreach (var counter in shop.Counters)
        {
            int players = reader.ReadByte();
            if (players > MaxPlayers) return;
            for (; players > 0; players--)
            {
                numbers.Add((counter, reader.ReadUInt64(), reader.ReadInt32()));
                if (numbers[^1].Count is < 0 or > MaxCount) return;
            }
        }
        var sold = ReadNames(reader);

        if (offer.Length > 0) shop.PeerOffer = offer;
        if (index == Kitchen) return; // dieselben Gerichte, aber jeder kauft seine eigenen
        UpdateCounters(shop); // ein eigener Kauf von eben ginge sonst verloren
        foreach (var (counter, player, count) in numbers)
        {
            if (count <= counter.Bought.GetValueOrDefault(player)) continue; // der eigene Eintrag kommt nach einem Neustart so zurück
            counter.Bought[player] = count;
            shop.MenuFsm.FsmVariables.GetFsmInt(counter.Variable).Value = counter.Base + counter.Total;
            Remark(shop);
            _log.Detail($"Laden {shop.Room}: Mitspieler hat gekauft, {counter.Variable} zusammen {counter.Total}");
        }
        foreach (var slot in sold)
        {
            if (!shop.Sold.Add(slot)) continue;
            Remark(shop);
            _log.Detail($"Laden {shop.Room}: Mitspieler hat gekauft, Platz {slot}");
        }
        if (index == Showroom) shop.MenuFsm.FsmVariables.GetFsmInt("Showroom Purchases").Value = shop.Sold.Count;
    }
}
