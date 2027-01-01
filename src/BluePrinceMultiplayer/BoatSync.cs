using System;
using System.Collections.Generic;
using System.IO;
using Il2Cpp;
using Il2CppHutongGames.PlayMaker;
using Il2CppHutongGames.PlayMaker.Actions;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Die beiden Boote im Reservoir. Wer einsteigt, wartet kurz auf alle, die in der Nähe sind; dann fahren sie
/// zusammen. Wer nicht mitfährt, sieht das Boot mit den anderen über das Wasser fahren.
/// </summary>
internal sealed class BoatSync
{
    private const byte Kind = 75;
    private const string Root = "UNDERGROUND", Progress = "Float Float", Boards = "State 7";
    private const float SendInterval = 0.12f, NearBoat = 9f, WaitSeconds = 20f, Lost = 3f, NearDock = 6f, CallSeconds = 6f;
    private const float Ahead = 0.004f; // so weit darf ein anderer vorn liegen, bevor das eigene Boot nachrückt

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

    /// <summary>Ein Mitspieler im Boot.</summary>
    private sealed class Rider { public int Trip = -1; public bool Started; public float Value, Speed, At; }

    // Der Bug zeigt nach -X: Wer als Zweiter einsteigt, sitzt hinter dem ersten, die nächsten beiden dazwischen an den Seiten.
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
    private bool _inEstate, _started;
    private int _own = -1;
    private readonly Rider[] _riders = { new(), new(), new(), new() }; // je Platz
    private readonly float[] _shown = new float[3]; // je Fahrt
    private FsmStateAction _muted;
    private float _since, _nextSend, _nextCheck, _stranded;

    public BoatSync(SteamSession session, DaySync day, PlayerSync players, DayEnd dayEnd, MelonLogger.Instance log)
    {
        _session = session;
        _day = day;
        _players = players;
        _dayEnd = dayEnd;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        _session.Joined += slot => _riders[slot] = new Rider();
        _session.Left += player => _riders[player.Slot] = new Rider();
    }

    private static Vector3 Seat(int number) => number switch
    {
        0 => Vector3.zero,
        1 => SecondSeat,
        2 => new Vector3(SecondSeat.x / 2f, 0f, 0.45f),
        _ => new Vector3(SecondSeat.x / 2f, 0f, -0.45f),
    };

    private int Aboard(int trip) => Array.FindAll(_riders, rider => rider.Trip == trip).Length;
    private bool AnyRider => Array.Exists(_riders, rider => rider.Trip >= 0);

