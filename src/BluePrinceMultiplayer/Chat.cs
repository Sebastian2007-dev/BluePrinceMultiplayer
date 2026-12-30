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
    private const int Kept = 60, ShownWhileTyping = 9;
    private const float FadeSeconds = 1f;
    private const float Size = 2.1f, Width = 62f, Bottom = 0.7f; // darunter zeigt das Spiel Gegenstände und Tasten
    private static readonly Color Muted = new(0.8f, 0.86f, 0.95f, 1f), Backdrop = new(0.03f, 0.11f, 0.23f, 0.72f);

    private sealed class Entry { public string Name, Text; public float Seconds, SeenAt = -1f; }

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
    public void Add(string text, float seconds = 7f) => Add(null, text, seconds);

    private void Add(string name, string text, float seconds)
    {
        // Dieselbe Meldung zweimal hintereinander rückt nur wieder nach vorn.
        if (name == null && _entries.Count > 0 && _entries[^1] is { Name: null } last && last.Text == text) _entries.RemoveAt(_entries.Count - 1);
        _entries.Add(new Entry { Name = name, Text = text, Seconds = seconds });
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
        if (_releaseKeyboard > 0 && --_releaseKeyboard == 0) GameInput.BlockKeyboard(false);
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
        GameInput.BlockKeyboard(true);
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
        Add(_lobby.OwnName, text, 10f);
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] != Kind || data.Length < 2 || data.Length > MaxBytes + 1 || _session.IsSolo) return;
        var text = new StringBuilder();
        foreach (var c in Encoding.UTF8.GetString(data, 1, data.Length - 1))
            if (IsReadable(c) && text.Length < MaxLength) text.Append(c);
        if (text.ToString().Trim() is { Length: > 0 } clean) Add(_session.PeerName, clean, 10f);
    }

    /// <summary>Keine Steuerzeichen, keine umgedrehte Schreibrichtung, keine Bildzeichen, die der Schrift fehlen.</summary>
    private static bool IsReadable(char c) =>
        !char.IsControl(c) && !char.IsSurrogate(c) && c is not ('\u2028' or '\u2029' or '\uFEFF' or (>= '\u200B' and <= '\u200F') or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069'));

    // ---- Anzeige

    public void Draw(bool visible, bool onMap)
    {
        if (!_inEstate || !visible && !IsTyping) return;
        var now = Time.realtimeSinceStartup;
        float unit = Hud.Unit, left = unit * 2.4f, width = Mathf.Min(unit * Width, Screen.width * 0.42f), y = Screen.height * Bottom;
        var shown = 0;
        for (var i = _entries.Count - 1; i >= 0 && shown < ShownWhileTyping; i--)
        {
            var entry = _entries[i];
            if (entry.SeenAt < 0f) entry.SeenAt = now;
            var alpha = IsTyping ? 1f : Mathf.Clamp01((entry.SeenAt + entry.Seconds - now) / FadeSeconds);
            if (alpha <= 0f) continue;
            var text = entry.Name == null ? Hud.Plain(entry.Text) : $"<color=#{Tint(alpha)}>{Hud.Plain(entry.Name)}:</color>  {Hud.Plain(entry.Text)}";
            var plain = entry.Name == null ? text : Hud.Plain(entry.Name) + ":  " + Hud.Plain(entry.Text);
            var height = Hud.Measure(plain, Size, width).y;
            y -= height + unit * 0.5f;
            // Auf der Karte liefen sonst die Linien durch die Schrift.
            if (IsTyping || onMap) Hud.Box(new Rect(left - unit * 1.1f, y - unit * 0.25f, width + unit * 1.1f, height + unit * 0.5f), Hud.Fade(Backdrop, alpha));
            Hud.Text(new Rect(left, y, width, height), text, Size, Hud.Fade(entry.Name == null ? Muted : Hud.White, alpha), shadow: plain);
            shown++;
        }
        if (IsTyping) DrawInput(left, Screen.height * Bottom + unit * 0.6f, width);
    }

    private static string Tint(float alpha)
    {
        static string Part(float value) => ((int)(Mathf.Clamp01(value) * 255f)).ToString("X2");
        return Part(Hud.Blue.r) + Part(Hud.Blue.g) + Part(Hud.Blue.b) + Part(alpha);
    }

    private void DrawInput(float left, float top, float width)
    {
        float unit = Hud.Unit, gap = unit * 1.1f;
        var caret = Time.unscaledTime % 1f < 0.5f ? "_" : " ";
        var text = _typed.Length > 0 ? Hud.Plain(_typed.ToString()) : "";
        var height = Mathf.Max(Hud.Measure("X", Size).y, Hud.Measure(text + "_", Size, width - gap * 2f).y);
        Hud.Panel(new Rect(left - gap, top, width + gap, height + gap * 1.6f));
        Hud.Text(new Rect(left, top + gap * 0.8f, width - gap * 2f, height), text + caret, Size, Hud.White);
        Hud.Text(new Rect(left, top + height + gap * 2f, width, unit * 3f), "Enter  Send        Esc  Close", 1.6f, Muted);
    }

#if DEV
    public void Say(string text) { Open(); Type(text + "\n"); }
#endif
}
