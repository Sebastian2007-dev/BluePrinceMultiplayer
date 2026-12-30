using System;
using System.Collections.Generic;
using Il2Cpp;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Gegenstand in der Hand der Figur. Übernimmt nur Form und Material eines Gegenstands aus dem laufenden Spiel,
/// ohne dessen Spiellogik.
/// </summary>
internal sealed class Prop
{
    private const string Outline = "OUT"; // schwarze Umrisshülle des Spiels
    private const float MaxItemSize = 0.7f; // größere Gegenstände trägt niemand in einer Hand

    private static readonly Dictionary<string, MeshFilter> Sources = new();

    private readonly List<MeshRenderer> _renderers = new();
    private GameObject _root;
    private Vector3 _scale = Vector3.one;
    private MeshRenderer _picture;
    private Material _paper;
    private Texture _shown;

    private Prop(string name)
    {
        _root = new GameObject("BPMP " + name);
        _root.SetActive(false);
    }

    /// <summary>Werkzeug über den Namen seiner Vorlage im Spiel, sonst null.</summary>
    public static Prop FromTool(Motions.Tool tool)
    {
        var source = Find(tool.Name);
        if (source == null) return null;
        var prop = new Prop(tool.Name);
        // Richtet das Werkzeug so aus, wie es die Bewegung erwartet: y vom Griff zur Spitze.
        var align = new GameObject("Ausrichtung").transform;
        align.SetParent(prop._root.transform, false);
        var m = tool.Align;
        Vector3 x = new(m[0], m[4], m[8]), y = new(m[1], m[5], m[9]), z = new(m[2], m[6], m[10]);
        align.localPosition = new Vector3(m[3], m[7], m[11]);
        align.localRotation = Quaternion.LookRotation(z, y);
        align.localScale = new Vector3(x.magnitude, y.magnitude, z.magnitude);
        prop.Copy(source.transform, source.transform, align);
        prop._paper = prop._renderers.Count > 0 ? prop._renderers[0].sharedMaterial : null;
        if (!tool.Name.StartsWith("Blueprint")) return prop;
        // Das Blatt hat nur eine Seite. Gespiegelt und flach gedrückt ergibt es seine Rückseite.
        var back = new GameObject("Rückseite").transform;
        back.SetParent(align, false);
        back.localScale = new Vector3(1f, -0.01f, 1f);
        prop.Copy(source.transform, source.transform, back);
        return prop;
    }

