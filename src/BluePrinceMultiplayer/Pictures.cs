using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>Profilbilder aus Steam und das neutrale Bild für den Streamer-Modus.</summary>
internal static class Pictures
{
    private const string PortraitData = "Portrait.bin";
    private const int PortraitSize = 192;
    private const int MaxSize = 512;
    private const float RetryInterval = 0.5f;
    private const float GiveUpAfter = 30f;

    private sealed class Entry { public Texture2D Texture; public bool Complete; public float NextTry, Deadline; }

    private static readonly Dictionary<ulong, Entry> Loaded = new();
    private static Texture2D _portrait;

    /// <summary>Selbst gezeichneter Simon (tools/portrait).</summary>
    public static Texture2D Portrait
    {
        get
        {
            if (_portrait != null) return _portrait;
            using var stream = typeof(Pictures).Assembly.GetManifestResourceStream(PortraitData) ?? throw new InvalidOperationException(PortraitData + " fehlt im Mod.");
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return _portrait = Create(memory.ToArray(), PortraitSize, PortraitSize);
        }
    }

    /// <summary>Bild aus Steam. Steam lädt es teils erst nach, bis dahin gibt es das kleinere oder das neutrale Bild.</summary>
    public static Texture2D OfPlayer(ulong steamId)
    {
        if (!Loaded.TryGetValue(steamId, out var entry)) Loaded[steamId] = entry = new Entry { Deadline = Time.realtimeSinceStartup + GiveUpAfter };
        var now = Time.realtimeSinceStartup;
        if (!entry.Complete && now >= entry.NextTry)
        {
            entry.NextTry = now + RetryInterval;
            entry.Complete = now > entry.Deadline;
            var friends = SteamNative.Friends;
            var large = Read(SteamNative.GetLargeFriendAvatar(friends, steamId));
            entry.Complete |= large != null;
            var texture = large ?? (entry.Texture == null ? Read(SteamNative.GetMediumFriendAvatar(friends, steamId)) : null);
            if (texture != null) entry.Texture = texture;
        }
        return entry.Texture != null ? entry.Texture : Portrait;
    }

    /// <summary>image: 0 = kein Bild, -1 = wird noch geladen.</summary>
    private static Texture2D Read(int image)
    {
        if (image <= 0 || !SteamNative.GetImageSize(SteamNative.SteamUtils, image, out var width, out var height) || width is 0 or > MaxSize || height is 0 or > MaxSize) return null;
        int stride = (int)width * 4, rows = (int)height;
        var pixels = new byte[stride * rows];
        if (!SteamNative.GetImageRGBA(SteamNative.SteamUtils, image, pixels, pixels.Length)) return null;
        var flipped = new byte[pixels.Length]; // Steam beginnt oben, Unity unten
        for (var y = 0; y < rows; y++) Array.Copy(pixels, y * stride, flipped, (rows - 1 - y) * stride, stride);
        return Create(flipped, (int)width, rows);
    }

    public static Texture2D Create(byte[] rgba, int width, int height)
    {
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        texture.LoadRawTextureData(new Il2CppStructArray<byte>(rgba));
        texture.Apply(false, false);
        return texture;
    }
}
