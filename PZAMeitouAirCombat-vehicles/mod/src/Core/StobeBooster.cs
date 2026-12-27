// Stobe's Foundry by PZA (PZA's Air Combat for Meitou). Author: PZA. Licence: GPLv3 or later.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>
/// 0.25.2: Stobe's back jet boosters (the canon look, an option; tools/art/build_stobe_booster.py): one rocket engine on each side of his
/// back, over the lower ribs, pointing down and a little back and out. The booster's own axes: its mount at the origin, +Z down the engine to the nozzle's mouth, +Y
/// away from his back.
/// </summary>
public static class StobeBooster
{
    public const string Mesh = "pza_stobe_booster.mesh";

    /// <summary>The engine's axis over the mount and the nozzle's mouth along it (units at 1.0x), as the model has them.</summary>
    public const float Axis = 34f, MouthZ = 190f, MouthRadius = 47f;

    /// <summary>Where a booster is bolted on, in the torso's own axes (units at 1.0x): over the lower ribs. 0.25.4: was on the shoulder blades
    /// (98, 128, -100), where the stowed cleaver's blade ran through the left one; here the blade passes 38 u above it.</summary>
    public static Vector3 Mount(bool left, bool canon = false) => canon ? new(left ? 108f : -108f, 20f, -64f) : new(left ? 112f : -112f, 14f, -66f);

    static (Vector3 X, Vector3 Y, Vector3 Z) Axes(Quaternion torso, bool left)
    {
        var z = Vector3.Normalize(Vector3.Transform(new Vector3(left ? 0.26f : -0.26f, -0.93f, -0.26f), torso));
        var back = Vector3.Transform(-Vector3.UnitZ, torso);
        var x = Vector3.Normalize(Vector3.Cross(back, z));
        return (x, Vector3.Cross(z, x), z);
    }

    /// <summary>The booster's place on a torso at <paramref name="torsoPos"/> turned <paramref name="torso"/>.</summary>
    public static Matrix4x4 Place(Vector3 torsoPos, Quaternion torso, bool left, float scale, bool canon = false)
    {
        var (x, y, z) = Axes(torso, left);
        var o = torsoPos + Vector3.Transform(Mount(left, canon) * scale, torso);
        if (canon) scale *= StobeLook.ThrusterSize;
        return new Matrix4x4(
            x.X * scale, x.Y * scale, x.Z * scale, 0f,
            y.X * scale, y.Y * scale, y.Z * scale, 0f,
            z.X * scale, z.Y * scale, z.Z * scale, 0f,
            o.X, o.Y, o.Z, 1f);
    }

    /// <summary>The nozzle's mouth and the way its flame goes.</summary>
    public static (Vector3 Pos, Vector3 Dir) Mouth(Vector3 torsoPos, Quaternion torso, bool left, float scale, bool canon = false)
    {
        var (_, y, z) = Axes(torso, left);
        return (torsoPos + Vector3.Transform(Mount(left, canon) * scale, torso) + (y * (canon ? StobeLook.ThrusterAxis : Axis) + z * MouthZ) * (canon ? scale * StobeLook.ThrusterSize : scale), z);
    }
}
