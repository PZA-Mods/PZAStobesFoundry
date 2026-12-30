// Stobe's Foundry by PZA: a ship's deck that craft stand on, take off from and land on, still or under way (2026-12-26). Author: PZA. Licence: GPLv3 or later.
// User 2026-12-26: "have them keep doing their work on the Leviathan ACC". Until now a craft's wheels read only ground that stands still.
//   a deck    a flat outline at one height that moves in a straight line; under it the ship is solid, on it stand boxes (the tower);
//   rolling   on a deck a craft's speed (FlightState.V) is its speed over the deck: the wheels grip the deck, the wings feel that and the deck's own way (the wind over the
//             nose), and the deck carries it along. In the air it is the speed through the air again (ToAir, ToDeck: the same velocity, no jump);
//   catapult  standing at its start at full throttle: an even pull to Safe times the stall speed at the end of the track, whatever the craft weighs;
//   wires     across the slanted lane; a craft that touches down before one and rolls over it is stopped in WireRun. Past the last one nothing holds it: it can go round again.
// Places in the ship's own axes, u (10 to the metre): X left, Y (Z here) ahead, 0,0 the deck's middle. Speeds m/s. No game types, no Random, no clock.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>A straight line on a deck, from where a craft starts along it to where it ends.</summary>
public readonly record struct DeckLine(Vector2 From, Vector2 To)
{
    public float Length => (To - From).Length();
    public Vector2 Way => Vector2.Normalize(To - From);
    /// <summary>Its heading in the ship's axes (0: ahead, + to the left).</summary>
    public double Turn => Math.Atan2(To.X - From.X, To.Y - From.Y);
    /// <summary>A place on the ship as along the line (from its start) and across it, u.</summary>
    public (float Along, float Across) Local(Vector2 p)
    {
        var w = Way;
        var d = p - From;
        return (Vector2.Dot(d, w), d.X * w.Y - d.Y * w.X);
    }
}

/// <summary>What a deck looks like to the wheels: its outline, how far the ship goes down under it, what stands on it, the catapult's track, the landing lane and the wires' places along it.</summary>
public sealed record DeckShape(string Word, Vector2[] Outline, float Depth, HitBox[] Standing, DeckLine Track, DeckLine Lane, float LaneHalf, float[] Wires)
{
    /// <summary>The Elder Leviathan as first drawn (handoff assets\aircombat\carrier-2026-12-26\README.md: outline, tower and lane from its build script): 200 m of deck, 44.5 m over
    /// the water, its middle 100 m from either end. The drawing marks no catapult and no wires: those places are ours.</summary>
    public static readonly DeckShape Elder = new("elder",
        [.. new (float X, float Aft)[] { (-10, 0), (10, 0), (11.5f, 45), (19, 49), (30.5f, 55), (28.5f, 80), (27, 108), (26.5f, 135), (30.5f, 141), (30.5f, 153), (23, 160), (22, 190), (17, 197), (6, 200), (-18, 199), (-21.3f, 194),
            (-21.3f, 165), (-27.5f, 157), (-27.5f, 68), (-25.5f, 65), (-25.5f, 53), (-12.5f, 45) }.Select(p => At(p.X, p.Aft))],
        585f, [Box(-29, -16.8f, 0, 16.2f, 115.2f, 138.8f), Box(-23.1f, -22.1f, 16.2f, 33, 124.5f, 125.5f)],
        new(At(0, 98), At(0, 6)), new(At(-6.4f, 197), At(19.7f, 52)), 86f, [300f, 400f, 500f, 600f]);
    /// <summary>How high its deck is over the water, u.</summary>
    public const float ElderOver = 445f;

    static Vector2 At(float x, float aft) => new(x * 10f, (100f - aft) * 10f);
    static HitBox Box(float x0, float x1, float y0, float y1, float a0, float a1) => new(new((x0 + x1) * 5f, (y0 + y1) * 5f, (100f - (a0 + a1) / 2f) * 10f), new((x1 - x0) * 5f, (y1 - y0) * 5f, (a1 - a0) * 5f), true);

