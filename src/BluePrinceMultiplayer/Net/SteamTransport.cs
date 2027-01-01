using System;
using System.Runtime.InteropServices;
using Il2CppSteamworks;

namespace BluePrinceMultiplayer.Net;

/// <summary>Verbindungen über Steam, mit einer eigenen Spur je Vorrang. Steam erlaubt diese Aufrufe aus jedem Thread.</summary>
internal sealed class SteamTransport : ITransport
{
    private const int Batch = 64, Rounds = 8;
    private const int DataAt = 0, SizeAt = 8, ConnectionAt = 12, FlagsAt = 196, LaneAt = 208; // SteamNetworkingMessage_t
    private static readonly int[] Priorities = { 0, 1, 2 };
    private static readonly ushort[] Weights = { 1, 1, 1 };

    private readonly uint _group = SteamNative.CreatePollGroup(SteamNative.Sockets);
    private readonly IntPtr[] _messages = new IntPtr[Batch], _single = new IntPtr[1];
    private readonly long[] _result = new long[1];

    public void Add(uint connection)
    {
        SteamNative.SetConnectionPollGroup(SteamNative.Sockets, connection, _group);
        var result = SteamNative.ConfigureConnectionLanes(SteamNative.Sockets, connection, Priorities.Length, Priorities, Weights);
        if (result != EResult.k_EResultOK) throw new InvalidOperationException($"Lanes: {result}");
    }

    public bool Send(uint connection, byte[] data, Lane lane, bool reliable)
    {
        var message = SteamNative.AllocateMessage(SteamNative.Utils, data.Length);
        if (message == IntPtr.Zero) return false;
        Marshal.Copy(data, 0, Marshal.ReadIntPtr(message, DataAt), data.Length);
        Marshal.WriteInt32(message, ConnectionAt, unchecked((int)connection));
        Marshal.WriteInt32(message, FlagsAt, reliable ? SteamNative.SendReliableNoNagle : SteamNative.SendUnreliableNoNagle);
        Marshal.WriteInt16(message, LaneAt, (short)lane);
        _single[0] = message;
        SteamNative.SendMessages(SteamNative.Sockets, 1, _single, _result); // gibt die Nachricht selbst frei
        // Nur eine volle Warteschlange lohnt einen neuen Versuch. Endet die Verbindung, meldet Steam das gesondert.
        return _result[0] != -(long)EResult.k_EResultLimitExceeded;
    }

    public int Receive(Action<uint, byte[]> take)
    {
        var total = 0;
        for (var round = 0; round < Rounds; round++)
        {
            var count = SteamNative.ReceiveMessagesOnPollGroup(SteamNative.Sockets, _group, _messages, Batch);
            if (count <= 0) break;
            total += count;
            for (var i = 0; i < count; i++)
            {
                var size = Marshal.ReadInt32(_messages[i], SizeAt);
                var connection = unchecked((uint)Marshal.ReadInt32(_messages[i], ConnectionAt));
                var data = new byte[size is > 0 and <= Router.MaxGame + Router.Head ? size : 0];
                if (data.Length > 0) Marshal.Copy(Marshal.ReadIntPtr(_messages[i], DataAt), data, 0, size);
                SteamNative.ReleaseMessage(_messages[i]);
                if (data.Length > 0) take(connection, data);
            }
            if (count < Batch) break;
        }
        return total;
    }

    public int Pending(uint connection) =>
        SteamNative.GetConnectionRealTimeStatus(SteamNative.Sockets, connection, out var status, 0, IntPtr.Zero) == EResult.k_EResultOK ? status.PendingReliable + status.UnackedReliable : 0;

    public void Dispose()
    {
        try { SteamNative.DestroyPollGroup(SteamNative.Sockets, _group); }
        catch (InvalidOperationException) { /* Steam ist schon beendet */ }
    }
}
