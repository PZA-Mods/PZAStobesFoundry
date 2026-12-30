// Stobe's Foundry by PZA: fixed-wing flight, the pure core (slice 1, 2026-12-25). Author: PZA. Licence: GPLv3 or later.
// User 2026-12-25: "we wanna do war thunder aerial combat ... and it gotta work with stobesfoundry anti air and all that".
// The point-mass model of the flight plan (section 6; checked offline by flight_model.py, checks K1-K5, repeated in tests\fuzz "flight.*"):
//   a craft is a point with a speed V, a climb angle, a heading, a bank angle, a height and a load factor n (lift over weight);
//   lift L = n m g with CL never above CLmax; drag D = q S (CD0 W(M) + k CL^2), CD0 solved from the wanted top speed;
//   propeller thrust eta P rho/rho0 / max(V, V0), jet thrust T0 (rho/rho0)^0.7; one midpoint step a tick.
// SI inside (m, s, kg, N, W, radians); the game's units (10 to the metre) only at the edge (FlightSystem). No game types, no physics engine,
// no Random, no clock. Doubles and System.Math: repeatable on one machine; the multiplayer slice must move to the game's strict maths.
// Heading follows F169: heading 0 faces +Z, a growing heading turns toward +X, which is the craft's left (nose +Z, +Y up). A positive bank
// leans the lift to the left, so it grows the heading.
namespace PZA.AirCombat.Meitou;

/// <summary>One craft's figures (plan 6.9). A designer sets the top speed; CD0 comes out of it.</summary>
public sealed class CraftSpec
{
    public string Name { get; }
    /// <summary>kg, m^2, m.</summary>
    public double Mass { get; }
    public double Area { get; }
    public double Span { get; }
    public double ClMax { get; }
    /// <summary>The frame's load limit, g.</summary>
    public double NLimit { get; }
    /// <summary>Level top speed at sea level, m/s.</summary>
    public double Top { get; }
    /// <summary>Propeller: shaft power W, efficiency, and the speed below which thrust is flat (m/s). Jet: Power 0 and Thrust0 N.</summary>
    public double Power { get; }
    public double Thrust0 { get; }
    public double Eta { get; }
    public double V0 { get; }
    public double MCrit { get; }
    /// <summary>Best roll rate rad/s, reached at VRoll m/s.</summary>
    public double Roll { get; }
    public double VRoll { get; }
    /// <summary>Induced drag factor 1 / (pi e AR), and the solved zero-lift drag.</summary>
    public double K { get; }
    public double Cd0 { get; }

    public CraftSpec(string name, double mass, double area, double span, double clmax, double nlim, double top, double power = 0, double thrust = 0,
        double eta = 0.8, double v0 = 25, double e = 0.78, double mcrit = 0.7, double roll = 2.0, double vroll = 60)
    {
        (Name, Mass, Area, Span, ClMax, NLimit, Top, Power, Thrust0, Eta, V0, MCrit, Roll, VRoll) = (name, mass, area, span, clmax, nlim, top, power, thrust, eta, v0, mcrit, roll, vroll);
        K = 1 / (Math.PI * e * span * span / area);
        double q = 0.5 * Flight.Rho0 * top * top, cl = mass * Flight.G / (q * area);
        Cd0 = Thrust(top, 0) / (q * area) / Wave(top) - K * cl * cl / Wave(top);
    }

    /// <summary>Drag rise past the critical Mach number (our own simple law).</summary>
    public double Wave(double v)
    {
        double over = Math.Max(0.0, v / Flight.Sound - MCrit);
        return 1 + 25 * over * over;
    }

    public double Thrust(double v, double h)
    {
        double d = Flight.Rho(h) / Flight.Rho0;
        return Power > 0 ? Eta * Power * d / Math.Max(v, V0) : Thrust0 * Math.Pow(d, 0.7);
    }

    public double Drag(double v, double h, double n)
    {
        double q = 0.5 * Flight.Rho(h) * v * v;
        if (!(q > 1e-9)) return 0;
        double cl = Math.Min(Math.Abs(n) * Mass * Flight.G / (q * Area), ClMax);   // the wing never gives more than CLmax
        return q * Area * (Cd0 * Wave(v) + K * cl * cl);
    }

    /// <summary>The most load the wing can give at this speed and height.</summary>
    public double NAero(double v, double h) => 0.5 * Flight.Rho(h) * v * v * Area * ClMax / (Mass * Flight.G);
    public double NMax(double v, double h) => Math.Min(NLimit, NAero(v, h));
    public double Stall(double h = 0) => Math.Sqrt(2 * Mass * Flight.G / (Flight.Rho(h) * Area * ClMax));
    public double Corner(double h = 0) => Stall(h) * Math.Sqrt(NLimit);
    /// <summary>Spare power, m/s: the climb rate at 1 g.</summary>
    public double Ps(double v, double h, double n = 1) => v * (Thrust(v, h) - Drag(v, h, n)) / (Mass * Flight.G);

