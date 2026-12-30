// Stobe's Foundry by PZA: the aircraft's fixed guns, the pure rules (slice 2, 2026-12-25). Author: PZA. Licence: GPLv3 or later.
// User 2026-12-25: "add the guns to the planes next". Flight plan section 6.6:
//   convergence  each gun is turned in and up so its round crosses the sight line at Converge (level flight);
//   a round      leaves with the craft's velocity plus Speed along the gun, then flies the exact parabola (AirMath.Gravity);
//   the lead     where to point so a round meets a target that keeps its velocity (C1 in the shooter's moving frame, then the drop);
//   tracers      every TracerEach-th round of a gun is drawn.
// World units (10 to the metre), seconds. No game types, no Random, no clock: the scatter comes from the craft's and the round's number.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>A craft's guns: places in its own axes, muzzle speed u/s, rounds a second and rounds held by each gun, damage to a craft's health,
/// scatter (rad, one sigma), the crossing distance (u) and how long a round flies (s).</summary>
public sealed record GunSet(string Name, Vector3[] Muzzles, float Speed, float Rate, int Rounds, float Damage, float Scatter, float Converge, float Life)
{
    /// <summary>How near a round must pass an enemy's body to hit it (u; anyone else: GroundFire.Ball), and how far a round that lands bursts (u; 0: it does not).</summary>
    public float Reach { get; init; } = GroundFire.Ball;
    public float Burst { get; init; }
}

/// <summary>A round in flight.</summary>
public struct AirRound
{
    public int Id, Plane, Faction, Shooter;
    public Vector3 At, Vel;
    public float Age, Life, Damage, Reach, Burst;
    public bool Tracer;
    /// <summary>How big it is, for the picture (PlaneFeel).</summary>
    public byte Size;
    /// <summary>It counts in its craft's log line for the spell of firing (the pilot's guns, not the tail's).</summary>
    public bool Tally;
    /// <summary>The faction of whoever the pilot was plainly aiming at when it left (null: nobody): to this round they are as an enemy.</summary>
    public int? Mark;
}

public static class AirGuns
{
    /// <summary>Every fourth round glows; seconds to load all guns again once they are empty.</summary>
    public const int TracerEach = 4;
    public const float Rearm = 20f;
    /// <summary>What a round does to a vehicle's hull, times its damage to a craft (to a body: GunWounds).</summary>
    public const float HullScale = 4f;

    /// <summary>The way a gun points in the craft's axes: its round crosses the sight line (+Z through the origin) at the convergence distance,
    /// the drop on the way made up for (level flight).</summary>
    public static Vector3 Point(Vector3 muzzle, float converge, float speed)
    {
        float z = MathF.Max(converge - muzzle.Z, 1f), t = z / MathF.Max(speed, 1f);
        return Vector3.Normalize(new Vector3(-muzzle.X, -muzzle.Y - 0.5f * AirMath.Gravity.Y * t * t, z));
    }

    /// <summary>A round's scatter: a turn of <paramref name="dir"/> by a two-dimensional normal error, the same for the same numbers.</summary>
    public static Vector3 Scatter(Vector3 dir, float sigma, int plane, long shot)
    {
        ulong x = Mix((ulong)(uint)plane << 40 ^ (ulong)shot * 0x9E3779B97F4A7C15UL);
        double u = ((x >> 11) + 1) * (1.0 / ((1UL << 53) + 1)), w = (Mix(x) >> 11) * (1.0 / (1UL << 53));
        float r = sigma * (float)Math.Min(3.0, Math.Sqrt(-2 * Math.Log(u))), a = (float)(w * Math.Tau);
        var side = Vector3.Cross(dir, MathF.Abs(dir.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX);
        side = Vector3.Normalize(side);
        var up = Vector3.Cross(side, dir);
        return Vector3.Normalize(dir + side * (r * MathF.Cos(a)) + up * (r * MathF.Sin(a)));
    }

    static ulong Mix(ulong z)
    {
        z += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>One step along the exact parabola; false once the round is spent.</summary>
    public static bool Step(ref AirRound r, float dt)
    {
        r.At += r.Vel * dt + AirMath.Gravity * (0.5f * dt * dt);
        r.Vel += AirMath.Gravity * dt;
        r.Age += dt;
        return r.Age < r.Life && AirMath.Ok(r.At) && AirMath.Ok(r.Vel);
    }

    /// <summary>The direction to point the nose so a round meets the target, with the time it takes; null when it cannot within
    /// <paramref name="life"/>. The round carries the shooter's velocity, so everything is seen from the moving shooter.</summary>
    public static (Vector3 Dir, float Time)? Lead(Vector3 from, Vector3 own, Vector3 target, Vector3 its, float speed, float life)
    {
        var d = target - from;
        var v = its - own;
        if (AirMath.Intercept(d, v, speed) is not { } t) return null;
        // the drop lengthens the way a little: eight rounds of refining bring it under a third of a metre (fuzzed)
        for (int i = 0; i < 8; i++) t = (d + v * t - AirMath.Gravity * (0.5f * t * t)).Length() / speed;
        if (!(t > 0) || t > life) return null;
        var need = d + v * t - AirMath.Gravity * (0.5f * t * t);
        return need.LengthSquared() > 1e-6f ? (Vector3.Normalize(need), t) : null;
    }
}

/// <summary>
/// The rounds heard whizzing past an ear: one that came nearer until the last tick and goes away now, and was close. It is asked of rounds still in flight, so one that
/// struck something is never among them. In a dense stream only some are heard, the nearest first.
/// </summary>
public sealed class RoundPasses
{
    /// <summary>Heard within this (u); the shortest time between two (s of recording), and the most added to it by chance.</summary>
    public const float Near = 200f, Gap = 0.12f, More = 0.3f;

    readonly Dictionary<int, bool> _coming = [];
    double _next = double.NegativeInfinity;
    int _count;

    /// <summary>Asked once a tick with every round but the ear's own craft's. <paramref name="now"/>: seconds of recording gone by. Where from the ear it was nearest, how
    /// close (0..1) and the number of this whizz; null: none.</summary>
    public (Vector3 At, float Close, int Number)? Next(IReadOnlyList<(int Id, Vector3 At, Vector3 Vel)> rounds, Vector3 ear, Vector3 own, double now)
    {
        if (!AirMath.Ok(own)) own = default;
        Vector3 best = default;
        float nearest = Near;
        var here = new HashSet<int>();
        foreach (var r in rounds)
        {
            var d = r.At - ear;
            var rel = r.Vel - own;
            float fast = rel.LengthSquared();
            if (!AirMath.Ok(d) || !AirMath.Ok(rel) || !(fast > 1f) || !float.IsFinite(fast)) continue;
            here.Add(r.Id);
            float t = -Vector3.Dot(d, rel) / fast;   // seconds until it is nearest
            bool was = _coming.TryGetValue(r.Id, out bool c) && c;
            _coming[r.Id] = t > 0;
            if (!was || t > 0) continue;
            var at = d + rel * t;
            if (at.Length() < nearest) (nearest, best) = (at.Length(), at);
        }
        foreach (int id in _coming.Keys.Where(k => !here.Contains(k)).ToList()) _coming.Remove(id);
        if (nearest >= Near || !double.IsFinite(now) || now < _next) return null;
        _next = now + Gap + More * (_count * 5 % 8) / 7f;
        return (best, 1f - nearest / Near, _count++);
    }

    public void Clear() { _coming.Clear(); _next = double.NegativeInfinity; }
}
