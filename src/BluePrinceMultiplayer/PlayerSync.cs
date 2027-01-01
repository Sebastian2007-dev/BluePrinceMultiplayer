using System;
using System.Collections.Generic;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>Schickt die eigene Position an die Mitspieler und zeigt deren Figuren im Anwesen.</summary>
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

    private sealed class Peer
    {
        public int Slot;
        public RemoteAvatar Avatar;
        public string AvatarName;
        public int Actions; // zuletzt gezeigte Handlung
        public float NextTry, LastArrival = float.MinValue, ClockOffset = float.MaxValue, NextSight;
        public int LastTime = int.MinValue, Received;
        public PlayerPose Pose;
        public bool Flies, InSight;
    }

    private readonly Peer[] _peers = new Peer[Net.Router.Slots]; // nach Platz, null: niemand
    private bool _inEstate;
    private float _nextSend, _nextLog;
    private int _sent;
    private bool _inSequence; // Vorspann, Tagesende und andere Sequenzen: keine Figuren zeigen
    private Vector3 _ownFeet; // letzte Position im laufenden Tag
    private float _ownYaw, _ownPitch;
    private bool _placed;
    private const float EntranceStart = -9f; // der Brunnen endet bei -16, die Treppe beginnt bei -4
    private const float FrozenRange = 3f; // weiter fährt keine Kamera, dann wurde die Figur versetzt
    private const float HeadHeight = 1.6f, SightInterval = 0.15f;
    private const float PuzzleView = 2.5f; // so weit reicht der Blick auf ein Rätsel

    /// <summary>Eigene Spielfigur, null wenn gerade keine da ist.</summary>
    public Transform Player => _player.Root;
    /// <summary>Letzte gemeldete Position dieses Mitspielers, null wenn er nicht im Anwesen ist.</summary>
    public PlayerPose? PoseOf(int slot) => _peers[slot] is { } peer && !IsGone(slot) && Time.realtimeSinceStartup - peer.LastArrival < PoseTimeout ? peer.Pose : null;

    /// <summary>Alle Mitspieler, die gerade im Anwesen sind.</summary>
    public IEnumerable<(int Slot, PlayerPose Pose)> Poses
    {
        get
        {
            for (var slot = 0; slot < _peers.Length; slot++)
                if (PoseOf(slot) is { } pose) yield return (slot, pose);
        }
    }
    /// <summary>Regeln der Sitzung.</summary>
    public LobbySync Lobby { private get; set; }

    /// <summary>Tagesende der Spieler.</summary>
    public DayEnd DayEnd { private get; set; }

    /// <summary>Sitzt der Spieler im Boot oder schiebt er die Lore? Dann bewegt er sich, obwohl das Spiel ihn festhält.</summary>
    public Func<bool> IsCarried { private get; set; }
    /// <summary>Die Figur dieses Mitspielers setzt Schritte.</summary>
    public Action<int, Vector3, float, float, bool> Steps { private get; set; }
    public bool IsBeingCarried => IsCarried?.Invoke() == true;

    private bool IsGone(int slot) => DayEnd?.IsDone(slot) == true;

    /// <summary>Was die Mitspieler gerade tun.</summary>
    public ActionSync Actions { private get; set; }

    public PlayerSync(SteamSession session, MelonLogger.Instance log)
    {
        _session = session;
        _log = log;
        _session.PoseReceived += OnPose;
        _session.Joined += slot => { Forget(slot); _peers[slot] = new Peer { Slot = slot }; };
        _session.Left += player => Forget(player.Slot);
    }

    /// <summary>Beim Szenenwechsel aufrufen: Die alte Figur ist mit der Szene verschwunden.</summary>
    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _placed = false;
        foreach (var peer in _peers)
        {
            if (peer == null) continue;
            peer.Flies = false;
            RemoveAvatar(peer);
        }
    }

    /// <summary>Zeitbasis und Figur gehören zu dem, der vorher auf diesem Platz war.</summary>
    private void Forget(int slot)
    {
        if (_peers[slot] is { } peer) RemoveAvatar(peer);
        _peers[slot] = null;
    }

    private void OnPose(int slot, PlayerPose pose, float age)
    {
        // Unzuverlässige Nachrichten können sich überholen.
        if (_peers[slot] is not { } peer || pose.Milliseconds <= peer.LastTime) return;
        peer.LastTime = pose.Milliseconds;
        peer.Pose = pose;
        peer.Received++;
        peer.LastArrival = Time.realtimeSinceStartup - age; // die Ankunft zählt, nicht das Bild, in dem sie verarbeitet wird

        // Die Uhren beider PCs laufen getrennt. Die schnellste Nachricht bestimmt den Abstand.
        var time = pose.Milliseconds / 1000f;
        peer.ClockOffset = Mathf.Min(peer.ClockOffset + ClockDrift, peer.LastArrival - time);
        peer.Avatar?.Push(time, pose.Position, pose.Yaw, pose.Pitch);
    }

    /// <summary>Das Spiel hält die Figur an: Fenster, Rätsel, Dokumente.</summary>
    public bool IsFrozen => _player.IsFrozen;
    /// <summary>Dieser Mitspieler fliegt mit /freecam durch die Gegend.</summary>
    public void SetFlies(int slot, bool flies) { if (_peers[slot] is { } peer) peer.Flies = flies; }

    public LocalPlayer Local => _player;
    /// <summary>Füße der Figur dieses Mitspielers, null solange keine zu sehen ist.</summary>
    public Vector3? AvatarOf(int slot) => slot >= 0 && _peers[slot]?.Avatar is { IsAlive: true, Invisible: false } avatar ? avatar.Position : null;
    public bool AnyAvatar => Array.Exists(_peers, peer => peer?.Avatar is { IsAlive: true, Invisible: false });
    public float YawOf(int slot) => slot < 0 ? 0f : _peers[slot]?.Pose.Yaw ?? 0f;

    public Vector3 OwnPosition => _player.Feet;
    /// <summary>Abstand zu diesem Mitspieler in Metern, null ohne seine Position.</summary>
    public float? DistanceTo(int slot) => slot >= 0 && PoseOf(slot) is { } pose ? Vector3.Distance(pose.Position, _player.Feet) : null;

