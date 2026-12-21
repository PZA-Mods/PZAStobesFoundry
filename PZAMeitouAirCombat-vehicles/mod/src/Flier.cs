// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// Test only (the headless proof): one character held in the air on a circle, so a weapon has a flyer to hit without a player at the keys.
// Since 0.2 it is a carrier of Meitou API v4 ("Carriers"): the character is held by CharacterCold.ModHold (its own movement, separation and
// facing stop; leaned into the turn by Lean), and the flier publishes a small open floor under its feet in World.CarrierSpaces, so seekers can
// lock onto it as onto any mod's vehicle. The place is still written in Act with Velocity = 0 (F177, harmless under a hold), the centre of
// movement and hold point follow it (F178). Knocked out or killed: the hold ends, its velocity goes to CharacterCold.Launch and Meitou's
// ragdoll takes the fall.
using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Carriers;

namespace PZA.AirCombat.Meitou;

public sealed class Flier
{
    /// <summary>The flier's carrier: this mod's number 1.</summary>
    public static readonly CarrierId Carrier = CarrierId.Of("pza.aircombat", 1);
    /// <summary>Climb rate to the circle's height, u/s; the floor's half size, u.</summary>
    const float Climb = 120f, Deck = 8f;

    public bool Active { get; private set; }
    public CharacterId Id { get; private set; }
    public Vector3 Velocity { get; private set; }
    /// <summary>The path's acceleration (the centripetal pull of the circle, and the climb's changes), u/s^2.</summary>
    public Vector3 Acceleration { get; private set; }
    Vector3 _centre, _at;
    float _radius, _speed, _angle, _height;
    long _pinned;
    /// <summary>Bodies let down while conscious, flown straight down to the ground before the hold ends (headless 2026-12-04: released in
    /// mid-air they floated there, and a flak mount rightly shot one down).</summary>
    readonly List<(CharacterId Id, Vector3 At, bool Down)> _landing = [];

    public bool Is(CharacterId id) => Active && Id == id;

    public void Command(World world, FlierCommand f, Action<string> note)
    {
        if (!f.On)
        {
            if (Active && f.Id == Id) Land(world, "let down", note);
            return;
        }
        var table = world.Characters;
        if (!table.TryResolveNext(f.Id, out int slot) || table.Cold(slot) is not { Medical: { Dead: false, Incapacitated: false } } cold)
        {
            note($"flier refused: c:{f.Id.Slot}.{f.Id.Generation} gone or down");
            return;
        }
        if (Active) Land(world, "replaced", note);
        var feet = table.Next[slot].Position;
        (_radius, _speed) = (Math.Clamp(f.Radius, 50f, 3000f), Math.Clamp(f.Speed, 0f, 400f));
        _height = feet.Y + Math.Clamp(f.Altitude, 30f, 3000f);
        _centre = feet - new Vector3(0, 0, _radius);   // the circle passes through where it stands
        (_angle, _at, Velocity, Id, Active, _pinned) = (0f, feet, Vector3.Zero, f.Id, true, 0);
        global::Meitou.Simulation.Ai.TaskStart.Stand(table, slot);
        cold.ModHold = new CharacterHold(Carrier);
        Counters.Add("flier.start");
        note($"flier c:{Id.Slot}.{Id.Generation} up (ModHold, carrier floor): circle {_radius / 10:0} m round {AirSystem.V(_centre)}, "
             + $"{(_height - feet.Y) / 10:0} m up, {_speed / 10:0.0} m/s");
    }

