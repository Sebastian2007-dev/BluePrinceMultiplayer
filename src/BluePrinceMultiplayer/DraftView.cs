using System;
using System.IO;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>Eine Karte der Raumauswahl: Raum-Objekt im Vorrat, Namen von Kartenbild und (schon gedrehtem) Bild auf dem Hausplan, Anzeigename und Preis.</summary>
internal readonly record struct DraftCard(string Room, string Picture, string Map, string Title, byte Gems);

/// <summary>Die offene Raumauswahl. Hovered: Karte unter dem Zeiger (1 bis 3) oder 0.</summary>
internal sealed class DraftOffer
{
    public const int Count = 3;

    public readonly DraftCard[] Cards;
    public readonly byte Hovered;

    public DraftOffer(DraftCard[] cards, byte hovered)
    {
        Cards = cards;
        Hovered = hovered;
    }

    public bool SameAs(DraftOffer other) => other != null && other.Hovered == Hovered && Cards.AsSpan().SequenceEqual(other.Cards);
}

/// <summary>Zuschauen: zeigt die drei Karten, zwischen denen die Mitspieler gerade wählen.</summary>
internal sealed class DraftView
{
    private const byte Kind = 40;
    private const float SendInterval = 0.1f;
    private const int MaxText = 80;

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly DaySync _day;
    private readonly RoomSync _rooms;
    private sealed class Peer
    {
        public DraftOffer Shown;
        public readonly Texture[] Maps = new Texture[DraftOffer.Count];
        public int Pointed; // zuletzt gezeigte Karte, 1 bis 3
        public float PointedAt;

        /// <summary>Karte, auf die er zeigt, 1 bis 3, sonst 0.</summary>
        public int Card => Shown == null ? 0 : Shown.Hovered != 0 ? Shown.Hovered : Pointed != 0 && Time.realtimeSinceStartup - PointedAt < PointedFor ? Pointed : 0;
    }

    private DraftOffer _sent;
    private readonly Peer[] _peers = new Peer[Net.Router.Slots]; // je Platz, null: wählt nicht
    private const float PointedFor = 0.6f; // überbrückt den Weg von einer Karte zur nächsten
    private float _nextSend;
    private bool _inEstate;

    /// <summary>Der eigene Spieler schaut nur noch zu, oben steht dann schon eine Tafel.</summary>
    public Func<bool> IsWatching { private get; set; }

    public DraftView(SteamSession session, RoomSync rooms, DaySync day, MelonLogger.Instance log)
    {
        _session = session;
        _day = day;
        _rooms = rooms;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        _session.Left += player => _peers[player.Slot] = null;
        rooms.PeerEntered += () => _sent = null; // kommt gleich noch einmal
    }

    /// <summary>Der Raum, auf dessen Karte dieser Mitspieler gerade zeigt, wie er auf dem Hausplan läge. Sonst null.</summary>
    public Texture PointedMap(int slot) => _peers[slot] is { Card: > 0 and var card } peer ? peer.Maps[card - 1] : null;

