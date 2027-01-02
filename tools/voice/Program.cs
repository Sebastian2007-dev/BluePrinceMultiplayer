using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using BluePrinceMultiplayer.Net;
using BluePrinceMultiplayer.Voice;

// Prüft die Stimme ohne Spiel. Es kommt nie Ton aus den Lautsprechern, und vom Mikrofon bleiben nur Zahlen.
const int Rate = AudioDevice.Rate, Block = VoiceProcessor.Block, Frame = VoicePacket.Frame;
var failed = 0;
var what = args.Length > 1 ? args[1] : "alles";
float[] a = Load("a"), b = Load("b");
Console.WriteLine($"Sprache: {a.Length / (float)Rate:0.0} s und {b.Length / (float)Rate:0.0} s, Pegel {Db(Rms(a)):0} und {Db(Rms(b)):0} dB");
if (what is "alles" or "kette") { Chain(); Detector(); Louder(); }
if (what is "alles" or "netz") { Routes(); Crowded(); Frozen(); }
if (what is "alles" or "echo") { Echo(); Noise(); }
if (what is "alles" or "raum") { Space(); Load_(); }
if (what is "alles" or "geraete") Devices();
Console.WriteLine(failed == 0 ? "ALLES IN ORDNUNG" : $"{failed} FEHLER");
return failed;

float[] Load(string name)
{
    var data = File.ReadAllBytes(Path.Combine(args[0], name + ".wav"));
    var at = 12;
    while (System.Text.Encoding.ASCII.GetString(data, at, 4) != "data") at += 8 + BitConverter.ToInt32(data, at + 4);
    var samples = new float[BitConverter.ToInt32(data, at + 4) / 2];
    for (var i = 0; i < samples.Length; i++) samples[i] = BitConverter.ToInt16(data, at + 8 + i * 2) / 32768f * 0.6f;
    return samples;
}

void Check(string name, bool ok, string values)
{
    Console.WriteLine($"{(ok ? "ok    " : "FEHLER")} {name}: {values}");
    if (!ok) System.Threading.Interlocked.Increment(ref failed);
}

static float Rms(IReadOnlyList<float> x, int from = 0, int count = -1)
{
    if (count < 0) count = x.Count - from;
    var sum = 0.0;
    for (var i = from; i < from + count; i++) sum += x[i] * x[i];
    return (float)Math.Sqrt(sum / Math.Max(1, count));
}

static float Db(float x) => 20f * MathF.Log10(Math.Max(1e-9f, x));

static IEnumerable<float[]> Blocks(float[] x)
{
    for (var i = 0; i + Block <= x.Length; i += Block) yield return x[i..(i + Block)];
}

// Sprache mit Pausen: Satz, 1 s Stille mit leisem Zimmer, Satz
float[] Talk(int repeat, float room, Random random)
{
    var list = new List<float>();
    for (var n = 0; n < repeat; n++)
    {
        for (var i = 0; i < Rate; i++) list.Add(0f);
        list.AddRange(n % 2 == 0 ? a : b);
    }
    for (var i = 0; i < Rate; i++) list.Add(0f);
    for (var i = 0; i < list.Count; i++) list[i] += (float)(random.NextDouble() * 2 - 1) * room;
    return list.ToArray();
}

