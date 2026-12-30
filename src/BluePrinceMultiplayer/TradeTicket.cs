using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppBluePrince.Inputs;
using Il2CppBluePrince.UI;
using Il2CppTMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BluePrinceMultiplayer;

/// <summary>Eine Zeile zum Anklicken. Item: Gegenstand, dessen Zeichnung rechts erscheint.</summary>
internal readonly record struct TicketLine(string Text, string Item);

/// <summary>
/// Der Zettel zum Tauschen. Eine Kopie des Zettels der Garderobe, ohne deren Ablauf: Hier wird nur gewählt.
/// </summary>
internal sealed class TradeTicket
{
    public const int Nothing = -1, Closed = -2;

    private const string Overlay = "UI OVERLAY CAM", Source = "Coatcheck Menu";
    private const string Ticket = "Selection Menu/TICKET MENU", Frame = Ticket + "/FRAME TEMPLATE (1)", List = Ticket + "/ITEM LIST";
    private const string ExitSign = "Colliders/Exit Sign";
    private const int Lines = 10;
    private const int ClickLayer = 10;
    private const int Arrow = 1, Hand = 5, NoCursor = 0;
    private static readonly Color Ink = Color.black, Chosen = new(0.05f, 0.36f, 0.68f, 1f);

    private Camera _camera;
    private GameObject _root;
    private TextMeshPro _small, _big, _name, _print;
    private readonly TextMeshPro[] _lines = new TextMeshPro[Lines];
    private Transform _next, _back, _exit;
    private MeshFilter _icon;
    private IReadOnlyList<TicketLine> _content = Array.Empty<TicketLine>();
    private int _page, _selected = Nothing;
    private Vector3 _mouse;
    private bool _closing, _fitted;
    private float _openedAt;

    public bool IsOpen { get; private set; }

    /// <summary>Bild, in dem er zuletzt geschlossen wurde.</summary>
    public int ClosedAt { get; private set; } = -2;

