using System;
using MelonLoader;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BluePrinceMultiplayer;

/// <summary>
/// Gemeinsamer Tagesablauf: Der Host schickt zu Tagesbeginn seinen Spielstand, der Gast spielt in einer Kopie davon.
/// "Save &amp; Continue" wartet, bis alle den Tag beendet haben.
/// </summary>
internal sealed class DaySync
{
    private const string MainMenuScene = "Main Menu";
    private const string OverlayRoot = "UI OVERLAY CAM";
    private const string ContinueScreen = "PAUSE/SAVE & CONTINUE";
    private const string ContinueState = "State 3"; // schickt SAVE DATA SAVE
    private const string QuitState = "Save & Quit", QuitSent = "State 1"; // der Spieler hat Quit gewählt
    private const string MenuContinue = "MAIN MENU";
    private const string MenuContinueChild = "MAINMENU LAYOUT/Continue Click";
    private const string MenuReadyState = "State 3";
    private const string MenuNewGameChild = "MAINMENU LAYOUT/New Game Click";
    private const string NewGameRoot = "NEW GAME SELECTION";
    private const float CheckInterval = 0.2f;
    private const int ChunkSize = 30000;
    private const int MaxPacked = 8 * 1024 * 1024;
    private const float TransferTimeout = 30f;
    private const float CoverTimeout = 45f; // danach lieber das Menü zeigen als ein schwarzes Bild
    private const float LaunchTimeout = 15f; // so lange darf es dauern, bis das Menü nach Continue sein Ladebild zeigt
    private const string MenuLoading = "LOADING"; // im Menü nur aktiv, während das Anwesen lädt

    private enum Kind : byte { State = 10, Request = 11, Info = 12, Chunk = 13 }
    private enum Phase : byte { Menu = 0, Playing = 1, Finished = 2, Starting = 3 }

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly bool _guestAllowed;

    private Phase _phase;
    private readonly (Phase Phase, int Day)[] _peers = new (Phase, int)[Net.Router.Slots]; // je Platz
    private (Phase Phase, int Day) Host => _peers[0];
    private bool _inMenu, _inEstate, _released, _startWhenReady, _quits;
    private float _nextCheck, _coverUntil, _launchUntil;

    // Übertragung: Der Host sendet stückweise auf einer eigenen Spur, der Gast sammelt.
    private byte[] _incoming;
    private int _incomingDay, _incomingCount;
    private float _incomingDeadline;
    private byte[] _ready;
    private int _readyDay, _copyDay;

    /// <summary>Nummer des laufenden Tages, vom Host vergeben. 0: kein gemeinsamer Tag.</summary>
    public int Day { get; private set; }
    /// <summary>Die Welt des Hosts gilt: Der Gast übernimmt sie, statt selbst zu würfeln.</summary>
    public bool FollowsHost => GuestSave.Active && Day != 0;
    public string Notice { get; private set; } = "";
    /// <summary>Der eigene Tag ist vorbei, der eines Mitspielers noch nicht.</summary>
    public bool IsWaiting => _inEstate && _session.IsLinked && _phase == Phase.Finished && !_released && Notice.Length > 0;
    /// <summary>Dieser Mitspieler ist noch im selben Tag unterwegs.</summary>
    public bool IsPlaying(int slot) => _inEstate && Day != 0 && _peers[slot] == (Phase.Playing, Day) && _session.Find(slot) != null;
    public bool AnyPlaying { get { for (var slot = 0; slot < _peers.Length; slot++) if (IsPlaying(slot)) return true; return false; } }
    private string StillPlaying => SteamSession.List(Names(player => IsPlaying(player.Slot)));

    private System.Collections.Generic.List<string> Names(Func<NetPlayer, bool> wanted)
    {
        var names = new System.Collections.Generic.List<string>();
        foreach (var player in _session.Others) if (wanted(player)) names.Add(player.Name);
        return names;
    }
    /// <summary>Das Spiel des Gasts startet gleich über das Hauptmenü.</summary>
    public bool IsStarting => _startWhenReady || _launchUntil != 0f;
    /// <summary>Dieser Gast steht noch im Hauptmenü und kommt gleich nach.</summary>
    public bool IsComing(int slot) => _session.Find(slot) != null && _peers[slot].Phase == Phase.Menu;

    public DaySync(SteamSession session, bool guestAllowed, MelonLogger.Instance log)
    {
        _session = session;
        _guestAllowed = guestAllowed;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        _session.Joined += slot =>
        {
            Forget(slot);
            _session.OnlyTo(slot, SendState);
        };
        _session.Left += player =>
        {
            Forget(player.Slot);
            if (!_session.IsLinked) OnAlone();
        };
    }

