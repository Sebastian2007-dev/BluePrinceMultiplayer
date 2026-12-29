using System;
using System.Collections.Generic;
using Il2Cpp;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Sichtbare Figur eines anderen Spielers. Kopiert Simon aus der geladenen Intro-Szene des eigenen Spiels.
/// Bekommt nur Positionen und Blickrichtungen über <see cref="Push"/>, egal ob vom Netzwerk oder aus einem Test.
/// </summary>
internal sealed class RemoteAvatar
{
    private const string TemplateName = "Simon Carrying luggage_Shot_01_Simon_v02";
    private const string OtherController = "Simon Carrying luggage_Shot_02 Simon Animator Controller";
    private const string EyesMesh = "Simon eyes";
    private const string HairMesh = "Simon hair 1";
    private const float InterpolationDelay = 0.15f;
    private const float TeleportDistance = 6f;
    private const float MeasureDelay = 0.3f;
    private const float FallbackWalkSpeed = 2.5f;
    private const float EyeLevel = 1.83f; // Augenhöhe der Figur in Metern, im Spiel nach Augenmaß bestimmt; die eigene Kamera liegt bei 1,68
    private static readonly string[] EyeBones = { "DEF-eye.L", "DEF-eye.R" };
    private static readonly string[] ToeBones = { "DEF-toe.L_end", "DEF-toe.R_end" };
    private const float HideRadius = 0.6f;
    private const float NameDistance = 40f;

    private struct Snapshot { public float Time; public Vector3 Position; public float Yaw; }

    private static WalkCycle _cycle; // für alle Figuren gleich

    private readonly MelonLogger.Instance _log;
    private readonly string _name;
    private readonly List<Snapshot> _snapshots = new();

    private GameObject _root;
    private Transform _facing, _center;
    private Transform[] _bones;
    private SkinnedMeshRenderer[] _renderers;
    private float _measureAt;
    private float _height = 1.7f;
    private float _walkSpeed = FallbackWalkSpeed;
    private float _phase, _walk, _speed;
    private float _baseScale = 1f, _sole, _size = 1f;
    private bool _hidden, _playClip;
    private Animator _animator;
    private int _clipState;
    private GUIStyle _style;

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

    public bool IsAlive => _root != null;
    public Vector3 Position => _root.transform.position;
    /// <summary>Zusätzliche Verzögerung in Sekunden, für das Echo im Solo-Test.</summary>
    public float ExtraDelay { get; set; }
    /// <summary>Gehtempo, bei dem die Füße nicht rutschen.</summary>
    public float WalkSpeed => _walkSpeed * _size;
    /// <summary>Test: gehen ohne Ortswechsel, negativ = rückwärts.</summary>
    public float TreadmillSpeed { get; set; }
    /// <summary>Test: Figur nicht zeichnen.</summary>
    public bool Invisible { get; set; }

    /// <summary>Test: den unveränderten Clip aus dem Intro abspielen.</summary>
    public bool PlayClip
    {
        set
        {
            _playClip = value;
            if (!value) _animator.enabled = false;
        }
    }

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
        var template = FindTemplate() ?? throw new InvalidOperationException("Simon-Figur nicht gefunden. Das geht nur im Anwesen.");

        // Inaktiver Elternknoten: Die Kopie darf vor dem Aufräumen keine Spiellogik starten.
        _root = new GameObject("BPMP Spieler " + _name);
        _root.SetActive(false);
        _facing = new GameObject("Ausrichtung").transform;
        _facing.SetParent(_root.transform, false);
        _center = new GameObject("Mitte").transform;
        _center.SetParent(_facing, false);

        var copy = UnityEngine.Object.Instantiate(template.gameObject, _center);
        Strip(copy);
        copy.transform.localPosition = Vector3.zero;
        copy.transform.localRotation = template.transform.localRotation;
        copy.transform.localScale = template.transform.lossyScale;
        copy.SetActive(true);

        _renderers = copy.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        foreach (var renderer in _renderers)
        {
            // Sonst blendet Unity die Figur wegen der Grenzen aus der Intro-Szene aus.
            renderer.updateWhenOffscreen = true;
            renderer.enabled = true;
            renderer.gameObject.SetActive(true);
        }

        var animator = copy.GetComponent<Animator>();
        animator.applyRootMotion = false;
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        animator.enabled = true;
        _root.SetActive(true);

