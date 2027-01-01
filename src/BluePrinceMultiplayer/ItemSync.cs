using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using Il2Cpp;
using Il2CppHutongGames.PlayMaker.Actions;
using Il2CppPathologicalGames;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Gleiche Gegenstände in allen Häusern. Wer einen Raum zieht, würfelt seine Gegenstände; für Räume, die schon
/// zu Tagesbeginn stehen, ist es der Host. Die anderen unterdrücken das eigene Würfeln und bekommen eine Liste.
/// Aufgehobenes gehört nur dem, der es nimmt, und verschwindet bei allen.
/// </summary>
internal sealed class ItemSync
{
    private const string PoolName = "Pickup";
    private const string RoomItems = "Pickup Items";
    public const string TrunkPrefab = "TRUNK";
    private const string TrunkLock = "Trunk Code";
    private const string TrunkContent = "Trunk Code/ItemSpawn";
    private const float ScanInterval = 0.2f;
    private const float SettleTime = 10f; // so lange richtet das Spiel einen neuen Raum ein
    private const int MaxNameBytes = 80;
    private const int ListChunk = 5000;

    // Aufbrechen und Aufschließen, je einmal am Boden und erhöht. Die Nummer geht über die Leitung.
    private static readonly string[] TrunkOpening = { "LOCK BREAK", "State 2", "LOCK BREAK 2", "State 7" };

    private const string DirtPile = "DIRT PILE"; // verschwindet beim Graben

    private enum Kind : byte { Spawn = 20, Taken = 21, Opened = 22, List = 23 }

    private sealed class Item
    {
        public int Id;
        public string Prefab;
        public Transform Object;
        public Vector3 Position;
        public Quaternion Rotation;
        public PlayMakerFSM Trunk;
        public byte Opened; // 0: zu, sonst Nummer des Zustands + 1
        public bool Shared; // die Mitspieler kennen ihn
    }

    private static ItemSync _active;

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly RoomSync _rooms;
    private readonly DaySync _day;
    private readonly Dictionary<int, Item> _items = new();
    private readonly Dictionary<int, int> _ids = new(); // Unity-Instanz -> Nummer
    private readonly HashSet<int> _taken = new(); // schon aufgehoben, auch wenn jemand ihn verspätet noch einmal meldet
    private readonly HashSet<int> _leaving = new(); // fliegt gerade ins Inventar
    private readonly List<(GameObject Prefab, float At)> _undrawn = new();
    private readonly HashSet<string> _fromPeer = new();
    private readonly List<byte[]> _waiting = new(); // Nachrichten, bis der Vorrat bereit ist

    private SpawnPool _pool;
    private Dictionary<string, Transform> _prefabs;
    private bool _inEstate;
    private readonly System.Random _random = new();
    private float _nextScan;

    /// <summary>Der eigene Spieler hat etwas aufgehoben.</summary>
    public event Action PickedUp;
    /// <summary>Ein Gegenstand wechselt ohne Aufheben den Besitzer: Die Figur greift zu.</summary>
    public void NotePickup() => PickedUp?.Invoke();

    /// <summary>Ein Mitspieler hat diesen Gegenstand aufgehoben, er verschwindet gleich.</summary>
    public event Action<Transform> TakenByPeer;

    public ItemSync(SteamSession session, RoomSync rooms, DaySync day, HarmonyLib.Harmony harmony, MelonLogger.Instance log)
    {
        _session = session;
        _rooms = rooms;
        _day = day;
        _log = log;
        _active = this;
        _session.GameMessageReceived += OnMessage;
        _rooms.PeerEntered += SendAll;
        harmony.Patch(AccessTools.Method(typeof(PmtSpawn), nameof(PmtSpawn.OnEnter)),
            prefix: new HarmonyMethod(typeof(ItemSync).GetMethod(nameof(OnSpawnAction), BindingFlags.NonPublic | BindingFlags.Static)));
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _items.Clear();
        _ids.Clear();
        _leaving.Clear();
        _undrawn.Clear();
        _fromPeer.Clear();
        _waiting.Clear();
        _pool = null;
        _prefabs = null;
        _taken.Clear();
    }

    /// <summary>Öffnet hier gerade ein Mitspieler etwas? Dann kommt der Inhalt von ihm.</summary>
    public Func<Transform, bool> OpenedByPeer { get; set; }

    /// <summary>Nummer des Gegenstands, die alle Spiele kennen, sonst 0.</summary>
    public int IdOf(Transform transform) => _ids.TryGetValue(transform.GetInstanceID(), out var id) ? id : 0;

    /// <summary>Was gerade im Haus liegt, als Namen der Vorlagen. Offene Truhen zählen nicht mehr.</summary>
    public IEnumerable<string> Lying
    {
        get { foreach (var item in _items.Values) if (item.Opened == 0) yield return item.Prefab; }
    }