#if DEV
    private RemoteAvatar FirstAvatar => Array.Find(_peers, peer => peer?.Avatar != null)?.Avatar;
    public void LogAvatar() => FirstAvatar?.LogMaterials();
    public void LogPosition() => _log.Detail($"Position: {_player.Feet.ToString("0.00")} Boden {_player.GroundName} eingefroren {_player.IsFrozen}");
    public void LogSequence() => _log.Detail($"Figuren: {string.Join(", ", System.Linq.Enumerable.Select(_session.Others, player => $"{player.Slot} {player.Name} da {_peers[player.Slot]?.Avatar != null} bei {AvatarOf(player.Slot)?.ToString("0.0")}"))}, Sequenz {_inSequence}");
    public void TestGhost(string[] args) => FirstAvatar?.TestGhost(args);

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
        if (_testPeer is { } test)
            for (var i = 0; i < _session.Others.Count; i++) // mehrere stehen nebeneinander
                OnPose(_session.Others[i].Slot, test with { Milliseconds = (int)(Time.realtimeSinceStartup * 1000f), Position = test.Position + Quaternion.Euler(0f, test.Yaw, 0f) * Vector3.right * (i == 0 ? 0f : i % 2 == 1 ? 1.1f : -1.1f) }, 0f);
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
            foreach (var peer in _peers)
                if (peer != null && peer.Avatar == null && now - peer.LastArrival < PoseTimeout && now >= peer.NextTry)
                {
                    CreateAvatar(peer, now);
                    break; // höchstens eine je Bild
                }
        }

        _inSequence = !RoomBuilder.IsDayRunning || _player.Camera == null || !_player.Camera.isActiveAndEnabled;
        foreach (var peer in _peers)
            if (peer?.Avatar != null) UpdateAvatar(peer, now);
        if (now < _nextLog) return;
        _nextLog = now + LogInterval;
        foreach (var peer in _peers)
            if (peer?.Avatar != null) _log.Detail($"Positionen: {_sent} gesendet, {peer.Received} von Platz {peer.Slot}. Eigene {_player.Feet}, Figur {peer.Avatar.Position}");
    }

    private void UpdateAvatar(Peer peer, float now)
    {
        var avatar = peer.Avatar;
        if (!_session.IsSolo && peer.AvatarName != _session.NameOf(peer.Slot))
        {
            RemoveAvatar(peer); // hat sich umbenannt
            peer.NextTry = 0f;
            return;
        }
        if (!avatar.IsAlive || now - peer.LastArrival > PoseTimeout)
        {
            _log.Detail($"Platz {peer.Slot} sendet keine Position mehr, Figur entfernt.");
            RemoveAvatar(peer);
            return;
        }

        try
        {
            if (Actions?.Of(peer.Slot) is { } doing && doing.Sequence != peer.Actions)
            {
                peer.Actions = doing.Sequence;
                avatar.Do(doing.Act, doing.TakeGrabbed(), doing.Spot);
            }
            var gone = IsGone(peer.Slot);
            var watching = DayEnd?.IsResting == true;
            var atPuzzle = !watching && _player.IsAtPuzzle; // dort versperrt eine Figur die Sicht
            avatar.Invisible = _inSequence || gone || atPuzzle && _player.Camera != null && Vector3.Distance(_player.Camera.transform.position, avatar.Position + Vector3.up) < PuzzleView;
            avatar.Flying = peer.Flies;
            var collision = !peer.Flies && !_player.IsFlying && Lobby?.Rules.Collision == true && !_session.IsSolo && !_inSequence && !atPuzzle && !watching && !gone;
            if (_player.Camera != null) avatar.Update(now - peer.ClockOffset, Time.unscaledDeltaTime, _player.Camera.transform.position, collision || watching);
            avatar.Block(collision, _player.Feet, _player.Radius);
        }
        catch (Exception e)
        {
            _log.Fault($"Mitspieler-Figur: {e}");
            peer.NextTry = now + RetryDelay;
            RemoveAvatar(peer);
        }
    }

    private void CreateAvatar(Peer peer, float now)
    {
        peer.NextTry = now + RetryDelay;
        try
        {
            var name = _session.IsSolo ? $"Echo ({EchoSeconds:0} s ago)" : _session.NameOf(peer.Slot);
            peer.Avatar = new RemoteAvatar(name, _log) { Steps = (feet, step, pace, quiet) => Steps?.Invoke(peer.Slot, feet, step, pace, quiet) };
            peer.AvatarName = name;
            if (_session.IsSolo) peer.Avatar.ExtraDelay = EchoSeconds;
            peer.Actions = -1;
            _log.Detail($"Figur für Platz {peer.Slot} erstellt.");
        }
        catch (Exception e)
        {
            _log.Fault($"Mitspieler-Figur: {e}");
        }
    }

    private static void RemoveAvatar(Peer peer)
    {
        peer.Avatar?.Destroy();
        peer.Avatar = null;
    }

    /// <summary>Zeichnet die Namen der Mitspieler, dazu je Platz eine Zeile darunter.</summary>
    public void Draw(Func<int, string> note)
    {
        foreach (var peer in _peers)
            if (peer?.Avatar != null) Draw(peer, note(peer.Slot));
    }

    private void Draw(Peer peer, string note)
    {
        if (_player.Camera != null && !peer.Avatar.Invisible && DayEnd?.IsResting != true && DayEnd?.IsClosing != true && !RoomBuilder.IsDraftOpen)
            peer.Avatar.DrawName(_player.Camera, note, ModSettings.NameTags switch { NameTags.Off => false, NameTags.InSight => IsInSight(peer), _ => true }, Hud.Player(peer.Slot));
    }

    /// <summary>Kopf oder Rumpf des Mitspielers sind zu sehen, keine Wand ist dazwischen.</summary>
    private bool IsInSight(Peer peer)
    {
        var now = Time.realtimeSinceStartup;
        if (now < peer.NextSight) return peer.InSight;
        peer.NextSight = now + SightInterval;
        peer.InSight = IsVisible(peer.Avatar, HeadHeight) || IsVisible(peer.Avatar, HeadHeight / 2f);
        return peer.InSight;
    }

    private bool IsVisible(RemoteAvatar avatar, float height)
    {
        var from = _player.Camera.transform.position;
        var way = avatar.Position + Vector3.up * height - from;
        foreach (var hit in Physics.RaycastAll(from, way.normalized, way.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            if (!RemoteAvatar.IsBody(hit.transform) && !hit.transform.IsChildOf(_player.Root)) return false;
        return true;
    }

    /// <summary>Platz des Mitspielers, auf dem der Zeiger liegt, sonst -1. Weder eine Wand noch etwas Anklickbares ist dazwischen.</summary>
    public int LooksAt(float reach)
    {
        if (DayEnd?.IsResting == true || _player.Camera == null) return -1;
        int found = -1;
        var nearest = float.MaxValue;
        foreach (var peer in _peers)
        {
            if (peer?.Avatar is not { Invisible: false } avatar || (avatar.Position - _player.Feet).sqrMagnitude is var away && away >= nearest || !LooksAt(avatar, reach)) continue;
            nearest = (avatar.Position - _player.Feet).sqrMagnitude;
            found = peer.Slot;
        }
        return found;
    }

    private bool LooksAt(RemoteAvatar avatar, float reach)
    {
        var eye = _player.Camera.transform;
        Vector3 from = eye.position, look = eye.forward, feet = avatar.Position;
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
