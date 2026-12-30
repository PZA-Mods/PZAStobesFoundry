// Stobe's Foundry by PZA: radiation after a ballistic missile, the rules (0.33.0). Author: PZA. Licence: GPLv3 or later.
// A player asked "how's the radiation for the nukes going"; the user, 2026-12-26: "Plan it first", "Build all three" (docs/radiation-plan-2026-12-26.md).
//   R1 the fresh haze (Aftermath: 5 minutes) gives a level of sickness every 10 s, up to 10; from level 7 it also hurts, and can kill
//   R2 hot ground: 150 m around the impact for some game days (3), weakening and shrinking to nothing; it makes sick, it never hurts
//   R3 the sickness is a number of ticks left: a level is LevelTicks of them (2 game hours), so it wears off by itself, level by level
// Pure: the fuzz checks it. Units u (10 a metre), ages in seconds of normal speed (30 ticks a second).
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>One contaminated place as the frame sees it: where, how old (s), how many game days its ground stays hot.</summary>
public readonly record struct RadView(int Id, Vector3 At, float Age, float Days);

public static class RadRule
{
    /// <summary>A game day and a game hour, in seconds of normal speed (Meitou: 1200/11 s an hour).</summary>
    public const float HourSeconds = 1200f / 11f, DaySeconds = 24f * HourSeconds;
    public const int MaxLevel = 10, HurtFrom = 7;
    /// <summary>R3: ticks one level lasts (2 game hours).</summary>
    public const int LevelTicks = 6545, MaxTicks = MaxLevel * LevelTicks;
    /// <summary>Levels a second at the worst place: the haze, and hot ground on its first day.</summary>
    public const float HazePeak = 0.1f, GroundPeak = 0.05f;
    public const float GroundRadius = 1500f, MaxDays = 10f;
    /// <summary>What each level takes off a stat, and the torso damage a second each level from HurtFrom adds.</summary>
    public const float StatShare = 0.04f, HurtStep = 0.5f;
    /// <summary>A new impact this near an old one renews it (a MIRV's warheads are one place).</summary>
    public const float MergeWithin = 1000f;
    public const int MaxZones = 16;

    /// <summary>R1: 0..1, how strong the haze is <paramref name="d"/> u (level) from the impact and <paramref name="up"/> u over it.</summary>
    public static float Haze(float age, float d, float up)
    {
        float r = Aftermath.HazeRadius(age);
        if (!(age >= 0f) || !(d < r) || !(d >= 0f) || !(MathF.Abs(up) <= Aftermath.HazeHeight(age))) return 0f;
        return Aftermath.Fade(age) * Edge(d / r);
    }

    /// <summary>R2: 1 at the impact, 0 when the ground is clean again.</summary>
    public static float GroundLeft(float age, float days) =>
        !(age >= 0f) || !(days > 0f) ? 0f : Math.Clamp(1f - age / (MathF.Min(days, MaxDays) * DaySeconds), 0f, 1f);

    /// <summary>R2: the hot ground's radius (u): half as wide by its end.</summary>
    public static float GroundReach(float age, float days) => GroundLeft(age, days) is > 0f and var left ? GroundRadius * (0.5f + 0.5f * left) : 0f;

    /// <summary>R2: 0..1, how hot the ground is there.</summary>
    public static float Ground(float age, float days, float d, float up)
    {
        float r = GroundReach(age, days);
        if (!(d >= 0f) || d >= r || !(up >= -200f) || !(up <= 400f)) return 0f;
        return GroundLeft(age, days) * MathF.Min(1f, age / Aftermath.FadeIn) * Edge(d / r);
    }

    /// <summary>Levels a second for someone unprotected.</summary>
    public static float Rate(float age, float days, float d, float up) => MathF.Max(HazePeak * Haze(age, d, up), GroundPeak * Ground(age, days, d, up));

    public static bool Over(float age, float days) => !(age >= -1f) || (age >= Aftermath.AfterLife && !(GroundLeft(age, days) > 0f));

    /// <summary>Full over the inner half, down to a quarter at the edge.</summary>
    static float Edge(float share) => 1f - 0.75f * Math.Clamp((share - 0.5f) * 2f, 0f, 1f);

    /// <summary>R3: the level a number of ticks left is (0: not sick).</summary>
    public static int Level(long ticks) => ticks <= 0 ? 0 : (int)Math.Min(MaxLevel, (ticks + LevelTicks - 1) / LevelTicks);

    /// <summary>R3: the ticks left after <paramref name="dt"/> s at <paramref name="rate"/> levels a second, behind <paramref name="protection"/> (0..1).</summary>
    public static long Dose(long ticks, float rate, float dt, float protection)
    {
        double add = (double)rate * dt * (1f - Math.Clamp(float.IsFinite(protection) ? protection : 0f, 0f, 1f)) * LevelTicks;
        return double.IsFinite(add) && add > 0 ? Math.Min(MaxTicks, Math.Max(0, ticks) + (long)Math.Ceiling(Math.Min(add, MaxTicks))) : Math.Clamp(ticks, 0, MaxTicks);
    }

    /// <summary>R1: torso damage a second for that level where the haze is <paramref name="haze"/> strong (0..1); none on hot ground.</summary>
    public static float Hurt(int level, float haze) => level < HurtFrom || !(haze > 0f) ? 0f : HurtStep * (Math.Min(level, MaxLevel) - HurtFrom + 1) * MathF.Min(1f, haze);

    /// <summary>The counter's clicks a second: a slow tick near the place, quick inside it.</summary>
    public static float Clicks(float age, float days, float d, float up)
    {
        float rate = Rate(age, days, d, up);
        float reach = MathF.Max(age < Aftermath.AfterLife ? Aftermath.HazeRadius(age) : 0f, GroundReach(age, days));
        float near = age >= 0f && reach > 0f && d >= 0f && d < reach * 1.6f ? 1f - MathF.Max(0f, d / reach - 1f) / 0.6f : 0f;
        return Math.Clamp(3f * near + 45f * MathF.Sqrt(Math.Clamp(rate / HazePeak, 0f, 1f)), 0f, 48f);
    }

    /// <summary>The thin fog over hot ground (per u along the ray): it comes as the haze goes, and thins as the ground cools.</summary>
    public static float WispDensity(float age, float days)
    {
        float come = !(age >= 0f) ? 0f : Math.Clamp((age - (Aftermath.AfterLife - Aftermath.FadeOut)) / Aftermath.FadeOut, 0f, 1f);
        return 0.00035f * come * MathF.Sqrt(GroundLeft(age, days));
    }

    public const float WispHeight = 110f;
}
