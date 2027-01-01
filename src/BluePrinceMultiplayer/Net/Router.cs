using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace BluePrinceMultiplayer.Net;

/// <summary>Spuren einer Verbindung. Eine frühere Spur hat immer Vorrang.</summary>
internal enum Lane { Live = 0, Game = 1, Bulk = 2 }

internal enum Msg : byte { Ping = 1, Pong = 2, Done = 3, Pose = 4, Game = 5, Voice = 6, Roster = 7 }

/// <summary>Die Verbindungen selbst. Dahinter steckt Steam oder beim Prüfen ein nachgestelltes Netz.</summary>
internal interface ITransport : IDisposable
{
    void Add(uint connection);
    /// <summary>Falsch: Die Warteschlange der Verbindung ist voll, später noch einmal versuchen.</summary>
    bool Send(uint connection, byte[] data, Lane lane, bool reliable);
    /// <summary>Ruft für jede angekommene Nachricht auf und gibt ihre Zahl zurück.</summary>
    int Receive(Action<uint, byte[]> take);
    /// <summary>So viele zuverlässige Bytes sind noch unterwegs.</summary>
    int Pending(uint connection);
}

/// <summary>Nachricht für das Spiel. At: Ankunft in Sekunden von <see cref="Router.Now"/>.</summary>
internal readonly record struct Incoming(Msg Type, int From, int To, uint Connection, byte[] Data, double At);

/// <summary>
/// Bringt Nachrichten zwischen bis zu vier Spielern ans Ziel. Alle sind nur mit dem Host verbunden, er reicht weiter.
/// Das läuft in einem eigenen Thread: Lädt oder ruckelt ein Spiel, kommen Stimme und Nachrichten bei den anderen trotzdem an.
/// Kopf jeder Nachricht: Art, Platz des Absenders, Platz des Empfängers.
/// </summary>
internal sealed class Router : IDisposable
{
    public const int Slots = 4, Head = 3;
    public const byte All = 255;
    public const int MaxGame = 32 * 1024, MaxVoice = 400;
    private const int RestMilliseconds = 4;
    private const int BulkAhead = 192 * 1024; // so viel vom Spielstand darf unterwegs sein, sonst wartet alles andere dahinter
    private const int MaxVoicePerSecond = 120;
    private const int MaxWaitingPoses = 40;   // je Spieler; nach einer Ladepause zählt nur das Neueste
    private const int MaxWaitingMessages = 20000;

    private sealed class Port
    {
        public uint Connection;
        public bool Linked, Listens;
        public readonly Queue<byte[]> Game = new(), Bulk = new();
        public int VoiceCount;
        public long VoiceSecond;
    }

    private readonly ITransport _transport;
    private readonly bool _isHost;
    private readonly Port[] _ports = new Port[Slots]; // beim Gast nur Platz 0
    private readonly Dictionary<uint, int> _open = new(); // Verbindung -> Platz
    private readonly ConcurrentQueue<Incoming> _inbox = new();
    private readonly int[] _poses = new int[Slots];
    private readonly object _lock = new();
    private readonly Thread _thread;
    private volatile bool _run = true;

    /// <summary>Ein Stück Stimme. Kommt aus dem Netz-Thread.</summary>
    public Action<int, byte[]> VoiceReceived;
    /// <summary>Der Thread ist daran gescheitert.</summary>
    public volatile Exception Error;
    public int OwnSlot { get; set; }
    public static double Now => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;

