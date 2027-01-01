using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Il2Cpp;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Regel "gemeinsames Inventar": Was einer aufhebt, haben beide, was einer verbraucht oder verliert, ist bei beiden weg.
/// Verglichen wird die Inventarliste des Spiels mit dem letzten bekannten Stand; so zählt jeder Weg hinein und hinaus.
/// </summary>
internal sealed class InventoryShare
{
    private const byte Kind = 84;
    private const float Interval = 0.25f;
    private const float LostAfter = 0.5f; // manche Abläufe im Spiel nehmen etwas nur kurz heraus
    private const int MaxItems = 100, MaxName = 80;

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly DaySync _day;
    private readonly LobbySync _lobby;
    private readonly HashSet<string> _known = new();
    private readonly HashSet<string> _used = new(); // heute verbraucht: kommt nach einer Unterbrechung nicht vom anderen zurück
    private readonly Dictionary<string, float> _missing = new();
    private readonly List<(string From, byte[] Data)> _waiting = new();
    private string _usedBy = "";
    private bool _inEstate, _active, _sendAll;
    private float _next;

    private const string Workbench = "WorkShop Activate", BenchOpen = "State 3", BenchListener = "ICONS TEXT/Escape listener", BenchCancel = "escape";
    private const float CancelInterval = 0.7f, NoticeSeconds = 6f;
    private PlayMakerFSM _bench; // wird gerade geschlossen
    private float _nextCancel, _cancelUntil, _noticeUntil;

    public string Notice => Time.realtimeSinceStartup < _noticeUntil ? $"{_usedBy} used some of these items. The workbench was closed." : "";

    /// <summary>
    /// Die Werkbank liest das Inventar nur beim Öffnen. Hat der andere inzwischen etwas davon verbraucht, ließe es sich hier noch
    /// einmal verbauen. Sie wird geschlossen wie mit Esc: Jeder Druck nimmt erst ein gewähltes Teil zurück, der letzte verlässt sie.
    /// </summary>
    private void LeaveBench(float now)
    {
        if (_bench == null) return;
        if (_bench.ActiveStateName != BenchOpen || now > _cancelUntil) { _bench = null; return; }
        if (now < _nextCancel) return;
        _nextCancel = now + CancelInterval;
        var listener = _bench.transform.parent.Find(BenchListener);
        if (listener != null) listener.GetComponent<PlayMakerFSM>()?.SendEvent(BenchCancel);
    }

    public InventoryShare(SteamSession session, RoomSync rooms, DaySync day, LobbySync lobby, MelonLogger.Instance log)
    {
        _session = session;
        _day = day;
        _lobby = lobby;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        rooms.PeerEntered += () => _sendAll = true;
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _active = _sendAll = false;
        _known.Clear();
        _used.Clear();
        _missing.Clear();
        _waiting.Clear();
        _bench = null;
        _noticeUntil = 0f;
    }

    public void Update()
    {
        var now = Time.realtimeSinceStartup;
        if (_inEstate) LeaveBench(now);
        if (!_inEstate || _day.Day == 0 || now < _next) return;
        _next = now + Interval;
        // Ohne Verbindung gilt die Regel von vorher weiter, damit Verbrauchtes gemerkt wird.
        if (_session.IsLinked && _lobby.RulesKnown && _lobby.Rules.SharedInventory != _active)
        {
            _active = !_active;
            _known.Clear();
            _used.Clear();
            _missing.Clear();
            _waiting.Clear();
            _sendAll = _active;
        }
        if (!_active || !Inventory.IsReady) return;

        var owned = new HashSet<string>(Inventory.Tradable());
        List<string> added = new(), lost = new();
        foreach (var name in owned)
        {
            _missing.Remove(name);
            if (!_known.Add(name)) continue;
            _used.Remove(name);
            added.Add(name);
        }
        foreach (var name in _known)
            if (!owned.Contains(name) && _missing.TryAdd(name, now + LostAfter) is false && now >= _missing[name]) lost.Add(name);
        foreach (var name in lost)
        {
            _known.Remove(name);
            _missing.Remove(name);
            _used.Add(name);
        }

        if (!_session.IsLinked) return;
        if (_sendAll)
        {
            _sendAll = false;
            Send(_known, _used, true);
        }
        else if (added.Count + lost.Count > 0) Send(added, lost, false);
        if (_waiting.Count == 0) return;
        var messages = _waiting.ToArray();
        _waiting.Clear();
        foreach (var (from, data) in messages) Apply(from, data);
    }

    private void Send(ICollection<string> added, ICollection<string> lost, bool full)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8);
        writer.Write(Kind);
        writer.Write(_day.Day);
        writer.Write(full);
        foreach (var names in new[] { added, lost })
        {
            writer.Write((byte)names.Count);
            foreach (var name in names) writer.Write(name);
        }
        _session.SendGameMessage(stream.ToArray());
        _log.Detail($"Gemeinsames Inventar: dazu [{string.Join(", ", added)}], weg [{string.Join(", ", lost)}]");
    }

    /// <summary>Angewendet wird erst in Update, wenn Regel und Inventar bereit sind.</summary>
    private void OnMessage(byte[] data)
    {
        if (data[0] != Kind || !_inEstate || _session.IsSolo || data.Length < 8 || _day.Day == 0 || BitConverter.ToInt32(data, 1) != _day.Day) return;
        if (_waiting.Count < MaxItems) _waiting.Add((_session.SenderName, data));
    }

    private void Apply(string from, byte[] data)
    {
        var full = data[5] != 0;
        var lists = new[] { new List<string>(), new List<string>() };
        try
        {
            using var reader = new BinaryReader(new MemoryStream(data), Encoding.UTF8);
            reader.ReadBytes(6);
            foreach (var names in lists)
            {
                var count = reader.ReadByte();
                if (count > MaxItems) throw new FormatException();
                for (var i = 0; i < count; i++)
                {
                    var name = reader.ReadString();
                    if (name.Length is 0 or > MaxName) throw new FormatException();
                    names.Add(name);
                }
            }
        }
        catch (Exception e) when (e is IOException or FormatException or ArgumentException)
        {
            _log.Unusual("Unlesbare Inventarnachricht verworfen.");
            return;
        }

        foreach (var name in lists[0])
        {
            if (_known.Contains(name) || full && _used.Contains(name)) continue;
            if (!Inventory.CanMove(name)) { _log.Unusual($"Gemeinsames Inventar: '{name}' unbekannt."); continue; }
            if (!Inventory.Add(name)) continue;
            _known.Add(name);
            _used.Remove(name);
            _log.Detail($"Gemeinsames Inventar: {name} vom Mitspieler erhalten.");
        }
        foreach (var name in lists[1])
        {
            _used.Add(name);
            _missing.Remove(name);
            if (!_known.Remove(name)) continue;
            if (!Inventory.Remove(name)) continue;
            _log.Detail($"Gemeinsames Inventar: {name} hat der Mitspieler verbraucht.");
            if (_bench != null || GameObject.Find(Workbench)?.GetComponent<PlayMakerFSM>() is not { ActiveStateName: BenchOpen } bench) continue;
            _bench = bench;
            _nextCancel = 0f;
            _cancelUntil = Time.realtimeSinceStartup + CancelInterval * 8f;
            _usedBy = from;
            _noticeUntil = Time.realtimeSinceStartup + NoticeSeconds;
        }
    }
}
