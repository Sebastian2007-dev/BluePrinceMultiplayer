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

/// <summary>Zuschauen: zeigt die drei Karten, zwischen denen der Mitspieler gerade wählt.</summary>
internal sealed class DraftView
{
    private const byte Kind = 40;
    private const float SendInterval = 0.1f;
    private const int MaxText = 80;

    private readonly MelonLogger.Instance _log;
    private readonly SteamSession _session;
    private readonly DaySync _day;
    private readonly RoomSync _rooms;
    private DraftOffer _sent, _shown;
    private readonly Texture[] _maps = new Texture[DraftOffer.Count];
    private int _pointed; // zuletzt gezeigte Karte, 1 bis 3
    private float _pointedAt;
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
        _session.LinkChanged += () => _sent = _shown = null;
    }

    /// <summary>Der Raum, auf dessen Karte der Mitspieler gerade zeigt, wie er auf dem Hausplan läge. Sonst null.</summary>
    public Texture PointedMap => Pointed(_maps);

    /// <summary>Raum-Objekt dieser Karte, sonst null.</summary>
    public string PointedRoom
    {
        get
        {
            if (_shown == null || !_session.IsLinked) return null;
            var card = _shown.Hovered != 0 ? _shown.Hovered : _pointed != 0 && Time.realtimeSinceStartup - _pointedAt < PointedFor ? _pointed : 0;
            return card == 0 ? null : _shown.Cards[card - 1].Room;
        }
    }

    private Texture Pointed(Texture[] textures)
    {
        if (_shown == null || !_session.IsLinked) return null;
        if (_shown.Hovered != 0) return textures[_shown.Hovered - 1];
        return _pointed != 0 && Time.realtimeSinceStartup - _pointedAt < PointedFor ? textures[_pointed - 1] : null;
    }

    public void SceneLoaded(bool inEstate)
    {
        _inEstate = inEstate;
        _sent = _shown = null;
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
        if (data.Length == 5) { _shown = null; _rooms.SetPeerOffer(null); return; }
        var old = _shown;
        try
        {
            using var reader = new BinaryReader(new MemoryStream(data, 5, data.Length - 5));
            var hovered = reader.ReadByte();
            var cards = new DraftCard[DraftOffer.Count];
            for (var i = 0; i < cards.Length; i++)
                cards[i] = new DraftCard(Short(reader.ReadString()), Short(reader.ReadString()), Short(reader.ReadString()), Short(reader.ReadString()), reader.ReadByte());
            if (hovered > DraftOffer.Count) hovered = 0;
            if (old == null) _pointed = 0;
            if (old != null && old.Hovered != 0) { _pointed = old.Hovered; _pointedAt = Time.realtimeSinceStartup; }
            _shown = new DraftOffer(cards, hovered);
            _rooms.SetPeerOffer(_shown);
        }
        catch (Exception e) when (e is IOException or FormatException or ArgumentException)
        {
            _log.Unusual("Unlesbare Raumauswahl verworfen.");
            return;
        }
        for (var i = 0; i < _maps.Length; i++)
            if (old == null || old.Cards[i] != _shown.Cards[i])
                _maps[i] = RoomBuilder.FindMap(_shown.Cards[i]);
    }

    private static string Short(string text) => text.Length <= MaxText ? text : text[..MaxText];

    /// <summary>Eine Zeile oben in der Mitte, neben den Vorräten des Spiels. Den Raum selbst zeigt der Hausplan.</summary>
    public void Draw()
    {
        if (_shown == null || !_session.IsLinked || RoomBuilder.IsDraftOpen) return;
        var room = _shown.Hovered != 0 ? _shown.Cards[_shown.Hovered - 1].Title : "";
        float unit = Hud.Unit, size = 2.1f, gap = unit * 1.4f;
        var text = Hud.Plain($"{_session.PeerName} is drafting" + (room.Length > 0 ? ": " + room : " ..."));
        var measured = Hud.Measure(text, size);
        var panel = new Rect((Screen.width - measured.x) / 2f - gap, unit * (IsWatching?.Invoke() == true ? 14f : 4f), measured.x + gap * 2f, measured.y + gap * 1.4f);
        Hud.Panel(panel);
        Hud.Text(new Rect(panel.x + gap, panel.y + gap * 0.7f, measured.x + unit, measured.y), text, size, Hud.White);
    }

#if DEV
    public void LogOffer() => _log.Detail(_shown == null ? "Auswahl des Mitspielers: keine"
        : $"Auswahl des Mitspielers: {string.Join(", ", _shown.Cards)}, Zeiger {_shown.Hovered}, Plan {string.Join(", ", Array.ConvertAll(_maps, p => p == null ? "fehlt" : p.name))}");
#endif
}