    /// <summary>The load it can hold without losing speed.</summary>
    public double NSustained(double v, double h = 0)
    {
        double q = 0.5 * Flight.Rho(h) * v * v;
        double spare = Thrust(v, h) / (q * Area) - Cd0 * Wave(v);
        return spare <= 0 ? 0 : Math.Min(NMax(v, h), Math.Sqrt(spare / K) * q * Area / (Mass * Flight.G));
    }

    /// <summary>Roll rate, rad/s: rises with speed, stiffens when fast (our own law).</summary>
    public double RollRate(double v)
    {
        double x = Math.Max(0, v) / VRoll, stiff = Math.Max(0, v) / (3.2 * VRoll);
        return Roll * Math.Min(1.0, x) / (1 + stiff * stiff * stiff * stiff);
    }
}

/// <summary>The plan's craft. Slice 1 flies the Duster only; the others are here so the table and K1-K5 are checked for all five.</summary>
public static class Crafts
{
    public static readonly CraftSpec Duster = new("Duster", 1000, 33.0, 11.4, 1.6, 4.5, 42.0, power: 92e3, v0: 18, e: 0.75, roll: 1.2, vroll: 30);
    public static readonly CraftSpec ScrapHawk = new("Scrap Hawk", 1900, 14.5, 9.0, 1.4, 7.0, 122.0, power: 670e3, v0: 35, roll: 2.6, vroll: 70);
    public static readonly CraftSpec ScrapStallion = new("Scrap Stallion", 3900, 21.5, 11.3, 1.45, 7.5, 150.0, power: 1050e3, v0: 40, roll: 2.3, vroll: 80);
    public static readonly CraftSpec StobeRam = new("SF104 Stobe Ram", 3400, 11.2, 7.2, 1.15, 6.5, 240.0, thrust: 11000.0, mcrit: 0.74, roll: 2.2, vroll: 120);
    public static readonly CraftSpec OkransLance = new("HN Okran's Lance", 2500, 14.0, 8.4, 1.45, 8.0, 200.0, thrust: 7500.0, e: 0.82, mcrit: 0.70, roll: 3.2, vroll: 100);
    /// <summary>The swarm craft (user 2026-12-25): tiny, two open fans, the hardest turner and the fastest roller, and it dies first.</summary>
    public static readonly CraftSpec DustGnat = new("Dust Gnat", 900, 14.0, 7.0, 1.6, 9.0, 135.0, power: 520e3, v0: 25, roll: 4.5, vroll: 50);
    // the creature planes (user 2026-12-25: "add the creature planes to the game once they're exported"); figures from handoff flight_model.py
    // shown names from the user the same day (SF = Stobe's Foundry, UC = United Cities, HN = Holy Nation); the models and materials keep their working names
    public static readonly CraftSpec Landbat = new("UC Landbat", 3000, 18.0, 10.0, 1.4, 7.0, 185.0, thrust: 8000.0, mcrit: 0.66, roll: 2.4, vroll: 95);
    public static readonly CraftSpec BeakThingHog = new("SF10 Gutterhog", 5600, 26.0, 12.6, 1.6, 6.0, 165.0, thrust: 12500.0, mcrit: 0.62, roll: 1.7, vroll: 85);
    public static readonly CraftSpec SwampRaptorJet = new("SF10 Swamp Raptor", 4800, 26.0, 12.6, 1.4, 8.0, 208.0, thrust: 15000.0, mcrit: 0.70, roll: 2.6, vroll: 100);
    public static readonly CraftSpec OldSwampRaptor = new("SF40 Swamp Raptor", 2400, 20.0, 10.9, 1.5, 7.0, 128.0, power: 720e3, v0: 36, roll: 2.7, vroll: 68);
    public static readonly CraftSpec BeakThingJet = new("SF16 Beak Thing", 4600, 15.5, 8.6, 1.3, 8.0, 232.0, thrust: 19500.0, e: 0.8, mcrit: 0.78, roll: 3.6, vroll: 125);
    public static readonly CraftSpec OldBeakThing = new("SF39 Beak Thing", 2500, 16.5, 9.8, 1.45, 7.0, 145.0, power: 900e3, v0: 38, roll: 3.0, vroll: 75);
    public static readonly CraftSpec BonedogJet = new("SF26 Bonedog", 4200, 17.0, 8.8, 1.4, 8.5, 225.0, thrust: 16500.0, e: 0.8, mcrit: 0.74, roll: 3.4, vroll: 115);
    public static readonly CraftSpec OldBonedog = new("SF51 Bonedog", 2900, 19.0, 10.6, 1.5, 7.5, 136.0, power: 880e3, v0: 38, roll: 2.5, vroll: 75);
    public static readonly CraftSpec Leviathan = new("SF17 Leviathan", 11000, 62.0, 21.5, 1.6, 3.5, 100.0, power: 1800e3, v0: 38, roll: 0.8, vroll: 60);
    /// <summary>The jump jet (user 2026-12-25: "add the skimmer to stobes foundry", "Use alien stats"); its lift jets: Hover.cs.</summary>
    public static readonly CraftSpec Skimmer = new("SF8 Skimmer", 3000, 12.2, 9.0, 1.6, 9.0, 208.0, thrust: 17000.0, e: 0.85, mcrit: 0.78, roll: 4.0, vroll: 80);
    /// <summary>The carrier fighter: wing and span as its model is drawn (26 m^2, 11.6 m); weight, power and speed stand to the SF51's as a big radial-engined
    /// carrier fighter's of the time stand to a P-51's in public figures (5,460 kg, 2,000 hp, 29 m^2): heavier and stronger, a bit slower, off a deck as early.</summary>
    public static readonly CraftSpec BloodSpider = new("SF4 Blood Spider", 3900, 26.0, 11.6, 1.55, 7.5, 132.0, power: 1200e3, v0: 38, roll: 2.4, vroll: 75);
    /// <summary>The helicopter: Heli.cs flies it by its top speed alone; the wing figures only stand in where a craft must have some.</summary>
    public static readonly CraftSpec IronSpider = new("SF24 Iron Spider", 5200, 40.0, 8.2, 1.6, 3.5, 115.0, thrust: 14000.0, roll: 1.8, vroll: 40);
    /// <summary>In Airframe.All's order.</summary>
    public static readonly CraftSpec[] All = [Duster, ScrapHawk, ScrapStallion, StobeRam, OkransLance, DustGnat, Landbat, BeakThingHog, SwampRaptorJet, OldSwampRaptor,
        BeakThingJet, OldBeakThing, BonedogJet, OldBonedog, Leviathan, Skimmer, BloodSpider, IronSpider];
}

