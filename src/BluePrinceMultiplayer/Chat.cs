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
    private bool _inEstate, _justOpened;
    private string _lastNotice = "", _lastDayNotice = "";
    private int _releaseKeyboard;

    /// <summary>Zeilen, die mit / beginnen, gehen hierhin statt an die Mitspieler.</summary>
    public Action<string> Command { private get; set; }

    /// <summary>Liefert zu einer angefangenen Befehlszeile die möglichen ganzen Zeilen.</summary>
    public Func<string, List<string>> Suggest { private get; set; }

    private readonly List<string> _commands = new(); // frühere, neueste am Ende
    private int _commandAt;
    private List<string> _offers = new(), _cycled;
    private string _offeredFor;
    private int _cycle;

    /// <summary>Der Spieler tippt gerade. Dann gelten keine anderen Tasten der Mod.</summary>
    public bool IsTyping { get; private set; }

    public Chat(SteamSession session, DaySync day, LobbySync lobby)
    {
        _session = session;
        _day = day;
        _lobby = lobby;
        _session.GameMessageReceived += OnMessage;
        _session.Named += slot =>
        {
            if (!_inEstate) return;
            if (_session.IsRunningAsGuest && !_session.Others[^1].IsNamed) return; // selbst eben erst dazugekommen, die übrigen Namen folgen noch
            if (_session.IsRunningAsGuest && slot == 0 || _session.Others.Count == 1) Welcome();
            else Add($"{_session.NameOf(slot)} joined the game.");
        };
        _session.Left += player =>
        {
            if (!_session.IsLinked) Close();
            if (_inEstate) Add($"{player.Name} is no longer connected.");
        };
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        Close();
        _lastNotice = _lastDayNotice = "";
        if (!inEstate) _entries.Clear();
        else if (_session.IsLinked) Welcome();
    }

    private void Welcome() => Add($"You are playing with {_session.Names}. Press {ModSettings.ChatKeyName} to chat.", 10f);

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
            if (Input.GetKeyDown(KeyCode.Tab)) { Complete(); return; }
            if (Input.GetKeyDown(KeyCode.UpArrow)) { Recall(-1); return; }
            if (Input.GetKeyDown(KeyCode.DownArrow)) { Recall(1); return; }
            var paste = Input.GetKeyDown(KeyCode.V) && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl));
            Type(paste ? (GUIUtility.systemCopyBuffer ?? "").Replace('\n', ' ').Replace('\r', ' ') : Input.inputString);
        }
        else if (allowed && _inEstate) // auch allein, für die Befehle
        {
            if (Input.GetKeyDown(ModSettings.ChatKey)) Open();
            else if (Input.inputString.Contains('/')) { Open(); _typed.Append('/'); }
        }
    }

    public void Open()
    {
        IsTyping = _justOpened = true;
        _releaseKeyboard = 0;
        _typed.Clear();
        _commandAt = _commands.Count;
        _cycled = null;
        GameInput.Block(true);
    }

    private void Close()
    {
        if (!IsTyping) return;
        IsTyping = false;
        _releaseKeyboard = 3; // sonst öffnet dasselbe Escape noch das Menü des Spiels
    }

    private void Replace(string text)
    {
        _typed.Clear();
        _typed.Append(text.Length > MaxLength ? text[..MaxLength] : text);
    }

    /// <summary>Tab ergänzt die Zeile; noch einmal Tab nimmt den nächsten Vorschlag.</summary>
    private void Complete()
    {
        if (_cycled == null)
        {
            if (Offers().Count == 0) return;
            _cycled = _offers;
            _cycle = -1;
        }
        _cycle = (_cycle + 1) % _cycled.Count;
        var only = _cycled.Count == 1;
        Replace(_cycled[_cycle]);
        if (only) _cycled = null;
    }

    private List<string> Offers()
    {
        var text = _typed.ToString();
        if (text == _offeredFor) return _offers;
        _offeredFor = text;
        _offers = text.StartsWith('/') && Suggest != null ? Suggest(text) : new();
        return _offers;
    }

    private void Recall(int step)
    {
        if (_commands.Count == 0) return;
        _commandAt = Mathf.Clamp(_commandAt + step, 0, _commands.Count);
        _cycled = null;
        Replace(_commandAt == _commands.Count ? "" : _commands[_commandAt]);
    }

    public void Type(string characters)
    {
        if (characters.Length > 0) _cycled = null;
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
        if (text.Length == 0) return;
        if (text[0] == '/' && Command != null)
        {
            _commands.Remove(text);
            _commands.Add(text);
            if (_commands.Count > Kept) _commands.RemoveAt(0);
            Command(text);
            return;
        }
        if (!_session.IsLinked) { Add("Nobody is connected to read this. Commands start with /, for example /help."); return; }
        var bytes = Encoding.UTF8.GetBytes(text);
        var message = new byte[bytes.Length + 1];
        message[0] = Kind;
        bytes.CopyTo(message, 1);
        _session.SendGameMessage(message);
        Add(_lobby.OwnName, text, 10f, Hud.Player(_session.OwnSlot));
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] != Kind || data.Length < 2 || data.Length > MaxBytes + 1 || _session.IsSolo) return;
        if (Clean(Encoding.UTF8.GetString(data, 1, data.Length - 1), MaxLength) is { Length: > 0 } clean) Add(_session.SenderName, clean, 10f, Hud.Player(_session.Sender));
    }

    /// <summary>Was von den Mitspielern kommt, ohne unlesbare Zeichen und nicht länger als erlaubt.</summary>
    public static string Clean(string received, int length)
    {
        var text = new StringBuilder();
        foreach (var c in received)
            if (IsReadable(c) && text.Length < length) text.Append(c);
        return text.ToString().Trim();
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
        Hud.Panel(new Rect(left - gap, top - gap, width + gap * 2f, bottom + InputHeight(width) + OfferHeight(width) + unit * 2.4f + gap - top));
        Hud.Box(new Rect(left - gap + unit * 0.9f, bottom + unit * 0.5f, width + gap * 2f - unit * 1.8f, Hud.Thin), Rule);
    }

    private string Typed => _typed.Length > 0 ? Hud.Plain(_typed.ToString()) : "";
    private float InputHeight(float width) => Mathf.Max(Hud.Measure("X", Size).y, Hud.Measure(Typed + "_", Size, width).y);

    private const float OfferSize = 1.7f;

    /// <summary>Die nächsten Vorschläge unter der Eingabe, ohne den Teil, der schon dasteht.</summary>
    private string OfferText()
    {
        if (_typed.Length == 0 || _typed[0] != '/') return "";
        var text = new StringBuilder();
        var list = _cycled ?? Offers();
        var typed = _typed.ToString();
        var known = _cycled == null ? typed[..(typed.LastIndexOf(' ') + 1)] : "";
        for (var i = 0; i < list.Count && i < 6; i++)
        {
            var offer = list[(Mathf.Max(_cycled == null ? 0 : _cycle, 0) + i) % list.Count];
            var from = known.Length > 0 && offer.StartsWith(known, StringComparison.OrdinalIgnoreCase) ? known.Length : offer.TrimEnd().IndexOf(' ') + 1;
            text.Append(i == 0 ? "Tab   " : ",  ").Append(offer[from..].TrimEnd());
        }
        if (list.Count > 6) text.Append(" ...");
        return Hud.Plain(text.ToString());
    }

    private float OfferHeight(float width) => OfferText() is { Length: > 0 } text ? Hud.Measure(text, OfferSize, width).y + Hud.Unit * 0.6f : 0f;

    private void DrawInput(float left, float top, float width)
    {
        if (OfferText() is { Length: > 0 } offers)
            Hud.Text(new Rect(left, top + InputHeight(width) + Hud.Unit * 0.6f, width, OfferHeight(width)), offers, OfferSize, Hud.Fade(Hud.Soft, 0.75f));
        var caret = Time.unscaledTime % 1f < 0.5f ? "_" : " ";
        var height = InputHeight(width);
        if (_typed.Length == 0) Hud.Text(new Rect(left, top, width, height), caret + (_session.IsLinked ? "  Say something ..." : "  Type a command, /help shows them all"), Size, Hud.Fade(Hud.Soft, 0.55f));
        else Hud.Text(new Rect(left, top, width, height), Typed + caret, Size, Hud.White);
        Hud.Text(new Rect(left, top, width, height), "Enter  Send     Esc  Close", 1.5f, Hud.Fade(Hud.Soft, _typed.Length < 30 ? 0.8f : 0f), Il2CppTMPro.TextAlignmentOptions.Right);
    }

#if DEV
    public void Say(string text) { Open(); Type(text + "\n"); }
#endif
}
