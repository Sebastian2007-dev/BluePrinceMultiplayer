using System;
using System.Collections.Generic;
using Il2Cpp;
using MelonLoader;
using UnityEngine;
using NQ = System.Numerics.Quaternion;
using NV = System.Numerics.Vector3;

namespace BluePrinceMultiplayer;

/// <summary>
/// Sichtbare Figur eines anderen Spielers. Kopiert Simon aus der geladenen Intro-Szene des eigenen Spiels.
/// Bekommt nur Positionen und Blickrichtungen über <see cref="Push"/>, egal ob vom Netzwerk oder aus einem Test.
/// </summary>
internal sealed class RemoteAvatar
{
    private const string TemplateName = "Simon Carrying luggage_Shot_01_Simon_v02";
    private const string BodyMesh = "Simon body"; // hängt an allen Knochen der Figur
    private const string Back = "DEF-spine.003", Bag = "DEF-bag_main", Hat = "DEF-hat_main", Eye = "DEF-eye.L";
    private const string MotionData = "Motions.bin";
    private const float InterpolationDelay = 0.15f;
    private const float TeleportDistance = 6f;
    private const float EyeLevel = 1.68f; // Augenhöhe in Metern wie die Kamera des Spiels, damit alle Spieler gleich groß sind
    private const float MeshScale = 100f; // Mesh-Einheit zu Meter. Fest, weil die Vorlage in der Szene vergrößert ist und die Bewegungen in Metern rechnen
    private const float Sole = -0.000083f; // Unterkante der Schuhe im Raum des Meshes
    private const float GhostFrom = 0.9f, GhostFull = 0.4f; // Abstand in Metern, ab dem die Figur durchsichtig wird und bei dem sie fast verschwunden ist
    private const float InsideRadius = 0.25f; // bei Kollision erst, wenn man in ihr steckt
    private const float ClearSpeed = 5f; // von sichtbar zu durchsichtig in 1/5 Sekunde
    private const float DepthUntil = 0.6f; // danach stünde die Figur als Umriss in den Spiegelungen auf dem Boden
    private const float LeastOpacity = 0.05f; // mitten in der Figur bleibt nur ein Hauch von ihr
    private
#if DEV
        static string
#else
        const string
#endif
        GhostShader = "Bequest_v20/Bequest Standard (Detail) Transparent (Dusty)";
    private const string DepthShader = "Standard";
    private const int GhostQueue = 3000;
    private const float NameDistance = 40f;
    private const float FadeSeconds = 0.25f;
    private const string GrabHand = "DEF-hand.R";
    private const float GrabFrom = 0.42f, GrabUntil = 0.9f; // Anteil der Bewegung, in dem der Gegenstand in der Hand liegt

    private struct Snapshot { public float Time; public Vector3 Position; public float Yaw, Pitch; }

    private static Motions _motions; // für alle Figuren gleich, wird vor jedem Gebrauch neu gemischt

    private readonly MelonLogger.Instance _log;
    private readonly string _name;
    private readonly List<Snapshot> _snapshots = new();

    private GameObject _root;
    private Transform _facing;
    private Transform[] _moving; // Reihenfolge wie Motions.Bones
    private Transform _pelvis;
    private SkinnedMeshRenderer[] _renderers;
    private float _height = 1.7f, _baseScale = 1f, _size = 1f;
    private readonly float[] _weights = new float[6];
    private Vector3 _velocity; // gegenüber der Blickrichtung: x rechts, z vorn
    private float _step, _stand, _walk, _yaw, _turning;
    private float _soleHeight;
    private bool _hidden, _ghost;
    private float _clear; // 0: deckend, 1: so durchsichtig wie möglich
    private Material[][] _solidMaterials, _ghostMaterials;
    private SkinnedMeshRenderer[] _depth; // Kopien der Teile, nur an, solange die Figur durchsichtig ist
    private readonly List<Material> _made = new(), _glass = new();
    private readonly Dictionary<string, Transform> _hands = new();
    private Motions.Act _act;
    private float _actTime, _fade = 1f;
    private Station _station; // Platz, an dem die Handlung stattfindet
    private bool _away; // die Figur steht nicht dort, wo der Spieler gemeldet ist
    private Vector3 _real, _at;
    private float _atYaw, _lifted;
    private bool _known;
    private Prop _box;
    private Vector3 _petHand; // dort wäre die Hand beim Streicheln ohne aufrechten Körper
    private Quaternion _petPalm;
    private NQ[] _last, _fadeFrom, _standing; // zuletzt gezeigte Haltung und die, aus der gerade übergeblendet wird
    private NV _lastPelvis, _fadePelvis;
    private Prop _prop;
    private CapsuleCollider _body;
    private const float BodyRadius = 0.3f;
    private const int BodyLayer = 0; // die Spielfigur stößt nicht an jede Ebene; Klicks prüft das Spiel nur auf Ebene 10
    private const float SqueezeDistance = 0.85f; // näher als dieser Anteil heißt ineinander, dann nicht festhalten

    private const string EyeBone = Eye, Palm = "DEF-f_middle.01.R", Waist = "DEF-spine.001", Neck = "DEF-spine.005", Head = "DEF-spine.006", LeftHand = "DEF-hand.L";
    private const float MaxStationDistance = 4.5f, Near = 0.45f, Hurry = 1.4f, TurnSpeed = 420f, LiftSpeed = 1.4f;
    private const float LowHead = 0.58f; // darunter geht die Figur beim Streicheln in die Hocke
    private const string Box = "Crate B";
#if DEV
    public static readonly float[] Hold = { 0.30f, 0.09f, 0.0f, 0.14f, 0.06f, 0.07f, 18f, 0.24f, 1.5f, 0.7f, 0.4f };
#else
    private static readonly float[] Hold = { 0.30f, 0.09f, 0.0f, 0.14f, 0.06f, 0.07f, 18f, 0.24f, 1.5f, 0.7f, 0.4f };
#endif
    private const float BoxFrom = 0.12f, BoxWidth = 0.8f, MaxLift = 0.9f;
#if DEV
    public static float[] Tune = { 0.66f, 0.115f, 0.13f, 0.33f, 0.05f, 0.0f };
#else
    private static readonly float[] Tune = { 0.66f, 0.115f, 0.13f, 0.33f, 0.05f, 0.0f };
#endif

    /// <summary>Wo eine Handlung stattfindet: Tastatur, Okular, Grabstelle oder Tier, und wohin man dabei schaut.</summary>
    public readonly record struct Spot(Vector3 Point, float Yaw)
    {
        /// <summary>Richtung des Rohrs am Teleskop.</summary>
        public Vector3 Along { get; init; }
    }

    private sealed class Station
    {
        public Motions.Act Act;
        public Vector3 Position;
        public float Yaw, Lift;
        public float Lean; // so weit beugt sich der Oberkörper vor, in Grad
        public float Upright; // so weit bleibt die Figur beim Streicheln aufrecht stehen, 0 bis 1
        public Vector3 Left, Right; // so weit müssen die Hände gegenüber der Bewegung verschoben werden
        public bool Begun, Leaves;
    }

    public RemoteAvatar(string name, MelonLogger.Instance log)
    {
        _name = name;
        _log = log;
        try { Build(); }
        catch
        {
            Destroy();
            throw;
        }
    }

    private const string RootName = "BPMP Spieler ";
    public static bool IsBody(Transform transform) => transform.name.StartsWith(RootName);

