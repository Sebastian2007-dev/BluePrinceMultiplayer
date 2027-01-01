using System;
using System.Collections.Generic;
using System.Text;
using Il2Cpp;
using Il2CppHutongGames.PlayMaker;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Hält die Räume aller Spieler gleich: meldet selbst gezogene Räume und baut die der Mitspieler nach.
/// Der Host vergibt für jeden Tag im Anwesen eine Nummer, damit Räume aus verschiedenen Tagen nicht vermischt werden.
/// </summary>
internal sealed class RoomSync
{
    private const float QueueInterval = 0.25f;
    // Türen und Karte des letzten Raums lesen das Zielfeld noch kurz nach dem Bauen.
    private const float BuildInterval = 1.5f;
    private const float BuildTimeout = 5f;
    private const float DoorInterval = 0.25f; // neue Räume bringen neue Türen mit
    private const float SweepInterval = 0.5f;
    private const float SweepDelay = 1f; // vorher sehen die Türen selbst nach
    private const float StuckSeconds = 3f;
    private const float ReportSeconds = 25f; // so lange überlegt man auch einmal, darum nur eine Meldung
    private const int MaxReportBytes = 600;
    private const float NoticeSeconds = 6f;
    private const int DoorBytes = 8;
    private const int MaxNameBytes = 80;
    private const float BasementHeight = -5f;

    private enum Kind : byte { EnteredEstate = 1, Room = 3, Draft = 4, Grant = 5, Outer = 6, Report = 7 }

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly SortedDictionary<int, RoomPlacement> _rooms = new(); // heute gebaut, nach Feld
    private readonly Queue<(RoomPlacement Room, Vector2? Door, int From)> _queue = new();
    private readonly Dictionary<int, Vector2> _usedDoors = new(); // Tür, durch die der Raum auf diesem Feld gezogen wurde
    private readonly Doors _doors = new();

    private RoomPlacement? _building;
    private Vector2? _buildingDoor;
    private float _buildDeadline, _nextBuild, _nextDoors, _nextSweep, _stuckSince, _noticeUntil;
    private bool _allBlocked;
    private int _repairs;
    private float _settledAt; // bis dahin richtet sich der letzte Raum des Mitspielers noch ein
    private const float SettleSeconds = 6f;
    private int _granted, _denied; // Antwort des Hosts auf die eigene Auswahl (nur Gast)
    private float _orphanSince, _frozenSince; // Tür wartet ohne Auswahl; Tür wartet überhaupt
    private (string Title, string Engine)? _outer; // vom Mitspieler gezogen, noch nicht aufgestellt
    private bool _outerDone;
    private readonly Pool _pool = new();
    private readonly DraftOffer[] _peerOffers = new DraftOffer[Net.Router.Slots]; // je Platz
    private readonly int[] _peerDrafts = new int[Net.Router.Slots]; // Feld der offenen Raumauswahl, 0: keine
    private int _ownDraft;
    private readonly HashSet<int> _blocked = new(); // Felder, an denen gerade ein anderer arbeitet
    private string _faster = ""; // wer das Feld zuerst hatte
    private bool _inEstate;
    private int _seenRooms;
    private readonly DaySync _daySync;
    private int _day => _daySync.Day;
    private readonly Dictionary<int, float> _builtAt = new();
    private readonly HashSet<int> _peerTiles = new(), _firstTiles = new(); // Räume des Mitspielers und die vom Morgen
    private float _dayRunningAt; // 0: Das Spiel bereitet den Tag noch vor

    /// <summary>Ein Mitspieler hat das gemeinsame Anwesen betreten. Was dabei verschickt wird, bekommt nur er.</summary>
    public event Action PeerEntered;
    /// <summary>Ein Raum steht. Zweiter Wert: Ein Mitspieler bestimmt seinen Inhalt.</summary>
    public event Action<Room, bool> RoomBuilt;

