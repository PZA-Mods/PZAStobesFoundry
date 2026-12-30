// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// The simulation side: missiles and shells in flight, the targets' tracks, blasts on bodies, and (test only) a scripted flier.
// - One tick system at SystemAnchor.End (after WASD's flight). Everything is stepped in SlowWorld (serial).
// - Targets: a character (its chest) or any mod's carrier (Meitou API v4 "Carriers": its published CarrierFloor). Velocity is measured from the
//   place tick to tick (a flyer's own Velocity is held at 0 by F177, and a floor publishes no velocity); a jump over MaxTrackSpeed resets it.
// - A blast hurts every body whose chest is within its radius in 3D (Meitou's explosion falloff, AirMath.Falloff): half as cut on one part
//   chosen as a blow's, half as blunt on another; a share >= KnockShare knocks the body out. In the shooter's name: CombatSystem.ModBlow runs
//   the crime, relation and alarm rules of a blow (API v4). A body down in the air gets CharacterCold.Launch = its velocity + the push.
// - The renderer's view is published with each snapshot (ISnapshotSource, API v4): what flies, and the bursts and launches since tick n.
// - Transient: nothing is saved. Every state value goes into the state hash; no Random, no clock (scatter = hash of seed and shot number).
using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Carriers;
using Meitou.Simulation.Population;

namespace PZA.AirCombat.Meitou;

/// <summary>What a weapon aims at: a character, a mod's carrier (its published floor), one of PZA's Wildlife's birds (fed in by BirdsCommand), or a
/// VehicleFramework vehicle (VehicleLink).</summary>
public readonly record struct AimAt(CharacterId Character, CarrierId Carrier)
{
    /// <summary>A Wildlife bird's id (0: not a bird).</summary>
    public long Bird { get; init; }
    public static AimAt Of(CharacterId id) => new(id, CarrierId.None);
    public static AimAt Of(CarrierId c) => new(CharacterId.None, c);
    public static AimAt OfBird(long bird) => new(CharacterId.None, CarrierId.None) { Bird = bird };
    /// <summary>A VehicleFramework vehicle's id (0: not a vehicle; the framework numbers them from 1).</summary>
    public int Vehicle { get; init; }
    public static AimAt OfVehicle(int id) => new(CharacterId.None, CarrierId.None) { Vehicle = id };
    /// <summary>0.17.14: a loitering drone (flak shoots at it), a drone's mark (the feed's laser spot: laser and steer missiles home on it) or a
    /// fixed spot (a lock-on missile fired at the ground).</summary>
    public int Drone { get; init; }
    public int MarkOfDrone { get; init; }
    /// <summary>0.17.27: an in-flight ballistic missile (flak and SAM air-defense interception).</summary>
    public int Ballistic { get; init; }
    /// <summary>0.17.41: a live Foundry Behemoth (NPC artillery/flak batteries engage hostile Behemoths).</summary>
    public int Behemoth { get; init; }
    /// <summary>2026-12-25: a Foundry aircraft in the air (flak shoots at it as at a drone).</summary>
    public int Plane { get; init; }
    public static AimAt OfPlane(int id) => new(CharacterId.None, CarrierId.None) { Plane = id };
    public bool IsPlane => Plane != 0;
    /// <summary>Shared LaserBus channel (1..4 -> NATO PRF 1681..1684).</summary>
    public int LaserChannel { get; init; }
    public static AimAt OfLaser(int ch) => new(CharacterId.None, CarrierId.None) { LaserChannel = LaserRules.ClampChannel(ch) };
    public bool IsLaser => LaserChannel != 0;
    public Vector3 Point { get; init; }
    public bool HasPoint { get; init; }
    public static AimAt OfDrone(int id) => new(CharacterId.None, CarrierId.None) { Drone = id };
    public static AimAt OfMark(int drone) => new(CharacterId.None, CarrierId.None) { MarkOfDrone = drone };
    public static AimAt OfBallistic(int id) => new(CharacterId.None, CarrierId.None) { Ballistic = id };
    public static AimAt OfBehemoth(int id) => new(CharacterId.None, CarrierId.None) { Behemoth = id };
    public static AimAt OfPoint(Vector3 p) => new(CharacterId.None, CarrierId.None) { Point = p, HasPoint = true };
    public bool IsDrone => Drone != 0;
    public bool IsMark => MarkOfDrone != 0;
    public bool IsBallistic => Ballistic != 0;
    public bool IsBehemoth => Behemoth != 0;
    public bool IsPoint => HasPoint;
    public bool IsCarrier => !Carrier.IsNone;
    public bool IsBird => Bird != 0;
    public bool IsVehicle => Vehicle != 0;
    /// <summary>The track's key: characters by slot and generation, carriers by owner and number (top bit set), birds in their own band (bit 61).</summary>
    public long Key => IsCarrier ? long.MinValue | ((long)Carrier.Owner << 24) | (uint)(Carrier.Number & 0xFFFFFF)
        : IsBird ? (1L << 61) | (Bird & ((1L << 60) - 1))
        : IsVehicle ? (1L << 60) | (uint)Vehicle
        : IsDrone ? (1L << 59) | (uint)Drone
        : IsMark ? (1L << 58) | (uint)MarkOfDrone
        : IsBallistic ? (1L << 56) | (uint)Ballistic
        : IsBehemoth ? (1L << 55) | (uint)Behemoth
        : IsPlane ? (1L << 54) | (uint)Plane
        : IsLaser ? (1L << 53) | (uint)LaserChannel
        : IsPoint ? (1L << 57) | ((long)(int)MathF.Round(Point.X) & 0xFFFFFFF) << 28 | ((long)(int)MathF.Round(Point.Z) & 0xFFFFFFF)
        : ((long)Character.Slot << 32) | (uint)Character.Generation;
    public override string ToString() => IsCarrier ? $"carrier {Carrier.Owner:x8}.{Carrier.Number}" : IsBird ? $"bird {Bird}" : IsVehicle ? $"vehicle {Vehicle}"
        : IsDrone ? $"drone {Drone}" : IsMark ? $"drone {MarkOfDrone}'s mark" : IsLaser ? $"laser L{LaserRules.PrfCode(LaserChannel)}" : IsBallistic ? $"ballistic missile {Ballistic}" : IsBehemoth ? $"behemoth {Behemoth}" : IsPlane ? $"plane {Plane}" : IsPoint ? $"spot ({Point.X / 10:0}, {Point.Z / 10:0})" : $"c:{Character.Slot}.{Character.Generation}";
}

/// <summary>The host's copy of PZA's Wildlife's birds near the manned mounts (BirdLink), as simulation input: ids, places, velocities (u, u/s).</summary>
public sealed record BirdsCommand(long[] Ids, Vector3[] Positions, Vector3[] Velocities) : SimCommand;

/// <summary>Fire a missile at <see cref="Target"/> from <see cref="From"/> (null: 2 m over the first player character, who is the shooter).</summary>
public sealed record MissileCommand(Vector3? From, AimAt Target) : SimCommand;

/// <summary>Fire a shell: at a target (led, C3) or a point; lobbed or flat; flak (timed + proximity fuse) or a stone. From: as MissileCommand.</summary>
public sealed record ShellCommand(Vector3? From, AimAt? Target, Vector3? Point, bool Lob, bool Flak) : SimCommand;

/// <summary>A blast right now, offset (u) from a character's chest (the burst-radius test).</summary>
public sealed record BlastCommand(CharacterId Near, Vector3 Offset, float Radius, float Damage) : SimCommand;

/// <summary>Write a character's health into the published report (the console's "hp").</summary>
public sealed record ReportCommand(CharacterId Id) : SimCommand;

/// <summary>Test only: hold <see cref="Id"/> in the air on a circle (radius, height above the ground, speed u/s), or let it down.</summary>
public sealed record FlierCommand(CharacterId Id, bool On, float Radius = 300f, float Altitude = 400f, float Speed = 90f) : SimCommand;

/// <summary>Something in flight, for the renderer: its shot number, place, velocity and kind (0 flak, 1 missile, 2 stone, 3 bomb).</summary>
public readonly record struct Dot(int Id, Vector3 Position, Vector3 Velocity, byte Kind)
{
    /// <summary>0.5.1: fired by the player's own hand (the shell camera follows only these, ShellCamCore): a gun the player aims
    /// (FoundryApi.Aim / Fire), a spot the player chose, a console shot from the leader. A gun firing on its own is not, whoever crews it.</summary>
    public bool Player { get; init; }
    /// <summary>0.5.1: game seconds until it bursts or lands (ShellCamCore.Eta: its timer, the ground along its arc, its life; a rocket: its
    /// closing on the target); NaN = not known. Worked out only for the player's own shots.</summary>
    public float Eta { get; init; } = float.NaN;
    /// <summary>0.14.3: the round's model in flight (0 none: a missile, a flak shell; 1 field shell, 2 howitzer shell, 3 catapult stone; 6 an aircraft's bomb).</summary>
    public byte Round { get; init; }

    /// <summary>0.46.0: a ballistic missile at half its size: from the carrier's small hatch.</summary>
    public bool Small { get; init; }

    /// <summary>The round model a shell spec flies as (0: none).</summary>
    public static byte RoundOf(ShellSpec spec) =>
        spec.Name == GunSpec.Field.Shell.Name ? (byte)1 : spec.Name == GunSpec.Howitzer.Shell.Name ? (byte)2 : spec.Name == ShellSpec.Catapult.Name ? (byte)3 : spec.Name == AirBombs.Bomb.Name ? (byte)6 : (byte)0;
}

/// <summary>A burst or launch for the renderer and the sounds: tick, where, kind (0 flak burst, 1 warhead, 2 stone on the ground, 3 missile launch, 4 thrown
/// stone, 5 flak fired).</summary>
public readonly record struct Fx(long Seq, Vector3 At, byte Kind);

/// <summary>0.9.2: a body that felt a blast this tick: where its feet are, the way the blast pushes it (unit), how hard (0 to 1), whether it went
/// down. The host hands it to PZA's Active Ragdoll (RagdollLink) so the body staggers or is flung by the wave, not only by a blade.</summary>
public readonly record struct Felt(long Seq, CharacterId Id, Vector3 Feet, Vector3 Away, float Strength, bool Down);

/// <summary>One shared LaserBus channel (1..4 -> NATO PRF 1681..1684) published in AirView.</summary>
public readonly record struct LaserChannelView(int Channel, int Code, bool Active, bool Occluded, TrackMode Mode, Vector3 Origin, Vector3 Spot, Vector3 Velocity, int SourceDrone, string Label);

/// <summary>The snapshot extra (immutable): what flies, the latest bursts (by sequence: the host plays each once), the report lines.</summary>
public sealed record AirView(long Tick, Dot[] Dots, Fx[] Fx, string[] Report, string Flier, MountView[] Mounts)
{
    /// <summary>Shared 4-channel LaserBus state (1681..1684).</summary>
    public LaserChannelView[] Lasers { get; init; } = [];
    /// <summary>The planted IEDs (0.3).</summary>
    public ChargeView[] Charges { get; init; } = [];
    /// <summary>The carrier (2026-12-26): at most one.</summary>
    public ShipView[] Ships { get; init; } = [];
    /// <summary>0.17.16: the chemical warhead's poison clouds.</summary>
    public GasView[] Gas { get; init; } = [];
    /// <summary>0.33.0: the places a missile contaminated, and the setting as the simulation has it (days of hot ground, -1 off).</summary>
    public RadView[] Radiation { get; init; } = [];
    public int RadiationDays { get; init; } = 3;
    /// <summary>2026-12-28: the roaming Behemoth, for the map (null: switched off).</summary>
    public RoamView? Roam { get; init; }
    /// <summary>2026-12-28: the last few hits of shots the player aimed himself (HitCue).</summary>
    public HitMark[] Marks { get; init; } = [];
    /// <summary>One player alone: every such shot is his.</summary>
    public bool Alone { get; init; } = true;
    public SmokeView[] Smokes { get; init; } = [];
    /// <summary>0.24.0: white phosphorus: carrier shells, falling pieces and burning patches.</summary>
    public WpView[] Wp { get; init; } = [];
    public RailSegView[] RailSegs { get; init; } = [];
    /// <summary>0.32.0: the railway's nodes in order and whether it is a closed loop (the preview of the next piece needs them).</summary>
    public Vector3[] RailNodes { get; init; } = [];
    public bool RailLoop { get; init; }
    public RailCarView[] RailCars { get; init; } = [];
    public FractureChunkView[] FractureChunks { get; init; } = [];
    public SwappedBuildingView[] SwappedBuildings { get; init; } = [];
    /// <summary>0.17.14: the loitering drones in the air.</summary>
    public DroneView[] Drones { get; init; } = [];
    /// <summary>2026-12-25: the aircraft.</summary>
    public PlaneView[] Planes { get; init; } = [];
    /// <summary>2026-12-25: their glowing rounds and the latest strikes (by number).</summary>
    public RoundView[] PlaneRounds { get; init; } = [];
    /// <summary>The vehicle framework's helicopters in the air with a crew.</summary>
    public FlyerView[] Copters { get; init; } = [];
    public RoundHit[] PlaneHits { get; init; } = [];
    /// <summary>Every round of theirs in the air, for the ear.</summary>
    public RoundPath[] PlanePaths { get; init; } = [];
    /// <summary>0.17.13: a ballistic missile flattens the town around its impact (the host asserts its setting against this).</summary>
    public bool MissileRuins { get; init; } = true;
    /// <summary>0.17.12: Foundry is switched on in this world (admin "air on|off", saved).</summary>
    public bool Enabled { get; init; } = true;
    /// <summary>0.9.0: the charges are the big size (false: classic); the host asserts its setting against this.</summary>
    public bool BigCharges { get; init; } = true;
    /// <summary>0.16.0: the IED vests' dead-man switch as the simulation has it.</summary>
    public bool VestDeadMan { get; init; }
    /// <summary>0.17.0: the silos, the ballistic missiles (MissileApi reads them) and the player's faction (whose silos MissileApi lists).</summary>
    public SiloView[] Silos { get; init; } = [];
    public BehemothView[] Behemoths { get; init; } = [];
    public BehemothDebrisView[] BehemothDebris { get; init; } = [];
    public EyeView Eye { get; init; } = EyeView.Empty;
    public BallisticView[] Ballistics { get; init; } = [];
    public int PlayerFaction { get; init; } = -1;
    /// <summary>0.30.0: everyone who sits in a VehicleFramework vehicle.</summary>
    public CharacterId[] Riders { get; init; } = [];
    /// <summary>Seconds until the next air strike can be called.</summary>
    public float StrikeWait { get; init; }
    /// <summary>0.10.0: blasts bring down player-built buildings (the host asserts its setting against this).</summary>
    public bool BuildingDamage { get; init; } = true;
    /// <summary>0.28.3: flak guns shoot at ground targets too (the host asserts its setting against this).</summary>
    public bool FlakGround { get; init; } = true;
    /// <summary>0.11.0: blasts bring down town buildings too (experimental; the host asserts its setting against this).</summary>
    public bool TownDamage { get; init; }
    /// <summary>0.9.2: the latest bodies that felt a blast (numbered; the host hands each new one to the active ragdoll once).</summary>
    public Felt[] Felt { get; init; } = [];
    /// <summary>0.6.0: lines for the player's screen, numbered; the frame shows each number once (Notify).</summary>
    public (long Seq, bool Bad, string Text, string[] Args)[] Said { get; init; } = [];
    /// <summary>0.12.2: which simulation made this view (a load makes a new one); the host forgets the old one's burst and line numbers.</summary>
    public long Run { get; init; }
    /// <summary>0.14.0: the Scrap Carbines a view watches (CarbineWatch): held, magazine, reload and cycle (Carbines).</summary>
    public CarbineView[] Carbines { get; init; } = [];
    /// <summary>2026-12-27: the Scrap Pistols that are out (Pistols.cs).</summary>
    public PistolView[] Pistols { get; init; } = [];
    /// <summary>0.17.30: persistent ground impact craters (world position, radius, age, seed).</summary>
    public CraterView[] Craters { get; init; } = [];
    /// <summary>0.30.0: every death so far by cause and side (KillBook.View).</summary>
    public long[] Kills { get; init; } = [];
    /// <summary>Player-built site footprints (X, Z, InnerFlatR, OuterFeatherR) near fresh craters so TerrainCarver doesn't float them.</summary>
    public Vector4[] BuildProtectors { get; init; } = [];
    /// <summary>0.14.1: the town buildings the guns have hurt: key, where (their middle), condition 0..1 (the frame's smoke by how bad it is).</summary>
    public (string Key, Vector3 At, float Condition)[] TownHurt { get; init; } = [];
}

