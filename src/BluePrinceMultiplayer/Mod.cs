using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(BluePrinceMultiplayer.Mod), "Blue Prince Multiplayer", "0.0.1", "Sebastian2007-dev")]
[assembly: MelonGame("Dogubomb", "BLUE PRINCE")]

namespace BluePrinceMultiplayer;

/// <summary>Phase-0-Testmod: liest und loggt nur, verändert keinen Spielzustand.</summary>
public sealed class Mod : MelonMod
{
    // Objekte einer Szene werden teils erst nach dem Laden aktiv.
    private const float SceneProbeDelay = 3f;

    private readonly SteamProbe _steam = new();
    private float _sceneProbeAt = -1f;

    public override void OnInitializeMelon()
    {
        LoggerInstance.Msg($"Testmod geladen (nur lesend). Spiel {Application.version}, Unity {Application.unityVersion}");
    }

    public override void OnSceneWasLoaded(int buildIndex, string sceneName)
    {
        LoggerInstance.Msg($"Szene geladen: [{buildIndex}] {sceneName}");
        _sceneProbeAt = Time.realtimeSinceStartup + SceneProbeDelay;
    }

    public override void OnUpdate()
    {
        _steam.Update(LoggerInstance);

        if (_sceneProbeAt >= 0f && Time.realtimeSinceStartup >= _sceneProbeAt)
        {
            _sceneProbeAt = -1f;
            GameProbe.Log(LoggerInstance);
        }
    }

    public override void OnDeinitializeMelon()
    {
        LoggerInstance.Msg("Testmod beendet.");
    }
}