// Mikrofon -> Pakete -> Netz mit Verlust, Schwankung und ungleichen Uhren -> Puffer
void Chain()
{
    System.Threading.Tasks.Parallel.ForEach(new[] { (0.0, 0.0, 1.0, 2), (0.05, 0.02, 1.0, 2), (0.15, 0.06, 1.0, 2), (0.02, 0.01, 1.0005, 12), (0.02, 0.01, 0.9995, 12), (0.01, 0.01, 1.12, 2) }, run =>
    {
        var (loss, jitter, drift, repeat) = run;
        var random = new Random(5);
        var speech = Talk(repeat, 0.0005f, random);
        var air = new PriorityQueue<byte[], double>();
        double time = 0;
        var bytes = 0;
        var packets = 0;
        using var sender = new VoiceSender(false, NoiseFilter.Off, packet =>
        {
            packets++;
            bytes += packet.Length + 1;
            if (random.NextDouble() < loss) return;
            air.Enqueue(packet, time + 0.03 + random.NextDouble() * jitter);
            if (random.NextDouble() < loss / 4) air.Enqueue(packet, time + 0.05); // doppelt
        });
        var buffer = new VoiceBuffer();
        var heard = new List<float>();
        var output = new float[Frame];
        var silence = new float[Block];
        double nextRead = 0;
        var worst = 0;
        var depth = 0.0;
        var reads = 0;
        foreach (var block in Blocks(speech))
        {
            time += 0.01;
            sender.Push(block, silence, 0, true, null);
            while (air.TryPeek(out var packet, out var at) && at <= time) { air.Dequeue(); buffer.Push(packet, at); }
            while (nextRead <= time)
            {
                if (!buffer.Read(output)) Array.Clear(output);
                else { worst = Math.Max(worst, buffer.Depth); depth += buffer.Depth; reads++; }
                heard.AddRange(output);
                nextRead += 0.02 * (drift > 1.1 ? 1 / drift : drift); // 1,12: der Sprecher liefert zu wenig, wie ein überlasteter Rechner
            }
        }
        // Der Hörer misst mit seiner eigenen Uhr, für den Vergleich zählt die des Sprechers
        if (drift is > 1.1) heard = Enumerable.Range(0, (int)(heard.Count / drift) - 1).Select(i => heard[(int)(i * drift)]).ToList();
        else if (drift != 1.0) heard = Enumerable.Range(0, (int)((heard.Count - 2) * drift)).Select(i => heard[(int)(i / drift)]).ToList();
        var delay = Delay(speech, heard);
        var quality = Likeness(speech, heard, delay);
        Check($"Kette, Verlust {loss:0%}, Schwankung {jitter * 1000:0} ms, Uhr {(drift - 1) * 1e6:+0;-0;0} ppm, {speech.Length / Rate} s",
            quality > (loss > 0.1 || drift > 1.1 ? 0.75 : 0.85) && delay < (loss > 0.1 || drift > 1.1 ? 0.25 : 0.2) && worst < 16,
            $"Verzögerung {delay * 1000:0} ms, Ähnlichkeit {quality:0.00}, {packets} Pakete, {bytes * 8 / (packets * 0.02) / 1000:0} kbit/s, ergänzt {buffer.Restored}, verloren {buffer.Lost}, geflickt {buffer.Repaired}, verspätet {buffer.Late}, übersprungen {buffer.Skipped}, überbrückt {buffer.Stretched}, Puffer im Mittel {depth / Math.Max(1, reads):0.0}, höchstens {worst}, Ziel {buffer.Target}");
    });

    // Ladepause: eine Sekunde Pakete kommt auf einmal
    var late = new VoiceBuffer();
    var all = new List<byte[]>();
    using (var sender = new VoiceSender(false, NoiseFilter.Off, all.Add))
        foreach (var block in Blocks(a)) sender.Push(block, new float[Block], 0, true, true);
    var into = new float[Frame];
    for (var i = 0; i < 20; i++) { late.Push(all[i], i * 0.02); late.Read(into); }
    for (var i = 20; i < 70; i++) late.Push(all[i], 1.4);
    late.Read(into);
    Check("Aufgestautes nach Ladepause", late.Depth <= 6 && late.Skipped > 30, $"noch {late.Depth} Pakete, {late.Skipped} verworfen");

    // Kaputtes und Fremdes darf nichts umwerfen
    var junk = new VoiceBuffer();
    var dice = new Random(1);
    var problem = "";
    try
    {
        for (var i = 0; i < 5000; i++)
        {
            var packet = new byte[dice.Next(0, 500)];
            dice.NextBytes(packet);
            junk.Push(packet, i * 0.005);
            junk.Read(into);
            if (into.Any(x => float.IsNaN(x) || Math.Abs(x) > 4f)) problem = "ungültige Werte";
        }
    }
    catch (Exception e) { problem = e.ToString(); }
    Check("Zufällige Daten", problem == "", problem == "" ? "kein Fehler" : problem);
}

// Verstärkung: lauter, aber nie übersteuert, und die Erkennung bleibt dieselbe
void Louder()
{
    var speech = Talk(2, 0.0005f, new Random(5));
    (float Loud, float Peak, int Packets) Run(float gain, float input)
    {
        var packets = new List<byte[]>();
        using (var sender = new VoiceSender(false, NoiseFilter.Off, packets.Add) { Gain = gain })
            foreach (var block in Blocks(speech.Select(x => x * input).ToArray())) sender.Push(block, new float[Block], 0, true, null);
        var buffer = new VoiceBuffer();
        var heard = new List<float>();
        var output = new float[Frame];
        for (var i = 0; i < packets.Count; i++)
        {
            buffer.Push(packets[i], i * 0.02);
            if (buffer.Read(output)) heard.AddRange(output);
        }
        return (Rms(heard), heard.Max(Math.Abs), packets.Count);
    }
    var normal = Run(1f, 0.3f);
    foreach (var gain in new[] { 0.5f, 2f, 4f })
    {
        var run = Run(gain, 0.3f);
        var more = Db(run.Loud) - Db(normal.Loud);
        Check($"Verstärkung {gain * 100:0} %, leises Mikrofon", Math.Abs(more - Db(gain)) < 2f && run.Packets == normal.Packets,
            $"{more:+0.0;-0.0} dB (Soll {Db(gain):+0.0;-0.0}), Spitze {run.Peak:0.00}, {run.Packets} statt {normal.Packets} Pakete");
    }
    var shout = Run(4f, 1.6f);
    Check("Verstärkung 400 %, lautes Mikrofon", shout.Peak < 1.3f && !float.IsNaN(shout.Loud), $"Spitze {shout.Peak:0.00}, Pegel {Db(shout.Loud):0} dB");
}

