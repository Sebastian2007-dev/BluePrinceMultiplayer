using System;
using System.Collections.Generic;
using System.Text;
using Il2Cpp;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Hält die Räume beider Spieler gleich: meldet selbst gezogene Räume und baut die des Mitspielers nach.
/// Der Host vergibt für jeden Tag im Anwesen eine Nummer, damit Räume aus verschiedenen Tagen nicht vermischt werden.
/// </summary>
internal sealed class RoomSync
{
    private const float QueueInterval = 0.25f;
    // Türen und Karte des letzten Raums lesen das Zielfeld noch kurz nach dem Bauen.
    private const float BuildInterval = 1.5f;
    private const float BuildTimeout = 5f;
    private const float ClaimInterval = 0.1f;
    private const float DoorInterval = 1f; // neue Räume bringen neue Türen mit
    private const int MaxNameBytes = 80;
    private const float BasementHeight = -5f;

    private enum Kind : byte { EnteredEstate = 1, Room = 3, Draft = 4 }

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly SortedDictionary<int, RoomPlacement> _rooms = new(); // heute gebaut, nach Feld
    private readonly Queue<RoomPlacement> _queue = new();

    private readonly DoorBlocker _doors = new();

    private RoomPlacement? _building;
    private float _buildDeadline, _nextBuild, _nextClaim, _nextDoors;
    private int _ownDraft, _peerDraft; // Feld der offenen Raumauswahl, 0: keine
    private bool _inEstate;
    private int _seenRooms;
    private readonly DaySync _daySync;
    private int _day => _daySync.Day;
    private readonly Dictionary<int, float> _builtAt = new();
    private readonly HashSet<int> _peerTiles = new(), _firstTiles = new(); // Räume des Mitspielers und die vom Morgen
    private float _dayRunningAt; // 0: Das Spiel bereitet den Tag noch vor

    /// <summary>Der Mitspieler hat das gemeinsame Anwesen betreten.</summary>
    public event Action PeerEntered;
    /// <summary>Ein Raum steht. Zweiter Wert: Der Mitspieler bestimmt seinen Inhalt.</summary>
    public event Action<Room, bool> RoomBuilt;

    /// <summary>Hinweis für den Spieler, wenn die Häuser nicht mehr übereinstimmen.</summary>
    public string Problem { get; private set; } = "";
    /// <summary>Der Mitspieler wählt gerade einen Raum aus.</summary>
    public bool PeerIsDrafting => _peerDraft != 0;

    public RoomSync(SteamSession session, DaySync daySync, MelonLogger.Instance log)
    {
        _daySync = daySync;
        _session = session;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        _session.LinkChanged += Announce;
    }

