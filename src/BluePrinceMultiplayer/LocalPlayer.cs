using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>Liest Position, Blickrichtung und Kamera der eigenen Spielfigur. Das Spiel hat je Bereich eine eigene.</summary>
internal sealed class LocalPlayer
{
    private const float SearchInterval = 1f;
    private const float GroundRange = 5f;

    private static readonly string[] Controllers =
    {
        "FPS Home/FPSController - Prince",
        "FPSController - Underground",
        "FPSController - Reddington",
        "FPSController - Reddington (1)",
    };

    private GameObject _player;
    private Il2Cpp.PlayMakerFSM _control;
    private CharacterController _body;
    private const float StepHeight = 0.3f;
    private float _nextSearch;

    public Camera Camera { get; private set; }
    /// <summary>Freecam: Die Füße sind dort, wo die Figur schwebt, nicht auf dem Boden darunter.</summary>
    public bool IsFlying { get; set; }
    public Transform Root => _player == null ? null : _player.transform;
    /// <summary>Halbe Breite der Spielfigur.</summary>
    public float Radius { get; private set; }
    /// <summary>Boden unter dem Spieler.</summary>
    public Vector3 Feet { get; private set; }
    public float Yaw { get; private set; }
    /// <summary>Blick nach unten ist positiv, in Grad.</summary>
    public float Pitch { get; private set; }
    public float EyeHeight { get; private set; }
    /// <summary>Zuletzt getroffene Bodenfläche, zur Fehlersuche.</summary>
    public string GroundName { get; private set; } = "";

    /// <summary>Ein Fenster oder Rätsel des Spiels hat gerade die Steuerung.</summary>
    public bool IsFrozen
    {
        get
        {
            if (_player == null) return true;
            return Control?.FsmVariables.FindFsmBool("currently frozen") is { Value: true };
        }
    }

    /// <summary>Das Spiel hat die Kamera vor ein Rätsel oder Gerät gefahren.</summary>
    public bool IsAtPuzzle => Control?.ActiveStateName is "Target Set" or "Target Set 2" or "State 3" or "State 4" or "State 5" or "State 15";

    /// <summary>Die Steuerung des Spiels für Einfrieren und Kamerafahrten.</summary>
    public Il2Cpp.PlayMakerFSM Control
    {
        get
        {
            if (_player == null) return null;
            if (_control != null) return _control;
            foreach (var fsm in _player.GetComponents<Il2Cpp.PlayMakerFSM>())
                if (fsm.FsmVariables.FindFsmBool("currently frozen") != null) return _control = fsm;
            return null;
        }
    }

    public bool Refresh()
    {
        if (_player == null || !_player.activeInHierarchy || Camera == null)
        {
            if (Time.realtimeSinceStartup < _nextSearch || !Search())
                return false;
        }

        var eye = Camera.transform.position;
        // Beim Springen oder über Lücken bleibt die letzte Augenhöhe gültig.
        if (!IsFlying && TryGround(eye, out var ground))
        {
            // An Rändern (etwa am Pool) trägt das Spiel den Spieler auf unsichtbaren Flächen, der sichtbare Boden darunter liegt tiefer.
            if (_body != null && _body.enabled && _body.isGrounded && _body.bounds.min.y is var sole && sole - ground.y is > StepHeight and < GroundRange) ground.y = sole;
            Feet = ground;
            EyeHeight = eye.y - ground.y;
        }
        else Feet = new Vector3(eye.x, eye.y - EyeHeight, eye.z);
        Yaw = Camera.transform.eulerAngles.y;
        Pitch = Mathf.DeltaAngle(0f, Camera.transform.eulerAngles.x);
        return true;
    }

    /// <summary>Boden unter oder knapp über einer Position, sonst die Position selbst.</summary>
    public Vector3 Ground(Vector3 position) => TryGround(position + Vector3.up, out var ground) ? ground : position;

    /// <summary>Nächste Fläche darunter. Die eigene Figur besteht aus mehreren Collidern und zählt nicht als Boden.</summary>
    private bool TryGround(Vector3 from, out Vector3 ground)
    {
        ground = default;
        var best = float.MaxValue;
        foreach (var hit in Physics.RaycastAll(from, Vector3.down, GroundRange, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            if (hit.distance >= best || hit.transform.IsChildOf(_player.transform) || RemoteAvatar.IsBody(hit.transform)) continue;
            best = hit.distance;
            ground = hit.point;
            GroundName = hit.transform.name;
            if (GroundName == SunkenFloor && VisibleFloor(hit.transform) is { } visible) ground.y = Mathf.Max(ground.y, visible);
        }
        return best < float.MaxValue;
    }

    private const string SunkenFloor = "Sanctum Collider", SunkenFloorMesh = "_STATIC/LAYER 7/Floor";
    private Renderer _sunkenFloor;

    /// <summary>Im Inner Sanctum läuft man im Spiel gut 25 cm unter dem sichtbaren Boden. Allein fällt das nicht auf, eine Figur stünde bis über die Knöchel darin.</summary>
    private float? VisibleFloor(Transform collider)
    {
        if (_sunkenFloor == null) _sunkenFloor = collider.parent?.parent?.Find(SunkenFloorMesh)?.GetComponent<Renderer>();
        return _sunkenFloor == null ? null : _sunkenFloor.bounds.max.y;
    }

    private bool Search()
    {
        _nextSearch = Time.realtimeSinceStartup + SearchInterval;
        _player = null;
        _control = null;
        Camera = null;
        foreach (var path in Controllers)
        {
            var candidate = GameObject.Find(path);
            if (candidate == null) continue;
            var camera = candidate.GetComponentInChildren<Camera>();
            if (camera == null) continue;
            _player = candidate;
            Camera = camera;
            _body = candidate.GetComponent<CharacterController>();
            Radius = _body is { } body ? body.radius * candidate.transform.lossyScale.x : 0.5f;
            return true;
        }
        return false;
    }
}
