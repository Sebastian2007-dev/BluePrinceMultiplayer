using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HarmonyLib;
using Il2Cpp;
using Il2CppHutongGames.PlayMaker;
using Il2CppHutongGames.PlayMaker.Actions;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Hebel, Ventile, Schränke, Tresore, Rätselkästen, Grabstellen und Ähnliches. Klickt jemand etwas an, schickt der Mod
/// die Zustände, die das Objekt danach durchläuft. Beim anderen spielt dasselbe Objekt genau diese Zustände ab, ohne die
/// Teile, die nur den Klickenden betreffen (Kamera, Einfrieren, Inventar, Fenster).
/// </summary>
internal sealed class WorldSync
{
    private const byte Kind = 61;
    private const string ClickEvent = "click";
    private const string PunchingBag = "Punching Bag", LiftButtons = "Buttons Code"; // die Knöpfe im Aufzug des Boiler Rooms schaltet das Spiel erst ein, wenn jemand darin steht
    private const string TreasureSpot = "Dig Trigger";
    private const string Box = "clickblocker", BoxPickedUp = "State 2"; // Mora-Jai-Box: Das Aufheben hängt sie vor die Kamera und geht nur den an, der sie nimmt
    private static readonly HashSet<string> BoxInHand = new() { BoxPickedUp, "State 5", "State 7" };
    private const float RetryInterval = 0.5f;
    private const float ContentSeconds = 8f;
    private const int MaxStates = 2000;
    private const int MaxText = 600;
    private const byte WholeState = 255;

    /// <summary>
    /// Nicht alles beginnt mit einem Klick auf das Objekt: Wer einen Gegenstand daran benutzt (Mikrochip, Hebel, Gießkanne,
    /// Sanctum Key) oder in einem Fenster erst den Schlüssel wählt, löst danach ein Ereignis aus. Ab Cut geht es nur noch
    /// den Handelnden etwas an, beim anderen wartet das Objekt dann im Zustand Rest.
    /// </summary>
    private sealed class Use
    {
        public readonly Regex Pattern;
        public readonly string Event, First, Cut, Rest;
        public readonly bool Single, Wake; // Wake: beim anderen noch ausgeschaltet, weil er nicht davorsteht oder keine Karte hat

        public Use(string name, string signal, string first = null, string cut = null, string rest = null, bool single = false, bool wake = false)
        {
            Pattern = new Regex(name);
            Event = signal;
            First = first;
            Cut = cut;
            Rest = rest;
            Single = single;
            Wake = wake;
        }
    }

    private static readonly Use[] Uses =
    {
        new("^Proximity Trigger$", "enable", cut: "State 4", rest: "Out 2"), // Mikrochip in die Säule
        new("^Lever Trigger$", "enable"), // Hebel ins Gewächshaus
        new("^LEVER$", "enable", "State 9", "Inventory Remove", "State 11", wake: true), // Hebel an den Spielautomaten
        new("^Sanctum Door - ", "activate"),
        new("^Hole Trigger$", "enable", wake: true), // Schatzkarte
        new("Watering Zone|^Split Cat Food Bowl$", "activate", "Watered in this room", wake: true), // am Wasserhahn füllt dasselbe Ereignis nur die eigene Kanne
        new("^SLIDE 1$", "NEXT SLIDE", single: true), // Diaprojektor
        new(@"^(\d+ Trigger|Locker Trigger|LOCK CLICK)$", "activate"), // Schließfächer
        new("^(Click|LID|Inside Click.*)$", "activate"), // Truhen
        new("^(Basement|Tunnel) Door", "Go"),
        new("^HERO (PACKAGE|FREIGHT) clickable$", "Update", wake: true),
        new("^Clickable Keeper$", "deactivate"),
        new("^initial click$", "Event 0"), // Schachrätsel gelöst
        new("^SAFE$", "Tile Enter"), // Zeitschloss im Bunker
        new("^Offering Click$", "Event 6"), // Fluch im Schrein
        new("^" + Box + "$", "activate"), // Mora-Jai-Box gelöst
    };
    private static readonly HashSet<string> UseEvents = new(Array.ConvertAll(Uses, use => use.Event));

    private static Use FindUse(string name, string signal)
    {
        foreach (var use in Uses)
            if ((signal == null || use.Event == signal) && use.Pattern.IsMatch(name)) return use;
        return null;
    }

    // Eigene Abgleiche (Türen, Gegenstände), reine Ansichten, Läden und alles, was nur eine Person tun kann.
    private static readonly Regex SkippedNames = new(
        @"(^| )(doc|pic|frame)$|^Door Code$|^Standalone Door Code|EXITCLICK|Exit|EXIT|MEMO|Tent Blue|First Collider|STAIRS SKIP|End Game|Boat|Pet trigger|View$|clickright|^Click .+ Collider$|Showroom" +
        @"|Laundry Click|DryCleaning|THE BELL|WorkShop Activate|Slot Machine|CASH|Roulette|Blueprint Roll|Postcard|POSTCARD|TROPHY|^C - .*(Dish|Lights)|Course Trigger|Chair trigger|Checkout|Drafting Room Gameplay|^Draw New",
        RegexOptions.IgnoreCase);
    // Dasselbe für alles, was unter einem solchen Objekt hängt: Kartenleser an Türen, Klingel und Zettel, Trophäen, Statuen in Room 8.
    // Die Werkbank hat jeder für sich: Bauen beide gleichzeitig, bediente sonst der eine das Fenster des anderen, und dessen Kamera bliebe aus.
    private static readonly Regex SkippedParents = new(@"^(Door Code|THE BELL|Slot Machine.*|LIBRARY REQUEST.*|STARTING STATUES|WorkShop Table)(#\d+)?$|TROPHY (CASE|\d)|HOUSE TROPHY|Trophy Spwn|Trophy of", RegexOptions.IgnoreCase);
    private const string Board = "Dartboard System/"; // die Scheibe selbst gleicht RoomPuzzles ab
    private const string Stars = "TotalStars";
    // Den Tresor des Bunkers hängt das Spiel beim Aufstellen unter den Global Manager.
    private static readonly Regex SkippedRoots = new(@"^(UI OVERLAY CAM|VIDEO CAM|DAY|Global (?!Manager/SAFE$)|MENU|NEW GAME)|^__SYSTEM/(?!Room Spawn Pools/)|Room 46|DOOR 46");
    private static readonly Regex DigItems = new(@"^(Dig Trigger|DIRT PILE)");