    /// <summary>Falsch, wenn das Spiel gerade kein Fenster zulässt.</summary>
    public bool Open(string small, string big, string name, string print, IReadOnlyList<TicketLine> lines)
    {
        if (_root == null && !Build()) return false;
        if (PlayerFsm() is not { } player) return false;
        if (!IsOpen) player.SendEvent("QuickFreeze");
        IsOpen = true;
        _closing = false;
        _openedAt = Time.realtimeSinceStartup;
        _content = lines;
        _page = 0;
        _selected = Nothing;
        _mouse = Input.mousePosition;
        _root.SetActive(true);
        if (!_fitted)
        {
            _fitted = true; // messen geht erst, wenn der Zettel zu sehen ist
            var width = Width(_small);
            Fit(_small, width);
            Fit(_big, width);
            Fit(_name, Width(_name));
            _name.alignment = TextAlignmentOptions.Top;
        }
        _small.text = small;
        _big.text = "\n" + big;
        _name.text = name;
        _print.text = print;
        ShowPage();
        return true;
    }

    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        ClosedAt = Time.frameCount;
        if (_root != null) _root.SetActive(false);
        PlayerFsm()?.SendEvent("QuickUnfreeze");
    }

    /// <summary>Nach einem Szenenwechsel ist alles mit der alten Szene verschwunden.</summary>
    public void Forget()
    {
        IsOpen = false;
        _root = null;
        _fitted = false;
    }

    /// <summary>Gewählte Zeile, sonst <see cref="Nothing"/> oder <see cref="Closed"/>.</summary>
    public int Update()
    {
        if (!IsOpen || _root == null) return Nothing;
        if (_closing) return Closed; // ein Bild später, sonst öffnet dasselbe Escape das Menü des Spiels
        if (Input.GetKeyDown(KeyCode.Escape) || GameInput.Down("back")) { _closing = true; return Nothing; }
        if (Time.realtimeSinceStartup - _openedAt < 0.15f) return Nothing; // der Klick, der geöffnet hat

        var under = Under();
        if (Input.mousePosition != _mouse)
        {
            _mouse = Input.mousePosition;
            Select(LineOf(under));
        }
        if (GameInput.Down("down") || Input.GetKeyDown(KeyCode.DownArrow)) Step(1);
        else if (GameInput.Down("up") || Input.GetKeyDown(KeyCode.UpArrow)) Step(-1);
        SetCursor(under == null ? Arrow : Hand);

        if (Input.GetMouseButtonDown(0) && under != null)
        {
            if (under == _exit) return Closed;
            if (under == _next) Turn(1);
            else if (under == _back) Turn(-1);
            else if (LineOf(under) is >= 0 and var line) return line;
        }
        return _selected >= 0 && (GameInput.Down("enter") || Input.GetKeyDown(KeyCode.Return)) ? _selected : Nothing;
    }

    /// <summary>Handzeichen des Spiels für alles, was sich anklicken lässt.</summary>
    public static void SetCursor(int cursor)
    {
        if (Fsms.Find("Global Manager")?.FsmVariables.GetFsmInt("NewCursor") is { } current && current.Value != cursor) current.Value = cursor;
    }

    public static int Cursor => Fsms.Find("Global Manager")?.FsmVariables.GetFsmInt("NewCursor").Value ?? NoCursor;

    private void Step(int by)
    {
        if (_content.Count == 0) return;
        var target = _selected < 0 ? _page * Lines : Mathf.Clamp(_selected + by, 0, _content.Count - 1);
        if (target / Lines != _page) { _page = target / Lines; ShowPage(); }
        Select(target);
    }

    private void Turn(int by)
    {
        _page += by;
        _selected = Nothing;
        ShowPage();
    }

    private void ShowPage()
    {
        for (var i = 0; i < Lines; i++)
        {
            var at = _page * Lines + i;
            _lines[i].text = at < _content.Count ? _content[at].Text : "";
            _lines[i].color = Ink;
        }
        _next.gameObject.SetActive((_page + 1) * Lines < _content.Count);
        _back.gameObject.SetActive(_page > 0);
        ShowIcon(_content.Count > 0 ? _content[_page * Lines].Item : null);
    }

    private void Select(int line)
    {
        if (_selected == line) return;
        _selected = line;
        for (var i = 0; i < Lines; i++) _lines[i].color = _page * Lines + i == line ? Chosen : Ink;
        if (line >= 0) ShowIcon(_content[line].Item);
    }

    private void ShowIcon(string item) => _icon.sharedMesh = item == null ? null : Inventory.IconMesh(item);

    private int LineOf(Transform target)
    {
        for (var i = 0; target != null && i < Lines; i++)
            if (target == _lines[i].transform) return _page * Lines + i is var at && at < _content.Count ? at : Nothing;
        return Nothing;
    }

    private Transform Under()
    {
        foreach (var hit in Physics.RaycastAll(_camera.ScreenPointToRay(Input.mousePosition), 100f, 1 << ClickLayer, QueryTriggerInteraction.Collide))
        {
            var target = hit.transform;
            if (target == _exit || target == _next || target == _back || LineOf(target) >= 0) return target;
        }
        return null;
    }

    private static PlayMakerFSM PlayerFsm()
    {
        var player = GameObject.Find("FPS Home/FPSController - Prince");
        if (player == null) return null;
        foreach (var fsm in player.GetComponents<PlayMakerFSM>())
            if (fsm.FsmName == "FSM") return fsm;
        return null;
    }

    private bool Build()
    {
        var overlay = GameObject.Find(Overlay);
        var source = overlay == null ? null : overlay.transform.Find(Source);
        if (source == null) return false;
        _camera = overlay.GetComponent<Camera>();

        // In einem inaktiven Behälter kopieren, damit vom Ablauf der Garderobe nichts anläuft.
        var workshop = new GameObject("Multiplayer Workshop");
        workshop.SetActive(false);
        var copy = Object.Instantiate(source.gameObject, workshop.transform);
        copy.SetActive(false);
        copy.name = "Multiplayer Trade Ticket";
        Strip<PlayMakerFSM>(copy);
        Strip<PlayMakerArrayListProxy>(copy);
        Strip<UIScreen>(copy);
        Strip<ControllerSelector>(copy);
        Strip<ControllerSelectable>(copy);
        var parts = copy.transform;
        foreach (var unused in new[] { "Menu Buttons", "Already Checked In", "Retrieval Menu", "Colliders/Collider 1", "Colliders/Collider 2", "Static UI/Coatcheck Title", "Static UI/Locksmith Shadow", "Static UI/Hanger Icon", "Selection Menu/CHECKED text", "Selection Menu/NO INVENTORY" })
            if (parts.Find(unused) is { } part && part != null) part.gameObject.SetActive(false);
        parts.Find("Selection Menu").gameObject.SetActive(true);
        parts.Find(Ticket).gameObject.SetActive(true);

        TextMeshPro Label(string path) => parts.Find(path).GetComponent<TextMeshPro>();
        _small = Label(Frame + "/Select an item");
        _big = Label(Frame + "/To Check");
        _name = Label(Frame + "/Claim Ticket");
        _print = Label(Frame + "/Fine Print");
        parts.Find(Frame + "/Number").gameObject.SetActive(false);
        for (var i = 0; i < Lines; i++)
        {
            _lines[i] = Label($"{List}/{i}");
            _lines[i].gameObject.SetActive(true);
        }
        _next = parts.Find(List + "/NEXT");
        _back = parts.Find(List + "/BACK");
        _exit = parts.Find(ExitSign);
        _icon = parts.Find(Ticket + "/Claim Ticket Icon").GetComponent<MeshFilter>();
        parts.SetParent(overlay.transform, false);
        parts.localPosition = source.localPosition;
        Object.Destroy(workshop);
        _root = copy;
        return true;
    }

    /// <summary>Namen sind verschieden lang: lieber kleiner als über den Rand. Der Platz ist der des ursprünglichen Texts.</summary>
    private static void Fit(TextMeshPro label, float width)
    {
        var area = label.rectTransform;
        label.ForceMeshUpdate();
        area.localPosition += area.localRotation * new Vector3(label.textBounds.min.x * area.localScale.x, 0f, 0f);
        var margin = label.margin;
        label.margin = new Vector4(0f, margin.y, 0f, margin.w);
        area.pivot = new Vector2(0f, area.pivot.y);
        area.sizeDelta = new Vector2(width, area.sizeDelta.y);
        label.richText = false;
        label.fontSizeMax = label.fontSize;
        label.fontSizeMin = label.fontSize * 0.35f;
        label.enableAutoSizing = true;
        label.enableWordWrapping = false;
    }

    private static float Width(TextMeshPro label)
    {
        label.ForceMeshUpdate();
        return label.textBounds.size.x;
    }

    private static void Strip<T>(GameObject root) where T : Component
    {
        foreach (var part in root.GetComponentsInChildren<T>(true)) Object.DestroyImmediate(part);
    }

#if DEV
    public void Choose(int line) => Select(line);
#endif
}
