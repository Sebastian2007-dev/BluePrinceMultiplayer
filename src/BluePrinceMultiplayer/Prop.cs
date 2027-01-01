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
    private readonly List<Mesh> _meshes = new(); // selbst gemacht, mit dem Gegenstand zu löschen
    private GameObject _root;
    private Vector3 _scale = Vector3.one;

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

    private static Material _paper;

    /// <summary>Ein beschriebenes Blatt. Der Ursprung liegt in der Mitte, die Schrift zeigt gegen z.</summary>
    public static Prop Paper(Vector2 size)
    {
        if (_paper == null)
        {
            Shader standard = null;
            foreach (var shader in Resources.FindObjectsOfTypeAll<Shader>())
                if (shader.name == "Standard") { standard = shader; break; }
            if (standard == null) return null;
            var picture = new Texture2D(32, 42);
            for (var y = 0; y < 42; y++)
            for (var x = 0; x < 32; x++)
            {
                var line = y % 4 == 1 && y is > 5 and < 36 && x > 4 && x < (y % 12 == 9 ? 19 : 27);
                picture.SetPixel(x, y, line ? new Color(0.42f, 0.36f, 0.32f) : new Color(0.93f, 0.88f, 0.76f));
            }
            picture.Apply();
            _paper = new Material(standard) { mainTexture = picture };
            _paper.SetFloat("_Glossiness", 0f);
            _paper.hideFlags = picture.hideFlags = HideFlags.DontUnloadUnusedAsset;
        }
        var prop = new Prop("Blatt");
        foreach (var turn in new[] { 0f, 180f })
        {
            var mesh = new Mesh();
            float w = size.x / 2f, h = size.y / 2f;
            mesh.vertices = new Vector3[] { new(-w, -h, 0f), new(-w, h, 0f), new(w, h, 0f), new(w, -h, 0f) };
            mesh.uv = new Vector2[] { new(0f, 0f), new(0f, 1f), new(1f, 1f), new(1f, 0f) };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateNormals();
            var part = new GameObject("Seite");
            part.transform.SetParent(prop._root.transform, false);
            part.transform.localRotation = Quaternion.Euler(0f, turn, 0f);
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = part.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = _paper;
            prop._renderers.Add(renderer);
            prop._meshes.Add(mesh);
        }
        return prop;
    }

    /// <summary>Eine Form aus dem Spiel, auf diese Größe in Metern gebracht. Der Ursprung liegt unten in der Mitte. Null, wenn es sie nicht gibt.</summary>
    public static Prop Sized(string name, Vector3 size)
    {
        var source = Find(name);
        if (source == null) return null;
        var prop = new Prop(name);
        var bounds = source.sharedMesh.bounds;
        var scale = new Vector3(size.x / bounds.size.x, size.y / bounds.size.y, size.z / bounds.size.z);
        var part = new GameObject(name);
        part.transform.SetParent(prop._root.transform, false);
        part.transform.localScale = scale;
        part.transform.localPosition = Vector3.up * (size.y / 2f) - Vector3.Scale(bounds.center, scale);
        part.AddComponent<MeshFilter>().sharedMesh = source.sharedMesh;
        var copy = part.AddComponent<MeshRenderer>();
        copy.sharedMaterials = source.GetComponent<MeshRenderer>().sharedMaterials;
        prop._renderers.Add(copy);
        return prop;
    }

#if DEV
    public string Describe() => $"von {_root.transform.position.ToString("0.00")} bis {_root.transform.TransformPoint(Vector3.up).ToString("0.00")}, Form {(_renderers.Count > 0 ? _renderers[0].bounds.min.ToString("0.00") + _renderers[0].bounds.max.ToString("0.00") : "")}";
#endif

    public void Place(Vector3 position, Quaternion rotation, int layer)
    {
        _root.transform.SetPositionAndRotation(position, rotation);
        foreach (var renderer in _renderers) renderer.gameObject.layer = layer;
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
        if (_root != null) UnityEngine.Object.Destroy(_root);
        foreach (var mesh in _meshes) UnityEngine.Object.Destroy(mesh);
        _meshes.Clear();
        _root = null;
        _renderers.Clear();
    }
}
