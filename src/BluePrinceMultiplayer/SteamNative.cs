using System;
using System.Runtime.InteropServices;
using Il2CppSteamworks;

namespace BluePrinceMultiplayer;

/// <summary>
/// Direkter Zugriff auf die Networking-Schnittstellen der bereits vom Spiel geladenen steam_api64.dll.
/// Der Il2Cpp-Wrapper bildet die Networking-Strukturen als Referenztypen ab und ist dafür unzuverlässig.
/// </summary>
internal static class SteamNative
{
    private const string Dll = "steam_api64";
    private const CallingConvention Cdecl = CallingConvention.Cdecl;

    public const int SendUnreliableNoNagle = 1;
    public const int SendReliableNoNagle = 9;
    private const int InfoFlagRelayed = 16;

    [StructLayout(LayoutKind.Sequential, Pack = 1, Size = 136)]
    public struct Identity
    {
        private const int TypeSteamId = 16;

        public int Type;
        public int Size;
        public ulong SteamId;

        public static Identity FromSteamId(ulong id) => new() { Type = TypeSteamId, Size = sizeof(ulong), SteamId = id };
        public bool IsSteamId => Type == TypeSteamId;
    }

    /// <summary>SteamNetConnectionInfo_t, nur die benötigten Felder.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 696)]
    public struct ConnectionInfo
    {
        [FieldOffset(0)] public Identity Remote;
        [FieldOffset(144)] public uint ListenSocket;
        [FieldOffset(172)] public uint RelayPop;
        [FieldOffset(176)] public ESteamNetworkingConnectionState State;
        [FieldOffset(180)] public int EndReason;
        [FieldOffset(440)] public int Flags;

        public bool IsRelayed => (Flags & InfoFlagRelayed) != 0 || RelayPop != 0;
    }

    /// <summary>SteamNetConnectionRealTimeStatus_t, nur die benötigten Felder. Bewusst größer als das Original (120 Bytes).</summary>
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    public struct RealTimeStatus
    {
        [FieldOffset(4)] public int Ping;
        [FieldOffset(8)] public float QualityLocal;
        [FieldOffset(12)] public float QualityRemote;
        [FieldOffset(40)] public int PendingReliable;
        [FieldOffset(44)] public int UnackedReliable;
    }

    public static IntPtr Sockets => NotNull(GetSockets());
    public static IntPtr Utils => NotNull(GetUtils());
    public static IntPtr Friends => NotNull(GetFriends());
    public static IntPtr SteamUtils => NotNull(GetSteamUtils());

    public static ESteamNetworkingAvailability GetRelayStatus() =>
        (ESteamNetworkingAvailability)GetRelayNetworkStatus(Utils, IntPtr.Zero);

    // Nach dem Herunterfahren von Steam liefert die DLL null; ein Aufruf damit würde das Spiel abstürzen lassen.
    private static IntPtr NotNull(IntPtr p) =>
        p != IntPtr.Zero ? p : throw new InvalidOperationException("Steam networking is not available.");

    [DllImport(Dll, EntryPoint = "SteamAPI_SteamNetworkingSockets_SteamAPI_v012", CallingConvention = Cdecl)]
    private static extern IntPtr GetSockets();

    [DllImport(Dll, EntryPoint = "SteamAPI_SteamNetworkingUtils_SteamAPI_v004", CallingConvention = Cdecl)]
    private static extern IntPtr GetUtils();

    [DllImport(Dll, EntryPoint = "SteamAPI_SteamFriends_v017", CallingConvention = Cdecl)]
    private static extern IntPtr GetFriends();

    [DllImport(Dll, EntryPoint = "SteamAPI_SteamUtils_v010", CallingConvention = Cdecl)]
    private static extern IntPtr GetSteamUtils();

    [DllImport(Dll, EntryPoint = "SteamAPI_ISteamFriends_GetMediumFriendAvatar", CallingConvention = Cdecl)]
    public static extern int GetMediumFriendAvatar(IntPtr self, ulong steamId);

    [DllImport(Dll, EntryPoint = "SteamAPI_ISteamFriends_GetLargeFriendAvatar", CallingConvention = Cdecl)]
    public static extern int GetLargeFriendAvatar(IntPtr self, ulong steamId);

