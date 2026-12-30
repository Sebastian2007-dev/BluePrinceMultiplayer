using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(BluePrinceMultiplayer.Mod), "Blue Prince Multiplayer", BluePrinceMultiplayer.ModInfo.Version, "Sebastian2007-dev")]
[assembly: MelonGame("Dogubomb", "BLUE PRINCE")]

namespace BluePrinceMultiplayer;

internal static class ModInfo
{
    public const string Version = "0.7.0";
}

/// <summary>Testmod für zwei Spieler: gemeinsames Haus auf Grundlage des Host-Spielstands. Bedienung über den Punkt MULTIPLAYER im Hauptmenü.</summary>
public sealed class Mod : MelonMod
{
    // Objekte einer Szene werden teils erst nach dem Laden aktiv.
    private const float SceneProbeDelay = 3f;
    private const string MainMenuScene = "Main Menu";
    private const string EstateScene = "Mount Holly Estate";
    private const KeyCode UnstickKey = KeyCode.F4;
    private const KeyCode StatusKey = KeyCode.F8;
    private const KeyCode InviteKey = KeyCode.F9;
    private const KeyCode DemoKey = KeyCode.F7;
    private const KeyCode DemoNextKey = KeyCode.F6;
    private const KeyCode ObserverKey = KeyCode.F10;

    private readonly SteamProbe _steam = new();
    private SteamSession _session;
    private MultiplayerMenu _menu;
    private AvatarDemo _demo;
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
    private LobbySync _lobby;
    private StepShare _steps;
    private MapMarkers _map;
    private TradeSync _trade;
    private InventoryShare _share;
    private ResourceShare _resources;
    private ShopSync _shops;
#if DEV
    private DevCommands _commands;
    private LobbyTest _lobbyTest;
#endif
    private bool _inMainMenu;
    private bool _showStatus = true;
    private bool _drawFailed;
    private bool _invitesTried;
    private float _sceneProbeAt = -1f;

    public override void OnInitializeMelon()
    {
        LoggerInstance.Msg(ConsoleFix.Apply() ? "Markieren im Konsolenfenster abgeschaltet." : "Konsolenfenster nicht angepasst.");
        ModSettings.Load();
        _session = new SteamSession(LoggerInstance);
        _lobby = new LobbySync(_session, LoggerInstance); // zuerst: kennt die Namen
        _demo = new AvatarDemo(LoggerInstance) { OwnName = () => _lobby.OwnName };
        _sync = new PlayerSync(_session, LoggerInstance) { Lobby = _lobby };
        _day = new DaySync(_session, GuestSave.Install(HarmonyInstance, LoggerInstance), LoggerInstance);
        _menu = new MultiplayerMenu(_session, _day, _lobby, LoggerInstance);
        _rooms = new RoomSync(_session, _day, LoggerInstance);
        _items = new ItemSync(_session, _rooms, _day, HarmonyInstance, LoggerInstance);
        _locks = new LockSync(_session, _rooms, _day, LoggerInstance);
        _drafts = new DraftView(_session, _rooms, _day, LoggerInstance);
        _intro = new IntroSync(_session, _day, LoggerInstance);
        _progress = new ProgressSync(_session, _rooms, _day, LoggerInstance);
        _world = new WorldSync(_session, _rooms, _day, _items, HarmonyInstance, LoggerInstance);
        _steps = new StepShare(_session, _day, _lobby, LoggerInstance);
        _map = new MapMarkers(_session, _sync, _rooms, LoggerInstance);
        _trade = new TradeSync(_session, _day, _lobby, _sync, _map, _items, LoggerInstance);
        _share = new InventoryShare(_session, _rooms, _day, _lobby, LoggerInstance);
        _resources = new ResourceShare(_session, _rooms, _day, _lobby, LoggerInstance);
        _shops = new ShopSync(_session, _rooms, _day, LoggerInstance);
        _sync.Actions = _actions = new ActionSync(_session, _rooms, _day, _items, _world, LoggerInstance);
#if DEV
        _commands = new DevCommands(LoggerInstance, RunCommand);
        _lobbyTest = new LobbyTest(LoggerInstance);
#endif
        LoggerInstance.Msg($"Testmod {ModInfo.Version} geladen. Spiel {Application.version}, Unity {Application.unityVersion}");
    }

