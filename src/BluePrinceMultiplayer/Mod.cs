using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(BluePrinceMultiplayer.Mod), "Blue Prince Multiplayer", BluePrinceMultiplayer.ModInfo.Version, "Sebastian2007-dev")]
[assembly: MelonGame("Dogubomb", "BLUE PRINCE")]

namespace BluePrinceMultiplayer;

internal static class ModInfo
{
    public const string Version = "0.0.5";
}

/// <summary>Phase-0-Testmod: verändert keinen Spielzustand. Bedienung über das Fenster im Hauptmenü.</summary>
public sealed class Mod : MelonMod
{
    // Objekte einer Szene werden teils erst nach dem Laden aktiv.
    private const float SceneProbeDelay = 3f;
    private const string MainMenuScene = "Main Menu";
    private const KeyCode WindowKey = KeyCode.F8;
    private const KeyCode SimonKey = KeyCode.F7;

    private readonly SteamProbe _steam = new();
    private LobbyTest _lobbyTest;
    private ConnectionTest _connectionTest;
    private MainMenuWindow _window;
    private SimonPreview _simon;
    private bool _inMainMenu;
    private bool _windowFailed;
    private bool _invitesTried;
    private float _sceneProbeAt = -1f;

    public override void OnInitializeMelon()
    {
        _lobbyTest = new LobbyTest(LoggerInstance);
        _connectionTest = new ConnectionTest(LoggerInstance);
        _window = new MainMenuWindow(_connectionTest, _lobbyTest);
        _simon = new SimonPreview(LoggerInstance);
        LoggerInstance.Msg($"Testmod {ModInfo.Version} geladen. Spiel {Application.version}, Unity {Application.unityVersion}");
    }

    public override void OnSceneWasLoaded(int buildIndex, string sceneName)
    {
        LoggerInstance.Msg($"Szene geladen: [{buildIndex}] {sceneName}");
        _inMainMenu = sceneName == MainMenuScene;
        _sceneProbeAt = Time.realtimeSinceStartup + SceneProbeDelay;
    }

    public override void OnUpdate()
    {
        _steam.Update(LoggerInstance);
        if (_steam.IsReady && !_invitesTried)
        {
            _invitesTried = true;
            try { _connectionTest.ListenForInvites(); }
            catch (System.Exception e) { LoggerInstance.Error($"Steam-Einladungen nicht verfügbar: {e}"); }
        }

        if (Input.GetKeyDown(WindowKey)) _window.Visible = !_window.Visible;
        if (Input.GetKeyDown(SimonKey)) _simon.Toggle();
        _simon.Update();
        _lobbyTest.Update();
        _connectionTest.Update();

        if (_sceneProbeAt >= 0f && Time.realtimeSinceStartup >= _sceneProbeAt)
        {
            _sceneProbeAt = -1f;
            GameProbe.Log(LoggerInstance);
        }
    }

    public override void OnGUI()
    {
        if (!_inMainMenu || _windowFailed) return;

        try
        {
            _window.Draw(_steam.IsReady);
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
        _connectionTest.Stop("Spiel wird beendet");
        try { _lobbyTest.LeaveLobby(); }
        catch (System.Exception e) { LoggerInstance.Warning($"Lobby beim Beenden nicht verlassen: {e.Message}"); }
    }

    public override void OnDeinitializeMelon()
    {
        LoggerInstance.Msg("Testmod beendet.");
    }
}
