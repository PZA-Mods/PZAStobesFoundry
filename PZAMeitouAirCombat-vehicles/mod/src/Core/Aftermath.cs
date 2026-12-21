// Stobe's Foundry by PZA: a ballistic missile's aftermath (0.17.13). Author: PZA. Licence: GPLv3 or later.
// User 2026-12-13 (through mission control, "Yes to both", a picture of a nuked city at dusk): the ruined skyline, a thick brown-green dust
// haze hanging low, a dark smoky sky, scattered debris, faint fires. After the mushroom cloud the impact keeps, for AfterLife seconds:
//   H1 the haze: a vertical cylinder of dust around the impact (radius HazeRadius(a), height HazeHeight(a)), settling: it spreads out and
//      sinks; drawn as a fog volume (the flipbook pass integrates the ray through it), so the player can walk into it;
//   H2 the pall: the sky darkens while the eye is within PallReach of the impact (PallShade), brown, fading with distance;
//   H3 smouldering fires: FireCount small fires in the ruins, each with SmokeSprites smoke puffs rising over it, dying down over FireLife;
//   H4 falling ash, while the eye is in the haze (AshAt).
// Everything scales with the setting "Aftermath strength" and fades in and out; nothing here touches the world (the ruins are AirSystem's
// town hooks). Pure: the fuzz checks it. Units u (10 a metre), seconds of game time.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

public static class Aftermath
{
    public const float AfterLife = 300f, FadeIn = 12f, FadeOut = 90f;
    public const float HazeStart = 1500f, HazeSpread = 2500f, SpreadTau = 40f;
    public const float HazeLow = 600f, HazeRise = 900f, SinkTau = 45f;
    /// <summary>The haze's density at full strength (per u along the ray): 4 km of it hides most of what is behind.</summary>
    public const float Density = 0.0006f;
    public const float PallReach = 8000f, PallShade = 0.55f;
    public const int FireCount = 8, SmokeSprites = 1;
    public const float FireLife = 240f, FireStart = 4f, FireRing = 650f;
    /// <summary>0.17.22: each aftermath fire's burn hazard cylinder (u) and peak burning strength (weather scale).</summary>
    public const float FireRadius = 85f, FireHeight = 140f, FireBurnStrength = 3.5f;
    public const int MaxSprites = FireCount * (1 + SmokeSprites);

    /// <summary>0..1: how much of the aftermath shows at <paramref name="age"/> s (in over FadeIn, out over the last FadeOut); 0 outside its life.</summary>
    public static float Fade(float age) =>
        !(age >= 0f) || age >= AfterLife ? 0f : MathF.Min(1f, age / FadeIn) * MathF.Min(1f, (AfterLife - age) / FadeOut);

    /// <summary>H1: the haze's radius (u): it spreads out and slows.</summary>
    public static float HazeRadius(float age) => HazeStart + HazeSpread * (1f - MathF.Exp(-MathF.Max(0f, age) / SpreadTau));

    /// <summary>H1: the haze's height over the impact (u): thrown high, it sinks to HazeLow.</summary>
    public static float HazeHeight(float age) => HazeLow + HazeRise * MathF.Exp(-MathF.Max(0f, age) / SinkTau);

    /// <summary>H1: the haze's density (per u) for <paramref name="strength"/> (0..1.5).</summary>
    public static float HazeDensity(float age, float strength) => Density * Math.Clamp(strength, 0f, 1.5f) * Fade(age);

    /// <summary>H2: how much the sky darkens for an eye <paramref name="eyeDistance"/> u (level) from the impact (0..PallShade x strength).</summary>
    public static float Pall(float age, float eyeDistance, float strength)
    {
        if (!float.IsFinite(eyeDistance)) return 0f;
        float near = 1f - Smooth(PallReach * 0.6f, PallReach * 1.5f, eyeDistance);
        return PallShade * Math.Clamp(strength, 0f, 1.5f) * Fade(age) * near;
    }

