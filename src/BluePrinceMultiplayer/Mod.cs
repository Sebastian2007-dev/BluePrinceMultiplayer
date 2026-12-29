using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(BluePrinceMultiplayer.Mod), "Blue Prince Multiplayer", BluePrinceMultiplayer.ModInfo.Version, "Sebastian2007-dev")]
[assembly: MelonGame("Dogubomb", "BLUE PRINCE")]

namespace BluePrinceMultiplayer;

internal static class ModInfo
{
    public const string Version = "0.0.3";
}

/// <summary>Phase-0-Testmod: verändert keinen Spielzustand. F8 bis F11 starten Steam-Tests.</summary>
public sealed class Mod : MelonMod
{
    // Objekte einer Szene werden teils erst nach dem Laden aktiv.
    private const float SceneProbeDelay = 3f;
    private const KeyCode SoloKey = KeyCode.F8;
    private const KeyCode LobbyTestKey = KeyCode.F9;
    private const KeyCode HostKey = KeyCode.F10;
    private const KeyCode GuestKey = KeyCode.F11;

    private readonly SteamProbe _steam = new();
    private LobbyTest _lobbyTest;
    private ConnectionTest _connectionTest;
    private float _sceneProbeAt = -1f;

    public override void OnInitializeMelon()
    {
        _lobbyTest = new LobbyTest(LoggerInstance);
        _connectionTest = new ConnectionTest(LoggerInstance);
        LoggerInstance.Msg($"Testmod geladen. Spiel {Application.version}, Unity {Application.unityVersion}");
        LoggerInstance.Msg($"{SoloKey} = Verbindung solo, {LobbyTestKey} = Lobby solo, {HostKey} = Host, {GuestKey} = Gast (Lobby-ID in Zwischenablage)");
    }

    public override void OnSceneWasLoaded(int buildIndex, string sceneName)
    {
        LoggerInstance.Msg($"Szene geladen: [{buildIndex}] {sceneName}");
        _sceneProbeAt = Time.realtimeSinceStartup + SceneProbeDelay;
    }

    public override void OnUpdate()
    {
        _steam.Update(LoggerInstance);

        if (Input.GetKeyDown(LobbyTestKey)) _lobbyTest.Start();
        if (Input.GetKeyDown(SoloKey)) _connectionTest.ToggleSolo();
        if (Input.GetKeyDown(HostKey)) _connectionTest.ToggleHost();
        if (Input.GetKeyDown(GuestKey)) _connectionTest.ToggleGuest();
        _lobbyTest.Update();
        _connectionTest.Update();

        if (_sceneProbeAt >= 0f && Time.realtimeSinceStartup >= _sceneProbeAt)
        {
            _sceneProbeAt = -1f;
            GameProbe.Log(LoggerInstance);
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
