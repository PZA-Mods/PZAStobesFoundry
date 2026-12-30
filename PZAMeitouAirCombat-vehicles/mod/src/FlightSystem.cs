// Stobe's Foundry by PZA: the aircraft (slice 1, 2026-12-25). Author: PZA. Licence: GPLv3 or later.
// User 2026-12-25: "we wanna do war thunder aerial combat ... and it gotta work with stobesfoundry anti air and all that".
// Simulation side (serial slow world, hashed; off unless Settings > Mods "Aircraft (test)" is on). Core\Flight.cs is the model; this file owns the craft:
//   spawn   a craft (Airframes.cs; the Duster first) on the ground under a pilot (a player character), who is seated by a character hold and placed every tick, as Meitou's
//           own sleigh does it; a craft in the air is not saved: the load puts the pilot on the ground below (Write / Read / Restore);
//   ground  the height under the path flown each tick (every Probe units), never the end point alone; wheels down gently = the landing roll,
//           else a crash; walls (Walls.Hit) along the same path;
//   unread  while the building collision ahead is still being read a wall test knows nothing, so the craft is steered and eased up to
//           ClearHeight over the ground (counted: plane.walls_unread, plane.walls_lift);
//   edge    past EdgeSoft from the map's centre the aim is taken over and points home.
// Units: the world's 10 to the metre here, SI in Flight. Flak treats a craft in the air as it does a drone (Mounts.Pick, AimAt.OfPlane).
using System.Diagnostics;
using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Carriers;
using Meitou.Simulation.Movement;

namespace PZA.AirCombat.Meitou;

/// <summary>An aircraft order: "spawn" (Pilot), "input" (the stick), "board" (Pilot takes the second seat of a craft standing
/// near), "leave" (everybody gets out; in the air only with Force), "remove".</summary>
public sealed record PlaneCommand(string Ask, int Plane = 0, CharacterId Pilot = default) : SimCommand
{
    /// <summary>"input": the direction the pilot points at (zero: none, fly level), throttle 0..1 and the keys -1..1.</summary>
    public Vector3 Aim { get; init; }
    public float Throttle { get; init; }
    public float Pitch { get; init; }
    public float Roll { get; init; }
    public float Yaw { get; init; }
    public bool Brake { get; init; }
    public bool Arcade { get; init; }
    public bool Force { get; init; }
    /// <summary>"spawn": which craft (Airframe.All), and already flying (AirStart over the ground).</summary>
    public int Kind { get; init; }
    public bool InAir { get; init; }
    /// <summary>"spawn": who sits in the second seat, when the craft has one.</summary>
    public CharacterId Second { get; init; } = CharacterId.None;   // a default id is slot 0, somebody
    /// <summary>"spawn": nobody in it, it circles by itself (something to shoot at). "input": the trigger.</summary>
    public bool Target { get; init; }
    public bool Fire { get; init; }
    /// <summary>"input": the rounds bend a little toward an enemy near the guns' line (Core\GroundFire.cs).</summary>
    public bool Help { get; init; }
    /// <summary>"input": the bomb button (a tap: one, held: the stick).</summary>
    public bool Drop { get; init; }
    /// <summary>"input": the bomb button lets rockets go (Core\AirRockets.cs).</summary>
    public bool Rockets { get; init; }
    /// <summary>"input", a jump jet: the pilot wants it on its jets, and there: ahead / back, left / right, up / down.</summary>
    public bool Hover { get; init; }
    public Vector3 Slide { get; init; }
    /// <summary>"strike": Pilot calls it, Aim is the spot, Kind a StrikeKind; Force: not from a vehicle, and at once (test runs). "recall": every strike goes home.
    /// "spawn": on the deck that is here, at its catapult. "deck": a deck at Aim (zero: over the leader's place, a ship's height over the ground), its speed in Speed; Force: every deck goes.</summary>
    public bool OnDeck { get; init; }
    public float Speed { get; init; }
}

/// <summary>A craft as the frame and the camera see it. Speed m/s, Above metres over the ground.</summary>
public readonly record struct PlaneView(int Id, Vector3 At, Quaternion Turn, Vector3 Velocity, CharacterId Pilot, float Speed, float Above, float Ground, float Throttle,
    float Load, float Health, bool Flying, bool Stalled, int Faction, int Kind)
{
    /// <summary>Rounds left in all guns, seconds until they are loaded again (0: loaded), firing now, and its rounds' hits and kills so far.</summary>
    public int Rounds { get; init; }
    /// <summary>A called air strike: it flies itself, nobody sits in it.</summary>
    public bool Strike { get; init; }
    public float Rearm { get; init; }
    public bool Firing { get; init; }
    /// <summary>How often its guns went off so far, and its tail gun.</summary>
    public int Volleys { get; init; }
    public int RearVolleys { get; init; }
    public int Hits { get; init; }
    public int Kills { get; init; }
    public float HealthFull { get; init; }
    /// <summary>A bomber: bombs left, seconds until they are loaded again, where one let go now would land (null: not flying, or none left), the rear gun firing.</summary>
    public int Bombs { get; init; }
    public float BombsRearm { get; init; }
    public Vector3? BombAt { get; init; }
    /// <summary>Rockets left, seconds until they are loaded again, where one would come down (null: the bomb is picked, none left, or out of reach), an enemy there.</summary>
    public int Rockets { get; init; }
    public float RocketsRearm { get; init; }
    public Vector3? RocketAt { get; init; }
    public bool RocketFoe { get; init; }
    public bool RearFiring { get; init; }
    /// <summary>Where the guns' line meets the ground or a wall (null: out of the rounds' reach, or not flying), and whether the aim help has an enemy.</summary>
    public Vector3? GunAt { get; init; }
    public bool GunFoe { get; init; }
    /// <summary>Who sits in the second seat.</summary>
    public CharacterId Second { get; init; }
    /// <summary>A jump jet: on its jets now, asked to be, and how far its pods are turned back (rad).</summary>
    public bool Hovering { get; init; }
    public bool HoverWanted { get; init; }
    public float Pods { get; init; }
    /// <summary>A helicopter's chin gun, off the nose (left positive) and up (rad).</summary>
    public float GunYaw { get; init; }
    public float GunPitch { get; init; }
}

/// <summary>A glowing round, and where a round struck (Kind 0 ground, 1 metal, 2 body, 3 wall); Size: PlaneFeel.</summary>
public readonly record struct RoundView(int Id, Vector3 At, Vector3 Velocity, byte Size = 0);
/// <summary>Any round in the air, glowing or not, and the craft that fired it: for the sound of those that pass close.</summary>
public readonly record struct RoundPath(int Id, int Plane, Vector3 At, Vector3 Velocity);
public readonly record struct RoundHit(long Seq, Vector3 At, byte Kind, byte Size = 0);

public sealed partial class Planes
{
    public static readonly CarrierId Owner = CarrierId.Of("pza.aircombat", 2);
    public const int MaxPlanes = 4;
    /// <summary>A line on the player's screen (true: a refusal, in red), its English text and what goes into it.</summary>
    public Action<bool, string, string[]> Say { get; set; } = (_, _, _) => { };
    public const string NoPilot = "Select one of your own characters first: awake, and no animal", PilotBusy = "The pilot is held, seated or carrying someone: free them first", TooMany = "{1} aircraft are here already: take one away first",
        InWater = "The pilot stands in the water: go to dry ground, or start in the air", NoGround = "The ground ahead is not loaded yet: try again in a moment", NoSecond = "Nobody took the second seat: that character is held, down or too far away";
    /// <summary>Units to the metre.</summary>
    public const float U = 10f;
    public const int MaxRounds = 600;
    /// <summary>A start in the air: metres over the ground, and the share of the top speed (never under 1.5 times the stall).</summary>
    public const double AirStart = 300, AirStartSpeed = 0.7;
    /// <summary>How far the chair clip's root lies under the hips (u; not yet seen in game).</summary>
    public const float HipHeight = 5f;
    /// <summary>The path's ground probes (u), the walls' look ahead (s), the height kept over unread land (m) and the lift that eases it there (m/s).</summary>
    const float Probe = 8f, LookAhead = 0.5f;
    public const double ClearHeight = 45, ClearLift = 6;
    /// <summary>The world's soft edge (m from the centre; the map's half is 14.7 km) and a zone's size (u).</summary>
    public const double EdgeSoft = 14000;
    /// <summary>The soft edge for a speed: a faster craft needs more room to turn (12 km out for the Ram, 14 for the Duster).</summary>
    public static double EdgeFor(double v) => EdgeSoft - Math.Clamp((v - 42) * 12, 0, 3000);
    const float Zone = 4608f;

    sealed class Plane
    {
        public int Id, Faction, Slot, Kind;
        public Airframe Frame => Airframe.Of(Kind);
        public float Gear => Frame.Gear;
        public CharacterId Pilot = CharacterId.None, Second = CharacterId.None;   // a default id is slot 0, somebody: until 0.40.1 the seat counted as taken when the craft was put up
        public FlightState S;
        public bool Flying, WasStalled, Brake, Arcade = true;
        public double Throttle, Pitch, Roll, Yaw, Slope, Ground;
        public Vector3 Aim, At, Velocity, Launch;
        public Quaternion Turn = Quaternion.Identity;
        public CharacterHold Hold = new(Owner), SecondHold = new(Owner);
        public float Health = 100f, NoseNow, Sink, Cool, Rearm;
        public int Rounds, Hits, Kills;
        public long Shots, RocketShots;
        public (double X, double Y, double Z) Lean;
        /// <summary>An air strike's own pilot (Core\StrikePilot.cs); nobody sits in it.</summary>
        public StrikeRun? Run;
        /// <summary>Who called it: the hits are theirs while they live.</summary>
        public CharacterId Caller;
        public bool Recalled;
        /// <summary>Somebody works its weapons: a person, or the strike's pilot.</summary>
        public bool Crewed => !Pilot.IsNone || Run is not null;
        public bool Auto, Fire, Firing, Drop, RearFiring;
        /// <summary>How often the guns and the tail gun went off (each time all their barrels), for the sound.</summary>
        public int Volleys, RearVolleys;
        public BombRack Rack;
        /// <summary>A test run's own pilot (Core\DeckPilot.cs).</summary>
        public DeckPilot.Leg Leg;
        public RocketRack Rails;
        public bool RocketsPicked;
        public Vector3? RocketAt;
        public (Walker Who, float Share)? RocketFoe;
        public bool Hovering, HoverWanted;
        public HoverState Jet = new() { Pods = Hover.PodsBack };
        public Vector3 Slide;
        /// <summary>Hovering: how far the nose stands up or down after the aim (rad).</summary>
        public float AimNose;
        /// <summary>A helicopter's chin gun, off the nose and up (rad).</summary>
        public float GunYaw, GunPitch;
        public RearGunner Rear;
        public Vector3? BombAt, GunAt;
        public bool Help;
        public (Walker Who, float Share)? Foe;
        public Spell Tally;
        public (int X, int Z) ZoneAt;
        public int Zones, AirTicks;
        public double TopSpeed, MostLoad;
        /// <summary>The deck its wheels stand on (0: none), the catapult's pull and the wire's while they have it (m/s^2, 0: not), and that it came down on this deck and can still take a wire.</summary>
        public int Deck;
        public double Throw, Wire;
        public bool Hook;
        /// <summary>How it crashed (CrashRules).</summary>
        public Impact Struck;
    }

    /// <summary>What became of the rounds of one spell of firing, for the log: how many are still out, where they ended and how near an enemy.</summary>
    struct Spell
    {
        public int Fired, Out, Ground, Wall, Body, Metal, Helped, Near, Others, Down, Limbs, Heads, Dead;
        public float Nearest, Other;
        public Vector3 FirstWall;
    }

    readonly List<Plane> _planes = [];
    int _next;
    /// <summary>Pilots who were in the air when the game was saved: where the seat was, to put them down after the load.</summary>
    readonly List<Vector3> _restore = [];
    long _ticks, _cost, _hitSeq;
    readonly List<AirRound> _rounds = [];
    readonly Queue<RoundHit> _hits = [];
    int _nextRound;

