// Stobe's Foundry by PZA: the pilot of an air strike that somebody on the ground called in (2026-12-27). Author: PZA. Licence: GPLv3 or later.
// User 2026-12-27: "we'll need a way, via Foundry, to call in CAS/other air strikes from these vehicles. So the AI needs to get worked out".
// Nobody sits in the craft. The pilot has only what a player has: the aim, the throttle, the trigger and the bomb button; the craft flies by Core\Flight.cs.
//   In      onto the run-in line, which passes the spot sideways to the caller, so what falls short or long falls beside them and not on them;
//   Attack  guns and rockets: down at the spot, fire inside the range, pull out while there is still room; bombs: level over it, let go so that the
//           middle of the stick meets it;
//   Off     straight on and up, until there is room to turn; then In again from the other side;
//   Home    after the last pass, with nothing left, hurt or called back: away; Gone: out of sight, the craft is taken away.
// It never lets go with a friend too near the spot, or (bombs) with the fall itself too near one: the pass is flown without firing and said.
// The ground ahead is looked at every tick in every leg. World units (10 to the metre), seconds, m/s for the craft's speed. No game types, no Random, no clock.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

public enum StrikeKind : byte { Guns = 0, Rockets = 1, Bombs = 2 }

/// <summary>A strike under way. <see cref="Way"/> is the run-in's heading, turned round after each pass.</summary>
public struct StrikeRun
{
    public enum Leg : byte { In, Attack, Off, Home, Gone }
    public StrikeKind Kind;
    public Vector3 Target;
    public double Way;
    public Leg Now;
    /// <summary>Passes flown, those of them without a shot because a friend stood too near, and how many it was asked for.</summary>
    public int Passes, Held, Asked;
    /// <summary>It fired on this pass; it held its fire on this pass; it turned for home early (hurt, or called back).</summary>
    public bool Fired, Holding, Early;
    /// <summary>Seconds in this leg.</summary>
    public float Clock;
    /// <summary>What the pilot adds to the aim because the nose trails it (a pilot sees where the guns point and corrects).</summary>
    public Vector3 Trim;
}

/// <summary>What the pilot knows this tick. <paramref name="Left"/>: rounds, rockets or bombs left. <paramref name="Line"/>: the way the guns or the rockets
/// point now. <paramref name="Falls"/>: where a bomb let go now would land.
/// <paramref name="Ground"/>: the ground's height (NaN: not known). <paramref name="Friend"/>: how far the nearest friend stands from a place.</summary>
public readonly record struct StrikeSense(Vector3 At, Vector3 Vel, double Speed, float Health, int Left, Vector3 Line, Vector3? Falls, Func<float, float, float> Ground, Func<Vector3, float> Friend, bool Recalled = false);

public readonly record struct StrikeAsk(Vector3 Aim, double Throttle, bool Brake, bool Fire, bool Drop);

public static class StrikePilot
{
    /// <summary>Heights over the target on the way in: a gun run's start, a bomb run's (its own blast stays under it).</summary>
    public const float High = 5500f, Level = 1800f;
    /// <summary>The steepness it goes down at (rad), and the least height over the ground it plans to pull out at.</summary>
    public const float Dive = 0.45f, Floor = 250f;
    /// <summary>The farthest it fires from: guns, rockets.</summary>
    public const float GunReach = 7000f, RocketReach = 9000f;
    /// <summary>How far off the nose may be when it fires (u at the spot).</summary>
    public const float GunMiss = 35f, RocketMiss = 35f;
    /// <summary>How far beside the spot a bomb may land and still be let go.</summary>
    public const float BombMiss = 250f;
    /// <summary>The nearest a friend may stand to the spot, or to where it would land.</summary>
    public static float Safe(StrikeKind k) => k switch { StrikeKind.Guns => 400f, StrikeKind.Rockets => 400f, _ => 600f };
    /// <summary>Under this share of its health it goes home.</summary>
    public const float Hurt = 0.35f;
    /// <summary>How far it flies away before it is gone, and the longest any leg may last (s): a strike always ends.</summary>
    public const float Away = 45000f, Longest = 150f;

