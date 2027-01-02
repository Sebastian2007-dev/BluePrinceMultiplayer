using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using BluePrinceMultiplayer.Voice;
using Il2CppSteamworks;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Voice-Chat mit den Mitspielern. Entscheidet, wann das Mikrofon bereit ist und wie die Stimmen der anderen klingen.
/// Aufnehmen, Packen und Abspielen erledigt <see cref="VoiceEngine"/> neben dem Spiel her. Gespeichert wird nichts.
/// </summary>
internal sealed class VoiceChat
{
    private const byte Kind = 101; // ob man mithört
    private const float MouthHeight = 1.55f;
    private const float LogInterval = 60f;
    private const string FilterHash = "30C90398DCB482280C3852111485567864D20C3D3FEB1D26F8B37A244271C297"; // webrtc-apm.dll aus SoundFlow.Extensions.WebRtc.Apm 1.4.2

    private readonly SteamSession _session;
    private readonly LobbySync _lobby;
    private readonly PlayerSync _players;
    private readonly SoundField _sounds;
    private readonly DayEnd _dayEnd;
    private readonly Chat _chat;
    private readonly MelonLogger.Instance _log;

    private VoiceEngine _engine;
    private bool _inEstate, _failed, _prepared, _steamKnows;
    private readonly bool[] _known = new bool[Net.Router.Slots], _listening = new bool[Net.Router.Slots]; // je Platz: hat sich gemeldet, hört mit
    private readonly float[] _shown = new float[Net.Router.Slots];
    private bool _told, _toldListens, _hinted;
    private volatile bool _allowed;
    private int _sent;
    private AudioTrouble _toldTrouble;
    private string _loggedProblem = "";
    private float _nextLog, _ownShown;

    /// <summary>Im Menü: Man hört sich selbst.</summary>
    public bool IsTesting { get; private set; }
    /// <summary>Die Einstellungen sind offen. Der Hinweis auf die Betriebsart wartet, bis sie feststeht.</summary>
    public bool Choosing { private get; set; }
    /// <summary>Lautstärke des eigenen Mikrofons von 0 bis 1, so wie man sie empfindet.</summary>
    public float Level => _engine == null ? 0f : Mathf.Clamp01(Mathf.InverseLerp(-50f, -12f, 20f * Mathf.Log10(Mathf.Max(1e-6f, _engine.Level))));
    public bool HearsSpeech => _engine?.IsTalking == true;
    public string Trouble => _failed ? "Voice chat does not work on this PC." : Explain(_engine?.Trouble ?? AudioTrouble.None);

    public VoiceChat(SteamSession session, LobbySync lobby, PlayerSync players, SoundField sounds, DayEnd dayEnd, Chat chat, MelonLogger.Instance log)
    {
        _session = session;
        _lobby = lobby;
        _players = players;
        _sounds = sounds;
        _dayEnd = dayEnd;
        _chat = chat;
        _log = log;
        _session.VoiceReceived += OnVoice;
        _session.GameMessageReceived += OnMessage;
        _session.Joined += slot =>
        {
            Forget(slot);
            _told = false; // wer neu ist, weiß noch von nichts
        };
        _session.Left += player =>
        {
            Forget(player.Slot);
            if (!_session.IsLinked) _hinted = false;
        };
    }

    private void Forget(int slot)
    {
        _known[slot] = _listening[slot] = false;
        _shown[slot] = 0f;
    }

