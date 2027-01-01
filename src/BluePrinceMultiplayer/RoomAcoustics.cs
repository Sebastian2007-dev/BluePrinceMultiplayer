using System;
using UnityEngine;

namespace BluePrinceMultiplayer;

/// <summary>Hall eines Raums. Pegel in Millibel wie bei Unity: 0 ist voll, -10000 ist nichts.</summary>
/// <param name="Decay">Nachhall in Sekunden.</param>
/// <param name="Highs">Wie lange die Höhen im Verhältnis nachklingen.</param>
internal readonly record struct Acoustics(float Decay, float Highs, float Reverb, float Reflections, float Delay)
{
    public static readonly Acoustics
        Outdoors = new(0.4f, 0.5f, -4200f, -4500f, 0.03f),
        Soft = new(0.35f, 0.45f, -2100f, -1900f, 0.005f),
        Normal = new(0.6f, 0.6f, -1600f, -1500f, 0.008f),
        Hard = new(1.0f, 0.85f, -1000f, -900f, 0.008f),
        Hall = new(1.9f, 0.7f, -900f, -1400f, 0.02f),
        Underground = new(2.9f, 0.6f, -600f, -1000f, 0.03f);

    // Nach den Namen der Räume. Was nirgends steht, klingt normal.
    private static readonly (Acoustics Sound, string[] Names)[] Rooms =
    {
        (Outdoors, new[] { "COURTYARD", "TERRACE", "PATIO", "VERANDA", "CLOISTER", "SECRET GARDEN", "SOLARIUM" }),
        (Hall, new[] { "ENTRANCE HALL", "GREAT HALL", "BALLROOM", "CHAPEL", "FOYER", "THRONE ROOM", "ANTECHAMBER", "ROTUNDA", "VESTIBULE", "GALLERY", "ROOM 46", "MAUSOLEUM", "TOMB", "SHRINE" }),
        (Hard, new[] { "KITCHEN", "LAVATORY", "LABORATORY", "GARAGE", "PUMP ROOM", "BOILER", "FREEZER", "AQUARIUM", "POOL", "SAUNA", "LOCKER", "VAULT", "FURNACE", "GREENHOUSE", "CONSERVATORY", "MORNING ROOM", "WORKSHOP", "DARKROOM", "UTILITY", "LAUNDRY", "SECURITY", "WEIGHT ROOM", "FOUNDATION", "BOMB SHELTER", "ROOT CELLAR", "TUNNEL", "BOOKSHOP STAIR" }),
        (Soft, new[] { "BEDROOM", "BEDCHAMBER", "BOUDOIR", "LIBRARY", "CLOSET", "DEN", "NURSERY", "BUNK", "QUARTERS", "STUDY", "STOREROOM", "ATTIC", "WARDROBE", "COAT CHECK", "BOOKSHOP", "SHOWROOM", "DORMITORY", "ROOM 8", "MUSIC ROOM" }),
    };

    public static Acoustics Of(string room, Vector3 position, bool underRoof)
    {
        if (string.IsNullOrEmpty(room)) return position.y < UndergroundLevel || underRoof && position.y < 0f ? Underground : underRoof ? Hard : Outdoors;
        var clone = room.IndexOf('(');
        var name = $" {(clone < 0 ? room : room[..clone]).Trim().ToUpperInvariant()} ";
        foreach (var (sound, names) in Rooms)
            foreach (var part in names)
                if (name.Contains($" {part} ")) return sound; // ganze Wörter: "DEN" steckt auch in "GARDEN"
        return Normal;
    }
    private const float UndergroundLevel = -8f;

    public static Acoustics Mix(Acoustics a, Acoustics b, float t) => new(Mathf.Lerp(a.Decay, b.Decay, t), Mathf.Lerp(a.Highs, b.Highs, t), Mathf.Lerp(a.Reverb, b.Reverb, t),
        Mathf.Lerp(a.Reflections, b.Reflections, t), Mathf.Lerp(a.Delay, b.Delay, t));
}
