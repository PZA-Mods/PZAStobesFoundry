// Stobe's Foundry by PZA: LaserBus, TGP Point/Area Track, Occlusion, and APN/BPN Top-Attack pure rules.
// Author: PZA. Licence: GPLv3 or later.
// Pure, game-free mathematics (verified by brute force in tests/maths/brute_check.py C11..C14 and fuzzed in tests/fuzz).
// Units: Kenshi world units (10 u = 1 m), seconds, radians.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>Targeting pod gimbal stabilization mode: Area (fixed XYZ), Point (moving entity lock), or Coast (2.0 s occluded inertial memory).</summary>
public enum TrackMode : byte
{
    Area = 0,
    Point = 1,
    Coast = 2,
}

/// <summary>Terminal missile impact trajectory profile: TopAttack (Ryoo-Cho-Tahk lofted 78 deg plunge) or Direct (flat/shallow line).</summary>
public enum AttackProfile : byte
{
    TopAttack = 0,
    Direct = 1,
}

/// <summary>Drone guided munition rack loadout.</summary>
public enum DroneLoadout : byte
{
    Hellfire = 0,
    Thermobaric = 1,
    Dagr = 2,
}

public static class LaserRules
{
    public const int Channels = 4;
    public const int BasePrfCode = 1680;       // Channels 1..4 -> NATO PRF codes 1681..1684
    public const float MaxCoastSeconds = 2.0f; // C14: inertial memory duration when LOS is occluded
    public const float LockSnapReach = 140f;   // 14 m ground/entity snap radius around crosshair mark
    public const float SmokeIrRadiusShare = 0.82f;
    public const float SmokeMinStrength = 0.35f;

    // C12: Ryoo-Cho-Tahk 3D Optimal Impact-Angle Control (OACG / BPN) parameters for Top-Attack (78 deg dive)
    public const float TopAttackDiveRad = 78f * MathF.PI / 180f;
    public const float TopAttackBiasGain = 1.85f;
    public const float BiasFloorRange = 120f;
    public const float BiasTaperNear = 60f;
    public const float BiasTaperSpan = 120f;

    /// <summary>Clamp a 1-based laser channel into [1, Channels].</summary>
    public static int ClampChannel(int channel1To4) => Math.Clamp(channel1To4, 1, Channels);

    /// <summary>NATO 4-digit PRF code for channel 1..4 (1681..1684).</summary>
    public static int PrfCode(int channel1To4) => BasePrfCode + ClampChannel(channel1To4);

    /// <summary>Parse channel 1..4 or PRF code 1681..1684; null if unrecognized.</summary>
    public static int? ParseChannel(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (!int.TryParse(text.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int v))
            return null;
        if (v is >= 1 and <= Channels) return v;
        if (v > BasePrfCode && v <= BasePrfCode + Channels) return v - BasePrfCode;
        return null;
    }

    public static AttackProfile? ParseProfile(string? text) => (text ?? "").Trim().ToLowerInvariant() switch
    {
        "top" or "topattack" or "top-attack" or "loft" or "loal" or "hi" => AttackProfile.TopAttack,
        "dir" or "direct" or "flat" or "lo" => AttackProfile.Direct,
        _ => null,
    };

    public static string ProfileTag(AttackProfile p) => p == AttackProfile.TopAttack ? "TOP" : "DIR";

    public static DroneLoadout? ParseLoadout(string? text) => (text ?? "").Trim().ToLowerInvariant() switch
    {
        "hellfire" or "agm" or "heat" or "at" or "" => DroneLoadout.Hellfire,
        "thermo" or "thermobaric" or "mac" or "he" or "frag" => DroneLoadout.Thermobaric,
        "dagr" or "dart" or "micro" or "apkws" => DroneLoadout.Dagr,
        _ => null,
    };

    public static string LoadoutTag(DroneLoadout l) => l switch
    {
        DroneLoadout.Thermobaric => "AGM-114N",
        DroneLoadout.Dagr => "DAGR",
        _ => "AGM-114K",
    };

