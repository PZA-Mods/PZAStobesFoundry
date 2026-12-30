// Stobe's Foundry by PZA: the jump jet's hover, the pure rules (2026-12-25). Author: PZA. Licence: GPLv3 or later.
// User 2026-12-25, for the SF8 Skimmer: "yes, build it with hover from the start". Rules of handoff hover_model.py (checks H1-H5), lift 1.6:
//   the jets   strongest standing still, gone at Fade stall speeds; they hold up what the wing does not carry, and tilt what they have to spare
//              to push, brake and slide (at most Tilt), so jets and wing together always carry the craft in between;
//   hovering   it holds its height and place; asked, it slides, climbs, sinks (slower near the ground) and turns on the spot;
//   to wings   full thrust and tilt, height held, until the wing has it at Out stall speeds; without the helper the pods just go back: too slow, it drops;
//   to hover   too fast for the jets it brakes first (the wing model flies it), then it slows to a stand.
// The craft's motion is a velocity in the world, not a path angle: standing still or sliding sideways has none. Nothing here divides by the speed.
// Metres, seconds, radians; heading 0 = +Z, left positive. No game types, no Random, no clock.
namespace PZA.AirCombat.Meitou;

/// <summary>The moving state while the jets or rotor carry the craft.</summary>
public struct HoverState
{
    public double Vx, Vy, Vz;
    /// <summary>How far the pods are turned back (rad): 0 down, a quarter turn straight back, a little below 0 forward (braking).</summary>
    public double Pods;
    /// <summary>A helicopter's turn (rad/s, Heli.cs).</summary>
    public double Yaw;
    /// <summary>Cyclic pitch angle (rad), 2nd-order pitch/bank angular velocities (rad/s), and deterministic hover-sway phase (s).</summary>
    public double Pitch, PitchVel, BankVel, Phase;
}

/// <summary>What the pilot asks: ahead / left / up in [-1, 1], the heading to turn to, and to go over to the wings (with the helper, or all at once).</summary>
public readonly record struct HoverAsk(double Ahead, double Left, double Up, double Heading, bool ToWings = false, bool Helper = true);

public static class Hover
{
    /// <summary>The jets at a stand (craft weights; must stay under Fade squared), the stall speeds they are gone at, the most sideways pull (g).</summary>
    public const double Most = 1.6, Fade = 1.3, Tilt = 0.45;
    /// <summary>The wing is trusted with this share of its best lift; it takes over (and the jets may) at this many stall speeds.</summary>
    public const double WingShare = 0.9, Out = 1.2;
    /// <summary>Full key: ahead, back, sideways, up, down (m/s); how fast it turns on the spot (rad/s), the pods swing and the craft banks (rad/s).</summary>
    public const double Ahead = 25, Back = 10, Side = 10, Up = 15, Down = 14, Turn = 1.2, PodRate = 1.3, BankRate = 1.2;
    /// <summary>Straight back, and the farthest forward (rad).</summary>
    public const double PodsBack = Math.PI / 2, PodsAhead = -20 * Math.PI / 180;
    /// <summary>Too fast for the jets: what it brakes with (g); the hardest sideways slide the skids take at a touchdown (m/s).</summary>
    public const double AirBrake = 0.45, MaxSlide = 6;
    const double Gain = 1.2, UpGain = 4.0, MostBank = 0.35;

    public static double Jets(CraftSpec c, double v, double h)
    {
        double x = v / (Fade * c.Stall(h));
        return Most * Math.Max(0, 1 - x * x);
    }

    /// <summary>The wing flight's state taken over: the same velocity, the pods still back.</summary>
    public static HoverState From(in FlightState s) => new()
    {
        Vx = s.V * Math.Cos(s.Gamma) * Math.Sin(s.Chi), Vy = s.V * Math.Sin(s.Gamma), Vz = s.V * Math.Cos(s.Gamma) * Math.Cos(s.Chi), Pods = PodsBack,
    };