    /// <summary>How far out it appears, and how long until its first pass is flown (s).</summary>
    public static float Start(CraftSpec c) => Room(c) + 15000f;
    public static float Eta(CraftSpec c) => Start(c) / ((float)Cruise(c) * Planes.U);
    /// <summary>The craft that comes for each kind (Airframe words), the seconds until the next can be called, and how far from the caller the spot may be.</summary>
    public static string Craft(StrikeKind k) => k switch { StrikeKind.Guns => "gutterhog", StrikeKind.Rockets => "bloodspider", _ => "leviathan" };
    public const float Wait = 90f, Reach = 20000f;
    public const int Passes = 2;

    /// <summary>Whether the spot is near enough to call for.</summary>
    public static bool Near(Vector3 caller, Vector3 spot) => Vector2.Distance(new(caller.X, caller.Z), new(spot.X, spot.Z)) <= Reach;

    public static double Cruise(CraftSpec c) => Math.Clamp(0.62 * c.Top, 1.6 * c.Stall(), 115);
    /// <summary>The room a turn needs at that speed (u), at a load the craft can hold.</summary>
    public static float Turn(CraftSpec c)
    {
        double v = Cruise(c), n = Math.Clamp(0.8 * c.NSustained(v), 1.5, 4);
        return (float)(v * v / (Flight.G * Math.Sqrt(n * n - 1)) * Planes.U);
    }
    /// <summary>How far before the spot a pass begins: the turn, straightening out, then the attack.</summary>
    public static float Room(CraftSpec c) => 3f * Turn(c) + 9f * (float)Cruise(c) * Planes.U + 10000f;

    /// <summary>The run-in for a caller at <paramref name="caller"/>: sideways to the line from them to the spot, of the two ways the one the craft comes from its side on.</summary>
    public static double WayFor(Vector3 caller, Vector3 target, Vector3 from)
    {
        var to = target - caller;
        double chi = new Vector2(to.X, to.Z).Length() > 1f ? Math.Atan2(to.X, to.Z) + Math.PI / 2 : 0;
        var way = new Vector3((float)Math.Sin(chi), 0, (float)Math.Cos(chi));
        return Flight.Wrap(Vector3.Dot(target - from, way) >= 0 ? chi : chi + Math.PI);
    }

    public static StrikeRun Call(StrikeKind kind, Vector3 target, double way, int passes) => new() { Kind = kind, Target = target, Way = way, Asked = Math.Clamp(passes, 1, 6) };

    /// <summary>What the pilot does this tick.</summary>
    public static StrikeAsk Fly(ref StrikeRun r, CraftSpec c, GunSet g, in StrikeSense s, float dt)
    {
        r.Clock += dt;
        double cruise = Cruise(c);
        var way = new Vector3((float)Math.Sin(r.Way), 0, (float)Math.Cos(r.Way));
        var off = s.At - r.Target;
        float along = off.X * way.X + off.Z * way.Z;
        void To(ref StrikeRun q, StrikeRun.Leg leg) { q.Now = leg; q.Clock = 0; }

        if (r.Now < StrikeRun.Leg.Home && (s.Health < Hurt || s.Recalled || r.Clock > Longest)) { r.Early = true; To(ref r, StrikeRun.Leg.Home); }
        switch (r.Now)
        {
            case StrikeRun.Leg.In:
            {
                // toward a point on the line some way ahead of it; the line first, then the height
                float ahead = MathF.Max(1.2f * Turn(c), 3f * (float)s.Speed * Planes.U), want = r.Kind == StrikeKind.Bombs ? Level : High;
                var on = r.Target + way * MathF.Min(along + ahead, r.Kind == StrikeKind.Bombs ? along + ahead : 0f);
                if (along > 0f) { To(ref r, StrikeRun.Leg.Off); goto case StrikeRun.Leg.Off; }   // missed the way in: round again, no pass counted
                float beside = MathF.Abs(off.X * way.Z - off.Z * way.X), flat = new Vector2(off.X, off.Z).Length();
                double facing = Math.Abs(Flight.Wrap(Math.Atan2(s.Vel.X, s.Vel.Z) - r.Way));
                bool lined = facing < 0.35 && beside < 0.35f * flat;
                bool begin = r.Kind == StrikeKind.Bombs ? lined && -along < 9f * (float)s.Speed * Planes.U : lined && off.Y >= flat * MathF.Tan(Dive) - 1f;
                if (begin) { (r.Fired, r.Holding, r.Trim) = (false, false, default); To(ref r, StrikeRun.Leg.Attack); goto case StrikeRun.Leg.Attack; }
                return Go(s, Toward(s, on, r.Target.Y + want), Hold(s.Speed, cruise));
            }
            case StrikeRun.Leg.Attack: return r.Kind == StrikeKind.Bombs ? Bomb(ref r, c, s, way, along, cruise) : Shoot(ref r, c, g, s, cruise, dt);
            case StrikeRun.Leg.Off:
            {
                if (along > Room(c)) { r.Way = Flight.Wrap(r.Way + Math.PI); To(ref r, StrikeRun.Leg.In); }   // the turn begins next tick, with the way turned round
                return Go(s, Toward(s, s.At + way * 5000f, r.Target.Y + (r.Kind == StrikeKind.Bombs ? Level : High)), 1);
            }
            case StrikeRun.Leg.Home:
                if (new Vector2(off.X, off.Z).Length() > Away || r.Clock > Longest) To(ref r, StrikeRun.Leg.Gone);
                return Go(s, Toward(s, s.At + (s.Vel with { Y = 0 } is var on0 && on0.Length() > 1f ? Vector3.Normalize(on0) : way) * 5000f, r.Target.Y + High), 1);
            default: return Go(s, Toward(s, s.At + way * 5000f, r.Target.Y + High), 1);
        }
    }

