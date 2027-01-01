using System;
using Il2Cpp;
using MelonLoader;
using UnityEngine;
using UnityEngine.Video;

namespace BluePrinceMultiplayer;

/// <summary>
/// Gemeinsamer Vorspann am ersten Tag. Wer zuerst da ist, wartet hinter einem Ladebildschirm, dann beginnt
/// der Film für alle zugleich. Der Host gibt die Stelle vor; überspringt er ihn, endet er für alle.
/// </summary>
internal sealed class IntroSync
{
    private const string VideoRoot = "VIDEO CAM";
    private const string IntroState = "Waiting State"; // der Tag wartet auf das Ende des Films
    private const string SkipState = "Skip Video";
    private const float CheckInterval = 0.1f;
    private const float SendInterval = 1f;
    private const float MaxOffset = 0.5f;
    private const float HostWait = 60f, GuestWait = 20f; // danach geht es ohne den anderen los
    private const float SeekPause = 2f; // der Film braucht nach einem Sprung einen Moment

    private const byte Kind = 50;
    private enum Phase : byte { Ready = 0, Running = 1, Ended = 2, Skipped = 3 }

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly DaySync _day;
    private bool _inEstate, _wasIntro, _over, _holding, _skipHidden;
    private readonly bool[] _ready = new bool[Net.Router.Slots], _awaited = new bool[Net.Router.Slots]; // Hostseite, je Platz
    private float _nextCheck, _nextSend, _nextSeek, _holdUntil;
    private Phase? _hostPhase;
    private float _hostTime, _hostTimeAt;

    public string Notice { get; private set; } = "";

    public IntroSync(SteamSession session, DaySync day, MelonLogger.Instance log)
    {
        _session = session;
        _day = day;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        _session.Joined += Forget;
        _session.Left += player => Forget(player.Slot);
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        EndHold();
        _wasIntro = _over = _skipHidden = false;
        for (var slot = 0; slot < _ready.Length; slot++) Forget(slot);
        Notice = "";
    }

    private void Forget(int slot)
    {
        _ready[slot] = _awaited[slot] = false;
        if (slot == 0) _hostPhase = null;
    }

    /// <summary>Hostseite: Gäste, die gleich nachkommen und den Film noch nicht vor sich haben.</summary>
    private System.Collections.Generic.List<string> Missing()
    {
        var names = new System.Collections.Generic.List<string>();
        foreach (var player in _session.Others)
        {
            _awaited[player.Slot] |= _day.IsComing(player.Slot);
            if (_awaited[player.Slot] && !_ready[player.Slot]) names.Add(player.Name);
        }
        return names;
    }

    private static VideoPlayer Player
    {
        get
        {
            var go = GameObject.Find(VideoRoot + "/Cinematic Player");
            return go == null ? null : go.GetComponent<VideoPlayer>();
        }
    }