        _animator = animator;
        _cycle ??= BakeBest(copy, animator);
        animator.Update(0f);
        _clipState = animator.GetCurrentAnimatorStateInfo(0).fullPathHash;
        animator.enabled = false;

        _bones = copy.GetComponentsInChildren<Transform>(true);
        Pose();
        _measureAt = Time.realtimeSinceStartup + MeasureDelay;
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

    /// <summary>Das Intro hat zwei Geh-Clips für dasselbe Skelett; der mit der saubereren Schleife gewinnt.</summary>
    private WalkCycle BakeBest(GameObject copy, Animator animator)
    {
        var best = TryBake(copy, animator);
        var original = animator.runtimeAnimatorController;
        foreach (var controller in Resources.FindObjectsOfTypeAll<RuntimeAnimatorController>())
        {
            if (controller.name != OtherController) continue;
            animator.runtimeAnimatorController = controller;
            var other = TryBake(copy, animator);
            animator.runtimeAnimatorController = original;
            if (best == null || other != null && other.Score < best.Score) best = other;
            break;
        }
        return best ?? throw new InvalidOperationException("Keine Geh-Schleife gefunden.");
    }

    private WalkCycle TryBake(GameObject copy, Animator animator)
    {
        try
        {
            var samples = ClipSamples.Take(copy, animator);
            return WalkCycle.Bake(samples, _log);
        }
        catch (Exception e)
        {
            _log.Warning($"Geh-Clip nicht verwendbar: {e.Message}");
            return null;
        }
    }

    /// <summary>Neuer bekannter Zustand. Position ist der Boden unter dem Spieler, yaw die Blickrichtung in Grad.</summary>
    public void Push(float time, Vector3 position, float yaw)
    {
        _snapshots.Add(new Snapshot { Time = time, Position = position, Yaw = yaw });
    }

    /// <summary>In LateUpdate aufrufen. now läuft auf derselben Uhr wie die Zeiten aus <see cref="Push"/>.</summary>
    public void Update(float now, float deltaTime, Vector3 camera)
    {
        if (!IsAlive || _snapshots.Count == 0) return;

        Interpolate(now - InterpolationDelay - ExtraDelay, out var position, out var yaw);
        var transform = _root.transform;
        var moved = position - transform.position;
        moved.y = 0f;
        var rotation = Quaternion.Euler(0f, yaw, 0f);
        transform.SetPositionAndRotation(position, rotation);

        if (_measureAt > 0f && Time.realtimeSinceStartup >= _measureAt) Measure();

        if (deltaTime > 0f && moved.magnitude < TeleportDistance)
        {
            // Rückwärtsgehen spielt den Zyklus rückwärts ab.
            var direction = Vector3.Dot(moved, rotation * Vector3.forward) < -0.1f * moved.magnitude ? -1f : 1f;
            var speed = moved.magnitude / deltaTime;
            if (TreadmillSpeed != 0f)
            {
                speed = Mathf.Abs(TreadmillSpeed);
                direction = Mathf.Sign(TreadmillSpeed);
            }
            _speed = Mathf.Lerp(_speed, speed, 1f - Mathf.Exp(-12f * deltaTime));
            _walk = Mathf.MoveTowards(_walk, Mathf.Clamp01(_speed / (WalkSpeed * 0.35f)), deltaTime * 6f);
            _phase = Mathf.Repeat(_phase + direction * Mathf.Clamp(_speed / WalkSpeed, 0f, 2.5f) * deltaTime / _cycle.Duration, 1f);
        }

        HideAround(camera, position);
        if (_playClip) UpdateClip();
        else if (!_hidden) Pose();
    }

    private void Pose()
    {
        _center.localPosition = -_cycle.Center(_walk);
        _cycle.Apply(_bones, _phase, _walk);
    }

