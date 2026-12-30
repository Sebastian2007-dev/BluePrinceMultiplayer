using System;
using System.Collections.Generic;
using System.Text;
using Il2CppTMPro;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>Gespräch der Spieler unten links. Auch die Mod meldet sich hier, statt mit eigenen Fenstern.</summary>
internal sealed class Chat
{
    private const byte Kind = 100;
    private const int MaxLength = 160;
    private const int MaxBytes = MaxLength * 3;
    private const int Kept = 60, Shown = 6, ShownWhileTyping = 10;
    private const float FadeSeconds = 1f;
    private const float Size = 2.3f, Width = 62f, Gap = 0.7f, Bottom = 0.86f, TypingBottom = 0.9f;
    private static readonly Color Rule = new(0.93f, 0.95f, 0.97f, 0.45f), Shade = new(0.02f, 0.025f, 0.035f, 0.6f);

    private sealed class Entry { public string Name, Text; public Color Color; public float Seconds, SeenAt = -1f, Alpha, Top, Height; public string Plain; public int DrawnAt; }

    private readonly SteamSession _session;
    private readonly DaySync _day;
    private readonly LobbySync _lobby;
    private readonly List<Entry> _entries = new();
    private readonly StringBuilder _typed = new();
    private bool _inEstate, _justOpened, _wasLinked;
    private string _peer = "", _lastNotice = "", _lastDayNotice = "";
    private int _releaseKeyboard;

    /// <summary>Der Spieler tippt gerade. Dann gelten keine anderen Tasten der Mod.</summary>
    public bool IsTyping { get; private set; }

    public Chat(SteamSession session, DaySync day, LobbySync lobby)
    {
        _session = session;
        _day = day;
        _lobby = lobby;
        _session.GameMessageReceived += OnMessage;
        _session.LinkChanged += OnLinkChanged;
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        Close();
        _lastNotice = _lastDayNotice = "";
        if (!inEstate) _entries.Clear();
        else if (_session.IsLinked) Welcome();
    }

    private void Welcome() => Add($"You are playing with {_session.PeerName}. Press {ModSettings.ChatKeyName} to chat.", 10f);

    private void OnLinkChanged()
    {
        if (_session.IsLinked == _wasLinked) return;
        _wasLinked = _session.IsLinked;
        if (_wasLinked)
        {
            _peer = _session.PeerName;
            if (_inEstate) Welcome();
        }
        else
        {
            Close();
            if (_inEstate) Add($"{_peer} is no longer connected.");
        }
    }

    /// <summary>Meldung der Mod.</summary>
    public void Add(string text, float seconds = 7f) => Add(null, text, seconds, Rule);

    private void Add(string name, string text, float seconds, Color color)
    {
        // Dieselbe Meldung zweimal hintereinander rückt nur wieder nach vorn.
        if (name == null && _entries.Count > 0 && _entries[^1] is { Name: null } last && last.Text == text) _entries.RemoveAt(_entries.Count - 1);
        _entries.Add(new Entry { Name = name, Text = text, Seconds = seconds, Color = color });
        if (_entries.Count > Kept) _entries.RemoveAt(0);
    }

    /// <summary>Hinweise anderer Teile, jeder nur einmal, wenn er neu ist.</summary>
    public void Follow(string dayNotice, string notice)
    {
        if (_session.IsLinked) _peer = _session.PeerName; // auch nach einer Umbenennung
        if (dayNotice != _lastDayNotice)
        {
            _lastDayNotice = dayNotice;
            if (dayNotice.Length > 0) Add(dayNotice, 14f);
        }
        if (notice == _lastNotice) return;
        _lastNotice = notice;
        if (notice.Length > 0) Add(notice);
    }

