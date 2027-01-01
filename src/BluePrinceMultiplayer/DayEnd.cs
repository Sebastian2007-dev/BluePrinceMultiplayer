using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppHutongGames.PlayMaker;
using Il2CppHutongGames.PlayMaker.Actions;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppTMPro;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Der Tag endet für alle zusammen. Wer "Call it a Day" wählt oder keine Schritte mehr hat, während noch jemand
/// unterwegs ist, schaut zu. Erst wenn alle fertig sind, geht das normale Tagesende des Spiels weiter.
/// </summary>
internal sealed class DayEnd
{
    private const byte Kind = 15;
    private const string Overlay = "UI OVERLAY CAM";
    private const string Bed = "PAUSE/CALL IT A DAY TEXT", BedState = "Slept in Bedroom", BedCancel = "disable";
    private const string Tired = "ZERO STEP ENDING", TiredState = "Shelter Check", TiredChild = "GOT STEPS BACK", TiredCancel = "Got Steps Back! Yay";
    private const string Fell = "fall", TiredText = "FADE IN Text", TiredLoop = "every frame", Blocker = "THE BIG CLICK BLOCKER";
    private const string Checks = "END OF DAYS CHECKS", Dare = "DARE ENGINE", Go = "Go";
    private static readonly string[] HiddenByYes = { "MENU", "R Button (R Press)", "Escape Menu (Esc Press)" };
    private const string Herd = "__SYSTEM/THE HERD", HerdList = "All Herd";
    private const string StepText = "Steps Icon/step rotator/Steps #", MapMenu = "UI OVERLAY CAM/MENU", MapButton = "blueprint menu", MapOpens = "open";
    private const string SaveQuestion = "PAUSE/SAVE & CONTINUE";
    private const float CheckInterval = 0.25f, CheckSeconds = 0.5f;
    private const float Distance = 2.6f, Eyes = 1.5f, Skin = 0.2f, Closest = 0.5f;
    private const float RoomRange = 26f; // so weit schaut man höchstens durch offene Türen
    private static readonly Vector3[] Corners = { Vector3.zero, new(0.35f, 0.2f), new(-0.35f, 0.2f), new(0.35f, -0.2f), new(-0.35f, -0.2f) };
    private const float MouseSpeed = 2.2f, ReturnAfter = 2.5f;

    private enum Stage : byte { Awake = 0, Resting = 1, Over = 2 }

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly DaySync _day;
    private readonly PlayerSync _players;
    private readonly MapMarkers _map;
    private readonly Chat _chat;
    private readonly List<GameObject> _shown = new(); // für den Zuschauer eingeschaltete Räume

    private Stage _own;
    private readonly Stage[] _peers = new Stage[Net.Router.Slots]; // je Platz
    private readonly int[] _steps = new int[Net.Router.Slots];
    private int _watched = -1; // Platz dessen, dem man zuschaut
    private bool _inEstate, _dayRan, _finishing, _fell;
    private float _nextCheck, _goAt;
    private int _sentSteps = -1;
    private TMP_Text _stepText;
    private string _ownStepText;
    private PlayMakerFSM _bed, _tired;
    private (PlayMakerFSM Fsm, FsmState State, Il2CppReferenceArray<FsmTransition> Transitions, List<FsmStateAction> Actions)? _held;

    private Transform _camera;
    private Vector3 _cameraPosition, _target;
    private Quaternion _cameraRotation;
    private float _yaw, _pitch, _turnedAt;
    private bool _aimed;

    /// <summary>Der eigene Spieler ist fertig und schaut zu.</summary>
    public bool IsResting => _own == Stage.Resting;
    /// <summary>Das Spiel zeigt gerade, dass keine Schritte mehr da sind.</summary>
    public bool IsClosing => _tired != null && _tired.gameObject.activeInHierarchy;
    /// <summary>Dieser Mitspieler ist für heute fertig, seine Figur ist nicht mehr da.</summary>
    public bool IsDone(int slot) => _peers[slot] != Stage.Awake;
    /// <summary>Dieser Mitspieler ist heute noch unterwegs.</summary>
    public bool IsAwake(int slot) => _day.IsPlaying(slot) && !IsDone(slot);
    public bool SomeoneAwake { get { for (var slot = 0; slot < _peers.Length; slot++) if (IsAwake(slot)) return true; return false; } }