    // Wer oder was nur den Klickenden betrifft.
    private static readonly Regex PersonalObjects = new(
        @"FPS|Prince|TEXT POP|UI OVERLAY|Inventory|PickedUp|Gem Manager|^Gems$|^GOLD$|^Gold$|^Keys$|^STEPS$|Steps$|Camera|\bCAM\b|MENU|Menu|DARE|Door Code|DRAFT|PLAN MANAGEMENT|MASTER PICKER|StatsLogger|Persistent|Persitent|Coat ?check|Special Key" +
        @"|Locked |Popup| Target$|Fruit Counter|Trunk Counter|Coin Purse|Dig Engine|Detector Panel|Packing Slip|^LAB|UI Documents|You Found|Upgrade Disks|Page Turn|Sanctum Keys|Computer ?System|^Utility$", // Stromkreise und Schalter der Computer gleicht ProgressSync ab
        RegexOptions.IgnoreCase);
    private static readonly Regex PersonalActions = new(
        @"Camera|MouseCursor|MousePick|Rewired|GetKey|GetButton|GetMouse|LoadScene|LoadLevel|ActionPrompt|SaveAll|SaveFury|Achievement|Vibrat");

    // Abgespielte Töne kennt das Spiel nur aus der Nähe: Es rechnet damit, dass man selbst davorsteht.
    private static readonly Regex Sounds = new("^(PlaySound|PlayRandomSound|AudioPlay|AudioFadeIn)$");
    private const float HearDistance = 14f;
    private const float SoundSeconds = 10f;
    private const string Terminal = "ComputerSystem"; // Variable aller Computer; was dort passiert, steht nur auf dem eigenen Bildschirm
    private const string SystemRoot = "__SYSTEM";

    private enum Place : byte { World = 0, Tile = 1, Item = 2 }

    /// <summary>Alles, was ein Objekt seit dem Klick durchlaufen hat.</summary>
    private sealed class Chain
    {
        public int Id;
        public Place Place;
        public int Number; // Feld oder Gegenstand
        public string Path;
        public byte Component;
        public readonly List<string> States = new();
        public FsmState Left; // der zuletzt mitgeschriebene Zustand
        public readonly List<byte> Stops = new(); // letzte Aktion, die in diesem Zustand noch lief
        public bool Ended;
        public int From = -1; // Platz dessen, der es bedient hat, -1: man selbst
        public Use Use; // nur eigene
        public int Sent; // eigene: verschickt; fremde: abgespielt
        public PlayMakerFSM Fsm;
        public List<(FsmState State, Il2CppReferenceArray<FsmTransition> Transitions)> Transitions; // während des Abspielens abgehängt
        public List<FsmStateAction> Muted;
        public float Since = Time.realtimeSinceStartup;
        public bool Late; // das Objekt war ausgeblendet, als der andere es bediente
        public List<(FsmFloat Duration, float Value)> Hurried;
    }

    private static WorldSync _active;

    /// <summary>FSMs, deren Zustände ein anderer Teil des Mods mitlesen will.</summary>
    public static readonly Dictionary<IntPtr, Action<string>> Watched = new();

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly DaySync _day;
    private readonly ItemSync _items;
    private readonly Dictionary<IntPtr, Chain> _recording = new();
    private readonly Dictionary<IntPtr, Chain> _playing = new();
    private readonly Dictionary<int, Chain> _chains = new(); // der ganze Tag, für Nachzügler
    private readonly List<Chain> _unsent = new();
    private readonly List<Chain> _pending = new(); // fremde mit offenen Zuständen
    private readonly System.Random _random = new();
    private readonly List<(Transform Object, bool Peer, float At)> _operated = new(); // zuletzt bedient, neueste am Ende
    private readonly List<(AudioSource Source, float Blend, float Near, float Far, AudioRolloffMode Rolloff)> _localized = new();
    private float _localizedUntil;
    private bool _inEstate;
    private float _nextRetry;

    /// <summary>
    /// Die zuletzt selbst aufgehobene Mora-Jai-Box. In der Hand hängt sie an der Anzeige statt im Raum. Für den Abgleich
    /// bleibt sie an ihrem Platz, sonst kämen Tastendrücke und das Lösen nie beim anderen an.
    /// </summary>
    private (Transform Box, Transform Home) _held;

    /// <summary>Der eigene Spieler hat einen Mora-Jai-Kasten vor sich. Dort steht der Kasten im Haus.</summary>
    public Vector3? HeldBox => IsHeld ? _held.Home.position : null;
    private bool IsHeld => _held.Box != null && _held.Home != null && _held.Box.parent != _held.Home;

    private Transform ParentOf(Transform target) => IsHeld && target.Pointer == _held.Box.Pointer ? _held.Home : target.parent;

    /// <summary>Kamera des eigenen Spielers, null solange es keine gibt.</summary>
    public Func<Camera> Ear { private get; set; }
    /// <summary>Der Mitspieler bedient hier etwas, gleich gibt es dort Töne.</summary>
    public Action<Vector3> PeerSounds { private get; set; }
    /// <summary>Diese Quelle spielt gleich etwas vom Mitspieler, und danach sind alle wieder frei.</summary>
    public Action<AudioSource> SourceTaken { private get; set; }
    public Action SourcesFree { private get; set; }

    /// <summary>Stellt das Spiel gerade einen Raum des Mitspielers auf?</summary>
    public Func<bool> PlacesPeersRoom { private get; set; }

    /// <summary>Läuft bei jedem Zustand, den eine Tür beginnt.</summary>
    public Action<Fsm, FsmState> DoorRolls { private get; set; }

