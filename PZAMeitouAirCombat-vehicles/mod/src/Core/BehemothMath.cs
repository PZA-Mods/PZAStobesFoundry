// Stobe's Foundry by PZA: pure deterministic Behemoth locomotion, 2-bone leg IK, heavy gait, steering, and 14-part breakup debris.
// Author: PZA. Licence: GPLv3 or later.
// Pure (no game types, no Random, no clock): brute-force checked in tests/maths/brute_check.py (B1-B5) and fuzzed in tests/fuzz (behemoth.math).
// Units are Kenshi / Meitou world units (10 u = 1 m), seconds, Ogre Y-up, +Z forward at yaw 0, gravity -98.1 u/s^2.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

public readonly record struct LegIkResult(Vector3 Knee, Vector3 Foot, bool Clamped);

public readonly record struct DebrisState(Vector3 Pos, Vector3 Vel, bool Bounced, bool Resting);

public static class BehemothMath
{
    public const float GravityY = -98.1f;
    public const float IkMargin = 1e-3f;
    public const float MinScale = 0.10f, MaxScale = 1.25f;
    public const float BaseWalkSpeed = 50f;      // u/s (~5 m/s; 0.22.0: was 75, he looked light) at Iron Giant scale (0.22x)
    public const float BaseTurnRate = 0.35f;     // rad/s (~20 deg/s) at Iron Giant scale
    public const float BaseAccel = 20f;          // u/s^2
    public const float MaxDebrisSpeed = 450f;    // u/s (~45 m/s) cap for flying limbs
    public const float MinDebrisUp = 35f;        // u/s minimum upward kick on detonation
    public const float RestSpeed = 2.0f;         // u/s below which bounced debris settles

    /// <summary>Clamps a Behemoth scale factor into the safe playable range [MinScale, MaxScale].</summary>
    public static float ClampScale(float scale) => float.IsFinite(scale) ? Math.Clamp(scale, MinScale, MaxScale) : BehemothRig.ScaleIronGiant;