    /// <summary>Hinweis für den Spieler, wenn die Häuser nicht mehr übereinstimmen.</summary>
    /// <summary>Kurzer Hinweis, etwa nach einer abgebrochenen Raumauswahl.</summary>
    public string Notice => Time.realtimeSinceStartup < _noticeUntil ? $"{_faster} was faster. Your draft was closed." : Time.realtimeSinceStartup < _takenUntil ? _taken : "";
    /// <summary>Ein Mitspieler wählt gerade einen Raum aus.</summary>
    public bool AnyPeerDrafting => Array.Exists(_peerDrafts, tile => tile != 0);
    /// <summary>Feld, für das dieser Mitspieler gerade wählt, sonst 0.</summary>
    public int DraftTileOf(int slot) => _peerDrafts[slot];
    private int DrafterOf(int tile) => tile == 0 ? -1 : Array.IndexOf(_peerDrafts, tile);
    /// <summary>Räume der Mitspieler, die erst nach der eigenen Raumauswahl gebaut werden.</summary>
    public IEnumerable<RoomPlacement> PendingRooms
    {
        get { foreach (var (room, _, _) in _queue) if (!_rooms.ContainsKey(room.Tile)) yield return room; }
    }

    /// <summary>Raum-Objekt des Außenraums, den ein Mitspieler gewählt hat und der hier noch nicht steht. Sonst null.</summary>
    public string PendingOuter => _outer?.Engine;
    /// <summary>Wer gerade den Raum draußen wählt, sonst -1.</summary>
    public int OuterDrafter => DrafterOf(RoomBuilder.OuterTile);

    public RoomSync(SteamSession session, DaySync daySync, MelonLogger.Instance log)
    {
        _daySync = daySync;
        _session = session;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        _session.Joined += slot =>
        {
            ForgetPeer(slot);
            _session.OnlyTo(slot, Announce);
        };
        _session.Left += player =>
        {
            ForgetPeer(player.Slot);
            _blocked.Clear();
            _doors.Block(_blocked, false);
        };
    }