/// <summary>How much the helper does (plan 6.4). Simulator (no helper) comes with slice 4.</summary>
public enum Handling : byte { Arcade = 0, Realistic = 1 }

/// <summary>The moving state. Speed m/s, angles rad, height m above sea level, X / Z in metres (the world's X / Z over 10).</summary>
public struct FlightState
{
    public double V, Gamma, Chi, H, X, Z, Bank;
    /// <summary>The load factor flown in the last step.</summary>
    public double N;
    public bool Stalled;
    /// <summary>Seconds the stall still lasts after the pilot stops asking for too much.</summary>
    public double StallFor;
}

/// <summary>What the pilot (the instructor and the keys) asks of one step.</summary>
public readonly record struct FlightAsk(double N, double BankTo, double Throttle, double Yaw = 0)
{
    /// <summary>The airbrake is out.</summary>
    public bool Brake { get; init; }
}

public static class Flight
{
    public const double G = 9.81, Rho0 = 1.225, ScaleH = 8500.0, Sound = 340.0;
    /// <summary>The game's tick.</summary>
    public const double Tick = 1.0 / 30;
    /// <summary>A stalled wing gives this share of its best lift (Realistic); the stall ends once the wing can carry this much of 1 g again.</summary>
    public const double StallDrop = 0.6, StallClear = 1.1;
    /// <summary>A stalled wing's torn-off air, as drag on top of the whole wing's (drag coefficient), how long a stall lasts at least (s), and how far
    /// over the wing's limit counts as too much (a share: a pull at exactly the corner speed is not, whatever the rounding).</summary>
    public const double StallDrag = 0.20, StallHold = 0.35, StallOver = 1e-6;
    /// <summary>The airbrake (2026-12-26, DocValentine: "planes need an airbrake when you hold S at 0 throttle so I can do gun runs/precision bombing"): its drag coefficient on the
    /// wing's area. It works fully from BrakeFull times the stall speed and not at all under BrakeNone times it: alone it never takes a craft into a stall.</summary>
    public const double BrakeDrag = 0.13, BrakeNone = 1.15, BrakeFull = 1.5;
    public static double BrakeShare(double v, double stall) => stall > 0 && double.IsFinite(v) ? Math.Clamp((v / stall - BrakeNone) / (BrakeFull - BrakeNone), 0, 1) : 0;
    /// <summary>The climb angle is kept inside this (slice 1 has no loops: the heading's rate has cos(climb) under it).</summary>
    public const double GammaMax = 1.40;
    /// <summary>The instructor's gain, 1/s: wanted turn rate for each radian of aim error.</summary>
    public const double Kp = 2.0;
    /// <summary>Easy handling (user after the second flight, 2026-12-26: "way too easy to do barrel rolls", "mouse doesn't feel calm"): near the nose the
    /// wanted turn is only this share of Kp, the whole of it from SoftWide rad on; the craft rolls toward its bank at RollEase times what is left (1/s), so it
    /// arrives softly; and it never banks past the horizon for an aim: the lift asked of the bank is at least LiftFloor g upward, and at least LiftLean of the
    /// pull to the side (84 degrees, enough for a level turn at 10 g). What lies below the nose is pushed at, down to PushShare of the frame's limit.</summary>
    public const double SoftShare = 0.35, SoftWide = 0.25, RollEase = 5.0, LiftFloor = 0.7, LiftLean = 0.1, PushShare = 0.4;
    /// <summary>An aim further round than this is turned to as if it were here (rad).</summary>
    const double Behind = 1.75;
    /// <summary>A craft left alone (no aim) keeps this far over the ground (m) and at least this much throttle.</summary>
    public const double AloneOver = 150, AloneThrottle = 0.5;
    /// <summary>Arcade keeps the load under this share of what the wing can give (no stall).</summary>
    public const double ArcadeShare = 0.9;
    /// <summary>The rudder's flat turn at full key, rad/s (fades below the roll speed).</summary>
    public const double RudderRate = 0.25;
    /// <summary>The slowest speed the maths divides by, m/s.</summary>
    const double VFloor = 1.0;