    public Transform Find(int id) => _items.TryGetValue(id, out var item) ? item.Object : null;

    // ---- Eigenes Würfeln unterdrücken

    /// <summary>Läuft mitten im Spielcode: Ausnahmen dürfen nicht dorthin gelangen.</summary>
    private static bool OnSpawnAction(PmtSpawn __instance)
    {
        try
        {
            if (_active == null || !_active.IsPeersDraw(__instance)) return true;
            var prefab = __instance.gameObject?.Value;
            if (prefab != null) _active._undrawn.Add((prefab, Time.realtimeSinceStartup + 1f));
            if (__instance.successEvent != null) __instance.Fsm.Event(__instance.successEvent);
            __instance.Finish();
            return false;
        }
        catch (Exception e)
        {
            _active?._log.Unusual($"Gegenstand: {e.Message}");
            return true;
        }
    }

    private bool IsPeersDraw(PmtSpawn action)
    {
        if (!_inEstate || _day.Day == 0 || !_session.IsLinked && !GuestSave.Active) return false;
        if (action.poolName?.Value != PoolName) return false;
        var owner = action.Fsm?.GameObject;
        if (owner == null) return false;
        if (OpenedByPeer?.Invoke(owner.transform) == true) return true;
        var tile = RoomSync.TileAt(owner.transform.position);
        if (!_rooms.IsPeers(tile)) return false;
        // Truhen, Schränke und Ähnliches öffnet jemand von Hand. Das passiert erst, wenn der Raum steht.
        return _rooms.SecondsSinceBuilt(tile) < SettleTime || IsRoomItems(owner.transform);
    }

