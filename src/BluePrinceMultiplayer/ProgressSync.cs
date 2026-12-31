using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Il2Cpp;
using Il2CppHutongGames.PlayMaker;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Gemeinsamer dauerhafter Fortschritt. Das Spiel hält fast alles, was über den Tag hinaus gilt, in den Variablen eines
/// Objekts und speichert sie beim Host am Tagesende. Änderungen gehen an den anderen; bei Gleichzeitigkeit entscheidet der Host.
/// Ebenso einige Werte des laufenden Tages, die für das ganze Haus gelten: Stromkreise, Sicherheitsstufe, Computer.
/// </summary>
internal sealed class ProgressSync
{
    private const string Persistent = "Global Persitent Manager"; // Schreibfehler stammt aus dem Spiel
    private const float Interval = 0.5f;
    private const int MaxText = 400;
    private const byte Kind = 60;

    // Zustand des Programms, Uhr und Zähler, die beide Spiele beim Bauen der gleichen Räume selbst führen.
    private static readonly Regex Own = new(
        @"^(GAME CLOCK.*|longestday|AVERAGE DAY LENGTH|SaveSlot|SaveIcon|DAY|RANDOMSEED|(Load|Save) Complete|(CURSE|DARE) MODE|.*BOOL BACKUP|.*DEMO|Cheat Bool|end of day steps|.* Music Event" +
        @"|Total(Rooms|Bedrooms|Greenrooms|Hallways|Redrooms|Shops)|TCount Explorers|Outer Drafts|Parlor[A-D]|TheStandaloneRoomDraftedToday|(The )?Dead End Record|Foundation Tile String.*|foundaiton tile|FoundationRotation"+
        @"|(Aquarium|Greenhouse|Kitchen|Pool|Reservoir|Well) Level|Tank\d ?- Pump ?[Rr]oom)$");

    private const string Utility = "__SYSTEM/Utility", House = "Global Manager", Rank8 = "__SYSTEM/THE GRID/RANK 8";
    private const string RankReached = "rank8reached", Dinner = "dinner is served", DinnerWaiting = "State 10", Table = "_GAMEPLAY/Dinner/C - Dining Room Dishes";
    private const string DarkroomLights = "darkroom lights", Darkroom = "darkroom", DarkroomWaiting = "State 1", DarkroomTrip = "Flicker";
    private const string Offline = "Keycard Offline Unlocked", MaxDoors = "Security Max Doors";
    private static readonly string[] Circuits = { "Freezer Power", "Garage Power", "Gym Lights", DarkroomLights, "keycardsystem" };
    private static readonly string[] HouseValues =
    {
        Offline, MaxDoors, "security terminal", "office terminal", "lab terminal", "shelter terminal", "Payroll",
        "Patio Key Dug Today", "Laundry Key Dug Today", "Ivory Dice Today", "Treasure Already", "prophecy today",
        "uSv12", "Duct Power", "Red Boiler Box", // Notfallplan des Bunkers, Lüftung und Dampf des Boiler Rooms
    };
    private const string DayObject = "DAY";
    private static readonly string[] DayValues = { "GREATEAST", "GREATWEST" }; // morgens gewürfelt: die Zwischenwände der Great Hall
    // Im Gift Shop gekauft, steht es sofort in seinem Raum. Der Raum meldet sich dafür beim Global Manager an.
    private static readonly Dictionary<string, string> Displays = new()
    {
        ["swim trunks"] = "Giftshop - The Pool", ["mt holly tee"] = "Giftshop - Walkin Closet", ["swim bird plushie"] = "Giftshop - Master Bedroom",
        ["lunch box"] = "Giftshop - Dining Room", ["cursed effigy"] = "cursed effigy spwn", ["dirigiblocks console edition"] = "Giftshop - Bunk Room",
    };

    private enum Type : byte { Bool = 0, Int = 1, Float = 2, Text = 3 }

    private sealed class Entry
    {
        public string Name;
        public Type Type;
        public NamedVariable Variable;
        public object Known;

        public object Value
        {
            get => Type switch
            {
                Type.Bool => ((FsmBool)Variable).Value,
                Type.Int => ((FsmInt)Variable).Value,
                Type.Float => ((FsmFloat)Variable).Value,
                _ => ((FsmString)Variable).Value ?? "",
            };
            set
            {
                switch (Type)
                {
                    case Type.Bool: ((FsmBool)Variable).Value = (bool)value; break;
                    case Type.Int: ((FsmInt)Variable).Value = (int)value; break;
                    case Type.Float: ((FsmFloat)Variable).Value = (float)value; break;
                    default: ((FsmString)Variable).Value = (string)value; break;
                }
            }
        }
    }

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly DaySync _day;
    private readonly List<Entry> _entries = new();
    private readonly Dictionary<string, Entry> _byName = new();
    private readonly List<byte[]> _waiting = new();
    private readonly List<PlayMakerFSM> _tables = new(); // gedeckte Tische
    private bool _inEstate;
    private float _next;