// ---- Netz: vier Spieler an einem nachgestellten Draht

(Net Wire, Router[] All) Meet(int players, Func<int, int> capacity = null)
{
    var wire = new Net(players, capacity ?? (_ => int.MaxValue));
    var all = Enumerable.Range(0, players).Select(i => new Router(wire.End(i), i == 0) { OwnSlot = i }).ToArray();
    for (var i = 1; i < players; i++) { all[0].Open(i, (uint)i); all[i].Open(0, 0); all[0].Link(i); }
    return (wire, all);
}

static List<(int From, string Text)> Games(Router router)
{
    var list = new List<(int, string)>();
    while (router.TryTake(out var m)) if (m.Type == Msg.Game) list.Add((m.From, System.Text.Encoding.UTF8.GetString(m.Data)));
    return list;
}

static byte[] Bytes(string text) => System.Text.Encoding.UTF8.GetBytes(text);

void Routes()
{
    var (_, all) = Meet(4);
    for (var n = 0; n < 200; n++)
        for (var i = 0; i < 4; i++) all[i].Send(Msg.Game, Router.All, Bytes($"{i}:{n}"), Lane.Game, true);
    all[1].Send(Msg.Game, 2, Bytes("nur 2"), Lane.Game, true);
    all[3].Send(Msg.Game, 0, Bytes("nur Host"), Lane.Game, true);
    all[0].Send(Msg.Game, 3, Bytes("nur 3"), Lane.Game, true);
    Thread.Sleep(300);
    var got = all.Select(Games).ToArray();
    var ok = true;
    for (var i = 0; i < 4; i++)
        for (var j = 0; j < 4; j++)
        {
            var texts = got[i].Where(x => x.From == j && x.Text.Contains(':')).Select(x => x.Text);
            ok &= texts.SequenceEqual(i == j ? Array.Empty<string>() : Enumerable.Range(0, 200).Select(n => $"{j}:{n}"));
        }
    Check("Alle bekommen alles in Reihenfolge", ok, string.Join(", ", got.Select(x => x.Count)) + " Nachrichten");
    var single = string.Join(" | ", got.Select((x, i) => i + ": " + string.Join(",", x.Where(y => !y.Text.Contains(':')).Select(y => y.From + " " + y.Text))));
    Check("Einzelne Empfänger", single == "0: 3 nur Host | 1:  | 2: 1 nur 2 | 3: 0 nur 3", single);

    // Ein Gast gibt sich als jemand anders aus
    all[2].OwnSlot = 0;
    all[2].Send(Msg.Game, Router.All, Bytes("gefälscht"), Lane.Game, true);
    Thread.Sleep(50);
    Check("Falscher Absender wird berichtigt", Games(all[1]) is [(2, "gefälscht")], "kommt als Platz 2 an");

    Games(all[3]);
    all[0].Close(3);
    all[1].Send(Msg.Game, Router.All, Bytes("ohne 3"), Lane.Game, true);
    Thread.Sleep(50);
    Check("Wer weg ist, bekommt nichts mehr", Games(all[3]).Count == 0 && Games(all[2]).Any(x => x.Text == "ohne 3"), "");
    foreach (var router in all) router.Dispose();
}

