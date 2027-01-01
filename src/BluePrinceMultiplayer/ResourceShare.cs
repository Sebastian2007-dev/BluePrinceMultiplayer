using System;
using System.Collections.Generic;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Regel "gemeinsame Vorräte": Schlüssel, Edelsteine und Gold gehören allen. Der Host führt den Bestand. Jeder Gast meldet
/// die Summe seiner eigenen Änderungen und bekommt den Bestand zurück, zusammen mit dem, was davon schon eingerechnet ist.
/// So zählt jede Änderung genau einmal, auch bei Gleichzeitigkeit und nach einer Unterbrechung.
/// </summary>
internal sealed class ResourceShare
{
    private const byte Kind = 85;
    private const float Interval = 0.2f;
    private const float SettleTime = 1.5f; // Boni des Morgens abwarten
    private const int GuestLength = 21, HostLength = 33;

    private static readonly (string Path, string Value, string Change)[] Counters =
    {
        ("__SYSTEM/HUD/Keys", "KEYS", "Adjustment Amount"),
        ("__SYSTEM/HUD/Gems", "GEMS", "Gem Adjustment Amount"),
        ("__SYSTEM/HUD/Gold", "GOLD", "Adjustment Amount"),
    };

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly DaySync _day;
    private readonly LobbySync _lobby;
    private readonly System.Random _random = new();
    private bool _inEstate, _active, _send;
    private float _next, _runningSince;

    /// <summary>Hostseite: was ein Gast gemeldet hat und was davon schon im Bestand ist.</summary>
    private sealed class Account { public int[] Changes = new int[3]; public readonly int[] Applied = new int[3]; }

    private readonly Dictionary<int, Account> _accounts = new(); // nach Kennung des Gasts
    private readonly int[] _guests = new int[Net.Router.Slots]; // Kennung des Gasts auf diesem Platz, 0: noch nichts gehört
    private int _guest; // eigene Kennung, unterscheidet einen neu gestarteten Gast vom vorherigen
    private int[] _changes = new int[3]; // Gast: Summe der eigenen Änderungen
    private int[] _applied = new int[3]; // davon im Bestand
    private int[] _total; // Gast: Bestand des Hosts
    private int[] _known; // Gast: zuletzt gesehene eigene Werte; Host: zuletzt verschickter Bestand

    public ResourceShare(SteamSession session, RoomSync rooms, DaySync day, LobbySync lobby, MelonLogger.Instance log)
    {
        _session = session;
        _day = day;
        _lobby = lobby;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        rooms.PeerEntered += () => _send = true;
        _session.Left += player => _guests[player.Slot] = 0; // sein Konto bleibt, es kann noch etwas offen sein
    }