    /// <summary>A pass is over: the next one, or home.</summary>
    static void Done(ref StrikeRun r, int left)
    {
        r.Passes++;
        if (r.Holding && !r.Fired) r.Held++;
        r.Now = r.Passes >= r.Asked || left <= 0 ? StrikeRun.Leg.Home : StrikeRun.Leg.Off;
        r.Clock = 0;
    }

    static StrikeAsk Shoot(ref StrikeRun r, CraftSpec c, GunSet g, in StrikeSense s, double cruise, float dt)
    {
        var to = r.Target - s.At;
        float range = to.Length(), reach = r.Kind == StrikeKind.Rockets ? RocketReach : GunReach;
        float speed = MathF.Max(1f, s.Vel.Length()), down = MathF.Max(0f, -s.Vel.Y / speed);
        // out: while a pull of half what the wings give, begun after half a second, still clears the highest ground ahead
        double pull = Math.Max(1.0, 0.5 * c.NMax(s.Speed, s.At.Y / Planes.U) - 1) * Flight.G;
        float needs = (float)(s.Speed * s.Speed / pull * (1 - Math.Sqrt(Math.Max(0, 1 - down * down))) * Planes.U) + down * speed * 0.5f + Floor;
        bool past = Vector3.Dot(to with { Y = 0 }, s.Vel with { Y = 0 }) <= 0;
        if (past || s.Left <= 0 || range < 1500f || s.At.Y - Highest(s, 3f) < needs)
        {
            Done(ref r, s.Left);
            return Go(s, Toward(s, s.At + (s.Vel with { Y = 0 }) * 5f, r.Target.Y + High), 1);
        }
        if (AirGuns.Lead(s.At, s.Vel, r.Target, Vector3.Zero, g.Speed, 20f) is not { } lead) return Go(s, Vector3.Normalize(to), 0.5);
        // the nose trails a line that turns as it comes nearer: what is missing is added up and flown on top
        var miss = lead.Dir - s.Line;
        if (miss.Length() < 0.035f) r.Trim += miss * (TrimRate * dt);   // not while it still turns onto the line: that much correction then has to be flown off again
        if (r.Trim.Length() > TrimMost) r.Trim *= TrimMost / r.Trim.Length();
        bool fire = range < reach && lead.Time < g.Life && AirMath.Angle(s.Line, lead.Dir) * range < (r.Kind == StrikeKind.Rockets ? RocketMiss : GunMiss) * (r.Fired ? 1.5f : 1f);
        if (fire && s.Friend(r.Target) < Safe(r.Kind)) (r.Holding, fire) = (true, false);
        r.Fired |= fire;
        return new(Vector3.Normalize(lead.Dir + r.Trim + miss * Push), Hold(s.Speed, cruise), s.Speed > 1.15 * cruise, fire && r.Kind == StrikeKind.Guns, fire && r.Kind == StrikeKind.Rockets);
    }

    /// <summary>How fast the correction grows (1/s) and its most (rad).</summary>
    const float TrimRate = 2f, TrimMost = 0.06f;
    /// <summary>And how much of what is missing now goes on top at once: the craft is soft on small errors.</summary>
    const float Push = 1f;

