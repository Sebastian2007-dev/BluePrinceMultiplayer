using System.Collections.Generic;
using Il2CppTMPro;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>Spielerliste links neben dem Menü: Bild und Name von jedem in der Lobby. Wächst mit der Zahl der Spieler.</summary>
internal sealed class LobbyPanel
{
    // Anteile des Bildes, gemessen von links oben.
    private const float Left = 0.022f, Top = 0.385f, RowStep = 0.085f, Picture = 0.062f, TextGap = 0.008f, Right = 0.182f;
    private const int SortingOrder = 50;

    private sealed class Row
    {
        public GameObject Root;
        public SpriteRenderer Picture;
        public Texture2D Shown;
        public TextMeshPro Name;
    }

    private readonly TextMeshPro _template;
    private readonly Transform _parent;
    private readonly List<Row> _rows = new();
    private TextMeshPro _title;

    /// <param name="template">Vorlage für Schrift und Farbe.</param>
    public LobbyPanel(TextMeshPro template, Transform parent)
    {
        _template = template;
        _parent = parent;
    }

    public void Show(List<LobbyPlayer> players, int places)
    {
        var camera = Camera.main;
        if (camera == null) return;
        if (_title == null) _title = Text("Players", 1f);
        _title.gameObject.SetActive(players.Count > 0);
        Place(camera, _title, Left, Top - 0.045f, Right);
        _title.text = $"Players {players.Count}/{places}";
        while (_rows.Count < players.Count) _rows.Add(Build());

        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            var used = i < players.Count;
            if (row.Root.activeSelf != used) row.Root.SetActive(used);
            if (!used) continue;
            var player = players[i];
            if (row.Shown != player.Picture)
            {
                row.Shown = player.Picture;
                var size = player.Picture.width;
                row.Picture.sprite = Sprite.Create(player.Picture, new Rect(0f, 0f, size, player.Picture.height), new Vector2(0f, 1f), size);
            }
            var y = Top + i * RowStep;
            var corner = At(camera, Left, y);
            var side = (At(camera, Left, y + Picture) - corner).magnitude;
            row.Picture.transform.position = corner;
            row.Picture.transform.localScale = Vector3.one * (side / _parent.lossyScale.y);
            Place(camera, row.Name, Left + Picture / camera.aspect + TextGap, y + Picture / 2f, Right);
            var name = player.IsHost ? player.Name + "\nHost" : player.Name;
            if (row.Name.text != name) row.Name.text = name;
        }
    }

    public void Hide()
    {
        if (_title != null) _title.gameObject.SetActive(false);
        foreach (var row in _rows)
            if (row.Root.activeSelf) row.Root.SetActive(false);
    }

    private Row Build()
    {
        var root = new GameObject("Player");
        root.transform.SetParent(_parent, false);
        var picture = new GameObject("Picture") { layer = _template.gameObject.layer };
        picture.transform.SetParent(root.transform, false);
        var renderer = picture.AddComponent<SpriteRenderer>();
        renderer.sortingOrder = SortingOrder;
        var name = Text("Name", 0.9f);
        name.transform.SetParent(root.transform, true);
        return new Row { Root = root, Picture = renderer, Name = name };
    }

    private TextMeshPro Text(string name, float size)
    {
        var copy = Object.Instantiate(_template.gameObject, _parent);
        copy.name = name;
        copy.SetActive(true);
        var text = copy.GetComponent<TextMeshPro>();
        text.richText = false;
        text.enableWordWrapping = false;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.alignment = TextAlignmentOptions.Left;
        text.rectTransform.pivot = new Vector2(0f, 0.5f);
        text.fontSizeMax = _template.fontSize * size;
        text.fontSizeMin = _template.fontSize * size * 0.6f;
        text.enableAutoSizing = true;
        text.text = "";
        return text;
    }

    private void Place(Camera camera, TextMeshPro text, float x, float y, float right)
    {
        text.transform.position = At(camera, x, y);
        var width = (At(camera, right, y) - At(camera, x, y)).magnitude / text.transform.lossyScale.x;
        var height = (At(camera, x, y + Picture) - At(camera, x, y)).magnitude / text.transform.lossyScale.y;
        text.rectTransform.sizeDelta = new Vector2(width, height);
    }

    private Vector3 At(Camera camera, float x, float y)
    {
        var depth = Vector3.Dot(_template.transform.position - camera.transform.position, camera.transform.forward);
        return camera.ViewportToWorldPoint(new Vector3(x, 1f - y, depth));
    }
}
