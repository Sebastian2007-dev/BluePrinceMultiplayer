using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(BluePrinceMultiplayer.Mod), "Blue Prince Multiplayer", BluePrinceMultiplayer.ModInfo.Version, "Sebastian2007-dev")]
[assembly: MelonGame("Dogubomb", "BLUE PRINCE")]

namespace BluePrinceMultiplayer;

internal static class ModInfo
{
    public const string Version = "0.1.1";
}

/// <summary>Testmod für zwei Spieler: gemeinsames Haus auf Grundlage des Host-Spielstands. Bedienung über das Fenster im Hauptmenü.</summary>
public sealed class Mod : MelonMod
{
    // Objekte einer Szene werden teils erst nach dem Laden aktiv.
    private const float SceneProbeDelay = 3f;
    private const string MainMenuScene = "Main Menu";
    private const string EstateScene = "Mount Holly Estate";
    private const KeyCode WindowKey = KeyCode.F8;
    private const KeyCode DemoKey = KeyCode.F7;
    private const KeyCode DemoNextKey = KeyCode.F6;
    private const KeyCode ObserverKey = KeyCode.F10;

    private readonly SteamProbe _steam = new();
    private LobbyTest _lobbyTest;
    private SteamSession _session;
    private MainMenuWindow _window;
    private AvatarDemo _demo;
    private PlayerSync _sync;
    private RoomSync _rooms;
    private DaySync _day;
    private ItemSync _items;
    private LockSync _locks;
#if DEV
    private DevCommands _commands;
#endif
    private bool _inMainMenu;
    private bool _windowFailed;
    private bool _invitesTried;
    private float _sceneProbeAt = -1f;

    public override void OnInitializeMelon()
    {
        _lobbyTest = new LobbyTest(LoggerInstance);
        _session = new SteamSession(LoggerInstance);
        _window = new MainMenuWindow(_session, _lobbyTest);
        _demo = new AvatarDemo(LoggerInstance);
        _sync = new PlayerSync(_session, LoggerInstance);
        _day = new DaySync(_session, GuestSave.Install(HarmonyInstance, LoggerInstance), LoggerInstance);
        _rooms = new RoomSync(_session, _day, LoggerInstance);
        _items = new ItemSync(_session, _rooms, _day, HarmonyInstance, LoggerInstance);
        _locks = new LockSync(_session, _rooms, _day, LoggerInstance);
#if DEV
        _commands = new DevCommands(LoggerInstance, RunCommand);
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
        _items.SceneLoaded(sceneName == EstateScene);
        _locks.SceneLoaded(sceneName == EstateScene);
        _rooms.SceneLoaded(sceneName == EstateScene); // zuletzt: meldet sich beim Mitspieler an
        _sceneProbeAt = Time.realtimeSinceStartup + SceneProbeDelay;
    }

    public override void OnUpdate()
    {
#if DEV
        _commands.Update();
        _session.UpdateFake();
#endif
        _steam.Update(LoggerInstance);
        if (_steam.IsReady && !_invitesTried)
        {
            _invitesTried = true;
            try { _session.ListenForInvites(); }
            catch (System.Exception e) { LoggerInstance.Error($"Steam-Einladungen nicht verfügbar: {e}"); }
        }

        if (Input.GetKeyDown(WindowKey)) _window.Visible = !_window.Visible;
        if (Input.GetKeyDown(DemoKey)) _demo.Toggle();
        if (Input.GetKeyDown(DemoNextKey)) _demo.Next();
        if (Input.GetKeyDown(ObserverKey) && !_inMainMenu) RoomObserver.Toggle(HarmonyInstance, LoggerInstance);
        if (Input.GetKeyDown(KeyCode.PageUp)) _demo.Resize(1);
        if (Input.GetKeyDown(KeyCode.PageDown)) _demo.Resize(-1);
        _lobbyTest.Update();
        _session.Update();
        _day.Update();
        _rooms.Update();
        _items.Update();
        _locks.Update();

        if (_sceneProbeAt >= 0f && Time.realtimeSinceStartup >= _sceneProbeAt)
        {
            _sceneProbeAt = -1f;
            GameProbe.Log(LoggerInstance);
        }
    }

#if DEV
    private bool RunCommand(string command, string[] args)
    {
        switch (command)
        {
            case "beobachter": RoomObserver.Toggle(HarmonyInstance, LoggerInstance); return true;
            case "vorfuehrung": _demo.Toggle(); return true;
            case "zeige": _demo.Show(int.Parse(args[0]), DevCommands.Number(args[1])); return true; // Bewegung, Winkel
            case "solo": _session.StartSolo(); return true;
            case "fern": // wie "raum", aber über die Steam-Verbindung
                _rooms.SendTest(new RoomPlacement(args[0], int.Parse(args[1]), int.Parse(args[2]), args.Length > 3 ? args[3] : ""));
                return true;
            case "wahl": _rooms.TestPeerDraft(int.Parse(args[0])); return true;
            case "rolle": // gast oder host, Datei für ausgehende Nachrichten
                _session.StartFake(args[0] == "gast", System.IO.Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, args[1]));
                return true;
            case "trennen": _session.Stop("Test", "Verbindung beendet (Test)"); return true;
            case "abspielen": // Datei mit aufgezeichneten Nachrichten
                _session.Replay(System.IO.File.ReadAllLines(System.IO.Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, args[0])));
                return true;
            case "gegenstaende": _items.LogItems(); return true;
            case "schloesser": _locks.LogDoors(); return true;
            case "hinweis": LoggerInstance.Msg($"Hinweis: '{_day.Notice}' / '{_rooms.Problem}', Tag {_day.Day}, Kopie {GuestSave.Active}"); return true;
            case "ende": Application.Quit(); return true;
            default: return false;
        }
    }
#endif

    public override void OnLateUpdate()
    {
        _demo.LateUpdate();
        _sync.LateUpdate();
    }

    public override void OnGUI()
    {
        if (_windowFailed) return;

        try
        {
            if (_inMainMenu) _window.Draw(_steam.IsReady, _day.Notice);
            else
            {
                _demo.Draw();
                _sync.Draw(_window.Visible, _day.Notice, _rooms.Problem, _rooms.PeerIsDrafting);
            }
        }
        catch (System.Exception e)
        {
            _windowFailed = true; // sonst eine Fehlermeldung pro Frame
            LoggerInstance.Error($"Fenster deaktiviert: {e}");
        }
    }

    // Beim Beenden kann das Spiel Steam schon heruntergefahren haben, wenn OnDeinitializeMelon läuft.
    public override void OnApplicationQuit()
    {
        _session.Stop("Spiel wird beendet");
        try { _lobbyTest.LeaveLobby(); }
        catch (System.Exception e) { LoggerInstance.Warning($"Lobby beim Beenden nicht verlassen: {e.Message}"); }
    }

    public override void OnDeinitializeMelon()
    {
        LoggerInstance.Msg("Testmod beendet.");
    }
}