    private void Send(Phase phase, float time = 0f)
    {
        var message = new byte[10];
        message[0] = Kind;
        BitConverter.TryWriteBytes(new Span<byte>(message, 1, 4), _day.Day);
        message[5] = (byte)phase;
        BitConverter.TryWriteBytes(new Span<byte>(message, 6, 4), time);
        _session.SendGameMessage(message);
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] != Kind || !_inEstate || data.Length != 10 || data[5] > (byte)Phase.Skipped || BitConverter.ToInt32(data, 1) != _day.Day) return;
        var phase = (Phase)data[5];
        if (_session.IsRunningAsGuest)
        {
            if (phase == Phase.Ready || _session.Sender != 0) return;
            _hostPhase = phase;
            _hostTime = BitConverter.ToSingle(data, 6);
            _hostTimeAt = Time.realtimeSinceStartup;
            return;
        }

        if (phase != Phase.Ready) return;
        _nextSend = 0f;
        _ready[_session.Sender] = true;
        if (_over) Send(Phase.Skipped); // läuft der Film schon, springt der Gast an seine Stelle
    }

    /// <summary>Stellt Film und Zeitmesser des Spiels gemeinsam um, sonst endet der Vorspann zu früh.</summary>
    private void Seek(VideoPlayer player, float time)
    {
        player.time = time;
        _nextSeek = Time.realtimeSinceStartup + SeekPause;
        Fsms.Find("DAY", "Intro Timer")?.SendEvent("Event 9"); // beginnt von vorn; das Ende bestimmt danach der Host
    }

    public void Update()
    {
        var now = Time.realtimeSinceStartup;
        if (!_inEstate || _day.Day == 0 || now < _nextCheck) return;
        _nextCheck = now + CheckInterval;
        if (_over && !_skipHidden) return;

        var day = Fsms.Find("DAY");
        if (day == null) return;
        var state = day.ActiveStateName;
        var intro = state == IntroState;
        var guest = _session.IsLinked && _session.IsRunningAsGuest;

        if (intro && !_wasIntro)
        {
            _wasIntro = true;
            if (guest) Send(Phase.Ready);
            if (guest || Missing().Count > 0)
            {
                _holding = true;
                _holdUntil = now + (guest ? GuestWait : HostWait);
                AudioListener.pause = true;
                _log.Detail("Vorspann wartet auf die Mitspieler.");
            }
        }
        else if (!intro && (_wasIntro || RoomBuilder.IsDayRunning))
        {
            var skipped = !_wasIntro || state == SkipState;
            _wasIntro = false;
            _over = true;
            EndHold();
            _skipHidden = false;
            Notice = "";
            if (_session.IsLinked && !guest) Send(skipped ? Phase.Skipped : Phase.Ended);
            return;
        }
        if (!intro) return;
        if (_holding && !UpdateHold(guest, now)) return;

        if (!guest)
        {
            Notice = "";
            if (_skipHidden) ShowSkip(true); // Verbindung weg: Der Gast darf wieder selbst überspringen
            if (!_session.IsLinked || now < _nextSend) return;
            _nextSend = now + SendInterval;
            var own = Player;
            if (own != null) Send(Phase.Running, (float)own.time);
            return;
        }

        if (_hostPhase is Phase.Ended or Phase.Skipped)
        {
            _log.Detail($"Vorspann endet mit dem Host ({_hostPhase}).");
            day.SendEvent(_hostPhase == Phase.Ended ? "Event 9" : "skipvideo");
            return;
        }
        if (!_skipHidden) ShowSkip(false);
        Notice = $"{_session.HostName} can skip the intro for everyone.";
        var player = Player;
        if (_hostPhase != Phase.Running || player == null || now < _nextSeek) return;
        var target = _hostTime + now - _hostTimeAt;
        if (Math.Abs(player.time - target) > MaxOffset) Seek(player, target);
    }

    /// <summary>Hält den Film am Anfang an. Wahr, sobald es losgeht.</summary>
    private bool UpdateHold(bool guest, float now)
    {
        if (!_skipHidden) ShowSkip(false);
        var player = Player;
        var waiting = _session.IsLinked && now < _holdUntil && (guest ? _hostPhase == null : Missing().Count > 0);
        if (waiting || player == null && now < _holdUntil)
        {
            if (player != null && player.isPlaying) player.Pause();
            return false;
        }
        EndHold();
        if (player != null)
        {
            player.Play();
            Seek(player, guest && _hostPhase == Phase.Running ? _hostTime + now - _hostTimeAt : 0f);
        }
        _nextSend = 0f;
        _log.Detail("Vorspann beginnt.");
        return true;
    }

    private void EndHold()
    {
        if (!_holding) return;
        _holding = false;
        AudioListener.pause = false;
    }

    /// <summary>Im Anwesen. Wahr, solange der Ladebildschirm alles verdeckt.</summary>
    public bool DrawCover()
    {
        if (!_holding) return false;
        Cover.Draw($"Waiting for {(_session.IsRunningAsGuest ? _session.HostName : SteamSession.List(Missing()))}");
        return true;
    }

    /// <summary>Der Vorspann wartet auf jemanden.</summary>
    public bool IsHolding => _holding;

    private void ShowSkip(bool show)
    {
        var root = GameObject.Find(VideoRoot);
        var skip = root == null ? null : root.transform.Find("Skip Code");
        if (skip == null) return;
        skip.gameObject.SetActive(show);
        _skipHidden = !show;
    }

#if DEV
    public void LogState() => _log.Detail($"Vorspann: {Fsms.Find("DAY")?.ActiveStateName}, Film {Player?.time:0.0} s, läuft {Player?.isPlaying}, Host {_hostPhase} {_hostTime:0.0}, vorbei {_over}, hält an {_holding}");
#endif
}
