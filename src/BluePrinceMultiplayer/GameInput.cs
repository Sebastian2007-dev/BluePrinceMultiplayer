using System;
using Il2CppRewired;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>Tasten und Knöpfe so, wie das Spiel sie belegt hat.</summary>
internal static class GameInput
{
    private static bool _blocked;

    /// <summary>Die Taste, mit der das Spiel Dinge benutzt: Mausklick oder Knopf am Controller.</summary>
    public static bool Clicked => Input.GetMouseButtonDown(0) || Down("interact");

    public static bool Down(string action)
    {
        try { return ReInput.isReady && ReInput.players.GetPlayer(0).GetButtonDown(action); }
        catch (Exception) { return false; } // die Belegung kennt die Aktion nicht
    }

    /// <summary>Solange getippt wird, hört das Spiel weder auf die Tastatur noch auf die Maus.</summary>
    public static void Block(bool block)
    {
        if (_blocked == block || !ReInput.isReady) return;
        _blocked = block;
        ReInput.controllers.Keyboard.enabled = !block;
        ReInput.controllers.Mouse.enabled = !block;
    }
}
