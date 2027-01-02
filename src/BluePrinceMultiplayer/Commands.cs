using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Il2Cpp;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Befehle im Chat, zum Testen. Ausgeführt werden sie beim Host; betrifft einer einen Gast, bekommt der nur die Wirkung.
/// Gäste dürfen selbst keine geben, außer der Host erlaubt es ihnen für diese Sitzung.
/// </summary>
internal sealed class Commands
{
    private const byte Kind = 79;
    private enum Part : byte { Request = 1, Effect = 2, Reply = 3, Allowed = 4, Flying = 5, Done = 6 }

    private const int MaxText = 600, MaxListed = 40, MaxAmount = 9999;
    private const float ReplySeconds = 14f, CountTimeout = 8f, MapLimit = 2000f;

    private static readonly (string Name, string Use, string Text)[] All =
    {
        ("help", "/help", "Shows all commands."),
        ("wave", "/wave", "Waves to the others. Also on key 6."),
        ("point", "/point", "Points at what you are looking at. Also on key 7."),
        ("yes", "/yes", "Thumbs up. Also on key 8."),
        ("come", "/come", "Beckons the others over. Also on key 9."),
        ("voice", "/voice <off | listen | push | open | 0-400 | mic 50-400>", "Voice chat: off, only listen, push to talk, open microphone, how loud the others are, or how loud your microphone is."),
        ("freecam", "/freecam [player]", "Fly through walls, on or off. Space up, Ctrl down, Shift faster."),
        ("tp", "/tp [player] <player | room | x y z>", "Teleports to a player, a room or a position."),
        ("give", "/give <player> <item> [amount]", "Gives an item, or keys, gems, gold, steps, dice."),
        ("take", "/take <player> <item> [amount]", "Takes an item or keys, gems, gold, steps, dice."),
        ("room", "/room <room> [0 | 90 | 180 | 270]", "Builds a room behind the door you are looking at."),
        ("items", "/items [text]", "Lists the names of items."),
        ("rooms", "/rooms [text]", "Lists the names of rooms."),
        ("pos", "/pos", "Shows where you are."),
        ("unstuck", "/unstuck [player]", "Frees a player who can no longer move."),
        ("op", "/op <player>", "Allows a player to use commands."),
        ("deop", "/deop <player>", "Takes that permission back."),
    };

    private static readonly (string Name, string Path, string Value, string Change)[] Counters =
    {
        ("keys", "__SYSTEM/HUD/Keys", "KEYS", "Adjustment Amount"), ("gems", "__SYSTEM/HUD/Gems", "GEMS", "Gem Adjustment Amount"),
        ("gold", "__SYSTEM/HUD/Gold", "GOLD", "Adjustment Amount"), ("steps", "__SYSTEM/HUD/Steps", "STEPS", "Adjustment Amount"),
        ("dice", "__SYSTEM/HUD/Bones", "BONES", "Adjustment Amount"),
    };

    private static readonly HashSet<string> OuterRooms = new() { "TOMB", "SHRINE", "TRADING POST", "TOOLSHED", "HOVEL", "ROOT CELLAR", "SCHOOLHOUSE", "BOMB SHELTER" };
    private static readonly HashSet<string> FixedRooms = new() { "ENTRANCE HALL", "ANTECHAMBER", "ROOM 46" };

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly RoomSync _rooms;
    private readonly DaySync _day;
    private readonly LobbySync _lobby;
    private readonly PlayerSync _players;
    private readonly DayEnd _dayEnd;
    private readonly Chat _chat;
    private readonly FreeCam _freeCam;
    private readonly Action _unstick;
    private readonly List<(int Counter, int Change, float Until)> _counting = new();
    private bool _inEstate, _toldFlying;
    private readonly bool[] _may = new bool[Net.Router.Slots]; // Host: wer Befehle geben darf
    private bool _allowed; // Gast: der Host hat es erlaubt

