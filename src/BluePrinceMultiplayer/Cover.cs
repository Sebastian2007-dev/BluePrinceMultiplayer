using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>Schwarzer Ladebildschirm mit einer Zeile Text. Nur in OnGUI aufrufen.</summary>
internal static class Cover
{
    private static GUIStyle _style;

    public static void Draw(string text)
    {
        if (Event.current.type != EventType.Repaint) return;
        var old = GUI.color;
        GUI.color = Color.black;
        GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
        GUI.color = Color.white;
        _style ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, wordWrap = false };
        _style.normal.textColor = Color.white;
        _style.fontSize = Mathf.RoundToInt(Screen.height * 0.03f);
        var dots = new string('.', 1 + (int)(Time.realtimeSinceStartup * 2f) % 3);
        var width = _style.CalcSize(new GUIContent(text)).x;
        _style.alignment = TextAnchor.MiddleLeft; // der Text bleibt stehen, nur die Punkte laufen
        GUI.Label(new Rect((Screen.width - width) / 2f, 0f, Screen.width, Screen.height), text + " " + dots, _style);
        GUI.color = old;
    }
}
