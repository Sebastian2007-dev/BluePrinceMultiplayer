using System;
using System.Collections.Generic;
using BluePrinceMultiplayer.Voice;
using Il2Cpp;
using Il2CppBluePrince.Inputs;
using Il2CppTMPro;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Eigene Einstellungen während des Spiels: F10 oder der Knopf im Pausenmenü. Die Regeln der Lobby bleiben im Hauptmenü,
/// sie lassen sich mitten am Tag nicht sinnvoll ändern.
/// </summary>
internal sealed class Options
{
    public const KeyCode Key = KeyCode.F10;
    private const string PauseMenu = "SYSTEM MENU";
    private const int Arrow = 1, Hand = 5, NoCursor = 0;
    private const float Width = 92f, RowHeight = 4.3f, TextSize = 2.3f, Step = 5f;

    /// <summary>Eine Zeile. Mit Fraction ist sie ein Regler, sonst schaltet ein Klick weiter.</summary>
    private sealed class Row
    {
        public string Label, Value, Help;
        public Action<int> Change;
        public float Fraction = -1f;
        public Action<float> Slide;
        public float Mark = -1f; // Stelle für 100 %
        public Rect Area, Bar;
    }

    private readonly SteamSession _session;
    private readonly LobbySync _lobby;
    private readonly VoiceChat _voice;
    private readonly List<Row> _rows = new();
    private readonly List<ControllerSelector> _stopped = new(); // Auswahl des Pausenmenüs, solange das Fenster davor liegt
    private List<(string Id, string Name)> _microphones = new();
    private bool _inEstate, _general, _froze, _closing, _unsaved;
    private int _selected = -1, _sliding = -1, _release, _cursor;
    private string _typed;                // Name während der Eingabe, sonst null
    private KeyCode _asked = KeyCode.None; // F1: Taste für den Chat gesucht, F2: Sprechtaste
    private bool _taken;
    private Vector2 _mouse;
    private Rect _panel, _voiceTab, _generalTab, _close, _button;
    private GameObject _pause;
    private float _nextSearch;

    public bool IsOpen { get; private set; }
    /// <summary>Auch noch einen Augenblick nach dem Schließen, damit dieselbe Taste nichts anderes auslöst.</summary>
    public bool IsBusy => IsOpen || _release > 0;
    public bool IsTyping => IsOpen && (_typed != null || _asked != KeyCode.None);

    public Options(SteamSession session, LobbySync lobby, VoiceChat voice)
    {
        _session = session;
        _lobby = lobby;
        _voice = voice;
    }

    public void SceneLoaded(bool inEstate)
    {
        if (_unsaved) ModSettings.Save();
        if (IsBusy) GameInput.Block(false);
        _inEstate = inEstate;
        IsOpen = _froze = _closing = _unsaved = false;
        _release = 0;
        _stopped.Clear(); // mit der Szene verschwunden
        _pause = null;
    }

    private bool IsPaused
    {
        get
        {
            if (_pause == null && Time.realtimeSinceStartup >= _nextSearch)
            {
                _nextSearch = Time.realtimeSinceStartup + 1f;
                _pause = GameObject.Find("UI OVERLAY CAM")?.transform.Find("PAUSE/" + PauseMenu)?.gameObject;
            }
            return _pause != null && _pause.activeInHierarchy;
        }
    }

