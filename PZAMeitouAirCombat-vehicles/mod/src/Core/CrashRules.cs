// Stobe's Foundry by PZA: what a crash does to the people in the craft, the pure rules (2026-12-26). Author: PZA. Licence: GPLv3 or later.
// User 2026-12-26: "when I crashed I've lost limbs and some people bleed out but its inconsistent in how some crash survivors come out almost totally fine!
// get right back up!". The crew was hurt by the wreck's blast alone, so by how far from it they happened to be put down. Now by the impact:
//   blow     m/s: how fast the craft meets the surface, with a share of its whole speed (the slide, the tumbling), more on a wing tip;
//   severity 0 at Soft, 1 at Deadly; below Serious bruises and at most a short knock-out, from Serious on always out cold, wounded and bleeding;
//   wounds   each part takes its own share, so no two crashes are alike; most people are dead near severity 1.
// Metres and seconds. No game types, no Random, no clock: the caller gives the rolls.
namespace PZA.AirCombat.Meitou;

/// <summary>How a craft met the ground, a wall or the water: its speed and how fast it closed with the surface (m/s), its bank (rad).</summary>
public readonly record struct Impact(double Speed, double Into, double Bank, string What)
{
    /// <summary>Against ground that rises by <paramref name="slope"/> along the way, sinking onto it at <paramref name="sink"/> (measured straight down).</summary>
    public static Impact Ground(double speed, double sink, double bank, double slope, string what = "the ground") =>
        new(speed, sink / Math.Sqrt(1 + slope * slope), bank, what);
}

public static class CrashRules
{
    /// <summary>The blow (m/s) that only shakes, the one nearly nobody survives; the slide's share of the speed; how much worse on a wing tip.</summary>
    public const double Soft = 8, Deadly = 62, SlideShare = 0.35, Tumble = 0.35;
    /// <summary>From this severity on a crash always knocks out; below Bruise nobody is knocked out at all.</summary>
    public const float Serious = 0.18f, Bruise = 0.06f;
    /// <summary>A limb may come off from here on; the chance at severity 1.</summary>
    public const float LimbFrom = 0.3f, LimbMost = 0.6f;
    /// <summary>What a part takes at severity 1 (an ordinary part is destroyed at about 200), and the cut share of it.</summary>
    public const float Most = 400f, CutShare = 0.45f;

    public static float Severity(in Impact i)
    {
        if (!double.IsFinite(i.Speed + i.Into + i.Bank)) return 0f;
        double speed = Math.Max(0, i.Speed), into = Math.Clamp(i.Into, 0, speed), slide = SlideShare * speed;
        double blow = Math.Sqrt(into * into + slide * slide) * (1 + Tumble * Math.Abs(Math.Sin(i.Bank)));
        return (float)Math.Clamp((blow - Soft) / (Deadly - Soft), 0, 1);
    }

    /// <summary>How long they lie knocked out at least (s; the wounds may keep them down longer).</summary>
    public static float Out(float severity) =>
        !(severity >= Bruise) ? 0f : severity < Serious ? 3f + 60f * (severity - Bruise) : 30f + 60f * Math.Min(severity, 1f);

    /// <summary>One part's (cut, blunt); <paramref name="roll"/> 0..1 is the part's own luck.</summary>
    public static (float Cut, float Blunt) Part(float severity, int partType, float roll)
    {
        if (!(severity > 0) || !float.IsFinite(severity) || !float.IsFinite(roll)) return (0f, 0f);
        float all = Most * MathF.Pow(Math.Min(severity, 1f), 1.7f) * BlastWounds.Exposure(partType) * (0.6f + 0.8f * Math.Clamp(roll, 0f, 1f));
        float cut = severity < Serious ? 0f : CutShare;   // a hard landing bruises
        return (all * cut, all * (1f - cut));
    }

    public static float LimbChance(float severity) => float.IsFinite(severity) ? LimbMost * Math.Clamp((severity - LimbFrom) / (1f - LimbFrom), 0f, 1f) : 0f;

    /// <summary>The wreck's blast for those outside: the radius (u) and the damage, by the craft's mass (kg) and the blow. A Duster set down too hard: 3 m; a Leviathan at speed: 10 m.</summary>
    public static (float Radius, float Damage) Wreck(double mass, float severity)
    {
        double k = double.IsFinite(mass) && mass > 0 ? Math.Clamp(Math.Cbrt(mass / 3000), 0.6, 1.5) : 1;
        float s = float.IsFinite(severity) ? Math.Clamp(severity, 0f, 1f) : 0f;
        return ((float)k * (40f + 27f * s), (float)k * (30f + 35f * s));
    }
}