    public Commands(SteamSession session, RoomSync rooms, DaySync day, LobbySync lobby, PlayerSync players, DayEnd dayEnd, Chat chat, FreeCam freeCam, Action unstick, MelonLogger.Instance log)
    {
        _session = session;
        _rooms = rooms;
        _day = day;
        _lobby = lobby;
        _players = players;
        _dayEnd = dayEnd;
        _chat = chat;
        _freeCam = freeCam;
        _unstick = unstick;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        _session.Joined += slot =>
        {
            _may[slot] = _toldFlying = false;
            if (slot == 0) _allowed = false;
        };
        _chat.Command = Enter;
        _freeCam.NoGround = () => Say("There is no ground there. You are back where you were.");
        _chat.Suggest = Suggest;
    }

    /// <summary>Zeigt eine Geste. Die darf jeder ohne Erlaubnis.</summary>
    public Action<Motions.Act> Gesture { private get; set; }

    /// <summary>Stellt den eigenen Voice-Chat um und liefert die Antwort.</summary>
    public Func<string, string> Voice { private get; set; }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _counting.Clear();
    }

    public void Update()
    {
        // Die anderen sollen sehen, dass die Figur schwebt und nicht in der Luft läuft.
        var flies = _freeCam.IsOn && _day.AnyPlaying;
        if (flies != _toldFlying)
        {
            _toldFlying = flies;
            Send(null, Part.Flying, flies ? "1" : "0");
        }
        for (var i = 0; i < _counting.Count; i++)
        {
            var (counter, change, until) = _counting[i];
            var done = Count(counter, change);
            if (!done && Time.realtimeSinceStartup < until) continue;
            if (!done) _log.Unusual($"Befehl: {Counters[counter].Name} {change} nicht möglich, der Zähler ist beschäftigt.");
            _counting.RemoveAt(i--);
        }
    }

    // ---- Eingabe

    private bool IsGuest => _session.IsRunningAsGuest;

    private void Enter(string line)
    {
        line = line.TrimStart('/').Trim();
        var (name, rest) = Split(line);
        // Was nur etwas anzeigt, darf jeder und braucht die anderen nicht.
        switch (name.ToLowerInvariant())
        {
            case "help" or "?" or "": Help(); return;
            case "items": List("Items", ItemNames(), rest); return;
            case "rooms": List("Rooms", RoomNames(), rest); return;
            case "pos": Say(Where()); return;
            case "wave": Gesture?.Invoke(Motions.Act.Wave); return;
            case "point": Gesture?.Invoke(Motions.Act.Point); return;
            case "yes": Gesture?.Invoke(Motions.Act.ThumbsUp); return;
            case "voice": Say(Voice?.Invoke(rest) ?? "Not available right now."); return;
            case "come": Gesture?.Invoke(Motions.Act.Beckon); return;
        }
        if (!IsGuest) Execute(line, 0);
        else if (_allowed) Send(0, Part.Request, line);
        else Say($"Only the host can use commands. The host can allow you with /op {_lobby.OwnName}.");
    }

    private void Say(string text) => _chat.Add(text, ReplySeconds);

    // Ein einziger Eintrag, sonst sind die ersten Zeilen schon wieder weg.
    private void Help() => _chat.Add(string.Join("\n", Array.ConvertAll(All, command => $"{command.Use}   {command.Text}")), 25f);

    private void List(string title, List<string> names, string filter)
    {
        var wanted = Plain(filter);
        var found = names.FindAll(name => Plain(name).Contains(wanted));
        if (found.Count == 0) { Say(names.Count == 0 ? "Not available right now." : $"Nothing matches \"{filter}\"."); return; }
        Say($"{title}: {string.Join(", ", found.Take(MaxListed))}{(found.Count > MaxListed ? $" and {found.Count - MaxListed} more. Add a few letters to narrow it down." : "")}");
    }

    private string Where()
    {
        if (_players.Player == null) return "You are not in the house.";
        var at = _players.OwnPosition;
        var tile = TileAt(at);
        var room = tile == 0 ? null : RoomAt(tile);
        return string.Format(CultureInfo.InvariantCulture, "x {0:0.0}  y {1:0.0}  z {2:0.0}{3}", at.x, at.y, at.z, room == null ? "" : $"  {CleanName(room.name)}, tile {tile}");
    }

    // ---- Ausführen, nur beim Host

    /// <param name="by">Platz dessen, der den Befehl gab. 0 ist der Host selbst.</param>
    private void Execute(string line, int by)
    {
        string answer;
        try { answer = Run(line, by); }
        catch (Exception e)
        {
            _log.Fault($"Befehl \"{line}\": {e}");
            answer = "That did not work.";
        }
        _log.Detail($"Befehl von Platz {by}: /{line} -> {(string.IsNullOrEmpty(answer) ? "weitergegeben" : answer)}");
        if (string.IsNullOrEmpty(answer)) return;
        Answer(by, answer);
    }

    private void Answer(int by, string text)
    {
        if (by == 0) Say(text);
        else if (_session.Find(by) != null) Send(by, Part.Reply, text);
    }

    /// <summary>Liefert die Antwort an den, der den Befehl gab. Leer, wenn sie noch kommt.</summary>
    private string Run(string line, int by)
    {
        var (name, rest) = Split(line);
        name = name.ToLowerInvariant();
        if (!Array.Exists(All, command => command.Name == name)) return $"There is no command /{name}. Type /help.";
        if (name is "op" or "deop")
        {
            if (by != 0) return "Only the host can do that.";
            if (!_session.IsLinked) return "Nobody is connected.";
            var chosen = _session.Others[0].Slot; // ohne Namen klar, wenn nur einer da ist
            if (rest.Length == 0 ? _session.Others.Count > 1 : !TakePlayer(ref rest, 0, out chosen) || rest.Length > 0 || chosen == 0) return $"Use /{name} with the name of a player: {_session.Names}.";
            _may[chosen] = name == "op";
            Send(chosen, Part.Allowed, _may[chosen] ? "1" : "0");
            return $"{NameOf(chosen)} {(_may[chosen] ? "can now use commands" : "can no longer use commands")}.";
        }
        if (!_inEstate || !RoomBuilder.IsDayRunning) return "Not possible right now, no day is running.";
        var use = "Use " + Array.Find(All, command => command.Name == name).Use + ".";
        switch (name)
        {
            case "freecam" or "unstuck":
                var target = by;
                if (rest.Length > 0 && (!TakePlayer(ref rest, by, out target) || rest.Length > 0)) return use;
                return Do(target, by, name);
            case "tp": return Teleport(rest, by) ?? use;
            case "give" or "take": return Give(rest, by, name == "give") ?? use;
            case "room": return rest.Length == 0 ? use : BuildRoom(rest, by);
            default: return use;
        }
    }

    private string Teleport(string rest, int by)
    {
        if (rest.Length == 0) return null;
        var whole = rest;
        var who = by;
        // "/tp Anna" meint sich selbst, "/tp Anna Ben" Anna.
        if (TakePlayer(ref rest, by, out var first))
        {
            if (rest.Length > 0) who = first;
            else rest = whole;
        }
        string answer;
        if (TryPosition(rest, out var place)) return Do(who, by, Text("tp", place, null));
        var single = rest;
        if (TakePlayer(ref single, by, out var other) && single.Length == 0)
        {
            if (other == who) return "That is the same player.";
            if (!Position(other, out var feet, out var yaw)) return $"{NameOf(other)} is not in the house right now.";
            return Do(who, by, Text("tp", feet, yaw));
        }
        var built = new List<Room>();
        var list = GridManager.Instance?.InstantiatedRoomList;
        for (var i = 0; list != null && i < list.Count; i++)
            if (list[i] != null) built.Add(list[i]);
        var names = built.ConvertAll(room => CleanName(room.name)).Distinct().ToList();
        if (Match(rest, names, out answer) is not { } wanted) return answer.StartsWith("Several") ? answer : $"There is no player and no built room called \"{rest}\".";
        var goal = built.Find(room => CleanName(room.name) == wanted).transform.position;
        return Do(who, by, Text("room", new Vector3(goal.x, 0f, goal.z), null));
    }

    private static string Text(string effect, Vector3 place, float? yaw) =>
        string.Format(CultureInfo.InvariantCulture, "{0}|{1:0.00}|{2:0.00}|{3:0.00}{4}", effect, place.x, place.y, place.z, yaw == null ? "" : "|" + yaw.Value.ToString("0", CultureInfo.InvariantCulture));

    private static bool TryPosition(string text, out Vector3 place)
    {
        place = default;
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 || !TryNumber(parts[0], out var x) || !TryNumber(parts[1], out var y) || !TryNumber(parts[2], out var z)) return false;
        place = new Vector3(x, y, z);
        return true;
    }

    private static bool TryNumber(string text, out float number) =>
        float.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out number) && float.IsFinite(number) && Math.Abs(number) < MapLimit;

    private bool Position(int slot, out Vector3 feet, out float yaw)
    {
        feet = default;
        yaw = 0f;
        if (slot == 0)
        {
            if (_players.Player == null) return false;
            feet = _players.OwnPosition;
            yaw = _players.Local.Yaw;
            return true;
        }
        if (_players.PoseOf(slot) is not { } pose) return false;
        feet = pose.Position;
        yaw = pose.Yaw;
        return true;
    }

    private string Give(string rest, int by, bool give)
    {
        if (!TakePlayer(ref rest, by, out var who) || rest.Length == 0) return null;
        var amount = 1;
        var space = rest.LastIndexOf(' ');
        var item = rest;
        // "MICROCHIP 1" endet auch auf eine Zahl: Erst zählt der ganze Name.
        var names = ItemNames();
        if (space > 0 && !names.Exists(name => Plain(name) == Plain(rest)) && int.TryParse(rest[(space + 1)..], out var number))
        {
            if (number is < 1 or > MaxAmount) return $"The amount must be between 1 and {MaxAmount}.";
            (item, amount) = (rest[..space].Trim(), number);
        }
        var counter = Array.FindIndex(Counters, entry => Plain(entry.Name) == Plain(item) || Plain(entry.Name).TrimEnd('S') == Plain(item));
        if (counter >= 0) return Do(who, by, $"count|{counter}|{(give ? amount : -amount)}");
        if (Match(item, names, out var answer) is not { } found) return answer;
        return Do(who, by, (give ? "give|" : "take|") + found);
    }

    // ---- Räume

    private static readonly (int X, int Y, float Yaw)[] Ways = { (0, 1, 0f), (1, 0, 90f), (0, -1, 180f), (-1, 0, 270f) };

    private string BuildRoom(string text, int by)
    {
        int? rotation = null;
        var space = text.LastIndexOf(' ');
        if (space > 0 && text[(space + 1)..] is "0" or "90" or "180" or "270")
            if (!RoomNames().Exists(name => Plain(name) == Plain(text)))
            {
                rotation = int.Parse(text[(space + 1)..]);
                text = text[..space];
            }
        if (Match(text, RoomNames(), out var answer) is not { } room) return answer;
        if (FixedRooms.Contains(room)) return $"{room} is always in the house.";
        if (!RoomBuilder.IsReady || _rooms.PlacesPeersRoom) return "A room is being drafted right now. Try again in a moment.";
        if (OuterRooms.Contains(room))
        {
            if (_rooms.OuterDrafter >= 0) return "The outer room is being drafted right now.";
            var problem = RoomBuilder.BuildOuter(RoomBuilder.TitleOf(room) ?? room, room);
            return problem == null ? $"{room} is now the outer room." : $"Not possible: {problem}.";
        }
        if ((_rooms.IsBuilt(room) || BuiltNames().Contains(room)) && _rooms.IsUnique(room)) return $"{room} is already in the house.";
        if (!Position(by, out var feet, out var yaw) || TileAt(feet) is not (> 0 and var tile)) return "Stand in a room of the house.";
        int column = (tile - 1) % RoomPlacement.Columns, rank = (tile - 1) / RoomPlacement.Columns;
        var here = RoomAt(tile);
        var free = Ways.Where(way => column + way.X is >= 0 and < RoomPlacement.Columns && rank + way.Y is >= 0 and < RoomPlacement.Ranks
                                     && GridManager.Instance.GetRoom(column + way.X, rank + way.Y) == null)
            .OrderBy(way => here != null && Wall(here, way.Yaw - here.transform.eulerAngles.y) != WallType.Door)
            .ThenBy(way => Mathf.Abs(Mathf.DeltaAngle(way.Yaw, yaw))).ToList();
        if (free.Count == 0) return "There is no free place next to this room.";
        var (x, y, direction) = free[0];
        var goal = (rank + y) * RoomPlacement.Columns + column + x + 1;
        if (_session.Others.FirstOrDefault(player => _rooms.DraftTileOf(player.Slot) == goal) is { } drafter) return $"{drafter.Name} is drafting there right now.";
        // So drehen, dass eine Tür zu diesem Raum zeigt.
        if (rotation == null)
        {
            var plan = RoomBuilder.PrefabOf(room);
            rotation = 0;
            for (var turn = 0; turn < 360 && plan != null; turn += 90)
                if (Wall(plan, direction + 180f - turn) == WallType.Door) { rotation = turn; break; }
        }
        var error = RoomBuilder.Build(new RoomPlacement(room, goal, rotation.Value, RoomBuilder.MapOf(room, rotation.Value)));
        return error == null ? $"{room} is being built to the {direction switch { 0f => "north", 90f => "east", 180f => "south", _ => "west" }}." : $"Not possible: {error}.";
    }

    /// <summary>Die Wand eines Raums in einer Richtung, wie er ungedreht steht.</summary>
    private static WallType Wall(Room room, float yaw) => ((Mathf.RoundToInt(yaw / 90f) % 4 + 4) % 4) switch
    {
        0 => room.WallNorth, 1 => room.WallEast, 2 => room.WallSouth, _ => room.WallWest,
    };

    /// <summary>Der Windfang, in dem der Tag beginnt, gehört zur Eingangshalle, liegt aber vor ihrem Feld.</summary>
    private static int TileAt(Vector3 place) =>
        place.x is > 30f and < 40f && place.z is > 4f and <= 10f && Mathf.Abs(place.y) < 1f ? 3 : RoomSync.TileAt(place);

    private static Room RoomAt(int tile) => GridManager.Instance?.GetRoom((tile - 1) % RoomPlacement.Columns, (tile - 1) / RoomPlacement.Columns);

    // ---- Wirkung, bei dem, den sie betrifft

    /// <summary>Führt es hier aus oder schickt es dem, den es betrifft. Die Antwort geht an den, der den Befehl gab.</summary>
    private string Do(int who, int by, string effect)
    {
        if (who != 0)
        {
            if (!_day.IsPlaying(who)) return $"{NameOf(who)} is not in the house right now.";
            Send(who, Part.Effect, $"{by}|{effect}");
            return ""; // die Antwort kommt von dort
        }
        var done = Apply(effect);
        if (by != 0) Say($"{NameOf(by)}: {done}");
        return by != 0 ? $"{_lobby.OwnName}: {done}" : done;
    }

    private string Apply(string effect)
    {
        var parts = effect.Split('|');
        if (!_inEstate || !RoomBuilder.IsDayRunning || _dayEnd.IsResting) return "Not possible, the day is over.";
        switch (parts[0])
        {
            case "unstuck":
                _unstick();
                return "Should be able to move again.";
            case "freecam":
                if (!_freeCam.IsOn && IsBusy) return "Not possible at the moment. Close the open window first.";
                if (!_freeCam.Set(!_freeCam.IsOn)) return "Not possible here.";
                return _freeCam.IsOn ? "Freecam on. Space up, Ctrl down, Shift faster." : "Freecam off.";
            case "tp" or "room" when parts.Length is 4 or 5:
                if (!TryPosition(string.Join(" ", parts, 1, 3), out var place)) break;
                if (IsBusy) return "Teleport not possible at the moment. Close the open window first.";
                var yaw = parts.Length == 5 && TryNumber(parts[4], out var angle) ? angle : _players.Local.Yaw;
                // In Räumen steht oft etwas in der Mitte. Welcher Platz frei ist, zeigt sich erst, wenn der Raum da ist.
                Action arrived = parts[0] == "room" ? () => { if (FreeSpot(place) is { } spot) _freeCam.MoveFeet(spot); } : null;
                return _freeCam.Teleport(place, yaw, arrived) ? "Teleported." : "Teleport not possible here.";
            case "count" when parts.Length == 3 && int.TryParse(parts[1], out var counter) && counter >= 0 && counter < Counters.Length
                              && int.TryParse(parts[2], out var change) && Math.Abs(change) <= MaxAmount:
                _counting.Add((counter, change, Time.realtimeSinceStartup + CountTimeout));
                return $"{(change > 0 ? "+" : "")}{change} {Counters[counter].Name}.";
            case "give" when parts.Length == 2:
                if (!Inventory.IsReady) return "The inventory is not ready yet.";
                if (Inventory.Has(parts[1])) return $"{parts[1]} is already in the inventory.";
                return Inventory.Add(parts[1]) ? $"{parts[1]} added to the inventory." : $"There is no item called {parts[1]}.";
            case "take" when parts.Length == 2:
                if (!Inventory.IsReady) return "The inventory is not ready yet.";
                return Inventory.Remove(parts[1], true) ? $"{parts[1]} removed from the inventory." : $"{parts[1]} is not in the inventory.";
        }
        return "That did not work.";
    }

    private bool IsBusy => _players.IsFrozen || _players.IsBeingCarried || RoomBuilder.IsDraftOpen;

    /// <summary>Wie ein Fund im Spiel: Der Zähler rechnet und zeigt die Änderung selbst an. Er nimmt nur an, solange er wartet.</summary>
    private static bool Count(int index, int change)
    {
        var (_, path, value, amount) = Counters[index];
        if (Fsms.Find(path) is not { } counter || counter.ActiveStateName is not ("Start Game" or "State 1" or "State 5")) return false;
        if (counter.FsmVariables.FindFsmInt(value) is not { } number || counter.FsmVariables.FindFsmInt(amount) is not { } adjust) return false;
        adjust.Value = Math.Max(change, -number.Value);
        if (adjust.Value != 0) counter.SendEvent("Update");
        return true;
    }

    private static Vector3? FreeSpot(Vector3 center)
    {
        for (var radius = 0f; radius <= 4f; radius += 1f)
            for (var turn = 0; turn < (radius == 0f ? 1 : 8); turn++)
            {
                var place = center + Quaternion.Euler(0f, turn * 45f, 0f) * Vector3.forward * radius;
                if (!Physics.Raycast(place + Vector3.up * 2f, Vector3.down, out var hit, 3f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) || Mathf.Abs(hit.point.y - center.y) > 0.4f) continue;
                if (!Physics.CheckCapsule(hit.point + Vector3.up * 0.5f, hit.point + Vector3.up * 1.6f, 0.35f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return hit.point;
            }
        return null;
    }

    // ---- Namen

    private static (string First, string After) Split(string text)
    {
        text = text.Trim();
        var space = text.IndexOf(' ');
        return space < 0 ? (text, "") : (text[..space], text[(space + 1)..].Trim());
    }

    /// <summary>Groß- und Kleinschreibung, Leerzeichen und Zeichen sind egal: "maids chamber" ist "MAID'S CHAMBER".</summary>
    private static string Plain(string text)
    {
        var plain = new StringBuilder();
        foreach (var c in text)
            if (char.IsLetterOrDigit(c)) plain.Append(char.ToUpperInvariant(c));
        return plain.ToString();
    }

    private static string Match(string text, List<string> names, out string answer)
    {
        answer = null;
        var wanted = Plain(text);
        if (names.Count == 0) { answer = "Not available right now."; return null; }
        if (names.Find(name => Plain(name) == wanted) is { } exact) return exact;
        var found = wanted.Length == 0 ? new() : names.FindAll(name => Plain(name).StartsWith(wanted));
        if (found.Count == 0 && wanted.Length > 0) found = names.FindAll(name => Plain(name).Contains(wanted));
        if (found.Count == 1) return found[0];
        answer = found.Count == 0 ? $"Nothing is called \"{text}\"." : $"Several match: {string.Join(", ", found.Take(12))}.";
        return null;
    }

    private string NameOf(int slot) => slot == _session.OwnSlot ? _lobby.OwnName : _session.NameOf(slot);
    private List<string> PlayerNames() => _session.Others.Select(player => player.Slot).Append(_session.OwnSlot).OrderBy(slot => slot).Select(NameOf).ToList();

    /// <summary>Nimmt einen Spielernamen vom Anfang weg. Namen dürfen Leerzeichen enthalten; der Anfang des Namens oder "me" genügt.</summary>
    private bool TakePlayer(ref string rest, int by, out int slot)
    {
        slot = by;
        var (first, after) = Split(rest);
        if (first.Equals("me", StringComparison.OrdinalIgnoreCase)) { rest = after; return true; }
        // Heißt einer wie der Anfang des anderen, gilt der längere Name.
        var players = new List<(string Name, int Slot)> { (_lobby.OwnName, _session.OwnSlot) };
        foreach (var player in _session.Others) players.Add((player.Name, player.Slot));
        foreach (var (name, number) in players.OrderByDescending(player => player.Name.Length))
        {
            if (name.Length == 0 || !rest.StartsWith(name, StringComparison.OrdinalIgnoreCase) || rest.Length > name.Length && rest[name.Length] != ' ') continue;
            slot = number;
            rest = rest[name.Length..].Trim();
            return true;
        }
        var begin = players.FindAll(player => first.Length >= 2 && player.Name.StartsWith(first, StringComparison.OrdinalIgnoreCase));
        if (begin.Count != 1) return false;
        slot = begin[0].Slot;
        rest = after;
        return true;
    }

    private static List<string> ItemNames() => Inventory.AllNames();

    private static List<string> RoomNames() => RoomBuilder.AllRooms();

    private static string CleanName(string name)
    {
        var clone = name.IndexOf("(Clone)", StringComparison.Ordinal);
        return clone < 0 ? name : name[..clone];
    }

    // ---- Vorschläge beim Tippen

    /// <summary>Ganze Zeilen, die aus dem Getippten werden können.</summary>
    private List<string> Suggest(string line)
    {
        var lines = new List<string>();
        var text = line.TrimStart('/');
        var space = text.IndexOf(' ');
        if (space < 0)
        {
            foreach (var command in All)
                if (command.Name.StartsWith(text, StringComparison.OrdinalIgnoreCase)) lines.Add("/" + command.Name + (command.Use.Contains(' ') ? " " : ""));
            return lines;
        }
        var name = text[..space].ToLowerInvariant();
        var rest = text[(space + 1)..].TrimStart();
        var before = $"/{name} ";
        var players = PlayerNames();
        void Offer(IEnumerable<string> names, string typed)
        {
            var wanted = Plain(typed);
            foreach (var entry in names.Where(entry => Plain(entry).StartsWith(wanted)).Concat(names.Where(entry => !Plain(entry).StartsWith(wanted) && Plain(entry).Contains(wanted)))) lines.Add(before + entry);
        }
        switch (name)
        {
            case "freecam" or "unstuck" or "op" or "deop": Offer(players, rest); break;
            case "room" or "rooms": Offer(RoomNames(), rest); break;
            case "items": Offer(ItemNames(), rest); break;
            case "voice": Offer(new[] { "push", "open", "listen", "off" }, rest); break;
            case "give" or "take" or "tp":
                var player = players.OrderByDescending(entry => entry.Length).FirstOrDefault(entry => rest.StartsWith(entry + " ", StringComparison.OrdinalIgnoreCase)) ?? (rest.StartsWith("me ", StringComparison.OrdinalIgnoreCase) ? "me" : null);
                if (player == null)
                {
                    Offer(players, rest);
                    if (name == "tp") Offer(BuiltNames(), rest);
                    break;
                }
                before += rest[..player.Length] + " ";
                rest = rest[(player.Length + 1)..];
                Offer(name == "tp" ? players.Concat(BuiltNames()) : Counters.Select(counter => counter.Name).Concat(ItemNames()), rest);
                break;
        }
        return lines;
    }

    private static List<string> BuiltNames()
    {
        var names = new List<string>();
        var list = GridManager.Instance?.InstantiatedRoomList;
        for (var i = 0; list != null && i < list.Count; i++)
            if (list[i] != null && CleanName(list[i].name) is var name && !names.Contains(name)) names.Add(name);
        return names;
    }

    // ---- Übertragung

    /// <param name="to">Platz, oder alle.</param>
    private void Send(int? to, Part part, string text)
    {
        if (!_session.IsLinked) return;
        var bytes = Encoding.UTF8.GetBytes(text);
        var message = new byte[bytes.Length + 2];
        message[0] = Kind;
        message[1] = (byte)part;
        bytes.CopyTo(message, 2);
        _session.SendTo(to ?? Net.Router.All, message);
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] != Kind || data.Length is < 3 or > MaxText * 3 || _session.IsSolo) return;
        var text = Chat.Clean(Encoding.UTF8.GetString(data, 2, data.Length - 2), MaxText);
        var from = _session.Sender;
        switch ((Part)data[1])
        {
            case Part.Request when !IsGuest:
                if (_may[from]) Execute(text, from);
                else Send(from, Part.Reply, "The host has not allowed you to use commands.");
                break;
            case Part.Effect when IsGuest && from == 0 && text.IndexOf('|') is > 0 and var cut: // nur der Host darf hier etwas auslösen
                string done;
                try { done = Apply(text[(cut + 1)..]); }
                catch (Exception e)
                {
                    _log.Fault($"Befehl des Hosts \"{text}\": {e}");
                    done = "That did not work.";
                }
                _log.Detail($"Befehl des Hosts: {text} -> {done}");
                Say(done);
                Send(0, Part.Done, $"{text[..cut]}|{done}");
                break;
            case Part.Done when !IsGuest && text.IndexOf('|') is > 0 and var end && int.TryParse(text[..end], out var by) && by is >= 0 and < Net.Router.Slots:
                if (by == from) Say($"{_session.SenderName}: {text[(end + 1)..]}"); // er selbst hat die Antwort schon gesehen
                else Answer(by, $"{_session.SenderName}: {text[(end + 1)..]}");
                break;
            case Part.Reply when from == 0: Say(text); break;
            case Part.Flying: _players.SetFlies(from, text == "1"); break;
            case Part.Allowed when IsGuest && from == 0:
                _allowed = text == "1";
                Say(_allowed ? "The host allows you to use commands. Type /help." : "You can no longer use commands.");
                break;
        }
    }
}