    /// <summary>Beim Szenenwechsel aufrufen: Ein neu geladenes Anwesen ist ein neuer Tag ohne gezogene Räume.</summary>
    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _rooms.Clear();
        _queue.Clear();
        _builtAt.Clear();
        _peerTiles.Clear();
        _firstTiles.Clear();
        _building = null;
        _seenRooms = 0;
        _dayRunningAt = 0f;
        _ownDraft = _peerDraft = 0;
        _doors.Forget();
        Problem = "";
        _nextBuild = Time.realtimeSinceStartup + BuildInterval;
        Announce();
    }

    /// <summary>Beide Seiten melden sich an und bekommen daraufhin alles, was der andere schon hat.</summary>
    private void Announce()
    {
        _peerDraft = 0;
        _doors.Block(0);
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

    /// <summary>Bestimmt der Mitspieler, was an dieser Stelle liegt? Was schon am Morgen da ist, bestimmt der Host.</summary>
    public bool IsPeers(int tile)
    {
        if (tile != 0 && (_peerTiles.Contains(tile) || _building?.Tile == tile)) return true;
        return _daySync.FollowsHost && (tile == 0 || _dayRunningAt == 0f || _firstTiles.Contains(tile));
    }

    public float SecondsSinceBuilt(int tile)
    {
        if (tile != 0 && _building?.Tile == tile || _dayRunningAt == 0f) return 0f;
        return Time.realtimeSinceStartup - (tile != 0 && _builtAt.TryGetValue(tile, out var at) ? at : _dayRunningAt);
    }

    private void SendAllRooms()
    {
        foreach (var room in _rooms.Values) SendRoom(room);
        SendDraft();
    }

    private void SendRoom(RoomPlacement room) => _session.SendGameMessage(Encode(_day, room));

    private void SendDraft()
    {
        var message = new byte[6];
        message[0] = (byte)Kind.Draft;
        BitConverter.TryWriteBytes(new Span<byte>(message, 1, 4), _day);
        message[5] = (byte)_ownDraft;
        _session.SendGameMessage(message);
    }

    private static byte[] Encode(int day, RoomPlacement room)
    {
        var name = Encoding.UTF8.GetBytes(room.Room);
        var map = Encoding.UTF8.GetBytes(room.MapTexture ?? "");
        if (map.Length > MaxNameBytes) map = Array.Empty<byte>(); // das Kartenbild ist verzichtbar
        var data = new byte[9 + name.Length + map.Length];
        data[0] = (byte)Kind.Room;
        BitConverter.TryWriteBytes(new Span<byte>(data, 1, 4), day);
        data[5] = (byte)room.Tile;
        data[6] = (byte)(((room.Rotation / 90) % 4 + 4) % 4);
        data[7] = (byte)name.Length;
        data[8] = (byte)map.Length;
        name.CopyTo(data, 9);
        map.CopyTo(data, 9 + name.Length);
        return data;
    }

    /// <summary>Lehnt unbrauchbare Werte ab; die Daten kommen von einem fremden PC.</summary>
    private static bool TryDecode(byte[] data, out int day, out RoomPlacement room)
    {
        day = 0;
        room = default;
        if (data.Length < 9 || data[6] > 3 || data[7] > MaxNameBytes || data[8] > MaxNameBytes || data.Length != 9 + data[7] + data[8]) return false;
        day = BitConverter.ToInt32(data, 1);
        room = new RoomPlacement(Encoding.UTF8.GetString(data, 9, data[7]), data[5], data[6] * 90, Encoding.UTF8.GetString(data, 9 + data[7], data[8]));
        return room.IsValid;
    }

    private void OnMessage(byte[] data)
    {
        if (!_inEstate || data[0] > (byte)Kind.Draft) return; // beim Betreten des Anwesens wird alles neu geschickt
        switch ((Kind)data[0])
        {
            case Kind.EnteredEstate when data.Length == 5:
                if (BitConverter.ToInt32(data, 1) != _day || _day == 0 || _session.IsSolo) return;
                _log.Msg("Mitspieler ist im selben Tag.");
                SendAllRooms();
                PeerEntered?.Invoke();
                return;

            case Kind.Room when TryDecode(data, out var day, out var room):
                if (day != _day)
                {
                    _log.Msg($"Raum des Mitspielers aus einem anderen Tag ignoriert: {room.Room}");
                    return;
                }
                _queue.Enqueue(room);
                return;

            case Kind.Draft when data.Length == 6 && data[5] <= RoomPlacement.Columns * RoomPlacement.Ranks:
                if (BitConverter.ToInt32(data, 1) != _day) return;
                _peerDraft = data[5];
                _nextDoors = 0f;
                return;

            default:
                _log.Warning($"Unbekannte Raumnachricht verworfen ({data.Length} Bytes).");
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
            OnBuilt(room.name, tile);
            RoomBuilt?.Invoke(room, IsPeers(tile));
        }
        _seenRooms = list.Count;
    }

    private void OnBuilt(string name, int tile)
    {
        var room = RoomBuilder.ReadCurrent();
        _nextBuild = Time.realtimeSinceStartup + BuildInterval;
        if (!room.IsValid || room.Tile != tile)
        {
            _firstTiles.Add(tile);
            _log.Msg($"Raum ohne Auswahl aufgestellt, wird nicht abgeglichen: {name}, Feld {tile}"); // etwa die Eingangshalle
            return;
        }

        _rooms[room.Tile] = room;
        if (_building?.Tile == room.Tile)
        {
            _peerTiles.Add(room.Tile);
            _building = null;
            _log.Msg($"Raum des Mitspielers gebaut: {room}");
            return;
        }

        _log.Msg($"Raum gezogen: {room}");
        if (_session.IsLinked && _day != 0) SendRoom(room);
    }

    public void Update()
    {
        if (!_inEstate) return;
        FindNewRooms();
        var now = Time.realtimeSinceStartup;
        if (_dayRunningAt == 0f && RoomBuilder.IsDayRunning) _dayRunningAt = now;
        UpdateDrafts(now);
        if (_building != null && now > _buildDeadline)
        {
            Conflict($"{_building.Value.Room} wurde nicht fertig");
            _building = null;
        }
        if (_queue.Count == 0 || _building != null || now < _nextBuild) return;
        _nextBuild = now + QueueInterval;

        // Während der eigenen Raumauswahl warten die Räume des Mitspielers.
        if (!RoomBuilder.IsReady) return;
        var room = _queue.Dequeue();
        if (_rooms.TryGetValue(room.Tile, out var own))
        {
            if (own.Room != room.Room || own.Rotation != room.Rotation) Conflict($"Feld {room.Tile}: hier {own.Room}, beim Mitspieler {room.Room}");
            return;
        }

        _building = room;
        _buildDeadline = now + BuildTimeout;
        string error;
        try { error = RoomBuilder.Build(room); }
        catch (Exception e) { error = e.ToString(); }
        if (error == null) return;
        _building = null;
        Conflict($"{room.Room} auf Feld {room.Tile}: {error}");
    }

    /// <summary>Meldet die eigene Raumauswahl und sperrt die Türen zum Feld des Mitspielers.</summary>
    private void UpdateDrafts(float now)
    {
        if (!_session.IsLinked || _day == 0) return;
        if (now >= _nextClaim)
        {
            _nextClaim = now + ClaimInterval;
            var tile = _building != null ? 0 : RoomBuilder.DraftTile;
            if (_rooms.ContainsKey(tile)) tile = 0;
            if (tile != _ownDraft)
            {
                _ownDraft = tile;
                SendDraft();
            }
        }

        if (now < _nextDoors) return;
        _nextDoors = now + DoorInterval;
        // Auch ein schon gewählter, aber noch nicht gebauter Raum belegt sein Feld.
        var blocked = _peerDraft != 0 ? _peerDraft : _building?.Tile ?? (_queue.Count > 0 ? _queue.Peek().Tile : 0);
        if (_rooms.ContainsKey(blocked) || blocked == _ownDraft) blocked = 0;
        if (blocked != 0 || _doors.Tile != 0) _doors.Block(blocked);
    }

    private void Conflict(string text)
    {
        _log.Warning("Häuser unterscheiden sich: " + text);
        Problem = "Eure Häuser unterscheiden sich an einer Stelle (" + text + ").";
    }

#if DEV
    /// <summary>Schickt einen Raum, als hätte ihn der Mitspieler gezogen. Im Solo-Modus kommt er hier wieder an.</summary>
    public void SendTest(RoomPlacement room) => SendRoom(room);

    /// <summary>Tut so, als würde der Mitspieler gerade für dieses Feld auswählen.</summary>
    public void TestPeerDraft(int tile)
    {
        _peerDraft = tile;
        _nextDoors = 0f;
    }
#endif
}
