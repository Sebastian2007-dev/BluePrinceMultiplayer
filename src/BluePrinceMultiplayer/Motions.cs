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

    /// <summary>Handlungen, meist mit Werkzeug. Reihenfolge wie ACTS in tools/animation/act.py, die Nummer geht auch übers Netz.</summary>
    public enum Act : byte { None, Draft, Grab, Map, Hammer, PowerHammer, Jackhammer, Craft, Dig, Terminal, Telescope, Pet, PetLow,
        Door, Unlock, Swipe, Press, Lever, Valve, Lid, Read, Eat, Tinker, Sit, Push, Light, Water, Give,
        Wave, Point, ThumbsUp, Beckon, Watch, Stretch,
        Pull, Twist, Spin }

    /// <summary>Werkzeug einer Handlung und seine feste Lage an der Hand.</summary>
    public sealed class Tool
    {
        public string Name, Hand;
        public NV Position;
        public NQ Rotation;
        public float Scale;
        public float[] Align; // 3 Zeilen zu 4 Werten: vom Gegenstand im Spiel zur Ausrichtung der Bewegung
    }

    private const string Pelvis = "DEF-spine";
    private const int MoveCount = 6;

    private sealed class Clip
    {
        public int Frames;
        public float Duration, Speed;
        public NV[] Pelvis;        // [Bild], relativ zum Elternknochen
        public NQ[][] Rotations;   // [Knochen][Bild], relativ zum Elternknochen
        public bool Loop = true;
        public Tool Tool;
    }

    private readonly Clip[] _clips = new Clip[MoveCount];
    private readonly Clip[] _acts;
    private readonly NQ[] _sum;
    private readonly bool[] _lower; // Beine und Becken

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
        if (reader.ReadInt32() != 0x33415042) throw new InvalidDataException("Motions.bin hat ein unbekanntes Format."); // BPA3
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
        _lower = Array.ConvertAll(Bones, bone => names[bone] == Pelvis || names[bone].Contains("thigh") || names[bone].Contains("shin") || names[bone].Contains("foot") || names[bone].Contains("toe"));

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
        for (var c = 0; c < clips; c++) ReadFrames(_clips[c] = new Clip { Frames = reader.ReadUInt16(), Duration = reader.ReadSingle(), Speed = reader.ReadSingle() }, c == 0);

        _acts = new Clip[reader.ReadUInt16()];
        if (_acts.Length != Enum.GetValues(typeof(Act)).Length - 1) throw new InvalidDataException("Motions.bin passt nicht zu dieser Version.");
        for (var c = 0; c < _acts.Length; c++)
        {
            var clip = _acts[c] = new Clip { Frames = reader.ReadUInt16(), Duration = reader.ReadSingle(), Loop = reader.ReadBoolean() };
            var tool = reader.ReadString();
            if (tool.Length > 0)
            {
                clip.Tool = new Tool
                {
                    Name = tool, Hand = reader.ReadString(),
                    Position = new NV(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
                    Rotation = new NQ(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
                    Scale = reader.ReadSingle(), Align = new float[12],
                };
                for (var i = 0; i < 12; i++) clip.Tool.Align[i] = reader.ReadSingle();
            }
            ReadFrames(clip, false);
        }

        void ReadFrames(Clip clip, bool reference)
        {
            var frames = clip.Frames;
            clip.Pelvis = new NV[frames];
            clip.Rotations = new NQ[count][];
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
                    // Gleiches Vorzeichen wie das Bild davor, sonst drehen sich Knochen beim Mischen falsch herum.
                    var first = f > 0 ? clip.Rotations[i][f - 1] : reference ? local : _clips[0].Rotations[i][0];
                    clip.Rotations[i][f] = NQ.Normalize(NQ.Dot(first, local) < 0f ? -local : local);
                }
            }
        }
    }

    public float Duration(Move move) => _clips[(int)move].Duration;
    /// <summary>Tempo in Metern je Sekunde bei Modellgröße 1, bei dem die Füße nicht rutschen.</summary>
    public float Speed(Move move) => _clips[(int)move].Speed;

    public float Duration(Act act) => _acts[(int)act - 1].Duration;
    public bool IsLoop(Act act) => _acts[(int)act - 1].Loop;
    public Tool ToolOf(Act act) => _acts[(int)act - 1].Tool;

    /// <summary>Legt eine Handlung über das Ergebnis von <see cref="Blend"/>. Beine und Becken folgen ihr nur mit legs.</summary>
    public void Overlay(Act act, float phase, float legs)
    {
        var clip = _acts[(int)act - 1];
        var at = clip.Loop ? phase * clip.Frames : phase * (clip.Frames - 1);
        var a = (int)at % clip.Frames;
        var b = clip.Loop ? (a + 1) % clip.Frames : Math.Min(a + 1, clip.Frames - 1);
        var t = at - (int)at;
        for (var i = 0; i < _sum.Length; i++)
        {
            var rotation = NQ.Normalize(NQ.Lerp(clip.Rotations[i][a], clip.Rotations[i][b], t));
            _sum[i] = _lower[i] && legs < 1f ? NQ.Slerp(_sum[i], rotation, legs) : rotation;
        }
        PelvisPosition = NV.Lerp(PelvisPosition, NV.Lerp(clip.Pelvis[a], clip.Pelvis[b], t), legs);
    }

    /// <summary>Weicher Übergang aus einer gemerkten Haltung.</summary>
    public void FadeFrom(NQ[] rotations, NV pelvis, float progress)
    {
        for (var i = 0; i < _sum.Length; i++) _sum[i] = NQ.Slerp(rotations[i], _sum[i], progress);
        PelvisPosition = NV.Lerp(pelvis, PelvisPosition, progress);
    }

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
