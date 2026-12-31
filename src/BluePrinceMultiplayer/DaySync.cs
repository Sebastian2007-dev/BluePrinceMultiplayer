using System;
using MelonLoader;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace BluePrinceMultiplayer;

/// <summary>
/// Gemeinsamer Tagesablauf: Der Host schickt zu Tagesbeginn seinen Spielstand, der Gast spielt in einer Kopie davon.
/// "Save &amp; Continue" wartet, bis beide den Tag beendet haben.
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

    private Phase _phase, _peerPhase;
    private int _peerDay;
    private bool _inMenu, _inEstate, _released, _startWhenReady, _quits;
    private float _nextCheck, _coverUntil, _launchUntil;

    // Übertragung: Host sendet stückweise, Gast sammelt.
    private byte[] _outgoing;
    private int _outgoingOffset;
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
    /// <summary>Der eigene Tag ist vorbei, der des Mitspielers noch nicht.</summary>
    public bool IsWaiting => _inEstate && _session.IsLinked && _phase == Phase.Finished && !_released && Notice.Length > 0;
    /// <summary>Der Mitspieler ist noch im selben Tag unterwegs.</summary>
    public bool PeerIsPlaying => _inEstate && Day != 0 && _session.IsLinked && _peerPhase == Phase.Playing && _peerDay == Day;
    /// <summary>Das Spiel des Gasts startet gleich über das Hauptmenü.</summary>
    public bool IsStarting => _startWhenReady || _launchUntil != 0f;
    /// <summary>Der Gast steht noch im Hauptmenü und kommt gleich nach.</summary>
    public bool PeerIsComing => _session.IsLinked && _peerPhase == Phase.Menu;

    public DaySync(SteamSession session, bool guestAllowed, MelonLogger.Instance log)
    {
        _session = session;
        _guestAllowed = guestAllowed;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        _session.LinkChanged += OnLinkChanged;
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
            _outgoing = null;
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

    private void OnLinkChanged()
    {
        _peerPhase = Phase.Menu;
        _peerDay = 0;
        _outgoing = _incoming = null;
        if (!_session.IsLinked)
        {
            _ready = null;
            _readyDay = 0;
            _startWhenReady = false;
            _coverUntil = _launchUntil = 0f;
            if (_inMenu && GuestSave.Active) LeaveCopy();
            return;
        }
        SendState();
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
                _peerPhase = (Phase)data[1];
                _peerDay = BitConverter.ToInt32(data, 2);
                _log.Detail($"Mitspieler: {_peerPhase}, Tag {_peerDay}");
                if (!_session.IsRunningAsGuest) break;
                if (_inMenu && _guestAllowed && !_startWhenReady)
                    _coverUntil = _peerPhase is Phase.Starting or Phase.Playing ? Time.realtimeSinceStartup + CoverTimeout : 0f;
                if (_peerPhase == Phase.Playing) RequestCopy();
                break;

            case Kind.Request when data.Length == 5 && !_session.IsRunningAsGuest:
                if (!_inEstate || BitConverter.ToInt32(data, 1) != Day) return;
                SendCopy();
                break;

            case Kind.Info when data.Length == 9 && _session.IsRunningAsGuest:
                var size = BitConverter.ToInt32(data, 5);
                if (size is <= 0 or > MaxPacked) return;
                _incomingDay = BitConverter.ToInt32(data, 1);
                _incoming = new byte[size];
                _incomingCount = 0;
                _incomingDeadline = Time.realtimeSinceStartup + TransferTimeout;
                break;

            case Kind.Chunk when _incoming != null && _session.IsRunningAsGuest:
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
        if (!_guestAllowed || _peerDay == 0 || _peerDay == _copyDay && GuestSave.Active || _peerDay == _readyDay) return;
        _incoming = null;
        _incomingDay = _peerDay;
        _incomingDeadline = Time.realtimeSinceStartup + TransferTimeout;
        var message = new byte[5];
        message[0] = (byte)Kind.Request;
        BitConverter.TryWriteBytes(new Span<byte>(message, 1, 4), _peerDay);
        _session.SendGameMessage(message);
    }

    private void SendCopy()
    {
        try { _outgoing = GuestSave.Export(); }
        catch (Exception e)
        {
            _log.Fault($"Spielstand nicht lesbar: {e}");
            Notice = "The game could not be shared with the other player. Please open a new lobby and try again.";
            return;
        }

        _outgoingOffset = 0;
        var info = new byte[9];
        info[0] = (byte)Kind.Info;
        BitConverter.TryWriteBytes(new Span<byte>(info, 1, 4), Day);
        BitConverter.TryWriteBytes(new Span<byte>(info, 5, 4), _outgoing.Length);
        _session.SendGameMessage(info);
    }

    /// <summary>Ein Stück pro Bild, damit Positionen dazwischen durchkommen.</summary>
    private void SendNextChunk()
    {
        if (_outgoing == null) return;
        var count = Math.Min(ChunkSize, _outgoing.Length - _outgoingOffset);
        var message = new byte[count + 1];
        message[0] = (byte)Kind.Chunk;
        Array.Copy(_outgoing, _outgoingOffset, message, 1, count);
        _session.SendGameMessage(message);
        _outgoingOffset += count;
        if (_outgoingOffset >= _outgoing.Length) _outgoing = null;
    }

    public void Update()
    {
        SendNextChunk();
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
            Notice = $"Loading {_session.PeerName}'s game ...";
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
        else if (_peerPhase != Phase.Playing) Notice = $"Waiting for {_session.PeerName} to start. Your game then starts by itself.";
        else if (now > _incomingDeadline) { _readyDay = 0; RequestCopy(); }
        else Notice = $"Joining {_session.PeerName} ...";
    }

    /// <summary>Der Host hat im Menü auf Spielen gedrückt: Der Gast sieht ab jetzt einen Ladebildschirm.</summary>
    public void HostStarts()
    {
        if (!_inMenu || _phase != Phase.Menu || _session.IsRunningAsGuest) return;
        _phase = Phase.Starting;
        SendState();
    }

    /// <summary>Im Hauptmenü: verdeckt Menü und Moduswahl, während das Spiel des Gasts von selbst startet.</summary>
    public void DrawCover()
    {
        if (Time.realtimeSinceStartup < _coverUntil) Cover.Draw(_peerPhase == Phase.Starting ? $"{_session.PeerName} is starting the game" : $"Joining {_session.PeerName}");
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
            _log.Detail("Tag beendet, warte auf den Mitspieler.");
            SendState();
        }

        if (GuestSave.Active)
        {
            if (_ready != null)
            {
                if (UseReady()) Release("SAVE DATA SAVE");
                else Release("SAVE DATA QUIT");
            }
            else if (!_session.IsLinked || _peerPhase == Phase.Menu) Release("SAVE DATA QUIT"); // der Host hat aufgehört
            else
            {
                if (_peerPhase == Phase.Playing && _peerDay != _copyDay && Time.realtimeSinceStartup > _incomingDeadline) RequestCopy();
                Notice = _peerPhase == Phase.Playing && _peerDay == Day
                    ? $"{_session.PeerName} is still playing. The next day begins when you are both done."
                    : $"The next day begins once {_session.PeerName} has loaded it ...";
            }
            return;
        }

        if (_session.IsLinked && _peerPhase == Phase.Playing && _peerDay == Day)
        {
            Notice = $"{_session.PeerName} is still playing. The next day begins when you are both done.";
            return;
        }
        Release("SAVE DATA SAVE");
    }

    private string PlayingNotice()
    {
        if (GuestSave.Active && !_session.IsLinked)
            return "The connection has ended. You can still look around, but this day will not be saved.";
        if (!_session.IsLinked) return "";
        if (_session.IsRunningAsGuest && !GuestSave.Active)
            return $"You are in your own game. Go to the main menu to play with {_session.PeerName}.";
        if (_peerPhase == Phase.Finished && _peerDay == Day) return $"{_session.PeerName} has finished the day and is waiting for you.";
        if (_session.IsRunningAsGuest && _peerPhase == Phase.Menu) return $"{_session.PeerName} is in the main menu.";
        if (_session.IsRunningAsGuest && _peerDay != Day) return $"{_session.PeerName} is already on a different day. Finish your day to be together again.";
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
