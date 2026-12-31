using System;
using Il2Cpp;
using Il2CppHutongGames.PlayMaker.Actions;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Alzara, die Wahrsagerin im Rumpus Room. Ihre Vorhersage gibt es einmal am Tag für beide. Wer beim Einwerfen der Münze
/// mit im Raum steht, sieht sie ebenfalls; bezahlt wird nur einmal.
/// </summary>
internal sealed class FortuneSync
{
    private const byte Kind = 68;
    private const string Machine = "_GAMEPLAY/FORTUNE TELLER PLACEHOLDER/Proximity Trigger", Video = "VIDEO CAM", Persistent = "Global Persitent Manager";
    private const string Paid = "State 2", Payment = "COIN SPEND", Counting = "State 4", Shown = "State 10", Offer = "Exit Frame";
    private const string Prophecy = "PROPHECY", Cooldown = "rumpus room cooldown";

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly DaySync _day;
    private readonly PlayerSync _players;
    private bool _inEstate, _watching;
    private PlayMakerFSM _machine;
    private int _prophecy, _cooldown; // Stand vor dieser Vorhersage: Beide Spiele zählen selbst weiter

    public FortuneSync(SteamSession session, RoomSync rooms, DaySync day, PlayerSync players, MelonLogger.Instance log)
    {
        _session = session;
        _day = day;
        _players = players;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        rooms.RoomBuilt += (room, _) =>
        {
            if (room.transform.Find(Machine)?.GetComponent<PlayMakerFSM>() is not { } machine) return;
            _machine = machine;
            WorldSync.Watched[machine.Fsm.Pointer] = OnState;
        };
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _machine = null;
        _watching = false;
    }

    private static Il2CppHutongGames.PlayMaker.FsmInt Saved(string name) => Fsms.Find(Persistent)?.FsmVariables.FindFsmInt(name);

    /// <summary>Läuft, bevor der Zustand beginnt.</summary>
    private void OnState(string state)
    {
        if (!_inEstate || _day.Day == 0 || _session.IsSolo) return;
        if (state == Paid && !_watching)
        {
            if (!_session.IsLinked) return;
            var message = new byte[13];
            message[0] = Kind;
            BitConverter.TryWriteBytes(new Span<byte>(message, 1, 4), _day.Day);
            BitConverter.TryWriteBytes(new Span<byte>(message, 5, 4), Saved(Prophecy)?.Value ?? 0);
            BitConverter.TryWriteBytes(new Span<byte>(message, 9, 4), Saved(Cooldown)?.Value ?? 0);
            _session.SendGameMessage(message);
        }
        else if (state == Counting && _watching)
        {
            if (Saved(Prophecy) is { } prophecy) prophecy.Value = _prophecy;
            if (Fsms.Find(Video) is { } video) WorldSync.Watched[video.Fsm.Pointer] = OnVideo;
        }
        else if (state == "State 8" && _watching)
        {
            _watching = false;
            Pay(true);
        }
    }

    private void OnVideo(string state)
    {
        if (!_watching || !state.EndsWith("Fortune")) return;
        if (Saved(Cooldown) is { } cooldown) cooldown.Value = _cooldown;
    }

    private void Pay(bool pays)
    {
        if (_machine?.Fsm.GetState(Payment) is not { } payment) return;
        foreach (var action in payment.Actions)
            if (action.TryCast<SetFsmInt>() != null || action.TryCast<SendEvent>() != null) action.Enabled = pays;
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] != Kind || data.Length != 13 || !_inEstate || _session.IsSolo || _day.Day == 0 || BitConverter.ToInt32(data, 1) != _day.Day) return;
        if (Fsms.Find("Global Manager")?.FsmVariables.FindFsmBool("prophecy today") is { } today) today.Value = true;
        if (_machine == null || _watching) return;
        _prophecy = BitConverter.ToInt32(data, 5);
        _cooldown = BitConverter.ToInt32(data, 9);
        var near = _machine.gameObject.activeInHierarchy && RoomBuilder.IsDayRunning && !RoomBuilder.IsDraftOpen && !_players.IsFrozen
                   && RoomSync.TileAt(_players.OwnPosition) == RoomSync.TileAt(_machine.transform.position);
        _log.Detail($"Alzara: Vorhersage des Mitspielers, {(near ? "mit im Raum" : "nicht im Raum")}");
        if (near && _prophecy is >= 0 and < 6)
        {
            _watching = true;
            Pay(false);
            _machine.Fsm.SetState(Paid);
        }
        else if (_machine.ActiveStateName == Offer) _machine.Fsm.SetState(Shown); // steht davor, bekommt heute aber nichts mehr
    }
}
