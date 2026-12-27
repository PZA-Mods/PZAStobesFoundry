// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// IEDs (0.3): charges planted in the world (rules in Core/Charges.cs, E1-E3).
// - planted at a character's feet (right-click your own selected character, or "air ied"); a plate goes off under anyone, its planter's
//   side too (0.5; it spared the planter's faction before); the blast is in the planter's name (CombatSystem.ModBlow through AirSystem.Blast: crime, relations, alarm);
// - pressure plates arm after ArmSeconds and go off when anyone's feet cross them in a tick (the segment, not the end point);
//   timers go at their seconds; command charges go on "Detonate" (one) or "air detonate" (all of them);
// - a blast sets off the charges within ChainRadius the next tick (a breadth-first wave: each goes once);
// - mines (E4): buried pressure charges with a smaller blast; "minefield" lays k staggered rows between two points (ChargeRules.Minefield),
//   spaced past a mine's chain radius; mines are not drawn (buried), IEDs are;
// - strapped (E8, 0.5): "strap" puts an IED on one of your animals (the game's own animal flag: Fighter.IsAnimal): it rides the animal's back
//   (moved with it every tick), goes on command, on its timer, or by proximity to an enemy of the planter (AggroSystem.IsEnemy); the animal
//   down or dead, it drops where it fell and waits for a command;
// - the Tactical IED Vest (0.16.0, user 2026-12-13: "have stobe build a TACTICAL IED VEST"): whoever wears the vest item (the ARMOUR record
//   4-PZAStobesFoundry.mod, body slot) carries a charge at the chest, found by a scan every VestScanTicks; the player's people set it off
//   with "vest" (the guns window's Vest tab, the console, FoundryApi.VestDetonate), anyone else's by proximity to an enemy; with the
//   dead-man switch on (a setting, through "deadman") it goes when its wearer is knocked out or killed. The blast is an IED's, in the wearer's
//   name (crime, relations), and the vest is gone from the wearer after it. Vests are not saved: the scan finds them again after a load;
// - saved with the mounts (IModSaveData through AirSystem, after the mounts' block; a save from 0.2 has none).
using System.Numerics;
using Meitou.Simulation;

namespace PZA.AirCombat.Meitou;

/// <summary>Plant a charge (Y NaN: on the ground there), set one off (Charge 0: every one of the player's on command, never a vest: ChargeRules.GoesOnCommand), or disarm one.</summary>
public sealed record ChargeCommand(string Ask, int Charge = 0, Vector3 At = default, Trigger Kind = Trigger.Pressure, float Timer = 0,
    CharacterId Planter = default, bool Mine = false) : SimCommand
{
    /// <summary>A minefield's far end (rows are laid from At to To, on the left), its rows and the spacing in a row (u).</summary>
    public Vector3 To { get; init; }
    public int Rows { get; init; } = 4;
    public float Spacing { get; init; } = 30f;
    /// <summary>"strap": the animal the charge rides.</summary>
    public CharacterId Carrier { get; init; } = CharacterId.None;
    /// <summary>"rig" (0.9.7, the car bomb): the VehicleFramework vehicle the charge rides.</summary>
    public int Vehicle { get; init; }
}

/// <summary>A charge as the renderer and the panel see it.</summary>
public readonly record struct ChargeView(int Id, Vector3 At, Trigger Kind, float Age, float Timer, bool Live, bool Mine)
{
    /// <summary>Strapped to an animal (drawn on its back, turned with it).</summary>
    public bool Carried { get; init; }
    public float Yaw { get; init; }
    /// <summary>0.9.7: the vehicle it is rigged in (0: none); drawn on its roof.</summary>
    public int Vehicle { get; init; }
    /// <summary>0.16.0: an IED vest, worn by Wearer (the player's people's go on command).</summary>
    public bool Vest { get; init; }
    public CharacterId Wearer { get; init; } = CharacterId.None;
    public bool Due { get; init; }
    /// <summary>0.30.0: whose it is (-1: nobody's).</summary>
    public int Faction { get; init; } = -1;
}

