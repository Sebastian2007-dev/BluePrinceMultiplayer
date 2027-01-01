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
    private const float PeerRadius = 0.4f, PeerHeight = 1.85f; // so genau muss der Zeiger auf ihm liegen
    private const float BehindPeer = 1f; // Türen und Schalter gleich hinter ihm bleiben erreichbar
    private const int ClickLayer = 10; // alles, was das Spiel anklicken lässt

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
    private bool _inSequence; // Vorspann, Tagesende und andere Sequenzen: keine Figuren zeigen
    private PlayerPose _peer;
    private Vector3 _ownFeet; // letzte Position im laufenden Tag
    private float _ownYaw, _ownPitch;
    private bool _placed;
    private const float EntranceStart = -9f; // der Brunnen endet bei -16, die Treppe beginnt bei -4
    private const float FrozenRange = 3f; // weiter fährt keine Kamera, dann wurde die Figur versetzt
    private const float HeadHeight = 1.6f, SightInterval = 0.15f;
    private float _nextSight;
    private bool _inSight;
    private const float PuzzleView = 2.5f; // so weit reicht der Blick auf ein Rätsel

    /// <summary>Eigene Spielfigur, null wenn gerade keine da ist.</summary>
    public Transform Player => _player.Root;
    /// <summary>Letzte gemeldete Position des Mitspielers, null wenn er nicht im Anwesen ist.</summary>
    public PlayerPose? PeerPose => _session.IsLinked && !PeerIsGone && Time.realtimeSinceStartup - _lastArrival < PoseTimeout ? _peer : null;
    /// <summary>Regeln der Sitzung.</summary>
    public LobbySync Lobby { private get; set; }

    /// <summary>Tagesende der Spieler.</summary>
    public DayEnd DayEnd { private get; set; }

    /// <summary>Sitzt der Spieler im Boot oder schiebt er die Lore? Dann bewegt er sich, obwohl das Spiel ihn festhält.</summary>
    public Func<bool> IsCarried { private get; set; }
    /// <summary>Die Figur des Mitspielers setzt Schritte.</summary>
    public Action<Vector3, float, float, bool> Steps { private get; set; }
    public bool IsBeingCarried => IsCarried?.Invoke() == true;

    private bool PeerIsGone => DayEnd?.PeerIsDone == true;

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
        PeerFlies = false;
        _placed = false;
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
        _avatar?.Push(time, pose.Position, pose.Yaw, pose.Pitch);
    }

    /// <summary>Das Spiel hält die Figur an: Fenster, Rätsel, Dokumente.</summary>
    public bool IsFrozen => _player.IsFrozen;
    /// <summary>Der Mitspieler fliegt mit /freecam durch die Gegend.</summary>
    public bool PeerFlies { get; set; }

    public LocalPlayer Local => _player;
    /// <summary>Füße und Kopfhöhe der Figur des Mitspielers, null solange keine zu sehen ist.</summary>
    public Vector3? AvatarPosition => _avatar is { IsAlive: true, Invisible: false } ? _avatar.Position : null;
    public float PeerYaw => _peer.Yaw;

    public Vector3 OwnPosition => _player.Feet;
    /// <summary>Abstand zum Mitspieler in Metern, null ohne seine Position.</summary>
    public float? Distance => PeerPose is { } pose ? Vector3.Distance(pose.Position, _player.Feet) : null;

