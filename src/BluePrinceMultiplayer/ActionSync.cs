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
    private static readonly Regex Walls = new("Collapsable Wall|Breakable Brick Wall|breackaway wall|BrickWall|Falling Bricks|^PLANKS$");

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly DaySync _day;
    private bool _inEstate;
    private float _nextCheck;
    private Motions.Act _timed, _sent;
    private float _timedUntil;
    private byte _sequence;
    private PlayMakerFSM _workshop; // Werkbank, die der eigene Spieler zuletzt angeklickt hat
    private RemoteAvatar.Spot? _spot;
    private RemoteAvatar.Spot? _terminal; // zuletzt angeklickter Computer
    private readonly ItemSync _items;
    private readonly WorldSync _world;
    private IntPtr _last;            // zuletzt angeklicktes Objekt
    private float _lastUntil, _readingUntil, _ateUntil, _pickedUntil;
    private Vector3 _pickedAt; // dort lag, was gerade aufgehoben wird
    private bool _reading;
    private RemoteAvatar.Spot? _touched;

    // Was man mit der Hand tut, nach dem Namen des angeklickten Objekts. Der erste Treffer zählt, alles übrige ist ein Knopf.
    // Eltern zählen mit, außer bei None und Door. Geprüft gegen alle anklickbaren Objekte aus den Spieldaten.
    private static readonly (Regex Name, Motions.Act Act, float Seconds)[] Touches =
    {
        (new(@"^FAUCET$|(?i)^gas knob|^pipe switcher|^wind-up key"), Motions.Act.Twist, 1.4f),
        (new(@"(?i)\bglobe\b"), Motions.Act.Spin, 1.2f),
        (new(@"^Keycard Switch|^Breaker \d"), Motions.Act.Press, 0.9f), // kleine Schalter im Sicherungskasten
        (new(@"^(EXIT|Exit|NO BUTTON|Item [Ss]lot|clickblocker|STAIRS|Left - Exit|Right - Exit|Darts - Exit|Blueprint Roll|RETURN|BACK|GEM |KEY$|CABINET KEY|COIN|JACKHAMMER|Clicker$|clickright)|EXITCLICK|Click blocker|TOKEN|Exit|First Collider|Commissary Collider"), Motions.Act.None, 0f),
        (new(@"^Door Code|^Standalone Door Code|Basement Door|Underground Door|Door Handle|^Door Click|^Left Door$|Gate Collid|^Collider Door|^Sanctum Door"), Motions.Act.Door, 1.1f),
        (new(@"Key Reader|Keycard"), Motions.Act.Swipe, 1.3f),
        (new(@"(?i)\blid\b|^inside click|^trunk (green|blue|red)|^trunks$|^car trunk$|lunch box$|(package|freight) clickable"), Motions.Act.Lid, 1.5f),
        (new(@"^Trunk Code|^(VAULT KEY|Vault Key)|^Locker Trigger|^Keyhole|^LOCK CLICK"), Motions.Act.Unlock, 1.6f),
        (new(@"(?i)lever|candlestick handle|^arm$|^slider$"), Motions.Act.Lever, 1.4f),
        (new(@"(?i)^(hero )?draw ?\d|^draw [rl]$|drawer|^book - gameplay"), Motions.Act.Pull, 1.3f),
        (new(@"(?i)valve|crank|^(left|right) turn|^turn (up|down)|master gear|fountain gear|rot fix"), Motions.Act.Valve, 2.4f),
        (new(@"^TORCH$|replace?ment|^KNIGHTS SHIELD|^MORNING STAR"), Motions.Act.Give, 1.3f), // Halterungen in der Armory
        (new(@"(Find|Dig)( - m|$)|^Allowance Envelope"), Motions.Act.Grab, 0.9f), // gefundene Baupläne
        (new(@"^Vase \d"), Motions.Act.Hammer, 1.15f), // geht nur mit einem Hammer
        (new(@"(?i)candle|torch"), Motions.Act.Light, 1.8f),
        (new(@"(?i)checkout|trade button|offering|^room8statue"), Motions.Act.Give, 1.3f),
    };
    private static readonly Regex Papers = new(@"(?i)- ?(doc|pic|frame)$|memo|^tent |^book(?! - gameplay)|diary(?! key)|letter$|postcard|^(print|print notes)");
    private static readonly Regex Foods = new(@"(?i)^(?!book)(.* )?(apple|banana|orange|cupcake|pear|grapes?|cheese|cake|dinner|meal|salad|soup|bacon|eggs?|food|snack)\b(?!.*icon)");
    private static readonly Regex Screens = new(@"^(UI OVERLAY CAM|VIDEO CAM|DRAFT UI|DAY|Global |MENU|NEW GAME|FPS)");
    private const float TouchDistance = 3.5f, ReadGrace = 1.2f;

    private readonly List<Collider> _locked = new(); // Handräder, solange ein Mitspieler durch das Teleskop schaut

    /// <summary>Was ein Mitspieler gerade tut. <see cref="Sequence"/> ändert sich mit jeder neuen Handlung.</summary>
    public sealed class Doing
    {
        public Motions.Act Act;
        public int Sequence;
        /// <summary>Wo er es tut, falls es eine feste Stelle gibt.</summary>
        public RemoteAvatar.Spot? Spot;
        public Prop Grabbed;

        /// <summary>Der Gegenstand, den er gerade genommen hat. Gehört danach dem Aufrufer.</summary>
        public Prop TakeGrabbed()
        {
            var item = Grabbed;
            Grabbed = null;
            return item;
        }
    }

    private readonly Doing[] _peers = System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(new int[Net.Router.Slots], _ => new Doing()));
    public Doing Of(int slot) => _peers[slot];
    /// <summary>Der eigene Spieler sitzt gerade an einem Computer.</summary>
    public bool IsAtTerminal => _sent == Motions.Act.Terminal;
    /// <summary>Der eigene Spieler mit Kamera und Steuerung.</summary>
    public LocalPlayer Body { private get; set; }
    public Func<bool> IsRiding { private get; set; }
    public Func<bool> IsPushing { private get; set; }
    /// <summary>Boden unter dem eigenen Spieler.</summary>
    public Func<Vector3> OwnPosition { private get; set; }

    public ActionSync(SteamSession session, RoomSync rooms, DaySync day, ItemSync items, WorldSync world, MelonLogger.Instance log)
    {
        _session = session;
        _day = day;
        _log = log;
        _items = items;
        _world = world;
        _session.GameMessageReceived += OnMessage;
        _session.Joined += Reset;
        _session.Left += player => Reset(player.Slot);
        rooms.PeerEntered += Send;
        items.PickedUp += () =>
        {
            if (Time.realtimeSinceStartup < _ateUntil) Start(Motions.Act.Eat, 2f);
            else Start(Motions.Act.Grab, 0.9f, Time.realtimeSinceStartup < _pickedUntil ? _pickedAt : null);
        };
        items.TakenByPeer += item =>
        {
            if (_session.Sender < 0) return; // kam schon vor dem Tagesbeginn
            var by = _peers[_session.Sender];
            by.Grabbed?.Destroy();
            by.Grabbed = Prop.FromItem(item);
        };
        world.Used += OnUsed;
        world.ItemUsed += OnItemUsed;
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _workshop = null;
        _terminal = null;
        _locked.Clear(); // mit der Szene verschwunden
        _timed = Motions.Act.None;
        _reading = false;
        _touched = null;
        _last = IntPtr.Zero;
        _sent = Motions.Act.None;
        _spot = null;
        for (var slot = 0; slot < _peers.Length; slot++) Reset(slot);
        LockTelescope(false);
    }

    private void Reset(int slot)
    {
        var peer = _peers[slot];
        peer.Act = Motions.Act.None;
        peer.Spot = null;
        peer.Sequence++;
        peer.Grabbed?.Destroy();
        peer.Grabbed = null;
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
        else Touch(target);
    }

    /// <summary>Alles, was man ohne Werkzeug anfasst. Zählt nur beim ersten Zustand nach dem Klick.</summary>
    private void Touch(Transform target)
    {
        var now = Time.realtimeSinceStartup;
        var again = target.Pointer == _last && now < _lastUntil;
        _last = target.Pointer;
        _lastUntil = now + 0.7f;
        if (again || _world.HeldBox != null || Body?.Camera == null || Screens.IsMatch(target.root.name)) return;
        var name = target.name;
        var point = PointOn(target);
#if DEV
        _log.Detail($"Angefasst: {name}, {Vector3.Distance(point, Body.Camera.transform.position):0.0} m entfernt, wartet auf Einfrieren {Body.IsFrozen}, am Rätsel {Body.IsAtPuzzle}");
#endif
        if (Vector3.Distance(point, Body.Camera.transform.position) > TouchDistance) return;
        if (Papers.IsMatch(name))
        {
            _reading = true;
            _readingUntil = now + ReadGrace;
            return;
        }
        if (Foods.IsMatch(name))
        {
            _ateUntil = now + 1.5f; // liegt es als Gegenstand da, beginnt die Bewegung mit dem Aufheben
            if (_items.IdOf(target) == 0) Start(Motions.Act.Eat, 2f);
            return;
        }
        if (Body.IsAtPuzzle) return; // dort tüftelt die Figur schon
        for (var part = target; part != null; part = part.parent)
            if (_items.IdOf(part) != 0 && !name.StartsWith("Trunk") && !name.StartsWith("LID"))
            {
                // wird aufgehoben, die Hand greift dann dorthin
                _pickedAt = point;
                _pickedUntil = now + 1.5f;
                return;
            }
        _touched = ToSpot(point); // auch für das, was erst danach kommt, etwa das Zahlenfeld am Tresor
        var parent = target.parent == null ? "" : target.parent.name;
        foreach (var (pattern, act, seconds) in Touches)
        {
            if (!pattern.IsMatch(name) && (act is Motions.Act.None or Motions.Act.Door || !pattern.IsMatch(parent))) continue;
            if (act == Motions.Act.None) return;
            if (act == Motions.Act.Door && OwnPosition != null) point.y = Mathf.Clamp(point.y, OwnPosition().y + 0.9f, OwnPosition().y + 1.15f); // auf Höhe der Klinke
            _touched = ToSpot(point);
            Start(act, seconds, point);
            return;
        }
        Start(Motions.Act.Press, 0.9f, point);
    }

    private void OnItemUsed(Transform target)
    {
        var name = target.name;
        var act = name.Contains("Watering") || name.Contains("Cat Food") ? Motions.Act.Water
            : Regex.IsMatch(name, "Trigger$|LOCK|Door|^Click$|^LID$|^Inside") && name is not ("Proximity Trigger" or "Lever Trigger" or "Hole Trigger") ? Motions.Act.Unlock
            : name is "LEVER" or "Lever Trigger" or "Proximity Trigger" or "Offering Click" ? Motions.Act.Give : Motions.Act.None;
        if (act == Motions.Act.None || Body?.Camera == null) return;
        var point = PointOn(target);
        if (Vector3.Distance(point, Body.Camera.transform.position) < TouchDistance) Start(act, act == Motions.Act.Water ? 2.6f : act == Motions.Act.Unlock ? 1.6f : 1.3f, point);
    }

    /// <summary>Genau die angeklickte Stelle, sonst die Mitte des Objekts.</summary>
    private Vector3 PointOn(Transform target)
    {
        var eye = Body.Camera.transform;
        var collider = target.GetComponent<Collider>();
        if (collider != null && collider.Raycast(new Ray(eye.position, eye.forward), out var hit, TouchDistance)) return hit.point;
        return collider != null ? collider.bounds.center : target.position;
    }

    private RemoteAvatar.Spot? ToSpot(Vector3 point)
    {
        if (OwnPosition == null) return null;
        var way = point - OwnPosition();
        return new RemoteAvatar.Spot(point, Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg);
    }

    /// <summary>Geste auf Tastendruck. Gezeigt wird auf das, was man ansieht.</summary>
    public bool Gesture(Motions.Act act)
    {
        if (!_inEstate || !_session.IsLinked || _day.Day == 0 || !RoomBuilder.IsDayRunning || Body?.Camera == null || Ongoing() != Motions.Act.None) return false;
        Vector3? at = null;
        if (act == Motions.Act.Point)
        {
            var eye = Body.Camera.transform;
            at = eye.position + eye.forward * 30f;
            var nearest = 30f;
            foreach (var hit in Physics.RaycastAll(eye.position, eye.forward, 30f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                if (hit.distance < nearest && !hit.transform.IsChildOf(Body.Root)) { nearest = hit.distance; at = hit.point; }
        }
        Start(act, act == Motions.Act.ThumbsUp ? 1.9f : 2.2f, at);
        return true;
    }

    public void Update()
    {
        var now = Time.realtimeSinceStartup;
        if (!_inEstate || now < _nextCheck) return;
        _nextCheck = now + CheckInterval;
        LockTelescope(Array.Exists(_peers, peer => peer.Act == Motions.Act.Telescope));
        if (!_session.IsLinked || _day.Day == 0) return;
        var action = now < _timedUntil && _timed != Motions.Act.None ? _timed : Ongoing();
        if (action == _sent) return;
        if (action != _timed) _spot = action switch { Motions.Act.Terminal => _terminal, Motions.Act.Telescope => FindEyepiece(), Motions.Act.Tinker => _world.HeldBox is { } box ? ToSpot(box) : _touched, _ => null };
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
        if (IsRiding?.Invoke() == true) return Motions.Act.Sit;
        if (IsPushing?.Invoke() == true) return Motions.Act.Push;
        var frozen = Body?.IsFrozen == true;
        if (_reading && !frozen && Time.realtimeSinceStartup > _readingUntil) _reading = false;
        if (_reading) return frozen ? Motions.Act.Read : Motions.Act.None;
        var crafts = _workshop != null && _workshop.ActiveStateName is ("wait" or "Click" or "State 3");
        if (crafts) return Motions.Act.Craft;
        return _world.HeldBox != null || Body?.IsAtPuzzle == true ? Motions.Act.Tinker : Motions.Act.None;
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
        if (data.Length is not (MessageSize or MessageSize + SpotSize) || data[5] > (byte)Motions.Act.Spin || data[5] is (byte)Motions.Act.Watch or (byte)Motions.Act.Stretch || data[5] == (byte)Motions.Act.PetLow)
        {
            _log.Unusual($"Unbekannte Handlung verworfen ({data.Length} Bytes).");
            return;
        }
        if (!_inEstate || BitConverter.ToInt32(data, 1) != _day.Day) return;
        var peer = _peers[_session.Sender];
        peer.Spot = null;
        if (data.Length > MessageSize)
        {
            var values = new float[4];
            for (var i = 0; i < 4; i++) values[i] = BitConverter.ToSingle(data, MessageSize + i * 4);
            if (Array.TrueForAll(values, value => float.IsFinite(value) && Mathf.Abs(value) < 100000f)) peer.Spot = new(new Vector3(values[0], values[1], values[2]), values[3]);
        }
        peer.Act = (Motions.Act)data[5];
        if (peer.Act == Motions.Act.Telescope && peer.Spot is { } seat && FindTelescope()?.Find(Eyepiece) is { } tube) peer.Spot = seat with { Along = (tube.parent.position - tube.position).normalized };
        peer.Sequence++;
#if DEV
        _log.Detail($"Platz {_session.Sender}: {peer.Act}");
#endif
    }

#if DEV
    public void LogState() => _log.Detail($"Handlung: eigene {_sent} (Nr. {_sequence}), Mitspieler {string.Join(", ", Array.ConvertAll(_peers, peer => $"{peer.Act} bei {peer.Spot}"))}, Räder gesperrt {_locked.Count}, eigener Ort {_spot}");
    public void TestStart(int action) => Start((Motions.Act)action, 3f);
    public void TestTouch(string name) => Touch(GameObject.Find(name).transform);
#endif
}
