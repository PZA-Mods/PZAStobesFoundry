// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// A gun's aim as angles (pure, fuzzed): yaw in radians with the character's facing convention (F169: yaw faces (sin yaw, cos yaw) on X / Z,
// 0 = +Z), pitch in radians above the horizon. The flak mount turns all the way round and lifts from -5 to 85 degrees.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

public static class MountAim
{
    public const float YawMin = -MathF.PI, YawMax = MathF.PI;
    public const float PitchMin = -5f * MathF.PI / 180f, PitchMax = 85f * MathF.PI / 180f;

    /// <summary>The unit direction a gun at (yaw, pitch) points along.</summary>
    public static Vector3 Dir(float yaw, float pitch)
    {
        float cp = MathF.Cos(pitch);
        return new Vector3(MathF.Sin(yaw) * cp, MathF.Sin(pitch), MathF.Cos(yaw) * cp);
    }

    /// <summary>The (yaw, pitch) of a direction (zero or bad: null).</summary>
    public static (float Yaw, float Pitch)? Angles(Vector3 d)
    {
        float len = d.Length();
        if (!(len > 1e-6f) || !float.IsFinite(len)) return null;
        d /= len;
        return (MathF.Atan2(d.X, d.Z), MathF.Asin(Math.Clamp(d.Y, -1f, 1f)));
    }

    /// <summary>The angle equal to <paramref name="to"/> a whole number of turns away that is nearest to <paramref name="from"/>: a picture that slides from one
    /// to the next takes the short way round. A number that is none leaves <paramref name="from"/>.</summary>
    public static float Unwrap(float from, float to) =>
        float.IsFinite(to) && float.IsFinite(from) ? from + MathF.IEEERemainder(to - from, 2 * MathF.PI) : float.IsFinite(from) ? from : 0f;

    /// <summary>Angles kept inside the gun's arc: yaw wrapped into [-pi, pi], pitch clamped; non-finite input gives null (the caller keeps its aim).</summary>
    public static (float Yaw, float Pitch)? Clamp(float yaw, float pitch)
    {
        if (!float.IsFinite(yaw) || !float.IsFinite(pitch)) return null;
        float y = MathF.IEEERemainder(yaw, 2 * MathF.PI);
        return (Math.Clamp(y, YawMin, YawMax), Math.Clamp(pitch, PitchMin, PitchMax));
    }
}
