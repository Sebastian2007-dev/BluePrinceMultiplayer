using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(BluePrinceMultiplayer.Mod), "Blue Prince Multiplayer", BluePrinceMultiplayer.ModInfo.Version, BluePrinceMultiplayer.ModInfo.Author)]
[assembly: MelonGame("Dogubomb", "BLUE PRINCE")]
[assembly: MelonOptionalDependencies("Concentus")] // steckt in der Mod, siehe VoiceChat

namespace BluePrinceMultiplayer;

internal static class ModInfo
{
#if NEXUS
    // Ausgabe für Nexus Mods, eigene Zählung (nexus-bauen.bat).
    public const string Version = "0.2b";
    public const string Author = "Ipnats";
#else
    public const string Version = "0.22.0";
    public const string Author = "Sebastian2007-dev";
#endif
}

/// <summary>Mehrspieler für zwei: gemeinsames Haus auf Grundlage des Host-Spielstands. Bedienung über den Punkt MULTIPLAYER im Hauptmenü.</summary>
public sealed class Mod : MelonMod
{
    // Objekte einer Szene werden teils erst nach dem Laden aktiv.
    private const float SceneProbeDelay = 3f;
    private const string MainMenuScene = "Main Menu";
    private const string EstateScene = "Mount Holly Estate";
    private const KeyCode UnstickKey = KeyCode.F4;
    private const KeyCode StatusKey = KeyCode.F8;
    private const KeyCode InviteKey = KeyCode.F9;
#if DEV
    private const KeyCode DemoKey = KeyCode.F7;
    private const KeyCode DemoNextKey = KeyCode.F6;
#endif

    private readonly SteamProbe _steam = new();
    private SteamSession _session;
    private MultiplayerMenu _menu;
    private PlayerSync _sync;
    private RoomSync _rooms;
    private DaySync _day;
    private ItemSync _items;
    private LockSync _locks;
    private DraftView _drafts;
    private IntroSync _intro;
    private ProgressSync _progress;
    private WorldSync _world;
    private ActionSync _actions;
    private SoundField _sounds;
    private LobbySync _lobby;
    private VoiceChat _voice;
    private Options _options;
    private StepShare _steps;
    private MapMarkers _map;
    private TradeSync _trade;
    private InventoryShare _share;
    private ResourceShare _resources;
    private ShopSync _shops;
    private RoomPuzzles _puzzles;
    private DayEnd _dayEnd;
    private HouseState _house;
    private ExperimentSync _experiments;
    private WaterSync _water;
    private Room8Sync _statues;
    private FreeCam _freeCam;
    private Commands _chatCommands;
    private FortuneSync _fortune;
    private CatSync _cats;
    private RaritySync _rarity;
    private ScreenShare _screens;
    private AntechamberSync _antechamber;
    private Movers _movers;
    private BoatSync _boats;
    private CasinoSync _casino;
    private Elevators _elevators;
#if DEV
    private DevCommands _commands;
    private AvatarDemo _demo;
    private LobbyTest _lobbyTest;
#endif
    private bool _inMainMenu;
    private Chat _chat;
    private bool _showChat = true;
    private bool _drawFailed;
    private bool _invitesTried;
    private float _sceneProbeAt = -1f;

