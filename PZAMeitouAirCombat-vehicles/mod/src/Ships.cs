// Stobe's Foundry by PZA: the moored carrier (2026-12-26). Author: PZA. Licence: GPLv3 or later.
// User: "have them keep doing their work on the Leviathan ACC". First version: she lies at one of the places in Core\Mooring.cs, only when asked for; aircraft use her flight deck
// (Core\Deck.cs) and people walk on it, on the game's own walking map (boxes set by ShipShow, below). Nobody gets inside: her hull is an obstacle, and there is no way down yet.
// Going aboard and ashore is by order (a boat, not drawn). Saved: where she lies and who stood on her deck; taking her away puts everybody ashore first.
using System.Numerics;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Navigation;
using Meitou.Simulation.Population;

namespace PZA.AirCombat.Meitou;

/// <summary>A ship for the drawing and the walking map. <paramref name="Floor"/>: the walking map has her deck.</summary>
public readonly record struct ShipView(int Id, Vector3 At, float Yaw, float Speed, bool Moored, bool Floor);

public sealed partial class Planes
{
    /// <summary>How near the ship's middle people must be for the boat, u.</summary>
    public const float BoatReach = 5000f;
    /// <summary>A height this near the deck's (u) is standing on it.</summary>
    const float OnIt = 15f;
    const string ShipHere = "The Leviathan carrier lies at anchor {1} km from here", ShipGone = "The Leviathan carrier is gone, everybody is ashore", NoShip = "No carrier here",
        ShipFar = "Too far from the carrier: come within 500 m of it", ShipWait = "Her deck is not ready to walk on yet: try again in a moment";

    readonly List<Vector3> _aboard = [], _lift = [];
    int _shipTick, _liftFor;

    /// <summary>0.44.0 (AirSystem): she is about to go, so her gun crews get up; and who sits at one of her guns.</summary>
    public Action<World, Action<string>>? Leaving { get; set; }
    public Func<CharacterId, bool>? Mans { get; set; }

    internal Deck? Moored => _decks.FirstOrDefault(d => d.Moored);

    public ShipView[] Ships() => [.. _decks.Select(d => new ShipView(d.Id, d.At, (float)d.Yaw, (float)d.Speed, d.Moored, d.Moored && _floor))];
    bool _floor;

    void PutShip(World world, PlaneCommand c, Action<string> note)
    {
        int slot = world.Characters.TryResolveNext(c.Pilot, out int ps) ? ps : AirSystem.Leader(world);
        if (c.Force) { TakeShip(world, note); return; }
        if (slot < 0) return;
        var from = world.Characters.Next[slot].Position;
        TakeShip(world, note, quiet: true);
        var m = Mooring.Nearest(from.X, from.Z);
        var ship = new Deck(++_nextDeck, DeckShape.Elder, new(m.X, Water + DeckShape.ElderOver, m.Z), m.Heading * Math.PI / 180, 0) { Moored = true };
        _decks.Add(ship);
        Counters.Add("ship.moored");
        note($"ship {ship.Id}: moored at {AirSystem.V(ship.At)}, heading {m.Heading:0} deg, shore at ({m.ShoreX:0},{m.ShoreZ:0})");
        Say(false, ShipHere, [$"{(Flat(ship.At) - Flat(from)).Length() / 10000f:0.0}"]);
    }

    /// <summary>Every deck goes: craft on it first, then the people, ashore.</summary>
    void TakeShip(World world, Action<string> note, bool quiet = false)
    {
        foreach (var p in _planes.Where(p => p.Deck != 0).ToArray()) Remove(world, p, note);
        if (Moored is { } ship)
        {
            Leaving?.Invoke(world, note);
            int n = 0;
            for (int s = 0; s < world.Characters.HighWater; s++) if (Stands(world, s, ship)) { Ashore(world, s, ship); n++; }
            Counters.Add("ship.removed");
            note($"ship {ship.Id}: gone, {n} put ashore");
            if (!quiet) Say(false, ShipGone, []);
        }
        else if (!quiet && _decks.Count == 0) Say(true, NoShip, []);
        _decks.Clear();
        _aboard.Clear();
        _lift.Clear();
        _floor = false;
    }

    static bool Stands(World world, int slot, Deck ship) =>
        world.Characters.Cold(slot) is { ModHold: null } && world.Characters.Next[slot].Position is var at && MathF.Abs(at.Y - ship.At.Y) < OnIt && ship.Shape.Holds(ship.Local(at.X, at.Z));

    static void Ashore(World world, int slot, Deck ship)
    {
        var m = Mooring.Nearest(ship.At.X, ship.At.Z);
        if (world.Characters.Cold(slot) is not { } cold) return;
        float y = world.Walkability.TerrainHeight(m.ShoreX, m.ShoreZ);
        PutDown(world, slot, cold, new(m.ShoreX + slot % 5 * 12f, 0, m.ShoreZ + slot / 5 % 5 * 12f), new(m.ShoreX, float.IsFinite(y) ? y : Water + 10f, m.ShoreZ));
    }

