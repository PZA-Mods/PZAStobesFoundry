// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// 0.7.1 (the user, 2026-12-08: "I NEVER seem able to hit the birds", "man the gun as a job still is just manual firing"): pure rules.
//   G1 who has the gun: the player, while holding the aim; but a gunner on the job keeps firing by itself until the player actually fires,
//      and takes over again HandTicks after the last shot asked.
//   G2 aim assist: a hand shot within AssistCone of the lead on the target is fired as the gun's own led shot.
//   G3 a flak shell bursts when it passes within BirdFuse of a bird (the share of the step, or -1).
//   G4 a far sound is brought to within Near of the listener, and plays softer the farther it really is (never under 0.4 of its volume).
using System.Numerics;

namespace PZA.AirCombat.Meitou;

public static class Gunnery
{
    public const int HandTicks = 150;
    public const float AssistCone = 0.1f, BirdFuse = 35f, Near = 150f;

    /// <summary>G1.</summary>
    public static bool PlayerHasGun(bool holding, bool byJob, long tick, long lastAsk) => holding && (!byJob || lastAsk >= 0 && tick - lastAsk <= HandTicks);

    /// <summary>G2: is the aim close enough to the line to <paramref name="lead"/> for the led shot?</summary>
    public static bool Assist(Vector3 aim, Vector3 muzzle, Vector3 lead)
    {
        var to = lead - muzzle;
        float a = aim.Length(), t = to.Length();
        if (!(a > 1e-3f) || !(t > 1f) || !float.IsFinite(a) || !float.IsFinite(t)) return false;
        return MathF.Acos(Math.Clamp(Vector3.Dot(aim, to) / (a * t), -1f, 1f)) <= AssistCone;
    }

    /// <summary>G3: the share (0..1) of the step a -> b where it comes nearest a bird within BirdFuse, else -1.</summary>
    public static float BirdPass(Vector3 a, Vector3 b, Vector3 bird)
    {
        var d = b - a;
        float len2 = d.LengthSquared();
        if (!float.IsFinite(len2) || !float.IsFinite(bird.LengthSquared())) return -1f;
        float u = len2 > 1e-6f ? Math.Clamp(Vector3.Dot(bird - a, d) / len2, 0f, 1f) : 0f;
        return Vector3.Distance(a + d * u, bird) <= BirdFuse ? u : -1f;
    }

    /// <summary>G4.</summary>
    public static (Vector3 At, float Volume) Heard(Vector3 ear, Vector3 at, float volume)
    {
        float d = Vector3.Distance(ear, at);
        if (!(d > Near) || !float.IsFinite(d)) return (at, volume);
        return (ear + (at - ear) * (Near / d), volume * MathF.Max(0.4f, MathF.Sqrt(Near / d)));
    }
}
