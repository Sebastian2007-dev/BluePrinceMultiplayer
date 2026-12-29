using System;
using System.Collections.Generic;
using Il2Cpp;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Phase-0-Prototyp für Remote-Avatare: kopiert die Simon-Figuren der Intro-Szene vor den Spieler und loggt
/// Skelett, Animationen und Größe. Arbeitet nur mit Kopien, die Originale bleiben unverändert.
/// </summary>
internal sealed class SimonPreview
{
    private static readonly string[] Templates = { "Simon from Beyond-Unityblend", "Simon Carrying luggage_Shot_01_Simon_v02" };
    private const string PlayerObject = "FPS Home/FPSController - Prince";
    private const float Distance = 3f;
    private const float Spacing = 1.5f;
    private const float MeasureDelay = 0.5f;

    private readonly MelonLogger.Instance _log;
    private GameObject _root;
    private float _measureAt = -1f;

    public SimonPreview(MelonLogger.Instance log) => _log = log;

    public void Toggle()
    {
        if (_root != null)
        {
            Clear();
            _log.Msg("Simon-Vorschau entfernt.");
            return;
        }

        try { Show(); }
        catch (Exception e)
        {
            Clear();
            _log.Error($"Simon-Vorschau: {e}");
        }
    }

    public void Update()
    {
        if (_measureAt < 0f || Time.realtimeSinceStartup < _measureAt) return;
        _measureAt = -1f;
        if (_root == null) return;

        foreach (var renderer in _root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            var size = renderer.bounds.size;
            _log.Msg($"  {renderer.name}: Größe {size.x:0.00} x {size.y:0.00} x {size.z:0.00}, sichtbar {renderer.isVisible}");
        }
    }

    private void Show()
    {
        var player = GameObject.Find(PlayerObject);
        if (player == null)
        {
            _log.Warning("Simon-Vorschau: Spielerfigur nicht aktiv. Das geht nur im Anwesen.");
            return;
        }

        var sources = FindTemplates();
        if (sources.Count == 0)
        {
            _log.Warning("Simon-Vorschau: keine Simon-Figur in der Szene gefunden.");
            return;
        }

        // Inaktiver Elternknoten: Die Kopien dürfen vor dem Aufräumen keine Spiellogik starten.
        _root = new GameObject("BPMP Simon-Vorschau");
        _root.SetActive(false);

        var forward = player.transform.forward;
        var right = player.transform.right;
        for (var i = 0; i < sources.Count; i++)
        {
            var offset = (i - (sources.Count - 1) / 2f) * Spacing;
            var position = Ground(player.transform.position + forward * Distance + right * offset);
            Spawn(sources[i], position, Quaternion.LookRotation(-forward));
        }

        _root.SetActive(true);
        _measureAt = Time.realtimeSinceStartup + MeasureDelay;
        _log.Msg($"Simon-Vorschau: {sources.Count} Figuren.");
    }

    /// <summary>Eine Figur je Animator-Controller; das Intro enthält mehrere gleiche Kopien.</summary>
    private static List<Animator> FindTemplates()
    {
        var result = new List<Animator>();
        var seen = new HashSet<string>();
        foreach (var animator in Resources.FindObjectsOfTypeAll<Animator>())
        {
            if (Array.IndexOf(Templates, animator.gameObject.name) < 0) continue;
            var controller = animator.runtimeAnimatorController;
            if (seen.Add(animator.gameObject.name + "|" + (controller == null ? "" : controller.name))) result.Add(animator);
        }
        return result;
    }

    private void Spawn(Animator source, Vector3 position, Quaternion facing)
    {
        var copy = UnityEngine.Object.Instantiate(source.gameObject, _root.transform);
        foreach (var fsm in copy.GetComponentsInChildren<PlayMakerFSM>(true)) UnityEngine.Object.DestroyImmediate(fsm);
        foreach (var camera in copy.GetComponentsInChildren<Camera>(true)) UnityEngine.Object.DestroyImmediate(camera);

        copy.transform.position = position;
        copy.transform.rotation = facing * source.transform.localRotation;
        copy.transform.localScale = source.transform.lossyScale;
        copy.SetActive(true);

        var animator = copy.GetComponent<Animator>();
        animator.applyRootMotion = false;
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        animator.enabled = true;

        Describe(copy, animator);
    }

    private void Describe(GameObject copy, Animator animator)
    {
        var avatar = animator.avatar;
        _log.Msg($"{copy.name}: Skelett {(avatar == null ? "ohne Avatar" : avatar.isHuman ? "humanoid" : "generisch")}, " +
                 $"Skalierung {copy.transform.localScale.ToString()}, Drehung {copy.transform.eulerAngles.ToString()}");

        var controller = animator.runtimeAnimatorController;
        if (controller != null)
            foreach (var clip in controller.animationClips)
                _log.Msg($"  Animation '{clip.name}': {clip.length:0.00} s, Schleife {clip.isLooping}, humanoid {clip.humanMotion}");

        foreach (var renderer in copy.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            // Sonst blendet Unity die Figur wegen der Grenzen aus der Intro-Szene aus.
            renderer.updateWhenOffscreen = true;
            renderer.enabled = true;
            renderer.gameObject.SetActive(true);
            var mesh = renderer.sharedMesh;
            _log.Msg($"  Mesh '{(mesh == null ? "?" : mesh.name)}': {(mesh == null ? 0 : mesh.vertexCount)} Punkte, " +
                     $"{renderer.bones.Length} Knochen, Ebene {renderer.gameObject.layer}");
        }
    }

    private static Vector3 Ground(Vector3 position) =>
        Physics.Raycast(position + Vector3.up, Vector3.down, out var hit, 6f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
            ? hit.point
            : position;

    private void Clear()
    {
        _measureAt = -1f;
        if (_root != null) UnityEngine.Object.Destroy(_root);
        _root = null;
    }
}
