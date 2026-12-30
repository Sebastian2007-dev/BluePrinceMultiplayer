using System;
using System.Collections.Generic;
using System.Text;
using Il2Cpp;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>
/// Gegenstände weitergeben. Einer bietet an, der andere nimmt an. Erst dann nimmt der Anbietende den Gegenstand aus
/// seinem Inventar und meldet das; darauf legt ihn der andere in seines. So ist er nie bei beiden zugleich.
/// </summary>
internal sealed class TradeSync
{
    public const float Reach = 4f; // so nah müssen beide beieinander stehen

    private const KeyCode OpenKey = KeyCode.T, AcceptKey = KeyCode.Y, DeclineKey = KeyCode.N;
    private const float OfferSeconds = 30f;
    private const float AnswerSeconds = 10f;
    private const float NoticeSeconds = 5f;
    private const float CheckInterval = 0.25f;
    private const int PerPage = 8; // Tasten 1 bis 8, 9 blättert
    private const int MaxNameBytes = 80;
    private const string CoatCheck = "Coat Check", Workshop = "Workshop";
    private static readonly Color Paper = new(0.07f, 0.22f, 0.42f, 0.92f), Line = new(0.75f, 0.87f, 1f, 0.9f);

    private enum Kind : byte { Offer = 80, Answer = 81, Give = 82, Cancel = 83 }
    private enum Reply : byte { Declined = 0, Accepted = 1, AlreadyHas = 2, NotNow = 3 }

    private sealed class Offer { public int Id; public string Item; public float Until; public bool Accepted; }

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly DaySync _day;
    private readonly LobbySync _lobby;
    private readonly PlayerSync _players;
    private readonly MapMarkers _map;
    private readonly ItemSync _items;

    private bool _inEstate, _open, _possible, _failed;
    private string _why = ""; // Grund, warum gerade nicht getauscht werden kann
    private List<string> _list = new();
    private int _page, _lastId;
    private Offer _own, _peers;
    private string _notice = "";
    private float _noticeUntil, _nextCheck;
    private GUIStyle _style;

    public TradeSync(SteamSession session, DaySync day, LobbySync lobby, PlayerSync players, MapMarkers map, ItemSync items, MelonLogger.Instance log)
    {
        _session = session;
        _day = day;
        _lobby = lobby;
        _players = players;
        _map = map;
        _items = items;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        _session.LinkChanged += Reset;
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _failed = false;
        Inventory.Forget();
        Reset();
    }

    private void Reset()
    {
        _own = _peers = null;
        _open = _possible = false;
        _nextCheck = _noticeUntil = 0f;
    }

    public void Update()
    {
        if (!_inEstate || _failed) return;
        try
        {
            var now = Time.realtimeSinceStartup;
            if (now >= _nextCheck)
            {
                _nextCheck = now + CheckInterval;
                _possible = IsPossible(out _why);
                if (!_possible) _open = false;
                if (_open) _list = Inventory.Tradable();
            }
            if (_own != null && now > _own.Until) { Send(Kind.Cancel, _own.Id); _own = null; Tell($"{_session.PeerName} did not answer."); }
            if (_peers != null && now > _peers.Until) _peers = null;
            if (_lobby.Rules.SharedInventory) _own = _peers = null; // alles gehört schon beiden
            HandleKeys();
        }
        catch (Exception e)
        {
            _failed = true; // sonst eine Fehlermeldung pro Bild
            _log.Error($"Tauschen abgeschaltet: {e}");
        }
    }

    // ---- Wann und wo

    private bool IsPossible(out string why)
    {
        why = "";
        var trading = _lobby.Rules.Trading;
        if (trading == TradeRule.Off || _lobby.Rules.SharedInventory || !_session.IsLinked || _day.Day == 0 || !RoomBuilder.IsDayRunning || RoomBuilder.IsDraftOpen || _map.IsOpen) return false;
        if (_players.Distance is not { } distance || distance > Reach) return false;
        if (!Inventory.IsReady) return false;
        if (IsRightRoom(trading, _players.OwnPosition) && IsRightRoom(trading, _players.PeerPose.Value.Position)) return true;
        why = $"Items can only be traded in the {RoomNames(trading)}.";
        return false;
    }

    public static string RoomNames(TradeRule rule) => rule switch
    {
        TradeRule.CoatCheck => "Coat Check",
        TradeRule.Workshop => "Workshop",
        _ => "Coat Check or the Workshop",
    };

