using System;
using System.IO;
using MelonLoader;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>Eine Karte der Raumauswahl: Raum-Objekt im Vorrat, Name des Bilds, Anzeigename und Preis.</summary>
internal readonly record struct DraftCard(string Room, string Picture, string Title, byte Gems);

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
    private readonly Texture[] _pictures = new Texture[DraftOffer.Count];
    private float _nextSend;
    private bool _inEstate;
    private GUIStyle _title, _text;

    public DraftView(SteamSession session, RoomSync rooms, DaySync day, MelonLogger.Instance log)
    {
        _session = session;
        _day = day;
        _rooms = rooms;
        _log = log;
        _session.GameMessageReceived += OnMessage;
        _session.LinkChanged += () => _sent = _shown = null;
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
                cards[i] = new DraftCard(Short(reader.ReadString()), Short(reader.ReadString()), Short(reader.ReadString()), reader.ReadByte());
            _shown = new DraftOffer(cards, hovered);
            _rooms.SetPeerOffer(_shown);
        }
        catch (Exception e) when (e is IOException or FormatException or ArgumentException)
        {
            _log.Warning("Unlesbare Raumauswahl verworfen.");
            return;
        }
        for (var i = 0; i < _pictures.Length; i++)
            if (old == null || old.Cards[i] != _shown.Cards[i]) _pictures[i] = RoomBuilder.FindPicture(_shown.Cards[i]);
    }

    private static string Short(string text) => text.Length <= MaxText ? text : text[..MaxText];

    /// <summary>In OnGUI im Anwesen aufrufen. Verdeckt nie die eigene Auswahl.</summary>
    public void Draw()
    {
        if (_shown == null || !_session.IsLinked || Event.current.type != EventType.Repaint || RoomBuilder.IsDraftOpen) return;
        _title ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, wordWrap = false };
        _text ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, wordWrap = false, clipping = TextClipping.Clip };
        _title.normal.textColor = _text.normal.textColor = Color.white;
        var unit = Screen.height / 100f;
        _title.fontSize = Mathf.RoundToInt(unit * 2f);
        _text.fontSize = Mathf.RoundToInt(unit * 1.6f);

        float card = unit * 17f, gap = unit * 1.5f, line = unit * 3f;
        var width = card * DraftOffer.Count + gap * (DraftOffer.Count + 1);
        var height = card + line * 3f + gap;
        var panel = new Rect(Screen.width - width - unit * 2f, unit * 2f, width, height);
        var old = GUI.color;
        Fill(panel, new Color(0f, 0f, 0f, 0.65f));
        GUI.color = Color.white;
        GUI.Label(new Rect(panel.x, panel.y, width, line), $"{_session.PeerName} is drafting", _title);
        for (var i = 0; i < DraftOffer.Count; i++)
        {
            var entry = _shown.Cards[i];
            var area = new Rect(panel.x + gap + i * (card + gap), panel.y + line, card, card);
            if (_shown.Hovered == i + 1) Fill(new Rect(area.x - gap / 3f, area.y - gap / 3f, card + gap / 1.5f, card + gap / 1.5f), new Color(1f, 0.85f, 0.35f, 0.9f));
            GUI.color = Color.white;
            if (_pictures[i] != null) GUI.DrawTexture(area, _pictures[i], ScaleMode.ScaleToFit);
            GUI.Label(new Rect(area.x, area.yMax + gap / 2f, card, line), entry.Title, _text);
            GUI.Label(new Rect(area.x, area.yMax + gap / 2f + line * 0.8f, card, line), entry.Gems switch { 0 => "free", 1 => "1 gem", _ => entry.Gems + " gems" }, _text);
        }
        GUI.color = old;
    }

    private static void Fill(Rect area, Color color)
    {
        GUI.color = color;
        GUI.DrawTexture(area, Texture2D.whiteTexture);
    }

#if DEV
    public void LogOffer() => _log.Msg(_shown == null ? "Auswahl des Mitspielers: keine"
        : $"Auswahl des Mitspielers: {string.Join(", ", _shown.Cards)}, Zeiger {_shown.Hovered}, Bilder {string.Join(", ", Array.ConvertAll(_pictures, p => p == null ? "fehlt" : p.name))}");
#endif
}