    /// <summary>Raum-Objekt dieser Karte, sonst null.</summary>
    public string PointedRoom(int slot) => _peers[slot] is { Card: > 0 and var card } peer ? peer.Shown.Cards[card - 1].Room : null;

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _sent = null;
        Array.Clear(_peers, 0, _peers.Length);
    }

    public void Update()
    {
        var now = Time.realtimeSinceStartup;
        if (!_inEstate || !_session.IsLinked || _day.Day == 0 || now < _nextSend) return;
        _nextSend = now + SendInterval;
        var offer = RoomBuilder.ReadOffer();
        if (offer == null ? _sent == null : offer.SameAs(_sent)) return;
        _sent = offer;
        _session.SendGameMessage(Encode(offer));
    }

    private byte[] Encode(DraftOffer offer)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(Kind);
        writer.Write(_day.Day);
        if (offer != null)
        {
            writer.Write(offer.Hovered);
            foreach (var card in offer.Cards)
            {
                writer.Write(card.Room);
                writer.Write(card.Picture);
                writer.Write(card.Map);
                writer.Write(card.Title);
                writer.Write(card.Gems);
            }
        }
        return stream.ToArray();
    }

    private void OnMessage(byte[] data)
    {
        if (data[0] != Kind || !_inEstate || data.Length < 5 || BitConverter.ToInt32(data, 1) != _day.Day) return;
        var slot = _session.Sender;
        if (data.Length == 5) { _peers[slot] = null; _rooms.SetPeerOffer(slot, null); return; }
        var old = _peers[slot]?.Shown;
        var peer = _peers[slot] ?? new Peer();
        try
        {
            using var reader = new BinaryReader(new MemoryStream(data, 5, data.Length - 5));
            var hovered = reader.ReadByte();
            var cards = new DraftCard[DraftOffer.Count];
            for (var i = 0; i < cards.Length; i++)
                cards[i] = new DraftCard(Short(reader.ReadString()), Short(reader.ReadString()), Short(reader.ReadString()), Short(reader.ReadString()), reader.ReadByte());
            if (hovered > DraftOffer.Count) hovered = 0;
            if (old != null && old.Hovered != 0) { peer.Pointed = old.Hovered; peer.PointedAt = Time.realtimeSinceStartup; }
            peer.Shown = new DraftOffer(cards, hovered);
            _peers[slot] = peer;
            _rooms.SetPeerOffer(slot, peer.Shown);
        }
        catch (Exception e) when (e is IOException or FormatException or ArgumentException)
        {
            _log.Unusual("Unlesbare Raumauswahl verworfen.");
            return;
        }
        for (var i = 0; i < peer.Maps.Length; i++)
            if (old == null || old.Cards[i] != peer.Shown.Cards[i])
                peer.Maps[i] = RoomBuilder.FindMap(peer.Shown.Cards[i]);
    }

    private static string Short(string text) => text.Length <= MaxText ? text : text[..MaxText];

    /// <summary>Je Mitspieler eine Zeile oben in der Mitte, neben den Vorräten des Spiels. Den Raum selbst zeigt der Hausplan.</summary>
    public void Draw()
    {
        if (!_session.IsLinked || RoomBuilder.IsDraftOpen) return;
        var top = Hud.Unit * (IsWatching?.Invoke() == true ? 14f : 4f);
        for (var slot = 0; slot < _peers.Length; slot++)
            if (_peers[slot] != null) top += Draw(_session.NameOf(slot), _peers[slot].Shown, top) + Hud.Unit * 0.5f;
    }

    private static float Draw(string name, DraftOffer offer, float top)
    {
        var room = offer.Hovered != 0 ? offer.Cards[offer.Hovered - 1].Title : "";
        float unit = Hud.Unit, size = 2.1f, gap = unit * 1.4f;
        var text = Hud.Plain($"{name} is drafting" + (room.Length > 0 ? ": " + room : " ..."));
        var measured = Hud.Measure(text, size);
        var panel = new Rect((Screen.width - measured.x) / 2f - gap, top, measured.x + gap * 2f, measured.y + gap * 1.4f);
        Hud.Panel(panel);
        Hud.Text(new Rect(panel.x + gap, panel.y + gap * 0.7f, measured.x + unit, measured.y), text, size, Hud.White);
        return panel.height;
    }

#if DEV
    public void LogOffer()
    {
        for (var slot = 0; slot < _peers.Length; slot++)
            _log.Detail(_peers[slot] is not { } peer ? $"Auswahl von Platz {slot}: keine"
                : $"Auswahl von Platz {slot}: {string.Join(", ", peer.Shown.Cards)}, Zeiger {peer.Shown.Hovered}, Plan {string.Join(", ", Array.ConvertAll(peer.Maps, p => p == null ? "fehlt" : p.name))}");
    }
#endif
}