// Der Spielstand verstopft eine langsame Leitung, Nachrichten und Stimme müssen trotzdem durch
void Crowded()
{
    var (wire, all) = Meet(3, _ => 400_000); // Bytes je Sekunde
    all[0].SetListens(1, true);
    all[0].SetListens(2, true);
    var arrivals = new List<double>();
    all[1].VoiceReceived = (_, packet) => { lock (arrivals) arrivals.Add(Router.Now - BitConverter.ToDouble(packet, 0)); };
    var save = new byte[30000];
    var random = new Random(3);
    random.NextBytes(save);
    for (var i = 0; i < 40; i++) { save[0] = (byte)i; all[0].Send(Msg.Game, 1, save, Lane.Bulk, true); }
    var game = new List<double>();
    int order = 0, count = 0;
    var right = true;
    var watch = System.Diagnostics.Stopwatch.StartNew();
    for (var i = 0; watch.Elapsed.TotalSeconds < 5; i++)
    {
        if (i < 150) all[2].Send(Msg.Voice, Router.All, BitConverter.GetBytes(Router.Now).Concat(new byte[120]).ToArray(), Lane.Live, false);
        if (i < 150 && i % 5 == 0) all[2].Send(Msg.Game, Router.All, BitConverter.GetBytes(Router.Now), Lane.Game, true);
        while (all[1].TryTake(out var m))
            if (m.Type == Msg.Game && m.Data.Length == 30000) { right &= m.Data[0] == order++ && m.Data.Skip(1).SequenceEqual(save.Skip(1)); count++; }
            else if (m.Type == Msg.Game) game.Add(m.At - BitConverter.ToDouble(m.Data, 0));
        Thread.Sleep(15);
    }
    Check("Spielstand kommt vollständig an", right && count == 40, $"{count} von 40 Stücken");
    Check("Stimme wartet nicht auf den Spielstand", arrivals.Count == 150 && arrivals.Max() < 0.12, $"{arrivals.Count} von 150 Paketen, im Mittel {arrivals.Average() * 1000:0} ms, höchstens {arrivals.Max() * 1000:0} ms");
    Check("Nachrichten auch nicht", game.Count == 30 && game.Max() < 0.2, $"{game.Count} von 30, höchstens {game.Max() * 1000:0} ms");

    // Nimmt Steam eine Weile nichts an, darf nichts fehlen
    wire.Refuse = true;
    for (var i = 0; i < 500; i++) all[1].Send(Msg.Game, 0, Bytes(i.ToString()), Lane.Game, true);
    Thread.Sleep(100);
    wire.Refuse = false;
    Thread.Sleep(300);
    Check("Volle Warteschlange", Games(all[0]).Where(x => x.From == 1).Select(x => x.Text).SequenceEqual(Enumerable.Range(0, 500).Select(i => i.ToString())), "500 Nachrichten, in Reihenfolge");
    foreach (var router in all) router.Dispose();
}

// Beim Host und beim Hörer hängt das Spiel. Die Stimme eines Gasts muss den anderen trotzdem flüssig erreichen.
void Frozen()
{
    var (_, all) = Meet(3);
    all[0].SetListens(2, true);
    List<float> heard = new(), straight = new(); // straight: dasselbe ohne Netz, als Maßstab
    VoiceBuffer buffer = new(), near = new();
    all[2].VoiceReceived = (_, packet) => buffer.Push(packet, VoiceEngine.Now);
    var silence = new float[Block];
    using var sender = new VoiceSender(false, NoiseFilter.Off, packet => { all[1].Send(Msg.Voice, Router.All, packet, Lane.Live, false); near.Push(packet, VoiceEngine.Now); });
    var into = new float[Frame];
    using (var warm = new VoiceSender(false, NoiseFilter.Off, packet => { var first = new VoiceBuffer(); first.Push(packet, 0); first.Read(into); })) // der erste Aufruf dauert 0,2 s
        foreach (var block in Blocks(a.Take(Rate).ToArray())) warm.Push(block, silence, 0, true, true);
    var watch = System.Diagnostics.Stopwatch.StartNew();
    double next = 0, read = 0;
    foreach (var block in Blocks(a.Take(Rate * 6).ToArray())) // niemand ruft TryTake auf
    {
        while (watch.Elapsed.TotalSeconds < next) Thread.Sleep(1);
        next += 0.01;
        sender.Push(block, silence, 0, true, true);
        while (read < next) { read += 0.02; if (!buffer.Read(into)) Array.Clear(into); heard.AddRange(into); if (!near.Read(into)) Array.Clear(into); straight.AddRange(into); }
    }
    var said = a.Take(Rate * 6).ToArray();
    float delay = Delay(said, heard), plain = Delay(said, straight);
    float like = Likeness(said, heard, delay), best = Likeness(said, straight, plain);
    Check("Stimme, während die Spiele hängen", like > best - 0.05 && delay - plain < 0.08 && buffer.Lost == 0 && buffer.Late == 0 && buffer.Stretched == 0,
        $"Verzögerung {delay * 1000:0} ms (ohne Netz {plain * 1000:0}), Ähnlichkeit {like:0.00} (ohne Netz {best:0.00}), {buffer.Received} Pakete, verloren {buffer.Lost}, verspätet {buffer.Late}, überbrückt {buffer.Stretched}, übersprungen {buffer.Skipped} (ohne Netz {near.Skipped})");
    foreach (var router in all) router.Dispose();
}

