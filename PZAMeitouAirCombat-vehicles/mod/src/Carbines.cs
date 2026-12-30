// Stobe's Foundry by PZA: the Scrap Carbine fired by the player's hand. Author: PZA. Licence: GPLv3 or later.
// 0.14.0 (user 2026-12-12: "Our own semi-auto fire with a magazine. Works with WASD AND THE CONTROLLER"; plan docs/pdw-plan-2026-12-12.md):
// - asked through FoundryApi (CarbineWatch every tick while a view may fire it, CarbineFire on a press), taken at the next tick's Inputs;
// - the shooter must hold the Scrap Carbine in its crossbow slot (Fighter.Crossbow, the record 2-PZAStobesFoundry.mod), be up, with both arms;
// - one round a press (CarbineRules): from the game's crossbow muzzle (RangedTuning: 8 u ahead, 15 u up) toward the aim point, inside the game's
//   spread cone (skill + perception; 0.4 of it down the sights), the record's damage roll, range and shot speed; the shooter turns to it;
// - the next round is chambered after Kenshi's own reload time for the crossbow (skill blend of Crossbows and Dexterity); a 10-round magazine,
//   reloaded by itself when it runs dry (or a press on an empty one) from the Scrap Rounds carried (Ammunition.UseOne, one charge a round);
// - the round is a real Meitou projectile (ProjectileLaunch); the shot's flash and gunshot are Fx kind 12 (AirFrame).
// The magazines are not saved (a load starts them full): only the tick's state, hashed. Rolls: hashes of the world seed, the shooter, the shot.
using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Data.Gameplay.Combat;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Population;

namespace PZA.AirCombat.Meitou;

/// <summary>A queued carbine ask: watch (publish its state), fire at a point, reload.</summary>
public readonly record struct CarbineAsk(string Verb, CharacterId Id, Vector3 Point, bool Ads)
{
    /// <summary>0.17.38 (FoundryApi.CarbineFireRay): the crosshair's ray (the camera's eye and its forward); the Foundry finds the point (Z).</summary>
    public Vector3 Eye { get; init; }
    public Vector3 Forward { get; init; }
    public bool HasRay { get; init; }
}

/// <summary>A watched carbine for the views: held now, rounds in the magazine, the reload and the cycle left (0..1), no Scrap Rounds carried, ADS state, and exact 3D aim point.</summary>
public readonly record struct CarbineView(CharacterId Id, bool Held, int Rounds, int Magazine, float Reload, float Cycle, bool NoAmmo, bool Ads, Vector3 ShooterPos = default, Vector3 AimPoint = default, bool HasAim = false)
{
    /// <summary>2026-12-27: the Scrap Pistols are out: the arms are PistolPose's.</summary>
    public bool Pistols { get; init; }
    /// <summary>2026-12-27: and their holder rides a board or sits in a vehicle: no cone in front, each arm has its own reach (PistolRules P6).</summary>
    public bool Rides { get; init; }
}

/// <summary>One Scrap Carbine bullet tracer for AirFrame: muzzle, exact impact/end point, bullet speed (u/s), and whether it hit a body or terrain.</summary>
public readonly record struct CarbineTracer(Vector3 From, Vector3 To, float Speed, bool BodyHit, bool GroundHit);

sealed class Carbines(PopulationData data)
{
    /// <summary>2026-12-27: the Scrap Pistols; fired through the same asks (Pistols.cs).</summary>
    readonly Pistols _pistols = new(data);
    /// <summary>2026-12-27: VehicleFramework's vehicles this tick (AirSystem's link); empty without it.</summary>
    public Func<World, IReadOnlyList<VehicleTarget>> VehicleNow { get; init; } = _ => [];

    /// <summary>What someone rides (any mod's hold counts: a board, a seat).</summary>
    Ride RideOf(World world, CharacterId id)
    {
        if (!world.Characters.TryResolveNext(id, out int slot) || world.Characters.Cold(slot)?.ModHold is null) return Ride.None;
        foreach (var v in VehicleNow(world))
            if (Array.IndexOf(v.Riders, id) is var seat and >= 0) return new(true, seat == v.DriverSeat, v.Riders);
        return new(true, false, []);
    }

    /// <summary>2026-12-27: the grade of each round this system fired, for the armour it ignores (AirSystem.HitLanding); the newest 256.</summary>
    readonly SortedDictionary<int, RoundGrade> _grades = [];
    /// <summary>Whether this system fired <paramref name="round"/>, and the share of armour its grade ignores (a shot by the game's own AI: as a plain one).</summary>
    public (bool Mine, float Share) PiercesOf(int round) => _grades.TryGetValue(round, out var g) ? (true, PistolRules.Pierces(g)) : (false, PistolRules.Pierces(RoundGrade.Plain));

