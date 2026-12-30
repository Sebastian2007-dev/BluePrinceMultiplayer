using System;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>Schickt die eigene Position an den Mitspieler und zeigt dessen Figur im Anwesen.</summary>
internal sealed class PlayerSync
{
    private const float SendInterval = 1f / 20f;
    private const float PoseTimeout = 3f;
    private const float RetryDelay = 5f;
    private const float EchoSeconds = 4f;
    private const float ClockDrift = 0.0005f; // je Nachricht; folgt langsam, falls die Laufzeit steigt
    private const float LogInterval = 60f;

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly LocalPlayer _player = new();

    private RemoteAvatar _avatar;
    private string _avatarName;
    private int _actions; // zuletzt gezeigte Handlung des Mitspielers
    private bool _inEstate;
    private float _nextSend, _nextTry, _nextLog;
    private float _lastArrival;
    private int _lastTime;
    private float _clockOffset;
    private int _sent, _received;
    private GUIStyle _style;
    private PlayerPose _peer;

    /// <summary>Eigene Spielfigur, null wenn gerade keine da ist.</summary>
    public Transform Player => _player.Root;
    /// <summary>Letzte gemeldete Position des Mitspielers, null wenn er nicht im Anwesen ist.</summary>
    public PlayerPose? PeerPose => _session.IsLinked && Time.realtimeSinceStartup - _lastArrival < PoseTimeout ? _peer : null;
    /// <summary>Regeln der Sitzung.</summary>
    public LobbySync Lobby { private get; set; }

    /// <summary>Was der Mitspieler gerade tut.</summary>
    public ActionSync Actions { private get; set; }

    public PlayerSync(SteamSession session, MelonLogger.Instance log)
    {
        _session = session;
        _log = log;
        _session.PoseReceived += OnPose;
        _session.LinkChanged += ResetPeer;
    }

    /// <summary>Beim Szenenwechsel aufrufen: Die alte Figur ist mit der Szene verschwunden.</summary>
    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        RemoveAvatar();
    }

    /// <summary>Neue oder beendete Verbindung: Zeitbasis und Figur gehören zum alten Mitspieler.</summary>
    private void ResetPeer()
    {
        _lastTime = int.MinValue;
        _clockOffset = float.MaxValue;
        _lastArrival = float.MinValue;
        _sent = _received = 0;
        RemoveAvatar();
    }

    private void OnPose(PlayerPose pose)
    {
        // Unzuverlässige Nachrichten können sich überholen.
        if (pose.Milliseconds <= _lastTime) return;
        _lastTime = pose.Milliseconds;
        _peer = pose;
        _received++;
        _lastArrival = Time.realtimeSinceStartup;

        // Die Uhren beider PCs laufen getrennt. Die schnellste Nachricht bestimmt den Abstand.
        var time = pose.Milliseconds / 1000f;
        _clockOffset = Mathf.Min(_clockOffset + ClockDrift, _lastArrival - time);
        _avatar?.Push(time, pose.Position, pose.Yaw);
    }

    public Vector3 OwnPosition => _player.Feet;
    /// <summary>Abstand zum Mitspieler in Metern, null ohne seine Position.</summary>
    public float? Distance => PeerPose is { } pose ? Vector3.Distance(pose.Position, _player.Feet) : null;

#if DEV
    public void LogAvatar() => _avatar?.LogMaterials();
    public void TestGhost(string[] args) => _avatar?.TestGhost(args);

    private PlayerPose? _testPeer;

    /// <summary>Stellt einen nachgestellten Mitspieler vor den Spieler, als kämen seine Positionen über das Netz.</summary>
    public void TestPeer(float distance)
    {
        if (_player.Refresh()) _testPeer = new PlayerPose(0, _player.Feet + Quaternion.Euler(0f, _player.Yaw, 0f) * Vector3.forward * distance, _player.Yaw + 150f);
    }
