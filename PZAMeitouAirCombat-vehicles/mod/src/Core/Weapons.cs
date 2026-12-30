// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// The weapons' rules, pure (no game types): a heat-seeking missile on proportional navigation, and a shell (flak or catapult) on an exact
// parabola with a timed and a proximity fuse. AirSystem feeds them the target's place and velocity each tick and acts on what they report.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>What a weapon's step reports.</summary>
public enum Outcome { Flying, Fused, Timed, Ground, Lost, Spent }

/// <summary>A missile's numbers. Defaults: the brute-force check's envelope (tests\maths\brute_check.py C7), 10 world units to the metre.</summary>
public sealed record MissileSpec
{
    /// <summary>Top speed after the boost, u/s (135 m/s: black-powder war rocket speed, about three times a 150-180 km/h flyer; at the
    /// first 45 m/s it could fire in only 27% of set-ups against those: tests\mathsrute_check.py F1, 2026-12-05).</summary>
    public float TopSpeed { get; init; } = 1350f;
    /// <summary>Share of the top speed it leaves the rail with.</summary>
    public float RailShare { get; init; } = 0.3f;
    /// <summary>Boost acceleration, u/s^2, and how long the motor burns, s.</summary>
    public float Boost { get; init; } = 1350f;
    public float Burn { get; init; } = 3.5f;
    /// <summary>Speed lost per second once the motor is out, u/s^2, and the slowest it flies before it self-destructs.</summary>
    public float Drag { get; init; } = 40f;
    public float MinSpeed { get; init; } = 150f;
    /// <summary>Longest flight, s.</summary>
    public float Life { get; init; } = 9f;
    /// <summary>Navigation constant N and the fastest turn, rad/s.</summary>
    public float Navigation { get; init; } = 4f;
    public float TurnMax { get; init; } = 3f;
    /// <summary>Seeker half-angle, radians (55 degrees), and the range it can lock at, u.</summary>
    public float Cone { get; init; } = 0.96f;
    public float LockRange { get; init; } = 3000f;
    /// <summary>Proximity fuse radius, u.</summary>
    public float Fuse { get; init; } = 25f;
    /// <summary>The warhead: blast radius, u, and damage at the centre (cut + blunt split in AirSystem).</summary>
    public float BlastRadius { get; init; } = 45f;
    public float Damage { get; init; } = 70f;
}

/// <summary>A missile in flight.</summary>
public struct MissileState
{
    public Vector3 Position, Velocity;
    public float Age;
    /// <summary>The seeker sees the target this step.</summary>
    public bool Locked;
    /// <summary>The largest turn rate commanded so far (rad/s), and the closest it has come to the target (u): the log's evidence.</summary>
    public float PeakTurn, ClosestSeen;
    /// <summary>Inertial-only guidance (IOG) memory when laser LOS drops mid-flight: extrapolates and re-locks if the beam returns.</summary>
    public Vector3 LastSeenPos, LastSeenVel;
    public bool HasMemory;
    public float LostAge;
}

public static class Missile
{
    /// <summary>A missile leaving its rail at <paramref name="from"/>, pointed at <paramref name="aim"/> (or lofted for ground TopAttack).</summary>
    public static MissileState Launch(MissileSpec spec, Vector3 from, Vector3 aim, bool topAttack = false, float groundBelowLauncher = float.NaN)
    {
        var dir = topAttack ? LaserRules.LaunchDirection(from, aim, true, groundBelowLauncher) : (aim - from);
        dir = dir.LengthSquared() > 1e-6f && AirMath.Ok(dir) ? Vector3.Normalize(dir) : Vector3.UnitY;
        return new MissileState { Position = from, Velocity = dir * spec.TopSpeed * spec.RailShare, ClosestSeen = float.MaxValue };
    }

