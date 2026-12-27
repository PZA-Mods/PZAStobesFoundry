// Stobe's Foundry by PZA (PZA's Air Combat for Meitou). Author: PZA. Licence: GPLv3 or later.
// The scrap cleaver's light: a glow along its edge that wakes with the swing, and arcs that jump from its coils. Display only.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>Where the cleaver's glow and arcs sit, in the sword's own space (tools/art/build_stobe_sword.py: grip at the origin, blade +Y, edge +Z). Pure.</summary>
public static class StobeBlade
{
    /// <summary>The beam shader's two modes for it (BlastShader.BeamNow.Tint).</summary>
    public const float EdgeTint = 4f, ArcTint = 5f;
    public const int Arcs = 2, Beams = 4 + Arcs;

    /// <summary>The glowing edge: straight from the coil, then up the sweep to the point.</summary>
    public static readonly Vector3[] Edge = [new(0f, 118f, 53f), new(0f, 455f, 53f), new(0f, 507f, 41f), new(0f, 560f, 4f), new(0f, 603f, -40f)];

    /// <summary>The glow's strength from the point's speed (sword lengths a second): a low hum at rest, full in a fast swing.</summary>
    public static float Power(float lengthsPerSecond) =>
        float.IsFinite(lengthsPerSecond) ? 0.30f + 0.95f * Math.Clamp((lengthsPerSecond - 0.4f) / 4.5f, 0f, 1f) : 0.30f;

    static float Hash(int n)
    {
        uint h = unchecked((uint)n * 2654435761u); h ^= h >> 15; h = unchecked(h * 2246822519u); h ^= h >> 13;
        return (h & 0xFFFFFF) / 16777216f;
    }

    public const int Cracks = 3, CrackBeams = Cracks * 2 + 1;

    /// <summary>
    /// 0.20.0: beam <paramref name="i"/> of the ground slam's cracks, <paramref name="age"/> seconds after the blow, from where the blade went in
    /// (world axes, units at 1.0x): three bent cracks (two beams each) that race out and fade, and one arc that jumps between their ends. Null: not lit.
    /// </summary>
    public static (Vector3 From, Vector3 To, float Width, float Power, bool Arc)? Crack(int i, float age, int seed)
    {
        if (!(age >= 0f) || age >= 2.4f || i is < 0 or >= CrackBeams) return null;
        float grown = 1f - MathF.Exp(-age * 9f), left = 1f - age / 2.4f;
        Vector3 At(int k, float r)
        {
            float a = (k + 0.6f * Hash(seed * 31 + k)) * MathF.Tau / Cracks + (r > 1f ? 0.5f * (Hash(seed * 17 + k + 5) - 0.5f) : 0f);
            return new Vector3(MathF.Cos(a), 0f, MathF.Sin(a)) * (r > 1f ? 520f : 230f);
        }
        if (i == Cracks * 2)
        {
            int k = (int)(age * 7f) + seed;
            return (At(k % Cracks, 1f) * grown, At((k + 1) % Cracks, 2f) * grown, 7f, 1.1f * left, true);
        }
        int c = i / 2;
        var bend = At(c, 1f) * grown;
        return i % 2 == 0 ? (Vector3.Zero, bend, 11f, 1.25f * left * left, false) : (bend, At(c, 2f) * grown, 7f, 0.9f * left * left, false);
    }

    /// <summary>Arc <paramref name="i"/> at <paramref name="time"/> seconds: it holds its two ends for a moment, then jumps to new ones.</summary>
    public static (Vector3 From, Vector3 To) Arc(int i, double time)
    {
        int k = (int)Math.Floor((double.IsFinite(time) ? time % 10000.0 : 0.0) * (i == 0 ? 3.1 : 4.3)) * 8 + i;
        float side = Hash(k) < 0.5f ? -1f : 1f;
        return i == 0
            ? (new(side * 15f, 114f, 20f + 34f * Hash(k + 2)), new(side * 5f, 210f + 190f * Hash(k + 4), 34f + 16f * Hash(k + 6)))      // the big coil to the edge
            : (new(side * 19f, 326f + 38f * Hash(k + 2), -4f), new(side * 3f, 400f + 130f * Hash(k + 4), 8f + 18f * Hash(k + 6)));       // the small coil toward the point
    }
}