    public bool Holds(Vector2 p)
    {
        bool on = false;
        for (int i = 0, j = Outline.Length - 1; i < Outline.Length; j = i++)
        {
            var (a, b) = (Outline[i], Outline[j]);
            if (a.Y > p.Y != b.Y > p.Y && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X) on = !on;
        }
        return on;
    }
}

/// <summary>A deck in the world: its middle at the deck's height (u), the ship's heading, its speed ahead (m/s).</summary>
public sealed class Deck(int id, DeckShape shape, Vector3 at, double yaw, double speed)
{
    /// <summary>The fastest ship, m/s (some 29 knots).</summary>
    public const double Fastest = 15;
    /// <summary>A wheel this far (u) under the deck still stands on it: the same as for a floor of the game's (Planes.Surface).</summary>
    public const float Step = 10f;
    /// <summary>A landing on a deck may be this much harder than on the ground, m/s: it is flown onto the deck, not floated down.</summary>
    public const double Give = 2;

    public int Id { get; } = id;
    /// <summary>A ship at anchor, on the walking map too; else only a floor for wheels (the console's deck).</summary>
    public bool Moored { get; init; }
    public DeckShape Shape { get; } = shape;
    public Vector3 At { get; private set; } = at;
    public double Yaw { get; } = double.IsFinite(yaw) ? Flight.Wrap(yaw) : 0;
    public double Speed { get; set; } = double.IsFinite(speed) ? Math.Clamp(speed, 0, Fastest) : 0;
    /// <summary>Its velocity over the ground, m/s.</summary>
    public (double X, double Z) Way => (Speed * Math.Sin(Yaw), Speed * Math.Cos(Yaw));

    /// <summary>One tick on. How far it went, metres.</summary>
    public (double X, double Z) Move(double dt)
    {
        if (!(dt > 0) || !double.IsFinite(dt)) return (0, 0);
        dt = Math.Min(dt, 0.1);
        var (x, z) = (Way.X * dt, Way.Z * dt);
        At += new Vector3((float)(x * 10), 0, (float)(z * 10));
        return (x, z);
    }

    public Vector2 Local(float x, float z)
    {
        double s = Math.Sin(Yaw), c = Math.Cos(Yaw), dx = x - At.X, dz = z - At.Z;
        return new((float)(dx * c - dz * s), (float)(dx * s + dz * c));
    }

    public Vector3 Place(Vector2 p)
    {
        double s = Math.Sin(Yaw), c = Math.Cos(Yaw);
        return new((float)(At.X + p.X * c + p.Y * s), At.Y, (float)(At.Z - p.X * s + p.Y * c));
    }

    /// <summary>Its deck carries wheels at this place (they are over it, or a step under it at most).</summary>
    public bool Under(float x, float z, float wheels) => At.Y <= wheels + Step && Shape.Holds(Local(x, z));

    /// <summary>Inside the ship under its deck.</summary>
    public bool Inside(Vector3 p) => p.Y < At.Y - Step && p.Y > At.Y - Shape.Depth && Shape.Holds(Local(p.X, p.Z));

    /// <summary>Where a way through the air meets what stands on the deck: the share of it, -1: nowhere.</summary>
    public float Meets(Vector3 a, Vector3 b) => BoxHit.First(a, b, At, Quaternion.CreateFromAxisAngle(Vector3.UnitY, (float)Yaw), Shape.Standing);

    /// <summary>The deck's own way felt over the nose of a craft standing on it with this heading, m/s.</summary>
    public double Head(double chi) => Speed * Math.Cos(Yaw - chi);

    // ---------------------------------------------------------------- from the air to the deck and back

    /// <summary>Off the deck: what was the speed over it becomes the velocity through the air.</summary>
    public void ToAir(ref FlightState s)
    {
        double x = s.V * Math.Sin(s.Chi) + Way.X, z = s.V * Math.Cos(s.Chi) + Way.Z;
        s.V = Math.Sqrt(x * x + z * z);
        if (s.V > 1) s.Chi = Math.Atan2(x, z);
    }

