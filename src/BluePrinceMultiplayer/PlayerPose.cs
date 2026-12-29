using System;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>Position eines Spielers zu einem Zeitpunkt seiner eigenen Uhr, mit fester Größe für die Übertragung.</summary>
internal readonly record struct PlayerPose(int Milliseconds, Vector3 Position, float Yaw)
{
    public const int Size = 20;
    private const float MaxCoordinate = 100000f;

    public void Write(Span<byte> data)
    {
        BitConverter.TryWriteBytes(data, Milliseconds);
        BitConverter.TryWriteBytes(data[4..], Position.x);
        BitConverter.TryWriteBytes(data[8..], Position.y);
        BitConverter.TryWriteBytes(data[12..], Position.z);
        BitConverter.TryWriteBytes(data[16..], Yaw);
    }

    /// <summary>Lehnt unbrauchbare Werte ab; die Daten kommen von einem fremden PC.</summary>
    public static bool TryRead(ReadOnlySpan<byte> data, out PlayerPose pose)
    {
        pose = default;
        if (data.Length != Size) return false;
        var position = new Vector3(BitConverter.ToSingle(data[4..]), BitConverter.ToSingle(data[8..]), BitConverter.ToSingle(data[12..]));
        var yaw = BitConverter.ToSingle(data[16..]);
        if (!IsValid(position.x) || !IsValid(position.y) || !IsValid(position.z) || !IsValid(yaw)) return false;
        pose = new PlayerPose(BitConverter.ToInt32(data), position, yaw);
        return true;
    }

    private static bool IsValid(float value) => float.IsFinite(value) && Math.Abs(value) < MaxCoordinate;
}