    /// <summary>Missile capacity, default attack profile, vehicle damage multiplier, shockwave reach multiplier, and MissileSpec for a loadout.</summary>
    public static (int Capacity, AttackProfile DefaultProfile, float VehicleMult, float ShockMult, MissileSpec Spec) SpecOf(DroneLoadout l) => l switch
    {
        DroneLoadout.Thermobaric => (4, AttackProfile.Direct, 1.15f, 1.85f, new MissileSpec
        {
            TopSpeed = 1400f, RailShare = 0.45f, Boost = 1150f, Burn = 3.0f, Drag = 22f, MinSpeed = 220f, Life = 16f,
            Navigation = 4f, TurnMax = 3.0f, Cone = 1.45f, LockRange = 7500f, Fuse = 28f, BlastRadius = 125f, Damage = 160f,
        }),
        DroneLoadout.Dagr => (8, AttackProfile.Direct, 1.25f, 0f, new MissileSpec
        {
            TopSpeed = 1650f, RailShare = 0.50f, Boost = 1400f, Burn = 2.6f, Drag = 25f, MinSpeed = 240f, Life = 14f,
            Navigation = 4.2f, TurnMax = 3.4f, Cone = 1.40f, LockRange = 7000f, Fuse = 24f, BlastRadius = 44f, Damage = 95f,
        }),
        _ => (4, AttackProfile.TopAttack, 2.1f, 0f, new MissileSpec
        {
            TopSpeed = 1300f, RailShare = 0.45f, Boost = 1100f, Burn = 3.0f, Drag = 20f, MinSpeed = 220f, Life = 16f,
            Navigation = 4f, TurnMax = 3.2f, Cone = 1.50f, LockRange = 7500f, Fuse = 28f, BlastRadius = 75f, Damage = 195f,
        }),
    };

    /// <summary>
    /// C11 + C12: Angular turn-rate vector (rad/s, perpendicular to <paramref name="vel"/>, capped at <paramref name="turnMax"/>) combining:
    ///   1) Pure/True PN: <c>N * omega</c>,
    ///   2) Augmented PN target acceleration feed-forward: <c>0.5 * N * (vel x targetAcc) / |vel|^2</c>,
    ///   3) Optional Ryoo-Cho-Tahk 3D Optimal Impact-Angle Control bias (<c>TopAttack</c>): lofts midcourse and plunges at 78 deg onto target roof.
    /// </summary>
    public static Vector3 GuidanceRate(Vector3 vel, Vector3 r, Vector3 vr, Vector3 targetAcc, float nav, float turnMax, bool topAttack)
    {
        if (!AirMath.Ok(vel) || !AirMath.Ok(r) || !AirMath.Ok(vr) || !float.IsFinite(nav) || !float.IsFinite(turnMax) || !(turnMax > 0f))
            return Vector3.Zero;
        float speedSq = vel.LengthSquared();
        if (!(speedSq > 1e-4f)) return Vector3.Zero;
        float speed = MathF.Sqrt(speedSq);
        var along = vel / speed;

        var (omega, _) = AirMath.LineOfSight(r, vr);
        var cmd = omega * nav;

        if (AirMath.Ok(targetAcc) && targetAcc.LengthSquared() > 1e-4f)
            cmd += Vector3.Cross(vel, targetAcc) * (0.5f * nav / speedSq);

        if (topAttack)
        {
            float dist = r.Length();
            if (float.IsFinite(dist) && dist > 1f)
            {
                var uLos = r / dist;
                float rxz = MathF.Sqrt(r.X * r.X + r.Z * r.Z);
                var rxzU = rxz > 1e-3f ? new Vector3(r.X / rxz, 0f, r.Z / rxz) : Vector3.UnitZ;
                float cosD = MathF.Cos(TopAttackDiveRad), sinD = MathF.Sin(TopAttackDiveRad);
                var uDes = new Vector3(rxzU.X * cosD, -sinD, rxzU.Z * cosD);
                float taper = Math.Clamp((dist - BiasTaperNear) / BiasTaperSpan, 0f, 1f);
                float gain = TopAttackBiasGain * (speed / MathF.Max(dist, BiasFloorRange)) * taper;
                cmd += Vector3.Cross(uDes, uLos) * gain;
            }
        }

        cmd -= along * Vector3.Dot(cmd, along);
        float rate = cmd.Length();
        if (!float.IsFinite(rate) || !(rate > 0f)) return Vector3.Zero;
        if (rate > turnMax) cmd *= turnMax / rate;
        return AirMath.Ok(cmd) ? cmd : Vector3.Zero;
    }

    /// <summary>Initial launch direction: ground/low-altitude TopAttack launches pitch up 38 deg to clear near walls; airborne rails launch along LOS.</summary>
    public static Vector3 LaunchDirection(Vector3 from, Vector3 aim, bool topAttack, float groundBelowLauncher)
    {
        var d = aim - from;
        if (!AirMath.Ok(d) || d.LengthSquared() <= 1e-6f) return Vector3.UnitY;
        float alt = float.IsFinite(groundBelowLauncher) ? from.Y - groundBelowLauncher : 9999f;
        if (topAttack && alt < 300f)
        {
            var flat = new Vector3(d.X, 0f, d.Z);
            float fl = flat.Length();
            if (fl > 1e-3f)
            {
                const float LoftPitch = 38f * MathF.PI / 180f;
                var h = flat / fl;
                return Vector3.Normalize(h * MathF.Cos(LoftPitch) + Vector3.UnitY * MathF.Sin(LoftPitch));
            }
        }
        return Vector3.Normalize(d);
    }