/// <summary>Where a VehicleFramework vehicle is now (its roof's height over its origin), and whether it is a wreck; null: no such vehicle.</summary>
public delegate (Vector3 At, Quaternion Turn, float Roof, bool Wrecked)? VehicleSpot(int vehicle);

public sealed class Charges
{
    public const int MaxCharges = 256, MaxRows = 8;
    /// <summary>A charge's blast on a vehicle per unit of damage to a body (VehicleFramework health: 1000 by default; a big IED at its centre is 1600).</summary>
    public const float VehicleScale = 10f;
    /// <summary>A big charge's shock wave knocks bodies down out to this many times its blast radius (AirSystem.Shock).</summary>
    public const float ShockReach = 2.5f;
    /// <summary>The big charges (the default) or, false, the classic size; set by the "size" command, in the hash, re-asserted by the host after a load.</summary>
    public bool Big { get; private set; } = true;
    ChargeSpec SpecOf(Charge c) => c.Mine ? (Big ? ChargeSpec.MineBig : ChargeSpec.Mine) : (Big ? ChargeSpec.IedBig : ChargeSpec.Ied);
    /// <summary>A strapped charge rides this high over the animal's feet (u).</summary>
    public const float BackHeight = 10f;
    /// <summary>A step longer than this a tick is a teleport: only its end point is tested (u/s).</summary>
    public const float MaxStepSpeed = 1500f;

    /// <summary>0.16.0: the vest's ARMOUR record, how often wearers are looked for (ticks), and how high the charge rides (u over the feet).</summary>
    public const string VestId = "4-PZAStobesFoundry.mod";
    public const int VestScanTicks = 10;
    /// <summary>The dead-man switch (a setting, re-asserted by the host through "deadman"; in the hash).</summary>
    public bool DeadMan { get; private set; }

    // 0.16.1 (user 2026-12-13: "explosions don't set other explosions off if they're close enough"): every blast (a shell, a rocket, a car
    // bomb, a vest, another charge) sets off the charges within ChainShare of its blast radius (or the exploding charge's own chain radius,
    // whichever is larger), each after ChainFuse so a chain ripples outward; at most MaxPerTick charges go in one tick, the rest the next.
    public const float ChainShare = 0.5f, ChainFuse = 0.15f;
    public const int MaxPerTick = 8;

    /// <summary>A blast at <paramref name="at"/> reaching <paramref name="reach"/> (u) sets off every charge in reach not already going.</summary>
    public int Shock(Vector3 at, float reach, string what, Action<string> note)
    {
        if (!AirMath.Ok(at) || !(reach > 0) || !float.IsFinite(reach)) return 0;
        int n = 0;
        foreach (var c in _charges)
        {
            if (c.Due || Vector3.Distance(at, c.At) > reach) continue;
            (c.Due, c.Fuse) = (true, ChainFuse);
            n++;
            Counters.Add("ied.chained");
            note($"charge {c.Id}{(c.Vest ? " (vest)" : c.Vehicle != 0 ? " (car bomb)" : c.Mine ? " (mine)" : "")} set off by {what}, {Vector3.Distance(at, c.At) / 10:0.0} m away");
        }
        return n;
    }

    sealed class Charge
    {
        public int Id, Faction = -1;
        public Vector3 At;
        public Trigger Kind;
        public float Timer, Age;
        public CharacterId Planter = CharacterId.None;
        /// <summary>Set off by a chain or a command: goes at the next step.</summary>
        public bool Due;
        public bool Mine;
        public CharacterId Carrier = CharacterId.None;
        public float Yaw;
        /// <summary>The vehicle it is rigged in (0: none).</summary>
        public int Vehicle;
        /// <summary>0.16.0: a vest worn by Carrier.</summary>
        public bool Vest;
        /// <summary>0.16.1: the chain's fuse still to burn before a set-off charge goes (s).</summary>
        public float Fuse;
    }

    readonly List<Charge> _charges = [];
    readonly List<Charge> _going = [];

    /// <summary>0.17.12 (admin "air clear" / "air reset"): every charge gone, none set off; how many there were.</summary>
    public int Clear()
    {
        int n = _charges.Count;
        _charges.Clear();
        _going.Clear();
        return n;
    }
    Vector3[] _feet = [];
    bool[] _had = [];
    int _next;