// Lautstärkeverlauf in 20-ms-Schritten vergleichen, das ist unempfindlich gegen Opus
static float[] Shape(IReadOnlyList<float> x)
{
    var shape = new float[x.Count / 240 - 3];
    for (var i = 0; i < shape.Length; i++) shape[i] = Rms(x, i * 240, 960);
    return shape;
}

static float Delay(IReadOnlyList<float> x, IReadOnlyList<float> y)
{
    float[] p = Shape(x), q = Shape(y);
    var best = 0;
    var most = float.MinValue;
    for (var lag = 0; lag < 100; lag++)
    {
        var value = Correlation(p, q, lag);
        if (value > most) { most = value; best = lag; }
    }
    return best * 0.005f;
}

static float Likeness(IReadOnlyList<float> x, IReadOnlyList<float> y, float delay) => Correlation(Shape(x), Shape(y), (int)MathF.Round(delay / 0.005f));

static float Correlation(float[] p, float[] q, int lag)
{
    var n = Math.Min(p.Length, q.Length - lag);
    double mp = 0, mq = 0, pq = 0, pp = 0, qq = 0;
    for (var i = 0; i < n; i++) { mp += p[i]; mq += q[i + lag]; }
    mp /= n;
    mq /= n;
    for (var i = 0; i < n; i++) { pq += (p[i] - mp) * (q[i + lag] - mq); pp += (p[i] - mp) * (p[i] - mp); qq += (q[i + lag] - mq) * (q[i + lag] - mq); }
    return (float)(pq / Math.Sqrt(pp * qq + 1e-20));
}

void Detector()
{
    var random = new Random(3);
    // Rauschen und Tippen ohne Stimme
    var typing = new float[Rate * 10];
    for (var i = 0; i < typing.Length; i++) typing[i] = (float)(random.NextDouble() * 2 - 1) * 0.002f;
    for (var k = 0; k < 60; k++)
    {
        var at = random.Next(typing.Length - 2000);
        for (var i = 0; i < 1500; i++) typing[at + i] += (float)(random.NextDouble() * 2 - 1) * 0.25f * MathF.Exp(-i / 200f);
    }
    Check("Tippen öffnet das Mikrofon nicht", Share(typing) < 0.1f, $"offen {Share(typing):0%} der Zeit");
    var talk = a.Concat(b).ToArray();
    Check("Sprache öffnet das Mikrofon", Share(talk) > 0.75f, $"offen {Share(talk):0%} der Zeit, gesprochen wird rund {Shape(talk).Count(x => x > 0.01f) / (float)Shape(talk).Length:0%}");
    var quiet = talk.Select(x => x * 0.1f + (float)(random.NextDouble() * 2 - 1) * 0.0008f).ToArray();
    Check("Leise Sprache auch", Share(quiet) > 0.6f, $"offen {Share(quiet):0%} der Zeit");

    float Share(float[] x)
    {
        var open = 0;
        var count = 0;
        using var sender = new VoiceSender(false, NoiseFilter.Low, _ => { });
        foreach (var block in Blocks(x)) { sender.Push(block, new float[Block], 0, true, null); count++; if (sender.IsTalking) open++; }
        return (float)open / count;
    }
}

// Lautsprecher -> Zimmer -> Mikrofon: 65 ms später, mit ein paar Rückwürfen
float[] InRoom(float[] played)
{
    var echo = new float[played.Length];
    foreach (var (ms, gain) in new[] { (65f, 0.35f), (71f, 0.15f), (83f, -0.1f), (104f, 0.07f), (140f, 0.04f) })
        for (int i = 0, d = (int)(ms * 48); i + d < echo.Length; i++) echo[i + d] += played[i] * gain;
    return echo;
}

