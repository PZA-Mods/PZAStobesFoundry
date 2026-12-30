// Stobe's Foundry by PZA (Meitou). Author: PZA. Licence: GPLv3 or later.
// FoundryApi: the public door for other mods (first caller: PZA's WASD & Controller Support, its Gun view). Found by type name
// "PZA.AirCombat.Meitou.FoundryApi" (static class); neither mod references the other. Before 0.17.43 it was AirCombatApi: that name still
// answers (AirCombatApi.cs only forwards here), so look for FoundryApi first and AirCombatApi second. Every member takes and returns only
// CharacterId, int, float, bool and System.Numerics.Vector3. Members are only ever added, never renamed or removed: read Version first. Safe from any thread,
// never throws; meant to be called once per simulation tick (WASD: Driver.OnTick).
//
// Conventions: positions in world units (10 to the metre) in the same frame as CharacterSnapshot.Position; yaw and pitch in radians, yaw with
// the character's facing convention (F169: yaw 0 faces +Z, a yaw faces (sin yaw, cos yaw) on X / Z), pitch above the horizon. Reads come from
// the last published snapshot (AirView), one tick old at most. Aim / Fire / Leave are queued and applied at the next tick's Inputs.
//
// Version 1 (2026-12-04): Manning, MountPose, MountLimits, Aim (a hold that lapses after Mounts.HoldTicks = 30 ticks without a call, then the
// gun's own aim takes over again), Fire (false while reloading), Reload, HitChance, LeadPoint, Leave.
using System.Collections.Concurrent;
using System.Numerics;
using Meitou.Simulation;

namespace PZA.AirCombat.Meitou;

public static class FoundryApi
{
    /// <summary>The contract version (14: aircraft in VR / external flight views; 13: where the Behemoths are; 12: CarbineRides; 11: air strikes; 10: the IEDs on command; 9: Behemoth mounted weapons radial & crosshair fire; 8: CarbineFireRay; 4: Scrap Carbine; 3: OnSpot; 2: Aiming).</summary>
    public const int Version = 14;

    #region Version 14: aircraft in VR / external flight views (2026-12-30, for TimeLight VR; zero impact unless an external view holds a plane)

    static readonly ConcurrentQueue<PlaneCommand> s_planes = new();
    static readonly object s_viewHoldLock = new();
    static int s_heldPlane;
    static long s_heldUntilTick, s_holdAllUntilTick;

    /// <summary>Version 14: an external flight view (such as VR) holds <paramref name="planeId"/> for <paramref name="ticks"/> ticks so Stobe's Foundry's
    /// desktop FlightView does not hijack the camera, lock the mouse, or overwrite flight input. Auto-lapses if not renewed.</summary>
    public static void PlaneHoldView(int planeId, int ticks = 30)
    {
        if (planeId <= 0) return;
        long now = Latest?.Tick ?? 0;
        lock (s_viewHoldLock)
        {
            s_heldPlane = planeId;
            s_heldUntilTick = now + Math.Clamp(ticks, 5, 180);
        }
    }

    /// <summary>Version 14: releases an external flight view hold on <paramref name="planeId"/> immediately.</summary>
    public static void PlaneReleaseView(int planeId)
    {
        lock (s_viewHoldLock)
            if (planeId <= 0 || s_heldPlane == planeId) (s_heldPlane, s_heldUntilTick, s_holdAllUntilTick) = (0, 0, 0);
    }

    internal static bool IsPlaneViewHeld(int planeId, long tick)
    {
        if (planeId <= 0) return false;
        lock (s_viewHoldLock) return (s_heldPlane == planeId && tick <= s_heldUntilTick) || tick <= s_holdAllUntilTick;
    }

    /// <summary>Version 14: true while <paramref name="id"/> sits in a Foundry aircraft (pilot or second seat); <paramref name="planeId"/> is its id (0 when not).</summary>
    public static bool PlanePiloting(CharacterId id, out int planeId)
    {
        planeId = 0;
        if (id.IsNone || Latest is not { } v) return false;
        foreach (var p in v.Planes)
            if (p.Pilot == id || p.Second == id)
            {
                planeId = p.Id;
                return true;
            }
        return false;
    }