    /// <summary>The craft a button means: the selected character's, else the first one here; 0: none.</summary>
    public static int Mine(IReadOnlyList<PlaneView> planes, CharacterId who)
    {
        foreach (var p in planes) if (!who.IsNone && (p.Pilot == who || p.Second == who)) return p.Id;
        foreach (var p in planes) if (!p.Strike) return p.Id;   // a called strike is nobody's to fill up or take away
        return 0;
    }

    public int Count => _planes.Count;
    Plane? Find(int id) => _planes.FirstOrDefault(p => p.Id == id);
    /// <summary>Seated in a craft, in either seat: the craft takes the hits (one health number for now), not the body in it.</summary>
    public bool Pilots(CharacterId id)
    {
        foreach (var p in _planes) if (p.Pilot == id || p.Second == id && !id.IsNone) return true;
        return false;
    }

    public void Command(World world, PlaneCommand c, Action<string> note)
    {
        switch (c.Ask)
        {
            case "spawn": Spawn(world, c, note); break;
            case "input" when Find(c.Plane) is { } p:
                p.Aim = AirMath.Ok(c.Aim) ? c.Aim : Vector3.Zero;
                p.Throttle = Unit(c.Throttle, 0);
                (p.Pitch, p.Roll, p.Yaw) = (Unit(c.Pitch, -1), Unit(c.Roll, -1), Unit(c.Yaw, -1));
                (p.Brake, p.Arcade, p.Fire, p.Drop, p.Help) = (c.Brake, c.Arcade, c.Fire, c.Drop, c.Help);
                p.RocketsPicked = c.Rockets && p.Frame.Rockets is not null;
                (p.HoverWanted, p.Slide) = ((c.Hover || p.Frame.Heli is not null) && p.Frame.Hovers, new Vector3((float)Unit(c.Slide.X, -1), (float)Unit(c.Slide.Y, -1), (float)Unit(c.Slide.Z, -1)));
                break;
            case "strike": CallStrike(world, c, note); break;
            case "recall":
                foreach (var q in _planes) if (q.Run is not null) { q.Recalled = true; Counters.Add("strike.recalled"); note($"plane {q.Id}: the strike is called back"); }
                break;
            case "deck": PutDeck(world, c, note); break;
            case "circuit" when Find(c.Plane) is { } p && Moored is not null: p.Leg = DeckPilot.Leg.Off; note($"plane {p.Id}: flies a circuit by itself"); break;
            case "ground":
            {
                bool stands = world.Walkability.TryStand(c.Aim.X, c.Aim.Z, c.Aim.Y, out float standY);
                note($"ground at {AirSystem.V(c.Aim)}: {world.Walkability.GroundHeight(c.Aim.X, c.Aim.Z, c.Aim.Y):0.0}, top {world.Walkability.GroundHeight(c.Aim.X, c.Aim.Z):0.0}, terrain {world.Walkability.TerrainHeight(c.Aim.X, c.Aim.Z):0.0}, stands {stands} {standY:0.0}");
                break;
            }
            case "aloft" when Find(c.Plane) is { } p && p.Flying: p.S.H = p.Ground / U + Math.Clamp(c.Speed, 50, 1500); break;   // test runs only
            case "ship": PutShip(world, c, note); break;
            case "aboard": Boat(world, c, true, note); break;
            case "ashore": Boat(world, c, false, note); break;
            case "board": Board(world, Find(c.Plane), c.Pilot, note); break;
            case "resupply" when Find(c.Plane) is { } p: Resupply(p, note); break;
            case "leave" when Find(c.Plane) is { } p:
                if (!c.Force && (p.Flying || p.S.V > 5)) { Counters.Add("plane.refused.leave"); note($"plane {p.Id}: land and stop first (or Shift + Enter to bail out)"); }
                else Remove(world, p, note);
                break;
            case "bail" when Find(c.Plane) is { } p:
                if (!p.Flying && p.S.V < 5) Remove(world, p, note);
                else
                {
                    Release(world, p, note);
                    Counters.Add("plane.bailed");
                    note($"plane {p.Id}: crew bailed out at {p.At.Y / U:0} m, {p.S.V * 3.6:0} km/h");
                }
                break;
            case "remove" when Find(c.Plane == 0 && _planes.Count > 0 ? _planes[0].Id : c.Plane) is { } p: Remove(world, p, note); break;
            default:
                Counters.Add("plane.refused");
                note($"plane {c.Ask} {c.Plane}: no such craft");
                break;
        }
    }

    /// <summary>Guns, tail gun and bombs full, the hull whole, in the air or on the ground: the button and the key now, an airfield or a ground crew later.</summary>
    static void Resupply(Plane p, Action<string> note)
    {
        if (p.Health <= 0) return;   // it is coming down already
        string had = $"{p.Rounds} round(s), {p.Rack.Left} bomb(s), {p.Rails.Left} rocket(s), hull {p.Health:0} of {p.Frame.Health:0}";
        PZA.AirCombat.Meitou.Resupply.Fill(p.Frame, ref p.Rounds, ref p.Rearm, ref p.Rear, ref p.Rack, ref p.Rails, ref p.Health);
        Counters.Add("plane.resupplied");
        note($"plane {p.Id}: resupplied (it had {had})");
    }

    void Remove(World world, Plane p, Action<string> note)
    {
        Release(world, p, note);
        _planes.Remove(p);
        Counters.Add("plane.removed");
        note($"plane {p.Id}: removed; {Flown(p)}");
    }

    // ---------------------------------------------------------------- decks (Core\Deck.cs)

    readonly List<Deck> _decks = [];
    int _nextDeck;
    public IReadOnlyList<Deck> Decks => _decks;
    Deck? DeckOf(Plane p) => p.Deck == 0 ? null : _decks.FirstOrDefault(d => d.Id == p.Deck);

    /// <summary>One deck at a time for now: the ship itself is not in the game yet, so this is for trying the wheels out.</summary>
    void PutDeck(World world, PlaneCommand c, Action<string> note)
    {
        TakeShip(world, note, quiet: true);
        if (c.Force) { Counters.Add("deck.removed"); note("deck: gone"); return; }
        int slot = world.Characters.TryResolveNext(c.Pilot, out int ps) ? ps : AirSystem.Leader(world);
        var at = c.Aim;
        double yaw = slot >= 0 ? world.Characters.Next[slot].Yaw : 0;
        if (at == default && slot >= 0)
        {
            at = world.Characters.Next[slot].Position;
            float ground = world.Walkability.TerrainHeight(at.X, at.Z);
            at.Y = MathF.Max(float.IsFinite(ground) ? ground : at.Y, Water) + DeckShape.ElderOver;
        }
        if (at == default || !AirMath.Ok(at)) { Counters.Add("deck.refused"); note("deck: nowhere to put it"); return; }
        var deck = new Deck(++_nextDeck, DeckShape.Elder, at, yaw, c.Speed);
        _decks.Add(deck);
        Counters.Add("deck.put");
        note($"deck {deck.Id}: {deck.Shape.Word} at {AirSystem.V(at)}, heading {deck.Yaw * 180 / Math.PI:0} deg, {deck.Speed:0.0} m/s");
    }

    /// <summary>The ground under a craft's wheels: a deck, else what the world has there (GroundUnder).</summary>
    float Floor(World world, float x, float z, float wheels, out bool wet, out Deck? deck)
    {
        deck = null;
        foreach (var d in _decks) if (d.Under(x, z, wheels) && (deck is null || d.At.Y > deck.At.Y)) deck = d;
        if (deck is null) return GroundUnder(world, x, z, wheels, out wet);
        wet = false;
        return deck.At.Y;
    }

    /// <summary>The first thing standing on a deck that a craft's body or its wings meet on this way; -1: none. <paramref name="dt"/>: the decks have moved on already this tick.</summary>
    float DeckWall(Plane p, Vector3 from, Vector3 to, float dt)
    {
        float first = -1f;
        foreach (var d in _decks)
        {
            var moved = new Vector3((float)(d.Way.X * dt * U), 0, (float)(d.Way.Z * dt * U));
            void Look(Vector3 off) { float t = d.Meets(from + moved + off, to + off); if (t >= 0f && (first < 0f || t < first)) first = t; }
            Look(Vector3.Zero);
            foreach (var w in p.Frame.Wing) Look(Vector3.Transform(w, p.Turn));
        }
        return first;
    }

    static double Unit(float v, double lo) => float.IsFinite(v) ? Math.Clamp(v, lo, 1) : 0;
    static string Flown(Plane p) => $"top {p.TopSpeed * 3.6:0} km/h, most {p.MostLoad:0.0} g, {p.Zones} zone crossing(s)";

    /// <summary>Why the character in <paramref name="slot"/> cannot take a seat; null: they can.</summary>
    static string? Unfit(World world, int slot, out CharacterCold cold)
    {
        cold = null!;
        if (slot < 0 || world.Characters.Cold(slot) is not { IsPlayer: true, Animal: null, Medical: { Dead: false, Incapacitated: false } } who) return "is no conscious player character";
        cold = who;
        return who.ModHold is not null || who.Aboard is not null || !who.CarriedBy.IsNone || !who.Carrying.IsNone || who.InSomething != global::Meitou.Simulation.Locks.HeldState.None
            ? "is held, seated or carrying someone" : null;
    }

    /// <summary>How near the craft the second person must stand to get in (u).</summary>
    public const float BoardReach = 400f;

    /// <summary>A second person gets in: a craft with a free second seat and a pilot, standing still (or just put up, <paramref name="start"/>), near them.</summary>
    void Board(World world, Plane? p, CharacterId who, Action<string> note, bool start = false)
    {
        string? why = p is null ? "no such craft" : p.Frame.Second is null ? $"the {p.Frame.Spec.Name} has one seat" : !p.Second.IsNone ? "the second seat is taken" : p.Pilot.IsNone ? "it has no pilot"
            : !start && (p.Flying || p.S.V > 2) ? "it must stand still on the ground" : null;
        int slot = world.Characters.TryResolveNext(who, out int s) ? s : -1;
        CharacterCold? cold = null;
        if (why is null && Unfit(world, slot, out cold) is { } unfit) why = "the second person " + unfit;
        if (why is null)
        {
            var at = world.Characters.Next[slot].Position;
            var by = start ? p!.Launch : p!.At;
            if (!(new Vector2(at.X - by.X, at.Z - by.Z).Length() < BoardReach)) why = $"the second person stands more than {BoardReach / U:0} m away";
        }
        if (why is not null) { Counters.Add("plane.refused.board"); note("nobody in the second seat: " + why); Say(true, NoSecond, []); return; }
        SeatHold.Sit(world, slot);
        cold!.ModHold = p!.SecondHold;
        p.Second = world.Characters.IdOf(slot);
        Counters.Add("plane.boarded");
        note($"plane {p.Id}: {cold.Name} sits in the second seat");
    }

