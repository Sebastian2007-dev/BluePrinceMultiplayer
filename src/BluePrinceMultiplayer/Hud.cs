using System;
using System.Collections.Generic;
using Il2CppTMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BluePrinceMultiplayer;

/// <summary>Schriften der Einblendungen, beide aus dem Spiel. Title kennt nur Großbuchstaben.</summary>
internal enum Face { Text, Title }

/// <summary>
/// Zeichnet die Einblendungen der Mod über dem Spiel. Jedes Bild beginnt mit Begin, danach wird alles gezeichnet,
/// was zu sehen sein soll. Maße in Bildpunkten von links oben.
/// </summary>
internal static class Hud
{
    public static readonly Color White = new(0.96f, 0.97f, 1f, 1f);
    public static readonly Color Blue = new(0.42f, 0.74f, 1f, 1f); // Farbe des Ladebildschirms, heller
    private static readonly Color Paper = new(0.05f, 0.17f, 0.33f, 0.88f), Line = new(0.75f, 0.87f, 1f, 0.55f);

    private const int Order = 30000;
    private static readonly string[] FontNames = { "1820modern SDF", "Margo Serif SDF" };
    private const string Accents = "TypeNeat SDF"; // Umlaute und Akzente
    private const string World = "NotoSans"; // Namen in anderen Schriftsystemen

    private sealed class Slot
    {
        public RawImage Image;
        public TextMeshProUGUI Label;
        public RectTransform ImageArea, LabelArea;
        public string Text;
        public Rect ImageAt, LabelAt;
        public float Size;
        public Face Face;
        public bool FontSet;
    }

    private static GameObject _root;
    private static readonly List<Slot> Slots = new();
    private static int _used;
    private static TextMeshProUGUI _ruler;
    private static readonly TMP_FontAsset[] Fonts = new TMP_FontAsset[2];
    private static readonly Dictionary<(string, float, Face, float), Vector2> Sizes = new();

    /// <summary>Ein Hundertstel der Bildhöhe.</summary>
    public static float Unit => Screen.height / 100f;

    public static void Begin()
    {
        _used = 0;
        if (_root == null) Build();
    }

    public static void End()
    {
        for (var i = _used; i < Slots.Count; i++)
        {
            Show(Slots[i].Image, false);
            Show(Slots[i].Label, false);
        }
        Cover.EndFrame();
    }

    /// <summary>Szenenwechsel: Schriften, die eben noch fehlten, können jetzt da sein.</summary>
    public static void SceneLoaded()
    {
        Sizes.Clear();
        foreach (var slot in Slots) slot.FontSet = false;
    }

    public static void Box(Rect area, Color color) => Picture(area, null, color);

    /// <summary>Feld in der Art eines Bauplans: blaues Papier mit feiner heller Linie.</summary>
    public static void Panel(Rect area, float alpha = 1f)
    {
        Box(area, Fade(Paper, alpha));
        float inset = Mathf.Round(Unit * 0.4f), thin = Mathf.Max(1f, Mathf.Round(Unit * 0.12f));
        var inner = new Rect(area.x + inset, area.y + inset, area.width - inset * 2f, area.height - inset * 2f);
        var line = Fade(Line, alpha);
        Box(new Rect(inner.x, inner.y, inner.width, thin), line);
        Box(new Rect(inner.x, inner.yMax - thin, inner.width, thin), line);
        Box(new Rect(inner.x, inner.y + thin, thin, inner.height - thin * 2f), line);
        Box(new Rect(inner.xMax - thin, inner.y + thin, thin, inner.height - thin * 2f), line);
    }

    public static void Picture(Rect area, Texture picture, Color color)
    {
        var slot = Next();
        Show(slot.Label, false);
        Show(slot.Image, true);
        Place(slot.ImageArea, ref slot.ImageAt, area);
        slot.Image.texture = picture;
        slot.Image.color = color;
    }

    /// <summary>Text mit dunklem Schatten. Größe in Hundertsteln der Bildhöhe. Shadow: derselbe Text ohne Farben.</summary>
    public static void Text(Rect area, string text, float size, Color color, TextAlignmentOptions align = TextAlignmentOptions.TopLeft, Face face = Face.Text, string shadow = null)
    {
        var shift = Mathf.Max(1f, Mathf.Round(Unit * 0.14f));
        Write(new Rect(area.x + shift, area.y + shift, area.width, area.height), shadow ?? text, size, new Color(0f, 0f, 0f, 0.8f * color.a), align, face);
        Write(area, text, size, color, align, face);
    }

