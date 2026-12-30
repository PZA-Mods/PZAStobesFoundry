// Stobe's Foundry by PZA: where the Leviathan carrier can lie moored, and its flight deck as floor (2026-12-26). Author: PZA. Licence: GPLv3 or later.
// The player cannot build on water, so the mod knows places: worked out from the game's height map (72 u cells). At each the whole ship (270 x 90 m) lies in water 7 m deep or more,
// inside one map zone (the walking map never has to join across a border), with a flat dry spot within 300 m and no hills in the way for 2 km astern (landing) and 1.5 km ahead,
// and 3 km from the edge where aircraft are turned back. No game types, no Random, no clock.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>The ship's middle (u), its heading (degrees) and the dry spot people go ashore at.</summary>
public readonly record struct Mooring(float X, float Z, float Heading, float ShoreX, float ShoreZ)
{
    public static readonly Mooring[] All =
    [
        new(84787, -16128, 75, 84358, -14525),
        new(103219, -25805, 0, 104251, -25013),
        new(94003, -48845, 60, 94003, -47473),
        new(89856, -75571, 0, 88256, -74908),
        new(-52531, -89395, 300, -51256, -88120),
        new(-30413, 103680, 90, -30965, 102346),
        new(-99533, -76493, 60, -99316, -78139),
        new(107827, -57139, 0, 108766, -54874),
        new(-15667, -107827, 90, -14297, -110200),
        new(6451, 107827, 45, 8032, 105768),
        new(-104141, -35021, 150, -104141, -37977),
    ];

    public static Mooring Nearest(float x, float z) => All.MinBy(m => (m.X - x) * (m.X - x) + (m.Z - z) * (m.Z - z));
}

/// <summary>A deck's floor for the walking map, in the ship's own axes, u: X0..X1 across, Y0..Y1 along.</summary>
public readonly record struct FloorPiece(float X0, float X1, float Y0, float Y1)
{
    /// <summary>Slabs thinner than this (u) go with the one before.</summary>
    const float Thin = 45f;

    /// <summary>The outline cut into slabs across the ship, each as wide as the deck is all along it: edge to edge, none over another, never past the outline.</summary>
    public static List<FloorPiece> Of(DeckShape shape)
    {
        var cuts = new List<float>();
        foreach (float y in shape.Outline.Select(p => p.Y).Order()) if (cuts.Count == 0 || y - cuts[^1] >= Thin) cuts.Add(y);
        var floor = new List<FloorPiece>();
        for (int i = 0; i + 1 < cuts.Count; i++)
        {
            var (x0, x1) = (float.NegativeInfinity, float.PositiveInfinity);
            for (float y = cuts[i] + 0.5f; y < cuts[i + 1]; y += 1f)
            {
                var (l, r) = Span(shape.Outline, y);
                (x0, x1) = (MathF.Max(x0, l), MathF.Min(x1, r));
            }
            if (x1 - x0 > 20f) floor.Add(new(MathF.Ceiling(x0), MathF.Floor(x1), cuts[i], cuts[i + 1]));
        }
        return floor;
    }

    static (float, float) Span(Vector2[] o, float y)
    {
        var (l, r) = (float.PositiveInfinity, float.NegativeInfinity);
        for (int i = 0, j = o.Length - 1; i < o.Length; j = i++)
            if (o[i].Y > y != o[j].Y > y)
            {
                float x = o[i].X + (o[j].X - o[i].X) * (y - o[i].Y) / (o[j].Y - o[i].Y);
                (l, r) = (MathF.Min(l, x), MathF.Max(r, x));
            }
        return (l, r);
    }
}

/// <summary>The way up to the Elder's deck, in the ship's own axes (x across, y over the deck, z along), u. The game drops every floor its own ground does not reach (the first two
/// test games, 2026-12-26: a deck alone at sea is not on the walking map, not even with somebody on it), so she has a gangway: up out of the water along the outside of her shell,
/// then a plank over the shell to the deck's edge. Not drawn yet.</summary>
public static class Gangway
{
    /// <summary>The ramp's and the plank's width, how steep the ramp is (rad), how far it goes on under the water, and how thick both are.</summary>
    public const float Wide = 44f, Steep = MathF.PI / 4, Under = 20f, Thick = 10f;
    /// <summary>The deck's edge there, the ramp's middle outside the shell (538 wide at most), and the plank's place along the ship.</summary>
    public const float Edge = -275f, Out = -570f, From = 120f, To = 180f;

    /// <summary>How high the way is over the deck (below it: less than 0) at this place along the ramp.</summary>
    public static float Height(float along) => along >= From ? 0 : (along - From) * MathF.Tan(Steep);

    /// <summary>0.46.4: whether a place (the ship's own axes) lies over the plank or the ramp, off her deck. They are a way to walk and nothing is drawn there, so no shot stops at them
    /// (the flak gun behind the plank burst its shells on it).</summary>
    public static bool Covers(Vector2 p) => p.X < Edge + 5f && p.X > Out - Wide / 2 - 5f && p.Y < To + 5f && p.Y > From - DeckShape.ElderOver - Under - 5f && (p.Y > From - 5f || p.X < Out + Wide / 2 + 5f);

    /// <summary>The ground a shot meets under a place: <paramref name="ground"/> (the walking map's), over the gangway of a ship at anchor the land's own height.</summary>
    public static float ForShots(Deck? ship, float x, float z, float ground, Func<float, float, float> land) =>
        ship is { Moored: true } && ship.Local(x, z) is var p && Covers(p) && !ship.Shape.Holds(p) ? land(x, z) : ground;

    /// <summary>Its two boxes: middle, half sizes and the pitch (rad, about x) of each. Their tops are the way.</summary>
    public static (Vector3 Centre, Vector3 Half, float Pitch)[] Boxes(float over)
    {
        float left = Out - Wide / 2, down = over + Under, half = down / MathF.Sin(Steep) / 2;
        var top = new Vector3(Out, -down / 2, From - down / MathF.Tan(Steep) / 2);   // the middle of the ramp's top
        return
        [
            (new((left + Edge) / 2, -Thick / 2, (From + To) / 2), new((Edge - left) / 2, Thick / 2, (To - From) / 2), 0f),
            (top - new Vector3(0, MathF.Cos(Steep), -MathF.Sin(Steep)) * (Thick / 2), new(Wide / 2, Thick / 2, half), -Steep),
        ];
    }
}