    void Spawn(World world, PlaneCommand c, Action<string> note)
    {
        void No(string why, string told) { Counters.Add("plane.refused.spawn"); note("plane refused: " + why); Say(true, told, [MaxPlanes.ToString()]); }
        if (c.Target) { SpawnTarget(world, c, note, No); return; }
        var table = world.Characters;
        int slot = table.TryResolveNext(c.Pilot, out int ps) ? ps : AirSystem.Leader(world);
        if (Unfit(world, slot, out var cold) is { } unfit) { No("the pilot " + unfit, cold is null ? NoPilot : PilotBusy); return; }
        if (_planes.Count >= MaxPlanes) { No($"{MaxPlanes} craft already", TooMany); return; }
        var frame = Airframe.Of(c.Kind);
        var feet = table.Next[slot].Position;
        GroundUnder(world, feet.X, feet.Z, feet.Y, out bool swims);
        bool onShip = Moored is { } home && Stands(world, slot, home);   // somebody on her deck gets the craft at her catapult
        if (!c.InAir && !c.OnDeck && !onShip && swims) { No("the pilot stands in the water", InWater); return; }
        float yaw = table.Next[slot].Yaw;
        if (onShip) Counters.Add("plane.from_ship");
        var ship = (c.OnDeck || onShip) && !c.InAir ? _decks.FirstOrDefault() : null;
        if (c.OnDeck && ship is null) { No("no deck here", NoGround); return; }
        // on a runway, or right beside it: at its nearer end, looking down it (2026-12-26)
        var stand = feet;
        if (ship is not null)
        {
            // at the catapult; behind it when somebody stands there
            var line = ship.Shape.Track;
            var spot = line.From;
            for (int k = 0; k < MaxPlanes && _planes.Any(q => (new Vector2(q.At.X, q.At.Z) - Flat(ship.Place(spot))).Length() < 200f); k++) spot -= line.Way * 220f;
            (stand, yaw) = (ship.Place(spot), (float)ship.TrackHeading);
        }
        else if (!c.InAir && Runway.Nearest(Runways.Of(world), feet.X, feet.Z, 100f) is { } strip)
        {
            (stand, yaw) = strip.Start(feet.X, feet.Z, at => _planes.Any(q => Vector3.DistanceSquared(q.At with { Y = 0 }, at with { Y = 0 }) < 240f * 240f));
            stand.Y = world.Walkability.TerrainHeight(stand.X, stand.Z) is var ground && float.IsFinite(ground) ? ground : stand.Y;
            Counters.Add("plane.on_runway");
        }
        var p = new Plane
        {
            Kind = Airframe.Kind(c.Kind), Id = ++_next, Faction = cold.Faction, Slot = slot, Pilot = table.IdOf(slot), Launch = feet,
            S = new FlightState { X = stand.X / U, Z = stand.Z / U, H = (stand.Y + frame.Gear) / U, Chi = Flight.Wrap(yaw), N = 1 },
        };
        p.Ground = stand.Y;
        p.Deck = ship?.Id ?? 0;
        PZA.AirCombat.Meitou.Resupply.Fill(frame, ref p.Rounds, ref p.Rearm, ref p.Rear, ref p.Rack, ref p.Rails, ref p.Health);
        p.ZoneAt = ZoneOf(stand);
        p.HoverWanted = frame.Hovers && !c.InAir;   // on the ground it stands on its pods, ready to rise
        p.Jet.Pods = p.HoverWanted ? 0 : Hover.PodsBack;
        if (c.InAir)
        {
            double fast = Math.Max(AirStartSpeed * frame.Spec.Top, 1.5 * frame.Spec.Stall());
            (p.S.H, p.S.V, p.Flying, p.Throttle) = (p.S.H + AirStart, fast, true, 1);
            p.Velocity = new Vector3((float)Math.Sin(p.S.Chi), 0, (float)Math.Cos(p.S.Chi)) * (float)(fast * U);
            OnRotor(p);
            Counters.Add("plane.air_start");
        }
        SeatHold.Sit(world, slot);
        cold.ModHold = p.Hold;
        Pose(p, 0);
        _planes.Add(p);
        if (!c.Second.IsNone && frame.Second is not null) Board(world, p, c.Second, note, start: true);
        Counters.Add("plane.spawned");
        note($"plane {p.Id}: a {frame.Spec.Name} for {cold.Name} at {AirSystem.V(p.At)}{(c.InAir ? " in the air" : "")}, stall {frame.Spec.Stall() * 3.6:0} km/h, top {frame.Spec.Top * 3.6:0} km/h");
    }

    // ---------------------------------------------------------------- air strikes (Core\StrikePilot.cs)

    public const string StrikeComes = "Air strike on its way: {1}, about {2} s", StrikeHeld = "The strike held its fire: your people are too near the spot", StrikeWait = "No air strike yet: {1} s to go",
        StrikeVehicle = "Get into a vehicle first: its radio calls the strike", StrikeFar = "That spot is too far away for a strike", StrikeLost = "The strike craft was shot down";
    /// <summary>How far the nearest of this faction's own people and friends is from a place, and whether somebody sits in a vehicle.</summary>
    public Func<World, Vector3, int, float> NearFriend { get; set; } = (_, _, _) => float.PositiveInfinity;
    public Func<World, CharacterId, bool> Rides { get; set; } = (_, _) => false;
    float _strikeWait;
    public float StrikeReady => _strikeWait;

    void CallStrike(World world, PlaneCommand c, Action<string> note)
    {
        void No(string why, string told, params string[] args) { Counters.Add("strike.refused." + why); note("strike refused: " + why); Say(true, told, args); }
        int slot = world.Characters.TryResolveNext(c.Pilot, out int ps) ? ps : -1;
        if (slot < 0 || world.Characters.Cold(slot) is not { IsPlayer: true, Animal: null, Medical: { Dead: false, Incapacitated: false } } who) { No("caller", NoPilot); return; }
        if (!c.Force && !Rides(world, c.Pilot)) { No("no_vehicle", StrikeVehicle); return; }
        if (!c.Force && _strikeWait > 0) { No("wait", StrikeWait, MathF.Ceiling(_strikeWait).ToString("0")); return; }
        if (_planes.Count >= MaxPlanes) { No("too_many", TooMany, MaxPlanes.ToString()); return; }
        var from = world.Characters.Next[slot].Position;
        if (!AirMath.Ok(c.Aim) || !(Vector2.Distance(Flat(c.Aim), Flat(from)) <= StrikePilot.Reach)) { No("far", StrikeFar); return; }
        float at = world.Walkability.TerrainHeight(c.Aim.X, c.Aim.Z);
        if (!float.IsFinite(at)) { No("ground", NoGround); return; }
        var spot = c.Aim with { Y = MathF.Max(at, Water) };
        var kind = (StrikeKind)Math.Clamp(c.Kind, 0, 2);
        int craft = Airframe.Find(StrikePilot.Craft(kind));
        var spec = Airframe.Of(craft).Spec;
        // sideways to the caller's line of sight, from the end that lies nearer the middle of the map (the edge turns craft back)
        double way = StrikePilot.WayFor(from, spot, Vector3.Zero);
        var back = new Vector3((float)Math.Sin(way), 0, (float)Math.Cos(way)) * -StrikePilot.Start(spec);
        var start = spot + back;
        float top = spot.Y;
        for (int k = 0; k <= 40; k++) if (world.Walkability.TerrainHeight(spot.X + back.X * k / 40, spot.Z + back.Z * k / 40) is var h && float.IsFinite(h) && k >= 30) top = MathF.Max(top, h);
        float under = world.Walkability.TerrainHeight(start.X, start.Z);
        var p = new Plane
        {
            Kind = craft, Id = ++_next, Faction = who.Faction, Slot = slot, Launch = from, Flying = true, Throttle = 1, Help = true, RocketsPicked = kind == StrikeKind.Rockets,
            Ground = float.IsFinite(under) ? MathF.Max(under, Water) : spot.Y, Caller = c.Pilot, Run = StrikePilot.Call(kind, spot, way, StrikePilot.Passes),
            S = new FlightState { X = start.X / U, Z = start.Z / U, H = (top + (kind == StrikeKind.Bombs ? StrikePilot.Level : StrikePilot.High)) / U, Chi = Flight.Wrap(way), V = StrikePilot.Cruise(spec), N = 1 },
        };
        PZA.AirCombat.Meitou.Resupply.Fill(p.Frame, ref p.Rounds, ref p.Rearm, ref p.Rear, ref p.Rack, ref p.Rails, ref p.Health);
        Pose(p, 0);
        p.Velocity = back * (-(float)p.S.V * U / back.Length());
        p.ZoneAt = ZoneOf(p.At);
        _planes.Add(p);
        _strikeWait = StrikePilot.Wait;
        Counters.Add("strike.called");
        note($"plane {p.Id}: a {spec.Name} comes for {who.Name}: {kind} at {AirSystem.V(spot)}, from {AirSystem.V(p.At)}, heading {way * 180 / Math.PI:0} deg, about {StrikePilot.Eta(spec):0} s");
        Say(false, StrikeComes, [spec.Name, StrikePilot.Eta(spec).ToString("0")]);
    }

    /// <summary>The strike's pilot does his tick; false: the craft is out of sight and goes.</summary>
    bool FlyStrike(World world, Plane p, float dt, Action<string> note)
    {
        var run = p.Run!.Value;
        var was = run;
        p.Slot = world.Characters.TryResolveNext(p.Caller, out int caller) ? caller : -1;
        var g = run.Kind == StrikeKind.Rockets && p.Frame.Rockets is { } rockets ? rockets.Fly : p.Frame.Guns;
        int left = run.Kind switch { StrikeKind.Guns => p.Rearm > 0 ? 0 : p.Rounds, StrikeKind.Rockets => p.Rails.Rearm > 0 ? 0 : p.Rails.Left, _ => p.Rack.Rearm > 0 ? 0 : p.Rack.Left };
        var line = Vector3.Transform(GroundFire.Line(g).Dir, p.Turn);
        var ask = StrikePilot.Fly(ref run, p.Frame.Spec, g, new StrikeSense(p.At, p.Velocity, p.S.V, p.Health / p.Frame.Health, left, line, p.BombAt,
            (x, z) => MathF.Max(world.Walkability.TerrainHeight(x, z), Water), at => NearFriend(world, at, p.Faction), p.Recalled), dt);
        (p.Aim, p.Throttle, p.Brake, p.Fire, p.Drop) = (ask.Aim, ask.Throttle, ask.Brake, ask.Fire, ask.Drop);
        p.Run = run;
        if (run.Now != was.Now) { Counters.Add("strike." + run.Now.ToString().ToLowerInvariant()); note($"plane {p.Id}: strike, {run.Now} at {AirSystem.V(p.At)}, {p.S.V * 3.6:0} km/h, pass {run.Passes} of {run.Asked}, {left} left{(run.Early ? ", turned back early" : "")}"); }
        if (run.Held > was.Held)
        {
            Counters.Add("strike.held");
            note($"plane {p.Id}: held its fire: a friend within {StrikePilot.Safe(run.Kind) / U:0} m of the spot");
            Say(true, StrikeHeld, []);
        }
        return run.Now != StrikeRun.Leg.Gone;
    }

    /// <summary>A craft with nobody in it, circling where the leader stands (600 m ahead): something to shoot at. It belongs to no faction.</summary>
    void SpawnTarget(World world, PlaneCommand c, Action<string> note, Action<string, string> no)
    {
        int slot = world.Characters.TryResolveNext(c.Pilot, out int ps) ? ps : AirSystem.Leader(world);
        if (slot < 0) { no("no character to put it near", NoPilot); return; }
        if (_planes.Count >= MaxPlanes) { no($"{MaxPlanes} craft already", TooMany); return; }
        var frame = Airframe.Of(c.Kind);
        var near = _planes.FirstOrDefault(q => q.Pilot == world.Characters.IdOf(slot));
        var at = near?.At ?? world.Characters.Next[slot].Position;
        double chi = near?.S.Chi ?? world.Characters.Next[slot].Yaw;
        float x = at.X + (float)Math.Sin(chi) * 6000f, z = at.Z + (float)Math.Cos(chi) * 6000f, ground = world.Walkability.TerrainHeight(x, z);
        if (!float.IsFinite(ground)) { no("no ground there", NoGround); return; }
        ground = MathF.Max(ground, Water);
        var p = new Plane
        {
            Kind = Airframe.Kind(c.Kind), Id = ++_next, Faction = -1, Slot = -1, Pilot = CharacterId.None, Auto = true, Flying = true, Throttle = 1, Health = frame.Health,
            Ground = ground, S = new FlightState { X = x / U, Z = z / U, H = Math.Max(ground / U + AirStart, at.Y / U), Chi = Flight.Wrap(chi + Math.PI / 2), V = 0.6 * frame.Spec.Top, N = 1 },
        };
        OnRotor(p);
        Pose(p, 0);
        p.ZoneAt = ZoneOf(p.At);
        _planes.Add(p);
        Counters.Add("plane.target_spawned");
        note($"plane {p.Id}: a {frame.Spec.Name} with nobody in it circles at {AirSystem.V(p.At)}, a target");
    }

    static (int X, int Z) ZoneOf(Vector3 at) => ((int)MathF.Floor(at.X / Zone), (int)MathF.Floor(at.Z / Zone));

    /// <summary>What a round met: the share of the way, what it was (the kinds of RoundHit), how many it hurt and brought down, how far it ended from the nearest enemy (u).</summary>
    public readonly record struct Met(float U, byte Kind, int Hurt, int Down, float Near)
    {
        /// <summary>Of those it hurt: limbs taken off, heads, dead; and how far it ended from somebody of another side it was not meant for.</summary>
        public int Limbs { get; init; }
        public int Heads { get; init; }
        public int Dead { get; init; }
        public float Other { get; init; } = float.PositiveInfinity;
    }

