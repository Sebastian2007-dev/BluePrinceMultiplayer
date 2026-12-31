using System;
using Il2Cpp;
using MelonLoader;
using UnityEngine;
using UnityStandardAssets.Characters.FirstPerson;

namespace BluePrinceMultiplayer;

/// <summary>
/// Die vier Schiebewände der Antechamber sind bei beiden gleich. Beim ersten Mal öffnet sich der Weg zu Raum 46 erst, wenn
/// alle dort stehen, die noch spielen; dann schließen sich die anderen Türen, und keiner kann mehr hinaus. Wer nur noch
/// zuschaut, muss nicht dort sein. Den Schluss des Spiels sehen immer beide.
/// </summary>
internal sealed class AntechamberSync
{
    private const byte Kind = 73;
    private const int MessageSize = 9;
    private enum Part : byte { Doors = 1, Ending = 2, Room46 = 3 }
    private enum Phase : byte { Closed = 0, Open = 1, Sealed = 2 } // der Weg zu Raum 46; Sealed: offen, und niemand kann mehr hinaus

    private const string Room = "ROOMS/Antechamber", Sliding = "NON STATIC/Antechamber Sliding Doors", LastDoor = "NON STATIC/DOOR 46";
    private const string Clicker = LastDoor + "/grey door/End Game Clicker", Persistent = "Global Persitent Manager";
    private const string Reached = "Room 46 Reached", Clicked = "46v", DareMode = "DARE MODE";
    private const string Wins = "Time Record", WinsDare = "DARE MODE COMPLETE", Enters = "State 3";
    private const string WallShut = "Start ", WallOpen = "Wait"; // im Osten fehlt das Leerzeichen

    private const int North = 0;
    private static readonly (string Variable, string Wall, string Levers, string Name)[] Sides =
    {
        ("NORTH DOOR", "N_Wall_Slider", " N Lever", "north"), ("EAST DOOR", "E_Wall_Slider", " E Lever", "east"),
        ("SOUTH DOOR", "S_Wall_Slider", " S Lever", "south"), ("WEST DOOR", "O_Wall_Slider", " W Lever", "west"),
    };

    // Umwege, solange die Nordwand trotz Hebel zu bleibt: ohne die Kamerafahrt, die sie beim Öffnen zeigt.
    private static readonly (string From, string Signal, string Normal, string Held)[] Detours =
    {
        ("State 18", "1", "North Flip 2", "North Flip"), ("North Flip", "FINISHED", "Stall out for Lever Animation", "State 2"),
    };

    private const float Interval = 0.1f;
    private const float Inner = 3.5f; // von der Mitte bis vor die Schiebewände
    private const float NicheWidth = 1.2f, NicheEnd = 6.5f; // vor der Tür zu Raum 46
    private const float Edge = 3.1f, Near = 1.5f; // wer noch im Türrahmen steht, wird nur hereingeschoben
    private static readonly Vector3 Return = new(0f, 0f, -2.5f); // neben der Säule in der Mitte
    private const float Absence = 10f, Settle = 1.5f, EndingTimeout = 4f;
    private const float NewsSeconds = 18f, HintSeconds = 12f;

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly RoomSync _rooms;
    private readonly DaySync _day;
    private readonly PlayerSync _players;
    private readonly DayEnd _dayEnd;
    private readonly Chat _chat;
    private readonly bool[] _known = new bool[Sides.Length];

    private bool _inEstate, _ready, _first, _held, _ending, _ownInside, _peerInside, _wasInside;
    private Phase _phase;
    private float _next, _aloneSince, _togetherSince, _newsUntil, _hintUntil, _endingUntil;
    private Vector3 _center;

    public AntechamberSync(SteamSession session, RoomSync rooms, DaySync day, PlayerSync players, DayEnd dayEnd, Chat chat, MelonLogger.Instance log)
    {
        _session = session;
        _rooms = rooms;
        _day = day;
        _players = players;
        _dayEnd = dayEnd;
        _chat = chat;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        rooms.PeerEntered += () => { if (_ready && !_session.IsRunningAsGuest) SendDoors(0b1111); };
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _ready = _first = _held = _ending = _ownInside = _peerInside = _wasInside = false;
        _phase = Phase.Closed;
        _aloneSince = _togetherSince = _newsUntil = _hintUntil = _endingUntil = 0f;
        Array.Clear(_known, 0, _known.Length);
    }