    public bool IsAlive => _root != null;
    public Vector3 Position => _root.transform.position;
    /// <summary>Zusätzliche Verzögerung in Sekunden, für das Echo im Solo-Test.</summary>
    public float ExtraDelay { get; set; }
    /// <summary>Gehtempo, bei dem die Füße nicht rutschen.</summary>
    public float WalkSpeed => _motions.Speed(Motions.Move.Walk) * _baseScale * _size;
    public float RunSpeed => _motions.Speed(Motions.Move.Run) * _baseScale * _size;
    /// <summary>Test: bewegen ohne Ortswechsel, x rechts, z vorn.</summary>
    public Vector3 Treadmill { get; set; }
    /// <summary>Test: Figur nicht zeichnen.</summary>
    public bool Invisible { get; set; }

    public float Size
    {
        set
        {
            _size = value;
            ApplyScale();
        }
    }

    private void Build()
    {
        var template = FindTemplate() ?? throw new InvalidOperationException("Simon figure not found. This only works in the estate.");

        // Inaktiver Elternknoten: Die Kopie darf vor dem Aufräumen keine Spiellogik starten.
        _root = new GameObject(RootName + _name);
        _root.SetActive(false);
        _facing = new GameObject("Ausrichtung").transform;
        _facing.SetParent(_root.transform, false);

        var copy = UnityEngine.Object.Instantiate(template.gameObject, _facing);
        Strip(copy);
        copy.transform.localPosition = Vector3.zero;
        copy.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f); // im Mesh ist z oben und -y vorn
        copy.transform.localScale = Vector3.one * MeshScale;
        copy.SetActive(true);

        _renderers = copy.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        foreach (var renderer in _renderers)
        {
            // Sonst blendet Unity die Figur wegen der Grenzen aus der Intro-Szene aus.
            renderer.updateWhenOffscreen = true;
            renderer.enabled = true;
            renderer.gameObject.SetActive(true);
        }