    private const float LateAfter = 2f, CatchUpGap = 0.12f;
    private readonly Dictionary<IntPtr, float> _caughtUp = new();
    private bool _catching;
    private const float OperateSeconds = 4f;
    private readonly Dictionary<IntPtr, float> _clicked = new(); // selbst angeklickt, bis wann beobachtet

    /// <summary>Das selbst angeklickte Objekt und jeder Zustand, den es kurz danach erreicht.</summary>
    public event Action<Transform, string> Used;
    /// <summary>Der eigene Spieler hat einen Gegenstand oder Schlüssel an etwas benutzt.</summary>
    public event Action<Transform> ItemUsed;

    public WorldSync(SteamSession session, RoomSync rooms, DaySync day, ItemSync items, HarmonyLib.Harmony harmony, MelonLogger.Instance log)
    {
        _session = session;
        _day = day;
        _items = items;
        _log = log;
        _active = this;
        items.OpenedByPeer = IsPeersContent;
        _session.GameMessageReceived += OnMessage;
        _session.Left += player => Release(chain => chain.From == player.Slot);
        rooms.PeerEntered += SendAll;
        harmony.Patch(AccessTools.Method(typeof(Fsm), nameof(Fsm.EnterState)),
            prefix: new HarmonyMethod(typeof(WorldSync).GetMethod(nameof(OnEnterState), BindingFlags.NonPublic | BindingFlags.Static)));
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _held = default;
        _recording.Clear();
        _playing.Clear();
        _chains.Clear();
        _unsent.Clear();
        _pending.Clear();
        _operated.Clear();
        _clicked.Clear();
        _localized.Clear(); // mit der Szene verschwunden
        _driven.Clear();
        _caughtUp.Clear();
        Watched.Clear();
    }

    /// <summary>
    /// Tresore und Schließfächer legen ihren Inhalt über andere Objekte hin, oft erst nach einer Animation.
    /// Es zählt, wer zuletzt das im Aufbau nächstgelegene Objekt bedient hat. Die Suche endet am eigenen Raum:
    /// Alle Räume hängen an demselben Objekt, sonst blieben neue Räume leer, während der andere irgendwo etwas bedient.
    /// </summary>
    public bool IsPeersContent(Transform spawner)
    {
        var now = Time.realtimeSinceStartup;
        _operated.RemoveAll(entry => entry.Object == null || now - entry.At > ContentSeconds);
        if (_operated.Count == 0) return false;
        for (var parent = spawner; parent != null && parent.name != SystemRoot; parent = parent.parent)
        {
            for (var i = _operated.Count - 1; i >= 0; i--)
                if (_operated[i].Object.IsChildOf(parent)) return _operated[i].Peer;
            if (parent.GetComponent<Room>() != null) return false;
        }
        return false;
    }

    private void Operated(Chain chain, bool peer) => Operated(chain.Fsm.transform, peer);

    /// <summary>Merkt sich, wer dieses Objekt zuletzt bedient hat.</summary>
    public void Operated(Transform target, bool peer)
    {
        _operated.RemoveAll(entry => entry.Object == null || entry.Object.Pointer == target.Pointer);
        _operated.Add((target, peer, Time.realtimeSinceStartup));
    }

    // ---- Mitlesen

    /// <summary>Läuft bei jedem Zustandswechsel des Spiels: schnell aussteigen und nie eine Ausnahme durchlassen.</summary>
    private static void OnEnterState(Fsm __instance, FsmState state)
    {
#if DEV
        if (Trace != null && state != null && __instance.GameObject is { } traced && Trace.IsMatch(traced.name))
            _active?._log.Detail($"Verfolgt {traced.name}/{__instance.Name}: {__instance.ActiveStateName} -> {state.Name}");
#endif
        try { _active?.Entered(__instance, state); }
        catch (Exception e) { _active?._log.Unusual($"Interaktion: {e.Message}"); }
    }

    private void Entered(Fsm fsm, FsmState state)
    {
        if (!_inEstate || _day.Day == 0 || state == null) return;
        if (PlacesPeersRoom?.Invoke() == true) KeepStars(fsm, state);
        if (fsm.GameObject is { } owner && owner.name == Cloister) KeepCloister(state);
        DoorRolls?.Invoke(fsm, state);
        if (Watched.Count > 0 && Watched.TryGetValue(fsm.Pointer, out var watcher)) watcher(state.Name);
        if (_clicked.Count > 0 && _clicked.TryGetValue(fsm.Pointer, out var until))
        {
            if (Time.realtimeSinceStartup > until || _playing.ContainsKey(fsm.Pointer)) _clicked.Remove(fsm.Pointer);
            else Used?.Invoke(fsm.GameObject.transform, state.Name);
        }
        if (_recording.Count > 0 && _recording.TryGetValue(fsm.Pointer, out var chain))
        {
            Record(chain, state);
            return;
        }
        if (_replaying || _driven.Count > 0) Drive(fsm, state);
        var transition = fsm.LastTransition;
        if (transition == null) return;
        var use = transition.EventName is { } signal && UseEvents.Contains(signal) && fsm.GameObject is { } used ? FindUse(used.name, signal) : null;
        if (use?.First != null && use.First != state.Name) use = null;
        if (use == null && transition.EventName != ClickEvent && !(transition.EventName == "Press A" && fsm.GameObject?.name.Contains(PunchingBag) == true) || transition.ToState != state.Name || _playing.ContainsKey(fsm.Pointer)) return;
        if (!RoomBuilder.IsDayRunning) return;
        if (state.Name == BoxPickedUp && fsm.GameObject is { } blocker && blocker.name == Box)
        {
            if (blocker.GetComponentInParent<MorajaiController>() is { } box && box.transform.parent is { } home && home != null) _held = (box.transform, home);
            return;
        }
        if (use != null) ItemUsed?.Invoke(fsm.GameObject.transform);
        else
        {
            if (!_clicked.ContainsKey(fsm.Pointer)) Used?.Invoke(fsm.GameObject.transform, state.Name);
            _clicked[fsm.Pointer] = Time.realtimeSinceStartup + OperateSeconds;
        }
        chain = Describe(fsm, use != null);
        if (chain == null) return;
        chain.Use = use;
        _recording[fsm.Pointer] = chain;
        _chains[chain.Id] = chain;
        Record(chain, state);
    }

