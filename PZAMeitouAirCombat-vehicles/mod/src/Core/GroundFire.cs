// Stobe's Foundry by PZA: the aircraft's guns against people, the pure rules (2026-12-25). Author: PZA. Licence: GPLv3 or later.
// User 2026-12-25, after the first flight: "I don't think the plane is damaging enemies??? when I fire?" One round of 452 had met a person: a person was
// one ball of 0.6 m and nothing showed where the rounds come down. So:
//   the mark     where the guns' middle line meets a wall or the ground, along the very path a round flies (Fall);
//   the help     rounds bend a little toward an ENEMY near that line (Pick, Bend): full within Full rad and FullMiss, none past Cone and ConeMiss,
//                at most Most rad a round; never toward anyone else, never through a wall, not with a bystander near the way;
//   near misses  an enemy is hit when a round passes within the gun's Reach of the body, a cannon round also bursts where it lands (BurstShare).
//                Everyone who is no enemy is hit only by what goes through the body (Ball): a near miss is no crime;
//   the aimed-at (2026-12-26, a gate's guards who were no enemies yet: 147 of 190 rounds went by them into the gate) with no enemy for the help, it works for
//                the one the guns' line plainly rests on (PickAimed), and their side counts as an enemy for those rounds. The reputation it costs is the pilot's.
// World units (10 to the metre), seconds. No game types, no Random, no clock.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>A living person or animal on the ground as the guns see one. Down: knocked out (still hit, never aimed at).
/// Top/Radius: race hull height and horizontal half-extent (defaults: human High/Ball); Animal: non-player wildlife (takes cannon splash too).</summary>
public readonly record struct Walker(int Slot, Vector3 Feet, Vector3 Velocity, int Faction, bool Down, float Top = GroundFire.High, float Radius = GroundFire.Ball, bool Animal = false);

public static class GroundFire
{
    /// <summary>A body's line from Low to High over the feet (Lying when down), and how thick a body is round it.</summary>
    public const float Low = 3f, High = 16f, Lying = 4f, Ball = 6f;
    /// <summary>The aim help: full to these, none from those (rad off the guns' line, u beside it), what it takes off the error, a round's largest turn (rad), the farthest person (u).</summary>
    public const float Full = 0.03f, Cone = 0.045f, FullMiss = 40f, ConeMiss = 60f, Strength = 0.6f, Most = 0.06f, Range = 5000f;
    /// <summary>The aim help for somebody who is no enemy: the line must rest on them (rad off it, u beside them).</summary>
    public const float AimFull = 0.012f, AimCone = 0.02f, AimFullMiss = 15f, AimMiss = 30f;
    /// <summary>How near the way to the enemy a bystander stops the help, and how far behind the enemy the way still counts (u).</summary>
    public const float Bystander = 25f, Beyond = 100f;
    /// <summary>A burst does this share of a direct hit to a body it touches, falling to nothing at its edge; at most this many bodies.</summary>
    public const float BurstMost = 0.5f;
    public const int BurstBodies = 8;

    /// <summary>The guns' middle line in the craft's axes: from between the muzzles, along the mean of their ways.</summary>
    public static (Vector3 From, Vector3 Dir) Line(GunSet g)
    {
        Vector3 from = Vector3.Zero, dir = Vector3.Zero;
        foreach (var m in g.Muzzles) { from += m; dir += AirGuns.Point(m, g.Converge, g.Speed); }
        return (from / g.Muzzles.Length, Vector3.Normalize(dir));
    }

    /// <summary>Where a round from <paramref name="from"/> with <paramref name="vel"/> first meets the ground or a wall, a tick's chord at a time as the rounds do it;
    /// null: spent before. <paramref name="wall"/> gives the share of the way to the first wall, under 0 for none; it is asked only below <paramref name="low"/> u over the ground.</summary>
    public static (Vector3 At, float Time, bool Wall)? Fall(Vector3 from, Vector3 vel, float life, Func<float, float, float> ground, Func<Vector3, Vector3, float> wall, float low)
    {
        const float dt = 1f / 30;
        var r = new AirRound { At = from, Vel = vel, Life = life };
        if (!AirMath.Ok(from) || !AirMath.Ok(vel) || !(life > 0)) return null;
        for (int k = 0; k < 300; k++)
        {
            var a = r.At;
            bool alive = AirGuns.Step(ref r, dt);
            var way = r.At - a;
            float floor = ground(r.At.X, r.At.Z);
            if (MathF.Min(a.Y, r.At.Y) < floor + low)
            {
                float w = wall(a, way), g = Ground(a, way, ground);
                if (w >= 0f && !(g >= 0f && g < w)) return (a + way * w, (k + w) * dt, true);
                if (g >= 0f) return (a + way * g, (k + g) * dt, false);
            }
            if (!alive) return null;
        }
        return null;
    }

