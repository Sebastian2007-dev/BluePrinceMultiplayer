using System;
using System.IO;
using Il2Cpp;
using Il2CppHutongGames.PlayMaker;
using Il2CppHutongGames.PlayMaker.Actions;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Die beiden Boote im Reservoir. Wer einsteigt, wartet kurz auf den anderen, wenn der in der Nähe ist; dann fahren beide
/// zusammen. Fährt nur einer, fährt das Boot auch beim anderen mit ihm über das Wasser.
/// </summary>
internal sealed class BoatSync
{
    private const byte Kind = 75;
    private const string Root = "UNDERGROUND", Progress = "Float Float", Boards = "State 7";
    private const float SendInterval = 0.12f, NearBoat = 9f, WaitSeconds = 20f, Lost = 3f, NearDock = 6f, CallSeconds = 6f;
    private const float Ahead = 0.004f; // so weit darf der andere vorn liegen, bevor das eigene Boot nachrückt

    private enum Part : byte { Boards = 1, Called = 2, Rides = 3, Ends = 4 }

    private sealed class Trip
    {
        public string Boat, Click, Ride, Signal, End, Seat;
        public float Delay; // so lange nach dem Einsteigen legt das Boot im Spiel ab
        public PlayMakerFSM BoatFsm => Fsms.Find(Root, Boat);
        public PlayMakerFSM ClickFsm => Fsms.Find(Root, $"{Boat}/{Click}");
        public Vector3? SeatHome;
        public string Dock; // hier legt das Boot ab
    }

    private const string Persistent = "Global Persitent Manager"; // Schreibfehler stammt aus dem Spiel
    private const string Basin = "Reservoir/_GAMEPLAY", Control = Basin + "/Reservoir Water Control";
    private const string Lake = "Reservoir/_GAMEPLAY/WATER LEVEL/WATER LEVEL 13/Small boat controller/Small boat";
    private const string Shore = "Reservoir/_GAMEPLAY/WATER LEVEL/WATER LEVEL 6/Small boat near/Boat Controller (to Beach)/Physical Boat";

    private readonly Trip[] _trips =
    {
        new() { Boat = Lake, Click = "South Boat Click", Ride = "South to North", Signal = "Event 14", End = "Event 2", Seat = "Boat Target", Delay = 2f, Dock = "South Dock Target" },
        new() { Boat = Lake, Click = "North Boat Click", Ride = "North to South", Signal = "Event 12", End = "Event 1", Seat = "Boat Target", Delay = 2f, Dock = "North Dock Target" },
        new() { Boat = Shore, Click = "Boat Click", Ride = "State 3", Signal = "activate", End = "Begin", Seat = "Safe Trip Target", Delay = 3f },
    };

    // Der Bug zeigt nach -X: Wer als Zweiter einsteigt, sitzt hinter dem anderen.
#if DEV
    public static Vector3 SecondSeat = new(1.1f, 0f, 0f);
#else
    private static readonly Vector3 SecondSeat = new(1.1f, 0f, 0f);
#endif

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly DaySync _day;
    private readonly PlayerSync _players;
    private readonly DayEnd _dayEnd;
    private bool _inEstate, _started, _peerStarted;
    private int _own = -1, _peer = -1;
    private FsmStateAction _muted;
    private float _since, _nextSend, _nextCheck, _peerValue, _peerSpeed, _peerAt, _shown, _stranded;

    public BoatSync(SteamSession session, DaySync day, PlayerSync players, DayEnd dayEnd, MelonLogger.Instance log)
    {
        _session = session;
        _day = day;
        _players = players;
        _dayEnd = dayEnd;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        _session.LinkChanged += () => _peer = -1;
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _own = _peer = -1;
        _started = _peerStarted = false;
        _muted = null;
        foreach (var trip in _trips) trip.SeatHome = null;
    }

    /// <summary>Sitzt der eigene Spieler im Boot?</summary>
    public bool IsRiding => _own >= 0;

    public string Notice
    {
        get
        {
            if (!_inEstate || !_session.IsLinked) return "";
            if (_own >= 0) return !_started && Time.realtimeSinceStartup - _since > _trips[_own].Delay ? $"Waiting for {_session.PeerName} to get in ..." : "";
            return _peer >= 0 && !_peerStarted && IsClose(_trips[_peer], _players.OwnPosition) ? $"{_session.PeerName} is in the boat. Click the boat to ride along." : "";
        }
    }

    private static bool IsClose(Trip trip, Vector3 position) => trip.BoatFsm is { } boat && boat.gameObject.activeInHierarchy && Vector3.Distance(boat.transform.position, position) < NearBoat;

