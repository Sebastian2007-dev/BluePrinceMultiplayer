using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppBluePrince.Inputs;
using Il2CppHutongGames.PlayMaker.Actions;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using BluePrinceMultiplayer.Voice;
using Il2CppTMPro;
using MelonLoader;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace BluePrinceMultiplayer;

/// <summary>
/// Der Punkt MULTIPLAYER im Hauptmenü und die Seite dahinter. Solange die Seite offen ist, gelten die
/// Multiplayer-Profile. Profilauswahl, Continue und New Game sind die echten Teile des Spiels.
/// </summary>
internal sealed class MultiplayerMenu
{
    private const string MainMenuScene = "Main Menu";
    private const string SaveReadState = "State 3"; // liest das zuletzt gewählte Profil neu ein
    private const string SaveIdleState = "Save";
    private const float FirstRow = -3.33f;
    private const float RowHeight = 0.07f;
    private const int BreaksPerRow = 3;
    private const int FullRows = 5; // längere Seiten rücken zusammen, damit der Text darunter im Bild bleibt
    private const float SaveTimeout = 2f;
    private const float HiddenSlotOffset = 50f;
    private const float StatusWidth = 5.4f;
    private const float StatusGap = 0.02f;
    private static readonly Color StatusColor = new(0.78f, 0.82f, 0.88f, 1f);

    private readonly SteamSession _session;
    private readonly DaySync _day;
    private readonly MelonLogger.Instance _log;
    private readonly LobbySync _lobby;

    private GameObject _root, _main, _page, _saveFiles, _newGame, _lines;
    private PlayMakerFSM _currentSave;
    private Transform _slot4, _button4;
    private float _slot4Y, _button4Y;
    private ControllerSelector _selector;
    private TextMeshPro _frame, _status;
    private MenuItem _entry, _host, _join, _joinNow, _profiles, _continue, _new, _invite, _copyId, _leave, _return;
    private MenuItem _settings, _rules, _name, _streamer, _acoustics, _nameTags, _chatKey, _steps, _collision, _trading, _inventory, _resources, _access;
    private readonly MenuItem[] _kicks = new MenuItem[SteamSession.LobbySize - 1]; // je Mitspieler einer
    private MenuItem _voice, _voiceMode, _talkKey, _microphone, _voiceVolume, _micGain, _noise, _echo, _micTest, _voiceRule;
    private bool _inVoice, _askTalk;
    private List<(string Id, string Name)> _microphones = new();
    private MenuItem _invites, _byId;
    private readonly MenuItem[] _from = new MenuItem[SteamInvites.Shown];
    private MenuItem[] _all;
    private MenuItem[] _shown = Array.Empty<MenuItem>();
    private PlayMakerFSM _profilesSource;

    private bool _inMenu, _failed, _open, _submenu, _joining, _returning, _starting;
    private bool _inSettings, _inRules, _inInvites, _inId; // Unterseiten
    private string _id = ""; // eingetippte Lobby-ID
    private string _typed; // Name während der Eingabe, sonst null
    /// <summary>Für den Mikrofontest.</summary>
    public VoiceChat Voice { private get; set; }

    private bool _askKey, _keyTaken; // wartet auf die neue Taste für den Chat
    private float _selectorAt;
    private LobbyPanel _panel;
    private const float SelectorDelay = 0.3f; // sonst wählt dieselbe Eingabetaste den Punkt gleich wieder
    private float _returnUntil;
    private const int MaxId = 20; // Stellen einer Steam-ID
    private string _problem = "", _statusText = "", _copied = "";

    public MultiplayerMenu(SteamSession session, DaySync day, LobbySync lobby, MelonLogger.Instance log)
    {
        _lobby = lobby;
        _session = session;
        _day = day;
        _log = log;
    }

    /// <summary>Nach DaySync aufrufen, das zuvor eine Kopie des Hosts zurücknimmt.</summary>
    public void SceneLoaded(bool inMenu)
    {
        _inMenu = inMenu;
        _open = _submenu = _joining = _returning = _starting = _failed = _inSettings = _inVoice = _inRules = _inInvites = _inId = false;
        _typed = null;
        _askKey = false;
        _panel = null;
        _problem = "";
        _page = null;
        // Das Menü liest den Spielstand erst einige Bilder später.
        if (inMenu && !_session.IsRunning) MultiplayerSave.Deactivate(_log);
    }

    public void Update()
    {
        if (!_inMenu || _failed) return;
        try
        {
            if (_page == null && !Build()) return;
            UpdateMenu();
        }
        catch (Exception e)
        {
            _failed = true; // sonst eine Fehlermeldung pro Bild
            _log.Fault($"Multiplayer-Menü deaktiviert: {e}");
        }
    }

