// Stobe's Foundry by PZA: the loitering drone (0.17.14). Author: PZA. Licence: GPLv3 or later.
// User 2026-12-13 (through mission control): "can the air combat mod make us like, a loitering drone (reaper-like) that can then hook a CRT
// cam into it and then we fire a guided missile from the CRT?"; the design choices (in this session): the feed both full screen and on a
// NarkOS terminal, and all three guidance modes as options with a hint strip and NarkOS commands to switch.
// Simulation side (serial slow world, hashed, not saved: a drone's flight is minutes and a load ends it, like a shot in flight):
//   launch  a pilot (a selected character, or the first player character) sends a drone up from where they stand to circle a spot;
//   loiter  it climbs to Altitude and circles the spot at Radius; Fuel counts down; out of fuel it flies home and lands (gone);
//   mark    the feed's crosshair on the ground (laser and steer modes): the guided missiles in the air home on it;
//   fire    one of its Missiles: laser (homes on the mark as it moves), lock (on the character or the spot under the crosshair when fired)
//           or steer (as laser; the host's view rides the missile and the mouse moves the mark);
//   move    a new spot to circle; recall: home now.
// Enemy flak shoots at it (Mounts.Pick takes drones as flyers); any blast near it hurts it (Hit); at no health it falls and crashes.
using System.Numerics;
using Meitou.Simulation;

namespace PZA.AirCombat.Meitou;

/// <summary>A drone order (launch, move, mark, fire, recall), from the feed, the console or DroneApi (NarkOS).</summary>
public sealed record DroneCommand(string Ask, int Drone = 0, Vector3 At = default, CharacterId Pilot = default, byte Mode = 0) : SimCommand
{
    /// <summary>"fire" in lock mode at a character (none: the spot At).</summary>
    public CharacterId Target { get; init; } = CharacterId.None;
}

/// <summary>The guidance modes (DroneCommand.Mode on "fire").</summary>
public enum Guidance : byte { Laser = 0, Lock = 1, Steer = 2 }

/// <summary>A drone as the frame, the feed and DroneApi see it.</summary>
public readonly record struct DroneView(int Id, Vector3 At, Vector3 Velocity, Vector3 Center, float Fuel, int Missiles, float Health, byte State, int Faction)
{
    /// <summary>The feed's crosshair point (NaN: none yet).</summary>
    public Vector3 Mark { get; init; }
    /// <summary>The fuel it took off with (for the gauge).</summary>
    public float FuelFull { get; init; }
    /// <summary>The missile it flies in Steer mode (0: none): the feed rides its nose while it flies.</summary>
    public int Steered { get; init; }
    public string StateName => State switch { 0 => "outbound", 1 => "loitering", 2 => "returning", _ => "going down" };
}

public sealed class Drones
{
    public const int MaxDrones = 4, MissilesEach = 4;
    /// <summary>How high it circles over the spot's ground (u), how wide (u), how fast it flies (u/s), how fast it climbs (u/s).</summary>
    public const float Altitude = 1100f, Radius = 900f, Speed = 480f, Climb = 360f;
    /// <summary>Seconds of fuel (eight minutes), its health, and how close a blast must be to touch it (u, added to the blast's radius).</summary>
    public const float Fuel = 480f, Health = 100f, Size = 40f;
    /// <summary>A mark older than this (s) is stale: the laser's missiles fly on to the last one.</summary>
    public const float MarkStale = 3f;

    sealed class Drone
    {
        public int Id, Faction, Pilot, Missiles = MissilesEach;
        public byte State;
        public Vector3 At, Vel, Home, Center, Mark = new(float.NaN);
        public float Angle, Fuel = Drones.Fuel, Health = Drones.Health, CenterGround;
        public long MarkTick;
        /// <summary>The missile flown in Steer mode (its nose is where the aim is taken from), 0: none.</summary>
        public int Steered;
    }

    readonly List<Drone> _drones = [];
    int _next;

    /// <summary>The guided missile a drone fires (a heavier, longer-lived seeker than the anti-air missile: it hunts the ground).</summary>
    public static readonly MissileSpec Guided = new()
    {
        TopSpeed = 1500f, RailShare = 0.4f, Boost = 1200f, Burn = 3f, Drag = 25f, MinSpeed = 200f, Life = 16f,
        Navigation = 4f, TurnMax = 2.5f, Cone = 1.3f, LockRange = 6000f, Fuse = 30f, BlastRadius = 90f, Damage = 160f,
    };

    public int Count => _drones.Count;