    /// <summary>On the deck: what is left is the roll ahead over it (the tyres take what goes sideways). How fast it went sideways over it, m/s.</summary>
    public double ToDeck(ref FlightState s)
    {
        double flat = s.V * Math.Cos(s.Gamma), x = flat * Math.Sin(s.Chi) - Way.X, z = flat * Math.Cos(s.Chi) - Way.Z;
        s.V = Math.Max(0, x * Math.Sin(s.Chi) + z * Math.Cos(s.Chi));
        return Math.Abs(x * Math.Cos(s.Chi) - z * Math.Sin(s.Chi));
    }

    // ---------------------------------------------------------------- the catapult

    /// <summary>The speed through the air it gives, in stall speeds; the hardest pull, in g; the climb it lets go with, rad.</summary>
    public const double Safe = 1.25, MostPull = 6, LetGo = 0.05;
    /// <summary>How near its start (u) and how straight along it (rad) a craft must stand.</summary>
    public const float Near = 60f;
    public const double Straight = 0.35;

    public double TrackHeading => Flight.Wrap(Yaw + Shape.Track.Turn);

    /// <summary>It stands ready to be thrown: at the start, along the track, all but still, full throttle, no brakes.</summary>
    public bool Ready(in FlightState s, double throttle, bool brake)
    {
        if (brake || !(throttle >= 0.97) || !(s.V < 1.5) || !(Math.Abs(Flight.Wrap(s.Chi - TrackHeading)) <= Straight)) return false;
        var (along, across) = Shape.Track.Local(Local((float)(s.X * 10), (float)(s.Z * 10)));
        return Math.Abs(along) <= Near && Math.Abs(across) <= Near;
    }

    /// <summary>The pull that brings it to a safe speed on the track that is left, m/s^2.</summary>
    public double Pull(CraftSpec c, in FlightState s)
    {
        double left = Math.Max(20, (Shape.Track.Length - Shape.Track.Local(Local((float)(s.X * 10), (float)(s.Z * 10))).Along) / 10);
        double to = Math.Max(5, Safe * c.Stall(s.H) - Head(TrackHeading));
        return Math.Clamp((to * to - s.V * s.V) / (2 * left), 1, MostPull * Flight.G);
    }

    /// <summary>One tick on the catapult. True: the track ends, it flies (call ToAir).</summary>
    public bool Throw(ref FlightState s, double pull, double dt)
    {
        s.Chi = Flight.Wrap(s.Chi + Math.Clamp(Flight.Wrap(TrackHeading - s.Chi), -Flight.TaxiTurn * dt, Flight.TaxiTurn * dt));
        double v = s.V + pull * dt, mid = (s.V + v) / 2 * dt, way = TrackHeading;
        s.X += mid * Math.Sin(way);
        s.Z += mid * Math.Cos(way);
        (s.V, s.Gamma, s.Bank, s.N) = (v, 0, 0, 1);
        return Shape.Track.Local(Local((float)(s.X * 10), (float)(s.Z * 10))).Along >= Shape.Track.Length;
    }

    // ---------------------------------------------------------------- the wires

    /// <summary>A wire stops a craft in this much deck, m; it only takes one that comes along the lane, rad.</summary>
    public const double WireRun = 60, WireAngle = 0.5;

    /// <summary>The wire (0: the first) a craft's hook rolled over on the way between two places (u, world) with this heading; -1: none.</summary>
    public int Caught(Vector3 a, Vector3 b, double chi)
    {
        if (!(Math.Abs(Flight.Wrap(chi - Yaw - Shape.Lane.Turn)) <= WireAngle)) return -1;
        var (from, _) = Shape.Lane.Local(Local(a.X, a.Z));
        var (to, across) = Shape.Lane.Local(Local(b.X, b.Z));
        if (Math.Abs(across) > Shape.LaneHalf) return -1;
        for (int i = 0; i < Shape.Wires.Length; i++) if (from <= Shape.Wires[i] && to > Shape.Wires[i]) return i;
        return -1;
    }

    /// <summary>How hard the wire pulls a craft it caught at this speed over the deck, m/s^2.</summary>
    public static double Hold(double v) => double.IsFinite(v) ? Math.Max(3, Math.Min(v * v, 4e4) / (2 * WireRun)) : 3;
}