    /// <summary>Mitspieler, die noch spielen und bei diesem Boot stehen, aber nicht darin sitzen.</summary>
    private List<string> Near(Trip trip)
    {
        var names = new List<string>();
        if (_session.IsSolo) return names;
        foreach (var (slot, pose) in _players.Poses)
            if (_dayEnd.IsAwake(slot) && !(_riders[slot].Trip is >= 0 and var boards && _trips[boards] == trip) && IsClose(trip, pose.Position)) names.Add(_session.NameOf(slot));
        return names;
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _own = -1;
        _started = false;
        for (var slot = 0; slot < _riders.Length; slot++) _riders[slot] = new Rider();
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
            if (_own >= 0) return !_started && Time.realtimeSinceStartup - _since > _trips[_own].Delay && Near(_trips[_own]) is { Count: > 0 } missing ? $"Waiting for {SteamSession.List(missing)} to get in ..." : "";
            var waiting = new List<string>();
            for (var slot = 0; slot < _riders.Length; slot++)
                if (_riders[slot] is { Trip: >= 0, Started: false } rider && IsClose(_trips[rider.Trip], _players.OwnPosition)) waiting.Add(_session.NameOf(slot));
            return waiting.Count == 0 ? "" : $"{SteamSession.List(waiting)} {(waiting.Count == 1 ? "is" : "are")} in the boat. Click the boat to ride along.";
        }
    }

    private static bool IsClose(Trip trip, Vector3 position) => trip.BoatFsm is { } boat && boat.gameObject.activeInHierarchy && Vector3.Distance(boat.transform.position, position) < NearBoat;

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
        foreach (var rider in _riders)
            if (rider.Started && now - rider.At > Lost) (rider.Trip, rider.Started) = (-1, false);
        if (_own < 0) return;

        var trip = _trips[_own];
        if (trip.BoatFsm is not { } boat) { Finish(false); return; }
        if (!_started)
        {
            var waited = now - _since;
            if (waited < trip.Delay || waited < WaitSeconds && Near(trip).Count > 0) return;
            _started = true;
            _since = now;
            Unmute();
            boat.SendEvent(trip.Signal);
            _log.Detail($"Boot legt ab ({trip.Click}), {Aboard(_own) + 1} an Bord.");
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

    /// <summary>Haben die anderen das Boot mitgenommen, säße man am Steg fest. Wer dort kurz wartet, bekommt es zurück.</summary>
    private void CallBack(float now)
    {
        for (var side = 0; side < 2; side++)
        {
            var other = _trips[1 - side];
            if (_own >= 0 || AnyRider || other.BoatFsm is not { } boat || !boat.gameObject.activeInHierarchy) break;
            if (_trips[side].ClickFsm is not { } here || here.gameObject.activeSelf || other.ClickFsm is not { gameObject.activeSelf: true }) continue;
            if (GameObject.Find($"{Root}/{Basin}/{_trips[side].Dock}")?.transform is not { } dock || Vector3.Distance(dock.position, _players.OwnPosition) > NearDock) continue;
            if (Near(other).Count > 0) continue;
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
            seat.position += boat.transform.TransformDirection(Seat(Aboard(index)));
        }
        _own = index;
        _started = false;
        _since = Time.realtimeSinceStartup;
        Send(Part.Boards);
    }

    /// <summary>Nach dem Spiel, das den Fahrweg in jedem Bild selbst setzt.</summary>
    public void LateUpdate()
    {
        if (!_inEstate) return;
        for (var i = 0; i < _trips.Length; i++)
        {
            Rider first = null; // wer am weitesten ist, führt das Boot
            foreach (var rider in _riders)
                if (rider.Trip == i && rider.Started && (first == null || rider.Value > first.Value)) first = rider;
            if (first != null) Follow(i, first);
        }
    }

    private void Follow(int index, Rider rider)
    {
        var trip = _trips[index];
        ref var shown = ref _shown[index];
        if (trip.BoatFsm is not { } boat || !boat.gameObject.activeInHierarchy || boat.FsmVariables.FindFsmFloat(Progress) is not { } progress) return;
        var target = Mathf.Min(1f, rider.Value + rider.Speed * Mathf.Min(0.5f, Time.realtimeSinceStartup - rider.At));
        if (_own >= 0 && (_own != index || !_started || boat.ActiveStateName != trip.Ride || target < progress.Value + Ahead)) return;
        if (_own < 0 && trip.Boat == Shore && boat.ActiveStateName is "State 9" or "State 10") return; // man ist selbst schon drüben
        shown = Mathf.Abs(target - shown) > 0.05f ? target : Mathf.Lerp(shown, target, 1f - Mathf.Exp(-8f * Time.unscaledDeltaTime));
        var kept = progress.Value;
        Movers.Apply(boat, trip.Ride, progress, shown);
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
        var rider = _riders[_session.Sender];
        switch ((Part)data[5])
        {
            case Part.Boards:
                rider.Trip = trip;
                rider.Started = false;
                break;
            case Part.Rides:
                var follows = rider.Trip == trip && rider.Started && now > rider.At;
                rider.Speed = follows ? Mathf.Clamp((value - rider.Value) / (now - rider.At), 0f, 0.05f) : 0f;
                if (!Array.Exists(_riders, known => known.Trip == trip && known.Started)) _shown[trip] = value;
                rider.Trip = trip;
                rider.Started = true;
                rider.Value = value;
                rider.At = now;
                break;
            case Part.Ends:
                var moved = rider.Started;
                rider.Trip = -1;
                rider.Started = false;
                if (moved && _own < 0 && Aboard(trip) == 0) Arrive(trip); // erst wenn der Letzte ausgestiegen ist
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
        _log.Detail($"Boot: selbst {_own} {_started}, Mitspieler {string.Join(", ", Array.ConvertAll(_riders, rider => $"{rider.Trip} {rider.Started} {rider.Value:0.000}"))}, Hinweis '{Notice}'");
    }
#endif
}