    public override void OnInitializeMelon()
    {
        LoggerInstance.Detail(ConsoleFix.Apply() ? "Markieren im Konsolenfenster abgeschaltet." : "Konsolenfenster nicht angepasst.");
        ModSettings.Load();
        GameFixes.Apply(HarmonyInstance, LoggerInstance);
        _session = new SteamSession(LoggerInstance);
        _lobby = new LobbySync(_session, LoggerInstance); // zuerst: kennt die Namen
        _sync = new PlayerSync(_session, LoggerInstance) { Lobby = _lobby };
        _day = new DaySync(_session, GuestSave.Install(HarmonyInstance, LoggerInstance), LoggerInstance);
        _chat = new Chat(_session, _day, _lobby);
        _menu = new MultiplayerMenu(_session, _day, _lobby, LoggerInstance);
        _rooms = new RoomSync(_session, _day, LoggerInstance);
        _items = new ItemSync(_session, _rooms, _day, HarmonyInstance, LoggerInstance);
        _locks = new LockSync(_session, _rooms, _day, HarmonyInstance, LoggerInstance);
        _drafts = new DraftView(_session, _rooms, _day, LoggerInstance);
        _intro = new IntroSync(_session, _day, LoggerInstance);
        _progress = new ProgressSync(_session, _rooms, _day, LoggerInstance);
        _world = new WorldSync(_session, _rooms, _day, _items, HarmonyInstance, LoggerInstance);
        _steps = new StepShare(_session, _day, _lobby, LoggerInstance);
        _map = new MapMarkers(_session, _sync, _rooms, _drafts, LoggerInstance);
        _trade = new TradeSync(_session, _day, _lobby, _sync, _map, _items, _chat, LoggerInstance);
        _share = new InventoryShare(_session, _rooms, _day, _lobby, LoggerInstance);
        _resources = new ResourceShare(_session, _rooms, _day, _lobby, LoggerInstance);
        _shops = new ShopSync(_session, _rooms, _day, LoggerInstance);
        _puzzles = new RoomPuzzles(_session, _rooms, _day, _world, LoggerInstance);
        _sync.DayEnd = _dayEnd = new DayEnd(_session, _rooms, _day, _sync, _map, _chat, LoggerInstance);
        _house = new HouseState(_session, _rooms, _day, _items, _sync, HarmonyInstance, LoggerInstance);
        _experiments = new ExperimentSync(_session, _rooms, _day, _chat, LoggerInstance);
        _water = new WaterSync(_session, _rooms, _day, _world, LoggerInstance);
        _statues = new Room8Sync(_session, _rooms, _day, LoggerInstance);
        _fortune = new FortuneSync(_session, _rooms, _day, _sync, LoggerInstance);
        _rarity = new RaritySync(_session, _rooms, _day, LoggerInstance);
        _cats = new CatSync(_session, _rooms, _day, HarmonyInstance, LoggerInstance);
        _movers = new Movers(_session, _rooms, _day, _sync, LoggerInstance);
        _boats = new BoatSync(_session, _day, _sync, _dayEnd, LoggerInstance);
        _casino = new CasinoSync(_session, _rooms, _day, LoggerInstance);
        _elevators = new Elevators(_session, _rooms, _day, _sync, LoggerInstance);
        _world.StandsOn = place => _sync.Player != null && Movers.Stands(_sync.OwnPosition, place);
        _sync.IsCarried = () => _boats.IsRiding || _movers.IsMoving;
        _antechamber = new AntechamberSync(_session, _rooms, _day, _sync, _dayEnd, _chat, LoggerInstance);
        _freeCam = new FreeCam(_sync, LoggerInstance);
        _chatCommands = new Commands(_session, _rooms, _day, _lobby, _sync, _dayEnd, _chat, _freeCam, Unstick, LoggerInstance);
        _world.DoorRolls = (fsm, state) =>
        {
            _locks.Rolling(fsm, state);
            _rooms.DoorEntered(fsm, state);
        };
        _world.PlacesPeersRoom = () => _rooms.PlacesPeersRoom;
        _drafts.IsWatching = () => _dayEnd.IsResting;
        _world.Ear = () => _sync.Local.Camera;
        _sync.Actions = _actions = new ActionSync(_session, _rooms, _day, _items, _world, LoggerInstance) { OwnPosition = () => _sync.OwnPosition, Body = _sync.Local, IsRiding = () => _boats.IsRiding, IsPushing = () => _movers.IsMoving };
        _chatCommands.Gesture = Gesture;
        _sounds = new SoundField(_rooms, _sync, HarmonyInstance, LoggerInstance);
        _menu.Voice = _voice = new VoiceChat(_session, _lobby, _sync, _sounds, _dayEnd, _chat, LoggerInstance);
        _chatCommands.Voice = _voice.Command;
        _options = new Options(_session, _lobby, _voice);
        _sync.Steps = _sounds.Walks;
        _world.PeerSounds = _sounds.Claim;
        _world.SourceTaken = _sounds.Take;
        _rooms.PeerSounds = _sounds.Claim;
        _world.SourcesFree = _sounds.Release;
        _screens = new ScreenShare(_session, _day, _sync, _actions, LoggerInstance);
#if DEV
        _demo = new AvatarDemo(LoggerInstance) { OwnName = () => _lobby.OwnName };
        _commands = new DevCommands(LoggerInstance, RunCommand);
        _lobbyTest = new LobbyTest(LoggerInstance);
#endif
        LoggerInstance.Detail($"Version {ModInfo.Version} geladen. Spiel {Application.version}, Unity {Application.unityVersion}");
        LoggerInstance.Msg("Ready. Choose MULTIPLAYER in the main menu.");
    }

