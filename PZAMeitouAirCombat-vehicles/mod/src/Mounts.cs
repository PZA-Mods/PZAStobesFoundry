// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// Flak mounts (0.2): a gun placed in the world, drawn as the game's Multi-Barrel Harpoon Turret, that a character mans. Meitou API v4:
// - the gunner is held at the gun's seat by CharacterCold.ModHold (this mod's carrier number 1000 + the mount's id) and is the gunner of a
//   real turret no building site holds (CharacterCold.CarriedTurret at the gun, efficiency 1, in a fight too): the game's own turret code
//   aims and fires its harpoons at ground enemies, and this mod fires flak at flyers;
// - flak: the nearest flyer of another faction (a character over FlyHeight above the ground, or another mod's carrier floor) within Range;
//   a shot only when the closed-form burst chance (AirMath.BurstChance, C8: sigma = spread x range) is at least MinChance, one per Reload s.
// - artillery (0.4, GunKind Field / Howitzer, rules in Core/Guns.cs E5-E6): the same mount with a field gun or a howitzer on it, firing at
//   ENEMY ground targets (AggroSystem.IsEnemy: never at traders or townsfolk), laid at the carriage's turn rate, a flat shot or a lob;
//   or, on a "spot" order (user 2026-12-05: "arc mortars at a town"), at a point on the ground until told to stop: a barrage, the
//   shells' own scatter spreading it;
// - saved (IModSaveData through AirSystem): the mounts' places, turns and kinds; the gunner sits down again when ordered (not saved).
using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Carriers;

namespace PZA.AirCombat.Meitou;

/// <summary>Place a flak mount (Y NaN: on the ground there), man one with a character, or leave it.</summary>
public sealed record MountCommand(string Ask, int Mount = 0, Vector3 At = default, float Yaw = 0, CharacterId Gunner = default) : SimCommand
{
    /// <summary>What a placed mount carries (0.4).</summary>
    public GunKind Kind { get; init; } = GunKind.Flak;
}

/// <summary>A mount as the renderer and the panel see it.</summary>
public readonly record struct MountView(int Id, Vector3 At, float Yaw, Vector3 Aim, CharacterId Gunner, string Target, int Fired, float Reload, float Chance)
{
    /// <summary>The barrels' aim now (yaw in the character's facing convention, pitch above the horizon), radians.</summary>
    public float AimYaw { get; init; }
    public float Pitch { get; init; }
    /// <summary>A player (FoundryApi.Aim) holds the aim this tick.</summary>
    public bool Held { get; init; }
    /// <summary>The predicted burst point on the current target (C3 / C10 lead), when there is one.</summary>
    public Vector3 Lead { get; init; }
    public bool HasLead { get; init; }
    /// <summary>The gun on it (0.4) and the tick of its last shot (the frame kicks the barrel back from it).</summary>
    public GunKind Kind { get; init; }
    /// <summary>0.6.1: rockets left (a launcher).</summary>
    public int Ammo { get; init; }
    /// <summary>0.7.0: seated by the job; who carries the gun.</summary>
    public bool ByJob { get; init; }
    public CharacterId Hauler { get; init; }
    /// <summary>0.17.18: the VehicleFramework vehicle it rides (0: none).</summary>
    public int Vehicle { get; init; }
    /// <summary>0.29.0: a turret the player built on a wall (Mounts.WallRecord): the game draws and mans it.</summary>
    public bool OnWall { get; init; }
    /// <summary>0.44.0: one of the carrier's own guns (Core\ShipGuns.cs).</summary>
    public bool OnShip => ShipGuns.Is(Id);
    /// <summary>The small flak (AirFrame.VehicleFlakScale): on a vehicle or a wall.</summary>
    public bool Small => Vehicle > 0 || OnWall;
    public long FiredTick { get; init; } = -1;
    /// <summary>The point an artillery piece is ordered to shell (HasSpot), else none.</summary>
    public Vector3 Spot { get; init; }
    public bool HasSpot { get; init; }
}

/// <summary>A player's hand on a mount (FoundryApi): aim for a while, fire once, or leave.</summary>
public readonly record struct MountAsk(string Kind, int Mount, float Yaw, float Pitch, CharacterId Who);

public sealed class Mounts
{
    /// <summary>The look: the game's Multi-Barrel Harpoon Turret (BUILDING 2874).</summary>
    public const string Record = "2874-gamedata.base";
    /// <summary>Range u (120 m), a flyer's least height over the ground u, the least burst chance to fire, seconds between shots, the muzzle height.</summary>
    public const float Range = 1800f, FlyHeight = 60f, MinChance = 0.15f, Reload = 0.3f, Muzzle = FlakRig.Trunnion, Seat = 11f;   // Muzzle: the trunnion over the floor, Seat: behind it (the Meshy model, tools/art/build_flak.py)
    public const int MaxMounts = 32;
    /// <summary>0.12.3: how far over the published pivot (FoundryApi.MountPose) a player's Gun view looks from, u: WASD's GunRules.Lift.</summary>
    public const float SightLift = 4f;
    /// <summary>0.12.3: how far under the sight's ground point a hand shot aims, u (so it meets the ground there, not skims a crest).</summary>
    public const float SightSink = 0.5f;

    sealed class Mount
    {
        public int Id;
        public Vector3 At, Aim = Vector3.UnitZ;
        public float Yaw, Reload, Chance;
        public CharacterId Gunner = CharacterId.None;
        public AimAt? Target;
        public int Fired;
        /// <summary>The barrels' aim (radians), the player's held aim until tick HoldUntil, a fire asked by the player, the lead point.</summary>
        public float AimYaw, Pitch, HoldYaw, HoldPitch;
        public long HoldUntil = -1;
        public bool FireAsk;
        public Vector3? Lead;
        public GunKind Kind;
        public long FiredTick = -1;
        public Vector3? Spot;
        /// <summary>0.17.1: the player is choosing a spot for this gun: it holds its fire (no target of its own, no old spot) until the spot
        /// is ordered or the choosing is cancelled.</summary>
        public bool Holding;
        /// <summary>The spot whose "no shot" reason was logged (once per order).</summary>
        public Vector3? SpotWhySaid;
        /// <summary>0.6.1: the rockets left in a launcher's rack (Magazine; other guns: unused).</summary>
        public int Ammo = Magazine.Size;
        /// <summary>0.7.0: the gunner was seated by the gun-crew job; the player's order in hand when they sat (a new one gets them up).</summary>
        public bool ByJob;
        public object? OrderMark;
        /// <summary>0.7.1: the tick of the player's last fire ask (a job gunner fires by itself until then, Gunnery G1).</summary>
        public long LastAsk = -1;
        /// <summary>0.7.0: hauling: who carries the gun, where it is to be set down; who is walking up to lift it, since when.</summary>
        public CharacterId Hauler = CharacterId.None, Fetcher = CharacterId.None;
        public Vector3? SetDownAt;
        public long FetchTick;
        /// <summary>0.17.18: the VehicleFramework vehicle it rides (0: none), the seat its gunner sits in, where on the vehicle it stands
        /// and which way it faces there; the vehicle's yaw and velocity as last seen (u/s), and its place then.</summary>
        public int Vehicle, Seat;
        public Vector3 Offset;
        public float LocalYaw, VehicleYaw = float.NaN;
        public Vector3 VehicleVel, VehicleWas = new(float.NaN);
        /// <summary>0.17.41: true when a non-player NPC autonomously manned this gun during combat; tracks idle time before standing down.</summary>
        public bool AutoNpc;
        /// <summary>0.29.0: the player-built turret (a building of WallRecord) this gun is, by its site id (null: not one). The game places it on
        /// its turret spots, draws it and mans it; this mod aims and fires. Turn: the barrels' yaw from the building's, without a jump at 180 degrees.</summary>
        public string? Site;
        public float Turn;
        public bool Small => Vehicle > 0 || Site is not null;
        public float NpcIdle;
        /// <summary>0.44.0: the carrier it stands on (null: none), and the tick its player was last told that she is in the way.</summary>
        public Deck? Ship;
        public long StoppedSaid = -1000;
    }

    /// <summary>0.17.18: FoundryApi.AttachMount: a gun of <paramref name="kind"/> on vehicle <paramref name="vehicle"/>'s seat
    /// <paramref name="seat"/> at <paramref name="offset"/> (its local frame), facing <paramref name="localYaw"/>. The same vehicle and
    /// seat again return the gun already there. Its place comes with the next step. The mount's id; 0 when refused.</summary>
    public int Attach(GunKind kind, int vehicle, int seat, Vector3 offset, float localYaw, Action<string> note, World? world = null, AirSystem? air = null)
    {
        if (vehicle <= 0 || seat < 0 || !AirMath.Ok(offset) || !float.IsFinite(localYaw)) { Counters.Add("vmount.refused"); return 0; }
        if (_mounts.Find(o => o.Vehicle == vehicle && o.Seat == seat) is { } already) return already.Id;
        if (_mounts.Count(o => o.Site is null && !ShipGuns.Is(o.Id)) >= MaxMounts) { Counters.Add("vmount.refused_cap"); return 0; }
        var m = new Mount { Id = ++_next, Kind = kind, Vehicle = vehicle, Seat = seat, Offset = offset, LocalYaw = localYaw, At = new Vector3(float.NaN) };
        (m.Pitch, m.AimYaw) = (kind == GunKind.Flak ? 0.6f : 0.1f, 0f);
        _mounts.Add(m);
        if (world is not null && air is not null && !Ride(world, m, air, 0f)) { _mounts.Remove(m); Counters.Add("vmount.no_vehicle"); return 0; }
        Counters.Add("vmount.attached");
        note($"{Name(kind)} {m.Id}: attached to vehicle {vehicle}, seat {seat}");
        return m.Id;
    }

    /// <summary>0.17.18: FoundryApi.DetachMount: the gun leaves its vehicle (and the world). False when it is not a vehicle's gun.</summary>
    public bool Detach(int id, Action<string> note)
    {
        if (Find(id) is not { Vehicle: > 0 } m) return false;
        _mounts.Remove(m);
        Counters.Add("vmount.detached");
        note($"{Name(m.Kind)} {m.Id}: detached from vehicle {m.Vehicle}");
        return true;
    }

    /// <summary>0.17.18: a vehicle's gun this tick: on the vehicle (V1), its gunner whoever sits in its seat (VehicleFramework holds them;
    /// no ModHold, no CarriedTurret of ours), turned with the vehicle. False when the vehicle is gone (the gun goes too).</summary>
    bool Ride(World world, Mount m, AirSystem air, float dt)
    {
        if (air.VehicleOf(world, m.Vehicle) is not { Destroyed: false } v || VehicleMount.Pose(v.Position, v.Rotation, m.Offset, m.LocalYaw) is not var (at, yaw))
            return false;
        float vyaw = VehicleMount.YawOf(v.Rotation);
        // the barrels turn with the vehicle (their aim is in the world's frame): a turning truck carries them round
        if (float.IsFinite(m.VehicleYaw)) m.AimYaw += vyaw - m.VehicleYaw;
        else m.AimYaw = yaw;
        m.VehicleYaw = vyaw;
        m.VehicleVel = AirMath.Ok(m.VehicleWas) && dt > 0 ? (v.Position - m.VehicleWas) / dt : Vector3.Zero;
        if (!AirMath.Ok(m.VehicleVel) || m.VehicleVel.Length() > 3000f) m.VehicleVel = Vector3.Zero;
        m.VehicleWas = v.Position;
        (m.At, m.Yaw) = (at, yaw);
        m.Aim = MountAim.Dir(m.AimYaw, m.Pitch);
        var rider = m.Seat < v.Riders.Length ? v.Riders[m.Seat] : CharacterId.None;
        if (!rider.IsNone && world.Characters.TryResolveNext(rider, out int s) && world.Characters.Cold(s) is { Medical: { Dead: false, Incapacitated: false } })
        {
            if (m.Gunner != rider) Counters.Add("vmount.gunner");
            m.Gunner = rider;
        }
        else m.Gunner = CharacterId.None;
        return true;
    }

    #region Wall turrets (0.29.0)