    private bool Build()
    {
        if (_root == null)
        {
            foreach (var root in SceneManager.GetSceneByName(MainMenuScene).GetRootGameObjects())
                switch (root.name)
                {
                    case "MAIN MENU": _root = root; break;
                    case "SAVE FILES": _saveFiles = root; break;
                    case "NEW GAME SELECTION": _newGame = root; break;
                    case "CURRENT SAVE": _currentSave = root.GetComponent<PlayMakerFSM>(); break;
                }
        }
        // Erst wenn das Menü läuft, sind seine FSMs eingerichtet. Der Bildschirm ist dann noch schwarz.
        _main = _root.transform.Find("MAINMENU LAYOUT").gameObject;
        if (!_main.activeInHierarchy) return false;

        var profiles = _main.transform.Find("Profiles Click");
        _profilesSource = profiles.GetComponent<PlayMakerFSM>();

        // In einem inaktiven Behälter kopieren, damit nichts anläuft, bevor es zurechtgeschnitten ist.
        var workshop = new GameObject("Multiplayer Workshop");
        workshop.SetActive(false);
        var page = Object.Instantiate(_main, workshop.transform);
        page.name = "MULTIPLAYER LAYOUT";
        page.SetActive(false);
        foreach (var fsm in page.GetComponents<PlayMakerFSM>()) Object.DestroyImmediate(fsm);
        for (var i = page.transform.childCount - 1; i >= 0; i--)
        {
            var child = page.transform.GetChild(i);
            if (child.name == "Lines") _lines = child.gameObject;
            else Object.DestroyImmediate(child.gameObject);
        }
        _selector = page.GetComponent<ControllerSelector>();
        _selector.DefaultSelection = null;
        // Das Spiel gibt Maus und Controller im Original erst frei, wenn das Menü eingeblendet ist. Die Kopie ist älter.
        _selector.enabled = true;
        _frame = _lines.GetComponentInChildren<TextMeshPro>(true);

        var parent = page.transform;
        MenuItem Own(string name, string label) => new(profiles, parent, _selector, name, label);
        MenuItem Native(string source, string name) => new(_main.transform.Find(source), parent, _selector, name, null);
        _host = Own("Host Click", "HOST");
        _join = Own("Join Click", "JOIN");
        _joinNow = Own("Join Lobby Click", "JOIN LOBBY");
        _invites = Own("Invites Click", "INVITES");
        for (var i = 0; i < _from.Length; i++) _from[i] = Own($"Invite {i + 1} Click", "FRIEND");
        _byId = Own("Lobby ID Click", "LOBBY ID");
        _invite = Own("Invite Click", "INVITE FRIEND");
        _copyId = Own("Copy Lobby Click", "COPY LOBBY ID");
        _leave = Own("Leave Click", "LEAVE LOBBY");
        _return = Own("Multiplayer Return Click", "RETURN");
        _settings = Own("Multiplayer Settings Click", "SETTINGS");
        _rules = Own("Lobby Settings Click", "LOBBY SETTINGS");
        _name = Own("Name Click", "NAME");
        _streamer = Own("Streamer Click", "STREAMER MODE");
        _nameTags = Own("Name Tags Click", "FLOATING NAMES");
        _acoustics = Own("Acoustics Click", "ROOM ACOUSTICS");
        _chatKey = Own("Chat Key Click", "CHAT KEY");
        _voice = Own("Voice Click", "VOICE CHAT");
        _voiceMode = Own("Voice Mode Click", "VOICE CHAT");
        _talkKey = Own("Talk Key Click", "TALK KEY");
        _microphone = Own("Microphone Click", "MICROPHONE");
        _voiceVolume = Own("Voice Volume Click", "OTHER PLAYERS");
        _micGain = Own("Microphone Gain Click", "YOUR VOICE");
        _noise = Own("Noise Filter Click", "NOISE FILTER");
        _echo = Own("Echo Filter Click", "ECHO FILTER");
        _micTest = Own("Microphone Test Click", "MICROPHONE TEST");
        _voiceRule = Own("Voice Rule Click", "VOICE CHAT");
        _steps = Own("Steps Click", "STEPS");
        _collision = Own("Collision Click", "PLAYER COLLISION");
        _trading = Own("Trading Click", "ITEM TRADING");
        _inventory = Own("Inventory Click", "INVENTORY");
        _resources = Own("Resources Click", "KEYS, GEMS, GOLD");
        _access = Own("Access Click", "WHO CAN JOIN");
        for (var i = 0; i < _kicks.Length; i++) _kicks[i] = Own($"Kick {i + 1} Click", "REMOVE PLAYER");
        _profiles = Native("Profiles Click", "Multiplayer Profiles Click");
        _continue = Native("Continue Click", "Multiplayer Continue Click");
        _new = Native("New Game Click", "Multiplayer New Game Click");
        _all = new[] { _voice, _voiceMode, _talkKey, _microphone, _voiceVolume, _micGain, _noise, _echo, _micTest, _voiceRule, _host, _join, _joinNow, _invite, _copyId, _leave, _return, _profiles, _continue, _new, _settings, _rules, _name, _streamer, _acoustics, _nameTags, _chatKey, _steps, _collision, _trading, _inventory, _resources, _access, _kicks[0], _kicks[1], _kicks[2], _invites, _byId, _from[0], _from[1], _from[2], _from[3] };
        BuildStatus(parent);

        parent.SetParent(_root.transform, false);
        Object.Destroy(workshop);
        BuildEntry(profiles);

        _slot4 = _saveFiles.transform.Find("SAVE SLOT 4");
        _button4 = _saveFiles.transform.Find("BUTTON 4");
        _slot4Y = _slot4.localPosition.y;
        _button4Y = _button4.localPosition.y;
        _shown = Array.Empty<MenuItem>();
        _page = page;
        _log.Detail("Multiplayer-Menü eingerichtet.");
        return true;
    }

