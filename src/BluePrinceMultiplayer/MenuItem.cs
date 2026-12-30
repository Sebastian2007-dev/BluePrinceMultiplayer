using Il2Cpp;
using Il2CppBluePrince.Inputs;
using Il2CppHutongGames.PlayMaker;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppTMPro;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Menüpunkt aus der Kopie eines echten Punkts. Schrift, Farben, Pfeile, Töne, Maus- und Controllerauswahl
/// stammen damit unverändert aus dem Spiel.
/// </summary>
internal sealed class MenuItem
{
    private const string ClickedState = "Fade Out 3"; // Zustand nach dem Anklicken im Punkt "Profiles"
    private const string NormalEvent = "Event 10";

    private readonly GameObject _object;
    private readonly PlayMakerFSM _fsm;
    private readonly bool _native;
    private bool _prepared;
    private float _areaHeight;
    private float _areaWidth, _width; // Klickfläche des Vorbilds und die passende zum Text

    public ControllerSelectable Selectable { get; }
    public string State => _fsm.ActiveStateName;

    /// <param name="label">null: Der Punkt behält Text und Wirkung des Originals.</param>
    public MenuItem(Transform template, Transform parent, ControllerSelector selector, string name, string label)
    {
        _object = Object.Instantiate(template.gameObject, parent);
        _object.name = name;
        _object.SetActive(false);
        _fsm = _object.GetComponent<PlayMakerFSM>();
        _native = label == null;
        Selectable = _object.GetComponent<ControllerSelectable>();
        Selectable.TargetSelector = selector;
        if (label != null) SetLabel(label);
    }

    /// <summary>Die Pfeile sitzen passend zum Wort des Vorbilds und rücken bei längeren Wörtern nach außen.</summary>
    public void SetLabel(string label)
    {
        var text = _object.GetComponentInChildren<TextMeshPro>(true);
        if (text.text == label) return;
        text.richText = false;
        var extra = (text.GetPreferredValues(label).x - text.GetPreferredValues(text.text).x) / 2f;
        text.text = label;
        var area = _object.GetComponent<BoxCollider>();
        if (_areaWidth == 0f) _areaWidth = _width = area.size.x;
        _width += 2f * extra;
        area.size = new Vector3(Mathf.Max(_areaWidth, _width), area.size.y, area.size.z);
        foreach (var name in new[] { "arrow_pivot_l", "arrow_pivot_r" })
        {
            var arrow = _object.transform.Find("Arrow_selector/" + name);
            arrow.localPosition += new Vector3(name.EndsWith("l") ? -extra : extra, 0f, 0f);
        }
    }

    public void SetActive(bool active)
    {
        if (_object.activeSelf != active) _object.SetActive(active);
    }

    /// <param name="squeeze">Anteil des normalen Zeilenabstands. Die Klickfläche schrumpft mit, sonst überlappen sich Nachbarn.</param>
    public void Place(float x, float y, float z, float squeeze = 1f)
    {
        _object.transform.localPosition = new Vector3(x, y, z);
        var area = _object.GetComponent<BoxCollider>();
        if (_areaHeight == 0f) _areaHeight = area.size.y;
        area.size = new Vector3(area.size.x, _areaHeight * squeeze, area.size.z);
    }

    /// <summary>Übernimmt die Farbe des Vorbilds, sie wechselt mit dem Spielmodus des Profils.</summary>
    public void CopyColor(PlayMakerFSM source)
    {
        var color = source.FsmVariables.GetFsmColor("Button Color").Value;
        var own = _fsm.FsmVariables.GetFsmColor("Button Color");
        if (own.Value == color) return;
        own.Value = color;
        _object.GetComponentInChildren<TextMeshPro>(true).color = color;
    }

    /// <summary>Übernimmt einen Text, den das Spiel nur beim Vorbild einträgt.</summary>
    public void CopyText(Transform source, string child)
    {
        var original = source.Find(child)?.GetComponent<TextMeshPro>();
        var own = _object.transform.Find(child)?.GetComponent<TextMeshPro>();
        if (original != null && own != null && own.text != original.text) own.text = original.text;
    }

    /// <summary>Jedes Bild aufrufen. Meldet jeden Klick genau einmal.</summary>
    public bool WasClicked()
    {
        if (_native || !_object.activeInHierarchy) return false;
        if (!_prepared) Prepare();
        if (_fsm.ActiveStateName != ClickedState) return false;
        _fsm.SendEvent(NormalEvent);
        return true;
    }

    /// <summary>Nimmt dem Klick die Wirkung des Originals. Erst möglich, wenn die FSM läuft.</summary>
    private void Prepare()
    {
        _prepared = true;
        foreach (var state in _fsm.FsmStates)
            if (state.Name == ClickedState) state.Transitions = new Il2CppReferenceArray<FsmTransition>(0);
    }
}
