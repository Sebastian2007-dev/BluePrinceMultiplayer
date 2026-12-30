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
    private const int MessageSize = 7;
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

    /// <summary>Was der Mitspieler gerade tut. <see cref="PeerSequence"/> ändert sich mit jeder neuen Handlung.</summary>
    public Motions.Act PeerAction { get; private set; }
    public int PeerSequence { get; private set; }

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
        _timed = Motions.Act.None;
        Reset();
    }

    private void Reset()
    {
        _sent = PeerAction = Motions.Act.None;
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

    private void Start(Motions.Act action, float seconds)
    {
        _timed = action;
        _timedUntil = Time.realtimeSinceStartup + seconds;
        if (!_session.IsLinked || _day.Day == 0) return;
        _sent = action;
        _sequence++;
        Send();
    }

    /// <summary>Ein Objekt durchläuft nach einem eigenen Klick einen Zustand.</summary>
    private void OnUsed(string name, string state)
    {
        if (name == Workbench)
        {
            if (_workshop == null) _workshop = GameObject.Find(Workbench)?.GetComponent<PlayMakerFSM>();
        }
        else if (name.StartsWith("DIRT PILE"))
        {
            if (state is "Click" or "Click 2") Start(Motions.Act.Dig, 1.4f);
            else if (state == "Click 3") Start(Motions.Act.Jackhammer, 1.4f);
        }
        else if (name == "Dig Trigger" && state.StartsWith("Fade Down")) Start(Motions.Act.Dig, 1.4f);
        else if (name == "Trunk Code" && state.StartsWith("LOCK BREAK")) Start(Motions.Act.Hammer, 1.15f);
        else if (Walls.IsMatch(name) && state == (name == "Falling Bricks" ? "State 6" : "State 1")) Start(Motions.Act.PowerHammer, 2.5f);
    }

    public void Update()
    {
        var now = Time.realtimeSinceStartup;
        if (!_inEstate || now < _nextCheck || !_session.IsLinked || _day.Day == 0) return;
        _nextCheck = now + CheckInterval;
        var action = now < _timedUntil && _timed != Motions.Act.None ? _timed : Ongoing();
        if (action == _sent) return;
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

    private Transform _computer, _stars;

    private static bool IsShown(ref Transform screen, string name)
    {
        if (screen == null) screen = GameObject.Find("UI OVERLAY CAM")?.transform.Find(name);
        return screen != null && screen.gameObject.activeInHierarchy;
    }

    private void Send()
    {
        var message = new byte[MessageSize];
        message[0] = Kind;
        BitConverter.TryWriteBytes(new Span<byte>(message, 1, 4), _day.Day);
        message[5] = (byte)_sent;
        message[6] = _sequence;
        _session.SendGameMessage(message);
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] != Kind) return;
        if (data.Length != MessageSize || data[5] > (byte)Motions.Act.Telescope)
        {
            _log.Unusual($"Unbekannte Handlung verworfen ({data.Length} Bytes).");
            return;
        }
        if (!_inEstate || BitConverter.ToInt32(data, 1) != _day.Day) return;
        PeerAction = (Motions.Act)data[5];
        PeerSequence++;
#if DEV
        _log.Detail($"Mitspieler: {PeerAction}");
#endif
    }

#if DEV
    public void LogState() => _log.Detail($"Handlung: eigene {_sent} (Nr. {_sequence}), Mitspieler {PeerAction}");
    public void TestStart(int action) => Start((Motions.Act)action, 3f);
#endif
}