        UnityEngine.Object.DestroyImmediate(copy.GetComponent<Animator>());
        Rig(MeshScale);
        _stand = UnityEngine.Random.value; // mehrere Figuren sollen nicht im Gleichtakt atmen
        _root.SetActive(true);
        Pose();
    }

    /// <summary>
    /// Bringt die Figur in die Ruhelage ihres Meshes und verbindet sie mit den Bewegungen.
    /// Rucksack und Hut hängen im Spiel an der Wurzel und werden vom Intro einzeln bewegt; hier folgen sie dem Rücken.
    /// </summary>
    private void Rig(float scale)
    {
        var body = Array.Find(_renderers, renderer => renderer.name == BodyMesh) ?? throw new InvalidOperationException("Mesh fehlt: " + BodyMesh);
        var bones = body.bones;
        var bindPoses = body.sharedMesh.bindposes;
        if (bones.Length != bindPoses.Length) throw new InvalidOperationException("The skeleton does not match the mesh.");

        var names = new string[bones.Length];
        var index = new Dictionary<int, int>();
        for (var i = 0; i < bones.Length; i++)
        {
            names[i] = bones[i].name;
            index[bones[i].GetInstanceID()] = i;
        }
        int Bone(string name) => Array.IndexOf(names, name) is var i and >= 0 ? i : throw new InvalidOperationException("Knochen fehlt: " + name);
        bones[Bone(Bag)].SetParent(bones[Bone(Back)], false);
        bones[Bone(Hat)].SetParent(bones[Bone(Bag)], false);

        var parents = new int[bones.Length];
        var rotations = new NQ[bones.Length];
        var positions = new NV[bones.Length];
        for (var i = 0; i < bones.Length; i++)
        {
            parents[i] = bones[i].parent != null && index.TryGetValue(bones[i].parent.GetInstanceID(), out var parent) ? parent : -1;
            var rest = bindPoses[i].inverse;
            var forward = rest.GetColumn(2);
            var up = rest.GetColumn(1);
            var rotation = Quaternion.LookRotation(new Vector3(forward.x, forward.y, forward.z), new Vector3(up.x, up.y, up.z));
            rotations[i] = new NQ(rotation.x, rotation.y, rotation.z, rotation.w);
            positions[i] = new NV(rest.m03, rest.m13, rest.m23);
        }
        for (var i = 0; i < bones.Length; i++)
        {
            var rotation = rotations[i];
            var position = positions[i];
            if (parents[i] >= 0)
            {
                var inverse = NQ.Conjugate(rotations[parents[i]]);
                rotation = inverse * rotation;
                position = NV.Transform(position - positions[parents[i]], inverse);
            }
            bones[i].SetLocalPositionAndRotation(new Vector3(position.X, position.Y, position.Z), new Quaternion(rotation.X, rotation.Y, rotation.Z, rotation.W));
        }

        if (_motions == null)
        {
            using var stream = typeof(RemoteAvatar).Assembly.GetManifestResourceStream(MotionData) ?? throw new InvalidOperationException(MotionData + " fehlt im Mod.");
            _motions = new Motions(stream, names, parents, rotations, positions);
        }
        _moving = Array.ConvertAll(_motions.Bones, i => bones[i]);
        _pelvis = bones[_motions.PelvisBone];
        _last = new NQ[_moving.Length];
        _fadeFrom = new NQ[_moving.Length];
        _standing = new NQ[_moving.Length];
        foreach (var side in new[] { "DEF-hand.L", GrabHand }) _hands[side] = bones[Bone(side)];
        _hands[GrabHand + "/Mitte"] = bones[Bone(Palm)];
        foreach (var name in new[] { Palm, Palm.Replace(".R", ".L"), "DEF-upper_arm.L", "DEF-upper_arm.R", "DEF-forearm.L", "DEF-forearm.R", EyeBone, Waist, Neck, Head, "DEF-thigh.L", "DEF-shin.L", "DEF-foot.L", "DEF-thigh.R", "DEF-shin.R", "DEF-foot.R" }) _hands[name] = bones[Bone(name)];

        var eyes = (positions[Bone(Eye)].Z - Sole) * scale;
        _baseScale = Mathf.Clamp(EyeLevel / eyes, 0.3f, 3f);
        _height = EyeLevel * 1.1f;
        _soleHeight = Sole * scale;
        ApplyScale();
        _log.Detail($"Figur: {bones.Length} Knochen, {_moving.Length} bewegt, Augen {eyes:0.00}, Maßstab {_baseScale:0.00}, Gehen {WalkSpeed:0.00}, Rennen {RunSpeed:0.00} m/s");
    }

    private static Animator FindTemplate()
    {
        foreach (var animator in Resources.FindObjectsOfTypeAll<Animator>())
            if (animator.gameObject.name == TemplateName && animator.runtimeAnimatorController != null) return animator;
        return null;
    }

    private static void Strip(GameObject copy)
    {
        foreach (var fsm in copy.GetComponentsInChildren<PlayMakerFSM>(true)) UnityEngine.Object.DestroyImmediate(fsm);
        foreach (var camera in copy.GetComponentsInChildren<Camera>(true)) UnityEngine.Object.DestroyImmediate(camera);
        foreach (var collider in copy.GetComponentsInChildren<Collider>(true)) UnityEngine.Object.DestroyImmediate(collider);
        // Nicht zum Körper gehörende Teile wie der Koffer sind einfache Meshes.
        foreach (var renderer in copy.GetComponentsInChildren<MeshRenderer>(true)) renderer.enabled = false;
    }

    /// <summary>Neuer bekannter Zustand. Position ist der Boden unter dem Spieler, yaw die Blickrichtung in Grad.</summary>
    public void Push(float time, Vector3 position, float yaw, float pitch = 0f)
    {
        _snapshots.Add(new Snapshot { Time = time, Position = position, Yaw = yaw, Pitch = pitch });
    }

    /// <summary>
    /// Beginnt eine Handlung, None beendet sie. item: der dabei gegriffene Gegenstand, gehört danach der Figur.
    /// Mit einem Ort läuft die Figur erst dorthin.
    /// </summary>
    public void Do(Motions.Act act, Prop item = null, Spot? spot = null)
    {
        if (act == Motions.Act.None && _station != null)
        {
            // Kurze Handlungen laufen zu Ende, auch wenn die Figur noch unterwegs war.
            if (!_motions.IsLoop(_station.Act)) { _station.Leaves = true; return; }
            LeaveStation();
        }
        else if (act != Motions.Act.None && spot is { } place && _known && Plan(act, place) is { } station)
        {
            if (_station != null && _station.Act == station.Act && _station.Begun && _motions.IsLoop(act)) return;
            Perform(Motions.Act.None);
            _box?.Destroy();
            _box = null;
            _station = station;
            _away = true;
            return;
        }
        else if (_station != null) LeaveStation();
        Perform(act, item, spot);
    }

    private void LeaveStation()
    {
        _station = null;
        _box?.Destroy();
        _box = null;
    }

    /// <summary>Wo die Figur stehen muss, damit Hände, Auge oder Werkzeug an der richtigen Stelle sind.</summary>
    private Station Plan(Motions.Act act, Spot spot)
    {
        var turn = Quaternion.Euler(0f, spot.Yaw, 0f);
        var height = spot.Point.y - _real.y;
        if (act == Motions.Act.Pet && height < LowHead) act = Motions.Act.PetLow;
        var station = new Station { Act = act, Yaw = spot.Yaw };
        Vector3 reach;
        switch (act)
        {
            case Motions.Act.Terminal:
                reach = Vector3.forward * Tune[0];
                foreach (var side in new[] { -1f, 1f })
                {
                    var keys = turn * new Vector3(side * Tune[1], Tune[2], Tune[0] - Tune[3]) + Vector3.up * height;
                    var shift = keys - turn * Sample(act, 0.25f, side < 0f ? LeftHand : GrabHand);
                    if (side < 0f) station.Left = shift;
                    else station.Right = shift;
                }
                break;
            case Motions.Act.Telescope:
                reach = Sample(act, 0f, EyeBone) + new Vector3(Tune[5], 0f, Tune[4]);
                station.Lift = Mathf.Clamp(height - reach.y, 0f, MaxLift);
                if (spot.Along == Vector3.zero) break;
                // Die linke Hand stützt das Rohr von unten, die rechte liegt seitlich am Okular.
                var eye = Sample(act, 0f, EyeBone);
                station.Left = spot.Along * Hold[0] + Vector3.down * Hold[1] + turn * Vector3.left * Hold[2] - turn * (Sample(act, 0f, LeftHand) - eye);
                station.Right = spot.Along * Hold[3] + Vector3.down * Hold[4] + turn * Vector3.right * Hold[5] - turn * (Sample(act, 0f, GrabHand) - eye);
                break;
            case Motions.Act.Pet or Motions.Act.PetLow:
                reach = Sample(act, 0.5f, Palm);
                station.Right = Vector3.up * (height + 0.06f - reach.y);
                if (act == Motions.Act.Pet) station.Upright = Upright(station.Right.y);
                break;
            case Motions.Act.Dig or Motions.Act.Jackhammer when _motions.ToolOf(act) is { } tool:
                // Stiel vom Griff aus verlängern, bis er den Boden erreicht
                var hand = Sample(act, act == Motions.Act.Dig ? 0.36f : 0f, tool.Hand, new Vector3(tool.Position.X, tool.Position.Y, tool.Position.Z));
                var tip = Sample(act, act == Motions.Act.Dig ? 0.36f : 0f, tool.Hand, ToolEnd(tool)) - hand;
                reach = tip.y < -0.05f ? hand - tip * (hand.y / tip.y) : Vector3.forward * 0.5f;
                break;
            default: return null;
        }
        reach.y = 0f;
        station.Position = new Vector3(spot.Point.x, _real.y, spot.Point.z) - turn * reach;
        var way = station.Position - _real;
        way.y = 0f;
        if (act is Motions.Act.Pet or Motions.Act.PetLow)
        {
            // Vor dem Gatter im Kennel stehen bleiben und den Arm darüber strecken
            var back = KeepClear(station.Position, turn * Vector3.forward);
            if (back > 0.05f)
            {
                if (act == Motions.Act.PetLow)
                {
                    // Hinter einer Wand hockt niemand, er greift von oben hinein
                    station.Act = act = Motions.Act.Pet;
                    reach = Sample(act, 0.5f, Palm);
                    station.Right = Vector3.up * (height + 0.06f - reach.y);
                    station.Upright = Upright(station.Right.y);
                    reach.y = 0f;
                    station.Position = new Vector3(spot.Point.x, _real.y, spot.Point.z) - turn * reach;
                    back = KeepClear(station.Position, turn * Vector3.forward);
                }
                station.Upright = Mathf.Max(station.Upright, Hold[10]); // sonst hängt der Kopf im Gatter
                station.Lean = Hold[6] * (1f - station.Upright / Hold[9]);
            }
            station.Position -= turn * Vector3.forward * back;
            station.Right += turn * Vector3.forward * back;
        }
        return way.magnitude > MaxStationDistance ? null : station;
    }

    /// <summary>
    /// Die Bewegung ist für ein Tier in Kniehöhe gemacht. Steht es aufrecht am Gatter, richtet sich die Figur so weit
    /// auf, wie der Kopf höher liegt. Sonst beugt sie sich mit dem eigenen Kopf in den des Tiers.
    /// </summary>
    private static float Upright(float higher) => Mathf.Clamp(higher * Hold[8], 0f, Hold[9]);

    private const float PetSearch = 1.2f, OnTop = 0.09f; // die Hand liegt oben auf dem Kopf, nicht im Gesicht

    /// <summary>Wie weit die Figur zurücktreten muss, damit sie nicht in einem Zaun oder Möbel steht. Das Tier selbst zählt nicht.</summary>
    private float KeepClear(Vector3 place, Vector3 forward)
    {
        var back = 0f;
        foreach (var height in new[] { 0.35f, 0.6f })
            foreach (var hit in Physics.RaycastAll(place - forward * PetSearch + Vector3.up * height, forward, PetSearch + Hold[7], Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (IsBody(hit.transform) || hit.transform.GetComponentInParent<CharacterController>() != null || Animals.IsMatch(PathOf(hit.transform))) continue;
                back = Mathf.Max(back, PetSearch + Hold[7] - hit.distance);
#if DEV
                _log.Detail($"Beim Streicheln im Weg: {PathOf(hit.transform)} in {hit.distance:0.00}");
#endif
            }
        return Mathf.Min(back, 0.6f);
    }

    private static readonly System.Text.RegularExpressions.Regex Animals = new("Dog_(?!stall)|Cat|Armature|Crow_", System.Text.RegularExpressions.RegexOptions.None);

    private static string PathOf(Transform part)
    {
        var path = part.name;
        while ((part = part.parent) != null) path = part.name + "/" + path;
        return path;
    }

    private static Vector3 ToolEnd(Motions.Tool tool)
    {
        var end = new Quaternion(tool.Rotation.X, tool.Rotation.Y, tool.Rotation.Z, tool.Rotation.W) * Vector3.up * tool.Scale;
        return new Vector3(tool.Position.X, tool.Position.Y, tool.Position.Z) + end;
    }

    /// <summary>Ort eines Körperteils während einer Handlung, gegenüber den Füßen und der Blickrichtung.</summary>
    private Vector3 Sample(Motions.Act act, float phase, string bone, Vector3 offset = default)
    {
        var weights = new float[_weights.Length];
        weights[0] = 1f;
        _motions.Blend(weights, 0f, 0f);
        _motions.Overlay(act, phase, 1f);
        Apply();
        return _root.transform.InverseTransformPoint(_hands[bone].TransformPoint(offset));
    }

    /// <summary>Führt die Figur zu ihrem Platz und danach zurück zum Spieler.</summary>
    private void Travel(ref Vector3 position, ref float yaw, float speed, float deltaTime)
    {
        _real = position;
        _known = true;
        if (!_away)
        {
            _at = position;
            _atYaw = yaw;
            _lifted = 0f;
            return;
        }
        var goal = _station?.Position ?? position;
        var goalYaw = _station?.Yaw ?? yaw;
        var way = goal - _at;
        way.y = 0f;
        var distance = way.magnitude;
        if (distance > TeleportDistance)
        {
            LeaveStation();
            _away = false;
            _at = position;
            _atYaw = yaw;
            return;
        }
        var pace = Mathf.Max(WalkSpeed * (distance > Hurry ? 1.5f : 0.9f), _station == null ? speed * 1.3f : 0f) * deltaTime;
        var there = distance <= pace;
        _at = there ? new Vector3(goal.x, _at.y, goal.z) : _at + way / distance * pace;
        _at.y = Mathf.Lerp(_at.y, goal.y, 1f - Mathf.Exp(-10f * deltaTime));
        _atYaw = Mathf.MoveTowardsAngle(_atYaw, distance > Near ? Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg : goalYaw, TurnSpeed * deltaTime);
        var arrived = there && Mathf.Abs(Mathf.DeltaAngle(_atYaw, goalYaw)) < 3f;
        if (_station == null)
        {
            _lifted = Mathf.MoveTowards(_lifted, 0f, LiftSpeed * deltaTime);
            if (arrived && _lifted == 0f) _away = false;
        }
        else if (arrived && !_station.Begun)
        {
            _station.Begun = true;
            if (_station.Lift > BoxFrom)
            {
                _box = Prop.Sized(Box, new Vector3(BoxWidth, _station.Lift, BoxWidth));
                _box?.Place(new Vector3(goal.x, goal.y, goal.z), Quaternion.Euler(0f, goalYaw, 0f), 0);
            }
            Perform(_station.Act);
        }
        if (_station is { Begun: true }) _lifted = Mathf.MoveTowards(_lifted, _station.Lift, LiftSpeed * deltaTime);
        _box?.Show(1f - _clear, _hidden);
        position = _at + Vector3.up * _lifted;
        yaw = _atYaw;
    }

    // ---- Blick, Ziel der Hand, Füße

    /// <summary>Füße, Schrittphase, Tempo (1 gehen, 2 rennen), leise.</summary>
    public Action<Vector3, float, float, bool> Steps { private get; set; }

    private const float HeadLimit = 50f, BodyTurn = 260f;
    private float _bodyYaw, _headYaw, _pitch, _look = 1f;
    private bool _turns, _faced;

    /// <summary>Im Stehen schaut erst der Kopf zur Seite. Der Körper dreht sich nach, wenn es zu weit wird oder die Figur etwas tut.</summary>
    private void TurnBody(ref float yaw, float deltaTime)
    {
        if (_away || !_faced || Flying)
        {
            _faced = true;
            _bodyYaw = yaw;
            _headYaw = Mathf.MoveTowards(_headYaw, 0f, BodyTurn * deltaTime);
            return;
        }
        var apart = Mathf.DeltaAngle(_bodyYaw, yaw);
        if (_walk > 0.1f || _act != Motions.Act.None || Mathf.Abs(apart) > HeadLimit) _turns = true;
        if (_turns)
        {
            _bodyYaw = Mathf.MoveTowardsAngle(_bodyYaw, yaw, Mathf.Max(BodyTurn, Mathf.Abs(apart) * (_walk > 0.1f ? 14f : 5f)) * deltaTime);
            if (Mathf.Abs(Mathf.DeltaAngle(_bodyYaw, yaw)) < 2f && _walk <= 0.1f) _turns = false;
        }
        _headYaw = Mathf.Clamp(Mathf.DeltaAngle(_bodyYaw, yaw), -75f, 75f);
        yaw = _bodyYaw;
    }

    private void Look(float pitch, float deltaTime)
    {
        _pitch = Mathf.Lerp(_pitch, Mathf.Clamp(pitch, -55f, 55f), 1f - Mathf.Exp(-14f * deltaTime));
        // Wer etwas tut, schaut auf seine Hände. Das steckt schon in der Bewegung.
        var free = _act is Motions.Act.None or Motions.Act.Sit or Motions.Act.Push or Motions.Act.Press or Motions.Act.Door || _act >= Motions.Act.Wave && _act <= Motions.Act.Beckon;
        _look = Mathf.MoveTowards(_look, free ? 1f : 0f, deltaTime * 4f);
    }

    private void TurnHead()
    {
        if (_look <= 0f && Mathf.Abs(_headYaw) < 0.5f) return;
        var right = _root.transform.right;
        foreach (var (bone, share) in new[] { (Neck, 0.4f), (Head, 0.5f) })
        {
            var part = _hands[bone];
            part.rotation = Quaternion.AngleAxis(_headYaw * share, Vector3.up) * Quaternion.AngleAxis(_pitch * _look * share, right) * part.rotation;
        }
    }

    private Vector3? _aim;       // dort fasst die Hand hin
    private Vector3 _aimHand;    // dort wäre sie ohne Ziel, gegenüber den Füßen
    private const float FingerLength = 0.07f;

    private static bool Aims(Motions.Act act) => act is >= Motions.Act.Door and <= Motions.Act.Lid or Motions.Act.Tinker or Motions.Act.Light or Motions.Act.Give or Motions.Act.Point
        or Motions.Act.Grab or Motions.Act.Pull or Motions.Act.Twist or Motions.Act.Spin;
    private static bool UsesBoth(Motions.Act act) => act is Motions.Act.Valve or Motions.Act.Lid;

    private void Aim(Motions.Act act, Spot? spot)
    {
        _aim = null;
        if (spot is not { } place || !Aims(act)) return;
        _aimHand = Sample(act, act is Motions.Act.Lever or Motions.Act.Pull ? 0.36f : act == Motions.Act.Lid ? 0.3f : 0.48f, Palm);
        if (UsesBoth(act)) _aimHand.x = 0f; // das Ziel liegt zwischen den Händen
        _aim = place.Point;
    }

    /// <summary>Zieht die Hand in der Mitte der Bewegung zu dem, was der andere angeklickt hat.</summary>
    private void ReachAim()
    {
        if (_aim is not { } goal || _act == Motions.Act.None) return;
        var weight = _motions.IsLoop(_act) ? Mathf.SmoothStep(0f, 1f, _fade) : Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.06f, 0.34f, _actTime)) * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.66f, 0.94f, _actTime)));
        if (weight <= 0f) return;
        var root = _root.transform;
        var hand = root.TransformPoint(_aimHand);
        var way = goal - hand;
        if (_act == Motions.Act.Point)
        {
            // Der Arm ist gestreckt: nur die Richtung zählt
            var shoulder = _hands["DEF-upper_arm.R"].position;
            way = shoulder + (goal - shoulder).normalized * Vector3.Distance(shoulder, hand) - hand;
        }
        else if (Vector3.Dot(goal - root.position, root.forward) < 0.05f) return; // hinter ihm
        else way -= (goal - hand).normalized * Mathf.Min(FingerLength, way.magnitude);
        // Was tief liegt, erreicht niemand nur mit den Armen
        var lean = Mathf.Clamp((-way.y - 0.15f) * 85f, 0f, 46f) * weight;
        if (lean > 0f)
        {
            var before = _hands[GrabHand].position;
            Crouch(Mathf.Clamp((-way.y - 0.22f) * 0.9f, 0f, 0.34f) * weight);
            _hands[Waist].rotation = Quaternion.AngleAxis(lean, root.right) * _hands[Waist].rotation;
            var moved = _hands[GrabHand].position - before;
            way = way * weight - moved;
        }
        else way *= weight;
        Reach("R", way);
        if (UsesBoth(_act) || _act == Motions.Act.Tinker) Reach("L", way);
