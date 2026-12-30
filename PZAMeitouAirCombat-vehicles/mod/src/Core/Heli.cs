// Stobe's Foundry by PZA: the helicopter, the pure rules (2026-12-28). Author: PZA. Licence: GPLv3 or later.
// User 2026-12-28, for the armed Iron Spider: "Add it".
//   flight   the rotor always carries it (never a wing): it holds its height and place; asked, it climbs, sinks (slower near the ground), slides, runs ahead to its
//            top speed and turns, on the spot quickly, at speed only as hard as its bank can bend the path; the nose dips while it gathers speed;
//   failing  nobody at the stick: half the lift is left, it sinks and spins;
//   chin gun a turret that keeps to the pilot's aim whatever the craft does, inside what the hull leaves free (measured on the model: level and down all round, up only
//            ahead); it allows for the craft's own speed and the rounds' drop, so they come down where the aim points, Range away.
// The state is the jump jet's (HoverState): a velocity in the world. Metres, seconds, radians for the flight; world units (10 to the metre) for the gun.
// No game types, no Random, no clock.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>A helicopter's moving parts: the rotors' hubs, the turret and its gun, the rocket pods (places in the model's own axes).</summary>
public sealed record HeliKit(string Rotor, Vector3 Hub, string TailRotor, Vector3 TailHub, string Turret, Vector3 TurretAt, string Gun, Vector3 GunAt, string Pod, Vector3[] Pods, string Rocket)
{
    public Matrix4x4 RotorAt(float spin) => Matrix4x4.CreateRotationY(spin) * Matrix4x4.CreateTranslation(Hub);
    /// <summary>The tail rotor turns with the main one, TailGear times as fast.</summary>
    public const float TailGear = 1.3f;
    public Matrix4x4 TailRotorAt(float spin) => Matrix4x4.CreateRotationX(spin * TailGear) * Matrix4x4.CreateTranslation(TailHub);
    public Matrix4x4 TurretPlace(float yaw) => Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(TurretAt);
    /// <summary>The gun tips about its own axis and turns with the turret.</summary>
    public Matrix4x4 GunPlace(float yaw, float pitch) => Matrix4x4.CreateRotationX(-pitch) * Matrix4x4.CreateTranslation(GunAt - TurretAt) * TurretPlace(yaw);
    /// <summary>Where a point of the gun at rest lies with the gun laid (model axes).</summary>
    public Vector3 Laid(Vector3 rest, float yaw, float pitch) => Vector3.Transform(rest - GunAt, GunPlace(yaw, pitch));
}

public static class Heli
{
    /// <summary>Full key: back, sideways, up, down (m/s; ahead: the craft's top speed); the turn on the spot (rad/s) and how fast that builds up (rad/s^2).</summary>
    public const double Back = 30, Side = 35, Up = 15, Down = 15, Turn = 1.6, TurnGain = 3.0, TurnBuild = 6;
    /// <summary>The rotor's most pull, and the most of it along and across (g); across grows from the first at a stand to the second at Fast m/s.</summary>
    public const double Most = 2.4, Along = 0.85, Across = 0.80, AcrossFast = 1.65, Fast = 35, BankRate = 2.6, PitchRate = 2.6, MaxPitch = 0.34;
    /// <summary>Nobody at the stick: the lift left (g), the sink it ends at (m/s) and the spin (rad/s).</summary>
    public const double Left = 0.5, Fall = 18, Spin = 2.5;
    const double Gain = 2.2, UpGain = 5.0, AttitudeGain = 4.2, SpinResponse = 5.5;