    private static bool IsRightRoom(TradeRule rule, Vector3 position)
    {
        if (rule == TradeRule.Anywhere) return true;
        var tile = RoomSync.TileAt(position);
        var rooms = GridManager.Instance?.InstantiatedRoomList;
        if (tile == 0 || rooms == null) return false;
        for (var i = 0; i < rooms.Count; i++)
        {
            var room = rooms[i];
            if (room == null || RoomSync.TileAt(room.transform.position) != tile) continue;
            if (rule != TradeRule.Workshop && room.name.StartsWith(CoatCheck) || rule != TradeRule.CoatCheck && room.name.StartsWith(Workshop)) return true;
        }
        return false;
    }

    // ---- Bedienung

    private void HandleKeys()
    {
        if (Input.GetKeyDown(OpenKey)) Press('T');
        else if (Input.GetKeyDown(AcceptKey)) Press('Y');
        else if (Input.GetKeyDown(DeclineKey)) Press('N');
        else if (_open)
            for (var i = 1; i <= 9; i++)
                if (Input.GetKeyDown(KeyCode.Alpha0 + i) || Input.GetKeyDown(KeyCode.Keypad0 + i)) { Press((char)('0' + i)); break; }
    }

    public void Press(char key)
    {
        switch (key)
        {
            case 'T' when _open: _open = false; break;
            case 'T' when _possible:
                _open = true;
                _page = 0;
                _list = Inventory.Tradable();
                break;
            case 'T' when _why.Length > 0: Tell(_why); break;
            case 'Y' when _peers is { Accepted: false }: Accept(); break;
            case 'N' when _peers is { Accepted: false }:
                Answer(_peers.Id, Reply.Declined);
                _peers = null;
                break;
            case 'N' when _own != null:
                Send(Kind.Cancel, _own.Id);
                _own = null;
                break;
            case '9' when _open && _list.Count > PerPage: _page = (_page + 1) % Pages; break;
            case >= '1' and <= '8' when _open && _page * PerPage + key - '1' < _list.Count: MakeOffer(_list[_page * PerPage + key - '1']); break;
        }
    }

    private int Pages => (_list.Count + PerPage - 1) / PerPage;

    private void MakeOffer(string item)
    {
        _open = false;
        if (_own != null) Send(Kind.Cancel, _own.Id);
        _own = new Offer { Id = ++_lastId, Item = item, Until = Time.realtimeSinceStartup + OfferSeconds };
        Send(Kind.Offer, _own.Id, Encoding.UTF8.GetBytes(item));
    }

    private void Accept()
    {
        if (!IsPossible(out var why)) { Tell(why.Length > 0 ? why : $"You are too far away from {_session.PeerName}."); return; }
        if (Inventory.Has(_peers.Item))
        {
            Answer(_peers.Id, Reply.AlreadyHas);
            Tell($"You already carry the {_peers.Item}.");
            _peers = null;
            return;
        }
        _peers.Accepted = true;
        _peers.Until = Time.realtimeSinceStartup + AnswerSeconds;
        Answer(_peers.Id, Reply.Accepted);
    }

    private void Tell(string text)
    {
        _notice = text;
        _noticeUntil = Time.realtimeSinceStartup + NoticeSeconds;
    }

    // ---- Übertragung

    private void Answer(int id, Reply reply) => Send(Kind.Answer, id, new[] { (byte)reply });