    /// <summary>The share of a step where it goes under the ground, found by halving; -1: it ends over it.</summary>
    public static float Ground(Vector3 a, Vector3 way, Func<float, float, float> ground)
    {
        var b = a + way;
        if (!(b.Y <= ground(b.X, b.Z))) return -1f;
        float lo = 0f, hi = 1f;
        for (int k = 0; k < 8; k++)
        {
            float mid = (lo + hi) / 2;
            var p = a + way * mid;
            if (p.Y <= ground(p.X, p.Z)) hi = mid; else lo = mid;
        }
        return hi;
    }

    /// <summary>How much of its error the help takes off a round: by the angle off the guns' line and by the miss there would be.</summary>
    public static float Share(float off, float miss, bool aimed = false)
    {
        if (!(off >= 0f) || !(miss >= 0f)) return 0f;
        static float Fade(float x, float full, float none) => Math.Clamp((none - x) / (none - full), 0f, 1f);
        return Strength * (aimed ? MathF.Min(Fade(off, AimFull, AimCone), Fade(miss, AimFullMiss, AimMiss)) : MathF.Min(Fade(off, Full, Cone), Fade(miss, FullMiss, ConeMiss)));
    }

    /// <summary>A round's way turned toward the way that would hit, by the help's share, at most Most.</summary>
    public static Vector3 Bend(Vector3 dir, Vector3 need, float share)
    {
        float angle = AirMath.Angle(dir, need);
        return share > 0f && angle > 1e-6f && AirMath.Ok(need) ? RearGunner.Toward(dir, need, MathF.Min(angle * MathF.Min(share, 1f), Most)) : dir;
    }

    public enum Held { None, Wall, Bystander }

    /// <summary>The enemy the help works for: the one nearest to the guns' line that stands in the open; null: nobody. <paramref name="held"/> says what kept it from one.
    /// <paramref name="wall"/>: the share of a way to the first wall, under 0 for none.</summary>
    public static (Walker Who, float Share)? Pick(Vector3 from, Vector3 own, Vector3 line, GunSet g, int faction, IReadOnlyList<Walker> people, Func<int, bool> enemy,
        Func<Vector3, Vector3, float> wall, out Held held) => Pick(from, own, line, g, faction, people, enemy, enemy, false, wall, out held);

    /// <summary>With no enemy to help with: the one of another side, no <paramref name="friend"/>, that the guns' line rests on, in the open and with nobody of a third side near the way; null: nobody.</summary>
    public static (Walker Who, float Share)? PickAimed(Vector3 from, Vector3 own, Vector3 line, GunSet g, int faction, IReadOnlyList<Walker> people, Func<int, bool> enemy,
        Func<int, bool> friend, Func<Vector3, Vector3, float> wall) => Pick(from, own, line, g, faction, people, enemy, f => !enemy(f) && !friend(f), true, wall, out _);

    static (Walker Who, float Share)? Pick(Vector3 from, Vector3 own, Vector3 line, GunSet g, int faction, IReadOnlyList<Walker> people, Func<int, bool> enemy, Func<int, bool> want, bool aimed,
        Func<Vector3, Vector3, float> wall, out Held held)
    {
        held = Held.None;
        (Walker Who, float Share)? best = null;
        float near = Cone;
        for (int i = 0; i < people.Count; i++)
        {
            var w = people[i];
            var d = w.Feet - from;
            float far = d.LengthSquared();
            // a cheap first look: a third of a radian round the line, the target's own way and the drop counted in later
            if (w.Down || !(far < Range * Range) || !(far > 1f) || Vector3.Dot(d, line) < 0.94f * MathF.Sqrt(far)) continue;
            if (w.Faction == faction || !want(w.Faction)) continue;
            var aim = w.Feet + new Vector3(0, (Low + MathF.Max(w.Top, Low)) / 2, 0);
            if (AirGuns.Lead(from, own, aim, w.Velocity, g.Speed, g.Life) is not { } lead) continue;
            float off = AirMath.Angle(line, lead.Dir), share = Share(off, off * Vector3.Distance(from, aim), aimed);
            if (!(share > 0f) || off >= near) continue;
            if (wall(from, aim - from) >= 0f) { held = Held.Wall; continue; }
            if (Near(people, from, aim, faction, aimed ? f => f == w.Faction || enemy(f) : enemy)) { held = Held.Bystander; continue; }
            (near, best) = (off, (w, share));
        }
        if (best is not null) held = Held.None;
        return best;
    }

    /// <summary>Somebody who is neither of the pilot's side nor an enemy stands close to the way.</summary>
    static bool Near(IReadOnlyList<Walker> people, Vector3 from, Vector3 to, int faction, Func<int, bool> enemy)
    {
        var way = to - from;
        way += Vector3.Normalize(way) * Beyond;
        for (int i = 0; i < people.Count; i++)
        {
            var w = people[i];
            if (Pass(from, way, 1f, w).Off <= Bystander && w.Faction != faction && !enemy(w.Faction)) return true;
        }
        return false;
    }

