// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// The link to deseven's VehicleFramework (the base of MadBeep's cars, boats and helicopters; AGPL-3.0, github.com/deseven/MeitouVehicleFramework):
// found at run time by type name among the world's systems; neither mod references the other, so nothing of it is linked into this DLL.
// Without the framework (or a version whose members moved) nothing happens: one log line says why.
// Simulation side, serial phases only (AirSystem.SlowWorld). What it uses, all public in the framework:
// - VehicleSystem.Publish(world) (ISnapshotSource, side-effect free): every vehicle's VehicleSnapshot (id, definition, position, rotation, riders,
//   health, broken / destroyed, flight); read at most once per tick.
// - the definition's Size (the main body box, centred at the vehicle's origin), Boxes (BodyBox: centre, full size, Carries false = a rotor's
//   sweep), Medium (Air), DriverSeat.
// - DamageVehicle(VehicleId, float): "a mod's explosion", deferred to the next tick through World.Defer (deterministic, the engine's own route).
using System.Linq.Expressions;
using System.Numerics;
using System.Reflection;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace PZA.AirCombat.Meitou;

/// <summary>A framework vehicle as Air Combat sees it this tick.</summary>
public sealed record VehicleTarget(int Id, string Def, Vector3 Position, Quaternion Rotation, HitBox[] Boxes, bool Air, float Above, float Health,
    bool Broken, bool Destroyed, CharacterId Crew)
{
    /// <summary>0.17.18: who sits in each seat (VehicleSnapshot.Riders, by seat; CharacterId.None for an empty one).</summary>
    public CharacterId[] Riders { get; init; } = [];
    /// <summary>2026-12-27: the seat that steers (-1: not known).</summary>
    public int DriverSeat { get; init; } = -1;
    /// <summary>The aim point: the vehicle's origin (VehicleFramework: the middle of its body box).</summary>
    public Vector3 Aim => Position;
}

public sealed class VehicleLink
{
    const string SystemType = "VehicleFramework.Vehicles.VehicleSystem";
    const string DamageType = "VehicleFramework.Vehicles.DamageVehicle";
    /// <summary>0.9.6: "a blow to a vehicle (a mod's blast or ram)": the body's velocity changes at once (the framework's main since 2026-12-11; optional).</summary>
    const string ShoveType = "VehicleFramework.Vehicles.ShoveVehicle";
    const string IdType = "VehicleFramework.Vehicles.VehicleId";
    /// <summary>An air vehicle this high over what lies under it is flying (u; under it: landed, a ground target).</summary>
    public const float Airborne = 20f;
    /// <summary>At most this many vehicles are read in one tick (a cap, logged when reached).</summary>
    public const int MaxVehicles = 256;

    ISnapshotSource? _system;
    bool _tried, _broken;
    long _readTick = long.MinValue;
    readonly List<VehicleTarget> _now = [];
    readonly Dictionary<object, HitBox[]> _shapes = new(ReferenceEqualityComparer.Instance);

    PropertyInfo? _all, _id, _idValue, _def, _defId, _medium, _size, _boxes, _boxCentre, _boxSize, _boxCarries, _driverSeat,
        _pos, _rot, _riders, _health, _brokenP, _destroyed, _flight, _above, _tick, _shoveAt;
    ConstructorInfo? _damage, _newId, _shove;

    /// <summary>The framework's vehicle system is in this world and its members bound.</summary>
    public bool Linked => _system is not null && !_broken;

    /// <summary>Once per world: finds the system and binds what is used; one log line either way.</summary>
    bool Bind(World world)
    {
        if (_tried) return Linked;
        _tried = true;
        try
        {
            var sys = world.Systems.FirstOrDefault(s => s.GetType().FullName == SystemType);
            if (sys is not ISnapshotSource source)
            {
                Log.Line("vehicles: VehicleFramework not in this world: no vehicles to shoot");
                return false;
            }
            var asm = sys.GetType().Assembly;
            Type? damage = asm.GetType(DamageType), idType = asm.GetType(IdType);
            _idValue = idType?.GetProperty("Value");
            _newId = idType?.GetConstructor([typeof(int)]);
            _damage = damage is null || idType is null ? null : damage.GetConstructor([idType, typeof(float)]);
            _tick = damage?.GetProperty("Tick");
            var shove = asm.GetType(ShoveType);
            _shove = shove is null || idType is null ? null : shove.GetConstructor([idType, typeof(Vector3)]);
            _shoveAt = shove?.GetProperty("At");
            var missing = new List<string>();
            if (_idValue is null || _newId is null) missing.Add("VehicleId");
            if (_damage is null || _tick is null) missing.Add("DamageVehicle");
            if (missing.Count > 0)
            {
                Log.Line($"vehicles: VehicleFramework found but {string.Join(", ", missing)} not as expected: not linked");
                return false;
            }
            _system = source;
            Log.Line($"vehicles: linked to VehicleFramework ({asm.GetName().Version}): missiles and guns take its vehicles, hits damage them"
                + (_shove is null ? "; no ShoveVehicle in this version: blasts cannot throw its vehicles (a wreck still blows itself up)"
                    : _shoveAt is not null ? "; blasts throw and tip them (ShoveVehicle.At)" : "; blasts throw them (ShoveVehicle)"));
        }
        catch (Exception e)
        {
            Log.Exception("vehicles.bind", e);
            _system = null;
        }
        return Linked;
    }

