using System;
using System.Collections.Generic;
using System.IO;
using NQ = System.Numerics.Quaternion;
using NV = System.Numerics.Vector3;

namespace BluePrinceMultiplayer;

/// <summary>
/// Eigene Bewegungen der Spielerfigur aus Motions.bin (erzeugt mit tools/animation). Gespeichert sind nur Drehungen
/// gegenüber der Ruhelage; das Skelett selbst kommt zur Laufzeit aus dem Spiel.
/// </summary>
internal sealed class Motions
{
    public enum Move { Stand, Walk, Back, Left, Right, Run }

    private const string Pelvis = "DEF-spine";
    private const int MoveCount = 6;

    private sealed class Clip
    {
        public int Frames;
        public float Duration, Speed;
        public NV[] Pelvis;        // [Bild], relativ zum Elternknochen
        public NQ[][] Rotations;   // [Knochen][Bild], relativ zum Elternknochen
    }

    private readonly Clip[] _clips = new Clip[MoveCount];
    private readonly NQ[] _sum;

    /// <summary>Index der bewegten Knochen in der übergebenen Knochenliste.</summary>
    public int[] Bones { get; }
    public int PelvisBone { get; }
    /// <summary>Ergebnis von <see cref="Blend"/>.</summary>
    public NQ[] Rotations => _sum;
    public NV PelvisPosition { get; private set; }

    /// <param name="parents">Index des Elternknochens, -1 ohne.</param>
    /// <param name="rotations">Ruhelage im Raum des Meshes.</param>
    public Motions(Stream stream, string[] names, int[] parents, NQ[] rotations, NV[] positions)
    {
        using var reader = new BinaryReader(stream);
        if (reader.ReadInt32() != 0x32415042) throw new InvalidDataException("Motions.bin hat ein unbekanntes Format."); // BPA2
        int count = reader.ReadUInt16(), clips = reader.ReadUInt16();
        if (clips != MoveCount) throw new InvalidDataException("Motions.bin passt nicht zu dieser Version.");

        Bones = new int[count];
        var slot = new Dictionary<int, int>();
        for (var i = 0; i < count; i++)
        {
            var name = reader.ReadString();
            Bones[i] = Array.IndexOf(names, name);
            if (Bones[i] < 0) throw new InvalidOperationException("Knochen fehlt: " + name);
            slot[Bones[i]] = i;
        }
        PelvisBone = Array.IndexOf(names, Pelvis);
        _sum = new NQ[count];

        // Nächster Vorfahre, der selbst bewegt wird
        var driver = new int[count];
        for (var i = 0; i < count; i++)
        {
            var bone = parents[Bones[i]];
            while (bone >= 0 && !slot.ContainsKey(bone)) bone = parents[bone];
            driver[i] = bone < 0 ? -1 : slot[bone];
        }

        var pelvisParent = parents[PelvisBone];
        var toParent = pelvisParent < 0 ? NQ.Identity : NQ.Conjugate(rotations[pelvisParent]);
        var parentPosition = pelvisParent < 0 ? NV.Zero : positions[pelvisParent];
        var turns = new NQ[count];
        for (var c = 0; c < clips; c++)
        {
            int frames = reader.ReadUInt16();
            var clip = _clips[c] = new Clip { Frames = frames, Duration = reader.ReadSingle(), Speed = reader.ReadSingle(), Pelvis = new NV[frames], Rotations = new NQ[count][] };
            for (var i = 0; i < count; i++) clip.Rotations[i] = new NQ[frames];
            for (var f = 0; f < frames; f++)
            {
                var offset = new NV(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                clip.Pelvis[f] = NV.Transform(positions[PelvisBone] + offset - parentPosition, toParent);
                for (var i = 0; i < count; i++)
                    turns[i] = NQ.Normalize(new NQ(reader.ReadInt16(), reader.ReadInt16(), reader.ReadInt16(), reader.ReadInt16()));
                for (var i = 0; i < count; i++)
                {
                    var parent = parents[Bones[i]];
                    var local = turns[i] * rotations[Bones[i]];
                    if (driver[i] >= 0) local = NQ.Conjugate(turns[driver[i]]) * local;
                    if (parent >= 0) local = NQ.Conjugate(rotations[parent]) * local;
                    // Gleiches Vorzeichen wie das erste Bild, sonst drehen sich Knochen beim Mischen falsch herum.
                    var first = c == 0 && f == 0 ? local : _clips[0].Rotations[i][0];
                    clip.Rotations[i][f] = NQ.Normalize(NQ.Dot(first, local) < 0f ? -local : local);
                }
            }
        }
    }

    public float Duration(Move move) => _clips[(int)move].Duration;
    /// <summary>Tempo in Metern je Sekunde bei Modellgröße 1, bei dem die Füße nicht rutschen.</summary>
    public float Speed(Move move) => _clips[(int)move].Speed;

    /// <summary>Mischt alle Bewegungen. weights ist nach <see cref="Move"/> geordnet, Summe 1; stand und step laufen von 0 bis 1.</summary>
    public void Blend(float[] weights, float stand, float step)
    {
        Array.Clear(_sum, 0, _sum.Length);
        var pelvis = NV.Zero;
        for (var c = 0; c < _clips.Length; c++)
        {
            var weight = weights[c];
            if (weight < 0.001f) continue;
            var clip = _clips[c];
            var at = (c == 0 ? stand : step) * clip.Frames;
            var a = (int)at % clip.Frames;
            var b = (a + 1) % clip.Frames;
            var t = at - (int)at;
            pelvis += NV.Lerp(clip.Pelvis[a], clip.Pelvis[b], t) * weight;
            for (var i = 0; i < _sum.Length; i++)
                _sum[i] += NQ.Lerp(clip.Rotations[i][a], clip.Rotations[i][b], t) * weight;
        }
        for (var i = 0; i < _sum.Length; i++) _sum[i] = NQ.Normalize(_sum[i]);
        PelvisPosition = pelvis;
    }
}