    public override void OnSceneWasLoaded(int buildIndex, string sceneName)
    {
        LoggerInstance.Msg($"Szene geladen: [{buildIndex}] {sceneName}");
        _inMainMenu = sceneName == MainMenuScene;
        _demo.Stop();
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
        _steps.SceneLoaded(sceneName == EstateScene);
        _map.SceneLoaded(sceneName == EstateScene);
        _trade.SceneLoaded(sceneName == EstateScene);
        _share.SceneLoaded(sceneName == EstateScene);
        _resources.SceneLoaded(sceneName == EstateScene);
        _shops.SceneLoaded(sceneName == EstateScene);
        _rooms.SceneLoaded(sceneName == EstateScene); // zuletzt: meldet sich beim Mitspieler an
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
            catch (System.Exception e) { LoggerInstance.Error($"Steam-Einladungen nicht verfügbar: {e}"); }
        }

        if (Input.GetKeyDown(StatusKey)) _showStatus = !_showStatus;
        if (Input.GetKeyDown(UnstickKey)) Unstick();
        if (Input.GetKeyDown(InviteKey) && _session.IsHost && _session.LobbyId != 0) _session.InviteFriend();
        if (Input.GetKeyDown(DemoKey)) _demo.Toggle();
        if (Input.GetKeyDown(DemoNextKey)) _demo.Next();
        if (Input.GetKeyDown(ObserverKey) && !_inMainMenu) RoomObserver.Toggle(HarmonyInstance, LoggerInstance);
        if (Input.GetKeyDown(KeyCode.PageUp)) _demo.Resize(1);
        if (Input.GetKeyDown(KeyCode.PageDown)) _demo.Resize(-1);
        _session.Update();
        _day.Update();
        _rooms.Update();
        _items.Update();
        _locks.Update();
        _drafts.Update();
        _intro.Update();
        _trade.Update();
        _share.Update();
        _resources.Update();
        _shops.Update();
        _progress.Update();
        _world.Update();
        _actions.Update();
        _steps.Update();

