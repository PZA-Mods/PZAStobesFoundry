// Stobe's Foundry by PZA: a gun riding a vehicle (0.17.18). Author: PZA. Licence: GPLv3 or later.
// User 2026-12-13 (through PZA's Motor Pool session, "Both stages"): "one of our guns on the back of a truck". Motor Pool declares the hard point
// and calls AirCombatApi.AttachMount after every load and on spawn; Foundry owns the gun. The rules here are pure (the fuzz checks them):
//   V1 the pose: the gun stands at the vehicle's position plus its local offset turned by the vehicle, facing the vehicle's yaw plus its own;
//   V2 the speed gate: a howitzer or a catapult fires only from a vehicle that is nearly stopped (StopSpeed); flak, the field gun and the
//      rocket rack fire on the move;
//   V3 the spread: a field gun fired faster than WalkSpeed scatters by MoveSpread (deterministic, by a hash of the shot);
//   V4 the recoil: a field gun or a howitzer shoves its vehicle back along the barrel's level line, a little.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

public static class VehicleMount
{
    /// <summary>Speeds (u/s): below StopSpeed a vehicle counts as stopped (indirect fire allowed); over WalkSpeed a field gun scatters.</summary>
    public const float StopSpeed = 10f, WalkSpeed = 20f;
    /// <summary>A moving field gun's extra scatter (radians, at most each way).</summary>
    public const float MoveSpread = 0.03f;
    /// <summary>V5 (Motor Pool's gun trucks face back with the cab in front): a ground gun fires only within Arc radians either side of its rest
    /// facing on the vehicle (the cab's 60 degrees ahead are closed); flak, shooting up, fires anywhere.</summary>
    public const float Arc = 150f * MathF.PI / 180f;

    /// <summary>V5: whether a gun of <paramref name="kind"/> aimed at <paramref name="aimYaw"/> may fire with its rest facing at <paramref name="restYaw"/>.</summary>
    public static bool InArc(GunKind kind, float aimYaw, float restYaw) =>
        kind == GunKind.Flak || float.IsFinite(aimYaw) && float.IsFinite(restYaw) && MathF.Abs(MathF.IEEERemainder(aimYaw - restYaw, MathF.Tau)) <= Arc;

    /// <summary>The shove a shot gives its vehicle (u/s): field gun, howitzer.</summary>
    public const float FieldRecoil = 12f, HowitzerRecoil = 20f;

    /// <summary>The yaw (Foundry's: forward is (sin y, 0, cos y)) of a rotation's forward (+Z).</summary>
    public static float YawOf(Quaternion rot)
    {
        var f = Vector3.Transform(Vector3.UnitZ, rot);
        return float.IsFinite(f.X + f.Z) && f.X * f.X + f.Z * f.Z > 1e-8f ? MathF.Atan2(f.X, f.Z) : 0f;
    }

    /// <summary>V1: where the gun stands and which way it faces on a vehicle at <paramref name="pos"/> turned by <paramref name="rot"/>.</summary>
    public static (Vector3 At, float Yaw)? Pose(Vector3 pos, Quaternion rot, Vector3 offset, float localYaw)
    {
        if (!AirMath.Ok(pos) || !AirMath.Ok(offset) || !float.IsFinite(rot.X + rot.Y + rot.Z + rot.W) || !float.IsFinite(localYaw)) return null;
        var q = rot.LengthSquared() > 1e-8f ? Quaternion.Normalize(rot) : Quaternion.Identity;
        var at = pos + Vector3.Transform(offset, q);
        return AirMath.Ok(at) ? (at, Wrap(YawOf(q) + localYaw)) : null;
    }

    /// <summary>V2: whether a gun of <paramref name="kind"/> may fire from a vehicle moving at <paramref name="speed"/> (u/s).</summary>
    public static bool Fires(GunKind kind, float speed) =>
        kind is not (GunKind.Howitzer or GunKind.Catapult) || float.IsFinite(speed) && speed <= StopSpeed;

    /// <summary>V3: the extra scatter angles (yaw, pitch; radians) for shot <paramref name="seed"/> of a gun of <paramref name="kind"/> at <paramref name="speed"/>.</summary>
    public static (float Yaw, float Pitch) Spread(GunKind kind, float speed, uint seed)
    {
        if (kind != GunKind.Field || !(speed > WalkSpeed)) return (0f, 0f);
        uint h = seed * 2654435761u;
        h ^= h >> 15; h *= 0x2c1b3c6du; h ^= h >> 12;
        float a = ((h & 0xffff) / 65535f * 2f - 1f) * MoveSpread, b = (((h >> 16) & 0xffff) / 65535f * 2f - 1f) * MoveSpread * 0.5f;
        return (a, b);
    }

    /// <summary>V4: the vehicle's shove for a shot along <paramref name="aim"/> (zero for guns that do not kick).</summary>
    public static Vector3 Recoil(GunKind kind, Vector3 aim)
    {
        float k = kind switch { GunKind.Field => FieldRecoil, GunKind.Howitzer => HowitzerRecoil, _ => 0f };
        var flat = new Vector3(aim.X, 0, aim.Z);
        return k > 0f && AirMath.Ok(flat) && flat.LengthSquared() > 1e-6f ? -Vector3.Normalize(flat) * k : Vector3.Zero;
    }

    static float Wrap(float a)
    {
        a %= MathF.Tau;
        return a > MathF.PI ? a - MathF.Tau : a < -MathF.PI ? a + MathF.Tau : a;
    }
}
