using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(BluePrinceMultiplayer.Mod), "Blue Prince Multiplayer", BluePrinceMultiplayer.ModInfo.Version, "Sebastian2007-dev")]
[assembly: MelonGame("Dogubomb", "BLUE PRINCE")]

namespace BluePrinceMultiplayer;

internal static class ModInfo
{
    public const string Version = "0.0.11";
}

/// <summary>Phase-0-Testmod: verändert keinen Spielzustand. Bedienung über das Fenster im Hauptmenü.</summary>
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
        LoggerInstance.Msg($"Testmod {ModInfo.Version} geladen. Spiel {Application.version}, Unity {Application.unityVersion}");
    }

    public override void OnSceneWasLoaded(int buildIndex, string sceneName)
    {
        LoggerInstance.Msg($"Szene geladen: [{buildIndex}] {sceneName}");
        _inMainMenu = sceneName == MainMenuScene;
        _demo.Stop();
        _sync.SceneLoaded(sceneName == EstateScene);
        _sceneProbeAt = Time.realtimeSinceStartup + SceneProbeDelay;
    }

    public override void OnUpdate()
    {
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

        if (_sceneProbeAt >= 0f && Time.realtimeSinceStartup >= _sceneProbeAt)
        {
            _sceneProbeAt = -1f;
            GameProbe.Log(LoggerInstance);
        }
    }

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
            if (_inMainMenu) _window.Draw(_steam.IsReady);
            else
            {
                _demo.Draw();
                _sync.Draw(_window.Visible);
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
