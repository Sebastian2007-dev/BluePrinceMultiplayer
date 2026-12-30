using System;
using Il2CppTMPro;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Zeigt den Mitspieler auf der Karte des Spiels, mit dessen eigenen Zeichen: dem Pfeil des Spielers (umgefärbt, mit
/// Namen) und dem gestrichelten Feld, für das gerade ein Raum gewählt wird. Die Karte ist ein Blick von oben auf Felder in der Welt, deshalb liegen auch die Markierungen dort,
/// neben dem eigenen Positionssymbol und nur sichtbar, solange das Spiel dieses zeigt.
/// </summary>
internal sealed class MapMarkers
{
    private const float TileSize = 10f;
    private const string Grid = "__SYSTEM/THE GRID";
    private const float RetryInterval = 5f;
    private static readonly string[] Icons = { "Player Core/Player Icon Menu", "Player Core/Player Icon" }; // Karte, Raumauswahl
    private static readonly Color ArrowColor = new(1.5f, 0.75f, 0.4f, 1f); // färbt den gelben Pfeil des Spiels orange, ohne ihn abzudunkeln
    private static readonly Color TileColor = new(0.25f, 0.3f, 0.4f, 1f); // im Menü dunkler als das Original, das auf der hellen Karte kaum auffällt

    private sealed class Marker
    {
        public Transform Icon;
        public GameObject Root;
        public Transform Arrow, Label;
        public GameObject Tile;
        public int TileNumber;
        public TextMeshPro Text;
    }

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly PlayerSync _players;
    private readonly RoomSync _rooms;
    private readonly Marker[] _markers = new Marker[Icons.Length];
    private Transform _player;
    private GameObject _menuIcon, _draftIcon;
    private bool _inEstate;
    private float _nextTry;

    public MapMarkers(SteamSession session, PlayerSync players, RoomSync rooms, MelonLogger.Instance log)
    {
        _session = session;
        _players = players;
        _rooms = rooms;
        _log = log;
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _player = null;
        Array.Clear(_markers, 0, _markers.Length); // mit der Szene verschwunden
    }

    /// <summary>Das Menü mit der Karte ist offen und verdeckt die Welt.</summary>
    public bool IsOpen => _menuIcon != null && _menuIcon.activeInHierarchy;

    /// <summary>Die kleine Karte links bei der Raumauswahl ist offen.</summary>
    public bool IsDraftMapOpen => _draftIcon != null && _draftIcon.activeInHierarchy;

    /// <summary>In LateUpdate aufrufen.</summary>
    public void Update()
    {
        if (!_inEstate || Time.realtimeSinceStartup < _nextTry) return;
        try
        {
            if (_players.Player != _player) Forget(_players.Player);
            if (_player == null) return;
            for (var i = 0; i < _markers.Length; i++) UpdateMarker(i);
        }
        catch (Exception e)
        {
            _log.Error($"Karte: {e}");
            _nextTry = Time.realtimeSinceStartup + RetryInterval;
        }
    }

    private void Forget(Transform player)
    {
        foreach (var marker in _markers)
            if (marker?.Root != null) UnityEngine.Object.Destroy(marker.Root);
        Array.Clear(_markers, 0, _markers.Length);
        _player = player;
        _menuIcon = player == null ? null : player.Find(Icons[0])?.gameObject;
        _draftIcon = player == null ? null : player.Find(Icons[1])?.gameObject;
    }

    private void UpdateMarker(int index)
    {
        var marker = _markers[index];
        var icon = marker?.Icon ?? _player.Find(Icons[index]);
        if (icon == null) return;
        var peer = _players.PeerPose;
        var room = peer is { } pose ? RoomSync.TileAt(pose.Position) : 0;
        var draft = _rooms.PeerDraftTile is var tile && tile <= RoomPlacement.Columns * RoomPlacement.Ranks ? tile : 0;
        var visible = _session.IsLinked && icon.gameObject.activeInHierarchy && (room != 0 || draft != 0);
        if (marker == null)
        {
            if (!visible) return;
            marker = _markers[index] = Build(icon);
        }
        if (marker.Root.activeSelf != visible) marker.Root.SetActive(visible);
        if (!visible) return;

        var height = icon.position.y;
        marker.Arrow.gameObject.SetActive(room != 0);
        marker.Label.gameObject.SetActive(room != 0);
        if (room != 0)
        {
            marker.Arrow.SetPositionAndRotation(new Vector3(peer.Value.Position.x, height + 0.05f, peer.Value.Position.z), Quaternion.Euler(0f, peer.Value.Yaw + 180f, 0f)); // wie das Zeichen des Spiels
            marker.Label.position = new Vector3(peer.Value.Position.x, height + 0.1f, peer.Value.Position.z - 1.9f);
            if (marker.Text.text != _session.PeerName) marker.Text.text = _session.PeerName;
        }
        if (marker.TileNumber == draft) return;
        marker.TileNumber = draft;
        if (marker.Tile != null) UnityEngine.Object.Destroy(marker.Tile);
        marker.Tile = draft == 0 ? null : BuildTile(draft, marker.Root.transform, index == 0);
    }

    private Marker Build(Transform icon)
    {
        var layer = icon.gameObject.layer;
        var template = icon.GetComponent<MeshRenderer>().sharedMaterial;
        var root = new GameObject("BPMP Karte");
        var arrow = Copy("Pfeil", icon, root.transform);
        arrow.GetComponent<MeshRenderer>().sharedMaterial = new Material(template) { color = template.color * ArrowColor, renderQueue = template.renderQueue + 1 };

        var label = new GameObject("Name") { layer = layer };
        label.transform.SetParent(root.transform, false);
        label.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        var text = label.AddComponent<TextMeshPro>();
        if (FindFont() is { } font) text.font = font;
        text.richText = false;
        text.enableWordWrapping = false;
        text.overflowMode = TextOverflowModes.Overflow;
        text.alignment = TextAlignmentOptions.Center;
        text.rectTransform.sizeDelta = new Vector2(TileSize * 3f, 2f);
        text.fontSize = 24f;
        text.fontStyle = FontStyles.Bold;
        text.color = Color.white;
        text.outlineWidth = 0.15f;
        text.outlineColor = new Color32(0, 0, 0, 255);
        text.fontMaterial.renderQueue = template.renderQueue + 2;
        _log.Msg($"Karten-Markierung für '{icon.name}': Ebene {layer}, Höhe {icon.position.y:0.0}, Farbe {template.color.ToString()}, Schrift {text.font?.name}");
        return new Marker { Icon = icon, Root = root, Arrow = arrow.transform, Label = label.transform, Text = text };
    }

    /// <summary>Das leere Kartenfeld, wie es das Spiel beim eigenen Draften einblendet. Eine Kopie, damit sein Zustand unberührt bleibt.</summary>
    private static GameObject BuildTile(int number, Transform parent, bool darken)
    {
        var tile = GameObject.Find($"{Grid}/Tile {number}")?.transform.Find($"Map Tile {number}");
        if (tile == null) return null;
        var copy = Copy("Feld", tile, parent);
        if (!darken) return copy;
        var template = tile.GetComponent<MeshRenderer>().sharedMaterial;
        copy.GetComponent<MeshRenderer>().sharedMaterial = new Material(template) { color = template.color * TileColor };
        return copy;
    }

    private static GameObject Copy(string name, Transform original, Transform parent)
    {
        var copy = new GameObject(name) { layer = original.gameObject.layer };
        copy.transform.SetPositionAndRotation(original.position, original.rotation);
        copy.transform.localScale = original.lossyScale;
        copy.transform.SetParent(parent, true);
        copy.AddComponent<MeshFilter>().sharedMesh = original.GetComponent<MeshFilter>().sharedMesh;
        copy.AddComponent<MeshRenderer>().sharedMaterial = original.GetComponent<MeshRenderer>().sharedMaterial;
        return copy;
    }

    /// <summary>Die gut lesbare Schrift, mit der das Spiel seine Menüs beschriftet.</summary>
    private static TMP_FontAsset FindFont()
    {
        TMP_FontAsset any = null;
        foreach (var text in Resources.FindObjectsOfTypeAll<TextMeshPro>())
        {
            if (text.font == null) continue;
            if (text.gameObject.name == "Steps #" || any == null) any = text.font;
        }
        return any;
    }
}
