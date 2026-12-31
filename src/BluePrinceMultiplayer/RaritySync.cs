using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Il2Cpp;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Im Conservatory und mit dem Schraubenschlüssel verschobene Seltenheiten. Beide schreiben in dieselbe Tabelle im Spielstand,
/// aus der das Spiel die Kartenstapel neu ordnet.
/// </summary>
internal sealed class RaritySync
{
    private const byte Kind = 72;
    private const float Interval = 1f;
    private const int MaxRooms = 200, MaxName = 60;
    private const string Persistent = "Global Persitent Manager", Table = "Rarity Shifts", Sorter = "UI OVERLAY CAM/CONSERVATORY UI/RARITY SHIFTS";

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly DaySync _day;
    private readonly Dictionary<string, int> _waiting = new();
    private Dictionary<string, int> _known;
    private bool _inEstate;
    private float _next;

    public RaritySync(SteamSession session, RoomSync rooms, DaySync day, MelonLogger.Instance log)
    {
        _session = session;
        _day = day;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        rooms.PeerEntered += () => { if (!_session.IsRunningAsGuest && _known is { Count: > 0 }) Send(_known); };
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _known = null;
        _waiting.Clear();
    }

    private static Il2CppSystem.Collections.Hashtable Find()
    {
        if (Fsms.Find(Persistent) is not { } saved) return null;
        foreach (var proxy in saved.GetComponents<PlayMakerHashTableProxy>())
            if (proxy.referenceName == Table) return proxy.hashTable;
        return null;
    }

    private static Dictionary<string, int> Read(Il2CppSystem.Collections.Hashtable table)
    {
        var shifts = new Dictionary<string, int>();
        var entries = table.GetEnumerator();
        var steps = entries.Cast<Il2CppSystem.Collections.IEnumerator>();
        while (steps.MoveNext())
            if (entries.Key?.ToString() is { } room && entries.Value is { } value) shifts[room] = value.GetIl2CppType().Name == "Byte" ? value.Unbox<byte>() : value.Unbox<int>();
        return shifts;
    }

    public void Update()
    {
        var now = Time.realtimeSinceStartup;
        if (!_inEstate || _day.Day == 0 || _session.IsSolo || now < _next || !RoomBuilder.IsDayRunning) return;
        _next = now + Interval;
        if (Find() is not { } table) return;
        var current = Read(table);
        if (_waiting.Count > 0 && !RoomBuilder.IsDraftOpen) current = Apply(table, current);
        if (_known != null)
        {
            var changed = new Dictionary<string, int>();
            foreach (var (room, rarity) in current)
                if (!_known.TryGetValue(room, out var before) || before != rarity) changed[room] = rarity;
            if (changed.Count > 0)
            {
                _log.Detail($"Seltenheit verschoben: {string.Join(", ", changed)}");
                Send(changed);
            }
        }
        _known = current;
    }

    private Dictionary<string, int> Apply(Il2CppSystem.Collections.Hashtable table, Dictionary<string, int> current)
    {
        var changed = 0;
        foreach (var (room, rarity) in _waiting)
        {
            if (current.TryGetValue(room, out var own) && own == rarity) continue;
            table[room] = (Il2CppSystem.Object)(byte)rarity; // so legt es auch das Spiel ab
            if (Fsms.Find("The Room Engines", room) is { } card)
            {
                if (card.FsmVariables.FindFsmString("RARITY") is { } text) text.Value = rarity.ToString();
                if (card.FsmVariables.FindFsmBool("RARITY OVERRIDE IGNORE") is { } fixedByPlayer) fixedByPlayer.Value = true;
            }
            changed++;
        }
        if (changed > 0)
        {
            _log.Detail($"Seltenheit vom Mitspieler: {string.Join(", ", _waiting)}");
            Fsms.Find(Sorter)?.SendEvent("Begin");
        }
        _waiting.Clear();
        _known = Read(table);
        return _known;
    }

    private void Send(Dictionary<string, int> shifts)
    {
        if (!_session.IsLinked) return;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8);
        writer.Write(Kind);
        writer.Write(_day.Day);
        writer.Write((byte)Math.Min(shifts.Count, MaxRooms));
        var count = 0;
        foreach (var (room, rarity) in shifts)
        {
            if (count++ == MaxRooms) break;
            writer.Write(room);
            writer.Write((byte)rarity);
        }
        _session.SendGameMessage(stream.ToArray());
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] != Kind || data.Length < 6 || !_inEstate || _session.IsSolo || _day.Day == 0 || BitConverter.ToInt32(data, 1) != _day.Day) return;
        try
        {
            using var reader = new BinaryReader(new MemoryStream(data), Encoding.UTF8);
            reader.ReadBytes(5);
            for (var left = Math.Min((int)reader.ReadByte(), MaxRooms); left > 0; left--)
            {
                var room = reader.ReadString();
                var rarity = reader.ReadByte();
                if (room.Length is > 0 and <= MaxName && rarity is >= 1 and <= 4) _waiting[room] = rarity;
            }
        }
        catch (Exception e) when (e is IOException or FormatException or ArgumentException) { _log.Unusual("Unlesbare Seltenheiten verworfen."); }
    }

#if DEV
    public void LogState(string[] args)
    {
        if (Find() is not { } table) { _log.Detail("Seltenheiten: keine Tabelle"); return; }
        if (args.Length == 2) table[args[0]] = (Il2CppSystem.Object)byte.Parse(args[1]);
        _log.Detail($"Seltenheiten: {string.Join(", ", System.Linq.Enumerable.Where(Read(table), e => e.Value != 0))} ({(table["PARLOR"] ?? table["CLOSET"])?.GetIl2CppType().Name}), Stapel {Fsms.Find(Sorter)?.ActiveStateName}");
    }
#endif
}