    private void UpdateClip()
    {
        // Der Clip hat keine Schleife, daher von Hand neu starten.
        if (!_animator.enabled || _animator.GetCurrentAnimatorStateInfo(0).normalizedTime >= 1f)
        {
            _animator.enabled = true;
            _animator.Play(_clipState, 0, 0f);
        }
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
    /// Steckt die Kamera in der Figur, wären Innenseiten und die schwarze Umrisshülle zu sehen.
    /// Culling hilft hier nicht: Der Shader der Figur bietet keine Einstellung dafür.
    /// </summary>
    private void HideAround(Vector3 camera, Vector3 position)
    {
        var offset = camera - position;
        var inHeight = offset.y > -0.3f && offset.y < _height * _size + 0.3f;
        offset.y = 0f;
        // Etwas größerer Radius zum Einblenden, damit es an der Grenze nicht flackert.
        var hide = Invisible || inHeight && offset.magnitude < (_hidden ? HideRadius + 0.1f : HideRadius);
        if (hide == _hidden) return;
        _hidden = hide;
        foreach (var renderer in _renderers) renderer.forceRenderingOff = hide;
    }

    /// <summary>Blickrichtung und Größe lassen sich erst messen, wenn die Figur einmal gezeichnet wurde.</summary>
    private void Measure()
    {
        _measureAt = 0f;
        Vector3 eyes = default, hair = default;
        foreach (var renderer in _renderers)
        {
            var bounds = renderer.bounds;
            if (renderer.name == EyesMesh) eyes = bounds.center;
            if (renderer.name == HairMesh) hair = bounds.center;
        }

        var look = Quaternion.Inverse(_root.transform.rotation) * (eyes - hair);
        var lookYaw = Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg;
        // Die Laufrichtung ist genauer; der Kopf kann im Clip zur Seite schauen.
        var useHeading = _cycle.Speed > 0.3f;
        _facing.localRotation = Quaternion.Euler(0f, -(useHeading ? _cycle.Heading : lookYaw), 0f);

        // Knochen statt Grenzen der Meshes: Die Grenzen reichen unter die Sohlen, die Figur würde schweben.
        _sole = LowestBone(ToeBones);
        var eyeLevel = LowestBone(EyeBones) - _sole;
        var scale = Mathf.Clamp(EyeLevel / eyeLevel, 0.3f, 1.5f);
        _baseScale = scale;
        _height = eyeLevel * scale * 1.1f;
        ApplyScale();
        _walkSpeed = useHeading ? _cycle.Speed * scale : FallbackWalkSpeed;

        _log.Msg($"Figur: Augen {eyeLevel:0.00}, Sohle {_sole:0.000}, " +
                 $"Maßstab {scale:0.00}, Blick {lookYaw:0} Grad, Laufrichtung {_cycle.Heading:0} Grad, Gehtempo {_walkSpeed:0.00}");
    }

    /// <summary>Höhe über dem Modellursprung in Modell-Einheiten, unabhängig von der eingestellten Größe.</summary>
    private float LowestBone(string[] names)
    {
        var lowest = float.MaxValue;
        foreach (var bone in _bones)
            if (Array.IndexOf(names, bone.name) >= 0) lowest = Mathf.Min(lowest, _facing.InverseTransformPoint(bone.position).y);
        return lowest < float.MaxValue ? lowest : throw new InvalidOperationException("Knochen fehlt: " + names[0]);
    }

    private void ApplyScale()
    {
        var scale = _baseScale * _size;
        _facing.localScale = Vector3.one * scale;
        _facing.localPosition = new Vector3(0f, -_sole * scale, 0f);
    }

    /// <summary>In OnGUI aufrufen.</summary>
    public void DrawName(Camera camera, string note = null)
    {
        if (!IsAlive || _hidden && !Invisible || Event.current.type != EventType.Repaint) return;
        var head = _root.transform.position + Vector3.up * (_height * _size * 1.08f);
        var point = camera.WorldToScreenPoint(head);
        if (point.z < 0.3f || point.z > NameDistance) return;

        _style ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.LowerCenter, wordWrap = false };
        _style.fontSize = Mathf.RoundToInt(Screen.height * 0.022f);
        _style.normal.textColor = Color.white;

        var text = note == null ? _name : _name + "\n" + note;
        var old = GUI.color;
        var rect = new Rect(point.x - 400f, Mathf.Max(0f, Screen.height - point.y - 120f), 800f, 120f);
        GUI.color = new Color(0f, 0f, 0f, 0.8f);
        GUI.Label(new Rect(rect.x + 1.5f, rect.y + 1.5f, rect.width, rect.height), text, _style);
        GUI.color = Color.white;
        GUI.Label(rect, text, _style);
        GUI.color = old;
    }

    public void Destroy()
    {
        if (_root != null) UnityEngine.Object.Destroy(_root);
        _root = null;
    }
}