    public static double Rho(double h) => Rho0 * Math.Exp(-(double.IsFinite(h) ? Math.Clamp(h, -2000, 40000) : 0) / ScaleH);

    /// <summary>How fast the rudder at full key turns the craft flat, rad/s. The aim is taken along by as much (FlightView), or the instructor would bank against it.</summary>
    public static double RudderTurn(CraftSpec c, double v) => double.IsFinite(v) ? RudderRate * Math.Clamp(v / c.VRoll, 0, 1) : 0;

    /// <summary>What a craft does while its pilot does not steer: level on, up when the ground is near.</summary>
    public static ((double X, double Y, double Z)? Aim, double Throttle) Alone(double chi, double above, double throttle) =>
        above < AloneOver ? ((Math.Sin(chi), 0.2, Math.Cos(chi)), Math.Max(throttle, 0.9)) : (null, Math.Max(throttle, AloneThrottle));

    /// <summary>Turn rate of a level turn, rad/s.</summary>
    public static double TurnRate(double v, double n) => G * Math.Sqrt(Math.Max(0.0, n * n - 1)) / v;

    /// <summary>The bare model of flight_model.py (K1-K5 are run on this): st = V, climb, heading, height.</summary>
    public static void StepBare(CraftSpec c, ref double v, ref double gam, ref double chi, ref double h, double n, double bank, double dt = Tick,
        double? hFixed = null, bool thrust = true, bool drag = true)
    {
        (double dv, double dg, double dc, double dh) F(double v_, double g_, double h_)
        {
            double hh = hFixed ?? h_;
            double t = thrust ? c.Thrust(v_, hh) : 0, d = drag ? c.Drag(v_, hh, n) : 0;
            return ((t - d) / c.Mass - G * Math.Sin(g_), G / v_ * (n * Math.Cos(bank) - Math.Cos(g_)), G * n * Math.Sin(bank) / (v_ * Math.Cos(g_)), v_ * Math.Sin(g_));
        }
        var k1 = F(v, gam, h);
        var k2 = F(v + 0.5 * dt * k1.dv, gam + 0.5 * dt * k1.dg, h + 0.5 * dt * k1.dh);
        (v, gam, chi, h) = (v + dt * k2.dv, gam + dt * k2.dg, chi + dt * k2.dc, h + dt * k2.dh);
    }