    /// <param name="allowed">Kein anderes Fenster ist offen.</param>
    /// <param name="free">Die eigene Figur lässt sich bewegen.</param>
    /// <param name="resting">Der eigene Tag ist vorbei, man schaut zu.</param>
    public void Update(bool allowed, bool free, bool resting)
    {
        if (_release > 0 && --_release == 0) GameInput.Block(false);
        if (!_inEstate) return;
        var mouse = (Vector2)Input.mousePosition;
        mouse.y = Screen.height - mouse.y;
        if (!IsOpen)
        {
            if (!allowed || !_session.IsLinked && !_session.IsRunning || _release > 0) return;
            var paused = IsPaused;
            if (Input.GetKeyDown(Key) && (paused || free || resting) || paused && Input.GetMouseButtonDown(0) && _button.Contains(mouse)) Open(!paused && free);
            return;
        }
        if (_closing) { Close(); return; } // ein Bild später, sonst öffnet dasselbe Escape das Menü des Spiels
        if (_typed != null) { Type(Input.inputString); return; }
        if (_asked != KeyCode.None) { ReadKey(); return; }
        if (Input.GetKeyDown(KeyCode.Escape) || Input.GetKeyDown(Key) || GameInput.Down("back")) { _closing = true; return; }

        Build();
        if (mouse != _mouse)
        {
            _mouse = mouse;
            if (_sliding < 0) _selected = _rows.FindIndex(row => row.Area.Contains(mouse));
        }
        TradeTicket.SetCursor(_selected >= 0 && _rows[_selected].Area.Contains(mouse) || _close.Contains(mouse) || _voiceTab.Contains(mouse) || _generalTab.Contains(mouse) ? Hand : Arrow);

        if (Input.GetMouseButtonDown(0)) Click(mouse);
        else if (_sliding >= 0 && _sliding < _rows.Count && Input.GetMouseButton(0)) Slide(_rows[_sliding], mouse.x);
        if (!Input.GetMouseButton(0) && _sliding >= 0)
        {
            _sliding = -1;
            Save();
        }

        if (Input.GetKeyDown(KeyCode.Tab)) Turn(!_general);
        else if (Input.GetKeyDown(KeyCode.DownArrow) || GameInput.Down("down")) _selected = (_selected + 1) % _rows.Count;
        else if (Input.GetKeyDown(KeyCode.UpArrow) || GameInput.Down("up")) _selected = (Mathf.Max(_selected, 0) + _rows.Count - 1) % _rows.Count;
        else if (_selected >= 0 && _selected < _rows.Count)
        {
            if (Input.GetKeyDown(KeyCode.LeftArrow) || GameInput.Down("left")) Change(_rows[_selected], -1);
            else if (Input.GetKeyDown(KeyCode.RightArrow) || Input.GetKeyDown(KeyCode.Return) || GameInput.Down("right") || GameInput.Down("enter")) Change(_rows[_selected], 1);
        }
    }

    private void Open(bool freeze)
    {
        IsOpen = true;
        _closing = _general = false;
        _typed = null;
        _asked = KeyCode.None;
        _selected = _sliding = -1;
        _froze = freeze;
        _cursor = freeze ? NoCursor : TradeTicket.Cursor;
        TradeTicket.SetCursor(Arrow);
        if (freeze) TradeTicket.PlayerFsm()?.SendEvent("QuickFreeze");
        else if (_pause != null)
            foreach (var selector in _pause.transform.parent.GetComponentsInChildren<ControllerSelector>())
                if (selector.enabled) { selector.enabled = false; _stopped.Add(selector); }
        GameInput.Block(true);
        try { _microphones = AudioDevice.Microphones(); }
        catch (Exception) { _microphones.Clear(); } // dann bleibt es beim Standardgerät
        Build();
    }

    private void Close()
    {
        IsOpen = _closing = false;
        _voice.Test(false);
        Save();
        foreach (var selector in _stopped) if (selector != null) selector.enabled = true;
        _stopped.Clear();
        TradeTicket.SetCursor(_cursor);
        if (_froze) TradeTicket.PlayerFsm()?.SendEvent("QuickUnfreeze");
        _froze = false;
        _release = 3;
    }

    private void Save()
    {
        if (!_unsaved) return;
        _unsaved = false;
        ModSettings.Save();
    }

    private void Turn(bool general)
    {
        if (_general == general) return;
        _general = general;
        _selected = -1;
        _voice.Test(false);
        Build();
    }

    private void Click(Vector2 mouse)
    {
        if (_close.Contains(mouse)) { _closing = true; return; }
        if (_voiceTab.Contains(mouse)) { Turn(false); return; }
        if (_generalTab.Contains(mouse)) { Turn(true); return; }
        var at = _rows.FindIndex(row => row.Area.Contains(mouse));
        if (at < 0) return;
        var row = _rows[at];
        if (row.Slide == null) { Change(row, 1); return; }
        var unit = Hud.Unit;
        if (mouse.x < row.Bar.x - unit || mouse.x > row.Bar.xMax + unit) return;
        _sliding = at;
        Slide(row, mouse.x);
    }

    private void Slide(Row row, float x)
    {
        row.Slide(Mathf.Clamp01((x - row.Bar.x) / row.Bar.width));
        _unsaved = true;
        Build();
    }

    private void Change(Row row, int by)
    {
        row.Change(by);
        if (row.Slide != null) { _unsaved = true; Save(); }
        Build();
    }

    // ---- Zeilen

    private static string OnOff(bool on) => on ? "On" : "Off";
    private static int Turned(int value, int by, int count) => (value + by + count) % count;

    private void Add(string label, string value, string help, Action<int> change) => _rows.Add(new Row { Label = label, Value = value, Help = help, Change = change });

