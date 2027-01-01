using System;
using System.Collections.Generic;
using Il2Cpp;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>Wie ein Ton beim Hörer ankommt.</summary>
/// <param name="Gain">Lautstärke von 0 bis 1.</param>
/// <param name="Cutoff">Obere Grenze der Höhen in Hertz.</param>
/// <param name="From">Von hier scheint er zu kommen, das kann eine Tür sein.</param>
/// <param name="Length">Weg in Metern.</param>
internal readonly record struct SoundPath(float Gain, float Cutoff, Vector3 From, float Length);

/// <summary>
/// Wege des Schalls durch das Haus. Er geht durch offene Türen um die Ecke und gedämpft durch Wände. Die lautere
/// der beiden Möglichkeiten bestimmt, woher der Ton kommt.
/// </summary>
internal sealed class SoundMap
{
    public const float OpenAir = 22000f;
    private const int Columns = RoomPlacement.Columns, Ranks = RoomPlacement.Ranks;
    private const float Half = 5f;               // halbe Raumbreite
    private const float Reach = 28f, Near = 2f;  // ab hier still, bis hier voll
    private const float RefreshInterval = 0.5f;
    private const float EarHeight = 1.5f;
    private const float Unheard = 48f;           // Dezibel, darunter hört es niemand
    private const float FirstWall = 15f, NextWall = 11f, WallCutoff = 900f;
    private const float Corner = 3f, CornerCutoff = 6500f;
    private const float Floor = 40f, FloorCutoff = 400f; // zwischen Haus und Keller

    private readonly bool[] _east = new bool[Columns * Ranks + 1], _north = new bool[Columns * Ranks + 1]; // offen zum Nachbarn
    private readonly float[] _cost = new float[Columns * Ranks * 2 + 2];
    private readonly int[] _before = new int[Columns * Ranks * 2 + 2];
    private readonly bool[] _done = new bool[Columns * Ranks * 2 + 2];
    private float _nextRefresh;

    /// <summary>Steht auf diesem Feld ein Raum?</summary>
    public Func<int, bool> HasRoom { private get; set; }

    /// <summary>Wie im Raster. Der Vorraum der Entrance Hall ragt daraus hervor und zählt zu ihr.</summary>
    public static int TileAt(Vector3 position)
    {
        var tile = RoomSync.TileAt(position);
        return tile == 0 && position.x is > 30f and < 40f && position.z is > FrontDoor and < 10f && position.y is > -1f and < 6f ? EntranceHall : tile;
    }

    private const int EntranceHall = 3;
    private const float FrontDoor = 0f;

    public void Forget()
    {
        Array.Clear(_east, 0, _east.Length);
        Array.Clear(_north, 0, _north.Length);
        _nextRefresh = 0f;
    }

    /// <summary>Sieht nach, welche Durchgänge offen sind. Räume, die das Spiel gerade abgeschaltet hat, behalten ihren letzten Stand.</summary>
    public void Refresh(float now, int around)
    {
        if (now < _nextRefresh || around == 0) return;
        _nextRefresh = now + RefreshInterval;
        int column = (around - 1) % Columns, rank = (around - 1) / Columns;
        for (var tile = 1; tile <= Columns * Ranks; tile++)
        {
            int x = (tile - 1) % Columns, y = (tile - 1) / Columns;
            if (Mathf.Abs(x - column) + Mathf.Abs(y - rank) > 3 || HasRoom?.Invoke(tile) != true) continue;
            if (x < Columns - 1 && HasRoom(tile + 1)) Check(ref _east[tile], RoomSync.CenterOf(tile) + Vector3.right * Half, Vector3.right);
            if (y < Ranks - 1 && HasRoom(tile + Columns)) Check(ref _north[tile], RoomSync.CenterOf(tile) + Vector3.forward * Half, Vector3.forward);
        }
    }