    /// <summary>One airborne step of the game's craft: the roll toward the asked bank at the roll-rate law, the load capped by the wing and the
    /// frame, the stall, then the midpoint step (two half steps over 6 g). Nasty input leaves the state as it was.</summary>
    public static void Step(CraftSpec c, ref FlightState s, FlightAsk ask, Handling level, double dt = Tick)
    {
        if (!Ok(s) || !(dt > 0) || !double.IsFinite(dt)) return;
        dt = Math.Min(dt, 0.1);
        double throttle = double.IsFinite(ask.Throttle) ? Math.Clamp(ask.Throttle, 0, 1) : 0;
        double want = double.IsFinite(ask.N) ? Math.Clamp(ask.N, level == Handling.Arcade ? -PushShare * c.NLimit : -1.0, c.NLimit) : 1.0;
        double v = Math.Max(s.V, VFloor), aero = c.NAero(v, s.H);
        double n, torn = 0, held;   // held: the load the wing is worked at, which its drag comes from
        if (level == Handling.Arcade)
        {
            n = held = Math.Clamp(want, -ArcadeShare * aero, ArcadeShare * aero);
            (s.Stalled, s.StallFor) = (false, 0);
        }
        else
        {
            // too slow to carry itself and still asked for all the wing has: that is a stall too (the instructor never asks for more)
            if (Math.Abs(want) > aero * (1 + StallOver) || aero < 1 && want >= aero - 1e-9) (s.Stalled, s.StallFor) = (true, StallHold);
            else
            {
                s.StallFor = double.IsFinite(s.StallFor) ? Math.Clamp(s.StallFor - dt, 0, StallHold) : 0;
                if (aero >= StallClear && s.StallFor <= 1e-9) s.Stalled = false;
            }
            held = Math.Clamp(want, -aero, aero);
            // stalled it carries less and drags more: the whole wing's drag and the torn-off air's, not the drag of the little it still carries
            (n, torn) = s.Stalled ? (held * StallDrop, StallDrag) : (held, 0);
        }
        if (ask.Brake) torn += BrakeDrag * BrakeShare(v, c.Stall(s.H));
        // roll: at the law's rate, half of it while stalled
        double p = c.RollRate(v) * (s.Stalled ? 0.5 : 1.0);
        double to = double.IsFinite(ask.BankTo) ? ask.BankTo : 0;
        s.Bank = Wrap(s.Bank + Math.Clamp(Wrap(to - s.Bank), -p * dt, p * dt));
        double yaw = (double.IsFinite(ask.Yaw) ? Math.Clamp(ask.Yaw, -1, 1) : 0) * RudderTurn(c, v);

        int parts = Math.Abs(n) > 6 ? 2 : 1;
        double h = dt / parts;
        for (int i = 0; i < parts; i++)
        {
            var k1 = Rates(c, s.V, s.Gamma, s.Chi, s.H, n, s.Bank, throttle, yaw, held, torn);
            var k2 = Rates(c, s.V + 0.5 * h * k1.dv, s.Gamma + 0.5 * h * k1.dg, s.Chi + 0.5 * h * k1.dc, s.H + 0.5 * h * k1.dh, n, s.Bank, throttle, yaw, held, torn);
            s.V = Math.Max(0, s.V + h * k2.dv);
            s.Gamma = Math.Clamp(s.Gamma + h * k2.dg, -GammaMax, GammaMax);
            s.Chi = Wrap(s.Chi + h * k2.dc);
            s.H += h * k2.dh;
            s.X += h * k2.dx;
            s.Z += h * k2.dz;
        }
        s.N = n;
    }

    static (double dv, double dg, double dc, double dh, double dx, double dz) Rates(CraftSpec c, double v, double gam, double chi, double h, double n,
        double bank, double throttle, double yaw, double held, double torn)
    {
        double vv = Math.Max(v, VFloor), cg = Math.Max(Math.Cos(gam), 0.05);
        double t = throttle * c.Thrust(vv, h), d = c.Drag(vv, h, held) + torn * 0.5 * Rho(h) * vv * vv * c.Area;
        return ((t - d) / c.Mass - G * Math.Sin(gam), G / vv * (n * Math.Cos(bank) - Math.Cos(gam)), G * n * Math.Sin(bank) / (vv * cg) + yaw,
            v * Math.Sin(gam), v * Math.Cos(gam) * Math.Sin(chi), v * Math.Cos(gam) * Math.Cos(chi));
    }