    public override void OnSceneWasLoaded(int buildIndex, string sceneName)
    {
        LoggerInstance.Detail($"Szene geladen: [{buildIndex}] {sceneName}");
        _inMainMenu = sceneName == MainMenuScene;
#if DEV
        _demo.Stop();
#endif
        Hud.SceneLoaded();
        Cover.SceneLoaded();
        _sync.SceneLoaded(sceneName == EstateScene);
        Fsms.Forget();
        _day.SceneLoaded(_inMainMenu, sceneName == EstateScene); // zuerst: vergibt die Tagesnummer
        _menu.SceneLoaded(_inMainMenu);
        _items.SceneLoaded(sceneName == EstateScene);
        _locks.SceneLoaded(sceneName == EstateScene);
        _drafts.SceneLoaded(sceneName == EstateScene);
        _intro.SceneLoaded(sceneName == EstateScene);
        _progress.SceneLoaded(sceneName == EstateScene);
        _world.SceneLoaded(sceneName == EstateScene);
        _actions.SceneLoaded(sceneName == EstateScene);
        _sounds.SceneLoaded(sceneName == EstateScene);
        _voice.SceneLoaded(sceneName == EstateScene);
        _options.SceneLoaded(sceneName == EstateScene);
        _screens.SceneLoaded(sceneName == EstateScene);
        _steps.SceneLoaded(sceneName == EstateScene);
        _map.SceneLoaded(sceneName == EstateScene);
        _trade.SceneLoaded(sceneName == EstateScene);
        _share.SceneLoaded(sceneName == EstateScene);
        _resources.SceneLoaded(sceneName == EstateScene);
        _shops.SceneLoaded(sceneName == EstateScene);
        _puzzles.SceneLoaded(sceneName == EstateScene);
        _dayEnd.SceneLoaded(sceneName == EstateScene);
        _house.SceneLoaded(sceneName == EstateScene);
        _experiments.SceneLoaded(sceneName == EstateScene);
        _water.SceneLoaded(sceneName == EstateScene);
        _statues.SceneLoaded(sceneName == EstateScene);
        _freeCam.SceneLoaded();
        _chatCommands.SceneLoaded(sceneName == EstateScene);
        _fortune.SceneLoaded(sceneName == EstateScene);
        _rarity.SceneLoaded(sceneName == EstateScene);
        _cats.SceneLoaded(sceneName == EstateScene);
        _antechamber.SceneLoaded(sceneName == EstateScene);
        _movers.SceneLoaded(sceneName == EstateScene);
        _boats.SceneLoaded(sceneName == EstateScene);
        _casino.SceneLoaded(sceneName == EstateScene);
        _elevators.SceneLoaded(sceneName == EstateScene);
        _chat.SceneLoaded(sceneName == EstateScene);
        _rooms.SceneLoaded(sceneName == EstateScene); // zuletzt: meldet sich bei den Mitspielern an
        _sceneProbeAt = Time.realtimeSinceStartup + SceneProbeDelay;
    }

