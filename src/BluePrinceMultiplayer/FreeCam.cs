using System;
using System.Collections.Generic;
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
        _shown.Clear();
        _drawn.Clear();
        _parts = null;
        SilenceSpace(false);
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
        SilenceSpace(on);
        if (on) return true;
        DrawAll(false);
        if (!_players.IsFrozen) _controller.m_CanMove = true;
        // Über dem Nichts oder mitten im Gelände fiele man ins Bodenlose.
        if (!HasGround())
        {
            ShowAreas(_start);
            MoveTo(_start);
        }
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
        FreezeSteps(true);
        _players.Local.IsFlying = true;
    }

    private void Attach()
    {
        _controller.EnableYCheck = _yCheck;
        _body.enabled = true;
        SafetyNet(true);
        FreezeSteps(false);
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
#if DEV
        Measure();
#endif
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
                    ShowAreas(_from);
                    MoveTo(_from);
                    NoGround?.Invoke();
                }
                Attach();
                return;
            }
        }
        if (!dayRunning) { Set(false); return; }
        _controller.m_CanMove = false; // sonst läuft die Figur unter den Tasten mit, samt Schritten zu hören
        if (_body.enabled) _body.enabled = false; // das Spiel schaltet sie nach manchen Kamerafahrten wieder ein
        if (now >= _nextAreas)
        {
            _nextAreas = now + AreaInterval;
            ShowAreas(_player.position);
            DrawAll(!IsInRoom(_player.position));
        }
        if (!listens || _players.Local.Camera is not { } camera || camera == null) return;
        var eye = camera.transform;
        var way = eye.forward * Axis(_controller.rewiredRefMoveVertical, KeyCode.W, KeyCode.S) + eye.right * Axis(_controller.rewiredRefMoveHorizontal, KeyCode.D, KeyCode.A);
        if (Input.GetKey(KeyCode.Space)) way += Vector3.up;
        if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.C)) way += Vector3.down;
#if DEV
        if (Time.realtimeSinceStartup < _driveUntil) way = eye.forward * _drive.x + eye.right * _drive.y + Vector3.up * _drive.z;
#endif
        if (way.sqrMagnitude < 0.0001f) return;
        MoveTo(_at + Vector3.ClampMagnitude(way, 1f) * ((Input.GetKey(KeyCode.LeftShift) ? Fast : Speed) * Time.unscaledDeltaTime));
    }

#if DEV
    private Vector3 _drive; // vorwärts, rechts, hoch
    private float _driveUntil;
    private int _frames, _enabled;
    private float _worst, _bob, _slowest, _total;

    public void Drive(Vector3 way, float seconds) { _drive = way; _driveUntil = Time.realtimeSinceStartup + seconds; }

    private void Measure()
    {
        _frames++;
        _slowest = Mathf.Max(_slowest, Time.unscaledDeltaTime);
        _total += Time.unscaledDeltaTime;
        if (_body.enabled) _enabled++;
        _worst = Mathf.Max(_worst, Vector3.Distance(_player.position, _at));
        if (_players.Local.Camera is { } camera && camera != null) _bob = Mathf.Max(_bob, Vector3.Distance(camera.transform.position, _player.position));
        if (_frames < 120) return;
        _log.Msg($"Flug: Bilder {_frames} in {_total:0.00} s, längstes {_slowest * 1000f:0} ms, Körper an {_enabled}, verschoben {_worst:0.000}, Kameraabstand {_bob:0.000}, bei {_at.ToString("0.0")}, darf gehen {_controller.m_CanMove}, frei {_controller.IsFreeCam}");
        _frames = _enabled = 0;
        _worst = _bob = _slowest = _total = 0f;
    }