    /// <summary>Beim Szenenwechsel aufrufen: Ein neu geladenes Anwesen ist ein neuer Tag ohne gezogene Räume.</summary>
    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        RoomBuilder.SceneLoaded();
        _rooms.Clear();
        _queue.Clear();
        _builtAt.Clear();
        _usedDoors.Clear();
        _stuckSince = _noticeUntil = _orphanSince = _frozenSince = 0f;
        _allBlocked = false;
        _peerTiles.Clear();
        _firstTiles.Clear();
        _building = null;
        _seenRooms = 0;
        _dayRunningAt = 0f;
        _ownDraft = _granted = _denied = 0;
        _outer = null;
        _outerDone = false;
        for (var slot = 0; slot < _peerDrafts.Length; slot++) ForgetPeer(slot);
        _pool.Forget();
        _doors.Forget();
        _nextBuild = Time.realtimeSinceStartup + BuildInterval;
        Announce();
    }

    private void ForgetPeer(int slot)
    {
        _peerDrafts[slot] = 0;
        _peerOffers[slot] = null;
        _nextDoors = 0f;
    }

    /// <summary>Jeder meldet sich an und bekommt daraufhin alles, was die anderen schon haben.</summary>
    private void Announce()
    {
        if (!_inEstate || !_session.IsLinked || _day == 0) return;
        var message = new byte[5];
        message[0] = (byte)Kind.EnteredEstate;
        BitConverter.TryWriteBytes(new Span<byte>(message, 1, 4), _day);
        _session.SendGameMessage(message);
    }

    /// <summary>Feld 1 bis 45, sonst 0. Der Keller liegt unter dem Haus und zählt nicht dazu.</summary>
    public static int TileAt(Vector3 position)
    {
        var grid = GridManager.Instance;
        if (grid == null || position.y < BasementHeight) return 0;
        var cell = grid.CalculateCell(position);
        int x = Mathf.RoundToInt(cell.x), y = Mathf.RoundToInt(cell.y);
        return x is < 0 or >= RoomPlacement.Columns || y is < 0 or >= RoomPlacement.Ranks ? 0 : y * RoomPlacement.Columns + x + 1;
    }

    /// <summary>Mitte eines Rasterfelds am Boden.</summary>
    public static Vector3 CenterOf(int tile) => new(((tile - 1) % RoomPlacement.Columns) * 10f + 15f, 0f, ((tile - 1) / RoomPlacement.Columns) * 10f + 15f);

    /// <summary>Bestimmt ein Mitspieler, was an dieser Stelle liegt? Was schon am Morgen da ist, bestimmt der Host.</summary>
    public bool IsPeers(int tile)
    {
        if (tile != 0 && (_peerTiles.Contains(tile) || _building?.Tile == tile)) return true;
        return _daySync.FollowsHost && (tile == 0 || _dayRunningAt == 0f || _firstTiles.Contains(tile));
    }

    /// <summary>Ein Raum des Mitspielers entsteht gerade oder ist noch dabei, sich einzurichten.</summary>
    public bool IsPeers(Room room) => IsPeers(TileAt(room.transform.position));
    public bool PlacesPeersRoom => _building != null || Time.realtimeSinceStartup < _settledAt;

    public bool IsBuilt(string room)
    {
        foreach (var known in _rooms.Values)
            if (known.Room == room) return true;
        return false;
    }

    public bool IsUnique(string room) => _pool.IsUnique(room);

    public float SecondsSinceBuilt(int tile)
    {
        if (tile != 0 && _building?.Tile == tile || _dayRunningAt == 0f) return 0f;
        return Time.realtimeSinceStartup - (tile != 0 && _builtAt.TryGetValue(tile, out var at) ? at : _dayRunningAt);
    }

    private void SendAllRooms()
    {
        foreach (var room in _rooms.Values) SendRoom(room);
        SendDraft();
        if (RoomBuilder.OuterRoom is { } outer) SendOuter(outer);
    }

    private void SendOuter((string Title, string Engine) room)
    {
        byte[] title = Encoding.UTF8.GetBytes(room.Title), engine = Encoding.UTF8.GetBytes(room.Engine);
        if (title.Length > MaxNameBytes || engine.Length > MaxNameBytes) return;
        var message = new byte[7 + title.Length + engine.Length];
        message[0] = (byte)Kind.Outer;
        BitConverter.TryWriteBytes(new Span<byte>(message, 1, 4), _day);
        message[5] = (byte)title.Length;
        message[6] = (byte)engine.Length;
        title.CopyTo(message, 7);
        engine.CopyTo(message, 7 + title.Length);
        _session.SendGameMessage(message);
    }

    /// <summary>Der Host vergibt jedes Feld genau einmal. Seine Antwort entscheidet, nicht die Reihenfolge der Nachrichten.</summary>
    private void OnPeerDraft(int slot, int tile)
    {
        _nextDoors = 0f;
        _peerDrafts[slot] = 0;
        if (!_session.IsRunningAsGuest && tile != 0)
        {
            var free = tile != _ownDraft && _building?.Tile != tile && !_rooms.ContainsKey(tile) && !(tile == RoomBuilder.OuterTile && RoomBuilder.OuterRoom != null) && DrafterOf(tile) < 0;
            foreach (var (room, _, _) in _queue) free &= room.Tile != tile; // schon gewählt, steht hier nur noch nicht
            var message = new byte[7];
            message[0] = (byte)Kind.Grant;
            BitConverter.TryWriteBytes(new Span<byte>(message, 1, 4), _day);
            message[5] = (byte)tile;
            message[6] = free ? (byte)1 : (byte)0;
            _session.SendTo(slot, message);
            if (!free) return;
        }
        _peerDrafts[slot] = tile;
    }

    /// <summary>Karten, die ein Mitspieler vor sich hat, zieht hier niemand.</summary>
    public void SetPeerOffer(int slot, DraftOffer offer) => _peerOffers[slot] = offer;

    private string _lockedFor = "";
    private float _takenUntil;
    private string _taken = "";

    /// <summary>Hat ein Mitspieler inzwischen einen Raum genommen, den es nur einmal gibt, lässt sich die eigene Karte davon nicht mehr wählen.</summary>
    private void LockTakenCards(float now)
    {
        var offer = RoomBuilder.IsDraftOpen && _queue.Count > 0 ? RoomBuilder.ReadOffer() : null;
        var cards = offer == null ? "" : string.Join("|", System.Linq.Enumerable.Select(offer.Cards, card => card.Room));
        if (cards != _lockedFor)
        {
            RoomBuilder.UnlockCards(); // zu, oder neu gezogen
            _lockedFor = cards;
        }
        if (offer == null) return;
        foreach (var (room, _, from) in _queue)
        {
            if (Array.FindIndex(offer.Cards, card => card.Room == room.Room) < 0 || !_pool.IsUnique(room.Room) || RoomBuilder.LockCard(room.Room) == 0) continue;
            _taken = $"{_session.NameOf(from)} just built the {room.Room}. Pick another card.";
            _takenUntil = now + NoticeSeconds;
            _log.Detail($"Karte gesperrt: {room.Room} hat Platz {from} eben gebaut.");
        }
    }

    private void HoldPeerCards()
    {
        var rooms = new HashSet<string>();
        if (_session.IsLinked)
        {
            foreach (var offer in _peerOffers)
                if (offer != null)
                    foreach (var card in offer.Cards)
                        if (card.Room.Length > 0) rooms.Add(card.Room);
            foreach (var (room, _, _) in _queue) rooms.Add(room.Room);
        }
#if DEV
        if (_testHeld != null) rooms.UnionWith(_testHeld);
#endif
        _pool.Hold(rooms);
    }