    public int Count => _charges.Count;

    public void Command(World world, ChargeCommand c, Action<string> note, VehicleSpot? vehicles = null)
    {
        switch (c.Ask)
        {
            case "plant": Plant(world, c, note); break;
            case "size": Big = c.Charge != 0; Counters.Add(Big ? "ied.size_big" : "ied.size_classic"); note($"charges: {(Big ? "big" : "classic")} size"); break;
            case "minefield": Minefield(world, c, note); break;
            case "strap": Strap(world, c, note); break;
            case "rig": Rig(world, c, note, vehicles); break;
            case "deadman": DeadMan = c.Charge != 0; note($"vests: dead-man switch {(DeadMan ? "on" : "off")}"); break;
            case "vest":
                var v = _charges.FirstOrDefault(o => o.Vest && o.Carrier == c.Carrier);
                if (v is null) { note($"vest: c:{c.Carrier.Slot}.{c.Carrier.Generation} wears no vest"); Counters.Add("vest.refused"); break; }
                v.Due = true;
                Counters.Add("vest.command");
                note($"vest {v.Id}: c:{c.Carrier.Slot}.{c.Carrier.Generation} sets it off");
                break;
            case "detonate":
                int n = 0;
                foreach (var ch in _charges)
                    if (c.Charge == 0 ? ChargeRules.GoesOnCommand(ch.Kind, ch.Vest, ch.Faction, world.Player.Faction) : ch.Id == c.Charge) { ch.Due = true; n++; }
                note(n == 0 ? $"detonate: no charge {(c.Charge == 0 ? "on command" : c.Charge.ToString())}" : $"detonate: {n} charge(s) go");
                break;
            case "disarm":
                if (_charges.RemoveAll(ch => ch.Id == c.Charge) > 0) { Counters.Add("ied.disarmed"); note($"IED {c.Charge} disarmed"); }
                break;
        }
    }

    void Plant(World world, ChargeCommand c, Action<string> note)
    {
        var at = c.At;
        var table = world.Characters;
        int faction = -1;
        if (!c.Planter.IsNone && table.TryResolveNext(c.Planter, out int slot))
        {
            if (float.IsNaN(at.X)) at = table.Next[slot].Position;
            faction = table.Cold(slot)?.Faction ?? -1;
        }
        if (float.IsNaN(at.Y) && AirMath.Ok(new Vector3(at.X, 0, at.Z))) at.Y = world.Walkability.GroundHeight(at.X, at.Z, 100000f);
        if (!AirMath.Ok(at) || _charges.Count >= MaxCharges)
        {
            note("IED refused: " + (_charges.Count >= MaxCharges ? "too many" : "no ground there"));
            return;
        }
        var kind = c.Mine ? Trigger.Pressure : c.Kind;
        float timer = kind == Trigger.Timer ? ChargeRules.ClampTimer(c.Timer, ChargeSpec.Ied) : 0;
        _charges.Add(new Charge { Id = ++_next, At = at, Kind = kind, Timer = timer, Faction = faction, Planter = c.Planter, Mine = c.Mine });
        Counters.Add(c.Mine ? "mine.planted" : "ied.planted");
        note($"{(c.Mine ? "mine" : "IED")} {_next} planted at {AirSystem.V(at)}: {kind}{(kind == Trigger.Timer ? $" {timer:0.0} s" : "")}, faction {faction}");
    }

