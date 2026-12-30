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

/// <summary>A drone order (launch, move, mark, slew, lock, lase, channel, profile, fire, recall), from the feed, the console or DroneApi (NarkOS).</summary>
public sealed record DroneCommand(string Ask, int Drone = 0, Vector3 At = default, CharacterId Pilot = default, byte Mode = 0) : SimCommand
{
    /// <summary>"fire" in lock mode at a character (none: the spot At).</summary>
    public CharacterId Target { get; init; } = CharacterId.None;
    /// <summary>Launch rack loadout (0 Hellfire, 1 Thermobaric, 2 DAGR).</summary>
    public byte Loadout { get; init; }
    /// <summary>Attack profile (0 TopAttack, 1 Direct, 255 = use loadout default / toggle).</summary>
    public byte Profile { get; init; } = 255;
    /// <summary>LaserBus PRF channel 1..4 (0 = auto / cycle).</summary>
    public byte Channel { get; init; }
    /// <summary>Boolean flag for "lase" (0 = toggle, 1 = on/ARMED, 2 = off/STBY).</summary>
    public byte Flag { get; init; }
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
    /// <summary>Shared LaserBus channel (1..4 -> PRF 1681..1684).</summary>
    public int Channel { get; init; } = 1;
    /// <summary>Laser designator armed (default true so 1-click firing works immediately).</summary>
    public bool Lasing { get; init; } = true;
    /// <summary>True when terrain, wall, or white tactical smoke blocks the beam from drone to mark.</summary>
    public bool Occluded { get; init; }
    /// <summary>Pod gimbal stabilization mode (Area, Point, Coast).</summary>
    public TrackMode TrackMode { get; init; }
    /// <summary>Display label of the PTRK-locked entity (empty in Area track).</summary>
    public string TrackLabel { get; init; } = "";
    /// <summary>Velocity of the tracked entity (used for LaserBus APN lead).</summary>
    public Vector3 TrackVel { get; init; }
    /// <summary>Terminal impact trajectory profile (TopAttack vs Direct).</summary>
    public AttackProfile Profile { get; init; }
    /// <summary>Munition rack loadout (Hellfire, Thermobaric, Dagr).</summary>
    public DroneLoadout Loadout { get; init; }
    /// <summary>Full missile rack capacity for this loadout.</summary>
    public int MissilesMax { get; init; } = Drones.MissilesEach;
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
    /// <summary>Maximum ground slew distance from loiter center (u).</summary>
    public const float MaxSlewRange = 3500f;

    sealed class Drone
    {
        public int Id, Faction, Pilot, Missiles = MissilesEach, MissilesMax = MissilesEach;
        public byte State;
        public Vector3 At, Vel, Home, Center, Mark = new(float.NaN);
        public float Angle, Fuel = Drones.Fuel, Health = Drones.Health, CenterGround;
        public long MarkTick;
        /// <summary>The missile flown in Steer mode (its nose is where the aim is taken from), 0: none.</summary>
        public int Steered;
        /// <summary>LaserBus channel (1..4 -> 1681..1684). Armed by default.</summary>
        public int Channel = 1;
        public bool Lasing = true, Occluded;
        public TrackMode TrackMode;
        public AimAt? TrackTarget;
        public string TrackLabel = "";
        public Vector3 LastTrackVel;
        public float CoastAge;
        public AttackProfile Profile;
        public DroneLoadout Loadout;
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