    private static PlayMakerFSM Doors => Fsms.Find(Room, Sliding);
    private static bool Saved(string name) => Fsms.Find(Persistent)?.FsmVariables.FindFsmBool(name)?.Value == true;

    /// <summary>Der Weg ist freigeschaltet, aber noch zu.</summary>
    private bool IsUnlocked => _held && _known[North];
    private bool PeerPlays => _day.PeerIsPlaying && !_dayEnd.PeerIsDone;

    public void Update()
    {
        if (!_inEstate || _day.Day == 0 || _session.IsSolo || !RoomBuilder.IsDayRunning) return;
        if (_phase == Phase.Sealed && !_ending) KeepInside();
        var now = Time.realtimeSinceStartup;
        if (now < _next) return;
        _next = now + Interval;
        if (Doors is not { } doors || string.IsNullOrEmpty(doors.ActiveStateName)) return;
        if (_endingUntil != 0f) PlayEnding(now);
        if (_ending) return;
        if (!_ready)
        {
            _ready = true;
            _first = !Saved(Reached);
            _center = doors.transform.position;
        }
        WatchLastDoor();

        // Steht der Weg schon offen, etwa weil der Host allein begonnen hat, bleibt es dabei.
        if (_first && _phase == Phase.Closed && !_held && Wall(North) is { ActiveStateName: not (WallShut or null or "") }) _phase = Phase.Open;
        if (_day.PeerIsPlaying) _aloneSince = 0f;
        else if (_aloneSince == 0f) _aloneSince = now;
        Hold(doors, _first && _phase == Phase.Closed && (_day.PeerIsPlaying || _held && now - _aloneSince < Absence)); // ein kurzer Aussetzer der Verbindung zählt nicht
        if (_first && _phase == Phase.Closed && !_held && _known[North])
        {
            _phase = Phase.Open; // allein weiter
            _chat.Add("You are on your own now, so the door to Room 46 opens.", 14f);
        }

        var changed = 0;
        for (var i = 0; i < Sides.Length; i++)
        {
            if (_phase == Phase.Sealed) break;
            var open = doors.FsmVariables.GetFsmBool(Sides[i].Variable).Value;
            if (open == _known[i]) continue;
            _known[i] = open;
            changed |= 1 << i;
            _log.Detail($"Antechamber {Sides[i].Name}: {(open ? "offen" : "zu")}");
            if (i == North && _held) AnnounceUnlock(open);
        }
        if (changed != 0) SendDoors(changed);

        for (var i = 0; i < Sides.Length; i++) Move(i, _phase == Phase.Sealed ? i == North : _known[i] && !(i == North && _held));
        if (_held && LastDoorObject is { activeSelf: true } hidden) hidden.SetActive(false); // ließe sich sonst durch die Wand anklicken

        _ownInside = !_dayEnd.IsResting && !_dayEnd.IsClosing && _players.Player is { } own && IsInside(own.position);
        _peerInside = PeerPlays && _players.PeerPose is { } pose && IsInside(pose.Position);
        if (_ownInside && !_wasInside) _hintUntil = now + HintSeconds;
        _wasInside = _ownInside;

        var together = IsUnlocked && _day.PeerIsPlaying && (_ownInside || _dayEnd.IsResting) && (_peerInside || !PeerPlays) && (_ownInside || _peerInside)
                       && !RoomBuilder.IsDraftOpen && _rooms.PeerDraftTile == 0;
        if (!together) _togetherSince = 0f;
        else if (_togetherSince == 0f) _togetherSince = now;
        else if (now - _togetherSince > Settle && !_session.IsRunningAsGuest)
        {
            OpenWay(doors, Saved(DareMode) ? Phase.Open : Phase.Sealed); // im Dare Mode kann die letzte Tür zu bleiben, dann säße man fest
            SendDoors(0);
        }
    }

    // ---- Schiebewände

    private static PlayMakerFSM Wall(int side) => Fsms.Find(Room, $"{Sliding}/{Sides[side].Wall}");

    /// <summary>Bringt eine Wand in die gewünschte Stellung. Während sie wartet, nimmt sie nichts an, deshalb regelmäßig aufrufen.</summary>
    private static void Move(int side, bool open)
    {
        if (Wall(side) is not { } wall) return;
        var state = wall.ActiveStateName ?? "";
        if (open ? state.TrimEnd() == WallShut.TrimEnd() : state == WallOpen || state.StartsWith("Door Open")) wall.SendEvent(open ? "enable" : "disable");
    }