    public override void OnUpdate()
    {
#if DEV
        _commands.Update();
        _lobbyTest.Update();
        _session.UpdateFake();
#endif
        _steam.Update(LoggerInstance);
        if (_steam.IsReady && !_invitesTried)
        {
            _invitesTried = true;
            try { _session.ListenForInvites(); }
            catch (System.Exception e) { LoggerInstance.Fault($"Steam-Einladungen nicht verfügbar: {e}"); }
        }

        var typing = _chat.IsTyping;
        _options.Update(!typing && !_trade.IsOpen && !_map.IsOpen && !RoomBuilder.IsDraftOpen && !_intro.IsHolding && !_day.IsWaiting, !_sync.IsFrozen, _dayEnd.IsResting);
        typing |= _options.IsBusy; // Tasten gehören dann dem Fenster
        _chat.Update(!_inMainMenu && !_options.IsBusy && !_trade.IsOpen && !_intro.IsHolding && (!_sync.IsFrozen || RoomBuilder.IsDraftOpen || _map.IsOpen || _day.IsWaiting || _dayEnd.IsResting));
        if (!typing) HandleKeys();
        _session.Update();
        _day.Update();
        _rooms.Update();
        _items.Update();
        _locks.Update();
        _drafts.Update();
        _intro.Update();
        _trade.Update(typing || _chat.IsTyping || _day.IsWaiting || _dayEnd.IsResting);
        _share.Update();
        _resources.Update();
        _shops.Update();
        _puzzles.Update();
        _dayEnd.Update();
        _house.Update();
        _experiments.Update();
        _water.Update();
        _statues.Update();
        _chatCommands.Update();
        _freeCam.Update(!_chat.IsTyping && !_sync.IsFrozen && !_trade.IsOpen && !_map.IsOpen, RoomBuilder.IsDayRunning && !_dayEnd.IsResting);
        _rarity.Update();
        _cats.Update();
        _antechamber.Update();
        _movers.Update();
        _boats.Update();
        _casino.Update();
        _elevators.Update();
        _progress.Update();
        _world.Update();
        _actions.Update();
        _screens.Update();
        _voice.Choosing = _options.IsOpen;
        _voice.Update(_chat.IsTyping || _options.IsTyping || _menu.IsTyping);
        _steps.Update();

        if (_sceneProbeAt >= 0f && Time.realtimeSinceStartup >= _sceneProbeAt)
        {
            _sceneProbeAt = -1f;
            GameProbe.Log(LoggerInstance);
        }
    }

    private void HandleKeys()
    {
        if (Input.GetKeyDown(StatusKey)) _showChat = !_showChat;
        if (Input.GetKeyDown(UnstickKey)) Unstick();
        if (Input.GetKeyDown(InviteKey) && _session.IsHost && _session.LobbyId != 0) _session.InviteFriend();
        if (!_chat.IsTyping && !_sync.IsFrozen && !_trade.IsOpen)
            foreach (var (key, act) in Gestures)
                if (Input.GetKeyDown(key) && key != ModSettings.ChatKey && (key != ModSettings.TalkKey || ModSettings.VoiceMode != VoiceMode.Push)) Gesture(act);
#if DEV
        if (Input.GetKeyDown(DemoKey)) _demo.Toggle();
        if (Input.GetKeyDown(DemoNextKey)) _demo.Next();
        if (Input.GetKeyDown(KeyCode.PageUp)) _demo.Resize(1);
        if (Input.GetKeyDown(KeyCode.PageDown)) _demo.Resize(-1);
#endif
    }

    private static readonly (KeyCode Key, Motions.Act Act)[] Gestures =
    {
        (KeyCode.Alpha6, Motions.Act.Wave), (KeyCode.Alpha7, Motions.Act.Point), (KeyCode.Alpha8, Motions.Act.ThumbsUp), (KeyCode.Alpha9, Motions.Act.Beckon),
    };

    private void Gesture(Motions.Act act)
    {
        if (!_actions.Gesture(act)) return;
        var peer = _session.Names;
        _chat.Add(act switch { Motions.Act.Wave => $"You wave to {peer}.", Motions.Act.Point => "You point there.", Motions.Act.ThumbsUp => $"Thumbs up to {peer}.", _ => $"You beckon {peer} over." }, 3f); // die eigene Figur sieht man nicht
    }

