using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>Regel "geteilte Schritte": teilt zu Tagesbeginn die normale Schrittzahl zwischen den Spielern auf.</summary>
internal sealed class StepShare
{
    private const string StepsObject = "__SYSTEM/HUD/Steps";
    private const float SettleTime = 1f; // Boni des Morgens abwarten
    private const float GiveUpAfter = 20f;

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly DaySync _day;
    private readonly LobbySync _lobby;
    private bool _inEstate, _done;
    private float _runningSince;

    public StepShare(SteamSession session, DaySync day, LobbySync lobby, MelonLogger.Instance log)
    {
        _session = session;
        _day = day;
        _lobby = lobby;
        _log = log;
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _done = false;
        _runningSince = 0f;
    }

    public void Update()
    {
        if (!_inEstate || _done || !RoomBuilder.IsDayRunning) return;
        var now = Time.realtimeSinceStartup;
        if (_runningSince == 0f)
        {
            _runningSince = now;
            // Wer den Tag allein beginnt, behält alle Schritte, auch wenn später jemand dazukommt.
            _done = !_session.IsLinked || _day.Day == 0 || !_lobby.Rules.SharedSteps;
            return;
        }
        if (now < _runningSince + SettleTime) return;
        if (now > _runningSince + GiveUpAfter)
        {
            _done = true;
            _log.Unusual("Schritte nicht aufgeteilt: Der Zähler ist nicht bereit.");
            return;
        }

        var steps = Fsms.Find(StepsObject);
        // Nur in diesen Zuständen nimmt der Zähler Änderungen an.
        if (steps == null || steps.ActiveStateName is not ("State 1" or "State 5")) return;
        var change = steps.FsmVariables.GetFsmInt("Adjustment Amount");
        if (change.Value != 0) return;
        _done = true;
        var total = steps.FsmVariables.GetFsmInt("STEPS").Value;
        var own = Share(total, _day.Day, !_session.IsRunningAsGuest);
        change.Value = own - total;
        steps.SendEvent("Update");
        _log.Detail($"Schritte aufgeteilt: {own} von {total}, Zähler steht auf {steps.FsmVariables.GetFsmInt("STEPS").Value}");
    }

    /// <summary>Beide rechnen für sich und kommen zusammen auf die volle Zahl. Der übrige Schritt wechselt mit der Tagesnummer.</summary>
    public static int Share(int total, int day, bool host) => total / 2 + (total % 2 != 0 && (day % 2 == 0) == host ? 1 : 0);
}