#endif

    public void LateUpdate()
    {
#if DEV
        if (_testPeer is { } test) OnPose(test with { Milliseconds = (int)(Time.realtimeSinceStartup * 1000f) });
#endif
        if (!_session.IsLinked || !_inEstate) return;
        var now = Time.realtimeSinceStartup;

        if (_player.Refresh())
        {
            if (now >= _nextSend)
            {
                _nextSend = now + SendInterval;
                _session.SendPose(new PlayerPose((int)(now * 1000f), _player.Feet, _player.Yaw));
                _sent++;
            }
            if (_avatar == null && now - _lastArrival < PoseTimeout && now >= _nextTry) CreateAvatar(now);
        }

        if (_avatar != null && !_session.IsSolo && _avatarName != _session.PeerName)
        {
            RemoveAvatar(); // hat sich umbenannt
            _nextTry = 0f;
        }
        if (_avatar == null) return;
        if (!_avatar.IsAlive || now - _lastArrival > PoseTimeout)
        {
            _log.Msg("Mitspieler sendet keine Position mehr, Figur entfernt.");
            RemoveAvatar();
            return;
        }

        try
        {
            if (Actions != null && Actions.PeerSequence != _actions)
            {
                _actions = Actions.PeerSequence;
                _avatar.Do(Actions.PeerAction, Actions.TakeGrabbed());
            }
            var collision = Lobby?.Rules.Collision == true && !_session.IsSolo;
            if (_player.Camera != null) _avatar.Update(now - _clockOffset, Time.unscaledDeltaTime, _player.Camera.transform.position, collision);
            _avatar.Block(collision, _player.Feet, _player.Radius);
        }
        catch (Exception e)
        {
            _log.Error($"Mitspieler-Figur: {e}");
            _nextTry = now + RetryDelay;
            RemoveAvatar();
        }

        if (now < _nextLog || _avatar == null) return;
        _nextLog = now + LogInterval;
        _log.Msg($"Positionen: {_sent} gesendet, {_received} empfangen. Eigene {_player.Feet}, Figur {_avatar.Position}");
    }

    private void CreateAvatar(float now)
    {
        _nextTry = now + RetryDelay;
        try
        {
            var name = _session.IsSolo ? $"Echo ({EchoSeconds:0} s ago)" : _session.PeerName;
            _avatar = new RemoteAvatar(name, _log);
            _avatarName = name;
            if (_session.IsSolo) _avatar.ExtraDelay = EchoSeconds;
            _actions = -1;
            _log.Msg("Figur des Mitspielers erstellt.");
        }
        catch (Exception e)
        {
            _log.Error($"Mitspieler-Figur: {e}");
        }
    }

    private void RemoveAvatar()
    {
        _avatar?.Destroy();
        _avatar = null;
    }

    /// <summary>In OnGUI im Anwesen aufrufen.</summary>
    public void Draw(bool showStatus, string notice, string problem, bool peerIsDrafting, bool mapIsOpen)
    {
        if (_avatar != null && _player.Camera != null && !mapIsOpen) _avatar.DrawName(_player.Camera);

        var text = !_session.IsLinked ? _session.Status
            : _avatar != null ? $"Connected to {_session.PeerName}"
            : $"Connected to {_session.PeerName}, but not in the same estate yet";
        if (_session.IsLinked && peerIsDrafting) text += $"\n{_session.PeerName} is drafting a room. The door to it is locked until they are done.";
        if (_session.IsLinked && problem.Length > 0) text += "\n" + problem;
        if (notice.Length > 0)
        {
            text = showStatus && text.Length > 0 ? text + "\n" + notice : notice; // wichtig, auch bei ausgeblendetem Fenster
            showStatus = true;
        }
        if (!showStatus || text.Length == 0 || Event.current.type != EventType.Repaint) return;

        _style ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.LowerLeft, wordWrap = true };
        _style.fontSize = Mathf.RoundToInt(Screen.height * 0.017f);
        _style.normal.textColor = Color.white;
        var margin = Screen.height * 0.02f;
        var rect = new Rect(margin, Screen.height * 0.73f, // unten stehen Tastenhinweise des Spiels
            Screen.width * 0.4f, Screen.height * 0.2f);
        var old = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.8f);
        GUI.Label(new Rect(rect.x + 1.5f, rect.y + 1.5f, rect.width, rect.height), text, _style);
        GUI.color = Color.white;
        GUI.Label(rect, text, _style);
        GUI.color = old;
    }
}
