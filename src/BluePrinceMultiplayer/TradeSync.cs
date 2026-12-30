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

    private const int HandCursor = 5, NormalCursor = 2;
    private const float OfferSeconds = 60f;
    private const float AnswerSeconds = 10f;
    private const float CheckInterval = 0.25f;
    private const int MaxNameBytes = 80;
    private const string CoatCheck = "Coat Check", Workshop = "Workshop";

    private enum Kind : byte { Offer = 80, Answer = 81, Give = 82, Cancel = 83 }
    private enum Page { Items, Answer, Own }
    private enum Reply : byte { Declined = 0, Accepted = 1, AlreadyHas = 2, NotNow = 3 }

    private sealed class Offer { public int Id; public string Item; public float Until; public bool Accepted; }

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly DaySync _day;
    private readonly LobbySync _lobby;
    private readonly PlayerSync _players;
    private readonly MapMarkers _map;
    private readonly ItemSync _items;
    private readonly Chat _chat;
    private readonly TradeTicket _ticket = new();

    private bool _inEstate, _possible, _hover, _failed;
    private string _why = ""; // Grund, warum gerade nicht getauscht werden kann
    private List<string> _list = new();
    private Page _page;
    private int _lastId;
    private Offer _own, _peers, _shownOffer;
    private float _nextCheck;

    public TradeSync(SteamSession session, DaySync day, LobbySync lobby, PlayerSync players, MapMarkers map, ItemSync items, Chat chat, MelonLogger.Instance log)
    {
        _session = session;
        _day = day;
        _lobby = lobby;
        _players = players;
        _map = map;
        _items = items;
        _chat = chat;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        _session.LinkChanged += Reset;
    }

    /// <summary>Der Zettel zum Tauschen ist offen.</summary>
    public bool IsOpen => _ticket.IsOpen;

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _failed = false;
        Inventory.Forget();
        _ticket.Forget();
        Reset();
    }

    private void Reset()
    {
        _own = _peers = null;
        _ticket.Close();
        _possible = _hover = false;
        _why = "";
        _nextCheck = 0f;
    }

    /// <param name="blocked">Es wird gerade getippt.</param>
    public void Update(bool blocked)
    {
        if (!_inEstate || _failed) return;
        try
        {
            var now = Time.realtimeSinceStartup;
            if (now >= _nextCheck)
            {
                _nextCheck = now + CheckInterval;
                _possible = IsPossible(out _why);
            }
            if (_own != null && now > _own.Until) { Send(Kind.Cancel, _own.Id); _own = null; Tell($"{_session.PeerName} did not answer your offer."); }
            if (_peers != null && now > _peers.Until) _peers = null;
            if (_lobby.Rules.SharedInventory) _own = _peers = null; // alles gehört schon beiden
            HandleTicket();
            HandleClick(blocked);
        }
        catch (Exception e)
        {
            _failed = true; // sonst eine Fehlermeldung pro Bild
            _log.Fault($"Tauschen abgeschaltet: {e}");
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

    /// <summary>Wie bei allem im Spiel: ansehen, der Zeiger wird zur Hand, anklicken.</summary>
    private void HandleClick(bool blocked)
    {
        var hover = !blocked && !_ticket.IsOpen && (_possible || _why.Length > 0) && _players.LooksAtPeer(Reach);
        if (hover) TradeTicket.SetCursor(HandCursor);
        else if (_hover && !_ticket.IsOpen && TradeTicket.Cursor == HandCursor) TradeTicket.SetCursor(NormalCursor);
        _hover = hover;
        if (hover && GameInput.Clicked && Time.frameCount > _ticket.ClosedAt + 1) Use(); // nicht mit dem Klick, der den Zettel schloss
    }

    private void Use()
    {
        if (!_possible) { _chat.Add(_why); return; }
        var peer = _session.PeerName.ToUpperInvariant();
        if (_peers is { Accepted: false })
        {
            var item = _peers.Item;
            Show(Page.Answer, peer, "OFFERS YOU", item, "ONCE YOU TAKE IT, IT IS YOURS.", new TicketLine("TAKE IT", item), new TicketLine("NO THANKS", item));
        }
        else if (_own != null)
            Show(Page.Own, "YOU ARE OFFERING", _own.Item, "FOR " + peer, "WAITING FOR AN ANSWER.", new TicketLine("KEEP OFFERING", _own.Item), new TicketLine("TAKE IT BACK", _own.Item));
        else
        {
            _list = Inventory.Tradable();
            if (_list.Count == 0) { _chat.Add("You carry nothing that can be traded."); return; }
            Show(Page.Items, "SELECT AN  ITEM", "TO OFFER", "FOR " + peer, "IT IS HANDED OVER ONCE\nTHE OFFER IS ACCEPTED.", _list.ConvertAll(name => new TicketLine(name, name)).ToArray());
        }
    }

    private void Show(Page page, string small, string big, string name, string print, params TicketLine[] lines)
    {
        if (!_ticket.Open(small, big, name, print, lines)) return;
        _page = page;
        _shownOffer = page == Page.Answer ? _peers : _own;
    }

    private void HandleTicket()
    {
        if (!_ticket.IsOpen) return;
        var choice = _ticket.Update();
        // Das Angebot auf dem Zettel gibt es nicht mehr, oder der andere ist gegangen.
        var stale = _page == Page.Answer && _peers != _shownOffer || _page == Page.Own && _own != _shownOffer;
        if (!stale && _players.Distance is { } distance && distance < Reach * 1.5f && !RoomBuilder.IsDraftOpen && _session.IsLinked && choice == TradeTicket.Nothing) return;
        _ticket.Close();
        if (!stale && choice >= 0) Choose(choice);
    }

    private void Choose(int line)
    {
        switch (_page)
        {
            case Page.Items when line < _list.Count: MakeOffer(_list[line]); break;
            case Page.Answer when line == 0: Accept(); break;
            case Page.Answer:
                Answer(_peers.Id, Reply.Declined);
                _peers = null;
                break;
            case Page.Own when line == 1:
                Send(Kind.Cancel, _own.Id);
                _own = null;
                break;
        }
    }

    private void MakeOffer(string item)
    {
        if (_own != null) Send(Kind.Cancel, _own.Id);
        _own = new Offer { Id = ++_lastId, Item = item, Until = Time.realtimeSinceStartup + OfferSeconds };
        Send(Kind.Offer, _own.Id, Encoding.UTF8.GetBytes(item));
        Tell($"You offer {_session.PeerName}: {Nice(item)}.");
    }

    private void Accept()
    {
        if (!IsPossible(out var why)) { Tell(why.Length > 0 ? why : $"You are too far away from {_session.PeerName}."); return; }
        if (Inventory.Has(_peers.Item))
        {
            Answer(_peers.Id, Reply.AlreadyHas);
            Tell($"You already carry this: {Nice(_peers.Item)}.");
            _peers = null;
            return;
        }
        _peers.Accepted = true;
        _peers.Until = Time.realtimeSinceStartup + AnswerSeconds;
        Answer(_peers.Id, Reply.Accepted);
    }

    private void Tell(string text) => _chat.Add(text);

    /// <summary>Das Spiel schreibt Gegenstände groß. Im Satz liest sich "Metal Detector" besser.</summary>
    private static string Nice(string item) => System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(item.ToLowerInvariant());

    /// <summary>Steht unter dem Namen des Mitspielers.</summary>
    public string Note => !_inEstate || !_possible ? ""
        : _peers is { Accepted: false } ? $"offers you: {Nice(_peers.Item)}"
        : !_hover ? "" : _own != null ? $"your offer: {Nice(_own.Item)}" : "Trade";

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
                Tell($"{_session.PeerName} offers you: {Nice(item)}. Click on them to answer.");
                break;
            case Kind.Answer when data.Length == 10 && _own?.Id == id: OnAnswer((Reply)data[9]); break;
            case Kind.Cancel when _peers?.Id == id:
                Tell($"{_session.PeerName} took the offer back.");
                _peers = null;
                break;
            case Kind.Give when _peers is { Accepted: true } && _peers.Id == id:
                var name = _peers.Item;
                _peers = null;
                if (!Inventory.Add(name)) { _log.Unusual($"Tausch: '{name}' ließ sich nicht hinzufügen."); return; }
                Tell($"{_session.PeerName} gave you: {Nice(name)}.");
                _log.Detail($"Tausch: {name} erhalten.");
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
                Reply.AlreadyHas => $"{_session.PeerName} already carries this: {Nice(offer.Item)}.",
                Reply.NotNow => $"{_session.PeerName} cannot take this right now: {Nice(offer.Item)}.",
                _ => $"{_session.PeerName} does not want this: {Nice(offer.Item)}.",
            });
            return;
        }
        // Seit dem Angebot kann der Gegenstand verbraucht worden sein.
        if (!Inventory.IsReady || !Inventory.Remove(offer.Item))
        {
            Send(Kind.Cancel, offer.Id);
            Tell($"You no longer have this: {Nice(offer.Item)}.");
            return;
        }
        Send(Kind.Give, offer.Id);
        Tell($"You gave {_session.PeerName}: {Nice(offer.Item)}.");
        _log.Detail($"Tausch: {offer.Item} abgegeben.");
        _items.NotePickup();
    }

#if DEV
    /// <summary>Wie ein Klick auf den Mitspieler (-1) oder auf eine Zeile des Zettels.</summary>
    public void Press(int line)
    {
        if (line < 0) Use();
        else { _ticket.Close(); Choose(line); }
    }

    public void Point(int line) => _ticket.Choose(line);

    public void LogState() => _log.Detail($"Tausch: Regel {_lobby.Rules.Trading}, möglich {_possible} '{_why}', offen {_ticket.IsOpen}, Hand {_hover}, eigenes Angebot {_own?.Item}, fremdes {_peers?.Item}, Inventar: {string.Join(", ", Inventory.Tradable())}");
#endif
}
