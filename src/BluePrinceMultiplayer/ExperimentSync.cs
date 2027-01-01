using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Il2Cpp;
using Il2CppHutongGames.PlayMaker;
using Il2CppTMPro;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Das Experiment aus dem Labor gilt für das ganze Haus: Startet es einer, läuft es bei beiden, und keiner kann ein zweites
/// beginnen. Belohnungen für einen selbst (Schlüssel, Schritte ...) bekommt, wer die Bedingung erfüllt. Was am Haus oder am
/// Vorrat der Räume etwas ändert, geschieht bei beiden.
/// </summary>
internal sealed class ExperimentSync
{
    private const byte Kind = 65;
    private enum Part : byte { Start = 1, Effect = 2, Count = 3, Pause = 4 }

    private const string Engine = "__SYSTEM/LAB Experiments", Overlay = "UI OVERLAY CAM";
    private const string Menu = "Computer System/LAB - MAIN MENU/selection arrow", Running = "experimentinprogress";
    private const string PausePage = "Computer System/LAB - PAUSE EXPERIMENT";
    private const string Cause = "Quest", Effect = "Reward", Successes = "Successful Triggers (count)", Chests = "chestnumber", Menus = "menu number", Door = "random", Done = "immediately-done";
    private const string Begins = "Experiment Begin", Idle = "State 1", Paused = "State 3", Rewarding = "Reward", Finished = "All Done", Tally = "State 4";
    private const string Trigger = "experiment check"; // Ereignisse, auf die das Spiel zwischendurch wartet
    private const int Immediately = 4;
    private const float Interval = 0.5f;
    private const int MaxText = 160;
    private const string Note = "EXPERIMENT MENU"; // der Zettel am Hausplan
    private static readonly string[] NoteTexts = { "TITLE", "CAUSE", "EFFECT" };

    // Zustände, in denen das Spiel etwas für das ganze Haus tut. Die Nummer geht über die Leitung.
    private static readonly string[] HouseEffects =
    {
        "Add 3 Aquar to Draft Pool", "Add 3 Parlors to Draft Pool", "Unlock all Hall Doors", "Raise Reservoir", "Remove Deadend from Pool", "Random Send",
    };
    // Diese Bedingungen löst das Aufstellen eines Raums aus, also ohnehin bei beiden.
    private static readonly HashSet<int> TriggeredByRooms = new() { 6, 7, 26 };

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly DaySync _day;
    private readonly Chat _chat;
    private readonly Queue<(string State, int Door)> _effects = new(); // vom Mitspieler, noch nicht ausgeführt
    private bool _inEstate, _applying, _paused;
    private int _cause, _effect; // 0: kein Experiment
    private int _count, _chests, _menus;
    private (int Count, int Chests, int Menus)? _tally; // Stand des Mitspielers, gilt nach seinen Wirkungen
    private float _next;

    public ExperimentSync(SteamSession session, RoomSync rooms, DaySync day, Chat chat, MelonLogger.Instance log)
    {
        _session = session;
        _day = day;
        _chat = chat;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        rooms.PeerEntered += () =>
        {
            if (_cause == 0) return;
            SendStart(false);
            SendCount();
            if (_paused) Send(Part.Pause, writer => writer.Write(true));
        };
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _effects.Clear();
        _tally = null;
        _applying = _paused = false;
        _cause = _effect = _count = _chests = _menus = 0;
    }

    private static int Number(PlayMakerFSM engine, string name) => engine.FsmVariables.FindFsmInt(name)?.Value ?? 0;

    private static void SetNumber(PlayMakerFSM engine, string name, int value)
    {
        if (engine.FsmVariables.FindFsmInt(name) is { } number) number.Value = value;
    }