    private void BuildStatus(Transform parent)
    {
        var source = _main.transform.Find("Continue Click/Day Text");
        var status = Object.Instantiate(source.gameObject, parent);
        status.name = "Multiplayer Status";
        foreach (var fsm in status.GetComponents<PlayMakerFSM>()) Object.DestroyImmediate(fsm);
        status.transform.localScale = source.parent.localScale;
        _status = status.GetComponent<TextMeshPro>();
        _status.color = StatusColor;
        var label = _main.transform.Find("Profiles Click").GetComponentInChildren<TextMeshPro>(true);
        _status.font = label.font; // die Handschrift des Tagestexts ist in Sätzen schlecht zu lesen
        _status.fontStyle = FontStyles.UpperCase; // die Menüschrift hat nur Großbuchstaben
        _status.enableWordWrapping = true;
        _status.overflowMode = TextOverflowModes.Overflow;
        _status.alignment = TextAlignmentOptions.Top;
        _status.rectTransform.pivot = new Vector2(0.5f, 1f);
        _status.rectTransform.sizeDelta = new Vector2(StatusWidth, 0f); // ragt nach unten heraus
        _status.margin = Vector4.zero;
        _status.lineSpacing = 0f;
        _status.text = "";
        status.SetActive(true);
        _panel = new LobbyPanel(_status, parent);
    }

    /// <summary>Setzt den Punkt zwischen Profiles und Settings und schafft im Aufbau des Spiels Platz dafür.</summary>
    private void BuildEntry(Transform profiles)
    {
        var selector = _main.GetComponent<ControllerSelector>();
        _entry = new MenuItem(profiles, _main.transform, selector, "Multiplayer Click", "MULTIPLAYER");

        var selectables = new List<ControllerSelectable>();
        var after = profiles.GetComponent<ControllerSelectable>();
        foreach (var selectable in selector.Selectables)
        {
            selectables.Add(selectable);
            if (selectable == after) selectables.Add(_entry.Selectable);
        }
        if (!selectables.Contains(_entry.Selectable)) selectables.Add(_entry.Selectable);
        selector.Selectables = new Il2CppReferenceArray<ControllerSelectable>(selectables.ToArray());

        foreach (var state in _main.transform.Find("Layout Setup").GetComponent<PlayMakerFSM>().FsmStates)
        foreach (var action in state.Actions)
        {
            if (action.TryCast<SetPosition>() is { } position)
            {
                var target = position.gameObject.GameObject.Value;
                if (target != null && target.name is "Settings Click" or "Quit Click") position.y = position.y.Value - RowHeight;
            }
            else if (action.TryCast<setTextmeshProText>() is { } text && text.textString.Value.StartsWith('_'))
            {
                var first = text.textString.Value.IndexOf('\n');
                text.textString = text.textString.Value.Insert(first, new string('\n', BreaksPerRow));
            }
        }
    }

    private void UpdateMenu()
    {
        if (_root == null) { _page = null; _inMenu = false; return; } // das Anwesen wird geladen
        UpdateEntry();
        if (_day.IsStarting) return;

        if (_returning) { FinishReturn(); return; }
        if (!_open)
        {
            var wanted = _session.IsRunning || _session.Status.Length > 0;
            if (_main.activeInHierarchy && (_entry.WasClicked() || wanted)) Open();
            return;
        }

        // Die Teile des Spiels kehren immer zum normalen Hauptmenü zurück, hier geht es auf der eigenen Seite weiter.
        if (_main.activeSelf)
        {
            _submenu = true; // blendet noch aus, während die Seite schon zu sehen ist
            _main.SetActive(false);
            _page.SetActive(true);
            _shown = Array.Empty<MenuItem>();
        }
        else if (!_saveFiles.activeSelf && !_newGame.activeSelf) _submenu = false;
        else if (!_submenu) _page.SetActive(false);

        HideFourthProfile(MultiplayerSave.Active);
        if (_newGame.activeSelf && !_session.IsRunning) _session.StartHost(); // ein neues Profil startet sofort ins Spiel
        if (!_page.activeSelf) return;
        if (UpdateStart()) { _panel.Hide(); return; }
        if (_typed != null) Type(Input.inputString);
        else if (_askKey) ReadKey();
        else
        {
            if (_inId) TypeId(Input.inputString);
            HandleClicks();
        }
        var selectable = _typed == null && !_askKey && Time.realtimeSinceStartup >= _selectorAt;
        if (_selector.enabled != selectable) _selector.enabled = selectable;
        if (_open && !_returning) Refresh();
    }

    private void UpdateEntry()
    {
        var settings = _main.transform.Find("Settings Click");
        _entry.SetActive(settings.gameObject.activeSelf);
        var position = settings.localPosition;
        _entry.Place(position.x, position.y + RowHeight, position.z);
        _entry.CopyColor(_profilesSource);
    }

    private void Open()
    {
        _problem = "";
        try { MultiplayerSave.Activate(_log); }
        catch (Exception e)
        {
            _log.Fault($"Multiplayer-Profile nicht verfügbar: {e}");
            _problem = "The multiplayer profiles could not be loaded. You can still join a friend.";
        }
        if (MultiplayerSave.Active && !GuestSave.Active) _currentSave.Fsm.SetState(SaveReadState);
        _open = true;
        _joining = _starting = _inSettings = _inVoice = _inRules = _inInvites = _inId = false;
        _typed = null;
        _main.SetActive(false);
        _page.SetActive(true);
        _shown = Array.Empty<MenuItem>();
    }

    private void Return()
    {
        _returning = true;
        _returnUntil = Time.realtimeSinceStartup + SaveTimeout;
        _page.SetActive(false);
        HideFourthProfile(false);
        if (!MultiplayerSave.Active || GuestSave.Active) return;
        MultiplayerSave.Deactivate(_log);
        _currentSave.Fsm.SetState(SaveReadState);
    }