    /// <summary>
    /// 0.9.7 (user 2026-12-11: "put the IED on the vehicle, drive it into an enemy or their town, and set it off while the driver is still in the
    /// car"): a big charge rigged in a VehicleFramework vehicle. It rides the vehicle; it goes on command, when an enemy comes near (after the
    /// arming time), or on a timer; a wreck sets it off. Its blast is a charge's, so the car itself, its riders and all round it take it.
    /// One charge a vehicle.
    /// </summary>
    void Rig(World world, ChargeCommand c, Action<string> note, VehicleSpot? vehicles)
    {
        if (c.Vehicle <= 0 || vehicles?.Invoke(c.Vehicle) is not { } v || v.Wrecked)
        {
            note($"rig refused: no vehicle {c.Vehicle} (or it is a wreck)");
            Counters.Add("ied.rig_refused");
            return;
        }
        if (_charges.Count >= MaxCharges || _charges.Any(o => o.Vehicle == c.Vehicle))
        {
            note("rig refused: " + (_charges.Count >= MaxCharges ? "too many charges" : $"vehicle {c.Vehicle} already carries one"));
            return;
        }
        var table = world.Characters;
        int faction = !c.Planter.IsNone && table.TryResolveNext(c.Planter, out int ps) ? table.Cold(ps)?.Faction ?? -1 : -1;
        var kind = c.Kind is Trigger.Timer or Trigger.Proximity ? c.Kind : Trigger.Command;
        float timer = kind == Trigger.Timer ? ChargeRules.ClampTimer(c.Timer, ChargeSpec.Ied) : 0;
        _charges.Add(new Charge { Id = ++_next, At = Roof(v), Kind = kind, Timer = timer, Faction = faction, Planter = c.Planter, Vehicle = c.Vehicle, Yaw = YawOf(v.Turn) });
        Counters.Add("ied.rigged");
        note($"IED {_next} rigged in vehicle {c.Vehicle}: {kind}{(kind == Trigger.Timer ? $" {timer:0.0} s" : "")}, faction {faction}");
    }

    static Vector3 Roof((Vector3 At, Quaternion Turn, float Roof, bool Wrecked) v) => v.At + Vector3.Transform(new Vector3(0, v.Roof, 0), v.Turn);

    static float YawOf(Quaternion q)
    {
        var f = Vector3.Transform(Vector3.UnitZ, q);
        return MathF.Atan2(f.X, f.Z);
    }

    /// <summary>E8: an IED strapped to an animal (refused for anything the game does not count as an animal, or one down or dead).</summary>
    void Strap(World world, ChargeCommand c, Action<string> note)
    {
        var table = world.Characters;
        if (c.Carrier.IsNone || !table.TryResolveNext(c.Carrier, out int slot) || table.Cold(slot) is not { Medical: { Dead: false, Incapacitated: false } } cold)
        {
            note("strap refused: no such animal, or it is down");
            return;
        }
        if (cold.Fighter is not { IsAnimal: true })
        {
            note($"strap refused: c:{c.Carrier.Slot}.{c.Carrier.Generation} is not an animal");
            Counters.Add("ied.strap_refused");
            return;
        }
        if (_charges.Count >= MaxCharges || _charges.Any(o => o.Carrier == c.Carrier))
        {
            note("strap refused: " + (_charges.Count >= MaxCharges ? "too many charges" : "it already carries one"));
            return;
        }
        int faction = !c.Planter.IsNone && table.TryResolveNext(c.Planter, out int ps) ? table.Cold(ps)?.Faction ?? cold.Faction : cold.Faction;
        var kind = c.Kind is Trigger.Timer or Trigger.Proximity ? c.Kind : Trigger.Command;
        float timer = kind == Trigger.Timer ? ChargeRules.ClampTimer(c.Timer, ChargeSpec.Ied) : 0;
        var at = table.Next[slot].Position + new Vector3(0, BackHeight, 0);
        _charges.Add(new Charge { Id = ++_next, At = at, Kind = kind, Timer = timer, Faction = faction, Planter = c.Planter, Carrier = c.Carrier, Yaw = table.Next[slot].Yaw });
        Counters.Add("ied.strapped");
        note($"IED {_next} strapped to c:{c.Carrier.Slot}.{c.Carrier.Generation}: {kind}{(kind == Trigger.Timer ? $" {timer:0.0} s" : "")}, faction {faction}");
    }