    /// <summary>
    /// Manche Räume zählen beim Aufstellen etwas hoch: Sterne, Uhren, Flure und Frühstücksräume für morgen. Das zählt nur
    /// bei dem, der sie gezogen hat, und kommt als Fortschritt an.
    /// </summary>
    private static void KeepStars(Fsm fsm, FsmState state)
    {
        foreach (var action in state.Actions)
            if (action?.TryCast<SetFsmInt>() is { } number && number.variableName?.Value is { } name && Counted.Contains(name) && fsm.GameObject?.GetComponent<Room>() != null) action.Enabled = false;
    }

    private static readonly HashSet<string> Counted = new() { Stars, "clock rooms", "TomorrowHallways", "YesterMornings" };
    private const string Cloister = "Cloister Upgrades", CloisterStart = "State 2", CloisterChoice = "Upgrade Check 2";
    private bool _cloisterForPeer;

    /// <summary>
    /// Das Spiel fragt nur, ob man selbst im Cloister steht, nicht wer den Raum gezogen hat. Sonst gäbe es Würfel,
    /// Sterne oder Taschengeld auch für Räume, die ein Mitspieler irgendwo anders aufstellt.
    /// </summary>
    private void KeepCloister(FsmState state)
    {
        if (state.Name == CloisterStart) _cloisterForPeer = PlacesPeersRoom?.Invoke() == true;
        if (state.Name != CloisterChoice) return;
        foreach (var action in state.Actions)
            if (action?.TryCast<SendEventByName>() is { } choice) choice.Enabled = !_cloisterForPeer;
    }

    // ---- Was ein nachgespieltes Objekt bei anderen Objekten auslöst

    private const float DrivenSeconds = 15f;
    private bool _replaying;
    private readonly Dictionary<IntPtr, (float Until, List<FsmStateAction> Muted)> _driven = new();

    /// <summary>
    /// Ein Ziffernfeld öffnet den Tresor, und erst der gibt den Spieler frei oder fährt dessen Kamera zurück. Auch solche Folgen
    /// dürfen den eigenen Spieler nicht betreffen, wenn der andere der Auslöser war. Sonst steht man plötzlich beim Mitspieler.
    /// </summary>
    private void Drive(Fsm fsm, FsmState state)
    {
        var pointer = fsm.Pointer;
        if (_driven.TryGetValue(pointer, out var driven))
        {
            foreach (var action in driven.Muted) action.Enabled = true;
            driven.Muted.Clear();
        }
        else if (!_replaying) return;
        if (_playing.ContainsKey(pointer) || fsm.GameObject is not { } go || go == null) return;
        if (!_replaying && (Time.realtimeSinceStartup > driven.Until || !IsPeersContent(go.transform)))
        {
            _driven.Remove(pointer); // vorbei, oder man bedient es inzwischen selbst
            return;
        }
        if (IsPersonal(go.name) || IsPersonal(go.transform.root.name) || SkippedNames.IsMatch(go.name)) return;
        var muted = driven.Muted ?? new List<FsmStateAction>();
        _driven[pointer] = (Time.realtimeSinceStartup + DrivenSeconds, muted);
        Resolve(state);
        foreach (var action in state.Actions)
        {
            if (action == null || !action.Enabled || action.TryCast<PmtSpawn>() != null || !IsPersonal(action, fsm)) continue;
            action.Enabled = false;
            muted.Add(action);
        }
    }

    private static bool IsSkipped(string path)
    {
        var names = path.Split('/');
        for (var i = 0; i < names.Length - 1; i++)
            if (SkippedParents.IsMatch(names[i])) return true;
        return false;
    }

    private void Record(Chain chain, FsmState state)
    {
        // Eine Prüfung kann einen Zustand vorzeitig verlassen, etwa "Allowance Token schon eingesammelt". Der Rest läuft dann auch beim anderen nicht.
        if (chain.Left is { } left && left.Name == chain.States[^1] && left.ActiveActionIndex is var stop and >= 0 && stop < left.Actions.Length - 1)
            chain.Stops[^1] = (byte)Math.Min(stop, WholeState);
        var cut = chain.Use?.Cut == state.Name;
        chain.States.Add(cut ? chain.Use.Rest : state.Name);
        chain.Stops.Add(WholeState);
        chain.Left = state;
        Operated(chain, false);
        var transitions = state.Transitions;
        chain.Ended = cut || chain.Use?.Single == true || chain.States.Count >= MaxStates || transitions == null || transitions.Length == 0;
        if (!chain.Ended)
            foreach (var transition in transitions)
                if (transition.EventName is ClickEvent or "hov" or "hovoff") chain.Ended = true; // wartet wieder auf einen Klick
        if (chain.Ended) _recording.Remove(chain.Fsm.Fsm.Pointer);
        if (!_unsent.Contains(chain)) _unsent.Add(chain);
    }

    private Chain Describe(Fsm fsm, bool use)
    {
        var component = fsm.FsmComponent;
        if (component == null) return null;
        var target = component.transform;
        if (SkippedNames.IsMatch(target.name) || component.FsmVariables.FindFsmGameObject(Terminal) != null) return null;
        var chain = new Chain { Id = _random.Next(), Fsm = component };
        var parts = component.GetComponents<PlayMakerFSM>();
        for (var i = 0; i < parts.Length; i++)
            if (parts[i].Pointer == component.Pointer) chain.Component = (byte)i;

        for (var parent = target; parent != null; parent = ParentOf(parent))
        {
            var item = _items.IdOf(parent);
            if (item != 0)
            {
                if (!DigItems.IsMatch(target.name)) return null; // alles andere gleicht ItemSync ab
                chain.Place = Place.Item;
                chain.Number = item;
                chain.Path = PathBetween(parent, target);
                return chain;
            }
            var room = parent.GetComponent<Room>();
            var tile = room == null ? 0 : RoomSync.TileAt(parent.position);
            if (tile == 0) continue;
            chain.Place = Place.Tile;
            chain.Number = tile;
            chain.Path = PathBetween(parent, target);
            return !use && IsSkipped(chain.Path) ? null : chain;
        }
        chain.Path = PathBetween(null, target);
        return SkippedRoots.IsMatch(chain.Path) || !use && IsSkipped(chain.Path) ? null : chain;
    }

