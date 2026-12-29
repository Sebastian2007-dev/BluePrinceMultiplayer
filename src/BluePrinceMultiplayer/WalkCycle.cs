using System;
using System.Collections.Generic;
using MelonLoader;
using UnityEngine;
using NQ = System.Numerics.Quaternion;
using NV = System.Numerics.Vector3;

namespace BluePrinceMultiplayer;

/// <summary>
/// Geh-Schleife und Steh-Pose, einmalig aus dem 10-Sekunden-Clip der Intro-Szene berechnet.
/// Der Clip hat keine Schleife; gesucht wird der Abschnitt, dessen Anfang und Ende am besten zusammenpassen.
/// Die Steh-Pose ist ein Moment des Clips, in dem die Figur aufrecht steht und geradeaus schaut. Danach wird kein Animator mehr gebraucht.
/// </summary>
internal sealed class WalkCycle
{
    private const float SampleRate = ClipSamples.Rate;
    private const float MinCycle = 0.6f;
    private const float MaxCycle = 5f;
    private const int SearchBones = 48;
    private const float MinTurn = 0.00004f; // 1-|dot|, etwa 1 Grad: Knochen darunter gelten als unbewegt
    private const float MinShift = 0.001f; // relativ zur größten Verschiebung

    private int[] _bones;          // Index in GetComponentsInChildren<Transform>
    private NQ[][] _rotations;     // [Knochen][Bild]
    private NV[][] _positions;
    private NQ[] _idleRotations;
    private NV[] _idlePositions;
    private int _frames;

    /// <summary>0 = Anfang und Ende passen perfekt, ab etwa 0,3 sichtbar unsauber.</summary>
    public float Score { get; private set; }
    public float Duration { get; private set; }
    /// <summary>Geschwindigkeit des Clips in Modell-Einheiten je Sekunde, 0 wenn er auf der Stelle läuft.</summary>
    public float Speed { get; private set; }
    /// <summary>Laufrichtung in Grad um die Hochachse, nur gültig bei Speed &gt; 0.</summary>
    public float Heading { get; private set; }
    private Vector3 _walkCenter, _idleCenter;

    /// <summary>Mitte der Figur gegenüber dem Modellursprung. walk wie bei <see cref="Apply"/>.</summary>
    public Vector3 Center(float walk) => Vector3.Lerp(_idleCenter, _walkCenter, walk);

    public static WalkCycle Bake(ClipSamples samples, MelonLogger.Instance log)
    {
        var rot = samples.Rotations;
        var pos = samples.Positions;
        var count = samples.Count;

        // Wie stark bewegt sich jeder Knochen?
        var turn = new float[samples.Bones];
        var shift = new float[samples.Bones];
        var maxShift = 0f;
        for (var b = 0; b < samples.Bones; b++)
        {
            for (var s = 1; s < count; s++)
            {
                turn[b] = Math.Max(turn[b], 1f - Math.Abs(NQ.Dot(rot[b][0], rot[b][s])));
                shift[b] = Math.Max(shift[b], (pos[b][s] - pos[b][0]).Length());
            }
            maxShift = Math.Max(maxShift, shift[b]);
        }

        var moving = new List<int>();
        for (var b = 0; b < samples.Bones; b++)
            if (turn[b] > MinTurn || shift[b] > maxShift * MinShift) moving.Add(b);
        if (moving.Count == 0) throw new InvalidOperationException("Der Clip bewegt keinen Knochen.");

        var search = new List<int>(moving);
        search.Sort((a, b) => turn[b].CompareTo(turn[a]));
        if (search.Count > SearchBones) search.RemoveRange(SearchBones, search.Count - SearchBones);

        FindLoop(rot, search, count, out var start, out var length, out var score);

        var cycle = new WalkCycle { _bones = moving.ToArray(), _frames = length, Duration = length / SampleRate, Score = score };
        cycle.Close(rot, pos, start);

        var centers = Centers(samples.World, start, length);
        var still = FindStill(samples.EyeLine, centers, start, length);
        cycle._idleRotations = Array.ConvertAll(cycle._bones, b => rot[b][still]);
        cycle._idlePositions = Array.ConvertAll(cycle._bones, b => pos[b][still]);
        cycle._idleCenter = new Vector3(centers[still].X, 0f, centers[still].Z);
        var step = (centers[start + length] - centers[start]) / cycle.Duration;
        cycle.Speed = MathF.Sqrt(step.X * step.X + step.Z * step.Z);
        cycle.Heading = Mathf.Atan2(step.X, step.Z) * Mathf.Rad2Deg;
        var center = NV.Zero;
        for (var f = 0; f < length; f++) center += centers[start + f] - step * (f / SampleRate);
        center /= length;
        cycle._walkCenter = new Vector3(center.X, 0f, center.Z);

        log.Msg($"Geh-Schleife in '{samples.Name}': ab {start / SampleRate:0.00} s, Dauer {cycle.Duration:0.00} s, Abweichung {score:0.000}, " +
                $"Tempo {cycle.Speed:0.00}, Richtung {cycle.Heading:0} Grad, {moving.Count} von {samples.Bones} Knochen bewegt, Steh-Pose bei {still / SampleRate:0.00} s");
        return cycle;
    }

    /// <summary>Körpermitte je Bild. Hilfsknochen, die nicht mitlaufen, würden Tempo und Mitte verfälschen.</summary>
    private static NV[] Centers(NV[][] world, int start, int length)
    {
        var farthest = 0f;
        foreach (var bone in world)
            if (bone != null) farthest = Math.Max(farthest, (bone[start + length] - bone[start]).Length());

        NV[] sum = null;
        var used = 0;
        foreach (var bone in world)
        {
            if (bone == null || (bone[start + length] - bone[start]).Length() < farthest * 0.5f) continue;
            sum ??= new NV[bone.Length];
            for (var s = 0; s < bone.Length; s++) sum[s] += bone[s];
            used++;
        }
        for (var s = 0; s < sum.Length; s++) sum[s] /= used;
        return sum;
    }