    /// <summary>Gilt auch, wenn die Verbindung gerade unterbrochen ist.</summary>
    private bool IsGuest => _day.FollowsHost;

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _runningSince = 0f;
        _active = false;
        Reset();
    }

    private void Reset()
    {
        _guest = IsGuest ? _random.Next(1, int.MaxValue) : 0;
        _accounts.Clear();
        Array.Clear(_guests, 0, _guests.Length);
        _changes = new int[3];
        _applied = new int[3];
        _total = _known = null;
        _send = true;
    }

    public void Update()
    {
        var now = Time.realtimeSinceStartup;
        if (!_inEstate || _day.Day == 0 || now < _next || !RoomBuilder.IsDayRunning) return;
        _next = now + Interval;
        if (_runningSince == 0f) _runningSince = now;
        if (now < _runningSince + SettleTime) return;
        // Ohne Verbindung gilt die Regel weiter: Der Gast sammelt seine Änderungen und meldet sie später.
        if (_session.IsLinked && _lobby.RulesKnown && _lobby.Rules.SharedResources != _active)
        {
            _active = !_active;
            // Beim Host kann die erste Meldung des Gasts schon da sein.
            if (!_active || IsGuest) Reset();
        }
        if (!_active) return;

        var values = Read();
        if (values == null) return;
        if (IsGuest) UpdateGuest(values);
        else UpdateHost(values);
    }

    private void UpdateHost(int[] values)
    {
        foreach (var account in _accounts.Values)
            for (var i = 0; i < 3; i++)
            {
                var change = account.Changes[i] - account.Applied[i];
                if (change == 0) continue;
                var value = Math.Max(0, values[i] + change);
                if (!Set(i, value)) continue;
                values[i] = value;
                account.Applied[i] = account.Changes[i];
                _send = true;
            }
        values = Read();
        if (_known == null || !values.AsSpan().SequenceEqual(_known)) _send = true;
        _known = values;
        if (!_send || !_session.IsLinked) return;
        _send = false;
        for (var slot = 0; slot < _guests.Length; slot++)
            if (_guests[slot] is not 0 and var guest) Send(slot, guest, HostLength, _accounts[guest].Applied, values);
    }

    private void UpdateGuest(int[] values)
    {
        if (_known != null)
            for (var i = 0; i < 3; i++)
            {
                if (values[i] == _known[i]) continue;
                _changes[i] += values[i] - _known[i];
                _send = true;
            }
        if (_send && _session.IsLinked)
        {
            _send = false;
            Send(0, _guest, GuestLength, _changes);
        }
        if (_total == null) return;
        for (var i = 0; i < 3; i++)
        {
            var target = Math.Max(0, _total[i] + _changes[i] - _applied[i]);
            if (target == values[i]) continue;
            if (Set(i, target)) values[i] = target;
            else if (_known == null) return; // erst mit dem Bestand des Hosts beginnen, dann mitzählen
        }
        _known = values;
    }

    private static int[] Read()
    {
        var values = new int[3];
        for (var i = 0; i < 3; i++)
        {
            var value = Fsms.Find(Counters[i].Path)?.FsmVariables.GetFsmInt(Counters[i].Value);
            if (value == null) return null;
            values[i] = value.Value;
        }
        return values;
    }

    /// <summary>
    /// Der Wert wird direkt gesetzt, eine Änderung um null zeigt ihn nur noch an. So löst ein Mitspieler hier weder
    /// Geldbeutel noch Sperren oder Zähler im Spielstand aus. Eingefrorene Vorräte nehmen nichts an.
    /// </summary>
    private bool Set(int index, int value)
    {
        var (path, name, change) = Counters[index];
        var counter = Fsms.Find(path);
        if (counter == null || counter.ActiveStateName is not ("Start Game" or "State 1")) return false;
        var number = counter.FsmVariables.GetFsmInt(name);
        _log.Detail($"Gemeinsame Vorräte: {name} {number.Value} -> {value}");
        number.Value = value;
        counter.FsmVariables.GetFsmInt(change).Value = 0;
        counter.SendEvent("Update");
        return true;
    }

    private void Send(int slot, int guest, int length, params int[][] numbers)
    {
        var message = new byte[length];
        message[0] = Kind;
        BitConverter.TryWriteBytes(new Span<byte>(message, 1, 4), _day.Day);
        BitConverter.TryWriteBytes(new Span<byte>(message, 5, 4), guest);
        var at = 9;
        foreach (var part in numbers)
            foreach (var number in part)
            {
                BitConverter.TryWriteBytes(new Span<byte>(message, at, 4), number);
                at += 4;
            }
        _session.SendTo(slot, message);
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] != Kind || !_inEstate || _session.IsSolo || data.Length != (IsGuest ? HostLength : GuestLength)) return;
        if (_day.Day == 0 || BitConverter.ToInt32(data, 1) != _day.Day) return;
        var guest = BitConverter.ToInt32(data, 5);
        int[] first = Numbers(data, 9);
        if (IsGuest)
        {
            if (guest != _guest) return;
            var total = Numbers(data, 21);
            if (Array.Exists(total, number => number < 0)) return;
            _applied = first;
            _total = total;
            return;
        }
        if (guest == 0) return;
        if (!_accounts.TryGetValue(guest, out var account)) _accounts[guest] = account = new Account();
        account.Changes = first;
        _guests[_session.Sender] = guest;
        _send = true;
    }

    private static int[] Numbers(byte[] data, int from) => new[] { BitConverter.ToInt32(data, from), BitConverter.ToInt32(data, from + 4), BitConverter.ToInt32(data, from + 8) };
}