void Echo()
{
    var random = new Random(2);
    var far = b.Concat(b).Concat(b).ToArray();
    var echo = InRoom(far);
    var on = Run(echo, far, true);
    var off = Run(echo, far, false);
    int from = b.Length, count = b.Length * 2 - Rate;
    float before = Db(Rms(off, from, count)), after = Db(Rms(on, from, count));
    Check("Echo verschwindet", after < before - 25f, $"vorher {before:0} dB, nachher {after:0} dB");

    // Beide reden: Der eigene Satz muss durchkommen
    var mine = new float[far.Length];
    for (var i = 0; i < mine.Length; i++) mine[i] = i >= b.Length && i - b.Length < a.Length ? a[i - b.Length] : 0f;
    var both = Run(mine.Zip(echo, (x, y) => x + y).ToArray(), far, true);
    var alone = Run(mine, new float[far.Length], true);
    var end = Math.Min(a.Length, far.Length - b.Length) / Block * Block;
    float[] p = both[b.Length..(b.Length + end)], q = alone[b.Length..(b.Length + end)];
    var like = Likeness(q, p, 0f);
    Check("Beide reden gleichzeitig", like > 0.8f && Db(Rms(p)) > Db(Rms(q)) - 8f, $"Ähnlichkeit {like:0.00}, Pegel {Db(Rms(p)):0} dB statt {Db(Rms(q)):0} dB");

    // Öffnet das Echo bei freiem Sprechen das Mikrofon?
    var open = 0;
    var blocks = 0;
    using var sender = new VoiceSender(true, NoiseFilter.Low, _ => { });
    foreach (var (mic, heard) in Blocks(echo).Zip(Blocks(far))) { sender.Push(mic, heard, 30, true, null); if (++blocks * Block > b.Length && sender.IsTalking) open++; }
    Check("Echo löst freies Sprechen nicht aus", open < blocks / 20, $"offen {open} von {blocks} Blöcken");

    static float[] Run(float[] mic, float[] played, bool cancel)
    {
        var result = new List<float>();
        using var processor = new VoiceProcessor(cancel, NoiseFilter.Low);
        if (!processor.IsReady) throw new Exception(processor.Problem);
        foreach (var (block, heard) in Blocks(mic).Zip(Blocks(played))) { processor.Heard(heard); processor.Process(block, 30); result.AddRange(block); }
        return result.ToArray();
    }
}

void Noise()
{
    var random = new Random(4);
    var low = 0f;
    var fan = new float[Rate * 3].Concat(a).ToArray();
    var clean = (float[])fan.Clone();
    for (var i = 0; i < fan.Length; i++) { low += ((float)(random.NextDouble() * 2 - 1) - low) * 0.15f; fan[i] += low * 0.05f; }
    foreach (var filter in new[] { NoiseFilter.Off, NoiseFilter.Low, NoiseFilter.High })
    {
        var result = new List<float>();
        using var processor = new VoiceProcessor(false, filter);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (var block in Blocks(fan)) { processor.Process(block, 0); result.AddRange(block); }
        var load = watch.Elapsed.TotalSeconds / (fan.Length / (double)Rate);
        float room = Db(Rms(result, Rate * 2, Rate)), voice = Db(Rms(result, Rate * 3, result.Count - Rate * 3));
        Check($"Lüfter, Filter {filter}", filter == NoiseFilter.Off || voice - room > 25f, $"Zimmer {room:0} dB, Stimme {voice:0} dB, Ähnlichkeit {Likeness(clean, result, 0f):0.00}, Rechenzeit {load:0.0%}");
    }
}

void Space()
{
    var random = new Random(6);
    var noise = new float[Frame * 50];
    for (var i = 0; i < noise.Length; i++) noise[i] = (float)(random.NextDouble() * 2 - 1) * 0.1f;
    (float Left, float Right, float High, float Tail) Hear(VoiceScene scene)
    {
        var space = new VoiceSpace();
        var all = new List<float>();
        var mixed = new float[Frame * 2];
        for (var i = 0; i < 90; i++) { space.Process(i < 50 ? noise[(i * Frame)..((i + 1) * Frame)] : new float[Frame], Frame, 1f, scene, mixed); all.AddRange(mixed); }
        float[] left = all.Where((_, i) => i % 2 == 0).ToArray(), right = all.Where((_, i) => i % 2 == 1).ToArray();
        float lowPart = 0f, highs = 0f, lows = 0f;
        for (var i = Rate / 2; i < Rate; i++) { lowPart += (left[i] - lowPart) * 0.12f; lows += lowPart * lowPart; highs += (left[i] - lowPart) * (left[i] - lowPart); }
        return (Rms(left, Rate / 2, Rate / 2), Rms(right, Rate / 2, Rate / 2), highs / Math.Max(1e-20f, lows), Rms(left, Frame * 50 + Rate / 10, Rate / 10));
    }
    var open = VoiceScene.Direct with { Near = 1f };
    var direct = Hear(VoiceScene.Direct);
    Check("Direkt", Math.Abs(Db(direct.Left) - Db(direct.Right)) < 0.1f && Math.Abs(Db(direct.Left) - Db(Rms(noise))) < 1f, $"links {Db(direct.Left):0.0} dB, rechts {Db(direct.Right):0.0} dB, Eingang {Db(Rms(noise)):0.0} dB");
    var side = Hear(open with { Side = 90f });
    Check("Von rechts", Db(side.Right) - Db(side.Left) is > 5f and < 15f, $"links {Db(side.Left):0.0} dB, rechts {Db(side.Right):0.0} dB");
    var wall = Hear(open with { Cutoff = 900f, Gain = 0.18f });
    Check("Hinter der Wand", wall.High < direct.High / 20f, $"Höhenanteil {wall.High:0.000} statt {direct.High:0.000}, Pegel {Db(wall.Left):0.0} dB");
    foreach (var (name, decay, reverb) in new[] { ("Bedroom", 0.35f, 0.1f), ("Chapel", 1.9f, 0.4f), ("Underground", 2.9f, 0.55f) })
    {
        var room = Hear(open with { Decay = decay, Reverb = reverb });
        Check($"Hall {name}", room.Left < 0.5f && (decay < 1f ? room.Tail < 0.004f : room.Tail > 0.002f), $"Pegel {Db(room.Left):0.0} dB, Nachklang nach 0,1 s {Db(room.Tail):0.0} dB");
    }
    var still = Hear(VoiceScene.Silent);
    Check("Stumm", still.Left < 1e-6f, $"{Db(still.Left):0} dB");
}