        if (_sceneProbeAt >= 0f && Time.realtimeSinceStartup >= _sceneProbeAt)
        {
            _sceneProbeAt = -1f;
            GameProbe.Log(LoggerInstance);
        }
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
            case "wahl": _rooms.TestPeerDraft(int.Parse(args[0])); return true;
            case "rolle": // gast oder host, Datei für ausgehende Nachrichten
                _session.StartFake(args[0] == "gast", System.IO.Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, args[1]));
                return true;
            case "trennen": _session.Stop("Test", "Connection ended (test)"); return true;
            case "abspielen": // Datei mit aufgezeichneten Nachrichten
                _session.Replay(System.IO.File.ReadAllLines(System.IO.Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, args[0])));
                return true;
            case "gegenstaende": _items.LogItems(); return true;
            case "auswahlpeer": _drafts.LogOffer(); return true;
            case "verfolge": WorldSync.Trace = args.Length == 0 ? null : new(string.Join("|", args)); return true;
            case "halte": _rooms.TestHold(args); return true;
            case "vorrat": _rooms.LogPool(); return true;
            case "interaktionen": _world.LogChains(); return true;
            case "mitspieler": _sync.TestPeer(DevCommands.Number(args[0])); return true;
            case "handlung": if (args.Length > 0) _actions.TestStart(int.Parse(args[0])); _actions.LogState(); return true;
            case "befreien": Unstick(); return true;
            case "vorspann": _intro.LogState(); return true;
            case "schloesser": _locks.LogDoors(); return true;
            case "hinweis": LoggerInstance.Msg($"Hinweis: '{_day.Notice}' / '{_rooms.Problem}', Tag {_day.Day}, Kopie {GuestSave.Active}"); return true;
            case "name": ModSettings.Name = args.Length > 0 ? args[0] : ""; return true;
            case "streamer": ModSettings.StreamerMode = args[0] == "1"; return true;
            case "regeln": ModSettings.Rules = new LobbyRules(args[0] == "1", args[1] == "1", (TradeRule)int.Parse(args[2]), args[3] == "1", args.Length > 4 && args[4] == "1"); return true; // geteilte Schritte, Kollision, Tauschen, gemeinsames Inventar, gemeinsame Vorräte
            case "gib": LoggerInstance.Msg($"Inventar: {args[0]} {(Inventory.Add(args[0]) ? "dabei" : "nicht möglich")}"); return true;
            case "zahl": // Objekt, Variable, neuer Wert: wie eine Änderung durch das Spiel
                var counter = Fsms.Find(args[0], args[1].Length > 0 ? args[1] : null);
                counter.FsmVariables.GetFsmInt(args[2]).Value = int.Parse(args[3]);
                if (args.Length > 4) counter.SendEvent(args[4]);
                return true;
            case "nimm": LoggerInstance.Msg($"Inventar: {args[0]} {(Inventory.Remove(args[0]) ? "weg" : "nicht möglich")}"); return true;
            case "tausch": if (args.Length > 0) _trade.Press(args[0][0]); _trade.LogState(); return true;
            case "figur": _sync.LogAvatar(); return true;
            case "geist": _sync.TestGhost(args); return true;
            case "tippe": _menu.Type(string.Join("|", args).Replace("\\n", "\n").Replace("\\b", "\b")); return true;
            case "lobby":
                LoggerInstance.Msg($"Lobby: {_lobby.Describe()} " + string.Join(", ", _lobby.Players().ConvertAll(p => $"{(p.IsHost ? "Host " : "")}'{p.Name}' Bild {p.Picture.width} {(p.Picture == Pictures.Portrait ? "neutral" : "Steam")}")));
                return true;
            case "ende": Application.Quit(); return true;
            default: return false;
        }
    }
#endif

    public override void OnLateUpdate()
    {
        _demo.LateUpdate();
        _sync.LateUpdate();
        _map.Update();
        _menu.Update(); // nach dem Spiel, damit nichts vom normalen Menü aufblitzt
    }

    public override void OnGUI()
    {
        if (_drawFailed) return;

        try
        {
            if (_inMainMenu)
            {
                _day.DrawCover();
                return;
            }
            if (_intro.DrawCover()) return;
            _demo.Draw();
            _drafts.Draw();
            _trade.Draw();
            var notice = _day.Notice.Length > 0 ? _day.Notice : _rooms.Notice.Length > 0 ? _rooms.Notice : _intro.Notice;
            _sync.Draw(_showStatus && !_map.IsDraftMapOpen, notice, _rooms.Problem, _rooms.PeerIsDrafting, _map.IsOpen);
        }
        catch (System.Exception e)
        {
            _drawFailed = true; // sonst eine Fehlermeldung pro Frame
            LoggerInstance.Error($"Anzeige deaktiviert: {e}");
        }
    }

    // Beim Beenden kann das Spiel Steam schon heruntergefahren haben, wenn OnDeinitializeMelon läuft.
    public override void OnApplicationQuit()
    {
        _session.Stop("game is closing");
#if DEV
        try { _lobbyTest.LeaveLobby(); }
        catch (System.Exception e) { LoggerInstance.Warning($"Lobby beim Beenden nicht verlassen: {e.Message}"); }
#endif
    }

    public override void OnDeinitializeMelon()
    {
        LoggerInstance.Msg("Testmod beendet.");
    }
}