    private void Send(Kind kind, int id, byte[] rest = null)
    {
        var message = new byte[9 + (rest?.Length ?? 0)];
        message[0] = (byte)kind;
        BitConverter.TryWriteBytes(new Span<byte>(message, 1, 4), _day.Day);
        BitConverter.TryWriteBytes(new Span<byte>(message, 5, 4), id);
        rest?.CopyTo(message, 9);
        _session.SendGameMessage(message);
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] < (byte)Kind.Offer || data[0] > (byte)Kind.Cancel || data.Length < 9) return;
        if (!_inEstate || _session.IsSolo || _day.Day == 0 || BitConverter.ToInt32(data, 1) != _day.Day) return;
        var id = BitConverter.ToInt32(data, 5);
        switch ((Kind)data[0])
        {
            case Kind.Offer when data.Length > 9 && data.Length <= 9 + MaxNameBytes:
                var item = Encoding.UTF8.GetString(data, 9, data.Length - 9);
                if (_peers is { Accepted: true } || _lobby.Rules.Trading == TradeRule.Off || _lobby.Rules.SharedInventory || !Inventory.IsReady || !Inventory.CanMove(item)) { Answer(id, Reply.NotNow); return; }
                _peers = new Offer { Id = id, Item = item, Until = Time.realtimeSinceStartup + OfferSeconds };
                break;
            case Kind.Answer when data.Length == 10 && _own?.Id == id: OnAnswer((Reply)data[9]); break;
            case Kind.Cancel when _peers?.Id == id:
                Tell($"{_session.PeerName} took the offer back.");
                _peers = null;
                break;
            case Kind.Give when _peers is { Accepted: true } && _peers.Id == id:
                var name = _peers.Item;
                _peers = null;
                if (!Inventory.Add(name)) { _log.Warning($"Tausch: '{name}' ließ sich nicht hinzufügen."); return; }
                Tell($"You received the {name}.");
                _log.Msg($"Tausch: {name} erhalten.");
                _items.NotePickup();
                break;
        }
    }

    private void OnAnswer(Reply reply)
    {
        var offer = _own;
        _own = null;
        if (reply != Reply.Accepted)
        {
            Tell(reply switch
            {
                Reply.AlreadyHas => $"{_session.PeerName} already carries the {offer.Item}.",
                Reply.NotNow => $"{_session.PeerName} cannot take the {offer.Item} right now.",
                _ => $"{_session.PeerName} does not want the {offer.Item}.",
            });
            return;
        }
        // Seit dem Angebot kann der Gegenstand verbraucht worden sein.
        if (!Inventory.IsReady || !Inventory.Remove(offer.Item))
        {
            Send(Kind.Cancel, offer.Id);
            Tell($"You no longer have the {offer.Item}.");
            return;
        }
        Send(Kind.Give, offer.Id);
        Tell($"You gave the {offer.Item} to {_session.PeerName}.");
        _log.Msg($"Tausch: {offer.Item} abgegeben.");
        _items.NotePickup();
    }

    // ---- Anzeige

    /// <summary>In OnGUI im Anwesen aufrufen.</summary>
    public void Draw()
    {
        if (!_inEstate || _failed || !_session.IsLinked || Event.current.type != EventType.Repaint || RoomBuilder.IsDraftOpen || _map.IsOpen) return;
        var lines = new List<string>();
        if (_open)
        {
            lines.Add($"OFFER AN ITEM TO {_session.PeerName.ToUpperInvariant()}");
            if (_list.Count == 0) lines.Add("You carry nothing that can be traded.");
            for (var i = _page * PerPage; i < _list.Count && i < (_page + 1) * PerPage; i++) lines.Add($"[{i % PerPage + 1}]  {_list[i]}");
            if (_list.Count > PerPage) lines.Add($"[9]  More ({_page + 1}/{Pages})");
            lines.Add("[T]  Close");
        }
        else if (_peers != null)
        {
            lines.Add($"{_session.PeerName.ToUpperInvariant()} OFFERS YOU: {_peers.Item}");
            lines.Add(_peers.Accepted ? "Receiving ..." : "[Y]  Take it        [N]  No, thanks");
        }
        else if (Time.realtimeSinceStartup < _noticeUntil) lines.Add(_notice);
        else if (_own != null)
        {
            lines.Add($"You offer the {_own.Item} to {_session.PeerName}.");
            lines.Add("[N]  Take it back");
        }
        else if (_possible) lines.Add("[T]  Trade an item");
        if (lines.Count > 0) DrawPanel(lines);
    }

    private void DrawPanel(List<string> lines)
    {
        _style ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleLeft, wordWrap = false };
        _style.normal.textColor = Color.white;
        var unit = Screen.height / 100f;
        _style.fontSize = Mathf.RoundToInt(unit * 1.9f);
        var width = 0f;
        foreach (var line in lines) width = Mathf.Max(width, _style.CalcSize(new GUIContent(line)).x);
        float row = unit * 3f, gap = unit * 1.5f;
        var panel = new Rect((Screen.width - width) / 2f - gap, Screen.height * 0.9f - lines.Count * row - gap, width + gap * 2f, lines.Count * row + gap);
        var old = GUI.color;
        GUI.color = Line;
        GUI.DrawTexture(panel, Texture2D.whiteTexture);
        GUI.color = Paper;
        GUI.DrawTexture(new Rect(panel.x + 2f, panel.y + 2f, panel.width - 4f, panel.height - 4f), Texture2D.whiteTexture);
        GUI.color = Color.white;
        for (var i = 0; i < lines.Count; i++) GUI.Label(new Rect(panel.x + gap, panel.y + gap / 2f + i * row, width + gap, row), lines[i], _style);
        GUI.color = old;
    }

#if DEV
    public void LogState() => _log.Msg($"Tausch: Regel {_lobby.Rules.Trading}, möglich {_possible} '{_why}', offen {_open}, eigenes Angebot {_own?.Item}, fremdes {_peers?.Item}, Meldung '{_notice}', Inventar: {string.Join(", ", Inventory.Tradable())}");
#endif
}