    /// <summary>The BUILDING "Twin Flak Turret" (tools/kmod Pdw.cs), a turret of the game's own kind: it snaps to walls, towers and roofs. Its record
    /// has a range of next to nothing, so the game's own turret code never fires a harpoon from it.</summary>
    public const string WallRecord = "12-PZAStobesFoundry.mod";
    /// <summary>The gun's floor over the building's foot, u (its pedestal; tools/art/build_wall_flak.py RISE), and wall guns at most.</summary>
    public const float WallRise = 3.5f;
    public const int MaxWallGuns = 64;
    const int WallScan = 10;

    /// <summary>Every WallScan ticks: a gun for each finished wall turret that has none yet.</summary>
    void FindWallGuns(World world, Action<string> note)
    {
        if (world.Tick % WallScan != 0) return;
        foreach (var site in world.Buildings.All)
        {
            if (site.Record != WallRecord || !site.Complete || site.Destroyed || _mounts.Any(m => m.Site == site.Id)) continue;
            if (_mounts.Count(m => m.Site is not null) >= MaxWallGuns) { Counters.Add("wall_gun.refused_cap"); return; }
            var m = new Mount { Id = ++_next, Kind = GunKind.Flak, Site = site.Id, Pitch = 0.3f };
            Stand(m, site);
            (m.AimYaw, m.Aim) = (m.Yaw, MountAim.Dir(m.Yaw, m.Pitch));
            _mounts.Add(m);
            Counters.Add("wall_gun.found");
            note($"wall flak {m.Id}: on turret {site.Id} at {AirSystem.V(m.At)}");
        }
    }

    static void Stand(Mount m, global::Meitou.Simulation.Construction.BuildSite site) =>
        (m.At, m.Yaw) = (site.Position + Vector3.Transform(new Vector3(0, WallRise, 0), site.Rotation), global::Meitou.Data.World.TownBuildings.YawOf(site.Rotation));

    /// <summary>A wall turret this tick: where its building stands, its gunner whoever the game has at it. False when the building is gone.</summary>
    static bool OnWall(World world, Mount m, Dictionary<string, int> gunners)
    {
        if (world.Buildings.Find(m.Site!) is not { Complete: true, Destroyed: false } site) return false;
        Stand(m, site);
        var was = m.Gunner;
        m.Gunner = gunners.TryGetValue(m.Site!, out int slot) ? world.Characters.IdOf(slot) : CharacterId.None;
        if (m.Gunner == was) return true;
        Counters.Add(m.Gunner.IsNone ? "wall_gun.left" : "wall_gun.manned");
        (m.Target, m.Lead, m.HoldUntil, m.FireAsk) = (null, null, -1, false);
        return true;
    }

    /// <summary>Who mans which of the game's turrets now, by the turret's key.</summary>
    static Dictionary<string, int> Gunners(World world)
    {
        var at = new Dictionary<string, int>(StringComparer.Ordinal);
        var table = world.Characters;
        for (int s = 0; s < table.HighWater; s++)
            if (table.Next[s].Alive && table.Cold(s) is { Gunning: { } key }) at.TryAdd(key, s);
        return at;
    }

    /// <summary>The angles the game shows a wall turret's parts at (yaw from its building, then pitch: down is positive), by site id; and its aim.</summary>
    internal static volatile IReadOnlyDictionary<string, (float[] Angles, Vector3 Aim)> WallAngles = new Dictionary<string, (float[], Vector3)>();

    void ShowWallGuns()
    {
        if (!_mounts.Any(m => m.Site is not null))
        {
            if (WallAngles.Count > 0) WallAngles = new Dictionary<string, (float[], Vector3)>();
            return;
        }
        var shown = new Dictionary<string, (float[], Vector3)>(StringComparer.Ordinal);
        foreach (var m in _mounts)
        {
            if (m.Site is null) continue;
            m.Turn = MountAim.Unwrap(m.Turn, m.AimYaw - m.Yaw);
            shown[m.Site] = ([m.Turn, -m.Pitch], m.At + m.Aim * 500f);
        }
        WallAngles = shown;
    }

    #endregion

    /// <summary>Ticks a player's Aim holds the gun without being renewed (WASD calls it every tick), then the auto aim takes over again.</summary>
    public const int HoldTicks = 30;
    /// <summary>A player's shot takes as its proximity target the flyer nearest the aim line within this angle (radians), if any.</summary>
    public const float AimCone = 0.2f;

    readonly List<Mount> _mounts = [];
    int _next;
    public int LastPlacedId => _next;
    /// <summary>0.6.0: a line for the player's own screen (AirSystem.Say). Refusals and warnings go here as well as to the log.</summary>
    public Action<bool, string, string[]> Say { get; set; } = (_, _, _) => { };

    /// <summary>A spot order: an artillery piece shells the point (Y NaN: the ground there) until "unspot". A flak mount refuses.</summary>
    void SpotOrder(World world, MountCommand c, Action<string> note)
    {
        if (Find(c.Mount) is not { } m || m.Kind == GunKind.Flak)
        {
            note($"spot refused: {(Find(c.Mount) is null ? "no gun " + c.Mount : "a flak mount shoots at flyers, not at the ground")}");
            return;
        }
        if (!m.Hauler.IsNone)
        {
            note($"spot refused: gun {m.Id} is being carried");
            Say(true, "The gun is being carried: set it down first.", []);
            return;
        }
        var at = c.At;
        if (float.IsNaN(at.Y) && float.IsFinite(at.X) && float.IsFinite(at.Z)) at.Y = world.Walkability.GroundHeight(at.X, at.Z, 100000f);
        if (!AirMath.Ok(at))
        {
            note("spot refused: no ground there");
            return;
        }
        m.Spot = at;
        m.Holding = false;   // 0.17.1: the chosen spot ends the hold
        Counters.Add("gun.spot.ordered");
        float off = Vector3.Distance(at, m.At);
        note($"{Name(m.Kind)} {m.Id}: ordered to shell {AirSystem.V(at)} ({off / 10:0} m off)");
        // 0.5.3 (2026-12-06: "I chose a spot to shell and see nothing"): an order the gun cannot carry out says so (0.6.0: on the player's screen too)
        var spec = GunSpec.Of(m.Kind);
        foreach (var (text, args) in PlayerSay.SpotWarnings(!m.Gunner.IsNone, off, spec?.MinRange ?? 0f, spec?.MaxRange ?? float.MaxValue,
                     m.Kind == GunKind.Rocket ? m.Ammo : -1, m.Reload))
        {
            string why = PlayerSay.Fill(text, args);
            Log.Refused(text == PlayerSay.NoGunner ? "gun.spot.unmanned" : text == PlayerSay.Restocking ? "gun.spot.no_ammo" : "gun.spot.out_of_range",
                $"spot ordered on {Name(m.Kind)} {m.Id}: {why}");
            note("  " + why);
            Say(true, text, args);
        }
    }

    /// <summary>0.6.0: take a gun down (its gunner is let go first). Counted; the id is never reused.</summary>
    void Remove(World world, MountCommand c, Action<string> note)
    {
        if (Find(c.Mount) is not { } m) { note($"remove refused: no gun {c.Mount}"); Say(true, "That gun is gone.", []); return; }
        if (!m.Gunner.IsNone) Leave(world, m, "gun taken down", note);
        if (!m.Hauler.IsNone) Unburden(world, m.Hauler);
        UnassignAll(world, m.Id);
        _mounts.Remove(m);
        Counters.Add("mount.removed");
        note($"{Name(m.Kind)} {m.Id} taken down");
        Say(false, "{1} {2} taken down.", [Name(m.Kind), m.Id.ToString()]);
    }

    /// <summary>A gun's name in notes and panels.</summary>
    public static string Name(GunKind k) => k switch { GunKind.Field => "field gun", GunKind.Howitzer => "howitzer", GunKind.Catapult => "catapult", GunKind.Rocket => "rocket launcher", GunKind.Trebuchet => "trebuchet", _ => "flak mount" };

    /// <summary>The muzzle in the world for a gun at <paramref name="at"/> laid at (yaw, pitch): the flak mount's trunnion; an artillery
    /// piece's barrel end (the carriage's trunnion, then the barrel's length along the bore).</summary>
    public static Vector3 MuzzleOf(GunKind k, Vector3 at, float yaw, float pitch)
    {
        if (k == GunKind.Flak) return at + new Vector3(0, Muzzle, 0);
        if (k == GunKind.Rocket) return at + Vector3.Transform(RackRig.Axle, Matrix4x4.CreateRotationY(yaw)) + MountAim.Dir(yaw, pitch) * RackRig.Muzzle;
        // the catapult: the stone leaves the cup where the crossbar stops the arm (the arm thrown up from the axle)
        if (k == GunKind.Trebuchet)
            return at + new Vector3(0f, 78f, 0f);
        if (k == GunKind.Catapult)
            return at + Vector3.Transform(CatapultRig.Axle + AirFrame.ArmDir(CatapultRig.Strike) * CatapultRig.Cup, Matrix4x4.CreateRotationY(yaw));
        var rig = k == GunKind.Howitzer ? ArtilleryRig.Howitzer : ArtilleryRig.Field;
        var turn = Matrix4x4.CreateRotationY(yaw);
        return at + Vector3.Transform(ArtilleryRig.Trunnion, turn) + MountAim.Dir(yaw, pitch) * rig.Muzzle;
    }

    /// <summary>Where the catapult's crew stands in the cart's frame: by the winch, left of the arm (u).</summary>
    public static readonly Vector3 CatapultCrew = new(-14f, 0f, -18f);

    public static CarrierId CarrierOf(int mount) => CarrierId.Of("pza.aircombat", FirstCarrier + mount);
    /// <summary>The mounts' carrier numbers start here; the aircraft's is far under it.</summary>
    public const int FirstCarrier = 1000;
    public static string TurretKey(int mount) => $"pza.aircombat.mount{mount}";

    public void Command(World world, MountCommand c, Action<string> note)
    {
        switch (c.Ask)
        {
            case "place": Place(world, c, note); break;
            case "man" or "leave" or "remove" or "job" or "lift" or "setdown" when Find(c.Mount) is { Vehicle: > 0 } vm:
                // 0.17.18: a vehicle's gun is crewed by its seat and comes and goes with the vehicle
                note($"{c.Ask} refused: {Name(vm.Kind)} {vm.Id} rides vehicle {vm.Vehicle}: its gunner is whoever sits in its seat");
                Say(true, "This gun rides a vehicle: put someone in its gunner's seat.", []);
                break;
            case "man" or "leave" or "remove" or "job" or "lift" or "setdown" when Find(c.Mount) is { Site: not null } wm:
                note($"{c.Ask} refused: gun {wm.Id} is the wall turret {wm.Site}: the game mans and dismantles it");
                Say(true, "This gun is a turret you built: man it and take it down as you would a harpoon turret.", []);
                break;
            case "remove" or "lift" when ShipGuns.Is(c.Mount) && Find(c.Mount) is { } sm:
                note($"{c.Ask} refused: {Name(sm.Kind)} {sm.Id} belongs to the carrier");
                Say(true, ShipOwn, []);
                break;
            case "testcage":   // our own test runs only (AirConsole.Testing): marked as the game marks someone in a cage
                if (world.Characters.TryResolveNext(c.Gunner, out int caged)) world.Characters.Cold(caged)!.InSomething = global::Meitou.Simulation.Locks.HeldState.Imprisoned;
                break;
            case "man": Man(world, c, note); break;
            case "leave": if (Find(c.Mount) is { } m) { Unassign(world, m.Id, m.Gunner); Leave(world, m, "ordered off", note); } break;
            case "spot": SpotOrder(world, c, note); break;
            case "remove": Remove(world, c, note); break;
            case "job": Assign(world, c, note); break;
            case "lift": Lift(world, c, note); break;
            case "setdown": SetDown(world, c, note); break;
            case "hold":   // 0.17.1 (user 2026-12-13: choosing a spot made the gun "start shooting as if its a job"): the picker is open
                if (Find(c.Mount) is { } hm)
                {
                    (hm.Holding, hm.Spot, hm.Target, hm.FireAsk) = (true, null, null, false);
                    Counters.Add("gun.hold_for_spot");
                    note($"{Name(hm.Kind)} {hm.Id}: holding fire while a spot is chosen");
                }
                break;
            case "unhold":
                if (Find(c.Mount) is { Holding: true } um) { um.Holding = false; note($"{Name(um.Kind)} {um.Id}: no spot chosen, back to its own targets"); }
                break;
            case "unspot":
                if (Find(c.Mount) is { Spot: not null } u)
                {
                    u.Spot = null;
                    note($"{Name(u.Kind)} {u.Id}: ceased fire at the spot");
                }
                break;
        }
    }