    private void Hold(PlayMakerFSM doors, bool hold)
    {
        if (hold == _held || Wall(North) is not { } wall) return;
        _held = hold;
        Fsms.Redirect(wall, WallShut, "enable", hold ? WallShut : "Delay on Open");
        foreach (var (from, signal, normal, held) in Detours) Fsms.Redirect(doors, from, signal, hold ? held : normal);
    }

    private void OpenWay(PlayMakerFSM doors, Phase phase)
    {
        if (_phase >= phase) return;
        Hold(doors, false);
        _phase = phase;
        _known[North] = true;
        foreach (var name in new[] { Sides[North].Variable, "northpulled", "once through", "North Open", "Path Open" })
            if (doors.FsmVariables.FindFsmBool(name) is { } flag) flag.Value = true;
        if (phase == Phase.Sealed)
            for (var i = North + 1; i < Sides.Length; i++)
            {
                _known[i] = doors.FsmVariables.GetFsmBool(Sides[i].Variable).Value = false;
                Levers(doors, i, false);
            }
        Fsms.Find(Room, Sliding + "/Ovinn Second Lever")?.SendEvent("activate"); // die Musik zum Öffnen
        _newsUntil = 0f;
        _log.Detail($"Der Weg zu Raum 46 öffnet sich ({phase}).");
    }

    /// <summary>Die übrigen Hebel derselben Seite zeigen den Stand der Tür mit an.</summary>
    private static void Levers(PlayMakerFSM doors, int side, bool open)
    {
        foreach (var variable in doors.FsmVariables.GameObjectVariables)
            if (variable.Name.EndsWith(Sides[side].Levers) && variable.Value is { } lever && lever != null)
                foreach (var fsm in lever.GetComponents<PlayMakerFSM>()) fsm.SendEvent(open ? "enable" : "disable");
    }

    // ---- Wer ist da?

    private bool IsInside(Vector3 position)
    {
        var offset = position - _center;
        if (Mathf.Abs(offset.y) > 4f) return false;
        return Mathf.Abs(offset.x) <= Inner && Mathf.Abs(offset.z) <= Inner
               || _phase != Phase.Closed && Mathf.Abs(offset.x) <= NicheWidth && offset.z > 0f && offset.z <= NicheEnd;
    }

    /// <summary>Nach dem Schließen gibt es kein Zurück: Wer doch hinausgerät, steht gleich wieder im Raum.</summary>
    private void KeepInside()
    {
        if (_dayEnd.IsResting || !_day.PeerIsPlaying || _players.Player is not { } player || IsInside(player.position)) return;
        if (player.GetComponent<FirstPersonController>() is not { } controller) return;
        var offset = player.position - _center;
        var near = Mathf.Abs(offset.x) < Inner + Near && Mathf.Abs(offset.z) < Inner + Near && Mathf.Abs(offset.y) < 4f && (Mathf.Abs(offset.x) < NicheWidth || Mathf.Abs(offset.z) < NicheWidth);
        var target = near ? new Vector3(Mathf.Clamp(offset.x, -Edge, Edge), 0f, Mathf.Clamp(offset.z, -Edge, Edge)) : Return;
        target += _center;
        target.y = near ? player.position.y : _center.y + 1.2f;
        var from = player.position;
        controller.ForcePosition(target, Quaternion.Euler(0f, _players.Local.Yaw, 0f));
        _log.Detail($"Zurück in die Antechamber: {from.ToString("0.0")} -> {target.ToString("0.0")}");
    }

    // ---- Die Tür zu Raum 46 und der Schluss

    private static GameObject LastDoorObject => Doors is { } doors ? doors.transform.parent.Find("DOOR 46")?.gameObject : null;

    private void WatchLastDoor()
    {
        if (Fsms.Find(Room, Clicker) is not { } clicker || WorldSync.Watched.ContainsKey(clicker.Fsm.Pointer)) return;
        WorldSync.Watched[clicker.Fsm.Pointer] = state =>
        {
            if (_session.IsSolo || _ending) return;
            if (state == Wins)
            {
                _ending = true;
                _dayEnd.StartEnding();
                Send(Part.Ending);
                _log.Detail("Der Schluss beginnt.");
            }
            else if (state == Enters && !_entering) Send(Part.Room46);
        };
    }