    public Router(ITransport transport, bool isHost)
    {
        _transport = transport;
        _isHost = isHost;
        _thread = new Thread(Loop) { IsBackground = true, Name = "BPMP Netz", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    private void Loop()
    {
        using var rest = new ShortRest();
        try
        {
            while (_run)
            {
                int count;
                lock (_lock)
                {
                    if (!_run) return;
                    count = _transport.Receive(Take);
                    foreach (var port in _ports) if (port != null) Flush(port);
                }
                if (count == 0) rest.Wait(RestMilliseconds);
            }
        }
        catch (Exception e) { Error = e; }
    }

    // ---- Verbindungen

    /// <summary>Beim Host der Platz des Gasts, beim Gast 0.</summary>
    public void Open(int slot, uint connection)
    {
        lock (_lock)
        {
            _ports[slot] = new Port { Connection = connection };
            _open[connection] = slot;
            _transport.Add(connection);
        }
    }

    /// <summary>Ab jetzt nimmt dieser Platz am Spiel teil.</summary>
    public void Link(int slot)
    {
        lock (_lock) if (_ports[slot] is { } port) port.Linked = true;
    }

    public void Close(int slot)
    {
        lock (_lock)
        {
            if (_ports[slot] is not { } port) return;
            _open.Remove(port.Connection);
            _ports[slot] = null;
        }
    }

    /// <summary>Nur wer mithört, bekommt Stimmen weitergereicht.</summary>
    public void SetListens(int slot, bool listens)
    {
        lock (_lock) if (_ports[slot] is { } port) port.Listens = listens;
    }

    // ---- Senden, aus jedem Thread

    public static byte[] Pack(Msg type, int from, int to, ReadOnlySpan<byte> payload)
    {
        var data = new byte[payload.Length + Head];
        data[0] = (byte)type;
        data[1] = (byte)from;
        data[2] = (byte)to;
        payload.CopyTo(new Span<byte>(data, Head, payload.Length));
        return data;
    }

    /// <summary>An einen Platz oder <see cref="All"/>.</summary>
    public void Send(Msg type, int to, ReadOnlySpan<byte> payload, Lane lane, bool reliable)
    {
        var data = Pack(type, OwnSlot, to, payload);
        lock (_lock)
        {
            if (!_run) return;
            if (!_isHost) Put(_ports[0], data, lane, reliable);
            else if (to != All) { if (to < Slots) Put(_ports[to], data, lane, reliable); }
            else Spread(data, -1, type, lane, reliable);
        }
    }

    private void Spread(byte[] data, int except, Msg type, Lane lane, bool reliable)
    {
        for (var slot = 0; slot < Slots; slot++)
            if (slot != except && _ports[slot] is { Linked: true } port && (type != Msg.Voice || port.Listens)) Put(port, data, lane, reliable);
    }

    private void Put(Port port, byte[] data, Lane lane, bool reliable)
    {
        if (port == null) return;
        if (!reliable) { _transport.Send(port.Connection, data, lane, false); return; }
        var queue = lane == Lane.Bulk ? port.Bulk : port.Game;
        // Die Reihenfolge einer Spur bleibt erhalten, auch wenn Steam gerade nichts annimmt
        if (lane == Lane.Bulk || queue.Count > 0 || !_transport.Send(port.Connection, data, lane, true)) queue.Enqueue(data);
    }

    private void Flush(Port port)
    {
        while (port.Game.Count > 0 && _transport.Send(port.Connection, port.Game.Peek(), Lane.Game, true)) port.Game.Dequeue();
        while (port.Bulk.Count > 0 && _transport.Pending(port.Connection) < BulkAhead && _transport.Send(port.Connection, port.Bulk.Peek(), Lane.Bulk, true)) port.Bulk.Dequeue();
    }

    // ---- Empfangen, im Netz-Thread

    private void Take(uint connection, byte[] data)
    {
        if (data.Length < Head || !_open.TryGetValue(connection, out var slot) || _ports[slot] is not { } port) return;
        var type = (Msg)data[0];
        if (data.Length - Head > (type == Msg.Voice ? MaxVoice : MaxGame)) return;
        var now = Now;
        int from = data[1], to = data[2];
        if (_isHost)
        {
            // Wer es geschickt hat, bestimmt die Verbindung und nicht die Nachricht
            from = slot;
            data[1] = (byte)slot;
            if (type == Msg.Ping)
            {
                data[0] = (byte)Msg.Pong;
                _transport.Send(connection, data, Lane.Game, data.Length > Head && data[Head] != 0);
                _inbox.Enqueue(new Incoming(Msg.Ping, slot, 0, connection, null, now));
                return;
            }
            if (type == Msg.Done) { Keep(type, from, connection, data, now); return; }
            if (type is not (Msg.Pose or Msg.Game or Msg.Voice) || !port.Linked) return;
            if (type == Msg.Voice && !MayTalk(port)) return;
            var lane = type == Msg.Game ? Lane.Game : Lane.Live;
            if (to == All) Spread(data, slot, type, lane, type == Msg.Game);
            else if (to != OwnSlot)
            {
                if (to < Slots && to != slot && _ports[to] is { Linked: true } target) Put(target, data, lane, type == Msg.Game);
                return;
            }
        }
        else if (from >= Slots || type is Msg.Ping or Msg.Done) return;

        if (type == Msg.Voice) VoiceReceived?.Invoke(from, data[Head..]);
        else if (type != Msg.Pose) Keep(type, from, connection, data, now);
        else if (Interlocked.Increment(ref _poses[from]) <= MaxWaitingPoses) Keep(type, from, connection, data, now);
        else Interlocked.Decrement(ref _poses[from]);
    }

    private void Keep(Msg type, int from, uint connection, byte[] data, double now)
    {
        if (_inbox.Count > MaxWaitingMessages) throw new InvalidOperationException("Too many waiting messages.");
        _inbox.Enqueue(new Incoming(type, from, data[2], connection, data[Head..], now));
    }

    private static bool MayTalk(Port port)
    {
        var second = Environment.TickCount64 / 1000;
        if (port.VoiceSecond != second) { port.VoiceSecond = second; port.VoiceCount = 0; }
        return ++port.VoiceCount <= MaxVoicePerSecond;
    }

    /// <summary>Die nächste Nachricht für das Spiel, in der Reihenfolge ihrer Ankunft.</summary>
    public bool TryTake(out Incoming message)
    {
        if (!_inbox.TryDequeue(out message)) return false;
        if (message.Type == Msg.Pose) Interlocked.Decrement(ref _poses[message.From]);
        return true;
    }

    public void Dispose()
    {
        _run = false;
        _thread.Join(1000);
        lock (_lock)
        {
            Array.Clear(_ports, 0, Slots);
            _open.Clear();
            _transport.Dispose();
        }
    }
}
