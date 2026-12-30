using Il2Cpp;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BluePrinceMultiplayer;

/// <summary>
/// Ladebildschirm der Mod: der echte des Spiels, dazu eine Zeile Text. Eine Kopie steht weit abseits vor einer
/// eigenen Kamera, deren Bild ganz vorn liegt. An Ort und Stelle schienen Menüs durch, und fremde Lampen färbten sie um.
/// </summary>
internal static class Cover
{
    private const string Loading = "LOADING";
    private static readonly string[] Dots = { "dot", "dot 2", "dot 3" };
    private static readonly Vector3 Aside = new(0f, 5000f, 0f);

    private static GameObject _stage;
    private static Transform _copy;
    private static RenderTexture _picture;
    private static bool _missing;
    private static int _drawnAt, _shownSince;

    /// <summary>In jedem Bild aufrufen, solange er zu sehen sein soll.</summary>
    public static void Draw(string text)
    {
        _drawnAt = Time.frameCount;
        if (_stage == null && !_missing) Build();
        var screen = new Rect(0f, 0f, Screen.width, Screen.height);
        Hud.Box(screen, Color.black);
        if (_stage != null)
        {
            if (!_stage.activeSelf)
            {
                _stage.SetActive(true);
                _shownSince = Time.frameCount;
            }
            var count = (int)(Time.realtimeSinceStartup * 2f) % (Dots.Length + 1);
            for (var i = 0; i < Dots.Length; i++)
                if (_copy.Find(Dots[i]) is { } dot && dot != null) dot.gameObject.SetActive(i < count);
            if (Time.frameCount > _shownSince + 1) Hud.Picture(screen, _picture, Color.white); // vorher ist das Bild leer
        }
        var height = Hud.Unit * 8f;
        Hud.Text(new Rect(0f, (Screen.height - height) / 2f, Screen.width, height), Hud.Plain(text.ToUpperInvariant()), 4.4f, Hud.White, Il2CppTMPro.TextAlignmentOptions.Center, Face.Title);
    }

    public static void SceneLoaded()
    {
        _stage = null; // mit der Szene verschwunden
        _copy = null;
        _missing = false;
    }

    public static void EndFrame()
    {
        if (_stage != null && _stage.activeSelf && _drawnAt != Time.frameCount) _stage.SetActive(false);
    }

    private static void Build()
    {
        _missing = true;
        foreach (var canvas in Resources.FindObjectsOfTypeAll<Canvas>())
        {
            if (canvas.gameObject.name != Loading || !canvas.gameObject.scene.IsValid()) continue;
            var parent = canvas.transform.parent;
            var original = parent == null ? null : parent.GetComponentInParent<Camera>(true);
            if (original == null) continue;

            var stage = new GameObject("Multiplayer Loading");
            stage.SetActive(false);
            stage.transform.SetPositionAndRotation(original.transform.position + Aside, original.transform.rotation);
            var camera = stage.AddComponent<Camera>();
            camera.CopyFrom(original);
            stage.transform.position = original.transform.position + Aside; // CopyFrom stellt sie ans Vorbild
            if (_picture == null || _picture.width != Screen.width || _picture.height != Screen.height)
            {
                if (_picture != null) _picture.Release();
                _picture = new RenderTexture(Screen.width, Screen.height, 24) { hideFlags = HideFlags.HideAndDontSave };
            }
            camera.targetTexture = _picture;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;

            var copy = Object.Instantiate(canvas.gameObject, stage.transform);
            foreach (var fsm in copy.GetComponentsInChildren<PlayMakerFSM>(true)) Object.DestroyImmediate(fsm);
            copy.name = "Copy"; // LOADING selbst zeigt an, dass das Spiel lädt
            copy.transform.SetPositionAndRotation(canvas.transform.position + Aside, canvas.transform.rotation);
            var (have, want) = (copy.transform.lossyScale, canvas.transform.lossyScale);
            copy.transform.localScale = Vector3.Scale(copy.transform.localScale, new Vector3(want.x / have.x, want.y / have.y, want.z / have.z));
            var mask = 0;
            foreach (var part in copy.GetComponentsInChildren<Transform>(true)) mask |= 1 << part.gameObject.layer;
            camera.cullingMask = mask;
            copy.SetActive(true);
            _copy = copy.transform;
            _stage = stage;
            _missing = false;
            return;
        }
    }
}