    /// <summary>The mouse-aim instructor (plan 6.4). <paramref name="aim"/> is the direction the pilot points at (any length; world axes, +Y
    /// up); null or nasty: hold the heading, wings level. Keys: pitch and roll in [-1, 1] on top (pitch up to 2 g either way; roll:
    /// Arcade rolls on while it is held, Realistic a radian of bank). The answer's load is the part of the wanted lift that the wings can give at the bank they have now, so the craft
    /// rolls first and pulls as the wings come round; it never asks for more than the wing or the frame gives (the G limiter).</summary>
    public static FlightAsk Instructor(CraftSpec c, in FlightState s, (double X, double Y, double Z)? aim, double throttle, Handling level,
        double pitchKey = 0, double rollKey = 0, double yawKey = 0)
    {
        double v = Math.Max(s.V, VFloor);
        double cg = Math.Cos(s.Gamma), sg = Math.Sin(s.Gamma), sc = Math.Sin(s.Chi), cc = Math.Cos(s.Chi);
        // the velocity's direction, the "up" square to it and the "left" square to both
        (double X, double Y, double Z) f = (cg * sc, sg, cg * cc), up = (-sg * sc, cg, -sg * cc), left = (cc, 0, -sc);
        double ax = 0, ay = 0, az = 0;   // the wanted turn, as an acceleration square to the velocity, m/s^2
        double nmax = c.NMax(v, s.H) * (level == Handling.Arcade ? ArcadeShare : 1.0);
        if (aim is { } a && double.IsFinite(a.X + a.Y + a.Z) && a.X * a.X + a.Y * a.Y + a.Z * a.Z > 1e-12)
        {
            double len = Math.Sqrt(a.X * a.X + a.Y * a.Y + a.Z * a.Z);
            (a.X, a.Y, a.Z) = (a.X / len, a.Y / len, a.Z / len);
            if (level == Handling.Arcade && a.X * a.X + a.Z * a.Z > 1e-6)
            {
                // an aim behind the wings: a level turn to its side first (over or under the tail there is no loop to fly); dead astern, the side it banks to already
                double round = Wrap(Math.Atan2(a.X, a.Z) - s.Chi), flat = Math.Sqrt(a.X * a.X + a.Z * a.Z);
                if (Math.Abs(round) > Behind)
                {
                    double to = s.Chi + Behind * (Math.Abs(round) > 2.8 && Math.Abs(s.Bank) > 0.3 ? Math.Sign(s.Bank) : Math.Sign(round));
                    (a.X, a.Z) = (flat * Math.Sin(to), flat * Math.Cos(to));
                }
            }
            double along = Math.Clamp(a.X * f.X + a.Y * f.Y + a.Z * f.Z, -1, 1);
            double px = a.X - along * f.X, py = a.Y - along * f.Y, pz = a.Z - along * f.Z, pl = Math.Sqrt(px * px + py * py + pz * pz);
            if (pl < 1e-9) (px, py, pz, pl) = (left.X, left.Y, left.Z, 1);   // dead astern: turn left
            double e = Math.Acos(along);
            double soft = level == Handling.Arcade ? SoftShare + (1 - SoftShare) * Math.Min(1, e / SoftWide) : 1;
            double w = Math.Min(Kp * soft * e, TurnRate(v, Math.Max(1.0, nmax)) + G / v);   // omega at n_max (plus the 1 g a pull-up has to spare)
            double acc = w * v / pl;
            (ax, ay, az) = (px * acc, py * acc, pz * acc);
        }
        else
        {
            // no aim: level off (an acceleration that takes the climb angle to zero)
            double acc = Math.Clamp(-s.Gamma * Kp, -1, 1) * v * 0.5;
            (ax, ay, az) = (up.X * acc, up.Y * acc, up.Z * acc);
        }
        // the lift must also carry the part of gravity square to the velocity: g cos(climb) along "up"
        double lu = ax * up.X + ay * up.Y + az * up.Z + G * cg + (double.IsFinite(pitchKey) ? Math.Clamp(pitchKey, -1, 1) : 0) * 2 * G;
        double ll = ax * left.X + ay * left.Y + az * left.Z;
        double size = Math.Sqrt(lu * lu + ll * ll);
        double bankTo, key = double.IsFinite(rollKey) ? Math.Clamp(rollKey, -1, 1) : 0, least = -1;
        if (level == Handling.Arcade)
        {
            // the roll key rolls for as long as it is held, right over if the pilot wants; an aim never does
            // (pushing, a bank works the wrong way round: what lies mostly below is pushed at with the wings level, what lies mostly aside is banked to first)
            double aside = lu < 0 ? Math.Clamp((Math.Abs(ll) / -lu - 0.4) / 0.6, 0, 1) : 1, level0 = Math.Max(0, 1 - Math.Abs(s.Bank) / 0.45);
            bankTo = key != 0 ? s.Bank + key : s.Bank + Wrap(Math.Atan2(ll * aside, Math.Max(lu, Math.Max(LiftFloor * G, LiftLean * Math.Abs(ll)))) - s.Bank) * Math.Min(1, RollEase * Tick);
            least = -Math.Min(Math.Min(PushShare * c.NLimit, Math.Max(nmax, 0)), Math.Max(-lu / G * level0, key != 0 ? 1.2 : 0));
            if (least > 0) least = 0;
        }
        else if (lu < 0 && size < G) bankTo = Math.Atan2(ll, G);   // a gentle push: no roll on the back for it
        else bankTo = Math.Atan2(ll, lu);
        if (level != Handling.Arcade) bankTo += key;
        // what the wings give of it at the bank they have
        double n = (lu * Math.Cos(s.Bank) + ll * Math.Sin(s.Bank)) / G;
        n = Math.Clamp(n, least, Math.Max(nmax, 0));
        if (level == Handling.Realistic && double.IsFinite(pitchKey) && pitchKey > 0) n += Math.Min(pitchKey, 1) * 1.5;   // the key pulls through the limiter: a stall
        return new FlightAsk(n, Wrap(bankTo), throttle, yawKey);
    }