    /// <summary>Gleichnamige Geschwister bekommen ihre Nummer: "Hebel#2".</summary>
    private string PathBetween(Transform root, Transform target)
    {
        var path = "";
        for (var step = target; step != null && step != root; step = ParentOf(step))
        {
            var name = step.name;
            if (step.parent != null && ParentOf(step) == step.parent)
            {
                var number = 0;
                for (var i = 0; i < step.GetSiblingIndex(); i++)
                    if (step.parent.GetChild(i).name == name) number++;
                if (number > 0) name += "#" + number;
            }
            path = path.Length == 0 ? name : name + "/" + path;
        }
        return path;
    }

    private Transform Walk(Transform root, string path)
    {
        var names = path.Split('/');
        var start = 0;
        if (root == null)
        {
            var go = GameObject.Find("/" + names[0]);
            if (go == null) return null;
            root = go.transform;
            start = 1;
        }
        for (var i = start; i < names.Length && names[i].Length > 0; i++)
        {
            var name = names[i];
            var number = 0;
            var mark = name.LastIndexOf('#');
            if (mark > 0 && int.TryParse(name[(mark + 1)..], out var parsed)) { number = parsed; name = name[..mark]; }
            Transform next = null;
            for (var child = 0; child < root.childCount && next == null; child++)
                if (root.GetChild(child).name == name && number-- == 0) next = root.GetChild(child);
            if (next == null && IsHeld && root.Pointer == _held.Home.Pointer && name == _held.Box.name) next = _held.Box;
            if (next == null) return null;
            root = next;
        }
        return root;
    }

    // ---- Übertragung

    private void SendAll()
    {
        foreach (var chain in _chains.Values) Send(chain, 0);
    }

