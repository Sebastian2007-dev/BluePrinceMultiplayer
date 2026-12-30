using System;
using Il2Cpp;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>Prüft, welche für den Multiplayer relevanten Spielobjekte in der aktuellen Szene existieren.</summary>
internal static class GameProbe
{
    // Objektnamen aus einem Variablen-Dump von Spielversion 1.1.10.29. Find sieht nur aktive Objekte.
    private static readonly string[] FsmObjects =
    {
        "Global Manager",
        "Global Persitent Manager", // Schreibfehler stammt aus dem Spiel
        "DAY",
        "DAY/SAVE SYSTEM",
    };

    private const string PlayerObject = "FPS Home/FPSController - Prince";

    public static void Log(MelonLogger.Instance log)
    {
        try
        {
            foreach (var path in FsmObjects)
            {
                var go = GameObject.Find(path);
                if (go == null)
                {
                    log.Detail($"  {path}: nicht aktiv");
                    continue;
                }

                var fsm = go.GetComponent<PlayMakerFSM>();
                log.Detail(fsm == null
                    ? $"  {path}: ohne FSM"
                    : $"  {path}: FSM '{fsm.FsmName}', Zustand '{fsm.ActiveStateName}'");
            }

            var player = GameObject.Find(PlayerObject);
            log.Detail(player == null
                ? "  Spieler: nicht aktiv"
                : $"  Spieler: Position {player.transform.position.ToString()}");

            var draft = UnityEngine.Object.FindObjectOfType<RoomDraftHelper>();
            log.Detail($"  RoomDraftHelper: {(draft == null ? "nicht aktiv" : "gefunden")}");
        }
        catch (Exception e)
        {
            log.Fault($"Spielobjekte konnten nicht gelesen werden: {e}");
        }
    }
}
