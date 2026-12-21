// Stobe's Foundry by PZA: the camera's shake as trauma (0.15.0). Author: PZA. Licence: GPLv3 or later.
// The explosion overhaul, stage 2 (user 2026-12-12: "make all the explosion stuff we're doing in Stobe's Foundry the level of a staple mod"; research
// handoff docs/foundry-explosion-research-2026-12-12.md section 7): the model of "Juicing Your Cameras With Math" (GDC 2016), as Bevy's MIT
// screen-shake example has it. Each blast adds trauma (0 to 1) when its blow reaches the camera; trauma falls linearly; the shake is trauma
// squared (a small blast barely moves the picture, a big one near shakes it hard) times smooth noise per axis (gradient noise, not random
// numbers, so the picture sways instead of jittering). Pure: the fuzz checks it.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

public sealed class Trauma
{
    /// <summary>Trauma lost a second (a full shake dies in about 1.1 s).</summary>
    public const float Decay = 0.9f;
    /// <summary>How fast the noise runs (its lattice points a second): a sway of about this many swings a second.</summary>
    public const float Frequency = 22f;

    float _trauma;
    double _at = double.NaN;

    public float Now => _trauma;

    /// <summary>Adds a blow's trauma (held to 0..1 in all).</summary>
    public void Add(float amount)
    {
        if (!(amount > 0f) || !float.IsFinite(amount)) return;
        _trauma = Math.Clamp(_trauma + amount, 0f, 1f);
    }

    public void Clear()
    {
        _trauma = 0f;
        _at = double.NaN;
    }

    /// <summary>The shake at simulation time <paramref name="now"/> (s), as a share of the screen up to <paramref name="max"/>; trauma falls by the
    /// time since the last step (none backwards: a load or a jump back in time only restarts the clock).</summary>
    public Vector2 Step(double now, float max)
    {
        if (!double.IsFinite(now)) return default;
        if (double.IsFinite(_at) && now > _at) _trauma = MathF.Max(0f, _trauma - Decay * (float)(now - _at));
        _at = now;
        if (!(_trauma > 0f) || !(max > 0f)) return default;
        float s = _trauma * _trauma * max, x = (float)(now % 10000.0) * Frequency;
        return new Vector2(s * Noise(x, 17), s * Noise(x, 71));
    }

    /// <summary>The trauma a blow adds: its look's jolt as a share of the screen's cap, falling as (1 - d/reach)^2 to nothing at JoltReaches
    /// reaches; 0..1.</summary>
    public static float Of(in BlastLook look, float distance)
    {
        if (!(look.Jolt > 0f) || !(look.Reach > 0f) || !(distance >= 0f)) return 0f;
        float near = 1f - distance / (Shockwave.JoltReaches * look.Reach);
        if (!(near > 0f)) return 0f;
        return Math.Clamp(look.Jolt / Shockwave.MaxJolt * near * near, 0f, 1f);
    }

    /// <summary>1-D gradient noise in -1..1: a random slope at each lattice point, blended with the quintic fade; seed picks the axis.</summary>
    public static float Noise(float x, int seed)
    {
        if (!float.IsFinite(x)) return 0f;
        float i = MathF.Floor(x), f = x - i;
        float g0 = Slope((int)i, seed), g1 = Slope((int)i + 1, seed);
        float u = f * f * f * (f * (f * 6f - 15f) + 10f);
        return Math.Clamp(2f * (g0 * f + (g1 * (f - 1f) - g0 * f) * u), -1f, 1f);
    }

    static float Slope(int i, int seed)
    {
        uint h = (uint)i * 0x9E3779B1u ^ (uint)seed * 0x85EBCA77u;
        h ^= h >> 15;
        h *= 0x2C1B3C6Du;
        h ^= h >> 12;
        return (h & 0xFFFF) / 32767.5f - 1f;
    }
}