public sealed class AirSystem : ITickSystem, IStateHashed, ISnapshotSource, global::Meitou.Modding.IModSaveData,
    global::Meitou.Simulation.Ai.IChooserOwner, global::Meitou.Simulation.Ai.IJobSource, global::Meitou.Simulation.Combat.ICombatHitObserver,
    global::Meitou.Simulation.Combat.ICombatHitFilter, global::Meitou.Simulation.Combat.IArmourFilter,
    global::Meitou.Simulation.Bodies.ICharacterDeathObserver
{
    // ---- 0.30.0: the kill count (KillBook)

    readonly KillBook _kills = new();
    /// <summary>The shots Stobe fired himself (his rockets, field gun and flak): their kills are his, not the guns'.</summary>
    readonly HashSet<int> _stobeShots = [];
    /// <summary>How long each aircraft's bomb falls in all (s; NaN: not known), for the sounds. Not hashed or saved: worked out from its launch.</summary>
    readonly Dictionary<int, float> _bombLands = [];

    static KillSide SideOf(CharacterCold c) => KillBook.SideOf(global::Meitou.Simulation.Factions.SquadRegistry.IsAnimal(c),
        c.InSomething == global::Meitou.Simulation.Locks.HeldState.Imprisoned || c.Shackles is not null || c.SlaveState == 1,
        c.InCombat, c.Fighter is { } f && (!f.Unarmed || f.Crossbow is not null));

    /// <summary>A Foundry weapon is about to wound this one (alive).</summary>
    internal void Wounding(World world, int slot, KillCause cause)
    {
        if (world.Characters.Cold(slot) is { } cold) _kills.Wounded(Rng.Key(world.Characters.IdOf(slot)), cause, SideOf(cold), world.Tick);
    }

    public void Died(World world, in global::Meitou.Simulation.Bodies.CharacterDeath death)
    {
        var table = world.Characters;
        bool byCarbine = !death.Killer.IsNone && table.TryResolveNext(death.Killer, out int k) && Pistols.Ours(table.Cold(k)?.Fighter?.Crossbow?.Data.StringId);
        // a member of an unloaded platoon is no character: it died in a fight, so it counts as a combatant (or an animal, by its record)
        bool here = !death.Victim.IsNone && table.TryResolveNext(death.Victim, out int v) && table.Cold(v) is not null;
        var side = here && table.TryResolveNext(death.Victim, out v) ? SideOf(table.Cold(v)!) : AnimalRecord(death.Record) ? KillSide.Animal : KillSide.Combatant;
        var (cause, as_) = _kills.Died(death.Victim.IsNone ? 0UL : Rng.Key(death.Victim), side, (int)death.Site, byCarbine, world.Tick);
        Counters.Add("kills." + cause.ToString().ToLowerInvariant() + "." + as_.ToString().ToLowerInvariant());
    }

    bool AnimalRecord(string id) => id.Length > 0 && _data.Db.Find(id) is { } r && r.Type == global::Meitou.Data.Fcs.FcsRecordType.AnimalCharacter;

    // 0.17.38: the Scrap Carbine's landed hits this tick (ICombatHitObserver, run in CombatSystem.Schedule before every SlowWorld); the gore is
    // done in SlowWorld (the callback must not change the world), and the list is empty again at the tick's end
    readonly List<global::Meitou.Simulation.Combat.CombatHit> _carbineHits = [];

    // Transient queue of freshly carved craters whose loose GroundItems need to settle onto the new carved height
    readonly List<(Vector3 At, float Radius, long DueTick)> _craterSettles = [];

    void StepCraterSettles(World world)
    {
        if (_craterSettles.Count == 0) return;
        for (int i = _craterSettles.Count - 1; i >= 0; i--)
        {
            var s = _craterSettles[i];
            if (world.Tick < s.DueTick) continue;
            _craterSettles.RemoveAt(i);
            float r2 = (s.Radius * 1.25f) * (s.Radius * 1.25f);
            List<global::Meitou.Simulation.Items.GroundItemMove>? moves = null;
            var items = world.GroundItems.All;
            for (int k = 0; k < items.Count; k++)
            {
                var g = items[k];
                if (g.Camp is not null) continue;
                float dx = g.Position.X - s.At.X;
                float dz = g.Position.Z - s.At.Z;
                if (dx * dx + dz * dz > r2) continue;
                float gy = world.Walkability.GroundHeight(g.Position.X, g.Position.Z, g.Position.Y + 50f);
                if (!float.IsFinite(gy) || MathF.Abs(g.Position.Y - gy) <= 1.2f) continue;
                moves ??= [];
                moves.Add(new global::Meitou.Simulation.Items.GroundItemMove(g.Id, new Vector3(g.Position.X, gy + 0.3f, g.Position.Z), g.Rotation));
            }
            if (moves is { Count: > 0 })
            {
                int moved = world.GroundItems.Move(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(moves));
                if (moved > 0) Counters.Add("terrain.crater_items_settled", moved);
            }
        }
    }

    static Vector4[] CollectBuildProtectors(World world, CraterView[] craters)
    {
        if (craters.Length == 0) return [];
        bool anyYoung = false;
        for (int i = 0; i < craters.Length; i++)
            if (craters[i].Age <= 2.5f && craters[i].Radius >= TerrainCarver.MinRadius) { anyYoung = true; break; }
        if (!anyYoung) return [];
        var list = new List<Vector4>();
        foreach (var site in world.Buildings.All)
        {
            if (site.Carried is not null || site.Stowed) continue;
            for (int i = 0; i < craters.Length; i++)
            {
                var c = craters[i];
                if (c.Age > 2.5f || c.Radius < TerrainCarver.MinRadius) continue;
                float lim = c.Radius * 1.18f + 200f;
                float dx = site.Position.X - c.At.X;
                float dz = site.Position.Z - c.At.Z;
                if (dx * dx + dz * dz <= lim * lim)
                {
                    bool small = site.Parent is not null || site.MountedOn is not null;
                    list.Add(new Vector4(site.Position.X, site.Position.Z, small ? 30f : 75f, small ? 65f : 140f));
                    break;
                }
            }
        }
        return list.Count > 0 ? [.. list] : [];
    }

    // 2026-12-27: Scrap Rounds ignore a share of the armour (PistolRules P5). Meitou's own armour penetration works on cut and blunt only (ArmourStack.Stack), and a
    // round does pierce, so the worn pieces are thinned instead: Meitou asks HitLanding and then, for that same hit, Piece for each of them
    // (CombatSystem.BoltHit). Nothing here outlives the hit, so it is not in the hash.
    (long Tick, CharacterId Victim, float Share) _through;
    int _throughSaid;   // log lines only

    public void HitLanding(World world, ref global::Meitou.Simulation.Combat.PendingHit hit)
    {
        _through = default;
        if (!_on || !Pistols.On || hit.Source != global::Meitou.Simulation.Combat.CombatHitSource.Projectile) return;
        var (mine, share) = _carbines.PiercesOf(hit.Sequence);
        if (!mine && (!world.Characters.TryResolveNext(hit.Attacker, out int a) || !Pistols.Ours(world.Characters.Cold(a)?.Fighter?.Crossbow?.Data.StringId))) return;
        _through = (hit.Tick, hit.Victim, share);
    }

    public global::Meitou.Simulation.Combat.ArmourPiece Piece(World world, in global::Meitou.Simulation.Combat.ArmourAsk ask)
    {
        if (_through.Share <= 0f || ask.Source != global::Meitou.Simulation.Combat.CombatHitSource.Projectile || ask.Wearer != _through.Victim || ask.Tick != _through.Tick) return ask.Piece;
        Counters.Add("round.through_armour");
        if (_throughSaid++ < 12) Note($"round: ignores {_through.Share * 100:0}% of a worn piece, pierce defence {ask.Piece.PierceDefence:0.0} to {PistolRules.Defence(ask.Piece.PierceDefence, _through.Share):0.0}");
        return ask.Piece with { PierceDefence = PistolRules.Defence(ask.Piece.PierceDefence, _through.Share) };
    }

    public void HitResolved(World world, in global::Meitou.Simulation.Combat.CombatHit hit)
    {
        if (hit.Source != global::Meitou.Simulation.Combat.CombatHitSource.Projectile || _carbineHits.Count >= 64) return;
        if (!world.Characters.TryResolveNext(hit.Attacker, out int a) || !Pistols.Ours(world.Characters.Cold(a)?.Fighter?.Crossbow?.Data.StringId)) return;
        _carbineHits.Add(hit);
    }

    /// <summary>0.17.38: a carbine hit's gore (CarbineRules G1, G2): a head hit over the feel's burst bursts the head (a killing blow to it), a limb
    /// hit over the limb mark may take it off, thrown away from the shooter (ThrowLimb); the game's Dismemberment setting Never stops both.</summary>
    void CarbineGore(World world)
    {
        if (_carbineHits.Count == 0) return;
        foreach (var h in _carbineHits)
            if (world.Characters.TryResolveNext(h.Victim, out int hs) && world.Characters.Cold(hs)?.Medical is { Dead: false }) Wounding(world, hs, KillCause.Carbine);
        var tune = AirSettings.Now.Carbine;
        bool may = _data.Bodies.Options.Dismemberment != global::Meitou.Simulation.Bodies.Dismemberment.Never;
        foreach (var hit in _carbineHits)
        {
            if (!may || tune.HeadBurst <= 0f && tune.LimbOff <= 0f) break;
            var table = world.Characters;
            if (!table.TryResolveNext(hit.Victim, out int slot) || table.Cold(slot) is not { Medical: { Dead: false } medical, Race: { } race } cold) continue;
            if (hit.Part < 0 || hit.Part >= medical.Parts.Count) continue;
            var p = medical.Parts[hit.Part];
            float delivered = hit.Damage.Cut + hit.Damage.Blunt + hit.Damage.Pierce;
            int type = (int)p.Template.Type;
            var ctx = new MedicalContext(_data.Bodies.Constants, _data.Bodies.Options, race)
            {
                Toughness = cold.Stats?.ScaledToughness ?? 0, Strength = cold.Stats?.Strength ?? 50, HasStats = cold.Stats is not null,
                Seed = world.Seed, CharacterKey = Rng.Key(hit.Victim),
            };
            var pos = table.Next[slot].Position;
            var from = pos - (hit.Travel.LengthSquared() > 1e-6f ? Vector3.Normalize(hit.Travel) : Vector3.UnitZ) * 30f;
            _events.Clear();
            if (type == 3 && CarbineRules.Bursts(delivered, tune.HeadBurst))
            {
                medical.ApplyHit(hit.Part, new HitDamage(0, 0, 100000), ctx, _events);
                Fx(pos + new Vector3(0, 17f, 0), 21);
                Counters.Add("carbine.head_burst");
                Note($"carbine: c:{hit.Victim.Slot}.{hit.Victim.Generation}'s head burst ({delivered:0} delivered)");
            }
            else if (BlastWounds.IsLimb(type) && p.Template.Severance && p.Limb == global::Meitou.Simulation.Bodies.LimbState.Original
                && CarbineRules.LimbChance(delivered, tune.LimbOff) is var chance and > 0f
                && Rng.Float(Rng.Hash(world.Seed, Rng.Key(hit.Victim), RngPurpose.Ranged, ((ulong)world.Tick << 8) | (uint)hit.Part | (1UL << 59))) < chance)
            {
                medical.Sever(hit.Part, ctx, _events);
                Fx(pos + new Vector3(0, 10f, 0), 21);
                Counters.Add("carbine.limb_off");
                Note($"carbine: c:{hit.Victim.Slot}.{hit.Victim.Generation} lost {p.Template.Name} ({delivered:0} delivered, chance {chance:0.00})");
                if (type == 1 && !medical.Dead && !medical.Incapacitated) medical.KnockOut(KnockSeconds, _events);
            }
            foreach (var e in _events)
            {
                if (e.Kind is MedicalEventKind.Died or MedicalEventKind.KnockedOut)
                {
                    global::Meitou.Simulation.Ai.TaskStart.Stand(table, slot);
                    table.Next[slot].Velocity = Vector3.Zero;
                }
                else if (e.Kind == MedicalEventKind.PartSevered)
                {
                    int limb = medical.Parts[e.Part].Template.LimbSlot;
                    table.LimbsChanged.Enqueue((slot, limb, false));
                    ThrowLimb(world, slot, cold, medical, limb, from, 0.5f);
                }
            }
        }
        MarkCarbine(world);
        _carbineHits.Clear();
    }
    // 0.7.0: the gun-crew job: Meitou's chooser asks and starts it (Mounts holds the guns)
    public void Register(global::Meitou.Simulation.Ai.ChooserRegistry chooser) => chooser.Jobs(Mounts.JobType, this);
    global::Meitou.Simulation.Ai.DecisionCheck global::Meitou.Simulation.Ai.IJobSource.CanRun(World world, int slot, int k) => _mounts.CanRun(world, slot, k);
    void global::Meitou.Simulation.Ai.IJobSource.Start(World world, int slot, int k) => _mounts.StartJob(world, slot, k, Note);

    /// <summary>Most missiles and shells in flight at once; a shot past the cap is refused (counted).</summary>
    public const int MaxMissiles = 24, MaxShells = 200;
    /// <summary>A track faster than this (u/s) is a teleport: reset. Accelerations are capped at MaxTrackAccel u/s^2 and smoothed by AccelBlend a tick.</summary>
    public const float MaxTrackSpeed = 1500f, MaxTrackAccel = 400f, AccelBlend = 0.3f;
    /// <summary>Chest height over the feet, u (where seekers and fuses look); a floor is aimed this high over its deck too.</summary>
    public const float Chest = 12f;
    /// <summary>A blast share at or over this knocks the body out; seconds out; the push at the centre, u/s.</summary>
    public const float KnockShare = 0.5f, KnockSeconds = 25f, Push = 120f;
    /// <summary>Bursts and report lines kept for the view.</summary>
    const int KeepFx = 64, KeepReport = 40;

    readonly PopulationData _data;
    readonly PopulationSystem? _population;
    readonly object? _vehicleSystem;
    readonly MissileSpec _missileSpec = new();
    readonly List<(int Id, AimAt Target, int Shooter, MissileState S)> _missiles = [];
    readonly List<(int Id, AimAt? Target, int Shooter, ShellState S, ShellSpec Spec)> _shells = [];
    readonly SortedDictionary<long, (Vector3 At, Vector3 Vel, Vector3 Acc)> _tracks = [];
    readonly List<MedicalEvent> _events = [];
    readonly Queue<Fx> _fx = new();
    readonly Queue<Felt> _felt = new();
    long _feltSeq;
    readonly Queue<string> _report = new();
    readonly Flier _flier = new();
    /// <summary>The birds the host last sent (BirdsCommand): place and velocity at the tick they came in; older than BirdStale ticks: gone.</summary>
    readonly SortedDictionary<long, (Vector3 At, Vector3 Vel, long Tick)> _birds = [];
    const int BirdStale = 60, MaxBirds = 32;
    readonly Mounts _mounts;
    readonly Queue<(long Seq, bool Bad, string Text, string[] Args)> _said = new();
    long _saidSeq;
    readonly Charges _charges = new();
    readonly Buildings _buildings = new();
    readonly TownRuins _town = new();
    readonly VehicleLink _vehicles = new();
    readonly Copters _copters = new();
    readonly Carbines _carbines;
    readonly Silos _silos = new();   // 0.17.0: missile silos and ballistic missiles
    readonly Behemoths _behemoths = new();   // Behemoth ("Iron Giant") walkers and breakup debris
    readonly OrbitalEye _eye = new();        // "The Eye": Helldivers-style orbital strikes & stratagem beacons
    readonly Planes _planes = new();   // 2026-12-25: fixed-wing flight, slice 1
    readonly Drones _drones = new();   // 0.17.14: loitering drones and their guided missiles
    readonly GasClouds _gas = new();   // 0.17.16: the chemical warhead's poison clouds
    readonly Phosphorus _wp = new();   // 0.24.0: white phosphorus
    readonly SmokeClouds _smokes = new();   // 0.17.42: guerilla smoke grenades (white/red/green)
    readonly Raillines _rail = new();   // 0.17.43: wasteland raillines & armored trains
    readonly Skirmish _skirmish = new();   // 0.17.44: combined-arms UC vs HN mechanized skirmish spawner
    readonly FractureStructures _fracture = new();   // 0.17.45: Blast-style 3D Voronoi chunk destruction
    readonly TerrainExcavation _terrain = new();     // 0.17.46: Meitou 0.39.0 physical TerrainPatch craters & rail cuts
    readonly AftermathFires _fires = new();   // 0.17.22: burn damage from ballistic missile aftermath fires
    readonly RadiationZones _rad = new();   // 0.33.0: the missile's radiation: the haze, then hot ground for days
    readonly Craters _craters = new();   // 0.17.30: persistent ground impact craters
    /// <summary>0.17.14: the missiles in flight that are a drone's guided ones (loadout spec + attack profile).</summary>
    readonly Dictionary<int, (DroneLoadout Loadout, AttackProfile Profile)> _guided = [];
    /// <summary>Shared 4-channel LaserBus state (1681..1684), updated from drones each tick.</summary>
    readonly LaserChannelView[] _lasers = new LaserChannelView[LaserRules.Channels];
    /// <summary>0.5.1: the shots in flight the player fired by hand (Dot.Player); dropped when the shot ends. Not hashed or saved: it only
    /// feeds the published view.</summary>
    readonly HashSet<int> _byHand = [];
    /// <summary>The most player shots a publish works out an Eta for (the newest first).</summary>
    const int MaxEtas = 4;
    int _nextShot;
    long _fxSeq;

    // 2026-12-28, the hit cue: display only, never read by the simulation, not hashed, not saved
    readonly Queue<HitMark> _marks = new();
    long _markSeq;
    /// <summary>While a shell the player aimed himself bursts: whom it hurt and brought down (-1: no such shell).</summary>
    int _handHurt = -1, _handDown;

    void Mark(Vector3 at, CharacterId by, int plane, bool down)
    {
        _marks.Enqueue(new HitMark(++_markSeq, at, by, plane, down));
        while (_marks.Count > 16) _marks.Dequeue();
    }

    /// <summary>The carbine's and the pistols' landed rounds of this tick, the ones aimed by hand.</summary>
    void MarkCarbine(World world)
    {
        foreach (var h in _carbineHits)
            if (h.VictimWasAlive && _carbines.AimedByHand(h.Attacker) && world.Characters.TryResolveNext(h.Victim, out int s) && world.Characters.Cold(s)?.Medical is { } m)
                Mark(world.Characters.Next[s].Position + new Vector3(0, Chest, 0), h.Attacker, 0, !h.VictimWasIncapacitated && (m.Dead || m.Incapacitated));
    }
    /// <summary>0.12.2: this system's number in the session (a new game or a load makes a new system, whose burst numbers start again at 1).
    /// Not hashed or saved: it only tells the host frame its old numbers no longer count.</summary>
    static long s_runs;
    readonly long _run = System.Threading.Interlocked.Increment(ref s_runs);

    public AirSystem(PopulationData data, PopulationSystem? population = null, object? vehicleSystem = null)
    {
        _data = data;
        _carbines = new Carbines(data) { VehicleNow = world => _vehicles.Read(world) };
        _population = population;
        _vehicleSystem = vehicleSystem;
        _charges.Population = data;   // 0.16.0: a spent IED vest's wearer is refreshed
        _mounts = new Mounts { Say = Say };
        _planes.Say = Say;
        (_planes.Leaving, _planes.Mans) = (_mounts.ShipGone, _mounts.MansShip);
        _planes.NearFriend = (world, at, faction) =>
        {
            float near = float.PositiveInfinity;
            foreach (var w in Walkers(world)) if (Friend(faction, w.Faction)) near = MathF.Min(near, Vector3.Distance(w.Feet, at));
            return near;
        };
        _planes.Rides = (_, who) => _vehicles.Now.Any(v => v.Riders.Contains(who));
        MissileApi.Clear();
        FoundryApi.ClearQueues();
        DroneApi.Clear();
    }

    #region Ticks

    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        // 0.17.12: switched off (admin "air off"), the asks are taken and dropped (counted), so nothing piles up
        while (FoundryApi.TakeAsk(out var ask)) if (_on) _mounts.Ask(world, ask, Note); else Counters.Add("admin.off_dropped");
        while (MissileApi.TakeLaunch(out var la)) if (_on) _silos.Command(world, new SiloCommand("launch", la.Silo, la.Target, Missile: la.Id) { Tick = world.Tick, Gas = la.Gas, Mirv = la.Mirv }, () => ++_nextShot, Note); else Counters.Add("admin.off_dropped");   // 0.17.0
        while (FoundryApi.TakeStrike(out var strike)) if (_on) _planes.Command(world, strike with { Tick = world.Tick }, Note); else Counters.Add("admin.off_dropped");   // 2026-12-27
        while (FoundryApi.TakePlaneAsk(out var pc)) if (_on) _planes.Command(world, pc with { Tick = world.Tick }, Note); else Counters.Add("admin.off_dropped");   // 2026-12-30: VR / external flight view
        if (FoundryApi.TakeDetonateAll() && _on) _charges.Command(world, new ChargeCommand("detonate") { Tick = world.Tick }, Note);   // 0.30.0
        while (FoundryApi.TakeVestAsk(out var wearer)) if (_on) _charges.Command(world, new ChargeCommand("vest") { Carrier = wearer, Tick = world.Tick }, Note); else Counters.Add("admin.off_dropped");   // 0.16.0
        while (FoundryApi.TakeCarbineAsk(out var ca)) if (_on) _carbines.Ask(world, ca, Note, Fx, Say, (a0, a1, dmg, w) =>
        {
            bool struck = _behemoths.ApplyRayHit(world, a0, a1, dmg, w, Note, Fx, (ba, br, bd, bw, bfx) => Blast(world, ba, br, bd, bw, -1, bfx, VehicleScale, br * 1.5f));
            if (struck) Mark(a1, ca.Id, 0, false);
        }); else Counters.Add("admin.off_dropped");   // 0.14.0: the Scrap Carbine by hand
        while (FoundryApi.TakeBehemothAsk(out var bc)) if (_on) _behemoths.Command(world, bc with { Tick = world.Tick }, Note, Fx, (a, r, d, w, f) => Blast(world, a, r, d, w, -1, f, VehicleScale, r * 1.5f)); else Counters.Add("admin.off_dropped");   // 0.17.43: WASD radial + crosshair Stobe weapon fire
        foreach (var c in commands)
        {
            if (c is AirAdmin admin) { RunAdmin(world, admin); continue; }
            if (!_on && !Setting(c)) { Counters.Add("admin.off_dropped"); continue; }
            switch (c)
            {
                case MissileCommand m: FireMissile(world, m); break;
                case ShellCommand s: FireShell(world, s); break;
                case BlastCommand b: BlastNear(world, b); break;
                case ReportCommand r: Report(world, r.Id); break;
                case FlierCommand f: _flier.Command(world, f, Note); break;
                case MountCommand mc: _mounts.Command(world, mc, Note); break;
                case BirdsCommand bc: TakeBirds(world, bc); break;
                case ChargeCommand { Ask: "buildings" } bc:
                    _buildings.On = bc.Charge != 0;
                    Note($"buildings: blasts {(_buildings.On ? "bring them down" : "leave them standing")}");
                    break;
                case ChargeCommand { Ask: "missileruins" } mr:   // 0.17.13
                    _town.MissileRuins = mr.Charge != 0;
                    Note($"missile aftermath: ruins {(_town.MissileRuins ? "on" : "off")}");
                    break;
                case ChargeCommand { Ask: "radiation" } rc:   // 0.33.0: days of hot ground, -1 off
                    _rad.Days = Math.Clamp(rc.Charge, -1, (int)RadRule.MaxDays);
                    Note($"missile aftermath: radiation {(_rad.On ? $"on, {_rad.Days} day(s) of hot ground" : "off")}");
                    break;
                case ChargeCommand { Ask: "radage" } ra: _rad.Older(ra.Charge); Note($"radiation: every place {ra.Charge} h older (test)"); break;
                case ChargeCommand { Ask: "flakground" } fg:   // 0.28.3
                    _mounts.FlakGround = fg.Charge != 0;
                    Note($"flak guns: {(_mounts.FlakGround ? "air and ground targets" : "air targets only")}");
                    break;
                case ChargeCommand { Ask: "town" } tc:
                    _town.On = tc.Charge != 0;
                    Note($"town buildings: blasts {(_town.On ? "bring them down too (experimental)" : "leave them standing")}");
                    break;
                case ChargeCommand cc: _charges.Command(world, cc, Note, id => VehicleSpotOf(world, id)); break;
                case SiloCommand sc: _silos.Command(world, sc, () => ++_nextShot, Note); break;
                case BehemothCommand bhc:
                    _behemoths.Command(world, bhc, Note, Fx,
                        (at, radius, damage, what, fx) => Blast(world, at, radius, damage, what, -1, fx, VehicleScale, radius * 1.5f),
                        (townPos, fromDir, townRadius) => _skirmish.DeployCityDefenders(world, _data, _population, _mounts, townPos, fromDir, townRadius, Note));
                    break;
                case EyeCommand ec: _eye.Command(world, ec, Note, Fx, (x, z) => GroundAt(world, x, z), town => Behemoths.FindTown(world, town)); break;
                case RpgCommand rc: FireRpg(world, rc); break;
                case SmokeCommand smc: _smokes.Command(world, smc, Note, Fx); break;
                case WpCommand wpc: _wp.Command(world, wpc, Note, Fx, (x, z) => GroundAt(world, x, z)); break;
                case RailCommand rlc: _rail.Command(world, rlc, Note, Fx, _terrain); break;
                case SkirmishCommand skc:
                    _skirmish.Handle(world, _data, _population, _vehicleSystem, _mounts, _behemoths, skc, Note, Fx,
                        (a, r, d, w, f) => Blast(world, a, r, d, w, -1, f, VehicleScale, r * 1.5f));
                    break;
                case FractureCommand fc: _fracture.Command(world, fc, Note); break;
                case PlaneCommand pc: _planes.Command(world, pc, Note); break;
                case DroneCommand dc:
                    _drones.Command(world, dc, Note,
                        (from, toward, aim, pilot, loadout, profile) => FireGuided(world, from, toward, aim, pilot, loadout, profile),
                        (x, z) => GroundAt(world, x, z),
                        (from, dir) => GunAim.SightPoint(from, dir, DroneSight, world.Walkability.GroundHeight),
                        p => NearestCharacter(world, p, DroneLockReach),
                        id => _missiles.FirstOrDefault(m => m.Id == id) is { Id: > 0 } m ? m.S.Position : null,
                        (spot, ownFaction) => NearestLockTarget(world, spot, ownFaction, LaserRules.LockSnapReach));
                    _drones.FillLasers(_lasers);
                    break;
            }
        }
    }

    /// <summary>A command that carries a setting (big charges, dead-man switch, buildings, town buildings): taken while off too.</summary>
    static bool Setting(SimCommand c) => c is ChargeCommand { Ask: "size" or "deadman" or "buildings" or "town" or "missileruins" or "flakground" or "radiation" };

    /// <summary>0.17.18: the air system of the world last ticked (FoundryApi.AttachMount reaches it; a server holds one world).</summary>
    public static AirSystem? Current { get; private set; }
    World? _world;

    /// <summary>0.17.18: a gun on a vehicle's seat (FoundryApi.AttachMount, called from another mod's serial phase); its id or 0.</summary>
    public int AttachMount(GunKind kind, int vehicle, int seat, Vector3 offset, float localYaw) =>
        _mounts.Attach(kind, vehicle, seat, offset, localYaw, Note, _world, this);

    public bool DetachMount(int id) => _mounts.Detach(id, Note);

    /// <summary>0.17.18: the VehicleFramework vehicle with this id this tick (null: gone or no framework).</summary>
    public VehicleTarget? VehicleOf(World world, int id) => _vehicles.Find(world, id);

    /// <summary>0.17.18: a shove on a vehicle (a gun's recoil), optionally at world point <paramref name="at"/> (ShoveVehicle.At).</summary>
    public bool ShoveVehicle(World world, int id, Vector3 velocity, Vector3? at = null) => _vehicles.Shove(world, id, velocity, at);

    public void SlowWorld(World world)
    {
        (Current, _world) = (this, world);
        // 0.17.12: a server (no frame, so nothing sends the settings) reads its own settings, every second
        if (world.Tick % 30 == 0 && !AirFrame.Drives) ApplySettings(quiet: true);
        if (!_on) { Log.Tick(); return; }   // switched off: nothing flies, nothing goes off; guns, silos and charges wait
        float dt = world.TickSeconds;
        _flier.Step(world, dt, Note);
        _carbines.Step(world, dt, Note, Say);
        CarbineGore(world);   // 0.17.38
        _carbines.CommandOnly(world, Note);
        Track(world, dt);
        _mounts.Fit(world, _planes.Moored, Note);   // 0.44.0: the carrier's guns
        _mounts.Step(world, dt, this, (from, target, gunner) => FireShell(world, new ShellCommand(from, target, null, false, true) { Tick = world.Tick }, gunner),
            (from, dir, target, gunner) => FireAlong(world, from, dir, target, gunner), Note,
            (gun, from, launch, target, gunner, byHand) => FireGun(world, gun, from, launch, target, gunner, byHand),
            (from, target, gunner) => FireMissile(world, new MissileCommand(from, target) { Tick = world.Tick }));
        StepMissiles(world, dt);
        _silos.Fit(_planes.Moored, world.Player.Faction, Note);   // 0.46.0: the carrier's missile hatch
        _silos.Step(dt, () => ++_nextShot, (at, radius, damage, what, fx) => Blast(world, at, radius, damage, what, -1, fx, VehicleScale, fx == 16 ? radius * 2.5f : radius * 1.5f), Fx, Note,
            at => NearestTown(world, at)!, (at, what) => _gas.Add(world, at, what, Note), (x, z) => GroundAt(world, x, z));
        _behemoths.StepRoam(world, dt, RoamOptions.Now(AirSettings.Now), Note, Fx);   // 2026-12-28
        _behemoths.Step(world, dt, Note, Fx,
            (at, radius, damage, what, fx) => Blast(world, at, radius, damage, what, -1, fx, VehicleScale, radius * fx switch { PZA.AirCombat.Meitou.Behemoths.SlamFx => PZA.AirCombat.Meitou.Behemoths.SlamReach, PZA.AirCombat.Meitou.Behemoths.PalmFx => PZA.AirCombat.Meitou.Behemoths.PalmReach, _ => 1.5f }),
            (from, launch, shooter) => Stobes(() => FireGun(world, PZA.AirCombat.Meitou.Behemoths.RocketFor(_behemoths.RocketScale), from, launch, null, shooter, true)),
            (from, target, label) => _silos.LaunchFrom(world, from, target, () => ++_nextShot, Fx, Note, label),
            (at, radius, damage, what) =>
            {
                _buildings.Blast(world, at, radius, damage, 2, what, Note, Fx);
                try { _town.Blast(world, at, radius, damage, 2, what, Note, Fx, Say, force: true); }
                catch (Exception e) { _town.Fault(e); }
            },
            (at, radius, strength, down) => StumbleWave(world, at, radius, strength, down),
            (from, launch, shooter) => Stobes(() => FireGun(world, GunSpec.Field, from, launch, null, shooter, true)),
            (from, dir, shooter) => Stobes(() => FireAlong(world, from, dir, null, shooter)),
            IsEnemy);
        _eye.Step(world, dt, Note, Fx,
            (at, radius, damage, what, fx) => Blast(world, at, radius, damage, what, -1, fx, VehicleScale, fx == 16 ? radius * 2.5f : radius * 1.5f, KillCause.Eye),
            (at, radius, damage, what) =>
            {
                _buildings.Blast(world, at, radius, damage, 2, what, Note, Fx);
                try { _town.Blast(world, at, radius, damage, 2, what, Note, Fx, Say, force: true); }
                catch (Exception e) { _town.Fault(e); }
            },
            (at, what) => _gas.Add(world, at, what, Note),
            (x, z) => GroundAt(world, x, z));
        _gas.Step(world, s => Wounding(world, s, KillCause.GasFire));   // 0.17.16
        _smokes.Step(dt, Fx);   // 0.17.42: guerilla smoke grenades
        foreach (var (from, to) in _behemoths.WpShots) _wp.Launch(from, new Vector3(to.X, GroundAt(world, to.X, to.Z) + PhosphorRule.BurstHeight, to.Z), Note, Fx);
        _behemoths.WpShots.Clear();
        _wp.Step(world, dt, Note, Fx, (x, z) => GroundAt(world, x, z), s => Wounding(world, s, KillCause.GasFire));   // 0.24.0
        _rail.Step(world, dt, Note, Fx,
            (at, radius, damage, what, fx) => Blast(world, at, radius, damage, what, -1, fx, VehicleScale, radius * 1.5f),
            (at, radius, strength, down) => StumbleWave(world, at, radius, strength, down));
        _skirmish.Step(world, _vehicleSystem, this, _mounts, Note);
        _fracture.Step(world, dt);
        _fires.Step(world, s => Wounding(world, s, KillCause.GasFire));   // 0.17.22
        _rad.Step(world, s => Wounding(world, s, KillCause.Radiation));   // 0.33.0
        _vehicles.Read(world);   // 0.30.0: who sits in a vehicle, for the published view (AirView.Riders)
        _copters.Step(_vehicles.Read(world), v => Mounts.CrewFaction(world, v), dt);   // 2026-12-25: the lead mark and the rear gun see them
        StepShells(world, dt);
        _planes.Told ??= (plane, at, down) => Mark(at, CharacterId.None, plane, down);   // the hit cue
        _planes.Step(world, dt, Note, (at, pilot, second, impact, velocity, mass, who) => PlaneDown(world, at, pilot, second, impact, velocity, mass, who),
            (Vector3 a, Vector3 b, float before, in AirRound round) => RoundStrikes(world, a, b, before, round),   // 2026-12-25
            (from, own, line, guns, faction, help) => GroundLook(world, from, own, line, guns, faction, help),
            DropBomb, () => OtherFlyers(_drones.Views(), _copters.Now));
        _drones.Step(world, dt, Note, (x, z) => GroundAt(world, x, z), (at, pilot) => Blast(world, at, 50f, 40f, "a drone's crash", -1, 6, VehicleScale, 0f),
            aim => Target(world, aim, out var tp, out var tv) ? (true, tp, tv) : (false, default, default),
            (eye, spot) => IsLaserOccluded(world, eye, spot));   // 0.17.14 + LaserBus PTRK/COAST/occlusion
        _drones.FillLasers(_lasers);
        _charges.Step(world, dt, (at, radius, damage, what, planter, big) =>
            Blast(world, at, radius, damage, what, world.Characters.TryResolveNext(planter, out int ps) ? ps : -1, big ? (byte)9 : (byte)6, Charges.VehicleScale, big ? radius * Charges.ShockReach : 0f), Note, IsEnemy, id => VehicleSpotOf(world, id));
        _buildings.Step(world, Note, Fx);
        // 0.14.2: a throw in the town damage turned off the whole air system (Meitou stops a system whose slow world throws): it now turns off
        // the town damage only
        try { _town.Step(world, Note, Fx); }
        catch (Exception e) { _town.Fault(e); }   // 0.11.0: town buildings too (proof of concept, the engine's private ruin call)   // 0.10.0: the buildings whose creak is over fall
        _planes.Settle(world, Note);
        StepCraterSettles(world);
        Log.Tick();
    }

    public void Act(World world, Partition partition, EffectBuffer effects)
    {
        if (!_on) return;
        _flier.Write(world, partition);
        _planes.Write(world, partition);
        _mounts.Write(world, partition);
        _behemoths.Write(world, partition);
        _rail.Write(world, partition);
    }

    /// <summary>The save (IModSaveData): the flak mounts, then the IEDs (0.3). Shots in flight and the test flier are transient.</summary>
    public void Write(Stream stream)
    {
        using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        _mounts.Write(w);
        _charges.Write(w);
        _buildings.Write(w);
        _town.Write(w);
        _silos.Write(w);   // 0.17.0
        w.Write(_on);      // 0.17.12: admin "air on|off" (a save without it reads as on)
        _craters.Write(w); // 0.17.30: persistent impact craters (a save without it reads as empty)
        _behemoths.Write(w); // 0.17.41: persistent Foundry Behemoths (a save without it reads as empty)
        _kills.Write(w);     // 0.30.0: the kill count (a save without it reads as none)
        _planes.Write(w);    // 2026-12-25: seats in the air (tagged; a save without it reads as none).
        _rad.Write(w);       // 0.33.0: contaminated places (tagged; after the aircraft, so every older save still reads)
        _mounts.WriteCrews(w);   // 0.46.3: who has which gun as a job (tagged)
        _behemoths.WriteRoam(w); // 2026-12-28: the roaming Behemoth (tagged)
        _skirmish.Write(w);      // 0.49.4: the battle's gun crews and vehicles (tagged; last)
    }

    public void Read(Stream stream)
    {
        using var r = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        if (_mounts.Read(r) is { } problem) Log.Line("save: mounts " + problem + " (what could be read is kept)");
        else if (_charges.Read(r) is { } p2) Log.Line("save: IEDs " + p2 + " (what could be read is kept)");
        else if (_buildings.Read(r) is { } p3) Log.Line("save: falling buildings " + p3 + " (what could be read is kept)");
        else if (_town.Read(r) is { } p4) Log.Line("save: town buildings " + p4 + " (what could be read is kept)");
        else if (_silos.Read(r) is { } p5) Log.Line("save: silos " + p5 + " (what could be read is kept)");
        else
        {
            try { _on = r.ReadBoolean(); }
            catch (EndOfStreamException) { _on = true; }   // saved before 0.17.12
            if (!_on) Log.Line("save: Foundry is switched off in this world (admin \"air on\" switches it back)");
            if (_craters.Read(r) is { } p6) Log.Line("save: craters " + p6 + " (what could be read is kept)");
            else if (_behemoths.Read(r) is { } p7) Log.Line("save: behemoths " + p7 + " (what could be read is kept)");
            else if (_kills.Read(r) is { } p8) Log.Line("save: kill count " + p8 + " (starts again)");
            else if (_planes.Read(r) is { } p9) Log.Line("save: aircraft " + p9 + " (ignored)");
            else if (_rad.Read(r) is { } p10) Log.Line("save: radiation " + p10 + " (what could be read is kept)");
            else if (_mounts.ReadCrews(r) is { } p11) Log.Line("save: gun crews " + p11 + " (what could be read is kept)");
            else if (_behemoths.ReadRoam(r) is { } p12) Log.Line("save: roaming behemoth " + p12 + " (he starts over)");
            else if (_skirmish.Read(r) is { } p13) Log.Line("save: battle " + p13 + " (its guns get no new crews)");
        }
    }

    // ---------------------------------------------------------------- admin ("air" console command, 0.17.12)

    /// <summary>Foundry is on in this world (admin "air on|off"; saved).</summary>
    bool _on = true;

    void RunAdmin(World world, AirAdmin a)
    {
        string who = NetRules.Who(world, a);
        string args = AdminCommand.Text(a.Args), result;
        switch (a.Args.Length > 0 ? a.Args[0] : "")
        {
            case "on":
                result = _on ? "already on" : "on: shots, guns, charges and launches work again";
                _on = true;
                break;
            case "killreset": _kills.Reset(); result = "the kill count starts again"; break;   // 0.30.0: the panel's KILLS page
            case "off":
            {
                int shots = Clear(false);
                _planes.Clear(world, Note);   // nobody is left held in the air
                result = (_on ? "off" : "already off") + $": new shots, guns, charges and launches refused; {shots} shot(s) in flight removed (guns, silos and charges stay)";
                _on = false;
                break;
            }
            case "clear":
            {
                int shots = Clear(false), charges = _charges.Clear(), drones = _drones.Clear() + _planes.Clear(world, Note), clouds = _gas.Clear() + _smokes.Clear() + _wp.Clear();
                _drones.FillLasers(_lasers);
                _fires.Clear();
                _craters.Clear();
                clouds += _rad.Clear();
                result = $"{shots} shot(s) in flight, {charges} charge(s), {drones} drone(s) and aircraft, and {clouds} poison cloud(s) and radiation zone(s) removed";
                break;
            }
            case "reset":
                if (a.Args.Length < 2 || a.Args[1] != "--yes")
                {
                    result = $"would remove {_missiles.Count + _shells.Count} shot(s) in flight and {_charges.Views().Length} charge(s), and forget the falling"
                           + " buildings and Foundry's town damage (guns and silos stay); run \"air reset --yes\"";
                    break;
                }
                {
                    int shots = Clear(true), charges = _charges.Clear(), town = _town.ClearDamage();
                    _buildings.Clear();
                    result = $"{shots} shot(s) and {charges} charge(s) removed, {town} town building(s)' damage forgotten (ruins stay ruins)";
                }
                break;
            case "reload":
                result = ApplySettings(quiet: false);
                break;
            default:
                result = "unknown subcommand";
                break;
        }
        Counters.Add("admin.ran");
        Log.Line($"admin: {who} ran \"air {args}\" -> {result}");
        string reply = $"air {args}: {result}";
        if (NetRules.Reply is { } r) r(world, a, reply); else world.Post(reply);
    }

    /// <summary>Removes the shots in flight (missiles, shells, ballistic missiles preparing or flying); <paramref name="all"/> also the
    /// tracks. How many.</summary>
    int Clear(bool all)
    {
        int n = _missiles.Count + _shells.Count + _silos.ClearFlying();
        _missiles.Clear();
        _shells.Clear();
        _byHand.Clear();
        _guided.Clear();
        if (all) _tracks.Clear();
        return n;
    }

    /// <summary>0.17.12: the three server settings from this machine's own Settings > Mods (AirSettings) into the world: big charges, buildings,
    /// town buildings, and the vests' dead-man switch. On a server no frame sends them; a joined player's frame never does. The answer.</summary>
    string ApplySettings(bool quiet)
    {
        var s = AirSettings.Now;
        bool big = !s.ClassicCharges, changed = false;
        if (_charges.Big != big) { _charges.Command(null!, new ChargeCommand("size", big ? 1 : 0) { Tick = 0 }, Note); changed = true; }
        if (_charges.DeadMan != s.VestDeadMan) { _charges.Command(null!, new ChargeCommand("deadman", s.VestDeadMan ? 1 : 0) { Tick = 0 }, Note); changed = true; }
        if (_buildings.On != s.BuildingDamage) { _buildings.On = s.BuildingDamage; changed = true; }
        if (_mounts.FlakGround != s.FlakGround) { _mounts.FlakGround = s.FlakGround; changed = true; }
        if (_town.On != s.TownDamage) { _town.On = s.TownDamage; changed = true; }
        bool ruins = s.Aftermath && s.AftermathRuins;
        if (_town.MissileRuins != ruins) { _town.MissileRuins = ruins; changed = true; }
        if (_rad.Days != RadiationZones.Wanted(s)) { _rad.Days = RadiationZones.Wanted(s); changed = true; }
        string line = $"charges {(big ? "big" : "classic")}, dead-man switch {(s.VestDeadMan ? "on" : "off")}, buildings {(_buildings.On ? "fall" : "stand")}, town buildings {(_town.On ? "fall" : "stand")}, missile ruins {(_town.MissileRuins ? "on" : "off")}, radiation {(_rad.On ? _rad.Days + " day(s)" : "off")}";
        if (changed) { Counters.Add("settings.server_applied"); if (quiet) Log.Line("settings (the server's own): " + line); }
        return (changed ? "re-read: " : "unchanged: ") + line;
    }

    /// <summary>0.17.3: the nearest town to <paramref name="at"/> and how far (for the missile's impact line); null without the towns.</summary>
    static string? NearestTown(World world, Vector3 at)
    {
        if (world.SystemOf<global::Meitou.Simulation.Aggro.AggroSystem>()?.Towns is not { } data) return null;
        string? best = null;
        float bd = float.MaxValue;
        foreach (var site in data.Sites)
        {
            float d = Vector3.Distance(new Vector3(site.Position.X, 0, site.Position.Z), new Vector3(at.X, 0, at.Z));
            if (d < bd) (bd, best) = (d, site.Town.Name);
        }
        return best is null ? null : $"nearest town {best}, {bd / 10:0} m away";
    }

    public object? Publish(World world)
    {
        var dots = new Dot[_missiles.Count + _shells.Count];
        int n = 0, etas = 0;
        bool bombs = false;
        // newest first within each list, so the Eta cap keeps the shots a follow would take
        for (int i = _missiles.Count - 1; i >= 0; i--)
        {
            var m = _missiles[i];
            bool mine = _byHand.Contains(m.Id);
            float eta = float.NaN;
            if (mine && etas++ < MaxEtas && Target(world, m.Target, out var aim, out var tv))
                eta = ShellCamCore.Closing(m.S.Position, m.S.Velocity, aim, tv, _missileSpec.Life - m.S.Age);
            dots[n++] = new Dot(m.Id, m.S.Position, m.S.Velocity, 1) { Player = mine, Eta = eta };
        }
        for (int i = _shells.Count - 1; i >= 0; i--)
        {
            var s = _shells[i];
            bool mine = _byHand.Contains(s.Id);
            var vel = s.S.Launch + AirMath.Gravity * s.S.Age;
            float eta = float.NaN;
            if (mine && etas++ < MaxEtas)
            {
                float limit = s.Spec.Life - s.S.Age;
                if (s.S.FuseAt > 0) limit = Math.Min(limit, s.S.FuseAt - s.S.Age);
                eta = ShellCamCore.Eta(s.S.Position, vel, AirMath.Gravity, limit, p => Ground(world, p));
            }
            if (s.Spec.Name == AirBombs.Bomb.Name)
            {
                // its arc never changes: worked out once. A wall in its way ends it sooner.
                if (!_bombLands.TryGetValue(s.Id, out float lands)) _bombLands[s.Id] = lands = AirBombs.Fall(s.S.From, s.S.Launch, world.Walkability.TerrainHeight)?.Time ?? float.NaN;
                bombs = true;
                if (float.IsNaN(eta)) eta = MathF.Max(0f, lands - s.S.Age);
            }
            dots[n++] = new Dot(s.Id, s.S.Position, vel, s.Spec.Name == GunSpec.Rocket.Shell.Name || s.Spec.Name == AirRockets.Rocket.Name ? (byte)1 : s.Spec.Name == AirBombs.Bomb.Name ? (byte)3 : s.Spec.Fuse > 0 ? (byte)0 : (byte)2) { Player = mine, Eta = eta, Round = Dot.RoundOf(s.Spec) };
        }
        if (!bombs && _bombLands.Count > 0) _bombLands.Clear();
        dots = [.. dots, .. _silos.Dots()];   // 0.17.0: ballistic missiles in flight
        var craterViews = _craters.Views(world);
        var buildProtectors = CollectBuildProtectors(world, craterViews);
        var view = new AirView(world.Tick, dots, [.. _fx], [.. _report], _flier.Describe(), _mounts.Views(world.Tick)) { Run = _run, Charges = _charges.Views(), BigCharges = _charges.Big, VestDeadMan = _charges.DeadMan, Silos = _silos.Views(), Behemoths = _behemoths.Views(), BehemothDebris = _behemoths.DebrisViews(), Eye = _eye.Snapshot(), Ballistics = _silos.Ballistics(), PlayerFaction = world.Player.Faction, Riders = [.. _vehicles.Now.SelectMany(v => v.Riders).Where(r => !r.IsNone)], BuildingDamage = _buildings.On, TownDamage = _town.On, FlakGround = _mounts.FlakGround, MissileRuins = _town.MissileRuins, Enabled = _on, StrikeWait = _planes.StrikeReady, Drones = _drones.Views(), Copters = [.. _copters.Now], Planes = _planes.Views(), Ships = _planes.Ships(), PlaneRounds = _planes.Rounds(), PlaneHits = _planes.Hits(), PlanePaths = _planes.Paths(), Gas = _gas.Views(world), Smokes = _smokes.Views(), Wp = _wp.Views(), RailSegs = _rail.SegViews(), RailNodes = _rail.NodeViews(), RailLoop = _rail.Loop, RailCars = _rail.CarViews(), FractureChunks = _fracture.Snapshot(), SwappedBuildings = _fracture.SwappedSnapshot(), Craters = craterViews, BuildProtectors = buildProtectors, Felt = [.. _felt], Said = [.. _said], Carbines = _carbines.Views(), Pistols = _carbines.PistolViews(world), TownHurt = _town.Hurt() };
        var lasers = new LaserChannelView[LaserRules.Channels];   // the picture's own copy: publishing never changes the simulation
        _drones.FillLasers(lasers);
        view = view with { Kills = _kills.View(), Radiation = _rad.Views(world), RadiationDays = _rad.Days, Lasers = lasers, Roam = _behemoths.RoamNow(world), Marks = [.. _marks], Alone = world.Settings.Server is null };
        FoundryApi.Latest = view;
        return view;
    }

    public void Hash(ref StateHasher h)
    {
        h.Add(unchecked((long)_kills.Sum()));
        _carbines.Hash(ref h);
        _silos.Hash(ref h);
        _behemoths.Hash(ref h);
        _eye.Hash(ref h);
        _drones.Hash(ref h);
        for (int i = 0; i < _lasers.Length; i++)
        {
            var l = _lasers[i];
            h.Add(l.Channel); h.Add(l.Active); h.Add(l.Occluded); h.Add((int)l.Mode); h.Add(l.SourceDrone);
            if (AirMath.Ok(l.Spot)) h.Add(l.Spot);
        }
        _planes.Hash(ref h);
        _copters.Hash(ref h);
        _gas.Hash(ref h);
        _smokes.Hash(ref h);
        _wp.Hash(ref h);
        _rail.Hash(ref h);
        _skirmish.Hash(ref h);
        _fracture.Hash(ref h);
        _fires.Hash(ref h);
        _rad.Hash(ref h);
        _craters.Hash(ref h);
        h.Add(_nextShot);
        h.Add(_on);
        h.Add(_missiles.Count);
        foreach (var (id, t, sh, s) in _missiles)
        {
            h.Add(id); h.Add(t.Key); h.Add(sh); h.Add(s.Position); h.Add(s.Velocity); h.Add(s.Age); h.Add(s.Locked);
        }
        h.Add(_shells.Count);
        foreach (var (id, t, sh, s, _) in _shells)
        {
            h.Add(id); h.Add(t?.Key ?? 0); h.Add(sh); h.Add(s.From); h.Add(s.Launch); h.Add(s.Age); h.Add(s.FuseAt);
        }
        h.Add(_tracks.Count);
        foreach (var (key, tr) in _tracks)
        {
            h.Add(key); h.Add(tr.At); h.Add(tr.Vel); h.Add(tr.Acc);
        }
        _flier.Hash(ref h);
        _mounts.Hash(ref h);
        _charges.Hash(ref h);
        _buildings.Hash(ref h);
        _town.Hash(ref h);
        h.Add(_birds.Count);
        foreach (var (id, b) in _birds)
        {
            h.Add(id); h.Add(b.At); h.Add(b.Vel); h.Add(b.Tick);
        }
    }

    #endregion

    #region Targets

    /// <summary>0.9.7: where a framework vehicle is for a charge rigged in it (its roof over its origin), or null.</summary>
    (Vector3 At, Quaternion Turn, float Roof, bool Wrecked)? VehicleSpotOf(World world, int id)
    {
        foreach (var v in _vehicles.Read(world))
        {
            if (v.Id != id) continue;
            float roof = 0f;
            foreach (var b in v.Boxes) roof = MathF.Max(roof, b.Centre.Y + b.Half.Y);
            return (v.Position, v.Rotation, roof, v.Destroyed);
        }
        return null;
    }

    /// <summary>What flies and is no aircraft of ours: the drones (not one lying down) and the helicopters.</summary>
    public static IEnumerable<(Vector3 At, Vector3 Vel, int Faction)> OtherFlyers(IEnumerable<DroneView> drones, IEnumerable<FlyerView> copters) =>
        drones.Where(d => d.State != 3).Select(d => (d.At, d.Velocity, d.Faction)).Concat(copters.Select(f => (f.At, f.Velocity, f.Faction)));

    /// <summary>The framework's vehicles this tick (empty without it).</summary>
    public IReadOnlyList<VehicleTarget> Vehicles(World world) => _vehicles.Read(world);

    /// <summary>0.17.14: the drones in the air (id, place, faction), for the flak mounts.</summary>
    public IEnumerable<(int Id, Vector3 At, int Faction)> DronesFlying() => _drones.Flying();
    /// <summary>2026-12-25: the aircraft in the air (id, place, faction), and whether a character sits in one.</summary>
    public IEnumerable<(int Id, Vector3 At, int Faction)> PlanesFlying() => _planes.Flying();
    public bool InPlane(CharacterId id) => _planes.Pilots(id);
    /// <summary>0.17.27: in-flight ballistic missiles (id, pos, vel, target, faction), for flak and SAM interception.</summary>
    public IEnumerable<(int Id, Vector3 At, Vector3 Vel, Vector3 Target, int Faction)> BallisticsFlying() => _silos.Flying();
    /// <summary>0.17.41: live Foundry Behemoths (id, torso aim point, faction, airborne) for NPC artillery &amp; flak batteries.</summary>
    public IEnumerable<(int Id, Vector3 Aim, int Faction, bool Airborne, bool Assaulting)> BehemothTargets() => _behemoths.Targets();

    /// <summary>The aim point (a character's chest, a floor's deck + Chest), its measured velocity, and whether it is a live target.</summary>
    public bool Target(World world, AimAt aim, out Vector3 at, out Vector3 vel) => Target(world, aim, out at, out vel, out _);

    /// <summary>As above, with the measured acceleration (C10's lead; the flier's own path acceleration, exact).</summary>
    public bool Target(World world, AimAt aim, out Vector3 at, out Vector3 vel, out Vector3 acc)
    {
        (at, vel, acc) = (default, default, default);
        if (aim.IsLaser)
        {
            int idx = LaserRules.ClampChannel(aim.LaserChannel) - 1;
            if (idx >= 0 && idx < _lasers.Length)
            {
                var ch = _lasers[idx];
                if (ch.Active && !ch.Occluded && AirMath.Ok(ch.Spot))
                {
                    at = ch.Spot;
                    vel = AirMath.Ok(ch.Velocity) ? ch.Velocity : Vector3.Zero;
                    if (_tracks.TryGetValue(aim.Key, out var ltr)) acc = ltr.Acc;
                    return true;
                }
            }
            return false;
        }
        if (!Where(world, aim, out at, out bool alive)) return false;
        if (_tracks.TryGetValue(aim.Key, out var tr)) (vel, acc) = (tr.Vel, tr.Acc);
        if (!aim.IsCarrier && _flier.Is(aim.Character)) (vel, acc) = (_flier.Velocity, _flier.Acceleration);
        return alive;
    }

    /// <summary>Where the aim point is now; false when the target is gone (alive: not down / dead).</summary>
    bool Where(World world, AimAt aim, out Vector3 at, out bool alive)
    {
        (at, alive) = (default, false);
        // 0.17.14: the drone's targets
        if (aim.IsDrone) { alive = _drones.Where(aim.Drone, out at, out _); return alive; }
        if (aim.IsPlane) { alive = _planes.Where(aim.Plane, out at); return alive; }
        if (aim.IsMark) { alive = _drones.MarkOf(aim.MarkOfDrone, world.Tick, world.TickSeconds, out at); return alive; }
        if (aim.IsLaser)
        {
            int idx = LaserRules.ClampChannel(aim.LaserChannel) - 1;
            if (idx >= 0 && idx < _lasers.Length)
            {
                var ch = _lasers[idx];
                if (ch.Active && !ch.Occluded && AirMath.Ok(ch.Spot)) { at = ch.Spot; alive = true; return true; }
            }
            return false;
        }
        if (aim.IsBallistic) { alive = _silos.Where(aim.Ballistic, out at, out _); return alive; }
        if (aim.IsBehemoth) { alive = _behemoths.TryAim(aim.Behemoth, out at); return alive; }
        if (aim.IsPoint) { at = aim.Point; alive = AirMath.Ok(at); return alive; }
        if (aim.IsBird)
        {
            if (!_birds.TryGetValue(aim.Bird, out var b) || world.Tick - b.Tick > BirdStale) return false;
            at = b.At + b.Vel * ((world.Tick - b.Tick) * world.TickSeconds);   // carried on from the host's copy
            alive = AirMath.Ok(at);
            return alive;
        }
        if (aim.IsVehicle)
        {
            if (_vehicles.Find(world, aim.Vehicle) is not { } v) return false;
            (at, alive) = (v.Aim, !v.Destroyed);
            return AirMath.Ok(at);
        }
        if (aim.IsCarrier)
        {
            foreach (var f in world.CarrierSpaces.Floors)
                if (f.Carrier == aim.Carrier)
                {
                    (at, alive) = (f.Position + new Vector3(0, Chest, 0), true);
                    return AirMath.Ok(at);
                }
            return false;
        }
        var table = world.Characters;
        if (!table.TryResolveNext(aim.Character, out int slot) || table.Cold(slot) is not { } cold) return false;
        at = table.Next[slot].Position + new Vector3(0, Chest, 0);
        alive = cold.Medical is { Dead: false, Incapacitated: false };
        return true;
    }

    /// <summary>Every target of something in flight gets its velocity measured from this tick's place.</summary>
    void Track(World world, float dt)
    {
        var want = new Dictionary<long, AimAt>();
        foreach (var m in _missiles) want[m.Target.Key] = m.Target;
        foreach (var s in _shells) if (s.Target is { } t) want[t.Key] = t;
        if (_flier.Active) want[AimAt.Of(_flier.Id).Key] = AimAt.Of(_flier.Id);
        foreach (var t in _mounts.Targets()) want[t.Key] = t;   // the guns' own targets: a gun leads a running bandit (headless run 3 2026-12-04)
        foreach (var t in _drones.TrackTargets()) want[t.Key] = t;   // a pod's lock: without a velocity it neither leads nor coasts
        foreach (var key in _tracks.Keys.ToList()) if (!want.ContainsKey(key)) _tracks.Remove(key);
        foreach (var (key, aim) in want)
        {
            if (!Where(world, aim, out var at, out _)) continue;
            Vector3 vel = Vector3.Zero, acc = Vector3.Zero;
            if (_tracks.TryGetValue(key, out var old) && dt > 0)
            {
                vel = (at - old.At) / dt;
                if (!AirMath.Ok(vel) || vel.Length() > MaxTrackSpeed)
                {
                    vel = Vector3.Zero;
                    Counters.Add("track.reset");
                }
                else
                {
                    // the acceleration from the velocity's change, smoothed and capped (a measured tick-to-tick difference is noisy)
                    var raw = (vel - old.Vel) / dt;
                    if (raw.Length() > MaxTrackAccel) raw *= MaxTrackAccel / raw.Length();
                    acc = AirMath.Ok(raw) ? Vector3.Lerp(old.Acc, raw, AccelBlend) : old.Acc;
                }
            }
            _tracks[key] = (at, vel, acc);
        }
    }

    /// <summary>The host's bird copy replaces the last one (capped, bad numbers dropped); a bird the copy no longer holds is no target.</summary>
    void TakeBirds(World world, BirdsCommand c)
    {
        _birds.Clear();
        int n = Math.Min(MaxBirds, Math.Min(c.Ids.Length, Math.Min(c.Positions.Length, c.Velocities.Length)));
        for (int i = 0; i < n; i++)
            if (c.Ids[i] != 0 && AirMath.Ok(c.Positions[i]) && AirMath.Ok(c.Velocities[i])) _birds[c.Ids[i]] = (c.Positions[i], c.Velocities[i], world.Tick);
        Counters.Add("birds.copies");
    }

    /// <summary>The birds now (id, place carried on from the copy), for the mounts' last-choice targets.</summary>
    public IEnumerable<(long Id, Vector3 At)> Birds(World world)
    {
        foreach (var (id, _) in _birds)
            if (Where(world, AimAt.OfBird(id), out var at, out _)) yield return (id, at);
    }

    /// <summary>The first living player character (the default launcher and shooter); -1 when none.</summary>
    public static int Leader(World world)
    {
        var table = world.Characters;
        for (int s = 0; s < table.HighWater; s++)
            if (table.Next[s].Alive && table.Cold(s) is { IsPlayer: true, Medical: { Dead: false } }) return s;
        return -1;
    }

    /// <summary>The launch point and shooter: the command's point (no shooter), or 2 m over the leader (the leader shoots).</summary>
    static (Vector3? From, int Shooter) Launcher(World world, Vector3? from)
    {
        if (from is { } f) return (AirMath.Ok(f) ? f : null, -1);
        int s = Leader(world);
        return s < 0 ? (null, -1) : (world.Characters.Next[s].Position + new Vector3(0, 20, 0), s);
    }

    #endregion

    #region Missiles

    /// <summary>0.17.14 + LaserBus: a drone's guided missile with selectable loadout (Hellfire/Thermobaric/DAGR) and attack profile (TopAttack/Direct).</summary>
    int FireGuided(World world, Vector3 from, Vector3 toward, AimAt aim, int pilot, DroneLoadout loadout = DroneLoadout.Hellfire, AttackProfile profile = AttackProfile.TopAttack)
    {
        if (_missiles.Count >= MaxMissiles || !AirMath.Ok(from)) { Counters.Add("missile.refused.cap"); return 0; }
        var (_, _, _, _, spec) = LaserRules.SpecOf(loadout);
        bool top = profile == AttackProfile.TopAttack;
        var s = Missile.Launch(spec, from, AirMath.Ok(toward) ? toward : from - Vector3.UnitY, topAttack: top, groundBelowLauncher: GroundAt(world, from.X, from.Z));
        int id = ++_nextShot;
        _missiles.Add((id, aim, pilot, s));
        _guided[id] = (loadout, profile);
        if (pilot >= 0 && world.Characters.Cold(pilot) is { IsPlayer: true }) _byHand.Add(id);
        Fx(from, 3);
        Counters.Add("missile.guided_launched");
        Note($"missile {id} ({LaserRules.LoadoutTag(loadout)} {LaserRules.ProfileTag(profile)}) launched at {aim}: from {V(from)}");
        return id;
    }

    /// <summary>True if terrain ridge, building wall, or dense white tactical smoke blocks laser LOS from <paramref name="eye"/> to <paramref name="spot"/>.</summary>
    bool IsLaserOccluded(World world, Vector3 eye, Vector3 spot)
    {
        if (!AirMath.Ok(eye) || !AirMath.Ok(spot)) return true;
        var smokes = _smokes.Views();
        for (int i = 0; i < smokes.Length; i++)
        {
            var sm = smokes[i];
            if (LaserRules.BlockedBySmoke(eye, spot, sm.At, sm.Radius, sm.Strength, sm.Color)) return true;
        }
        var d = spot - eye;
        float dist = d.Length();
        if (!(dist > 10f)) return false;
        if (Walls.Hit(world, eye, d) is >= 0f and < 0.96f) return true;
        if (dist > 80f && GunAim.SightPoint(eye, d / dist, dist - 35f, world.Walkability.GroundHeight) is { } hit && Vector3.Distance(eye, hit) < dist - 35f)
            return true;
        return false;
    }

    /// <summary>Best PTRK entity lock near <paramref name="spot"/> within <paramref name="reach"/>: prioritizes Vehicles, Behemoths, Planes, then Characters.</summary>
    (AimAt Target, string Label)? NearestLockTarget(World world, Vector3 spot, int ownFaction, float reach)
    {
        if (!AirMath.Ok(spot)) return null;
        (AimAt Target, string Label)? best = null;
        float bestScore = float.MaxValue;

        foreach (var v in _vehicles.Read(world))
        {
            if (v.Destroyed || !AirMath.Ok(v.Aim)) continue;
            float d = Vector3.Distance(v.Aim, spot);
            if (d > reach) continue;
            float score = d * 0.65f;
            if (score < bestScore) (best, bestScore) = ((AimAt.OfVehicle(v.Id), $"VEH-{v.Id}"), score);
        }
        foreach (var bh in _behemoths.Targets())
        {
            float d = Vector3.Distance(bh.Aim, spot);
            if (d > reach * 1.4f) continue;
            float score = d * 0.55f + (bh.Faction == ownFaction ? 80f : 0f);
            if (score < bestScore) (best, bestScore) = ((AimAt.OfBehemoth(bh.Id), $"BEHEMOTH-{bh.Id}"), score);
        }
        foreach (var pl in _planes.Flying())
        {
            float d = Vector3.Distance(pl.At, spot);
            if (d > reach * 1.25f) continue;
            float score = d * 0.7f + (pl.Faction == ownFaction ? 80f : 0f);
            if (score < bestScore) (best, bestScore) = ((AimAt.OfPlane(pl.Id), $"AIR-{pl.Id}"), score);
        }
        var table = world.Characters;
        for (int s = 0; s < table.HighWater; s++)
        {
            if (!table.Next[s].Alive || table.Cold(s) is not { Medical.Dead: false } cold) continue;
            float d = Vector3.Distance(table.Next[s].Position, spot);
            if (d > reach) continue;
            float score = d + (cold.Faction == ownFaction ? 90f : 0f);
            if (score < bestScore) (best, bestScore) = ((AimAt.Of(table.IdOf(s)), string.IsNullOrWhiteSpace(cold.Name) ? $"TGT-{s}" : cold.Name.ToUpperInvariant()), score);
        }
        return best;
    }

    /// <summary>0.17.14: how far the drone's crosshair reaches (u) and how near the mark a character must stand for a lock (u).</summary>
    const float DroneSight = 9000f, DroneLockReach = 80f;

    /// <summary>0.17.14: the living character standing nearest <paramref name="p"/> within <paramref name="reach"/> (a lock-on), or null.</summary>
    static CharacterId? NearestCharacter(World world, Vector3 p, float reach)
    {
        var table = world.Characters;
        CharacterId? best = null;
        float bd = reach;
        for (int s = 0; s < table.HighWater; s++)
        {
            if (!table.Next[s].Alive || table.Cold(s) is not { Medical.Dead: false }) continue;
            float d = Vector3.Distance(table.Next[s].Position, p);
            if (d < bd) (best, bd) = (table.IdOf(s), d);
        }
        return best;
    }

    void FireMissile(World world, MissileCommand c)
    {
        var (from, shooter) = Launcher(world, c.From);
        string? why = _missiles.Count >= MaxMissiles ? "cap" : from is null ? "launcher" : !Target(world, c.Target, out _, out _) ? "target" : null;
        if (why is not null)
        {
            Counters.Add("missile.refused." + why);
            Note($"missile refused: {why} ({c.Target})");
            return;
        }
        Target(world, c.Target, out var aim, out _);
        var s = Missile.Launch(_missileSpec, from!.Value, aim);
        int id = ++_nextShot;
        _missiles.Add((id, c.Target, shooter, s));
        if (c.From is null && shooter >= 0) _byHand.Add(id);   // the leader's own (the console's) shot
        Fx(from.Value, 3);
        Counters.Add("missile.launched");
        Note($"missile {id} launched at {c.Target}: from {V(from.Value)}, target {V(aim)}, range {(aim - from.Value).Length() / 10:0} m");
    }

    void StepMissiles(World world, float dt)
    {
        for (int i = _missiles.Count - 1; i >= 0; i--)
        {
            var (id, target, shooter, s) = _missiles[i];
            bool isGuided = _guided.TryGetValue(id, out var ginfo);
            var (_, _, vehMult, shockMult, gspec) = isGuided ? LaserRules.SpecOf(ginfo.Loadout) : (0, AttackProfile.Direct, 1f, 0f, _missileSpec);
            var spec = isGuided ? gspec : _missileSpec;
            bool live = Target(world, target, out var aim, out var vel, out var acc);
            var (a0, age0) = (s.Position, s.Age);
            var (what, miss, _) = Missile.Step(ref s, spec, live ? aim : null, vel, dt, targetAcc: acc, topAttack: isGuided && ginfo.Profile == AttackProfile.TopAttack);
            if (Struck(world, a0, s.Position, age0, s.Age, target, spec.Fuse, $"missile {id}") is { } struck)
                (what, s.Position, miss) = (Outcome.Fused, struck.At, struck.Miss);
            if (what == Outcome.Flying && Ground(world, s.Position)) what = Outcome.Ground;
            if (world.Tick % 15 == 0 && what == Outcome.Flying)
                Log.Line($"missile {id} t={s.Age:0.00}s at {V(s.Position)} speed {s.Velocity.Length() / 10:0.0} m/s, {(s.Locked ? "LOCKED" : "no lock")}, "
                         + $"range {(live ? ((aim - s.Position).Length() / 10).ToString("0.0") : "-")} m, peak turn {s.PeakTurn:0.00} rad/s");
            if (s.Locked) Counters.Add("missile.locked_ticks");
            if (what == Outcome.Flying)
            {
                _missiles[i] = (id, target, shooter, s);
                continue;
            }
            _missiles.RemoveAt(i);
            _byHand.Remove(id);
            _guided.Remove(id);
            Counters.Add("missile." + what.ToString().ToLowerInvariant());
            Note($"missile {id} {what} at t={s.Age:0.00}s, {V(s.Position)}{(what == Outcome.Fused ? $", miss {miss / 10:0.00} m (fuse {spec.Fuse / 10:0.0} m)" : "")}, "
                 + $"closest seen {s.ClosestSeen / 10:0.0} m, peak turn {s.PeakTurn:0.00} rad/s");
            if (what is Outcome.Fused or Outcome.Ground)
                Blast(world, s.Position, spec.BlastRadius, spec.Damage, $"missile {id}{(isGuided ? $" ({LaserRules.LoadoutTag(ginfo.Loadout)})" : "")}", shooter,
                    isGuided ? (byte)6 : (byte)1, isGuided ? VehicleScale * vehMult : VehicleScale, isGuided && shockMult > 0f ? spec.BlastRadius * shockMult : 0f);
        }
    }

    #endregion

    #region Shells

    void FireShell(World world, ShellCommand c, int gunner = -1)
    {
        var (from, shooter) = Launcher(world, c.From);
        if (gunner >= 0) shooter = gunner;
        var spec = c.Flak ? ShellSpec.Flak : ShellSpec.Catapult;
        Vector3 d = default, v = Vector3.Zero, acc = Vector3.Zero;
        string? why = _shells.Count >= MaxShells ? "cap" : from is null ? "launcher" : null;
        if (why is null)
        {
            if (c.Target is { } t && Target(world, t, out var aim, out var vel, out var tacc)) (d, v, acc) = (aim - from!.Value, vel, c.Flak ? tacc : Vector3.Zero);
            else if (c.Point is { } p)
            {
                // a point given without a height (the console's catapult) lands on the ground there
                if (float.IsNaN(p.Y)) p.Y = world.Walkability.GroundHeight(p.X, p.Z, from!.Value.Y + 500f);
                if (AirMath.Ok(p)) d = p - from!.Value;
                else why = "no_ground";
            }
            else why = "target";
        }
        if (why is not null)
        {
            Counters.Add("shell.refused." + why);
            Note($"shell refused: {why}");
            return;
        }
        int id = ++_nextShot;
        // the scatter's key: seed, shot number AND tick (headless 2026-12-04: with seed and number alone every new game's third shot drew the
        // same 3.2-sigma scatter, so the stone landed 8.5 m off in both runs)
        ulong key = Shell.Mix((ulong)world.Seed ^ ((ulong)id << 20) ^ ((ulong)world.Tick << 40));
        if (Shell.Aim(spec, from!.Value, d, v, c.Lob, key, timed: c.Flak, acc: acc) is not { } s)
        {
            Counters.Add("shell.refused.reach");
            Note($"shell {id} out of reach: {d.Length() / 10:0} m at {spec.Speed / 10:0} m/s");
            return;
        }
        _shells.Add((id, c.Target, shooter, s, spec));
        if (gunner < 0 && c.From is null && shooter >= 0) _byHand.Add(id);   // the leader's own (the console's) shot; a mount's own fire is not
        Fx(from.Value, c.Flak ? (byte)5 : (byte)4);
        Counters.Add(c.Flak ? "flak.fired" : "stone.fired");
        Note($"{(c.Flak ? "flak" : "stone")} {id} fired {(c.Lob ? "lobbed" : "flat")}: aim point {V(from.Value + d)}, {d.Length() / 10:0} m, lead accel {acc.Length() / 10:0.0} m/s2, fuse {(s.FuseAt > 0 ? s.FuseAt.ToString("0.00") + " s" : "impact")}, "
             + $"elevation {MathF.Asin(Math.Clamp(s.Launch.Y / s.Launch.Length(), -1, 1)) * 180 / MathF.PI:0.0} deg");
    }

    /// <summary>
    /// A player's shot (a held mount's Fire): a flak shell straight along <paramref name="dir"/> (then scattered as any shell), its timer set to
    /// when it passes closest to <paramref name="target"/> (the flyer nearest the aim line) or MaxManualFuse s with none, its proximity fuse on
    /// that target.
    /// </summary>
    void FireAlong(World world, Vector3 from, Vector3 dir, AimAt? target, int shooter)
    {
        var spec = ShellSpec.Flak;
        if (_shells.Count >= MaxShells || !AirMath.Ok(from) || !AirMath.Ok(dir) || dir.LengthSquared() < 1e-6f)
        {
            Counters.Add("shell.refused.aimed");
            return;
        }
        int id = ++_nextShot;
        ulong key = Shell.Mix((ulong)world.Seed ^ ((ulong)id << 20) ^ ((ulong)world.Tick << 40));
        var u = Shell.Scatter(Vector3.Normalize(dir) * spec.Speed, spec.Spread, key);
        float fuse = MaxManualFuse;
        if (target is { } t && Target(world, t, out var at, out var vel))
        {
            // the time of closest approach of the shell's straight line to the target's (C4 over the shell's life), gravity left out
            var (_, share) = AirMath.Closest(from - at, (u - vel) * MaxManualFuse);
            fuse = Math.Clamp(share * MaxManualFuse, 0.2f, MaxManualFuse);
        }
        _shells.Add((id, target, shooter, new ShellState { From = from, Launch = u, FuseAt = fuse }, spec));
        _byHand.Add(id);   // a held mount's Fire: always the player's
        Fx(from, 5);
        Counters.Add("flak.fired_by_hand");
        Note($"flak {id} fired by hand along {V(dir * 100)}, fuse {fuse:0.00} s, target {target?.ToString() ?? "none"}");
    }

    /// <summary>A hand-fired shell with no target bursts after this many seconds.</summary>
    public const float MaxManualFuse = 2.5f;

    void StepShells(World world, float dt)
    {
        for (int i = _shells.Count - 1; i >= 0; i--)
        {
            var (id, target, shooter, s, spec) = _shells[i];
            Vector3? tp = null;
            var tv = Vector3.Zero;
            if (target is { } t && Target(world, t, out var aim, out var vel)) (tp, tv) = (aim, vel);
            var (a0, age0) = (s.Position, s.Age);
            var (what, miss, _) = Shell.Step(ref s, spec, tp, tv, dt);
            if (what != Outcome.Spent && Struck(world, a0, s.Position, age0, s.Age, target, spec.Fuse, $"{spec.Name} {id}") is { } struck)
            {
                // put the shell's clock back to the strike (its place is From + Launch t + g t^2 / 2)
                s.Age = age0 + (s.Age - age0) * struck.U;
                (what, miss) = (Outcome.Fused, struck.Miss);
            }
            // 0.7.1: a flak shell passing a bird bursts there (G3); the burst knocks it down (AirFrame, BirdLink.Hit)
            if (what == Outcome.Flying && spec.Name == ShellSpec.Flak.Name && s.Age >= ArmAge)
                foreach (var (bid, bird) in Birds(world))
                {
                    float u = Gunnery.BirdPass(a0, s.Position, bird);
                    if (u < 0) continue;
                    s.Age = age0 + (s.Age - age0) * u;
                    (what, miss) = (Outcome.Fused, Vector3.Distance(s.Position, bird));
                    Counters.Add("birds.fused");
                    Note($"{spec.Name} {id} burst by bird {bid}");
                    break;
                }
            if (what == Outcome.Flying && Ground(world, s.Position)) what = Outcome.Ground;
            // 2026-12-26: an aircraft's rocket bursts on another aircraft it runs into
            if (what is Outcome.Flying or Outcome.Ground && spec.Name == AirRockets.Rocket.Name && s.Age >= ArmAge && _planes.Meets(a0, s.Position, dt, shooter) is >= 0f and var pu)
            {
                s.Age = age0 + (s.Age - age0) * pu;
                (what, miss) = (Outcome.Fused, 0f);
                Counters.Add("plane.rocket_struck");
            }
            // 0.14.1: a shell strikes the first wall on its way (it passed through buildings and burst on the ground behind them); bursts there
            if (what is Outcome.Flying or Outcome.Ground && s.Age >= ArmAge && Walls.Hit(world, a0, s.Position - a0) is >= 0f and var wu)
            {
                s.Age = age0 + (s.Age - age0) * wu;
                what = Outcome.Ground;
                Counters.Add("shell.wall");
            }
            if (what == Outcome.Flying)
            {
                _shells[i] = (id, target, shooter, s, spec);
                continue;
            }
            _shells.RemoveAt(i);
            bool mine = _byHand.Remove(id);
            bool stobes = _stobeShots.Remove(id);
            string kind = spec.Name;
            Counters.Add(kind + "." + what.ToString().ToLowerInvariant());
            Note($"{kind} {id} {what} at t={s.Age:0.00}s, {V(s.Position)}{(what == Outcome.Fused ? $", miss {miss / 10:0.00} m" : "")}"
                 + (tp is { } at ? $", target {(at - s.Position).Length() / 10:0.0} m away" : ""));
            (_handHurt, _handDown) = (mine ? 0 : -1, 0);
            var stood = mine ? _behemoths.Standing() : default;
            if (what != Outcome.Spent) Blast(world, s.Position, spec.BlastRadius, spec.Damage, $"{kind} {id}", shooter,
                what == Outcome.Ground ? spec.GroundFx : spec.BurstFx,
                kind == "rpg" ? VehicleScale * 2.2f : VehicleScale,
                kind == "rpg" ? spec.BlastRadius * 2.2f : spec.Name == AirBombs.Bomb.Name ? spec.BlastRadius * AirBombs.Wave : 0f, stobes ? KillCause.Stobe : null);
            if (mine && _behemoths.Standing() is var left && left.Health < stood.Health) { _handHurt++; if (left.Count < stood.Count) _handDown++; }
            if (mine && _handHurt > 0) Mark(s.Position, shooter >= 0 ? world.Characters.IdOf(shooter) : CharacterId.None, 0, _handDown > 0);
            _handHurt = -1;
        }
    }

    /// <summary>2026-12-25: a bomb (since 2026-12-26 a rocket too) from an aircraft: a shell with the craft's velocity (StepShells: walls, vehicles, the ground), in the pilot's name.</summary>
    void DropBomb(Vector3 from, Vector3 vel, int shooter, float since, ShellSpec spec)
    {
        if (_shells.Count >= MaxShells || !AirMath.Ok(from) || !AirMath.Ok(vel)) { Counters.Add("bomb.refused"); return; }
        _shells.Add((++_nextShot, null, shooter, new ShellState { From = from, Launch = vel, Age = since }, spec));
        if (spec.Speed > 0) Fx(from, spec.FiredFx);   // a motor
    }

    static readonly ShellSpec RpgShell = GunSpec.Rocket.Shell with { Name = "rpg", Speed = 860f, BlastRadius = 60f, Damage = 140f, Life = 4.5f };

    /// <summary>0.17.42: shoulder-fired guerilla Scrap RPG with backblast and anti-armor vehicle punch (2.2x VehicleScale + ShoveVehicle.At).</summary>
    void FireRpg(World world, RpgCommand c)
    {
        if (_shells.Count >= MaxShells) { Counters.Add("rpg.refused"); return; }
        var who = c.Shooter;
        int slot = -1;
        if (!who.IsNone && world.Characters.TryResolveNext(who, out int rs) && world.Characters.Next[rs].Alive)
            slot = rs;
        else
        {
            for (int s = 0; s < world.Characters.HighWater; s++)
            {
                if (!world.Characters.Next[s].Alive) continue;
                var cold = world.Characters.Cold(s);
                if (cold is { Medical: { Dead: false, Incapacitated: false } } && cold.Faction == world.Player.Faction)
                {
                    slot = s;
                    break;
                }
            }
        }
        if (slot < 0) { Note("rpg refused: no shooter"); return; }
        var pos = world.Characters.Next[slot].Position;
        var target = c.At;
        if (!AirMath.Ok(pos) || !AirMath.Ok(new Vector3(target.X, 0f, target.Z))) { Note("rpg refused: bad coordinates"); return; }
        if (float.IsNaN(target.Y)) target.Y = GroundAt(world, target.X, target.Z) + 12f;

        var shoulder = pos + new Vector3(0f, 14f, 0f);
        var flat = new Vector3(target.X - shoulder.X, 0f, target.Z - shoulder.Z);
        if (flat.LengthSquared() < 1f) flat = new Vector3(MathF.Sin(world.Characters.Next[slot].Yaw), 0f, MathF.Cos(world.Characters.Next[slot].Yaw));
        world.Characters.Next[slot].Yaw = MathF.Atan2(flat.X, flat.Z);

        var delta = target - shoulder;
        float tFlight = Math.Clamp(delta.Length() / RpgShell.Speed, 0.05f, 3.5f);
        var comp = target + new Vector3(0f, -0.5f * AirMath.Gravity.Y * tFlight * tFlight, 0f);
        var dir = Vector3.Normalize(comp - shoulder);
        var muzzle = shoulder + dir * 12f;

        int id = ++_nextShot;
        _shells.Add((id, null, slot, new ShellState { From = muzzle, Launch = dir * RpgShell.Speed, FuseAt = 0f }, RpgShell));
        _byHand.Add(id);
        Fx(muzzle, 5);
        // Backblast cone behind the shooter!
        var backAt = pos - Vector3.Normalize(flat) * 24f;
        Fx(shoulder - dir * 14f, 5);
        StumbleWave(world, backAt, 52f, 0.75f, true);
        Counters.Add("rpg.fired");
        Note($"scrap RPG {id} fired from c:{slot} toward {V(target)}");
    }

    /// <summary>
    /// An artillery piece's shot (Mounts.Ground): a shell of the gun's spec from the muzzle at the laid launch velocity, scattered as any shell;
    /// impact fused (the field gun's also on a body within its fuse); in the gunner's name.
    /// </summary>
    void FireGun(World world, GunSpec gun, Vector3 from, Vector3 launch, AimAt? target, int gunner, bool byHand = false)
    {
        var spec = gun.Shell;
        if (_shells.Count >= MaxShells || !AirMath.Ok(from) || !AirMath.Ok(launch))
        {
            Counters.Add("gun.refused");
            return;
        }
        int id = ++_nextShot;
        ulong key = Shell.Mix((ulong)world.Seed ^ ((ulong)id << 20) ^ ((ulong)world.Tick << 40));
        var s = new ShellState { From = from, Launch = Shell.Scatter(launch, spec.Spread, key), FuseAt = 0f };
        _shells.Add((id, target, gunner, s, spec));
        if (byHand) _byHand.Add(id);   // aimed by the player's hand, or at a spot the player chose
        Fx(from, spec.FiredFx);
        Counters.Add(spec.Name.Replace(' ', '_') + ".fired");
        Note($"{spec.Name} {id} fired at {MathF.Asin(Math.Clamp(launch.Y / launch.Length(), -1, 1)) * 180 / MathF.PI:0.0} deg{(target is { } t ? " at " + t : " at a spot or by hand")}");
    }

    /// <summary>Whether <paramref name="theirs"/> is an enemy of <paramref name="mine"/> (the game's own rule: hostile both ways, no coexistence).</summary>
    public bool IsEnemy(int mine, int theirs) => global::Meitou.Simulation.Aggro.AggroSystem.IsEnemy(_data.Relations, mine, theirs);

    #endregion

    #region Blast

    /// <summary>A shot of Stobe's own: its number is kept, so what it kills is his (0.30.0).</summary>
    void Stobes(Action fire)
    {
        int before = _nextShot;
        fire();
        if (_nextShot > before) _stobeShots.Add(_nextShot);
    }

    void BlastNear(World world, BlastCommand b)
    {
        if (!Where(world, AimAt.Of(b.Near), out var at, out _))
        {
            Note($"blast refused: c:{b.Near.Slot}.{b.Near.Generation} gone");
            return;
        }
        Blast(world, at + b.Offset, b.Radius, b.Damage, "test blast", -1, 1);
    }

    /// <summary>Hurts every body whose chest is within <paramref name="radius"/> (3D), knocks out the near ones, throws the downed; a line each.</summary>
    public void Blast(World world, Vector3 at, float radius, float damage, string what, int shooter, byte fx, float vehicleScale = VehicleScale, float shock = 0f, KillCause? by = null)
    {
        var cause = by ?? KillBook.Of(what);
        if (!AirMath.Ok(at) || !(radius > 0) || !AirMath.Ok(damage)) return;
        Fx(at, fx);
        _fracture.Blast(world, at, radius, damage, Fx);
        // 0.49.6: ground craters are carved by TerrainCarver (AirFrame) from _craters, which checks Craters.RadiusFor(fx), ground proximity,
        // AirSettings.Craters and building protectors. Calling _terrain.CarveCrater here carved under every flak burst (even mid-air) and sent
        // SetTerrainPatch 3x/s, making Meitou's FoliageRenderer drop the zone's foliage on every shot.
        Counters.Add("blast");
        var table = world.Characters;
        var combat = world.SystemOf<global::Meitou.Simulation.Combat.CombatSystem>();
        int hit = 0;
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (!table.Next[slot].Alive || table.Cold(slot) is not { Medical: { } medical, Race: { } race } cold) continue;
            if (_behemoths.IsExemptRider(table.IdOf(slot)) || _planes.Pilots(table.IdOf(slot)) || _crew.Contains(table.IdOf(slot)) || _behemoths.Spares(cold.Faction)) continue;
            var chest = table.Next[slot].Position + new Vector3(0, Chest, 0);
            float d = Vector3.Distance(chest, at);
            float share = AirMath.Falloff(d, radius);
            if (share <= 0) continue;
            hit++;
            var id = table.IdOf(slot);
            bool wasDown = medical.Dead || medical.Incapacitated, wasDead = medical.Dead;
            if (!medical.Dead) Wounding(world, slot, cause);
            // a knocked-out body is hurt too (Meitou's own explosion spares only the dead; headless 2026-12-04 found it spared)
            string ev = medical.Dead ? "dead already" : Hurt(world, slot, cold, medical, race, damage * share, share, at);
            bool down = medical.Dead || medical.Incapacitated;
            if (_handHurt >= 0 && !wasDead && cold.Faction != world.Player.Faction) { _handHurt++; if (down && !wasDown) _handDown++; }   // the hit cue
            if (!wasDown && shooter >= 0 && shooter != slot && combat is not null)
            {
                combat.ModBlow(world, shooter, slot, medical.Dead);   // the blow's crime, relation and alarm rules, in the shooter's name
                Counters.Add("blast.modblow");
            }
            var dir = chest - at;
            dir = dir.LengthSquared() > 1e-4f ? Vector3.Normalize(dir) : Vector3.UnitY;
            Feel(id, table.Next[slot].Position, dir, 0.6f + 0.4f * share, down);
            if (down)
            {
                var away = dir;
                var carried = _flier.Is(id) ? _flier.Velocity : _tracks.TryGetValue(AimAt.Of(id).Key, out var tr) ? tr.Vel : Vector3.Zero;
                cold.Launch = carried + (away + new Vector3(0, 0.5f, 0)) * (Push * share);
                if (_flier.Is(id)) _flier.Drop(world, "shot down", Note);
                Counters.Add("blast.thrown");
            }
            Counters.Add("blast.hit");
            Note($"{what}: c:{id.Slot}.{id.Generation} {d / 10:0.0} m from the blast (radius {radius / 10:0.0} m), share {share:0.00}, "
                 + $"{damage * share:0.0} damage: {ev}{(down ? ", DOWN, thrown" : "")}");
        }
        if (shock > radius) Shock(world, at, radius, shock, what);
        _charges.Shock(at, radius * Charges.ChainShare, what, Note);   // 0.16.1: a blast sets off the charges near it
        _buildings.Blast(world, at, radius, damage, fx, what, Note, Fx);
        _planes.Hit(at, radius, damage, what, Note);
        _drones.Hit(at, radius, damage, what, Note);   // 0.17.14: flak and blasts bring drones down
        if (fx != 16) _silos.Hit(at, radius, damage, what, Fx, Note, Say, (pos, gas, label) =>
        {
            // 0.17.28: altitude-scaled intercept airburst: high intercepts (> 120 m) are a clean save; low intercepts (< 120 m) slam the ground
            // with non-lethal shockwave knockback (and low gas intercepts < 80 m still drop a poison cloud below)
            float groundY = GroundAt(world, pos.X, pos.Z);
            float alt = float.IsFinite(groundY) ? MathF.Max(0f, pos.Y - groundY) : 9999f;
            if (gas)
            {
                if (alt < 800f) _gas.Add(world, new Vector3(pos.X, groundY, pos.Z), label, Note);
                else Note($"{label}: intercepted high ({alt / 10:0} m), gas dispersed harmlessly");
            }
            else if (alt < 1200f)
            {
                float share = 1f - Math.Clamp(alt / 1200f, 0f, 1f);
                Shock(world, pos, 0f, 900f + 1100f * share, label);
                Counters.Add("silo.intercept_shock");
                Note($"{label}: low airburst ({alt / 10:0} m), ground shockwave reach {(900f + 1100f * share) / 10:0} m");
            }
        });   // 0.17.27: flak and SAMs intercept ballistic missiles mid-air
        // 0.17.13: a ballistic missile's own burst (not its ring) flattens the town around it when "Missile aftermath: ruins" is on, whatever
        // the "Town buildings too" setting: twice the blast's reach, half as hard again, so the middle falls and the edge is left hurt
        bool flatten = fx == 16 && _town.MissileRuins && !what.Contains("(ring)", StringComparison.Ordinal);
        if (fx == 16 && !what.Contains("(ring)", StringComparison.Ordinal)) _fires.Add(world, at);
        if (fx == 16 && !what.Contains("(ring)", StringComparison.Ordinal))   // 0.33.0
            _rad.Add(world, new Vector3(at.X, GroundAt(world, at.X, at.Z) is var rg && float.IsFinite(rg) ? rg : at.Y, at.Z), what, Note);
        // 0.17.30: leave a persistent depth-projected crater when a ground-level blast goes off (not ring sub-blasts or high airbursts)
        float craterR = !what.Contains("(ring)", StringComparison.Ordinal) ? Craters.RadiusFor(fx) : 0f;
        if (craterR > 0f)
        {
            float gy = GroundAt(world, at.X, at.Z);
            if (float.IsFinite(gy) && at.Y - gy <= MathF.Max(radius * 0.7f, 60f))
            {
                _craters.Add(world, new Vector3(at.X, gy, at.Z), craterR, _fxSeq);
                if (craterR >= TerrainCarver.MinRadius && _craterSettles.Count < 16)
                    _craterSettles.Add((new Vector3(at.X, gy, at.Z), craterR, world.Tick + 3));
            }
        }
        try
        {
            if (flatten) { Counters.Add("town.missile_flatten"); _town.Blast(world, at, radius * TownRuins.MissileReach, damage * TownRuins.MissileHard, fx, what, Note, Fx, Say, force: true); }
            else _town.Blast(world, at, radius, damage, fx, what, Note, Fx, Say);
        }
        catch (Exception e) { _town.Fault(e); }
        BlastVehicles(world, at, radius, damage, what, shooter, vehicleScale);
        Note($"{what} burst at {V(at)}: {hit} bodies in the radius");
    }

    /// <summary>The crew of the craft crashing now: hurt by the crash itself (CrashRules), not by their wreck's blast as well.</summary>
    readonly HashSet<CharacterId> _crew = [];

    /// <summary>2026-12-26: a craft came down: its crew is hurt by the impact, wherever they were put down; whoever stands near by the wreck's blast.</summary>
    void PlaneDown(World world, Vector3 at, CharacterId pilot, CharacterId second, Impact impact, Vector3 velocity, double mass, string who)
    {
        float severity = CrashRules.Severity(impact);
        string crew = "nobody aboard";
        _crew.Clear();
        foreach (var id in (CharacterId[])[pilot, second])
        {
            if (id.IsNone || !world.Characters.TryResolveNext(id, out int slot)) continue;
            crew = (_crew.Count == 0 ? "the pilot " : crew + "; the second person ") + CrashWounds(world, slot, severity, velocity, at);
            _crew.Add(id);
        }
        Note($"{who}: crash into {impact.What}: {impact.Speed * 3.6:0} km/h, {impact.Into:0.0} m/s into it, bank {impact.Bank * 180 / Math.PI:0} deg, severity {severity:0.00}: {crew}");
        var (radius, damage) = CrashRules.Wreck(mass, severity);
        Blast(world, at, radius, damage, "an aircraft's crash", -1, 6, VehicleScale, 0f);
        _crew.Clear();
    }

    /// <summary>One of the crew in a crash of this severity; what became of them, for the log.</summary>
    string CrashWounds(World world, int slot, float severity, Vector3 velocity, Vector3 wreck)
    {
        var table = world.Characters;
        if (table.Cold(slot) is not { Medical: { } medical, Race: { } race } cold) return "no body";
        if (medical.Dead) return "was dead already";
        var id = table.IdOf(slot);
        Wounding(world, slot, KillBook.Of("an aircraft's crash"));
        ulong key = Rng.Key(id);
        var ctx = new MedicalContext(_data.Bodies.Constants, _data.Bodies.Options, race)
        {
            Toughness = cold.Stats?.ScaledToughness ?? 0, Strength = cold.Stats?.Strength ?? 50, HasStats = cold.Stats is not null, Seed = world.Seed, CharacterKey = key,
        };
        _events.Clear();
        float Roll(int part, int what) => Rng.Float(Rng.Hash(world.Seed, key, RngPurpose.Ranged, ((ulong)world.Tick << 8) | (uint)part | (1UL << what)));
        var parts = medical.Parts;
        bool leg = false;
        float limbs = _data.Bodies.Options.Dismemberment == global::Meitou.Simulation.Bodies.Dismemberment.Never || cold.Stats is null ? 0f : CrashRules.LimbChance(severity);
        for (int i = 0; i < parts.Count && !medical.Dead; i++)
        {
            var p = parts[i];
            if (!BlastWounds.IsLimb((int)p.Template.Type) || !p.Template.Severance || p.Limb != global::Meitou.Simulation.Bodies.LimbState.Original || !(Roll(i, 58) < limbs)) continue;
            medical.Sever(i, ctx, _events);
            leg |= (int)p.Template.Type == 1;
        }
        // the limbs first, as in a blast: the loop stops at death
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < parts.Count && !medical.Dead; i++)
            {
                if (BlastWounds.IsLimb((int)parts[i].Template.Type) != (pass == 0)) continue;
                var (cut, blunt) = CrashRules.Part(severity, (int)parts[i].Template.Type, Roll(i, 57));
                if (cut + blunt > 0) medical.ApplyHit(i, new HitDamage(cut, blunt, 0), ctx, _events);
            }
        float sleep = MathF.Max(CrashRules.Out(severity), leg ? KnockSeconds : 0f);
        if (sleep > 0 && !medical.Dead) medical.KnockOut(sleep, _events);
        TellWounds(world, slot, cold, medical, wreck, severity);
        int lost = _events.Count(e => e.Kind == MedicalEventKind.PartSevered);
        bool down = medical.Dead || medical.Incapacitated;
        var way = new Vector3(velocity.X, 0, velocity.Z);
        way = way.LengthSquared() > 1f ? Vector3.Normalize(way) : Vector3.UnitZ;
        Feel(id, table.Next[slot].Position, way, 0.4f + 0.6f * severity, down);
        if (down) cold.Launch = (way + new Vector3(0, 0.5f, 0)) * (Push * (0.2f + 0.8f * severity));   // thrown clear, the way it was going
        Counters.Add(medical.Dead ? "crash.killed" : down ? "crash.knocked_out" : "crash.on_feet");
        if (lost > 0) Counters.Add("crash.limbs", lost);
        return $"c:{id.Slot}.{id.Generation} {(medical.Dead ? "died" : down ? $"knocked out for {sleep:0} s or longer" : "bruised")}{(lost > 0 ? $", lost {lost} limb{(lost > 1 ? "s" : "")}" : "")}";
    }

    /// <summary>The wave's share under which a body feels nothing, and from which it is knocked down (between: a stagger).</summary>
    public const float StaggerShare = 0.02f, WaveKnockShare = 0.25f;

    /// <summary>
    /// 0.9.1 (user 2026-12-11: "the character to the left wasn't even stumbled from the force of that explosion"): the blast wave past the damage radius.
    /// Bodies standing between <paramref name="radius"/> and <paramref name="reach"/> take no damage but are knocked down for 1 to 7 seconds (more
    /// the nearer) and thrown away from the blast, so a big charge is felt well beyond its fire. Share (1 - (d - r) / (reach - r))^2, knocked down from WaveKnockShare (about 26 m for a big IED), staggered below it to StaggerShare (about 32 m).
    /// </summary>
    void Shock(World world, Vector3 at, float radius, float reach, string what)
    {
        var table = world.Characters;
        int n = 0;
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (!table.Next[slot].Alive || table.Cold(slot) is not { Medical: { Dead: false, Incapacitated: false } medical } cold) continue;
            if (_behemoths.IsExemptRider(table.IdOf(slot)) || _planes.Pilots(table.IdOf(slot))) continue;   // 0.20.0: his own stomp or slam does not throw his rider; nor is a pilot in the air knocked out by a wave
            var chest = table.Next[slot].Position + new Vector3(0, Chest, 0);
            float d = Vector3.Distance(chest, at);
            if (d < radius || d >= reach) continue;
            float u = 1f - (d - radius) / (reach - radius), s = u * u;
            if (s < StaggerShare) continue;
            var id = table.IdOf(slot);
            var away = chest - at;
            away = away.LengthSquared() > 1e-4f ? Vector3.Normalize(away) : Vector3.UnitY;
            if (s < WaveKnockShare)
            {
                // near the edge of the wave: a stagger only (the active ragdoll's stumble), no fall
                Feel(id, table.Next[slot].Position, away, MathF.Min(1f, 0.25f + 2.5f * s), false);
                Counters.Add("blast.staggered");
                Note($"{what}: shock wave: c:{id.Slot}.{id.Generation} {d / 10:0.0} m from the blast, share {s:0.00}, staggered");
                continue;
            }
            _events.Clear();
            medical.KnockOut(1f + 6f * s, _events);
            foreach (var e in _events)
                if (e.Kind == MedicalEventKind.KnockedOut)
                {
                    global::Meitou.Simulation.Ai.TaskStart.Stand(table, slot);
                    table.Next[slot].Velocity = Vector3.Zero;
                }
            cold.Launch = (away + new Vector3(0, 0.6f, 0)) * (Push * 0.8f * s);
            Feel(id, table.Next[slot].Position, away, 0.5f + 0.5f * s, true);
            Counters.Add("blast.shocked");
            n++;
            Note($"{what}: shock wave: c:{id.Slot}.{id.Generation} {d / 10:0.0} m from the blast, share {s:0.00}, knocked down {1f + 6f * s:0.0} s and thrown");
        }
        if (n > 0) Note($"{what}: the wave knocked down {n} bodies beyond the fire");
    }

    /// <summary>0.12.0: every part takes the blast (BlastWounds: steep toward the centre, 60% cut, 40% blunt), so the core kills and tears limbs
    /// off by Meitou's own rules (a destroyed vital part, the Dismemberment setting for a limb); a knock-out at a big share.</summary>
    string Hurt(World world, int slot, CharacterCold cold, MedicalState medical, global::Meitou.Data.Gameplay.Bodies.RaceData race, float dmg, float share, Vector3 blast)
    {
        var table = world.Characters;
        var ctx = new MedicalContext(_data.Bodies.Constants, _data.Bodies.Options, race)
        {
            Toughness = cold.Stats?.ScaledToughness ?? 0,
            Strength = cold.Stats?.Strength ?? 50,
            HasStats = cold.Stats is not null,
            Seed = world.Seed,
            CharacterKey = Rng.Key(table.IdOf(slot)),
        };
        _events.Clear();
        float full = share > 0 ? dmg / share : 0f;
        var parts = medical.Parts;
        // 0.17.4: the limbs first (the loop stops at death, and the head and chest came first: a near blast never reached an arm or a leg)
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < parts.Count && !medical.Dead; i++)
            {
                if (BlastWounds.IsLimb((int)parts[i].Template.Type) != (pass == 0)) continue;
                var (cut, blunt) = BlastWounds.Part(full, share, (int)parts[i].Template.Type);
                if (cut + blunt > 0) medical.ApplyHit(i, new HitDamage(cut, blunt, 0), ctx, _events);
            }
        // 0.17.4: and the blast tears limbs off by its share (BlastWounds.SeverChance), the Dismemberment setting permitting
        float tear = BlastWounds.SeverChance(share);
        if (tear > 0f && _data.Bodies.Options.Dismemberment != global::Meitou.Simulation.Bodies.Dismemberment.Never && cold.Stats is not null)
        {
            ulong key = Rng.Key(table.IdOf(slot));
            bool leg = false;
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                if (!BlastWounds.IsLimb((int)p.Template.Type) || !p.Template.Severance || p.Limb != global::Meitou.Simulation.Bodies.LimbState.Original) continue;
                if (Rng.Float(Rng.Hash(world.Seed, key, RngPurpose.Ranged, ((ulong)world.Tick << 8) | (uint)i | (1UL << 60))) >= tear) continue;
                medical.Sever(i, ctx, _events);
                leg |= (int)p.Template.Type == 1;
                Counters.Add("blast.event.limb_lost");
                Note($"blast: c:{table.IdOf(slot).Slot}.{table.IdOf(slot).Generation} lost {p.Template.Name} (share {share:0.00}, chance {tear:0.00})");
            }
            if (leg && !medical.Dead && !medical.Incapacitated) medical.KnockOut(KnockSeconds, _events);   // a leg gone: down (Meitou's own collapse runs on its tick)
        }
        if (share >= KnockShare && !medical.Dead && !medical.Incapacitated) medical.KnockOut(KnockSeconds, _events);
        TellWounds(world, slot, cold, medical, blast, share);
        if (medical.Dead) Counters.Add("blast.killed");
        int severed = _events.Count(e => e.Kind == MedicalEventKind.PartSevered);
        if (severed > 0) Counters.Add("blast.severed", severed);
        return $"all parts x{BlastWounds.Factor(share):0.00}{(_events.Count > 0 ? " (" + string.Join(", ", _events.Select(e => e.Kind)) + ")" : "")}";
    }

    /// <summary>What the wounds just done (_events) mean for the body: down, dead, a limb thrown.</summary>
    void TellWounds(World world, int slot, CharacterCold cold, MedicalState medical, Vector3 blast, float share)
    {
        var table = world.Characters;
        foreach (var e in _events)
        {
            if (e.Kind is MedicalEventKind.Died or MedicalEventKind.KnockedOut)
            {
                global::Meitou.Simulation.Ai.TaskStart.Stand(table, slot);
                table.Next[slot].Velocity = Vector3.Zero;
            }
            else if (e.Kind == MedicalEventKind.PartSevered)
            {
                // 0.17.7 (the user: "perfectly placed legs next to each other ... neatly placed"): Meitou lays a cut limb flat beside its body; a
                // blast's limb is thrown out from the blast instead (ThrowLimb), so the core only refreshes the body (no drop of its own)
                int limb = medical.Parts[e.Part].Template.LimbSlot;
                table.LimbsChanged.Enqueue((slot, limb, false));
                ThrowLimb(world, slot, cold, medical, limb, blast, share);
            }
            Counters.Add("blast.event." + e.Kind.ToString().ToLowerInvariant());
        }
    }

    // ---------------------------------------------------------------- 2026-12-25: the aircraft's rounds

    /// <summary>How near a round must pass a drone (u), and how high over the ground a round still tests bodies and walls (u).</summary>
    const float RoundDrone = 25f, RoundLow = 450f;

    /// <summary>The first thing but an aircraft on a round's way from a to b (Planes.Strike): a drone, a vehicle, a Behemoth, a body, a wall, the ground; hurt here.</summary>
    Planes.Met? RoundStrikes(World world, Vector3 a, Vector3 b, float before, in AirRound round)
    {
        float best = before;
        int kind = 0;   // 1 drone, 2 vehicle, 3 behemoth, 4 body, 5 wall, 6 ground
        int found = 0, body = -1;
        var way = b - a;
        float len2 = MathF.Max(way.LengthSquared(), 1e-6f);
        float Pass(Vector3 p, float reach)
        {
            float u = Math.Clamp(Vector3.Dot(p - a, way) / len2, 0f, 1f);
            return Vector3.DistanceSquared(a + way * u, p) <= reach * reach ? u : float.PositiveInfinity;
        }
        foreach (var (id, at, faction) in _drones.Flying())
            if (faction != round.Faction && Pass(at, RoundDrone) is var u && u < best) (best, kind, found) = (u, 1, id);
        VehicleTarget? car = null;
        foreach (var v in _vehicles.Read(world))
        {
            if (v.Destroyed || Vector3.Distance(v.Position, a) > MathF.Sqrt(len2) + Reach(v.Boxes)) continue;
            float u = BoxHit.First(a, b, v.Position, v.Rotation, v.Boxes);
            if (u >= 0 && u < best) (best, kind, car) = (u, 2, v);
        }
        if (_behemoths.HitRay(a, b, 0f) is { } bh && bh.U < best) (best, kind) = (bh.U, 3);
        float floor = world.Walkability.TerrainHeight(b.X, b.Z);
        if (!float.IsFinite(floor)) floor = b.Y - 2 * RoundLow;
        if (MathF.Min(a.Y, b.Y) < floor + RoundLow)
        {
            // what is solid first, then the bodies up to it: one beside the place where it lands is struck too
            if (Walls.Hit(world, a, way) is >= 0f and var wall && wall < best) (best, kind) = (wall, 5);
            if (GroundFire.Ground(a, way, world.Walkability.TerrainHeight) is >= 0f and var down && down < best) (best, kind) = (down, 6);
            body = GroundFire.Strike(a, way, MathF.Min(best, 1f), round.Reach, round.Faction, Walkers(world), Fair(round), (p, w) => Walls.Hit(world, p, w), out float struck);
            // metal keeps its rounds: a crew behind or beside the hull does not take them (struck is then no nearer than the hull)
            if (body >= 0 && (struck < best || kind >= 5 || best >= 1f)) (best, kind) = (struck, 4);
            else body = -1;
        }
        const string what = "an aircraft's guns";
        var hit = a + way * MathF.Min(best, 1f);
        int hurt = 0, fell = 0, limbs = 0, heads = 0, dead = 0;
        var shot = round;
        void Shot(int index, float share)
        {
            hurt++;
            var w = ShotBody(world, _walkers[index].Slot, GunWounds.Pierce(shot.Size, share), shot, hit);
            (fell, limbs, heads, dead) = (fell + (w.Down ? 1 : 0), limbs + w.Limbs, heads + (w.Head ? 1 : 0), dead + (w.Dead ? 1 : 0));
        }
        Planes.Met Ended(byte kind) => new Planes.Met(best, kind, hurt, fell, float.PositiveInfinity) { Limbs = limbs, Heads = heads, Dead = dead };
        if (kind == 4) Shot(body, 1f);
        if (kind >= 4 && round.Burst > 0)
        {
            GroundFire.Burst(hit, way, round.Burst, body, round.Faction, Walkers(world), Fair(round), (p, w) => Walls.Hit(world, p, w), _burstHurt);
            foreach (var (index, share) in _burstHurt) { Shot(index, share); Counters.Add("plane.round_burst_body"); }
        }
        switch (kind)
        {
            case 1: _drones.Hit(hit, 1f, round.Damage, what, Note); return new(best, 1, 1, _drones.Where(found, out _, out _) ? 0 : 1, 0f);
            case 2:
                _vehicles.Damage(world, car!.Id, round.Damage * AirGuns.HullScale);
                Blow(world, round.Shooter, car.Crew, false);
                return new(best, 1, 1, 0, 0f);
            case 3:
                _behemoths.ApplyRayHit(world, a, b, round.Damage * AirGuns.HullScale, what, Note, Fx, (ba, br, bd, bw, bfx) => Blast(world, ba, br, bd, bw, -1, bfx, VehicleScale, br * 1.5f));
                return new(best, 1, 1, 0, 0f);
            case 4: return Ended(2);
            case 5 or 6:
                var (near, other) = Nearest(world, hit, round);
                return Ended((byte)(kind == 5 ? 3 : 0)) with { Near = near, Other = other };
            default: return null;
        }
    }

    readonly List<Walker> _walkers = [];
    readonly List<(int Index, float Share)> _burstHurt = [];
    long _walkersAt = -1;
    World? _walkersOf;

    /// <summary>The living people of this tick outside the aircraft, gathered once when the first round or gun asks. Down also for whoever lies in a bed or cage.</summary>
    List<Walker> Walkers(World world)
    {
        if (_walkersAt == world.Tick && _walkersOf == world) return _walkers;
        (_walkersAt, _walkersOf) = (world.Tick, world);
        _walkers.Clear();
        var table = world.Characters;
        for (int s = 0; s < table.HighWater; s++)
        {
            if (!table.Next[s].Alive || table.Cold(s) is not { Medical.Dead: false } who || !AirMath.Ok(table.Next[s].Position) || _planes.Pilots(table.IdOf(s))) continue;
            var v = table.Next[s].Velocity;
            float top = GroundFire.High, radius = GroundFire.Ball;
            if (who.Race is { } race)
            {
                float k = who.Medical.ScaleK;
                top = MathF.Max(top, race.HullY * k);
                radius = MathF.Max(radius, 0.5f * MathF.Max(race.HullX, race.HullZ) * k);
            }
            bool animal = global::Meitou.Simulation.Factions.SquadRegistry.IsAnimal(who) && !who.IsPlayer;
            _walkers.Add(new Walker(s, table.Next[s].Position, AirMath.Ok(v) ? v : Vector3.Zero, who.Faction,
                who.Medical.Incapacitated || who.InSomething != global::Meitou.Simulation.Locks.HeldState.None, top, radius, animal));
        }
        return _walkers;
    }

    /// <summary>Whether a faction is an enemy of <paramref name="mine"/>'s (never its own).</summary>
    Func<int, bool> Foe(int mine) => theirs => theirs != mine && IsEnemy(mine, theirs);

    /// <summary>Whom a round is meant for: enemies, and the side of the person the pilot was plainly aiming at when it left (AirRound.Mark).</summary>
    Func<int, bool> Fair(in AirRound round)
    {
        int mine = round.Faction;
        int? mark = round.Mark;
        return theirs => theirs != mine && (theirs == mark || IsEnemy(mine, theirs));
    }

    /// <summary>How far a place is from the nearest body the round was meant for, and from anybody else's of another side, within 30 m; infinity: none.</summary>
    (float Foe, float Other) Nearest(World world, Vector3 at, in AirRound round)
    {
        const float most = 300f;
        float near = float.PositiveInfinity, other = float.PositiveInfinity;
        var foe = Fair(round);
        foreach (var w in Walkers(world))
        {
            if (MathF.Abs(w.Feet.X - at.X) > most || MathF.Abs(w.Feet.Z - at.Z) > most || w.Faction == round.Faction) continue;
            float d = GroundFire.Pass(at, Vector3.Zero, 1f, w).Off;
            if (d > most) continue;
            if (foe(w.Faction)) near = MathF.Min(near, d); else other = MathF.Min(other, d);
        }
        return (near, other);
    }

    bool Friend(int mine, int theirs) => theirs == mine || _data.Relations.Knows(mine) && _data.Relations.Knows(theirs) && _data.Relations.IsAlly(mine, theirs);

    /// <summary>The guns' ground side for one craft this tick: whom the aim help works for, and where the rounds would land (Planes.GroundLook).</summary>
    ((Walker Who, float Share)? Foe, Vector3? At) GroundLook(World world, Vector3 from, Vector3 own, Vector3 line, GunSet guns, int faction, bool help)
    {
        float Wall(Vector3 a, Vector3 way)
        {
            float w = Walls.Hit(world, a, way, out bool unread);
            return w >= 0f || !unread ? w : 0f;   // still being read: taken for a wall, the help waits
        }
        (Walker Who, float Share)? foe = null;
        if (help)
        {
            foe = GroundFire.Pick(from, own, line, guns, faction, Walkers(world), Foe(faction), Wall, out var held);
            if (held != GroundFire.Held.None) Counters.Add(held == GroundFire.Held.Wall ? "plane.help_walled" : "plane.help_bystander");
            // no enemy there: whoever else the guns' line plainly rests on, never the own side's friends (user 2026-12-26: the guards of a gate were no enemies yet)
            if (foe is null && (foe = GroundFire.PickAimed(from, own, line, guns, faction, Walkers(world), Foe(faction), f => Friend(faction, f), Wall)) is not null) Counters.Add("plane.help_aimed");
            if (foe is not null) Counters.Add("plane.help_ticks");
        }
        return (foe, GroundFire.Fall(from, own + line * guns.Speed, guns.Life, world.Walkability.TerrainHeight, (a, way) => Walls.Hit(world, a, way), RoundLow)?.At);
    }

    /// <summary>The blow's crime, relation and alarm rules, in the shooter's name.</summary>
    static void Blow(World world, int shooter, CharacterId victim, bool dead)
    {
        if (shooter < 0 || victim.IsNone || !world.Characters.TryResolveNext(victim, out int slot) || slot == shooter) return;
        world.SystemOf<global::Meitou.Simulation.Combat.CombatSystem>()?.ModBlow(world, shooter, slot, dead);
    }

    /// <summary>What one round did to a body.</summary>
    readonly record struct Shot1(bool Down, int Limbs, bool Head, bool Dead);

    /// <summary>A round in a body, the way of the game's own bolts: it picks the part, the armour over it and the toughness take theirs, then GunWounds: a limb off, a head
    /// hit that kills, down from the shock.</summary>
    Shot1 ShotBody(World world, int slot, float pierce, in AirRound round, Vector3 at)
    {
        var table = world.Characters;
        if (!(pierce > 0) || table.Cold(slot) is not { Medical: { } medical, Race: { } race } cold || medical.Parts.Count == 0 || medical.Dead) return default;
        bool wasDown = medical.Incapacitated;
        var id = table.IdOf(slot);
        ulong key = Rng.Key(id), salt = ((ulong)(uint)round.Id << 8) | (1UL << 61), seed = world.Seed;
        var ctx = new MedicalContext(_data.Bodies.Constants, _data.Bodies.Options, race)
        {
            Toughness = cold.Stats?.ScaledToughness ?? 0, Strength = cold.Stats?.Strength ?? 50, HasStats = cold.Stats is not null, Seed = seed, CharacterKey = key,
        };
        Wounding(world, slot, KillCause.OtherFoundry);
        _events.Clear();
        ReadOnlySpan<global::Meitou.Simulation.Combat.ArmourPiece> worn = cold.Fighter is { } fighter ? fighter.Armour : default;
        var (part, damage) = global::Meitou.Simulation.Combat.HitResolver.Land(medical, ctx, new(0, 0, pierce, 0, 1f, 0), worn,
            i => Rng.Float(Rng.Hash(seed, key, RngPurpose.Ranged, salt | (uint)(i & 63))), ctx.Toughness, false, true, _data.Combat.Constants, _events);
        if (part < 0) return default;
        var p = medical.Parts[part];
        float felt = GunWounds.Felt(damage.Cut + damage.Blunt + damage.Pierce, p.MaxHp);
        int type = (int)p.Template.Type;
        bool cuts = _data.Bodies.Options.Dismemberment != global::Meitou.Simulation.Bodies.Dismemberment.Never && cold.Stats is not null;
        bool head = GunWounds.Kills(type, felt);
        if (head && !medical.Dead) medical.ApplyHit(part, new HitDamage(0, 0, 100000), ctx, _events);
        if (!medical.Dead && cuts && BlastWounds.IsLimb(type) && p.Template.Severance && p.Limb == global::Meitou.Simulation.Bodies.LimbState.Original
            && Rng.Float(Rng.Hash(seed, key, RngPurpose.Ranged, salt | 64)) < GunWounds.LimbChance(felt)) medical.Sever(part, ctx, _events);
        int lost = _events.Count(e => e.Kind == MedicalEventKind.PartSevered);
        if (!medical.Dead && GunWounds.Downs(felt, lost > 0)) medical.KnockOut(KnockSeconds, _events);
        var push = Vector3.Normalize(round.Vel.LengthSquared() > 1f ? round.Vel : Vector3.UnitY);
        var pos = table.Next[slot].Position;
        TellWounds(world, slot, cold, medical, lost > 0 ? pos - push * 30f : at, lost > 0 ? 0.5f : 0.3f);   // a limb flies the round's way
        if (cuts && (head || lost > 0)) Fx(pos + new Vector3(0, head ? 17f : 10f, 0), 21);
        bool down = !wasDown && (medical.Dead || medical.Incapacitated);
        Feel(id, pos, push, 0.5f, down);
        if (down) cold.Launch = push * 60f + new Vector3(0, 30f, 0);
        Blow(world, round.Shooter, id, medical.Dead);
        if (lost > 0) Counters.Add("plane.round_limbs", lost);
        if (head) Counters.Add("plane.round_heads");
        if (medical.Dead) Counters.Add("plane.round_killed");
        return new(down, lost, head, medical.Dead);
    }

    /// <summary>0.17.7: how far a blast throws a torn limb (u): LimbThrowMin plus up to LimbThrowSpan at the full share, and the spread of its way
    /// either side of straight out from the blast (radians).</summary>
    const float LimbThrowMin = 25f, LimbThrowSpan = 140f, LimbSpread = 0.9f;
    /// <summary>How far above or below the body a thrown limb's floor may be found (u; Meitou's own limb spot keeps 6).</summary>
    const float LimbFloorSlack = 30f;

    /// <summary>0.17.7: the race's severed-limb item of <paramref name="limb"/> dropped where the blast throws it: out from the blast (a body right
    /// over it: any way), a hashed spread and distance by the share, on the floor there (else by the body). The host draws its fall from the stump
    /// toward that spot (FallSource), so it flies off instead of lying beside the body. Same item and stump as Meitou's own drop.</summary>
    void ThrowLimb(World world, int slot, CharacterCold cold, MedicalState medical, int limb, Vector3 blast, float share)
    {
        global::Meitou.Simulation.Items.ItemInstance? item = null;
        foreach (var severed in cold.Race?.SeveredLimbs ?? [])
            if (severed.Slot == limb && (item = _data.Items.Create(severed.TargetStringId)) is not null) break;
        if (item is null) { Counters.Add("blast.limb_no_item"); return; }
        var id = world.Characters.IdOf(slot);
        var pos = world.Characters.Next[slot].Position;
        ulong key = Rng.Key(id);
        ulong roll(ulong n) => Rng.Hash(world.Seed, key, RngPurpose.Loot, ((ulong)world.Tick << 8) | (uint)limb | (n << 56));
        var flat = new Vector2(pos.X - blast.X, pos.Z - blast.Z);
        float baseAngle = flat.LengthSquared() > 1f ? MathF.Atan2(flat.Y, flat.X) : Rng.Float(roll(1)) * MathF.Tau;
        float angle = baseAngle + (Rng.Float(roll(2)) * 2f - 1f) * LimbSpread;
        float dist = LimbThrowMin + LimbThrowSpan * Math.Clamp(share, 0f, 1f) * (0.4f + 0.6f * Rng.Float(roll(3)));
        var target = pos + new Vector3(MathF.Cos(angle) * dist, 0, MathF.Sin(angle) * dist);
        var walk = world.Walkability;
        var at = walk.FloorNear(target.X, target.Z, pos.Y, LimbFloorSlack)
            ?? walk.FloorNear((pos.X + target.X) / 2, (pos.Z + target.Z) / 2, pos.Y, LimbFloorSlack)
            ?? walk.FloorNear(pos.X, pos.Z, pos.Y, 6f)
            ?? pos;
        float yaw = Rng.Float(roll(4)) * MathF.Tau;
        string? stump = medical.Parts.FirstOrDefault(p => p.Template.LimbSlot == limb)?.Template.BoneName2;
        world.GroundItems.Drop(item, at, yaw,
            stump is { Length: > 0 } bone ? new global::Meitou.Simulation.Items.FallSource(id, bone, world.Tick, cold.Appearance?.SkinToneParameter ?? default) : null);
        Counters.Add("blast.limb_thrown");
        Note($"blast: c:{id.Slot}.{id.Generation} limb {limb} thrown {Vector3.Distance(new Vector3(pos.X, 0, pos.Z), new Vector3(at.X, 0, at.Z)) / 10:0.0} m");
    }

    /// <summary>A shot under this age hits no vehicle (it leaves its own muzzle; s).</summary>
    public const float ArmAge = 0.1f;
    /// <summary>A blast's damage to a vehicle per unit of its damage to a body (VehicleFramework health: Fly 250, Firefly 1100; a rocket's 70 at the
    /// skin is 280: one breaks a Fly, two a Firefly; plan handoff docs/air-combat-vehicles-wiring-2026-12-05.md).</summary>
    public const float VehicleScale = 4f;
    /// <summary>A blast's throw on a vehicle (u/s): per unit of its vehicle damage, and at most (220 u/s = 22 m/s: a big IED under a car).</summary>
    public const float ThrowPerDamage = 0.14f, MaxThrow = 220f;

    /// <summary>
    /// The step <paramref name="a"/> to <paramref name="b"/> against the framework's vehicles: a direct hit on any live vehicle's solid box (V1),
    /// or a proximity burst within <paramref name="fuse"/> of the shot's own target vehicle's boxes (V2; the rotor's sweep counts), sampled along the
    /// step. The earliest along the step wins. Null: neither (or no framework).
    /// </summary>
    (Vector3 At, float U, float Miss)? Struck(World world, Vector3 a, Vector3 b, float age0, float age1, AimAt? target, float fuse, string what)
    {
        if (age1 < ArmAge || !AirMath.Ok(a) || !AirMath.Ok(b)) return null;
        var vehicles = _vehicles.Read(world);
        float len = Vector3.Distance(a, b);
        (Vector3 At, float U, float Miss, int Id, bool Direct)? best = null;
        foreach (var v in vehicles)
        {
            if (v.Destroyed) continue;
            if (Vector3.Distance(v.Position, a) > len + Reach(v.Boxes) + fuse) continue;   // far from the whole step
            float u = BoxHit.First(a, b, v.Position, v.Rotation, v.Boxes);
            if (u >= 0 && (best is null || u < best.Value.U)) best = (a + (b - a) * u, u, 0f, v.Id, true);
            if (fuse > 0 && target is { IsVehicle: true } t && t.Vehicle == v.Id)
            {
                int n = Math.Clamp((int)MathF.Ceiling(len / MathF.Max(fuse * 0.5f, 1f)), 1, MaxFuseSamples);
                for (int k = 0; k <= n; k++)
                {
                    float uk = (float)k / n;
                    if (best is { } bb && uk >= bb.U) break;
                    var p = a + (b - a) * uk;
                    float d = BoxHit.Nearest(p, v.Position, v.Rotation, v.Boxes);
                    if (d <= fuse)
                    {
                        best = (p, uk, d, v.Id, false);
                        break;
                    }
                }
            }
        }
        if (best is not { } hit)
        {
            if (_behemoths.HitRay(a, b, fuse) is { } bh)
            {
                Counters.Add("behemoth.direct");
                Note($"{what} struck behemoth {bh.Id} at {V(bh.At)}");
                return (bh.At, bh.U, bh.Miss);
            }
            return null;
        }
        if (_behemoths.HitRay(a, b, fuse) is { } bh2 && bh2.U < hit.U)
        {
            Counters.Add("behemoth.direct");
            Note($"{what} struck behemoth {bh2.Id} at {V(bh2.At)}");
            return (bh2.At, bh2.U, bh2.Miss);
        }
        Counters.Add(hit.Direct ? "vehicles.direct" : "vehicles.proximity");
        Note($"{what} {(hit.Direct ? "struck" : "burst by")} vehicle {hit.Id}{(hit.Direct ? "" : $", {hit.Miss / 10:0.0} m off its hull")} at {V(hit.At)}");
        return (hit.At, hit.U, hit.Miss);
    }

    /// <summary>The steps of a proximity check along one tick's flight at most.</summary>
    const int MaxFuseSamples = 16;

    /// <summary>How far a vehicle's boxes reach from its origin (u).</summary>
    static float Reach(HitBox[] boxes)
    {
        float r = 0f;
        foreach (var b in boxes) r = MathF.Max(r, b.Centre.Length() + b.Half.Length());
        return r;
    }

    /// <summary>A blast's share on each vehicle by its distance to the nearest box (V2, AirMath.Falloff), deferred as DamageVehicle; its crew's
    /// faction hears of it as a blow in the shooter's name.</summary>
    void BlastVehicles(World world, Vector3 at, float radius, float damage, string what, int shooter, float vehicleScale)
    {
        var vehicles = _vehicles.Read(world);
        _behemoths.ApplyBlast(world, at, radius, damage, what, Note, Fx, (ba, br, bd, bw, bfx) => Blast(world, ba, br, bd, bw, -1, bfx, VehicleScale, br * 1.5f));
        _rail.ApplyBlast(world, at, radius, damage, what, Note, Fx, (ba, br, bd, bw, bfx) => Blast(world, ba, br, bd, bw, -1, bfx, VehicleScale, br * 1.5f));
        if (vehicles.Count == 0) return;
        var combat = world.SystemOf<global::Meitou.Simulation.Combat.CombatSystem>();
        foreach (var v in vehicles)
        {
            if (v.Destroyed) continue;
            float d = BoxHit.Nearest(at, v.Position, v.Rotation, v.Boxes);
            float share = AirMath.Falloff(d, radius);
            if (share <= 0) continue;
            if (_behemoths.Spares(Mounts.CrewFaction(world, v))) { Counters.Add("behemoth.step_spares_own"); continue; }
            float amount = damage * share * vehicleScale;
            // 0.9.6: the blow throws the body first (away from the blast and up; a charge's at up to 22 m/s, a shell's less), then the damage;
            // a wreck then also blows itself up, by the framework's own rules
            var off = v.Position - at;
            var flat = new Vector3(off.X, 0, off.Z);
            flat = flat.LengthSquared() > 1f ? Vector3.Normalize(flat) : Vector3.UnitX;
            float kick = MathF.Min(MaxThrow, ThrowPerDamage * damage * vehicleScale * share) * share;
            // Project blast point onto the vehicle's main body box so off-centre blasts tip/roll it via ShoveVehicle.At (PR #8).
            Vector3? hitAt = null;
            if (v.Boxes.Length > 0)
            {
                var h = v.Boxes[0].Half;
                var local = Vector3.Transform(at - v.Position, Quaternion.Inverse(v.Rotation));
                local = new Vector3(Math.Clamp(local.X, -h.X, h.X), Math.Clamp(local.Y, -h.Y, h.Y), Math.Clamp(local.Z, -h.Z, h.Z));
                hitAt = v.Position + Vector3.Transform(local, v.Rotation);
            }
            bool thrown = kick > 10f && _vehicles.Shove(world, v.Id, Vector3.Normalize(flat * 0.6f + Vector3.UnitY) * kick, hitAt);
            if (!_vehicles.Damage(world, v.Id, amount)) continue;
            if (_handHurt >= 0) _handHurt++;
            Counters.Add("blast.vehicle");
            if (shooter >= 0 && combat is not null && world.Characters.TryResolveNext(v.Crew, out int crew) && crew != shooter)
            {
                combat.ModBlow(world, shooter, crew, false);
                Counters.Add("blast.vehicle.modblow");
            }
            Note($"{what}: vehicle {v.Id} ({v.Def}) {d / 10:0.0} m from the blast, share {share:0.00}, {amount:0} damage{(thrown ? $", thrown at {kick / 10:0.0} m/s" : "")} (health was {v.Health * 100:0}%), crew {(v.Crew.IsNone ? "none" : $"c:{v.Crew.Slot}.{v.Crew.Generation}")}");
        }
    }

    void Report(World world, CharacterId id)
    {
        var t = world.Characters;
        if (!t.TryResolveNext(id, out int s) || t.Cold(s)?.Medical is not { } m)
        {
            Note($"hp c:{id.Slot}.{id.Generation}: no such character");
            return;
        }
        Note($"hp c:{id.Slot}.{id.Generation}: dead {m.Dead} down {m.Incapacitated} at {V(t.Next[s].Position)}, "
             + string.Join(" ", m.Parts.Select(p => $"{p.Template.StringId}:{p.Flesh:0}/{p.MaxHp:0}")) + $" blood {m.Blood:0}");
    }

    #endregion

    #region Shared

    /// <summary>0.17.14: the ground's height under (x, z) from high above (NaN when not known).</summary>
    static float GroundAt(World world, float x, float z) => world.Walkability.GroundHeight(x, z, 100000f);

    /// <summary>Under the ground (the navmesh's ground height under the point, when known).</summary>
    bool Ground(World world, Vector3 p)
    {
        float g = Gangway.ForShots(_planes.Moored, p.X, p.Z, world.Walkability.GroundHeight(p.X, p.Z, p.Y + 1f), world.Walkability.TerrainHeight);
        return float.IsFinite(g) && p.Y <= g;
    }

    /// <summary>Sends a non-lethal ActiveRagdoll stumble/knockback wave (e.g. Stobe's footsteps, thruster liftoff/landing wash) via AirView.Felt.</summary>
    void StumbleWave(World world, Vector3 at, float radius, float strength, bool knockDown)
    {
        if (!AirMath.Ok(at) || !(radius > 0f) || !(strength > 0f)) return;
        var table = world.Characters;
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (!table.Next[slot].Alive) continue;
            var id = table.IdOf(slot);
            if (_behemoths.IsExemptRider(id)) continue;
            var cold = table.Cold(slot);
            if (cold is not { Medical: { Dead: false, Incapacitated: false } }) continue;
            var pos = table.Next[slot].Position;
            var off = (pos + new Vector3(0f, Chest, 0f)) - at;
            float d = off.Length();
            if (d > radius) continue;
            float share = AirMath.Falloff(d, radius);
            if (share <= 0.05f) continue;
            var away = d > 1e-3f ? off / d : Vector3.UnitY;
            Feel(id, pos, away, Math.Clamp(strength * (0.4f + 0.6f * share), 0.15f, 1f), knockDown && share >= 0.45f);
        }
    }

    /// <summary>A body felt a blast (Felt; for the host's active ragdoll). Display only: nothing in the simulation reads it.</summary>
    void Feel(CharacterId id, Vector3 feet, Vector3 away, float strength, bool down)
    {
        _felt.Enqueue(new Felt(++_feltSeq, id, feet, away, Math.Clamp(strength, 0f, 1f), down));
        while (_felt.Count > MaxFelt) _felt.Dequeue();
        Counters.Add(down ? "felt.down" : "felt.stagger");
    }

    /// <summary>How many felt blasts the view keeps (a big IED near a camp is felt by many).</summary>
    const int MaxFelt = 96;

    void Fx(Vector3 at, byte kind)
    {
        _fx.Enqueue(new Fx(++_fxSeq, at, kind));
        while (_fx.Count > KeepFx) _fx.Dequeue();
    }

    /// <summary>0.6.0: a line for the player's own screen (the frame's Notify), also kept in the report.</summary>
    void Say(bool bad, string text, string[] args)
    {
        _said.Enqueue((++_saidSeq, bad, text, args));
        while (_said.Count > 8) _said.Dequeue();
    }

    /// <summary>A line for the log and for the published report (the console's answer).</summary>
    void Note(string line)
    {
        Log.Line(line);
        _report.Enqueue(line);
        while (_report.Count > KeepReport) _report.Dequeue();
    }

    public static string V(Vector3 v) => $"({v.X:0},{v.Y:0},{v.Z:0})";

    #endregion
}