    /// <summary>
    /// One step of <paramref name="dt"/> s. The speed follows the motor (boost, then drag); while the target is inside the seeker's cone and lock
    /// range the velocity is turned by APN + optional Ryoo-Cho-Tahk TopAttack BPN (capped at TurnMax, only the part across the velocity turns it);
    /// if <paramref name="target"/> drops out mid-flight after lock (<c>HasMemory</c>), IOG extrapolates up to <c>LaserRules.MaxCoastSeconds * 2</c>
    /// and re-locks automatically when the laser returns inside <c>spec.Cone</c>. Returns Fused, Spent, or Flying.
    /// </summary>
    public static (Outcome What, float Miss, float U) Step(
        ref MissileState m,
        MissileSpec spec,
        Vector3? target,
        Vector3 targetVel,
        float dt,
        Vector3 targetAcc = default,
        bool topAttack = false)
    {
        if (!(dt > 0) || !float.IsFinite(dt)) return (Outcome.Flying, float.MaxValue, 0f);
        dt = MathF.Min(dt, 0.25f);
        float speed = m.Velocity.Length();
        speed = m.Age < spec.Burn ? MathF.Min(spec.TopSpeed, speed + spec.Boost * dt) : speed - spec.Drag * dt;
        if (m.Age >= spec.Life || speed < spec.MinSpeed && m.Age >= spec.Burn) return (Outcome.Spent, float.MaxValue, 0f);
        m.Velocity = m.Velocity.LengthSquared() > 0 ? Vector3.Normalize(m.Velocity) * speed : Vector3.UnitY * speed;

        m.Locked = false;
        Vector3? guidePos = null;
        Vector3 guideVel = Vector3.Zero;
        Vector3 guideAcc = Vector3.Zero;
        bool liveTarget = false;

        if (target is { } tp && AirMath.Ok(tp) && AirMath.Ok(targetVel))
        {
            liveTarget = true;
            guidePos = tp;
            guideVel = targetVel;
            guideAcc = AirMath.Ok(targetAcc) ? targetAcc : Vector3.Zero;
            m.LastSeenPos = tp;
            m.LastSeenVel = targetVel;
            m.HasMemory = true;
            m.LostAge = 0f;
        }
        else if (m.HasMemory && m.LostAge <= LaserRules.MaxCoastSeconds * 2.5f)
        {
            m.LostAge += dt;
            var mem = m.LastSeenPos + m.LastSeenVel * m.LostAge;
            if (AirMath.Ok(mem))
            {
                guidePos = mem;
                guideVel = m.LastSeenVel;
            }
        }

        if (guidePos is { } gp)
        {
            var r = gp - m.Position;
            if (liveTarget) m.ClosestSeen = MathF.Min(m.ClosestSeen, r.Length());
            // During TopAttack midcourse climb, the missile intentionally pitches up above direct LOS up to Cone + 0.45 rad
            float maxCone = topAttack ? MathF.Min(MathF.PI * 0.85f, spec.Cone + 0.55f) : spec.Cone;
            if (r.Length() <= spec.LockRange && AirMath.Angle(m.Velocity, r) <= maxCone)
            {
                m.Locked = liveTarget;
                Steer(ref m, spec, r, guideVel - m.Velocity, guideAcc, topAttack, dt);
            }
            if (liveTarget)
            {
                var (miss, u) = AirMath.Closest(m.Position - gp, (m.Velocity - guideVel) * dt);
                if (miss <= spec.Fuse)
                {
                    m.Position += m.Velocity * (dt * u);
                    m.Age += dt * u;
                    return (Outcome.Fused, miss, u);
                }
            }
        }
        m.Position += m.Velocity * dt;
        m.Age += dt;
        return (Outcome.Flying, float.MaxValue, 0f);
    }

    /// <summary>Pure PN / APN / Ryoo-Cho-Tahk BPN: turn rate across the velocity only, capped at TurnMax.</summary>
    static void Steer(ref MissileState m, MissileSpec spec, Vector3 r, Vector3 vr, Vector3 targetAcc, bool topAttack, float dt)
    {
        if (topAttack || (AirMath.Ok(targetAcc) && targetAcc.LengthSquared() > 1e-4f))
        {
            var gcmd = LaserRules.GuidanceRate(m.Velocity, r, vr, targetAcc, spec.Navigation, spec.TurnMax, topAttack);
            float cmdRate = gcmd.Length();
            if (!float.IsFinite(cmdRate) || !(cmdRate > 0f)) return;
            m.PeakTurn = MathF.Max(m.PeakTurn, MathF.Min(cmdRate, spec.TurnMax));
            m.Velocity = AirMath.Rotate(m.Velocity, gcmd, dt);
            return;
        }
        var (omega, _) = AirMath.LineOfSight(r, vr);
        var cmd = omega * spec.Navigation;
        var along = Vector3.Normalize(m.Velocity);
        cmd -= along * Vector3.Dot(cmd, along);
        float rate = cmd.Length();
        if (!float.IsFinite(rate)) return;
        if (rate > spec.TurnMax) cmd *= spec.TurnMax / rate;
        m.PeakTurn = MathF.Max(m.PeakTurn, MathF.Min(rate, spec.TurnMax));
        m.Velocity = AirMath.Rotate(m.Velocity, cmd, dt);
    }
}

/// <summary>A shell's numbers: flak (fast, flat, timed + proximity fuse) or a catapult stone (slow, lobbed, bursts on the ground).</summary>
public sealed record ShellSpec
{
    /// <summary>Muzzle speed, u/s. Flak 180 m/s (cinematic: real flak flies 650-900 m/s, too fast to see; at the first 70 m/s it could
    /// lead only 18% of set-ups against 150-180 km/h flyers, at 180 m/s all of them: brute_check F2, 2026-12-05).</summary>
    public float Speed { get; init; } = 1800f;
    /// <summary>Proximity fuse radius, u (0: none, a catapult stone).</summary>
    public float Fuse { get; init; } = 30f;
    public float BlastRadius { get; init; } = 60f;
    public float Damage { get; init; } = 25f;   // 0.7.1: was 45 at one shell per 1.5 s; the twin guns now fire one every 0.3 s
    /// <summary>Aim error, radians (one standard deviation of each of two axes across the shot).</summary>
    public float Spread { get; init; } = 0.012f;
    /// <summary>Longest flight, s.</summary>
    public float Life { get; init; } = 12f;