    /// <summary>B1: 2-bone analytical leg IK (Law of Cosines). Solves knee and clamped foot position in the plane of
    /// (hip -> target) and <paramref name="poleForward"/> so the knee always bends forward and never NaNs.</summary>
    public static LegIkResult SolveLegIk(Vector3 hip, Vector3 target, Vector3 poleForward, float upperLen, float lowerLen)
    {
        if (!AirMath.Ok(hip) || !AirMath.Ok(target) || !float.IsFinite(upperLen) || !float.IsFinite(lowerLen) || upperLen <= 0f || lowerLen <= 0f)
        {
            var safeHip = AirMath.Ok(hip) ? hip : Vector3.Zero;
            float l1 = float.IsFinite(upperLen) && upperLen > 0f ? upperLen : 1f;
            float l2 = float.IsFinite(lowerLen) && lowerLen > 0f ? lowerLen : 1f;
            return new(safeHip + new Vector3(0, -l1, 0), safeHip + new Vector3(0, -(l1 + l2), 0), true);
        }

        var delta = target - hip;
        float rawDist = delta.Length();
        var dir = rawDist > 1e-6f ? delta / rawDist : new Vector3(0, -1, 0);

        float margin = MathF.Min(IkMargin, 0.05f * MathF.Min(upperLen, lowerLen));
        float minDist = MathF.Abs(upperLen - lowerLen) + margin;
        float maxDist = upperLen + lowerLen - margin;
        float d = Math.Clamp(rawDist, minDist, maxDist);
        bool clamped = rawDist < minDist || rawDist > maxDist;

        // Law of Cosines: cos(alpha) = (L1^2 + d^2 - L2^2) / (2 L1 d)
        float cosA = Math.Clamp((upperLen * upperLen + d * d - lowerLen * lowerLen) / (2f * upperLen * d), -1f, 1f);
        float sinA = MathF.Sqrt(MathF.Max(0f, 1f - cosA * cosA));

        // Project poleForward orthogonal to dir to establish the forward bend axis
        var pole = AirMath.Ok(poleForward) && poleForward.LengthSquared() > 1e-8f ? Vector3.Normalize(poleForward) : Vector3.UnitZ;
        var bend = pole - dir * Vector3.Dot(pole, dir);
        if (bend.LengthSquared() < 1e-8f)
        {
            // Fallback perpendicular to dir if pole is collinear
            var refAxis = MathF.Abs(dir.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitZ;
            bend = Vector3.Cross(refAxis, dir);
        }
        bend = Vector3.Normalize(bend);

        var knee = hip + dir * (upperLen * cosA) + bend * (upperLen * sinA);
        var foot = hip + dir * d;
        return new(knee, foot, clamped);
    }

    /// <summary>B2: Heavy footstep swing arc from <paramref name="from"/> to <paramref name="to"/> over u in [0, 1].
    /// Smoothstep horizontal travel with an asymmetric lift that peaks early and plants heavy.</summary>
    public static Vector3 StepArc(Vector3 from, Vector3 to, float u, float stepHeight)
    {
        if (!AirMath.Ok(from) || !AirMath.Ok(to)) return AirMath.Ok(from) ? from : Vector3.Zero;
        if (!float.IsFinite(u)) return from;
        float h = float.IsFinite(stepHeight) ? MathF.Max(0f, stepHeight) : 0f;
        float t = Math.Clamp(u, 0f, 1f);
        float s = t * t * (3f - 2f * t);
        var chord = Vector3.Lerp(from, to, s);
        float lift = 4f * t * (1f - t) * (1f - 0.35f * t) * h;
        return chord + new Vector3(0f, lift, 0f);
    }

    /// <summary>B3: Critically damped pelvis dip after a footfall (u). Exact peak <paramref name="depth"/> at t = 1 / omega,
    /// 0 for t <= 0, decaying smoothly back to 0.</summary>
    public static float PelvisDip(float sinceImpact, float depth, float omega)
    {
        if (!float.IsFinite(sinceImpact) || !float.IsFinite(depth) || !float.IsFinite(omega)) return 0f;
        if (sinceImpact <= 0f || depth <= 0f || omega <= 0f) return 0f;
        float wt = omega * sinceImpact;
        if (wt > 40f) return 0f;
        return depth * MathF.E * wt * MathF.Exp(-wt);
    }

    /// <summary>Wraps an angle (radians) into [-pi, pi].</summary>
    public static float WrapAngle(float a)
    {
        if (!float.IsFinite(a)) return 0f;
        a = MathF.IEEERemainder(a, 2f * MathF.PI);
        if (a > MathF.PI) a -= 2f * MathF.PI;
        if (a < -MathF.PI) a += 2f * MathF.PI;
        return a;
    }

    /// <summary>0.49.4: his guns, rockets and laser reach this far (u).</summary>
    public const float ShotReach = 1550f;

    /// <summary>0.49.4: whether any attack of his reaches a target <paramref name="dist"/> away (the palm's dash: <paramref name="palmReach"/>, 0 when
    /// it is not ready). He stops to attack only then; before, he stopped on every tick he was ready, however far the enemy was, and never got there.</summary>
    public static bool AttackReaches(float dist, float palmReach) => dist <= ShotReach || dist < palmReach;

    /// <summary>B4: Heavy inertial steering step. Turns yaw toward <paramref name="targetYaw"/> by at most maxTurnRate * dt
    /// and accelerates speed smoothly within [0, maxSpeed]. Larger scale turns slower and strides slightly faster.</summary>
    public static (float Yaw, float Speed) SteerStep(float yaw, float speed, float targetYaw, float targetSpeed, float scale, float dt)
    {
        float sc = ClampScale(scale);
        float y = float.IsFinite(yaw) ? WrapAngle(yaw) : 0f;
        float v = float.IsFinite(speed) ? MathF.Max(0f, speed) : 0f;
        if (!float.IsFinite(dt) || dt <= 0f) return (y, v);

        // Scale-adjusted limits: bigger colossus turns slower, walks slightly faster in world units
        float ratio = sc / BehemothRig.ScaleIronGiant;
        float maxSpeed = BaseWalkSpeed * MathF.Sqrt(ratio);
        float maxTurn = BaseTurnRate / MathF.Sqrt(ratio);
        float maxAccel = BaseAccel * MathF.Sqrt(ratio);

        float ty = float.IsFinite(targetYaw) ? WrapAngle(targetYaw) : y;
        float deltaYaw = WrapAngle(ty - y);
        float stepYaw = Math.Clamp(deltaYaw, -maxTurn * dt, maxTurn * dt);
        float nextYaw = WrapAngle(y + stepYaw);

        float tv = float.IsFinite(targetSpeed) ? Math.Clamp(targetSpeed, 0f, maxSpeed) : 0f;
        float stepV = Math.Clamp(tv - v, -maxAccel * 1.5f * dt, maxAccel * dt);
        float nextSpeed = Math.Clamp(v + stepV, 0f, maxSpeed);
        return (nextYaw, nextSpeed);
    }

    /// <summary>Deterministic outward + upward launch velocity and angular spin (rad/s) for a detached Behemoth part on detonation.</summary>
    public static (Vector3 Vel, Vector3 Spin) DebrisImpulse(Vector3 partPos, Vector3 blastCenter, float blastPower, int partIndex)
    {
        var p = AirMath.Ok(partPos) ? partPos : Vector3.Zero;
        var b = AirMath.Ok(blastCenter) ? blastCenter : Vector3.Zero;
        float power = float.IsFinite(blastPower) ? Math.Clamp(blastPower, 10f, MaxDebrisSpeed) : 120f;

        var away = p - b;
        float dist = away.Length();
        // Deterministic pseudo-direction fallback when part is right on blast center
        float angle = (partIndex * 2.3999632f) % (2f * MathF.PI);
        var dir = dist > 1e-3f ? away / dist : new Vector3(MathF.Cos(angle), 0.5f, MathF.Sin(angle));
        if (dir.LengthSquared() < 1e-6f) dir = Vector3.UnitY;
        else dir = Vector3.Normalize(dir);

        // Falloff with distance, plus guaranteed upward lift so limbs visibly arc
        float speed = Math.Clamp(power / (1f + dist * 0.004f), MinDebrisUp, MaxDebrisSpeed);
        var vel = dir * speed;
        if (vel.Y < MinDebrisUp) vel.Y = MinDebrisUp + 0.25f * speed;
        if (vel.Length() > MaxDebrisSpeed) vel = Vector3.Normalize(vel) * MaxDebrisSpeed;

        // Deterministic spin per part index
        float sx = MathF.Sin(partIndex * 1.7f + 0.5f) * 3.5f;
        float sy = MathF.Cos(partIndex * 2.3f + 1.1f) * 3.5f;
        float sz = MathF.Sin(partIndex * 3.1f + 2.0f) * 3.5f;
        return (vel, new Vector3(sx, sy, sz));
    }

    /// <summary>B5: One ballistic step of a tumbling detached Behemoth part with gravity and ground bounce.
    /// Never penetrates below groundY + radius and never gains kinetic energy on bounce.</summary>
    public static DebrisState StepDebris(Vector3 pos, Vector3 vel, float groundY, float radius, float dt,
        float restitution = 0.32f, float friction = 0.72f)
    {
        var p = AirMath.Ok(pos) ? pos : Vector3.Zero;
        var v = AirMath.Ok(vel) ? vel : Vector3.Zero;
        float gy = float.IsFinite(groundY) ? groundY : 0f;
        float r = float.IsFinite(radius) ? MathF.Max(0f, radius) : 0f;
        if (!float.IsFinite(dt) || dt <= 0f)
        {
            float clampedY = MathF.Max(p.Y, gy + r);
            return new(new Vector3(p.X, clampedY, p.Z), v, false, v.Length() < RestSpeed && clampedY <= gy + r + 1e-3f);
        }

        float e = float.IsFinite(restitution) ? Math.Clamp(restitution, 0f, 0.95f) : 0.32f;
        float mu = float.IsFinite(friction) ? Math.Clamp(friction, 0f, 1f) : 0.72f;

        // Semi-implicit Euler step under gravity
        var vNext = v + new Vector3(0f, GravityY * dt, 0f);
        var pNext = p + vNext * dt;

        float floor = gy + r;
        bool bounced = false;
        if (pNext.Y <= floor)
        {
            pNext.Y = floor;
            if (vNext.Y < 0f)
            {
                bounced = true;
                vNext.Y = -vNext.Y * e;
                vNext.X *= mu;
                vNext.Z *= mu;
            }
            if (MathF.Abs(vNext.Y) < RestSpeed && new Vector2(vNext.X, vNext.Z).Length() < RestSpeed)
            {
                vNext = Vector3.Zero;
                return new(pNext, vNext, bounced, true);
            }
        }
        return new(pNext, vNext, bounced, false);
    }
}