    public static Vector2 Measure(string text, float size, float width = 10000f, Face face = Face.Text)
    {
        var key = (text, size, face, width);
        if (Sizes.TryGetValue(key, out var known)) return known;
        if (Sizes.Count > 300) Sizes.Clear();
        Font(_ruler, face);
        _ruler.fontSize = size * Unit;
        return Sizes[key] = _ruler.GetPreferredValues(text, width, 10000f);
    }

    /// <summary>Fremden Text so zeigen, wie er ist, ohne Auszeichnungen auszuwerten.</summary>
    public static string Plain(string text) => text.Replace("<", "<noparse><</noparse>");

    public static Color Fade(Color color, float alpha) => new(color.r, color.g, color.b, color.a * alpha);

    private static void Write(Rect area, string text, float size, Color color, TextAlignmentOptions align, Face face)
    {
        var slot = Next();
        Show(slot.Image, false);
        Show(slot.Label, true);
        Place(slot.LabelArea, ref slot.LabelAt, area);
        if (!slot.FontSet || slot.Face != face)
        {
            slot.FontSet = Font(slot.Label, face);
            slot.Face = face;
        }
        if (slot.Text != text) slot.Label.text = slot.Text = text;
        if (slot.Size != size * Unit) slot.Label.fontSize = slot.Size = size * Unit;
        slot.Label.alignment = align;
        slot.Label.color = color;
    }

    private static void Place(RectTransform target, ref Rect at, Rect area)
    {
        if (at == area) return;
        at = area;
        target.anchoredPosition = new Vector2(area.x, -area.y);
        target.sizeDelta = new Vector2(area.width, area.height);
    }

    private static void Show(Component part, bool show)
    {
        if (part.gameObject.activeSelf != show) part.gameObject.SetActive(show);
    }

    private static Slot Next()
    {
        if (_used == Slots.Count) Slots.Add(NewSlot());
        return Slots[_used++];
    }

    private static Slot NewSlot()
    {
        var image = Part("Bild").AddComponent<RawImage>();
        var label = NewLabel("Text");
        image.raycastTarget = false;
        return new Slot { Image = image, Label = label, ImageArea = image.rectTransform, LabelArea = label.rectTransform };
    }

    private static TextMeshProUGUI NewLabel(string name)
    {
        var label = Part(name).AddComponent<TextMeshProUGUI>();
        label.raycastTarget = false;
        label.enableWordWrapping = true;
        label.overflowMode = TextOverflowModes.Overflow;
        label.text = "";
        return label;
    }

    private static GameObject Part(string name)
    {
        var part = new GameObject(name);
        var area = part.AddComponent<RectTransform>();
        area.SetParent(_root.transform, false);
        area.anchorMin = area.anchorMax = area.pivot = new Vector2(0f, 1f);
        part.SetActive(false);
        return part;
    }

    private static void Build()
    {
        Slots.Clear();
        _root = new GameObject("Blue Prince Multiplayer HUD");
        Object.DontDestroyOnLoad(_root);
        var canvas = _root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = Order;
        _ruler = NewLabel("Maß"); // misst nur, bleibt leer. Ausgeschaltet würde TextMesh Pro falsch messen.
        _ruler.gameObject.SetActive(true);
    }

    /// <summary>Wahr, wenn die Schrift des Spiels gefunden ist.</summary>
    private static bool Font(TextMeshProUGUI label, Face face)
    {
        var font = Fonts[(int)face] ??= FindFont(face);
        if (font == null) return false;
        if (label.font == null || label.font.Pointer != font.Pointer) label.font = font;
        return true;
    }

    private static TMP_FontAsset FindFont(Face face)
    {
        TMP_FontAsset source = null, accents = null;
        var world = new List<TMP_FontAsset>();
        foreach (var font in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
        {
            if (font.name == FontNames[(int)face]) source = font;
            else if (font.name == Accents) accents = font;
            else if (font.name.StartsWith(World)) world.Add(font);
        }
        if (source == null) return null;
        // Eine Kopie, damit die Schriften des Spiels unverändert bleiben.
        var copy = Object.Instantiate(source);
        copy.name = source.name + " Multiplayer";
        copy.hideFlags = HideFlags.DontUnloadUnusedAsset;
        var spare = new Il2CppSystem.Collections.Generic.List<TMP_FontAsset>();
        if (accents != null) spare.Add(accents);
        foreach (var font in world) spare.Add(font);
        copy.fallbackFontAssetTable = spare;
        return copy;
    }
}