    /// <summary>What a round meets between two points that is not a craft, at most <paramref name="before"/> of the way on; the damage is done. Null: nothing.</summary>
    public delegate Met? Strike(Vector3 a, Vector3 b, float before, in AirRound round);

    /// <summary>The guns' ground side: the enemy the aim help works for (<paramref name="help"/>: it is on), and where the guns' line comes down.</summary>
    public delegate ((Walker Who, float Share)? Foe, Vector3? At) GroundLook(Vector3 from, Vector3 own, Vector3 line, GunSet guns, int faction, bool help);

    /// <summary>A craft is gone: where, who sat in it (already put down), how it met what it met, its way (u/s) and its mass (kg).</summary>
    public delegate void Crash(Vector3 at, CharacterId pilot, CharacterId second, Impact impact, Vector3 velocity, double mass, string who);

    /// <summary>A bomb or a rocket let go at <paramref name="from"/>, <paramref name="since"/> s before this tick's end.</summary>
    public delegate void BombAway(Vector3 from, Vector3 vel, int slot, float since, ShellSpec spec);

    /// <summary>One slow-world step of every craft. <paramref name="crash"/> is the small blast of a crash, <paramref name="others"/> the flyers that are no
    /// aircraft (the rear gun shoots at them too).</summary>
    public void Step(World world, float dt, Action<string> note, Crash crash, Strike strike, GroundLook look, BombAway bomb, Func<IEnumerable<(Vector3 At, Vector3 Vel, int Faction)>> others)
    {
        Restore(world, note);
        _strikeWait = MathF.Max(0f, _strikeWait - dt);
        foreach (var d in _decks)
        {
            d.Move(dt);
            if (d.Speed > 0 && Math.Max(Math.Abs(d.At.X), Math.Abs(d.At.Z)) / U > EdgeSoft) { d.Speed = 0; Counters.Add("deck.edge"); note($"deck {d.Id}: stops at the world's edge"); }
        }
        StepShip(world, note);
        if (_planes.Count == 0 && _rounds.Count == 0) return;
        long t0 = Stopwatch.GetTimestamp();
        for (int i = _planes.Count - 1; i >= 0; i--)
        {
            var p = _planes[i];
            if (p.Run is not null && p.Health > 0 && !FlyStrike(world, p, dt, note)) { Remove(world, p, note); continue; }
            if (StepOne(world, p, dt, note)) { LayGun(p, dt); LookDown(p, look); Shoot(p, dt, note); DropBombs(world, p, dt, note, bomb); FireRockets(p, dt, note, bomb); continue; }
            // gone: the pilot is put down first, then the wreck bursts
            var (pilot, second) = (p.Pilot, p.Second);
            Release(world, p, note);
            _planes.RemoveAt(i);
            Counters.Add("plane.crashed");
            note($"plane {p.Id}: crashed at {AirSystem.V(p.At)}; {Flown(p)}");
            if (AirMath.Ok(p.At)) crash(p.At, pilot, second, p.Struck, p.Velocity, p.Frame.Spec.Mass, $"plane {p.Id}");
        }
        foreach (var p in _planes) if (p.Frame.Rear is { } gun) ShootBack(p, gun, dt, note, others);
        StepRounds(dt, note, strike);
        // the cost is measured, not simulated: it goes to the log only
        _cost += Stopwatch.GetTimestamp() - t0;
        if (++_ticks % 300 == 0)
        {
            Log.Line($"planes: {_planes.Count} craft, {_cost * 1000.0 / Stopwatch.Frequency / 300:0.000} ms a tick over the last 300"
                     + string.Concat(_planes.Select(p => $"; plane {p.Id} {p.Frame.Word} {(p.Flying ? "flying" : "rolling")} {p.S.V * 3.6:0} km/h, {p.S.N:0.0} g, {(p.At.Y - p.Ground) / U:0} m up, turn {TurnNow(p):0} deg/s, {p.Zones} zones")));
            _cost = 0;
        }
    }

    static double TurnNow(Plane p) => p.Flying ? Flight.G * p.S.N * Math.Sin(p.S.Bank) / Math.Max(1, p.S.V * Math.Cos(p.S.Gamma)) * 180 / Math.PI : 0;