    private void Forget(int slot)
    {
        _peers[slot] = Stage.Awake;
        _steps[slot] = -1;
    }

    public DayEnd(SteamSession session, RoomSync rooms, DaySync day, PlayerSync players, MapMarkers map, Chat chat, MelonLogger.Instance log)
    {
        _session = session;
        _day = day;
        _players = players;
        _map = map;
        _chat = chat;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        _session.Joined += Forget;
        _session.Left += player => Forget(player.Slot);
        rooms.PeerEntered += Send;
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _own = Stage.Awake;
        for (var slot = 0; slot < _peers.Length; slot++) Forget(slot);
        _watched = -1;
        _dayRan = _finishing = _fell = false;
        _held = null;
        _bed = _tired = null;
        _camera = null;
        _goAt = 0f;
        _sentSteps = -1;
        _stepText = null;
        _ownStepText = null;
        _shown.Clear();
    }

    public void Update()
    {
        if (!_inEstate || _day.Day == 0) return;
        if (_held != null) StartResting();
        var now = Time.realtimeSinceStartup;
        if (_finishing && _own != Stage.Over) CloseMap(now);
        if (_goAt != 0f && now >= _goAt && (!IsMapOpen || now > _goAt + CloseSeconds)) GoToSleep();
        if (IsResting && !_finishing) UpdateMap();
        if (now < _nextCheck) return;
        _nextCheck = now + CheckInterval;
        Watch();
        LabelForGuest();
        var running = RoomBuilder.IsDayRunning;
        if (running && _own == Stage.Awake && Steps != _sentSteps) Send();
        _dayRan |= running;
        if (_dayRan && !running && _own != Stage.Over)
        {
            StopWatching();
            Set(Stage.Over); // auch auf anderen Wegen, etwa durch ein Ende der Geschichte
        }
        if (_own != Stage.Resting || _finishing) return;
        if (!_session.IsLinked && Steps > 0 && !_fell) WakeUp();
        else if (!SomeoneAwake) Finish();
        else
        {
            KeepFrozen();
            ShowRooms();
        }
    }

    private const string StepCounter = "__SYSTEM/HUD/Steps";
    private static int Steps => Fsms.Find(StepCounter)?.FsmVariables.GetFsmInt("STEPS").Value ?? 0;

    // ---- Das Spiel anhalten

    private void Watch()
    {
        _bed = Watch(_bed, Bed, BedState);
        _tired = Watch(_tired, Tired, TiredState);
    }

    private PlayMakerFSM Watch(PlayMakerFSM known, string path, string stop)
    {
        var fsm = known != null ? known : Fsms.Find(Overlay, path);
        if (fsm != null && !WorldSync.Watched.ContainsKey(fsm.Fsm.Pointer))
            WorldSync.Watched[fsm.Fsm.Pointer] = state => { if (state == stop) Hold(fsm, state); };
        return fsm;
    }

    /// <summary>Läuft, bevor der Zustand beginnt: Er tut nichts und führt nirgends hin, bis klar ist, wie es weitergeht.</summary>
    private void Hold(PlayMakerFSM fsm, string name)
    {
        if (_finishing || _held != null || !SomeoneAwake || _session.IsSolo) return;
        var state = fsm.Fsm.GetState(name);
        if (state == null) return;
        var actions = new List<FsmStateAction>();
        foreach (var action in state.Actions)
        {
            if (action == null || !action.Enabled) continue;
            action.Enabled = false;
            actions.Add(action);
        }
        _held = (fsm, state, state.Transitions, actions);
        state.Transitions = new Il2CppReferenceArray<FsmTransition>(0);
    }