    /// <summary>The Scrap Carbine's CROSSBOW record and the mesh of its round (the record's live ammo; CarbineShots hears NPCs' shots by it).</summary>
    public const string CrossbowId = "2-PZAStobesFoundry.mod";
    public const string RoundMesh = @".\mods\PZAStobesFoundry\models\pza_carbine_none.mesh";
    /// <summary>A watch lapses after this many ticks without a call (the view went away).</summary>
    const int WatchTicks = 30;
    /// <summary>Closer aim points than this (u) are taken as straight ahead (the aim would swing wildly).</summary>
    const float NearAim = 5f;   // 0.17.39 (was 12: WASD 0.13 hands the game's own pick, so a body 5-12 u away is a real target)
    const int MaxGuns = 64;

    sealed class Gun
    {
        public RoundLoad Load = new(CarbineRules.Magazine, 0, 0);
        public int Rounds => Load.Count;
        /// <summary>2026-12-27: the pistols are out in its place; a reload was asked for, and the pistols get it too (Step).</summary>
        public bool Pistols, AskPistols;
        public float Cycle, CycleFull = 1f, Reload, ReloadFull = 1f;
        public long Shots, WatchedAt;
        public bool Held, NoAmmo, Ads;
        /// <summary>0.15.4: seconds since the last shot and since the carbine came up (negative: not), for the shooter's pose.</summary>
        public float SinceShot = -1f, Raised = -1f;
        /// <summary>0.17.36: the last aim point a view gave (NaN: none), seconds left of turning to it after a press, the shooter's place a
        /// tick ago, and whether it moves.</summary>
        public Vector3 Aim = new(float.NaN), Was = new(float.NaN);
        public float AimHold;
        public bool Moving;
        /// <summary>0.17.36: a view calls CarbineAim (its point is the crosshair's, every tick), not only CarbineWatch.</summary>
        public bool Aiming;
    }

    readonly SortedDictionary<long, Gun> _guns = [];

    /// <summary>Ids of the rounds this tick system fired (CarbineShots plays their gunshot from Fx, not from the projectile feed).</summary>
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<int, byte> OwnRounds = new();

    /// <summary>Visual-only high-speed bullet tracers drained by AirFrame for HDR tracer streaks and impact sparks.</summary>
    public static readonly System.Collections.Concurrent.ConcurrentQueue<CarbineTracer> Tracers = new();

    static long Key(CharacterId id) => ((long)id.Slot << 32) | (uint)id.Generation;

    public void Ask(World world, CarbineAsk a, Action<string> note, Action<Vector3, byte> fx, Action<bool, string, string[]> say,
        Action<Vector3, Vector3, float, string>? hitBehemoth = null)
    {
        if (a.Id.IsNone) return;
        var gun = GunOf(a.Id, world.Tick);
        if (gun is null) return;
        gun.WatchedAt = world.Tick;
        if (a.Verb == "watch") { (gun.Ads, gun.Aiming) = (a.Ads, false); return; }
        if (a.Verb == "aim")
        {
            // 0.17.36: FoundryApi.CarbineAim: the crosshair's point every tick; a raised carbine turns its shooter to it (Step)
            (gun.Ads, gun.Aim, gun.Aiming) = (a.Ads, a.Point, AirMath.Ok(a.Point));
            return;
        }
        if (a.Verb == "reload" && Pistols.On) gun.AskPistols = true;
        if (_pistols.OutOf(Key(a.Id)) is { Gun: { } pistol } pair && world.Characters.TryResolveNext(a.Id, out int ps) && world.Characters.Cold(ps) is { } pc)
        {
            if (a.Verb != "fire") return;
            if (a.HasRay)
            {
                if (Zero(world, ps, pistol.Stats.Range, a.Eye, a.Forward, pair.Ride.Mates) is not { } spot) { Counters.Add("carbine.zero.bad_ray"); return; }
                a = a with { Point = spot };
            }
            if (!AirMath.Ok(a.Point)) return;
            ref var faces = ref world.Characters.Next[ps];
            if (!pair.Ride.Held && CarbineRules.YawTo(faces.Position, a.Point, NearAim) is { } way && !CarbineRules.InCone(faces.Yaw, way))
            {
                (gun.Aim, gun.AimHold) = (a.Point, CarbineRules.HoldRaised);
                Counters.Add("carbine.refused.outside_cone");
                return;
            }
            gun.AimHold = 0f;
            var (who, down) = (a.Id, a.Ads);
            _pistols.Fire(world, pair, a.Id, ps, pc, a.Point, a.Ads, note, (in global::Meitou.Data.Gameplay.Combat.CrossbowStats st, Vector3 muzzle, Vector3 dir, RoundGrade g, ulong counter) =>
                Round(world, who, ps, pc, st, muzzle, dir, down, g, counter, "Scrap Pistol", fx, hitBehemoth) is not null);
            return;
        }
        if (!Holder(world, a.Id, out int slot, out var cold, out var x))
        {
            Counters.Add("carbine.refused.not_held");
            return;
        }
        if (a.Verb == "reload") { StartReload(gun, cold, x, note, say); return; }
        if (a.Verb != "fire") return;
        // 0.17.38 (Z): a ray from the view: its point is found here, in this tick's world (ZeroPoint), so the round lands on the crosshair
        if (a.HasRay)
        {
            var zero = Zero(world, slot, x.Stats.Range, a.Eye, a.Forward);
            if (zero is null) { Counters.Add("carbine.zero.bad_ray"); return; }
            a = a with { Point = zero.Value };
            Counters.Add("carbine.zero");
        }
        // 0.17.36 (C2): a press aimed outside the cone in front of the shooter fires nothing yet: the shooter turns to it (Step) and the next
        // press goes. It used to turn the shooter at once, so a press behind fired backwards
        // (only then does the Foundry turn it: WASD 0.13 faces its shooter to the crosshair itself, and a turn of ours would fight it)
        ref var facing = ref world.Characters.Next[slot];
        if (CarbineRules.YawTo(facing.Position, a.Point, NearAim) is { } want && !CarbineRules.InCone(facing.Yaw, want))
        {
            (gun.Aim, gun.AimHold) = (a.Point, CarbineRules.HoldRaised);
            Counters.Add("carbine.refused.outside_cone");
            return;
        }
        gun.AimHold = 0f;
        switch (CarbineRules.Fire(gun.Rounds, gun.Cycle, gun.Reload))
        {
            case CarbineRefusal.Reloading: Counters.Add("carbine.refused.reloading"); return;
            case CarbineRefusal.Cycling: Counters.Add("carbine.refused.cycling"); return;
            case CarbineRefusal.Empty: Counters.Add("carbine.empty_press"); StartReload(gun, cold, x, note, say); return;
        }
        Shoot(world, a, slot, cold, x, gun, note, fx, hitBehemoth);
        if (gun.Rounds <= 0) StartReload(gun, cold, x, note, say);
    }