    /// <summary>Das Hauptmenü darf erst wieder erscheinen, wenn das normale Profil eingelesen ist.</summary>
    private void FinishReturn()
    {
        if (_currentSave.ActiveStateName != SaveIdleState && Time.realtimeSinceStartup < _returnUntil) return;
        _returning = _open = false;
        _main.SetActive(true);
    }

    private void HideFourthProfile(bool hide)
    {
        Move(_slot4, hide ? _slot4Y + HiddenSlotOffset : _slot4Y);
        Move(_button4, hide ? _button4Y + HiddenSlotOffset : _button4Y);
    }

    private static void Move(Transform target, float y)
    {
        var position = target.localPosition;
        if (Mathf.Approximately(position.y, y)) return;
        position.y = y;
        target.localPosition = position;
    }

    /// <summary>Continue blendet nur die Nachbarn im Original aus, auf der eigenen Seite passiert das hier.</summary>
    private bool UpdateStart()
    {
        if (_continue.State is "Fade Out" or "State 5" or "State 8" or "State 6" or "State 7" || _new.State is "Fade Out 3" or "State 17")
        {
            if (_new.State is not ("Fade Out 3" or "State 17")) _day.HostStarts(); // beim neuen Spiel folgt erst die Moduswahl
            if (!_starting)
            {
                _starting = true;
                foreach (var item in _all)
                    if (item != _continue && item != _new) item.SetActive(false);
                _status.text = _statusText = "";
            }
            if (_continue.State is "State 8" or "State 6") _lines.SetActive(false);
            return true;
        }
        return _starting && _continue.State is "State 1" or "Save Slot 1";
    }

    private void HandleClicks()
    {
        if (_host.WasClicked()) _session.StartHost();
        else if (_join.WasClicked()) _joining = true;
        else if (_invites.WasClicked()) _inInvites = true;
        else if (_byId.WasClicked())
        {
            if (!_inId) _id = SteamSession.TryParseLobbyId(GUIUtility.systemCopyBuffer, out var copied) ? copied.ToString() : "";
            _inId = true;
        }
        else if (_joinNow.WasClicked()) JoinTyped();
        else if (_invite.WasClicked()) _session.InviteFriend();
        else if (_copyId.WasClicked()) Copy(_session.LobbyId.ToString());
        else if (_leave.WasClicked()) _session.Stop("by user");
        else if (_settings.WasClicked()) _inSettings = true;
        else if (_rules.WasClicked()) _inRules = true;
        else if (_name.WasClicked()) _typed = ModSettings.Name;
        else if (_chatKey.WasClicked()) { _askKey = true; _askTalk = _keyTaken = false; }
        else if (_voice.WasClicked()) OpenVoice();
        else if (_voiceMode.WasClicked()) ModSettings.VoiceMode = ModSettings.VoiceMode switch { VoiceMode.Off => VoiceMode.Push, VoiceMode.Push => VoiceMode.Open, VoiceMode.Open => VoiceMode.Listen, _ => VoiceMode.Off };
        else if (_talkKey.WasClicked()) { _askKey = _askTalk = true; _keyTaken = false; }
        else if (_microphone.WasClicked()) NextMicrophone();
        else if (_voiceVolume.WasClicked()) { ModSettings.VoiceVolume = ModSettings.VoiceVolume >= ModSettings.MaxVoiceVolume ? 0 : (ModSettings.VoiceVolume / 25 + 1) * 25; ModSettings.Save(); }
        else if (_micGain.WasClicked()) { ModSettings.MicrophoneGain = ModSettings.MicrophoneGain >= ModSettings.MaxMicrophoneGain ? ModSettings.MinMicrophoneGain : (ModSettings.MicrophoneGain / 25 + 1) * 25; ModSettings.Save(); }
        else if (_noise.WasClicked()) ModSettings.NoiseFilter = (NoiseFilter)(((int)ModSettings.NoiseFilter + 1) % 3);
        else if (_echo.WasClicked()) ModSettings.EchoFilter = !ModSettings.EchoFilter;
        else if (_micTest.WasClicked()) Voice.Test(!Voice.IsTesting);
        else if (_voiceRule.WasClicked()) ModSettings.Rules = ModSettings.Rules with { Voice = ModSettings.Rules.Voice switch { VoiceRule.Proximity => VoiceRule.Everywhere, VoiceRule.Everywhere => VoiceRule.Off, _ => VoiceRule.Proximity } };
        else if (_streamer.WasClicked()) ModSettings.StreamerMode = !ModSettings.StreamerMode;
        else if (_acoustics.WasClicked()) ModSettings.RoomAcoustics = !ModSettings.RoomAcoustics;
        else if (_nameTags.WasClicked()) ModSettings.NameTags = ModSettings.NameTags switch { NameTags.Always => NameTags.InSight, NameTags.InSight => NameTags.Off, _ => NameTags.Always };
        else if (_steps.WasClicked()) ModSettings.Rules = ModSettings.Rules with { SharedSteps = !ModSettings.Rules.SharedSteps };
        else if (_collision.WasClicked()) ModSettings.Rules = ModSettings.Rules with { Collision = !ModSettings.Rules.Collision };
        else if (_trading.WasClicked()) ModSettings.Rules = ModSettings.Rules with { Trading = ModSettings.Rules.Trading == TradeRule.Both ? TradeRule.Off : ModSettings.Rules.Trading + 1 };
        else if (_inventory.WasClicked()) ModSettings.Rules = ModSettings.Rules with { SharedInventory = !ModSettings.Rules.SharedInventory };
        else if (_resources.WasClicked()) ModSettings.Rules = ModSettings.Rules with { SharedResources = !ModSettings.Rules.SharedResources };
        else if (_access.WasClicked()) ModSettings.FriendsCanJoin = !ModSettings.FriendsCanJoin;
        else if (Array.FindIndex(_kicks, kick => kick.WasClicked()) is >= 0 and var number)
        {
            if (number < _session.Others.Count) _session.Kick(_session.Others[number].Slot);
            _inRules = false;
        }
        else if (_return.WasClicked() || Input.GetKeyDown(KeyCode.Escape) && (!_session.IsRunning || _inSettings || _inRules)) GoBack();
        else if (_inInvites) HandleInvites();
    }