    private bool PeerPlays => _session.IsLinked && !_session.IsSolo && _day.PeerIsPlaying && !_dayEnd.PeerIsDone;

    public void Update()
    {
        if (!_inEstate || _day.Day == 0 || !RoomBuilder.IsDayRunning) return;
        var now = Time.realtimeSinceStartup;
        if (now >= _nextCheck)
        {
            _nextCheck = now + 0.5f;
            Watch();
            CallBack(now);
        }
        if (_peer >= 0 && _peerStarted && now - _peerAt > Lost) _peer = -1;
        if (_own < 0) return;

        var trip = _trips[_own];
        if (trip.BoatFsm is not { } boat) { Finish(false); return; }
        if (!_started)
        {
            var waited = now - _since;
            var together = _peer == _own;
            var waits = PeerPlays && !together && _players.PeerPose is { } pose && IsClose(trip, pose.Position) && waited < WaitSeconds;
            if (waited < trip.Delay || waits) return;
            _started = true;
            _since = now;
            Unmute();
            boat.SendEvent(trip.Signal);
            _log.Detail($"Boot legt ab ({trip.Click}), {(together ? "zu zweit" : "allein")}.");
            return;
        }
        if (boat.ActiveStateName == trip.Ride)
        {
            if (now < _nextSend) return;
            _nextSend = now + SendInterval;
            Send(Part.Rides, boat.FsmVariables.FindFsmFloat(Progress)?.Value ?? 0f);
        }
        else if (now - _since > 3f) Finish(true);
    }

    /// <summary>Hat der andere das Boot allein mitgenommen, säße man am Steg fest. Wer dort kurz wartet, bekommt es zurück.</summary>
    private void CallBack(float now)
    {
        for (var side = 0; side < 2; side++)
        {
            var other = _trips[1 - side];
            if (_own >= 0 || _peer >= 0 || other.BoatFsm is not { } boat || !boat.gameObject.activeInHierarchy) break;
            if (_trips[side].ClickFsm is not { } here || here.gameObject.activeSelf || other.ClickFsm is not { gameObject.activeSelf: true }) continue;
            if (GameObject.Find($"{Root}/{Basin}/{_trips[side].Dock}")?.transform is not { } dock || Vector3.Distance(dock.position, _players.OwnPosition) > NearDock) continue;
            if (_players.PeerPose is { } peer && PeerPlays && IsClose(other, peer.Position)) continue;
            if (_stranded == 0f) _stranded = now;
            if (now - _stranded < CallSeconds) return;
            _stranded = 0f;
            Arrive(1 - side);
            Send(Part.Called, 0f, 1 - side);
            _log.Detail($"Boot zurückgeholt ({_trips[side].Click}).");
            return;
        }
        _stranded = 0f;
    }

    /// <summary>Das Boot liegt nach dieser Fahrt am anderen Ufer. Das Spiel merkt sich das auch für die übrigen Wasserstände.</summary>
    private void Arrive(int index)
    {
        var trip = _trips[index];
        if (trip.Boat == Lake)
            foreach (var holder in new[] { Fsms.Find(Persistent), Fsms.Find(Root, Control) })
                if (holder?.FsmVariables.FindFsmBool("Near Shore") is { } near) near.Value = index == 0;
        // Zum Strand fährt das Boot für jeden einzeln, dort liegt es wieder bereit.
        if (trip.BoatFsm is { } boat && boat.gameObject.activeInHierarchy && boat.ActiveStateName is not ("State 9" or "State 10")) boat.SendEvent(trip.End);
    }

    private void Finish(bool arrived)
    {
        if (_own < 0) return;
        Send(Part.Ends);
        _log.Detail($"Bootsfahrt vorbei, angekommen {arrived}.");
        _own = -1;
        _started = false;
        Unmute();
    }

    private void Unmute()
    {
        if (_muted != null) _muted.Enabled = true;
        _muted = null;
    }

    private void Watch()
    {
        for (var i = 0; i < _trips.Length; i++)
        {
            if (_trips[i].ClickFsm is not { } click || WorldSync.Watched.ContainsKey(click.Fsm.Pointer)) continue;
            var index = i;
            WorldSync.Watched[click.Fsm.Pointer] = state => Entered(index, state);
        }
    }