    /// <summary>Vor allen anderen Abgleichen aufrufen, sie brauchen die Tagesnummer.</summary>
    public void SceneLoaded(bool inMenu, bool inEstate)
    {
        _inMenu = inMenu;
        _inEstate = inEstate;
        if (inEstate) _coverUntil = 0f;
        _launchUntil = 0f;
        _released = false;
        Notice = "";
        Day = 0;
        if (inEstate) _quits = false;
        else if (inMenu && _quits)
        {
            _quits = false;
            if (_session.IsRunningAsGuest) _session.Stop("guest quit at the end of the day"); // sonst holt ihn der nächste Tag des Hosts zurück
        }
        if (inEstate)
        {
            Day = GuestSave.Active ? _copyDay : _session.IsRunningAsGuest ? 0 : new System.Random().Next(1, int.MaxValue);
            GuestSave.BlockSaving();
        }
        if (inEstate) _phase = Phase.Playing;
        else if (inMenu || _phase == Phase.Playing) _phase = Phase.Menu; // beim Laden kommen Szenen dazwischen
        if (inMenu && GuestSave.Active && !_startWhenReady && !_session.IsLinked) LeaveCopy();
        SendState();
    }

    private void LeaveCopy()
    {
        GuestSave.Restore();
        _copyDay = 0;
        SceneManager.LoadScene(MainMenuScene); // das Menü hat schon den Stand des Hosts gelesen
    }

    private void Forget(int slot)
    {
        _peers[slot] = (Phase.Menu, 0);
        if (slot == 0) _incoming = null;
    }

    private void OnAlone()
    {
        _ready = null;
        _readyDay = 0;
        _startWhenReady = false;
        _coverUntil = _launchUntil = 0f;
        if (_inMenu && GuestSave.Active) LeaveCopy();
    }

    private void SendState()
    {
        if (!_session.IsLinked) return;
        var message = new byte[6];
        message[0] = (byte)Kind.State;
        message[1] = (byte)_phase;
        BitConverter.TryWriteBytes(new Span<byte>(message, 2, 4), Day);
        _session.SendGameMessage(message);
    }

    private void OnMessage(byte[] data)
    {
        switch ((Kind)data[0])
        {
            case Kind.State when data.Length == 6 && data[1] <= (byte)Phase.Starting:
                _peers[_session.Sender] = ((Phase)data[1], BitConverter.ToInt32(data, 2));
                _log.Detail($"Platz {_session.Sender}: {(Phase)data[1]}, Tag {BitConverter.ToInt32(data, 2)}");
                if (!_session.IsRunningAsGuest || _session.Sender != 0) break; // ein Gast folgt nur dem Host
                if (_inMenu && _guestAllowed && !_startWhenReady)
                    _coverUntil = Host.Phase is Phase.Starting or Phase.Playing ? Time.realtimeSinceStartup + CoverTimeout : 0f;
                if (Host.Phase == Phase.Playing) RequestCopy();
                break;

            case Kind.Request when data.Length == 5 && !_session.IsRunningAsGuest:
                if (!_inEstate || BitConverter.ToInt32(data, 1) != Day) return;
                SendCopy(_session.Sender);
                break;

            case Kind.Info when data.Length == 9 && _session.IsRunningAsGuest && _session.Sender == 0:
                var size = BitConverter.ToInt32(data, 5);
                if (size is <= 0 or > MaxPacked) return;
                _incomingDay = BitConverter.ToInt32(data, 1);
                _incoming = new byte[size];
                _incomingCount = 0;
                _incomingDeadline = Time.realtimeSinceStartup + TransferTimeout;
                break;

            case Kind.Chunk when _incoming != null && _session.IsRunningAsGuest && _session.Sender == 0:
                // Zuverlässig und in Reihenfolge, deshalb genügt Anhängen.
                if (_incomingCount + data.Length - 1 > _incoming.Length) { _incoming = null; return; }
                Array.Copy(data, 1, _incoming, _incomingCount, data.Length - 1);
                _incomingCount += data.Length - 1;
                if (_incomingCount < _incoming.Length) return;
                _ready = _incoming;
                _readyDay = _incomingDay;
                _incoming = null;
                _log.Detail("Spielstand des Hosts vollständig empfangen.");
                break;
        }
    }