    /// <summary>E4: k staggered rows of mines from At to To (each on the ground; plates go off under anyone); capped by MaxCharges.</summary>
    void Minefield(World world, ChargeCommand c, Action<string> note)
    {
        var table = world.Characters;
        int slot = -1;
        bool has = !c.Planter.IsNone && table.TryResolveNext(c.Planter, out slot);
        int faction = has ? table.Cold(slot)?.Faction ?? -1 : -1;
        var (from, to) = (c.At, c.To);
        if (float.IsNaN(from.X))
        {
            // "ahead of the planter": a 10 m front 3 m in front of them, the rows going away from them (left of from -> to is ahead)
            if (!has) { note("minefield refused: no planter to lay it ahead of"); return; }
            var p = table.Next[slot].Position;
            float yaw = table.Next[slot].Yaw;
            var fwd = new Vector3(MathF.Sin(yaw), 0, MathF.Cos(yaw));
            var right = new Vector3(MathF.Cos(yaw), 0, -MathF.Sin(yaw));
            (from, to) = (p + fwd * 30f - right * 50f, p + fwd * 30f + right * 50f);
        }
        int rows = Math.Clamp(c.Rows, 1, MaxRows);
        float spacing = ChargeRules.MineSpacing(c.Spacing);
        var places = ChargeRules.Minefield(from, to, rows, spacing, MaxCharges - _charges.Count);
        int laid = 0;
        foreach (var p in places)
        {
            var at = p with { Y = world.Walkability.GroundHeight(p.X, p.Z, 100000f) };
            if (!AirMath.Ok(at)) continue;
            _charges.Add(new Charge { Id = ++_next, At = at, Kind = Trigger.Pressure, Faction = faction, Planter = c.Planter, Mine = true });
            laid++;
        }
        Counters.Add("mine.planted", laid);
        note($"minefield: {laid} mines in {rows} rows {spacing / 10:0.0} m apart from {AirSystem.V(from)} to {AirSystem.V(to)}, "
             + $"a straight crossing meets one with chance {ChargeRules.CrossChance(rows, spacing, ChargeSpec.Mine.TriggerRadius):0.00}, planted by faction {faction}");
    }