    private void AddVolume(string label, int value, int least, int most, string help, Action<int> set) => _rows.Add(new Row
    {
        Label = label, Value = $"{value}%", Help = help,
        Fraction = (float)(value - least) / (most - least), Mark = (100f - least) / (most - least),
        Change = by => set(Mathf.Clamp(value + by * 10, least, most)),
        Slide = at => set(Mathf.Clamp((int)(Mathf.Round(Mathf.Lerp(least, most, at) / Step) * Step), least, most)),
    });

    private void Build()
    {
        _rows.Clear();
        if (_general)
        {
            var caret = Time.unscaledTime % 1f < 0.5f ? "_" : " ";
            Add("Name", _typed != null ? _typed + caret : ModSettings.Name.Length > 0 ? ModSettings.Name : "From Steam", "The name other players see. Without one it is your Steam name.", _ => _typed = ModSettings.Name);
            Add("Streamer mode", OnOff(ModSettings.StreamerMode), "Hides your Steam name and picture from everyone.", _ => ModSettings.StreamerMode = !ModSettings.StreamerMode);
            Add("Floating names", ModSettings.NameTags switch { NameTags.Off => "Off", NameTags.InSight => "In sight", _ => "Always" }, "Names above other players: never, only when you can see them, or always.", by => ModSettings.NameTags = (NameTags)Turned((int)ModSettings.NameTags, by, 3));
            Add("Room acoustics", OnOff(ModSettings.RoomAcoustics), "Sounds of other players come through doors and walls and echo like the room.", _ => ModSettings.RoomAcoustics = !ModSettings.RoomAcoustics);
            Add("Chat key", _asked == KeyCode.F1 ? "Press a key" : ModSettings.ChatKeyName, "Opens the chat while you play.", _ => Ask(KeyCode.F1));
        }
        else
        {
            var mode = ModSettings.VoiceMode;
            Add("Voice chat", mode switch { VoiceMode.Off => "Off", VoiceMode.Listen => "Only listen", VoiceMode.Push => "Push to talk", _ => "Open microphone" },
                _lobby.Rules.Voice == VoiceRule.Off ? "The host has turned voice chat off for this lobby." : "Headphones work best. Your voice only goes to the players in your lobby.",
                by => ModSettings.VoiceMode = (VoiceMode)Turned((int)ModSettings.VoiceMode, by, 4));
            if (mode != VoiceMode.Off)
            {
                AddVolume("All voices", ModSettings.VoiceVolume, 0, ModSettings.MaxVoiceVolume, "How loud you hear everyone. Above 100% quiet voices are amplified.", value => ModSettings.VoiceVolume = value);
                foreach (var player in _session.Others)
                {
                    var id = player.Id;
                    AddVolume("     " + player.Name, ModSettings.VolumeOf(id), 0, ModSettings.MaxVoiceVolume, "Only this player, on top of the volume of all voices. 0% mutes them for you.", value => ModSettings.SetVolumeOf(id, value));
                }
            }
            if (mode >= VoiceMode.Push)
            {
                AddVolume("Your microphone", ModSettings.MicrophoneGain, ModSettings.MinMicrophoneGain, ModSettings.MaxMicrophoneGain, "Amplifies you for everyone else. Turn it up if they can barely hear you, and check it with the test below.", value => ModSettings.MicrophoneGain = value);
                if (mode == VoiceMode.Push) Add("Talk key", _asked == KeyCode.F2 ? "Press a key" : ModSettings.TalkKeyName, "Hold this key to talk.", _ => Ask(KeyCode.F2));
                Add("Microphone", MicrophoneName(), _voice.Trouble.Length > 0 ? _voice.Trouble : "With Bluetooth headphones a separate microphone keeps the game sounding good.", NextMicrophone);
                Add("Noise filter", ModSettings.NoiseFilter.ToString(), "Removes fans and hum from your microphone.", by => ModSettings.NoiseFilter = (NoiseFilter)Turned((int)ModSettings.NoiseFilter, by, 3));
                Add("Echo filter", OnOff(ModSettings.EchoFilter), "Removes the sound of your speakers from your microphone. Only turn it off with headphones.", _ => ModSettings.EchoFilter = !ModSettings.EchoFilter);
                Add("Microphone test", _voice.IsTesting ? "Stop" : "Start", _voice.Trouble.Length > 0 ? _voice.Trouble : "Hear how you sound to others. Nothing is sent while the test runs.", _ => _voice.Test(!_voice.IsTesting));
            }
            else if (_voice.IsTesting) _voice.Test(false);
        }
        if (_selected >= _rows.Count) _selected = -1;
        Place();
    }