    /// <summary>The boat: one of the player's people onto the deck, or off it.</summary>
    void Boat(World world, PlaneCommand c, bool aboard, Action<string> note)
    {
        if (Moored is not { } ship) { Say(true, NoShip, []); return; }
        if (!world.Characters.TryResolveNext(c.Pilot, out int slot) || Unfit(world, slot, out var cold) is not null) { Counters.Add("ship.refused"); Say(true, PilotBusy, []); return; }
        bool on = Stands(world, slot, ship);
        if (on == aboard) return;
        if (!aboard) { Ashore(world, slot, ship); Counters.Add("ship.ashore"); note($"ship {ship.Id}: {cold.Name} ashore at {AirSystem.V(world.Characters.Next[slot].Position)}"); return; }
        if ((Flat(world.Characters.Next[slot].Position) - Flat(ship.At)).Length() > BoatReach) { Counters.Add("ship.refused"); Say(true, ShipFar, []); return; }
        if (!Ready(world, ship)) { Counters.Add("ship.refused"); Say(true, ShipWait, []); return; }
        SeatHold.Sit(world, slot);
        Put(world, slot, cold, ship.Place(new(-150f - slot % 4 * 14f, -80f - slot / 4 % 6 * 14f)));
        Counters.Add("ship.aboard");
        note($"ship {ship.Id}: {cold.Name} aboard at {AirSystem.V(world.Characters.Next[slot].Position)}");
    }

    static void Put(World world, int slot, CharacterCold cold, Vector3 spot)
    {
        ref var m = ref world.Characters.Next[slot];
        (m.Position, m.Velocity) = (spot, Vector3.Zero);
        if (cold.CentreOfMovement is not null) cold.CentreOfMovement = spot;
        if (cold.HoldPoint is not null) cold.HoldPoint = spot;
    }

    /// <summary>The walking map has her deck: fore, middle and aft.</summary>
    static bool Ready(World world, Deck ship)
    {
        foreach (float along in (ReadOnlySpan<float>)[900f, 0f, -850f])
        {
            var at = ship.Place(new(0, along));
            if (!(MathF.Abs(world.Walkability.GroundHeight(at.X, at.Z, at.Y + 5f) - at.Y) < 6f)) return false;
        }
        return true;
    }

    /// <summary>Each tick: who stands on her (for the save), and after a load they are kept up until the walking map has her deck again.</summary>
    void StepShip(World world, Action<string> note)
    {
        if (Moored is not { } ship) return;
        if (++_shipTick % 5 != 0 && _lift.Count == 0) return;
        bool ready = Ready(world, ship);
        if (ready && !_floor) { Counters.Add("ship.floor"); note($"ship {ship.Id}: her deck is on the walking map"); }
        _floor = ready;
        var table = world.Characters;
        if (_lift.Count > 0)
        {
            for (int s = 0; s < table.HighWater; s++)
            {
                if (table.Cold(s) is not { ModHold: null } cold) continue;
                var at = table.Next[s].Position;
                if (at.Y > ship.At.Y - OnIt || !_lift.Any(q => (Flat(q) - Flat(at)).Length() < 60f)) continue;
                Put(world, s, cold, at with { Y = ship.At.Y });
                Counters.Add("ship.kept_up");
            }
            // a second after the floor is there, or two minutes without one: then they swim
            _liftFor = ready ? Math.Min(_liftFor, 30) - 1 : _liftFor - 1;
            if (_liftFor <= 0) { note($"ship {ship.Id}: {_lift.Count} aboard again after the load, floor {(ready ? "there" : "missing")}"); _lift.Clear(); }
        }
        _aboard.Clear();
        for (int s = 0; s < table.HighWater; s++) if (Stands(world, s, ship) || Mans?.Invoke(table.IdOf(s)) == true) _aboard.Add(table.Next[s].Position);
    }

    const int ShipTag = 0x31504853;   // "SHP1"
    const int MostAboard = 512;

    void WriteShip(BinaryWriter w)
    {
        if (Moored is not { } ship) return;   // nothing in the save without her
        var on = _aboard.Count > 0 ? _aboard : _lift;
        var seats = _planes.Where(p => p.Deck == ship.Id).SelectMany(p => p.Second.IsNone ? p.Pilot.IsNone ? Array.Empty<Vector3>() : [SeatAt(p)] : [SeatAt(p), SeatAt(p, false)]);
        var all = on.Concat(seats).Take(MostAboard).ToArray();
        w.Write(ShipTag);
        w.Write(ship.At.X); w.Write(ship.At.Z); w.Write((float)ship.Yaw);
        w.Write(all.Length);
        foreach (var p in all) { w.Write(p.X); w.Write(p.Z); }
    }