    /// <summary>
    /// C13: True if the laser beam segment <paramref name="from"/> -> <paramref name="to"/> passes through dense White Tactical Smoke
    /// (color == 0, strength >= 0.35, within 0.82 * cloud radius). Signal flares (Red=1, Green=2) do not blind MWIR lasers.
    /// </summary>
    public static bool BlockedBySmoke(Vector3 from, Vector3 to, Vector3 cloudCenter, float cloudRadius, float strength, byte color)
    {
        if (color != 0 || !float.IsFinite(strength) || strength < SmokeMinStrength || !float.IsFinite(cloudRadius) || !(cloudRadius > 0f))
            return false;
        if (!AirMath.Ok(from) || !AirMath.Ok(to) || !AirMath.Ok(cloudCenter)) return false;
        var (miss, _) = AirMath.Closest(from - cloudCenter, to - from);
        return float.IsFinite(miss) && miss <= cloudRadius * SmokeIrRadiusShare;
    }

    /// <summary>True if any active smoke cloud in <paramref name="clouds"/> blocks the laser line <paramref name="from"/> -> <paramref name="to"/>.</summary>
    public static bool AnySmokeBlocks(Vector3 from, Vector3 to, ReadOnlySpan<(Vector3 At, float Radius, float Strength, byte Color)> clouds)
    {
        for (int i = 0; i < clouds.Length; i++)
        {
            var c = clouds[i];
            if (BlockedBySmoke(from, to, c.At, c.Radius, c.Strength, c.Color)) return true;
        }
        return false;
    }

    /// <summary>
    /// C14: Advance targeting pod Point/Area/Coast tracking by <paramref name="dt"/> s.
    /// - In <c>Area</c> (or if the tracked entity is dead/gone): stays <c>Area</c> at current finite <paramref name="mark"/>.
    /// - In <c>Point</c> / <c>Coast</c> with clear LOS (<c>!occluded</c>): snaps to <paramref name="entityPos"/> and resets coast timer.
    /// - In <c>Point</c> / <c>Coast</c> while occluded: extrapolates <c>mark + lastVel * dt</c> up to <c>MaxCoastSeconds</c> (<c>Coast</c>),
    ///   then degrades gracefully to <c>Area</c> at the extrapolated spot (never NaN or origin jump).
    /// </summary>
    public static (TrackMode Mode, Vector3 Mark, Vector3 LastVel, float CoastAge) StepTrack(
        TrackMode mode,
        Vector3 mark,
        Vector3 lastVel,
        float coastAge,
        bool hasEntity,
        Vector3 entityPos,
        Vector3 entityVel,
        bool occluded,
        float dt)
    {
        var safeMark = AirMath.Ok(mark) ? mark : Vector3.Zero;
        float safeAge = float.IsFinite(coastAge) ? MathF.Max(0f, coastAge) : 0f;
        if (!(dt > 0f) || !float.IsFinite(dt)) return (mode, safeMark, AirMath.Ok(lastVel) ? lastVel : Vector3.Zero, safeAge);
        dt = MathF.Min(dt, 0.25f);

        if (mode == TrackMode.Area || !hasEntity || !AirMath.Ok(entityPos))
            return (TrackMode.Area, safeMark, Vector3.Zero, 0f);

        var safeEntVel = AirMath.Ok(entityVel) ? entityVel : Vector3.Zero;
        if (!occluded)
            return (TrackMode.Point, entityPos, safeEntVel, 0f);

        var v = AirMath.Ok(lastVel) ? lastVel : safeEntVel;
        float nextAge = (float.IsFinite(coastAge) ? MathF.Max(0f, coastAge) : 0f) + dt;
        var nextMark = safeMark + v * dt;
        if (!AirMath.Ok(nextMark)) nextMark = safeMark;
        return nextAge <= MaxCoastSeconds
            ? (TrackMode.Coast, nextMark, v, nextAge)
            : (TrackMode.Area, nextMark, Vector3.Zero, 0f);
    }

    /// <summary>Estimated Time-To-Impact (seconds) for an in-flight guided munition toward <paramref name="target"/>; -1 when not finite/closing.</summary>
    public static float EstimatedTti(Vector3 missilePos, Vector3 missileVel, Vector3 target)
    {
        if (!AirMath.Ok(missilePos) || !AirMath.Ok(missileVel) || !AirMath.Ok(target)) return -1f;
        var r = target - missilePos;
        float dist = r.Length();
        if (!float.IsFinite(dist)) return -1f;
        if (dist <= 15f) return 0f;
        float spd = missileVel.Length();
        if (!(spd > 20f)) return -1f;
        float closing = Vector3.Dot(r / dist, missileVel);
        float eff = MathF.Max(closing, spd * 0.55f);
        return Math.Clamp(dist / eff, 0f, 30f);
    }
}