    private void OpenVoice()
    {
        _inVoice = true;
        try { _microphones = AudioDevice.Microphones(); }
        catch (Exception e) { _microphones.Clear(); _log.Unusual($"Mikrofone: {e.Message}"); }
    }

    private void NextMicrophone()
    {
        var at = _microphones.FindIndex(entry => entry.Id == ModSettings.Microphone);
        ModSettings.Microphone = at + 1 < _microphones.Count ? _microphones[at + 1].Id : ""; // nach dem letzten wieder das Standardgerät
    }

    private string MicrophoneName()
    {
        if (_microphones.Count == 0) return "NONE FOUND";
        var at = _microphones.FindIndex(entry => entry.Id == ModSettings.Microphone);
        if (at < 0) return "DEFAULT";
        var name = ModSettings.Clean(_microphones[at].Name).ToUpperInvariant();
        return name.Length == 0 ? $"NUMBER {at + 1}" : name;
    }

    /// <summary>Es wird gerade getippt, die Sprechtaste gilt dann als Buchstabe.</summary>
    public bool IsTyping => _inMenu && _open && (_typed != null || _askKey || _inId);

    private void HandleInvites()
    {
        for (var i = 0; i < _from.Length && i < _session.Invites.Open.Count; i++)
        {
            if (!_from[i].WasClicked()) continue;
            Join(_session.Invites.Open[i].Lobby);
            return;
        }
    }

    private void JoinTyped()
    {
        if (SteamSession.TryParseLobbyId(_id, out var id)) Join(id);
    }

    private void Join(ulong lobby)
    {
        _joining = _inInvites = _inId = false;
        _session.StartGuest(lobby);
    }

