using System;
using System.Collections.Generic;
using System.IO;
using Il2Cpp;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Die acht Statuen in Room 8. Jeder trägt seine eigene; abgeglichen wird, welche noch dastehen und welche auf welchem
/// Sockel steht. Das Rätsel lösen beide also gemeinsam. Klicks taugen dafür nicht: Beim anderen landete die Statue in der Hand.
/// </summary>
internal sealed class Room8Sync
{
    private const byte Kind = 78;
    private const string Root = "GamePlay/STARTING STATUES", Check = "SOLUTION CHECK", InHand = "CURRENT 8 STATUE", House = "Global Manager";
    private const int Count = 8; // Sockel wie Statuen
    private const float Interval = 0.25f, SettleSeconds = 1.2f;
    private const int HeaderLength = 5;

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly DaySync _day;
    private readonly Dictionary<int, byte> _wanted = new(); // vom Mitspieler, hier noch nicht zu sehen
    private Transform _root;
    private PlayMakerFSM _check;
    private readonly PlayMakerFSM[] _pedestals = new PlayMakerFSM[Count], _stands = new PlayMakerFSM[Count];
    private readonly GameObject[] _statues = new GameObject[Count];
    private readonly float[] _settled = new float[Count];
    private byte[] _known; // erst die Sockel (Nummer der Statue, 0 leer), dann die Statuen (1 steht noch da)
    private bool _inEstate;
    private float _next;

    public Room8Sync(SteamSession session, RoomSync rooms, DaySync day, MelonLogger.Instance log)
    {
        _session = session;
        _day = day;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        rooms.RoomBuilt += (room, _) => Collect(room.transform);
        rooms.PeerEntered += () =>
        {
            if (_known == null || _session.IsRunningAsGuest) return;
            var all = new List<(int, byte)>();
            for (var i = 0; i < _known.Length; i++) all.Add((i, _known[i]));
            Send(all);
        };
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _root = null;
        _check = null;
        _known = null;
        _wanted.Clear();
    }

    private void Collect(Transform room)
    {
        if (_root != null || room.Find(Root) is not { } root || root == null) return;
        _check = root.Find(Check)?.GetComponent<PlayMakerFSM>();
        for (var i = 0; i < root.childCount; i++)
        {
            var child = root.GetChild(i);
            var open = child.name.IndexOf('(');
            if (open > 0 && int.TryParse(child.name.AsSpan(open + 1, 1), out var number) && number is >= 1 and <= Count) _statues[number - 1] = child.gameObject;
        }
        for (var i = 0; i < Count; i++)
        {
            var pillar = root.Find($"room8statue-pillar {i + 1}");
            if (pillar == null) continue;
            _stands[i] = pillar.Find("Animal SPAWN")?.GetComponent<PlayMakerFSM>();
            for (var k = 0; k < pillar.childCount; k++)
                if (pillar.GetChild(k).Find("Pillar Hover") is { } hover) _pedestals[i] = hover.GetComponent<PlayMakerFSM>();
        }
        if (_check == null || Array.Exists(_statues, statue => statue == null) || Array.Exists(_pedestals, fsm => fsm == null) || Array.Exists(_stands, fsm => fsm == null))
        {
            _log.Detail("Room 8: Statuen nicht gefunden, kein Abgleich.");
            return;
        }
        _root = root;
        _known = null;
        _log.Detail("Room 8: Statuen gefunden.");
    }

    private byte Read(int part) => part < Count
        ? (byte)Math.Clamp(_check.FsmVariables.FindFsmInt($"Pedestal {part + 1}")?.Value ?? 0, 0, Count)
        : (byte)(_statues[part - Count].activeSelf ? 1 : 0);

    public void Update()
    {
        var now = Time.realtimeSinceStartup;
        if (!_inEstate || _day.Day == 0 || _session.IsSolo || now < _next || _root == null || !RoomBuilder.IsDayRunning) return;
        _next = now + Interval;
        if (_known == null)
        {
            _known = new byte[Count * 2];
            for (var i = 0; i < _known.Length; i++) _known[i] = Read(i);
        }
        List<(int, byte)> changed = null;
        for (var i = 0; i < _known.Length; i++)
        {
            var current = Read(i);
            if (_wanted.TryGetValue(i, out var wanted))
            {
                if (current != wanted && !Apply(i, current, wanted, now)) continue;
                _known[i] = wanted;
                _wanted.Remove(i);
                continue;
            }
            if (current == _known[i]) continue;
            _known[i] = current;
            (changed ??= new()).Add((i, current));
        }
        if (changed == null) return;
        _log.Detail($"Room 8: {string.Join(" ", _known)}");
        Send(changed);
    }

    /// <summary>Liefert false, solange es noch nicht geht: Die Teile rechnen nur, wenn der Raum zu sehen ist.</summary>
    private bool Apply(int part, byte current, byte wanted, float now)
    {
        if (part >= Count)
        {
            _statues[part - Count].SetActive(wanted == 1);
            return true;
        }
        var (pedestal, stand) = (_pedestals[part], _stands[part]);
        if (now < _settled[part] || !_check.gameObject.activeInHierarchy || !stand.gameObject.activeInHierarchy || !pedestal.gameObject.activeInHierarchy || string.IsNullOrEmpty(pedestal.ActiveStateName)) return false;
        if (current != 0)
        {
            stand.transform.Find(current.ToString())?.gameObject.SetActive(false);
            stand.SendEvent("Go");
            _settled[part] = now + SettleSeconds; // danach nimmt der Sockel wieder etwas an
            return wanted == 0;
        }
        // Der Sockel nimmt, was "in der Hand" ist. Was man selbst trägt, bleibt dabei unberührt.
        if (Fsms.Find(House)?.FsmVariables.FindFsmInt(InHand) is not { } hand) return false;
        var own = hand.Value;
        hand.Value = wanted;
        try { pedestal.SendEvent("activate"); }
        finally { hand.Value = own; }
        _log.Detail($"Room 8: Statue {wanted} vom Mitspieler auf Sockel {part + 1}.");
        return true;
    }

    private void Send(List<(int Part, byte Value)> parts)
    {
        if (!_session.IsLinked) return;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(Kind);
        writer.Write(_day.Day);
        foreach (var (part, value) in parts)
        {
            writer.Write((byte)part);
            writer.Write(value);
        }
        _session.SendGameMessage(stream.ToArray());
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] != Kind || data.Length < HeaderLength || data.Length > HeaderLength + Count * 4 || (data.Length - HeaderLength) % 2 != 0) return;
        if (!_inEstate || _session.IsSolo || _day.Day == 0 || BitConverter.ToInt32(data, 1) != _day.Day) return;
        for (var i = HeaderLength; i < data.Length; i += 2)
            if (data[i] < Count * 2 && data[i + 1] <= (data[i] < Count ? Count : 1)) _wanted[data[i]] = data[i + 1];
    }
}