    /// <summary>One craft's tick; false when it crashed.</summary>
    bool StepOne(World world, Plane p, float dt, Action<string> note)
    {
        var c = p.Frame.Spec;
        float gear = p.Gear;
        var table = world.Characters;
        CharacterCold? cold = null, mate = null;
        if (!p.Second.IsNone)
        {
            bool here = table.TryResolveNext(p.Second, out int slot) && (mate = table.Cold(slot)) is not null;
            if (!here || mate!.ModHold != p.SecondHold || mate.Medical is not { Dead: false, Incapacitated: false })
            {
                Counters.Add("plane.second_lost");
                note($"plane {p.Id}: nobody in the second seat any more");
                Out(world, p, false, note);
                mate = null;
            }
            else SeatHold.Keep(world, slot);
        }
        if (!p.Pilot.IsNone)
        {
            bool here = table.TryResolveNext(p.Pilot, out int slot) && (cold = table.Cold(slot)) is not null;
            if (!here || cold!.ModHold != p.Hold || cold.Medical is not { Dead: false, Incapacitated: false })
            {
                Counters.Add("plane.pilot_lost");
                note($"plane {p.Id}: the pilot is {(!here ? "gone" : cold!.ModHold != p.Hold ? "held by something else" : "down")}; {(mate is null ? "nobody flies it" : mate.Name + " takes the stick")}");
                Out(world, p, true, note);
                cold = null;
                if (mate is not null)
                {
                    // the second person moves over: the craft flies on
                    (p.Pilot, p.Second, p.Hold, p.SecondHold, cold, mate) = (p.Second, CharacterId.None, p.SecondHold, p.Hold, mate, null);
                    if (table.TryResolveNext(p.Pilot, out int now)) p.Slot = now;
                    Counters.Add("plane.stick_taken");
                }
            }
            else SeatHold.Keep(world, slot);
        }
        if (p.Leg != DeckPilot.Leg.None && Moored is { } her)
        {
            var was = p.Leg;
            (p.Aim, p.Throttle, p.Brake) = DeckPilot.Fly(ref p.Leg, her, p.At, p.Velocity, p.S.V, p.Flying, c, p.Gear);
            if (p.Leg != was) note($"plane {p.Id}: circuit, {p.Leg} at {AirSystem.V(p.At)}, {p.S.V * 3.6:0} km/h");
        }
        bool flown = !p.Pilot.IsNone || (p.Auto || p.Run is not null) && p.Health > 0;
        double throttle = flown ? p.Throttle : 0;
        var from = p.At;
        (double X, double Y, double Z)? aim = p.Aim.LengthSquared() > 1e-6f ? (p.Aim.X, p.Aim.Y, p.Aim.Z) : null;

        if (p.Flying && p.Hovering && !flown && p.Frame.Heli is null)
        {
            // nobody at the stick: the jets die, it falls on its wings
            Counters.Add("plane.jets_died");
            LeaveJets(p);
        }
        if (!p.Flying && p.HoverWanted && flown && p.Slide.Y > 0)
        {
            // straight up off the skids with a weighted rotor/jet spool instead of an instant jump
            Leave(p);
            (p.Flying, p.Hovering, p.AirTicks, p.Slope) = (true, true, 0, 0);
            p.Jet = Hover.From(p.S) with { Pods = p.Jet.Pods, Vy = 0.35 };
            Counters.Add("plane.hover_takeoff");
            note($"plane {p.Id}: up on its {(p.Frame.Heli is null ? "jets" : "rotor")}");
        }
        if (!p.Flying)
        {
            if (p.Frame.Hovers) p.Jet.Pods += Math.Clamp((p.HoverWanted ? 0 : Hover.PodsBack) - p.Jet.Pods, -Hover.PodRate * dt, Hover.PodRate * dt);
            double to = aim is { } a && a.X * a.X + a.Z * a.Z > 1e-6 ? Math.Atan2(a.X, a.Z) : p.S.Chi;
            if (p.HoverWanted) throttle = 0;   // on its pods it does not roll off: it rises
            bool climb = flown && throttle > 0.3 && (aim is { } b && b.Y > 0.03 || p.Pitch > 0);
            var deck = DeckOf(p);
            if (deck is not null)
            {
                // it stands on the ship, so it goes where the ship goes
                (p.S.X, p.S.Z) = (p.S.X + deck.Way.X * dt, p.S.Z + deck.Way.Z * dt);
                if (p.Throw <= 0 && flown && !p.HoverWanted && deck.Ready(p.S, throttle, p.Brake))
                {
                    p.Throw = deck.Pull(c, p.S);
                    Counters.Add("deck.throw");
                    note($"plane {p.Id}: on the catapult, {p.Throw / Flight.G:0.0} g");
                }
            }
            else (p.Throw, p.Wire, p.Hook) = (0, 0, false);
            var rolled = new Vector3((float)(p.S.X * U), 0, (float)(p.S.Z * U));
            if (p.Wire > 0) throttle = 0;   // the wire holds whatever the engine does
            bool off = p.Throw > 0 && deck is not null ? deck.Throw(ref p.S, p.Throw, dt)
                : Flight.GroundStep(c, ref p.S, throttle, p.Brake || !flown || p.HoverWanted, to + p.Yaw * 0.5, climb && p.Wire <= 0, p.Slope, dt, p.Arcade && flown ? Flight.RunPush(c, p.S.H, throttle, p.Slope) : 0,
                    p.Arcade && flown ? Flight.StopPull(c, p.S.H) : 0, deck?.Head(p.S.Chi) ?? 0);
            var next = new Vector3((float)(p.S.X * U), 0, (float)(p.S.Z * U));
            if (deck is not null && p.Hook)
            {
                if (p.Wire <= 0 && deck.Caught(rolled, next, p.S.Chi) is >= 0 and var wire)
                {
                    p.Wire = Deck.Hold(p.S.V);
                    Counters.Add("deck.wire");
                    note($"plane {p.Id}: wire {wire + 1} at {p.S.V * 3.6:0} km/h over the deck, {p.Wire / Flight.G:0.0} g");
                }
                if (p.Wire > 0) p.S.V = Math.Max(0, p.S.V - p.Wire * dt);
                if (p.S.V <= 0.05) (p.S.V, p.Wire, p.Hook) = (0, 0, false);
            }
            float g = Floor(world, next.X, next.Z, from.Y - gear, out bool wet, out var under);
            if (!float.IsFinite(g)) g = from.Y - gear;
            float drop = from.Y - gear - g;
            double run = Math.Max(1.0, p.S.V * dt) * U;
            // the ground's rise along the heading, smoothed over the roll
            p.Slope += (Math.Clamp(-drop / run, -1, 1) - p.Slope) * Math.Min(1.0, dt * 6);
            if (p.S.V < 0.05 || under is not null) p.Slope = 0;
            // over an edge: a cliff at speed, a deck's at any
            bool fell = drop > 12f && (p.S.V > 8 || deck is not null);
            next.Y = g + gear;
            if (p.S.V > 3 && (WallAt(world, p, from, next - from, out _) >= 0f || DeckWall(p, from, next, dt) >= 0f))
            {
                Counters.Add("plane.hit_wall");
                p.Struck = new(p.S.V, p.S.V, 0, "a wall");
                note($"plane {p.Id}: rolled into a wall at {p.S.V * 3.6:0} km/h");
                Pose(p, 0);
                return false;
            }
            p.Ground = g;
            if (wet && !off && !fell)
            {
                p.At = next;
                Counters.Add("plane.in_water");
                p.Struck = new(p.S.V, 0, 0, "the water");
                note($"plane {p.Id}: rolled into the water at {p.S.V * 3.6:0} km/h");
                return false;
            }
            if (off || fell)   // it lifts off, or runs over an edge
            {
                bool thrown = p.Throw > 0;
                Leave(p);
                if (thrown) p.S.Gamma = Deck.LetGo;
                p.Flying = true;
                p.AirTicks = 0;
                OnRotor(p);
                Counters.Add(off ? "plane.takeoff" : "plane.off_edge");
                note($"plane {p.Id}: {(off ? "airborne" : "over an edge")} at {p.S.V * 3.6:0} km/h");
            }
            else
            {
                p.S.H = next.Y / U;
                p.Deck = under?.Id ?? 0;
            }
        }
        else
        {
            p.AirTicks++;
            var level = p.Arcade ? Handling.Arcade : Handling.Realistic;
            double above = (from.Y - gear - p.Ground) / U;
            (double X, double Y, double Z) home = default;
            if (Flight.EdgeAim(p.S.X, p.S.Z, EdgeFor(p.S.V)) is { } turnBack) { aim = home = turnBack; Counters.Add("plane.edge_ticks"); }
            // nobody steers (the pilot's view is closed): level on, away from the ground
            else if (aim is null && flown && !p.Auto && !p.Hovering && !p.HoverWanted) { (aim, throttle) = Flight.Alone(p.S.Chi, above, throttle); Counters.Add("plane.alone_ticks"); }
            // a target circles by itself: always a little left of where it goes, level
            if (p.Auto) aim = (Math.Sin(p.S.Chi + 0.25), above < 150 ? 0.2 : 0.0, Math.Cos(p.S.Chi + 0.25));
            // the walls ahead: a hit is known, "not read yet" is not
            var ahead = p.Velocity * LookAhead;
            WallAt(world, p, from, ahead, out bool unread);
            if (unread)
            {
                Counters.Add("plane.walls_unread");
                if (above < ClearHeight && flown && !p.Hovering)
                {
                    double flat = Math.Max(0.1, Math.Cos(p.S.Gamma));
                    aim = (Math.Sin(p.S.Chi) * flat, 0.25, Math.Cos(p.S.Chi) * flat);
                    p.S.H += Math.Min(ClearLift * dt, ClearHeight - above);
                    Counters.Add("plane.walls_lift");
                }
            }
            // a helicopter always hangs on its rotor in the air (never stuck on wings where Q/E slide is ignored)
            if (p.Frame.Heli is not null && !p.Hovering) OnRotor(p);
            // the jets take it when it is slow enough; until then it brakes on its wings
            bool slowing = flown && p.HoverWanted && !p.Hovering;
            if (slowing && Hover.Ready(c, p.S))
            {
                p.NoseNow += (float)p.S.Gamma;   // the craft's attitude does not jump: hovering, it has no path to stand on
                (p.Jet, p.Hovering, slowing) = (Hover.From(p.S), true, false);
                Counters.Add("plane.hover");
                note($"plane {p.Id}: on its jets at {p.S.V * 3.6:0} km/h, {above:0} m up");
            }
            if (p.Hovering)
            {
                bool edge = home.X != 0 || home.Z != 0;
                double heading = aim is { } h && h.X * h.X + h.Z * h.Z > 1e-6 ? Math.Atan2(h.X, h.Z) : p.S.Chi;
                p.AimNose = !edge && p.HoverWanted && aim is { } e ? (float)Math.Clamp(Math.Atan2(e.Y, Math.Sqrt(e.X * e.X + e.Z * e.Z)), -0.35, 0.35) : 0f;
                double unsteady = p.Auto ? 0 : 0.25 + 0.75 * (1.0 - Math.Clamp(p.Health / MathF.Max(1f, p.Frame.Health), 0f, 1f));
                if (p.Frame.Heli is not null)
                {
                    // the aim help's circling target runs ahead by itself
                    Heli.Step(c, ref p.Jet, ref p.S, new HoverAsk(edge ? 1 : p.Auto ? 0.6 : p.Slide.Z, edge ? 0 : p.Slide.X, p.Auto ? 0 : p.Slide.Y, heading), above, flown, out double dip, dt, unsteady);
                    if (flown && p.Firing && !p.Auto)
                    {
                        // twin 30mm chin cannon recoil: kicks the hovering gunship back along the barrel line and rocks the airframe
                        var gunWorld = Vector3.Transform(Heli.Dir(p.GunYaw, p.GunPitch), p.Turn);
                        p.Jet.Vx -= gunWorld.X * 2.4 * dt;
                        p.Jet.Vz -= gunWorld.Z * 2.4 * dt;
                        p.Jet.Vy -= gunWorld.Y * 1.5 * dt;
                        p.Jet.PitchVel += 0.65 * dt;
                        p.Jet.BankVel += Math.Sin(p.Jet.Phase * 23.0 + p.Shots * 1.7) * 0.75 * dt;
                    }
                    p.AimNose = p.Auto ? (float)dip : p.AimNose + (float)dip;
                    if (!flown) Counters.Add("plane.rotor_failing");
                }
                else if (Hover.Step(c, ref p.Jet, ref p.S, new HoverAsk(edge ? 1 : p.Slide.Z, edge ? 0 : p.Slide.X, p.Slide.Y, heading, !p.HoverWanted, p.Arcade), above, dt, unsteady))
                {
                    LeaveJets(p);
                    Counters.Add("plane.to_wings");
                    note($"plane {p.Id}: on its wings at {p.S.V * 3.6:0} km/h, {above:0} m up");
                }
                else p.AimNose += (float)p.Jet.Pitch;
            }
            else
            {
            if (slowing) throttle = 0;
            if (slowing && p.S.V < 1.4 * c.Stall(p.S.H)) aim = null;   // level, so the jets can take it
            if (!flown) aim = (Math.Sin(p.S.Chi), -0.35, Math.Cos(p.S.Chi));   // nobody at the stick: it noses down
            else if (aim is { } look && !p.Auto)
            {
                // the pilot points the nose (the guns are fixed to it): the path goes under it by the wing's angle
                var up = Vector3.Transform(Vector3.UnitY, p.Turn);
                aim = Flight.PathFor(look, (up.X, up.Y, up.Z), p.NoseNow, ref p.Lean, dt);
            }
            var ask = Flight.Instructor(c, p.S, aim, throttle, level, flown ? p.Pitch : 0, flown ? p.Roll : 0, flown ? p.Yaw : 0) with { Brake = flown && p.Brake && throttle <= 0 };
            if (ask.Brake) Counters.Add("plane.airbrake_ticks");
            Flight.Step(c, ref p.S, ask, level, dt);
            if (slowing) p.S.V = Hover.Brake(c, p.S.V, p.S.H, dt);
            if (p.Frame.Hovers) p.Jet.Pods += Math.Clamp((slowing ? Hover.PodsAhead : Hover.PodsBack) - p.Jet.Pods, -Hover.PodRate * dt, Hover.PodRate * dt);
            }
            if (p.S.Stalled != p.WasStalled)
            {
                p.WasStalled = p.S.Stalled;
                Counters.Add(p.S.Stalled ? "plane.stall" : "plane.stall_recovered");
                note($"plane {p.Id}: {(p.S.Stalled ? "stalled" : "flying again")} at {p.S.V * 3.6:0} km/h, {above:0} m up");
            }
            p.TopSpeed = Math.Max(p.TopSpeed, p.S.V);
            p.MostLoad = Math.Max(p.MostLoad, p.S.N);
            var next = new Vector3((float)(p.S.X * U), (float)(p.S.H * U), (float)(p.S.Z * U));
            if (!Flight.Ok(p.S) || !AirMath.Ok(next)) { Counters.Add("plane.lost_nan"); p.At = from; return false; }
            var path = next - from;
            if (!unread && WallAt(world, p, from, path, out _) is >= 0f and var t)
            {
                p.At = from + path * t;
                Counters.Add("plane.hit_wall");
                p.Struck = new(p.S.V, p.S.V, p.S.Bank, "a wall");
                note($"plane {p.Id}: hit a wall at {p.S.V * 3.6:0} km/h");
                return false;
            }
            if (DeckWall(p, from, next, dt) is >= 0f and var into)
            {
                p.At = from + path * into;
                Counters.Add("plane.hit_ship");
                p.Struck = new(p.S.V, p.S.V, p.S.Bank, "a wall");
                note($"plane {p.Id}: hit the ship's tower at {p.S.V * 3.6:0} km/h");
                return false;
            }
            // the ground under the whole path, not its end alone
            int n = Math.Max(1, (int)MathF.Ceiling(path.Length() / Probe));
            float before = (float)p.Ground, last = before;
            for (int k = 1; k <= n; k++)
            {
                var q = from + path * (k / (float)n);
                if (_decks.Any(d => d.Inside(q) || d.Inside(q - new Vector3(0, gear, 0))))
                {
                    p.At = q;
                    Counters.Add("plane.hit_ship");
                    p.Struck = new(p.S.V, p.S.V, p.S.Bank, "a wall");
                    note($"plane {p.Id}: flew into the ship's side at {p.S.V * 3.6:0} km/h");
                    return false;
                }
                float g = Floor(world, q.X, q.Z, q.Y - gear, out bool wet, out var under);
                if (!float.IsFinite(g)) continue;
                last = g;
                if (q.Y - gear > g) continue;
                if (wet)
                {
                    // wings or jets: no craft floats
                    (p.At, p.Ground) = (q, g);
                    Counters.Add("plane.in_water");
                    p.Struck = new(p.S.V, -p.S.V * Math.Sin(p.S.Gamma), p.S.Bank, "the water");
                    note($"plane {p.Id}: came down on the water at {p.S.V * 3.6:0} km/h");
                    return false;
                }
                float flat = new Vector2(path.X, path.Z).Length();
                double slope = flat > 0.5f && under is null ? (GroundUnder(world, q.X + path.X / flat * 20f, q.Z + path.Z / flat * 20f, q.Y) - g) / 20.0 : 0;
                double sink = -p.S.V * Math.Sin(p.S.Gamma) + p.S.V * Math.Cos(p.S.Gamma) * slope;   // how fast it meets this ground
                p.Ground = g;
                var (sx, sz) = under?.Way ?? (0, 0);
                double slide = p.Hovering ? Math.Abs((p.Jet.Vx - sx) * Math.Cos(p.S.Chi) - (p.Jet.Vz - sz) * Math.Sin(p.S.Chi)) : 0;
                if (slide > Hover.MaxSlide || Flight.TouchDown(under is null ? sink : sink - Deck.Give, p.S.Bank, slope) == Flight.Touch.Crash)
                {
                    p.At = q;
                    Counters.Add("plane.hit_ground");
                    p.Struck = Impact.Ground(Math.Max(p.S.V, sink), sink, p.S.Bank, slope);
                    note($"plane {p.Id}: hit the ground at {p.S.V * 3.6:0} km/h, sinking {sink:0.0} m/s, bank {p.S.Bank * 180 / Math.PI:0} deg, slope {slope:0.00}");
                    return false;
                }
                (p.S.X, p.S.Z, p.S.H) = (q.X / U, q.Z / U, (g + gear) / U);
                if (under is not null && !p.Hovering) under.ToDeck(ref p.S);
                (p.Deck, p.Hook) = (under?.Id ?? 0, under is not null && !p.Hovering);
                if (under is not null) Counters.Add("deck.landed");
                (p.S.Gamma, p.S.Bank, p.Flying, p.Slope, p.S.Stalled, p.WasStalled, p.S.StallFor) = (0, 0, false, slope, false, false, 0);
                if (p.Hovering)
                {
                    // on the skids: what is left is the roll ahead
                    (p.S.V, p.Hovering) = (Math.Max(0, (p.Jet.Vx - sx) * Math.Sin(p.S.Chi) + (p.Jet.Vz - sz) * Math.Cos(p.S.Chi)), false);
                    Counters.Add("plane.hover_landed");
                }
                Counters.Add("plane.touchdown");
                if (p.AirTicks > 30) note($"plane {p.Id}: landed{(under is null ? "" : " on the deck")} at {p.S.V * 3.6:0} km/h, sinking {sink:0.0} m/s");
                break;
            }
            if (p.Flying) p.Ground = last;
            // a very wide craft: a wing well into the ground (half a metre, not in the first second off it) breaks it
            if (p.Flying && p.AirTicks > 30)
                foreach (var w in p.Frame.Wing)
                {
                    var tip = next + Vector3.Transform(w, p.Turn);
                    if (!(GroundUnder(world, tip.X, tip.Z, tip.Y) > tip.Y + 5f)) continue;
                    p.At = next;
                    Counters.Add("plane.hit_wing_ground");
                    p.Struck = new(p.S.V, -p.S.V * Math.Sin(p.S.Gamma), p.S.Bank, "the ground with a wing");
                    note($"plane {p.Id}: a wing hit the ground at {p.S.V * 3.6:0} km/h, bank {p.S.Bank * 180 / Math.PI:0} deg");
                    return false;
                }
        }

        Pose(p, dt);
        p.Velocity = dt > 0 ? (p.At - from) / dt : Vector3.Zero;
        var zone = ZoneOf(p.At);
        if (zone != p.ZoneAt)
        {
            p.ZoneAt = zone;
            p.Zones++;
            Counters.Add("plane.zone_crossed");
        }
        if (cold is not null) Sit(world, p, cold, true);
        if (mate is not null) Sit(world, p, mate, false);
        Counters.Add(p.Flying ? "plane.air_ticks" : "plane.ground_ticks");
        return true;
    }