#if DEV
    public void LogAvatar() => _avatar?.LogMaterials();
    public void LogPosition() => _log.Detail($"Position: {_player.Feet.ToString("0.00")} Boden {_player.GroundName} eingefroren {_player.IsFrozen}");
    public void LogSequence() => _log.Detail($"Figur vorhanden {_avatar != null}, Sequenz {_inSequence}, unsichtbar {_avatar?.Invisible}");
    public void TestGhost(string[] args) => _avatar?.TestGhost(args);

    private PlayerPose? _testPeer;

    public void TestLook(float turn, float pitch) => _testPeer = _testPeer is { } pose ? pose with { Yaw = pose.Yaw + turn, Pitch = pitch } : null;

    public void TestPeer(float x, float z, float yaw, float y = 0f) => _testPeer = new PlayerPose(0, new Vector3(x, y, z), yaw);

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
        if (!_inEstate) return;
        if (!_session.IsLinked) { _player.Refresh(); return; } // die Befehle im Chat gehen auch allein
        var now = Time.realtimeSinceStartup;

        if (_player.Refresh())
        {
            // Am Tagesende fährt das Spiel die Kamera durch die Gegend und als Zuschauer hängt sie am Mitspieler. Die Figur bleibt stehen.
            // Vor Computern, Rätseln und dem Teleskop schwebt die Kamera über dem Tisch, der Spieler steht noch davor.
            var away = _placed && !IsBeingCarried && (_player.IsAtPuzzle || _player.IsFrozen && Vector3.Distance(_player.Feet, _ownFeet) < FrozenRange);
            if (RoomBuilder.IsDayRunning && DayEnd?.IsResting != true && !away)
            {
                _ownFeet = _player.Feet;
                _ownYaw = _player.Yaw;
                _ownPitch = _player.Pitch;
                _placed = true;
            }
            // Zum Tagesbeginn fliegt die Kamera von weit hinten über den Brunnen. Die Figur erscheint erst kurz vor der Treppe.
            if (now >= _nextSend && (_placed || _player.Feet.z > EntranceStart))
            {
                _nextSend = now + SendInterval;
                _session.SendPose(new PlayerPose((int)(now * 1000f), _placed ? _ownFeet : _player.Feet, _placed ? _ownYaw : _player.Yaw, _placed ? _ownPitch : _player.Pitch));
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
            _log.Detail("Mitspieler sendet keine Position mehr, Figur entfernt.");
            RemoveAvatar();
            return;
        }

        try
        {
            if (Actions != null && Actions.PeerSequence != _actions)
            {
                _actions = Actions.PeerSequence;
                _avatar.Do(Actions.PeerAction, Actions.TakeGrabbed(), Actions.PeerSpot);
            }
            _inSequence = !RoomBuilder.IsDayRunning || _player.Camera == null || !_player.Camera.isActiveAndEnabled;
            var watching = DayEnd?.IsResting == true;
            var atPuzzle = !watching && _player.IsAtPuzzle; // dort versperrt eine Figur die Sicht
            _avatar.Invisible = _inSequence || PeerIsGone || atPuzzle && _player.Camera != null && Vector3.Distance(_player.Camera.transform.position, _avatar.Position + Vector3.up) < PuzzleView;
            _avatar.Flying = PeerFlies;
            var collision = !PeerFlies && !_player.IsFlying && Lobby?.Rules.Collision == true && !_session.IsSolo && !_inSequence && !atPuzzle && !watching && !PeerIsGone;
            if (_player.Camera != null) _avatar.Update(now - _clockOffset, Time.unscaledDeltaTime, _player.Camera.transform.position, collision || watching);
            _avatar.Block(collision, _player.Feet, _player.Radius);
        }
        catch (Exception e)
        {
            _log.Fault($"Mitspieler-Figur: {e}");
            _nextTry = now + RetryDelay;
            RemoveAvatar();
        }

        if (now < _nextLog || _avatar == null) return;
        _nextLog = now + LogInterval;
        _log.Detail($"Positionen: {_sent} gesendet, {_received} empfangen. Eigene {_player.Feet}, Figur {_avatar.Position}");
    }

    private void CreateAvatar(float now)
    {
        _nextTry = now + RetryDelay;
        try
        {
            var name = _session.IsSolo ? $"Echo ({EchoSeconds:0} s ago)" : _session.PeerName;
            _avatar = new RemoteAvatar(name, _log) { Steps = (feet, step, pace, quiet) => Steps?.Invoke(feet, step, pace, quiet) };
            _avatarName = name;
            if (_session.IsSolo) _avatar.ExtraDelay = EchoSeconds;
            _actions = -1;
            _log.Detail("Figur des Mitspielers erstellt.");
        }
        catch (Exception e)
        {
            _log.Fault($"Mitspieler-Figur: {e}");
        }
    }

    private void RemoveAvatar()
    {
        _avatar?.Destroy();
        _avatar = null;
    }

    /// <summary>Zeichnet den Namen des Mitspielers.</summary>
    public void Draw(string note)
    {
        if (_avatar != null && _player.Camera != null && !_avatar.Invisible && DayEnd?.IsResting != true && DayEnd?.IsClosing != true && !RoomBuilder.IsDraftOpen)
            _avatar.DrawName(_player.Camera, note, ModSettings.NameTags switch { NameTags.Off => false, NameTags.InSight => IsInSight(), _ => true }, Hud.Player(_session.IsRunningAsGuest));
    }

    /// <summary>Kopf oder Rumpf des Mitspielers sind zu sehen, keine Wand ist dazwischen.</summary>
    private bool IsInSight()
    {
        var now = Time.realtimeSinceStartup;
        if (now < _nextSight) return _inSight;
        _nextSight = now + SightInterval;
        _inSight = IsVisible(HeadHeight) || IsVisible(HeadHeight / 2f);
        return _inSight;
    }

    private bool IsVisible(float height)
    {
        var from = _player.Camera.transform.position;
        var way = _avatar.Position + Vector3.up * height - from;
        foreach (var hit in Physics.RaycastAll(from, way.normalized, way.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            if (!RemoteAvatar.IsBody(hit.transform) && !hit.transform.IsChildOf(_player.Root)) return false;
        return true;
    }

    /// <summary>Der Zeiger liegt auf dem Mitspieler, und weder eine Wand noch etwas Anklickbares ist dazwischen.</summary>
    public bool LooksAtPeer(float reach)
    {
        if (_avatar == null || _avatar.Invisible || DayEnd?.IsResting == true || _player.Camera == null) return false;
        var eye = _player.Camera.transform;
        Vector3 from = eye.position, look = eye.forward, feet = _avatar.Position;
        var flat = new Vector2(look.x, look.z);
        if (flat.sqrMagnitude < 0.01f) return false; // senkrecht nach oben oder unten
        var distance = Vector2.Dot(new Vector2(feet.x - from.x, feet.z - from.z), flat) / flat.sqrMagnitude;
        if (distance < 0f || distance > reach) return false;
        var point = from + look * distance;
        if (new Vector2(point.x - feet.x, point.z - feet.z).magnitude > PeerRadius || point.y < feet.y || point.y > feet.y + PeerHeight) return false;
        if (Physics.Raycast(from, look, distance + BehindPeer, 1 << ClickLayer, QueryTriggerInteraction.Collide)) return false; // das Spiel geht vor
        foreach (var hit in Physics.RaycastAll(from, look, distance - PeerRadius, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            if (!hit.transform.IsChildOf(_player.Root) && !RemoteAvatar.IsBody(hit.transform)) return false;
        return true;
    }
}
