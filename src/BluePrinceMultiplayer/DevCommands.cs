#if DEV
using System;
using System.Globalization;
using System.IO;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Fernsteuerung für automatische Tests, nur im Entwickler-Build (-p:Dev=true). Liest Befehle aus einer Datei,
/// damit das Spiel stumm hinter anderen Fenstern laufen kann, ohne Maus, Tastatur oder Fokus zu brauchen.
/// </summary>
internal sealed class DevCommands
{
    private const float PollInterval = 0.2f;

    private static readonly string Folder = MelonLoader.Utils.MelonEnvironment.UserDataDirectory;
    private static readonly string CommandFile = Path.Combine(Folder, "BluePrinceMultiplayer-befehle.txt");

    private readonly MelonLogger.Instance _log;
    private readonly Func<string, string[], bool> _handler;
    private float _nextPoll;

    /// <summary>Die Testkopie ist stumm. Messungen brauchen kurz einen winzigen Wert.</summary>
    public static float Volume { private get; set; }

    public DevCommands(MelonLogger.Instance log, Func<string, string[], bool> handler)
    {
        _log = log;
        _handler = handler;
        AudioListener.volume = 0f; // schon bevor das erste Bild kommt
    }

    public void Update()
    {
        Application.runInBackground = true;
        AudioListener.volume = Volume;
        if (Time.realtimeSinceStartup < _nextPoll) return;
        _nextPoll = Time.realtimeSinceStartup + PollInterval;
        if (!File.Exists(CommandFile)) return;

        string[] lines;
        try
        {
            lines = File.ReadAllLines(CommandFile);
            File.Delete(CommandFile);
        }
        catch (IOException) { return; } // wird gerade geschrieben

        foreach (var line in lines)
        {
            var parts = line.Split('|', StringSplitOptions.TrimEntries);
            if (parts[0].Length == 0) continue;
            try
            {
                var known = Run(parts[0], parts[1..]) || _handler(parts[0], parts[1..]);
                _log.Msg($"[Befehl] {line}: {(known ? "ok" : "unbekannt")}");
            }
            catch (Exception e)
            {
                _log.Error($"[Befehl] {line}: {e}");
            }
        }
    }