    /// <summary>One step. <paramref name="above"/> metres over the ground, <paramref name="dip"/>: cyclic pitch (rad, negative nose-down accelerating,
    /// positive nose-up braking flare). <paramref name="unsteady"/> (0..1): subtle hover sway, stronger when damaged. Tilt-coupled thrust, 2nd-order
    /// attitude inertia, gust swells and autorotation crash spiral inspired by VehicleFramework's FlightDynamics (independent implementation, no dependency).
    /// Nasty input: nothing moves.</summary>
    public static void Step(CraftSpec c, ref HoverState j, ref FlightState s, HoverAsk ask, double above, bool flown, out double dip, double dt = Flight.Tick, double unsteady = 0)
    {
        dip = 0;
        if (!Flight.Ok(s) || !double.IsFinite(j.Vx + j.Vy + j.Vz + j.Yaw + j.Pitch + j.PitchVel + j.BankVel + j.Phase) || !(dt > 0) || !double.IsFinite(dt)) return;
        dt = Math.Min(dt, 0.1);
        static double Unit(double v) => double.IsFinite(v) ? Math.Clamp(v, -1, 1) : 0;
        double sin = Math.Sin(s.Chi), cos = Math.Cos(s.Chi);
        double ahead = j.Vx * sin + j.Vz * cos, left = j.Vx * cos - j.Vz * sin, flat = Math.Sqrt(ahead * ahead + left * left);

        // up and down: a speed to hold, gentler near the ground; without a pilot, autorotation sink drag slows the drop as it spirals down
        double up = flown ? Unit(ask.Up) : -1, most = Math.Min(Down, 1 + 0.5 * Math.Max(0, double.IsFinite(above) ? above : 0));
        double sinkRatio = Math.Max(0, -j.Vy) / Fall;
        double fallLift = Math.Min(1.0, Left + (1.0 - Left) * sinkRatio * sinkRatio * sinkRatio);
        double lift = flown ? 1 + Math.Clamp((up * (up > 0 ? Up : most) - j.Vy) * UpGain / Flight.G, -1.0, 0.85) : fallLift;
        double spare = Math.Sqrt(Math.Max(0, Most * Most - lift * lift));

        // along and across, in g: the drag is carried, the rest closes the gap to what is asked
        double a = flown ? Unit(ask.Ahead) : 0, side = flown ? Unit(ask.Left) * Side : 0, drag = Along * 0.6 / (c.Top * c.Top) * flat;   // times a velocity: 0.27 g at the top speed
        double wantAhead = a > 0 ? a * c.Top : a * Back, bend = Across + (AcrossFast - Across) * Math.Min(1, flat / Fast);
        double wantFwd = flown ? Math.Clamp((wantAhead - ahead) * Gain / Flight.G + drag * ahead, -Along, Along) : 0;
        double wantAcross = flown ? Math.Clamp((side - left) * Gain / Flight.G + drag * left, -bend, bend) : 0;
        double size = Math.Sqrt(wantFwd * wantFwd + wantAcross * wantAcross);
        if (size > spare && size > 0) (wantFwd, wantAcross) = (wantFwd * spare / size, wantAcross * spare / size);

        // lively deterministic hover drift & vertical bob with calm-to-gust swell envelope when unsteady > 0 (0 in pure tests; stronger when damaged)
        double gustFwd = 0, gustSide = 0, gustUp = 0;
        if (flown && unsteady > 0 && double.IsFinite(unsteady))
        {
            double u = Math.Clamp(unsteady, 0, 1);
            j.Phase = (j.Phase + dt) % 628.3185307179586;
            double swell = 0.45 + 0.55 * Math.Pow(0.5 + 0.5 * Math.Sin(Math.Tau * j.Phase / 11.3), 2);
            double amp = (0.065 + 0.16 * u * u) * swell;
            gustFwd = amp * (0.6 * Math.Sin(j.Phase * 1.15) + 0.4 * Math.Sin(j.Phase * 2.4 + 1.1));
            gustSide = amp * (0.6 * Math.Cos(j.Phase * 0.85 + 0.4) + 0.4 * Math.Sin(j.Phase * 2.05));
            gustUp = amp * 0.65 * Math.Sin(j.Phase * 1.55 + 2.0);
        }

        // 2nd-order tilt-coupled rotor disc: pitch/bank angular velocity eases toward target spin; pilotless craft lurches into a crash spiral
        double wantPitch = flown ? -Math.Atan(wantFwd + gustFwd) : -0.32;
        double wantBank = flown ? Math.Atan(wantAcross + gustSide) : 0.48;
        if (!flown && Math.Abs(s.Bank) < 0.05 && Math.Abs(j.BankVel) < 0.05) (j.BankVel, j.PitchVel) = (0.9, -0.35);
        double targetPitchVel = Math.Clamp((wantPitch - j.Pitch) * AttitudeGain, -PitchRate, PitchRate);
        double targetBankVel = Math.Clamp(Flight.Wrap(wantBank - s.Bank) * AttitudeGain, -BankRate, BankRate);
        j.PitchVel += (targetPitchVel - j.PitchVel) * Math.Min(1.0, SpinResponse * dt);
        j.BankVel += (targetBankVel - j.BankVel) * Math.Min(1.0, SpinResponse * dt);
        j.Pitch += Math.Clamp(j.PitchVel * dt, -PitchRate * dt, PitchRate * dt);
        s.Bank = Flight.Wrap(s.Bank + Math.Clamp(j.BankVel * dt, -BankRate * dt, BankRate * dt));

        double fwd = flown ? Math.Clamp(-Math.Tan(j.Pitch), -Along, Along) : 0;
        double across = flown ? Math.Clamp(Math.Tan(s.Bank), -bend, bend) : 0;
        double realSize = Math.Sqrt(fwd * fwd + across * across);
        if (realSize > spare && realSize > 0) (fwd, across) = (fwd * spare / realSize, across * spare / realSize);

        (j.Vx, j.Vy, j.Vz) = (j.Vx + (fwd * sin + across * cos - drag * j.Vx) * Flight.G * dt, j.Vy + (lift - 1 + gustUp) * Flight.G * dt, j.Vz + (fwd * cos - across * sin - drag * j.Vz) * Flight.G * dt);
        s.X += j.Vx * dt;
        s.Z += j.Vz * dt;
        s.H += j.Vy * dt;

        double hardest = Math.Min(Turn, 0.8 * bend * Flight.G / Math.Max(flat, 1));
        double turn = !flown ? Spin : double.IsFinite(ask.Heading) ? Math.Clamp(Flight.Wrap(ask.Heading - s.Chi) * TurnGain, -hardest, hardest) : 0;
        j.Yaw += Math.Clamp(turn - j.Yaw, -TurnBuild * dt, TurnBuild * dt);
        s.Chi = Flight.Wrap(s.Chi + j.Yaw * dt);
        dip = Math.Clamp(0.65 * j.Pitch, -MaxPitch, MaxPitch);
        // the rest of the craft reads speed and climb from here, as from the jump jet's
        flat = Math.Sqrt(j.Vx * j.Vx + j.Vz * j.Vz);
        s.V = Math.Sqrt(flat * flat + j.Vy * j.Vy);
        s.Gamma = s.V > 0.01 ? Math.Atan2(j.Vy, flat) : 0;
        (s.N, s.Stalled, s.StallFor) = (Math.Sqrt(lift * lift + fwd * fwd + across * across), false, 0);
    }