    /// <summary>A drone order. <paramref name="fire"/> launches a guided missile; <paramref name="sight"/> finds ground along a ray;
    /// <paramref name="near"/> finds the nearest lockable character; <paramref name="lockNear"/> finds the best PTRK entity (vehicle/behemoth/plane/character).</summary>
    public void Command(World world, DroneCommand c, Action<string> note, Func<Vector3, Vector3, AimAt, int, DroneLoadout, AttackProfile, int> fire, Func<float, float, float> ground,
        Func<Vector3, Vector3, Vector3?> sight, Func<Vector3, CharacterId?> near, Func<int, Vector3?> missileAt,
        Func<Vector3, int, (AimAt Target, string Label)?>? lockNear = null)
    {
        switch (c.Ask)
        {
            case "aim" when Find(c.Drone) is { } da && AirMath.Ok(c.At) && c.At.LengthSquared() > 1e-6f:
            {
                var origin = (Guidance)c.Mode == Guidance.Steer && da.Steered != 0 && missileAt(da.Steered) is { } nose ? nose : da.At;
                if (sight(origin, c.At) is { } hit)
                {
                    da.Mark = hit; da.MarkTick = world.Tick;
                    ClearTrack(da);
                    Counters.Add("drone.aim");
                }
                else Counters.Add("drone.aim_sky");
                break;
            }
            case "launch": Launch(world, c, note, ground); break;
            case "move" when Find(c.Drone) is { } dm && dm.State < 2 && OkXz(c.At):
                dm.Center = new Vector3(c.At.X, 0, c.At.Z);
                dm.CenterGround = GroundOr(ground, c.At, dm.CenterGround);
                (dm.Mark, dm.MarkTick) = (new Vector3(dm.Center.X, dm.CenterGround, dm.Center.Z), world.Tick);
                ClearTrack(dm);
                note($"drone {dm.Id}: circling a new spot {AirSystem.V(c.At)}");
                break;
            case "mark" when Find(c.Drone) is { } dk && AirMath.Ok(c.At):
                // under a lock a mark is only one the feed sent before it saw the lock (the target may stand 14 m from the crosshair): it says nothing. "slew" breaks a lock.
                if (dk.TrackMode == TrackMode.Area)
                {
                    float gy = GroundOr(ground, c.At, float.IsFinite(c.At.Y) ? c.At.Y : dk.CenterGround);
                    dk.Mark = new Vector3(c.At.X, gy, c.At.Z);
                    dk.MarkTick = world.Tick;
                }
                Counters.Add("drone.mark");
                break;
            case "slew" when Find(c.Drone) is { } ds && OkXz(c.At):
            {
                var cur = AirMath.Ok(ds.Mark) ? ds.Mark : new Vector3(ds.Center.X, ds.CenterGround, ds.Center.Z);
                var nextXz = new Vector2(cur.X + c.At.X, cur.Z + c.At.Z);
                var off = nextXz - new Vector2(ds.Center.X, ds.Center.Z);
                if (off.Length() > MaxSlewRange) nextXz = new Vector2(ds.Center.X, ds.Center.Z) + Vector2.Normalize(off) * MaxSlewRange;
                float gy = GroundOr(ground, new Vector3(nextXz.X, 0f, nextXz.Y), cur.Y);
                ds.Mark = new Vector3(nextXz.X, gy, nextXz.Y);
                ds.MarkTick = world.Tick;
                ClearTrack(ds);
                Counters.Add("drone.slew");
                break;
            }
            case "lock" when Find(c.Drone) is { } dl:
            {
                if (dl.TrackMode != TrackMode.Area)
                {
                    ClearTrack(dl);
                    Counters.Add("drone.track_area");
                    note($"drone {dl.Id}: ATRK (area track)");
                    break;
                }
                var spot = AirMath.Ok(c.At) ? c.At : dl.Mark;
                if (AirMath.Ok(spot) && lockNear?.Invoke(spot, dl.Faction) is { } found)
                {
                    dl.TrackMode = TrackMode.Point;
                    dl.TrackTarget = found.Target;
                    dl.TrackLabel = found.Label;
                    dl.CoastAge = 0f;
                    dl.LastTrackVel = Vector3.Zero;
                    Counters.Add("drone.track_point");
                    note($"drone {dl.Id}: PTRK locked on {found.Label}");
                }
                else
                {
                    Counters.Add("drone.track_miss");
                    note($"drone {dl.Id}: no target under crosshair for PTRK");
                }
                break;
            }
            case "lase" when Find(c.Drone) is { } dls:
                dls.Lasing = c.Flag switch { 1 => true, 2 => false, _ => !dls.Lasing };
                Counters.Add(dls.Lasing ? "drone.lase_on" : "drone.lase_off");
                note($"drone {dls.Id}: laser {LaserRules.PrfCode(dls.Channel)} {(dls.Lasing ? "ARMED" : "STBY")}");
                break;
            case "channel" when Find(c.Drone) is { } dch:
                dch.Channel = c.Channel is >= 1 and <= LaserRules.Channels ? c.Channel : (dch.Channel % LaserRules.Channels) + 1;
                Counters.Add("drone.channel");
                note($"drone {dch.Id}: laser PRF {LaserRules.PrfCode(dch.Channel)} (CH {dch.Channel})");
                break;
            case "profile" when Find(c.Drone) is { } dpr:
                dpr.Profile = c.Profile <= 1 ? (AttackProfile)c.Profile : (dpr.Profile == AttackProfile.TopAttack ? AttackProfile.Direct : AttackProfile.TopAttack);
                Counters.Add("drone.profile");
                note($"drone {dpr.Id}: attack profile {LaserRules.ProfileTag(dpr.Profile)}");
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

    /// <summary>What the pods are locked on: AirSystem measures their velocity, so a lock leads and coasts on it.</summary>
    public IEnumerable<AimAt> TrackTargets() => _drones.Where(d => d.TrackMode != TrackMode.Area && d.TrackTarget is not null).Select(d => d.TrackTarget!.Value);

    /// <summary>The first channel no drone up uses (at most MaxDrones, as many as there are channels).</summary>
    public static int FreeChannel(IEnumerable<int> used)
    {
        var taken = used.ToHashSet();
        for (int ch = 1; ch <= LaserRules.Channels; ch++) if (!taken.Contains(ch)) return ch;
        return 1;
    }

    static void ClearTrack(Drone d)
    {
        d.TrackMode = TrackMode.Area;
        d.TrackTarget = null;
        d.TrackLabel = "";
        d.LastTrackVel = Vector3.Zero;
        d.CoastAge = 0f;
    }

    void Launch(World world, DroneCommand c, Action<string> note, Func<float, float, float> ground)
    {
        int slot = world.Characters.TryResolveNext(c.Pilot, out int ps) ? ps : AirSystem.Leader(world);
        if (slot < 0 || world.Characters.Cold(slot) is not { Medical.Dead: false } pilot) { note("drone refused: no pilot"); Counters.Add("drone.refused.pilot"); return; }
        if (_drones.Count >= MaxDrones) { note($"drone refused: {MaxDrones} in the air already"); Counters.Add("drone.refused.cap"); return; }
        if (!OkXz(c.At)) { note("drone refused: no spot to circle"); Counters.Add("drone.refused.spot"); return; }
        var loadout = (DroneLoadout)Math.Min(c.Loadout, (byte)2);
        var (cap, defProfile, _, _, _) = LaserRules.SpecOf(loadout);
        var profile = c.Profile <= 1 ? (AttackProfile)c.Profile : defProfile;
        int id = ++_next;
        int ch = c.Channel is >= 1 and <= LaserRules.Channels ? c.Channel : FreeChannel(_drones.Select(x => x.Channel));
        var from = world.Characters.Next[slot].Position + new Vector3(0, 30f, 0);
        var d = new Drone
        {
            Id = id, Faction = pilot.Faction, Pilot = slot, At = from, Home = from, Vel = Vector3.UnitY * Climb,
            Center = new Vector3(c.At.X, 0, c.At.Z), CenterGround = GroundOr(ground, c.At, from.Y),
            Missiles = cap, MissilesMax = cap, Loadout = loadout, Profile = profile, Channel = ch, Lasing = true,
        };
        d.Angle = MathF.Atan2(from.Z - d.Center.Z, from.X - d.Center.X);
        (d.Mark, d.MarkTick) = (new Vector3(d.Center.X, d.CenterGround, d.Center.Z), world.Tick);
        _drones.Add(d);
        Counters.Add("drone.launched");
        note($"drone {d.Id}: launched by {pilot.Name} [{LaserRules.LoadoutTag(loadout)} {LaserRules.ProfileTag(profile)} L{LaserRules.PrfCode(ch)} ARMED] from {AirSystem.V(from)} to circle {AirSystem.V(c.At)}, {Fuel / 60:0} min, {d.Missiles} missiles");
    }

    static bool OkXz(Vector3 p) => float.IsFinite(p.X) && float.IsFinite(p.Z);

    static float GroundOr(Func<float, float, float> ground, Vector3 p, float fallback)
    {
        float g = ground(p.X, p.Z);
        return float.IsFinite(g) ? g : fallback;
    }

    void Fire(World world, Drone d, DroneCommand c, Action<string> note, Func<Vector3, Vector3, AimAt, int, DroneLoadout, AttackProfile, int> fire, Func<Vector3, CharacterId?> near)
    {
        if (d.State >= 2 || d.Missiles <= 0) { note($"drone {d.Id}: {(d.Missiles <= 0 ? "no missiles left" : "not on station")}"); Counters.Add("drone.fire_refused"); return; }
        var mode = (Guidance)Math.Min(c.Mode, (byte)2);
        var spot = AirMath.Ok(c.At) ? c.At : d.Mark;
        AimAt aim;
        if (mode == Guidance.Lock)
        {
            aim = !c.Target.IsNone ? AimAt.Of(c.Target)
                : d.TrackMode == TrackMode.Point && d.TrackTarget is { } tt ? tt
                : AirMath.Ok(spot) && near(spot) is { } who ? AimAt.Of(who)
                : AirMath.Ok(spot) ? AimAt.OfPoint(spot) : AimAt.OfLaser(d.Channel);
        }
        else
        {
            aim = AimAt.OfLaser(d.Channel);
            if (AirMath.Ok(c.At) && d.TrackMode == TrackMode.Area) { d.Mark = c.At; d.MarkTick = world.Tick; }
        }
        if ((aim.IsMark || aim.IsLaser) && !AirMath.Ok(d.Mark)) { note($"drone {d.Id}: no mark on the ground yet"); Counters.Add("drone.fire_refused"); return; }
        var from = d.At + new Vector3(0, -15f, 0);
        var toward = AirMath.Ok(d.Mark) ? d.Mark : aim.IsPoint ? aim.Point : d.At + new Vector3(0, -1000f, 0);
        int id = fire(from, toward, aim, d.Pilot, d.Loadout, d.Profile);
        if (id <= 0) { note($"drone {d.Id}: the missile was refused"); return; }
        if (mode == Guidance.Steer) d.Steered = id;
        d.Missiles--;
        Counters.Add("drone.fired." + mode.ToString().ToLowerInvariant());
        note($"drone {d.Id}: {LaserRules.LoadoutTag(d.Loadout)} away ({mode}, {LaserRules.ProfileTag(d.Profile)}, L{LaserRules.PrfCode(d.Channel)}), {d.Missiles} left");
    }

    /// <summary>One slow-world step: fly, burn fuel, update PTRK/COAST tracking and laser LOS occlusion, go home, fall.</summary>
    public void Step(World world, float dt, Action<string> note, Func<float, float, float> ground, Action<Vector3, int> crash,
        Func<AimAt, (bool Alive, Vector3 Pos, Vector3 Vel)>? resolveTarget = null,
        Func<Vector3, Vector3, bool>? isOccluded = null)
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
                if (d.State == 1) d.Angle += Speed / Radius * dt;
                goal = d.State == 1 ? d.Center + new Vector3(MathF.Cos(d.Angle + 0.35f) * Radius, top, MathF.Sin(d.Angle + 0.35f) * Radius) : ring;
            }
            d.Vel = DroneFlight.Steer(d.At, d.Vel, goal, Speed, Climb, dt);
            d.At += d.Vel * dt;
            if (!AirMath.Ok(d.At)) { _drones.RemoveAt(i); Counters.Add("drone.lost_nan"); continue; }

            // Update PTRK / COAST tracking and laser line-of-sight occlusion
            var eye = d.At - new Vector3(0f, 12f, 0f);
            if (d.TrackMode != TrackMode.Area && d.TrackTarget is { } tt && resolveTarget is not null)
            {
                var (alive, pos, vel) = resolveTarget(tt);
                bool occ = !alive || (isOccluded is not null && AirMath.Ok(pos) && isOccluded(eye, pos));
                var (nextMode, nextMark, nextVel, nextAge) = LaserRules.StepTrack(d.TrackMode, d.Mark, d.LastTrackVel, d.CoastAge, alive, pos, vel, occ, dt);
                d.TrackMode = nextMode;
                d.Mark = nextMark;
                d.LastTrackVel = nextVel;
                d.CoastAge = nextAge;
                d.Occluded = occ;
                if (nextMode == TrackMode.Area) { d.TrackTarget = null; d.TrackLabel = ""; }
                else d.MarkTick = world.Tick;
            }
            else if (AirMath.Ok(d.Mark))
            {
                float gy = GroundOr(ground, d.Mark, d.Mark.Y);
                d.Mark = new Vector3(d.Mark.X, gy, d.Mark.Z);
                d.Occluded = isOccluded is not null && isOccluded(eye, d.Mark);
            }
            else d.Occluded = false;
        }
    }