    /// <summary>A drone order. <paramref name="fire"/> launches a guided missile (from, first heading point, target, pilot; its id, 0 when
    /// refused); <paramref name="sight"/> is where a line from a point along a direction meets the ground (the mark); <paramref name="near"/>
    /// the character standing nearest a ground point (a lock), if any within reach; <paramref name="missileAt"/> where a missile is now.</summary>
    public void Command(World world, DroneCommand c, Action<string> note, Func<Vector3, Vector3, AimAt, int, int> fire, Func<float, float, float> ground,
        Func<Vector3, Vector3, Vector3?> sight, Func<Vector3, CharacterId?> near, Func<int, Vector3?> missileAt)
    {
        switch (c.Ask)
        {
            case "aim" when Find(c.Drone) is { } da && AirMath.Ok(c.At) && c.At.LengthSquared() > 1e-6f:
            {
                // the feed's gimbal: a direction from the drone (or, steering, from the flown missile's nose); the mark is where it meets the ground
                var origin = (Guidance)c.Mode == Guidance.Steer && da.Steered != 0 && missileAt(da.Steered) is { } nose ? nose : da.At;
                if (sight(origin, c.At) is { } hit) { da.Mark = hit; da.MarkTick = world.Tick; Counters.Add("drone.aim"); }
                else Counters.Add("drone.aim_sky");
                break;
            }
            case "launch": Launch(world, c, note, ground); break;
            case "move" when Find(c.Drone) is { } dm && dm.State < 2 && OkXz(c.At):
                dm.Center = new Vector3(c.At.X, 0, c.At.Z);
                dm.CenterGround = GroundOr(ground, c.At, dm.CenterGround);
                (dm.Mark, dm.MarkTick) = (new Vector3(dm.Center.X, dm.CenterGround, dm.Center.Z), world.Tick);   // 0.17.15: the new spot is the mark
                note($"drone {dm.Id}: circling a new spot {AirSystem.V(c.At)}");
                break;
            case "mark" when Find(c.Drone) is { } dk && AirMath.Ok(c.At):
                dk.Mark = c.At;
                dk.MarkTick = world.Tick;
                Counters.Add("drone.mark");
                break;
            case "fire" when Find(c.Drone) is { } df:
                Fire(world, df, c, note, fire, near);
                break;
            case "recall" when Find(c.Drone) is { } dr && dr.State < 2:
                dr.State = 2;
                note($"drone {dr.Id}: recalled, flying home");
                break;
            default:
                Counters.Add("drone.refused");
                note($"drone {c.Ask} {c.Drone}: no such drone or not now");
                break;
        }
    }

    void Launch(World world, DroneCommand c, Action<string> note, Func<float, float, float> ground)
    {
        int slot = world.Characters.TryResolveNext(c.Pilot, out int ps) ? ps : AirSystem.Leader(world);
        if (slot < 0 || world.Characters.Cold(slot) is not { Medical.Dead: false } pilot) { note("drone refused: no pilot"); Counters.Add("drone.refused.pilot"); return; }
        if (_drones.Count >= MaxDrones) { note($"drone refused: {MaxDrones} in the air already"); Counters.Add("drone.refused.cap"); return; }
        if (!OkXz(c.At)) { note("drone refused: no spot to circle"); Counters.Add("drone.refused.spot"); return; }
        var from = world.Characters.Next[slot].Position + new Vector3(0, 30f, 0);
        var d = new Drone
        {
            Id = ++_next, Faction = pilot.Faction, Pilot = slot, At = from, Home = from, Vel = Vector3.UnitY * Climb,
            Center = new Vector3(c.At.X, 0, c.At.Z), CenterGround = GroundOr(ground, c.At, from.Y),
        };
        d.Angle = MathF.Atan2(from.Z - d.Center.Z, from.X - d.Center.X);
        // 0.17.15: the mark starts on the spot it circles, so a laser or lock shot with no crosshair aiming it (PZA's NarkOS's CRT) goes there
        (d.Mark, d.MarkTick) = (new Vector3(d.Center.X, d.CenterGround, d.Center.Z), world.Tick);
        _drones.Add(d);
        Counters.Add("drone.launched");
        note($"drone {d.Id}: launched by {pilot.Name} from {AirSystem.V(from)} to circle {AirSystem.V(c.At)}, {Fuel / 60:0} minutes of fuel, {d.Missiles} missiles");
    }

    static bool OkXz(Vector3 p) => float.IsFinite(p.X) && float.IsFinite(p.Z);

    static float GroundOr(Func<float, float, float> ground, Vector3 p, float fallback)
    {
        float g = ground(p.X, p.Z);
        return float.IsFinite(g) ? g : fallback;
    }