    /// <summary>Version 14: live pose and flight mode of aircraft <paramref name="planeId"/>. False when no such craft exists.</summary>
    public static bool PlaneState(int planeId, out Vector3 pos, out Quaternion rot, out Vector3 vel, out float speed, out float above,
        out bool flying, out bool heli, out bool hovers, out bool hovering)
    {
        (pos, rot, vel, speed, above, flying, heli, hovers, hovering) = (default, Quaternion.Identity, default, 0f, 0f, false, false, false, false);
        if (planeId <= 0 || Latest is not { } v) return false;
        foreach (var p in v.Planes)
            if (p.Id == planeId)
            {
                var f = Airframe.Of(p.Kind);
                (pos, rot, vel, speed, above, flying, heli, hovers, hovering) =
                    (p.At, p.Turn, p.Velocity, p.Speed, p.Above, p.Flying, f.Heli is not null, f.Hovers, p.Hovering);
                return true;
            }
        return false;
    }

    /// <summary>Version 14: spawns an aircraft of <paramref name="kind"/> (console word or alias, e.g. "ironspider", "skimmer", "duster", "sf51", "gutterhog")
    /// under <paramref name="pilot"/>. Also holds the external view briefly so desktop FlightView does not flash open on spawn.</summary>
    public static bool PlaneSpawn(CharacterId pilot, string kind, bool inAir = false)
    {
        if (NetLink.Joined || pilot.IsNone || s_planes.Count >= MaxAsks) return false;
        int k = Airframe.Find(kind);
        if (k < 0) return false;
        long now = Latest?.Tick ?? 0;
        lock (s_viewHoldLock) s_holdAllUntilTick = now + 30;
        s_planes.Enqueue(new PlaneCommand("spawn", 0, pilot) { Tick = 0, Kind = k, InAir = inAir });
        Counters.Add("api.plane.spawn");
        return true;
    }

    /// <summary>Version 14: sends flight controls to <paramref name="planeId"/> and renews the external view hold.</summary>
    public static bool PlaneInput(int planeId, Vector3 aim, float throttle, float pitch, float roll, float yaw,
        Vector3 slide, bool hover, bool brake, bool fire, bool drop, bool rockets)
    {
        if (NetLink.Joined || planeId <= 0 || s_planes.Count >= MaxAsks) return false;
        PlaneHoldView(planeId, 30);
        s_planes.Enqueue(new PlaneCommand("input", planeId)
        {
            Tick = 0, Aim = AirMath.Ok(aim) ? aim : Vector3.Zero, Throttle = throttle, Pitch = pitch, Roll = roll, Yaw = yaw,
            Slide = AirMath.Ok(slide) ? slide : Vector3.Zero, Hover = hover, Brake = brake, Arcade = AirSettings.Now.PlaneArcade,
            Fire = fire, Drop = drop, Rockets = rockets, Help = AirSettings.Now.PlaneHelp,
        });
        return true;
    }

    /// <summary>Version 14: exits <paramref name="planeId"/> cleanly on the ground (&lt; 5 m/s) or bails out mid-air, and releases the external view hold.</summary>
    public static bool PlaneBail(int planeId)
    {
        if (NetLink.Joined || planeId <= 0 || s_planes.Count >= MaxAsks) return false;
        PlaneReleaseView(planeId);
        s_planes.Enqueue(new PlaneCommand("bail", planeId) { Tick = 0 });
        Counters.Add("api.plane.bail");
        return true;
    }

    /// <summary>Version 14: resupplies guns, rockets, bombs and hull of <paramref name="planeId"/>.</summary>
    public static bool PlaneResupply(int planeId)
    {
        if (NetLink.Joined || planeId <= 0 || s_planes.Count >= MaxAsks) return false;
        s_planes.Enqueue(new PlaneCommand("resupply", planeId) { Tick = 0 });
        Counters.Add("api.plane.resupply");
        return true;
    }

    internal static bool TakePlaneAsk(out PlaneCommand cmd) => s_planes.TryDequeue(out cmd!);