    private string MicrophoneName()
    {
        var at = _microphones.FindIndex(entry => entry.Id == ModSettings.Microphone);
        if (at < 0) return _microphones.Count == 0 ? "None found" : "Windows default";
        var name = ModSettings.Clean(_microphones[at].Name);
        return name.Length == 0 ? $"Number {at + 1}" : name;
    }

    private void NextMicrophone(int by)
    {
        // Platz 0 ist das Standardgerät von Windows
        var at = Turned(_microphones.FindIndex(entry => entry.Id == ModSettings.Microphone) + 1, by, _microphones.Count + 1);
        ModSettings.Microphone = at == 0 ? "" : _microphones[at - 1].Id;
    }

    // ---- Eingaben

    private void Ask(KeyCode what)
    {
        _asked = what;
        _taken = false;
    }

    private void ReadKey()
    {
        Build();
        if (!Input.anyKeyDown) return;
        if (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(0)) { _asked = KeyCode.None; Build(); return; }
        for (var key = KeyCode.Space; key < KeyCode.Mouse0; key++)
        {
            if (!Input.GetKeyDown(key)) continue;
            var talk = _asked == KeyCode.F2;
            _taken = !ModSettings.IsFree(key) || key == (talk ? ModSettings.ChatKey : ModSettings.TalkKey);
            if (_taken) return;
            if (talk) ModSettings.TalkKey = key;
            else ModSettings.ChatKey = key;
            _asked = KeyCode.None;
            Build();
            return;
        }
    }

    private void Type(string characters)
    {
        if (Input.GetKeyDown(KeyCode.Escape)) _typed = null;
        else
            foreach (var c in characters)
            {
                if (c == '\b') { if (_typed.Length > 0) _typed = _typed[..^1]; }
                else if (c is '\n' or '\r') { ModSettings.Name = _typed; _typed = null; break; }
                else if (_typed.Length < ModSettings.MaxName && (c == ' ' ? _typed.Length > 0 : ModSettings.Clean(c.ToString()).Length > 0)) _typed += c;
            }
        Build();
    }

    // ---- Anzeige

    private void Place()
    {
        var unit = Hud.Unit;
        float width = Mathf.Min(unit * Width, Screen.width * 0.94f), height = unit * (RowHeight * _rows.Count + 25f);
        _panel = new Rect((Screen.width - width) / 2f, (Screen.height - height) / 2f, width, height);
        _voiceTab = new Rect(_panel.x + unit * 4f, _panel.y + unit * 7.4f, unit * 13f, unit * 4f);
        _generalTab = new Rect(_voiceTab.xMax + unit * 2f, _voiceTab.y, unit * 13f, unit * 4f);
        _close = new Rect(_panel.xMax - unit * 14f, _panel.y + unit * 2.2f, unit * 11f, unit * 4f);
        var top = _voiceTab.yMax + unit * 1.6f;
        foreach (var row in _rows)
        {
            row.Area = new Rect(_panel.x + unit * 2.5f, top, _panel.width - unit * 5f, unit * RowHeight);
            row.Bar = new Rect(_panel.x + _panel.width * 0.43f, top + unit * (RowHeight / 2f - 0.5f), _panel.width * 0.38f, unit);
            top += unit * RowHeight;
        }
    }

    public void Draw()
    {
        var unit = Hud.Unit;
        if (!IsOpen)
        {
            if (!_inEstate || !_session.IsLinked && !_session.IsRunning || !IsPaused) return;
            const string text = "Multiplayer settings   F10";
            var size = Hud.Measure(text, 2.2f);
            _button = new Rect(Screen.width - size.x - unit * 9f, unit * 5f, size.x + unit * 4f, size.y + unit * 2.4f);
            var mouse = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            Hud.Panel(_button);
            Hud.Text(_button, text, 2.2f, _button.Contains(mouse) ? Hud.Blue : Hud.White, TextAlignmentOptions.Center);
            return;
        }
        Hud.Box(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0f, 0f, 0f, 0.35f));
        Hud.Box(_panel, new Color(0.02f, 0.03f, 0.05f, 0.94f));
        Hud.Panel(_panel);
        Hud.Text(new Rect(_panel.x + unit * 4f, _panel.y + unit * 2.4f, _panel.width, unit * 4f), "Multiplayer settings", 3.2f, Hud.White);
        Hud.Text(_close, "Esc  Close", 2f, _close.Contains(_mouse) ? Hud.Blue : Hud.Soft, TextAlignmentOptions.Right);
        Tab(_voiceTab, "Voice chat", !_general);
        Tab(_generalTab, "General", _general);
        for (var i = 0; i < _rows.Count; i++) DrawRow(_rows[i], i == _selected);

