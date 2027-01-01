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
    public const float Reach = 4f; // so nah müssen die beiden beieinander stehen

    private const int HandCursor = 5, NormalCursor = 2;
    private const float OfferSeconds = 60f;
    private const float AnswerSeconds = 10f;
    private const float CheckInterval = 0.25f;
    private const int MaxNameBytes = 80;
    private const string CoatCheck = "Coat Check", Workshop = "Workshop";

    private enum Kind : byte { Offer = 80, Answer = 81, Give = 82, Cancel = 83 }
    private enum Page { Items, Answer, Own }
    private enum Reply : byte { Declined = 0, Accepted = 1, AlreadyHas = 2, NotNow = 3 }

    private sealed class Offer { public int Id, With; public string Item; public float Until; public bool Accepted; }

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly DaySync _day;
    private readonly LobbySync _lobby;
    private readonly PlayerSync _players;
    private readonly MapMarkers _map;
    private readonly ItemSync _items;
    private readonly Chat _chat;
    private readonly TradeTicket _ticket = new();

    private bool _inEstate, _failed;
    private readonly bool[] _possible = new bool[Net.Router.Slots]; // je Platz
    private readonly string[] _why = new string[Net.Router.Slots]; // Grund, warum gerade nicht getauscht werden kann
    private int _hover = -1, _partner; // Platz unter dem Zeiger; mit wem der Zettel zu tun hat
    private List<string> _list = new();
    private Page _page;
    private int _lastId;
    private Offer _own, _shownOffer;
    private readonly Offer[] _peers = new Offer[Net.Router.Slots]; // Angebote an mich, nach Absender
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
        _session.Joined += Forget;
        _session.Left += player => Forget(player.Slot);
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
        for (var slot = 0; slot < _peers.Length; slot++) Forget(slot);
        _own = null;
        _ticket.Close();
        _hover = -1;
    }

    private void Forget(int slot)
    {
        if (_own?.With == slot) _own = null;
        if (_partner == slot) _ticket.Close();
        _peers[slot] = null;
        _possible[slot] = false;
        _why[slot] = "";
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
                for (var slot = 0; slot < _possible.Length; slot++) _possible[slot] = IsPossible(slot, out _why[slot]);
            }
            if (_own != null && now > _own.Until) { Send(_own.With, Kind.Cancel, _own.Id); Tell($"{_session.NameOf(_own.With)} did not answer your offer."); _own = null; }
            if (_lobby.Rules.SharedInventory) _own = null; // alles gehört schon allen
            for (var slot = 0; slot < _peers.Length; slot++)
                if (_peers[slot] != null && (now > _peers[slot].Until || _lobby.Rules.SharedInventory)) _peers[slot] = null;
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

    private bool IsPossible(int slot, out string why)
    {
        why = "";
        var trading = _lobby.Rules.Trading;
        if (trading == TradeRule.Off || _lobby.Rules.SharedInventory || !_session.IsLinked || _day.Day == 0 || !RoomBuilder.IsDayRunning || RoomBuilder.IsDraftOpen || _map.IsOpen) return false;
        if (_players.DistanceTo(slot) is not { } distance || distance > Reach) return false;
        if (!Inventory.IsReady) return false;
        if (IsRightRoom(trading, _players.OwnPosition) && IsRightRoom(trading, _players.PoseOf(slot).Value.Position)) return true;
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
        var hover = blocked || _ticket.IsOpen || !Array.Exists(_possible, possible => possible) && !Array.Exists(_why, why => why.Length > 0) ? -1 : _players.LooksAt(Reach);
        if (hover >= 0 && !_possible[hover] && _why[hover].Length == 0) hover = -1;
        if (hover >= 0) TradeTicket.SetCursor(HandCursor);
        else if (_hover >= 0 && !_ticket.IsOpen && TradeTicket.Cursor == HandCursor) TradeTicket.SetCursor(NormalCursor);
        _hover = hover;
        if (hover >= 0 && GameInput.Clicked && Time.frameCount > _ticket.ClosedAt + 1) Use(hover); // nicht mit dem Klick, der den Zettel schloss
    }

    private void Use(int slot)
    {
        if (!_possible[slot]) { _chat.Add(_why[slot]); return; }
        _partner = slot;
        var peer = _session.NameOf(slot).ToUpperInvariant();
        if (_peers[slot] is { Accepted: false } offer)
        {
            var item = offer.Item;
            Show(Page.Answer, peer, "OFFERS YOU", item, "ONCE YOU TAKE IT, IT IS YOURS.", new TicketLine("TAKE IT", item), new TicketLine("NO THANKS", item));
        }
        else if (_own != null)
            Show(Page.Own, "YOU ARE OFFERING", _own.Item, "FOR " + _session.NameOf(_own.With).ToUpperInvariant(), "WAITING FOR AN ANSWER.", new TicketLine("KEEP OFFERING", _own.Item), new TicketLine("TAKE IT BACK", _own.Item));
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
        _shownOffer = page == Page.Answer ? _peers[_partner] : _own;
    }

    private void HandleTicket()
    {
        if (!_ticket.IsOpen) return;
        var choice = _ticket.Update();
        // Das Angebot auf dem Zettel gibt es nicht mehr, oder der andere ist gegangen.
        var stale = _page == Page.Answer && _peers[_partner] != _shownOffer || _page == Page.Own && _own != _shownOffer;
        if (!stale && _players.DistanceTo(_partner) is { } distance && distance < Reach * 1.5f && !RoomBuilder.IsDraftOpen && _session.IsLinked && choice == TradeTicket.Nothing) return;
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
                Answer(_partner, _peers[_partner].Id, Reply.Declined);
                _peers[_partner] = null;
                break;
            case Page.Own when line == 1:
                Send(_own.With, Kind.Cancel, _own.Id);
                _own = null;
                break;
        }
    }

    private void MakeOffer(string item)
    {
        if (_own != null) Send(_own.With, Kind.Cancel, _own.Id);
        _own = new Offer { Id = ++_lastId, With = _partner, Item = item, Until = Time.realtimeSinceStartup + OfferSeconds };
        Send(_partner, Kind.Offer, _own.Id, Encoding.UTF8.GetBytes(item));
        Tell($"You offer {_session.NameOf(_partner)}: {Nice(item)}.");
    }

    private void Accept()
    {
        if (!IsPossible(_partner, out var why)) { Tell(why.Length > 0 ? why : $"You are too far away from {_session.NameOf(_partner)}."); return; }
        var offer = _peers[_partner];
        if (Inventory.Has(offer.Item))
        {
            Answer(_partner, offer.Id, Reply.AlreadyHas);
            Tell($"You already carry this: {Nice(offer.Item)}.");
            _peers[_partner] = null;
            return;
        }
        offer.Accepted = true;
        offer.Until = Time.realtimeSinceStartup + AnswerSeconds;
        Answer(_partner, offer.Id, Reply.Accepted);
    }

    private void Tell(string text) => _chat.Add(text);

    /// <summary>Das Spiel schreibt Gegenstände groß. Im Satz liest sich "Metal Detector" besser.</summary>
    private static string Nice(string item) => System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(item.ToLowerInvariant());

    /// <summary>Steht unter dem Namen dieses Mitspielers.</summary>
    public string Note(int slot) => !_inEstate || !_possible[slot] ? ""
        : _peers[slot] is { Accepted: false } offer ? $"offers you: {Nice(offer.Item)}"
        : _hover != slot ? "" : _own?.With == slot ? $"your offer: {Nice(_own.Item)}" : "Trade";

    // ---- Übertragung

    private void Answer(int slot, int id, Reply reply) => Send(slot, Kind.Answer, id, new[] { (byte)reply });

    private void Send(int slot, Kind kind, int id, byte[] rest = null)
    {
        var message = new byte[9 + (rest?.Length ?? 0)];
        message[0] = (byte)kind;
        BitConverter.TryWriteBytes(new Span<byte>(message, 1, 4), _day.Day);
        BitConverter.TryWriteBytes(new Span<byte>(message, 5, 4), id);
        rest?.CopyTo(message, 9);
        _session.SendTo(slot, message);
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] < (byte)Kind.Offer || data[0] > (byte)Kind.Cancel || data.Length < 9) return;
        if (!_inEstate || _session.IsSolo || _day.Day == 0 || BitConverter.ToInt32(data, 1) != _day.Day) return;
        var id = BitConverter.ToInt32(data, 5);
        var from = _session.Sender;
        switch ((Kind)data[0])
        {
            case Kind.Offer when data.Length > 9 && data.Length <= 9 + MaxNameBytes:
                var item = Encoding.UTF8.GetString(data, 9, data.Length - 9);
                if (_peers[from] is { Accepted: true } || _lobby.Rules.Trading == TradeRule.Off || _lobby.Rules.SharedInventory || !Inventory.IsReady || !Inventory.CanMove(item)) { Answer(from, id, Reply.NotNow); return; }
                _peers[from] = new Offer { Id = id, With = from, Item = item, Until = Time.realtimeSinceStartup + OfferSeconds };
                Tell($"{_session.SenderName} offers you: {Nice(item)}. Click on them to answer.");
                break;
            case Kind.Answer when data.Length == 10 && _own?.Id == id && _own.With == from: OnAnswer((Reply)data[9]); break;
            case Kind.Cancel when _peers[from]?.Id == id:
                Tell($"{_session.SenderName} took the offer back.");
                _peers[from] = null;
                break;
            case Kind.Give when _peers[from] is { Accepted: true } given && given.Id == id:
                var name = given.Item;
                _peers[from] = null;
                if (!Inventory.Add(name)) { _log.Unusual($"Tausch: '{name}' ließ sich nicht hinzufügen."); return; }
                Tell($"{_session.SenderName} gave you: {Nice(name)}.");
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
                Reply.AlreadyHas => $"{_session.SenderName} already carries this: {Nice(offer.Item)}.",
                Reply.NotNow => $"{_session.SenderName} cannot take this right now: {Nice(offer.Item)}.",
                _ => $"{_session.SenderName} does not want this: {Nice(offer.Item)}.",
            });
            return;
        }
        // Seit dem Angebot kann der Gegenstand verbraucht worden sein.
        if (!Inventory.IsReady || !Inventory.Remove(offer.Item))
        {
            Send(offer.With, Kind.Cancel, offer.Id);
            Tell($"You no longer have this: {Nice(offer.Item)}.");
            return;
        }
        Send(offer.With, Kind.Give, offer.Id);
        Tell($"You gave {_session.SenderName}: {Nice(offer.Item)}.");
        _log.Detail($"Tausch: {offer.Item} abgegeben.");
        _items.NotePickup();
    }

#if DEV
    /// <summary>Wie ein Klick auf den ersten Mitspieler (-1), den zweiten (-2) oder auf eine Zeile des Zettels.</summary>
    public void Press(int line)
    {
        if (line < 0) Use(_session.Others[Math.Min(-1 - line, _session.Others.Count - 1)].Slot);
        else { _ticket.Close(); Choose(line); }
    }

    public void Point(int line) => _ticket.Choose(line);

    public void LogState() => _log.Detail($"Tausch: Regel {_lobby.Rules.Trading}, möglich {string.Join("/", _possible)} '{string.Join("/", _why)}', offen {_ticket.IsOpen}, Hand {_hover}, eigenes Angebot {_own?.Item} an {_own?.With}, fremde {string.Join("/", Array.ConvertAll(_peers, offer => offer?.Item))}, Inventar: {string.Join(", ", Inventory.Tradable())}");
#endif
}