    /// <summary>Its wheels leave what they stood on: from a deck it keeps the ship's way.</summary>
    void Leave(Plane p)
    {
        DeckOf(p)?.ToAir(ref p.S);
        (p.Deck, p.Throw, p.Wire, p.Hook) = (0, 0, 0, false);
    }

    /// <summary>A helicopter that is in the air hangs on its rotor, however it got there.</summary>
    static void OnRotor(Plane p)
    {
        if (p.Frame.Heli is null) return;
        (p.HoverWanted, p.Hovering) = (true, p.Flying);
        if (p.Flying) p.Jet = Hover.From(p.S) with { Pods = 0 };
    }

    static Vector2 Flat(Vector3 v) => new(v.X, v.Z);

    /// <summary>From the jets to the wings: the same velocity, and the attitude does not jump.</summary>
    static void LeaveJets(Plane p)
    {
        Hover.To(p.Jet, ref p.S);
        (p.Hovering, p.Lean) = (false, default);
        p.NoseNow = Math.Clamp(p.NoseNow - (float)p.S.Gamma, -0.5f, 0.5f);
    }

    /// <summary>Walls.Hit for a craft: its body's line, and the lines of its wings when it is very wide. The first wall met, -1 for none.</summary>
    static float WallAt(World world, Plane p, Vector3 from, Vector3 path, out bool unread)
    {
        float first = Walls.Hit(world, from, path, out unread);
        foreach (var w in p.Frame.Wing)
        {
            float t = Walls.Hit(world, from + Vector3.Transform(w, p.Turn), path, out bool part);
            unread |= part;
            if (t >= 0f && (first < 0f || t < first)) first = t;
        }
        return first;
    }

    /// <summary>The ground a craft whose wheels are at <paramref name="wheels"/> can touch: the terrain, or a floor just under or at the wheels
    /// (never a roof or a bridge over it).</summary>
    static float GroundUnder(World world, float x, float z, float wheels) => GroundUnder(world, x, z, wheels, out _);

    /// <summary>The water: one level for the whole world. Ground up to Wade under it carries the wheels; a floor under OverWater over it is the game's own
    /// walk mesh on the water (NavmeshWalkability.WaterSurfaceBand), not a deck (u).</summary>
    public const float Water = global::Meitou.Data.World.WorldWater.Height, Wade = 5f, OverWater = 6f;

    /// <summary>What a craft with its wheels at <paramref name="wheels"/> meets: the terrain, a floor over it, or the water (<paramref name="wet"/>: nothing lands on that).</summary>
    public static float Surface(float terrain, float floor, float wheels, out bool wet)
    {
        wet = false;
        if (!float.IsFinite(terrain)) return floor;
        bool on = float.IsFinite(floor) && floor > terrain && floor <= wheels + 10f;
        if (terrain < Water - Wade && !(on && floor >= Water + OverWater)) { wet = true; return Water; }
        return on ? floor : terrain;
    }

    static float GroundUnder(World world, float x, float z, float wheels, out bool wet) =>
        Surface(world.Walkability.TerrainHeight(x, z), world.Walkability.GroundHeight(x, z, wheels + 5f), wheels, out wet);

    /// <summary>The craft's place and turn from its state: heading, climb, bank, and the nose a little over the path as the wings work.</summary>
    static void Pose(Plane p, float dt)
    {
        p.At = new Vector3((float)(p.S.X * U), (float)(p.S.H * U), (float)(p.S.Z * U));
        // the nose follows the wing's work in about a fifth of a second (a jump each tick would shake the guns)
        // on the ground a tail-wheel craft stands nose up; the tail comes up with speed, before it lifts off
        float nose = p.Hovering ? p.AimNose : p.Flying ? (float)Flight.Nose(p.Frame.Spec, p.S) : p.Frame.Stance * (float)Flight.TailDown(p.Frame.Spec, p.S.V, p.S.H), ease = dt > 0 ? MathF.Min(1f, dt * NoseEase) : 1f;
        p.NoseNow += (nose - p.NoseNow) * ease;
        p.Sink += ((p.Flying ? 0f : p.Frame.Sink(p.NoseNow)) - p.Sink) * (p.Flying ? ease : 1f);
        p.Turn = Turned(p.S.Chi, p.Hovering ? 0 : p.Flying ? p.S.Gamma : Math.Atan(p.Slope), p.S.Bank, p.NoseNow);
    }

    public const float NoseEase = 6f;

    static float Hands(Plane p) => p.Second.IsNone ? 1f : BombRack.Hands;

    /// <summary>The chin gun goes after the pilot's aim; nobody aims: it looks ahead.</summary>
    static void LayGun(Plane p, float dt)
    {
        if (p.Frame.Heli is null) return;
        Vector3? to = null;
        if (p.Crewed && p.Health > 0 && p.Aim.LengthSquared() > 1e-6f)
        {
            var off = Vector3.Transform(p.Frame.GunLine(p.GunYaw, p.GunPitch).From, p.Turn);
            to = Vector3.Transform(Heli.Line(Vector3.Normalize(p.Aim), off, p.Velocity, p.Frame.Guns.Speed), Quaternion.Conjugate(p.Turn));
        }
        Heli.Lay(ref p.GunYaw, ref p.GunPitch, to, !p.Flying, dt);
    }

    /// <summary>Before the guns: whom the aim help works for this tick, and where the rounds would land.</summary>
    static void LookDown(Plane p, GroundLook look)
    {
        (p.Foe, p.GunAt, p.RocketFoe, p.RocketAt) = (null, null, null, null);
        if (!p.Flying || !p.Crewed || p.Health <= 0) return;
        var (from, dir) = p.Frame.GunLine(p.GunYaw, p.GunPitch);
        (p.Foe, p.GunAt) = look(p.At + Vector3.Transform(from, p.Turn), p.Velocity, Vector3.Transform(dir, p.Turn), p.Frame.Guns, p.Faction, p.Help);
        if (!p.RocketsPicked || p.Rails.Left <= 0 || p.Frame.Rockets is not { } rockets) return;
        (from, dir) = GroundFire.Line(rockets.Fly);
        (p.RocketFoe, p.RocketAt) = look(p.At + Vector3.Transform(from, p.Turn), p.Velocity, Vector3.Transform(dir, p.Turn), rockets.Fly, p.Faction, p.Help);
    }

    /// <summary>The same button with the rockets picked: a pair, one from each wing, along the sight line; the aim help works for them as for the guns.</summary>
    void FireRockets(Plane p, float dt, Action<string> note, BombAway away)
    {
        if (p.Frame.Rockets is not { } load) return;
        int before = p.Rails.Left, n = p.Rails.Step(p.Drop && p.RocketsPicked && p.Flying && p.Crewed && p.Health > 0, load.Rails.Length, dt, !p.Second.IsNone);
        for (int k = 0; k < n; k++)
        {
            var rail = load.Rails[load.Rails.Length - before + k];
            var from = p.At + Vector3.Transform(rail, p.Turn);
            var line = AirGuns.Point(rail, load.Fly.Converge, load.Fly.Speed);
            if (p.RocketFoe is { } foe && AirGuns.Lead(from, p.Velocity, foe.Who.Feet + new Vector3(0, GroundFire.Low, 0), foe.Who.Velocity, load.Fly.Speed, load.Fly.Life) is { } lead)
            {
                line = GroundFire.Bend(line, Vector3.Transform(lead.Dir, Quaternion.Conjugate(p.Turn)), foe.Share);
                Counters.Add("plane.rockets_helped");
            }
            away(from, p.Velocity + Vector3.Transform(AirGuns.Scatter(line, load.Fly.Scatter, p.Id, p.RocketShots++ + (1L << 41)), p.Turn) * load.Fly.Speed, p.Slot, 0f, AirRockets.Rocket);
            Counters.Add("plane.rockets");
        }
        if (n > 0) note($"plane {p.Id}: {n} rocket(s) away at {(p.At.Y - p.Ground) / U:0} m, {p.S.V * 3.6:0} km/h, {p.Rails.Left} left{(p.Rails.Left == 0 ? $", loaded again in {RocketRack.Load:0} s" : "")}");
        if (before == 0 && p.Rails.Left > 0) Counters.Add("plane.rockets_loaded");
    }

    /// <summary>The trigger: every gun fires at its rate from its own place along its own line, with the craft's velocity added.</summary>
    void Shoot(Plane p, float dt, Action<string> note)
    {
        var g = p.Frame.Guns;
        // firing: from the first shot until the trigger is up, not only in the ticks a round leaves (at 10 a second that is one in three, and the sound
        // began anew and echoed at each: the second flight's "glitch out", 2026-12-26)
        bool on = p.Firing;
        p.Firing = false;
        if (p.Rearm > 0)
        {
            p.Rearm = MathF.Max(0f, p.Rearm - dt * Hands(p));
            if (p.Rearm <= 0) { p.Rounds = g.Rounds * g.Muzzles.Length; Counters.Add("plane.guns_loaded"); }
        }
        p.Cool = MathF.Max(p.Cool - dt, -dt);
        if (!p.Fire || !p.Crewed || p.Rearm > 0 || p.Health <= 0) { p.Cool = MathF.Max(p.Cool, 0f); return; }
        p.Firing = on;
        while (p.Cool <= 0 && p.Rounds > 0)
        {
            p.Cool += 1f / g.Rate;
            foreach (var m in g.Muzzles)
            {
                if (p.Rounds <= 0) break;
                if (_rounds.Count >= MaxRounds) { Counters.Add("plane.rounds_capped"); break; }
                long shot = p.Shots++;
                p.Rounds--;
                var muzzle = p.At + Vector3.Transform(p.Frame.Muzzle(m, p.GunYaw, p.GunPitch), p.Turn);
                var line = p.Frame.Heli is null ? AirGuns.Point(m, g.Converge, g.Speed) : Heli.Dir(p.GunYaw, p.GunPitch);
                if (p.Foe is { } foe && AirGuns.Lead(muzzle, p.Velocity, foe.Who.Feet + new Vector3(0, (GroundFire.Low + GroundFire.High) / 2, 0), foe.Who.Velocity, g.Speed, g.Life) is { } lead)
                {
                    line = GroundFire.Bend(line, Vector3.Transform(lead.Dir, Quaternion.Conjugate(p.Turn)), foe.Share);
                    p.Tally.Helped++;
                    Counters.Add("plane.rounds_helped");
                }
                var dir = Vector3.Transform(AirGuns.Scatter(line, g.Scatter, p.Id, shot), p.Turn);
                _rounds.Add(new AirRound
                {
                    Id = ++_nextRound, Plane = p.Id, Faction = p.Faction, Shooter = p.Slot, At = muzzle, Vel = p.Velocity + dir * g.Speed,
                    Life = g.Life, Damage = g.Damage, Reach = g.Reach, Burst = g.Burst, Size = PlaneFeel.SizeOf(g), Tally = true, Mark = p.Foe?.Who.Faction, Tracer = shot / g.Muzzles.Length % AirGuns.TracerEach == 0,
                });
                p.Tally.Fired++;
                p.Tally.Out++;
                Counters.Add("plane.rounds");
            }
            p.Firing = true;
            p.Volleys++;
        }
        if (p.Rounds > 0) return;
        p.Rearm = AirGuns.Rearm;
        note($"plane {p.Id}: guns empty, loaded again in {AirGuns.Rearm:0} s; {p.Hits} hit(s) of {p.Shots} round(s)");
    }