    Gun? GunOf(CharacterId id, long tick)
    {
        long k = Key(id);
        if (_guns.TryGetValue(k, out var g)) return g;
        if (_guns.Count >= MaxGuns)
        {
            // 2026-12-27: guns that are not full are kept (Step); the one unwatched longest makes room
            long old = _guns.MinBy(kv => (kv.Value.WatchedAt, kv.Key)).Key;
            if (!Pistols.On || tick - _guns[old].WatchedAt <= WatchTicks) return null;
            _guns.Remove(old);
        }
        return _guns[k] = new Gun { WatchedAt = tick };
    }

    /// <summary>The character's slot, cold state and crossbow when it is up, has both arms and holds the Scrap Carbine.</summary>
    static bool Holder(World world, CharacterId id, out int slot, out CharacterCold cold, out CrossbowInstance x)
    {
        cold = null!;
        x = null!;
        if (!world.Characters.TryResolveNext(id, out slot) || world.Characters.Cold(slot) is not { } c) return false;
        if (c.Fighter?.Crossbow is not { } bow || bow.Data.StringId != CrossbowId) return false;
        if (c.Medical is { Dead: true } or { Incapacitated: true } or { BothArmsWork: false }) return false;
        (cold, x) = (c, bow);
        return true;
    }

    void Shoot(World world, CarbineAsk a, int slot, CharacterCold cold, CrossbowInstance x, Gun gun, Action<string> note, Action<Vector3, byte> fx,
        Action<Vector3, Vector3, float, string>? hitBehemoth = null)
    {
        var table = world.Characters;
        var combat = world.SystemOf<CombatSystem>();
        if (combat is null) return;
        ref var hot = ref table.Next[slot];
        var feet = hot.Position;
        var flat = new Vector2(a.Point.X - feet.X, a.Point.Z - feet.Z);
        bool far = AirMath.Ok(a.Point) && flat.LengthSquared() > NearAim * NearAim;
        float yaw = far ? MathF.Atan2(flat.X, flat.Y) : hot.Yaw;
        hot.Yaw = yaw;   // the shooter turns to the aim (F169: yaw 0 faces +Z)
        // the muzzle from the yaw it fires with; 0.17.39: for a point closer than twice the barrel's reach the muzzle comes back to half the
        // distance, so a close body is shot from in front of the shooter, never past it
        float reachOut = far ? MathF.Min(RangedTuning.BarrelForward, 0.5f * flat.Length()) : RangedTuning.BarrelForward;
        var muzzle = feet + new Vector3(MathF.Sin(yaw) * reachOut, RangedTuning.BarrelHeight, MathF.Cos(yaw) * reachOut);
        var to = far ? a.Point - muzzle : new Vector3(MathF.Sin(yaw), 0, MathF.Cos(yaw));
        if (!(to.LengthSquared() > 1e-6f)) return;
        var dir = Vector3.Normalize(to);

        var grade = Pistols.On ? gun.Load.Next : RoundGrade.Plain;
        if (Round(world, a.Id, slot, cold, x.Stats, muzzle, dir, a.Ads, grade, (1UL << 40) | ((ulong)gun.Shots << 3), "Scrap Carbine", fx, hitBehemoth) is not { } shot) return;
        gun.Load = gun.Load.Fired();
        gun.Shots++;
        gun.SinceShot = 0f;
        float blend = CarbineRules.Blend(StatGetter.Get(cold, StatsEnumerated.Crossbows, false), StatGetter.Get(cold, StatsEnumerated.Dexterity, false));
        var tune = AirSettings.Now.Carbine;
        gun.Cycle = gun.CycleFull = tune.Cycle >= 0f ? tune.Cycle : RangedFormulas.ReloadTime(blend, x.Stats.ReloadMin, x.Stats.ReloadMax);
        Counters.Add(a.Ads ? "carbine.shot_ads" : "carbine.shot_hip");
        if (gun.Shots <= 3 || gun.Shots % 25 == 0)
            note($"carbine: c:{a.Id.Slot}.{a.Id.Generation} shot {gun.Shots} ({gun.Rounds} left), {shot.Damage:0} pierce, spread {shot.Spread:0.0} deg{(a.Ads ? " down the sights" : "")}, next in {gun.Cycle:0.00} s");
    }