    private static bool IsRoomItems(Transform transform)
    {
        for (; transform != null; transform = transform.parent)
            if (transform.name.Contains(RoomItems, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>Einmalige Gegenstände, die hier nur gewürfelt, aber nicht hingelegt wurden, kommen zurück in den Vorrat.</summary>
    private void ReturnUndrawn(float now)
    {
        for (var i = _undrawn.Count - 1; i >= 0; i--)
        {
            var (prefab, at) = _undrawn[i];
            if (now < at) continue;
            _undrawn.RemoveAt(i);
            if (prefab != null && !_fromPeer.Contains(prefab.name)) Move(prefab, "Inv EstateItems", "EstateItems", "Inv PreSpawn", "PreSpawn");
        }
    }

    private static void Move(GameObject prefab, string fromVariable, string fromList, string toVariable, string toList)
    {
        var from = FindList(fromVariable, fromList);
        var to = FindList(toVariable, toList);
        if (from == null || to == null || !from.Contains(prefab)) return;
        from.Remove(prefab);
        if (!to.Contains(prefab)) to.Add(prefab);
    }

    private static Il2CppSystem.Collections.ArrayList FindList(string variable, string reference)
    {
        var go = Fsms.Find("Global Manager")?.FsmVariables.FindFsmGameObject(variable)?.Value;
        if (go == null) return null;
        foreach (var proxy in go.GetComponents<PlayMakerArrayListProxy>())
            if (proxy.referenceName == reference) return proxy.arrayList;
        return null;
    }

    // ---- Eigene Gegenstände beobachten

    public void Update()
    {
        var now = Time.realtimeSinceStartup;
        if (!_inEstate || _day.Day == 0 || now < _nextScan) return;
        _nextScan = now + ScanInterval;
        if (_pool == null && !FindPool()) return;
        ReturnUndrawn(now);
        if (_waiting.Count > 0)
        {
            var messages = _waiting.ToArray();
            _waiting.Clear();
            foreach (var message in messages) OnMessage(message);
        }
        Scan();
    }

    private bool FindPool()
    {
        if (!RoomBuilder.IsDayRunning || !PoolManager.Pools.ContainsKey(PoolName)) return false;
        var pool = PoolManager.Pools[PoolName];
        _prefabs = new Dictionary<string, Transform>();
        foreach (var entry in pool._prefabPools)
            if (entry.prefab != null) _prefabs[entry.prefab.name] = entry.prefab;
        _pool = pool;
        return true;
    }

    /// <summary>Der Vorrat kennt seltene Gegenstände erst, wenn sie zum ersten Mal hingelegt wurden.</summary>
    private Transform FindPrefab(string name)
    {
        if (_prefabs.TryGetValue(name, out var known) && known != null) return known;
        foreach (var entry in _pool._prefabPools)
            if (entry.prefab != null && entry.prefab.name == name) return _prefabs[name] = entry.prefab;
        foreach (var (variable, reference) in new[] { ("Inv PreSpawn", "PreSpawn"), ("Inv EstateItems", "EstateItems") })
        {
            var list = FindList(variable, reference);
            for (var i = 0; list != null && i < list.Count; i++)
                if (list[i]?.TryCast<GameObject>() is { } item && item != null && item.name == name) return _prefabs[name] = item.transform;
        }
        foreach (var candidate in Resources.FindObjectsOfTypeAll<GameObject>())
            if (candidate.name == name && !candidate.scene.IsValid() && candidate.transform.parent == null) return _prefabs[name] = candidate.transform;
        return null;
    }

    private void Scan()
    {
        var present = new HashSet<int>();
        var spawned = _pool._spawned;
        for (var i = 0; i < spawned.Count; i++)
        {
            var transform = spawned[i];
            if (transform == null) continue;
            var instance = transform.GetInstanceID();
            present.Add(instance);
            if (_ids.ContainsKey(instance) || _leaving.Contains(instance)) continue;
            var prefab = _pool.GetPrefab(transform);
            if (prefab == null || IsHeld(transform)) continue;
            Register(NewId(), prefab.name, transform, false);
        }

        _leaving.RemoveWhere(id => !present.Contains(id));
        List<Item> gone = null;
        foreach (var item in _items.Values)
        {
            var instance = item.Object == null ? 0 : item.Object.GetInstanceID();
            if (instance == 0 || !present.Contains(instance)) (gone ??= new()).Add(item);
            else if (IsHeld(item.Object))
            {
                _leaving.Add(instance);
                (gone ??= new()).Add(item);
            }
            else if (item.Trunk != null && item.Opened == 0) CheckTrunk(item);
        }

        if (gone != null)
            foreach (var item in gone)
            {
                Forget(item);
                _taken.Add(item.Id);
                if (item.Trunk == null && item.Prefab != DirtPile) PickedUp?.Invoke();
                if (_session.IsLinked) SendId(Kind.Taken, item.Id, 0);
            }
        if (!_session.IsLinked) return;
        foreach (var item in _items.Values)
            if (!item.Shared)
            {
                item.Shared = true;
                SendSpawn(item);
            }
    }

    /// <summary>Zufällig: Jeder vergibt Nummern, auch wer zwischendurch neu gestartet ist, und keine darf doppelt sein.</summary>
    private int NewId()
    {
        int id;
        do id = _random.Next(1, int.MaxValue);
        while (_items.ContainsKey(id) || _taken.Contains(id));
        return id;
    }

    /// <summary>Beim Aufheben hängt das Spiel den Gegenstand an die Kamera.</summary>
    private static bool IsHeld(Transform transform) => transform.parent != null && transform.parent.GetComponentInParent<Camera>() != null;

    private void Register(int id, string prefab, Transform transform, bool shared)
    {
        var item = new Item { Id = id, Prefab = prefab, Object = transform, Position = transform.position, Rotation = transform.rotation, Shared = shared };
        if (prefab == TrunkPrefab)
        {
            var trunk = transform.Find(TrunkLock);
            if (trunk != null) item.Trunk = trunk.GetComponent<PlayMakerFSM>();
        }
        _items[id] = item;
        _ids[transform.GetInstanceID()] = id;
    }

    private void Forget(Item item)
    {
        _items.Remove(item.Id);
        int? instance = null;
        foreach (var (key, id) in _ids)
            if (id == item.Id) instance = key;
        if (instance != null) _ids.Remove(instance.Value);
    }

    private void CheckTrunk(Item item)
    {
        var state = Array.IndexOf(TrunkOpening, item.Trunk.ActiveStateName);
        if (state < 0) return;
        item.Opened = (byte)(state + 1);
        if (_session.IsLinked && item.Shared) SendId(Kind.Opened, item.Id, item.Opened);
    }

    // ---- Übertragung

    /// <summary>Ein Mitspieler hat das Anwesen betreten und kennt noch nichts. Die anderen bekommen davon nichts mit.</summary>
    private void SendAll()
    {
        foreach (var item in _items.Values) SendSpawn(item);
        if (_session.IsRunningAsGuest || _pool == null || _items.Count > ListChunk) return;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((byte)Kind.List);
        writer.Write(_day.Day);
        foreach (var id in _items.Keys) writer.Write(id);
        _session.SendGameMessage(stream.ToArray());
    }

    private void SendSpawn(Item item)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((byte)Kind.Spawn);
        writer.Write(_day.Day);
        writer.Write(item.Id);
        writer.Write(item.Opened);
        writer.Write(item.Position.x); writer.Write(item.Position.y); writer.Write(item.Position.z);
        writer.Write(item.Rotation.x); writer.Write(item.Rotation.y); writer.Write(item.Rotation.z); writer.Write(item.Rotation.w);
        writer.Write(System.Text.Encoding.UTF8.GetBytes(item.Prefab));
        _session.SendGameMessage(stream.ToArray());
    }

    private void SendId(Kind kind, int id, byte extra)
    {
        var message = new byte[10];
        message[0] = (byte)kind;
        BitConverter.TryWriteBytes(new Span<byte>(message, 1, 4), _day.Day);
        BitConverter.TryWriteBytes(new Span<byte>(message, 5, 4), id);
        message[9] = extra;
        _session.SendGameMessage(message);
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] < (byte)Kind.Spawn || data[0] > (byte)Kind.List) return;
        // Im Solo-Modus sind es die eigenen Nachrichten.
        if (!_inEstate || _session.IsSolo || data.Length < 5 || BitConverter.ToInt32(data, 1) != _day.Day || _day.Day == 0) return;
        if (_pool == null)
        {
            _waiting.Add(data);
            return;
        }

        switch ((Kind)data[0])
        {
            case Kind.Spawn when data.Length > 38 && data.Length <= 38 + MaxNameBytes: OnSpawn(data); break;
            case Kind.Taken when data.Length == 10: OnTaken(BitConverter.ToInt32(data, 5)); break;
            case Kind.Opened when data.Length == 10: OnOpened(BitConverter.ToInt32(data, 5), data[9]); break;
            case Kind.List when (data.Length - 5) % 4 == 0 && _session.IsRunningAsGuest: OnList(data); break;
            default: _log.Unusual("Unbekannte Gegenstandsnachricht verworfen."); break;
        }
    }