    /// <summary>The bomb button: each bomb leaves at its own moment inside the tick, with the craft's velocity; then the sight's point.</summary>
    void DropBombs(World world, Plane p, float dt, Action<string> note, BombAway bomb)
    {
        p.BombAt = null;
        if (p.Frame.Bombs is not { } load) return;
        bool can = p.Flying && p.Crewed && p.Health > 0;
        Span<float> at = stackalloc float[8];
        int before = p.Rack.Left, n = p.Rack.Step(p.Drop && !p.RocketsPicked && can, load.Count, p.Velocity.Length(), dt, at, !p.Second.IsNone);
        for (int k = 0; k < n; k++)
        {
            float since = dt - at[k];
            var bay = load.Bay with { X = (before - k) % 2 == 0 ? load.Bay.X : -load.Bay.X };
            bomb(p.At + Vector3.Transform(bay, p.Turn) - p.Velocity * since, p.Velocity, p.Slot, since, load.Spec);
            Counters.Add("plane.bombs");
        }
        if (n > 0) note($"plane {p.Id}: {n} bomb(s) away at {(p.At.Y - p.Ground) / U:0} m, {p.S.V * 3.6:0} km/h, {p.Rack.Left} left");
        if (n > 0 && p.Rack.Left == 0) note($"plane {p.Id}: bombs gone, loaded again in {BombRack.Load:0} s");
        if (before == 0 && p.Rack.Left > 0) Counters.Add("plane.bombs_loaded");
        if (!can || p.Rack.Left == 0) return;
        p.BombAt = AirBombs.Fall(p.At + Vector3.Transform(load.Bay with { X = 0 }, p.Turn), p.Velocity, world.Walkability.TerrainHeight)?.At;
    }

    readonly List<(Vector3 At, Vector3 Vel)> _foes = [];

    /// <summary>The rear gunner: flyers of another side behind the craft, never anyone on the ground. Nobody in the craft: nobody at the gun.</summary>
    /// <summary>The flyers of other factions, for the rear gun.</summary>
    public static void AddFoes(List<(Vector3 At, Vector3 Vel)> foes, IEnumerable<(Vector3 At, Vector3 Vel, int Faction)> others, int faction)
    {
        foreach (var o in others) if (o.Faction != faction) foes.Add((o.At, o.Vel));
    }

    void ShootBack(Plane p, RearGun gun, float dt, Action<string> note, Func<IEnumerable<(Vector3 At, Vector3 Vel, int Faction)>> others)
    {
        var g = gun.Guns;
        bool on = p.RearFiring;
        p.RearFiring = false;
        if (p.Rear.Rearm > 0 && (p.Rear.Rearm = MathF.Max(0f, p.Rear.Rearm - dt * Hands(p))) <= 0) p.Rear.Rounds = g.Rounds * g.Muzzles.Length;
        if (!p.Crewed || !p.Flying || p.Health <= 0) return;
        _foes.Clear();
        foreach (var q in _planes) if (q.Id != p.Id && q.Flying && q.Health > 0 && q.Faction != p.Faction) _foes.Add((q.At, q.Velocity));
        AddFoes(_foes, others(), p.Faction);
        bool crewed = !p.Second.IsNone;
        bool fire = p.Rear.Look(p.At + Vector3.Transform(gun.At, p.Turn), p.Turn, p.Velocity, _foes, g, dt, crewed);
        p.Rear.Cool = MathF.Max(p.Rear.Cool - dt, -dt);
        if (!fire || p.Rear.Rounds <= 0) { p.Rear.Cool = MathF.Max(p.Rear.Cool, 0f); return; }
        p.RearFiring = on;
        while (p.Rear.Cool <= 0 && p.Rear.Rounds > 0)
        {
            p.Rear.Cool += 1f / g.Rate;
            foreach (var m in g.Muzzles)
            {
                if (p.Rear.Rounds <= 0) break;
                if (_rounds.Count >= MaxRounds) { Counters.Add("plane.rounds_capped"); break; }
                long shot = p.Rear.Shots++;
                p.Rear.Rounds--;
                p.Shots++;
                var dir = Vector3.Transform(AirGuns.Scatter(p.Rear.Aim, g.Scatter * (crewed ? RearGunner.ScatterCrewed : 1f), p.Id, shot + (1L << 40)), p.Turn);
                _rounds.Add(new AirRound
                {
                    Id = ++_nextRound, Plane = p.Id, Faction = p.Faction, Shooter = p.Slot, At = p.At + Vector3.Transform(m, p.Turn), Vel = p.Velocity + dir * g.Speed,
                    Life = g.Life, Damage = g.Damage, Reach = g.Reach, Tracer = shot / g.Muzzles.Length % AirGuns.TracerEach == 0,
                });
                Counters.Add("plane.rear_rounds");
            }
            p.RearFiring = true;
            p.RearVolleys++;
        }
        if (p.Rear.Rounds > 0) return;
        p.Rear.Rearm = AirGuns.Rearm;
        note($"plane {p.Id}: the rear gun is empty, loaded again in {AirGuns.Rearm:0} s");
    }

    /// <summary>Told of every round from a pilot's own guns that hurt something: the craft, where, and whether it brought it down (the hit cue; display only).</summary>
    public Action<int, Vector3, bool>? Told;

    /// <summary>Every round a step on, against the craft (their boxes) and all else (<paramref name="strike"/>): the first thing on its way takes it.</summary>
    void StepRounds(float dt, Action<string> note, Strike strike)
    {
        for (int i = _rounds.Count - 1; i >= 0; i--)
        {
            var r = _rounds[i];
            var a = r.At;
            bool alive = AirGuns.Step(ref r, dt);
            float u = float.PositiveInfinity;
            Plane? struck = null;
            foreach (var q in _planes)
            {
                if (q.Id == r.Plane || q.Faction == r.Faction || q.Health <= 0 || Vector3.Distance(q.At, a) > (r.At - a).Length() + q.Frame.Reach + 5f) continue;
                float at = BoxHit.First(a, r.At, q.At, q.Turn, q.Frame.Boxes);
                if (at >= 0 && at < u) (u, struck) = (at, q);
            }
            var by = Find(r.Plane);
            if (strike(a, r.At, MathF.Min(u, 1f), r) is { } hit)
            {
                Struck(a + (r.At - a) * hit.U, hit.Kind, r.Size);
                Counters.Add(hit.Kind switch { 0 => "plane.round_ground", 1 => "plane.round_metal", 2 => "plane.round_body", _ => "plane.round_wall" });
                if (by is not null) { by.Hits += hit.Hurt; by.Kills += hit.Down; }
                if (hit.Hurt > 0 && r.Tally) Told?.Invoke(r.Plane, a + (r.At - a) * hit.U, hit.Down > 0);
                if (by is not null && r.Tally) Tell(by, hit, a + (r.At - a) * hit.U);
                alive = false;
            }
            else if (struck is not null)
            {
                Struck(a + (r.At - a) * u, 1, r.Size);
                Counters.Add("plane.round_craft");
                struck.Health -= r.Damage;
                if (by is not null) by.Hits++;
                if (r.Tally) Told?.Invoke(r.Plane, a + (r.At - a) * u, struck.Health <= 0);
                if (struck.Health <= 0)
                {
                    _downed.Add(struck.Id);
                    if (by is not null) by.Kills++;
                    Counters.Add("plane.downed");
                    note($"plane {struck.Id}: shot down by plane {r.Plane} ({by?.Hits ?? 0} hit(s) of {by?.Shots ?? 0} round(s))");
                }
                alive = false;
            }
            if (alive) { _rounds[i] = r; continue; }
            _rounds.RemoveAt(i);
            if (r.Tally && by is not null) by.Tally.Out--;
        }
        foreach (var p in _planes)
        {
            // the log says once what a spell of firing did, when the trigger is up and its last round is down
            if (p.Firing || p.Tally.Fired == 0 || p.Tally.Out > 0) continue;
            var t = p.Tally;
            note($"plane {p.Id}: {t.Fired} rounds: {t.Body} into bodies ({t.Down} down, {t.Dead} dead, {t.Limbs} limb(s) off, {t.Heads} head(s)), {t.Metal} into vehicles, {t.Ground} into the ground, {t.Wall} into walls{(t.Wall > 0 ? $" (the first at {AirSystem.V(t.FirstWall)})" : "")}; {t.Helped} with the aim help; "
                 + (t.Near > 0 ? $"the nearest miss {t.Nearest / U:0.0} m from an enemy" : "no enemy near any of the misses")
                 + (t.Others > 0 ? $"; {t.Others} within 30 m of somebody who is none, the nearest {t.Other / U:0.0} m" : ""));
            p.Tally = default;
        }
    }

    static void Tell(Plane p, Met hit, Vector3 at)
    {
        ref var t = ref p.Tally;
        (t.Down, t.Limbs, t.Heads, t.Dead) = (t.Down + hit.Down, t.Limbs + hit.Limbs, t.Heads + hit.Heads, t.Dead + hit.Dead);
        switch (hit.Kind)
        {
            case 0: t.Ground++; break;
            case 1: t.Metal++; break;
            case 2: t.Body++; break;
            default: if (t.Wall++ == 0) t.FirstWall = at; break;
        }
        if (hit.Kind is 1 or 2) return;
        if (float.IsFinite(hit.Other)) t.Other = t.Others++ == 0 ? hit.Other : MathF.Min(t.Other, hit.Other);
        if (!float.IsFinite(hit.Near)) return;
        t.Nearest = t.Near++ == 0 ? hit.Near : MathF.Min(t.Nearest, hit.Near);
    }

    void Struck(Vector3 at, byte kind, byte size)
    {
        _hits.Enqueue(new RoundHit(++_hitSeq, at, kind, size));
        while (_hits.Count > 48) _hits.Dequeue();
    }

    public RoundView[] Rounds() => _rounds.Count == 0 ? [] : [.. _rounds.Where(r => r.Tracer).Select(r => new RoundView(r.Id, r.At, r.Vel, r.Size))];
    public RoundPath[] Paths() => _rounds.Count == 0 ? [] : [.. _rounds.Select(r => new RoundPath(r.Id, r.Plane, r.At, r.Vel))];
    public RoundHit[] Hits() => _hits.Count == 0 ? [] : [.. _hits];