    /// <summary>One round of a hand gun into the world, with its flash, its streak and its case: how hard and how wide it went; null: it could not be launched.</summary>
    (float Damage, float Spread)? Round(World world, CharacterId id, int slot, CharacterCold cold, in global::Meitou.Data.Gameplay.Combat.CrossbowStats stats, Vector3 muzzle, Vector3 dir, bool ads,
        RoundGrade grade, ulong counter, string name, Action<Vector3, byte> fx, Action<Vector3, Vector3, float, string>? hitBehemoth)
    {
        var table = world.Characters;
        if (world.SystemOf<CombatSystem>() is not { } combat) return null;
        ref var hot = ref table.Next[slot];
        float range = stats.Range * PistolRules.Range(grade);
        float skill = StatGetter.Get(cold, StatsEnumerated.Crossbows, false);
        float perception = StatGetter.Get(cold, StatsEnumerated.Perception, false);
        float spread = CarbineRules.Spread(RangedFormulas.Deviation(stats.AccuracyDeviation, skill, perception), ads);
        ulong key = Rng.Key(id);
        float u = Rng.Float(Rng.Hash(world.Seed, key, RngPurpose.Ranged, counter));
        float spin = Rng.Float(Rng.Hash(world.Seed, key, RngPurpose.Ranged, counter + 1));
        float w = Rng.Float(Rng.Hash(world.Seed, key, RngPurpose.Ranged, counter + 2));
        dir = RangedFormulas.Deviate(dir, u * spread, spin);
        var tune = AirSettings.Now.Carbine;
        float damage = (stats.PierceMin + w * (stats.PierceMax - stats.PierceMin)) * tune.Damage * PistolRules.Damage(grade);   // 0.17.38: the feel's damage

        // 0.15.4: the round's intended target, the first body off the shooter's faction along its line (CarbineRules); a player's aimed hit
        // on it is an assault (Projectile.Turret), and the victim fights back, as when attacking
        var (target, targetGen) = FirstBody(world, slot, cold.Faction, muzzle, dir * range);
        hitBehemoth?.Invoke(muzzle, muzzle + dir * range, damage, name);
        var round = new RoundSpec(slot, hot.Generation, cold.Faction, cold.IsPlayer, skill, muzzle, dir, stats.ShotSpeed, range, damage,
            RangedFormulas.FriendlyAvoidance(StatGetter.Get(cold, StatsEnumerated.FriendlyFire, false)), RoundMesh, target, targetGen,
            Assault: cold.IsPlayer && target >= 0);
        Counters.Add(target >= 0 ? "carbine.shot_at_body" : "carbine.shot_at_nothing");
        int shot = ProjectileLaunch.Launch(combat, round);
        if (shot < 0)
        {
            Counters.Add("carbine.launch_failed");
            return null;
        }
        OwnRounds[shot] = 0;
        _grades[shot] = grade;
        while (_grades.Count > 256) _grades.Remove(_grades.Keys.First());
        if (Pistols.On) Pistols.Throw(muzzle - dir * 3f, hot.Yaw, Rng.Hash(world.Seed, key, RngPurpose.Ranged, counter + 3));
        while (OwnRounds.Count > 64) foreach (var old in OwnRounds.Keys.Order().Take(16)) OwnRounds.TryRemove(old, out _);
        fx(muzzle, 12);
        // Compute exact tracer endpoint (body chest, else terrain intersection along flight ray, else max range)
        var endPt = muzzle + dir * range;
        bool bodyHit = target >= 0 && target < table.Next.Length && table.Next[target].Alive;
        bool groundHit = false;
        if (bodyHit)
        {
            endPt = table.Next[target].Position + new Vector3(0f, 11.5f, 0f);
        }
        else
        {
            // Step along the ray to catch ground/hill impacts for spark & dust feedback
            const int steps = 16;
            float stepLen = range / steps;
            for (int k = 1; k <= steps; k++)
            {
                var p = muzzle + dir * (stepLen * k);
                float gy = world.Walkability.GroundHeight(p.X, p.Z, p.Y + 40f);
                if (float.IsFinite(gy) && p.Y <= gy + 1.5f)
                {
                    endPt = new Vector3(p.X, gy + 1.2f, p.Z);
                    groundHit = true;
                    break;
                }
            }
        }
        Tracers.Enqueue(new CarbineTracer(muzzle, endPt, MathF.Max(200f, stats.ShotSpeed), bodyHit, groundHit));
        while (Tracers.Count > 32) Tracers.TryDequeue(out _);
        return (damage, spread);
    }