    /// <summary>H4: the ash's amount (0..1) for an eye <paramref name="eyeDistance"/> u from the impact, inside the haze.</summary>
    public static float AshAt(float age, float eyeDistance, float strength)
    {
        if (!float.IsFinite(eyeDistance)) return 0f;
        return Math.Clamp(strength, 0f, 1.5f) / 1.5f * Fade(age) * (1f - Smooth(HazeRadius(age) * 0.8f, HazeRadius(age) * 1.3f, eyeDistance));
    }

    static float Smooth(float a, float b, float x)
    {
        float t = Math.Clamp((x - a) / (b - a), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>H3: where fire <paramref name="i"/> burns: a hashed place in the ring FireRing x (0.25..0.9) around the impact.</summary>
    public static Vector3 FireAt(Vector3 at, int i)
    {
        uint h = (uint)(i * 2654435761u) ^ (uint)BitConverter.SingleToInt32Bits(at.X) ^ (uint)BitConverter.SingleToInt32Bits(at.Z) * 40503u;
        h ^= h >> 13; h *= 0x5bd1e995u; h ^= h >> 15;
        float ang = (h & 0xffff) / 65536f * MathF.Tau, r = FireRing * (0.25f + 0.65f * ((h >> 16) & 0xffff) / 65536f);
        return at + new Vector3(MathF.Cos(ang) * r, 0, MathF.Sin(ang) * r);
    }

    /// <summary>0.17.22: 0..1 burn intensity of the aftermath fires at <paramref name="age"/> s (catches at FireStart, dies over last 60 s).</summary>
    public static float FireBurn(float age) =>
        !(age >= FireStart) || age >= FireLife ? 0f : MathF.Min(1f, (age - FireStart) / 6f) * MathF.Min(1f, (FireLife - age) / 60f);

    /// <summary>0.17.22: whether <paramref name="p"/> stands inside any of the impact's burning aftermath fires at <paramref name="age"/> s.</summary>
    public static bool InFire(Vector3 impact, float age, Vector3 p)
    {
        if (!(FireBurn(age) > 0f) || !AirMath.Ok(impact) || !AirMath.Ok(p)) return false;
        float r2 = FireRadius * FireRadius;
        for (int i = 0; i < FireCount; i++)
        {
            var f = FireAt(impact, i);
            float dx = p.X - f.X, dz = p.Z - f.Z;
            if (dx * dx + dz * dz <= r2 && p.Y >= f.Y - 25f && p.Y <= f.Y + FireHeight) return true;
        }
        return false;
    }

    /// <summary>H3: the fires' and their smoke's sprites at <paramref name="age"/> s, for <paramref name="strength"/>; none past FireLife.</summary>
    public static List<FlipSprite> Sprites(Vector3 at, float age, float strength)
    {
        var list = new List<FlipSprite>(MaxSprites);
        float s = Math.Clamp(strength, 0f, 1.5f);
        if (!(age >= 0f) || age >= FireLife || !(s > 0f) || !AirMath.Ok(at)) return list;
        // the fires catch right as the initial fireball clears (FireStart) and die down over their life
        float burn = MathF.Min(1f, MathF.Max(0f, age - FireStart) / 5f) * MathF.Min(1f, (FireLife - age) / 60f);
        if (!(burn > 0f)) return list;
        for (int i = 0; i < FireCount; i++)
        {
            var f = FireAt(at, i) + new Vector3(0, 18f, 0);
            float flicker = 0.78f + 0.22f * MathF.Sin(age * (5.3f + i) + i * 1.7f);
            float fireSize = 90f + 12f * (i % 5);
            list.Add(new FlipSprite(f + new Vector3(0, fireSize * 0.32f, 0), fireSize, 0f, 0f, (age * 18f + 11f * i) % Flipbook.FireFrames, 1.85f * s * burn * flicker));
            for (int k = 0; k < SmokeSprites; k++)
            {
                // a lighter rising smoke plume so the flames stay crisp and readable
                float up = 180f + 280f * k + 45f * MathF.Sin(age * 0.25f + k + i);
                list.Add(new FlipSprite(f + new Vector3(0, up, 0), 210f + 140f * k, 6f + 10f * ((age * 0.05f + 0.31f * (i + k)) % 1f),
                    Math.Clamp(0.42f * s * burn, 0f, 1f), 0f, 0f));
            }
        }
        return list;
    }
}
