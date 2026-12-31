using System;
using Il2Cpp;
using Il2CppRewired;
using MelonLoader;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityStandardAssets.Characters.FirstPerson;

namespace BluePrinceMultiplayer;

/// <summary>Durch Wände fliegen, zum Testen. Die Figur fliegt selbst mit, der Mitspieler sieht sie also an der richtigen Stelle.</summary>
internal sealed class FreeCam
{
    private const float Speed = 6f, Fast = 20f, AreaInterval = 1f, GroundSearch = 4f, HoldSeconds = 0.7f;
    private const string Net = "MESH SAFETY NET";

    private readonly PlayerSync _players;
    private readonly MelonLogger.Instance _log;
    private Transform _player;
    private FirstPersonController _controller;
    private CharacterController _body;
    private Vector3 _start;
    private bool _yCheck;
    private float _nextAreas, _heldUntil;
    private Action _afterHold;
    private Vector3 _from, _at;

    /// <summary>Am Ziel eines Sprungs war kein Boden, der Spieler steht wieder am alten Platz.</summary>
    public Action NoGround { private get; set; }

    public bool IsOn { get; private set; }

    public FreeCam(PlayerSync players, MelonLogger.Instance log)
    {
        _players = players;
        _log = log;
    }

    public void SceneLoaded()
    {
        IsOn = false;
        _player = null;
        _heldUntil = 0f;
        _afterHold = null;
        _players.Local.IsFlying = false;
    }

    private bool Find()
    {
        if (_players.Player is not { } player || player == null) return false;
        if (_player == player && _body != null) return true;
        _player = player;
        _controller = player.GetComponent<FirstPersonController>();
        _body = player.GetComponent<CharacterController>();
        return _controller != null && _body != null;
    }

    /// <summary>Liefert false, wenn es hier keine Spielfigur gibt.</summary>
    public bool Set(bool on)
    {
        if (on == IsOn) return true;
        if (!Find()) return false;
        if (on)
        {
            _start = _player.position;
            if (_heldUntil == 0f) Detach();
        }
        IsOn = on;
        if (on) return true;
        // Über dem Nichts oder mitten im Gelände fiele man ins Bodenlose.
        if (!HasGround()) MoveTo(_start);
        if (_heldUntil == 0f) Attach();
        return true;
    }

    /// <summary>Boden auf der ganzen Breite der Figur. Auf einer Türschwelle vor einem leeren Feld rutschte sie sonst ab.</summary>
    private bool HasGround()
    {
        var width = Mathf.Max(_players.Local.Radius, 0.3f);
        return IsGround(Vector3.zero) && IsGround(Vector3.forward * width) && IsGround(Vector3.back * width) && IsGround(Vector3.left * width) && IsGround(Vector3.right * width);
    }