    void StartReload(Gun gun, CharacterCold cold, CrossbowInstance x, Action<string> note, Action<bool, string, string[]> say)
    {
        if (gun.Reload > 0f || gun.Rounds >= CarbineRules.Magazine) return;
        if (!Pistols.Carries(cold.Inventory))
        {
            if (!gun.NoAmmo) say(true, "No Scrap Rounds left.", []);
            gun.NoAmmo = true;
            Counters.Add("carbine.no_ammo");
            return;
        }
        gun.NoAmmo = false;
        float blend = CarbineRules.Blend(StatGetter.Get(cold, StatsEnumerated.Crossbows, false), StatGetter.Get(cold, StatsEnumerated.Dexterity, false));
        gun.Reload = gun.ReloadFull = CarbineRules.MagazineReload(blend);
        Counters.Add("carbine.reload");
        note($"carbine: reloading, {gun.Reload:0.0} s");
    }

    /// <summary>One tick: the cycles and reloads run down; a finished reload takes the rounds from the inventory; lapsed watches are dropped.</summary>
    public void Step(World world, float dt, Action<string> note, Action<bool, string, string[]> say)
    {
        List<long>? drop = null;
        foreach (var (k, gun) in _guns)
        {
            if (world.Tick - gun.WatchedAt > WatchTicks && gun.Reload <= 0f && gun.Cycle <= 0f && (!Pistols.On || gun.Rounds >= CarbineRules.Magazine && !_pistols.Busy(k))) { (drop ??= []).Add(k); continue; }
            var id = new CharacterId((int)(k >> 32), (int)(uint)k);
            gun.Held = Holder(world, id, out int hs, out var cold, out var x);
            var pair = _pistols.Step(world, k, id, dt, note, say, gun.AskPistols, Pistols.On ? RideOf(world, id) : Ride.None);
            gun.AskPistols = false;
            // whoever is gone, or carries neither any more, is forgotten
            if (Pistols.On && !gun.Held && pair is null && world.Tick - gun.WatchedAt > WatchTicks && gun.Reload <= 0f) { (drop ??= []).Add(k); continue; }
            bool carbine = gun.Held;
            gun.Pistols = pair is { Out: true };
            if (gun.Pistols && world.Characters.TryResolveNext(id, out int armed) && world.Characters.Cold(armed) is { } armedCold) (gun.Held, hs, cold) = (true, armed, armedCold);
            gun.AimHold = MathF.Max(0f, gun.AimHold - dt);
            if (gun.SinceShot >= 0f) gun.SinceShot = gun.SinceShot + dt > 60f ? -1f : gun.SinceShot + dt;
            bool up = gun.Held && world.Tick - gun.WatchedAt <= WatchTicks && (gun.Ads || (gun.Pistols ? pair!.SinceShot : gun.SinceShot) is >= 0f and < CarbineRules.HoldRaised);
            gun.Raised = up ? MathF.Min(MathF.Max(gun.Raised, 0f) + dt, 60f) : -1f;
            if (gun.Held) Hold(world, hs, cold, gun, up || gun.AimHold > 0f, dt);
            if (gun.Cycle > 0f) gun.Cycle = MathF.Max(0f, gun.Cycle - dt);
            // 2026-12-27: between fights the carbine tops itself up
            if (Pistols.On && carbine && !gun.Pistols && gun.Rounds < CarbineRules.Magazine && gun.Reload <= 0f && gun.SinceShot is < 0f or > PistolRules.TopUpAfter
                && (world.Tick + hs) % 15 == 0 && Pistols.Carries(cold.Inventory) && _pistols.Nearest(world, hs, cold) > PistolRules.Quiet) StartReload(gun, cold, x, note, say);
            if (gun.Reload <= 0f || gun.Pistols) continue;   // the hands are busy with the pistols: the magazine change waits
            gun.Reload -= dt;
            if (gun.Reload > 0f) continue;
            gun.Reload = 0f;
            if (!carbine) continue;   // put away or knocked down mid-reload: nothing goes in
            int had = gun.Rounds;
            gun.Load = Pistols.Fill(cold.Inventory, gun.Load, CarbineRules.Magazine);
            int got = gun.Rounds - had;
            gun.NoAmmo = got == 0;
            Counters.Add(got > 0 ? "carbine.reloaded" : "carbine.reload_no_ammo");
        }
        if (drop is not null) foreach (long k in drop) _guns.Remove(k);
        _pistols.Forget(_guns.Keys);
        // 0.15.4: the poses for the animation's parallel step (read-only there, replaced whole here)
        var poses = new Dictionary<long, (float SinceShot, float Raised, float Reload, float ReloadFull)>();
        foreach (var (k, gun) in _guns)
            if (gun.Held && !gun.Pistols && !gun.Moving && (gun.Raised >= 0f || gun.Reload > 0f || gun.SinceShot is >= 0f and < CarbineRules.ShotSeconds))
                poses[k] = (gun.SinceShot, gun.Raised, gun.Reload, gun.ReloadFull);
        s_poses = poses;
    }

