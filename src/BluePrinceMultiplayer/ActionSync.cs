using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Il2Cpp;
using Il2CppHutongGames.PlayMaker;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>Meldet, was der eigene Spieler gerade tut (Plan lesen, graben, hämmern ...), damit seine Figur es beim anderen zeigt.</summary>
internal sealed class ActionSync
{
    private const byte Kind = 62;
    private const int MessageSize = 7, SpotSize = 16; // der Ort folgt nur bei Handlungen an einer festen Stelle
    private const float CheckInterval = 0.1f;
    private const string Workbench = "WorkShop Activate";

    // Zustände, in denen das Spiel ein Werkzeug benutzt. Nur nach einem eigenen Klick.
    private static readonly Regex Walls = new("Collapsable Wall|Breakable Brick Wall|breackaway wall|BrickWall|Falling Bricks");

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly DaySync _day;
    private bool _inEstate;
    private float _nextCheck;
    private Motions.Act _timed, _sent;
    private float _timedUntil;
    private byte _sequence;
    private PlayMakerFSM _workshop; // Werkbank, die der eigene Spieler zuletzt angeklickt hat
    private Prop _grabbed;
    private RemoteAvatar.Spot? _spot;
    private RemoteAvatar.Spot? _terminal; // zuletzt angeklickter Computer
    private readonly List<Collider> _locked = new(); // Handräder, solange der Mitspieler durch das Teleskop schaut

    /// <summary>Was der Mitspieler gerade tut. <see cref="PeerSequence"/> ändert sich mit jeder neuen Handlung.</summary>
    public Motions.Act PeerAction { get; private set; }
    public int PeerSequence { get; private set; }
    /// <summary>Wo er es tut, falls es eine feste Stelle gibt.</summary>
    public RemoteAvatar.Spot? PeerSpot { get; private set; }
    /// <summary>Der eigene Spieler sitzt gerade an einem Computer.</summary>
    public bool IsAtTerminal => _sent == Motions.Act.Terminal;
    /// <summary>Boden unter dem eigenen Spieler.</summary>
    public Func<Vector3> OwnPosition { private get; set; }

    public ActionSync(SteamSession session, RoomSync rooms, DaySync day, ItemSync items, WorldSync world, MelonLogger.Instance log)
    {
        _session = session;
        _day = day;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        _session.LinkChanged += Reset;
        rooms.PeerEntered += Send;
        items.PickedUp += () => Start(Motions.Act.Grab, 0.9f);
        items.TakenByPeer += item =>
        {
            _grabbed?.Destroy();
            _grabbed = Prop.FromItem(item);
        };
        world.Used += OnUsed;
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _workshop = null;
        _terminal = null;
        _locked.Clear(); // mit der Szene verschwunden
        _timed = Motions.Act.None;
        Reset();
    }

    private void Reset()
    {
        _sent = PeerAction = Motions.Act.None;
        _spot = PeerSpot = null;
        LockTelescope(false);
        PeerSequence++;
        _grabbed?.Destroy();
        _grabbed = null;
    }

    /// <summary>Der Gegenstand, den der Mitspieler gerade genommen hat. Gehört danach dem Aufrufer.</summary>
    public Prop TakeGrabbed()
    {
        var item = _grabbed;
        _grabbed = null;
        return item;
    }

    private void Start(Motions.Act action, float seconds, Vector3? at = null)
    {
        _spot = null;
        if (at is { } point && OwnPosition != null)
        {
            var way = point - OwnPosition();
            _spot = new(point, Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg);
        }
        _timed = action;
        _timedUntil = Time.realtimeSinceStartup + seconds;
        if (!_session.IsLinked || _day.Day == 0) return;
        _sent = action;
        _sequence++;
        Send();
    }

    /// <summary>Ein Objekt durchläuft nach einem eigenen Klick einen Zustand.</summary>
    private void OnUsed(Transform target, string state)
    {
        var name = target.name;
        if (name == Workbench)
        {
            if (_workshop == null) _workshop = GameObject.Find(Workbench)?.GetComponent<PlayMakerFSM>();
        }
        else if (name.StartsWith("DIRT PILE"))
        {
            if (state is "Click" or "Click 2") Start(Motions.Act.Dig, 1.4f, target.position);
            else if (state == "Click 3") Start(Motions.Act.Jackhammer, 1.4f, target.position);
        }
        else if (name == "Dig Trigger" && state.StartsWith("Fade Down")) Start(Motions.Act.Dig, 1.4f, target.position);
        else if (name.StartsWith(PetTrigger)) { if (state == "State 2") Start(Motions.Act.Pet, 2f, HeadOf(target)); }
        else if (target.GetComponent<PlayMakerFSM>()?.FsmVariables.FindFsmGameObject("ComputerSystem") != null) _terminal = new(target.position, target.eulerAngles.y + 180f); // der Computer zeigt zum Benutzer
        else if (name == "Trunk Code" && state.StartsWith("LOCK BREAK")) Start(Motions.Act.Hammer, 1.15f);
        else if (Walls.IsMatch(name) && state == (name == "Falling Bricks" ? "State 6" : "State 1")) Start(Motions.Act.PowerHammer, 2.5f);
    }

