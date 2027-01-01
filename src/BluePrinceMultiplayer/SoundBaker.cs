using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Rechnet zu einem Ton die Fassung hinter einer Wand. Das Spiel hat keinen Tiefpass mitbekommen, deshalb entsteht sie
/// hier einmal im Voraus. Hell und dumpf laufen gleichzeitig und haben dieselbe Phase, dazwischen lässt sich stufenlos blenden.
/// </summary>
internal sealed class SoundBaker
{
    public const float DullCutoff = 650f;
    private const float Longest = 5f;   // längere Töne bleiben, wie sie sind
    private const float Tail = 1.2f;    // Stille am Ende, darin klingt der Hall aus
    private const int Most = 90;

    public sealed class Pair
    {
        public AudioClip Bright, Dull;
        public float Length; // ohne die Stille
    }

    private readonly Dictionary<int, Pair> _pairs = new(); // null: geht mit diesem Ton nicht

    /// <summary>Beide Fassungen, oder null, wenn das Spiel die Daten des Tons nicht hergibt.</summary>
    public Pair Get(AudioClip clip)
    {
        if (clip == null) return null;
        var id = clip.GetInstanceID();
        if (_pairs.TryGetValue(id, out var known) && (known == null || known.Bright != null)) return known;
        if (_pairs.Count >= Most) Clear();
        return _pairs[id] = Bake(clip);
    }

    public void Clear()
    {
        foreach (var pair in _pairs.Values) Destroy(pair);
        _pairs.Clear();
        _waiting.Clear();
        if (_work != null) Destroy(_half);
        _work = null;
    }

    private static void Destroy(Pair pair)
    {
        if (pair?.Bright != null) UnityEngine.Object.Destroy(pair.Bright);
        if (pair?.Dull != null) UnityEngine.Object.Destroy(pair.Dull);
    }

    /// <summary>Ist dieser Ton schon umgerechnet?</summary>
    public bool IsReady(AudioClip clip) => clip != null && _pairs.TryGetValue(clip.GetInstanceID(), out var pair) && pair?.Bright != null;

    /// <summary>Rechnet den Ton nebenbei um, damit er später ohne Ruckler da ist.</summary>
    public void Prepare(AudioClip clip)
    {
        if (clip == null || _pairs.ContainsKey(clip.GetInstanceID()) || _waiting.Contains(clip)) return;
        _waiting.Enqueue(clip);
    }

    /// <summary>Höchstens ein Arbeitsgang je Bild. Das Rechnen selbst läuft in einem eigenen Faden.</summary>
    public void Update()
    {
        if (_work != null)
        {
            if (!_work.IsCompleted) return;
            if (_work.IsFaulted || _half == null) { _pairs[_id] = null; _work = null; return; }
            if (_half.Bright == null) { _half.Bright = Make("hell", _bright, _rate); return; }
            _half.Dull = Make("dumpf", _work.Result, _rate);
            if (_pairs.TryGetValue(_id, out var meanwhile) && meanwhile != null) { Destroy(_half); } // wurde inzwischen sofort gebraucht
            else _pairs[_id] = _half;
            _work = null;
            return;
        }
        while (_waiting.Count > 0)
        {
            var clip = _waiting.Dequeue();
            if (clip == null || _pairs.ContainsKey(clip.GetInstanceID())) continue;
            _id = clip.GetInstanceID();
            if (Read(clip) is not { } all) { _pairs[_id] = null; continue; }
            int samples = clip.samples, channels = clip.channels;
            _rate = clip.frequency;
            _half = new Pair { Length = clip.length };
            var bright = _bright = new float[samples + (int)(Tail * _rate)];
            var rate = _rate;
            _work = Task.Run(() => { Mix(all, bright, samples, channels); return Muffle(bright, rate); });
            return;
        }
    }

    private readonly Queue<AudioClip> _waiting = new();
    private Task<float[]> _work;
    private Pair _half;
    private float[] _bright;
    private int _id, _rate;

    /// <summary>Alles auf einmal, für Töne, die jetzt gleich erklingen.</summary>
    private static Pair Bake(AudioClip clip)
    {
        if (Read(clip) is not { } all) return null;
        int samples = clip.samples, rate = clip.frequency;
        var bright = new float[samples + (int)(Tail * rate)];
        Mix(all, bright, samples, clip.channels);
        return new Pair { Bright = Make("hell", bright, rate), Dull = Make("dumpf", Muffle(bright, rate), rate), Length = clip.length };
    }

    private static float[] Read(AudioClip clip)
    {
        if (clip.length > Longest || clip.loadType != AudioClipLoadType.DecompressOnLoad || clip.loadState != AudioDataLoadState.Loaded) return null;
        var raw = new Il2CppStructArray<float>(clip.samples * clip.channels);
        return clip.GetData(raw, 0) ? raw : null;
    }

    private static float[] Muffle(float[] bright, int rate)
    {
        var dull = (float[])bright.Clone();
        // Hin und zurück gefiltert hebt sich die Verzögerung auf
        for (var pass = 0; pass < 2; pass++)
        {
            Filter(dull, rate);
            Array.Reverse(dull);
        }
        return dull;
    }

    // Ohne den Zusatz rechnet .NET die ersten Male mit unoptimiertem Code, genau dann würde das Bild stocken.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Mix(float[] all, float[] into, int samples, int channels)
    {
        for (var i = 0; i < samples; i++)
        {
            var sum = 0f;
            for (var c = 0; c < channels; c++) sum += all[i * channels + c];
            into[i] = sum / channels;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Filter(float[] data, int rate)
    {
        var keep = Mathf.Exp(-2f * Mathf.PI * DullCutoff / rate);
        float a = 0f, b = 0f;
        for (var i = 0; i < data.Length; i++)
        {
            a = data[i] + (a - data[i]) * keep;
            b = a + (b - a) * keep;
            data[i] = b;
        }
    }

    private static AudioClip Make(string name, float[] data, int rate)
    {
        var clip = AudioClip.Create(name, data.Length, 1, rate, false);
        clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
        clip.SetData(data, 0);
        return clip;
    }
}