    private void StartResting()
    {
        var (fsm, state, transitions, actions) = _held.Value;
        _held = null;
        foreach (var action in actions) action.Enabled = true;
        state.Transitions = transitions;
        // Fenster schließen, als hätte man es sich anders überlegt.
        if (fsm.gameObject.name == Tired && fsm.FsmVariables.FindFsmBool(Fell)?.Value == true) CloseFall(fsm);
        else if (fsm.gameObject.name == Tired) fsm.transform.Find(TiredChild)?.GetComponent<PlayMakerFSM>()?.Fsm.SetState(TiredCancel);
        else
        {
            fsm.SendEvent(BedCancel);
            var overlay = GameObject.Find(Overlay)?.transform;
            foreach (var name in HiddenByYes) overlay?.Find(name)?.gameObject.SetActive(true);
        }
        if (IsResting) return; // noch einmal gewählt
        _log.Detail($"Für heute fertig ({fsm.gameObject.name}), schaut zu.");
        _aimed = false;
        Set(Stage.Resting);
    }

    /// <summary>Nach einem Sturz sieht das Spiel keine Rückkehr vor: seine Anzeige von Hand schließen, damit man zuschauen kann.</summary>
    private void CloseFall(PlayMakerFSM fsm)
    {
        _fell = true;
        foreach (var name in new[] { TiredText, TiredLoop }) fsm.transform.Find(name)?.gameObject.SetActive(false);
        foreach (var state in fsm.FsmStates)
            foreach (var action in state.Actions)
                if (action?.TryCast<ActivateGameObject>()?.gameObject?.GameObject?.Value is { } target && target != null && target.name == Blocker) target.SetActive(false);
        fsm.gameObject.SetActive(false);
    }

    /// <summary>Menüs geben den Spieler beim Schließen wieder frei.</summary>
    private void KeepFrozen()
    {
        var control = _players.Local.Control;
        if (IsMapOpen) return;
        if (control != null && !_players.IsFrozen) control.SendEvent("InvisFreeze");
    }

    private readonly Dictionary<string, float> _fitted = new(); // angepasste Klickflächen und ihre Mitte
    private const float MapPause = 0.3f; // die Taste, die sie schließt, soll sie nicht gleich wieder öffnen
    private float _mapOpenUntil;
    private bool IsMapOpen => _map.IsOpen || Fsms.Find(MapMenu)?.FsmVariables.FindFsmBool("BlueprintOpen")?.Value == true;

    /// <summary>Das Spiel öffnet die Karte nur, wenn man sich bewegen darf. Zuschauer dürfen sie trotzdem ansehen, der Mauszeiger bleibt sonst weg.</summary>
    private void UpdateMap()
    {
        var now = Time.realtimeSinceStartup;
        if (IsMapOpen) { _mapOpenUntil = now + MapPause; return; }
        if (Fsms.Find("Global Manager")?.FsmVariables.FindFsmInt("NewCursor") is { Value: not 0 } cursor) cursor.Value = 0;
        if (!_chat.IsTyping && now > _mapOpenUntil && GameInput.Down(MapButton)) Fsms.Find(MapMenu)?.SendEvent(MapOpens);
    }

    private const string MapCloses = "disable";
    private const float CloseSeconds = 3f;
    private float _nextClose;

    /// <summary>Hat ein Zuschauer beim Tagesende noch die Karte offen, liegt sie über der Frage, ob es weitergeht, und er kann nichts anklicken.</summary>
    private void CloseMap(float now)
    {
        if (now < _nextClose || !IsMapOpen) return;
        _nextClose = now + CheckInterval;
        Fsms.Find(MapMenu)?.SendEvent(MapCloses);
    }