    // ---------------------------------------------------------------- the chin gun

    /// <summary>How fast the gun turns and tips (rad/s), how far down it goes, on the ground too (rad), and where its rounds meet the aim (u).</summary>
    public const float GunTurn = 3f, GunTip = 2.4f, Lowest = -1.0472f, LowestGrounded = -0.3491f, Range = 4000f;

    /// <summary>How far up the gun may point at this turn off the nose (rad): 15 degrees ahead, none from 135 degrees on (the hull: 10 to 15 degrees up from 120, 5 from 150).</summary>
    public static float Highest(float yaw) => 0.2618f * Math.Clamp((2.3562f - MathF.Abs((float)Flight.Wrap(yaw))) / (2.3562f - 1.7453f), 0f, 1f);

    /// <summary>Along the gun, in the craft's axes.</summary>
    public static Vector3 Dir(float yaw, float pitch) => new(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), MathF.Cos(yaw) * MathF.Cos(pitch));

    /// <summary>The way a round must leave a gun <paramref name="off"/> from the craft's middle so that it crosses the aim Range away, over the craft's own speed and its drop.</summary>
    public static Vector3 Line(Vector3 aim, Vector3 off, Vector3 own, float speed)
    {
        float t = Range / MathF.Max(speed, 1f);
        var way = aim;
        for (int k = 0; k < 4; k++)   // the craft's own speed changes how long the round needs
        {
            way = aim * Range - off - own * t - 0.5f * t * t * AirMath.Gravity;
            t = Math.Clamp(way.Length() / MathF.Max(speed, 1f), 0f, 10f);
        }
        return AirMath.Ok(way) && way.LengthSquared() > 1f ? Vector3.Normalize(way) : aim;
    }

    /// <summary>Where to put the aim for a round that must leave along <paramref name="line"/>: the same allowance the other way.</summary>
    public static Vector3 AimFor(Vector3 line, Vector3 own, float speed)
    {
        float s = MathF.Max(speed, 1f);
        return Vector3.Normalize(line + (own + 0.5f * Range / s * AirMath.Gravity) / s);
    }

    /// <summary>One step of the gun toward a way in the craft's axes (null: straight ahead), the short way round, never into the hull or the ground.</summary>
    public static void Lay(ref float yaw, ref float pitch, Vector3? to, bool grounded, float dt)
    {
        if (!float.IsFinite(yaw) || !float.IsFinite(pitch)) (yaw, pitch) = (0f, 0f);
        if (!(dt > 0) || !float.IsFinite(dt)) return;
        dt = MathF.Min(dt, 0.1f);
        float y = 0f, p = 0f;
        if (to is { } d && AirMath.Ok(d) && d.LengthSquared() > 1e-6f)
        {
            float flat = MathF.Sqrt(d.X * d.X + d.Z * d.Z);
            y = flat > 0.02f * d.Length() ? MathF.Atan2(d.X, d.Z) : yaw;   // straight down: it does not spin
            p = MathF.Atan2(d.Y, flat);
        }
        yaw = (float)Flight.Wrap(yaw + Math.Clamp((float)Flight.Wrap(y - yaw), -GunTurn * dt, GunTurn * dt));
        pitch += Math.Clamp(p - pitch, -GunTip * dt, GunTip * dt);
        pitch = Math.Clamp(pitch, grounded ? LowestGrounded : Lowest, Highest(yaw));
    }
}