    /// <summary>The nose over the path, rad: a wing that works harder stands steeper to the air.</summary>
    public static double Nose(CraftSpec c, in FlightState s) => Math.Clamp(0.22 * s.N / Math.Max(0.2, c.NAero(Math.Max(1, s.V), s.H)), -0.2, 0.22) - 0.05;

    /// <summary>How fast the nose's correction follows the craft's attitude, 1/s. At once, it swings with the bank and drives the bank: the jets
    /// then rocked for ever on a steady aim (found by the fuzz, 2026-12-25).</summary>
    public static double LeanEase = 1.5;

    /// <summary>Where the path must go so that the nose (standing <paramref name="nose"/> over it, toward <paramref name="up"/>) points along
    /// <paramref name="aim"/>: with fixed guns the pilot aims the nose, not the path. <paramref name="lean"/> is the eased correction, kept by the caller.</summary>
    public static (double X, double Y, double Z) PathFor((double X, double Y, double Z) aim, (double X, double Y, double Z) up, double nose, ref (double X, double Y, double Z) lean, double dt = Tick)
    {
        double len = Math.Sqrt(aim.X * aim.X + aim.Y * aim.Y + aim.Z * aim.Z), k = Math.Tan(Math.Clamp(nose, -0.3, 0.3)), f = Math.Min(1, LeanEase * dt);
        var next = (X: lean.X + (up.X * k - lean.X) * f, Y: lean.Y + (up.Y * k - lean.Y) * f, Z: lean.Z + (up.Z * k - lean.Z) * f);
        lean = double.IsFinite(next.X + next.Y + next.Z) ? next : (0, 0, 0);
        return double.IsFinite(len) ? (aim.X - lean.X * len, aim.Y - lean.Y * len, aim.Z - lean.Z * len) : aim;
    }

    // ---------------------------------------------------------------- the ground

    /// <summary>Rolling and braking friction (share of the weight left on the wheels).</summary>
    public const double RollFriction = 0.04, BrakeFriction = 0.35;
    /// <summary>The hardest touchdown the gear takes: sink m/s, bank rad, and the steepest ground under the wheels (rise over run).</summary>
    public const double MaxSink = 3.5, MaxTouchBank = 0.35, MaxSlope = 0.35;
    /// <summary>It leaves the ground at this share of the stall speed when the pilot asks to climb.</summary>
    public const double LiftOff = 1.08;
    /// <summary>Easy handling: with full throttle every craft lifts off within this run, m (see RunPush).</summary>
    public const double RunLength = 400;

    /// <summary>Easy handling's help on the take-off roll, m/s^2: the steady gain in speed that reaches the lift-off speed within RunLength at full throttle,
    /// none at half throttle or less, less on a steep rise. A craft whose own engine does better gets nothing. (First flight, 2026-12-25: "One of the jets
    /// I flew, it like, never took off the ground": the Ram needs a kilometre of flat ground by its own thrust, and Kenshi has few.)</summary>
    public static double RunPush(CraftSpec c, double h, double throttle, double slope)
    {
        double to = LiftOff * c.Stall(h), share = double.IsFinite(throttle) ? Math.Clamp(2 * throttle - 1, 0, 1) : 0;
        return Math.Max(0, share * to * to / (2 * RunLength) - G * Math.Max(0, (double.IsFinite(slope) ? slope : 0) - 0.12));
    }

    /// <summary>Easy handling: the brakes stop every craft within this run from a touchdown at up to 1.15 times its stall speed, m (2026-12-26, with the runways).</summary>
    public const double StopLength = 250;
    /// <summary>With the brakes on, the share of its lift a wing keeps: the nose is down and the weight is on the wheels. Without it the brakes had nothing to grip with until far
    /// under the stall speed, and a jet rolled on for a kilometre or two.</summary>
    public const double BrakedLift = 0.3;

    /// <summary>Easy handling's help for the brakes, m/s^2: at least this much slower each second (StopLength).</summary>
    public static double StopPull(CraftSpec c, double h) { double v = 1.15 * c.Stall(h); return v * v / (2 * StopLength); }

    /// <summary>How fast it steers on its wheels, rad/s.</summary>
    public const double TaxiTurn = 0.9;

    /// <summary>How far a tail wheel is down while rolling: 1 standing, 0 from 70% of the stall speed on.</summary>
    public static double TailDown(CraftSpec c, double v, double h)
    {
        double x = double.IsFinite(v) ? Math.Clamp(1 - v / (0.7 * c.Stall(h)), 0, 1) : 0;
        return x * x * (3 - 2 * x);
    }