    private void Unstick()
    {
        _world.ReleaseAll();
        _rooms.Unstick();
    }

#if DEV
    private bool RunCommand(string command, string[] args)
    {
        switch (command)
        {
            case "beobachter": RoomObserver.Toggle(HarmonyInstance, LoggerInstance); return true;
            case "vorfuehrung": _demo.Toggle(); return true;
            case "zeige": _demo.Show(int.Parse(args[0]), DevCommands.Number(args[1])); return true; // Bewegung, Winkel
            case "lobbytest": _lobbyTest.Start(); return true;
            case "solo": _session.StartSolo(); return true;
            case "fern": // wie "raum", aber über die Steam-Verbindung
                _rooms.SendTest(new RoomPlacement(args[0], int.Parse(args[1]), int.Parse(args[2]), args.Length > 3 ? args[3] : ""));
                return true;
            case "wahl": _rooms.TestPeerDraft(int.Parse(args[0]), args.Length > 1 ? int.Parse(args[1]) : _session.Others[0].Slot); return true;
            case "rolle": // gast oder host, Datei für ausgehende Nachrichten, Zahl der Mitspieler
                _session.StartFake(args[0] == "gast", System.IO.Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, args[1]), args.Length > 2 ? int.Parse(args[2]) : 1);
                return true;
            case "geht": _session.TestLeave(int.Parse(args[0])); return true;
            case "kommt": _session.TestJoin(int.Parse(args[0])); return true;
            case "trennen": _session.Stop("Test", "Connection ended (test)"); return true;
            case "einladung": _session.Invites.Add(ulong.Parse(args[0]), args.Length > 1 ? ulong.Parse(args[1]) : Il2CppSteamworks.SteamUser.GetSteamID().m_SteamID); return true;
            case "abspielen": // Datei mit aufgezeichneten Nachrichten
                _session.Replay(System.IO.File.ReadAllLines(System.IO.Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, args[0])));
                return true;
            case "gegenstaende": _items.LogItems(); return true;
            case "auswahlpeer": _drafts.LogOffer(); return true;
            case "verfolge": WorldSync.Trace = args.Length == 0 ? null : new(string.Join("|", args)); return true;
            case "halte": _rooms.TestHold(args); return true;
            case "vorrat": _rooms.LogPool(args.Length > 0 ? int.Parse(args[0]) : 0); return true;
            case "interaktionen": _world.LogChains(); return true;
            case "mitspieler" when args.Length == 4: _sync.TestPeer(DevCommands.Number(args[0]), DevCommands.Number(args[1]), DevCommands.Number(args[2]), DevCommands.Number(args[3])); return true;
            case "mitspieler" when args.Length == 3: _sync.TestPeer(DevCommands.Number(args[0]), DevCommands.Number(args[1]), DevCommands.Number(args[2])); return true;
            case "mitspieler": _sync.TestPeer(DevCommands.Number(args[0])); return true;
            case "handlung": if (args.Length > 0) _actions.TestStart(int.Parse(args[0])); _actions.LogState(); return true;
            case "mitblick": _sync.TestLook(DevCommands.Number(args[0]), DevCommands.Number(args[1])); return true;
            case "langsam": RemoteAvatar.Pace = DevCommands.Number(args[0]); return true;
            case "klangquelle": _sounds.TestSources(new Vector3(DevCommands.Number(args[0]), 1f, DevCommands.Number(args[1])), _world.LocalizeSounds); return true;
            case "raumklang": ModSettings.RoomAcoustics = args[0] == "1"; return true;
            case "optionen": _options.TestCommand(args, LoggerInstance); return true;
            case "stimme": _voice.TestCommand(args); return true;
            case "vertretung": _sounds.LogStands(); return true;
            case "klang": _sounds.Test(new Vector3(DevCommands.Number(args[0]), DevCommands.Number(args[1]), DevCommands.Number(args[2])), args.Length > 3 ? int.Parse(args[3]) : 0); return true;
            case "anfassen": _actions.TestTouch(args[0]); _actions.LogState(); return true;
            case "bildschirm": if (args.Length > 0) ScreenShare.Depth = DevCommands.Number(args[0]); _screens.TestShow(); return true;
            case "halten": RemoteAvatar.Hold[int.Parse(args[0])] = DevCommands.Number(args[1]); return true;
            case "platz": RemoteAvatar.Tune[int.Parse(args[0])] = DevCommands.Number(args[1]); return true;
            case "blick": // Testkamera: Ort und Ziel, ohne Angaben wieder die normale
                if (_view != null) Object.Destroy(_view);
                _view = null;
                if (args.Length != 6 || _sync.Local.Camera is not { } eye) return true;
                var at = System.Array.ConvertAll(args, DevCommands.Number);
                _view = new GameObject("Test Camera");
                var camera = _view.AddComponent<Camera>();
                camera.CopyFrom(eye);
                camera.depth = 0.5f;
                _view.transform.position = new Vector3(at[0], at[1], at[2]);
                _view.transform.LookAt(new Vector3(at[3], at[4], at[5]));
                return true;
            case "befreien": Unstick(); return true;
            case "vorspann": _intro.LogState(); return true;
            case "schloesser": _locks.LogDoors(); _rooms.LogDoors(); return true;
            case "hinweis": LoggerInstance.Detail($"Hinweis: '{_day.Notice}', Tag {_day.Day}, Kopie {GuestSave.Active}"); return true;
            case "name": ModSettings.Name = args.Length > 0 ? args[0] : ""; return true;
            case "streamer": ModSettings.StreamerMode = args[0] == "1"; return true;
            case "regeln": ModSettings.Rules = new LobbyRules(args[0] == "1", args[1] == "1", (TradeRule)int.Parse(args[2]), args[3] == "1", args.Length > 4 && args[4] == "1", ModSettings.Rules.Voice); return true; // geteilte Schritte, Kollision, Tauschen, gemeinsames Inventar, gemeinsame Vorräte
            case "gib": LoggerInstance.Detail($"Inventar: {args[0]} {(Inventory.Add(args[0]) ? "dabei" : "nicht möglich")}"); return true;
            case "zahl": // Objekt, Variable, neuer Wert: wie eine Änderung durch das Spiel
                var counter = Fsms.Find(args[0], args[1].Length > 0 ? args[1] : null);
                counter.FsmVariables.GetFsmInt(args[2]).Value = int.Parse(args[3]);
                if (args.Length > 4) counter.SendEvent(args[4]);
                return true;
            case "nimm": LoggerInstance.Detail($"Inventar: {args[0]} {(Inventory.Remove(args[0]) ? "weg" : "nicht möglich")}"); return true;
            case "flug": _freeCam.Drive(new Vector3(DevCommands.Number(args[0]), DevCommands.Number(args[1]), DevCommands.Number(args[2])), DevCommands.Number(args[3])); return true; // vorwärts, rechts, hoch, Sekunden
            case "chat": _chat.Say(string.Join("|", args)); return true;
            case "chatauf": _chat.Open(); if (args.Length > 0) _chat.Type(args[0]); return true;
            case "raetsel": _puzzles.LogState(); return true;
            case "haus": if (args.Length == 2) _house.TestStar(args[0], args[1]); _house.LogState(); return true;
            case "wasser": _water.LogState(args); return true;
            case "position": _sync.LogPosition(); return true;
            case "selten": _rarity.LogState(args); return true;
            case "boot": if (args.Length == 3) BoatSync.SecondSeat = new Vector3(DevCommands.Number(args[0]), DevCommands.Number(args[1]), DevCommands.Number(args[2])); _boats.LogState(); return true;
            case "casino": _casino.LogState(); return true;
            case "aufzug": _elevators.LogState(); return true;
            case "schieber": _movers.LogState(); return true;
            case "katze": _cats.LogState(); return true;
            case "vorzimmer": _antechamber.LogState(args.Length > 0); return true;
            case "experiment": _experiments.LogState(); return true;
            case "namen": ModSettings.NameTags = (NameTags)int.Parse(args[0]); return true;
            case "tagesende": _dayEnd.LogState(); return true;
            case "schriftbogen": Hud.TestFonts = args.Length == 0 || args[0] == "1"; return true;
            case "schrift": Hud.UseFonts(args[0], args[1]); return true;
            case "deckel": _testCover = args.Length > 0 ? args[0] : null; return true;
            case "zeige2": _trade.Point(int.Parse(args[0])); return true;
            case "tausch": if (args.Length > 0) _trade.Press(int.Parse(args[0])); _trade.LogState(); return true;
            case "figur": if (args.Length > 0) _sync.LogSequence(); else _sync.LogAvatar(); return true;
            case "geist": _sync.TestGhost(args); return true;
            case "tippe": { var typed = string.Join("|", args).Replace("\\n", "\n").Replace("\\b", "\b"); _menu.Type(typed); _menu.TypeId(typed); return true; }
            case "lobby":
                LoggerInstance.Detail($"Lobby: {_lobby.Describe()} " + string.Join(", ", _lobby.Players().ConvertAll(p => $"{(p.IsHost ? "Host " : "")}'{p.Name}' Bild {p.Picture.width} {(p.Picture == Pictures.Portrait ? "neutral" : "Steam")}")));
                return true;
            case "ende": Application.Quit(); return true;
            default: return false;
        }
    }