    /// <summary>SlowWorld: the next place on the circle (climbing first), the hold's lean and the floor; let go when the body is down.</summary>
    public void Step(World world, float dt, Action<string> note)
    {
        StepLanding(world, dt, note);
        if (!Active)
        {
            world.CarrierSpaces.SetFloors(Carrier.Owner, []);
            return;
        }
        var table = world.Characters;
        if (!table.TryResolveNext(Id, out int slot) || table.Cold(slot) is not { } cold)
        {
            Active = false;
            return;
        }
        if (cold.Medical is not { Dead: false, Incapacitated: false })
        {
            Drop(world, "down", note);
            return;
        }
        _angle += _speed / _radius * dt;
        var ring = _centre + new Vector3(MathF.Sin(_angle) * _radius, 0, MathF.Cos(_angle) * _radius);
        float y = MathF.Min(_height, _at.Y + Climb * dt);
        var next = new Vector3(ring.X, y, ring.Z);
        var before = Velocity;
        Velocity = dt > 0 ? (next - _at) / dt : Vector3.Zero;
        Acceleration = dt > 0 && before != Vector3.Zero ? (Velocity - before) / dt : Vector3.Zero;
        _at = next;
        float yaw = Velocity.LengthSquared() > 1 ? MathF.Atan2(Velocity.X, Velocity.Z) : 0f;   // F169: yaw faces (sin, cos) on X / Z
        // banked into the turn: tan(bank) = v^2 / (r g), the coordinated turn
        float bank = MathF.Atan2(_speed * _speed, _radius * -AirMath.Gravity.Y);
        if (cold.ModHold is { } hold) hold.Lean = Quaternion.CreateFromAxisAngle(Vector3.Normalize(Velocity.LengthSquared() > 1 ? Velocity : Vector3.UnitZ), -bank);
        var ground = new Vector3(next.X, _centre.Y, next.Z);
        if (cold.CentreOfMovement is not null) cold.CentreOfMovement = ground;
        if (cold.HoldPoint is not null) cold.HoldPoint = ground;
        world.CarrierSpaces.SetFloors(Carrier.Owner,
            [new CarrierFloor(Carrier, next, Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw), next.Y, [new FloorArea(new Vector2(-Deck), new Vector2(Deck))])]);
        Counters.Add("flier.ticks");
    }

    /// <summary>Act: the place written with Velocity 0.</summary>
    public void Write(World world, Partition partition)
    {
        var table = world.Characters;
        foreach (var (lid, lat, _) in _landing)
        {
            if (!table.TryResolveNext(lid, out int ls) || ls < partition.Start || ls >= partition.End) continue;
            table.Next[ls].Position = lat;
            table.Next[ls].Velocity = Vector3.Zero;
        }
        if (!Active) return;
        if (!table.TryResolveNext(Id, out int slot) || slot < partition.Start || slot >= partition.End) return;
        ref var m = ref table.Next[slot];
        if (Vector3.DistanceSquared(m.Position, _at) > 25f + (Velocity * world.TickSeconds).LengthSquared() * 4)
        {
            _pinned++;
            Counters.Add("flier.pinned");
        }
        m.Position = _at;
        m.Velocity = Vector3.Zero;
        if (Velocity.LengthSquared() > 1) m.Yaw = MathF.Atan2(Velocity.X, Velocity.Z);
    }

    /// <summary>Let go in the air: the hold ends, the body keeps its velocity (Launch) and Meitou's ragdoll takes it down.</summary>
    public void Drop(World world, string why, Action<string> note)
    {
        if (!Active) return;
        Active = false;
        world.CarrierSpaces.SetFloors(Carrier.Owner, []);
        if (world.Characters.TryResolveNext(Id, out int slot) && world.Characters.Cold(slot) is { } cold)
        {
            cold.ModHold = null;
            if ((cold.Launch?.LengthSquared() ?? 0f) < 1f) cold.Launch = Velocity;
            float ground = world.Walkability.GroundHeight(_at.X, _at.Z, _at.Y);
            var below = new Vector3(_at.X, float.IsFinite(ground) ? ground : _centre.Y, _at.Z);
            if (cold.CentreOfMovement is not null) cold.CentreOfMovement = below;
            if (cold.HoldPoint is not null) cold.HoldPoint = below;
        }
        Counters.Add("flier.drop." + why.Replace(' ', '_'));
        note($"flier c:{Id.Slot}.{Id.Generation} {why} at {AirSystem.V(_at)}, {Velocity.Length() / 10:0.0} m/s; pinned {_pinned} times while held");
    }

    /// <summary>A conscious flier is not dropped: it keeps its hold and is flown straight down (Climb u/s) to land.</summary>
    void Land(World world, string why, Action<string> note)
    {
        Active = false;
        world.CarrierSpaces.SetFloors(Carrier.Owner, []);
        _landing.Add((Id, _at, false));
        Counters.Add("flier.landing." + why.Replace(' ', '_'));
        note($"flier c:{Id.Slot}.{Id.Generation} {why}: flying down from {AirSystem.V(_at)}");
    }

    /// <summary>SlowWorld: each landing body a step lower; on the ground (or knocked down on the way) its hold ends where it is.</summary>
    void StepLanding(World world, float dt, Action<string> note)
    {
        var table = world.Characters;
        for (int i = _landing.Count - 1; i >= 0; i--)
        {
            var (id, at, done) = _landing[i];
            if (!table.TryResolveNext(id, out int slot) || table.Cold(slot) is not { } cold)
            {
                _landing.RemoveAt(i);
                continue;
            }
            float ground = world.Walkability.GroundHeight(at.X, at.Z, at.Y + 1f);
            bool down = cold.Medical is not { Dead: false, Incapacitated: false };
            if (done || down || !float.IsFinite(ground))
            {
                if (cold.ModHold?.By == Carrier) cold.ModHold = null;
                if (cold.CentreOfMovement is not null) cold.CentreOfMovement = at;
                if (cold.HoldPoint is not null) cold.HoldPoint = at;
                _landing.RemoveAt(i);
                Counters.Add(down ? "flier.landing.down" : "flier.landed");
                note($"flier c:{id.Slot}.{id.Generation} {(down ? "down while landing" : "landed")} at {AirSystem.V(at)}");
                continue;
            }
            at.Y = MathF.Max(ground, at.Y - Climb * dt);
            _landing[i] = (id, at, at.Y <= ground + 0.5f);
        }
    }

    public string Describe() => Active ? $"flier c:{Id.Slot}.{Id.Generation} at {AirSystem.V(_at)} vel {AirSystem.V(Velocity)}" : "no flier";

    public void Hash(ref StateHasher h)
    {
        h.Add(_landing.Count);
        foreach (var (lid, lat, ldone) in _landing)
        {
            h.Add(lid); h.Add(lat); h.Add(ldone);
        }
        h.Add(Active); h.Add(Id); h.Add(_at); h.Add(Velocity); h.Add(_angle); h.Add(_centre); h.Add(_radius); h.Add(_speed); h.Add(_height);
    }
}