    public void Update()
    {
        var now = Time.realtimeSinceStartup;
        if (!_inEstate || _day.Day == 0 || _session.IsSolo || now < _next || !RoomBuilder.IsDayRunning) return;
        _next = now + Interval;
        if (Fsms.Find(Engine) is not { } engine) return;
        if (!WorldSync.Watched.ContainsKey(engine.Fsm.Pointer)) WorldSync.Watched[engine.Fsm.Pointer] = state => OnState(engine, state);
        if (_cause == 0) return;

        // Saßen beide am Computer, hat der Zweite vielleicht noch etwas anderes bestätigt.
        if (Number(engine, Cause) != _cause) SetNumber(engine, Cause, _cause);
        if (Number(engine, Effect) != _effect) SetNumber(engine, Effect, _effect);
        if (Fsms.Find(Overlay, Menu)?.FsmVariables.FindFsmBool(Running) is { Value: false } running) running.Value = true;

        if (_effects.Count > 0 && IsWaiting(engine))
        {
            var (state, door) = _effects.Dequeue();
            if (door > 0) SetNumber(engine, Door, door);
            _log.Detail($"Experiment: Wirkung vom Mitspieler, {state}");
            _applying = true;
            engine.Fsm.SetState(state);
            return;
        }
        if (_tally is { } tally && !_applying && IsWaiting(engine))
        {
            _tally = null;
            Count(engine, tally.Count, tally.Chests, tally.Menus);
            return;
        }
        if (_session.IsLinked && (Number(engine, Successes) != _count || Number(engine, Chests) != _chests || Number(engine, Menus) != _menus) && IsWaiting(engine))
        {
            Remember(engine);
            SendCount();
        }
    }

    private void Remember(PlayMakerFSM engine)
    {
        _count = Number(engine, Successes);
        _chests = Number(engine, Chests);
        _menus = Number(engine, Menus);
    }

