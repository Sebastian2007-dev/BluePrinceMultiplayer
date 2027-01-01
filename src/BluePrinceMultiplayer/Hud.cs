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
    public static readonly Color Soft = new(0.84f, 0.86f, 0.88f, 1f); // Nebensachen
    private static readonly Color[] Players = { new(0.96f, 0.83f, 0.55f, 1f), new(0.5f, 0.87f, 0.82f, 1f), new(0.87f, 0.68f, 0.96f, 1f), new(0.72f, 0.88f, 0.5f, 1f) }; // Messing wie die Schilder im Haus (Host), Türkis, Flieder, Blattgrün
    /// <summary>Farbe eines Spielers im Chat, über seinem Kopf und auf der Karte.</summary>
    public static Color Player(int slot) => Players[slot is >= 0 and < 4 ? slot : 1];
    private static readonly Color Shade = new(0.02f, 0.025f, 0.035f, 0.5f), Line = new(0.93f, 0.95f, 0.97f, 0.6f);

    private const int Order = 30000;
    private static string[] FontNames = { "angltrr SDF", "angltrr SDF" };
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

    /// <summary>Breite einer feinen Linie.</summary>
    public static float Thin => Mathf.Max(1f, Mathf.Round(Unit * 0.12f));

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

#if DEV
    public static bool TestFonts;
    private static readonly List<TextMeshProUGUI> Samples = new();

    public static void UseFonts(string text, string title)
    {
        FontNames = new[] { text, title };
        Fonts[0] = Fonts[1] = null;
        SceneLoaded();
    }

    /// <summary>Alle Schriften des Spiels mit demselben Satz.</summary>
    public static void DrawFonts()
    {
        Box(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0f, 0f, 0f, 0.8f));
        if (Samples.Count > 0) return;
        var known = new HashSet<string>();
        foreach (var font in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
        {
            if (!known.Add(font.name)) continue;
            var label = NewLabel("Probe");
            label.font = font;
            label.fontSize = Unit * 2.4f;
            label.text = $"{font.name}: StampiGames is starting the game. Hi, wo bist du? 0123";
            label.rectTransform.anchoredPosition = new Vector2(Unit * 2f + Samples.Count % 2 * Screen.width * 0.5f, -Unit * (1f + Samples.Count / 2 * 4.6f));
            label.rectTransform.sizeDelta = new Vector2(Screen.width * 0.47f, Unit * 4f);
            label.gameObject.SetActive(true);
            Samples.Add(label);
        }
    }
#endif

    /// <summary>Feld in der Art der Fenster des Spiels: dunkel durchscheinend, mit feinen doppelten Linien.</summary>
    public static void Panel(Rect area, float alpha = 1f)
    {
        Box(area, Fade(Shade, alpha));
        Frame(area, 0f, Fade(Line, alpha * 0.4f));
        Frame(area, Mathf.Round(Unit * 0.5f), Fade(Line, alpha));
    }

    private static void Frame(Rect area, float inset, Color line)
    {
        var thin = Thin;
        var inner = new Rect(area.x + inset, area.y + inset, area.width - inset * 2f, area.height - inset * 2f);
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
