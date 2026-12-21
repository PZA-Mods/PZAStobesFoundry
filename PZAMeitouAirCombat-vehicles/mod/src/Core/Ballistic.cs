// Stobe's Foundry by PZA: the ballistic missile's flight (0.17.0). Author: PZA. Licence: GPLv3 or later.
// User 2026-12-13 (through mission control): "launch a ballistic missile across the map (and KillCam will follow it all the way?) ... just
// take the artillery shell from the rocket artillery thing and like, scale it up massively ... we'd also need a silo". The flight is a closed
// form of the time since launch, so it is the same on every machine and needs no stepping:
//   B1 boost: for BoostSeconds it climbs straight up out of the shaft, y = y0 + BoostHeight (t / BoostSeconds)^2 (from rest, constant push);
//   B2 arc: then from the top of the boost P0 to the target P1 over the rest of the flight, by s = (t - BoostSeconds) / ArcSeconds in [0, 1]:
//      xz = lerp(P0.xz, P1.xz, s), y = lerp(P0.y, P1.y, s) + 4 H s (1 - s), H = min(ApogeeShare R, MaxApogee) (a parabola over the line);
//   B3 the flight time grows with the square root of the range R (m): T = BoostSeconds + ArcBase + ArcPerRootMetre sqrt(R): about 30 s at 1 km,
//      2 minutes at 25 km: long enough to watch, short enough to wait for.
// Pure (no game types): the fuzz checks it ends on the target, starts in the shaft, stays above the line between, and moves on smoothly.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

public static class Ballistic
{
    // 0.17.24: brisker silo launch and accelerating terminal dive so impacts feel fast and terrifying
    public const float BoostSeconds = 4.5f, BoostHeight = 1600f;
    public const float ArcBase = 1.0f, ArcPerRootMetre = 0.55f;
    public const float ApogeeShare = 0.25f, MaxApogee = 30000f;
    /// <summary>The nearest target (u): 300 m (the blast must not reach the silo).</summary>
    public const float MinRange = 3000f;
    /// <summary>The hatch takes this long to open before the missile leaves (s); the silo reloads this long after a launch (s).</summary>
    public const float PrepareSeconds = 4f, ReloadSeconds = 120f;
    /// <summary>At most this many in flight at once (preparing counts).</summary>
    public const int MaxInFlight = 2;

    /// <summary>The horizontal range (u) between two points.</summary>
    public static float Range(Vector3 from, Vector3 to) => new Vector2(to.X - from.X, to.Z - from.Z).Length();

    /// <summary>B3: the whole flight's seconds for a range of <paramref name="range"/> u (NaN for anything not finite).</summary>
    public static float FlightSeconds(float range) =>
        float.IsFinite(range) && range >= 0 ? BoostSeconds + ArcBase + ArcPerRootMetre * MathF.Sqrt(range / 10f) : float.NaN;

    /// <summary>B2: the arc's height over the line between its ends (u).</summary>
    public static float Apogee(float range) => float.IsFinite(range) ? Math.Clamp(ApogeeShare * range, 0f, MaxApogee) : 0f;

    /// <summary>B1 + B2: where the missile is <paramref name="t"/> seconds after it leaves the silo at <paramref name="from"/> for
    /// <paramref name="to"/> (clamped to the flight: before it, at the silo; after it, on the target).</summary>
    public static Vector3 At(Vector3 from, Vector3 to, float t)
    {
        float range = Range(from, to), total = FlightSeconds(range);
        if (!float.IsFinite(total) || !float.IsFinite(t)) return from;
        t = Math.Clamp(t, 0f, total);
        if (t <= BoostSeconds)
        {
            float k = t / BoostSeconds;
            return from + new Vector3(0, BoostHeight * k * k, 0);
        }
        var p0 = from + new Vector3(0, BoostHeight, 0);
        float s = (t - BoostSeconds) / (total - BoostSeconds);
        // 0.17.24: accelerate into the terminal dive (s -> u in [0, 1], ~1.55x faster at impact)
        float u = s * (0.45f + 0.55f * s);
        var line = Vector3.Lerp(p0, to, u);
        return line + new Vector3(0, 4f * Apogee(range) * u * (1f - u), 0);
    }

    /// <summary>Its velocity (u/s) at <paramref name="t"/>: a central difference of <see cref="At"/> (for the model's heading and the camera).</summary>
    public static Vector3 Velocity(Vector3 from, Vector3 to, float t)
    {
        const float h = 0.05f;
        return (At(from, to, t + h) - At(from, to, t - h)) / (2f * h);
    }

    /// <summary>0.17.29: MIRV reentry vehicle position plunging from apogee <paramref name="from"/> to <paramref name="to"/> over <paramref name="duration"/> s.</summary>
    public static Vector3 ReentryAt(Vector3 from, Vector3 to, float t, float duration)
    {
        if (!AirMath.Ok(from) || !AirMath.Ok(to) || !(duration > 0.1f) || !float.IsFinite(t)) return to;
        float s = Math.Clamp(t / duration, 0f, 1f);
        float u = s * (0.45f + 0.55f * s);
        float loft = MathF.Max(0f, from.Y - to.Y) * 0.35f;
        return Vector3.Lerp(from, to, u) + new Vector3(0f, loft * u * (1f - u), 0f);
    }

    /// <summary>0.17.29: MIRV reentry vehicle velocity (central difference of <see cref="ReentryAt"/>).</summary>
    public static Vector3 ReentryVelocity(Vector3 from, Vector3 to, float t, float duration)
    {
        const float h = 0.05f;
        return (ReentryAt(from, to, t + h, duration) - ReentryAt(from, to, t - h, duration)) / (2f * h);
    }

    /// <summary>0.17.29: deterministic MIRV warhead target spread around <paramref name="center"/> (1 center + ring).</summary>
    public static Vector3[] MirvTargets(Vector3 center, int count = 4, float spread = 450f)
    {
        int n = Math.Clamp(count, 1, 6);
        var list = new Vector3[n];
        list[0] = center;
        for (int i = 1; i < n; i++)
        {
            float ang = (i - 1) / (float)(n - 1) * MathF.Tau + 0.4f;
            list[i] = center + new Vector3(MathF.Cos(ang) * spread, 0f, MathF.Sin(ang) * spread);
        }
        return list;
    }

    /// <summary>Whether a launch from <paramref name="silo"/> at <paramref name="target"/> can go, and if not, the line the terminal shows.</summary>
    public static string? Refusal(Vector3 silo, Vector3 target, float reloadLeft, int inFlight)
    {
        if (!AirMath.Ok(target) || !AirMath.Ok(silo)) return "target not a number";
        if (reloadLeft > 0f) return $"silo reloading ({MathF.Ceiling(reloadLeft):0}s)";
        if (inFlight >= MaxInFlight) return "two missiles already in flight";
        if (Range(silo, target) < MinRange) return "target too close (under 300 m)";
        return null;
    }
}