    /// <summary>One tick: ages, plates, timers, due charges; each that goes is removed, then blasts; the chain marks its neighbours due.</summary>
    public void Step(World world, float dt, Action<Vector3, float, float, string, CharacterId, bool> blast, Action<string> note, Func<int, int, bool>? isEnemy = null,
        VehicleSpot? vehicles = null)
    {
        var table = world.Characters;
        // 0.9.7: rigged charges ride their vehicles; a wreck sets its charge off, a vehicle gone (removed) leaves it lying, on command
        foreach (var ch in _charges)
        {
            if (ch.Vehicle == 0) continue;
            if (vehicles?.Invoke(ch.Vehicle) is { } v)
            {
                (ch.At, ch.Yaw) = (Roof(v), YawOf(v.Turn));
                if (v.Wrecked && !ch.Due) { ch.Due = true; Counters.Add("ied.rig_wrecked"); note($"IED {ch.Id}: vehicle {ch.Vehicle} was wrecked: the charge in it goes"); }
                continue;
            }
            note($"IED {ch.Id}: vehicle {ch.Vehicle} is gone; the charge lies where it was, on command");
            (ch.Vehicle, ch.Kind, ch.Timer) = (0, Trigger.Command, 0);
            Counters.Add("ied.rig_dropped");
        }
        Vests(world, note);
        // E8: strapped charges ride their animals; an animal down or gone drops its charge where it fell, waiting for a command
        foreach (var ch in _charges)
        {
            if (ch.Carrier.IsNone || ch.Vest) continue;
            if (table.TryResolveNext(ch.Carrier, out int cs) && table.Next[cs].Alive && table.Cold(cs) is { Medical: { Dead: false, Incapacitated: false } })
            {
                (ch.At, ch.Yaw) = (table.Next[cs].Position + new Vector3(0, BackHeight, 0), table.Next[cs].Yaw);
                continue;
            }
            var fell = ch.At;
            fell.Y = world.Walkability.GroundHeight(fell.X, fell.Z, fell.Y + 50f);
            if (!AirMath.Ok(fell)) fell = ch.At;
            note($"IED {ch.Id}: its animal c:{ch.Carrier.Slot}.{ch.Carrier.Generation} is down; the charge lies where it fell, on command");
            (ch.At, ch.Carrier, ch.Kind, ch.Timer) = (fell, CharacterId.None, Trigger.Command, 0);
            Counters.Add("ied.dropped");
        }
        if (_feet.Length < table.HighWater) { Array.Resize(ref _feet, table.HighWater); Array.Resize(ref _had, table.HighWater); }
        _going.Clear();
        if (_charges.Count > 0)
        {
            foreach (var ch in _charges)
            {
                ch.Age += dt;
                if (ch.Due && ch.Fuse > 0f) { ch.Fuse = MathF.Max(0f, ch.Fuse - dt); continue; }
                if (ch.Due || ch.Kind == Trigger.Timer && ChargeRules.Live(ch.Kind, ch.Age, ch.Timer, SpecOf(ch)))
                {
                    if (_going.Count >= MaxPerTick) { Counters.Add("ied.chain_held"); continue; }
                    _going.Add(ch);
                    continue;
                }
                if (ch.Kind == Trigger.Proximity && isEnemy is not null && ChargeRules.Live(ch.Kind, ch.Age, ch.Timer, SpecOf(ch)))
                {
                    for (int s = 0; s < table.HighWater; s++)
                    {
                        if (!table.Next[s].Alive || table.Cold(s) is not { Medical: { Dead: false } } c || !isEnemy(ch.Faction, c.Faction)) continue;
                        if (!ChargeRules.Near(ch.At, table.Next[s].Position + new Vector3(0, AirSystem.Chest, 0), SpecOf(ch))) continue;
                        _going.Add(ch);
                        var who = table.IdOf(s);
                        note($"IED {ch.Id} (strapped): c:{who.Slot}.{who.Generation} came within {SpecOf(ch).ProximityRadius / 10:0} m");
                        Counters.Add("ied.proximity");
                        break;
                    }
                    continue;
                }
                if (ch.Kind != Trigger.Pressure || !ch.Carrier.IsNone || !ChargeRules.Live(ch.Kind, ch.Age, ch.Timer, SpecOf(ch))) continue;
                for (int s = 0; s < table.HighWater; s++)
                {
                    // anyone, the planter's own side too: a plate cannot tell friend from foe (the 5 s arming lets its planter walk off)
                    if (!table.Next[s].Alive || table.Cold(s) is not { Medical: { Dead: false } }) continue;
                    var to = table.Next[s].Position;
                    var from = _had[s] && Vector3.Distance(_feet[s], to) <= MaxStepSpeed * dt ? _feet[s] : to;
                    if (!ChargeRules.Stepped(ch.At, from, to, SpecOf(ch))) continue;
                    _going.Add(ch);
                    var who = table.IdOf(s);
                    note($"{(ch.Mine ? "mine" : "IED")} {ch.Id}: c:{who.Slot}.{who.Generation} stepped on the plate");
                    Counters.Add("ied.stepped");
                    break;
                }
            }
        }
        for (int s = 0; s < table.HighWater; s++) (_feet[s], _had[s]) = (table.Next[s].Position, table.Next[s].Alive);
        if (_going.Count == 0) return;
        foreach (var ch in _going) _charges.Remove(ch);
        foreach (var ch in _going)
        {
            if (ch.Vest) TakeVest(world, ch.Carrier, note);
            Counters.Add(ch.Mine ? "mine.blast" : "ied.blast");
            var sp = SpecOf(ch);
            blast(ch.At + new Vector3(0, sp.BlastUp, 0), sp.BlastRadius, sp.Damage, $"{(ch.Mine ? "mine" : "IED")} {ch.Id} ({ch.Kind}{(ch.Due ? ", set off" : "")})", ch.Planter, Big);
            foreach (var other in _charges)
                if (!other.Due && ChargeRules.Chained(ch.At, other.At, sp)) { (other.Due, other.Fuse) = (true, ChainFuse); Counters.Add("ied.chained"); note($"charge {other.Id} set off by charge {ch.Id}"); }
        }
    }

    public ChargeView[] Views() => [.. _charges.Select(c => new ChargeView(c.Id, c.At, c.Kind, c.Age, c.Timer, ChargeRules.Live(c.Kind, c.Age, c.Timer, SpecOf(c)), c.Mine)
    {
        Carried = !c.Carrier.IsNone || c.Vehicle != 0, Yaw = c.Yaw, Vehicle = c.Vehicle, Vest = c.Vest, Wearer = c.Vest ? c.Carrier : CharacterId.None, Due = c.Due, Faction = c.Faction,
    })];