    /// <summary>Das Spiel wartet auf die Bedingung und führt gerade nichts aus.</summary>
    private static bool IsWaiting(PlayMakerFSM engine)
    {
        if (engine.ActiveStateName == Finished) return true;
        foreach (var transition in engine.Fsm.ActiveState?.Transitions ?? new(0))
            if (transition.EventName.StartsWith(Trigger, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>Läuft, bevor der Zustand beginnt.</summary>
    private void OnState(PlayMakerFSM engine, string state)
    {
        if (_session.IsSolo) return;
        if (state == Begins)
        {
            _applying = false;
            if (_paused) SetPaused(engine, false);
            if (_cause != 0) return;
            _cause = Number(engine, Cause);
            _effect = Number(engine, Effect);
            _log.Detail($"Experiment gestartet: Bedingung {_cause}, Wirkung {_effect}");
            SendStart(true);
        }
        else if (state == Paused) SetPaused(engine, true);
        else if (!_applying && !TriggeredByRooms.Contains(_cause) && Array.IndexOf(HouseEffects, state) is var index and >= 0)
        {
            var door = Number(engine, Door);
            Send(Part.Effect, writer => { writer.Write((byte)index); writer.Write(door); });
        }
    }

    private void SetPaused(PlayMakerFSM engine, bool paused)
    {
        if (_paused == paused || _cause == 0) return;
        _paused = paused;
        Send(Part.Pause, writer => writer.Write(paused));
    }

    /// <summary>Die Texte sind für die Computeranzeige umbrochen und eingerückt.</summary>
    private static string Plain(string text)
    {
        text = string.Join(" ", text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
        return text.Length <= MaxText ? text : text[..MaxText];
    }

    private void SendStart(bool news)
    {
        var note = FindNote();
        Send(Part.Start, writer =>
        {
            writer.Write(_cause);
            writer.Write(_effect);
            writer.Write(news);
            foreach (var name in NoteTexts) writer.Write(TextOf(note, name)?.text ?? "");
        });
    }

    private static Transform FindNote()
    {
        var overlay = GameObject.Find(Overlay);
        if (overlay == null) return null;
        foreach (var part in overlay.GetComponentsInChildren<Transform>(true))
            if (part.name == Note) return part;
        return null;
    }

    private static TMP_Text TextOf(Transform note, string name)
    {
        foreach (var text in note == null ? Array.Empty<TMP_Text>() : (TMP_Text[])note.GetComponentsInChildren<TMP_Text>(true))
            if (text.name == name) return text;
        return null;
    }

    /// <summary>Das Spiel heftet den Zettel nur bei dem an den Hausplan, der das Experiment am Computer bestätigt.</summary>
    private void PinNote(string[] texts)
    {
        var note = FindNote();
        if (note == null || texts[1].Length == 0) return;
        for (var i = 0; i < texts.Length; i++)
            if (TextOf(note, NoteTexts[i]) is { } text) text.text = texts[i];
        note.gameObject.SetActive(true);
    }

    private void SendCount() => Send(Part.Count, writer =>
    {
        writer.Write(_count);
        writer.Write(_chests);
        writer.Write(_menus);
    });

    private void Send(Part part, Action<BinaryWriter> write)
    {
        if (!_session.IsLinked || _day.Day == 0) return;
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8);
        writer.Write(Kind);
        writer.Write(_day.Day);
        writer.Write((byte)part);
        write(writer);
        _session.SendGameMessage(stream.ToArray());
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] != Kind || data.Length < 7 || !_inEstate || _session.IsSolo || _day.Day == 0 || BitConverter.ToInt32(data, 1) != _day.Day) return;
        if (Fsms.Find(Engine) is not { } engine) return;
        using var reader = new BinaryReader(new MemoryStream(data), Encoding.UTF8);
        reader.ReadBytes(5);
        try
        {
            switch ((Part)reader.ReadByte())
            {
                case Part.Start: Start(engine, reader.ReadInt32(), reader.ReadInt32(), reader.ReadBoolean(), new[] { Short(reader.ReadString()), Short(reader.ReadString()), Short(reader.ReadString()) }); break;
                case Part.Effect:
                    var index = reader.ReadByte();
                    var door = reader.ReadInt32();
                    if (index < HouseEffects.Length && _cause != 0) _effects.Enqueue((HouseEffects[index], HouseEffects[index] == "Random Send" ? Mathf.Clamp(door, 1, 5) : 0));
                    break;
                case Part.Count: _tally = (reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32()); break;
                case Part.Pause: Pause(engine, reader.ReadBoolean()); break;
            }
        }
        catch (Exception e) when (e is IOException or FormatException or ArgumentException) { _log.Unusual("Unlesbares Experiment verworfen."); }
    }

    private static string Short(string text) => text.Length <= MaxText ? text : text[..MaxText];

    private void Start(PlayMakerFSM engine, int cause, int effect, bool news, string[] texts)
    {
        if (cause is < 1 or > 40 || effect is < 1 or > 40 || cause == _cause && effect == _effect) return;
        if (_cause != 0 && _session.Sender != 0) // zwei gleichzeitig: Es gilt, was der Host zuerst wusste
        {
            if (!_session.IsRunningAsGuest) SendStart(false);
            return;
        }
        var restart = _cause != 0;
        _cause = cause;
        _effect = effect;
        SetNumber(engine, Cause, cause);
        SetNumber(engine, Effect, effect);
        // "Sofort" hat schon der ausgelöst, der es gestartet hat.
        if (cause == Immediately && engine.FsmVariables.FindFsmBool(Done) is { } done) done.Value = true;
        if (Fsms.Find(Overlay, Menu)?.FsmVariables.FindFsmBool(Running) is { } running) running.Value = true;
        var text = Plain($"{texts[1]} {texts[2]}");
        _log.Detail($"Experiment des Mitspielers: Bedingung {cause}, Wirkung {effect}, {text}");
        PinNote(texts);
        if (restart || engine.ActiveStateName == Idle) engine.Fsm.SetState(Begins);
        if (news && text.Length > 0) _chat.Add($"{_session.SenderName} started an experiment: {Hud.Plain(text)}", 14f);
    }

    /// <summary>Erfolge zählen für beide, ebenso Bedingungen, die nur einige Male gelten.</summary>
    private void Count(PlayMakerFSM engine, int count, int chests, int menus)
    {
        if (_cause == 0 || count is < 0 or > 10000 || chests is < 0 or > 1000 || menus is < 0 or > 1000) return;
        var more = count > Number(engine, Successes);
        SetNumber(engine, Successes, Math.Max(count, Number(engine, Successes)));
        SetNumber(engine, Chests, Math.Max(chests, Number(engine, Chests)));
        SetNumber(engine, Menus, Math.Max(menus, Number(engine, Menus)));
        Remember(engine);
        if (more && engine.ActiveStateName != Finished) engine.Fsm.SetState(Tally); // zeigt die Zahl an
    }

    private void Pause(PlayMakerFSM engine, bool paused)
    {
        if (_cause == 0 || paused == _paused) return;
        _paused = paused;
        if (Fsms.Find(Overlay, PausePage)?.FsmVariables.FindFsmBool("pause") is { } flag) flag.Value = paused;
        engine.Fsm.SetState(paused ? Paused : Begins);
    }

#if DEV
    public void LogState() => _log.Detail($"Experiment: Bedingung {_cause}, Wirkung {_effect}, Zustand {Fsms.Find(Engine)?.ActiveStateName}, Erfolge {_count}, Pause {_paused}, offen {_effects.Count}, am Computer {Fsms.Find(Overlay, Menu)?.FsmVariables.FindFsmBool(Running)?.Value}");
#endif
}