    private bool _entering;

    /// <summary>Nach dem ersten Mal ist Raum 46 begehbar: Wer die Tür öffnet, öffnet sie für beide.</summary>
    private void EnterRoom46()
    {
        if (Fsms.Find(Room, Clicker) is not { ActiveStateName: "Off" or "Hover" or "Prestate 2" } clicker) return;
        _entering = true;
        try { clicker.Fsm.SetState(Enters); }
        finally { _entering = false; }
    }

    /// <summary>Der Mitspieler hat die Tür geöffnet: Der Schluss beginnt auch hier, gleich ob man daneben steht oder nur zuschaut.</summary>
    private void PlayEnding(float now)
    {
        var clicker = Fsms.Find(Room, Clicker);
        for (var part = clicker == null ? null : clicker.transform; part != null; part = part.parent)
            if (!part.gameObject.activeSelf) part.gameObject.SetActive(true);
        var ready = clicker != null && !string.IsNullOrEmpty(clicker.ActiveStateName);
        if (!ready && now < _endingUntil) return; // eben erst eingeschaltet
        _endingUntil = 0f;
        Fsms.Find("UI OVERLAY CAM/MENU")?.SendEvent("evac"); // offene Karte
        if (Fsms.Find(Persistent)?.FsmVariables is { } saved)
            foreach (var name in new[] { Clicked, Reached })
                if (saved.FindFsmBool(name) is { } flag) flag.Value = true;
        if (Fsms.Find("DAY/Music/Music Triggers - Grounds/ovinn trigger")?.FsmVariables.FindFsmBool("DOOR") is { } music) music.Value = true;
        _log.Detail($"Der Schluss beginnt mit dem Mitspieler (Tür bereit {ready}).");
        if (ready) clicker.Fsm.SetState(Saved(DareMode) ? WinsDare : Wins);
        else Fsms.Find("VIDEO CAM")?.SendEvent("Event 8");
    }

    // ---- Übertragung

    private void SendDoors(int mask)
    {
        var bits = 0;
        for (var i = 0; i < Sides.Length; i++) if (_known[i]) bits |= 1 << i;
        Send(Part.Doors, (byte)mask, (byte)bits, (byte)_phase);
    }

