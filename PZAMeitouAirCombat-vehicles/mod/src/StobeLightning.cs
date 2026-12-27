// Stobe's Foundry by PZA (PZA's Air Combat for Meitou). Author: PZA. Licence: GPLv3 or later.
// The lightning palm's light: a ball in his palm, arcs that jump from it, a spark on every hand sign and a burst at the blow. Display only.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>Where the lightning palm's light sits and how strong it is, from the move's own time (0..1). Pure.</summary>
public static class StobeLightning
{
    /// <summary>Arcs at once: from the palm in the charge and the dash, out of the blow after it.</summary>
    public const int Arcs = 7;
    const float Life = 0.75f, SignLife = 0.16f;

    static float Hash(int n)
    {
        uint h = unchecked((uint)n * 2654435761u); h ^= h >> 15; h = unchecked(h * 2246822519u); h ^= h >> 13;
        return (h & 0xFFFFFF) / 16777216f;
    }

    /// <summary>The spark between his hands as a sign locks (0..1), dying at once.</summary>
    public static float Sign(float u)
    {
        float n = (u - BehemothPalm.SignU) / BehemothPalm.SignGap;
        if (!(n >= 0f) || n >= BehemothPalm.Signs) return 0f;
        float left = 1f - (n - MathF.Floor(n)) * BehemothPalm.SignGap * BehemothPalm.Duration / SignLife;
        return left > 0f ? left * left : 0f;
    }

    /// <summary>Seconds since the palm landed; negative before.</summary>
    public static float SinceBlow(float u) => (u - BehemothPalm.StrikeU) * BehemothPalm.Duration;

    /// <summary>The flash where the palm landed (0..1).</summary>
    public static float Flash(float u) => SinceBlow(u) is >= 0f and var t ? MathF.Exp(-t * 9f) : 0f;

    /// <summary>
    /// Arc <paramref name="i"/> from the palm (world axes, units at 1.0x; <paramref name="ground"/>: how far below the palm the ground is). It holds
    /// for a moment and jumps. In the charge and the dash most are short and curl round the hand, two reach for the ground; after the blow all burst
    /// outward and die. Null: not lit.
    /// </summary>
    public static (Vector3 To, float Width, float Power)? Arc(int i, float u, double time, float ground, int seed)
    {
        if (i is < 0 or >= Arcs || !float.IsFinite(u) || !float.IsFinite(ground)) return null;
        float since = SinceBlow(u), glow = BehemothPalm.Glow(u);
        int k = unchecked((int)Math.Floor((double.IsFinite(time) ? time % 10000.0 : 0.0) * (15.0 + 2.3 * i)) * 16 + i + seed * 977);
        float yaw = Hash(k + 3) * MathF.Tau, up = Hash(k + 7) * 2f - 1f, flat = MathF.Sqrt(1f - up * up);
        var dir = new Vector3(MathF.Cos(yaw) * flat, up, MathF.Sin(yaw) * flat);
        if (since >= 0f)
        {
            float left = 1f - since / Life;
            if (left <= 0f) return null;
            dir.Y = MathF.Abs(dir.Y) * 0.7f - 0.1f;
            return (dir * (190f + 260f * Hash(k + 11)), 9f, 1.7f * left * left);
        }
        if (glow < 0.05f || Hash(k + 13) > 0.35f + 0.6f * glow) return null;      // they flicker, and come faster as it grows
        if (i < 2)
            return glow < 0.5f ? null : (new Vector3(dir.X * 170f, -Math.Clamp(ground, 0f, 900f), dir.Z * 170f), 6f, 0.95f * glow);
        return (dir * (60f + 110f * Hash(k + 11)) * (0.5f + 0.5f * glow), 5f, 0.6f + 0.8f * glow);
    }
}