    #region The carrier's guns (0.44.0)

    const string ShipOwn = "This gun belongs to the carrier: it comes and goes with her.", NotAboard = "Go aboard the carrier first to man her guns.",
        ShipInWay = "The carrier herself is in the way of that shot.";

    /// <summary>Each step: her guns stand on her deck, and nowhere without her. From a save they are there already, under the same ids.</summary>
    public void Fit(World world, Deck? ship, Action<string> note)
    {
        if (ship is null) { ShipGone(world, note); return; }
        _mounts.RemoveAll(m => ShipGuns.Is(m.Id) && m.Id - ShipGuns.FirstId >= ShipGuns.Elder.Length);
        int added = 0;
        for (int i = 0; i < ShipGuns.Elder.Length; i++)
        {
            var g = ShipGuns.Elder[i];
            float yaw = (float)Flight.Wrap(ship.Yaw + g.Turn);
            var m = Find(ShipGuns.FirstId + i);
            if (m is null || m.Kind != g.Kind)
            {
                if (m is not null) _mounts.Remove(m);
                float pitch = g.Kind == GunKind.Flak ? 0.6f : 0.1f;
                _mounts.Add(m = new Mount { Id = ShipGuns.FirstId + i, Kind = g.Kind, AimYaw = yaw, Pitch = pitch, Aim = MountAim.Dir(yaw, pitch) });
                added++;
            }
            (m.Ship, m.At, m.Yaw) = (ship, ship.Place(g.Spot), yaw);
        }
        if (added == 0) return;
        Counters.Add("ship.guns");
        note($"ship {ship.Id}: {added} gun(s) on her deck");
    }

    /// <summary>She is about to go (Planes.TakeShip): her crews get up first, so they are put ashore with everybody else.</summary>
    public void ShipGone(World world, Action<string> note)
    {
        if (!_mounts.Any(m => ShipGuns.Is(m.Id))) return;
        foreach (var m in _mounts.Where(m => ShipGuns.Is(m.Id)).ToArray())
        {
            if (!m.Gunner.IsNone) Leave(world, m, "off the carrier's gun", note);
            UnassignAll(world, m.Id);
            _mounts.Remove(m);
        }
        Counters.Add("ship.guns_gone");
        note("the carrier's guns went with her");
    }

    /// <summary>Whether this character sits at one of her guns (they are aboard, though held).</summary>
    public bool MansShip(CharacterId who) => _mounts.Any(m => ShipGuns.Is(m.Id) && m.Gunner == who);

    void SayStopped(World world, Mount m)
    {
        Counters.Add("ship.gun_stopped");
        if (world.Tick - m.StoppedSaid < 90) return;
        m.StoppedSaid = world.Tick;
        Say(true, ShipInWay, []);
    }

    #endregion

    void Place(World world, MountCommand c, Action<string> note)
    {
        var at = c.At;
        if (float.IsNaN(at.Y)) at.Y = world.Walkability.GroundHeight(at.X, at.Z, 100000f);
        int placed = _mounts.Count(o => o.Site is null && !ShipGuns.Is(o.Id));
        if (!AirMath.Ok(at) || placed >= MaxMounts)
        {
            note("mount refused: " + (placed >= MaxMounts ? "too many" : "no ground there"));
            Say(true, placed >= MaxMounts ? "Too many guns placed already." : "No ground there to place a gun.", []);
            return;
        }
        float yaw = float.IsFinite(c.Yaw) ? c.Yaw : 0;
        var kind = c.Kind is GunKind.Field or GunKind.Howitzer or GunKind.Catapult or GunKind.Rocket or GunKind.Trebuchet ? c.Kind : GunKind.Flak;
        float pitch = kind == GunKind.Flak ? 0.6f : 0.1f;
        _mounts.Add(new Mount { Id = ++_next, At = at, Yaw = yaw, AimYaw = yaw, Pitch = pitch, Aim = MountAim.Dir(yaw, pitch), Kind = kind });
        Counters.Add("mount.placed");
        note($"{Name(kind)} {_next} placed at {AirSystem.V(at)}");
        Say(false, "{1} {2} placed. Right-click it to man it.", [Name(kind), _next.ToString()]);
    }

    /// <summary>0.49.4: who mans gun <paramref name="id"/> (None: nobody); null when there is no such gun.</summary>
    public CharacterId? GunnerOf(int id) => Find(id)?.Gunner;
    public Vector3 PlaceOf(int id) => Find(id)?.At ?? default;

    void Man(World world, MountCommand c, Action<string> note)
    {
        var table = world.Characters;
        if (Find(c.Mount) is not { } m || !table.TryResolveNext(c.Gunner, out int slot) || table.Cold(slot) is not { Medical: { Dead: false, Incapacitated: false } } cold)
        {
            note($"man refused: mount {c.Mount} or c:{c.Gunner.Slot}.{c.Gunner.Generation} missing or down");
            Say(true, "Cannot man the gun: it or the gunner is gone, or the gunner is down.", []);
            return;
        }
        if (!m.Hauler.IsNone)
        {
            note($"man refused: gun {m.Id} is being carried");
            Say(true, "The gun is being carried: set it down first.", []);
            return;
        }
        if (m.Ship is { } on && !ShipGuns.Aboard(on, table.Next[slot].Position))
        {
            Counters.Add("ship.gun_not_aboard");
            note($"man refused: c:{c.Gunner.Slot}.{c.Gunner.Generation} is not on the carrier's deck");
            Say(true, NotAboard, []);
            return;
        }
        if (_mounts.Any(o => o.Hauler == c.Gunner))
        {
            note($"man refused: c:{c.Gunner.Slot}.{c.Gunner.Generation} is carrying a gun");
            Say(true, CrewRules.AlreadyCarrying, []);
            return;
        }
        foreach (var other in _mounts) if (other.Gunner == c.Gunner) Leave(world, other, "moved to another gun", note);
        if (!m.Gunner.IsNone) Leave(world, m, "replaced", note);
        m.Gunner = c.Gunner;
        (m.ByJob, m.OrderMark, m.Fetcher, m.AutoNpc, m.NpcIdle) = (false, cold.OrderQueue.Front, CharacterId.None, false, 0f);
        global::Meitou.Simulation.Ai.TaskStart.Stand(table, slot);
        cold.ModHold = new CharacterHold(CarrierOf(m.Id));
        cold.CarriedTurret = new CarriedTurret(TurretKey(m.Id), Record) { Position = m.At, Yaw = m.Yaw };
        Counters.Add("mount.manned");
        note($"{Name(m.Kind)} {m.Id} manned by c:{c.Gunner.Slot}.{c.Gunner.Generation}");
    }

    void Leave(World world, Mount m, string why, Action<string> note)
    {
        if (world.Characters.TryResolveNext(m.Gunner, out int slot) && world.Characters.Cold(slot) is { } cold)
        {
            if (cold.ModHold?.By == CarrierOf(m.Id)) cold.ModHold = null;
            if (cold.CarriedTurret?.Key == TurretKey(m.Id)) cold.CarriedTurret = null;
            if (m.Site is not null) global::Meitou.Simulation.Ai.TaskStart.Stand(world.Characters, slot);   // off the game's own turret
            var stand = m.At + Back(m.Yaw) * (Seat + 6f);
            if (cold.CentreOfMovement is not null) cold.CentreOfMovement = stand;
            if (cold.HoldPoint is not null) cold.HoldPoint = stand;
        }
        note($"flak mount {m.Id}: c:{m.Gunner.Slot}.{m.Gunner.Generation} {why}");
        m.Gunner = CharacterId.None;
        m.Target = null;
        (m.HoldUntil, m.FireAsk, m.Lead, m.AutoNpc, m.NpcIdle) = (-1, false, null, false, 0f);
    }

    #region Gun-crew job (0.7.0)

    /// <summary>The job type the mod claims for "Man a gun" (AirCombatMod, ModContext.AddJobType).</summary>
    public const global::Meitou.Data.Gameplay.Ai.TaskType JobType = (global::Meitou.Data.Gameplay.Ai.TaskType)47110;

    static bool Listed(CharacterCold cold, int gun) => cold.Jobs.Any(j => j.Type == JobType && CrewRules.GunOf(j.Site) == gun);

    // 0.46.3 (J4): the crews' jobs over a save. _crews: as of the last step, for the save; _back: read from one, until the first step after the load
    readonly List<CrewSaved> _crews = [], _back = [];
    bool _loaded;
    const int CrewTag = 0x31425243;   // "CRB1"
    const int MostCrews = 512;

    public void WriteCrews(BinaryWriter w)
    {
        var all = _loaded ? _back : _crews;   // saved again before the first step: what was read
        w.Write(CrewTag);
        w.Write(Math.Min(all.Count, MostCrews));
        foreach (var c in all.Take(MostCrews)) { w.Write(c.Gun); w.Write(c.Name); w.Write(c.At.X); w.Write(c.At.Y); w.Write(c.At.Z); }
    }

