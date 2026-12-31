using System;
using System.Reflection;
using HarmonyLib;
using Il2Cpp;
using Il2CppHutongGames.PlayMaker;
using Il2CppHutongGames.PlayMaker.Actions;
using MelonLoader;

namespace BluePrinceMultiplayer;

/// <summary>Kleine Fehler des Spiels selbst, die sonst als rote Meldungen in der Konsole landen.</summary>
internal static class GameFixes
{
    public static void Apply(HarmonyLib.Harmony harmony, MelonLogger.Instance log)
    {
        try
        {
            harmony.Patch(AccessTools.Method(typeof(GetSubstring), nameof(GetSubstring.OnEnter)),
                prefix: new HarmonyMethod(typeof(GameFixes).GetMethod(nameof(OnSubstring), BindingFlags.NonPublic | BindingFlags.Static)));
        }
        catch (Exception e) { log.Unusual($"Korrektur nicht möglich: {e.Message}"); }
        try
        {
            harmony.Patch(AccessTools.Method(typeof(RoomDraftHelper), nameof(RoomDraftHelper.IsSlotABDeadEnd)),
                finalizer: new HarmonyMethod(typeof(GameFixes).GetMethod(nameof(AfterDeadEnd), BindingFlags.NonPublic | BindingFlags.Static)));
        }
        catch (Exception e) { log.Unusual($"Korrektur nicht möglich: {e.Message}"); }
        try
        {
            harmony.Patch(AccessTools.Method(typeof(ArrayListIntersect), nameof(ArrayListIntersect.OnEnter)),
                finalizer: new HarmonyMethod(typeof(GameFixes).GetMethod(nameof(AfterIntersect), BindingFlags.NonPublic | BindingFlags.Static)));
        }
        catch (Exception e) { log.Unusual($"Korrektur nicht möglich: {e.Message}"); }
    }

    private static bool _again;

    /// <summary>Stellt das Spiel zwei Räume zugleich auf, vergleicht es Listen, die sich gerade ändern, und der Raum bliebe ohne Gegenstände. Noch einmal hilft.</summary>
    private static Exception AfterIntersect(Exception __exception, ArrayListIntersect __instance)
    {
        if (__exception == null) return null;
        if (_again) return null;
        _again = true;
        try { __instance.OnEnter(); }
        catch (Exception) { }
        finally { _again = false; }
        if (!__instance.Finished) __instance.Finish();
        return null;
    }

    /// <summary>Beim Ziehen von Garage oder Utility Closet fragt das Spiel nach den ersten zwei Räumen, auch wenn es sie noch nicht gibt.</summary>
    private static Exception AfterDeadEnd(Exception __exception, ref bool __result)
    {
        if (__exception != null) __result = false;
        return null;
    }

    /// <summary>
    /// Nach der letzten Dartscheibe schneidet das Spiel ein Stück aus einem leeren Text und bricht mit einer Ausnahme ab.
    /// Mit dem Stück, das es gibt, erkennt es selbst, dass keine Scheibe mehr kommt.
    /// </summary>
    private static bool OnSubstring(GetSubstring __instance)
    {
        try
        {
            var text = __instance.stringVariable?.Value ?? "";
            int start = __instance.startIndex?.Value ?? 0, length = __instance.length?.Value ?? 0;
            if (start >= 0 && length >= 0 && start + length <= text.Length || __instance.storeResult == null) return true;
            start = Math.Clamp(start, 0, text.Length);
            __instance.storeResult.Value = text.Substring(start, Math.Clamp(length, 0, text.Length - start));
            __instance.Finish();
            return false;
        }
        catch (Exception) { return true; }
    }
}