    private static void Check(ref bool open, Vector3 door, Vector3 through)
    {
        // Ohne Boden auf beiden Seiten ist der Raum gerade nicht da, dann sagt ein freier Strahl nichts.
        if (!Stands(door - through * 1.5f) || !Stands(door + through * 1.5f)) return;
        open = IsClear(door - through * 1.3f + Vector3.up * 1.2f, door + through * 1.3f + Vector3.up * 1.2f)
            || IsClear(door - through * 1.3f + Vector3.up * 1.75f, door + through * 1.3f + Vector3.up * 1.75f);
    }

    private static bool Stands(Vector3 at) => Physics.Raycast(at + Vector3.up, Vector3.down, 2f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

    /// <summary>Nichts Festes dazwischen. Spieler und Figuren zählen nicht.</summary>
    private static bool IsClear(Vector3 from, Vector3 to)
    {
        var way = to - from;
        if (!Physics.Raycast(from, way.normalized, way.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return true;
        foreach (var hit in Physics.RaycastAll(from, way.normalized, way.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            if (!RemoteAvatar.IsBody(hit.transform) && hit.transform.GetComponentInParent<CharacterController>() == null) return false;
        return true;
    }

    public SoundPath Trace(Vector3 source, Vector3 ear)
    {
        int from = TileAt(source), to = TileAt(ear);
        var apart = Vector3.Distance(source, ear);
        if (from != 0 && HasRoom?.Invoke(from) != true) from = 0;
        if (to != 0 && HasRoom?.Invoke(to) != true) to = 0;

        if (from != 0 && from == to)
        {
            // Im selben Raum: Möbel nehmen nur ein wenig Höhen
            var covered = apart > 1.5f && !IsClear(source, ear);
            return new(Fade(apart) * Loud(covered ? 2f : 0f), covered ? 9000f : OpenAir, source, apart);
        }
        if (IsClear(source, ear)) return new(Fade(apart), OpenAir, source, apart);

        float loss, cutoff;
        if (from != 0 && to != 0)
        {
            var walls = Mathf.Abs((from - 1) % Columns - (to - 1) % Columns) + Mathf.Abs((from - 1) / Columns - (to - 1) / Columns);
            loss = FirstWall + NextWall * (walls - 1);
            cutoff = WallCutoff / Mathf.Sqrt(walls);
        }
        else if (Mathf.Abs(source.y - ear.y) > 4f) (loss, cutoff) = (Floor, FloorCutoff);
        else
        {
            // Draußen und unter der Erde gibt es kein Raster: zählen, was im Weg steht
            var solid = Mathf.Clamp(Count(source, ear), 1, 4);
            loss = 9f + 7f * solid;
            cutoff = 2200f / solid;
        }
        var through = new SoundPath(Fade(apart) * Loud(loss), cutoff, source, apart);
        if (from == 0 || to == 0) return through;
        var around = ThroughDoors(from, to, source, ear);
        if (around.Gain <= 0f) return through;
        // Beides kommt an. Die Richtung bestimmt das Lautere, die Lautstärken addieren sich als Leistung.
        var main = around.Gain >= through.Gain ? around : through;
        return main with { Gain = Mathf.Min(1f, Mathf.Sqrt(around.Gain * around.Gain + through.Gain * through.Gain)) };
    }

    private static int Count(Vector3 from, Vector3 to)
    {
        var way = to - from;
        var solid = 0;
        var last = -10f;
        var hits = Physics.RaycastAll(from, way.normalized, way.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        var distances = new List<float>();
        foreach (var hit in hits)
            if (!RemoteAvatar.IsBody(hit.transform)) distances.Add(hit.distance);
        distances.Sort();
        foreach (var distance in distances)
            if (distance - last > 0.6f) { solid++; last = distance; } // eine Wand aus mehreren Teilen zählt einmal
        return solid;
    }

    // Jeder offene Durchgang ist ein Punkt: gerade Nummern nach Osten, ungerade nach Norden.
    private static Vector3 DoorAt(int door) => RoomSync.CenterOf(door / 2) + (door % 2 == 0 ? Vector3.right : Vector3.forward) * Half + Vector3.up * EarHeight;
    private bool IsOpen(int door) => door % 2 == 0 ? _east[door / 2] : _north[door / 2];
    private static int Beyond(int door, int tile) => tile == door / 2 ? door % 2 == 0 ? tile + 1 : tile + Columns : door / 2;

    private IEnumerable<int> DoorsOf(int tile)
    {
        int x = (tile - 1) % Columns, y = (tile - 1) / Columns;
        if (x < Columns - 1 && IsOpen(tile * 2)) yield return tile * 2;
        if (y < Ranks - 1 && IsOpen(tile * 2 + 1)) yield return tile * 2 + 1;
        if (x > 0 && IsOpen((tile - 1) * 2)) yield return (tile - 1) * 2;
        if (y > 0 && IsOpen((tile - Columns) * 2 + 1)) yield return (tile - Columns) * 2 + 1;
    }

    /// <summary>Kürzester Weg von Tür zu Tür (Dijkstra). Der Ton kommt aus der letzten vor dem Hörer.</summary>
    private SoundPath ThroughDoors(int from, int to, Vector3 source, Vector3 ear)
    {
        Array.Fill(_cost, float.MaxValue);
        Array.Clear(_done, 0, _done.Length);
        foreach (var door in DoorsOf(from))
        {
            _cost[door] = Vector3.Distance(source, DoorAt(door));
            _before[door] = 0;
        }
        var end = 0;
        var best = float.MaxValue;
        while (true)
        {
            var next = 0;
            for (var door = 2; door < _cost.Length; door++)
                if (!_done[door] && _cost[door] < Reach && (next == 0 || _cost[door] < _cost[next])) next = door;
            if (next == 0 || _cost[next] >= best) break;
            _done[next] = true;
            foreach (var tile in new[] { next / 2, Beyond(next, next / 2) })
            {
                if (tile == to && _cost[next] + Vector3.Distance(DoorAt(next), ear) is var whole && whole < best) { best = whole; end = next; }
                foreach (var other in DoorsOf(tile))
                {
                    var cost = _cost[next] + Vector3.Distance(DoorAt(next), DoorAt(other));
                    if (_done[other] || cost >= _cost[other]) continue;
                    _cost[other] = cost;
                    _before[other] = next;
                }
            }
        }
        if (end == 0 || best > Reach) return default;

        // Wie stark knickt der Weg? Gerade durch zwei Türen klingt es fast offen, um die Ecke dumpfer.
        float turns = 0f;
        var point = ear;
        for (var door = end; door != 0; door = _before[door])
        {
            var here = DoorAt(door);
            var after = _before[door] == 0 ? source : DoorAt(_before[door]);
            Vector3 into = here - point, on = after - here;
            into.y = on.y = 0f;
            var beside = Mathf.Clamp01(Mathf.Min(into.magnitude, on.magnitude) / 2f); // wer in der Tür steht, steht nicht um die Ecke
            turns += beside * Mathf.Clamp01(Vector3.Angle(into, on) / 90f);
            point = here;
        }
        return new(Fade(best) * Loud(Corner * turns + 1f), Mathf.Lerp(OpenAir, CornerCutoff, Mathf.Clamp01(turns)) / Mathf.Max(1f, turns), DoorAt(end), best);
    }

    private static float Loud(float loss) => loss >= Unheard ? 0f : Mathf.Pow(10f, -loss / 20f);

    /// <summary>Nur die Entfernung, ohne Wände.</summary>
    public static float Plain(float distance) => Fade(distance);

    /// <summary>Natürlicher Abfall, der am Rand der Hörweite weich auf null geht.</summary>
    private static float Fade(float distance) => distance <= Near ? 1f : distance >= Reach ? 0f : Mathf.Pow(Near / distance, 0.8f) * Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(Reach * 0.6f, Reach, distance));

#if DEV
    public string Describe(int tile)
    {
        var doors = new List<string>();
        foreach (var door in DoorsOf(tile)) doors.Add(Beyond(door, tile).ToString());
        return $"Feld {tile} offen zu {string.Join(", ", doors)}";
    }
#endif
}
