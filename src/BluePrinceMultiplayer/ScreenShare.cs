using System;
using System.IO;
using System.IO.Compression;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Was jemand am Computer tut, sehen die anderen auf dessen Monitor. Das Spiel zeichnet die Seiten vor den echten Bildschirm;
/// übertragen wird nur diese Schrift, klein und in vier Helligkeiten, und nur wenn sie sich ändert.
/// </summary>
internal sealed class ScreenShare
{
    private const byte Kind = 66;
    private const string Overlay = "UI OVERLAY CAM";
    private const int Header = 37; // Art, Tag, Kamera: Ort, Drehung, Blickfeld
    private const float Interval = 0.3f, Refresh = 5f, Settle = 0.6f;
    // Ausschnitt des Bildes, in dem der Bildschirm liegt, gemessen von der Bildmitte in halben Bildhöhen
    private const float Left = -1.06f, Right = 0.76f, Bottom = -0.70f, Top = 0.68f;
    private const int Width = 384, Height = 288, Pixels = Width * Height, FullHeight = (int)(Height / ((Top - Bottom) / 2f));
#if DEV
    public static float Depth = 0.36f;
#else
    private const float Depth = 0.36f; // so weit vor der Kamera liegt das Glas
#endif

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly DaySync _day;
    private readonly PlayerSync _players;
    private readonly ActionSync _actions;
    private bool _inEstate, _failed;
    private float _next, _since, _refreshAt;
    private Camera _overlay;
    private RenderTexture _target;
    private Texture2D _read;
    private byte[] _sent;

    private sealed class Display { public Texture2D Picture; public GameObject Screen; public Material Material; }

    private readonly Display[] _shown = new Display[Net.Router.Slots]; // je Platz

    public ScreenShare(SteamSession session, DaySync day, PlayerSync players, ActionSync actions, MelonLogger.Instance log)
    {
        _session = session;
        _day = day;
        _players = players;
        _actions = actions;
        _log = log;
        _session.GameMessageReceived += OnMessage;
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _overlay = null;
        _sent = null;
        for (var slot = 0; slot < _shown.Length; slot++) Remove(slot);
        Drop(ref _target);
        Drop(ref _read);
    }

    private static void Drop<T>(ref T item) where T : UnityEngine.Object
    {
        if (item != null) UnityEngine.Object.Destroy(item);
        item = null;
    }

    private void Remove(int slot)
    {
        if (_shown[slot] is not { } display) return;
        Drop(ref display.Screen);
        Drop(ref display.Material);
        Drop(ref display.Picture);
        _shown[slot] = null;
    }

    public void Update()
    {
        if (!_inEstate) return;
        for (var slot = 0; slot < _shown.Length; slot++)
            if (_shown[slot] != null && _actions.Of(slot).Act != Motions.Act.Terminal) Remove(slot);
        var now = Time.realtimeSinceStartup;
        if (!_actions.IsAtTerminal || !_session.IsLinked || _day.Day == 0) { _sent = null; _since = now; return; }
        if (_failed || now < _next || now - _since < Settle) return;
        _next = now + Interval;
        try { Share(now); }
        catch (Exception e)
        {
            _failed = true; // sonst eine Meldung nach der anderen
            _log.Unusual($"Bildschirm wird nicht übertragen: {e.Message}");
        }
    }

    // ---- Senden

    private void Share(float now)
    {
        var view = _players.Local.Camera;
        if (_overlay == null) _overlay = GameObject.Find(Overlay)?.GetComponent<Camera>();
        if (_overlay == null || view == null) return;
        var picture = Capture();
        var pose = Pose(view);
        var message = new byte[Header + picture.Length];
        pose.CopyTo(message, 0);
        picture.CopyTo(message, Header);
        if (_sent != null && now < _refreshAt && message.AsSpan().SequenceEqual(_sent)) return;
        _sent = message;
        _refreshAt = now + Refresh;
        _session.SendGameMessage(message);
    }

    private byte[] Pose(Camera camera)
    {
        var pose = new byte[Header];
        pose[0] = Kind;
        BitConverter.TryWriteBytes(new Span<byte>(pose, 1, 4), _day.Day);
        Vector3 position = camera.transform.position;
        var rotation = camera.transform.rotation;
        var values = new[] { position.x, position.y, position.z, rotation.x, rotation.y, rotation.z, rotation.w, camera.fieldOfView };
        // gerundet, damit ein leichtes Zittern der Kamera nicht wie ein neues Bild aussieht
        for (var i = 0; i < values.Length; i++) BitConverter.TryWriteBytes(new Span<byte>(pose, 5 + i * 4, 4), Mathf.Round(values[i] * 500f) / 500f);
        return pose;
    }