    /// <summary>Bild, in dem die Figur aufrecht steht und der Kopf so ausgerichtet ist wie beim Gehen.</summary>
    private static int FindStill(NV[] eyeLine, NV[] centers, int start, int length)
    {
        const int window = 8;
        var count = centers.Length;
        var highest = 0f;
        foreach (var center in centers) highest = Math.Max(highest, center.Y);
        var ahead = NV.Zero;
        for (var s = start; s < start + length; s++) ahead += eyeLine[s];
        ahead = NV.Normalize(ahead);
        // Stillstand heißt: höchstens ein Zehntel der mittleren Bewegung im Gehabschnitt.
        var still = (centers[start + length] - centers[start]).Length() / length * window * 2f * 0.1f;

        var best = -1;
        var match = float.MinValue;
        for (var s = window; s + window < count; s++)
        {
            if (centers[s].Y < highest * 0.98f || (centers[s + window] - centers[s - window]).Length() > still) continue;
            var value = NV.Dot(eyeLine[s], ahead);
            if (value <= match) continue;
            match = value;
            best = s;
        }
        return best >= 0 ? best : throw new InvalidOperationException("Im Clip wurde keine Steh-Pose gefunden.");
    }

    /// <summary>Kleinster Unterschied zwischen Anfang und Ende, gemessen an der Bewegung dazwischen.</summary>
    private static void FindLoop(NQ[][] rot, List<int> bones, int count, out int start, out int length, out float score)
    {
        start = 0;
        length = 0;
        score = float.MaxValue;

        float Distance(int a, int b)
        {
            var sum = 0f;
            foreach (var bone in bones) sum += 1f - Math.Abs(NQ.Dot(rot[bone][a], rot[bone][b]));
            return sum / bones.Count;
        }

        // Ruhige Abschnitte ausschließen: Dort passen Anfang und Ende immer zusammen, es ist aber kein Gehen.
        var total = 0f;
        var samples = 0;
        for (var s = 0; s + 8 < count; s += 4, samples++) total += Distance(s, s + 8);
        var typical = total / Math.Max(1, samples);

        var min = Mathf.RoundToInt(MinCycle * SampleRate);
        var max = Mathf.RoundToInt(MaxCycle * SampleRate);
        for (var len = min; len <= max; len++)
        for (var s = 0; s + len + 1 < count; s++)
        {
            var inside = (Distance(s, s + len / 4) + Distance(s, s + len / 2) + Distance(s, s + len * 3 / 4)) / 3f;
            if (inside < typical * 0.5f) continue;
            // Zwei Punkte vergleichen, damit auch die Bewegungsrichtung passt.
            var gap = (Distance(s, s + len) + Distance(s + 1, s + len + 1)) / 2f;
            var value = gap / inside;
            if (value >= score) continue;
            score = value;
            start = s;
            length = len;
        }

        if (length == 0) throw new InvalidOperationException("Im Clip wurde keine Geh-Schleife gefunden.");
    }

    /// <summary>
    /// Übernimmt den Abschnitt und verteilt den Restfehler gleichmäßig, sodass das Ende exakt auf den Anfang trifft.
    /// Das entfernt nebenbei die Vorwärtsbewegung des Clips; die Figur läuft auf der Stelle.
    /// </summary>
    private void Close(NQ[][] rot, NV[][] pos, int start)
    {
        _rotations = new NQ[_bones.Length][];
        _positions = new NV[_bones.Length][];

        for (var i = 0; i < _bones.Length; i++)
        {
            var r = rot[_bones[i]];
            var p = pos[_bones[i]];
            var fix = NQ.Normalize(r[start] * NQ.Conjugate(r[start + _frames]));
            var drift = p[start + _frames] - p[start];

            _rotations[i] = new NQ[_frames];
            _positions[i] = new NV[_frames];
            for (var f = 0; f < _frames; f++)
            {
                var u = f / (float)_frames;
                var q = NQ.Normalize(NQ.Slerp(NQ.Identity, fix, u) * r[start + f]);
                var v = p[start + f] - drift * u;
                _rotations[i][f] = q;
                _positions[i][f] = v;
            }
        }
    }

    /// <summary>phase: 0..1 im Gehzyklus. walk: 0 = Stehen, 1 = Gehen.</summary>
    public void Apply(Transform[] transforms, float phase, float walk)
    {
        var at = Mathf.Repeat(phase, 1f) * _frames;
        var a = (int)at % _frames;
        var b = (a + 1) % _frames;
        var t = at - (int)at;

        Vector3 position;
        Quaternion rotation;
        for (var i = 0; i < _bones.Length; i++)
        {
            var q = NQ.Lerp(_rotations[i][a], _rotations[i][b], t);
            var p = NV.Lerp(_positions[i][a], _positions[i][b], t);
            if (walk < 1f)
            {
                q = NQ.Lerp(_idleRotations[i], q, walk);
                p = NV.Lerp(_idlePositions[i], p, walk);
            }
            position.x = p.X; position.y = p.Y; position.z = p.Z;
            rotation.x = q.X; rotation.y = q.Y; rotation.z = q.Z; rotation.w = q.W;
            transforms[_bones[i]].SetLocalPositionAndRotation(position, rotation);
        }
    }
}
