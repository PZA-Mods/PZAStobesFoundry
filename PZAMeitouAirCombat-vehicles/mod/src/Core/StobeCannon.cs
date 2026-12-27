// Stobe's Foundry by PZA (PZA's Air Combat for Meitou). Author: PZA. Licence: GPLv3 or later.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>
/// 0.25.0: where Stobe's arm cannons sit (tools/art/build_stobe_cannon.py). The gun's own axes: the elbow at the origin, +Z along the forearm to the
/// wrist, +Y away from its back. The same on both arms.
/// </summary>
public static class StobeCannon
{
    public const string Mesh = "pza_stobe_cannon.mesh", BarrelMesh = "pza_stobe_cannon_barrel.mesh";

    /// <summary>The turn that lays a forearm (and the fist on it) along +Z with its back, and the gun, up: the gun's own axes.</summary>
    public static Quaternion Level(bool left) => Along(new Vector3(left ? 0.45f : -0.45f, -0.892f, 0.05f), new Vector3(left ? 0.892f : -0.892f, 0.45f, 0f), Vector3.UnitZ);

    /// <summary>The turn that points an upper arm along <paramref name="way"/>, its outer side up.</summary>
    public static Quaternion UpperArm(bool left, Vector3 way) => Along(new Vector3(left ? 0.50f : -0.50f, -0.866f, 0f), new Vector3(left ? 0.866f : -0.866f, 0.50f, 0f), way);

    /// <summary>The turn that takes a line, and the side beside it, onto another line with that side up.</summary>
    static Quaternion Along(Vector3 line, Vector3 side, Vector3 toLine)
    {
        static Quaternion Frame(Vector3 l, Vector3 s)
        {
            var z = Vector3.Normalize(l);
            var x = Vector3.Normalize(Vector3.Cross(s, z));
            var y = Vector3.Cross(z, x);
            return Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0f, y.X, y.Y, y.Z, 0f, z.X, z.Y, z.Z, 0f, 0f, 0f, 0f, 1f));
        }
        return Quaternion.Normalize(Frame(toLine, Vector3.UnitY) * Quaternion.Conjugate(Frame(line, side)));
    }

    /// <summary>The bore's height over the forearm, where the barrel ends, and how far it slides back at a shot (units at 1.0x).</summary>
    public const float Axis = 68f, MuzzleZ = 416f, Slide = 48f;
    const float Home = 0.34f;   // seconds of the clip until the barrel is home again

    static (Vector3 X, Vector3 Y, Vector3 Z) Axes(Vector3 elbow, Quaternion forearm, Vector3 wrist, bool left)
    {
        var z = wrist - elbow;
        z = z.LengthSquared() > 1e-8f ? Vector3.Normalize(z) : Vector3.Transform(-Vector3.UnitY, forearm);
        var x = Vector3.Normalize(Vector3.Cross(Vector3.Transform(new Vector3(left ? 0.892f : -0.892f, 0.45f, 0f), forearm), z));
        return (x, Vector3.Cross(z, x), z);
    }

    /// <summary>The cradle's place and the barrel's, <paramref name="kick"/> (0..1) of the slide back.</summary>
    public static (Matrix4x4 Cradle, Matrix4x4 Barrel) Place(Vector3 elbow, Quaternion forearm, Vector3 wrist, bool left, float scale, float kick, float slide = Slide)
    {
        var (x, y, z) = Axes(elbow, forearm, wrist, left);
        Matrix4x4 At(Vector3 o) => new(
            x.X * scale, x.Y * scale, x.Z * scale, 0f,
            y.X * scale, y.Y * scale, y.Z * scale, 0f,
            z.X * scale, z.Y * scale, z.Z * scale, 0f,
            o.X, o.Y, o.Z, 1f);
        return (At(elbow), At(elbow - z * (slide * scale * kick)));
    }

    /// <summary>The barrel's mouth and the way it points.</summary>
    public static (Vector3 Pos, Vector3 Dir) Muzzle(Vector3 elbow, Quaternion forearm, Vector3 wrist, bool left, float scale, float axis = Axis, float muzzleZ = MuzzleZ)
    {
        var (_, y, z) = Axes(elbow, forearm, wrist, left);
        return (elbow + (y * axis + z * muzzleZ) * scale, z);
    }

    /// <summary>How far back the barrel is: all the way at a shot, then eased home. <paramref name="first"/>, <paramref name="gap"/>, <paramref name="shots"/>: when the clip fires.</summary>
    public static float Kick(float age, float first, float gap, int shots)
    {
        if (!(age >= first)) return 0f;
        int n = gap > 0f ? Math.Clamp((int)((age - first) / gap), 0, shots - 1) : 0;
        float left = MathF.Max(0f, 1f - (age - first - n * gap) / Home);
        return left * left;
    }

    /// <summary>The kick of one arm's cannon from what he is doing (6: the left one's shot, 7: the right one's burst).</summary>
    public static float Kick(in BehemothView b, bool left) =>
        left && b.ActionKind == 6 ? Kick(b.ActionU * Behemoths.ArmFieldDuration, Behemoths.ArmFieldAt, 0f, 1)
        : !left && b.ActionKind == 7 ? Kick(b.ActionU * Behemoths.ArmFlakDuration, Behemoths.ArmFlakAt, Behemoths.ArmFlakGap, Behemoths.ArmFlakBurstCount) : 0f;
}