    static volatile Dictionary<long, (float SinceShot, float Raised, float Reload, float ReloadFull)> s_poses = [];

    /// <summary>0.17.38 ("Carbine fires only on your command", user 2026-12-14: "my character will auto attack people regardless"): the game's crossbow
    /// AI shoots a player's character's crossbow only in Ranged mode (Orders.RangedMode); a player's character with the Scrap Carbine equipped
    /// keeps that order off, so it fires only when asked. Every 10 ticks; NPCs keep theirs.</summary>
    // 0.17.38 (the user's clip 2026-12-15: "my character is engaging in martial arts, and breaking to go fight people"): Ranged off alone made the
    // game take a carbine carrier for a melee fighter, so it ran at enemies bare-handed. 0.17.38 4d33f6f set it Passive (no attack on sight),
    // and the user's 0.30.2 log (09:19) still showed Kihaku's martial arts on a Holy Sentinel closing in (t2865, before any blow on him):
    // Passive does not stop a fight the player started. 0.17.39 (the user's choice: "No melee at all"): the carrier is Passive AND on the
    // game's Block order (CombatSystem.Act: "the Block order: defends, starts no attack"), so it never swings, blocks what comes, and shoots
    // only on command. The orders the Foundry set go back off when the carbine comes off or the setting is off; an order the player had set
    // already stays. An order the Foundry set that is found cleared by someone else (the player, another mod) is logged and left off.
    readonly Dictionary<long, global::Meitou.Simulation.Player.CharacterOrders> _ordered = [];
    /// <summary>Carriers whose held orders someone else cleared: not set again while the carbine stays out.</summary>
    readonly HashSet<long> _leftOff = [];
    const global::Meitou.Simulation.Player.CharacterOrders RangedOrder = global::Meitou.Simulation.Player.CharacterOrders.Ranged;
    const global::Meitou.Simulation.Player.CharacterOrders Held = global::Meitou.Simulation.Player.CharacterOrders.Passive;

    static MethodInfo? s_disengage;

    /// <summary>Blocks melee engagement (CombatSystem.Engage) for player characters holding the Scrap Carbine while CarbineCommandOnly is ON,
    /// so enemies closing in never hijack stance/facing/movement into melee or break ADS/WASD play.</summary>
    public static string ApplyNoMelee(Harmony h)
    {
        var engage = AccessTools.Method(typeof(CombatSystem), "Engage");
        s_disengage = AccessTools.Method(typeof(CombatSystem), "Disengage", [typeof(World), typeof(CharacterId)]);
        if (engage is null) return "carbine no-melee: CombatSystem.Engage missing in this Meitou";
        h.Patch(engage, prefix: new HarmonyMethod(typeof(Carbines), nameof(EngagePrefix)));
        return "carbine no-melee: patched CombatSystem.Engage (player Carbine carrier never auto-aggros into melee)";
    }

    static bool EngagePrefix(CharacterTable table, CharacterId attacker, ref bool __result)
    {
        if (!AirSettings.Now.CarbineCommandOnly) return true;
        if (!table.TryResolveNext(attacker, out int slot) || table.Cold(slot) is not { IsPlayer: true } c) return true;
        if (!Pistols.Ours(c.Fighter?.Crossbow?.Data.StringId)) return true;
        if (c.Medical is { Dead: true } or { Incapacitated: true }) return true;
        __result = false;
        Counters.Add("carbine.melee_blocked");
        return false;
    }