    /// <summary>The craft's rotation (nose +Z, up +Y, left +X): positive climb lifts the nose, positive bank leans the top to the left.</summary>
    public static Quaternion Turned(double heading, double climb, double bank, float nose = 0f) =>
        Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll((float)heading, (float)-climb, (float)-bank) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, -nose));

    /// <summary>Where it is drawn: a tail-wheel craft on the ground a little lower or higher, so its wheels touch.</summary>
    static Vector3 Shown(Plane p) => p.At + new Vector3(0, p.Sink, 0);
    static Vector3 SeatAt(Plane p, bool first = true) => Shown(p) + Vector3.Transform((first ? p.Frame.Seat : p.Frame.Second ?? p.Frame.Seat) - new Vector3(0, HipHeight, 0), p.Turn);

    /// <summary>The pilot in the seat this tick: the held place, the chair clip and the full turn it is drawn with.</summary>
    void Sit(World world, Plane p, CharacterCold cold, bool first)
    {
        var seat = SeatAt(p, first);
        cold.ModClip = new ModClip("sitting chair", world.Tick) { Drawn = new ModClipPose(seat, p.Turn) };
        var below = new Vector3(seat.X, (float)p.Ground, seat.Z);
        if (cold.CentreOfMovement is not null) cold.CentreOfMovement = below;
        if (cold.HoldPoint is not null) cold.HoldPoint = below;
    }

    /// <summary>Act: the held pilots' places, velocity 0 (the hold's own rule).</summary>
    public void Write(World world, Partition partition)
    {
        var table = world.Characters;
        foreach (var p in _planes)
        for (int k = 0; k < 2; k++)
        {
            var id = k == 0 ? p.Pilot : p.Second;
            if (id.IsNone || !table.TryResolveNext(id, out int slot) || slot < partition.Start || slot >= partition.End || table.Cold(slot)?.ModHold != (k == 0 ? p.Hold : p.SecondHold)) continue;
            ref var m = ref table.Next[slot];
            m.Position = SeatAt(p, k == 0);
            m.Velocity = Vector3.Zero;
            m.Yaw = (float)p.S.Chi;
        }
    }

    /// <summary>Everybody out of the craft.</summary>
    void Release(World world, Plane p, Action<string> note)
    {
        Out(world, p, true, note);
        Out(world, p, false, note);
    }

    /// <summary>The pilot (or the second person) out of the seat and onto walkable ground beside or below the craft.</summary>
    void Out(World world, Plane p, bool first, Action<string> note)
    {
        var (id, hold) = first ? (p.Pilot, p.Hold) : (p.Second, p.SecondHold);
        if (first) p.Pilot = CharacterId.None; else p.Second = CharacterId.None;
        if (id.IsNone || !world.Characters.TryResolveNext(id, out int slot) || world.Characters.Cold(slot) is not { } cold || cold.ModHold != hold) return;
        cold.ModHold = null;
        cold.ModClip = null;
        cold.Launch = null;
        var side = p.At + Vector3.Transform(new Vector3(first ? 20f : -20f, 0, -10f), Quaternion.CreateFromAxisAngle(Vector3.UnitY, (float)p.S.Chi));
        // the console's deck is no floor for people: from it they go back to where they got in
        if (DeckOf(p) is { Moored: true } ship && Ready(world, ship))
        {
            var spot = ship.Local(side.X, side.Z);
            if (!ship.Shape.Holds(spot * 1.03f)) spot = ship.Local(p.At.X, p.At.Z);
            Put(world, slot, cold, ship.Place(spot));
        }
        else PutDown(world, slot, cold, p.Deck != 0 ? new Vector3(float.NaN) : side, p.Launch);
        Counters.Add(first ? "plane.pilot_out" : "plane.second_out");
        note($"plane {p.Id}: {(first ? "the pilot" : "the second person")} stands at {AirSystem.V(world.Characters.Next[slot].Position)}");
    }

    static void PutDown(World world, int slot, CharacterCold cold, Vector3 at, Vector3 fallback)
    {
        var spot = fallback;
        if (AirMath.Ok(at) && CharacterPlacement.WalkableNear(world, new Vector2(at.X, at.Z), 0) is { } w)
        {
            float y = world.Walkability.GroundHeight(w.X, w.Y);
            if (float.IsFinite(y)) spot = new Vector3(w.X, y, w.Y);
        }
        ref var m = ref world.Characters.Next[slot];
        m.Position = spot;
        m.Velocity = Vector3.Zero;
        if (cold.CentreOfMovement is not null) cold.CentreOfMovement = spot;
        if (cold.HoldPoint is not null) cold.HoldPoint = spot;
    }

    /// <summary>After a load: a player character at a saved seat place, over the ground, is put down on it. Tried for the first ticks only.</summary>
    void Restore(World world, Action<string> note)
    {
        if (_restore.Count == 0) return;
        var table = world.Characters;
        var done = new HashSet<int>();   // two seats of one craft are close together: each finds its own person
        foreach (var seat in _restore)
        {
            bool found = false;
            for (int s = 0; s < table.HighWater && !found; s++)
            {
                if (!table.Next[s].Alive || table.Cold(s) is not { IsPlayer: true, ModHold: null } cold || done.Contains(s)) continue;
                var at = table.Next[s].Position;
                if (new Vector2(at.X - seat.X, at.Z - seat.Z).Length() > 60f || at.Y > seat.Y + 60f) continue;
                PutDown(world, s, cold, at, new Vector3(at.X, world.Walkability.TerrainHeight(at.X, at.Z), at.Z));
                Counters.Add("plane.load_put_down");
                note($"plane: the flight ended with the load; {cold.Name} stands at {AirSystem.V(table.Next[s].Position)}");
                found = true;
                done.Add(s);
            }
            if (!found) { Counters.Add("plane.load_not_found"); note($"plane: no pilot found near the saved seat {AirSystem.V(seat)}"); }
        }
        _restore.Clear();
    }

    /// <summary>A blast: craft within its radius + the craft's size lose health by the share; one at none loses its pilot's control and falls.</summary>
    public void Hit(Vector3 at, float radius, float damage, string what, Action<string> note)
    {
        if (!AirMath.Ok(at) || !(radius > 0) || !(damage > 0)) return;
        foreach (var p in _planes)
        {
            if (p.Health <= 0) continue;
            float dist = Vector3.Distance(p.At, at);
            if (dist > radius + p.Frame.Size) continue;
            float loss = damage * AirMath.Falloff(MathF.Max(0f, dist - p.Frame.Size), radius);
            if (!(loss > 0)) continue;
            p.Health -= loss;
            Counters.Add("plane.hit");
            note($"plane {p.Id}: hit by {what} {dist / 10:0.0} m off, {loss:0} damage, {Math.Max(0, p.Health):0} left");
            if (p.Health <= 0) { _downed.Add(p.Id); Counters.Add("plane.downed"); note($"plane {p.Id}: shot down"); }
        }
    }

    /// <summary>The first craft a rocket's flight from <paramref name="a"/> to <paramref name="b"/> (this tick) runs into, as the share of the way; -1 none. Never the one it left.</summary>
    public float Meets(Vector3 a, Vector3 b, float dt, int shooter)
    {
        float best = -1f;
        foreach (var p in _planes)
        {
            if (p.Slot >= 0 && p.Slot == shooter) continue;
            var to = b - p.Velocity * dt;   // as the craft sees it: the craft makes its own way after the shells (AirSystem's order)
            if (Vector3.Distance(p.At, a) > Vector3.Distance(a, to) + p.Frame.Reach + 5f) continue;
            float u = BoxHit.First(a, to, p.At, p.Turn, p.Frame.Boxes);
            if (u >= 0 && (best < 0 || u < best)) best = u;
        }
        return best;
    }

    readonly List<int> _downed = [];

    /// <summary>After the tick's blasts: the pilots of craft shot down are put on the ground (one health number for now: no bail-out yet).</summary>
    public void Settle(World world, Action<string> note)
    {
        foreach (int id in _downed)
            if (Find(id) is { } p)
            {
                if (p.Run is not null) { Counters.Add("strike.lost"); Say(true, StrikeLost, []); }
                Release(world, p, note);
            }
        _downed.Clear();
    }

    /// <summary>Where craft <paramref name="id"/> is, for the shells aimed at it; false when gone or no longer a target.</summary>
    public bool Where(int id, out Vector3 at)
    {
        at = default;
        if (Find(id) is not { Flying: true, Health: > 0 } p) return false;
        at = p.At;
        return true;
    }

    /// <summary>The craft in the air for the flak mounts: id, place, faction.</summary>
    public IEnumerable<(int Id, Vector3 At, int Faction)> Flying() => _planes.Where(p => p.Flying && p.Health > 0).Select(p => (p.Id, p.At, p.Faction));

    public PlaneView[] Views() => [.. _planes.Select(p => new PlaneView(p.Id, Shown(p), p.Turn, p.Velocity, p.Pilot, (float)p.S.V, (p.At.Y - p.Gear - (float)p.Ground) / U, (float)p.Ground,
        (float)p.Throttle, (float)p.S.N, MathF.Max(0f, p.Health), p.Flying, p.S.Stalled, p.Faction, p.Kind)
        { Rounds = p.Rounds, Rearm = p.Rearm, Firing = p.Firing, Hits = p.Hits, Kills = p.Kills, HealthFull = p.Frame.Health,
          Rockets = p.Rails.Left, RocketsRearm = p.Rails.Rearm, RocketAt = p.RocketAt, RocketFoe = p.RocketFoe is not null,
          Bombs = p.Rack.Left, BombsRearm = p.Rack.Rearm, BombAt = p.BombAt, GunAt = p.GunAt, GunFoe = p.Foe is not null, RearFiring = p.RearFiring, Second = p.Second,
          Volleys = p.Volleys, RearVolleys = p.RearVolleys, Hovering = p.Hovering, HoverWanted = p.HoverWanted, Pods = (float)p.Jet.Pods, GunYaw = p.GunYaw, GunPitch = p.GunPitch, Strike = p.Run is not null })];

    /// <summary>Admin "air clear" / "air off": every craft gone, the pilots on the ground. How many.</summary>
    public int Clear(World world, Action<string> note)
    {
        int n = _planes.Count;
        foreach (var p in _planes) Release(world, p, note);
        _planes.Clear();
        _rounds.Clear();
        TakeShip(world, note, quiet: true);
        return n;
    }

    /// <summary>The save's section (last in the file): where the pilots sit; a craft itself is not kept.</summary>
    const int Tag = 0x314E4C50;   // "PLN1"

    public void Write(BinaryWriter w)
    {
        bool Land(Plane p) => DeckOf(p) is not { Moored: true };   // those on the ship go with her
        var seats = _planes.Where(p => !p.Pilot.IsNone && Land(p)).Select(p => SeatAt(p)).Concat(_planes.Where(p => !p.Second.IsNone && Land(p)).Select(p => SeatAt(p, false))).ToArray();
        w.Write(Tag);
        w.Write(seats.Length);
        foreach (var s in seats) { w.Write(s.X); w.Write(s.Y); w.Write(s.Z); }
        WriteShip(w);
    }

    public string? Read(BinaryReader r)
    {
        _planes.Clear();
        _rounds.Clear();
        _decks.Clear();
        _restore.Clear();
        _strikeWait = 0f;
        try
        {
            if (r.BaseStream.CanSeek && r.BaseStream.Position >= r.BaseStream.Length) return null;   // saved before the aircraft
            if (r.ReadInt32() != Tag) return "unknown section";
            int n = r.ReadInt32();
            if (n is < 0 or > 2 * MaxPlanes) return $"bad count {n}";
            for (int i = 0; i < n; i++)
            {
                var s = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                if (AirMath.Ok(s)) _restore.Add(s);
            }
            return ReadShip(r);
        }
        catch (EndOfStreamException) { return _restore.Count == 0 ? null : "cut short"; }
    }

    public void Hash(ref StateHasher h)
    {
        h.Add(_next);
        h.Add(_planes.Count);
        h.Add(_rounds.Count);
        h.Add(_strikeWait);
        foreach (var d in _decks) { h.Add(d.Id); h.Add(d.At); h.Add((float)d.Speed); h.Add(d.Moored); }
        foreach (var q in _rounds) { h.Add(q.Id); h.Add(q.At); h.Add(q.Vel); h.Add(q.Age); h.Add(q.Mark ?? -1); }
        foreach (var p in _planes)
        {
            h.Add(p.Id); h.Add(p.Pilot); h.Add(p.Second); h.Add(p.At); h.Add(p.Turn.X); h.Add(p.Turn.Y); h.Add(p.Turn.Z); h.Add(p.Turn.W);
            h.Add(p.Rounds); h.Add(p.Rearm); h.Add(p.Cool); h.Add(p.Shots); h.Add(p.Help); h.Add(p.Brake);
            h.Add(p.Rack.Left); h.Add(p.Rack.Rearm); h.Add(p.Rack.Cool); h.Add(p.Rack.Held); h.Add(p.Drop);
            h.Add(p.Rails.Left); h.Add(p.Rails.Rearm); h.Add(p.Rails.Cool); h.Add(p.Rails.Held); h.Add(p.RocketsPicked); h.Add(p.RocketShots);
            h.Add(p.Hovering); h.Add(p.HoverWanted); h.Add(p.Slide); h.Add(p.Jet.Vx); h.Add(p.Jet.Vy); h.Add(p.Jet.Vz); h.Add(p.Jet.Pods); h.Add(p.AimNose); h.Add(p.Jet.Yaw); h.Add(p.GunYaw); h.Add(p.GunPitch);
            h.Add(p.Rear.Aim); h.Add(p.Rear.Rounds); h.Add(p.Rear.Rearm); h.Add(p.Rear.Cool); h.Add(p.Rear.Clock); h.Add(p.Rear.Shots);
            h.Add((float)p.S.V); h.Add(p.Health); h.Add(p.Flying); h.Add(p.S.Stalled); h.Add(p.S.StallFor); h.Add(p.Deck); h.Add((float)p.Throw); h.Add((float)p.Wire); h.Add(p.Hook); h.Add((int)p.Leg);
            if (p.Run is { } r) { h.Add((int)r.Now); h.Add(r.Target); h.Add((float)r.Way); h.Add(r.Passes); h.Add(r.Held); h.Add(r.Fired); h.Add(r.Holding); h.Add(r.Clock); h.Add(r.Trim); h.Add(p.Recalled); }
        }
    }
}