    private byte[] Capture()
    {
        var fullWidth = FullHeight * Screen.width / Screen.height;
        if (_target != null && _target.width != fullWidth) Drop(ref _target);
        if (_target == null) _target = new RenderTexture(fullWidth, FullHeight, 24);
        if (_read == null) _read = new Texture2D(Width, Height, TextureFormat.RGB24, false);

        var (target, flags, color, active) = (_overlay.targetTexture, _overlay.clearFlags, _overlay.backgroundColor, RenderTexture.active);
        try
        {
            _overlay.targetTexture = _target;
            _overlay.clearFlags = CameraClearFlags.SolidColor;
            _overlay.backgroundColor = Color.black;
            _overlay.Render();
            RenderTexture.active = _target;
            // ReadPixels zählt von unten
            var x = Mathf.RoundToInt(fullWidth / 2f + Left * FullHeight / 2f);
            var y = Mathf.RoundToInt(FullHeight / 2f + Bottom * FullHeight / 2f);
            var cut = Mathf.Max(0, -x);
            _read.ReadPixels(new Rect(x + cut, y, Mathf.Min(Width - cut, fullWidth - x - cut), Height), cut, 0, false);
        }
        finally
        {
            RenderTexture.active = active;
            (_overlay.targetTexture, _overlay.clearFlags, _overlay.backgroundColor) = (target, flags, color);
        }

        byte[] raw = _read.GetRawTextureData();
        var packed = new byte[Pixels / 4];
        for (var i = 0; i < Pixels; i++)
        {
            var light = Math.Max(raw[i * 3], Math.Max(raw[i * 3 + 1], raw[i * 3 + 2]));
            packed[i / 4] |= (byte)((light + 32) / 73 << i % 4 * 2);
        }
        using var stream = new MemoryStream();
        using (var gzip = new GZipStream(stream, System.IO.Compression.CompressionLevel.Fastest, true)) gzip.Write(packed, 0, packed.Length);
        return stream.ToArray();
    }

    // ---- Zeigen

    private void OnMessage(byte[] data)
    {
        if (data[0] == Kind) Show(_session.Sender, data);
    }

    private void Show(int slot, byte[] data)
    {
        if (!_inEstate || data.Length <= Header || BitConverter.ToInt32(data, 1) != _day.Day || _actions.Of(slot).Act != Motions.Act.Terminal) return;
        var values = new float[8];
        for (var i = 0; i < values.Length; i++) values[i] = BitConverter.ToSingle(data, 5 + i * 4);
        var packed = new byte[Pixels / 4];
        try
        {
            if (!Array.TrueForAll(values, value => float.IsFinite(value) && Mathf.Abs(value) < 100000f)) throw new InvalidDataException("Ort");
            using var gzip = new GZipStream(new MemoryStream(data, Header, data.Length - Header), CompressionMode.Decompress);
            for (int count = 0, read; count < packed.Length; count += read)
                if ((read = gzip.Read(packed, count, packed.Length - count)) == 0) throw new InvalidDataException("Länge");
        }
        catch (InvalidDataException e)
        {
            _log.Unusual($"Bildschirm des Mitspielers verworfen: {e.Message}");
            return;
        }
        var screen = Paint(slot, packed).transform;
        var rotation = new Quaternion(values[3], values[4], values[5], values[6]).normalized;
        var half = Mathf.Tan(Mathf.Clamp(values[7], 10f, 120f) * 0.5f * Mathf.Deg2Rad) * Depth;
        var center = new Vector3((Left + Right) / 2f * half, (Bottom + Top) / 2f * half, Depth);
        screen.SetPositionAndRotation(new Vector3(values[0], values[1], values[2]) + rotation * center, rotation);
        screen.localScale = new Vector3((Right - Left) * half, (Top - Bottom) * half, 1f);
    }

    private GameObject Paint(int slot, byte[] packed)
    {
        if (_shown[slot]?.Screen == null)
        {
            Remove(slot);
            var fresh = _shown[slot] = new Display();
            fresh.Picture = new Texture2D(Width, Height, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 8 };
            fresh.Material = new Material(Shader.Find("Sprites/Default")) { mainTexture = fresh.Picture };
            fresh.Screen = new GameObject("Peer Screen");
            var mesh = new Mesh
            {
                vertices = new Il2CppStructArray<Vector3>(new[] { new Vector3(-0.5f, -0.5f), new Vector3(0.5f, -0.5f), new Vector3(-0.5f, 0.5f), new Vector3(0.5f, 0.5f) }),
                uv = new Il2CppStructArray<Vector2>(new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one }),
                colors = new Il2CppStructArray<Color>(new[] { Color.white, Color.white, Color.white, Color.white }),
                triangles = new Il2CppStructArray<int>(new[] { 0, 2, 1, 2, 3, 1 }),
            };
            fresh.Screen.AddComponent<MeshFilter>().mesh = mesh;
            fresh.Screen.AddComponent<MeshRenderer>().sharedMaterial = fresh.Material;
        }
        var colors = new byte[Pixels * 4];
        for (var i = 0; i < Pixels; i++)
        {
            var light = packed[i / 4] >> i % 4 * 2 & 3;
            // nur die Schrift, dahinter bleibt das Glas des Monitors zu sehen
            colors[i * 4] = 70;
            colors[i * 4 + 1] = 240;
            colors[i * 4 + 2] = 150;
            colors[i * 4 + 3] = (byte)(light * 85);
        }
        var display = _shown[slot];
        display.Picture.SetPixelData(new Il2CppStructArray<byte>(colors), 0);
        display.Picture.Apply(true);
        return display.Screen;
    }

#if DEV
    /// <summary>Zeigt das eigene Bild wie das eines Mitspielers.</summary>
    public void TestShow()
    {
        if (_sent != null && _session.IsLinked) Show(_session.Others[0].Slot, _sent);
        _log.Detail($"Bildschirm: gesendet {_sent?.Length}, gezeigt {string.Join("/", Array.ConvertAll(_shown, display => display?.Screen?.transform.position.ToString()))}, gescheitert {_failed}");
    }
#endif
}