#if DEV
    private HashSet<string> _testHeld;

    /// <summary>Hält alle Räume zurück außer den genannten.</summary>
    public void TestHold(string[] except)
    {
        _testHeld = except.Length == 0 ? null : _pool.AllRooms();
        _testHeld?.ExceptWith(except);
        _log.Detail($"Test hält {_testHeld?.Count ?? 0} Räume zurück.");
    }
#endif

    private void SendRoom(RoomPlacement room) => _session.SendGameMessage(Encode(_day, room, _usedDoors.TryGetValue(room.Tile, out var door) ? door : null));

    private void SendDraft()
    {
        var message = new byte[6];
        message[0] = (byte)Kind.Draft;
        BitConverter.TryWriteBytes(new Span<byte>(message, 1, 4), _day);
        message[5] = (byte)_ownDraft;
        _session.SendGameMessage(message);
    }

    private static byte[] Encode(int day, RoomPlacement room, Vector2? door)
    {
        var name = Encoding.UTF8.GetBytes(room.Room);
        var map = Encoding.UTF8.GetBytes(room.MapTexture ?? "");
        if (map.Length > MaxNameBytes) map = Array.Empty<byte>(); // das Kartenbild ist verzichtbar
        var data = new byte[9 + name.Length + map.Length + (door == null ? 0 : DoorBytes)];
        data[0] = (byte)Kind.Room;
        BitConverter.TryWriteBytes(new Span<byte>(data, 1, 4), day);
        data[5] = (byte)room.Tile;
        data[6] = (byte)(((room.Rotation / 90) % 4 + 4) % 4);
        data[7] = (byte)name.Length;
        data[8] = (byte)map.Length;
        name.CopyTo(data, 9);
        map.CopyTo(data, 9 + name.Length);
        if (door != null)
        {
            BitConverter.TryWriteBytes(new Span<byte>(data, data.Length - 8, 4), door.Value.x);
            BitConverter.TryWriteBytes(new Span<byte>(data, data.Length - 4, 4), door.Value.y);
        }
        return data;
    }

    /// <summary>Lehnt unbrauchbare Werte ab; die Daten kommen von einem fremden PC.</summary>
    private static bool TryDecode(byte[] data, out int day, out RoomPlacement room, out Vector2? door)
    {
        day = 0;
        room = default;
        door = null;
        if (data.Length < 9 || data[6] > 3 || data[7] > MaxNameBytes || data[8] > MaxNameBytes) return false;
        var rest = data.Length - 9 - data[7] - data[8];
        if (rest != 0 && rest != DoorBytes) return false;
        if (rest == DoorBytes) door = new Vector2(BitConverter.ToSingle(data, data.Length - 8), BitConverter.ToSingle(data, data.Length - 4));
        day = BitConverter.ToInt32(data, 1);
        room = new RoomPlacement(Encoding.UTF8.GetString(data, 9, data[7]), data[5], data[6] * 90, Encoding.UTF8.GetString(data, 9 + data[7], data[8]));
        return room.IsValid;
    }

    private void OnMessage(byte[] data)
    {
        if (!_inEstate || data[0] > (byte)Kind.Report) return; // beim Betreten des Anwesens wird alles neu geschickt
        switch ((Kind)data[0])
        {
            case Kind.EnteredEstate when data.Length == 5:
                if (BitConverter.ToInt32(data, 1) != _day || _day == 0 || _session.IsSolo) return;
                _log.Detail($"Platz {_session.Sender} ist im selben Tag.");
                _session.OnlyTo(_session.Sender, () =>
                {
                    SendAllRooms();
                    PeerEntered?.Invoke();
                });
                return;

            case Kind.Room when TryDecode(data, out var day, out var room, out var door):
                if (day != _day)
                {
                    _log.Detail($"Raum des Mitspielers aus einem anderen Tag ignoriert: {room.Room}");
                    return;
                }
                // Wer neu dazukommt, hört von jedem Mitspieler dasselbe
                if (_rooms.TryGetValue(room.Tile, out var built) && built.Room == room.Room && built.Rotation == room.Rotation || _building?.Tile == room.Tile) return;
                foreach (var (waiting, _, _) in _queue) if (waiting.Tile == room.Tile) return;
                _queue.Enqueue((room, door, _session.Sender));
                return;

            case Kind.Draft when data.Length == 6 && data[5] <= RoomBuilder.OuterTile:
                if (BitConverter.ToInt32(data, 1) != _day) return;
                OnPeerDraft(_session.Sender, data[5]);
                return;

            case Kind.Grant when data.Length == 7 && _session.IsRunningAsGuest && _session.Sender == 0:
                if (BitConverter.ToInt32(data, 1) != _day || data[5] != _ownDraft) return;
                if (data[6] != 0) _granted = data[5];
                else _denied = data[5];
                return;

            case Kind.Outer when data.Length > 7 && data.Length == 7 + data[5] + data[6]:
                if (BitConverter.ToInt32(data, 1) != _day) return;
                _outer = (Encoding.UTF8.GetString(data, 7, data[5]), Encoding.UTF8.GetString(data, 7 + data[5], data[6]));
                return;

            case Kind.Report when data.Length is > 5 and <= 5 + MaxReportBytes:
                var report = new StringBuilder(Encoding.UTF8.GetString(data, 5, data.Length - 5));
                for (var i = 0; i < report.Length; i++)
                    if (char.IsControl(report[i])) report[i] = ' ';
                _log.Detail($"Meldung von Platz {_session.Sender}: {report}");
                return;

            default:
                _log.Unusual($"Unbekannte Raumnachricht verworfen ({data.Length} Bytes).");
                return;
        }
    }

    /// <summary>Neue Räume stehen am Ende der Raumliste des Spiels.</summary>
    private void FindNewRooms()
    {
        var grid = GridManager.Instance;
        if (grid == null) return;
        var list = grid.InstantiatedRoomList;
        if (list == null || list.Count == _seenRooms) return;
        for (; _seenRooms < list.Count; _seenRooms++)
        {
            var room = list[_seenRooms];
            var tile = TileAt(room.transform.position);
            _builtAt[tile] = Time.realtimeSinceStartup;
            _doors.Add(room);
            OnBuilt(room.name, tile);
            RoomBuilt?.Invoke(room, IsPeers(tile));
        }
        _seenRooms = list.Count;
    }

    /// <summary>Ein Mitspieler öffnet hier gleich eine Tür.</summary>
    public Action<Vector3> PeerSounds { private get; set; }

    private void OnBuilt(string name, int tile)
    {
        var room = RoomBuilder.ReadCurrent();
        _nextBuild = Time.realtimeSinceStartup + BuildInterval;
        if (!room.IsValid || room.Tile != tile)
        {
            _firstTiles.Add(tile);
            _log.Detail($"Raum ohne Auswahl aufgestellt, wird nicht abgeglichen: {name}, Feld {tile}"); // etwa die Eingangshalle
            return;
        }

        _rooms[room.Tile] = room;
        if (_building?.Tile == room.Tile)
        {
            _peerTiles.Add(room.Tile);
            _building = null;
            _settledAt = Time.realtimeSinceStartup + SettleSeconds;
            if (_buildingDoor != null)
            {
                _usedDoors[room.Tile] = _buildingDoor.Value;
                PeerSounds?.Invoke(new Vector3(_buildingDoor.Value.x, 1f, _buildingDoor.Value.y));
                _doors.Open(_buildingDoor.Value);
            }
            _log.Detail($"Raum des Mitspielers gebaut: {room}");
            return;
        }

        if (RoomBuilder.CurrentDoor is { } used) _usedDoors[room.Tile] = used;
        _log.Detail($"Raum gezogen: {room}");
        if (_session.IsLinked && _day != 0) SendRoom(room);
    }

    public void Update()
    {
        if (!_inEstate) return;
        RoomBuilder.RestoreMenuSignal();
        FindNewRooms();
        var now = Time.realtimeSinceStartup;
        if (_dayRunningAt == 0f && RoomBuilder.IsDayRunning) _dayRunningAt = now;
        UpdateDrafts(now);
        GiveUpLostDraft(now);
        FreeOrphanedDoor(now);
        SweepDoors(now);
        HoldPeerCards();
        LockTakenCards(now);
        UpdateOuter();
        if (_building != null && now > _buildDeadline)
        {
            Conflict($"{_building.Value.Room} was not completed");
            _building = null;
        }
        if (_queue.Count == 0 || _building != null || now < _nextBuild) return;
        _nextBuild = now + QueueInterval;

        // Während der eigenen Raumauswahl warten die Räume des Mitspielers.
        if (!RoomBuilder.IsReady || _doors.IsClickPending() || _doors.IsAnyWaiting()) return;
        var (room, door, _) = _queue.Dequeue();
        if (_rooms.TryGetValue(room.Tile, out var own))
        {
            if (own.Room != room.Room || own.Rotation != room.Rotation) Conflict($"tile {room.Tile}: {own.Room} here, {room.Room} for the other player");
            return;
        }

        _building = room;
        _buildingDoor = door;
        _buildDeadline = now + BuildTimeout;
        _doors.Block(_blocked, true); // sofort: Ein Klick im selben Moment ginge verloren
        _allBlocked = true;
        string error;
        try { error = RoomBuilder.Build(room); }
        catch (Exception e) { error = e.ToString(); }
        if (error == null) return;
        _building = null;
        Conflict($"{room.Room} on tile {room.Tile}: {error}");
    }

    /// <summary>Meldet die eigene Raumauswahl und sperrt die Türen zu den Feldern der Mitspieler.</summary>
    private void UpdateDrafts(float now)
    {
        if (!_session.IsLinked || _day == 0) return;
        // Sofort melden: Jede Verzögerung ist Zeit, in der zwei dasselbe Feld öffnen können.
        var tile = _building != null ? 0 : RoomBuilder.DraftTile;
        if (_rooms.ContainsKey(tile)) tile = 0;
        if (tile != _ownDraft)
        {
            _ownDraft = tile;
            _granted = _denied = 0;
            SendDraft();
        }
        // Während das Spiel einen Raum aufstellt, geht eine neue Auswahl verloren und der Spieler bliebe eingefroren.
        var all = !RoomBuilder.IsPlanIdle && !RoomBuilder.IsDraftOpen && RoomBuilder.IsDayRunning;
        if (now < _nextDoors && all == _allBlocked) return;
        _nextDoors = now + DoorInterval;
        _allBlocked = all;
        // Auch ein schon gewählter, aber noch nicht gebauter Raum belegt sein Feld.
        _blocked.Clear();
        foreach (var draft in _peerDrafts) _blocked.Add(draft);
        if (_building != null) _blocked.Add(_building.Value.Tile);
        foreach (var (room, _, _) in _queue) _blocked.Add(room.Tile);
        _blocked.Remove(0);
        _blocked.Remove(_ownDraft);
        _blocked.ExceptWith(_rooms.Keys);
        _doors.Block(_blocked, all);
        foreach (var draft in _blocked) _doors.CloseLock(draft);
    }

    /// <summary>
    /// Öffnen zwei dasselbe Feld, behält es, wem der Host es zuerst zugesagt hat. Steht dort schon ein Raum eines Mitspielers, verliert jeder seine Auswahl.
    /// </summary>
    private void GiveUpLostDraft(float now)
    {
        if (!RoomBuilder.IsDraftSettled) { _stuckSince = 0f; return; }
        var tile = RoomBuilder.DraftTile;
        // Der Gast verliert auf Antwort des Hosts, der Host nur ein Feld, das er im selben Moment schon vergeben hat.
        var lost = tile != 0 && _session.IsLinked && (_session.IsRunningAsGuest ? _denied == tile : DrafterOf(tile) >= 0);
        lost |= tile == RoomBuilder.OuterTile && _outer != null;
        // Hat er sich denselben Raum für ein anderes Feld geholt, bleibt die Auswahl offen: Wer schon wählt, wählt zu Ende.
        var winner = DrafterOf(tile);
        foreach (var (room, _, from) in _queue)
            if (room.Tile == tile) (lost, winner) = (true, from);
        if (!lost)
        {
            // Auswahl offen, aber das Spiel wartet auf keine Wahl mehr oder das Feld ist längst bebaut.
            if (!RoomBuilder.IsPlanIdle && !_rooms.ContainsKey(tile)) { _stuckSince = 0f; return; }
            if (_stuckSince == 0f) _stuckSince = now;
            if (now - _stuckSince < StuckSeconds) return;
        }
        _stuckSince = 0f;
        _log.Detail($"Eigene Raumauswahl für Feld {tile} geschlossen, {(lost ? "der Mitspieler war schneller" : "sie hing fest")}.");
        if (lost)
        {
            _faster = winner >= 0 ? _session.NameOf(winner) : _session.Others.Count == 1 ? _session.Names : "Someone";
            _noticeUntil = now + NoticeSeconds;
        }
        RoomBuilder.CancelDraft();
        _doors.Reset();
    }

    /// <summary>
    /// Die Auswahl ist zu, aber die Tür hat davon nichts mitbekommen: Sie wartet weiter und der Spieler steht eingefroren davor.
    /// </summary>
    private void FreeOrphanedDoor(float now)
    {
        if (!RoomBuilder.IsDayRunning || !_doors.IsAnyWaiting())
        {
            _orphanSince = _frozenSince = 0f;
            return;
        }
        if (_frozenSince == 0f) _frozenSince = now;
        else if (_frozenSince > 0f && now - _frozenSince > ReportSeconds)
        {
            _frozenSince = -1f; // je Tür nur einmal
            Report("long draft");
        }
        if (!RoomBuilder.IsReady || _building != null) { _orphanSince = 0f; return; }
        if (_orphanSince == 0f) _orphanSince = now;
        if (now - _orphanSince < StuckSeconds) return;
        _orphanSince = 0f;
        Report("door was stuck, released");
        RoomBuilder.Unstick();
        _doors.Reset();
    }

    /// <summary>Taste des Spielers, wenn trotzdem nichts mehr geht.</summary>
    public void Unstick()
    {
        if (!_inEstate || !RoomBuilder.IsDayRunning || _building != null) return;
        Report("unstick key pressed");
        RoomBuilder.Unstick();
        _doors.Reset();
        _stuckSince = _orphanSince = _frozenSince = 0f;
    }

    /// <summary>Schreibt den Zustand der Auswahl in beide Protokolle. So genügt bei einem Fehler das Protokoll eines Spielers.</summary>
    private void Report(string reason)
    {
        var text = $"{reason}; own {_ownDraft}, peers {string.Join("/", _peerDrafts)}, granted {_granted}, queue {_queue.Count}; {RoomBuilder.Describe()}";
        _log.Detail("Raumauswahl: " + text);
        if (!_session.IsLinked) return;
        var bytes = Encoding.UTF8.GetBytes(text);
        var message = new byte[5 + Math.Min(bytes.Length, MaxReportBytes)];
        message[0] = (byte)Kind.Report;
        BitConverter.TryWriteBytes(new Span<byte>(message, 1, 4), _day);
        Array.Copy(bytes, 0, message, 5, message.Length - 5);
        _session.SendGameMessage(message);
    }

    /// <summary>Der eine Raum draußen läuft über eine eigene Tür und liegt auf keinem Rasterfeld.</summary>
    private void UpdateOuter()
    {
        if (_day == 0 || !RoomBuilder.IsDayRunning) return;
        _doors.AddOuter(RoomBuilder.OuterDoor);
        if (_outerDone) return;
        if (RoomBuilder.OuterRoom is { } own)
        {
            _outerDone = true;
            _log.Detail($"Außenraum: {own.Title}");
            if (_session.IsLinked && _outer == null) SendOuter(own);
            _outer = null;
            return;
        }
        if (_outer == null || !RoomBuilder.IsReady || _doors.IsClickPending() || _doors.IsAnyWaiting()) return;
        var (title, engine) = _outer.Value;
        _outer = null;
        _outerDone = true;
        var error = RoomBuilder.BuildOuter(title, engine);
        if (error != null) Conflict($"outer room {title}: {error}");
        else _log.Detail($"Außenraum des Mitspielers aufgestellt: {title}");
    }

    /// <summary>
    /// Jeder Klick auf eine Tür kommt ins Protokoll. Ist sie gesperrt, weil der andere gerade für dasselbe Feld wählt, erfährt man das,
    /// sonst wirkt sie kaputt.
    /// </summary>
    public void DoorEntered(Fsm fsm, FsmState state)
    {
        if (fsm.LastTransition?.EventName != "click" || _doors.Clicked(fsm) is not { } click) return;
        _log.Detail($"Klick auf Tür nach {click.Place}: {state.Name}{(click.Blocked ? $", gesperrt (Mitspieler wählen {string.Join("/", _peerDrafts)}, Warteschlange {_queue.Count})" : "")}");
        if (!click.Blocked || DrafterOf(click.Tile) is var drafter && drafter < 0) return;
        _taken = $"{_session.NameOf(drafter)} is choosing the room behind this door.";
        _takenUntil = Time.realtimeSinceStartup + NoticeSeconds / 2f;
    }

    private bool IsEmpty(int tile) => tile is >= 1 and <= RoomPlacement.Columns * RoomPlacement.Ranks && !_rooms.ContainsKey(tile) && DrafterOf(tile) < 0
        && GridManager.Instance?.GetRoom((tile - 1) % RoomPlacement.Columns, (tile - 1) / RoomPlacement.Columns) == null;

    private void SweepDoors(float now)
    {
        if (now < _nextSweep || _building != null) return;
        _nextSweep = now + SweepInterval;
        var idle = RoomBuilder.IsPlanIdle && !RoomBuilder.IsDraftOpen;
        foreach (var tile in _rooms.Keys)
            if (!_builtAt.TryGetValue(tile, out var at) || now - at > SweepDelay) _doors.OpenMissed(tile, idle);
        if (idle && _queue.Count == 0 && RoomBuilder.IsReady && _doors.ReviveLost(IsEmpty) is { } revived) Report(revived);
        if (_doors.Repairs == _repairs) return;
        _repairs = _doors.Repairs;
        _log.Detail($"Tür nachträglich geöffnet (Nr. {_repairs}).");
    }

    private void Conflict(string text)
    {
        _log.Unusual("Häuser unterscheiden sich: " + text);
    }

#if DEV
    /// <summary>Schickt einen Raum, als hätte ihn der Mitspieler gezogen. Im Solo-Modus kommt er hier wieder an.</summary>
    public void SendTest(RoomPlacement room) => SendRoom(room);

    public void LogPool(int draws)
    {
        _pool.CountDown(draws);
        _log.Detail($"Zurückgehalten: {_pool.Describe()}; Feld eigen {_ownDraft}, Mitspieler {string.Join("/", _peerDrafts)}, zugesagt {_granted}, abgelehnt {_denied}, außen {RoomBuilder.OuterRoom}");
    }

    public void LogDoors()
    {
        foreach (var line in _doors.Describe()) _log.Detail(line);
    }

    /// <summary>Tut so, als würde ein Mitspieler gerade für dieses Feld auswählen.</summary>
    public void TestPeerDraft(int tile, int slot)
    {
        _peerDrafts[slot] = tile;
        _nextDoors = 0f;
    }
#endif
}