    public void Update()
    {
        var now = Time.realtimeSinceStartup;
        if (!_inEstate || now < _nextCheck || !_session.IsLinked || _day.Day == 0) return;
        _nextCheck = now + CheckInterval;
        LockTelescope(PeerAction == Motions.Act.Telescope && _session.IsLinked);
        var action = now < _timedUntil && _timed != Motions.Act.None ? _timed : Ongoing();
        if (action == _sent) return;
        if (action != _timed) _spot = action switch { Motions.Act.Terminal => _terminal, Motions.Act.Telescope => FindEyepiece(), _ => null };
        _sent = action;
        _sequence++;
        Send();
    }

    /// <summary>Was so lange dauert, wie ein Fenster offen ist.</summary>
    private Motions.Act Ongoing()
    {
        if (!RoomBuilder.IsDayRunning) return Motions.Act.None;
        if (RoomBuilder.IsDraftOpen) return Motions.Act.Draft;
        if (Fsms.Find("UI OVERLAY CAM/MENU")?.FsmVariables.FindFsmBool("BlueprintOpen")?.Value == true) return Motions.Act.Map;
        if (IsShown(ref _computer, "Computer System")) return Motions.Act.Terminal;
        if (IsShown(ref _stars, "Star Field")) return Motions.Act.Telescope;
        return _workshop != null && _workshop.ActiveStateName is ("wait" or "Click" or "State 3") ? Motions.Act.Craft : Motions.Act.None;
    }

    private const string PetTrigger = "Pet trigger", Telescope = "_GAMEPLAY/TELESCOPE", Eyepiece = "L4 Tele Rotation/Telescope/Star View";
    private static readonly string[] Wheels = { "WHEEL LOW/RIGHT TURN", "WHEEL LOW/LEFT TURN", "WHEEL HIGH/Turn Up", "WHEEL HIGH/Turn Down" };

    private static Vector3 HeadOf(Transform trigger) => trigger.GetComponent<Collider>() is { } head ? head.bounds.center : trigger.position;

    private static Transform FindTelescope()
    {
        var rooms = GridManager.Instance?.InstantiatedRoomList;
        for (var i = 0; i < (rooms?.Count ?? 0); i++)
            if (rooms[i] != null && rooms[i].transform.Find(Telescope) is { } found) return found;
        return null;
    }

    private static RemoteAvatar.Spot? FindEyepiece()
    {
        var eye = FindTelescope()?.Find(Eyepiece);
        return eye == null ? null : new(eye.position, eye.eulerAngles.y);
    }

    /// <summary>Solange der Mitspieler durch das Teleskop schaut, lässt es sich nicht drehen.</summary>
    private void LockTelescope(bool locked)
    {
        if (locked == _locked.Count > 0) return;
        if (!locked)
        {
            foreach (var part in _locked) if (part != null) part.enabled = true;
            _locked.Clear();
            return;
        }
        if (FindTelescope() is not { } telescope) return;
        foreach (var name in Wheels)
        {
            if (telescope.Find(name) is not { } wheel) continue;
            foreach (var part in wheel.GetComponentsInChildren<Collider>(true))
                if (part.enabled) { part.enabled = false; _locked.Add(part); }
        }
    }

    private Transform _computer, _stars;

    private static bool IsShown(ref Transform screen, string name)
    {
        if (screen == null) screen = GameObject.Find("UI OVERLAY CAM")?.transform.Find(name);
        return screen != null && screen.gameObject.activeInHierarchy;
    }

    private void Send()
    {
        var message = new byte[MessageSize + (_spot == null ? 0 : SpotSize)];
        message[0] = Kind;
        BitConverter.TryWriteBytes(new Span<byte>(message, 1, 4), _day.Day);
        message[5] = (byte)_sent;
        message[6] = _sequence;
        if (_spot is { } spot)
        {
            var values = new[] { spot.Point.x, spot.Point.y, spot.Point.z, spot.Yaw };
            for (var i = 0; i < 4; i++) BitConverter.TryWriteBytes(new Span<byte>(message, MessageSize + i * 4, 4), values[i]);
        }
        _session.SendGameMessage(message);
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] != Kind) return;
        if (data.Length is not (MessageSize or MessageSize + SpotSize) || data[5] > (byte)Motions.Act.Pet)
        {
            _log.Unusual($"Unbekannte Handlung verworfen ({data.Length} Bytes).");
            return;
        }
        if (!_inEstate || BitConverter.ToInt32(data, 1) != _day.Day) return;
        PeerSpot = null;
        if (data.Length > MessageSize)
        {
            var values = new float[4];
            for (var i = 0; i < 4; i++) values[i] = BitConverter.ToSingle(data, MessageSize + i * 4);
            if (Array.TrueForAll(values, value => float.IsFinite(value) && Mathf.Abs(value) < 100000f)) PeerSpot = new(new Vector3(values[0], values[1], values[2]), values[3]);
        }
        PeerAction = (Motions.Act)data[5];
        if (PeerAction == Motions.Act.Telescope && PeerSpot is { } seat && FindTelescope()?.Find(Eyepiece) is { } tube) PeerSpot = seat with { Along = (tube.parent.position - tube.position).normalized };
        PeerSequence++;
#if DEV
        _log.Detail($"Mitspieler: {PeerAction}");
#endif
    }

#if DEV
    public void LogState() => _log.Detail($"Handlung: eigene {_sent} (Nr. {_sequence}), Mitspieler {PeerAction} bei {PeerSpot}, Räder gesperrt {_locked.Count}, eigener Ort {_spot}");
    public void TestStart(int action) => Start((Motions.Act)action, 3f);
#endif
}