    /// <summary>The population data for the refresh after a vest is gone (AirSystem sets it).</summary>
    public global::Meitou.Simulation.Population.PopulationData? Population { get; set; }

    /// <summary>0.16.0: whether a character wears the IED vest.</summary>
    static bool WearsVest(global::Meitou.Simulation.CharacterCold? c)
    {
        if (c?.Fighter is not { } f) return false;
        foreach (var piece in f.Armour) if (piece.Data.StringId == VestId) return true;
        return false;
    }

    /// <summary>0.16.0: a scan every VestScanTicks finds the wearers (a vest charge for each new one, gone with a vest taken off); every tick the
    /// vests ride their wearers' chests, down or not, and the dead-man switch sets off one whose wearer fell.</summary>
    void Vests(World world, Action<string> note)
    {
        var table = world.Characters;
        if (world.Tick % VestScanTicks == 0)
        {
            for (int s = 0; s < table.HighWater; s++)
            {
                if (!table.Next[s].Alive || table.Cold(s) is not { } c || !WearsVest(c)) continue;
                var id = table.IdOf(s);
                if (_charges.Any(o => o.Vest && o.Carrier == id) || _charges.Count >= MaxCharges) continue;
                var kind = c.IsPlayer ? Trigger.Command : Trigger.Proximity;
                _charges.Add(new Charge { Id = ++_next, At = table.Next[s].Position + new Vector3(0, AirSystem.Chest, 0), Kind = kind, Faction = c.Faction, Planter = id, Carrier = id, Vest = true, Yaw = table.Next[s].Yaw });
                Counters.Add(c.IsPlayer ? "vest.worn_player" : "vest.worn_npc");
                note($"vest {_next}: c:{id.Slot}.{id.Generation} wears an IED vest ({(c.IsPlayer ? "on command" : "by proximity")})");
            }
            _charges.RemoveAll(o =>
            {
                if (!o.Vest || o.Due) return false;
                bool gone = !table.TryResolveNext(o.Carrier, out int cs) || table.Cold(cs) is not { } cc || !WearsVest(cc);
                if (gone) { Counters.Add("vest.taken_off"); note($"vest {o.Id}: taken off or gone"); }
                return gone;
            });
        }
        foreach (var ch in _charges)
        {
            if (!ch.Vest || !table.TryResolveNext(ch.Carrier, out int cs)) continue;
            var pos = table.Next[cs].Position;
            bool down = !table.Next[cs].Alive || table.Cold(cs) is not { Medical: { Dead: false, Incapacitated: false } };
            (ch.At, ch.Yaw) = (pos + new Vector3(0, down ? 3f : AirSystem.Chest, 0), table.Next[cs].Yaw);
            if (down && DeadMan && !ch.Due)
            {
                ch.Due = true;
                Counters.Add("vest.dead_man");
                note($"vest {ch.Id}: its wearer c:{ch.Carrier.Slot}.{ch.Carrier.Generation} fell: the dead-man switch lets go");
            }
        }
    }

    /// <summary>0.16.0: the vest is spent: taken out of its wearer's inventory and their kit made again.</summary>
    void TakeVest(World world, CharacterId wearer, Action<string> note)
    {
        var table = world.Characters;
        if (!table.TryResolveNext(wearer, out int s) || table.Cold(s) is not { Fighter: { } f, Inventory: { } inv } c) return;
        foreach (var item in f.ArmourItems)
        {
            if (item.Record != VestId) continue;
            if (inv.Remove(item))
            {
                if (Population is { } pop) global::Meitou.Simulation.Bodies.CharacterRefresh.Refresh(pop, c, global::Meitou.Simulation.Bodies.CharacterRefreshKind.Equipment);
                Counters.Add("vest.spent");
            }
            break;
        }
    }