    private void RequestCopy()
    {
        var day = Host.Day;
        if (!_guestAllowed || day == 0 || day == _copyDay && GuestSave.Active || day == _readyDay) return;
        _incoming = null;
        _incomingDay = day;
        _incomingDeadline = Time.realtimeSinceStartup + TransferTimeout;
        var message = new byte[5];
        message[0] = (byte)Kind.Request;
        BitConverter.TryWriteBytes(new Span<byte>(message, 1, 4), day);
        _session.SendTo(0, message);
    }

    private void SendCopy(int slot)
    {
        byte[] packed;
        try { packed = GuestSave.Export(); }
        catch (Exception e)
        {
            _log.Fault($"Spielstand nicht lesbar: {e}");
            Notice = $"The game could not be shared with {_session.NameOf(slot)}. Please open a new lobby and try again.";
            return;
        }

        var info = new byte[9];
        info[0] = (byte)Kind.Info;
        BitConverter.TryWriteBytes(new Span<byte>(info, 1, 4), Day);
        BitConverter.TryWriteBytes(new Span<byte>(info, 5, 4), packed.Length);
        _session.SendTo(slot, info, true);
        for (var at = 0; at < packed.Length; at += ChunkSize)
        {
            var count = Math.Min(ChunkSize, packed.Length - at);
            var message = new byte[count + 1];
            message[0] = (byte)Kind.Chunk;
            Array.Copy(packed, at, message, 1, count);
            _session.SendTo(slot, message, true);
        }
        _log.Detail($"Spielstand wird geschickt: {packed.Length / 1024} KB an Platz {slot}.");
    }

    public void Update()
    {
        var now = Time.realtimeSinceStartup;
        if (now < _nextCheck) return;
        _nextCheck = now + CheckInterval;
        GuestSave.BlockSaving();
        if (_inMenu) UpdateMenu(now);
        else if (_inEstate) UpdateEstate();
    }

    private void UpdateMenu(float now)
    {
        if (_ready != null)
        {
            Notice = "";
            if (!UseReady()) return;
            _startWhenReady = true;
            _coverUntil = now + CoverTimeout;
            SceneManager.LoadScene(MainMenuScene); // damit das Menü den neuen Stand liest
            return;
        }

        if (_startWhenReady)
        {
            Notice = $"Loading {_session.HostName}'s game ...";
            if (GuestSave.IsNewGame) { StartNewGame(); return; }
            var button = Fsms.Find(MenuContinue, MenuContinueChild);
            if (button == null || !button.gameObject.activeInHierarchy || button.ActiveStateName != MenuReadyState) return;
            _startWhenReady = false;
            // Bis das Anwesen lädt, muss die eigene Menüseite wegbleiben: Sie schaltet das Hauptmenü samt Continue ab.
            _launchUntil = now + LaunchTimeout;
            button.SendEvent("activate");
            return;
        }

        if (_launchUntil != 0f)
        {
            if (GameObject.Find(MenuLoading) != null) _launchUntil = now + LaunchTimeout;
            if (now < _launchUntil) return;
            _log.Unusual("Das Spiel ist nicht gestartet, neuer Versuch.");
            _launchUntil = 0f;
            _startWhenReady = true;
            _coverUntil = now + CoverTimeout;
            SceneManager.LoadScene(MainMenuScene);
            return;
        }

        if (!_session.IsRunningAsGuest && _phase == Phase.Menu && _session.IsLinked && GameObject.Find(MenuLoading) != null) HostStarts();
        if (!_session.IsLinked || !_session.IsRunningAsGuest) { Notice = ""; return; }
        if (!_guestAllowed) Notice = "Joining does not work right now. Please restart the game and try again.";
        else if (Host.Phase != Phase.Playing) Notice = $"Waiting for {_session.HostName} to start. Your game then starts by itself.";
        else if (now > _incomingDeadline) { _readyDay = 0; RequestCopy(); }
        else Notice = $"Joining {_session.HostName} ...";
    }

    /// <summary>Der Host hat im Menü auf Spielen gedrückt: Die Gäste sehen ab jetzt einen Ladebildschirm.</summary>
    public void HostStarts()
    {
        if (!_inMenu || _phase != Phase.Menu || _session.IsRunningAsGuest) return;
        _phase = Phase.Starting;
        SendState();
    }

    /// <summary>Im Hauptmenü: verdeckt Menü und Moduswahl, während das Spiel des Gasts von selbst startet.</summary>
    public void DrawCover()
    {
        if (Time.realtimeSinceStartup < _coverUntil) Cover.Draw(Host.Phase == Phase.Starting ? $"{_session.HostName} is starting the game" : $"Joining {_session.HostName}");
    }