    /// <summary>The vehicles as last read (the published view; never reads the framework itself).</summary>
    public IReadOnlyList<VehicleTarget> Now => _now;

    /// <summary>The vehicles this tick (read once a tick, on first use; empty without the framework or after a fault).</summary>
    public IReadOnlyList<VehicleTarget> Read(World world)
    {
        if (_readTick == world.Tick) return _now;
        _readTick = world.Tick;
        _now.Clear();
        if (!Bind(world) || _system is null) return _now;
        try
        {
            if (_system.Publish(world) is not { } views) return _now;
            _all ??= views.GetType().GetProperty("All");
            if (_all?.GetValue(views) is not System.Collections.IEnumerable all) return _now;
            foreach (var v in all)
            {
                if (_now.Count >= MaxVehicles)
                {
                    Counters.Add("vehicles.cap");
                    break;
                }
                if (Of(v) is { } t) _now.Add(t);
            }
            Counters.Add("vehicles.read");
        }
        catch (Exception e)
        {
            // a framework that changed under us: off for the rest of this world, the game runs on
            Log.Exception("vehicles.read", e);
            _broken = true;
            _now.Clear();
        }
        return _now;
    }

    /// <summary>One VehicleSnapshot as a target (null when a member is missing).</summary>
    VehicleTarget? Of(object v)
    {
        var t = v.GetType();
        _id ??= t.GetProperty("Id");
        _def ??= t.GetProperty("Definition");
        _pos ??= t.GetProperty("Position");
        _rot ??= t.GetProperty("Rotation");
        _riders ??= t.GetProperty("Riders");
        _health ??= t.GetProperty("Health");
        _brokenP ??= t.GetProperty("Broken");
        _destroyed ??= t.GetProperty("Destroyed");
        _flight ??= t.GetProperty("Flight");
        if (_id?.GetValue(v) is not { } idBox || _idValue!.GetValue(idBox) is not int id || _def?.GetValue(v) is not { } def
            || _pos?.GetValue(v) is not Vector3 pos || _rot?.GetValue(v) is not Quaternion rot) return null;

        var dt = def.GetType();
        _defId ??= dt.GetProperty("Id");
        _medium ??= dt.GetProperty("Medium");
        _driverSeat ??= dt.GetProperty("DriverSeat");
        bool air = _medium?.GetValue(def)?.ToString() == "Air";
        float above = 0f;
        if (_flight?.GetValue(v) is { } flight)
        {
            _above ??= flight.GetType().GetProperty("Above");
            if (_above?.GetValue(flight) is float a && float.IsFinite(a)) above = a;
        }
        var crew = CharacterId.None;
        var seats = _riders?.GetValue(v) as CharacterId[] ?? [];
        if (_riders?.GetValue(v) is CharacterId[] riders)
        {
            int driver = _driverSeat?.GetValue(def) is int ds ? ds : -1;
            if (driver >= 0 && driver < riders.Length && !riders[driver].IsNone) crew = riders[driver];
            else crew = riders.FirstOrDefault(r => !r.IsNone);
        }
        return new VehicleTarget(id, _defId?.GetValue(def) as string ?? "?", pos, rot, Shape(def), air, above,
            _health?.GetValue(v) is float h ? h : 1f, _brokenP?.GetValue(v) is true, _destroyed?.GetValue(v) is true, crew) { Riders = seats, DriverSeat = _driverSeat?.GetValue(def) is int steers ? steers : -1 };
    }

    /// <summary>A definition's boxes, half sizes, once per definition: the main body box at the origin, then its BodyBoxes.</summary>
    HitBox[] Shape(object def)
    {
        if (_shapes.TryGetValue(def, out var known)) return known;
        var dt = def.GetType();
        _size ??= dt.GetProperty("Size");
        _boxes ??= dt.GetProperty("Boxes");
        var list = new List<HitBox>();
        if (_size?.GetValue(def) is Vector3 size) list.Add(new HitBox(Vector3.Zero, size * 0.5f, true));
        if (_boxes?.GetValue(def) is System.Collections.IEnumerable boxes)
            foreach (var b in boxes)
            {
                var bt = b.GetType();
                _boxCentre ??= bt.GetProperty("Centre");
                _boxSize ??= bt.GetProperty("Size");
                _boxCarries ??= bt.GetProperty("Carries");
                if (_boxCentre?.GetValue(b) is Vector3 c && _boxSize?.GetValue(b) is Vector3 s)
                    list.Add(new HitBox(c, s * 0.5f, _boxCarries?.GetValue(b) is not false));
            }
        return _shapes[def] = [.. list];
    }