    private bool AnyoneListens => Array.IndexOf(_listening, true) >= 0;

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        IsTesting = false;
    }

    public void Test(bool on) => IsTesting = on;

    private bool IsAllowed => _session.IsLinked && !_session.IsSolo && _lobby.RulesKnown && _lobby.Rules.Voice != VoiceRule.Off;

    public void Update(bool typing)
    {
        if (_failed) return;
        try { Run(typing); }
        catch (Exception e)
        {
            _failed = true; // ohne Stimme läuft der Rest weiter
            _log.Fault($"Voice-Chat abgeschaltet: {e}");
            Stop();
        }
    }

    private void Run(bool typing)
    {
        var mode = ModSettings.VoiceMode;
#if DEV
        _longest = Mathf.Max(_longest * 0.998f, Time.unscaledDeltaTime);
#endif
        var active = _allowed = IsAllowed && mode != VoiceMode.Off;
        Tell(active);
        if (_engine == null)
        {
            if (!active && !IsTesting) return;
            Prepare();
            _engine = new VoiceEngine { Outgoing = OnOwnVoice };
            _log.Detail("Voice-Chat gestartet.");
        }

        var speaks = active && mode >= VoiceMode.Push && AnyoneListens;
        var here = Application.isFocused;
#if DEV
        here = true; // die Testfassung läuft hinter anderen Fenstern
#endif
        // Das Mikrofon ist nur bereit, wenn jemand zuhört und das Spiel im Vordergrund ist.
        _engine.Device = ModSettings.Microphone;
        _engine.Echo = ModSettings.EchoFilter;
        _engine.Noise = ModSettings.NoiseFilter;
        _engine.Gain = ModSettings.MicrophoneGain / 100f;
        _engine.Free = mode == VoiceMode.Open;
        _engine.MayKey = !typing && here;
        _engine.KeyCode = WindowsKey(ModSettings.TalkKey);
#if DEV
        _engine.Key = _testKey;
#else
        _engine.Key = WindowsKey(ModSettings.TalkKey) == 0 && Input.GetKey(ModSettings.TalkKey);
#endif
        _engine.Test = IsTesting;
        _engine.Sends = speaks && here;
        _engine.Listens = active;
        _engine.UsesMicrophone = speaks && here || IsTesting;
        if (active)
            foreach (var player in _session.Others) _engine.Set(player.Slot, Place(player.Slot), ModSettings.VoiceVolume / 100f * (ModSettings.VolumeOf(player.Id) / 100f));
        TellSteam(_engine.IsTalking && _engine.IsOpen && !IsTesting);
        Report(active, speaks);
    }

    /// <summary>Aus dem Mikrofon-Thread gleich weiter ins Netz, ohne auf das nächste Bild zu warten.</summary>
    private void OnOwnVoice(byte[] packet)
    {
        if (!_allowed) return;
        _session.SendVoice(packet);
        _sent++;
#if DEV
        if (_testEcho) _ = EchoLater(packet);
#endif
    }

#if DEV
    private async System.Threading.Tasks.Task EchoLater(byte[] packet)
    {
        await System.Threading.Tasks.Task.Delay(50);
        foreach (var slot in _testSlots) _session.TestVoice(slot, packet);
    }
