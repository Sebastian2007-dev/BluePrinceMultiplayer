using System;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Attributes;
using Il2CppInterop.Runtime.Injection;
using Il2CppSteamworks;

namespace BluePrinceMultiplayer;

/// <summary>
/// Empfängt das einmalige Ergebnis eines Steam-Aufrufs über den CallbackDispatcher des Spiels.
/// Das Spiel ruft jedes Call-Result selbst ab; eigenes Abfragen per GetAPICallResult würde damit konkurrieren.
/// Handler laufen im Dispatcher des Spiels und dürfen keine Ausnahmen durchlassen.
/// </summary>
internal sealed class SteamCallResult : CallResult
{
    private static bool _registered;

    private Il2CppSystem.Type _type;
    private Action<IntPtr> _handler;

    public SteamCallResult(IntPtr pointer) : base(pointer) { }

    private SteamCallResult() : base(ClassInjector.DerivedConstructorPointer<SteamCallResult>())
    {
        ClassInjector.DerivedConstructorBody(this);
    }

    /// <summary>
    /// Direkt nach dem Steam-Aufruf im selben Frame aufrufen, sonst kann das Ergebnis verloren gehen.
    /// Der Handler erhält bei einem Übertragungsfehler IntPtr.Zero.
    /// </summary>
    [HideFromIl2Cpp]
    public static SteamCallResult Listen<T>(SteamAPICall_t call, Action<IntPtr> handler)
    {
        var result = new SteamCallResult { _handler = handler, _type = Il2CppType.Of<T>() };
        CallbackDispatcher.Register(call, result);
        return result;
    }

    /// <summary>Vor dem Steam-Aufruf aufrufen: Schlägt die Registrierung fehl, entsteht z. B. keine verwaiste Lobby.</summary>
    [HideFromIl2Cpp]
    public static void EnsureRegistered()
    {
        if (_registered) return;
        ClassInjector.RegisterTypeInIl2Cpp<SteamCallResult>();
        _registered = true;
    }

    public override Il2CppSystem.Type GetCallbackType() => _type;

    public override void OnRunCallResult(IntPtr pvParam, bool bFailed, ulong hSteamAPICall) =>
        _handler?.Invoke(bFailed ? IntPtr.Zero : pvParam);

    public override void SetUnregistered() { }
}

/// <summary>Empfängt wiederkehrende Steam-Ereignisse über den CallbackDispatcher des Spiels.</summary>
internal sealed class SteamCallback : Callback
{
    private static bool _registered;

    private Il2CppSystem.Type _type;
    private Action<IntPtr> _handler;

    public SteamCallback(IntPtr pointer) : base(pointer) { }

    private SteamCallback() : base(ClassInjector.DerivedConstructorPointer<SteamCallback>())
    {
        ClassInjector.DerivedConstructorBody(this);
    }

    /// <summary>Bleibt bis zum Spielende angemeldet; der Aufrufer muss die Rückgabe am Leben halten.</summary>
    [HideFromIl2Cpp]
    public static SteamCallback Listen<T>(Action<IntPtr> handler)
    {
        if (!_registered)
        {
            ClassInjector.RegisterTypeInIl2Cpp<SteamCallback>();
            _registered = true;
        }

        var callback = new SteamCallback { _handler = handler, _type = Il2CppType.Of<T>() };
        CallbackDispatcher.Register(callback);
        return callback;
    }

    public override bool IsGameServer => false;

    public override Il2CppSystem.Type GetCallbackType() => _type;

    public override void OnRunCallback(IntPtr pvParam) => _handler?.Invoke(pvParam);

    public override void SetUnregistered() { }
}
