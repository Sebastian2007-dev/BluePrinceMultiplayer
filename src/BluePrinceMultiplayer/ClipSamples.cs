using System.IO;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using NQ = System.Numerics.Quaternion;
using NV = System.Numerics.Vector3;

namespace BluePrinceMultiplayer;

/// <summary>Alle Knochen eines Animationsclips, in festen Abständen abgetastet.</summary>
internal sealed class ClipSamples
{
    public const float Rate = 30f;
    private const int FileVersion = 1;

    public string Name { get; private set; }
    public int Count { get; private set; }
    public int Bones => Rotations.Length;
    public NQ[][] Rotations { get; private set; } // [Knochen][Bild]
    public NV[][] Positions { get; private set; }
    /// <summary>Weltposition jedes vierten Knochens, sonst null. Genügt für Tempo und Körpermitte.</summary>
    public NV[][] World { get; private set; }
    /// <summary>Richtung von Auge zu Auge je Bild; zeigt, wohin der Kopf gedreht ist.</summary>
    public NV[] EyeLine { get; private set; }

    /// <summary><paramref name="model"/> muss aktiv sein und einen Elternknoten im Weltursprung ohne Drehung haben.</summary>
    public static ClipSamples Take(GameObject model, Animator animator)
    {
        var bones = model.GetComponentsInChildren<Transform>(true);
        var clip = animator.runtimeAnimatorController.animationClips[0];
        var count = Mathf.FloorToInt(clip.length * Rate) + 1;

        animator.Update(0f);
        var state = animator.GetCurrentAnimatorStateInfo(0).fullPathHash;

        var result = new ClipSamples
        {
            Name = clip.name, Count = count,
            Rotations = new NQ[bones.Length][], Positions = new NV[bones.Length][], World = new NV[bones.Length][],
        };
        for (var b = 0; b < bones.Length; b++)
        {
            result.Rotations[b] = new NQ[count];
            result.Positions[b] = new NV[count];
            if (b % 4 == 0) result.World[b] = new NV[count];
        }

        var left = Find(bones, "DEF-eye.L");
        var right = Find(bones, "DEF-eye.R");
        result.EyeLine = new NV[count];
        for (var s = 0; s < count; s++)
        {
            animator.Play(state, 0, Mathf.Min(s / Rate / clip.length, 0.9999f));
            animator.Update(0f);
            for (var b = 0; b < bones.Length; b++)
            {
                bones[b].GetLocalPositionAndRotation(out var p, out var q);
                result.Positions[b][s] = new NV(p.x, p.y, p.z);
                result.Rotations[b][s] = new NQ(q.x, q.y, q.z, q.w);
                if (result.World[b] == null) continue;
                var w = bones[b].position;
                result.World[b][s] = new NV(w.x, w.y, w.z);
            }
            var line = left.position - right.position;
            result.EyeLine[s] = NV.Normalize(new NV(line.x, line.y, line.z));
        }
        return result;
    }

    private static Transform Find(Il2CppArrayBase<Transform> bones, string name)
    {
        foreach (var bone in bones)
            if (bone.name == name) return bone;
        throw new System.InvalidOperationException("Knochen fehlt: " + name);
    }

    /// <summary>Entwicklerhilfe: Rohdaten zur Auswertung außerhalb des Spiels. Nur lokal, nicht weitergeben.</summary>
    public void Save(string path, Il2CppArrayBase<Transform> bones)
    {
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write(FileVersion);
        writer.Write(Name);
        writer.Write(Rate);
        writer.Write(Count);
        writer.Write(Bones);
        for (var b = 0; b < Bones; b++)
        {
            writer.Write(bones[b].name);
            writer.Write(b == 0 ? -1 : IndexOf(bones, bones[b].parent));
            var scale = bones[b].localScale;
            writer.Write(scale.x); writer.Write(scale.y); writer.Write(scale.z);
            for (var s = 0; s < Count; s++)
            {
                var p = Positions[b][s];
                var q = Rotations[b][s];
                writer.Write(p.X); writer.Write(p.Y); writer.Write(p.Z);
                writer.Write(q.X); writer.Write(q.Y); writer.Write(q.Z); writer.Write(q.W);
            }
        }
    }

    private static int IndexOf(Il2CppArrayBase<Transform> bones, Transform bone)
    {
        for (var i = 0; i < bones.Length; i++)
            if (bones[i].Pointer == bone.Pointer) return i;
        return -1;
    }
}
