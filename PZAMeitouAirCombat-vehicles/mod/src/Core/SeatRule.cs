// Stobe's Foundry by PZA: the view from the pilot's seat (2026-12-26): where the eye looks, how the picture leans, the dials, the arms. Author: PZA. Licence: GPLv3 or later.
//   the eye   sits in the craft: the picture banks and pitches with it. It looks where the aim is; C turns the head from there, as far as a neck goes;
//   a dial    its needle turns evenly from the lowest to the highest mark and stops there;
//   an arm    two bones and a straight hand, the elbow down and out, the grip exactly on the lever while it is in reach, toward it when not.
// Axes of a craft and of a person alike: +Z ahead, +Y up, +X left. No game types, no Random, no clock.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

public static class SeatRule
{
    /// <summary>How far the head turns from straight ahead: to a side, up and down (rad).</summary>
    public const float Neck = 2.3f, NeckUp = 1.35f, NeckDown = 1.2f;

    static (float Yaw, float Pitch) Angles(Vector3 d) => (MathF.Atan2(d.X, d.Z), MathF.Asin(Math.Clamp(d.Y, -1f, 1f)));

    /// <summary>Where the eye looks: along the aim (world), the head turned by the look on top of it, in the craft's own axes.</summary>
    public static Vector3 Look(Vector3 aim, float lookYaw, float lookPitch, Quaternion turn)
    {
        var local = Vector3.Transform(aim, Quaternion.Conjugate(turn));
        if (!AirMath.Ok(local) || !(local.LengthSquared() > 1e-8f) || !float.IsFinite(lookYaw + lookPitch)) return Vector3.Transform(Vector3.UnitZ, turn);
        var (yaw, pitch) = Angles(Vector3.Normalize(local));
        yaw = Math.Clamp(yaw + lookYaw, -Neck, Neck);
        pitch = Math.Clamp(pitch + lookPitch, -NeckDown, NeckUp);
        return Vector3.Normalize(Vector3.Transform(new Vector3(MathF.Cos(pitch) * MathF.Sin(yaw), MathF.Sin(pitch), MathF.Cos(pitch) * MathF.Cos(yaw)), turn));
    }

    /// <summary>A look round from <paramref name="was"/> to <paramref name="now"/> (a wrapped angle), stopped at the neck's end, never through the back.</summary>
    public static float Turned(float was, float now)
    {
        float to = was + (float)Flight.Wrap(now - was);
        return float.IsFinite(to) ? Math.Clamp(to, -Neck, Neck) : 0f;
    }

    /// <summary>The camera's roll that puts the craft's up at the top of a picture looking along <paramref name="look"/>: positive leans the camera to the right.</summary>
    public static float Roll(Vector3 look, Quaternion turn)
    {
        var right = Vector3.Cross(look, Vector3.UnitY);
        if (!(right.LengthSquared() > 1e-8f)) return 0f;
        right = Vector3.Normalize(right);
        var up = Vector3.Transform(Vector3.UnitY, turn);
        float x = Vector3.Dot(up, right), y = Vector3.Dot(up, Vector3.Cross(right, look));
        return x * x + y * y > 1e-6f ? MathF.Atan2(x, y) : 0f;
    }

    /// <summary>A needle's angle at a value.</summary>
    public static float Needle(float value, float most, float from, float to) => from + (to - from) * (float.IsFinite(value) && most > 0 ? Math.Clamp(value / most, 0f, 1f) : 0f);

    /// <summary>A needle follows its value, not at once.</summary>
    public static float Settle(float shown, float value, float dt) =>
        !float.IsFinite(shown) ? value : !float.IsFinite(value) ? shown : shown + (value - shown) * (1f - MathF.Exp(-6f * Math.Clamp(dt, 0f, 0.25f)));

    /// <summary>The way of the upper arm and of the forearm with its straight hand, from the shoulder to the grip, the elbow toward <paramref name="elbow"/>.
    /// Out of reach: stretched toward it.</summary>
    public static (Vector3 Upper, Vector3 Fore) Arm(Vector3 shoulder, float upper, float fore, Vector3 grip, Vector3 elbow)
    {
        var to = grip - shoulder;
        float far = to.Length();
        if (!(far > 1e-4f) || !AirMath.Ok(to) || !(upper > 1e-3f) || !(fore > 1e-3f)) return (-Vector3.UnitY, Vector3.UnitZ);
        var along = to / far;
        var side = elbow - along * Vector3.Dot(elbow, along);
        side = side.LengthSquared() > 1e-8f ? Vector3.Normalize(side) : Vector3.Normalize(Vector3.Cross(along, MathF.Abs(along.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY));
        float d = Math.Clamp(far, MathF.Abs(upper - fore) + 1e-3f, upper + fore - 1e-3f);
        float cos = Math.Clamp((upper * upper + d * d - fore * fore) / (2 * upper * d), -1f, 1f);
        var a = along * cos + side * MathF.Sqrt(1f - cos * cos);
        return (a, Vector3.Normalize(along * d - a * upper));
    }

    /// <summary>The turn that takes a bone hanging down with its front to +Z (as the skeleton is made) to the way <paramref name="along"/>, the arm bending in the plane
    /// whose axis is <paramref name="hinge"/>, then turned by <paramref name="twist"/> about itself.</summary>
    public static Quaternion Limb(Vector3 along, Vector3 hinge, float twist = 0f)
    {
        var front = Vector3.Normalize(Vector3.Cross(hinge, along));
        // rows: where the made axes X, Y, Z go; Y points up the bone, against its way
        var y = -along;
        var x = Vector3.Cross(y, front);
        var m = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, front.X, front.Y, front.Z, 0, 0, 0, 0, 1);
        return Quaternion.Normalize(Quaternion.CreateFromAxisAngle(along, twist) * Quaternion.CreateFromRotationMatrix(m));
    }

    /// <summary>The axis an arm bends about, from its two ways and where its elbow goes.</summary>
    public static Vector3 Hinge(Vector3 upper, Vector3 fore, Vector3 elbow)
    {
        var n = Vector3.Cross(upper, fore);
        if (!(n.LengthSquared() > 1e-5f)) n = Vector3.Cross(upper, -elbow);
        return n.LengthSquared() > 1e-8f ? Vector3.Normalize(n) : -Vector3.UnitX;
    }

    /// <summary>What the camera's place says about how low a person is drawn: the drawn root against the seat's, less the way the craft made in between (the character
    /// may be one frame behind the craft; the difference then lies along its flight).</summary>
    public static Vector3 Lowered(Vector3 off, Vector3 velocity)
    {
        if (!AirMath.Ok(off) || !AirMath.Ok(velocity)) return Vector3.Zero;
        if (MathF.Abs(velocity.Z) > 1f) off -= velocity * (off.Z / velocity.Z);
        return new Vector3(0, Math.Clamp(off.Y, -3f, 3f), 0);
    }
}
