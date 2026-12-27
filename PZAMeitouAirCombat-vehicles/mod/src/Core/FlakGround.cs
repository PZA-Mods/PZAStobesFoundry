// Stobe's Foundry by PZA: a flak gun against targets on the ground. Author: PZA. Licence: GPLv3 or later.
// 0.28.3 (Doc Valentine, 2026-12-24: "turn off the flak air only targetting"): with nothing in the air, a flak gun turns on enemies on the ground.
// Pure (the fuzz checks it): which shots are allowed. Mounts.PickGroundFlak finds the targets.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

public static class FlakGround
{
    /// <summary>Nearer than this (u) the burst (60 u) would reach the gun's own crew.</summary>
    public const float MinRange = 90f;
    /// <summary>How far the barrels go down for a target on the ground (a gun on a wall or a mech stands high): 20 degrees.</summary>
    public const float PitchMin = -20f * MathF.PI / 180f;
    /// <summary>How far a friend or a bystander must stand from the target (u): the burst's radius and a step.</summary>
    public const float Spare = 70f;
    /// <summary>Lines of fire tried a step, nearest target first.</summary>
    public const int Tries = 3;
    /// <summary>The shell must clear the ground by this much (u) on the way; the last of the way is the target's own ground.</summary>
    const float Clearance = 2f, Way = 0.9f;
    const int Samples = 16;

    /// <summary>Whether a gun at <paramref name="from"/> may shoot at a point <paramref name="to"/> at all: its range and how low the barrels go.</summary>
    public static bool Reaches(Vector3 from, Vector3 to, float range)
    {
        float d = Vector3.Distance(from, to);
        return float.IsFinite(d) && d >= MinRange && d <= range && MountAim.Angles(to - from) is { } a && a.Pitch >= PitchMin;
    }

    /// <summary>A gun on a wall fires over that wall's own parapet and railing (u): its line of fire is looked at from here on. A shell does not
    /// strike walls that near either (AirSystem.ArmAge).</summary>
    public const float OwnWall = 60f;

    /// <summary>The point <paramref name="skip"/> along the line from the gun to its target, never past half way.</summary>
    public static Vector3 Past(Vector3 from, Vector3 to, float skip)
    {
        float d = Vector3.Distance(from, to);
        return skip > 0f && float.IsFinite(d) && d > 1e-3f ? Vector3.Lerp(from, to, MathF.Min(0.5f, skip / d)) : from;
    }

    /// <summary>Whether a burst at <paramref name="at"/> leaves a friend at <paramref name="friend"/> alone.</summary>
    public static bool Spares(Vector3 at, Vector3 friend) => !(Vector3.DistanceSquared(at, friend) < Spare * Spare);

    /// <summary>Whether the shell's way from <paramref name="from"/> towards <paramref name="to"/> stays over the ground (<paramref name="ground"/>: x, z, from
    /// height; a height that is not a number is no ground).</summary>
    public static bool Clear(Vector3 from, Vector3 to, Func<float, float, float, float> ground)
    {
        for (int i = 1; i <= Samples; i++)
        {
            var p = Vector3.Lerp(from, to, Way * i / Samples);
            if (ground(p.X, p.Z, p.Y + 1f) > p.Y - Clearance && i < Samples) return false;
        }
        return true;
    }
}