    #endregion

    #region Version 13: where the Behemoths are (2026-12-28, for NarkOS' maps; also under the old name AirCombatApi, version 10)

    /// <summary>Version 13: how many Behemoths (Stobe and the like) are in the world now, for <see cref="TryGetBehemoth"/>. 0 before the first tick.</summary>
    public static int BehemothCount => Latest?.Behemoths.Length ?? 0;

    /// <summary>Version 13: the Behemoth at <paramref name="index"/> (0 to BehemothCount - 1). <paramref name="id"/> stays his own, the index may change from
    /// tick to tick. <paramref name="pos"/> is the ground under him, <paramref name="altitude"/> how high over it he flies (units, 0 on foot),
    /// <paramref name="scale"/> his size (1 is about 9.9 m tall), <paramref name="gaitPhase"/> how far in his stride he is, <paramref name="laserEnd"/>
    /// where his chest laser ends (zero unless <paramref name="laserActive"/>), <paramref name="team"/> his side in a duel. Reading only. False (and
    /// zeros): there is none at that index.</summary>
    public static bool TryGetBehemoth(int index, out int id, out Vector3 pos, out float yaw, out float scale, out float gaitPhase, out float altitude,
        out bool laserActive, out Vector3 laserEnd, out byte team)
    {
        (id, pos, yaw, scale, gaitPhase, altitude, laserActive, laserEnd, team) = (0, default, 0f, 0f, 0f, 0f, false, default, 0);
        if (Latest is not { } v || (uint)index >= (uint)v.Behemoths.Length) return false;
        var b = v.Behemoths[index];
        if (!AirMath.Ok(b.Pos)) return false;
        bool laser = b.LaserActive && AirMath.Ok(b.LaserEnd);
        (id, pos, yaw, scale, gaitPhase, altitude, laserActive, laserEnd, team) = (b.Id, b.Pos, b.Yaw, b.Scale, b.GaitPhase, b.Altitude, laser, laser ? b.LaserEnd : default, b.Team);
        return true;
    }

    #endregion

    #region Version 11: air strikes called from a vehicle (2026-12-27)

    static readonly ConcurrentQueue<PlaneCommand> s_strikes = new();

    /// <summary>Version 11: calls an air strike. <paramref name="caller"/> is one of the player's characters sitting in a VehicleFramework vehicle, <paramref name="kind"/> 0 guns,
    /// 1 rockets, 2 bombs, <paramref name="spot"/> the place on the ground, at most 2 km away. False when it cannot be called now (StrikeState says how long to wait). The craft flies
    /// itself, never fires with the player's people near the spot, and leaves; what goes wrong later is said on the screen.</summary>
    public static bool CallStrike(CharacterId caller, int kind, Vector3 spot)
    {
        if (NetLink.Joined || !AirSettings.Now.Planes || Latest is not { Enabled: true } v || kind is < 0 or > 2 || !AirMath.Ok(spot) || v.StrikeWait > 0 || !v.Riders.Contains(caller) || s_strikes.Count >= 4) return false;
        s_strikes.Enqueue(new PlaneCommand("strike", 0, caller) { Tick = 0, Aim = spot, Kind = kind });
        Counters.Add("api.strike");
        return true;
    }

    /// <summary>Version 11: <paramref name="ready"/>: the seconds until the next strike can be called (0: now); <paramref name="flying"/>: how many are in the air. False: strikes are off here.</summary>
    public static bool StrikeState(out float ready, out int flying)
    {
        (ready, flying) = (0f, 0);
        if (NetLink.Joined || !AirSettings.Now.Planes || Latest is not { Enabled: true } v) return false;
        (ready, flying) = (v.StrikeWait, v.Planes.Count(p => p.Strike));
        return true;
    }

    /// <summary>Version 11: sends every strike in the air home. False: there is none.</summary>
    public static bool RecallStrikes()
    {
        if (!StrikeState(out _, out int flying) || flying == 0) return false;
        s_strikes.Enqueue(new PlaneCommand("recall") { Tick = 0 });
        return true;
    }