#endif

    private static float Axis(string action, KeyCode more, KeyCode less)
    {
        try { if (ReInput.isReady) return ReInput.players.GetPlayer(0).GetAxis(action); }
        catch (Exception) { } // die Belegung kennt die Aktion nicht
        return (Input.GetKey(more) ? 1f : 0f) - (Input.GetKey(less) ? 1f : 0f);
    }

    // ---- Bereiche

    private const float Cellar = -2f, Roof = 7f;
    private const float HouseWest = 9f, HouseEast = 61f, HouseSouth = 9f, HouseNorth = 101f;
    private readonly List<GameObject> _shown = new();

    /// <summary>
    /// Gelände und Keller sind ausgeschaltet, bis man durch bestimmte Stellen läuft. Wer fliegt oder versetzt wird, kommt daran
    /// nicht vorbei und fiele am Ziel ins Leere. Zurück im Haus geht wieder aus, was hier eingeschaltet wurde.
    /// </summary>
    private void ShowAreas(Vector3 place)
    {
        var below = place.y < Cellar;
        if (!below && place.y < Roof && place.x is > HouseWest and < HouseEast && place.z is > HouseSouth and < HouseNorth)
        {
            foreach (var part in _shown)
                if (part != null) part.SetActive(false);
            _shown.Clear();
            return;
        }
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (!scene.isLoaded) continue;
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name == "TERRAIN")
                {
                    Show(root);
                    ShowChildren(root.transform, 3);
                }
                else if (root.name == "UNDERGROUND" && below) ShowChildren(root.transform, 2);
            }
        }
    }

    private void Show(GameObject part)
    {
        if (part.activeSelf) return;
        part.SetActive(true);
        if (!_shown.Contains(part)) _shown.Add(part);
    }

    private void ShowChildren(Transform parent, int depth)
    {
        for (var i = 0; i < parent.childCount; i++)
        {
            var child = parent.GetChild(i);
            if (child.name.StartsWith("_CULLABLE") || child.name.Contains("(Cullable)") || child.name is "_CLIFF TO CULL" or "_GROTTO") Show(child.gameObject);
            if (depth > 1) ShowChildren(child, depth - 1);
        }
    }

    // ---- Ansicht

    private readonly Dictionary<Culler, CullingState> _drawn = new();
    private Il2CppSystem.Collections.Generic.List<EnvironmentPart> _parts;

    private static bool IsInRoom(Vector3 place) =>
        place.y is > Cellar and < Roof && RoomSync.TileAt(place) is > 0 and var tile
        && GridManager.Instance?.GetRoom((tile - 1) % RoomPlacement.Columns, (tile - 1) / RoomPlacement.Columns) != null;

    /// <summary>
    /// Das Spiel zeichnet nur, was man von einem Raum aus sehen kann, und lädt die Landschaft erst an bestimmten Stellen.
    /// Außerhalb der Räume soll man das ganze Haus und das Gelände sehen.
    /// </summary>
    private void DrawAll(bool on)
    {
        if (!on)
        {
            if (_drawn.Count == 0 && _parts == null) return;
            foreach (var (culler, state) in _drawn)
                if (culler != null) culler.CullingType = state;
            _drawn.Clear();
            if (_parts != null && EnvironmentManager.Instance is { } manager && manager != null) manager.ActivateCinematicTrigger(_parts, false);
            _parts = null;
            return;
        }
        // Immer wieder, denn unterwegs kommen neue Räume und Gebiete dazu.
        foreach (var culler in UnityEngine.Object.FindObjectsOfType<Culler>())
            if (culler.CullingType != CullingState.Forced_on)
            {
                _drawn.TryAdd(culler, culler.CullingType);
                culler.CullingType = CullingState.Forced_on;
            }
        if (_parts != null || EnvironmentManager.Instance is not { } environment || environment == null) return;
        _parts = new Il2CppSystem.Collections.Generic.List<EnvironmentPart>();
        foreach (var part in UnityEngine.Object.FindObjectsOfType<EnvironmentPart>())
            if (part.transform.root.name == "TERRAIN") _parts.Add(part);
        environment.ActivateCinematicTrigger(_parts, true);
        _log.Detail($"Freecam zeigt alles: {_drawn.Count} Räume und Gebiete, {_parts.Count} Teile der Landschaft.");
    }

    // ---- Was das Spiel solange lassen soll

    private const string StepsObject = "__SYSTEM/HUD/Steps", StepFreeze = "StepFreeze";
    private readonly List<ActionElementMap> _silenced = new();
    private bool _stepFreeze;

    /// <summary>Fliegen und Springen kosten keine Schritte. Ohne Schritte wäre der Tag vorbei.</summary>
    private void FreezeSteps(bool on)
    {
        if (Fsms.Find(StepsObject)?.FsmVariables.FindFsmBool(StepFreeze) is not { } freeze) return;
        if (on) _stepFreeze = freeze.Value;
        freeze.Value = on || _stepFreeze;
    }

    /// <summary>Die Leertaste schaltet im Spiel auch Anzeigen um, beim Fliegen heißt sie nur "hoch".</summary>
    private void SilenceSpace(bool on)
    {
        try
        {
            foreach (var entry in _silenced) entry.enabled = true;
            _silenced.Clear();
            if (!on || !ReInput.isReady) return;
            foreach (var map in new Il2CppSystem.Collections.Generic.List<ControllerMap>(ReInput.players.GetPlayer(0).controllers.maps.GetAllMaps(ControllerType.Keyboard)))
                foreach (var entry in map.GetElementMaps())
                    if (entry.keyCode == KeyCode.Space && entry.enabled)
                    {
                        entry.enabled = false;
                        _silenced.Add(entry);
                    }
        }
        catch (Exception e) { _log.Fault($"Freecam, Leertaste: {e}"); }
    }
}