    public void CommandOnly(World world, Action<string> note)
    {
        if (world.Tick % 10 != 0) return;
        var table = world.Characters;
        bool on = AirSettings.Now.CarbineCommandOnly;
        for (int s = 0; s < table.HighWater; s++)
        {
            if (!table.Next[s].Alive || table.Cold(s) is not { IsPlayer: true } c) continue;
            var id = table.IdOf(s);
            long k = Key(id);
            bool carbine = on && Pistols.Ours(c.Fighter?.Crossbow?.Data.StringId);
            _ordered.TryGetValue(k, out var mine);
            if (!carbine)
            {
                _leftOff.Remove(k);
                if (mine != 0)
                {
                    c.Orders &= ~mine;
                    _ordered.Remove(k);
                    Counters.Add("carbine.orders_back");
                    note($"carbine: c:{id.Slot}.{id.Generation} back from {mine} (no carbine, or the setting is off)");
                }
                continue;
            }
            if ((c.Orders & RangedOrder) != 0)
            {
                c.Orders &= ~RangedOrder;
                Counters.Add("carbine.ranged_off");
                note($"carbine: c:{id.Slot}.{id.Generation}'s Ranged order off (the carbine fires on command)");
            }
            if (c.InCombat && s_disengage is not null && world.SystemOf<CombatSystem>() is { } combatSys)
            {
                try { s_disengage.Invoke(combatSys, [world, id]); Counters.Add("carbine.melee_disengaged"); }
                catch { }
            }
            // ours, cleared since by someone else: logged once, left off (the player's choice wins)
            var lost = mine & ~c.Orders;
            if (lost != 0)
            {
                _ordered[k] = mine & ~lost;
                _leftOff.Add(k);
                Counters.Add("carbine.orders_cleared_by_other");
                note($"carbine: c:{id.Slot}.{id.Generation}'s {lost} cleared by the player or another mod while the carbine is out; left off");
                continue;
            }
            if (_leftOff.Contains(k)) continue;
            var add = Held & ~c.Orders & ~mine;
            if (add != 0)
            {
                c.Orders |= add;
                _ordered[k] = mine | add;
                Counters.Add("carbine.held_orders_on");
                note($"carbine: c:{id.Slot}.{id.Generation} {add} while the carbine is out (never swings, blocks, fires on command)");
            }
        }
        if (_ordered.Count > 0)
            foreach (long k in _ordered.Keys.ToArray())
                if (!table.TryResolveNext(new CharacterId((int)(k >> 32), (int)(uint)k), out _)) { _ordered.Remove(k); _leftOff.Remove(k); }
    }

    /// <summary>The game's crossbow hold (CombatSystem: a drawn crossbow is WeaponKinds of the Bow category).</summary>
    static readonly WeaponKinds BowHold = HandHold.OfCategory((int)WeaponCategory.Bow).Weapon;

    /// <summary>0.17.36: a held carbine this tick: whether its shooter moves; while it is up (down the sights, just shot or a press pending)
    /// the carbine is in hand (the game sheathes a player's weapon out of a fight each tick; this system runs after it) and the shooter turns
    /// toward the aim at TurnRate (C1).</summary>
    static void Hold(World world, int slot, CharacterCold cold, Gun gun, bool up, float dt)
    {
        ref var hot = ref world.Characters.Next[slot];
        var flat = new Vector2(hot.Position.X - gun.Was.X, hot.Position.Z - gun.Was.Z);
        gun.Moving = AirMath.Ok(gun.Was) && dt > 0f && flat.Length() / dt > CarbineRules.MoveSpeed;
        gun.Was = hot.Position;
        if (!up) return;
        if (gun.Pistols)
        {
            // the carbine stays on the back; the hands are the pistols' (PistolPose)
            if (cold.DrawnWeapon == BowHold) cold.DrawnWeapon = WeaponKinds.None;
        }
        else if (cold.DrawnWeapon != BowHold)
        {
            cold.DrawnWeapon = BowHold;
            Counters.Add("carbine.drawn");
        }
        // the turn: toward CarbineAim's point every tick, or toward a press refused outside the cone (AimHold)
        if (gun.Pistols && cold.ModHold is not null) return;   // a rider is never turned
        if ((gun.AimHold > 0f || gun.Aiming) && CarbineRules.YawTo(hot.Position, gun.Aim, NearAim) is { } want) hot.Yaw = CarbineRules.Turn(hot.Yaw, want, dt);
    }

    /// <summary>0.15.4: the combat move source (ModContext.AddCombatMove): the game's crossbow clips for a carbine shooter (CarbineRules.Pose).</summary>
    public static CombatMove? Move(World world, CharacterId id, long tick)
    {
        if (!s_poses.TryGetValue(Key(id), out var p)) return null;
        return CarbineRules.Pose(p.SinceShot, p.Raised, p.Reload, p.ReloadFull) is { } pose ? CombatMove.Clip(pose.Clip, pose.Progress) : null;
    }

    /// <summary>The first body other than the shooter's faction's along <paramref name="seg"/> from <paramref name="from"/>: its slot and
    /// generation, or (-1, 0). Alive and not carried, the click hull by its race (CombatSystem.HullHalf; lying: as high as wide).</summary>
    /// <summary>0.17.38 (Z): the crosshair's point for a ray from the view: every body but the shooter (alive, not carried; FirstBody's hull) and
    /// the ground, out to the carbine's range plus the camera's distance.</summary>
    static Vector3? Zero(World world, int shooter, float range, Vector3 eye, Vector3 forward, CharacterId[]? mates = null)
    {
        var table = world.Characters;
        var bodies = new List<(Vector3, Vector3)>();
        for (int s = 0; s < table.HighWater; s++)
        {
            if (s == shooter || !table.Next[s].Alive || table.Cold(s) is not { Race: { } race, Medical: { } med, CarriedBy.IsNone: true }) continue;
            if (mates is { Length: > 0 } && Array.Exists(mates, m => m.Slot == s && m.Generation == table.Next[s].Generation)) continue;   // the shooter's own passengers
            float k = 0.5f * med.ScaleK;
            float hy = med.Incapacitated || med.Prone ? MathF.Max(race.HullX, race.HullZ) : race.HullY;
            bodies.Add((table.Next[s].Position, new Vector3(race.HullX * k, hy * k, race.HullZ * k)));
        }
        float reach = range + Vector3.Distance(eye, table.Next[shooter].Position);
        return CarbineRules.ZeroPoint(eye, forward, reach, bodies, (gx, gz) => world.Walkability.GroundHeight(gx, gz, 100000f));
    }