    public void Hash(ref StateHasher h)
    {
        h.Add(_next);
        h.Add(Big);
        h.Add(DeadMan);
        h.Add(_charges.Count);
        foreach (var c in _charges)
        {
            h.Add(c.Id); h.Add(c.At); h.Add((int)c.Kind); h.Add(c.Timer); h.Add(c.Age); h.Add(c.Faction); h.Add(c.Planter); h.Add(c.Due); h.Add(c.Mine); h.Add(c.Carrier); h.Add(c.Yaw); h.Add(c.Vehicle); h.Add(c.Vest); h.Add(c.Fuse);
        }
    }

    /// <summary>The save: version 3, the next id, then per charge its id, place, kind, timer, age, faction, planter, mine flag, carrier and
    /// vehicle (version 2 had no vehicle, version 1, 0.3-0.4, no carrier).</summary>
    public void Write(BinaryWriter w)
    {
        w.Write(3);
        w.Write(_next);
        w.Write(_charges.Count(c => !c.Vest));
        foreach (var c in _charges)
        {
            if (c.Vest) continue;   // 0.16.0: the scan finds vests again after a load
            w.Write(c.Id); w.Write(c.At.X); w.Write(c.At.Y); w.Write(c.At.Z); w.Write((byte)c.Kind); w.Write(c.Timer); w.Write(c.Age);
            w.Write(c.Faction); w.Write(c.Planter.Slot); w.Write(c.Planter.Generation); w.Write(c.Mine);
            w.Write(c.Carrier.Slot); w.Write(c.Carrier.Generation); w.Write(c.Yaw);
            w.Write(c.Vehicle);
        }
    }

    /// <summary>Reads what <see cref="Write(BinaryWriter)"/> wrote; nothing there (a 0.2 save) is no charges; bad entries are dropped, never thrown.</summary>
    public string? Read(BinaryReader r)
    {
        _charges.Clear();
        _next = 0;
        try
        {
            if (r.BaseStream.CanSeek && r.BaseStream.Position >= r.BaseStream.Length) return null;
            int version = r.ReadInt32();
            if (version is not (1 or 2 or 3)) return "unknown version";
            int next = r.ReadInt32(), n = r.ReadInt32();
            if (n < 0 || n > MaxCharges) return $"bad count {n}";
            for (int i = 0; i < n; i++)
            {
                var c = new Charge
                {
                    Id = r.ReadInt32(), At = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()), Kind = (Trigger)r.ReadByte(),
                    Timer = r.ReadSingle(), Age = r.ReadSingle(), Faction = r.ReadInt32(),
                };
                int ps = r.ReadInt32(), pg = r.ReadInt32();
                c.Mine = r.ReadBoolean();
                if (c.Mine) c.Kind = Trigger.Pressure;
                if (version >= 2)
                {
                    int cs = r.ReadInt32(), cg = r.ReadInt32();
                    float yaw = r.ReadSingle();
                    if (cs >= 0 && !c.Mine) (c.Carrier, c.Yaw) = (new CharacterId(cs, cg), float.IsFinite(yaw) ? yaw : 0);
                    if (!c.Mine) c.Yaw = float.IsFinite(yaw) ? yaw : 0;
                }
                if (version >= 3)
                {
                    int vid = r.ReadInt32();
                    if (vid > 0 && !c.Mine) c.Vehicle = vid;
                }
                c.Planter = ps >= 0 ? new CharacterId(ps, pg) : CharacterId.None;
                if (c.Id <= 0 || !AirMath.Ok(c.At) || c.Kind > Trigger.Proximity || !float.IsFinite(c.Timer) || !float.IsFinite(c.Age) || c.Age < 0
                    || _charges.Any(o => o.Id == c.Id)) continue;
                c.Timer = c.Kind == Trigger.Timer ? ChargeRules.ClampTimer(c.Timer, ChargeSpec.Ied) : 0;
                _charges.Add(c);
            }
            _next = Math.Max(next, _charges.Count == 0 ? 0 : _charges.Max(c => c.Id));
            return null;
        }
        catch (EndOfStreamException)
        {
            _next = _charges.Count == 0 ? 0 : _charges.Max(c => c.Id);
            return "cut short";
        }
    }
}