    string? ReadShip(BinaryReader r)
    {
        _aboard.Clear();
        _lift.Clear();
        _floor = false;
        if (r.BaseStream.CanSeek && r.BaseStream.Position >= r.BaseStream.Length) return null;
        if (r.ReadInt32() != ShipTag) return "unknown ship section";
        float x = r.ReadSingle(), z = r.ReadSingle(), yaw = r.ReadSingle();
        int n = r.ReadInt32();
        if (!AirMath.Ok(new Vector3(x, 0, z)) || !float.IsFinite(yaw) || n is < 0 or > MostAboard) return "bad ship";
        var ship = new Deck(++_nextDeck, DeckShape.Elder, new(x, Water + DeckShape.ElderOver, z), yaw, 0) { Moored = true };
        _decks.Add(ship);
        for (int i = 0; i < n; i++)
        {
            var p = new Vector3(r.ReadSingle(), ship.At.Y, r.ReadSingle());
            if (AirMath.Ok(p)) _lift.Add(p);
        }
        _liftFor = 3600;
        return null;
    }
}

/// <summary>Draws her and keeps her deck in the walking map. Host frame.</summary>
public sealed class ShipShow(ModContext context)
{
    static readonly string[] Near = ["pza_carrier_hull.mesh", "pza_carrier_neck.mesh", "pza_carrier_shell.mesh", "pza_carrier_tail.mesh", "pza_carrier_fins.mesh", "pza_carrier_rudder.mesh",
        "pza_carrier_props.mesh", "pza_carrier_glass.mesh", "pza_carrier_floor1.mesh", "pza_carrier_floor3.mesh"];
    const string Far = "pza_carrier_far_skin.mesh";
    /// <summary>From this far (u) the coarse skin, and none beyond the second. Between the two the change waits this much, so it does not flicker.</summary>
    public const float FarFrom = 14000f, Gone = 90000f, Slack = 1000f;
    const string Key = "ship";

    (int Id, int Generation) _set;
    /// <summary>Test runs only (air testfloor): 1 without the hull, 2 the floor and the gangway alone.</summary>
    public static int Trial;
    int _trial;
    bool _far;

    public void Frame(AirView view, AirView? before, ModFrame f)
    {
        var ship = view.Ships.Length > 0 ? view.Ships[0] : default;
        Floor(ship);
        if (ship.Id == 0) return;
        var at = ship.At;
        if (ship.Speed > 0 && before?.Ships.FirstOrDefault(s => s.Id == ship.Id) is { Id: > 0 } was) at = Vector3.Lerp(was.At, at, (float)Math.Clamp(f.Alpha, 0, 1));
        float away = Vector3.Distance(f.CameraEye, at);
        if (!(away < Gone)) return;
        _far = away > FarFrom + (_far ? -Slack : Slack);
        var place = Matrix4x4.CreateRotationY(ship.Yaw) * Matrix4x4.CreateTranslation(at - new Vector3(0, DeckShape.Elder.Depth, 0));
        // two lists that never change: a changed list is loaded again and is gone meanwhile (PlaneLook)
        context.Meshes.Draw("ship", [.. Near.Select(m => new ModMesh(m, PlaneLook.Show(!_far, place, place)))]);
        context.Meshes.Draw("shipfar", [new ModMesh(Far, PlaneLook.Show(_far, place, place))]);
    }

    void Floor(ShipView ship)
    {
        if (context.Navigation is not { } nav) return;
        var want = ship is { Id: > 0, Moored: true } ? (ship.Id, nav.Generation) : (0, nav.Generation);
        if (want == _set && _trial == Trial) return;
        _trial = Trial;
        if (want.Item1 == 0) { if (_set.Id != 0 && _set.Generation == nav.Generation) nav.Remove(Key); _set = want; return; }
        if (!nav.Set(Shape(DeckShape.Elder, ship.At, ship.Yaw))) return;
        _set = want;
        Log.Line($"ship {ship.Id}: deck and hull given to the walking map");
    }

    /// <summary>Her deck as walkable boxes with their tops at the deck's height, what stands on it and the hull under it as obstacles.</summary>
    public static NavRuntimeShape Shape(DeckShape shape, Vector3 at, float yaw)
    {
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw);
        NavBox Box(Vector3 centre, Vector3 half, bool walk) => new(at + Vector3.Transform(centre, turn), turn, half, walk);
        var boxes = new List<NavBox>();
        foreach (var p in FloorPiece.Of(shape)) boxes.Add(Box(new((p.X0 + p.X1) / 2, -5f, (p.Y0 + p.Y1) / 2), new((p.X1 - p.X0) / 2, 5f, (p.Y1 - p.Y0) / 2), true));
        foreach (var (centre, half, pitch) in Gangway.Boxes(DeckShape.ElderOver)) boxes.Add(Box(centre, half, true) with { Rotation = turn * Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch) });
        if (Trial < 2) foreach (var b in shape.Standing) if (b.Centre.Y - b.Half.Y < 1f) boxes.Add(Box(b.Centre, b.Half, false));
        if (Trial < 1) boxes.Add(Box(new(0, -shape.Depth / 2 - 15f, 0), new(240f, shape.Depth / 2 - 15f, 1150f), false));
        return new(Key, at, boxes);
    }
}