    internal static bool TakeStrike(out PlaneCommand ask) => s_strikes.TryDequeue(out ask!);

    #endregion

    #region Version 10: the player's IEDs on command (2026-12-24, for WASD & Controller Support's vehicle dial)

    static int s_detonate;

    /// <summary>Version 10: how many charges DetonateCommandCharges would set off now: <paramref name="planted"/> (planted or strapped to an animal)
    /// and <paramref name="carBombs"/> (rigged in a vehicle). The player's own only; worn vests are never counted. False (and zeros) when there are
    /// none, before the first tick, and in a joined multiplayer game.</summary>
    public static bool CommandCharges(out int planted, out int carBombs)
    {
        (planted, carBombs) = (0, 0);
        if (NetLink.Joined || Latest is not { } v) return false;
        foreach (var c in v.Charges)
            if (!c.Due && ChargeRules.GoesOnCommand(c.Kind, c.Vest, c.Faction, v.PlayerFaction))
            {
                if (c.Vehicle != 0) carBombs++; else planted++;
            }
        return planted + carBombs > 0;
    }

    /// <summary>Version 10: sets off every charge CommandCharges counts, at the next tick. Never a worn vest, never another faction's. It is the
    /// caller's job to ask the player twice: it can include the car they sit in (CarBombIn). False when there is nothing to set off. Calling it again
    /// before that tick does nothing more.</summary>
    public static bool DetonateCommandCharges()
    {
        if (!CommandCharges(out _, out _)) return false;
        Interlocked.Exchange(ref s_detonate, 1);
        Counters.Add("api.detonate_all");
        return true;
    }

    /// <summary>Version 10: true when VehicleFramework vehicle <paramref name="vehicleId"/> carries one of the charges DetonateCommandCharges sets off.</summary>
    public static bool CarBombIn(int vehicleId)
    {
        if (vehicleId <= 0 || NetLink.Joined || Latest is not { } v) return false;
        foreach (var c in v.Charges)
            if (c.Vehicle == vehicleId && !c.Due && ChargeRules.GoesOnCommand(c.Kind, c.Vest, c.Faction, v.PlayerFaction)) return true;
        return false;
    }

    internal static bool TakeDetonateAll() => Interlocked.Exchange(ref s_detonate, 0) == 1;

    #endregion

    /// <summary>Version 8 (2026-12-14, the user: "did we 'zero' it ... Because the aim feels weird"): CarbineFire with the crosshair's ray instead
    /// of a point: <paramref name="eye"/> the camera's position, <paramref name="forward"/> the crosshair's direction from it. The Foundry finds
    /// the point in the world (every body's hull but the shooter's, the ground) and fires from the muzzle straight to it, so the round lands on
    /// the crosshair at any range. Same refusals as CarbineFire.</summary>
    public static bool CarbineFireRay(CharacterId id, Vector3 eye, Vector3 forward, bool ads)
    {
        if (CarbineOf(id) is { Held: true } c && (c.Reload > 0f || c.Cycle > 0f))
        {
            Counters.Add(c.Reload > 0f ? "api.carbine.refused.reloading" : "api.carbine.refused.cycling");
            return false;
        }
        Counters.Add("api.carbine.fire_ray");
        return QueueCarbine(new CarbineAsk("fire", id, default, ads) { Eye = eye, Forward = forward, HasRay = true });
    }

    /// <summary>Version 7 (2026-12-14): Settings > Mods "Carbine full auto": a view keeps calling CarbineFire every tick while fire is held; the
    /// Foundry fires at the feel's time between shots (CarbineFire returns false in between). Off: one round a press.</summary>
    public static bool CarbineFullAuto => AirSettings.Now.CarbineFullAuto;