    /// <summary>Populate the shared 4-channel LaserBus state from airborne drones.</summary>
    public void FillLasers(LaserChannelView[] bus)
    {
        for (int ch = 1; ch <= bus.Length; ch++)
            bus[ch - 1] = new LaserChannelView(ch, LaserRules.PrfCode(ch), false, false, TrackMode.Area, default, new Vector3(float.NaN), Vector3.Zero, 0, "");
        foreach (var d in _drones)
        {
            if (d.State == 3 || !AirMath.Ok(d.Mark)) continue;
            int idx = LaserRules.ClampChannel(d.Channel) - 1;
            if (idx < 0 || idx >= bus.Length) continue;
            // An actively lasing drone takes priority on its channel over a standby drone
            if (bus[idx].Active && !d.Lasing) continue;
            bus[idx] = new LaserChannelView(
                d.Channel,
                LaserRules.PrfCode(d.Channel),
                d.Lasing,
                d.Occluded,
                d.TrackMode,
                d.At - new Vector3(0f, 12f, 0f),
                d.Mark,
                d.LastTrackVel,
                d.Id,
                d.TrackLabel);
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

    Drone? Find(int id) => id == 0 ? _drones.FirstOrDefault() : _drones.FirstOrDefault(d => d.Id == id);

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
        return true;
    }

    /// <summary>The drones in the air for the flak mounts: id, place, faction.</summary>
    public IEnumerable<(int Id, Vector3 At, int Faction)> Flying() => _drones.Where(d => d.State != 3).Select(d => (d.Id, d.At, d.Faction));

    public DroneView[] Views() => [.. _drones.Select(d => new DroneView(d.Id, d.At, d.Vel, d.Center, MathF.Max(0f, d.Fuel), d.Missiles, MathF.Max(0f, d.Health), d.State, d.Faction)
    {
        Mark = d.Mark, FuelFull = Fuel, Steered = d.Steered,
        Channel = d.Channel, Lasing = d.Lasing, Occluded = d.Occluded,
        TrackMode = d.TrackMode, TrackLabel = d.TrackLabel, TrackVel = d.LastTrackVel,
        Profile = d.Profile, Loadout = d.Loadout, MissilesMax = d.MissilesMax,
    })];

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
            h.Add(d.Channel); h.Add(d.Lasing); h.Add((int)d.TrackMode); h.Add((int)d.Profile); h.Add((int)d.Loadout);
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
