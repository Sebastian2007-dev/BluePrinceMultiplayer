using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>Vorläufige Entwickler-Oberfläche im Hauptmenü. Bewusst schlicht, damit auch neue Tester zurechtkommen.</summary>
internal sealed class MainMenuWindow
{
    private const float Width = 480f;
    private const float Pad = 22f;
    private const float ButtonHeight = 46f;
    private const float Gap = 10f;
    private const float Margin = 24f;
    private const float ReferenceHeight = 1080f;
    private const float ClipboardInterval = 0.5f;

    private static readonly Color Panel = new(0.05f, 0.09f, 0.16f, 0.96f);
    private static readonly Color Primary = new(0.16f, 0.42f, 0.72f, 1f);
    private static readonly Color Secondary = new(0.15f, 0.21f, 0.31f, 1f);
    private static readonly Color Good = new(0.45f, 0.87f, 0.55f, 1f);
    private static readonly Color Bad = new(1f, 0.56f, 0.5f, 1f);
    private static readonly Color Text = new(0.93f, 0.95f, 0.98f, 1f);
    private static readonly Color Muted = new(0.66f, 0.73f, 0.82f, 1f);

    private readonly SteamSession _session;
    private readonly LobbyTest _lobby;

    private GUIStyle _title, _text, _small, _button;
    private float _height = 300f;
    private float _y;
    private bool _developer;
    private ulong _clipboardLobby;
    private float _nextClipboardCheck;
    private string _copied = "";

    public MainMenuWindow(SteamSession connection, LobbyTest lobby)
    {
        _session = connection;
        _lobby = lobby;
    }

    public bool Visible { get; set; } = true;

    private static float Scale => Mathf.Max(0.6f, Screen.height / ReferenceHeight);

    private string _notice = "";

    public void Draw(bool steamReady, string notice)
    {
        _notice = notice;
        if (!Visible) return;
        EnsureStyles();

        var oldMatrix = GUI.matrix;
        var oldColor = GUI.color;
        try
        {
            GUI.matrix = Matrix4x4.Scale(new Vector3(Scale, Scale, 1f));
            var x = Screen.width / Scale - Width - Margin;
            Fill(new Rect(x, Margin, Width, _height), Panel);
            _y = Margin + Pad;

            Line(x, "Blue Prince Multiplayer", _title, Text);
            Line(x, "Testversion " + ModInfo.Version + ". Ihr spielt gemeinsam im Haus des Hosts. Der Host sollte seinen Spielstand vorher sichern.", _small, Muted);
            _y += Gap;

            if (!steamReady) Line(x, "Warte auf Steam ...", _text, Text);
            else if (_session.IsRunning || _session.Status.Length > 0) DrawSession(x);
            else DrawStart(x);

            _y += Gap;
            if (steamReady && !_session.IsRunning) DrawDeveloper(x);
            Line(x, "F8 blendet dieses Fenster ein und aus.", _small, Muted);
            // Höhe folgt dem Inhalt; wirkt ab dem nächsten Zeichnen.
            _height = _y + Pad - Margin;
            DrawCursor(new Rect(x, Margin, Width, _height));
        }
        finally
        {
            GUI.matrix = oldMatrix;
            GUI.color = oldColor;
        }
    }

    private void DrawStart(float x)
    {
        Line(x, "Hast du eine Einladung bekommen?", _text, Text);
        Line(x, "Nimm sie in Steam an, dann verbindet sich das Spiel von selbst. " +
                "Oder kopiere die Lobby-ID, die du bekommen hast.", _small, Muted);

        CheckClipboard();
        if (_clipboardLobby != 0)
        {
            if (Button(x, "Beitreten", Primary)) _session.StartGuest(_clipboardLobby);
        }
        else
        {
            Button(x, "Beitreten (erst Lobby-ID kopieren)", Secondary, false);
        }

        _y += Gap;
        Line(x, "Willst du jemanden einladen?", _text, Text);
        if (Button(x, "Lobby erstellen", Primary)) _session.StartHost();
    }