    private void Send(Part part, byte mask = 0, byte bits = 0, byte phase = 0)
    {
        if (!_session.IsLinked) return;
        var message = new byte[MessageSize];
        message[0] = Kind;
        BitConverter.TryWriteBytes(new Span<byte>(message, 1, 4), _day.Day);
        (message[5], message[6], message[7], message[8]) = ((byte)part, mask, bits, phase);
        _session.SendGameMessage(message);
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] != Kind || data.Length != MessageSize || !_inEstate || _session.IsSolo || _day.Day == 0 || BitConverter.ToInt32(data, 1) != _day.Day) return;
        if (!RoomBuilder.IsDayRunning || Doors is not { } doors || data[8] > (byte)Phase.Sealed) return;
        switch ((Part)data[5])
        {
            case Part.Doors when !_ending:
                for (var i = 0; i < Sides.Length; i++)
                {
                    var open = (data[7] & 1 << i) != 0;
                    if ((data[6] & 1 << i) == 0 || _known[i] == open || _phase == Phase.Sealed) continue;
                    _known[i] = doors.FsmVariables.GetFsmBool(Sides[i].Variable).Value = open;
                    Levers(doors, i, open);
                    if (i == North && _held) AnnounceUnlock(open);
                    else _chat.Add($"{_session.PeerName} {(open ? "opened" : "closed")} the {Sides[i].Name} door of the Antechamber.", 10f);
                }
                if ((Phase)data[8] > _phase) OpenWay(doors, (Phase)data[8]);
                break;
            case Part.Ending when !_ending:
                _ending = true;
                _endingUntil = Time.realtimeSinceStartup + EndingTimeout;
                _dayEnd.StartEnding();
                break;
            case Part.Room46:
                EnterRoom46();
                break;
        }
    }

    // ---- Erklärungen

    private void AnnounceUnlock(bool unlocked)
    {
        _chat.Add(!unlocked ? "The lever was pushed back. The door to Room 46 is locked again."
            : _dayEnd.IsResting ? $"The door to Room 46 is unlocked. It opens once {_session.PeerName} is in the Antechamber."
            : PeerPlays ? "The door to Room 46 is unlocked. It opens once you are both in the Antechamber."
            : "The door to Room 46 is unlocked. It opens once you are in the Antechamber.", 14f);
    }

    /// <summary>Was als Nächstes zu tun ist, null wenn es gerade nichts zu sagen gibt.</summary>
    private (string Title, string Text)? Advice()
    {
        var now = Time.realtimeSinceStartup;
        var peer = _session.PeerName;
        if (_ending || !_first || !_ready || !_day.PeerIsPlaying) return null;
        if (_phase != Phase.Closed)
        {
            var open = Wall(North)?.ActiveStateName == WallOpen;
            if (open && _newsUntil == 0f) _newsUntil = now + NewsSeconds;
            if (open && now > _newsUntil) return null;
            if (_dayEnd.IsResting) return ("The door to Room 46 is opening", $"You will see the ending together with {peer}.");
            if (!open) return ("The way to Room 46 is opening", _phase == Phase.Sealed ? "The other doors are closing. There is no way back now." : "Go to the north side of the Antechamber.");
            return ("The way to Room 46 is open", "Open the door at the end. The ending then starts for both of you.");
        }
        if (IsUnlocked)
        {
            if (_dayEnd.IsResting) return null;
            if (_ownInside) return PeerPlays && !_peerInside ? ($"Waiting for {peer}", $"The door to Room 46 opens as soon as {peer} is in the Antechamber too.") : null;
            return _peerInside ? ($"{peer} is waiting in the Antechamber", "Go there too. The door to Room 46 only opens when you are both inside.") : null;
        }
        if (_ownInside && now < _hintUntil)
            return ("The door to Room 46 is locked", PeerPlays ? "A lever unlocks it. After that, you both have to be in this room." : "A lever unlocks it.");
        return null;
    }

    public void Draw()
    {
        if (!_inEstate || _day.Day == 0 || !RoomBuilder.IsDayRunning || RoomBuilder.IsDraftOpen || _dayEnd.IsClosing || _players.Local.Camera is not { isActiveAndEnabled: true }) return;
        if (Advice() is not { } advice) return;
        float unit = Hud.Unit, gap = unit * 1.6f, large = 2.6f, small = 2f;
        string title = Hud.Plain(advice.Title), text = Hud.Plain(advice.Text);
        Vector2 first = Hud.Measure(title, large), second = Hud.Measure(text, small);
        var width = Mathf.Max(first.x, second.x) + gap * 2.5f;
        var panel = new Rect((Screen.width - width) / 2f, unit * (_dayEnd.IsResting ? 21f : 11f), width, first.y + second.y + gap * 1.6f); // darüber steht, was der andere draftet
        Hud.Panel(panel);
        Hud.Text(new Rect(panel.x, panel.y + gap * 0.6f, width, first.y), title, large, Hud.White, Il2CppTMPro.TextAlignmentOptions.Top);
        Hud.Text(new Rect(panel.x, panel.y + gap * 0.9f + first.y, width, second.y), text, small, Hud.Soft, Il2CppTMPro.TextAlignmentOptions.Top);
    }

#if DEV
    public void LogState(bool later)
    {
        if (later) _first = false; // wie an einem Tag nach dem Schluss
        var walls = "";
        for (var i = 0; i < Sides.Length; i++) walls += $" {Sides[i].Name} {_known[i]}/{Doors?.FsmVariables.GetFsmBool(Sides[i].Variable).Value} '{Wall(i)?.ActiveStateName}' {Wall(i)?.transform.localPosition.ToString("0.00")};";
        _log.Detail($"Antechamber: {_phase}, erstes Mal {_first}, hält {_held}, drin {_ownInside}/{_peerInside}, Schluss {_ending}, Türen '{Doors?.ActiveStateName}', Tür 46 '{Fsms.Find(Room, Clicker)?.ActiveStateName}' {LastDoorObject?.activeInHierarchy}, Film '{Fsms.Find("VIDEO CAM")?.ActiveStateName}',{walls} Hinweis: {Advice()?.ToString().Replace("\n", " / ")}");
    }
#endif
}