#endif

    public override void OnLateUpdate()
    {
#if DEV
        _demo.LateUpdate();
#endif
        _freeCam.LateUpdate();
        _boats.LateUpdate();
        _sync.LateUpdate();
        _sounds.Update(Time.deltaTime);
#if DEV
        _sounds.TestUpdate();
#endif
        _dayEnd.LateUpdate();
        _map.Update();
        _menu.Update(); // nach dem Spiel, damit nichts vom normalen Menü aufblitzt
        Draw();
    }

    private void Draw()
    {
        if (_drawFailed) return;

        try
        {
            Hud.Begin();
            if (_inMainMenu) _day.DrawCover();
            else if (!_intro.DrawCover()) DrawEstate();
            _voice.Draw(); // wer sein Mikrofon offen hat, soll es immer sehen
            Hud.End();
        }
        catch (System.Exception e)
        {
            _drawFailed = true; // sonst eine Fehlermeldung pro Bild
            LoggerInstance.Fault($"Anzeige deaktiviert: {e}");
        }
    }

#if DEV
    private string _testCover;
    private GameObject _view;
#endif

    private string FirstNotice()
    {
        foreach (var notice in new[] { _rooms.Notice, _boats.Notice, _movers.Notice, _casino.Notice, _share.Notice })
            if (notice.Length > 0) return notice;
        return _intro.Notice;
    }

    private void DrawEstate()
    {
#if DEV
        if (_testCover != null) { Cover.Draw(_testCover); return; }
        if (Hud.TestFonts) Hud.DrawFonts();
        _demo.Draw();
#endif
        if (_day.IsWaiting) DrawWaiting(_day.Notice);
        _chat.Follow(_day.IsWaiting ? "" : _day.Notice, FirstNotice());
        _dayEnd.Draw();
        if (!_trade.IsOpen && !_map.IsOpen && !_day.IsWaiting)
        {
            _sync.Draw(_trade.Note);
            _antechamber.Draw();
            if (!_map.IsDraftMapOpen) _drafts.Draw();
        }
        _options.Draw();
        _chat.Draw(_showChat && !_options.IsOpen && !_trade.IsOpen && !_map.IsDraftMapOpen, _map.IsOpen);
    }

    /// <summary>Am Ende des Tages, bis alle fertig sind.</summary>
    private static void DrawWaiting(string text)
    {
        float unit = Hud.Unit, gap = unit * 2f, size = 2.6f;
        text = Hud.Plain(text);
        var measured = Hud.Measure(text, size);
        var panel = new Rect((Screen.width - measured.x) / 2f - gap, Screen.height * 0.86f, measured.x + gap * 2f, measured.y + gap * 1.4f);
        Hud.Panel(panel);
        Hud.Text(new Rect(panel.x, panel.y, panel.width, panel.height), text, size, Hud.White, Il2CppTMPro.TextAlignmentOptions.Center);
    }

    // Beim Beenden kann das Spiel Steam schon heruntergefahren haben, wenn OnDeinitializeMelon läuft.
    public override void OnApplicationQuit()
    {
        _voice.Stop();
        _session.Stop("game is closing");
#if DEV
        try { _lobbyTest.LeaveLobby(); }
        catch (System.Exception e) { LoggerInstance.Unusual($"Lobby beim Beenden nicht verlassen: {e.Message}"); }
#endif
    }

    public override void OnDeinitializeMelon()
    {
        LoggerInstance.Detail("Beendet.");
    }
}