    [DllImport(Dll, EntryPoint = "SteamAPI_ISteamUtils_GetImageSize", CallingConvention = Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool GetImageSize(IntPtr self, int image, out uint width, out uint height);

    [DllImport(Dll, EntryPoint = "SteamAPI_ISteamUtils_GetImageRGBA", CallingConvention = Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool GetImageRGBA(IntPtr self, int image, [Out] byte[] pixels, int size);

    [DllImport(Dll, EntryPoint = "SteamAPI_ISteamNetworkingUtils_GetRelayNetworkStatus", CallingConvention = Cdecl)]
    private static extern int GetRelayNetworkStatus(IntPtr self, IntPtr details);

    [DllImport(Dll, EntryPoint = "SteamAPI_ISteamNetworkingSockets_CreateListenSocketP2P", CallingConvention = Cdecl)]
    public static extern uint CreateListenSocketP2P(IntPtr self, int virtualPort, int optionCount, IntPtr options);

    [DllImport(Dll, EntryPoint = "SteamAPI_ISteamNetworkingSockets_ConnectP2P", CallingConvention = Cdecl)]
    public static extern uint ConnectP2P(IntPtr self, ref Identity remote, int virtualPort, int optionCount, IntPtr options);

    [DllImport(Dll, EntryPoint = "SteamAPI_ISteamNetworkingSockets_AcceptConnection", CallingConvention = Cdecl)]
    public static extern EResult AcceptConnection(IntPtr self, uint connection);

    [DllImport(Dll, EntryPoint = "SteamAPI_ISteamNetworkingSockets_CloseConnection", CallingConvention = Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool CloseConnection(IntPtr self, uint connection, int reason,
        [MarshalAs(UnmanagedType.LPStr)] string debug, [MarshalAs(UnmanagedType.U1)] bool linger);

    [DllImport(Dll, EntryPoint = "SteamAPI_ISteamNetworkingSockets_CloseListenSocket", CallingConvention = Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool CloseListenSocket(IntPtr self, uint socket);

    [DllImport(Dll, EntryPoint = "SteamAPI_ISteamNetworkingSockets_CreatePollGroup", CallingConvention = Cdecl)]
    public static extern uint CreatePollGroup(IntPtr self);

    [DllImport(Dll, EntryPoint = "SteamAPI_ISteamNetworkingSockets_DestroyPollGroup", CallingConvention = Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool DestroyPollGroup(IntPtr self, uint group);

    [DllImport(Dll, EntryPoint = "SteamAPI_ISteamNetworkingSockets_SetConnectionPollGroup", CallingConvention = Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool SetConnectionPollGroup(IntPtr self, uint connection, uint group);

    [DllImport(Dll, EntryPoint = "SteamAPI_ISteamNetworkingSockets_ReceiveMessagesOnPollGroup", CallingConvention = Cdecl)]
    public static extern int ReceiveMessagesOnPollGroup(IntPtr self, uint group, [Out] IntPtr[] messages, int max);

    [DllImport(Dll, EntryPoint = "SteamAPI_ISteamNetworkingSockets_ConfigureConnectionLanes", CallingConvention = Cdecl)]
    public static extern EResult ConfigureConnectionLanes(IntPtr self, uint connection, int count, int[] priorities, ushort[] weights);

    [DllImport(Dll, EntryPoint = "SteamAPI_ISteamNetworkingUtils_AllocateMessage", CallingConvention = Cdecl)]
    public static extern IntPtr AllocateMessage(IntPtr self, int size);

    [DllImport(Dll, EntryPoint = "SteamAPI_ISteamNetworkingSockets_SendMessages", CallingConvention = Cdecl)]
    public static extern void SendMessages(IntPtr self, int count, IntPtr[] messages, [Out] long[] results);

    [DllImport(Dll, EntryPoint = "SteamAPI_ISteamNetworkingSockets_GetConnectionInfo", CallingConvention = Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool GetConnectionInfo(IntPtr self, uint connection, out ConnectionInfo info);

    [DllImport(Dll, EntryPoint = "SteamAPI_ISteamNetworkingSockets_GetConnectionRealTimeStatus", CallingConvention = Cdecl)]
    public static extern EResult GetConnectionRealTimeStatus(IntPtr self, uint connection, out RealTimeStatus status, int laneCount, IntPtr lanes);

    [DllImport(Dll, EntryPoint = "SteamAPI_SteamNetworkingMessage_t_Release", CallingConvention = Cdecl)]
    public static extern void ReleaseMessage(IntPtr message);
}