    void Fire(World world, Drone d, DroneCommand c, Action<string> note, Func<Vector3, Vector3, AimAt, int, int> fire, Func<Vector3, CharacterId?> near)
    {
        if (d.State >= 2 || d.Missiles <= 0) { note($"drone {d.Id}: {(d.Missiles <= 0 ? "no missiles left" : "not on station")}"); Counters.Add("drone.fire_refused"); return; }
        var mode = (Guidance)Math.Min(c.Mode, (byte)2);
        // lock: the character given, else the one standing nearest the crosshair's mark, else the spot itself; it no longer follows the mark
        var spot = AirMath.Ok(c.At) ? c.At : d.Mark;
        AimAt aim = mode == Guidance.Lock
            ? (!c.Target.IsNone ? AimAt.Of(c.Target) : AirMath.Ok(spot) && near(spot) is { } who ? AimAt.Of(who) : AirMath.Ok(spot) ? AimAt.OfPoint(spot) : AimAt.OfMark(d.Id))
            : AimAt.OfMark(d.Id);
        if (mode != Guidance.Lock && AirMath.Ok(c.At)) { d.Mark = c.At; d.MarkTick = world.Tick; }
        if (aim.IsMark && !AirMath.Ok(d.Mark)) { note($"drone {d.Id}: no mark on the ground yet"); Counters.Add("drone.fire_refused"); return; }
        var from = d.At + new Vector3(0, -15f, 0);
        var toward = aim.IsMark ? d.Mark : aim.IsPoint ? aim.Point : d.At + new Vector3(0, -1000f, 0);
        int id = fire(from, toward, aim, d.Pilot);
        if (id <= 0) { note($"drone {d.Id}: the missile was refused"); return; }
        if (mode == Guidance.Steer) d.Steered = id;
        d.Missiles--;
        Counters.Add("drone.fired." + mode.ToString().ToLowerInvariant());
        note($"drone {d.Id}: missile away ({mode}), {d.Missiles} left");
    }

    /// <summary>One slow-world step: fly, burn fuel, go home, fall. <paramref name="crash"/> is a drone's crash (a small blast).</summary>
    public void Step(World world, float dt, Action<string> note, Func<float, float, float> ground, Action<Vector3, int> crash)
    {
        for (int i = _drones.Count - 1; i >= 0; i--)
        {
            var d = _drones[i];
            if (d.State == 3)
            {
                d.Vel += AirMath.Gravity * dt;
                d.At += d.Vel * dt;
                float g = ground(d.At.X, d.At.Z);
                if (!AirMath.Ok(d.At) || float.IsFinite(g) && d.At.Y <= g + 5f || d.At.Y < -10000f)
                {
                    _drones.RemoveAt(i);
                    Counters.Add("drone.crashed");
                    note($"drone {d.Id}: crashed at {AirSystem.V(d.At)}");
                    if (AirMath.Ok(d.At)) crash(d.At, d.Pilot);
                }
                continue;
            }
            d.Fuel -= dt;
            if (d.Fuel <= 0 && d.State < 2) { d.State = 2; note($"drone {d.Id}: fuel low, flying home"); }
            Vector3 goal;
            if (d.State == 2)
            {
                goal = d.Home;
                if (Vector3.Distance(d.At, d.Home) < 60f)
                {
                    _drones.RemoveAt(i);
                    Counters.Add("drone.landed");
                    note($"drone {d.Id}: landed, {d.Missiles} missiles unused");
                    continue;
                }
            }
            else
            {
                float top = d.CenterGround + Altitude;
                var ring = d.Center + new Vector3(MathF.Cos(d.Angle) * Radius, top, MathF.Sin(d.Angle) * Radius);
                if (d.State == 0 && Vector3.Distance(d.At, ring) < 150f) { d.State = 1; note($"drone {d.Id}: on station"); }
                if (d.State == 1) d.Angle += Speed / Radius * dt;   // circling: the point runs ahead at the drone's speed
                goal = d.State == 1 ? d.Center + new Vector3(MathF.Cos(d.Angle + 0.35f) * Radius, top, MathF.Sin(d.Angle + 0.35f) * Radius) : ring;
            }
            d.Vel = DroneFlight.Steer(d.At, d.Vel, goal, Speed, Climb, dt);
            d.At += d.Vel * dt;
            if (!AirMath.Ok(d.At)) { _drones.RemoveAt(i); Counters.Add("drone.lost_nan"); }
        }
    }