        var help = _typed != null ? "Type a name and press Enter. Escape cancels."
            : _asked != KeyCode.None ? _taken ? "This key is already used. Press another one, or Escape to cancel." : "Press the key you want to use, or Escape to cancel."
            : _selected >= 0 && _selected < _rows.Count ? _rows[_selected].Help
            : _general ? "These settings only affect you." : "Click to change, drag the sliders. Everything applies at once.";
        var foot = new Rect(_panel.x + unit * 4f, _panel.yMax - unit * 9f, _panel.width - unit * 8f, unit * 7f);
        Hud.Box(new Rect(foot.x, foot.y, foot.width, Hud.Thin), Hud.Fade(Hud.Soft, 0.4f));
        if (_voice.IsTesting && _voice.Trouble.Length == 0)
        {
            Hud.Text(new Rect(foot.x, foot.y + unit, foot.width, unit * 3f), _voice.HearsSpeech ? "Your voice is recognized." : "Speak now, you hear yourself a moment later.", 2f, Hud.Soft);
            Bar(new Rect(foot.x, foot.y + unit * 4.6f, foot.width, unit), _voice.Level, _voice.HearsSpeech ? Hud.Blue : Hud.Soft);
        }
        else Hud.Text(new Rect(foot.x, foot.y + unit, foot.width, foot.height), Hud.Plain(help), 2f, Hud.Soft);
    }

    private static void Tab(Rect area, string text, bool chosen)
    {
        Hud.Text(area, text, 2.4f, chosen ? Hud.White : Hud.Fade(Hud.Soft, 0.6f), TextAlignmentOptions.Left);
        if (chosen) Hud.Box(new Rect(area.x, area.yMax, area.width, Hud.Thin * 2f), Hud.Blue);
    }

    private static void Bar(Rect area, float filled, Color color)
    {
        Hud.Box(area, new Color(1f, 1f, 1f, 0.16f));
        Hud.Box(new Rect(area.x, area.y, area.width * Mathf.Clamp01(filled), area.height), color);
    }

    private static void DrawRow(Row row, bool selected)
    {
        var unit = Hud.Unit;
        if (selected) Hud.Box(row.Area, new Color(1f, 1f, 1f, 0.07f));
        var color = selected ? Hud.White : Hud.Soft;
        Hud.Text(new Rect(row.Area.x + unit * 1.5f, row.Area.y, row.Area.width * 0.42f, row.Area.height), Hud.Plain(row.Label), TextSize, color, TextAlignmentOptions.Left);
        var value = new Rect(row.Area.x, row.Area.y, row.Area.width - unit * 1.5f, row.Area.height);
        Hud.Text(value, Hud.Plain(row.Value), TextSize, selected ? Hud.Blue : Hud.White, TextAlignmentOptions.Right);
        if (row.Slide == null) return;
        Bar(row.Bar, row.Fraction, selected ? Hud.Blue : Hud.Fade(Hud.Blue, 0.75f));
        Hud.Box(new Rect(row.Bar.x + row.Bar.width * row.Mark, row.Bar.y - unit * 0.4f, Hud.Thin * 2f, row.Bar.height + unit * 0.8f), Hud.Soft);
        Hud.Box(new Rect(row.Bar.x + row.Bar.width * row.Fraction - unit * 0.3f, row.Bar.y - unit * 0.6f, unit * 0.6f, row.Bar.height + unit * 1.2f), Hud.White);
    }

#if DEV
    /// <summary>auf, zu, seite 0/1, klick x y und ziehe Zeile Anteil (Bildpunkte von links oben).</summary>
    public void TestCommand(string[] args, MelonLoader.MelonLogger.Instance log)
    {
        switch (args.Length > 0 ? args[0] : "")
        {
            case "auf": if (!IsOpen) Open(!IsPaused); break;
            case "zu": _closing = true; break;
            case "seite": Turn(args[1] == "1"); break;
            case "waehle": _selected = int.Parse(args[1]); break;
            case "weiter": _selected = int.Parse(args[1]); Change(_rows[_selected], int.Parse(args[2])); break;
            case "ziehe": _selected = int.Parse(args[1]); Slide(_rows[_selected], _rows[_selected].Bar.x + _rows[_selected].Bar.width * DevCommands.Number(args[2])); Save(); break;
        }
        log.Msg($"Optionen: offen {IsOpen}, Pause {IsPaused}, eingefroren {_froze}, angehalten {_stopped.Count}, Maus {Cursor.visible}/{Cursor.lockState}, Zeichen {TradeTicket.Cursor}, {string.Join("; ", _rows.ConvertAll(row => $"{row.Label.Trim()}={row.Value}"))}");
    }
#endif
}