    private void OnSpawn(byte[] data)
    {
        var id = BitConverter.ToInt32(data, 5);
        if (_items.ContainsKey(id) || _taken.Contains(id)) return;
        var values = new float[7];
        for (var i = 0; i < values.Length; i++)
        {
            values[i] = BitConverter.ToSingle(data, 10 + i * 4);
            if (!float.IsFinite(values[i]) || Math.Abs(values[i]) > 5000f) return;
        }
        var name = System.Text.Encoding.UTF8.GetString(data, 38, data.Length - 38);
        if (FindPrefab(name) is not { } prefab)
        {
            _log.Unusual($"Gegenstand '{name}' unbekannt.");
            return;
        }

        var transform = _pool.Spawn(prefab, new Vector3(values[0], values[1], values[2]), new Quaternion(values[3], values[4], values[5], values[6]));
        if (transform == null) return;
        _fromPeer.Add(name);
        Inventory.WithPeer.Remove(name);
        Move(prefab.gameObject, "Inv PreSpawn", "PreSpawn", "Inv EstateItems", "EstateItems");
        Register(id, name, transform, true);
        if (data[9] != 0) OnOpened(id, data[9]);
    }

    private void OnTaken(int id)
    {
        _taken.Add(id);
        if (!_items.TryGetValue(id, out var item)) return;
        Forget(item);
        Inventory.WithPeer.Add(item.Prefab);
        if (item.Object != null && item.Object.gameObject.activeInHierarchy) TakenByPeer?.Invoke(item.Object);
        if (item.Object != null && _pool.IsSpawned(item.Object)) _pool.Despawn(item.Object);
    }

    /// <summary>Spielt nur das Öffnen ab. Der Inhalt kommt als eigene Gegenstände.</summary>
    private void OnOpened(int id, byte opened)
    {
        if (!_items.TryGetValue(id, out var item) || item.Trunk == null || item.Opened != 0 || opened > TrunkOpening.Length || opened == 0) return;
        item.Opened = opened;
        var content = item.Object.Find(TrunkContent);
        if (content != null) content.gameObject.SetActive(false);
        item.Trunk.Fsm.SetState(TrunkOpening[opened - 1]);
    }

    /// <summary>Nach einer Unterbrechung: Was der Host nicht mehr hat, wurde inzwischen aufgehoben.</summary>
    private void OnList(byte[] data)
    {
        var known = new HashSet<int>();
        for (var i = 5; i < data.Length; i += 4) known.Add(BitConverter.ToInt32(data, i));
        foreach (var item in new List<Item>(_items.Values))
            if (item.Shared && !known.Contains(item.Id)) OnTaken(item.Id);
        _log.Detail($"Gegenstände mit dem Host abgeglichen: {_items.Count}");
    }

#if DEV
    public void LogItems()
    {
        foreach (var item in _items.Values) _log.Detail($"Gegenstand {item.Id}: {item.Prefab}, Feld {RoomSync.TileAt(item.Position)}, {item.Position.ToString()}, geteilt {item.Shared}, offen {item.Opened}");
        _log.Detail($"Gegenstände: {_items.Count}");
    }
#endif
}