    private bool IsGround(Vector3 beside)
    {
        foreach (var hit in Physics.RaycastAll(_player.position + beside, Vector3.down, GroundSearch, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            if (!hit.transform.IsChildOf(_player) && !RemoteAvatar.IsBody(hit.transform) && hit.transform.name != Net) return true;
        return false;
    }

    private void Detach()
    {
        _at = _player.position;
        _yCheck = _controller.EnableYCheck;
        _controller.EnableYCheck = false;
        _body.enabled = false;
        SafetyNet(false);
        _players.Local.IsFlying = true;
    }

    private void Attach()
    {
        _controller.EnableYCheck = _yCheck;
        _body.enabled = true;
        SafetyNet(true);
        _players.Local.IsFlying = false;
    }

    /// <summary>Unter der Karte liegt eine Fläche, die den Tag beendet, sobald der Spieler sie berührt.</summary>
    private static void SafetyNet(bool on)
    {
        if (GameObject.Find(Net) is not { } net || net == null) return;
        foreach (var part in net.GetComponents<Collider>()) part.enabled = on;
    }

    /// <summary>Versetzt die Figur. Danach schwebt sie kurz, bis der Boden am Ziel da ist.</summary>
    public bool Teleport(Vector3 feet, float yaw, Action arrived = null)
    {
        if (!Find()) return false;
        ShowAreas(feet);
        if (_heldUntil == 0f) _from = _player.position;
        if (!IsOn && _heldUntil == 0f) Detach();
        _controller.ForcePosition(feet + Vector3.up * EyeRoom, Quaternion.Euler(0f, yaw, 0f));
        MoveFeet(feet); // das Spiel selbst setzt ihn nicht höher als 6 m
        _heldUntil = Time.realtimeSinceStartup + HoldSeconds;
        _afterHold = arrived;
        return true;
    }

    private const float EyeRoom = 1.2f; // so hoch sitzt der Ursprung der Figur über ihren Füßen

    public void MoveFeet(Vector3 feet) => MoveTo(feet + Vector3.up * EyeRoom);

    private void MoveTo(Vector3 position)
    {
        _at = position;
        _player.position = position;
        Physics.SyncTransforms();
    }

    /// <summary>Das Spiel schaltet den Körper in jedem Bild wieder ein und ließe ihn fallen. Was es in diesem Bild bewegt hat, gilt nicht.</summary>
    public void LateUpdate()
    {
        if (!IsOn && _heldUntil == 0f || _player == null || _controller == null) return;
        _controller.m_MoveDir = Vector3.zero; // sonst sammelt sich Fallgeschwindigkeit an
        if (_player.position == _at) return;
        _player.position = _at;
        Physics.SyncTransforms();
    }

    /// <param name="listens">Der Spieler tippt nicht und kein Fenster hat die Steuerung.</param>
    public void Update(bool listens, bool dayRunning)
    {
        if (!IsOn && _heldUntil == 0f) return;
        if (_player == null || _body == null) { SceneLoaded(); return; }
        var now = Time.realtimeSinceStartup;
        if (_heldUntil > 0f)
        {
            if (now < _heldUntil) { if (_body.enabled) _body.enabled = false; return; }
            _heldUntil = 0f;
            var arrived = _afterHold;
            _afterHold = null;
            arrived?.Invoke();
            if (!IsOn)
            {
                // Wer aus der Welt fällt, dessen Tag ist zu Ende.
                if (!HasGround())
                {
                    MoveTo(_from);
                    NoGround?.Invoke();
                }
                Attach();
                return;
            }
        }
        if (!dayRunning) { Set(false); return; }
        if (_body.enabled) _body.enabled = false; // das Spiel schaltet sie nach manchen Kamerafahrten wieder ein
        if (now >= _nextAreas)
        {
            _nextAreas = now + AreaInterval;
            ShowAreas(_player.position);
        }
        if (!listens || _players.Local.Camera is not { } camera || camera == null) return;
        var eye = camera.transform;
        var way = eye.forward * Axis(_controller.rewiredRefMoveVertical, KeyCode.W, KeyCode.S) + eye.right * Axis(_controller.rewiredRefMoveHorizontal, KeyCode.D, KeyCode.A);
        if (Input.GetKey(KeyCode.Space)) way += Vector3.up;
        if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.C)) way += Vector3.down;
        if (way.sqrMagnitude < 0.0001f) return;
        MoveTo(_at + Vector3.ClampMagnitude(way, 1f) * ((Input.GetKey(KeyCode.LeftShift) ? Fast : Speed) * Time.unscaledDeltaTime));
    }

    private static float Axis(string action, KeyCode more, KeyCode less)
    {
        try { if (ReInput.isReady) return ReInput.players.GetPlayer(0).GetAxis(action); }
        catch (Exception) { } // die Belegung kennt die Aktion nicht
        return (Input.GetKey(more) ? 1f : 0f) - (Input.GetKey(less) ? 1f : 0f);
    }

    // ---- Bereiche

    private const float Cellar = -2f;
    private const float HouseWest = 9f, HouseEast = 61f, HouseSouth = 9f, HouseNorth = 101f;

    /// <summary>
    /// Gelände und Keller sind ausgeschaltet, bis man durch bestimmte Stellen läuft. Wer fliegt oder versetzt wird, kommt daran
    /// nicht vorbei und fiele am Ziel ins Leere.
    /// </summary>
    private static void ShowAreas(Vector3 place)
    {
        var below = place.y < Cellar;
        if (!below && place.x is > HouseWest and < HouseEast && place.z is > HouseSouth and < HouseNorth) return;
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (!scene.isLoaded) continue;
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name == "TERRAIN")
                {
                    if (!root.activeSelf) root.SetActive(true);
                    Show(root.transform, 3);
                }
                else if (root.name == "UNDERGROUND" && below) Show(root.transform, 2);
            }
        }
    }

    private static void Show(Transform parent, int depth)
    {
        for (var i = 0; i < parent.childCount; i++)
        {
            var child = parent.GetChild(i);
            if (!child.gameObject.activeSelf && (child.name.StartsWith("_CULLABLE") || child.name.Contains("(Cullable)") || child.name is "_CLIFF TO CULL" or "_GROTTO")) child.gameObject.SetActive(true);
            if (depth > 1) Show(child, depth - 1);
        }
    }
}