    /// <summary>Der Gast speichert nicht, sein Spielstand ist eine Kopie. Die Frage am Ende des Tages sagt das auch.</summary>
    private void LabelForGuest()
    {
        if (!_session.IsRunningAsGuest || GameObject.Find($"{Overlay}/{SaveQuestion}") is not { } question) return;
        foreach (var (button, label) in new[] { ("YES", "CONTINUE"), ("NO", "QUIT") })
            if (question.transform.Find(button) is { } part)
                foreach (var text in part.GetComponentsInChildren<TMP_Text>(true))
                {
                    if (text.text.StartsWith("SAVE")) text.text = label;
                    if (text.text == label && text.isActiveAndEnabled) FitButton(text); // vorher hat der Text noch keine Größe
                }
    }

    /// <summary>Die Klickfläche passt nur zum langen Text des Spiels. Beim kurzen ließe sich sonst nur die linke Hälfte anklicken.</summary>
    private void FitButton(TMP_Text text)
    {
        if (text.GetComponent<BoxCollider>() is not { } box || _fitted.TryGetValue(text.name, out var done) && done == box.center.x) return;
        text.ForceMeshUpdate();
        var shown = text.textBounds;
#if DEV
        _log.Detail($"Klickfläche {text.name}: {box.center.ToString("0.0")} {box.size.ToString("0.0")} -> {shown.center.ToString("0.0")} {shown.size.ToString("0.0")}");
#endif
        _fitted[text.name] = box.center.x;
        if (shown.size.x is <= 0f or > 100f) return;
        _fitted[text.name] = shown.center.x;
        box.center = new Vector3(shown.center.x, shown.center.y, box.center.z);
        box.size = new Vector3(shown.size.x * 1.4f, Mathf.Max(shown.size.y * 1.4f, box.size.y), box.size.z);
    }

    /// <summary>Als Zuschauer zählen die Schritte dessen, dem man zusieht.</summary>
    private void ShowPeerSteps()
    {
        if (_watched < 0 || _steps[_watched] < 0) return;
        if (_stepText == null)
        {
            if (Fsms.Find(StepCounter) is not { } counter) return;
            _stepText = counter.transform.Find(StepText)?.GetComponent<TMP_Text>();
            if (_stepText == null) return;
            _ownStepText = _stepText.text;
        }
        var steps = _steps[_watched].ToString();
        if (_stepText.text != steps) _stepText.text = steps;
    }

    /// <summary>Die Verbindung ist weg: allein weiterspielen.</summary>
    private void WakeUp()
    {
        StopWatching();
        Set(Stage.Awake);
        _players.Local.Control?.SendEvent("QuickUnfreeze");
        _log.Detail("Zuschauen beendet, der Tag geht allein weiter.");
    }

    /// <summary>Alle sind fertig. Das Ende ohne Schritte nimmt alle Regeln des Spiels mit und braucht kein offenes Menü.</summary>
    private void Finish()
    {
        _finishing = true;
        _log.Detail("Alle sind fertig, der Tag endet.");
        GameObject.Find(Overlay)?.transform.Find(Checks)?.gameObject.SetActive(true);
        _goAt = Time.realtimeSinceStartup + CheckSeconds; // solange prüft das Spiel die Aufgaben des Dare Mode
    }

    private void GoToSleep()
    {
        _goAt = 0f;
        StopWatching();
        if (FindDare()?.FsmVariables.FindFsmBool("GAME OVER") is { Value: true }) return; // das Spiel zeigt schon seinen eigenen Schluss
        if (_tired == null) return;
        foreach (var name in new[] { TiredChild, TiredLoop, TiredText }) _tired.transform.Find(name)?.gameObject.SetActive(false);
        _tired.gameObject.SetActive(true);
        _tired.SendEvent(Go);
    }

    private static PlayMakerFSM FindDare()
    {
        var found = Fsms.Find("Global Manager")?.FsmVariables.FindFsmGameObject(Dare)?.Value;
        return found == null ? null : found.GetComponent<PlayMakerFSM>();
    }

