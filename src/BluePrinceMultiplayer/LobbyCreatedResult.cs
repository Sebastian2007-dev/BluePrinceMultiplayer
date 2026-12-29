using System;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Attributes;
using Il2CppInterop.Runtime.Injection;
using Il2CppSteamworks;

namespace BluePrinceMultiplayer;

/// <summary>
/// Empfängt das Ergebnis von CreateLobby über den CallbackDispatcher des Spiels.
/// Das Spiel ruft jedes Call-Result selbst ab; eigenes Abfragen per GetAPICallResult würde damit konkurrieren.
/// </summary>
internal sealed class LobbyCreatedResult : CallResult
{
    private static bool _registered;

    // Aufbau von LobbyCreated_t unter Windows x64: EResult bei 0, Lobby-ID bei 8.
    private const int LobbyIdOffset = 8;

    private Action<EResult, ulong> _handler;

    public LobbyCreatedResult(IntPtr pointer) : base(pointer) { }

    private LobbyCreatedResult() : base(ClassInjector.DerivedConstructorPointer<LobbyCreatedResult>())
    {
        ClassInjector.DerivedConstructorBody(this);
    }

    /// <summary>Direkt nach CreateLobby im selben Frame aufrufen, sonst kann das Ergebnis verloren gehen.</summary>
    [HideFromIl2Cpp]
    public static LobbyCreatedResult Listen(SteamAPICall_t call, Action<EResult, ulong> handler)
    {
        var result = new LobbyCreatedResult { _handler = handler };
        CallbackDispatcher.Register(call, result);
        return result;
    }

    /// <summary>Vor CreateLobby aufrufen: Schlägt die Registrierung fehl, entsteht keine verwaiste Lobby.</summary>
    [HideFromIl2Cpp]
    public static void EnsureRegistered()
    {
        if (_registered) return;
        ClassInjector.RegisterTypeInIl2Cpp<LobbyCreatedResult>();
        _registered = true;
    }

    public override Il2CppSystem.Type GetCallbackType() => Il2CppType.Of<LobbyCreated_t>();

    public override void OnRunCallResult(IntPtr pvParam, bool bFailed, ulong hSteamAPICall)
    {
        if (bFailed || pvParam == IntPtr.Zero)
            _handler?.Invoke(EResult.k_EResultIOFailure, 0);
        else
            _handler?.Invoke((EResult)Marshal.ReadInt32(pvParam), unchecked((ulong)Marshal.ReadInt64(pvParam, LobbyIdOffset)));
    }

    public override void SetUnregistered() { }
}