    /// <summary>The vehicle with this id this tick (null: gone).</summary>
    public VehicleTarget? Find(World world, int id)
    {
        foreach (var t in Read(world)) if (t.Id == id) return t;
        return null;
    }

    /// <summary><paramref name="amount"/> damage to vehicle <paramref name="id"/>, taken at the next tick (World.Defer: serial phases). False when not linked.</summary>
    /// <summary>Whether this framework takes a blow's velocity (ShoveVehicle).</summary>
    public bool CanShove => Linked && _shove is not null;

    /// <summary>A blow: vehicle <paramref name="id"/>'s body gains <paramref name="velocity"/> (u/s) at the next tick, optionally at world point
    /// <paramref name="at"/> (ShoveVehicle.At, PR #8) so an off-centre blast tips or rolls the vehicle. False without ShoveVehicle.</summary>
    public bool Shove(World world, int id, Vector3 velocity, Vector3? at = null)
    {
        if (!CanShove || !AirMath.Ok(velocity) || velocity.LengthSquared() < 1f) return false;
        try
        {
            var cmd = (SimCommand)_shove!.Invoke([_newId!.Invoke([id]), velocity]);
            if (at is { } p && _shoveAt is not null && AirMath.Ok(p)) _shoveAt.SetValue(cmd, p);
            _tick!.SetValue(cmd, world.Tick + 1);
            world.Defer(cmd);
            Counters.Add("vehicles.shove");
            return true;
        }
        catch (Exception e)
        {
            Log.Exception("vehicles.shove", e);
            _shove = null;
            return false;
        }
    }

    /// <summary>Registers a display-only blast VFX hook on VehicleFrameworkMod.AddBlastEffect (PR #7) when present. No-op on older versions.</summary>
    public static bool AttachBlastEffect(ModContext context, Func<Vector3, float, int, bool, bool, bool> handler)
    {
        try
        {
            if (!context.HasDependency("VehicleFramework")) return false;
            var vf = context.Dependency<object>("VehicleFramework");
            if (vf is null) return false;
            var add = vf.GetType().GetMethod("AddBlastEffect", BindingFlags.Public | BindingFlags.Instance);
            if (add is null)
            {
                Log.Line("vehicles: VehicleFramework lacks AddBlastEffect (PR #7); stock vehicle blast particles stay active");
                return false;
            }
            var paramType = add.GetParameters() is [{ ParameterType: var pt }] && pt.IsGenericType && pt.GetGenericTypeDefinition() == typeof(Func<,>)
                ? pt.GetGenericArguments()[0] : null;
            if (paramType is null) return false;
            var pPoint = paramType.GetProperty("Point");
            var pSize = paramType.GetProperty("Size");
            var pSeed = paramType.GetProperty("Seed");
            var pFirst = paramType.GetProperty("First");
            var pUnder = paramType.GetProperty("Underwater");
            if (pPoint is null || pSize is null || pSeed is null || pFirst is null || pUnder is null) return false;

            var arg = Expression.Parameter(paramType, "e");
            var call = Expression.Invoke(
                Expression.Constant(handler),
                Expression.Property(arg, pPoint),
                Expression.Property(arg, pSize),
                Expression.Property(arg, pSeed),
                Expression.Property(arg, pFirst),
                Expression.Property(arg, pUnder));
            var del = Expression.Lambda(typeof(Func<,>).MakeGenericType(paramType, typeof(bool)), call, arg).Compile();
            add.Invoke(vf, [del]);
            Log.Line("vehicles: hooked VehicleFrameworkMod.AddBlastEffect (vehicle blasts and shell bursts use Foundry VFX)");
            return true;
        }
        catch (Exception e)
        {
            Log.Exception("vehicles.blast_hook", e);
            return false;
        }
    }

    public bool Damage(World world, int id, float amount)
    {
        if (!Linked || !(amount > 0) || !float.IsFinite(amount)) return false;
        try
        {
            var cmd = (SimCommand)_damage!.Invoke([_newId!.Invoke([id]), amount]);
            _tick!.SetValue(cmd, world.Tick + 1);
            world.Defer(cmd);
            Counters.Add("vehicles.damage");
            return true;
        }
        catch (Exception e)
        {
            Log.Exception("vehicles.damage", e);
            _broken = true;
            return false;
        }
    }
}
