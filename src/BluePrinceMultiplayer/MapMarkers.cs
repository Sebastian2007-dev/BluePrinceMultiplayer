using System;
using System.Collections.Generic;
using Il2CppTMPro;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Zeigt die Mitspieler auf der Karte des Spiels, mit dessen eigenen Zeichen: dem Pfeil des Spielers (umgefärbt, mit
/// Namen) und dem gestrichelten Feld, für das gerade ein Raum gewählt wird, samt dem Raum, auf
/// den er dabei zeigt. Die Karte ist ein Blick von oben auf Felder in der Welt, deshalb liegen auch die Markierungen dort,
/// neben dem eigenen Positionssymbol und nur sichtbar, solange das Spiel dieses zeigt.
/// </summary>
internal sealed class MapMarkers
{
    private const float TileSize = 10f, PreviewSize = 0.86f;
    private const float LabelWidth = 8f, LabelHeight = 1.9f;
    private const string Grid = "__SYSTEM/THE GRID";
    private const float RetryInterval = 5f;
    private static readonly string[] Icons = { "Player Core/Player Icon Menu", "Player Core/Player Icon" }; // Karte, Raumauswahl
    private static readonly Color TileColor = new(0.25f, 0.3f, 0.4f, 1f); // im Menü dunkler als das Original, das auf der hellen Karte kaum auffällt

    private sealed class Marker
    {
        public Transform Icon;
        public GameObject Root;
        public Transform Arrow, Label;
        public GameObject Tile;
        public int TileNumber;
        public MeshRenderer Preview; // liegt im Feld und zeigt den Raum, auf den der Mitspieler zeigt
        public TextMeshPro Text;
    }

    /// <summary>Räume, die fertig gewählt, aber hier noch nicht gebaut sind.</summary>
    private sealed class Chosen
    {
        public GameObject Root;
        public readonly Dictionary<int, GameObject> Rooms = new();
    }

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly PlayerSync _players;
    private readonly RoomSync _rooms;
    private readonly DraftView _drafts;
    private readonly Marker[,] _markers = new Marker[Icons.Length, Net.Router.Slots];
    private readonly Chosen[] _chosen = new Chosen[Icons.Length];
    private readonly List<RoomPlacement> _pending = new();
    private readonly List<int> _built = new();
    private Transform _player;
    private GameObject _menuIcon, _draftIcon;
    private bool _inEstate;
    private MeshRenderer _outer; // Vorschau auf den Raum draußen
    private Vector3 _outerSize;
    private string _outerShown;
    private float _nextTry;

    public MapMarkers(SteamSession session, PlayerSync players, RoomSync rooms, DraftView drafts, MelonLogger.Instance log)
    {
        _session = session;
        _players = players;
        _rooms = rooms;
        _drafts = drafts;
        _log = log;
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _player = null;
        Array.Clear(_markers, 0, _markers.Length); // mit der Szene verschwunden
        Array.Clear(_chosen, 0, _chosen.Length);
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
            _pending.Clear();
            if (_session.IsLinked) _pending.AddRange(_rooms.PendingRooms);
            for (var i = 0; i < Icons.Length; i++)
            {
                for (var slot = 0; slot < Net.Router.Slots; slot++) UpdateMarker(i, slot);
                UpdateChosen(i);
            }
            UpdateOuter();
        }
        catch (Exception e)
        {
            _log.Fault($"Karte: {e}");
            _nextTry = Time.realtimeSinceStartup + RetryInterval;
        }
    }

    private void Forget(Transform player)
    {
        foreach (var marker in _markers)
            if (marker?.Root != null) UnityEngine.Object.Destroy(marker.Root);
        foreach (var chosen in _chosen)
            if (chosen?.Root != null) UnityEngine.Object.Destroy(chosen.Root);
        Array.Clear(_markers, 0, _markers.Length);
        Array.Clear(_chosen, 0, _chosen.Length);
        _player = player;
        _menuIcon = player == null ? null : player.Find(Icons[0])?.gameObject;
        _draftIcon = player == null ? null : player.Find(Icons[1])?.gameObject;
    }

    /// <summary>Der Raum draußen hat einen eigenen Platz neben dem Raster. Auch dort liegt, worauf ein Mitspieler gerade zeigt.</summary>
    private void UpdateOuter()
    {
        var pending = _rooms.PendingOuter;
        var room = !_session.IsLinked || !IsOpen || RoomBuilder.OuterRoom != null ? null : pending ?? (_rooms.OuterDrafter is >= 0 and var drafter ? _drafts.PointedRoom(drafter) : null);
        if (string.IsNullOrEmpty(room))
        {
            if (_outer != null && _outer.gameObject.activeSelf) _outer.gameObject.SetActive(false);
            return;
        }
        if (_outer == null)
        {
            var slot = RoomBuilder.FindOuterSlot();
            if (slot == null) return;
            _outer = Copy("BPMP Außenraum", slot, slot.parent).GetComponent<MeshRenderer>();
            _outerSize = _outer.transform.localScale;
            var template = _outer.sharedMaterial;
            _outer.sharedMaterial = new Material(template) { color = Color.white, renderQueue = template.renderQueue + 1 };
            _outerShown = null;
        }
        if (_outerShown != room)
        {
            _outerShown = room;
            _outer.sharedMaterial.mainTexture = RoomBuilder.FindOuterMap(room);
        }
        _outer.transform.localScale = pending != null ? _outerSize : _outerSize * PreviewSize; // der gestrichelte Rand bleibt, bis er gewählt ist
        var shown = _outer.sharedMaterial.mainTexture != null;
        if (_outer.gameObject.activeSelf != shown) _outer.gameObject.SetActive(shown);
    }

    private GameObject IconAt(int index) => index == 0 ? _menuIcon : _draftIcon;

    /// <summary>Stehen mehrere beieinander, rücken die Namen untereinander.</summary>
    private float FreeLine(int index, int slot, float x, float z)
    {
        for (var tries = 0; tries < slot; tries++) // jeder Name weiter vorn schiebt höchstens einmal
            for (var other = 0; other < slot; other++)
            {
                if (_markers[index, other] is not { } marker || !marker.Root.activeSelf || !marker.Label.gameObject.activeSelf) continue;
                var taken = marker.Label.position;
                if (Mathf.Abs(taken.x - x) < LabelWidth && Mathf.Abs(taken.z - z) < LabelHeight) z = taken.z - LabelHeight - 0.05f;
            }
        return z;
    }

    private void UpdateMarker(int index, int slot)
    {
        var marker = _markers[index, slot];
        var known = _session.Find(slot) != null;
        if (marker == null && !known || IconAt(index) is not { } shownBy || shownBy == null) return;
        var icon = shownBy.transform;
        var peer = _players.PoseOf(slot);
        var room = peer is { } pose ? RoomSync.TileAt(pose.Position) : 0;
        var draft = _rooms.DraftTileOf(slot) is var tile && tile <= RoomPlacement.Columns * RoomPlacement.Ranks ? tile : 0;
        var visible = known && shownBy.activeInHierarchy && (room != 0 || draft != 0);
        if (marker == null)
        {
            if (!visible) return;
            marker = _markers[index, slot] = Build(icon, slot);
        }
        if (marker.Root.activeSelf != visible) marker.Root.SetActive(visible);
        if (!visible) return;

        var height = icon.position.y + slot * 0.01f; // übereinander flackert nichts
        marker.Arrow.gameObject.SetActive(room != 0);
        marker.Label.gameObject.SetActive(room != 0);
        if (room != 0)
        {
            marker.Arrow.SetPositionAndRotation(new Vector3(peer.Value.Position.x, height + 0.05f, peer.Value.Position.z), Quaternion.Euler(0f, peer.Value.Yaw + 180f, 0f)); // wie das Zeichen des Spiels
            marker.Label.position = new Vector3(peer.Value.Position.x, height + 0.1f, FreeLine(index, slot, peer.Value.Position.x, peer.Value.Position.z - LabelHeight));
            if (marker.Text.text != _session.NameOf(slot)) marker.Text.text = _session.NameOf(slot);
        }
        if (marker.TileNumber != draft)
        {
            marker.TileNumber = draft;
            if (marker.Tile != null) UnityEngine.Object.Destroy(marker.Tile);
            marker.Tile = draft == 0 ? null : BuildTile(draft, marker.Root.transform, index == 0);
            marker.Preview = null;
        }
        if (marker.Tile != null) ShowPreview(marker, _drafts.PointedMap(slot));
    }

    /// <summary>
    /// Während man selbst einen Raum wählt, kann das Spiel keinen anderen bauen. Was die Mitspieler inzwischen gezogen haben,
    /// liegt trotzdem schon auf dem Hausplan.
    /// </summary>
    private void UpdateChosen(int index)
    {
        var chosen = _chosen[index];
        var visible = _pending.Count > 0 && IconAt(index) is { } icon && icon != null && icon.activeInHierarchy;
        if (chosen == null)
        {
            if (!visible) return;
            chosen = _chosen[index] = new Chosen { Root = new GameObject("BPMP Räume") };
        }
        if (chosen.Root.activeSelf != visible) chosen.Root.SetActive(visible);
        if (!visible && _pending.Count > 0) return;
        _built.Clear();
        foreach (var tile in chosen.Rooms.Keys)
            if (!_pending.Exists(room => room.Tile == tile)) _built.Add(tile);
        foreach (var tile in _built)
        {
            if (chosen.Rooms[tile] != null) UnityEngine.Object.Destroy(chosen.Rooms[tile]);
            chosen.Rooms.Remove(tile);
        }
        foreach (var room in _pending)
        {
            if (chosen.Rooms.ContainsKey(room.Tile)) continue;
            var original = GameObject.Find($"{Grid}/Tile {room.Tile}")?.transform.Find($"Map Tile {room.Tile}");
            var map = original == null ? null : RoomBuilder.FindMap(room);
            if (map == null) { chosen.Rooms[room.Tile] = null; continue; }
            var copy = Copy("Raum", original, chosen.Root.transform);
            copy.transform.position += Vector3.up * 0.02f;
            var renderer = copy.GetComponent<MeshRenderer>();
            var template = renderer.sharedMaterial;
            renderer.sharedMaterial = new Material(template) { color = Color.white, mainTexture = map, renderQueue = template.renderQueue + 1 };
            chosen.Rooms[room.Tile] = copy;
        }
    }

    /// <summary>Etwas kleiner als das Feld, damit der gestrichelte Rand bleibt: Der Raum ist noch nicht gewählt.</summary>
    private static void ShowPreview(Marker marker, Texture map)
    {
        if (map == null)
        {
            if (marker.Preview != null) marker.Preview.gameObject.SetActive(false);
            return;
        }
        if (marker.Preview == null)
        {
            var original = GameObject.Find($"{Grid}/Tile {marker.TileNumber}").transform.Find($"Map Tile {marker.TileNumber}");
            var copy = Copy("Vorschau", original, marker.Tile.transform);
            copy.transform.localScale *= PreviewSize;
            copy.transform.position += Vector3.up * 0.02f;
            marker.Preview = copy.GetComponent<MeshRenderer>();
            var template = marker.Preview.sharedMaterial;
            marker.Preview.sharedMaterial = new Material(template) { color = Color.white, renderQueue = template.renderQueue + 1 };
        }
        marker.Preview.gameObject.SetActive(true);
        if (marker.Preview.sharedMaterial.mainTexture != map) marker.Preview.sharedMaterial.mainTexture = map;
    }

    private Marker Build(Transform icon, int slot)
    {
        var layer = icon.gameObject.layer;
        var template = icon.GetComponent<MeshRenderer>().sharedMaterial;
        var root = new GameObject("BPMP Karte");
        var arrow = Copy("Pfeil", icon, root.transform);
        arrow.GetComponent<MeshRenderer>().sharedMaterial = new Material(template) { color = Hud.Player(slot), renderQueue = template.renderQueue + 1 };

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
        text.color = Hud.Player(slot);
        text.outlineWidth = 0.15f;
        text.outlineColor = new Color32(0, 0, 0, 255);
        text.fontMaterial.renderQueue = template.renderQueue + 2;
        _log.Detail($"Karten-Markierung für Platz {slot}, '{icon.name}': Ebene {layer}, Höhe {icon.position.y:0.0}, Farbe {template.color.ToString()}, Schrift {text.font?.name}");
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