// Rechenzeit je Teil, in Prozent eines Kerns
void Load_()
{
    var talk = a.Concat(b).ToArray();
    var seconds = talk.Length / (double)Rate;
    var packets = new List<byte[]>();
    var silence = new float[Block];
    double Time(Action run) { run(); var watch = System.Diagnostics.Stopwatch.StartNew(); run(); return watch.Elapsed.TotalSeconds / seconds; }
    var filter = Time(() => { using var p = new VoiceProcessor(true, NoiseFilter.Low); foreach (var x in Blocks(talk)) { p.Heard(x); p.Process(x, 30); } });
    var detector = Time(() => { var d = new SpeechDetector(); foreach (var x in Blocks(talk)) d.Push(x); });
    var send = Time(() => { packets.Clear(); using var s = new VoiceSender(true, NoiseFilter.Low, packets.Add); foreach (var x in Blocks(talk)) s.Push(x, silence, 30, true, true); });
    var into = new float[Frame];
    var receive = Time(() => { var buffer = new VoiceBuffer(); for (var i = 0; i < packets.Count; i++) { buffer.Push(packets[i], i * 0.02); buffer.Read(into); } });
    var mixed = new float[Frame * 2];
    var room = Time(() => { var space = new VoiceSpace(); for (var i = 0; i + Frame <= talk.Length; i += Frame) space.Process(talk[i..(i + Frame)], Frame, 1f, VoiceScene.Direct with { Cutoff = 3000f, Near = 1f, Side = 40f, Reverb = 0.4f }, mixed); });
    Check("Rechenzeit", send + receive + room < 0.08, $"Senden {send:0.0%} (Filter {filter:0.0%}, Sprecherkennung {detector:0.0%}), Auspacken {receive:0.0%}, Raumklang {room:0.0%}");
}

