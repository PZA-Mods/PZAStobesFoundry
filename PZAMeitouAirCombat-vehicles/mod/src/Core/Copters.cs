// Stobe's Foundry by PZA: the vehicle framework's helicopters as an aircraft sees them (2026-12-25). Author: PZA. Licence: GPLv3 or later.
// For the lead mark and the rear gun: in the air (VehicleLink.Airborne), whole, with a living crew. The framework publishes no velocity:
// it is measured from tick to tick, as AirSystem.Track does for the flak. No Random, no clock.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>A flyer that is no aircraft of ours: where, how fast (u/s), whose.</summary>
public readonly record struct FlyerView(Vector3 At, Vector3 Velocity, int Faction);

public sealed class Copters
{
    readonly Dictionary<int, Vector3> _was = [];
    readonly List<FlyerView> _now = [];

    public IReadOnlyList<FlyerView> Now => _now;

    /// <summary>Does it fly: the same rule as the flak's (Mounts.Pick).</summary>
    public static bool Flies(VehicleTarget v) => v.Air && v.Above >= VehicleLink.Airborne && !v.Broken && !v.Destroyed && AirMath.Ok(v.Aim);

    /// <summary>Once a tick. <paramref name="side"/>: the crew's faction, null for nobody alive aboard.</summary>
    public void Step(IReadOnlyList<VehicleTarget> vehicles, Func<VehicleTarget, int?> side, float dt)
    {
        _now.Clear();
        var seen = new HashSet<int>();
        foreach (var v in vehicles)
        {
            if (!Flies(v) || side(v) is not { } faction) continue;
            seen.Add(v.Id);
            var vel = _was.TryGetValue(v.Id, out var was) && dt > 0 ? (v.Aim - was) / dt : Vector3.Zero;
            if (!AirMath.Ok(vel) || vel.Length() > AirSystem.MaxTrackSpeed) vel = Vector3.Zero;   // put somewhere else, not flown there
            _was[v.Id] = v.Aim;
            _now.Add(new FlyerView(v.Aim, vel, faction));
        }
        if (_was.Count > seen.Count) foreach (int id in _was.Keys.ToList()) if (!seen.Contains(id)) _was.Remove(id);
    }

    public void Hash(ref global::Meitou.Simulation.StateHasher h)
    {
        h.Add(_now.Count);
        foreach (var f in _now) { h.Add(f.At); h.Add(f.Velocity); h.Add(f.Faction); }
    }
}