    /// <summary>Given to the wings: the same speed and path (standing still: along the nose).</summary>
    public static void To(in HoverState j, ref FlightState s)
    {
        double flat = Math.Sqrt(j.Vx * j.Vx + j.Vz * j.Vz);
        s.V = Math.Sqrt(flat * flat + j.Vy * j.Vy);
        s.Gamma = Math.Clamp(s.V > 0.5 ? Math.Atan2(j.Vy, flat) : 0, -Flight.GammaMax, Flight.GammaMax);
        if (flat > 3) s.Chi = Math.Atan2(j.Vx, j.Vz);
        (s.Stalled, s.StallFor) = (false, 0);
    }

    /// <summary>May the jets take it from the wings: slow enough, not on its side.</summary>
    public static bool Ready(CraftSpec c, in FlightState s) => s.V <= Out * c.Stall(s.H) && Math.Abs(Flight.Wrap(s.Bank)) < 0.6;

    /// <summary>One step. <paramref name="above"/> metres over the ground. True: the wings have it from here (call To). Nasty input: nothing moves.
    /// <paramref name="unsteady"/> (0..1): subtle ambient hover sway, stronger when damaged (feel inspired by VehicleFramework's FlightDynamics).</summary>
    public static bool Step(CraftSpec c, ref HoverState j, ref FlightState s, HoverAsk ask, double above, double dt = Flight.Tick, double unsteady = 0)
    {
        if (!Flight.Ok(s) || !double.IsFinite(j.Vx + j.Vy + j.Vz + j.Pods + j.Pitch + j.Phase) || !(dt > 0) || !double.IsFinite(dt)) return false;
        dt = Math.Min(dt, 0.1);
        static double Unit(double v) => double.IsFinite(v) ? Math.Clamp(v, -1, 1) : 0;
        double sin = Math.Sin(s.Chi), cos = Math.Cos(s.Chi);
        double ahead = j.Vx * sin + j.Vz * cos, left = j.Vx * cos - j.Vz * sin, flat = Math.Sqrt(ahead * ahead + left * left);
        double weight = c.Mass * Flight.G, speed = Math.Sqrt(flat * flat + j.Vy * j.Vy);

        // up and down: a speed to hold, gentler near the ground; the wing carries its share, the jets the rest
        double up = Unit(ask.Up), wantUp = up > 0 ? up * Up : up * Math.Min(Down, 1 + 0.5 * Math.Max(0, double.IsFinite(above) ? above : 0));
        double lift = Math.Max(0, 1 + Math.Clamp((wantUp - j.Vy) * UpGain / Flight.G, -0.85, 0.6));
        double wing = Math.Min(lift, WingShare * Math.Max(0, ahead) * Math.Max(0, ahead) / (c.Stall(s.H) * c.Stall(s.H)));
        double jets = Jets(c, flat, s.H), need = Math.Min(lift - wing, jets), spare = Math.Min(Tilt, Math.Sqrt(Math.Max(0, jets * jets - need * need)));

        // along and across, in g: what is asked, inside what the jets have to spare
        double drag = c.Drag(speed, s.H, wing) / weight, thrust = ask.ToWings ? c.Thrust(speed, s.H) / weight : 0;
        double a = Unit(ask.Ahead), wantAhead = a > 0 ? a * Ahead : a * Back;
        double fwd = ask.ToWings ? spare : Math.Clamp((wantAhead - ahead) * Gain / Flight.G, -spare, spare);
        double across = Math.Clamp(((ask.ToWings ? 0 : Unit(ask.Left) * Side) - left) * Gain / Flight.G, -spare, spare);
        double size = Math.Sqrt(fwd * fwd + across * across);
        if (size > spare) (fwd, across) = size > 0 ? (fwd * spare / size, across * spare / size) : (0, 0);

        // subtle hover sway with calm-to-gust swell envelope when unsteady > 0 (0 in pure tests; stronger when damaged)
        double gustFwd = 0, gustSide = 0, gustUp = 0;
        if (unsteady > 0 && double.IsFinite(unsteady) && !ask.ToWings)
        {
            double u = Math.Clamp(unsteady, 0, 1);
            j.Phase = (j.Phase + dt) % 628.3185307179586;
            double swell = 0.35 + 0.65 * Math.Pow(0.5 + 0.5 * Math.Sin(Math.Tau * j.Phase / 11.3), 2);
            double amp = (0.015 + 0.075 * u * u) * swell;
            gustFwd = amp * (0.6 * Math.Sin(j.Phase * 1.1) + 0.4 * Math.Sin(j.Phase * 2.3 + 1.2));
            gustSide = amp * (0.6 * Math.Cos(j.Phase * 0.9 + 0.5) + 0.4 * Math.Sin(j.Phase * 2.1));
            gustUp = amp * 0.45 * Math.Sin(j.Phase * 1.5 + 2.1);
        }

        // the pods show what the jets do; without the helper they simply go back, and what they no longer blow down no longer carries
        double podsTo = Math.Clamp(Math.Atan2(fwd, Math.Max(need, 1e-3)), PodsAhead, PodsBack);
        bool shut = ask.ToWings && !ask.Helper;
        if (shut)
        {
            podsTo = PodsBack;
            double down = Math.Clamp(Math.Cos(j.Pods), 0, 1);
            (need, fwd) = (Math.Min(need, jets * down), Math.Min(spare, jets * Math.Sin(Math.Max(0, j.Pods))) * down);
        }
        j.Pods += Math.Clamp(podsTo - j.Pods, -PodRate * dt, PodRate * dt);
        // 2nd-order damped nose dip on acceleration and nose-up flare on braking in hover
        double pitchTo = ask.ToWings ? 0 : Math.Clamp(-0.45 * Math.Atan(fwd + gustFwd), -0.22, 0.22);
        double wantPitchVel = Math.Clamp((pitchTo - j.Pitch) * 3.5, -BankRate, BankRate);
        j.PitchVel += (wantPitchVel - j.PitchVel) * Math.Min(1.0, 5.0 * dt);
        j.Pitch += Math.Clamp(j.PitchVel * dt, -BankRate * dt, BankRate * dt);

        double pull = fwd + thrust + gustFwd;
        double k = speed > 1e-6 ? drag / speed : 0;   // drag works against the whole velocity
        double ax = (pull * sin + (across + gustSide) * cos - k * j.Vx) * Flight.G, az = (pull * cos - (across + gustSide) * sin - k * j.Vz) * Flight.G, ay = (wing + need - 1 + gustUp - k * j.Vy) * Flight.G;
        (j.Vx, j.Vy, j.Vz) = (j.Vx + ax * dt, j.Vy + ay * dt, j.Vz + az * dt);
        s.X += j.Vx * dt;
        s.Z += j.Vz * dt;
        s.H += j.Vy * dt;

        // it turns on the spot; fast, only as hard as the sideways pull can bend its path
        double most = Turn / Math.Max(1, flat * Turn / (0.35 * Flight.G));
        if (double.IsFinite(ask.Heading)) s.Chi = Flight.Wrap(s.Chi + Math.Clamp(Flight.Wrap(ask.Heading - s.Chi) * 3, -most, most) * dt);
        double bankTo = Math.Clamp(Math.Atan(across + gustSide), -MostBank, MostBank);
        double wantBankVel = Math.Clamp(Flight.Wrap(bankTo - s.Bank) * 3.5, -BankRate, BankRate);
        j.BankVel += (wantBankVel - j.BankVel) * Math.Min(1.0, 5.0 * dt);
        s.Bank = Flight.Wrap(s.Bank + Math.Clamp(j.BankVel * dt, -BankRate * dt, BankRate * dt));
        // the rest of the craft reads speed and climb from here (a readout, a touchdown): never the other way round
        flat = Math.Sqrt(j.Vx * j.Vx + j.Vz * j.Vz);
        s.V = Math.Sqrt(flat * flat + j.Vy * j.Vy);
        s.Gamma = s.V > 0.01 ? Math.Atan2(j.Vy, flat) : 0;
        (s.N, s.Stalled, s.StallFor) = (wing + need, false, 0);
        ahead = j.Vx * Math.Sin(s.Chi) + j.Vz * Math.Cos(s.Chi);
        return shut ? j.Pods >= PodsBack - 1e-6 : ask.ToWings && ahead >= Out * c.Stall(s.H);
    }

    /// <summary>The speed after a step of braking for the hover while still on the wings; it never brakes below what the jets can take over.</summary>
    public static double Brake(CraftSpec c, double v, double h, double dt) => Math.Max(Math.Min(v, 0.97 * Out * c.Stall(h)), v - AirBrake * Flight.G * dt);
}
