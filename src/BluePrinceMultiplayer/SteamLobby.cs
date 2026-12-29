using System;
using System.Runtime.InteropServices;
using Il2CppSteamworks;

namespace BluePrinceMultiplayer;

/// <summary>Gemeinsame Lobby-Konstanten und das Auslesen der rohen Steam-Ergebnisse (Windows x64).</summary>
internal static class SteamLobby
{
    public const string VersionKey = "bpmp_version";

    /// <summary>LobbyCreated_t: EResult bei 0, Lobby-ID bei 8.</summary>
    public static void ReadCreated(IntPtr p, out EResult result, out ulong lobbyId)
    {
        result = p == IntPtr.Zero ? EResult.k_EResultIOFailure : (EResult)Marshal.ReadInt32(p);
        lobbyId = p == IntPtr.Zero ? 0 : unchecked((ulong)Marshal.ReadInt64(p, 8));
    }

    /// <summary>LobbyEnter_t: Lobby-ID bei 0, EChatRoomEnterResponse bei 16.</summary>
    public static void ReadEntered(IntPtr p, out EChatRoomEnterResponse response, out ulong lobbyId)
    {
        response = p == IntPtr.Zero
            ? EChatRoomEnterResponse.k_EChatRoomEnterResponseError
            : (EChatRoomEnterResponse)Marshal.ReadInt32(p, 16);
        lobbyId = p == IntPtr.Zero ? 0 : unchecked((ulong)Marshal.ReadInt64(p));
    }
}