    public ProgressSync(SteamSession session, RoomSync rooms, DaySync day, MelonLogger.Instance log)
    {
        _session = session;
        _day = day;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        rooms.RoomBuilt += (room, _) =>
        {
            if (room.transform.Find(Table) is { } table && table.GetComponent<PlayMakerFSM>() is { } fsm) _tables.Add(fsm);
        };
        rooms.PeerEntered += () =>
        {
            if (!_session.IsRunningAsGuest && _entries.Count > 0) Send(_entries, true);
        };
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _entries.Clear();
        _byName.Clear();
        _waiting.Clear();
        _tables.Clear();
    }

    public void Update()
    {
        var now = Time.realtimeSinceStartup;
        // Morgens und am Tagesende rechnet das Spiel selbst, das macht jeder für sich.
        if (!_inEstate || _day.Day == 0 || now < _next || !RoomBuilder.IsDayRunning) return;
        _next = now + Interval;
        if (_entries.Count == 0)
        {
            Collect();
            if (_entries.Count == 0) return;
            if (_session.IsLinked && !_session.IsRunningAsGuest) Send(_entries, true);
            var messages = _waiting.ToArray();
            _waiting.Clear();
            foreach (var message in messages) OnMessage(message);
        }

        SendChanges();
        if (_byName.TryGetValue($"{Rank8}/{RankReached}", out var reached) && (bool)reached.Value) ServeDinner();
    }

    private void SendChanges()
    {
        List<Entry> changed = null;
        foreach (var entry in _entries)
            if (!entry.Known.Equals(entry.Value)) (changed ??= new()).Add(entry);
        if (changed == null) return;
        if (_session.IsLinked)
        {
            Send(changed, false);
            foreach (var entry in changed) _log.Detail($"Fortschritt: {entry.Name} = {entry.Value}");
        }
        foreach (var entry in changed) entry.Known = entry.Value;
    }

    private void Collect()
    {
        var variables = Fsms.Find(Persistent)?.FsmVariables;
        if (variables == null) return;
        foreach (var variable in variables.BoolVariables) Add(variable, Type.Bool);
        foreach (var variable in variables.IntVariables) Add(variable, Type.Int);
        foreach (var variable in variables.FloatVariables) Add(variable, Type.Float);
        foreach (var variable in variables.StringVariables) Add(variable, Type.Text);
        Collect(Utility, Circuits);
        Collect(House, HouseValues);
        Collect(DayObject, DayValues);
        Collect(Rank8, new[] { RankReached });
        _log.Detail($"Gemeinsamer Fortschritt: {_entries.Count} Werte.");
    }

    /// <summary>Einzelne Werte eines anderen Objekts. Über die Leitung gehen sie als "Objekt/Name".</summary>
    private void Collect(string path, string[] names)
    {
        var variables = Fsms.Find(path)?.FsmVariables;
        if (variables == null) { _log.Unusual($"Nicht gefunden: {path}"); return; }
        foreach (var name in names)
        {
            if (variables.FindFsmBool(name) is { } flag) Add(flag, Type.Bool, path + "/");
            else if (variables.FindFsmInt(name) is { } number) Add(number, Type.Int, path + "/");
            else _log.Unusual($"Wert fehlt: {path}, {name}");
        }
    }

    /// <summary>Manche Werte liest das Spiel nur, wenn es dazu aufgefordert wird.</summary>
    private void Apply(HashSet<string> names)
    {
        bool circuits = false, safe = false;
        foreach (var name in names)
        {
            circuits |= name.StartsWith(Utility);
            safe |= name.StartsWith("Time Lock");
            if (Displays.TryGetValue(name, out var place) && _byName[name].Value is true) Tell(place);
            if (name == $"{House}/{Offline}") ShowSetting("SECURITY - Offline Mode", "Offline Mode Setting", (bool)_byName[name].Value ? 2 : 1);
            if (name == $"{House}/{MaxDoors}") ShowSetting("SECURITY - Security Level", "Security Level Setting", (int)_byName[name].Value switch { <= 3 => 1, 4 => 2, _ => 3 });
        }
        if (safe) Tell("SHELTER SAFE"); // der Tresor stellt sich nach der neuen Uhrzeit
        if (!circuits) return;
        var utility = Fsms.Find(Utility);
        if (names.Contains($"{Utility}/{DarkroomLights}") && !utility.FsmVariables.GetFsmBool(DarkroomLights).Value && utility.FsmVariables.GetFsmGameObject(Darkroom).Value is { } room
            && room != null && room.activeInHierarchy && room.GetComponent<PlayMakerFSM>() is { ActiveStateName: DarkroomWaiting } lights) lights.Fsm.SetState(DarkroomTrip); // die Sicherung fliegt, wie beim Betreten
        else utility.SendEvent("Update");
    }