#endif

    /// <summary>Tastennummer von Windows, 0: unbekannt.</summary>
    private static int WindowsKey(KeyCode key) => key switch
    {
        >= KeyCode.A and <= KeyCode.Z => 'A' + (key - KeyCode.A),
        >= KeyCode.Alpha0 and <= KeyCode.Alpha9 => '0' + (key - KeyCode.Alpha0),
        >= KeyCode.F1 and <= KeyCode.F12 => 0x70 + (key - KeyCode.F1),
        KeyCode.LeftAlt => 0xA4,
        KeyCode.CapsLock => 0x14,
        KeyCode.Mouse3 => 0x05,
        KeyCode.Mouse4 => 0x06,
        _ => 0,
    };

    /// <summary>Wo die Stimme im Haus sitzt. In der Lobby, am Tagesende und in Filmen klingt sie direkt.</summary>
    private VoiceScene Place(int slot)
    {
        if (!_inEstate || _lobby.Rules.Voice == VoiceRule.Everywhere || _dayEnd.IsResting || _dayEnd.IsDone(slot) || !RoomBuilder.IsDayRunning
            || _players.PoseOf(slot) is not { } peer || !_sounds.Hear(slot, peer.Position + Vector3.up * MouthHeight, out var path, out var room, out var ear)) return VoiceScene.Direct;
        var way = path.From - ear.position;
        var side = Vector3.SignedAngle(Vector3.ProjectOnPlane(ear.forward, Vector3.up), Vector3.ProjectOnPlane(way, Vector3.up), Vector3.up);
        var near = Mathf.Clamp01(new Vector2(way.x, way.z).magnitude / 1.2f); // ganz nah springt die Richtung sonst
        // Je weiter weg, desto mehr Hall im Verhältnis zur Stimme
        var reverb = ModSettings.RoomAcoustics ? Mathf.Pow(10f, (room.Reverb + 900f * Mathf.Clamp01(path.Length / 20f)) / 2000f) : 0f;
        return new VoiceScene(path.Gain, Mathf.Clamp(path.Cutoff, 200f, 20000f), side, near, reverb, room.Decay, room.Highs, room.Delay);
    }

    /// <summary>Aus dem Netz-Thread: Auch wenn das Spiel lädt, hört man die anderen weiter.</summary>
    private void OnVoice(int slot, byte[] packet)
    {
        if (_allowed) _engine?.Receive(slot, packet);
    }

    // ---- Wer hört mit?

    private void Tell(bool listens)
    {
        if (!_session.IsLinked || _session.IsSolo || _told && _toldListens == listens) return;
        _told = true;
        _toldListens = listens;
        _session.SendGameMessage(new[] { Kind, listens ? (byte)1 : (byte)0 });
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] != Kind || data.Length != 2) return;
        if (_session.Find(_session.Sender) is not { } player) return;
        var first = !_known[player.Slot];
        var listens = data[1] != 0;
        _session.SetListens(player.Slot, listens);
        if (!first && listens == _listening[player.Slot]) return;
        _known[player.Slot] = true;
        _listening[player.Slot] = listens;
        if (_inEstate && !first && _lobby.Rules.Voice != VoiceRule.Off) _chat.Add($"{player.Name} turned voice chat {(listens ? "on" : "off")}.");
    }

    /// <summary>Der Sprachchat von Steam schweigt so lange, sonst hört man sich doppelt.</summary>
    private void TellSteam(bool talking)
    {
        if (_steamKnows == talking) return;
        _steamKnows = talking;
        try { SteamFriends.SetInGameVoiceSpeaking(SteamUser.GetSteamID(), talking); }
        catch (Exception e) { _log.Detail($"Steam weiß nichts vom Sprechen: {e.Message}"); }
    }

    // ---- Meldungen

    private void Report(bool active, bool speaks)
    {
        var now = Time.realtimeSinceStartup;
        if (_engine.Problem != _loggedProblem) _log.Unusual($"Voice-Chat: {_loggedProblem = _engine.Problem}");
        if (speaks && _engine.Trouble != _toldTrouble)
        {
            _toldTrouble = _engine.Trouble;
            if (_inEstate && Explain(_toldTrouble) is { Length: > 0 } text) _chat.Add(text, 12f);
        }
        if (active && _inEstate && !_hinted && !Choosing && Array.IndexOf(_known, true) >= 0)
        {
            _hinted = true;
            _chat.Add(!AnyoneListens ? (_session.Others.Count == 1 ? $"{_session.Others[0].Name} has voice chat turned off." : "Nobody else has turned voice chat on.")
                : ModSettings.VoiceMode switch { VoiceMode.Push => $"Voice chat is on. Hold {ModSettings.TalkKeyName} to talk.", VoiceMode.Open => "Voice chat is on. Your microphone is open.", _ => "Voice chat is on. You only listen." }, 10f);
        }
        if (!active || now < _nextLog) return;
        if (_nextLog > 0f) LogState();
        _nextLog = now + LogInterval;
    }

    public void LogState()
    {
        if (_engine == null) { _log.Detail($"Voice-Chat: aus, Einstellung {ModSettings.VoiceMode}, erlaubt {IsAllowed}"); return; }
        _log.Detail($"Voice-Chat: Mikrofon {(_engine.IsOpen ? "offen" : _engine.IsReady ? "bereit" : "zu")}{(_engine.StaysOpen ? " (bleibt an)" : "")}, Filter {_engine.IsFiltered}, {_engine.Starts}-mal gestartet, zuletzt nach {_engine.StartTook} ms Ton, {_engine.Blocks / 100f:0.0} s aufgenommen, davon {_engine.Filled} ms aufgefüllt, {_sent} gesendet, Störung {_engine.Trouble}"
#if DEV
            + $", Pegel {_engine.Level:0.000}, Uhr {Time.realtimeSinceStartup:0.00}, Bilder {Time.frameCount}, längstes {_longest * 1000f:0} ms"
#endif
            );
        foreach (var player in _session.Others)
        {
            var b = _engine.Buffer(player.Slot);
            _log.Detail($"Stimme von Platz {player.Slot}: {b.Received} empfangen, {b.Restored} aus dem nächsten ergänzt, {b.Lost} verloren, {b.Repaired} geflickt, {b.Late} verspätet, {b.Skipped} übersprungen, {b.Stretched} überbrückt, Puffer {b.Depth}/{b.Target}"
#if DEV
                + $", am Ohr {_engine.Heard(player.Slot):0.0000}, Ort {Place(player.Slot)}"
#endif
                );
        }
    }

    private static string Explain(AudioTrouble trouble) => trouble switch
    {
        AudioTrouble.Denied => "Windows blocks the microphone. Allow desktop apps to use it in the Windows privacy settings.",
        AudioTrouble.Missing => "No microphone found.",
        AudioTrouble.Silent => "Your microphone only delivers silence. It may be muted or blocked in Windows.",
        AudioTrouble.Unplugged => "The microphone was unplugged.",
        AudioTrouble.Other => "The microphone could not be opened.",
        _ => "",
    };

    /// <summary>/voice im Chat.</summary>
    public string Command(string text)
    {
        text = text.Trim().TrimEnd('%').ToLowerInvariant();
        if (int.TryParse(text, out var volume) && volume is >= 0 and <= ModSettings.MaxVoiceVolume)
        {
            ModSettings.VoiceVolume = volume;
            ModSettings.Save();
            return $"Other players' voices are at {volume}%.";
        }
        if (text.StartsWith("mic"))
        {
            if (!int.TryParse(text[3..].Trim(), out var gain) || gain is < ModSettings.MinMicrophoneGain or > ModSettings.MaxMicrophoneGain) return $"Your microphone is at {ModSettings.MicrophoneGain}%. Use /voice mic 50 to 400.";
            ModSettings.MicrophoneGain = gain;
            ModSettings.Save();
            return $"Others hear your microphone at {gain}%.";
        }
        VoiceMode? wanted = text switch { "off" => VoiceMode.Off, "listen" => VoiceMode.Listen, "push" or "on" => VoiceMode.Push, "open" => VoiceMode.Open, _ => null };
        if (wanted is { } mode) ModSettings.VoiceMode = mode;
        else if (text.Length > 0) return "Use /voice off, /voice listen, /voice push, /voice open, /voice mic 150, or a volume from 0 to 400.";
        var state = ModSettings.VoiceMode switch
        {
            VoiceMode.Off => "Voice chat is off. Turn it on with /voice push.",
            VoiceMode.Listen => "You only listen. Your microphone is closed.",
            VoiceMode.Push => $"Hold {ModSettings.TalkKeyName} to talk. Headphones work best.",
            _ => "Your microphone is open all the time. Headphones work best.",
        };
        return state + (_session.IsLinked && _lobby.Rules.Voice == VoiceRule.Off ? " The host has turned voice chat off for this lobby." : "");
    }

    // ---- Anzeige

    private static Texture2D _icon, _waves;

    /// <summary>Unten links: das eigene Mikrofon, solange es bereit oder offen ist, und wer gerade zu hören ist.</summary>
    public void Draw()
    {
        if (_engine == null || _failed) return;
#if DEV
        if (_testHidden) return;
#endif
        float unit = Hud.Unit, size = unit * 3.2f, left = unit * 3.4f, top = Screen.height * 0.965f - size;
        var now = Time.realtimeSinceStartup;
        if (_engine.IsReady)
        {
            if (_engine.IsTalking) _ownShown = now + 0.15f;
            var talks = now < _ownShown;
            Mark(new Rect(left, top, size, size), Icon(), Hud.Fade(talks ? Hud.Player(_session.OwnSlot) : Hud.Soft, talks ? 1f : 0.5f));
            left += size + unit * 0.5f;
            if (!talks && ModSettings.VoiceMode == VoiceMode.Push && !IsTesting)
            {
                Hud.Text(new Rect(left, top, unit * 6f, size), ModSettings.TalkKeyName, 1.8f, Hud.Fade(Hud.Soft, 0.6f), Il2CppTMPro.TextAlignmentOptions.Left);
            }
            left += unit * 3f;
        }
        if (IsTesting) return;
        foreach (var player in _session.Others)
        {
            if (_engine.Heard(player.Slot) > 0.002f) _shown[player.Slot] = now + 0.3f;
            if (now >= _shown[player.Slot]) continue;
            var color = Hud.Player(player.Slot);
            Mark(new Rect(left, top, size, size), Waves(), color);
            Hud.Text(new Rect(left + size + unit * 0.5f, top, unit * 50f, size), Hud.Plain(player.Name), 2f, color, Il2CppTMPro.TextAlignmentOptions.Left);
            top -= size + unit * 0.4f; // die nächste Stimme steht darüber
        }
    }

    /// <summary>Zeichen mit Schatten, damit es auch vor hellen Wänden auffällt.</summary>
    private static void Mark(Rect area, Texture2D picture, Color color)
    {
        var shift = Mathf.Max(1f, Mathf.Round(Hud.Unit * 0.16f));
        foreach (var (x, y) in new[] { (-shift, 0f), (shift, 0f), (0f, -shift), (shift, shift) })
            Hud.Picture(new Rect(area.x + x, area.y + y, area.width, area.height), picture, new Color(0f, 0f, 0f, 0.55f * color.a));
        Hud.Picture(area, picture, color);
    }

    private static Texture2D Icon() => _icon != null ? _icon : _icon = Paint((x, y) =>
    {
        var head = Capsule(x, y, 0f, 0.1f, 0.5f) - 0.24f;                                                    // Kapsel
        var ring = y < 0.12f ? Mathf.Abs(Capsule(x, y, 0f, 0f, 0.12f) - 0.42f) - 0.055f : 1f;              // Bügel
        var stand = Mathf.Max(Mathf.Abs(x) - 0.055f, Mathf.Abs(y + 0.56f) - 0.16f);
        var foot = Mathf.Max(Mathf.Abs(x) - 0.28f, Mathf.Abs(y + 0.75f) - 0.055f);
        return Mathf.Min(Mathf.Min(head, ring), Mathf.Min(stand, foot));
    });

    private static Texture2D Waves() => _waves != null ? _waves : _waves = Paint((x, y) =>
    {
        x += 0.55f;
        var far = Mathf.Sqrt(x * x + y * y);
        var ahead = x > Mathf.Abs(y) * 0.9f;
        var dot = far - 0.18f;
        return Mathf.Min(dot, ahead ? Mathf.Min(Mathf.Abs(far - 0.5f), Mathf.Min(Mathf.Abs(far - 0.85f), Mathf.Abs(far - 1.2f))) - 0.07f : 1f);
    });

    private static float Capsule(float x, float y, float centre, float bottom, float top) => new Vector2(x - centre, y - Mathf.Clamp(y, bottom, top)).magnitude;

    private static Texture2D Paint(Func<float, float, float> distance)
    {
        const int Size = 64;
        var picture = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
        for (var y = 0; y < Size; y++)
        for (var x = 0; x < Size; x++)
            picture.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(0.5f - distance((x + 0.5f) / Size * 2f - 1f, (y + 0.5f) / Size * 2f - 1f) * Size / 2f)));
        picture.Apply();
        return picture;
    }

    // ---- Bibliotheken

    /// <summary>Opus steckt in der Mod, der Filter liegt als eigene Datei in UserLibs. Ohne ihn geht es auch, nur mit Echo und Rauschen.</summary>
    private void Prepare()
    {
        if (_prepared) return;
        _prepared = true;
        AppDomain.CurrentDomain.AssemblyResolve += FindOpus;
        var path = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserLibsDirectory, "webrtc-apm.dll");
        if (!File.Exists(path)) { _log.Unusual("Voice-Chat: UserLibs\\webrtc-apm.dll fehlt, Echo und Rauschen bleiben."); return; }
        using (var file = File.OpenRead(path))
        using (var sha = SHA256.Create())
            if (Convert.ToHexString(sha.ComputeHash(file)) != FilterHash) { _log.Unusual("Voice-Chat: webrtc-apm.dll ist eine andere Fassung und wird nicht geladen."); return; }
        if (!System.Runtime.InteropServices.NativeLibrary.TryLoad(path, out _)) _log.Unusual("Voice-Chat: webrtc-apm.dll lässt sich nicht laden.");
    }

    private static Assembly _opus;

    private static Assembly FindOpus(object sender, ResolveEventArgs wanted) => new AssemblyName(wanted.Name).Name == "Concentus" ? Opus() : null;

    private static Assembly Opus()
    {
        if (_opus != null) return _opus;
        using var stream = typeof(VoiceChat).Assembly.GetManifestResourceStream("Concentus.dll");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return _opus = Assembly.Load(copy.ToArray());
    }

    /// <summary>Schließt Mikrofon und Ausgabe sofort.</summary>
    public void Stop()
    {
        IsTesting = false;
        try { TellSteam(false); } catch (Exception) { /* Steam ist schon weg */ }
        _engine?.Dispose();
        _engine = null;
    }

#if DEV
    private bool _testKey, _testHidden;
    private float _longest;
    private volatile bool _testEcho;
    private int[] _testSlots = Array.Empty<int>();

    /// <summary>taste 0/1, echo 0/1: Der nachgestellte Mitspieler spricht die eigenen Pakete nach. ton 0/1: wirklich hörbar.</summary>
    public void TestCommand(string[] args)
    {
        if (args.Length == 2)
            switch (args[0])
            {
                case "taste": _testKey = args[1] == "1"; break;
                case "echo":
                    _testEcho = args[1] == "1";
                    _testSlots = System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(_session.Others, player => player.Slot));
                    foreach (var slot in _testSlots) _known[slot] = _listening[slot] = true;
                    break;
                case "modus": ModSettings.VoiceMode = (VoiceMode)int.Parse(args[1]); break;
                case "regel": ModSettings.Rules = ModSettings.Rules with { Voice = (VoiceRule)int.Parse(args[1]) }; break;
                case "ton": if (_engine != null) _engine.Mute = args[1] != "1"; break;
                case "zeichen": _testHidden = args[1] == "0"; break;
                case "test": IsTesting = args[1] == "1"; break;
            }
        LogState();
    }
#endif
}