    public string? ReadCrews(BinaryReader r)
    {
        _back.Clear();
        try
        {
            if (r.BaseStream.CanSeek && r.BaseStream.Position >= r.BaseStream.Length) return null;   // saved before 0.46.3
            if (r.ReadInt32() != CrewTag) return "unknown section";
            int n = r.ReadInt32();
            if (n is < 0 or > MostCrews) return $"bad count {n}";
            for (int i = 0; i < n; i++)
            {
                var c = new CrewSaved(r.ReadInt32(), r.ReadString(), new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
                if (c.Gun > 0 && AirMath.Ok(c.At)) _back.Add(c);
            }
            return null;
        }
        catch (EndOfStreamException) { return "cut short"; }
    }

    /// <summary>J4: after a load each gun-crew job without a gun gets its own back; then who has which, for the next save.</summary>
    public void StepCrews(World world, Action<string> note)
    {
        var table = world.Characters;
        if (_loaded)
        {
            _loaded = false;
            var used = new HashSet<int>();
            int back = 0, lost = 0;
            for (int s = 0; s < table.HighWater; s++)
            {
                if (!table.Next[s].Alive || table.Cold(s) is not { IsPlayer: true } cold) continue;
                for (int k = 0; k < cold.Jobs.Count; k++)
                {
                    if (cold.Jobs[k].Type != JobType || CrewRules.GunOf(cold.Jobs[k].Site) > 0) continue;
                    var at = table.Next[s].Position;
                    int i = CrewRules.Match(_back, used, cold.Name, at), gun = 0;
                    if (i >= 0) { used.Add(i); gun = _back[i].Gun; }
                    else if (_back.Count == 0)   // an older save: the gun they sat at
                        gun = _mounts.Where(m => Flat(m.At, at) <= CrewRules.Reach && !Taken(m.Id)).OrderBy(m => Flat(m.At, at)).Select(m => m.Id).FirstOrDefault();
                    if (gun <= 0) { lost++; continue; }
                    cold.Jobs[k] = cold.Jobs[k] with { Site = CrewRules.SiteOf(gun) };
                    back++;
                }
            }
            _back.Clear();
            if (back > 0) Counters.Add("crew.job_back", back);
            if (back + lost > 0) note($"{back} gun-crew job(s) given back after the load" + (lost > 0 ? $", {lost} name no gun" : ""));
        }
        _crews.Clear();
        for (int s = 0; s < table.HighWater && _crews.Count < MostCrews; s++)
            if (table.Next[s].Alive && table.Cold(s) is { IsPlayer: true, Jobs.Count: > 0 } cold)
                foreach (var j in cold.Jobs)
                    if (j.Type == JobType && CrewRules.GunOf(j.Site) is > 0 and var g && Find(g) is { Small: false }) _crews.Add(new(g, cold.Name, table.Next[s].Position));

        bool Taken(int gun)
        {
            for (int s = 0; s < table.HighWater; s++) if (table.Next[s].Alive && table.Cold(s) is { } c && Listed(c, gun)) return true;
            return false;
        }
    }

    static void Unassign(World world, int gun, CharacterId who)
    {
        if (world.Characters.TryResolveNext(who, out int s) && world.Characters.Cold(s) is { } cold)
            cold.Jobs.RemoveAll(j => j.Type == JobType && CrewRules.GunOf(j.Site) == gun);
    }

    static void UnassignAll(World world, int gun)
    {
        var table = world.Characters;
        for (int s = 0; s < table.HighWater; s++)
            if (table.Next[s].Alive && table.Cold(s) is { } cold)
                cold.Jobs.RemoveAll(j => j.Type == JobType && CrewRules.GunOf(j.Site) == gun);
    }

    /// <summary>The player gives a character the job: one gun job each, kept in the job list and the save; the chooser walks them there.</summary>
    void Assign(World world, MountCommand c, Action<string> note)
    {
        var table = world.Characters;
        if (Find(c.Mount) is not { } m || !table.TryResolveNext(c.Gunner, out int slot) || table.Cold(slot) is not { IsPlayer: true } cold)
        {
            note($"job refused: gun {c.Mount} or the character is missing");
            Say(true, "Cannot give the job: the gun or the character is gone.", []);
            return;
        }
        foreach (var other in _mounts)
            if (other.Gunner == c.Gunner && other.Id != m.Id) Leave(world, other, "took a job on another gun", note);
        global::Meitou.Simulation.Production.PermaJobs.GiveOffered(cold, JobType, CrewRules.SiteOf(m.Id));
        if (m.Gunner == c.Gunner) m.ByJob = true;
        Counters.Add("crew.job_given");
        note($"{Name(m.Kind)} {m.Id}: gun-crew job given to c:{c.Gunner.Slot}.{c.Gunner.Generation}");
        Say(false, "Job given: man {1} {2}.", [Name(m.Kind), m.Id.ToString()]);
    }

    /// <summary>The chooser asks whether job <paramref name="k"/> of the character can run (J2). Reads only.</summary>
    public global::Meitou.Simulation.Ai.DecisionCheck CanRun(World world, int slot, int k)
    {
        var table = world.Characters;
        if (table.Cold(slot) is not { } cold || k < 0 || k >= cold.Jobs.Count) return global::Meitou.Simulation.Ai.DecisionCheck.No(null);
        var m = Find(CrewRules.GunOf(cold.Jobs[k].Site));
        var id = table.IdOf(slot);
        bool walking = cold.Running is { Source: global::Meitou.Simulation.Ai.TaskSource.Job } r && r.Row == JobType
                       && table.Next[slot].Task == (byte)global::Meitou.Simulation.Movement.CharacterTask.GoTo;
        return CrewRules.Job(m is not null, m is not null && !m.Hauler.IsNone || _mounts.Any(o => o.Hauler == id), m?.Gunner == id, m is not null && !m.Gunner.IsNone && m.Gunner != id,
            cold.Medical is { Dead: false, Incapacitated: false }, walking) switch
        {
            JobAnswer.Start => global::Meitou.Simulation.Ai.DecisionCheck.Run,
            JobAnswer.Running => global::Meitou.Simulation.Ai.DecisionCheck.Runs,
            _ => global::Meitou.Simulation.Ai.DecisionCheck.No(null),
        };
    }

    /// <summary>The job starts: sit down when at the gun, else walk to it.</summary>
    public void StartJob(World world, int slot, int k, Action<string> note)
    {
        var table = world.Characters;
        if (table.Cold(slot) is not { } cold || k < 0 || k >= cold.Jobs.Count || Find(CrewRules.GunOf(cold.Jobs[k].Site)) is not { } m) return;
        if (Flat(table.Next[slot].Position, m.At) <= CrewRules.Reach)
        {
            if (m.Ship is { } on && !ShipGuns.Aboard(on, table.Next[slot].Position)) { Counters.Add("ship.job_under_her"); return; }   // in the water under the gun
            Man(world, new MountCommand("man", m.Id, Gunner: table.IdOf(slot)) { Tick = world.Tick }, note);
            if (m.Gunner == table.IdOf(slot)) m.ByJob = true;
            Counters.Add("crew.job_seated");
            return;
        }
        var result = global::Meitou.Simulation.Ai.TaskStart.Start(world, slot, new global::Meitou.Simulation.Ai.TaskRequest(global::Meitou.Simulation.Movement.CharacterTask.GoTo, JobType,
            global::Meitou.Simulation.Ai.TaskSource.Job) { Job = k, Point = m.At, Mode = global::Meitou.Simulation.Movement.SpeedMode.Free });
        Counters.Add("crew.job_walk." + result.ToString().ToLowerInvariant());
    }

    static float Flat(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();

    #endregion

    #region Hauling (0.7.0)

    const string HaulKey = "pza.aircombat.haul";
    /// <summary>Athletics taken from a character carrying a gun (it runs slower); ticks a walk to a gun may stand still before it is given up.</summary>
    const float HaulPenalty = 40f;
    const int FetchGrace = 90;

    static bool Able(World world, CharacterId who, out int slot, out CharacterCold cold)
    {
        cold = null!;
        if (!world.Characters.TryResolveNext(who, out slot) || world.Characters.Cold(slot) is not { } c) return false;
        cold = c;
        return c.Medical is { Dead: false, Incapacitated: false };
    }

    /// <summary>"Pick up the gun": lift it when at it, else walk up and lift on arrival.</summary>
    void Lift(World world, MountCommand c, Action<string> note)
    {
        if (Find(c.Mount) is not { } m) { Say(true, "That gun is gone.", []); return; }
        bool able = Able(world, c.Gunner, out int slot, out _);
        if (CrewRules.Lift(able, _mounts.Any(o => o != m && o.Hauler == c.Gunner), !m.Gunner.IsNone && m.Gunner != c.Gunner,
                !m.Hauler.IsNone && m.Hauler != c.Gunner) is { } why)
        {
            Log.Refused("haul.refused", $"lift of {Name(m.Kind)} {m.Id} refused: {why}");
            Say(true, why, []);
            return;
        }
        if (m.Hauler == c.Gunner) return;
        foreach (var other in _mounts)
            if (other.Gunner == c.Gunner) { Unassign(world, other.Id, other.Gunner); Leave(world, other, "went to carry a gun", note); }
        (m.Fetcher, m.FetchTick) = (c.Gunner, world.Tick);
        if (Flat(world.Characters.Next[slot].Position, m.At) > CrewRules.Reach)
            global::Meitou.Simulation.Ai.TaskStart.Walk(world, slot, m.At, global::Meitou.Simulation.Movement.SpeedMode.Free, JobType,
                global::Meitou.Simulation.Ai.TaskSource.Order);
        note($"{Name(m.Kind)} {m.Id}: c:{c.Gunner.Slot}.{c.Gunner.Generation} goes to lift it");
    }

    /// <summary>The walk up to a gun: lift on arrival; give up when the character is down or stopped short.</summary>
    void Fetch(World world, Mount m, Action<string> note)
    {
        if (!Able(world, m.Fetcher, out int slot, out var cold)) { m.Fetcher = CharacterId.None; return; }
        if (Flat(world.Characters.Next[slot].Position, m.At) <= CrewRules.Reach)
        {
            (m.Hauler, m.Fetcher, m.Spot, m.Target, m.Lead, m.SetDownAt) = (m.Fetcher, CharacterId.None, null, null, null, null);
            (m.HoldUntil, m.FireAsk) = (-1, false);
            global::Meitou.Simulation.Ai.TaskStart.Stand(world.Characters, slot);
            cold.Stats?.Modifiers.Set(HaulKey, global::Meitou.Data.Gameplay.Bodies.StatsEnumerated.Athletics, -HaulPenalty);
            Counters.Add("haul.lifted");
            note($"{Name(m.Kind)} {m.Id} lifted");
            Say(false, "{1} {2} picked up. Right-click the ground to set it down.", [Name(m.Kind), m.Id.ToString()]);
            return;
        }
        if (world.Tick - m.FetchTick > FetchGrace && world.Characters.Next[slot].Task != (byte)global::Meitou.Simulation.Movement.CharacterTask.GoTo)
        {
            m.Fetcher = CharacterId.None;
            Log.Refused("haul.not_reached", $"{Name(m.Kind)} {m.Id}: the character stopped short of it");
            Say(true, "Could not reach the gun.", []);
        }
    }

    /// <summary>"Set the gun down here": walk there, or put it down where the carrier stands (At with no finite point).</summary>
    void SetDown(World world, MountCommand c, Action<string> note)
    {
        var m = c.Mount > 0 ? Find(c.Mount) : _mounts.Find(o => o.Hauler == c.Gunner);
        if (m is null || m.Hauler.IsNone || !Able(world, m.Hauler, out int slot, out _))
        {
            Say(true, "Nobody is carrying a gun.", []);
            return;
        }
        var here = world.Characters.Next[slot].Position;
        var to = c.At;
        if (!float.IsFinite(to.X) || !float.IsFinite(to.Z)) to = here;
        if (float.IsNaN(to.Y)) to.Y = world.Walkability.GroundHeight(to.X, to.Z, here.Y + 500f);
        if (!AirMath.Ok(to)) { Say(true, "No ground there to place a gun.", []); return; }
        m.SetDownAt = to;
        if (Flat(here, to) > CrewRules.Reach)
            global::Meitou.Simulation.Ai.TaskStart.Walk(world, slot, to, global::Meitou.Simulation.Movement.SpeedMode.Free, JobType,
                global::Meitou.Simulation.Ai.TaskSource.Order);
        note($"{Name(m.Kind)} {m.Id}: to be set down at {AirSystem.V(to)}");
    }

    static void Unburden(World world, CharacterId who)
    {
        if (world.Characters.TryResolveNext(who, out int s) && world.Characters.Cold(s) is { } cold) cold.Stats?.Modifiers.RemoveAll(HaulKey);
    }

    /// <summary>A carried gun goes with its carrier; on the ground when they go down or reach the place (H2).</summary>
    void Haul(World world, Mount m, Action<string> note)
    {
        bool up = Able(world, m.Hauler, out int slot, out _);
        if (world.Characters.TryResolveNext(m.Hauler, out int any))
        {
            ref var n = ref world.Characters.Next[any];
            (m.At, m.Yaw, m.AimYaw) = (n.Position, n.Yaw, n.Yaw);
        }
        float to = m.SetDownAt is { } p ? Flat(m.At, p) : float.MaxValue;
        if (!CrewRules.Dropped(up, m.SetDownAt.HasValue, to)) return;
        if (up && m.SetDownAt is { } spot) m.At = spot;
        else
        {
            float g = world.Walkability.GroundHeight(m.At.X, m.At.Z, m.At.Y + 5f);
            if (float.IsFinite(g)) m.At.Y = g;
        }
        Unburden(world, m.Hauler);
        (m.Hauler, m.SetDownAt) = (CharacterId.None, null);
        (m.Pitch, m.Aim) = (m.Kind == GunKind.Flak ? 0.6f : 0.1f, MountAim.Dir(m.Yaw, m.Kind == GunKind.Flak ? 0.6f : 0.1f));
        Counters.Add(up ? "haul.set_down" : "haul.dropped");
        note($"{Name(m.Kind)} {m.Id} {(up ? "set down" : "dropped")} at {AirSystem.V(m.At)}");
        Say(!up, up ? "{1} {2} set down." : "{1} {2} was dropped.", [Name(m.Kind), m.Id.ToString()]);
    }

    #endregion

    /// <summary>A player's ask (FoundryApi, drained in AirSystem.Inputs): Aim renews the hold, Fire asks one shot, Leave lets the gunner go.</summary>
    public void Ask(World world, MountAsk a, Action<string> note)
    {
        if (a.Kind == "leave")
        {
            foreach (var g in _mounts)
                if (g.Gunner == a.Who) { Unassign(world, g.Id, g.Gunner); Leave(world, g, "left the gun", note); }
            return;
        }
        if (Find(a.Mount) is not { } m || m.Gunner.IsNone)
        {
            // asked while the view said it was manned; gone by the tick it was taken (left, down, removed)
            var why = Find(a.Mount) is null ? HandRefusal.NoMount : HandRefusal.NoGunner;
            Log.Refused("ask.dropped." + HandRules.Word(why), $"{a.Kind} ask dropped: mount {a.Mount} " + (why == HandRefusal.NoMount ? "is gone" : "has no gunner now"));
            return;
        }
        if (a.Kind == "aim" && MountAim.Clamp(a.Yaw, a.Pitch) is { } aim)
        {
            if (m.HoldUntil < world.Tick) Counters.Add("mount.hold_start");
            (m.HoldYaw, m.HoldPitch, m.HoldUntil) = (aim.Yaw, aim.Pitch, world.Tick + HoldTicks);
        }
        else if (a.Kind == "fire")
        {
            m.FireAsk = true;
            m.LastAsk = world.Tick;
            Counters.Add("ask.fire.set");
        }
        else if (a.Kind == "aim") Log.Refused("ask.dropped.bad_angles", "aim ask dropped: the angles are not numbers");
    }

    /// <summary>SlowWorld: keep each gunner at its gun, pick the flyer, fire flak through <paramref name="fire"/> when it is worth it.</summary>
    public void Step(World world, float dt, AirSystem air, Action<Vector3, AimAt, int> fire, Action<Vector3, Vector3, AimAt?, int> fireAlong, Action<string> note,
        Action<GunSpec, Vector3, Vector3, AimAt?, int, bool>? fireGun = null, Action<Vector3, AimAt, int>? guided = null)
    {
        StepCrews(world, note);
        // 0.17.18: a vehicle's gun goes with its vehicle, gone or destroyed
        int dropped = _mounts.RemoveAll(m => m.Vehicle > 0 && !Ride(world, m, air, dt));
        if (dropped > 0) { Counters.Add("vmount.vehicle_gone"); note($"{dropped} gun(s) left the world with their vehicle"); }
        FindWallGuns(world, note);
        if (_mounts.Any(m => m.Site is not null))
        {
            var gunners = Gunners(world);
            int gone = _mounts.RemoveAll(m => m.Site is not null && !OnWall(world, m, gunners));
            if (gone > 0) { Counters.Add("wall_gun.gone"); note($"{gone} wall flak gone with the building"); }
        }
        foreach (var m in _mounts)
        {
            if (m.Kind == GunKind.Rocket) Magazine.Step(ref m.Ammo, ref m.Reload, dt);
            else m.Reload = MathF.Max(0f, m.Reload - dt);
            if (m.Small)
            {
                // its gunner is the seat's rider (Ride); the crew rules, the hold and the carried turret are VehicleFramework's
                if (m.Gunner.IsNone || !world.Characters.TryResolveNext(m.Gunner, out int vs) || world.Characters.Cold(vs) is not { } vc) continue;
                if (m.Holding) continue;
                if (GunSpec.Of(m.Kind) is { } vg)
                {
                    if (m.Kind == GunKind.Rocket && guided is not null && m.Spot is null && !Hand(world, m) && Guided(world, m, vc, vs, air, dt, guided)) continue;
                    Ground(world, m, vg, vc, vs, air, dt, fireGun);
                    continue;
                }
                float vscale = AirFrame.VehicleFlakScale;
                var vmuzzle = m.At + new Vector3(0, Muzzle * vscale, 0) + new Vector3(MathF.Cos(m.AimYaw), 0, -MathF.Sin(m.AimYaw)) * ((m.Fired % 2 == 0 ? 3f : -3f) * vscale);
                if (Hand(world, m)) Held(world, m, vc, vs, vmuzzle, air, fireAlong, fire);
                else Auto(world, m, vc, vs, vmuzzle, air, fire);
                if (m.Site is not null) world.Characters.Next[vs].Yaw = m.AimYaw;   // the game turns its gunner along its own (still) barrel
                continue;
            }
            if (!m.Hauler.IsNone) { Haul(world, m, note); continue; }
            if (!m.Fetcher.IsNone) Fetch(world, m, note);
            if (m.Gunner.IsNone)
            {
                if (m.Spot.HasValue) Counters.Add("gun.spot.waiting_unmanned");
                if (m.Fetcher.IsNone && ((world.Tick + m.Id * 7) % 30 == 0))
                    TryNpcMan(world, m, air, note);
                continue;
            }
            var table = world.Characters;
            if (!table.TryResolveNext(m.Gunner, out int slot) || table.Cold(slot) is not { } cold)
            {
                Leave(world, m, "is gone", note);
                continue;
            }
            var up = CrewRules.Seated(cold.Medical is not { Dead: false, Incapacitated: false },
                !m.AutoNpc && cold.OrderQueue.Front is { } order && !ReferenceEquals(order, m.OrderMark), m.ByJob, Listed(cold, m.Id),
                (cold.Orders & global::Meitou.Simulation.Player.CharacterOrders.Jobs) != 0);
            if (up != GetUp.Stay)
            {
                Counters.Add("crew.up." + up.ToString().ToLowerInvariant());
                Leave(world, m, up switch { GetUp.Down => "is down", GetUp.Ordered => "was ordered elsewhere", GetUp.JobRemoved => "had the job removed", _ => "has jobs switched off" }, note);
                continue;
            }
            if (m.AutoNpc)
            {
                if (((world.Tick + m.Id * 5) % 10 == 0) && EnemyInMelee(world, m.At, cold.Faction, air, 28f))
                {
                    Counters.Add("mount.npc_bail");
                    Leave(world, m, "bailed out for melee", note);
                    continue;
                }
                if (m.Target is null)
                {
                    m.NpcIdle += dt;
                    if (m.NpcIdle >= 12f)
                    {
                        Counters.Add("mount.npc_standdown");
                        Leave(world, m, "stood down (area clear)", note);
                        continue;
                    }
                }
                else
                {
                    m.NpcIdle = 0f;
                }
            }
            if (cold.CarriedTurret is { } ct) (ct.Position, ct.Yaw) = (m.At, m.AimYaw);
            if (m.Holding)
            {
                // 0.17.1: the spot picker is open: no fire of its own (it keeps its crew and turns nowhere)
                Counters.Add("gun.held_for_spot");
                continue;
            }
            if (GunSpec.Of(m.Kind) is { } gun)
            {
                // 0.6.1: a rocket launcher with no spot order and nobody aiming it takes a flyer first, with the guided missile
                if (m.Kind == GunKind.Rocket && guided is not null && m.Spot is null && !Hand(world, m) && Guided(world, m, cold, slot, air, dt, guided))
                    continue;
                Ground(world, m, gun, cold, slot, air, dt, fireGun);
                continue;
            }
            // 0.7.1: the twin barrels fire in turn
            var muzzle = m.At + new Vector3(0, Muzzle, 0) + new Vector3(MathF.Cos(m.AimYaw), 0, -MathF.Sin(m.AimYaw)) * (m.Fired % 2 == 0 ? 3f : -3f);
            if (m.Ship is not null) muzzle = ShipGuns.FlakMuzzle(m.At, m.AimYaw, m.Pitch, m.Fired);   // 0.46.2: her four in turn, from their muzzles
            if (Hand(world, m)) Held(world, m, cold, slot, muzzle, air, fireAlong, fire);
            else Auto(world, m, cold, slot, muzzle, air, fire);
        }
        ShowWallGuns();
    }

    static bool Hand(World world, Mount m) => Gunnery.PlayerHasGun(world.Tick <= m.HoldUntil, m.ByJob, world.Tick, m.LastAsk);

    /// <summary>A player holds the gun: the barrels follow the held angles, the target is the flyer nearest the aim line, a shot only when asked.</summary>
    void Held(World world, Mount m, CharacterCold cold, int slot, Vector3 muzzle, AirSystem air, Action<Vector3, Vector3, AimAt?, int> fireAlong,
        Action<Vector3, AimAt, int> fireLed)
    {
        (m.AimYaw, m.Pitch) = (m.HoldYaw, m.HoldPitch);
        m.Aim = MountAim.Dir(m.AimYaw, m.Pitch);
        if (m.Ship is not null) muzzle = ShipGuns.FlakMuzzle(m.At, m.AimYaw, m.Pitch, m.Fired);
        m.Target = Pick(world, cold.Faction, muzzle, air, out var at, out _, m.Aim, FlakGround, m.Site is null ? 0f : Meitou.FlakGround.OwnWall, m.Ship);
        m.Lead = m.Target is { } t ? LeadOf(world, air, t, muzzle) : null;
        m.Chance = m.Target is null ? 0 : AirMath.BurstChance(ShellSpec.Flak.BlastRadius, ShellSpec.Flak.Spread * Vector3.Distance(at, muzzle));
        if (!m.FireAsk) return;
        m.FireAsk = false;
        if (m.Reload > 0)
        {
            Counters.Add("mount.fire_reloading");
            return;
        }
        if (m.Ship is { } on && ShipGuns.Stops(on, muzzle, muzzle + m.Aim * (m.Target is null ? Range : Vector3.Distance(at, muzzle)))) { SayStopped(world, m); return; }
        if (m.Ship is not null) Counters.Add("ship.flak_barrel." + ShipGuns.Barrel(m.Fired));
        m.Reload = Reload;
        m.Fired++;
        // 0.7.1: close to the lead on a target: the gun's own led shot (aim assist, G2)
        if (m.Target is { } near && m.Lead is { } lead && Gunnery.Assist(m.Aim, muzzle, lead))
        {
            fireLed(muzzle, near, slot);
            Counters.Add("mount.fired_assisted");
        }
        else fireAlong(muzzle, m.Aim, m.Target, slot);
        Counters.Add("mount.fired_by_hand");
    }

    /// <summary>The gun on its own: the nearest flyer in range, led, a shot when the burst chance is worth it.</summary>
    void Auto(World world, Mount m, CharacterCold cold, int slot, Vector3 muzzle, AirSystem air, Action<Vector3, AimAt, int> fire)
    {
        if (m.FireAsk && world.Tick > m.HoldUntil) Log.Refused(HandRules.DroppedNoHold, $"a fire ask on mount {m.Id} came with no aim held (Aim must be called every tick; the gun fired on its own instead)");
        m.FireAsk = false;
        m.Target = Pick(world, cold.Faction, muzzle, air, out var aim, out _, ground: FlakGround, ownWall: m.Site is null ? 0f : Meitou.FlakGround.OwnWall, ship: m.Ship);
        if (m.Target is not { } target)
        {
            (m.Chance, m.Lead) = (0, null);
            return;
        }
        m.Lead = LeadOf(world, air, target, muzzle);
        var to = (m.Lead ?? aim) - muzzle;
        float range = to.Length();
        m.Aim = range > 0 ? to / range : m.Aim;
        if (MountAim.Angles(m.Aim) is { } ang) (m.AimYaw, m.Pitch) = (ang.Yaw, Math.Clamp(ang.Pitch, FlakGround ? Meitou.FlakGround.PitchMin : MountAim.PitchMin, MountAim.PitchMax));
        m.Chance = AirMath.BurstChance(ShellSpec.Flak.BlastRadius, ShellSpec.Flak.Spread * range);
        if (m.Ship is not null) muzzle = ShipGuns.FlakMuzzle(m.At, m.AimYaw, m.Pitch, m.Fired);   // the barrels as they stand now, not a tick ago
        if (m.Reload > 0) return;
        if (m.Chance < MinChance)
        {
            Counters.Add("mount.held_fire");
            return;
        }
        if (m.Ship is { } on && ShipGuns.Stops(on, muzzle, m.Lead ?? aim)) { Counters.Add("ship.gun_stopped"); return; }   // it flies behind the tower
        if (m.Ship is not null) Counters.Add("ship.flak_barrel." + ShipGuns.Barrel(m.Fired));
        m.Reload = Reload;
        m.Fired++;
        fire(muzzle, target, slot);
        Counters.Add("mount.fired");
    }

    /// <summary>0.6.1: a rocket launcher against a flyer in range: turn to its lead, launch once laid and loaded. False: nothing flies.</summary>
    static bool Guided(World world, Mount m, CharacterCold cold, int slot, AirSystem air, float dt, Action<Vector3, AimAt, int> guided)
    {
        var muzzle = MuzzleOf(m.Kind, m.At, m.AimYaw, m.Pitch);
        if (Pick(world, cold.Faction, muzzle, air, out var at, out _, ship: m.Ship) is not { } target) return false;
        m.Target = target;
        m.Lead = at;
        m.Chance = 1;
        if (MountAim.Angles(at - muzzle) is not { } want) return true;
        var g = GunSpec.Rocket;
        var (yaw, pitch, laid) = GunAim.Lay(g, m.AimYaw, m.Pitch, want.Yaw, Math.Clamp(want.Pitch, g.PitchMin, g.PitchMax), dt);
        (m.AimYaw, m.Pitch, m.Aim) = (yaw, pitch, MountAim.Dir(yaw, pitch));
        m.FireAsk = false;
        if (!laid || !Magazine.Fire(ref m.Ammo, ref m.Reload)) return true;
        m.Fired++;
        m.FiredTick = world.Tick;
        guided(MuzzleOf(m.Kind, m.At, m.AimYaw, m.Pitch), target, slot);
        Counters.Add("rocket.guided");
        return true;
    }

    /// <summary>
    /// An artillery piece (E5-E6): held by a player, it lays toward the held angles and fires along the barrel when asked; on its own, it
    /// takes the nearest enemy on the ground in range that it has a solution for, lays toward it and fires once laid and loaded.
    /// </summary>
    void Ground(World world, Mount m, GunSpec g, CharacterCold cold, int slot, AirSystem air, float dt, Action<GunSpec, Vector3, Vector3, AimAt?, int, bool>? fireGun)
    {
        float wantYaw, wantPitch;
        AimAt? target = null;
        bool held = Hand(world, m);
        bool sighted = false;
        Vector3? sight = null;
        if (held)
        {
            (wantYaw, wantPitch) = (m.HoldYaw, Math.Clamp(m.HoldPitch, g.PitchMin, g.PitchMax));
            // 0.12.3 (user, 2026-12-11: the shots "land wide"): the held angles are the player's sight (WASD's Gun view looks along them from
            // SightLift over the breech), not the barrel's. Where that line meets the ground, the gun lays a ballistic solution for the point
            // (over the ground between when it can, else any solution in range); a sight on the sky or out of range fires along it as before
            m.Lead = null;
            var eye = m.At + new Vector3(0, Muzzle + SightLift, 0);
            var muzzleS = MuzzleOf(m.Kind, m.At, m.AimYaw, m.Pitch);
            // 0.14.1: the sight stops at the first wall too (a gate under the crosshair: its point, not the ground behind it)
            if (GunAim.SightPoint(eye, MountAim.Dir(m.HoldYaw, m.HoldPitch), g.MaxRange * 1.5f, world.Walkability.GroundHeight,
                    (from, seg) => Walls.Hit(world, from, seg)) is { } p)
            {
                // the ground point itself, a little into it (headless 2026-12-12: aimed 1 u over a crest's top, a flat shot skimmed over it and
                // flew 500 m on); on open ground this meets the ground a few u short, which the blast covers
                var aimAt = p - new Vector3(0, SightSink, 0);
                var sol = GunAim.Solve(g, aimAt - muzzleS, Vector3.Zero, world.Walkability.GroundHeight, muzzleS) ?? GunAim.Solve(g, aimAt - muzzleS, Vector3.Zero);
                if (sol is { } so)
                {
                    (wantYaw, wantPitch, sighted, sight) = (so.Yaw, so.Pitch, true, p);
                    m.Lead = p;
                    Counters.Add("gun.sight.solved");
                }
                else Counters.Add("gun.sight.out_of_range");
            }
            else Counters.Add("gun.sight.sky");
        }
        else if (m.Spot is { } spot)
        {
            // a spot order: the point itself (a still target), with a line of fire; no solution: the gun waits (out of range, behind a crest)
            m.FireAsk = false;
            m.Target = null;
            var muzzle0 = MuzzleOf(m.Kind, m.At, m.AimYaw, m.Pitch);
            if (GunAim.Solve(g, spot + new Vector3(0, 1f, 0) - muzzle0, Vector3.Zero, world.Walkability.GroundHeight, muzzle0) is not { } ss)
            {
                (m.Chance, m.Lead) = (0, null);
                Counters.Add("gun.spot.no_solution");
                // 0.15.2: say why once per order (headless 2026-12-12: a howitzer waited a whole run at 144 m with no word)
                if (m.SpotWhySaid != spot)
                {
                    m.SpotWhySaid = spot;
                    Log.Line($"{Name(m.Kind)} {m.Id}: no shot at {AirSystem.V(spot)}: " +
                             (GunAim.WhyNot(g, spot + new Vector3(0, 1f, 0) - muzzle0, Vector3.Zero, world.Walkability.GroundHeight, muzzle0) ?? "?"));
                }
                return;
            }
            if (m.Ship is { } on && ShipGuns.StopsFall(on, MuzzleOf(m.Kind, m.At, ss.Yaw, ss.Pitch), MountAim.Dir(ss.Yaw, ss.Pitch) * g.Shell.Speed))
            {
                (m.Chance, m.Lead) = (0, null);
                Counters.Add("ship.gun_stopped");
                if (m.SpotWhySaid != spot) { m.SpotWhySaid = spot; Log.Line($"{Name(m.Kind)} {m.Id}: no shot at {AirSystem.V(spot)}: the carrier is in the way"); Say(true, ShipInWay, []); }
                return;
            }
            (wantYaw, wantPitch) = (ss.Yaw, ss.Pitch);
            m.Lead = spot;
            m.Chance = 1;
        }
        else
        {
            m.FireAsk = false;
            var muzzle0 = MuzzleOf(m.Kind, m.At, m.AimYaw, m.Pitch);
            (target, var sol) = PickGround(world, g, cold.Faction, muzzle0, air, m.Ship);
            m.Target = target;
            if (sol is not { } so)
            {
                (m.Chance, m.Lead) = (0, null);
                return;
            }
            (wantYaw, wantPitch) = (so.Yaw, so.Pitch);
            m.Lead = muzzle0 + so.Launch * so.Time + AirMath.Gravity * (0.5f * so.Time * so.Time);
            m.Chance = 1;
        }
        var (yaw, pitch, laid) = GunAim.Lay(g, m.AimYaw, m.Pitch, wantYaw, wantPitch, dt);
        (m.AimYaw, m.Pitch, m.Aim) = (yaw, pitch, MountAim.Dir(yaw, pitch));
        if (m.Reload > 0 || fireGun is null) return;
        // 0.17.18 (V2): a howitzer or a catapult on a vehicle fires only when it is nearly stopped
        float vspeed = m.Vehicle > 0 ? new Vector2(m.VehicleVel.X, m.VehicleVel.Z).Length() : 0f;
        if (m.Vehicle > 0 && !VehicleMount.Fires(m.Kind, vspeed)) { Counters.Add("vmount.waits_to_stop"); return; }
        // V5: never over the cab
        if (m.Vehicle > 0 && !VehicleMount.InArc(m.Kind, m.AimYaw, m.Yaw)) { Counters.Add("vmount.out_of_arc"); return; }
        // 0.12.3: a hand shot on a solved sight waits until the barrel is laid on it (the ask stays; firing mid-turn sent it wide)
        if (held ? !m.FireAsk || sighted && !laid : !laid)
        {
            if (held && m.FireAsk && sighted) Counters.Add("gun.sight.laying");
            return;
        }
        m.FireAsk = false;
        // 0.12.4 (headless 2026-12-12: hand shots on a sight point landed 3-4.5 m off at 14-47 m, the same each time): "laid" allows LaidWithin
        // (about a degree) and the shot left along the barrel as it stood; on ground seen at a low angle that degree is metres. A laid gun now
        // fires along its solution exactly (the last bit of turn is too small to see)
        if (laid && (!held || sighted)) (m.AimYaw, m.Pitch, m.Aim) = (wantYaw, wantPitch, MountAim.Dir(wantYaw, wantPitch));
        var muzzle = MuzzleOf(m.Kind, m.At, m.AimYaw, m.Pitch);
        if (m.Ship is { } own && ShipGuns.StopsFall(own, muzzle, m.Aim * g.Shell.Speed))
        {
            if (held) SayStopped(world, m); else Counters.Add("ship.gun_stopped");
            return;
        }
        if (held) Log.Line($"{Name(m.Kind)} {m.Id} fired by hand: " + (sight is { } sp
            ? $"aimed at {AirSystem.V(sp)} ({Vector3.Distance(sp, muzzle) / 10:0} m), laid yaw {m.AimYaw * 180 / MathF.PI:0.0} pitch {m.Pitch * 180 / MathF.PI:0.0}"
            : $"along the sight (no ground point in range), pitch {m.Pitch * 180 / MathF.PI:0.0}"));
        if (!held) Log.Line($"{Name(m.Kind)} {m.Id} fires: want yaw {wantYaw * 180 / MathF.PI:0.0} pitch {wantPitch * 180 / MathF.PI:0.0}, laid yaw {m.AimYaw * 180 / MathF.PI:0.0} pitch {m.Pitch * 180 / MathF.PI:0.0}, lead {AirSystem.V(m.Lead ?? default)}, muzzle {AirSystem.V(muzzle)}");
        if (m.Kind != GunKind.Rocket) m.Reload = g.Reload;
        else if (!Magazine.Fire(ref m.Ammo, ref m.Reload)) return;
        m.Fired++;
        m.FiredTick = world.Tick;
        var launch = m.Aim * g.Shell.Speed;
        if (m.Vehicle > 0)
        {
            // 0.17.18: from a vehicle: its scatter on the move (V3), its velocity carried by the shell, its recoil on the vehicle (V4)
            var (sy, sp) = VehicleMount.Spread(m.Kind, vspeed, (uint)(m.Id * 7919 + m.Fired));
            if (sy != 0f || sp != 0f) launch = MountAim.Dir(m.AimYaw + sy, m.Pitch + sp) * g.Shell.Speed;
            launch += m.VehicleVel;
            var kick = VehicleMount.Recoil(m.Kind, m.Aim);
            if (kick.LengthSquared() > 0f) air.ShoveVehicle(world, m.Vehicle, kick, muzzle);
            Counters.Add("vmount.fired");
        }
        fireGun(g, muzzle, launch, held ? null : target, slot, held || m.Spot is not null);
        Counters.Add(held ? "gun.fired_by_hand" : m.Spot is not null ? "gun.fired_at_spot" : "gun.fired");
    }

    /// <summary>E5: the nearest enemy (AggroSystem.IsEnemy to the gunner's faction) on the ground that the gun has a solution for.</summary>
    static (AimAt? Target, (Vector3 Launch, float Time, float Yaw, float Pitch)? Solution) PickGround(World world, GunSpec g, int faction, Vector3 from, AirSystem air, Deck? ship = null)
    {
        var table = world.Characters;
        var walk = world.Walkability;
        bool Stopped(Vector3 launch) { if (ship is null || !ShipGuns.StopsFall(ship, from, launch)) return false; Counters.Add("gun.pick.ship_in_way"); return true; }
        float bestD = float.MaxValue;
        (AimAt?, (Vector3, float, float, float)?) best = (null, null);
        for (int s = 0; s < table.HighWater; s++)
        {
            if (!table.Next[s].Alive || table.Cold(s) is not { Medical: { Dead: false, Incapacitated: false } } c || c.Faction == faction || !Fair(c)) continue;
            if (!air.IsEnemy(faction, c.Faction)) { Counters.Add("gun.pick.not_enemy"); continue; }
            var p = table.Next[s].Position;
            float d = Vector3.Distance(p, from);
            if (d >= bestD) continue;
            if (d > g.MaxRange * 1.05f) { Counters.Add("gun.pick.far"); continue; }
            if (Flying(walk, c, p)) { Counters.Add("gun.pick.flying"); continue; }
            var id = AimAt.Of(table.IdOf(s));
            if (!air.Target(world, id, out var at, out var vel)) { Counters.Add("gun.pick.no_track"); continue; }
            if (GunAim.Solve(g, at - from, vel) is null) { Counters.Add("gun.pick.no_solution"); continue; }
            if (GunAim.Solve(g, at - from, vel, walk.GroundHeight, from) is not { } sol) { Counters.Add("gun.pick.blocked"); continue; }
            if (Stopped(sol.Launch)) continue;
            (best, bestD) = ((id, sol), d);
        }
        foreach (var v in air.Vehicles(world))
        {
            // VehicleFramework's vehicles on the ground (a landed helicopter too) with an enemy crew
            if (v.Broken || v.Destroyed || v.Air && v.Above >= VehicleLink.Airborne || CrewFaction(world, v) is not { } vf || vf == faction) continue;
            if (!air.IsEnemy(faction, vf)) { Counters.Add("gun.pick.vehicle_not_enemy"); continue; }
            float d = Vector3.Distance(v.Aim, from);
            if (d >= bestD || d > g.MaxRange * 1.05f) continue;
            var id = AimAt.OfVehicle(v.Id);
            if (!air.Target(world, id, out var at, out var vel)) continue;
            if (GunAim.Solve(g, at - from, vel, walk.GroundHeight, from) is not { } sol) { Counters.Add("gun.pick.vehicle_blocked"); continue; }
            if (Stopped(sol.Launch)) continue;
            (best, bestD) = ((id, sol), d);
            Counters.Add("gun.pick.vehicle");
        }
        foreach (var (bid, baim, bfac, bair, bassault) in air.BehemothTargets())
        {
            if (bair || bfac == faction) continue;
            if (bfac != -2 && !bassault && !air.IsEnemy(faction, bfac)) continue;
            float d = Vector3.Distance(baim, from);
            if (d >= bestD || d > g.MaxRange * 1.05f) continue;
            var id = AimAt.OfBehemoth(bid);
            if (!air.Target(world, id, out var at, out var vel)) continue;
            if (GunAim.Solve(g, at - from, vel, walk.GroundHeight, from) is not { } sol || Stopped(sol.Launch)) continue;
            (best, bestD) = ((id, sol), d);
            Counters.Add("gun.pick.behemoth");
        }
        if (best.Item1 is not null) Counters.Add("gun.target");
        return best;
    }

    const float NpcClaimReach = 75f;

    void TryNpcMan(World world, Mount m, AirSystem air, Action<string> note)
    {
        var table = world.Characters;
        int playerFaction = world.Player.Faction;
        int bestSlot = -1;
        float bestD2 = NpcClaimReach * NpcClaimReach;
        for (int s = 0; s < table.HighWater; s++)
        {
            if (!table.Next[s].Alive) continue;
            var cold = table.Cold(s);
            if (cold is null || cold.Faction == playerFaction || cold.ModHold is not null) continue;
            if (cold.Medical is not { Dead: false, Incapacitated: false }) continue;
            if (global::Meitou.Simulation.Factions.SquadRegistry.IsAnimal(cold)) continue;
            var p = table.Next[s].Position;
            if (!AirMath.Ok(p)) continue;
            float dx = p.X - m.At.X, dz = p.Z - m.At.Z;
            float d2 = dx * dx + dz * dz;
            if (d2 >= bestD2 || m.Ship is { } on && !ShipGuns.Aboard(on, p)) continue;
            var cid = table.IdOf(s);
            if (cid.IsNone || _mounts.Any(o => o.Gunner == cid || o.Hauler == cid || o.Fetcher == cid)) continue;
            if (!HasThreatForFaction(world, m, cold.Faction, air)) continue;
            bestD2 = d2;
            bestSlot = s;
        }
        if (bestSlot < 0) return;
        var gunnerId = table.IdOf(bestSlot);
        var gcold = table.Cold(bestSlot)!;
        m.Gunner = gunnerId;
        (m.ByJob, m.OrderMark, m.Fetcher, m.AutoNpc, m.NpcIdle) = (false, gcold.OrderQueue.Front, CharacterId.None, true, 0f);
        global::Meitou.Simulation.Ai.TaskStart.Stand(table, bestSlot);
        gcold.ModHold = new CharacterHold(CarrierOf(m.Id));
        gcold.CarriedTurret = new CarriedTurret(TurretKey(m.Id), Record) { Position = m.At, Yaw = m.Yaw };
        Counters.Add("mount.npc_manned");
        note($"{Name(m.Kind)} {m.Id} autonomously manned by NPC c:{gunnerId.Slot}.{gunnerId.Generation} (faction {gcold.Faction})");
    }

    bool HasThreatForFaction(World world, Mount m, int faction, AirSystem air)
    {
        float scan = m.Kind == GunKind.Flak ? Range : 1800f;
        float scan2 = scan * scan;
        foreach (var (_, baim, bfac, bair, bassault) in air.BehemothTargets())
        {
            if (bfac == faction) continue;
            if (bfac != -2 && !bassault && !air.IsEnemy(faction, bfac)) continue;
            if (m.Kind == GunKind.Flak && !bair && !FlakGround) continue;
            if (Vector3.DistanceSquared(baim, m.At) <= scan2) return true;
        }
        var table = world.Characters;
        for (int s = 0; s < table.HighWater; s++)
        {
            if (!table.Next[s].Alive) continue;
            var c = table.Cold(s);
            if (c is null || c.Faction == faction || c.Medical is not { Dead: false, Incapacitated: false } || !Fair(c)) continue;
            if (!air.IsEnemy(faction, c.Faction)) continue;
            var p = table.Next[s].Position;
            if (Vector3.DistanceSquared(p, m.At) <= scan2) return true;
        }
        return false;
    }

    public static bool EnemyInMelee(World world, Vector3 at, int faction, AirSystem air, float radius)
    {
        float r2 = radius * radius;
        var table = world.Characters;
        for (int s = 0; s < table.HighWater; s++)
        {
            if (!table.Next[s].Alive) continue;
            var c = table.Cold(s);
            if (c is null || c.Faction == faction || c.Medical is not { Dead: false, Incapacitated: false } || !Fair(c)) continue;
            if (!air.IsEnemy(faction, c.Faction)) continue;
            if (Vector3.DistanceSquared(table.Next[s].Position, at) <= r2) return true;
        }
        return false;
    }

    /// <summary>VehicleFramework's mod id (its carriers' owner).</summary>
    const string VehicleFrameworkId = "VehicleFramework";

    /// <summary>The faction of a vehicle's crew (its driver, else its first rider); null when nobody living sits in it.</summary>
    public static int? CrewFaction(World world, VehicleTarget v)
    {
        var table = world.Characters;
        return !v.Crew.IsNone && table.TryResolveNext(v.Crew, out int s) && table.Cold(s) is { Medical: { Dead: false } } c ? c.Faction : null;
    }

    /// <summary>Where a flak shell from <paramref name="muzzle"/> would meet the target (C3 / C10 first root), or null.</summary>
    static Vector3? LeadOf(World world, AirSystem air, AimAt target, Vector3 muzzle)
    {
        if (!air.Target(world, target, out var at, out var vel, out var acc)) return null;
        Span<float> roots = stackalloc float[4];
        if (AirMath.LeadRoots(at - muzzle, vel, ShellSpec.Flak.Speed, roots, acc: acc) == 0) return null;
        float t = roots[0];
        var p = at + vel * t + acc * (0.5f * t * t);
        return AirMath.Ok(p) ? p : null;
    }

    /// <summary>The nearest flyer within Range not of <paramref name="faction"/>: a character over FlyHeight above its ground, or another mod's carrier floor.</summary>
    static AimAt? Pick(World world, int faction, Vector3 from, AirSystem air, out Vector3 at, out Vector3 vel, Vector3? along = null, bool ground = false, float ownWall = 0f, Deck? ship = null)
    {
        (at, vel) = (default, default);
        AimAt? best = null;
        float bestD = Range;
        // with an aim line (a player's hold): the score is the angle off the line (within AimCone), not the distance
        float Score(Vector3 p) => ship is not null && Vector3.Distance(p, from) < Range * 2.2f && ShipGuns.Stops(ship, from, p) ? float.MaxValue : along is { } a ? (AirMath.Angle(a, p - from) is var ang && ang <= AimCone ? ang * Range / AimCone : float.MaxValue) : Vector3.Distance(p, from);
        var table = world.Characters;
        var walk = world.Walkability;
        for (int s = 0; s < table.HighWater; s++)
        {
            if (!table.Next[s].Alive || table.Cold(s) is not { Medical: { Dead: false, Incapacitated: false } } c || c.Faction == faction || !Fair(c)) continue;
            if (air.InPlane(table.IdOf(s))) continue;   // 2026-12-25: the craft is the target, not the pilot in it
            var p = table.Next[s].Position;
            if (Vector3.Distance(p, from) >= Range) continue;
            float d = Score(p + new Vector3(0, AirSystem.Chest, 0));
            if (d >= bestD || !Flying(walk, c, p)) continue;
            (best, bestD) = (AimAt.Of(table.IdOf(s)), d);
        }
        foreach (var v in air.Vehicles(world))
        {
            // VehicleFramework's flying vehicles with a crew not of the gunner's faction (an empty or landed one is no flyer)
            if (!v.Air || v.Above < VehicleLink.Airborne || v.Broken || v.Destroyed || CrewFaction(world, v) is not { } vf || vf == faction) continue;
            if (Vector3.Distance(v.Aim, from) >= Range) continue;
            float d = Score(v.Aim);
            if (d < bestD) (best, bestD) = (AimAt.OfVehicle(v.Id), d);
        }
        foreach (var (did, dat, dfac) in air.DronesFlying())
        {
            // 0.17.14: a loitering drone of another faction is a flyer
            if (dfac == faction || Vector3.Distance(dat, from) >= Range) continue;
            float d = Score(dat);
            if (d < bestD) (best, bestD) = (AimAt.OfDrone(did), d);
        }
        foreach (var (pid, pat, pfac) in air.PlanesFlying())
        {
            // 2026-12-25: an aircraft of another faction, as a drone
            if (pfac == faction || Vector3.Distance(pat, from) >= Range) continue;
            float d = Score(pat);
            if (d < bestD) { (best, bestD) = (AimAt.OfPlane(pid), d); Counters.Add("flak.pick.plane"); }
        }
        // 0.17.41: flying hostile Behemoths (flak AA & guided SAMs engage them in the sky!)
        foreach (var (bid, baim, bfac, bair, bassault) in air.BehemothTargets())
        {
            if (!bair || bfac == faction) continue;
            if (bfac != -2 && !bassault && !air.IsEnemy(faction, bfac)) continue;
            if (Vector3.Distance(baim, from) >= Range * 1.4f) continue;
            float d = Score(baim);
            if (d < bestD) { (best, bestD) = (AimAt.OfBehemoth(bid), d); Counters.Add("flak.pick.behemoth"); }
        }
        // 0.17.27: incoming ballistic missiles (Iron Dome): extended 2.2x engagement envelope; auto-engages enemy missiles OR any descending
        // missile heading within 350 m of this gun, and manual aim can engage any ballistic missile in range
        float bmRange = Range * 2.2f;
        foreach (var (bid, bat, bvel, btarget, bfac) in air.BallisticsFlying())
        {
            float dist = Vector3.Distance(bat, from);
            if (dist >= bmRange) continue;
            bool threatHere = bvel.Y < -50f && Vector3.Distance(btarget, from) < 3500f;
            if (along is null && bfac == faction && !threatHere) continue;
            if (along is null && ship is not null && ShipGuns.Stops(ship, from, bat)) continue;
            float d = along is not null ? Score(bat) : dist * 0.4f;   // high priority over normal flyers
            if (d < bestD) (best, bestD) = (AimAt.OfBallistic(bid), d);
        }
        foreach (var f in world.CarrierSpaces.Floors)
        {
            if (f.Carrier.Owner == CarrierId.OwnerOf("pza.aircombat")) continue;   // our own carriers (mounts; the test flier is a character target)
            if (f.Carrier.Owner == CarrierId.OwnerOf(VehicleFrameworkId)) continue;   // the framework's decks: its vehicles are taken above, by their crews
            if (Vector3.Distance(f.Position, from) >= Range) continue;
            float d = Score(f.Position);
            if (d < bestD) (best, bestD) = (AimAt.Of(f.Carrier), d);
        }
        // 0.28.3: nothing in the air: enemies on the ground
        if (best is null && ground) best = PickGroundFlak(world, faction, from, air, along is null ? null : Score, ownWall, ship);
        if (best is null)
        {
            // nothing flying but birds (PZA's Wildlife): the nearest one, last choice, so a quiet flak mount shoots birds
            foreach (var (bid, bat) in air.Birds(world))
            {
                if (Vector3.Distance(bat, from) >= Range) continue;
                float d = Score(bat);
                if (d < bestD) (best, bestD) = (AimAt.OfBird(bid), d);
            }
            if (best is not null) Counters.Add("mount.bird_target");
        }
        return best is { } b && air.Target(world, b, out at, out vel) ? b : null;
    }

    /// <summary>
    /// 0.28.3: a flak gun's target on the ground: the nearest enemy character, crewed enemy vehicle or Behemoth it has a clear line to, with no friend
    /// or bystander inside the burst. With <paramref name="score"/> (a player's aim) the best by it, and the player answers for who stands near.
    /// </summary>
    static AimAt? PickGroundFlak(World world, int faction, Vector3 from, AirSystem air, Func<Vector3, float>? score, float ownWall, Deck? ship)
    {
        var table = world.Characters;
        var walk = world.Walkability;
        var found = new List<(float D, AimAt Id, Vector3 At)>();
        void Offer(AimAt id, Vector3 at)
        {
            if (!Meitou.FlakGround.Reaches(from, at, Range) || ship is not null && ShipGuns.Stops(ship, from, at)) return;
            float d = score?.Invoke(at) ?? Vector3.Distance(at, from);
            if (d < Range) found.Add((d, id, at));
        }
        for (int s = 0; s < table.HighWater; s++)
        {
            if (!table.Next[s].Alive || table.Cold(s) is not { Medical: { Dead: false, Incapacitated: false } } c || c.Faction == faction || !Fair(c)) continue;
            var p = table.Next[s].Position;
            if (Vector3.Distance(p, from) < Range && air.IsEnemy(faction, c.Faction) && !Flying(walk, c, p)) Offer(AimAt.Of(table.IdOf(s)), p + new Vector3(0, AirSystem.Chest, 0));
        }
        foreach (var v in air.Vehicles(world))
            if (!v.Broken && !v.Destroyed && !(v.Air && v.Above >= VehicleLink.Airborne) && CrewFaction(world, v) is { } vf && vf != faction && air.IsEnemy(faction, vf))
                Offer(AimAt.OfVehicle(v.Id), v.Aim);
        foreach (var (bid, baim, bfac, bair, bassault) in air.BehemothTargets())
            if (!bair && bfac != faction && (bfac == -2 || bassault || air.IsEnemy(faction, bfac))) Offer(AimAt.OfBehemoth(bid), baim);
        found.Sort((a, b) => a.D != b.D ? a.D.CompareTo(b.D) : string.CompareOrdinal(a.Id.ToString(), b.Id.ToString()));
        int tries = 0;
        foreach (var (_, id, at) in found)
        {
            if (score is null && Bystander(world, faction, at, air)) { Counters.Add("flak.ground.friend_near"); continue; }
            if (tries++ >= Meitou.FlakGround.Tries) break;
            if (!Meitou.FlakGround.Clear(from, at, (x, z, y) => Gangway.ForShots(ship, x, z, walk.GroundHeight(x, z, y), walk.TerrainHeight))) { Counters.Add("flak.ground.blocked_hill"); continue; }
            var start = Meitou.FlakGround.Past(from, at, ownWall);
            if (Walls.Hit(world, start, (at - start) * 0.97f) >= 0f) { Counters.Add("flak.ground.blocked_wall"); continue; }
            Counters.Add("flak.ground.target");
            return id;
        }
        return null;
    }

    /// <summary>Whether anyone living who is no enemy of <paramref name="faction"/> stands inside a flak burst at <paramref name="at"/>.</summary>
    static bool Bystander(World world, int faction, Vector3 at, AirSystem air)
    {
        var table = world.Characters;
        for (int s = 0; s < table.HighWater; s++)
            if (table.Next[s].Alive && table.Cold(s) is { Medical: { Dead: false } } c && !Meitou.FlakGround.Spares(at, table.Next[s].Position)
                && (c.Faction == faction || !air.IsEnemy(faction, c.Faction))) return true;
        return false;
    }

    /// <summary>0.28.3: the flak guns shoot at enemies on the ground too (Settings > Mods, sent by the host as a command).</summary>
    public bool FlakGround { get; set; } = true;

    /// <summary>
    /// 0.29.0: whether a gun may choose this character by itself: nobody locked in a cage or chained to a pole. One in a cage up on a wall counted
    /// as flying (over FlyHeight, on no walkable surface), so a flak gun shot at prisoners (a player's report, 2026-12-24).
    /// </summary>
    static bool Fair(CharacterCold c)
    {
        if (!c.IsImprisoned) return true;
        Counters.Add("gun.pick.prisoner");
        return false;
    }

    /// <summary>
    /// A character in the air: over FlyHeight above the ground under it AND not standing on a walkable surface there (headless 2026-12-04: a
    /// character on a raised floor counted as flying by height alone, and the mount knocked it out). A character a carrier holds (ModHold,
    /// not one of our mounts) counts by height alone.
    /// </summary>
    public static bool Flying(global::Meitou.Simulation.IWalkability walk, global::Meitou.Simulation.CharacterCold c, Vector3 p)
    {
        float g = walk.GroundHeight(p.X, p.Z, p.Y + 1f);
        if (!float.IsFinite(g) || p.Y - g < FlyHeight) return false;
        bool held = c.ModHold is { } h && !(h.By.Owner == CarrierId.OwnerOf("pza.aircombat") && h.By.Number >= 1000);
        return held || !(walk.IsWalkable(p.X, p.Z, p.Y) && walk.IsOnSurface(p.X, p.Z, p.Y));
    }

    /// <summary>Act: each gunner written at its seat behind the gun, facing along it, with Velocity 0.</summary>
    public void Write(World world, Partition partition)
    {
        foreach (var m in _mounts)
        {
            if (m.Gunner.IsNone || !world.Characters.TryResolveNext(m.Gunner, out int slot) || slot < partition.Start || slot >= partition.End) continue;
            ref var n = ref world.Characters.Next[slot];
            // flak: in the seat behind the gun; artillery: the layer stands at the left of the breech, by the elevation handwheel
            // catapult: the crew stands by the winch at the back, left of the arm
            n.Position = m.Kind == GunKind.Flak ? m.At + Back(m.AimYaw) * Seat
                : m.Kind == GunKind.Trebuchet ? m.At + Vector3.Transform(new Vector3(0f, 0f, -26f), Matrix4x4.CreateRotationY(m.AimYaw))
                : m.Kind == GunKind.Catapult ? m.At + Vector3.Transform(CatapultCrew, Matrix4x4.CreateRotationY(m.AimYaw))
                // rocket launcher: behind the seat
                : m.Kind == GunKind.Rocket ? m.At + Vector3.Transform(new Vector3(RackRig.Seat.X, 0, RackRig.Seat.Z - 3f), Matrix4x4.CreateRotationY(m.AimYaw))
                : m.At + Vector3.Transform(ArtilleryRig.HandwheelHub + new Vector3(-6f, -ArtilleryRig.HandwheelHub.Y, -6f), Matrix4x4.CreateRotationY(m.AimYaw));
            n.Velocity = Vector3.Zero;
            n.Yaw = m.AimYaw;
        }
    }

    /// <summary>Behind the gun on the ground plane (F169: yaw faces (sin, cos)).</summary>
    static Vector3 Back(float yaw) => new(-MathF.Sin(yaw), 0, -MathF.Cos(yaw));

    Mount? Find(int id) => _mounts.Find(m => m.Id == id);

    /// <summary>The targets the guns hold now (AirSystem tracks them, for their speed).</summary>
    public IEnumerable<AimAt> Targets() => _mounts.Where(m => !m.Gunner.IsNone && m.Target is not null).Select(m => m.Target!.Value);

    public MountView[] Views(long tick) => [.. _mounts.Select(m => new MountView(m.Id, m.At, m.Yaw, m.Aim, m.Gunner, m.Target?.ToString() ?? "", m.Fired, m.Reload, m.Chance)
    {
        AimYaw = m.AimYaw, Pitch = m.Pitch, Held = tick <= m.HoldUntil, Lead = m.Lead ?? default, HasLead = m.Lead.HasValue,
        Kind = m.Kind, Ammo = m.Ammo, ByJob = m.ByJob, Hauler = m.Hauler, Vehicle = m.Vehicle, OnWall = m.Site is not null, FiredTick = m.FiredTick, Spot = m.Spot ?? default, HasSpot = m.Spot.HasValue,
    })];

    public void Hash(ref StateHasher h)
    {
        h.Add(_next);
        h.Add(_mounts.Count);
        foreach (var m in _mounts)
        {
            h.Add(m.Id); h.Add(m.At); h.Add(m.Yaw); h.Add(m.Gunner); h.Add(m.Reload); h.Add(m.Fired); h.Add(m.Target?.Key ?? 0);
            h.Add(m.Vehicle); h.Add(m.Seat); h.Add(m.Site is not null);
            h.Add(m.AimYaw); h.Add(m.Pitch); h.Add(m.HoldYaw); h.Add(m.HoldPitch); h.Add(m.HoldUntil); h.Add(m.FireAsk);
            h.Add((int)m.Kind); h.Add(m.Ammo); h.Add(m.ByJob); h.Add(m.LastAsk); h.Add(m.Hauler); h.Add(m.Fetcher); h.Add(m.FetchTick); h.Add(m.SetDownAt.HasValue); h.Add(m.SetDownAt ?? default); h.Add(m.FiredTick); h.Add(m.Spot.HasValue); h.Add(m.Spot ?? default); h.Add(m.Holding);
        }
    }

    /// <summary>The save: version 4, the next id, then per mount its id, place, turn, gun kind, spot order and rockets left (gunners are not
    /// saved); version 3 had no rockets (a full rack), version 2 had no spot, version 1 (0.3) no kind either: flak.</summary>
    public void Write(BinaryWriter w)
    {
        w.Write(4);
        w.Write(_next);
        // 0.17.18: a vehicle's gun is not saved: the vehicle's id changes with a load, and Motor Pool attaches it again
        var kept = _mounts.Where(m => !m.Small).ToList();   // nor a wall turret: its building is saved by the game
        w.Write(kept.Count);
        foreach (var m in kept)
        {
            w.Write(m.Id); w.Write(m.At.X); w.Write(m.At.Y); w.Write(m.At.Z); w.Write(m.Yaw); w.Write((byte)m.Kind);
            var sp = m.Spot ?? default;
            w.Write(m.Spot.HasValue); w.Write(sp.X); w.Write(sp.Y); w.Write(sp.Z);
            w.Write((byte)Math.Clamp(m.Ammo, 0, Magazine.Size));
        }
    }

    /// <summary>Reads what <see cref="Write(BinaryWriter)"/> wrote; anything bad or past the cap is dropped, never thrown (returns the problem or null).</summary>
    public string? Read(BinaryReader r)
    {
        _mounts.Clear();
        _next = 0;
        _loaded = true;
        try
        {
            int version = r.ReadInt32();
            if (version is not (1 or 2 or 3 or 4)) return "unknown version";
            int next = r.ReadInt32(), n = r.ReadInt32();
            if (n < 0 || n > MaxMounts + ShipGuns.Elder.Length) return $"bad count {n}";
            for (int i = 0; i < n; i++)
            {
                var m = new Mount { Id = r.ReadInt32(), At = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()), Yaw = r.ReadSingle() };
                m.Kind = version >= 2 ? (GunKind)r.ReadByte() : GunKind.Flak;
                if (m.Kind > GunKind.Trebuchet) m.Kind = GunKind.Flak;
                if (version >= 3)
                {
                    bool has = r.ReadBoolean();
                    var sp = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                    if (has && AirMath.Ok(sp) && m.Kind != GunKind.Flak) m.Spot = sp;
                }
                if (version >= 4) m.Ammo = Math.Min((int)r.ReadByte(), Magazine.Size);
                if (m.Kind == GunKind.Rocket && m.Ammo == 0) m.Reload = Magazine.Restock;   // saved while restocking: it starts again
                (m.AimYaw, m.Pitch) = (m.Yaw, m.Kind == GunKind.Flak ? 0.6f : 0.1f);
                if (m.Id <= 0 || !AirMath.Ok(m.At) || !float.IsFinite(m.Yaw) || _mounts.Any(o => o.Id == m.Id)) continue;
                if (!ShipGuns.Is(m.Id) && _mounts.Count(o => !ShipGuns.Is(o.Id)) >= MaxMounts) continue;
                _mounts.Add(m);
            }
            _next = Math.Max(ShipGuns.Is(next) ? 0 : next, LastOwn());
            return null;
        }
        catch (EndOfStreamException)
        {
            _next = LastOwn();
            return "cut short";
        }
    }

    /// <summary>The highest id of a gun that is not the carrier's: hers are fixed and take no part in the counting.</summary>
    int LastOwn() => _mounts.Where(m => !ShipGuns.Is(m.Id)).Select(m => m.Id).DefaultIfEmpty(0).Max();
}