void Devices()
{
    foreach (var (id, name) in AudioDevice.Microphones()) Console.WriteLine($"       Mikrofon: {name}{(id == AudioDevice.DefaultId(AudioDevice.Use.Microphone) ? " (Standard)" : "")}");
    using var engine = new VoiceEngine { Mute = true, UsesMicrophone = true, Free = true, Test = true };
    var sent = 0;
    var loudest = 0f;
    var talking = 0;
    for (var i = 0; i < 30 && !engine.IsOpen; i++) System.Threading.Thread.Sleep(50);
    var (blocks, watch) = (engine.Blocks, System.Diagnostics.Stopwatch.StartNew());
    for (var i = 0; i < 80; i++)
    {
        System.Threading.Thread.Sleep(100);
        loudest = Math.Max(loudest, engine.Level);
        if (engine.IsTalking) talking++;
        sent = engine.TestBuffer.Received;
    }
    var whole = (engine.Blocks - blocks) / 100.0 / watch.Elapsed.TotalSeconds;
    Check("Aufnahme ohne Lücken", whole > 0.97 && engine.Openings == 1, $"{whole:0.0%} der Zeit, {engine.Openings}-mal geöffnet");
    Check("Mikrofon über Windows", engine.IsOpen && engine.Trouble == AudioTrouble.None, $"offen {engine.IsOpen}, gefiltert {engine.IsFiltered}, lautester Pegel {Db(loudest):0} dB, Sprache erkannt {talking * 100 / 80} % der Zeit, {sent} Pakete, Puffer {engine.TestBuffer.Depth}, übersprungen {engine.TestBuffer.Skipped}, Meldung '{engine.Problem}' {engine.Trouble}");
    engine.UsesMicrophone = false;
    System.Threading.Thread.Sleep(300);
    Check("Mikrofon wieder zu", !engine.IsReady, $"bereit {engine.IsReady}");

    // Mit Sprechtaste steht das Mikrofon bereit und läuft nur, solange man sie hält
    engine.Free = engine.Test = false;
    engine.MayKey = engine.Sends = engine.UsesMicrophone = true;
    var packets = 0;
    engine.Outgoing = _ => Interlocked.Increment(ref packets);
    Thread.Sleep(3000);
    var (idle, count) = (!engine.IsOpen && engine.IsReady, engine.Blocks);
    Thread.Sleep(1000);
    Check("Mikrofon ruht ohne Taste", idle && engine.Blocks == count && packets == 0, $"bereit {engine.IsReady}, offen {engine.IsOpen}, {engine.Blocks - count} Blöcke aufgenommen, {packets} Pakete");
    var took = new List<int>();
    for (var i = 0; i < 4; i++)
    {
        packets = 0;
        engine.Key = true;
        Thread.Sleep(1000);
        engine.Key = false;
        Thread.Sleep(900);
        took.Add(engine.StartTook);
        Check($"Taste {i + 1}", packets is > 50 and < 66 && !engine.IsOpen, $"erster Ton nach {engine.StartTook} ms, {packets} Pakete in 1,2 s, danach offen {engine.IsOpen}");
    }
    Check("Start auf Tastendruck", took.Max() < 100 && !engine.StaysOpen, $"{string.Join(", ", took)} ms");
}

/// <summary>Nachgestelltes Netz: Verbindung 0 führt zum Host, 1 bis 3 vom Host zu den Gästen. 15 ms unterwegs, drei Spuren, begrenzte Leitung.</summary>
internal sealed class Net
{
    private readonly object _lock = new();
    private readonly List<(double At, uint Via, byte[] Data)>[] _arriving;
    private readonly Dictionary<(int, int), Line> _lines = new();
    private readonly Func<int, int> _speed;
    public volatile bool Refuse;

    private sealed class Line
    {
        public readonly Queue<byte[]>[] Lanes = { new(), new(), new() };
        public double Free;
        public int Waiting;
    }

    public Net(int players, Func<int, int> speed)
    {
        _speed = speed;
        _arriving = Enumerable.Range(0, players).Select(_ => new List<(double, uint, byte[])>()).ToArray();
    }

    public ITransport End(int who) => new Side(this, who);

    private sealed class Side : ITransport
    {
        private readonly Net _net;
        private readonly int _who;
        public Side(Net net, int who) { _net = net; _who = who; }
        private int Other(uint connection) => _who == 0 ? (int)connection : 0;
        public void Add(uint connection) { lock (_net._lock) _net._lines[(_who, Other(connection))] = new Line(); }
        public void Dispose() { }
        public int Pending(uint connection) { lock (_net._lock) return _net._lines[(_who, Other(connection))].Waiting; }

        public bool Send(uint connection, byte[] data, Lane lane, bool reliable)
        {
            lock (_net._lock)
            {
                var line = _net._lines[(_who, Other(connection))];
                if (reliable && (_net.Refuse || line.Waiting > 512 * 1024)) return false;
                line.Lanes[(int)lane].Enqueue((byte[])data.Clone());
                line.Waiting += data.Length;
                return true;
            }
        }

        public int Receive(Action<uint, byte[]> take)
        {
            List<(double At, uint Via, byte[] Data)> here;
            lock (_net._lock)
            {
                var now = Router.Now;
                foreach (var ((from, to), line) in _net._lines)
                    while (line.Free <= now && Array.Find(line.Lanes, lane => lane.Count > 0) is { } first)
                    {
                        // in Stücken von 1200 Bytes: So lange hält ein großes Paket die anderen auf
                        var data = first.Dequeue();
                        line.Waiting -= data.Length;
                        line.Free = Math.Max(line.Free, now - 0.02) + data.Length / (double)_net._speed(to);
                        _net._arriving[to].Add((line.Free + 0.015, (uint)(to == 0 ? from : 0), data));
                    }
                here = _net._arriving[_who].Where(x => x.At <= now).OrderBy(x => x.At).ToList();
                _net._arriving[_who].RemoveAll(x => x.At <= now);
            }
            foreach (var (_, via, data) in here) take(via, data);
            return here.Count;
        }
    }
}
