// Stobe's Foundry by PZA: procedural upper-body ADS aiming pitch for the Scrap Carbine. Author: PZA. Licence: GPLv3 or later.
// Breaks away from the flat crossbow firing clip by distributing vertical aim pitch (-65..+75 deg) smoothly across the spine,
// neck/head, and upper arms (forearms, hands, and weapon inherit the upper arms' pitch so the two-handed rifle grip stays intact).
// Pure math (no game types): fuzzed and mutated in tests/fuzz.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

public static class CarbineAimPoseRules
{
    /// <summary>Vertical aim arc in radians: -65 deg (aiming steep down) to +75 deg (aiming steep up).</summary>
    public const float MinPitchRad = -65f * MathF.PI / 180f;
    public const float MaxPitchRad = 75f * MathF.PI / 180f;

    /// <summary>Exponential smoothing rates (1/s) for pitch tracking and ADS blend-in / blend-out.</summary>
    public const float PitchRate = 14f;
    public const float WeightInRate = 10f;
    public const float WeightOutRate = 8f;

    /// <summary>Bone slots driven by procedural ADS pitch, paired with their cumulative pitch share (0..1).</summary>
    public static readonly (string Bone, float Share)[] Chain =
    [
        ("Bip01 Spine", 0.20f),
        ("Bip01 Spine1", 0.45f),
        ("Bip01 Spine2", 0.80f),
        ("Bip01 Neck", 0.90f),
        ("Bip01 Head", 1.00f),
        ("Bip01 L UpperArm", 1.00f),
        ("Bip01 R UpperArm", 1.00f),
    ];

    /// <summary>Clamped vertical pitch (radians, positive = looking up) from <paramref name="eye"/> toward <paramref name="target"/>.</summary>
    public static float PitchFromLook(Vector3 eye, Vector3 target)
    {
        if (!AirMath.Ok(eye) || !AirMath.Ok(target)) return 0f;
        Vector3 d = target - eye;
        float lenSq = d.LengthSquared();
        if (!(lenSq > 1e-8f) || !float.IsFinite(lenSq)) return 0f;
        float sinP = Math.Clamp(d.Y / MathF.Sqrt(lenSq), -1f, 1f);
        return Math.Clamp(MathF.Asin(sinP), MinPitchRad, MaxPitchRad);
    }

    /// <summary>Smoothly eases <paramref name="current"/> pitch toward <paramref name="target"/> over <paramref name="dt"/> seconds.</summary>
    public static float SmoothPitch(float current, float target, float dt)
    {
        float c = float.IsFinite(current) ? Math.Clamp(current, MinPitchRad, MaxPitchRad) : 0f;
        float t = float.IsFinite(target) ? Math.Clamp(target, MinPitchRad, MaxPitchRad) : 0f;
        if (!float.IsFinite(dt) || dt <= 0f) return c;
        float k = 1f - MathF.Exp(-PitchRate * MathF.Min(dt, 0.25f));
        return Math.Clamp(c + (t - c) * k, MinPitchRad, MaxPitchRad);
    }

    /// <summary>Smoothly eases the ADS pose weight (0..1) toward 1 when <paramref name="active"/> or 0 when inactive.</summary>
    public static float SmoothWeight(float current, bool active, float dt)
    {
        float c = float.IsFinite(current) ? Math.Clamp(current, 0f, 1f) : 0f;
        if (!float.IsFinite(dt) || dt <= 0f) return c;
        float target = active ? 1f : 0f;
        float rate = active ? WeightInRate : WeightOutRate;
        float k = 1f - MathF.Exp(-rate * MathF.Min(dt, 0.25f));
        return Math.Clamp(c + (target - c) * k, 0f, 1f);
    }

    /// <summary>
    /// Applies additive vertical aim pitch (radians, positive = up) to a bone's model-space derived rotation.
    /// Kenshi Bip01 model space is +Z forward, +Y up, +X left, so pitching +Z upward toward +Y is a negative rotation around +X.
    /// </summary>
    public static Quaternion ApplyPitch(Quaternion derivedModelRot, float pitchRad, float share)
    {
        if (!float.IsFinite(derivedModelRot.X) || !float.IsFinite(derivedModelRot.Y)
            || !float.IsFinite(derivedModelRot.Z) || !float.IsFinite(derivedModelRot.W)
            || derivedModelRot.LengthSquared() < 1e-8f)
            return Quaternion.Identity;
        if (!float.IsFinite(pitchRad) || !float.IsFinite(share))
            return Quaternion.Normalize(derivedModelRot);
        float angle = -Math.Clamp(pitchRad, MinPitchRad, MaxPitchRad) * Math.Clamp(share, 0f, 1f);
        if (MathF.Abs(angle) < 1e-6f) return Quaternion.Normalize(derivedModelRot);
        return Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitX, angle) * derivedModelRot);
    }
}