    /// <summary>Ein Gegenstand, der gerade aufgehoben wird, um seine Mitte herum. Null, wenn er keine Form hat oder zu groß ist.</summary>
    public static Prop FromItem(Transform item)
    {
        var prop = new Prop(item.name);
        var holder = new GameObject("Ausrichtung").transform;
        holder.SetParent(prop._root.transform, false);
        holder.localScale = item.lossyScale;
        prop.Copy(item, item, holder);
        var bounds = new Bounds();
        var any = false;
        foreach (var renderer in prop._renderers)
        {
            var part = renderer.transform;
            var mesh = part.GetComponent<MeshFilter>().sharedMesh.bounds;
            for (var i = 0; i < 8; i++)
            {
                var corner = mesh.center + Vector3.Scale(mesh.extents, new Vector3((i & 1) * 2 - 1, (i & 2) - 1, (i & 4) / 2 - 1));
                var point = part.TransformPoint(corner);
                if (any) bounds.Encapsulate(point);
                else bounds = new Bounds(point, Vector3.zero);
                any = true;
            }
        }
        if (!any || Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z)) > MaxItemSize)
        {
            prop.Destroy();
            return null;
        }
        holder.localPosition = -bounds.center;
        return prop;
    }

    // Lage des Bildes auf dem aufgeschlagenen Plan: y vom Leser weg, z zum Gesicht.
    private const float PictureSize = 0.28f, PictureLift = 0.004f;
    private const string ColorTexture = "_ColorTex";
    private static readonly Vector2 PictureCenter = new(0f, -0.02f);

    /// <summary>Legt ein Bild auf den Plan. Null zeigt wieder den Plan selbst.</summary>
    public void ShowPicture(Texture picture)
    {
        if (_paper == null || _root == null) return;
        if (picture == null)
        {
            if (_picture != null) _picture.gameObject.SetActive(false);
            return;
        }
        if (_picture == null)
        {
            var sheet = new GameObject("Bild") { layer = _renderers[0].gameObject.layer };
            sheet.transform.SetParent(_root.transform, false);
            sheet.transform.localPosition = new Vector3(PictureCenter.x, PictureCenter.y, PictureLift);
            sheet.transform.localScale = Vector3.one * PictureSize;
            var mesh = new Mesh { name = "Bild" };
            mesh.vertices = new Vector3[] { new(-0.5f, -0.5f, 0f), new(0.5f, -0.5f, 0f), new(0.5f, 0.5f, 0f), new(-0.5f, 0.5f, 0f) };
            mesh.uv = new Vector2[] { new(1f, 0f), new(0f, 0f), new(0f, 1f), new(1f, 1f) };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            sheet.AddComponent<MeshFilter>().sharedMesh = mesh;
            _picture = sheet.AddComponent<MeshRenderer>();
            _picture.sharedMaterial = new Material(_paper);
            foreach (var name in new[] { "_OpacityLightmap", "_OpacityHashes", "_OpacityDirt" }) _picture.sharedMaterial.SetFloat(name, 0f); // Muster des Papiers
            _picture.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        _picture.gameObject.SetActive(true);
        if (_shown == picture) return;
        _shown = picture;
        _picture.sharedMaterial.SetTexture(ColorTexture, picture);
    }

    private void Copy(Transform source, Transform origin, Transform parent)
    {
        foreach (var filter in source.GetComponentsInChildren<MeshFilter>(true))
        {
            var renderer = filter.GetComponent<MeshRenderer>();
            if (filter.sharedMesh == null || renderer == null || filter.name.StartsWith(Outline) || !IsShown(filter.transform, origin)) continue;
            var part = new GameObject(filter.name);
            part.transform.SetParent(parent, false);
            part.transform.localPosition = origin.InverseTransformPoint(filter.transform.position);
            part.transform.localRotation = Quaternion.Inverse(origin.rotation) * filter.transform.rotation;
            var own = filter.transform.lossyScale;
            var root = origin.lossyScale;
            part.transform.localScale = new Vector3(own.x / root.x, own.y / root.y, own.z / root.z);
            part.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
            var copy = part.AddComponent<MeshRenderer>();
            copy.sharedMaterials = renderer.sharedMaterials;
            _renderers.Add(copy);
        }
    }

    /// <summary>Teile, die schon in der Vorlage ausgeschaltet sind, gehören nicht zum Aussehen.</summary>
    private static bool IsShown(Transform part, Transform origin)
    {
        for (; part != null && part.Pointer != origin.Pointer; part = part.parent)
            if (!part.gameObject.activeSelf) return false;
        return true;
    }

    /// <summary>Vorlage im Speicher des Spiels, auch wenn sie nirgends steht.</summary>
    public static MeshFilter Find(string name)
    {
        if (Sources.TryGetValue(name, out var known) && known != null) return known;
        foreach (var filter in Resources.FindObjectsOfTypeAll<MeshFilter>())
        {
            var mesh = filter.sharedMesh;
            var own = filter.gameObject.name;
            if (mesh == null || mesh.vertexCount == 0 || filter.GetComponent<MeshRenderer>() == null) continue;
            if (own != name && !(own.StartsWith(name) && own.Length > name.Length && own[name.Length] is '(' or ' ')) continue;
            Sources[name] = filter;
            return filter;
        }
        return null;
    }

    public void Attach(Transform hand, Vector3 position, Quaternion rotation, float scale, int layer)
    {
        var transform = _root.transform;
        transform.SetParent(hand, false);
        transform.localPosition = position;
        transform.localRotation = rotation;
        _scale = Vector3.one * scale;
        foreach (var renderer in _renderers) renderer.gameObject.layer = layer;
    }

    /// <summary>size von 0 (unsichtbar) bis 1.</summary>
    public void Show(float size, bool hidden)
    {
        if (_root == null) return;
        var visible = size > 0.01f && !hidden;
        if (_root.activeSelf != visible) _root.SetActive(visible);
        if (visible) _root.transform.localScale = _scale * size;
    }

    public void Destroy()
    {
        if (_picture != null)
        {
            UnityEngine.Object.Destroy(_picture.sharedMaterial);
            UnityEngine.Object.Destroy(_picture.GetComponent<MeshFilter>().sharedMesh);
        }
        if (_root != null) UnityEngine.Object.Destroy(_root);
        _root = null;
        _renderers.Clear();
    }
}
