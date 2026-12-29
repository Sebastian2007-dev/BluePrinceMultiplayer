#if DEV
using System;
using System.IO;
using Il2Cpp;
using Il2CppHutongGames.PlayMaker;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>Entwicklerhilfe: schreibt Zustände, Aktionen und Variablen einer PlayMaker-FSM lesbar in eine Datei. Nur lokal nutzen.</summary>
internal static class FsmDump
{
    public static void Write(string path, params string[] objectNames)
    {
        using var file = new StreamWriter(path);
        foreach (var component in Resources.FindObjectsOfTypeAll<PlayMakerFSM>())
        {
            if (Array.IndexOf(objectNames, component.gameObject.name) < 0) continue;
            try { Write(file, component); }
            catch (Exception e) { file.WriteLine("!! " + e.Message); }
        }
    }

    /// <summary>Alle FSMs der geladenen Szenen. Dauert, das Spiel steht so lange.</summary>
    public static void WriteAll(string path)
    {
        using var file = new StreamWriter(path);
        foreach (var component in Resources.FindObjectsOfTypeAll<PlayMakerFSM>())
        {
            try { Write(file, component); }
            catch (Exception e) { file.WriteLine("!! " + e.Message); }
        }
    }

    private static void Write(StreamWriter file, PlayMakerFSM component)
    {
        var fsm = component.Fsm;
        file.WriteLine($"##### {PathOf(component.transform)} / {fsm.Name}, aktiv {component.gameObject.activeInHierarchy}, Zustand {component.ActiveStateName}");
        foreach (var variable in fsm.Variables.GetAllNamedVariables()) file.WriteLine($"  var {variable.GetIl2CppType().Name} {Text(variable)}");
        foreach (var transition in fsm.GlobalTransitions) file.WriteLine($"  global {transition.EventName} -> {transition.ToState}");
        foreach (var state in fsm.States)
        {
            file.WriteLine($"[{state.Name}]");
            foreach (var action in state.Actions)
            {
                if (action == null) continue;
                var type = action.GetIl2CppType();
                file.Write($"    {(action.Enabled ? "" : "(aus) ")}{type.Name}:");
                foreach (var field in type.GetFields())
                {
                    if (field.IsStatic || field.DeclaringType.Name == "FsmStateAction") continue;
                    string value;
                    try { value = Text(field.GetValue(action)); }
                    catch (Exception e) { value = "!" + e.GetType().Name; }
                    if (value.Length > 0) file.Write($" {field.Name}={value};");
                }
                file.WriteLine();
            }
            foreach (var transition in state.Transitions) file.WriteLine($"  {transition.EventName} -> {transition.ToState}");
        }
    }

    private static string Text(Il2CppSystem.Object value)
    {
        if (value == null) return "";
        if (value.TryCast<NamedVariable>() is { } variable)
        {
            var name = variable.UseVariable ? "$" + variable.Name + "=" : "";
            // Verpackte Zahlen liest der Interop falsch, daher über die konkreten Typen.
            if (variable.TryCast<FsmFloat>() is { } f) return name + f.Value;
            if (variable.TryCast<FsmInt>() is { } n) return name + n.Value;
            if (variable.TryCast<FsmBool>() is { } b) return name + b.Value;
            if (variable.TryCast<FsmString>() is { } s) return name + "\"" + s.Value + "\"";
            return name + (variable.RawValue == null ? "null" : variable.RawValue.ToString());
        }
        if (value.TryCast<FsmEvent>() is { } fsmEvent) return "Event(" + fsmEvent.Name + ")";
        if (value.TryCast<FsmOwnerDefault>() is { } owner)
            return owner.OwnerOption == OwnerDefaultOption.UseOwner ? "Owner" : Text(owner.GameObject);
        if (value.TryCast<FsmEventTarget>() is { } target)
            return $"{target.target}({(target.gameObject == null ? "" : Text(target.gameObject))}/{(target.fsmName == null ? "" : target.fsmName.Value)})";
        if (value.TryCast<FsmVar>() is { } any) return "$" + any.variableName + "=" + any.GetValue()?.ToString();
        if (value.TryCast<Il2CppSystem.Array>() is { } array)
        {
            var text = "[";
            for (var i = 0; i < Math.Min(array.Length, 40); i++) text += (i > 0 ? ", " : "") + Text(array.GetValue(i));
            return text + "]";
        }
        return value.ToString();
    }

    public static string PathOf(Transform transform) =>
        transform.parent == null ? transform.name : PathOf(transform.parent) + "/" + transform.name;
}
#endif