#if DEV
        if (weight > 0.999f && Time.realtimeSinceStartup > _measured)
        {
            _measured = Time.realtimeSinceStartup + 1f;
            _log.Detail($"Griff {_act} bei {_actTime:0.00}: Hand {Vector3.Distance(_hands[Palm].position, goal):0.000} m vom Ziel, vorgebeugt {lean:0}°");
        }
#endif
    }

    /// <summary>Senkt den Körper, die Füße bleiben stehen.</summary>
    private void Crouch(float depth)
    {
        if (depth < 0.005f) return;
        _pelvis.position -= Vector3.up * depth;
        foreach (var side in new[] { "L", "R" }) Reach(_hands["DEF-thigh." + side], _hands["DEF-shin." + side], _hands["DEF-foot." + side], Vector3.up * depth);
    }

    private const float StepLimit = 0.3f, AnkleSearch = 0.45f;
    private readonly float[] _footLift = new float[2];
    private float _sink;

    /// <summary>Stellt jeden Fuß auf seine eigene Stufe. Liegt eine tiefer, geht das Becken mit hinunter.</summary>
    private void PlantFeet()
    {
        var root = _root.transform.position;
        var smooth = 1f - Mathf.Exp(-16f * Time.unscaledDeltaTime);
        var plants = !Flying && !_away && _act is not (Motions.Act.Sit or Motions.Act.PetLow) && Mathf.Abs(_root.transform.position.y - _real.y) < 0.02f;
        for (var i = 0; i < 2; i++)
        {
            var lift = 0f;
            var foot = _hands[i == 0 ? "DEF-foot.L" : "DEF-foot.R"].position;
            if (plants && Physics.Raycast(new Vector3(foot.x, root.y + AnkleSearch, foot.z), Vector3.down, out var hit, AnkleSearch + StepLimit, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                && !IsBody(hit.transform) && hit.normal.y > 0.6f && hit.transform.name != SunkenFloor && hit.transform.GetComponentInParent<CharacterController>() == null)
                lift = hit.point.y - root.y;
            if (Mathf.Abs(lift) > StepLimit || Mathf.Abs(lift) < 0.012f) lift = 0f;
            _footLift[i] = Mathf.Lerp(_footLift[i], lift, smooth);
        }
        _sink = Mathf.Min(0f, Mathf.Min(_footLift[0], _footLift[1]));
        if (_sink > -0.004f && Mathf.Max(_footLift[0], _footLift[1]) < 0.004f) return;
        _pelvis.position += Vector3.up * _sink;
        for (var i = 0; i < 2; i++)
        {
            var side = i == 0 ? "L" : "R";
            var shift = _footLift[i] - _sink;
#if DEV
            if (Time.realtimeSinceStartup > _measured + 1f) { if (i == 1) _measured = Time.realtimeSinceStartup; _log.Detail($"Fuß {side}: Boden {_footLift[i]:0.000}, Becken {_sink:0.000}"); }
#endif
            if (Mathf.Abs(shift) > 0.002f) Reach(_hands["DEF-thigh." + side], _hands["DEF-shin." + side], _hands["DEF-foot." + side], Vector3.up * shift);
        }
    }
    private const string SunkenFloor = "Sanctum Collider"; // dort läuft man unter dem sichtbaren Boden

    private float _idle, _nextIdle = 25f;

    /// <summary>Wer lange nur dasteht, schaut auf die Uhr oder lockert die Schultern. Das zeigt jeder für sich, es geht nicht übers Netz.</summary>
    private void Idle(float deltaTime)
    {
        var fidgets = _act is Motions.Act.Watch or Motions.Act.Stretch;
        if (_walk > 0.05f || _station != null || Flying || _act != Motions.Act.None && !fidgets)
        {
            _idle = 0f;
            if (fidgets) { _actTime = 1f; Perform(Motions.Act.None); }
            return;
        }
        if (fidgets || (_idle += deltaTime) < _nextIdle) return;
        _idle = 0f;
        _nextIdle = UnityEngine.Random.Range(22f, 55f);
        Perform(UnityEngine.Random.value < 0.4f ? Motions.Act.Watch : Motions.Act.Stretch);
    }

    /// <summary>Was die Figur dabei hält: Blatt, Schlüssel oder Karte.</summary>
    private void TakeUp(Motions.Act act)
    {
        if (act == Motions.Act.Read)
        {
            _prop = Prop.Paper(new Vector2(0.25f, 0.33f));
            if (_prop == null) return;
            Vector3 left = Sample(act, 0f, Palm.Replace(".R", ".L")), right = Sample(act, 0f, Palm), eyes = Sample(act, 0f, EyeBone);
            var middle = (left + right) / 2f + Vector3.up * 0.045f;
            Carry(LeftHand, middle, Quaternion.LookRotation((middle - eyes).normalized + Vector3.forward * 0.55f, Vector3.up));
            return;
        }
        var source = Prop.Find(act == Motions.Act.Unlock ? "SILVER KEY" : "KEYCARD") ?? (act == Motions.Act.Swipe ? Prop.Find("Keycard") : null);
        _prop = source == null ? null : Prop.FromItem(source.transform);
        if (_prop == null) return;
        var tip = Sample(act, 0.5f, GrabHand + "/Mitte");
        var wrist = Sample(act, 0.5f, GrabHand);
        Carry(GrabHand, tip + (tip - wrist).normalized * 0.05f, act == Motions.Act.Unlock ? Quaternion.Euler(-90f, 0f, 0f) : Quaternion.Euler(0f, 90f, 0f));
    }

    /// <summary>Hängt den Gegenstand so an die Hand, wie er in der gerade berechneten Haltung im Raum liegen soll.</summary>
    private void Carry(string bone, Vector3 position, Quaternion rotation)
    {
        var hand = _hands[bone];
        _prop.Attach(hand, hand.InverseTransformPoint(_root.transform.TransformPoint(position)), Quaternion.Inverse(hand.rotation) * _root.transform.rotation * rotation, 1f / hand.lossyScale.x, _renderers[0].gameObject.layer);
    }

    /// <summary>Verschiebt eine Hand. Schulter und Ellbogen folgen, die Hand behält ihre Haltung.</summary>
    private void Reach(string side, Vector3 shift) => Reach(_hands["DEF-upper_arm." + side], _hands["DEF-forearm." + side], _hands["DEF-hand." + side], shift);

    private static void Reach(Transform upper, Transform lower, Transform hand, Vector3 shift)
    {
        Vector3 a = upper.position, b = lower.position, c = hand.position, goal = c + shift;
        var keep = hand.rotation;
        float first = Vector3.Distance(a, b), second = Vector3.Distance(b, c), length = Mathf.Clamp(Vector3.Distance(a, goal), Mathf.Abs(first - second) + 0.01f, (first + second) * 0.995f);
        var axis = Vector3.Cross(b - a, c - a).normalized;
        if (axis == Vector3.zero) return;
        float Angle(float opposite, float x, float y) => Mathf.Acos(Mathf.Clamp((x * x + y * y - opposite * opposite) / (2f * x * y), -1f, 1f)) * Mathf.Rad2Deg;
        var bend = Angle(second, first, length) - Vector3.Angle(b - a, c - a);
        upper.rotation = Quaternion.AngleAxis(-bend, axis) * upper.rotation;
        // Der Unterarm zeigt danach vom neuen Ellbogen in die Länge, die das Ziel braucht
        var elbow = lower.position;
        var wrist = a + (c - a).normalized * length;
        lower.rotation = Quaternion.FromToRotation(hand.position - elbow, wrist - elbow) * lower.rotation;
        upper.rotation = Quaternion.FromToRotation(hand.position - a, goal - a) * upper.rotation;
        hand.rotation = keep;
    }

    private void ReachStation()
    {
        if (_station is not { Begun: true } || _act != _station.Act) return;
        var weight = Mathf.SmoothStep(0f, 1f, _fade);
        if (_act is Motions.Act.Pet or Motions.Act.PetLow) weight = Mathf.SmoothStep(0f, 1f, Mathf.Min(_actTime, 1f - _actTime) / 0.13f);
        if (_station.Left != Vector3.zero) Reach("L", _station.Left * weight);
        var shift = _station.Right * weight;
        if (_station.Upright > 0f)
        {
            // Die Hand streichelt wie in der ganzen Bewegung, der übrige Körper steht fast normal da
            if (_station.Lean > 0f) _hands[Waist].rotation = Quaternion.AngleAxis(_station.Lean * weight, _root.transform.right) * _hands[Waist].rotation;
            var hand = _hands[GrabHand];
            shift = (_petHand + _station.Right + Vector3.up * OnTop * _station.Upright - hand.position) * weight;
            var palm = Quaternion.Slerp(hand.rotation, _petPalm, weight);
            Reach("R", shift);
            hand.rotation = palm;
            return;
        }
        if (_station.Lean > 0f)
        {
            var goal = _hands[GrabHand].position + shift;
            _hands[Waist].rotation = Quaternion.AngleAxis(_station.Lean * weight, _root.transform.right) * _hands[Waist].rotation;
            shift = goal - _hands[GrabHand].position;
        }
        if (shift != Vector3.zero) Reach("R", shift);
    }

    private void Perform(Motions.Act act, Prop item = null, Spot? spot = null)
    {
        if (act == Motions.Act.None && _act != Motions.Act.None && !_motions.IsLoop(_act) && _actTime is > 0.02f and < 0.97f && _walk < 0.5f) { item?.Destroy(); return; } // kurze Handlungen laufen zu Ende
        _prop?.Destroy();
        _prop = null;
        if (act != Motions.Act.None && _motions.ToolOf(act) is { } tool)
        {
            _prop = Prop.FromTool(tool);
            if (_prop == null) _log.Detail($"Werkzeug nicht gefunden: {tool.Name}");
            _prop?.Attach(_hands[tool.Hand], new Vector3(tool.Position.X, tool.Position.Y, tool.Position.Z),
                new Quaternion(tool.Rotation.X, tool.Rotation.Y, tool.Rotation.Z, tool.Rotation.W), tool.Scale, _renderers[0].gameObject.layer);
        }
        else if (act is Motions.Act.Grab or Motions.Act.Eat && item != null)
        {
            _prop = item;
            item = null;
            var hand = _hands[GrabHand];
            var fingers = hand.InverseTransformPoint(_hands[GrabHand + "/Mitte"].position);
            _prop.Attach(hand, fingers * 1.1f, Quaternion.identity, 1f / hand.lossyScale.x, _renderers[0].gameObject.layer);
        }
        else if (act is Motions.Act.Read or Motions.Act.Unlock or Motions.Act.Swipe) TakeUp(act);
        item?.Destroy();
        Aim(act, spot);
        if (act == _act && act == Motions.Act.None) return;
        _act = act;
        _actTime = 0f;
        Array.Copy(_last, _fadeFrom, _last.Length);
        _fadePelvis = _lastPelvis;
        _fade = 0f;
    }

#if DEV
    public static float Pace = 1f; // Zeitlupe für Bilder
    private float _measured;
#endif

    private void AdvanceAct(float deltaTime)
    {
#if DEV
        deltaTime *= Pace;
#endif
        _fade = Mathf.Min(1f, _fade + deltaTime / FadeSeconds);
        if (_act == Motions.Act.None) return;
        _actTime += deltaTime / _motions.Duration(_act);
        if (_motions.IsLoop(_act)) _actTime = Mathf.Repeat(_actTime, 1f);
        else if (_actTime >= 1f)
        {
            Perform(Motions.Act.None);
            if (_station is { Begun: true }) LeaveStation();
            return;
        }
        var size = _act switch
        {
            Motions.Act.Grab => _actTime is > GrabFrom and < GrabUntil ? 1f : 0f,
            Motions.Act.Eat => _actTime is > 0.08f and < 0.72f ? 1f - 0.3f * Mathf.Floor(Mathf.Max(0f, _actTime - 0.28f) / 0.22f) : 0f, // mit jedem Bissen weniger
            Motions.Act.Unlock or Motions.Act.Swipe => _actTime is > 0.12f and < 0.88f ? 1f : 0f,
            _ => _fade,
        };
        _prop?.Show(size * (1f - _clear), _hidden);
    }

    /// <summary>In LateUpdate aufrufen. now läuft auf derselben Uhr wie die Zeiten aus <see cref="Push"/>.</summary>
    /// <param name="solid">Die Figur hält den Spieler auf und bleibt deshalb auch aus der Nähe ganz sichtbar.</param>
    public void Update(float now, float deltaTime, Vector3 camera, bool solid = false)
    {
        if (!IsAlive || _snapshots.Count == 0) return;

        Interpolate(now - InterpolationDelay - ExtraDelay, out var position, out var yaw, out var pitch);
        Travel(ref position, ref yaw, _snapshots.Count > 1 ? Vector3.Distance(_snapshots[0].Position, _snapshots[1].Position) / Mathf.Max(0.02f, _snapshots[1].Time - _snapshots[0].Time) : 0f, deltaTime);
        TurnBody(ref yaw, deltaTime);
        Look(pitch, deltaTime);
        var transform = _root.transform;
        var moved = position - transform.position;
        moved.y = 0f;
        var rotation = Quaternion.Euler(0f, yaw, 0f);
        transform.SetPositionAndRotation(position, rotation);

        if (deltaTime > 0f && moved.magnitude < TeleportDistance) Advance(Quaternion.Inverse(rotation) * moved / deltaTime, yaw, deltaTime);
        FadeAround(camera, position, solid, deltaTime);
        AdvanceAct(deltaTime);
        Idle(deltaTime);
        if (!_hidden) Pose();
    }

    /// <summary>Schwebt durch Wände, die Beine stehen still.</summary>
    public bool Flying { get; set; }

    /// <summary>Wählt die Bewegungen passend zu Tempo und Richtung. velocity gilt gegenüber der Blickrichtung.</summary>
    private void Advance(Vector3 velocity, float yaw, float deltaTime)
    {
        if (Treadmill != Vector3.zero) velocity = Treadmill;
        if (Flying)
        {
            velocity = Vector3.zero;
            _yaw = yaw;
        }
        var smooth = 1f - Mathf.Exp(-12f * deltaTime);
        _velocity = Vector3.Lerp(_velocity, velocity, smooth);
        _turning = Mathf.Lerp(_turning, Mathf.Abs(Mathf.DeltaAngle(_yaw, yaw)) / deltaTime, smooth);
        _yaw = yaw;

        var speed = _velocity.magnitude;
        _walk = Mathf.MoveTowards(_walk, Mathf.Clamp01(speed / (WalkSpeed * 0.35f)), deltaTime * 6f);
        float ahead = 1f, side = 0f;
        if (speed > 0.05f)
        {
            var sum = Mathf.Abs(_velocity.x) + Mathf.Abs(_velocity.z);
            ahead = _velocity.z / sum;
            side = _velocity.x / sum;
        }
        var run = Mathf.Clamp01((speed - WalkSpeed) / (RunSpeed - WalkSpeed));
        // Beim Umsehen im Stand kleine Schritte machen, statt sich wie auf einem Drehteller zu drehen.
        var shuffle = 0.3f * Mathf.Clamp01((_turning - 40f) / 100f) * (1f - _walk);

        _weights[(int)Motions.Move.Walk] = _walk * Mathf.Max(0f, ahead) * (1f - run) + shuffle;
        _weights[(int)Motions.Move.Run] = _walk * Mathf.Max(0f, ahead) * run;
        _weights[(int)Motions.Move.Back] = _walk * Mathf.Max(0f, -ahead);
        _weights[(int)Motions.Move.Right] = _walk * Mathf.Max(0f, side);
        _weights[(int)Motions.Move.Left] = _walk * Mathf.Max(0f, -side);
        _weights[(int)Motions.Move.Stand] = 1f - _walk - shuffle;

        float moving = 0f, rate = 0f, natural = 0f;
        for (var i = 1; i < _weights.Length; i++)
        {
            moving += _weights[i];
            rate += _weights[i] / _motions.Duration((Motions.Move)i);
            natural += _weights[i] * _motions.Speed((Motions.Move)i) * _baseScale * _size;
        }
        if (moving > 0.001f)
        {
            var pace = Mathf.Max(Mathf.Clamp(speed * moving / natural, 0f, 2f), shuffle > 0.01f ? 0.8f : 0f);
            _step = Mathf.Repeat(_step + rate / moving * pace * deltaTime, 1f);
            Steps?.Invoke(_root.transform.position, _step, speed > WalkSpeed ? 1f + Mathf.Clamp01((speed - WalkSpeed) / (RunSpeed - WalkSpeed)) : speed / WalkSpeed, _hidden || Flying || _act is Motions.Act.Sit);
        }
        _stand = Mathf.Repeat(_stand + deltaTime / _motions.Duration(Motions.Move.Stand), 1f);
    }

    private void Pose()
    {
        if (_weights[0] == 0f && _walk == 0f) _weights[0] = 1f; // vor der ersten Bewegung
        _motions.Blend(_weights, _stand, _step);
        var upright = _station is { Begun: true } && _act == _station.Act ? _station.Upright : 0f;
        if (upright > 0f)
        {
            Array.Copy(_motions.Rotations, _standing, _standing.Length);
            var pelvis = _motions.PelvisPosition;
            _motions.Overlay(_act, _actTime, 1f);
            Apply();
            _petHand = _hands[GrabHand].position;
            _petPalm = _hands[GrabHand].rotation;
            _motions.FadeFrom(_standing, pelvis, 1f - upright);
        }
        else if (_act != Motions.Act.None) _motions.Overlay(_act, _actTime, 1f - _walk);
        if (_fade < 1f) _motions.FadeFrom(_fadeFrom, _fadePelvis, Mathf.SmoothStep(0f, 1f, _fade));
        var rotations = _motions.Rotations;
        Array.Copy(rotations, _last, _last.Length);
        _lastPelvis = _motions.PelvisPosition;
        Apply();
        PlantFeet();
        TurnHead();
        ReachStation();
        ReachAim();
#if DEV
        if (_station is { Begun: true } && _act == _station.Act && _station.Lift == 0f && Mathf.Abs(_actTime - 0.36f) < 0.02f)
            _log.Detail($"Bei {_actTime:0.00}: Werkzeug {_prop?.Describe()}, Hand {_hands[Palm].position.ToString("0.00")}, Figur {_root.transform.position.ToString("0.00")} {_root.transform.eulerAngles.y:0}, geplant {_station.Position.ToString("0.00")} {_station.Yaw:0}");
#endif
    }

    private void Apply()
    {
        var rotations = _motions.Rotations;
        Quaternion rotation;
        for (var i = 0; i < _moving.Length; i++)
        {
            var q = rotations[i];
            rotation.x = q.X; rotation.y = q.Y; rotation.z = q.Z; rotation.w = q.W;
            _moving[i].localRotation = rotation;
        }
        var p = _motions.PelvisPosition;
        _pelvis.localPosition = new Vector3(p.X, p.Y, p.Z);
    }

    private void Interpolate(float time, out Vector3 position, out float yaw, out float pitch)
    {
        while (_snapshots.Count > 2 && _snapshots[1].Time <= time) _snapshots.RemoveAt(0);
        var a = _snapshots[0];
        var b = _snapshots.Count > 1 ? _snapshots[1] : a;
        var t = b.Time > a.Time ? Mathf.Clamp01((time - a.Time) / (b.Time - a.Time)) : 1f;
        // Nach einem Ortswechsel springen statt quer durchs Haus gleiten.
        if (t < 1f && Vector3.Distance(a.Position, b.Position) > TeleportDistance) t = 0f;
        position = Vector3.Lerp(a.Position, b.Position, t);
        yaw = Mathf.LerpAngle(a.Yaw, b.Yaw, t);
        pitch = Mathf.Lerp(a.Pitch, b.Pitch, t);
    }

    /// <summary>
    /// Steckt die Kamera in der Figur, wären Innenseiten und die schwarze Umrisshülle zu sehen. Dann wird sie durchsichtig.
    /// </summary>
    private void FadeAround(Vector3 camera, Vector3 position, bool solid, float deltaTime)
    {
        var offset = camera - position;
        var inHeight = offset.y > -0.3f && offset.y < _height * _size + 0.3f;
        offset.y = 0f;
        var distance = offset.magnitude;
        // Etwas größerer Radius zum Zurückschalten, damit es an der Grenze nicht flackert.
        var wanted = !inHeight ? 0f : solid ? (distance < (_ghost ? InsideRadius + 0.1f : InsideRadius) ? 1f : 0f) : Mathf.InverseLerp(GhostFrom, GhostFull, distance);
        var clear = Mathf.MoveTowards(_clear, wanted, deltaTime * ClearSpeed);
        SetGhost(clear > 0f);
        if (clear != _clear)
        {
            _clear = clear;
            ApplyClear();
        }
        if (Invisible == _hidden) return;
        _hidden = Invisible;
        foreach (var renderer in _renderers) renderer.forceRenderingOff = _hidden;
        if (_depth != null) foreach (var renderer in _depth) if (renderer != null) renderer.forceRenderingOff = _hidden;
    }

    private void SetGhost(bool ghost)
    {
        if (ghost == _ghost) return;
        _ghost = ghost;
        if (_solidMaterials == null) PrepareGhost();
        for (var i = 0; i < _renderers.Length; i++)
        {
            _renderers[i].sharedMaterials = ghost ? _ghostMaterials[i] : _solidMaterials[i];
            if (_depth[i] != null) _depth[i].gameObject.SetActive(ghost && _clear < DepthUntil);
        }
    }

    private void ApplyClear()
    {
        foreach (var glass in _glass) glass.SetFloat("_Opacity", Mathf.Lerp(1f, LeastOpacity, _clear));
        if (_depth == null) return;
        foreach (var renderer in _depth)
            if (renderer != null) renderer.gameObject.SetActive(_ghost && _clear < DepthUntil);
    }

    /// <summary>
    /// Durchsichtig wird die Figur mit dem Shader, den das Spiel für Glas nimmt. Davor zeichnet eine Kopie jedes Teils
    /// nur seine Tiefe, sonst schienen Zähne, Augen und Innenseiten durch. Die Umrisshülle entfällt.
    /// </summary>
    private void PrepareGhost()
    {
        _solidMaterials = Array.ConvertAll(_renderers, renderer => (Material[])renderer.sharedMaterials);
        _ghostMaterials = Array.ConvertAll(_solidMaterials, materials => (Material[])materials.Clone());
        _depth = new SkinnedMeshRenderer[_renderers.Length];
        var glass = FindShader(GhostShader);
        var standard = FindShader(DepthShader);
        if (glass == null || standard == null) return; // lieber deckend als unsichtbar
        Material nothing = Invisibly(standard, false), depth = Invisibly(standard, true);
        for (var i = 0; i < _renderers.Length; i++)
        {
            var layers = new Material[_solidMaterials[i].Length];
            for (var k = 0; k < layers.Length; k++)
            {
                var solid = _solidMaterials[i][k];
                var outline = solid == null || solid.name.StartsWith("Outline");
                layers[k] = outline ? nothing : depth;
                _ghostMaterials[i][k] = outline ? nothing : Glass(solid, glass);
            }
            _depth[i] = UnityEngine.Object.Instantiate(_renderers[i].gameObject, _renderers[i].transform.parent).GetComponent<SkinnedMeshRenderer>();
            _depth[i].sharedMaterials = layers;
            _depth[i].shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
    }

    private Material Glass(Material solid, Shader shader)
    {
        var glass = new Material(solid) { shader = shader, renderQueue = GhostQueue };
        _made.Add(glass);
        _glass.Add(glass);
        // Jenseits dieser Entfernungen macht der Shader alles deckend. So weit weg gestellt gilt für die ganze Figur nur die Deckkraft.
        glass.SetFloat("_GlassFadeDist1", 1000f);
        glass.SetFloat("_GlassFadeDist2", 1001f);
        // Glanz und Musterung deckten sonst weiter, vor allem bei den Augen.
        foreach (var name in new[] { "_OpacityLightmap", "_OpacityDirt", "_RimPower", "_SpecularLevel" }) glass.SetFloat(name, 0f);
#if DEV
        foreach (var (name, value) in GhostTest) glass.SetFloat(name, value);
#endif
        return glass;
    }

    /// <summary>Zeichnet keine Farbe, auf Wunsch aber Tiefe.</summary>
    private Material Invisibly(Shader standard, bool depth)
    {
        var material = new Material(standard) { renderQueue = GhostQueue - 1 };
        material.SetFloat("_SrcBlend", 0f);
        material.SetFloat("_DstBlend", 1f);
        material.SetFloat("_ZWrite", depth ? 1f : 0f);
        _made.Add(material);
        return material;
    }

    private void ForgetGhost()
    {
        foreach (var material in _made) if (material != null) UnityEngine.Object.Destroy(material);
        _made.Clear();
        _glass.Clear();
        if (_depth != null)
            foreach (var renderer in _depth) if (renderer != null) UnityEngine.Object.Destroy(renderer.gameObject);
        _depth = null;
        _solidMaterials = _ghostMaterials = null;
        _ghost = false;
    }

#if DEV
    public static readonly Dictionary<string, float> GhostTest = new();
    /// <summary>Shader der durchsichtigen Figur wechseln: Name, dann Eigenschaft=Wert. Ohne Name: Eigenschaften des Shaders auflisten.</summary>
    public void TestGhost(string[] args)
    {
        if (args.Length > 0) GhostShader = args[0];
        GhostTest.Clear();
        for (var i = 1; i < args.Length; i++) GhostTest[args[i].Split('=')[0]] = DevCommands.Number(args[i].Split('=')[1]);
        var ghost = _ghost;
        SetGhost(false);
        ForgetGhost();
        SetGhost(ghost);
        ApplyClear();
        var shader = FindShader(GhostShader);
        var text = $"Geist {GhostShader} {shader != null}:";
        for (var i = 0; shader != null && i < shader.GetPropertyCount(); i++) text += $" {shader.GetPropertyName(i)}({shader.GetPropertyType(i)} {shader.GetPropertyDescription(i)})";
        _log.Detail(text);
    }
#endif

    private static Shader FindShader(string name)
    {
        foreach (var shader in Resources.FindObjectsOfTypeAll<Shader>())
            if (shader.name == name) return shader;
        return null;
    }

    private void ApplyScale()
    {
        var scale = _baseScale * _size;
        _facing.localScale = Vector3.one * scale;
        _facing.localPosition = new Vector3(0f, -_soleHeight * scale, 0f);
    }

    /// <summary>Name über dem Kopf, darunter in Blau eine kurze Notiz.</summary>
    public void DrawName(Camera camera, string note, bool showName, Color color)
    {
        if (!IsAlive || _hidden && !Invisible) return;
        var head = _root.transform.position + Vector3.up * (_height * _size * 1.08f);
        var point = camera.WorldToScreenPoint(head);
        if (point.z < 0.3f || point.z > NameDistance) return;

        float unit = Hud.Unit, y = Mathf.Max(unit * 5f, Screen.height - point.y);
        if (!string.IsNullOrEmpty(note))
        {
            var height = Hud.Measure(Hud.Plain(note), 2f).y;
            y -= height;
            Hud.Text(new Rect(point.x - unit * 40f, y, unit * 80f, height), Hud.Plain(note), 2f, Hud.Blue, Il2CppTMPro.TextAlignmentOptions.Top);
        }
        if (showName) Hud.Text(new Rect(point.x - unit * 40f, y - unit * 4f, unit * 80f, unit * 4f), Hud.Plain(_name), 2.5f, color, Il2CppTMPro.TextAlignmentOptions.Bottom);
    }

    /// <summary>Lässt den eigenen Spieler an der Figur anstoßen. Stecken beide ineinander, kommen sie frei auseinander.</summary>
    public void Block(bool wanted, Vector3 player, float playerRadius)
    {
        if (!IsAlive) return;
        if (_body == null)
        {
            if (!wanted) return;
            _root.layer = BodyLayer;
            _body = _root.AddComponent<CapsuleCollider>();
            _body.radius = BodyRadius;
            _body.height = _height;
            _body.center = Vector3.up * (_height / 2f + 0.05f);
            _body.enabled = false;
        }
        var offset = player - _root.transform.position;
        offset.y = 0f;
        var block = wanted && offset.magnitude > (BodyRadius + playerRadius) * SqueezeDistance;
        if (_body.enabled != block) _body.enabled = block;
    }

#if DEV
    /// <summary>Womit die Figur gezeichnet wird und welche durchsichtigen Shader das Spiel mitbringt.</summary>
    public void LogMaterials()
    {
        foreach (var renderer in _renderers)
        foreach (var material in renderer.sharedMaterials)
        {
            if (material == null) continue;
            var text = $"Figur {renderer.name} ({renderer.sharedMesh.vertexCount} Punkte): {material.name}, Shader {material.shader.name}, Reihenfolge {material.renderQueue}, Schlüsselwörter {string.Join(" ", material.shaderKeywords)}:";
            for (var i = 0; i < material.shader.GetPropertyCount(); i++)
            {
                var name = material.shader.GetPropertyName(i);
                text += material.shader.GetPropertyType(i) switch
                {
                    UnityEngine.Rendering.ShaderPropertyType.Color => $" {name}={material.GetColor(name).ToString()}",
                    UnityEngine.Rendering.ShaderPropertyType.Texture => $" {name}=[{material.GetTexture(name)?.name}]",
                    UnityEngine.Rendering.ShaderPropertyType.Vector => $" {name}=Vektor",
                    _ => $" {name}={material.GetFloat(name)}",
                };
            }
            _log.Detail(text);
        }
        _log.Detail($"Pipeline: {UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline?.name}, {UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline?.GetIl2CppType().FullName}");
        foreach (var shader in Resources.FindObjectsOfTypeAll<Shader>()) _log.Detail($"Shader {shader.name}, Reihenfolge {shader.renderQueue}, geht {shader.isSupported}");
    }
#endif

    public void Destroy()
    {
        _prop?.Destroy();
        _prop = null;
        _box?.Destroy();
        _box = null;
        ForgetGhost();
        if (_root != null) UnityEngine.Object.Destroy(_root);
        _root = null;
    }
}
