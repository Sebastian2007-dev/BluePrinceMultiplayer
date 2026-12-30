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

    private struct Snapshot { public float Time; public Vector3 Position; public float Yaw; }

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
    private NQ[] _last, _fadeFrom; // zuletzt gezeigte Haltung und die, aus der gerade übergeblendet wird
    private NV _lastPelvis, _fadePelvis;
    private Prop _prop;
    private CapsuleCollider _body;
    private const float BodyRadius = 0.3f;
    private const int BodyLayer = 0; // die Spielfigur stößt nicht an jede Ebene; Klicks prüft das Spiel nur auf Ebene 10
    private const float SqueezeDistance = 0.85f; // näher als dieser Anteil heißt ineinander, dann nicht festhalten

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
        foreach (var side in new[] { "DEF-hand.L", GrabHand }) _hands[side] = bones[Bone(side)];
        _hands[GrabHand + "/Mitte"] = bones[Bone("DEF-f_middle.01.R")];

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
    public void Push(float time, Vector3 position, float yaw)
    {
        _snapshots.Add(new Snapshot { Time = time, Position = position, Yaw = yaw });
    }

    /// <summary>Beginnt eine Handlung, None beendet sie. item: der dabei gegriffene Gegenstand, gehört danach der Figur.</summary>
    public void Do(Motions.Act act, Prop item = null)
    {
        _prop?.Destroy();
        _prop = null;
        if (act != Motions.Act.None && _motions.ToolOf(act) is { } tool)
        {
            _prop = Prop.FromTool(tool);
            if (_prop == null) _log.Detail($"Werkzeug nicht gefunden: {tool.Name}");
            _prop?.Attach(_hands[tool.Hand], new Vector3(tool.Position.X, tool.Position.Y, tool.Position.Z),
                new Quaternion(tool.Rotation.X, tool.Rotation.Y, tool.Rotation.Z, tool.Rotation.W), tool.Scale, _renderers[0].gameObject.layer);
        }
        else if (act == Motions.Act.Grab && item != null)
        {
            _prop = item;
            item = null;
            var hand = _hands[GrabHand];
            var fingers = hand.InverseTransformPoint(_hands[GrabHand + "/Mitte"].position);
            _prop.Attach(hand, fingers * 1.1f, Quaternion.identity, 1f / hand.lossyScale.x, _renderers[0].gameObject.layer);
        }
        item?.Destroy();
        if (act == _act && act == Motions.Act.None) return;
        _act = act;
        _actTime = 0f;
        Array.Copy(_last, _fadeFrom, _last.Length);
        _fadePelvis = _lastPelvis;
        _fade = 0f;
    }

    /// <summary>Bild auf dem Plan in der Hand beim Draften, null: der Plan des Spiels.</summary>
    public Texture PlanPicture { private get; set; }

    private void AdvanceAct(float deltaTime)
    {
        _fade = Mathf.Min(1f, _fade + deltaTime / FadeSeconds);
        if (_act == Motions.Act.None) return;
        _actTime += deltaTime / _motions.Duration(_act);
        if (_motions.IsLoop(_act)) _actTime = Mathf.Repeat(_actTime, 1f);
        else if (_actTime >= 1f)
        {
            Do(Motions.Act.None);
            return;
        }
        var size = _act == Motions.Act.Grab ? (_actTime > GrabFrom && _actTime < GrabUntil ? 1f : 0f) : _fade;
        if (_act == Motions.Act.Draft) _prop?.ShowPicture(PlanPicture);
        _prop?.Show(size * (1f - _clear), _hidden);
    }

    /// <summary>In LateUpdate aufrufen. now läuft auf derselben Uhr wie die Zeiten aus <see cref="Push"/>.</summary>
    /// <param name="solid">Die Figur hält den Spieler auf und bleibt deshalb auch aus der Nähe ganz sichtbar.</param>
    public void Update(float now, float deltaTime, Vector3 camera, bool solid = false)
    {
        if (!IsAlive || _snapshots.Count == 0) return;

        Interpolate(now - InterpolationDelay - ExtraDelay, out var position, out var yaw);
        var transform = _root.transform;
        var moved = position - transform.position;
        moved.y = 0f;
        var rotation = Quaternion.Euler(0f, yaw, 0f);
        transform.SetPositionAndRotation(position, rotation);

        if (deltaTime > 0f && moved.magnitude < TeleportDistance) Advance(Quaternion.Inverse(rotation) * moved / deltaTime, yaw, deltaTime);
        FadeAround(camera, position, solid, deltaTime);
        AdvanceAct(deltaTime);
        if (!_hidden) Pose();
    }

    /// <summary>Wählt die Bewegungen passend zu Tempo und Richtung. velocity gilt gegenüber der Blickrichtung.</summary>
    private void Advance(Vector3 velocity, float yaw, float deltaTime)
    {
        if (Treadmill != Vector3.zero) velocity = Treadmill;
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
        }
        _stand = Mathf.Repeat(_stand + deltaTime / _motions.Duration(Motions.Move.Stand), 1f);
    }

    private void Pose()
    {
        if (_weights[0] == 0f && _walk == 0f) _weights[0] = 1f; // vor der ersten Bewegung
        _motions.Blend(_weights, _stand, _step);
        if (_act != Motions.Act.None) _motions.Overlay(_act, _actTime, 1f - _walk);
        if (_fade < 1f) _motions.FadeFrom(_fadeFrom, _fadePelvis, Mathf.SmoothStep(0f, 1f, _fade));
        var rotations = _motions.Rotations;
        Array.Copy(rotations, _last, _last.Length);
        _lastPelvis = _motions.PelvisPosition;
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

    private void Interpolate(float time, out Vector3 position, out float yaw)
    {
        while (_snapshots.Count > 2 && _snapshots[1].Time <= time) _snapshots.RemoveAt(0);
        var a = _snapshots[0];
        var b = _snapshots.Count > 1 ? _snapshots[1] : a;
        var t = b.Time > a.Time ? Mathf.Clamp01((time - a.Time) / (b.Time - a.Time)) : 1f;
        // Nach einem Ortswechsel springen statt quer durchs Haus gleiten.
        if (t < 1f && Vector3.Distance(a.Position, b.Position) > TeleportDistance) t = 0f;
        position = Vector3.Lerp(a.Position, b.Position, t);
        yaw = Mathf.LerpAngle(a.Yaw, b.Yaw, t);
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
    public void DrawName(Camera camera, string note = null)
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
        Hud.Text(new Rect(point.x - unit * 40f, y - unit * 4f, unit * 80f, unit * 4f), Hud.Plain(_name), 2.5f, Hud.White, Il2CppTMPro.TextAlignmentOptions.Bottom);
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
        ForgetGhost();
        if (_root != null) UnityEngine.Object.Destroy(_root);
        _root = null;
    }
}