    /// <summary>Gibt einem Objekt Bescheid, das sich beim Global Manager angemeldet hat.</summary>
    private static void Tell(string registered)
    {
        if (Fsms.Find(House)?.FsmVariables.FindFsmGameObject(registered)?.Value is { } target && target != null && target.activeInHierarchy) target.GetComponent<PlayMakerFSM>()?.SendEvent("activate");
    }

    private static void ShowSetting(string page, string variable, int value)
    {
        if (Fsms.Find("UI OVERLAY CAM", $"Computer System/{page}/selection arrow")?.FsmVariables.FindFsmInt(variable) is { } setting) setting.Value = value;
    }

    /// <summary>
    /// Wer von beiden zuerst Reihe 8 erreicht, bringt für alle das Essen auf den Tisch. Ein ausgeblendeter Raum hört das
    /// Signal nicht, deshalb immer wieder, solange der Tisch darauf wartet.
    /// </summary>
    private void ServeDinner()
    {
        foreach (var table in _tables)
            if (table != null && table.gameObject.activeInHierarchy && table.ActiveStateName == DinnerWaiting) table.SendEvent(Dinner);
    }

    private void Add(NamedVariable variable, Type type, string prefix = "")
    {
        var name = variable.Name;
        if (string.IsNullOrEmpty(name) || prefix.Length == 0 && Own.IsMatch(name) || _byName.ContainsKey(prefix + name)) return;
        name = prefix + name;
        var entry = new Entry { Name = name, Type = type, Variable = variable };
        entry.Known = entry.Value;
        _entries.Add(entry);
        _byName[name] = entry;
    }

    /// <summary>Jeder Eintrag enthält auch den alten Wert, damit der Empfänger gleichzeitige Änderungen erkennt.</summary>
    private void Send(List<Entry> entries, bool full)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8);
        writer.Write(Kind);
        writer.Write(_day.Day);
        writer.Write(full);
        foreach (var entry in entries)
        {
            writer.Write(entry.Name);
            writer.Write((byte)entry.Type);
            Write(writer, entry.Known);
            Write(writer, entry.Value);
        }
        _session.SendGameMessage(stream.ToArray());
    }

    private static void Write(BinaryWriter writer, object value)
    {
        switch (value)
        {
            case bool flag: writer.Write(flag); break;
            case int number: writer.Write(number); break;
            case float number: writer.Write(number); break;
            case string text: writer.Write(text.Length <= MaxText ? text : text[..MaxText]); break;
        }
    }

    private static object Read(BinaryReader reader, Type type) => type switch
    {
        Type.Bool => reader.ReadBoolean(),
        Type.Int => reader.ReadInt32(),
        Type.Float => reader.ReadSingle(),
        Type.Text => reader.ReadString(),
        _ => throw new FormatException(),
    };

    private void OnMessage(byte[] data)
    {
        if (data[0] != Kind || !_inEstate || _session.IsSolo || data.Length < 6 || _day.Day == 0 || BitConverter.ToInt32(data, 1) != _day.Day) return;
        if (_entries.Count == 0) { _waiting.Add(data); return; }
        List<Entry> corrected = null;
        var received = new HashSet<string>();
        try
        {
            using var reader = new BinaryReader(new MemoryStream(data), Encoding.UTF8);
            reader.ReadBytes(5);
            var full = reader.ReadBoolean();
            if (full && !_session.IsRunningAsGuest) return;
            SendChanges(); // was sich seit dem letzten Blick hier geändert hat, ginge unten sonst verloren
            while (reader.BaseStream.Position < data.Length)
            {
                var name = reader.ReadString();
                var type = (Type)reader.ReadByte();
                object before = Read(reader, type), after = Read(reader, type);
                if (!_byName.TryGetValue(name, out var entry) || entry.Type != type || after is float number && !float.IsFinite(number)) continue;
                var own = entry.Value;
                if (own.Equals(after)) { entry.Known = own; continue; }
                var result = after;
                if (!_session.IsRunningAsGuest && !own.Equals(before))
                {
                    // Beide haben fast gleichzeitig etwas geändert: Zahlen zusammenzählen, sonst gilt der Host.
                    result = type switch
                    {
                        Type.Int => (int)own + (int)after - (int)before,
                        Type.Bool => (bool)own || (bool)after,
                        _ => own,
                    };
                    (corrected ??= new()).Add(entry);
                }
                entry.Value = result;
                received.Add(name);
                if (!full) _log.Detail($"Fortschritt vom Mitspieler: {name} = {result}");
            }
        }
        catch (Exception e) when (e is IOException or FormatException or ArgumentException)
        {
            _log.Unusual("Unlesbarer Fortschritt verworfen.");
        }
        if (corrected != null) Send(corrected, false);
        foreach (var entry in _entries) entry.Known = entry.Value;
        if (received.Count > 0) Apply(received);
    }
}