    private void Send(Chain chain, int from)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8);
        writer.Write(Kind);
        writer.Write(_day.Day);
        writer.Write(chain.Id);
        writer.Write((byte)chain.Place);
        writer.Write(chain.Number);
        writer.Write(chain.Path);
        writer.Write(chain.Component);
        writer.Write(chain.Ended);
        writer.Write((ushort)from);
        writer.Write((ushort)(chain.States.Count - from));
        for (var i = from; i < chain.States.Count; i++)
        {
            writer.Write(chain.States[i]);
            writer.Write(chain.Stops[i]);
        }
        _session.SendGameMessage(stream.ToArray());
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] != Kind || !_inEstate || _session.IsSolo || data.Length < 10 || _day.Day == 0 || BitConverter.ToInt32(data, 1) != _day.Day) return;
        try
        {
            using var reader = new BinaryReader(new MemoryStream(data), Encoding.UTF8);
            reader.ReadBytes(5);
            var id = reader.ReadInt32();
            var place = (Place)reader.ReadByte();
            var number = reader.ReadInt32();
            var path = reader.ReadString();
            var component = reader.ReadByte();
            var ended = reader.ReadBoolean();
            int from = reader.ReadUInt16(), count = reader.ReadUInt16();
            if (place > Place.Item || path.Length > MaxText || from + count > MaxStates) return;
            var last = path[(path.LastIndexOf('/') + 1)..];
            if (SkippedNames.IsMatch(last) || IsSkipped(path) && FindUse(last, null) == null || place == Place.World && SkippedRoots.IsMatch(path)) return;
            if (!_chains.TryGetValue(id, out var chain))
            {
                chain = new Chain { Id = id, Place = place, Number = number, Path = path, Component = component };
                _chains[id] = chain;
            }
            if (_recording.ContainsValue(chain) || from > chain.States.Count) return;
            var news = ended && !chain.Ended;
            for (var i = 0; i < count; i++)
            {
                var name = reader.ReadString();
                var stop = reader.ReadByte();
                if (from + i < chain.States.Count) continue;
                news = true;
                chain.States.Add(name);
                chain.Stops.Add(stop);
            }
            if (!news) return; // wer neu ist, hört von jedem Mitspieler dasselbe
            chain.From = _session.Sender;
            chain.Ended |= ended;
            if (!_pending.Contains(chain)) _pending.Add(chain);
            Play(chain);
        }
        catch (Exception e) when (e is IOException or FormatException or ArgumentException)
        {
            _log.Unusual("Unlesbare Interaktion verworfen.");
        }
    }

    public void Update()
    {
        if (!_inEstate || _day.Day == 0) return;
        if (_unsent.Count > 0)
        {
            foreach (var chain in _unsent)
            {
                if (_session.IsLinked) Send(chain, chain.Sent);
                chain.Sent = chain.States.Count;
            }
            _unsent.Clear();
        }
        var now = Time.realtimeSinceStartup;
        if (_localizedUntil > 0f && now > _localizedUntil) RestoreSounds();
        if (_pending.Count == 0 || now < _nextRetry) return;
        _catching = false;
        foreach (var chain in _pending.ToArray()) Play(chain);
        _nextRetry = now + (_catching ? CatchUpGap : RetryInterval);
    }

    // ---- Abspielen

    /// <summary>Begann es mit einem Ereignis wie "Truhe aufgeschlossen", das nur einmal geschieht? Sockel und Hebel mit eigenem Ruhezustand zählen nicht.</summary>
    private static bool StartsByUse(Chain chain)
    {
        if (FindUse(chain.Fsm.gameObject.name, null) is not { Rest: null } use) return false;
        foreach (var transition in chain.Fsm.FsmGlobalTransitions)
            if (transition.EventName == use.Event && transition.ToState == chain.States[0]) return true;
        return false;
    }

    /// <summary>Räume und Gegenstände können noch fehlen, ferne Bereiche sind ausgeschaltet. Dann später noch einmal.</summary>
    private void Play(Chain chain)
    {
        if (!RoomBuilder.IsDayRunning) return;
        // Dasselbe Objekt der Reihe nach, sonst überholt ein später Klick einen früheren.
        foreach (var other in _pending)
        {
            if (other == chain) break;
            if (other.Path == chain.Path && other.Number == chain.Number && other.Place == chain.Place) return;
        }
        if (chain.Fsm == null)
        {
            chain.Fsm = Find(chain);
            if (chain.Fsm == null) return;
        }
        // Die Stelle der Schatzkarte erscheint nur bei dem, der die Karte hat.
        if (chain.Fsm.gameObject.name == TreasureSpot && !chain.Fsm.gameObject.activeSelf) chain.Fsm.gameObject.SetActive(true);
        if (FindUse(chain.Fsm.gameObject.name, null) is { Wake: true })
        {
            if (!chain.Fsm.gameObject.activeSelf) chain.Fsm.gameObject.SetActive(true);
            if (!chain.Fsm.enabled) chain.Fsm.enabled = true;
        }
        if (chain.Fsm.gameObject.name == LiftButtons && !chain.Fsm.gameObject.activeSelf) chain.Fsm.gameObject.SetActive(true);
        if (!chain.Fsm.gameObject.activeInHierarchy || !chain.Fsm.enabled || string.IsNullOrEmpty(chain.Fsm.ActiveStateName)) return;
        var pointer = chain.Fsm.Fsm.Pointer;
        if (_recording.ContainsKey(pointer))
        {
            _pending.Remove(chain); // beide haben zugleich geklickt: Jeder führt seine Aktion selbst zu Ende
            return;
        }

        if (chain.Fsm.gameObject.name == Box && chain.Sent == 0 && BoxInHand.Contains(chain.Fsm.ActiveStateName))
        {
            // Der andere hat sie gelöst, während man sie selbst in der Hand hält: Das Spiel legt sie zurück und gibt den Spieler frei.
            chain.Sent = chain.States.Count;
            _pending.Remove(chain);
            chain.Fsm.SendEvent("activate");
            return;
        }
        if (chain.Sent == 0 && chain.Ended && chain.Fsm.ActiveStateName == chain.States[^1] && StartsByUse(chain))
        {
            chain.Sent = chain.States.Count; // hier längst geschehen
            _pending.Remove(chain);
            return;
        }
        if (chain.Transitions == null && chain.Sent < chain.States.Count)
        {
            var now = Time.realtimeSinceStartup;
            chain.Late = now - chain.Since > LateAfter;
            // Nachgeholte Drehungen bauen aufeinander auf: eine nach der anderen, nicht alle im selben Moment.
            if (chain.Late && _caughtUp.TryGetValue(pointer, out var before) && now - before < CatchUpGap) { _catching = true; return; }
            if (chain.Late) _caughtUp[pointer] = now;
            Hold(chain, pointer);
        }
        if (chain.Sent < chain.States.Count) LocalizeSounds(chain.Fsm.transform);
        while (chain.Sent < chain.States.Count)
        {
            var stop = chain.Stops[chain.Sent];
            var name = chain.States[chain.Sent++];
            var last = chain.Ended && chain.Sent == chain.States.Count;
            FsmState state = null;
            foreach (var candidate in chain.Fsm.FsmStates)
                if (candidate.Name == name) state = candidate;
            if (state == null) continue;
            Mute(chain, state, stop);
            Operated(chain, true);
            if (last) Release(chain, pointer, false);
            _replaying = true;
#if DEV
            foreach (var action in state.Actions)
                if (Trace != null && action != null && Regex.IsMatch(action.GetIl2CppType().Name, "Sound|Audio")) _log.Detail($"Ton in {name}: {action.GetIl2CppType().Name}, an {action.Enabled}");
#endif
            try { chain.Fsm.Fsm.SetState(name); }
            finally { _replaying = false; }
        }
        if (!chain.Ended) return;
        Unmute(chain);
        _playing.Remove(pointer);
        _pending.Remove(chain);
        _log.Detail($"Vom Mitspieler bedient: {chain.Path} ({string.Join(" > ", chain.States)})");
    }

    private PlayMakerFSM Find(Chain chain)
    {
        Transform root = null;
        if (chain.Place == Place.Item)
        {
            root = _items.Find(chain.Number);
            if (root == null) return null;
        }
        else if (chain.Place == Place.Tile)
        {
            var list = GridManager.Instance?.InstantiatedRoomList;
            if (list == null) return null;
            for (var i = 0; i < list.Count; i++)
                if (list[i] != null && RoomSync.TileAt(list[i].transform.position) == chain.Number) root = list[i].transform;
            if (root == null) return null;
        }
        var target = Walk(root, chain.Path);
        if (target == null) return null;
        var parts = target.GetComponents<PlayMakerFSM>();
        return chain.Component < parts.Length ? parts[chain.Component] : null;
    }

    /// <summary>Solange der andere das Objekt bedient, entscheidet es hier nichts selbst und nimmt keine Klicks an.</summary>
    private void Hold(Chain chain, IntPtr pointer)
    {
        chain.Transitions = new();
        chain.Muted = new();
        foreach (var state in chain.Fsm.FsmStates)
        {
            chain.Transitions.Add((state, state.Transitions));
            state.Transitions = new Il2CppReferenceArray<FsmTransition>(0);
        }
        _playing[pointer] = chain;
    }

    private void Release(Chain chain, IntPtr pointer, bool unmute)
    {
        if (chain.Transitions != null && chain.Fsm != null)
            foreach (var (state, transitions) in chain.Transitions) state.Transitions = transitions;
        chain.Transitions = null;
        if (!unmute) return;
        Unmute(chain);
        _playing.Remove(pointer);
    }

    private static void Unmute(Chain chain)
    {
        if (chain.Muted != null && chain.Fsm != null)
            foreach (var action in chain.Muted) action.Enabled = true;
        chain.Muted = null;
        if (chain.Hurried != null)
            foreach (var (duration, value) in chain.Hurried) duration.Value = value;
        chain.Hurried = null;
    }

    /// <summary>Gibt alles frei, was gerade für die Mitspieler nachgespielt wird.</summary>
    public void ReleaseAll() => Release(_ => true);

    /// <summary>Ist jemand gegangen, darf kein Objekt gesperrt zurückbleiben, das er gerade bedient hat.</summary>
    private void Release(Predicate<Chain> wanted)
    {
        foreach (var (pointer, chain) in new Dictionary<IntPtr, Chain>(_playing))
        {
            if (!wanted(chain)) continue;
            Release(chain, pointer, true);
            // Das Ende des letzten Zustands ging ohne Übergänge verloren: Die Aktion läuft hier von selbst weiter.
            if (chain.Fsm != null) chain.Fsm.SendEvent("FINISHED");
        }
        _pending.RemoveAll(chain => !chain.Ended && wanted(chain));
    }

    /// <summary>
    /// Viele Töne des Spiels haben keinen Ort und wären im ganzen Haus gleich laut. Was der Mitspieler bedient, bekommt
    /// deshalb für kurze Zeit einen: Alle kurzen Töne ringsum kommen von dort, wo ihre Quelle steht.
    /// </summary>
    public void LocalizeSounds(Transform target)
    {
        _localizedUntil = Time.realtimeSinceStartup + SoundSeconds;
        PeerSounds?.Invoke(target.position);
        var top = target;
        for (var parent = target; parent != null && parent.name != SystemRoot; parent = parent.parent)
        {
            top = parent;
            if (parent.GetComponent<Room>() != null) break;
            if (parent.parent != null && parent.parent.parent == null) break; // draußen: nicht das ganze Gelände
        }
        foreach (var source in top.GetComponentsInChildren<AudioSource>(true))
        {
            if (source.loop) continue;
            SourceTaken?.Invoke(source);
            if (source.spatialBlend >= 1f && source.maxDistance <= HearDistance) continue;
            _localized.Add((source, source.spatialBlend, source.minDistance, source.maxDistance, source.rolloffMode));
            source.spatialBlend = 1f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = 2f;
            source.maxDistance = HearDistance;
        }
    }

    private void RestoreSounds()
    {
        _localizedUntil = 0f;
        SourcesFree?.Invoke();
        foreach (var (source, blend, near, far, rolloff) in _localized)
        {
            if (source == null) continue;
            source.spatialBlend = blend;
            source.rolloffMode = rolloff;
            source.minDistance = near;
            source.maxDistance = far;
        }
        _localized.Clear();
    }

    /// <summary>Ist es zu weit weg, um dort etwas zu hören?</summary>
    public bool IsOutOfEarshot(Vector3 position)
    {
        var ear = Ear?.Invoke();
        return ear != null && Vector3.Distance(ear.transform.position, position) > HearDistance;
    }

    private void Mute(Chain chain, FsmState state, byte stop)
    {
        // Derselbe Zustand kommt vielleicht zum zweiten Mal dran und läuft diesmal weiter.
        for (var i = chain.Muted.Count - 1; i >= 0; i--)
            if (chain.Muted[i].State is { } owner && owner.Pointer == state.Pointer)
            {
                chain.Muted[i].Enabled = true;
                chain.Muted.RemoveAt(i);
            }
        for (var i = stop + 1; i < state.Actions.Length; i++)
        {
            if (state.Actions[i] is not { Enabled: true } skipped) continue;
            skipped.Enabled = false;
            chain.Muted.Add(skipped);
        }
        var last = false;
        foreach (var transition in chain.Transitions ?? new())
            if (transition.State.Pointer == state.Pointer)
                foreach (var way in transition.Transitions) last |= way.EventName is ClickEvent or "hov";
        Resolve(state);
        if (last) return; // Wartezustand: Hier gehört die Maus wieder dem eigenen Spieler
        if (chain.Late) Hurry(chain, state);
        var far = chain.Late || IsOutOfEarshot(chain.Fsm.transform.position);
        var board = chain.Path.Contains(Board);
        foreach (var action in state.Actions)
        {
            if (action == null || !action.Enabled) continue;
            if (!(board && IsSignal(action)) && !IsPumping(action, state.Fsm) && !(chain.Late && IsForBridge(action, state.Fsm)) && !(far && Sounds.IsMatch(action.GetIl2CppType().Name)) && (!IsPersonal(action, state.Fsm) || RidesAlong(chain, action))) continue;
            action.Enabled = false;
            chain.Muted.Add(action);
        }
    }

    /// <summary>Steht der eigene Spieler auf einer Plattform an diesem Objekt?</summary>
    public Func<Transform, bool> StandsOn { private get; set; }

    /// <summary>Der Aufzug im Boiler Room hebt auch den Spieler. Das gilt für jeden, der darin steht.</summary>
    private bool RidesAlong(Chain chain, FsmStateAction action) =>
        chain.Fsm.gameObject.name == LiftButtons && action.TryCast<DotweenMoveTransformTo>() != null && StandsOn?.Invoke(chain.Fsm.transform.parent) == true;

    /// <summary>Was längst geschehen ist, soll nicht noch einmal langsam ablaufen.</summary>
    private static void Hurry(Chain chain, FsmState state)
    {
        foreach (var action in state.Actions)
        {
            var duration = action?.TryCast<DotweenRotateTransformTo>()?.duration ?? action?.TryCast<DotweenMoveTransformTo>()?.duration;
            if (duration == null || duration.UseVariable || duration.Value <= HurrySeconds) continue;
            (chain.Hurried ??= new()).Add((duration, duration.Value));
            duration.Value = HurrySeconds;
        }
    }

    private const float HurrySeconds = 0.03f;

    /// <summary>Die Brücke im Gear Room steht beim Einblenden schon richtig, ihre Stellung gleicht Movers ab.</summary>
    private static bool IsForBridge(FsmStateAction action, Fsm fsm) =>
        action.TryCast<SendEvent>()?.eventTarget?.gameObject is { } target && fsm.GetOwnerDefaultTarget(target) is { } go && go != null && go.name == "GEARS";

    /// <summary>Viele Zustände holen ihr Ziel erst selbst in eine Variable. Vorab, damit die Prüfung es schon kennt.</summary>
    private static void Resolve(FsmState state)
    {
        foreach (var action in state.Actions)
        {
            var get = action == null || !action.Enabled ? null : action.TryCast<GetFsmGameObject>();
            if (get?.storeValue == null || get.variableName == null) continue;
            var source = state.Fsm.GetOwnerDefaultTarget(get.gameObject);
            var name = get.fsmName?.Value;
            foreach (var fsm in source == null ? Array.Empty<PlayMakerFSM>() : (PlayMakerFSM[])source.GetComponents<PlayMakerFSM>())
            {
                if (!string.IsNullOrEmpty(name) && fsm.FsmName != name) continue;
                if (fsm.FsmVariables.FindFsmGameObject(get.variableName.Value) is { } found) get.storeValue.Value = found.Value;
                break;
            }
        }
    }

    /// <summary>Die Pumpen rechnen nur bei dem, der sie bedient. Die Wasserstände gleicht WaterSync ab.</summary>
    private static bool IsPumping(FsmStateAction action, Fsm fsm) =>
        action.TryCast<SendEvent>()?.eventTarget?.gameObject is { } target && fsm.GetOwnerDefaultTarget(target) is { } go && go != null && go.name == WaterSync.PumpSystem;

    /// <summary>Teilt anderen Objekten etwas mit. Eine nachgespielte Zahl darf die Dartscheibe nicht selbst noch einmal prüfen.</summary>
    private static bool IsSignal(FsmStateAction action) =>
        action.TryCast<SendEvent>() != null || action.TryCast<SendEventByName>() != null || action.GetIl2CppType().Name.StartsWith("SetFsm");

    private static bool IsPersonal(FsmStateAction action, Fsm fsm)
    {
        var type = action.GetIl2CppType().Name;
        if (PersonalActions.IsMatch(type)) return true;
        switch (type)
        {
            case nameof(SendEvent): return IsPersonal(action.Cast<SendEvent>().eventTarget, fsm);
            case nameof(SendEventByName): return IsPersonal(action.Cast<SendEventByName>().eventTarget, fsm);
            case nameof(setTextmeshProText): return IsPersonal(action.Cast<setTextmeshProText>().gameObject, fsm);
            case nameof(PmtSpawn): return action.Cast<PmtSpawn>().poolName?.Value == "Pickup"; // kommt über ItemSync
            case nameof(ActivateGameObject): return IsPersonal(action.Cast<ActivateGameObject>().gameObject, fsm);
            case nameof(DotweenMoveTransformTo): return IsPersonal(action.Cast<DotweenMoveTransformTo>().gameObject, fsm);
            case nameof(ArrayListAdd): return IsPersonal(action.Cast<ArrayListAdd>().gameObject, fsm);
            case nameof(ArrayListRemove): return IsPersonal(action.Cast<ArrayListRemove>().gameObject, fsm);
            case nameof(SetParent): return fsm.GameObject?.name == Box; // sie liegt hier noch an ihrem Platz
            case nameof(SetProperty):
                var property = action.Cast<SetProperty>().targetProperty?.TargetObject;
                var part = property?.Value == null ? null : property.Value.TryCast<Component>();
                return IsPersonal(property?.Name) || property?.Value != null && IsPersonal(property.Value.name) || part != null && IsPersonal(part.transform.root.name);
            case nameof(CallMethod):
                var behaviour = action.Cast<CallMethod>().behaviour?.Value;
                return behaviour != null && IsPersonal(behaviour.name);
            case nameof(SetFsmBool):
                var flag = action.Cast<SetFsmBool>();
                return IsPersonal(flag.gameObject, fsm);
            case nameof(SetFsmInt):
                var number = action.Cast<SetFsmInt>();
                return number.variableName?.Value == "NewCursor" || IsPersonal(number.gameObject, fsm);
            case nameof(SetFsmFloat): return IsPersonal(action.Cast<SetFsmFloat>().gameObject, fsm);
            case nameof(SetFsmString): return IsPersonal(action.Cast<SetFsmString>().gameObject, fsm);
            case nameof(SetFsmGameObject): return IsPersonal(action.Cast<SetFsmGameObject>().gameObject, fsm);
            default: return false;
        }
    }

    private static bool IsPersonal(FsmEventTarget target, Fsm fsm)
    {
        if (target == null) return false;
        if (target.target == FsmEventTarget.EventTarget.BroadcastAll) return true;
        return target.target is FsmEventTarget.EventTarget.GameObject or FsmEventTarget.EventTarget.GameObjectFSM &&
               (IsPersonal(target.gameObject, fsm) || target.gameObject?.GameObject?.Name == "Global Manager"); // dort landen nur Funde des Klickenden
    }

    private static bool IsPersonal(FsmOwnerDefault owner, Fsm fsm)
    {
        if (owner == null || owner.OwnerOption == OwnerDefaultOption.UseOwner) return false;
        var variable = owner.GameObject;
        if (variable == null) return false;
        if (IsPersonal(variable.Name)) return true;
        var go = variable.Value;
        return go != null && (IsPersonal(go.name) || IsPersonal(go.transform.root.name));
    }

    private static bool IsPersonal(string name) => !string.IsNullOrEmpty(name) && PersonalObjects.IsMatch(name);

#if DEV
    public static Regex Trace;

    public void LogChains()
    {
        foreach (var chain in _chains.Values) _log.Detail($"Interaktion {chain.Place} {chain.Number} {chain.Path}#{chain.Component}: {string.Join(" > ", chain.States)}, fertig {chain.Ended}, offen {_pending.Contains(chain)}");
        _log.Detail($"Interaktionen: {_chains.Count}, läuft {_recording.Count}/{_playing.Count}, Töne mit Ort {_localized.Count}");
    }
#endif
}