    public enum Touch : byte { Roll, Crash }

    /// <summary>Touching the ground: it rolls on when it came down gently, near level and on ground that is not too steep.</summary>
    public static Touch TouchDown(double sink, double bank, double slope) =>
        double.IsFinite(sink + bank + slope) && sink <= MaxSink && Math.Abs(Wrap(bank)) <= MaxTouchBank && Math.Abs(slope) <= MaxSlope ? Touch.Roll : Touch.Crash;

    /// <summary>One step on the wheels (the take-off and landing roll): thrust, drag, friction on the weight the wings do not carry, the
    /// slope's pull; it steers toward <paramref name="headingTo"/> and stays on the ground. True when it lifts off this step (fast enough
    /// and asked to climb). The caller keeps the height on the ground. <paramref name="push"/>: its speed grows at least this fast (RunPush); <paramref name="stop"/>: the brakes slow it at least this fast (StopPull);
    /// <paramref name="head"/>: the wind over the nose, m/s: on a ship under way V is the speed over its deck and the wings feel both (Core\Deck.cs).</summary>
    public static bool GroundStep(CraftSpec c, ref FlightState s, double throttle, bool brake, double headingTo, bool wantClimb, double slope, double dt = Tick, double push = 0, double stop = 0, double head = 0)
    {
        if (!Ok(s) || !(dt > 0) || !double.IsFinite(dt)) return false;
        dt = Math.Min(dt, 0.1);
        throttle = double.IsFinite(throttle) ? Math.Clamp(throttle, 0, 1) : 0;
        slope = double.IsFinite(slope) ? Math.Clamp(slope, -1, 1) : 0;
        head = double.IsFinite(head) ? head : 0;
        double v = Math.Max(s.V, 0), air = Math.Max(0, v + head), lift = Math.Min(1.0, c.NAero(air, s.H));
        double mu = brake ? BrakeFriction : RollFriction;
        double a = (throttle * c.Thrust(air, s.H) - c.Drag(air, s.H, lift)) / c.Mass - G * slope;
        double grip = mu * G * (1 - (brake ? BrakedLift * lift : lift));
        // friction only ever slows it: it never drives the craft backward
        double v1 = v + a * dt;
        v1 = v1 > 0 ? Math.Max(0, v1 - grip * dt) : 0;
        if (!brake && push > 0 && double.IsFinite(push)) v1 = Math.Max(v1, v + Math.Min(push, 2 * G) * dt);
        if (brake && stop > 0 && double.IsFinite(stop)) v1 = Math.Min(v1, Math.Max(0, v - Math.Min(stop, 2 * G) * dt));
        double turn = TaxiTurn * Math.Min(1.0, v / 3.0);
        if (double.IsFinite(headingTo)) s.Chi = Wrap(s.Chi + Math.Clamp(Wrap(headingTo - s.Chi), -turn * dt, turn * dt));
        double mid = 0.5 * (v + v1);
        s.X += mid * Math.Sin(s.Chi) * dt;
        s.Z += mid * Math.Cos(s.Chi) * dt;
        (s.V, s.Gamma, s.Bank, s.N, s.Stalled, s.StallFor) = (v1, 0, 0, lift, false, 0);
        return wantClimb && v1 + head >= LiftOff * c.Stall(s.H);
    }

    /// <summary>The soft turn-back at the world's edge: past <paramref name="soft"/> metres from the centre on X or Z the aim is taken over
    /// and points home (level). Null inside.</summary>
    public static (double X, double Y, double Z)? EdgeAim(double x, double z, double soft)
    {
        if (!double.IsFinite(x + z)) return (0, 0, 1);
        if (Math.Abs(x) <= soft && Math.Abs(z) <= soft) return null;
        double len = Math.Sqrt(x * x + z * z);
        return (-x / len, 0, -z / len);
    }

    /// <summary>A state the maths may step: finite and inside sane bounds (speed under 2 km/s, the place inside a 10,000 km box).</summary>
    public static bool Ok(in FlightState s) => double.IsFinite(s.V + s.Gamma + s.Chi + s.H + s.X + s.Z + s.Bank) && s.V >= 0 && s.V <= 2000
        && Math.Abs(s.H) <= 1e5 && Math.Abs(s.X) <= 1e7 && Math.Abs(s.Z) <= 1e7;

    /// <summary>An angle in (-pi, pi].</summary>
    public static double Wrap(double a)
    {
        if (!double.IsFinite(a)) return 0;
        a %= 2 * Math.PI;
        return a > Math.PI ? a - 2 * Math.PI : a <= -Math.PI ? a + 2 * Math.PI : a;
    }
}