    /// <summary>Beginnt der Zustand, in dem das Spiel den Spieler ins Boot setzt, übernimmt der Mod das Ablegen.</summary>
    private void Entered(int index, string state)
    {
        if (_session.IsSolo || !_session.IsLinked) return;
        var trip = _trips[index];
        if (state is "Skip" or "State 4" && _own == index) { Finish(false); return; }
        if (state != Boards || trip.ClickFsm is not { } click) return;
        Unmute();
        foreach (var action in click.Fsm.GetState(Boards).Actions)
            if (action?.TryCast<SendEvent>() is { delay.Value: > 0f } send && send.sendEvent?.Name == trip.Signal) // ohne Verzögerung geht dasselbe Signal an Video und Musik
            {
                action.Enabled = false;
                _muted = action;
            }
        if (_muted == null) { _log.Unusual($"Boot: Ablegen nicht gefunden ({trip.Click})."); return; }
        if (trip.BoatFsm is { } boat && (boat.transform.Find(trip.Seat) ?? GameObject.Find($"{Root}/{Basin}/{trip.Seat}")?.transform) is { } seat)
        {
            trip.SeatHome ??= seat.localPosition;
            seat.localPosition = trip.SeatHome.Value;
            if (_peer == index) seat.position += boat.transform.TransformDirection(SecondSeat);
        }
        _own = index;
        _started = false;
        _since = Time.realtimeSinceStartup;
        Send(Part.Boards);
    }

    /// <summary>Nach dem Spiel, das den Fahrweg in jedem Bild selbst setzt.</summary>
    public void LateUpdate()
    {
        if (!_inEstate || _peer < 0 || !_peerStarted) return;
        var trip = _trips[_peer];
        if (trip.BoatFsm is not { } boat || !boat.gameObject.activeInHierarchy || boat.FsmVariables.FindFsmFloat(Progress) is not { } progress) return;
        var target = Mathf.Min(1f, _peerValue + _peerSpeed * Mathf.Min(0.5f, Time.realtimeSinceStartup - _peerAt));
        if (_own >= 0 && (_own != _peer || !_started || boat.ActiveStateName != trip.Ride || target < progress.Value + Ahead)) return;
        if (_own < 0 && trip.Boat == Shore && boat.ActiveStateName is "State 9" or "State 10") return; // man ist selbst schon drüben
        _shown = Mathf.Abs(target - _shown) > 0.05f ? target : Mathf.Lerp(_shown, target, 1f - Mathf.Exp(-8f * Time.unscaledDeltaTime));
        var kept = progress.Value;
        Movers.Apply(boat, trip.Ride, progress, _shown);
        if (_own >= 0) progress.Value = kept;
    }

    private void Send(Part part, float value = 0f, int? trip = null)
    {
        if (!_session.IsLinked) return;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(Kind);
        writer.Write(_day.Day);
        writer.Write((byte)part);
        writer.Write((byte)(trip ?? _own));
        writer.Write(value);
        _session.SendGameMessage(stream.ToArray());
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] != Kind || data.Length != 11 || !_inEstate || _session.IsSolo || _day.Day == 0 || BitConverter.ToInt32(data, 1) != _day.Day) return;
        var trip = data[6];
        var value = BitConverter.ToSingle(data, 7);
        if (trip >= _trips.Length || !float.IsFinite(value) || value is < 0f or > 1f) return;
        var now = Time.realtimeSinceStartup;
        switch ((Part)data[5])
        {
            case Part.Boards:
                _peer = trip;
                _peerStarted = false;
                break;
            case Part.Rides:
                var follows = _peer == trip && _peerStarted && now > _peerAt;
                _peerSpeed = follows ? Mathf.Clamp((value - _peerValue) / (now - _peerAt), 0f, 0.05f) : 0f;
                if (!follows) _shown = value;
                _peer = trip;
                _peerStarted = true;
                _peerValue = value;
                _peerAt = now;
                break;
            case Part.Ends:
                var moved = _peerStarted;
                _peer = -1;
                _peerStarted = false;
                if (moved && _own < 0) Arrive(trip);
                break;
            case Part.Called:
                if (_own < 0) Arrive(trip);
                break;
        }
    }

#if DEV
    public void LogState()
    {
        foreach (var trip in _trips)
            _log.Detail($"Boot {trip.Click}: '{trip.BoatFsm?.ActiveStateName}' {trip.BoatFsm?.FsmVariables.FindFsmFloat(Progress)?.Value} bei {trip.BoatFsm?.transform.position.ToString("0.0")} vorn {trip.BoatFsm?.transform.forward.ToString("0.0")}, sichtbar {trip.BoatFsm?.gameObject.activeInHierarchy}, Klick '{trip.ClickFsm?.ActiveStateName}' {trip.ClickFsm?.gameObject.activeSelf} bei {trip.ClickFsm?.transform.position.ToString("0.0")}");
        _log.Detail($"Boot: selbst {_own} {_started}, Mitspieler {_peer} {_peerStarted} {_peerValue:0.000}, Hinweis '{Notice}'");
    }
#endif
}