    /// <param name="allowed">Nichts anderes nimmt gerade Tasten entgegen.</param>
    public void Update(bool allowed)
    {
        if (_releaseKeyboard > 0 && --_releaseKeyboard == 0) GameInput.Block(false);
        if (IsTyping)
        {
            if (_justOpened) { _justOpened = false; return; } // die Taste zum Öffnen gehört nicht in den Text
            if (Input.GetKeyDown(KeyCode.Escape)) { Close(); return; }
            var paste = Input.GetKeyDown(KeyCode.V) && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl));
            Type(paste ? (GUIUtility.systemCopyBuffer ?? "").Replace('\n', ' ').Replace('\r', ' ') : Input.inputString);
        }
        else if (allowed && _inEstate && _session.IsLinked && Input.GetKeyDown(ModSettings.ChatKey)) Open();
    }

    public void Open()
    {
        IsTyping = _justOpened = true;
        _releaseKeyboard = 0;
        _typed.Clear();
        GameInput.Block(true);
    }

    private void Close()
    {
        if (!IsTyping) return;
        IsTyping = false;
        _releaseKeyboard = 3; // sonst öffnet dasselbe Escape noch das Menü des Spiels
    }

    public void Type(string characters)
    {
        foreach (var c in characters)
        {
            if (c == '\b') { if (_typed.Length > 0) _typed.Length--; }
            else if (c is '\n' or '\r') { Submit(); return; }
            else if (_typed.Length < MaxLength && IsReadable(c)) _typed.Append(c);
        }
    }

    private void Submit()
    {
        var text = _typed.ToString().Trim();
        Close();
        if (text.Length == 0 || !_session.IsLinked) return;
        var bytes = Encoding.UTF8.GetBytes(text);
        var message = new byte[bytes.Length + 1];
        message[0] = Kind;
        bytes.CopyTo(message, 1);
        _session.SendGameMessage(message);
        Add(_lobby.OwnName, text, 10f, Hud.Player(!_session.IsRunningAsGuest));
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] != Kind || data.Length < 2 || data.Length > MaxBytes + 1 || _session.IsSolo) return;
        var text = new StringBuilder();
        foreach (var c in Encoding.UTF8.GetString(data, 1, data.Length - 1))
            if (IsReadable(c) && text.Length < MaxLength) text.Append(c);
        if (text.ToString().Trim() is { Length: > 0 } clean) Add(_session.PeerName, clean, 10f, Hud.Player(_session.IsRunningAsGuest));
    }

    /// <summary>Keine Steuerzeichen, keine umgedrehte Schreibrichtung, keine Bildzeichen, die der Schrift fehlen.</summary>
    private static bool IsReadable(char c) =>
        !char.IsControl(c) && !char.IsSurrogate(c) && c is not ('\u2028' or '\u2029' or '\uFEFF' or (>= '\u200B' and <= '\u200F') or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069'));

    // ---- Anzeige

    public void Draw(bool visible, bool onMap)
    {
        if (!_inEstate || !visible && !IsTyping) return;
        var now = Time.realtimeSinceStartup;
        float unit = Hud.Unit, left = unit * 3.4f, width = Mathf.Min(unit * Width, Screen.width * 0.42f), bottom = Screen.height * (IsTyping ? TypingBottom : Bottom), y = bottom;
        var shown = 0;
        // Erst messen, dann zeichnen: Der Schatten liegt als ein Stück hinter allen Zeilen.
        for (var i = _entries.Count - 1; i >= 0 && shown < (IsTyping ? ShownWhileTyping : Shown); i--)
        {
            var entry = _entries[i];
            if (entry.SeenAt < 0f) entry.SeenAt = now;
            entry.Alpha = IsTyping ? 1f : Mathf.Clamp01((entry.SeenAt + entry.Seconds - now) / FadeSeconds);
            if (entry.Alpha <= 0f) continue;
            entry.Plain = entry.Name == null ? Hud.Plain(entry.Text) : Hud.Plain(entry.Name) + ":  " + Hud.Plain(entry.Text);
            entry.Height = Hud.Measure(entry.Plain, Size, width).y;
            y -= entry.Height + unit * Gap;
            entry.Top = y;
            entry.DrawnAt = Time.frameCount;
            shown++;
        }
        if (IsTyping) DrawFrame(left, y, width, bottom);
        foreach (var entry in _entries)
        {
            if (entry.DrawnAt != Time.frameCount) continue;
            if (!IsTyping)
            {
                if (onMap) Hud.Box(new Rect(left - unit * 1.2f, entry.Top - unit * Gap / 2f, width + unit * 1.2f, entry.Height + unit * Gap), Hud.Fade(Shade, entry.Alpha)); // auf der Karte liefen sonst die Linien durch die Schrift
                Hud.Box(new Rect(left - unit * 1.2f, entry.Top, Hud.Thin, entry.Height), Hud.Fade(entry.Color, entry.Alpha));
            }
            var text = entry.Name == null ? entry.Plain : $"<color=#{Tint(entry.Color, entry.Alpha)}>{Hud.Plain(entry.Name)}:</color>  {Hud.Plain(entry.Text)}";
            Hud.Text(new Rect(left, entry.Top, width, entry.Height), text, Size, Hud.Fade(entry.Name == null ? Hud.Soft : Hud.White, entry.Alpha), shadow: entry.Plain);
        }
        if (IsTyping) DrawInput(left, bottom + unit * 1.3f, width);
    }

    private static string Tint(Color color, float alpha)
    {
        static string Part(float value) => ((int)(Mathf.Clamp01(value) * 255f)).ToString("X2");
        return Part(color.r) + Part(color.g) + Part(color.b) + Part(alpha);
    }

    /// <summary>Beim Tippen: ein feiner Rahmen um das ganze Gespräch, die Eingabe durch eine Linie abgesetzt.</summary>
    private void DrawFrame(float left, float top, float width, float bottom)
    {
        float unit = Hud.Unit, gap = unit * 1.6f;
        Hud.Panel(new Rect(left - gap, top - gap, width + gap * 2f, bottom + InputHeight(width) + unit * 2.4f + gap - top));
        Hud.Box(new Rect(left - gap + unit * 0.9f, bottom + unit * 0.5f, width + gap * 2f - unit * 1.8f, Hud.Thin), Rule);
    }

    private string Typed => _typed.Length > 0 ? Hud.Plain(_typed.ToString()) : "";
    private float InputHeight(float width) => Mathf.Max(Hud.Measure("X", Size).y, Hud.Measure(Typed + "_", Size, width).y);

    private void DrawInput(float left, float top, float width)
    {
        var caret = Time.unscaledTime % 1f < 0.5f ? "_" : " ";
        var height = InputHeight(width);
        if (_typed.Length == 0) Hud.Text(new Rect(left, top, width, height), caret + "  Say something ...", Size, Hud.Fade(Hud.Soft, 0.55f));
        else Hud.Text(new Rect(left, top, width, height), Typed + caret, Size, Hud.White);
        Hud.Text(new Rect(left, top, width, height), "Enter  Send     Esc  Close", 1.5f, Hud.Fade(Hud.Soft, _typed.Length < 30 ? 0.8f : 0f), Il2CppTMPro.TextAlignmentOptions.Right);
    }

#if DEV
    public void Say(string text) { Open(); Type(text + "\n"); }
#endif
}