    /// <summary>Version 5 (2026-12-13, PZA's Motor Pool's gun trucks): a gun of <paramref name="kind"/> ("flak", "field", "howitzer",
    /// "catapult" or "rocket") rides VehicleFramework vehicle <paramref name="vehicleId"/>: it stands at <paramref name="localOffset"/> in the
    /// vehicle's frame (u, +Z forward) facing <paramref name="localYaw"/> (radians, 0 = the vehicle's forward), and its gunner is whoever sits
    /// in seat <paramref name="seat"/> (the framework holds them). The same vehicle and seat again return the gun already there. Not saved:
    /// call it after every load and when the vehicle appears. The gun leaves the world with its vehicle. Call from a world system's serial
    /// phase (SlowWorld), on the world's own machine. Returns the gun's mount id, 0 when refused (no such kind or vehicle, too many guns).</summary>
    public static int AttachMount(string kind, int vehicleId, int seat, Vector3 localOffset, float localYaw)
    {
        try
        {
            GunKind? k = (kind ?? "").Trim().ToLowerInvariant() switch
            {
                "flak" => GunKind.Flak, "field" => GunKind.Field, "howitzer" => GunKind.Howitzer, "catapult" => GunKind.Catapult, "rocket" or "rockets" => GunKind.Rocket, _ => null,
            };
            return k is { } gk && AirSystem.Current is { } air ? air.AttachMount(gk, vehicleId, seat, localOffset, localYaw) : 0;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Log.Exception("FoundryApi.AttachMount", e);
            return 0;
        }
    }