    /// <summary>Der Host hat gerade ein neues Profil begonnen: Auch der Gast beginnt mit Tag 1.</summary>
    private void StartNewGame()
    {
        var intro = Fsms.Find(NewGameRoot, "Animation In");
        if (intro != null)
        {
            _startWhenReady = false;
            intro.SendEvent("Event 1"); // ohne Auswahl des Modus
            return;
        }
        var button = Fsms.Find(MenuContinue, MenuNewGameChild);
        if (button != null && button.gameObject.activeInHierarchy && button.ActiveStateName is "Prestate 2" or "Prestate 3" or "State 15") button.SendEvent("activate");
    }

    private bool UseReady()
    {
        var data = _ready;
        _ready = null;
        try
        {
            GuestSave.Use(data);
            _copyDay = _readyDay;
            return true;
        }
        catch (Exception e)
        {
            _log.Fault($"Spielstand des Hosts nicht nutzbar: {e}");
            _session.Stop("host profile not usable", "The host's game could not be loaded. Please try again.");
            return false;
        }
    }

    private void UpdateEstate()
    {
        var screen = Fsms.Find(OverlayRoot, ContinueScreen);
        if (screen == null) return;
        var shared = _session.IsLinked || GuestSave.Active;
        if (GuestSave.Active && screen.gameObject.activeInHierarchy && screen.ActiveStateName is (QuitState or QuitSent)) _quits = true;
        // Ohne Mitspieler läuft das Spiel unverändert.
        if (!_released) SetContinueEnabled(screen, !shared);
        if (_released || !shared || !screen.gameObject.activeInHierarchy || screen.ActiveStateName != ContinueState)
        {
            if (!_released) Notice = PlayingNotice();
            return;
        }

        if (_phase != Phase.Finished)
        {
            _phase = Phase.Finished;
            _log.Detail("Tag beendet, warte auf die Mitspieler.");
            SendState();
        }

        if (GuestSave.Active)
        {
            if (_ready != null)
            {
                if (UseReady()) Release("SAVE DATA SAVE");
                else Release("SAVE DATA QUIT");
            }
            else if (!_session.IsLinked || Host.Phase == Phase.Menu) Release("SAVE DATA QUIT"); // der Host hat aufgehört
            else
            {
                if (Host.Phase == Phase.Playing && Host.Day != _copyDay && Time.realtimeSinceStartup > _incomingDeadline) RequestCopy();
                Notice = AnyPlaying
                    ? WaitNotice
                    : $"The next day begins once {_session.HostName} has loaded it ...";
            }
            return;
        }

        if (AnyPlaying)
        {
            Notice = WaitNotice;
            return;
        }
        Release("SAVE DATA SAVE");
    }

    private string WaitNotice => $"{StillPlaying} {(Names(player => IsPlaying(player.Slot)).Count == 1 ? "is" : "are")} still playing. The next day begins when everyone is done.";

    private string PlayingNotice()
    {
        if (GuestSave.Active && !_session.IsLinked)
            return "The connection has ended. You can still look around, but this day will not be saved.";
        if (!_session.IsLinked) return "";
        if (_session.IsRunningAsGuest && !GuestSave.Active)
            return $"You are in your own game. Go to the main menu to play with {_session.HostName}.";
        var finished = Names(player => _peers[player.Slot] == (Phase.Finished, Day));
        if (finished.Count > 0) return $"{SteamSession.List(finished)} {(finished.Count == 1 ? "has finished the day and is" : "have finished the day and are")} waiting{(finished.Count == _session.Others.Count ? " for you" : "")}.";
        if (_session.IsRunningAsGuest && Host.Phase == Phase.Menu) return $"{_session.HostName} is in the main menu.";
        if (_session.IsRunningAsGuest && Host.Day != Day) return $"{_session.HostName} is already on a different day. Finish your day to be together again.";
        return "";
    }

    private void Release(string saveEvent)
    {
        var save = Fsms.Find("DAY", "SAVE SYSTEM");
        if (save == null) return;
        _released = true;
        Notice = "";
        _log.Detail($"Weiter: {saveEvent}");
        save.SendEvent(saveEvent);
    }

    private static void SetContinueEnabled(Il2Cpp.PlayMakerFSM screen, bool enabled)
    {
        foreach (var state in screen.FsmStates)
        {
            if (state.Name != ContinueState) continue;
            foreach (var action in state.Actions)
                if (action != null && action.Enabled != enabled) action.Enabled = enabled;
        }
    }
}