    /// <summary>A blast at <paramref name="at"/>: drones within its radius + Size lose health by the share; one at none goes down.</summary>
    public void Hit(Vector3 at, float radius, float damage, string what, Action<string> note)
    {
        if (!AirMath.Ok(at) || !(radius > 0) || !(damage > 0)) return;
        foreach (var d in _drones)
        {
            if (d.State == 3) continue;
            float dist = Vector3.Distance(d.At, at);
            if (dist > radius + Size) continue;
            float loss = damage * AirMath.Falloff(MathF.Max(0f, dist - Size), radius);
            if (!(loss > 0)) continue;
            d.Health -= loss;
            Counters.Add("drone.hit");
            note($"drone {d.Id}: hit by {what} {dist / 10:0.0} m off, {loss:0} damage, {Math.Max(0, d.Health):0} left");
            if (d.Health <= 0) { d.State = 3; Counters.Add("drone.downed"); note($"drone {d.Id}: shot down"); }
        }
    }

    Drone? Find(int id) => _drones.FirstOrDefault(d => d.Id == id);

    /// <summary>Where drone <paramref name="id"/> is (for a flak shell aimed at it); false when gone.</summary>
    public bool Where(int id, out Vector3 at, out Vector3 vel)
    {
        (at, vel) = (default, default);
        if (Find(id) is not { } d) return false;
        (at, vel) = (d.At, d.Vel);
        return d.State != 3;
    }

    /// <summary>Drone <paramref name="id"/>'s mark (the laser spot); false when there is none or it is stale (its missiles fly on straight).</summary>
    public bool MarkOf(int id, long tick, float tickSeconds, out Vector3 at)
    {
        at = default;
        if (Find(id) is not { } d || !AirMath.Ok(d.Mark)) return false;
        at = d.Mark;
        // 0.17.15: a stale mark is kept (a laser shot flies on to the last spot the crosshair or the circled spot gave): nothing aims the
        // drone while the feed is closed (PZA's NarkOS's CRT fires laser and lock with no gimbal)
        return true;
    }

    /// <summary>The drones in the air for the flak mounts: id, place, faction.</summary>
    public IEnumerable<(int Id, Vector3 At, int Faction)> Flying() => _drones.Where(d => d.State != 3).Select(d => (d.Id, d.At, d.Faction));

    public DroneView[] Views() => [.. _drones.Select(d => new DroneView(d.Id, d.At, d.Vel, d.Center, MathF.Max(0f, d.Fuel), d.Missiles, MathF.Max(0f, d.Health), d.State, d.Faction)
        { Mark = d.Mark, FuelFull = Fuel, Steered = d.Steered })];

    /// <summary>Admin "air clear": every drone gone. How many.</summary>
    public int Clear()
    {
        int n = _drones.Count;
        _drones.Clear();
        return n;
    }

    public void Hash(ref StateHasher h)
    {
        h.Add(_next);
        h.Add(_drones.Count);
        foreach (var d in _drones)
        {
            h.Add(d.Id); h.Add((int)d.State); h.Add(d.At); h.Add(d.Missiles); h.Add(d.Fuel); h.Add(d.Health);
        }
    }
}

/// <summary>The drone's flight rule (pure: the fuzz checks it): turn the velocity toward the goal at a bounded rate, level speed Speed, the
/// climb capped at Climb.</summary>
public static class DroneFlight
{
    /// <summary>Fastest turn, rad/s (a lazy circle, not a fighter).</summary>
    public const float Turn = 0.6f;

    public static Vector3 Steer(Vector3 at, Vector3 vel, Vector3 goal, float speed, float climb, float dt)
    {
        if (!AirMath.Ok(at) || !AirMath.Ok(goal) || !(dt > 0) || !float.IsFinite(dt)) return AirMath.Ok(vel) ? vel : Vector3.Zero;
        dt = MathF.Min(dt, 0.25f);
        var to = goal - at;
        var flatTo = new Vector3(to.X, 0, to.Z);
        var flatVel = new Vector3(vel.X, 0, vel.Z);
        Vector3 dir;
        if (flatTo.LengthSquared() < 1f) dir = flatVel.LengthSquared() > 1f ? Vector3.Normalize(flatVel) : Vector3.UnitX;
        else if (flatVel.LengthSquared() < 1f) dir = Vector3.Normalize(flatTo);
        else
        {
            var a = Vector3.Normalize(flatVel);
            var b = Vector3.Normalize(flatTo);
            float ang = MathF.Atan2(a.X * b.Z - a.Z * b.X, Vector3.Dot(a, b));
            float turn = Math.Clamp(ang, -Turn * dt, Turn * dt);
            float c = MathF.Cos(turn), s = MathF.Sin(turn);
            dir = new Vector3(a.X * c - a.Z * s, 0, a.X * s + a.Z * c);
        }
        float vy = Math.Clamp(to.Y * 0.8f, -climb, climb);
        var v = dir * speed + new Vector3(0, vy, 0);
        return AirMath.Ok(v) ? v : Vector3.Zero;
    }
}