    /// <summary>Version 5: the gun <paramref name="mountId"/> leaves its vehicle and the world. False when it is no vehicle's gun.</summary>
    public static bool DetachMount(int mountId)
    {
        try { return AirSystem.Current?.DetachMount(mountId) ?? false; }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Log.Exception("FoundryApi.DetachMount", e);
            return false;
        }
    }

    internal static volatile bool AimingNow;

    /// <summary>Version 2 (2026-12-08, user: "Shell here ... put me into 3rd/1st person mode and wouldn't let me mark a location"): true while the
    /// player is choosing a spot to shell. A view that follows a gunner (WASD's Gun view) stays out of the way until it is over.</summary>
    public static bool Aiming => AimingNow;

    /// <summary>The last view AirSystem published (null before the first world tick).</summary>
    internal static volatile AirView? Latest;

    static readonly ConcurrentQueue<MountAsk> s_asks = new();
    const int MaxAsks = 256;

    /// <summary>True while <paramref name="id"/> mans a flak mount; <paramref name="mount"/> is its number (0 when not).</summary>
    public static bool Manning(CharacterId id, out int mount)
    {
        mount = 0;
        if (Latest is not { } v) return false;
        foreach (var m in v.Mounts)
            if (!m.Gunner.IsNone && m.Gunner == id)
            {
                mount = m.Id;
                return true;
            }
        return false;
    }

    /// <summary>Version 3 (2026-12-09, user: the gunner "will just man the gun ... and then it does nothing unless you fire"): true while the gun has
    /// a spot order. The gun then shells the spot by itself; a view that holds the gun's aim (WASD's Gun view) would take that from it, so it stays out.</summary>
    public static bool OnSpot(int mount) => Find(mount) is { HasSpot: true };

    /// <summary>The gun's pivot (the breech, Mounts.Muzzle over the mount's floor) and the barrels' yaw and pitch now. False: no such mount.</summary>
    public static bool MountPose(int mount, out Vector3 pivot, out float yaw, out float pitch)
    {
        (pivot, yaw, pitch) = (default, 0f, 0f);
        if (Find(mount) is not { } m) return false;
        float lift = m.Kind == GunKind.Flak && m.Small ? Mounts.Muzzle * AirFrame.VehicleFlakScale : Mounts.Muzzle;
        (pivot, yaw, pitch) = (m.At + new Vector3(0, lift, 0), m.AimYaw, m.Pitch);
        return true;
    }

    /// <summary>The gun's arc: yaw all the way round (-pi to pi), pitch -5 to 85 degrees. False: no such mount.</summary>
    public static bool MountLimits(int mount, out float yawMin, out float yawMax, out float pitchMin, out float pitchMax)
    {
        (yawMin, yawMax, pitchMin, pitchMax) = (MountAim.YawMin, MountAim.YawMax, MountAim.PitchMin, MountAim.PitchMax);
        return Find(mount) is not null;
    }

    /// <summary>The player aims the gun at (yaw, pitch), clamped to the arc. Call every tick: the hold lapses after 30 ticks without a call and
    /// the gun's own aim (and its own fire) take over again. False: no such manned mount, or non-finite angles.</summary>
    public static bool Aim(int mount, float yaw, float pitch)
    {
        var m = Find(mount);
        var why = HandRules.Aim(m is not null, m is { Gunner.IsNone: false }, MountAim.Clamp(yaw, pitch) is not null, s_asks.Count, MaxAsks);
        if (why != HandRefusal.None) return Refuse("aim", why, mount);
        return Queue(new MountAsk("aim", mount, yaw, pitch, default));
    }

    /// <summary>One flak shell along the held aim (its timer set on the flyer nearest the aim line). False while reloading, or no such manned
    /// mount. Only while the aim is held (the gun's own fire is automatic otherwise).</summary>
    public static bool Fire(int mount)
    {
        var m = Find(mount);
        var why = HandRules.Fire(m is not null, m is { Gunner.IsNone: false }, m?.Reload ?? 0f, s_asks.Count, MaxAsks);
        if (why != HandRefusal.None) return Refuse("fire", why, mount);
        Counters.Add("api.fire.queued");
        return Queue(new MountAsk("fire", mount, 0, 0, default));
    }

    /// <summary>The reload still to go, 0 (ready) to 1 (just fired), for a reload ring. 0 for no such mount.</summary>
    public static float Reload(int mount) => Find(mount) is { } m ? Math.Clamp(m.Reload / Mounts.Reload, 0f, 1f) : 0f;

    /// <summary>The closed-form chance a shell bursts within reach of the current target (C8), 0 to 1; 0 with no target.</summary>
    public static float HitChance(int mount) => Find(mount) is { } m && float.IsFinite(m.Chance) ? Math.Clamp(m.Chance, 0f, 1f) : 0f;

    /// <summary>The predicted burst point on the current target (where a shell from the gun would meet it), when there is a target.</summary>
    public static bool LeadPoint(int mount, out Vector3 point)
    {
        point = default;
        if (Find(mount) is not { HasLead: true } m) return false;
        point = m.Lead;
        return true;
    }

    /// <summary><paramref name="id"/> leaves the gun it mans (the gun's own "Leave the flak gun"). False: it mans none.</summary>
    public static bool Leave(CharacterId id)
    {
        if (!Manning(id, out _)) return Refuse("leave", HandRefusal.NoGunner, 0);
        return Queue(new MountAsk("leave", 0, 0, 0, id));
    }

    /// <summary>A refused ask: counted, said once in the log, false.</summary>
    static bool Refuse(string verb, HandRefusal why, int mount)
    {
        Log.Refused(HandRules.Rule(verb, why), HandRules.Say(verb, why, mount));
        return false;
    }

    #region Scrap Carbine (version 4, 0.14.0)

    static readonly ConcurrentQueue<CarbineAsk> s_carbine = new();

    /// <summary>Version 4 (2026-12-12): a view that may fire <paramref name="id"/>'s Scrap Carbine calls this every tick (it lapses 30 ticks
    /// after the last call); <paramref name="ads"/>: aiming down the sights now. Its state then shows in <see cref="CarbineState"/>.</summary>
    public static bool CarbineWatch(CharacterId id, bool ads) => QueueCarbine(new CarbineAsk("watch", id, default, ads));

    /// <summary>One press of the trigger: a round toward <paramref name="aimPoint"/> (world units; the shooter turns to it), with the tighter
    /// spread when <paramref name="ads"/>. Refused (counted, false) while a round is being chambered or a magazine goes in; a press on an empty
    /// magazine reloads it. Applied at the next tick.</summary>
    public static bool CarbineFire(CharacterId id, Vector3 aimPoint, bool ads)
    {
        if (CarbineOf(id) is { Held: true } c && (c.Reload > 0f || c.Cycle > 0f))
        {
            Counters.Add(c.Reload > 0f ? "api.carbine.refused.reloading" : "api.carbine.refused.cycling");
            return false;
        }
        Counters.Add("api.carbine.fire");
        return QueueCarbine(new CarbineAsk("fire", id, aimPoint, ads));
    }

    /// <summary>A magazine goes in now (when it is not full and Scrap Rounds are carried).</summary>
    public static bool CarbineReload(CharacterId id) => QueueCarbine(new CarbineAsk("reload", id, default, false));

    /// <summary>Version 6 (2026-12-14, user: in 3rd person "right-click doesn't aim right", "they can shoot backwards"): CarbineWatch with the
    /// crosshair's point, called every tick instead of it. While the carbine is up (<paramref name="ads"/>, or a shot or a press in the last
    /// 1.5 s) the shooter turns toward <paramref name="aimPoint"/> (720 degrees a second) and holds the carbine in hand; a moving shooter keeps
    /// its running legs. CarbineFire fires only within 60 degrees of where the shooter faces; a press outside turns it there first (with
    /// CarbineWatch too). A view that faces the shooter to the crosshair itself (WASD 0.13) keeps CarbineWatch: the Foundry then turns it only
    /// after a press outside the cone.</summary>
    public static bool CarbineAim(CharacterId id, Vector3 aimPoint, bool ads) => QueueCarbine(new CarbineAsk("aim", id, aimPoint, ads));

    /// <summary>The watched Scrap Carbine of <paramref name="id"/>: rounds in the magazine, its size, the magazine change still to go (1 just
    /// begun, 0 none) and the next round's chambering left (1 just fired, 0 ready), no Scrap Rounds carried. False: not held (or not watched).</summary>
    public static bool CarbineState(CharacterId id, out int rounds, out int magazine, out float reload, out float cycle, out bool noAmmo)
    {
        (rounds, magazine, reload, cycle, noAmmo) = (0, CarbineRules.Magazine, 0f, 0f, false);
        if (CarbineOf(id) is not { Held: true } c) return false;
        (rounds, magazine, reload, cycle, noAmmo) = (c.Rounds, c.Magazine, c.Reload, c.Cycle, c.NoAmmo);
        return true;
    }

    /// <summary>Version 12 (2026-12-27): <paramref name="id"/> has Scrap Pistols out while riding a board or sitting in a vehicle: the 60 degree cone
    /// in front does not hold then and the shooter is never turned. Send every press; one no arm reaches (further back than 110 degrees) is refused here.</summary>
    public static bool CarbineRides(CharacterId id) => CarbineOf(id) is { Held: true, Rides: true };

    static CarbineView? CarbineOf(CharacterId id)
    {
        if (Latest is not { } v) return null;
        foreach (var c in v.Carbines)
            if (c.Id == id) return c;
        return null;
    }

    static bool QueueCarbine(CarbineAsk a)
    {
        if (a.Id.IsNone || s_carbine.Count >= MaxAsks) return false;
        s_carbine.Enqueue(a);
        return true;
    }

    internal static bool TakeCarbineAsk(out CarbineAsk ask) => s_carbine.TryDequeue(out ask);

    #endregion

    // 0.16.0: the Tactical IED Vest
    static readonly ConcurrentQueue<CharacterId> s_vest = new();

    /// <summary>Sets off the IED vest <paramref name="wearer"/> wears, at the next tick (false: the queue is full). Nothing happens when they wear
    /// none (the log says so).</summary>
    public static bool VestDetonate(CharacterId wearer)
    {
        if (wearer.IsNone || s_vest.Count >= MaxAsks) return false;
        s_vest.Enqueue(wearer);
        Counters.Add("api.vest.queued");
        return true;
    }

    /// <summary>Whether <paramref name="wearer"/> wears an armed IED vest (the last published snapshot).</summary>
    public static bool VestWorn(CharacterId wearer) => Latest?.Charges.Any(c => c.Vest && c.Wearer == wearer) == true;

    internal static bool TakeVestAsk(out CharacterId wearer) => s_vest.TryDequeue(out wearer);

    internal static void ClearQueues()
    {
        while (s_asks.TryDequeue(out _)) { }
        while (s_carbine.TryDequeue(out _)) { }
        while (s_vest.TryDequeue(out _)) { }
        while (s_behemoth.TryDequeue(out _)) { }
        while (s_strikes.TryDequeue(out _)) { }
        while (s_planes.TryDequeue(out _)) { }
        PlaneReleaseView(0);
        TakeDetonateAll();
    }

    #region Behemoth / Stobe Mounted Weapons (version 9, 0.17.43)

    static readonly ConcurrentQueue<BehemothCommand> s_behemoth = new();
    static readonly (string Name, string Verb, bool Aimed)[] s_behemothWeapons =
    [
        ("Rockets",        "fire",   true),
        ("Field Gun (L)",  "field",  true),
        ("Flak Burst (R)", "flak",   true),
        ("Laser",          "laser",  true),
        ("MIRV",           "strike", true),
        ("Stomp",          "stomp",  false),
        ("Sweep",          "sweep",  false),
        ("Roar",           "wow",    false),
        ("Flourish",       "flourish", false),
        ("Ground Slam",    "slam",   false),   // 0.20.0; last, so the older indexes stay
        ("Lightning Palm", "palm",   true),    // 0.21.0
        ("White Phosphorus", "wp",   true),    // 0.27.1
    ];

    /// <summary>Version 9: true while <paramref name="id"/> is riding a Behemoth (Stobe); <paramref name="behemothId"/> is its id (0 when not).</summary>
    public static bool BehemothRiding(CharacterId id, out int behemothId)
    {
        behemothId = 0;
        if (id.IsNone || Latest is not { } v) return false;
        foreach (var b in v.Behemoths)
            if (b.HasRider && b.Rider == id)
            {
                behemothId = b.Id;
                return true;
            }
        return false;
    }

    /// <summary>Version 9: number of selectable Stobe weapons/abilities for WASD's radial menu.</summary>
    public static int BehemothWeaponCount => s_behemothWeapons.Length;

    /// <summary>Version 9: display label of Stobe weapon/ability <paramref name="index"/> (0..BehemothWeaponCount-1).</summary>
    public static string BehemothWeaponName(int index) =>
        index >= 0 && index < s_behemothWeapons.Length ? s_behemothWeapons[index].Name : "";

    /// <summary>Version 9: whether weapon <paramref name="index"/> takes a world aim point (crosshair/ADS) vs instant trigger (Stomp/Sweep/Roar).</summary>
    public static bool BehemothWeaponNeedsAim(int index) =>
        index >= 0 && index < s_behemothWeapons.Length && s_behemothWeapons[index].Aimed;

    /// <summary>Version 9: fires Stobe weapon/ability <paramref name="weaponIndex"/> on <paramref name="behemothId"/> toward <paramref name="aimPoint"/> (ignored for Stomp/Sweep/Roar).</summary>
    public static bool BehemothFire(int behemothId, int weaponIndex, Vector3 aimPoint)
    {
        if (behemothId <= 0 || weaponIndex < 0 || weaponIndex >= s_behemothWeapons.Length || s_behemoth.Count >= MaxAsks)
            return false;
        var (_, verb, aimed) = s_behemothWeapons[weaponIndex];
        if (aimed && !AirMath.Ok(aimPoint)) return false;
        var target = aimed ? new Vector3(aimPoint.X, float.NaN, aimPoint.Z) : default;
        s_behemoth.Enqueue(new BehemothCommand(verb, behemothId, target) { Tick = 0 });
        Counters.Add("api.behemoth." + verb);
        return true;
    }

    internal static bool TakeBehemothAsk(out BehemothCommand cmd) => s_behemoth.TryDequeue(out cmd!);

    #endregion

    /// <summary>AirSystem.Inputs takes the queued asks.</summary>
    internal static bool TakeAsk(out MountAsk ask) => s_asks.TryDequeue(out ask);

    static bool Queue(MountAsk a)
    {
        if (s_asks.Count >= MaxAsks) return false;
        s_asks.Enqueue(a);
        return true;
    }

    static MountView? Find(int mount)
    {
        if (Latest is not { } v) return null;
        foreach (var m in v.Mounts)
            if (m.Id == mount) return m;
        return null;
    }
}