    private bool Run(string command, string[] args)
    {
        switch (command)
        {
            case "bild":
                ScreenCapture.CaptureScreenshot(Path.Combine(Folder, args[0] + ".png"));
                return true;
            case "fsm":
                FsmDump.Write(Path.Combine(Folder, "BluePrinceMultiplayer-fsm.log"), args);
                return true;
            case "fsmalle":
                FsmDump.WriteAll(Path.Combine(Folder, "BluePrinceMultiplayer-fsmalle.log"));
                return true;
            case "es3": // was das Spiel an Spielstand im Speicher hält
                foreach (var entry in Il2Cpp.ES3File.cachedFiles)
                    _log.Msg($"ES3-Cache '{entry.Key}': {entry.Value.GetKeys().Length} Schlüssel ({string.Join(", ", entry.Value.GetKeys())}), Pfad {entry.Value.settings?.path}");
                var defaults = Il2Cpp.ES3Settings.defaultSettings;
                _log.Msg($"ES3-Vorgabe: Pfad {defaults.path}, Ort {defaults.location}, voll {defaults.FullPath}, Verschlüsselung {defaults.encryptionType}, Kompression {defaults.compressionType}");
                return true;
            case "maße": // Objekt, Muster: Ort und Größe sichtbarer Teile darunter
                var search = new System.Text.RegularExpressions.Regex(args.Length > 1 ? string.Join("|", args[1..]) : ".", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                foreach (var part in GameObject.Find(args[0]).GetComponentsInChildren<Transform>(true))
                {
                    if (!search.IsMatch(part.name)) continue;
                    var bounds = part.GetComponent<Renderer>() is { } shown ? $" Mitte {shown.bounds.center.ToString("0.000")} Größe {shown.bounds.size.ToString("0.000")} Material {string.Join(",", System.Array.ConvertAll((Material[])shown.sharedMaterials, m => m == null ? "-" : $"{m.name}<{m.shader.name}>"))}" : "";
                    _log.Msg($"{FsmDump.PathOf(part)} {part.position.ToString("0.000")} Drehung {part.eulerAngles.ToString("0")} {(part.gameObject.activeInHierarchy ? "" : "aus")}{bounds}");
                }
                return true;
            case "formen": // Muster: Formen im Speicher mit Größe in Metern
                var shapes = new System.Text.RegularExpressions.Regex(string.Join("|", args), System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                foreach (var filter in Resources.FindObjectsOfTypeAll<MeshFilter>())
                    if (filter.sharedMesh != null && shapes.IsMatch(filter.name) && !filter.name.StartsWith("OUT"))
                        _log.Msg($"Form {FsmDump.PathOf(filter.transform)} {Vector3.Scale(filter.sharedMesh.bounds.size, filter.transform.lossyScale).ToString("0.00")} {filter.sharedMesh.vertexCount} Punkte, Material {filter.GetComponent<MeshRenderer>()?.sharedMaterial?.name}");
                return true;
            case "flächen": // Objekt: Teilflächen seiner Form im eigenen Raum
                var form = GameObject.Find(args[0]).GetComponent<MeshFilter>().sharedMesh;
                for (var i = 0; i < form.subMeshCount; i++) _log.Msg($"Fläche {i}: Mitte {form.GetSubMesh(i).bounds.center.ToString("0.000")} Größe {form.GetSubMesh(i).bounds.size.ToString("0.000")}, lesbar {form.isReadable}");
                return true;
            case "kameras":
                foreach (var camera in Resources.FindObjectsOfTypeAll<Camera>())
                    _log.Msg($"Kamera {FsmDump.PathOf(camera.transform)} an {camera.isActiveAndEnabled} Tiefe {camera.depth} Ebenen {camera.cullingMask:X} Ziel {camera.targetTexture?.name} Ort {camera.transform.position.ToString("0.0")} Feld {camera.fieldOfView} ortho {camera.orthographic} {camera.orthographicSize} {camera.clearFlags}");
                return true;
            case "objekte": // aktive Objekte, deren Name den Text enthält
                foreach (var transform in UnityEngine.Object.FindObjectsOfType<Transform>())
                {
                    if (!transform.name.Contains(args[0], StringComparison.OrdinalIgnoreCase)) continue;
                    var text = FsmDump.PathOf(transform) + " " + transform.position.ToString() + $" Drehung {transform.eulerAngles.y:0}:";
                    foreach (var component in transform.GetComponents<Component>()) text += " " + component.GetIl2CppType().Name;
                    _log.Msg(text);
                }
                return true;
            case "schriften":
                foreach (var font in Resources.FindObjectsOfTypeAll<Il2CppTMPro.TMP_FontAsset>()) 
                {
                    var letters = "";
                    for (var i = 0; i < font.characterTable.Count; i++) letters += (char)font.characterTable[i].unicode;
                    _log.Msg($"Schrift {font.name}: {letters}; Ersatz {font.fallbackFontAssetTable?.Count}");
                }
                return true;
            case "lichter": // die gerade leuchten
                foreach (var light in Resources.FindObjectsOfTypeAll<Light>())
                    if (light.isActiveAndEnabled) _log.Msg($"Licht {FsmDump.PathOf(light.transform)}: {light.type}, Stärke {light.intensity}, Maske {light.cullingMask}, Farbe {light.color.ToString()}");
                return true;
            case "leinwand": // Name, 0 oder 1: Canvas dieses Namens, auch wenn er aus ist
                foreach (var canvas in Resources.FindObjectsOfTypeAll<Canvas>())
                {
                    if (canvas.gameObject.name != args[0] || !canvas.gameObject.scene.IsValid()) continue;
                    _log.Msg($"Canvas {FsmDump.PathOf(canvas.transform)}: {canvas.renderMode}, Kamera {canvas.worldCamera?.name}, aktiv {canvas.gameObject.activeInHierarchy}");
                    foreach (var graphic in canvas.GetComponentsInChildren<UnityEngine.UI.Graphic>(true))
                        _log.Msg($"  {graphic.name} aktiv {graphic.gameObject.activeSelf}, Farbe {graphic.color.ToString()}, Material {graphic.material?.name} ({graphic.material?.shader?.name})");
                    if (args.Length > 1) canvas.gameObject.SetActive(args[1] == "1");
                }
                return true;
            case "wecke": // Ende des Pfads: Objekt samt allem darüber einschalten
                foreach (var fsm in Resources.FindObjectsOfTypeAll<Il2Cpp.PlayMakerFSM>())
                {
                    if (!fsm.gameObject.scene.IsValid() || !FsmDump.PathOf(fsm.transform).EndsWith(args[0])) continue;
                    for (var parent = fsm.transform; parent != null; parent = parent.parent) parent.gameObject.SetActive(true);
                    _log.Msg($"Geweckt {FsmDump.PathOf(fsm.transform)} bei {fsm.transform.position.ToString("0.0")}: {fsm.ActiveStateName}");
                }
                return true;
            case "einaus": // Pfad unter einem aktiven Objekt, 0 oder 1
                GameObject.Find(args[0].Split('/')[0]).transform.Find(args[0][(args[0].IndexOf('/') + 1)..]).gameObject.SetActive(args[1] == "1");
                return true;
            case "baum": // Pfad unter einem aktiven Objekt, Tiefe
                var top = args[0].Split('/')[0];
                var start = GameObject.Find(top)?.transform;
                if (args[0].Contains('/')) start = start?.Find(args[0][(top.Length + 1)..]);
                if (start == null) _log.Msg("Baum: nicht gefunden");
                else LogTree(start, 0, int.Parse(args[1]));
                return true;
            case "modelle": // alle Meshes im Speicher, deren Pfad oder Name zum Ausdruck passt
                var wanted = new System.Text.RegularExpressions.Regex(string.Join("|", args), System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                foreach (var filter in Resources.FindObjectsOfTypeAll<MeshFilter>())
                {
                    var mesh = filter.sharedMesh;
                    var path = FsmDump.PathOf(filter.transform);
                    if (mesh == null || !wanted.IsMatch(path[(path.LastIndexOf('/', Math.Max(0, path.LastIndexOf('/') - 1)) + 1)..] + " " + mesh.name)) continue;
                    var renderer = filter.GetComponent<MeshRenderer>();
                    _log.Msg($"Modell {path} [{mesh.name}] {mesh.vertexCount} Punkte, Mitte {mesh.bounds.center.ToString("0.000")}, Größe {mesh.bounds.size.ToString("0.000")}, Maßstab {filter.transform.lossyScale.ToString("0.00")}, " +
                             $"aktiv {filter.gameObject.activeInHierarchy}, Szene '{filter.gameObject.scene.name}', Material {renderer?.sharedMaterial?.name} ({renderer?.sharedMaterial?.shader?.name})");
                }
                return true;
            case "raster":
                foreach (var room in Il2Cpp.GridManager.Instance.InstantiatedRoomList) _log.Msg("Raum: " + RoomObserver.Describe(Il2Cpp.GridManager.Instance, room));
                return true;
            case "raum": // Name, Feld, Drehung, Kartenbild
                _log.Msg("Bauen: " + (RoomBuilder.Build(new RoomPlacement(args[0], int.Parse(args[1]), int.Parse(args[2]), args.Length > 3 ? args[3] : "")) ?? "fertig"));
                return true;
            case "aussen": // Name des Außenraums
                _log.Msg("Außenraum: " + (RoomBuilder.BuildOuter(RoomBuilder.TitleOf(args[0]) ?? args[0], args[0]) ?? "fertig"));
                return true;
            case "zustand": // Ende des Pfads
                foreach (var fsm in Resources.FindObjectsOfTypeAll<Il2Cpp.PlayMakerFSM>())
                    if (fsm.gameObject.activeInHierarchy && FsmDump.PathOf(fsm.transform).EndsWith(args[0])) _log.Msg($"{FsmDump.PathOf(fsm.transform)}: {fsm.ActiveStateName}");
                return true;
            case "geh": // x, y, z, Blickrichtung
                var player = GameObject.Find("FPS Home/FPSController - Prince");
                player.GetComponent<UnityStandardAssets.Characters.FirstPerson.FirstPersonController>()
                    .ForcePosition(new Vector3(Number(args[0]), Number(args[1]), Number(args[2])), Quaternion.Euler(0f, Number(args[3]), 0f));
                return true;
            case "schiebe": // Meter vorwärts wie beim Gehen, meldet die wirklich zurückgelegte Strecke
                var walker = GameObject.Find("FPS Home/FPSController - Prince").GetComponent<CharacterController>();
                var from = walker.transform.position;
                Physics.SyncTransforms();
                for (var i = 0; i < 50; i++) walker.Move(walker.transform.forward * (Number(args[0]) / 50f));
                _log.Msg($"Geschoben: {Vector3.Distance(from, walker.transform.position):0.00} von {args[0]} m, Ebene {walker.gameObject.layer}, stößt an Ebene 2: {!Physics.GetIgnoreLayerCollision(walker.gameObject.layer, 2)}, Radius {walker.radius:0.00}");
                return true;
            case "strahl": // was der Mauszeiger an dieser Stelle trifft, in Bildpunkten von links oben
                var ray = Camera.main.ScreenPointToRay(new Vector3(Number(args[0]), Screen.height - Number(args[1]), 0f));
                _log.Msg($"Strahl {args[0]}, {args[1]}: " + (Physics.Raycast(ray, out var hit, 100f, 1 << 10) ? hit.collider.name : "nichts"));
                return true;
            case "auswahl": // welche Auswahl Maus und Controller gerade annimmt
                foreach (var selector in Resources.FindObjectsOfTypeAll<Il2CppBluePrince.Inputs.ControllerSelector>())
                {
                    if (!selector.gameObject.activeInHierarchy) continue;
                    _log.Msg($"Auswahl {FsmDump.PathOf(selector.transform)}: an {selector.enabled}, aktiv {selector.IsActive}, Eingabe {selector.CanInput}, Rang {selector.Priority}, erzwungen {selector.ForceActive}, " +
                             $"Maske {selector.ClickableMask.value}, Kamera {selector.ActiveCamera?.name}, Punkte {selector.Selectables.Length}, gewählt {selector.CurrentSelection?.name}");
                }
                return true;
            case "klick": // Menüpunkt über die Auswahl des Spiels benutzen, wie mit Maus oder Controller
                foreach (var item in UnityEngine.Object.FindObjectsOfType<Il2CppBluePrince.Inputs.ControllerSelectable>())
                {
                    if (item.gameObject.name != args[0]) continue;
                    item.SelectInGroup();
                    if (args.Length < 2) item.Use();
                }
                return true;
            case "setze": // Ende des Pfads, Wahrheitswert, neuer Stand
                foreach (var fsm in Resources.FindObjectsOfTypeAll<Il2Cpp.PlayMakerFSM>())
                    if (fsm.gameObject.activeInHierarchy && FsmDump.PathOf(fsm.transform).EndsWith(args[0]) && fsm.FsmVariables.FindFsmBool(args[1]) is { } flag) flag.Value = args[2] == "1";
                return true;
            case "springe": // Ende des Pfads, Zustand, Maus aus
                foreach (var fsm in Resources.FindObjectsOfTypeAll<Il2Cpp.PlayMakerFSM>())
                    if (fsm.gameObject.activeInHierarchy && FsmDump.PathOf(fsm.transform).EndsWith(args[0]))
                    {
                        if (args.Length > 2) // dritter Wert: der Zustand soll nicht auf die Maus achten
                            foreach (var action in fsm.Fsm.GetState(args[1]).Actions)
                                if (action.GetIl2CppType().Name.StartsWith("MousePick")) action.Enabled = false;
                        fsm.Fsm.SetState(args[1]);
                    }
                return true;
            case "fsman": // Ende des Pfads: abgeschalteten Automaten einschalten
                foreach (var fsm in Resources.FindObjectsOfTypeAll<Il2Cpp.PlayMakerFSM>())
                    if (FsmDump.PathOf(fsm.transform).EndsWith(args[0])) { _log.Msg($"war {fsm.enabled}, Objekt {fsm.gameObject.activeInHierarchy}"); fsm.enabled = true; }
                return true;
            case "ereignis": // Objektname oder Ende des Pfads, FSM-Ereignis
                foreach (var fsm in Resources.FindObjectsOfTypeAll<Il2Cpp.PlayMakerFSM>())
                    if (fsm.gameObject.activeInHierarchy && (args[0].Contains('/') ? FsmDump.PathOf(fsm.transform).EndsWith(args[0]) : fsm.gameObject.name == args[0])) fsm.SendEvent(args[1]);
                return true;
            default:
                return false;
        }
    }

    private void LogTree(Transform item, int level, int depth)
    {
        var line = new string(' ', level * 2) + item.name + (item.gameObject.activeSelf ? "" : " (aus)") + $" E{item.gameObject.layer} {item.localPosition.ToString("0.000")} x{item.localScale.ToString("0.00")}:";
        foreach (var component in item.GetComponents<Component>())
            if (component != null && component.GetIl2CppType().Name is var name and not "Transform") line += " " + name;
        if (item.GetComponent<Il2CppTMPro.TMP_Text>() is { } text && text != null) line += $" '{text.text}' [{text.font?.name}, {text.fontSize:0.##}, {text.color.r:0.00} {text.color.g:0.00} {text.color.b:0.00} {text.color.a:0.00}]";
        if (item.GetComponent<Renderer>() is { } renderer && renderer != null) line += $" <{renderer.sharedMaterial?.name}, {renderer.sortingOrder}>";
        if (item.GetComponent<MeshFilter>() is { } filter && filter != null) line += $" M:{filter.sharedMesh?.name}";
        _log.Msg(line);
        if (level < depth)
            for (var i = 0; i < item.childCount; i++) LogTree(item.GetChild(i), level + 1, depth);
    }

    public static float Number(string text) => float.Parse(text, CultureInfo.InvariantCulture);
}
#endif