    /// <summary>Where a step (up to the share <paramref name="limit"/>) comes nearest to a body's line: the share, the distance, the place on the body.</summary>
    public static (float U, float Off, Vector3 On) Pass(Vector3 a, Vector3 way, float limit, in Walker w)
    {
        float low = w.Down ? 0f : Low, high = w.Down ? (w.Radius > Ball ? MathF.Max(Lying, w.Radius) : Lying) : MathF.Max(w.Top, Low);
        // the nearest points of two segments: settled in a few turns between them (each keeps its best, both stay on their line)
        float len2 = MathF.Max(way.LengthSquared(), 1e-6f), u = 0f, h = (low + high) / 2;
        // the body's line stands upright: solve for the flat part exactly when the way is not upright too
        float flat = way.X * way.X + way.Z * way.Z, dx = w.Feet.X - a.X, dz = w.Feet.Z - a.Z;
        if (flat > 1e-6f)
        {
            u = Math.Clamp((dx * way.X + dz * way.Z) / flat, 0f, limit);
            h = Math.Clamp(a.Y + way.Y * u - w.Feet.Y, low, high);
        }
        for (int k = 0; k < 4; k++)
        {
            var on = w.Feet + new Vector3(0, h, 0);
            u = Math.Clamp(Vector3.Dot(on - a, way) / len2, 0f, limit);
            h = Math.Clamp(a.Y + way.Y * u - w.Feet.Y, low, high);
        }
        var body = w.Feet + new Vector3(0, h, 0);
        return (u, Vector3.Distance(a + way * u, body), body);
    }

    /// <summary>The body a step of a round strikes before <paramref name="limit"/>: an enemy within <paramref name="reach"/> of it and not behind a wall, anyone else of another side only
    /// when it goes through the body. The index in <paramref name="people"/>, -1 for none.</summary>
    public static int Strike(Vector3 a, Vector3 way, float limit, float reach, int faction, IReadOnlyList<Walker> people, Func<int, bool> enemy, Func<Vector3, Vector3, float> wall, out float at)
    {
        at = limit;
        int found = -1;
        float off = float.PositiveInfinity;
        var middle = a + way * (limit / 2);
        float round = way.Length() * limit / 2 + MathF.Max(reach, Ball) + High;
        for (int i = 0; i < people.Count; i++)
        {
            var w = people[i];
            float bodyR = MathF.Max(w.Radius, Ball);
            float pad = round + MathF.Max(0f, w.Top - High) + MathF.Max(0f, bodyR - Ball);
            if (MathF.Abs(w.Feet.X - middle.X) > pad || MathF.Abs(w.Feet.Z - middle.Z) > pad || w.Faction == faction) continue;
            var (u, d, on) = Pass(a, way, limit, w);
            if (d > (enemy(w.Faction) ? MathF.Max(reach, bodyR) : bodyR) || d > bodyR && !Open(a + way * u, way, on, wall)) continue;
            if (u > at || u == at && d >= off) continue;
            (at, off, found) = (u, d, i);
        }
        return found;
    }

    /// <summary>Nothing solid between where a round is and a body. Looked at from Back u before that place on the round's way: what it struck may be the very wall between them.</summary>
    static bool Open(Vector3 at, Vector3 way, Vector3 on, Func<Vector3, Vector3, float> wall)
    {
        float len = way.Length();
        if (len > 1e-3f) at -= way / len * MathF.Min(Back, len);
        return !(wall(at, on - at) >= 0f);
    }
    const float Back = 2f;

    /// <summary>A burst's share of a direct hit at a distance from a body.</summary>
    public static float BurstShare(float off, float burst) => burst > 0f && off >= 0f && off < burst ? BurstMost * (1f - off / burst) : 0f;

    /// <summary>The enemies a cannon round's burst at <paramref name="at"/> (it came along <paramref name="way"/>) reaches in the open, with their share of a direct hit (never the one it struck itself).</summary>
    public static void Burst(Vector3 at, Vector3 way, float burst, int struck, int faction, IReadOnlyList<Walker> people, Func<int, bool> enemy, Func<Vector3, Vector3, float> wall, List<(int Index, float Share)> hurt)
    {
        hurt.Clear();
        if (!(burst > 0f) || !AirMath.Ok(at)) return;
        for (int i = 0; i < people.Count && hurt.Count < BurstBodies; i++)
        {
            var w = people[i];
            float extra = MathF.Max(0f, w.Radius - Ball);
            if (i == struck || MathF.Abs(w.Feet.X - at.X) > burst + extra || MathF.Abs(w.Feet.Z - at.Z) > burst + extra || w.Faction == faction || !enemy(w.Faction) && !w.Animal) continue;
            var (_, off, on) = Pass(at, Vector3.Zero, 1f, w);
            if (BurstShare(MathF.Max(0f, off - extra), burst) is > 0f and var share && Open(at, way, on, wall)) hurt.Add((i, share));
        }
    }
}