    /// <summary>Its name in notes and counters, and the bursts it makes (AirFrame's Fx kinds): fired, burst in the air or on a body, on the
    /// ground.</summary>
    public string Name { get; init; } = "flak";
    public byte FiredFx { get; init; } = 5;
    public byte BurstFx { get; init; } = 0;
    public byte GroundFx { get; init; } = 2;

    public static readonly ShellSpec Flak = new();
    public static readonly ShellSpec Catapult = new() { Speed = 480f, Fuse = 0f, BlastRadius = 50f, Damage = 60f, Spread = 0.008f, Life = 20f, Name = "stone", FiredFx = 4 };
}

/// <summary>A shell in flight: where it left, its launch velocity, its age and (flak) when its timer bursts it.</summary>
public struct ShellState
{
    public Vector3 From, Launch;
    public float Age, FuseAt;
    public readonly Vector3 Position => AirMath.ShellAt(From, Launch, Age);
}

public static class Shell
{
    /// <summary>
    /// A shell aimed by C3 at a target <paramref name="d"/> away (from <paramref name="from"/>) moving at <paramref name="v"/>; flat (first root) or
    /// lobbed (last root). The aim is then thrown off by two Gaussian angles of <c>Spread</c> (deterministic from <paramref name="key"/>). The
    /// timed fuse is set to the solved meeting time (0: none). Null when no root exists.
    /// </summary>
    public static ShellState? Aim(ShellSpec spec, Vector3 from, Vector3 d, Vector3 v, bool lob, ulong key, bool timed, Vector3 acc = default)
    {
        Span<float> roots = stackalloc float[4];
        int n = AirMath.LeadRoots(d, v, spec.Speed, roots, acc: acc);
        if (n == 0) return null;
        float t = lob ? roots[n - 1] : roots[0];
        var u = AirMath.LaunchFor(d, v, t, acc);
        if (!AirMath.Ok(u)) return null;
        u = Scatter(u, spec.Spread, key);
        return new ShellState { From = from, Launch = u, FuseAt = timed ? t : 0f };
    }

    /// <summary>The aim turned by two independent Gaussian angles (Box-Muller on two hashes of the key), its speed kept.</summary>
    public static Vector3 Scatter(Vector3 u, float spread, ulong key)
    {
        if (!(spread > 0) || u.LengthSquared() <= 0) return u;
        var (g1, g2) = Gauss2(key);
        var f = Vector3.Normalize(u);
        var side = Vector3.Cross(f, MathF.Abs(f.Y) < 0.99f ? Vector3.UnitY : Vector3.UnitX);
        side = Vector3.Normalize(side);
        var up = Vector3.Cross(side, f);
        var v = AirMath.Rotate(u, up * (g1 * spread), 1f);
        return AirMath.Rotate(v, side * (g2 * spread), 1f);
    }

    /// <summary>Two standard normal numbers from a key (SplitMix64, then Box-Muller).</summary>
    public static (float A, float B) Gauss2(ulong key)
    {
        ulong a = Mix(key), b = Mix(a);
        double u1 = ((a >> 11) + 1.0) / 9007199254740993.0, u2 = (b >> 11) / 9007199254740992.0;
        double r = Math.Sqrt(-2.0 * Math.Log(u1));
        return ((float)(r * Math.Cos(2 * Math.PI * u2)), (float)(r * Math.Sin(2 * Math.PI * u2)));
    }

    /// <summary>SplitMix64's finaliser.</summary>
    public static ulong Mix(ulong z)
    {
        z += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    /// <summary>
    /// One step: the proximity fuse along the whole step against the target (when it has one), then the timer. Ground is the caller's (it knows the
    /// terrain). Returns Fused / Timed with the share of the step at the burst, Spent past its life, else Flying.
    /// </summary>
    public static (Outcome What, float Miss, float U) Step(ref ShellState s, ShellSpec spec, Vector3? target, Vector3 targetVel, float dt)
    {
        if (!(dt > 0) || !float.IsFinite(dt)) return (Outcome.Flying, float.MaxValue, 0f);
        dt = MathF.Min(dt, 0.25f);
        if (s.Age >= spec.Life) return (Outcome.Spent, float.MaxValue, 0f);
        var a = s.Position;
        var b = AirMath.ShellAt(s.From, s.Launch, s.Age + dt);
        if (spec.Fuse > 0 && target is { } tp && AirMath.Ok(tp) && AirMath.Ok(targetVel))
        {
            var (miss, u) = AirMath.Closest(a - tp, b - a - targetVel * dt);
            if (miss <= spec.Fuse)
            {
                s.Age += dt * u;
                return (Outcome.Fused, miss, u);
            }
        }
        if (s.FuseAt > 0 && s.Age + dt >= s.FuseAt)
        {
            float u = Math.Clamp((s.FuseAt - s.Age) / dt, 0f, 1f);
            s.Age = s.FuseAt;
            return (Outcome.Timed, float.MaxValue, u);
        }
        s.Age += dt;
        return (Outcome.Flying, float.MaxValue, 0f);
    }
}