    private void DrawSession(float x)
    {
        var color = _session.Success switch { true => Good, false => Bad, _ => Text };
        Line(x, _session.Status, _text, color);
        if (_notice.Length > 0) Line(x, _notice, _text, color);

        if (_session.IsRunning && !_session.IsHost && !_session.IsLinked)
        {
            Fill(new Rect(x + Pad, _y, Width - 2 * Pad, 10f), Secondary);
            Fill(new Rect(x + Pad, _y, (Width - 2 * Pad) * Mathf.Clamp01(_session.Progress), 10f), Primary);
            _y += 10f + Gap;
        }

        if (_session.IsHost && _session.LobbyId != 0)
        {
            if (Button(x, "Freund über Steam einladen", Primary)) _session.InviteFriend();
            var id = _session.LobbyId.ToString();
            if (Button(x, _copied == id ? "Lobby-ID kopiert" : "Lobby-ID kopieren", Secondary)) Copy(id);
        }

        var report = _session.Report;
        if (report.Length > 0 && Button(x, _copied == report ? "Ergebnis kopiert" : "Ergebnis kopieren", Secondary)) Copy(report);

        if (_session.IsRunning)
        {
            if (Button(x, _session.IsHost ? "Lobby schließen" : _session.IsLinked ? "Verbindung trennen" : "Abbrechen", Secondary)) _session.Stop("durch Benutzer");
        }
        else if (Button(x, "Zurück", Primary))
        {
            _session.Reset();
        }
    }

    private void DrawDeveloper(float x)
    {
        if (Button(x, _developer ? "Entwickler-Tests ausblenden" : "Entwickler-Tests", Secondary)) _developer = !_developer;
        if (!_developer) return;

        if (Button(x, "Allein testen (Echo)", Secondary)) _session.StartSolo();
        if (Button(x, _lobby.IsRunning ? "Lobby-Test läuft ..." : "Lobby allein testen", Secondary, !_lobby.IsRunning)) _lobby.Start();
        if (_lobby.Summary.Length > 0) Line(x, "Letzter Lobby-Test: " + _lobby.Summary, _small, Muted);
    }

    private void CheckClipboard()
    {
        if (Time.realtimeSinceStartup < _nextClipboardCheck) return;
        _nextClipboardCheck = Time.realtimeSinceStartup + ClipboardInterval;
        _clipboardLobby = SteamSession.TryParseLobbyId(GUIUtility.systemCopyBuffer, out var id) ? id : 0;
    }

    private void Copy(string text)
    {
        GUIUtility.systemCopyBuffer = text;
        _copied = text;
    }

    private void Line(float x, string text, GUIStyle style, Color color)
    {
        var width = Width - 2 * Pad;
        var height = style.CalcHeight(new GUIContent(text), width);
        GUI.color = color;
        GUI.Label(new Rect(x + Pad, _y, width, height), text, style);
        _y += height + Gap * 0.6f;
    }

    private bool Button(float x, string text, Color color, bool enabled = true)
    {
        var rect = new Rect(x + Pad, _y, Width - 2 * Pad, ButtonHeight);
        _y += ButtonHeight + Gap;

        var hover = enabled && rect.Contains(Event.current.mousePosition);
        Fill(rect, hover ? Color.Lerp(color, Color.white, 0.15f) : color);
        GUI.color = enabled ? Text : Muted;
        if (enabled) return GUI.Button(rect, text, _button);
        GUI.Label(rect, text, _button);
        return false;
    }

    /// <summary>Der Mauszeiger des Spiels liegt hinter IMGUI und wäre über dem Fenster unsichtbar.</summary>
    private static void DrawCursor(Rect window)
    {
        var mouse = Event.current.mousePosition;
        if (Event.current.type != EventType.Repaint || !window.Contains(mouse)) return;

        const int size = 18;
        for (var i = 0; i < size; i++)
        {
            var width = i * 0.7f;
            Fill(new Rect(mouse.x - 1f, mouse.y + i, width + 3f, 1f), Color.black);
            if (i > 0 && i < size - 1) Fill(new Rect(mouse.x, mouse.y + i, width + 1f, 1f), Color.white);
        }
    }

    private static void Fill(Rect rect, Color color)
    {
        GUI.color = color;
        GUI.DrawTexture(rect, Texture2D.whiteTexture);
    }

    private void EnsureStyles()
    {
        if (_title != null) return;
        // Farben kommen über GUI.color, die Stile selbst bleiben weiß.
        _title = MakeStyle(28, TextAnchor.UpperLeft);
        _text = MakeStyle(20, TextAnchor.UpperLeft);
        _small = MakeStyle(16, TextAnchor.UpperLeft);
        _button = MakeStyle(19, TextAnchor.MiddleCenter);
    }

    private static GUIStyle MakeStyle(int size, TextAnchor anchor)
    {
        var style = new GUIStyle(GUI.skin.label) { fontSize = size, alignment = anchor, wordWrap = true };
        style.normal.textColor = Color.white;
        return style;
    }
}