    /// <summary>Der Schluss des Spiels beginnt, auch für Zuschauer. Er beendet den Tag selbst.</summary>
    public void StartEnding()
    {
        _finishing = true;
        _goAt = 0f;
        StopWatching();
    }

    // ---- Zuschauen

    /// <summary>In LateUpdate aufrufen, nach der Figur des Mitspielers.</summary>
    public void LateUpdate()
    {
        if (!IsResting || _finishing && _goAt == 0f) return;
        PickWatched();
        ShowPeerSteps();
        var camera = _players.Local.Camera;
        if (camera == null) return;
        if (_camera == null)
        {
            _camera = camera.transform;
            _cameraPosition = _camera.localPosition;
            _cameraRotation = _camera.localRotation;
        }
        if (_players.AvatarOf(_watched) is { } feet)
        {
            var eyes = feet + Vector3.up * Eyes;
            if (!_aimed || Vector3.Distance(eyes, _target) > 5f) _target = eyes;
            _target = Vector3.Lerp(_target, eyes, 1f - Mathf.Exp(-14f * Time.unscaledDeltaTime));
            if (!_aimed) (_yaw, _pitch, _aimed) = (_players.YawOf(_watched), 12f, true);
        }
        if (!_aimed) return;
        Turn();
        var rotation = Quaternion.Euler(_pitch, _yaw, 0f);
        var back = rotation * Vector3.back;
        var room = Distance;
        foreach (var corner in Corners) // die Wand soll auch am Bildrand nicht vor die Kamera geraten
            foreach (var hit in Physics.RaycastAll(_target, back * Distance + rotation * corner, Distance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                if (hit.distance - Skin < room && !RemoteAvatar.IsBody(hit.transform) && !hit.transform.IsChildOf(_players.Player)) room = hit.distance - Skin;
        _camera.SetPositionAndRotation(_target + back * Mathf.Max(room, Closest), rotation);
    }

    /// <summary>Wer selbst fertig ist, gibt den Blick an den nächsten weiter. Ein Klick wechselt auch so.</summary>
    private void PickWatched()
    {
        var click = Input.GetMouseButtonDown(0) && !_chat.IsTyping && !IsMapOpen;
        if (_watched >= 0 && IsAwake(_watched) && !click) return;
        for (var i = 1; i <= _peers.Length; i++)
        {
            var slot = (Math.Max(_watched, 0) + i) % _peers.Length;
            if (slot == _watched || !IsAwake(slot)) continue;
            _watched = slot;
            _aimed = false;
            return;
        }
    }

    private int AwakeCount { get { var count = 0; for (var slot = 0; slot < _peers.Length; slot++) if (IsAwake(slot)) count++; return count; } }

    /// <summary>Mit der Maus umsehen. Danach schwenkt der Blick wieder hinter den Mitspieler.</summary>
    private void Turn()
    {
        var now = Time.realtimeSinceStartup;
        if (!_chat.IsTyping && !_map.IsOpen)
        {
            float x = Input.GetAxisRaw("Mouse X"), y = Input.GetAxisRaw("Mouse Y");
            if (x != 0f || y != 0f)
            {
                _yaw += x * MouseSpeed;
                _pitch = Mathf.Clamp(_pitch - y * MouseSpeed, -35f, 60f);
                _turnedAt = now;
            }
        }
        if (now - _turnedAt < ReturnAfter) return;
        var smooth = 1f - Mathf.Exp(-3f * Time.unscaledDeltaTime);
        _yaw = Mathf.LerpAngle(_yaw, _players.YawOf(_watched), smooth);
        _pitch = Mathf.Lerp(_pitch, 12f, smooth);
    }

    /// <summary>Das Spiel blendet Räume aus, die der eigene Spieler nicht sehen kann. Der Zuschauer braucht die bei dem, dem er zuschaut.</summary>
    private void ShowRooms()
    {
        var herd = GameObject.Find(Herd);
        if (herd == null || !_aimed) return;
        foreach (var proxy in herd.GetComponents<PlayMakerArrayListProxy>())
        {
            if (proxy.referenceName != HerdList) continue;
            for (var i = 0; i < proxy.arrayList.Count; i++)
            {
                var sheep = proxy.arrayList[i]?.TryCast<GameObject>();
                if (sheep == null || sheep.activeSelf) continue;
                var offset = sheep.transform.position - _target;
                offset.y = 0f;
                if (offset.magnitude > RoomRange) continue;
                sheep.SetActive(true);
                _shown.Add(sheep);
            }
        }
    }

    private void StopWatching()
    {
        if (_camera != null) _camera.SetLocalPositionAndRotation(_cameraPosition, _cameraRotation);
        _camera = null;
        if (_stepText != null) _stepText.text = _ownStepText;
        _stepText = null;
        foreach (var sheep in _shown) if (sheep != null) sheep.SetActive(false);
        _shown.Clear();
    }

    public void Draw()
    {
        if (!IsResting || _finishing || _map.IsOpen || _watched < 0) return;
        float unit = Hud.Unit, gap = unit * 1.6f, large = 2.6f, small = 1.8f;
        var name = Hud.Plain($"Watching {_session.NameOf(_watched)}");
        var note = "The day ends when everyone has called it a day." + (AwakeCount > 1 ? " Click to watch someone else." : "");
        Vector2 first = Hud.Measure(name, large), second = Hud.Measure(note, small);
        var width = Mathf.Max(first.x, second.x) + gap * 2f;
        var panel = new Rect((Screen.width - width) / 2f, unit * 4f, width, first.y + second.y + gap * 1.5f);
        Hud.Panel(panel);
        Hud.Text(new Rect(panel.x, panel.y + gap * 0.6f, width, first.y), name, large, Hud.White, Il2CppTMPro.TextAlignmentOptions.Top);
        Hud.Text(new Rect(panel.x, panel.y + gap * 0.8f + first.y, width, second.y), note, small, Hud.Soft, Il2CppTMPro.TextAlignmentOptions.Top);
    }

    // ---- Übertragung

    private void Set(Stage stage)
    {
        if (_own == stage) return;
        _own = stage;
        Send();
    }

    private void Send()
    {
        if (!_session.IsLinked || _day.Day == 0) return;
        var message = new byte[10];
        message[0] = Kind;
        BitConverter.TryWriteBytes(new Span<byte>(message, 1, 4), _day.Day);
        message[5] = (byte)_own;
        _sentSteps = Steps;
        BitConverter.TryWriteBytes(new Span<byte>(message, 6, 4), _sentSteps);
        _session.SendGameMessage(message);
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] != Kind || data.Length != 10 || data[5] > (byte)Stage.Over || !_inEstate || _session.IsSolo) return;
        if (_day.Day == 0 || BitConverter.ToInt32(data, 1) != _day.Day) return;
        var stage = (Stage)data[5];
        var slot = _session.Sender;
        _steps[slot] = Math.Max(0, BitConverter.ToInt32(data, 6));
        if (stage == _peers[slot]) return;
        var news = _peers[slot] == Stage.Awake && _own == Stage.Awake && !_finishing;
        _peers[slot] = stage;
        if (news) _chat.Add($"{_session.SenderName} has called it a day{(stage != Stage.Resting ? "" : SomeoneAwake ? " and is watching" : " and is watching you")}.", 10f);
        _log.Detail($"Tagesende von Platz {slot}: {stage}");
    }

#if DEV
    public void LogState() => _log.Detail($"Tagesende: eigen {_own}, Mitspieler {string.Join("/", _peers)}, schaut zu bei {_watched}, Schluss {_finishing}, Schritte {Steps}, Kamera {_players.Local.Camera?.transform.position.ToString()}, Räume eingeblendet {_shown.Count}, Steuerung {_players.Local.Control?.ActiveStateName}, eingefroren {_players.IsFrozen}");
#endif
}