    /// <summary>Nimmt Ziffern für die Lobby-ID an. Strg+V fügt ein, Eingabetaste tritt bei.</summary>
    public void TypeId(string characters)
    {
        if (!_inId) return;
        if (Input.GetKeyDown(KeyCode.V) && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)))
        {
            _id = "";
            characters = (GUIUtility.systemCopyBuffer ?? "").Trim();
        }
        foreach (var c in characters)
        {
            if (c == '\b') { if (_id.Length > 0) _id = _id[..^1]; }
            else if (c is '\n' or '\r')
            {
                if (_selector.CurrentSelection?.Pointer != _return.Selectable.Pointer) JoinTyped();
                return;
            }
            else if (c is >= '0' and <= '9' && _id.Length < MaxId) _id += c;
        }
    }

    /// <summary>Nimmt getippte Zeichen an, solange der Name bearbeitet wird. Eingabetaste speichert, Escape verwirft.</summary>
    public void Type(string characters)
    {
        if (_typed == null) return;
        if (Input.GetKeyDown(KeyCode.Escape)) { EndTyping(false); return; }
        if (Input.GetKeyDown(KeyCode.V) && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))) characters = GUIUtility.systemCopyBuffer ?? "";
        foreach (var c in characters)
        {
            if (c == '\b') { if (_typed.Length > 0) _typed = _typed[..^1]; }
            else if (c is '\n' or '\r') { EndTyping(true); return; }
            else if (_typed.Length < ModSettings.MaxName && (c == ' ' ? _typed.Length > 0 : ModSettings.Clean(c.ToString()).Length > 0)) _typed += c;
        }
    }

    private void EndTyping(bool save)
    {
        if (save) ModSettings.Name = _typed;
        _typed = null;
        _selectorAt = Time.realtimeSinceStartup + SelectorDelay;
    }

    private void ReadKey()
    {
        if (!Input.anyKeyDown) return;
        if (Input.GetKeyDown(KeyCode.Escape) || Input.GetMouseButtonDown(0)) { EndAsking(); return; }
        for (var key = KeyCode.Space; key < KeyCode.Mouse0; key++)
        {
            if (!Input.GetKeyDown(key)) continue;
            _keyTaken = !ModSettings.IsFree(key);
            if (_keyTaken) return;
            if (key == (_askTalk ? ModSettings.ChatKey : ModSettings.VoiceMode == VoiceMode.Off ? KeyCode.None : ModSettings.TalkKey)) { _keyTaken = true; return; }
            if (_askTalk) ModSettings.TalkKey = key;
            else ModSettings.ChatKey = key;
            EndAsking();
            return;
        }
    }

    private void EndAsking()
    {
        _askKey = false;
        _selectorAt = Time.realtimeSinceStartup + SelectorDelay;
    }

    private void GoBack()
    {
        if (_inVoice) { _inVoice = false; Voice.Test(false); }
        else if (_inSettings || _inRules) _inSettings = _inRules = false;
        else if (_session.Status.Length > 0) _session.Reset();
        else if (_inInvites || _inId) _inInvites = _inId = false;
        else if (_joining) _joining = false;
        else Return();
    }

    private void Copy(string text)
    {
        GUIUtility.systemCopyBuffer = text;
        _copied = text;
    }

    private void Refresh()
    {
        string status;
        var items = new List<MenuItem>();
        if (!_session.IsHost) _inRules = false;
        if (_inVoice)
        {
            var mode = ModSettings.VoiceMode;
            _voiceMode.SetLabel($"VOICE CHAT: {mode switch { VoiceMode.Off => "OFF", VoiceMode.Listen => "ONLY LISTEN", VoiceMode.Push => "PUSH TO TALK", _ => "OPEN MIC" }}");
            _talkKey.SetLabel(_askKey ? "TALK KEY: PRESS A KEY" : $"TALK KEY: {ModSettings.TalkKeyName}");
            _microphone.SetLabel($"MIC: {MicrophoneName()}");
            _voiceVolume.SetLabel($"OTHER PLAYERS: {ModSettings.VoiceVolume}%");
            _micGain.SetLabel($"YOUR VOICE: {ModSettings.MicrophoneGain}%");
            _noise.SetLabel($"NOISE FILTER: {ModSettings.NoiseFilter switch { NoiseFilter.Off => "OFF", NoiseFilter.Low => "LOW", _ => "HIGH" }}");
            _echo.SetLabel($"ECHO FILTER: {(ModSettings.EchoFilter ? "ON" : "OFF")}");
            _micTest.SetLabel($"MICROPHONE TEST: {(Voice.IsTesting ? "STOP" : "START")}");
            items.Add(_voiceMode);
            if (mode == VoiceMode.Push) items.Add(_talkKey);
            if (mode != VoiceMode.Off) items.Add(_voiceVolume);
            if (mode >= VoiceMode.Push)
            {
                items.Add(_micGain);
                items.Add(_microphone);
                items.Add(_noise);
                items.Add(_echo);
                items.Add(_micTest);
            }
            else if (Voice.IsTesting) Voice.Test(false);
            items.Add(_return);
            status = _askKey ? _keyTaken ? "This key is already used. Press another one, or Escape to cancel." : "Press the key you want to hold while talking, or Escape to cancel."
                : Voice.Trouble.Length > 0 ? Voice.Trouble
                : "Your voice only goes to the players in your lobby. Nothing is recorded.";
        }
        else if (_inSettings)
        {
            var caret = Time.unscaledTime % 1f < 0.5f ? "_" : " ";
            _name.SetLabel(_typed != null ? $"NAME: {_typed.ToUpperInvariant()}{caret}" : ModSettings.Name.Length > 0 ? $"NAME: {ModSettings.Name.ToUpperInvariant()}" : "NAME: FROM STEAM");
            _streamer.SetLabel($"STREAMER MODE: {(ModSettings.StreamerMode ? "ON" : "OFF")}");
            items.Add(_name);
            _chatKey.SetLabel(_askKey && !_askTalk ? "CHAT KEY: PRESS A KEY" : $"CHAT KEY: {ModSettings.ChatKeyName}");
            _nameTags.SetLabel($"FLOATING NAMES: {ModSettings.NameTags switch { NameTags.Off => "OFF", NameTags.InSight => "IN SIGHT", _ => "ALWAYS" }}");
            items.Add(_streamer);
            items.Add(_nameTags);
            _acoustics.SetLabel($"ROOM ACOUSTICS: {(ModSettings.RoomAcoustics ? "ON" : "OFF")}");
            items.Add(_acoustics);
            items.Add(_voice);
            items.Add(_chatKey);
            items.Add(_return);
            status = _askKey ? _keyTaken ? "This key cannot be used, the game needs it. Press another one, or Escape to cancel." : "Press the key that should open the chat, or Escape to cancel."
                : _typed != null ? "Type the name others will see, then press Enter. Leave it empty to use your Steam name."
                : "These settings only affect you.";
        }
        else if (_inRules)
        {
            var rules = ModSettings.Rules;
            _steps.SetLabel($"STEPS: {(rules.SharedSteps ? "SHARED" : "FULL")}");
            _collision.SetLabel($"PLAYER COLLISION: {(rules.Collision ? "ON" : "OFF")}");
            _trading.SetLabel($"ITEM TRADING: {rules.Trading switch { TradeRule.Off => "OFF", TradeRule.Anywhere => "ANYWHERE", TradeRule.CoatCheck => "COAT CHECK", TradeRule.Workshop => "WORKSHOP", _ => "BOTH ROOMS" }}");
            _inventory.SetLabel($"INVENTORY: {(rules.SharedInventory ? "SHARED" : "SEPARATE")}");
            _resources.SetLabel($"KEYS, GEMS, GOLD: {(rules.SharedResources ? "SHARED" : "SEPARATE")}");
            _access.SetLabel($"WHO CAN JOIN: {(ModSettings.FriendsCanJoin ? "FRIENDS" : "INVITED")}");
            items.Add(_steps);
            items.Add(_collision);
            items.Add(_resources);
            items.Add(_inventory);
            if (!rules.SharedInventory) items.Add(_trading); // sonst gibt es nichts zu tauschen
            _voiceRule.SetLabel($"VOICE CHAT: {rules.Voice switch { VoiceRule.Off => "OFF", VoiceRule.Proximity => "PROXIMITY", _ => "EVERYWHERE" }}");
            items.Add(_voiceRule);
            items.Add(_access);
            for (var i = 0; i < _kicks.Length && i < _session.Others.Count; i++)
            {
                _kicks[i].SetLabel($"REMOVE {_session.Others[i].Name.ToUpperInvariant()}");
                items.Add(_kicks[i]);
            }
            items.Add(_return);
            status = "These rules apply to everyone in your lobby.";
        }
        else if (_session.IsRunning)
        {
            status = _session.Status;
            if (_session.IsHost)
            {
                items.Add(MultiplayerSave.HasProfile(CurrentProfile) ? _continue : _new);
                items.Add(_profiles);
                var free = _session.LobbyId != 0 && _session.Others.Count < SteamSession.LobbySize - 1;
                if (free) items.Add(_invite);
                if (free) items.Add(_copyId);
                if (_copied.Length > 0 && _copied == _session.LobbyId.ToString()) status += "\nLobby ID copied.";
            }
            if (_session.IsHost) items.Add(_rules);
            else if (_session.IsLinked) status += "\n" + _lobby.Describe();
            if (_session.IsRunningAsGuest) items.Add(_settings);
            if (_day.Notice.Length > 0) status += "\n" + _day.Notice;
            items.Add(_leave);
        }
        else if (_session.Status.Length > 0)
        {
            status = _session.Status;
            items.Add(_return);
        }
        else if (_joining)
        {
            var invites = _session.Invites;
            invites.Check();
            if (_inInvites)
            {
                for (var i = 0; i < _from.Length && i < invites.Open.Count; i++)
                {
                    _from[i].SetLabel(SteamInvites.NameOf(invites.Open[i]).ToUpperInvariant());
                    items.Add(_from[i]);
                }
                status = invites.Open.Count > 0 ? "Choose whose lobby you want to join."
                    : "No invites yet. When a friend invites you through Steam, their name appears here.";
            }
            else if (_inId)
            {
                var caret = Time.unscaledTime % 1f < 0.5f ? "_" : " ";
                _byId.SetLabel($"LOBBY ID: {_id}{caret}");
                var valid = SteamSession.TryParseLobbyId(_id, out _);
                items.Add(_byId);
                if (valid) items.Add(_joinNow);
                status = valid ? "Press Enter or Join Lobby. You play in a copy of the host's profile."
                    : _id.Length >= 18 ? "This is not a lobby ID. Ask the host to copy it again."
                    : "Type the lobby ID the host sent you, or paste it with Ctrl+V.";
            }
            else
            {
                _invites.SetLabel(InviteLabel("INVITES"));
                _byId.SetLabel("LOBBY ID");
                items.Add(_invites);
                items.Add(_byId);
                status = "";
            }
            items.Add(_return);
        }
        else
        {
            status = _problem;
            if (MultiplayerSave.Active) items.Add(_host);
            _session.Invites.Check();
            _join.SetLabel(InviteLabel("JOIN"));
            items.Add(_join);
            if (MultiplayerSave.Active) items.Add(_profiles);
            items.Add(_settings);
            items.Add(_return);
        }
        var help = _typed == null && !_askKey ? Explain(items) : "";
        if (_inVoice && Voice.IsTesting) // die Anzeige steht fest, auch wenn der Zeiger wandert
        {
            help = "";
            status = Voice.Trouble.Length > 0 ? Voice.Trouble : $"Speak now, you hear yourself a moment later. Level {Mathf.RoundToInt(Voice.Level * 10f) * 10}%. {(Voice.HearsSpeech ? "Your voice is recognized." : "No voice right now.")}";
        }
        if (help.Length > 0) status = _session.IsRunning && !_inSettings && !_inVoice && !_inRules && status.Length > 0 ? status + "\n\n" + help : _session.Status.Length > 0 && !_session.IsRunning ? status : help;
        Show(items, status);
        if (_session.IsRunning) _panel.Show(_lobby.Players(), SteamSession.LobbySize);
        else _panel.Hide();
    }

    private string InviteLabel(string label) => _session.Invites.Open.Count is > 0 and var count ? $"{label} ({count})" : label;

    /// <summary>Was der Punkt unter dem Zeiger bewirkt, sonst leer.</summary>
    private string Explain(List<MenuItem> items)
    {
        var selected = _selector.CurrentSelection;
        var item = selected == null ? null : items.Find(entry => entry.Selectable.Pointer == selected.Pointer);
        if (item == null) return "";
        if (_inInvites || _inId) return ""; // dort steht schon, was zu tun ist
        var rules = ModSettings.Rules;
        if (item == _invites) return _session.Invites.Open.Count > 0 ? "See who invited you and join them." : "Lobbies you were invited to through Steam. There are none right now.";
        if (item == _byId) return "Join with the number the host sent you.";
        if (item == _host) return $"Open a lobby for up to {SteamSession.LobbySize} players.";
        if (item == _join) return "Join a friend. You play in a copy of their profile, your own profiles stay untouched.";
        if (item == _profiles) return "Choose one of the three multiplayer profiles. They are separate from your normal profiles.";
        if (item == _continue) return "Start the game with the chosen profile. Everyone in the lobby comes along.";
        if (item == _new) return "Start a new game in the chosen profile. Everyone in the lobby comes along.";
        if (item == _invite) return "Pick a friend in Steam. With their game running, they find your invite under Join, Invites.";
        if (item == _copyId) return "Copy the number of this lobby. Your friends can join with it, too.";
        if (item == _settings) return "Your name, streamer mode, floating names, sound, voice chat and the chat key.";
        if (item == _rules) return "What the players share, item trading, collision, voice chat and who can join.";
        if (item == _leave) return _session.IsHost ? "Close the lobby for everyone." : "Leave the lobby.";
        if (item == _name) return "The name other players see. Without one it is your Steam name.";
        if (item == _streamer) return ModSettings.StreamerMode
            ? "On: Your Steam name and picture are hidden from everyone. Other players still appear with theirs."
            : "Off: Others see your Steam picture, and your Steam name unless you chose another.";
        if (item == _acoustics) return ModSettings.RoomAcoustics
            ? "On: You hear other players through open doors, muffled behind walls, with the echo of the room."
            : "Off: Sounds of other players only get quieter with distance.";
        if (item == _nameTags) return ModSettings.NameTags switch
        {
            NameTags.Off => "Off: No names float above other players.",
            NameTags.InSight => "In sight: Names float above other players, but not through walls.",
            _ => "Always: Names float above other players, even through walls.",
        };
        if (item == _voice) return "Talk to the other players. Off until you turn it on.";
        if (item == _voiceMode) return ModSettings.VoiceMode switch
        {
            VoiceMode.Off => "Off: You neither talk nor listen. Your microphone stays closed.",
            VoiceMode.Listen => "Only listen: You hear the other players. Your microphone stays closed.",
            VoiceMode.Push => $"Push to talk: Others hear you while you hold {ModSettings.TalkKeyName}. Headphones work best.",
            _ => "Open mic: Others hear you whenever you speak, and anyone else in your room. Headphones work best.",
        };
        if (item == _talkKey) return "Hold this key to talk. Click to choose another key.";
        if (item == _microphone) return Voice.Trouble.Length > 0 ? Voice.Trouble : "Click to choose the next microphone. With Bluetooth headphones a separate microphone keeps the game sounding good.";
        if (item == _voiceVolume) return "How loud the other players are for you. Applies on top of distance and walls.";
        if (item == _micGain) return "Amplifies your microphone for everyone else. Check it with the microphone test.";
        if (item == _noise) return "Removes fans and hum from your microphone. Turn it off if another program already does this.";
        if (item == _echo) return ModSettings.EchoFilter
            ? "On: Sound from your speakers is removed from your microphone, so others do not hear themselves."
            : "Off: Only choose this if you wear headphones.";
        if (item == _micTest) return "Hear how you sound to others. Nothing is sent while the test runs.";
        if (item == _voiceRule) return rules.Voice switch
        {
            VoiceRule.Off => "Off: Nobody in this lobby can use voice chat.",
            VoiceRule.Proximity => "Proximity: Voices come from where the player stands, through doors and walls, and fade with distance.",
            _ => "Everywhere: Players always hear each other clearly.",
        };
        if (item == _chatKey) return "Opens the chat while you play. Click to choose another key.";
        if (item == _steps) return rules.SharedSteps
            ? "Shared: The steps of each day are split between the players."
            : "Full: Every player gets the full number of steps each day.";
        if (item == _collision) return rules.Collision
            ? "On: Players block each other's way."
            : "Off: Players can walk through each other. Up close other players turn transparent.";
        if (item == _inventory) return rules.SharedInventory
            ? "Shared: An item one player picks up belongs to everyone. Once it is used up, it is gone for everyone."
            : "Separate: Items belong to the player who picks them up.";
        if (item == _resources) return rules.SharedResources
            ? "Shared: Everyone uses the same keys, gems and gold. What one finds or spends counts for all."
            : "Separate: Everyone has their own keys, gems and gold.";
        if (item == _trading) return rules.Trading switch
        {
            TradeRule.Off => "Off: Everyone keeps what they pick up.",
            TradeRule.Anywhere => "Anywhere: Go up to another player and click on them to offer an item.",
            _ => $"Items can only be traded while you are both in the {TradeSync.RoomNames(rules.Trading)}. Click on a player to offer one.",
        };
        if (item == _access) return ModSettings.FriendsCanJoin
            ? "Friends: Your Steam friends can join without an invite."
            : "Invited: Only players you invite can join.";
        if (Array.IndexOf(_kicks, item) is >= 0 and var number && number < _session.Others.Count) return $"Remove {_session.Others[number].Name} from this lobby. They cannot come back to it.";
        return "";
    }

    private int CurrentProfile => _currentSave.FsmVariables.GetFsmInt("current save").Value;

    private void Show(List<MenuItem> items, string status)
    {
        foreach (var item in _all) item.CopyColor(_profilesSource);
        _continue.CopyText(_main.transform.Find("Continue Click"), "Day Text"); // sonst stünde dort der Tag des normalen Profils
        var same = items.Count == _shown.Length;
        for (var i = 0; same && i < items.Count; i++) same = items[i] == _shown[i];
        if (!same)
        {
            _shown = items.ToArray();
            var origin = _profilesSource.transform.localPosition;
            var selectables = new ControllerSelectable[_shown.Length];
            foreach (var item in _all) item.SetActive(items.Contains(item));
            var squeeze = Mathf.Min(1f, (FullRows + 1f) / (_shown.Length + 1f));
            for (var i = 0; i < _shown.Length; i++)
            {
                _shown[i].Place(origin.x, FirstRow + RowHeight - (i + 1) * RowHeight * squeeze, origin.z, squeeze);
                selectables[i] = _shown[i].Selectable;
            }
            _selector.Selectables = new Il2CppReferenceArray<ControllerSelectable>(selectables);
            _selector.ResetSelection();
            _lines.SetActive(true);
            var line = new string('_', 31);
            _frame.text = line + new string('\n', BreaksPerRow * (Mathf.Min(_shown.Length, FullRows) + 1)) + line;
            _frame.ForceMeshUpdate();
            var frame = _frame.textBounds;
            _status.transform.position = _frame.transform.TransformPoint(new Vector3(frame.center.x, frame.min.y, 0f)) + Vector3.down * StatusGap;
        }
        if (status == _statusText) return;
        _status.text = _statusText = status;
    }
}
