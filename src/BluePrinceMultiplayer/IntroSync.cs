using System;
using Il2Cpp;
using MelonLoader;
using UnityEngine;
using UnityEngine.Video;

namespace BluePrinceMultiplayer;

/// <summary>
/// Gemeinsamer Vorspann am ersten Tag. Der Host gibt die Stelle im Film vor; überspringt er ihn, endet er für beide.
/// </summary>
internal sealed class IntroSync
{
    private const string VideoRoot = "VIDEO CAM";
    private const string IntroState = "Waiting State"; // der Tag wartet auf das Ende des Films
    private const string SkipState = "Skip Video";
    private const float CheckInterval = 0.1f;
    private const float SendInterval = 1f;
    private const float MaxOffset = 0.5f;
    private const float RestartLimit = 60f; // kommt der Gast so früh dazu, beginnt der Film für beide neu
    private const float SeekPause = 2f; // der Film braucht nach einem Sprung einen Moment

    private const byte Kind = 50;
    private enum Phase : byte { Ready = 0, Running = 1, Ended = 2, Skipped = 3 }

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly DaySync _day;
    private bool _inEstate, _wasIntro, _over, _restarted, _skipHidden;
    private float _nextCheck, _nextSend, _nextSeek;
    private Phase? _hostPhase;
    private float _hostTime, _hostTimeAt;

    public string Notice { get; private set; } = "";

    public IntroSync(SteamSession session, DaySync day, MelonLogger.Instance log)
    {
        _session = session;
        _day = day;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        _session.LinkChanged += () => _hostPhase = null;
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _wasIntro = _over = _restarted = _skipHidden = false;
        _hostPhase = null;
        Notice = "";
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
            if (phase == Phase.Ready) return;
            _hostPhase = phase;
            _hostTime = BitConverter.ToSingle(data, 6);
            _hostTimeAt = Time.realtimeSinceStartup;
            return;
        }

        if (phase != Phase.Ready) return;
        _nextSend = 0f;
        if (!_wasIntro) { Send(_over ? Phase.Skipped : Phase.Running); return; } // sonst lädt der Host noch
        var player = Player;
        if (_restarted || player == null || player.time > RestartLimit) return;
        _restarted = true;
        _log.Msg("Mitspieler ist da, der Vorspann beginnt für beide neu.");
        Seek(player, 0f);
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
        }
        else if (!intro && (_wasIntro || RoomBuilder.IsDayRunning))
        {
            var skipped = !_wasIntro || state == SkipState;
            _wasIntro = false;
            _over = true;
            _skipHidden = false;
            Notice = "";
            if (_session.IsLinked && !guest) Send(skipped ? Phase.Skipped : Phase.Ended);
            return;
        }
        if (!intro) return;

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
            _log.Msg($"Vorspann endet mit dem Host ({_hostPhase}).");
            day.SendEvent(_hostPhase == Phase.Ended ? "Event 9" : "skipvideo");
            return;
        }
        if (!_skipHidden) ShowSkip(false);
        Notice = $"{_session.PeerName} can skip the intro for both of you.";
        var player = Player;
        if (_hostPhase != Phase.Running || player == null || now < _nextSeek) return;
        var target = _hostTime + now - _hostTimeAt;
        if (Math.Abs(player.time - target) > MaxOffset) Seek(player, target);
    }

    private void ShowSkip(bool show)
    {
        var root = GameObject.Find(VideoRoot);
        var skip = root == null ? null : root.transform.Find("Skip Code");
        if (skip == null) return;
        skip.gameObject.SetActive(show);
        _skipHidden = !show;
    }

#if DEV
    public void LogState() => _log.Msg($"Vorspann: {Fsms.Find("DAY")?.ActiveStateName}, Film {Player?.time:0.0} s, läuft {Player?.isPlaying}, Host {_hostPhase} {_hostTime:0.0}, vorbei {_over}");
#endif
}