    static (int Slot, int Generation) FirstBody(World world, int shooter, int faction, Vector3 from, Vector3 seg)
    {
        var table = world.Characters;
        int best = -1;
        float bestT = float.MaxValue;
        for (int s = 0; s < table.HighWater; s++)
        {
            if (s == shooter || !table.Next[s].Alive || table.Cold(s) is not { Race: { } race, Medical: { } med, CarriedBy.IsNone: true } c) continue;
            if (c.Faction == faction) continue;
            float k = 0.5f * med.ScaleK;
            float hy = med.Incapacitated || med.Prone ? MathF.Max(race.HullX, race.HullZ) : race.HullY;
            if (CarbineRules.EnterBox(from, seg, table.Next[s].Position, new Vector3(race.HullX * k, hy * k, race.HullZ * k)) is { } t && t < bestT)
                (best, bestT) = (s, t);
        }
        return best < 0 ? (-1, 0) : (best, table.Next[best].Generation);
    }

    public void Hash(ref StateHasher h)
    {
        _pistols.Hash(ref h);
        h.Add(_grades.Count);
        foreach (var (round, grade) in _grades) { h.Add(round); h.Add((int)grade); }
        h.Add(_ordered.Count);
        foreach (var (k, o) in _ordered.OrderBy(e => e.Key)) { h.Add(k); h.Add((int)o); }
        h.Add(_leftOff.Count);
        h.Add(_guns.Count);
        foreach (var (k, g) in _guns)
        {
            h.Add(k); h.Add(g.Rounds); h.Add(g.Load.Fine); h.Add(g.Load.Match); h.Add(g.Cycle); h.Add(g.Reload); h.Add(g.Shots); h.Add(g.SinceShot); h.Add(g.Raised);
        }
    }

    /// <summary>The pistols that are out, for the picture.</summary>
    public PistolView[] PistolViews(World world)
    {
        var shown = new List<PistolView>();
        foreach (var (k, g) in _guns)
            if (g.Pistols && _pistols.View(world, k, new CharacterId((int)(k >> 32), (int)(uint)k), g.Aim, g.Aiming, g.Raised >= 0f) is { } v) shown.Add(v);
        return [.. shown];
    }

    /// <summary>What a view reads while the pistols are out: both magazines as one; loading or cycling only when neither hand can fire.</summary>
    static CarbineView PistolState(CharacterId id, Gun g, Pistols.Pair p)
    {
        bool ready = p.Ready(0) || p.Ready(1);
        float loads = 0f, cycle = 0f;
        if (!ready)
            for (int h = 0; h < 2; h++)
                if (p.Has[h] && p.Load[h].Count > 0 && p.Reload[h] <= 0f) cycle = MathF.Max(cycle, Math.Clamp(p.Cycle[h] / PistolRules.Cycle, 0f, 1f));
                else if (p.Has[h] && p.Reload[h] > 0f) loads = Math.Clamp(p.Reload[h] / p.Full[h], 0f, 1f);
        if (cycle > 0f) loads = 0f;
        return new(id, true, p.Rounds, p.Holds, loads, cycle, p.NoAmmo, g.Ads, g.Was, g.Aim, g.Aiming && AirMath.Ok(g.Was) && AirMath.Ok(g.Aim)) { Pistols = true, Rides = p.Ride.Held };
    }

    /// <summary>Whether this one's gun is aimed by the player's own hand right now (the hit cue).</summary>
    public bool AimedByHand(CharacterId id) => _guns.TryGetValue(((long)id.Slot << 32) | (uint)id.Generation, out var g) && (g.Aiming || g.AimHold > 0f);

    public CarbineView[] Views() =>
        [.. _guns.Select(kv => kv.Value.Pistols && _pistols.OutOf(kv.Key) is { } pair ? PistolState(new CharacterId((int)(kv.Key >> 32), (int)(uint)kv.Key), kv.Value, pair) : new CarbineView(new CharacterId((int)(kv.Key >> 32), (int)(uint)kv.Key), kv.Value.Held, kv.Value.Rounds,
            CarbineRules.Magazine, kv.Value.ReloadFull > 0 ? Math.Clamp(kv.Value.Reload / kv.Value.ReloadFull, 0f, 1f) : 0f,
            kv.Value.CycleFull > 0 ? Math.Clamp(kv.Value.Cycle / kv.Value.CycleFull, 0f, 1f) : 0f, kv.Value.NoAmmo, kv.Value.Ads,
            kv.Value.Was, kv.Value.Aim, kv.Value.Aiming && AirMath.Ok(kv.Value.Was) && AirMath.Ok(kv.Value.Aim)))];
}