    static StrikeAsk Bomb(ref StrikeRun r, CraftSpec c, in StrikeSense s, Vector3 way, float along, double cruise)
    {
        // on the line, which now runs through the spot along the way it flies
        var fly = Toward(s, r.Target + way * MathF.Min(along + 4f * (float)s.Speed * Planes.U, 6f * (float)s.Speed * Planes.U), r.Target.Y + Level, 0.1f);
        bool drop = false;
        if (s.Falls is { } f && s.Left > 0)
        {
            var d = f - r.Target;
            float on = d.X * way.X + d.Z * way.Z, beside = MathF.Abs(d.X * way.Z - d.Z * way.X), half = (Math.Min(s.Left, Stick) - 1) * BombRack.Spacing / 2;
            // once begun, the stick is let run; its first bomb falls half a stick short
            drop = r.Fired ? on <= half + BombRack.Spacing : on >= -half && on < half + 200f && beside < BombMiss;
            if (drop && MathF.Min(s.Friend(r.Target), s.Friend(f)) < Safe(StrikeKind.Bombs) + (r.Fired ? 0 : half)) { r.Holding = true; drop = false; }
            r.Fired |= drop;
            if (on > half + 200f || r.Fired && !drop) Done(ref r, s.Left);
        }
        else if (along > 0 || s.Left <= 0) Done(ref r, s.Left);
        return Go(s, fly, Hold(s.Speed, cruise)) with { Drop = drop };
    }

    /// <summary>The most bombs let go in one pass.</summary>
    public const int Stick = 3;

    static double Hold(double v, double want) => Math.Clamp(0.45 + (want - v) * 0.12, 0, 1);

    /// <summary>Toward a spot on the map and a height, never steeper than <paramref name="steep"/>.</summary>
    static Vector3 Toward(in StrikeSense s, Vector3 spot, float height, float steep = 0.25f)
    {
        var to = spot - s.At;
        float flat = new Vector2(to.X, to.Z).Length();
        var dir = flat > 1f ? new Vector3(to.X / flat, 0, to.Z / flat) : Vector3.Normalize(s.Vel with { Y = 0 } + new Vector3(0, 0, 1e-3f));
        return Vector3.Normalize(dir with { Y = Math.Clamp((height - s.At.Y) / 3000f, -steep, steep) });
    }

    /// <summary>The highest ground under the next <paramref name="seconds"/> of flight.</summary>
    static float Highest(in StrikeSense s, float seconds)
    {
        float top = float.NegativeInfinity;
        for (int k = 0; k <= 8; k++)
        {
            var q = s.At + s.Vel * (seconds * k / 8);
            if (s.Ground(q.X, q.Z) is var h && float.IsFinite(h)) top = MathF.Max(top, h);
        }
        return float.IsFinite(top) ? top : s.At.Y - High;
    }

    /// <summary>An aim that clears the ground ahead: raised to go over what stands in the next twelve seconds of flight.</summary>
    static StrikeAsk Go(in StrikeSense s, Vector3 aim, double throttle)
    {
        float speed = MathF.Max(400f, new Vector2(s.Vel.X, s.Vel.Z).Length()), climb = float.NegativeInfinity;
        foreach (var dir in (ReadOnlySpan<Vector3>)[Flat(s.Vel, aim), Flat(aim, aim)])
            for (int k = 1; k <= 12; k++)
            {
                float far = speed * k;
                float h = s.Ground(s.At.X + dir.X * far, s.At.Z + dir.Z * far);
                if (float.IsFinite(h)) climb = MathF.Max(climb, (h + 2f * Floor - s.At.Y) / far);
            }
        float flat = new Vector2(aim.X, aim.Z).Length(), slope = aim.Y / MathF.Max(flat, 1e-3f);
        if (!(climb > slope)) return new(aim, throttle, false, false, false);
        return new(Vector3.Normalize(new(aim.X / MathF.Max(flat, 1e-3f), MathF.Min(climb, 0.9f), aim.Z / MathF.Max(flat, 1e-3f))), 1, false, false, false);
    }

    static Vector3 Flat(Vector3 v, Vector3 or)
    {
        var f = new Vector2(v.X, v.Z);
        if (f.Length() < 1f && v != or) f = new(or.X, or.Z);
        return f.Length() > 1e-6f ? new(f.X / f.Length(), 0, f.Y / f.Length()) : Vector3.UnitZ;
    }
}
