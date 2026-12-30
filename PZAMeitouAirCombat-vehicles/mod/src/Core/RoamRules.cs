// Stobe's Foundry by PZA: the roaming Behemoth's numbers (2026-12-28). Author: PZA. Licence: GPLv3 or later. World units, seconds. No game types.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

public enum RoamPhase : byte { Rest, Look, March, Siege, Leave }

/// <summary>What the map and the console show. <paramref name="Minutes"/>: until he is there (march only).</summary>
public sealed record RoamView(RoamPhase Phase, Vector3 At, string Town, Vector3 TownAt, float Share, float Minutes, double NextHours);

public static class RoamRules
{
    public const float Scale = 0.5f;                     // the Titan, 53 m
    public const float Far = 30000f, Near = 22000f;      // how far out he starts: 3 km, else 2.2 km
    public const float Gate = 2500f, Warn = 10000f;      // the siege begins; the second warning (u from the town's middle)
    public const float Watch = 4000f;                    // nobody of the player's this near the town: he waits outside
    public const float Sight = 1500f;                    // how far he looks for people
    public const float GoneNear = 20000f, GoneFar = 27000f, GoneEyes = 2500f;
    /// <summary>He turns back at this share of his health, and has healed to at least Mended when he returns.</summary>
    public const float TurnBack = 0.25f, Mended = 0.5f, LongestMarch = 1500f, LongestLeave = 900f;
    public const float FirstWait = 0.5f;                 // game hours from the switch to the first visit
    public const int Ways = 32;

    /// <summary>Whether he can walk straight from <paramref name="from"/> to near <paramref name="to"/>: dry, no cliff. The steepest step he meets
    /// (rise over run), or null.</summary>
    public static float? Way(Vector3 from, Vector3 to, float water, Func<float, float, float> ground)
    {
        const float step = 150f, cliff = 0.9f;
        var d = new Vector3(to.X - from.X, 0f, to.Z - from.Z);
        float len = d.Length();
        if (!float.IsFinite(len) || len < step) return null;
        d /= len;
        float worst = 0f, before = float.NaN;
        for (float s = 0f; s < len - 600f; s += step)
        {
            float y = ground(from.X + d.X * s, from.Z + d.Z * s);
            if (!float.IsFinite(y) || y < water + 10f) return null;
            if (float.IsFinite(before)) worst = MathF.Max(worst, MathF.Abs(y - before) / step);
            if (worst > cliff) return null;
            before = y;
        }
        return worst;
    }

    public static Vector3 Start(Vector3 town, int n)
    {
        float a = n % Ways * (MathF.Tau / Ways), r = n < Ways ? Far : Near;
        return new(town.X + MathF.Sin(a) * r, town.Y, town.Z + MathF.Cos(a) * r);
    }

    /// <summary>Whether the ground hides <paramref name="to"/> from <paramref name="eye"/>.</summary>
    public static bool Hidden(Vector3 eye, Vector3 to, Func<float, float, float> ground)
    {
        for (int i = 1; i < 12; i++)
        {
            var p = Vector3.Lerp(eye, to, i / 12f);
            if (ground(p.X, p.Z) > p.Y + 5f) return true;
        }
        return false;
    }

    public static bool Gone(float fromTown, float nearestEyes, float clock) =>
        fromTown > GoneNear && nearestEyes > GoneEyes || fromTown > GoneFar || clock > LongestLeave;
}
