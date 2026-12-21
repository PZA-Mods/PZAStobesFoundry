// Stobe's Foundry by PZA: the Scrap Carbine's semi-automatic rules. Author: PZA. Licence: GPLv3 or later.
// 0.14.0 (user 2026-12-12: "Our own semi-auto fire with a magazine. Works with WASD AND THE CONTROLLER"): one round a press, chambered after
// the record's cycle; a 10-round magazine, reloaded by itself when it runs dry (or a press on an empty one), from the Scrap Rounds carried.
// Pure (no game types): the fuzz checks it.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>Why a press fired nothing.</summary>
public enum CarbineRefusal : byte
{
    /// <summary>It fires.</summary>
    None,
    /// <summary>The next round is still being chambered.</summary>
    Cycling,
    /// <summary>A magazine is going in.</summary>
    Reloading,
    /// <summary>The magazine is empty: the press starts a reload.</summary>
    Empty,
}

/// <summary>0.17.38: the carbine's feel (Settings > Mods "Carbine feel"): a ready preset, the game's crossbow, or the sliders.</summary>
public enum CarbineFeel : byte { Lethal, Game, Custom }

/// <summary>0.17.38: the carbine's numbers: damage times the record's, the delivered damage a head hit bursts the head at and a limb hit can
/// sever it at (0: never), and the time between shots (s; negative: the game's crossbow reload by skill).</summary>
public readonly record struct CarbineTuning(float Damage, float HeadBurst, float LimbOff, float Cycle);

public static class CarbineRules
{
    // 0.17.38 (user 2026-12-14: more damage, heads that burst and limbs shot off, and a faster fire rate). G1 Lethal: x1.5 damage (the record's 64-73 pierce: about two body shots), a head hit of 40 or more
    // delivered bursts the head, a limb hit of 50 or more may take the limb (G2), 0.15 s between shots; Game: the record and the crossbow's own
    // reload, no gore; Custom: the sliders, clamped. G2 a limb comes off with chance 0.5 at the threshold rising to 1 at twice it.

    // 0.17.38 Z (user 2026-12-14: "did we 'zero' it like whatever we did to improve the aim of the howitzer/field gun/flak? Because the aim
    // feels weird"): the crosshair's own point, found in the world (ZeroPoint): the camera's ray against every body's hull (the same box the
    // round's hit uses) and the ground; the round then flies from the muzzle straight to it (its flight is straight to its range), so it
    // lands on the crosshair at any distance, the muzzle's offset from the camera included.

    /// <summary>Z: the ground is searched along the ray in steps this long (u), then the crossing refined to within ZeroTolerance.</summary>
    public const float ZeroStep = 8f, ZeroTolerance = 0.25f;

    /// <summary>Z: where the ray from <paramref name="eye"/> along <paramref name="forward"/> first meets one of <paramref name="bodies"/> (feet and
    /// half size, EnterBox) or the ground (<paramref name="groundAt"/>, NaN where unknown), within <paramref name="reach"/>; at the reach when
    /// neither. Null for a ray that is not a ray.</summary>
    public static Vector3? ZeroPoint(Vector3 eye, Vector3 forward, float reach, IReadOnlyList<(Vector3 Feet, Vector3 Half)> bodies, Func<float, float, float> groundAt)
    {
        if (!AirMath.Ok(eye) || !AirMath.Ok(forward) || forward.LengthSquared() < 1e-8f || !(reach > 0f) || !float.IsFinite(reach)) return null;
        var dir = Vector3.Normalize(forward);
        reach = Math.Min(reach, 50000f);
        float best = reach;
        foreach (var (feet, half) in bodies)
            if (EnterBox(eye, dir * reach, feet, half) is { } t && t * reach < best) best = t * reach;
        float prev = 0f;
        for (float s = ZeroStep; s < best + ZeroStep; s += ZeroStep)
        {
            float at = Math.Min(s, best);
            var p = eye + dir * at;
            float g = groundAt(p.X, p.Z);
            if (float.IsFinite(g) && p.Y <= g)
            {
                // refine the crossing between the last point above and this one below
                float lo = prev, hi = at;
                while (hi - lo > ZeroTolerance)
                {
                    float mid = 0.5f * (lo + hi);
                    var q = eye + dir * mid;
                    float gq = groundAt(q.X, q.Z);
                    if (float.IsFinite(gq) && q.Y <= gq) hi = mid; else lo = mid;
                }
                return eye + dir * hi;
            }
            prev = at;
            if (at >= best) break;
        }
        return eye + dir * best;
    }

    /// <summary>The fastest the carbine cycles (one round a tick, 30 Hz).</summary>
    public const float MinCycle = 1f / 30f;

    public static CarbineTuning Tuning(CarbineFeel feel, double damage, double headBurst, double limbOff, double cycle) => feel switch
    {
        CarbineFeel.Lethal => new(1.5f, 40f, 50f, 0.15f),
        CarbineFeel.Game => new(1f, 0f, 0f, -1f),
        _ => new(Clamp(damage, 0.25f, 10f, 1f), Clamp(headBurst, 0f, 1000f, 0f), Clamp(limbOff, 0f, 1000f, 0f),
            cycle < 0 ? -1f : Clamp(cycle, MinCycle, 5f, 0.15f)),
    };

    static float Clamp(double v, float lo, float hi, float fallback) => double.IsFinite(v) ? Math.Clamp((float)v, lo, hi) : fallback;

    /// <summary>G1: whether a head hit that delivered <paramref name="delivered"/> bursts the head.</summary>
    public static bool Bursts(float delivered, float headBurst) => headBurst > 0f && float.IsFinite(delivered) && delivered >= headBurst;

    /// <summary>G2: the chance a limb hit that delivered <paramref name="delivered"/> takes the limb off.</summary>
    public static float LimbChance(float delivered, float limbOff) =>
        limbOff > 0f && float.IsFinite(delivered) && delivered >= limbOff ? Math.Min(1f, 0.5f + 0.5f * (delivered - limbOff) / limbOff) : 0f;
    /// <summary>Rounds a magazine holds.</summary>
    public const int Magazine = 10;

    /// <summary>A magazine change in seconds for a green shooter (skill blend 0) and a veteran (1): Kenshi's own blend of the Crossbows skill and
    /// Dexterity (0.01 x (0.6 skill + 0.4 dexterity)), so both make it quicker.</summary>
    public const float ReloadGreen = 3.5f, ReloadVeteran = 1.6f;

    /// <summary>The spread while aiming down the sights, as a share of the hip spread (the game's crossbow cone from skill and perception).</summary>
    public const float AdsSpread = 0.4f;

    /// <summary>Kenshi's skill blend for reloads (RangedFormulas.SkillBlend), held to 0..1 (a stat over 100 is no quicker).</summary>
    public static float Blend(float skill, float dexterity)
    {
        float s = 0.01f * (0.6f * skill + 0.4f * dexterity);
        return float.IsFinite(s) ? Math.Clamp(s, 0f, 1f) : 0f;
    }

    /// <summary>The magazine change in seconds for a skill blend 0..1.</summary>
    public static float MagazineReload(float blend)
    {
        float s = float.IsFinite(blend) ? Math.Clamp(blend, 0f, 1f) : 0f;
        return ReloadGreen + (ReloadVeteran - ReloadGreen) * s;
    }

    /// <summary>Whether a press fires: a magazine going in or a round being chambered holds it; an empty magazine asks for a reload.</summary>
    public static CarbineRefusal Fire(int rounds, float cycleLeft, float reloadLeft) =>
        reloadLeft > 0f ? CarbineRefusal.Reloading
        : rounds <= 0 ? CarbineRefusal.Empty
        : cycleLeft > 0f ? CarbineRefusal.Cycling
        : CarbineRefusal.None;

    /// <summary>The spread's half-angle in degrees: the hip cone, narrowed while aiming down the sights; never negative.</summary>
    public static float Spread(float hipDegrees, bool ads)
    {
        float d = float.IsFinite(hipDegrees) ? Math.Max(0f, hipDegrees) : 0f;
        return ads ? d * AdsSpread : d;
    }

    /// <summary>Rounds loaded by a reload: as many as the magazine lacks, no more than are carried.</summary>
    public static int Loaded(int rounds, int carried) => Math.Max(0, Math.Min(Magazine - Math.Clamp(rounds, 0, Magazine), Math.Max(0, carried)));

    // 0.15.4 (user 2026-12-13, playing with WASD: "the gun when ASD doesn't actually do any animation"): the shooter plays the game's own
    // crossbow clips through a mod combat move (ModContext.AddCombatMove), as the crossbow's poses do (AnimationSystem.RangedClip):
    // "aimH" raised through its first half and shot through its second, "reload 1 phase" stretched over the reload.
    public const string AimClip = "aimH", ReloadClip = "reload 1 phase";
    /// <summary>The shot's half of the aim clip plays this long (s; Meitou's CombatSystem.ShotSeconds).</summary>
    public const float ShotSeconds = 0.3f;
    /// <summary>The carbine stays raised this long after a shot (s) when not down the sights.</summary>
    public const float HoldRaised = 1.5f;
    /// <summary>The raise (the aim clip's first half) takes this long (s).</summary>
    public const float RaiseSeconds = 0.25f;

    /// <summary>The clip and its progress (0..1) a carbine shooter plays: reloading, just shot, raised (down the sights, or a moment after a
    /// shot), or null (the game's own animation). <paramref name="sinceShot"/> and <paramref name="raised"/> are seconds (negative: never).</summary>
    public static (string Clip, float Progress)? Pose(float sinceShot, float raised, float reload, float reloadFull, bool moving = false)
    {
        // 0.17.36 (user 2026-12-14: "running while aiming it's like they're standing in place aiming instead of running"): the crossbow clips
        // are whole-body (Meitou's AnimationSystem drops the legs' clips under them), so a moving shooter plays none: the legs run
        if (moving) return null;
        if (reload > 0f && reloadFull > 0f && float.IsFinite(reload) && float.IsFinite(reloadFull))
            return (ReloadClip, Math.Clamp(1f - reload / reloadFull, 0f, 1f));
        if (sinceShot >= 0f && sinceShot < ShotSeconds) return (AimClip, 0.5f + 0.5f * sinceShot / ShotSeconds);
        if (raised >= 0f && float.IsFinite(raised)) return (AimClip, 0.5f * Math.Clamp(raised / RaiseSeconds, 0f, 1f));
        return null;
    }

    // 0.17.36 (user 2026-12-14, 3rd person with WASD: "they can shoot backwards", "the gun isn't always in hand"): the shooter turns toward the
    // aim at TurnRate while the carbine is up (C1); a round leaves only inside FireCone of where the shooter faces (C2); faster than MoveSpeed
    // a shooter counts as moving (the pose above gives way to the legs).

    /// <summary>C2: a round leaves only within this angle (radians) either side of the shooter's facing.</summary>
    public const float FireCone = 60f * MathF.PI / 180f;
    /// <summary>C1: how fast a raised carbine turns its shooter toward the aim (radians a second).</summary>
    public const float TurnRate = 720f * MathF.PI / 180f;
    /// <summary>A shooter faster than this (u/s, flat) counts as moving.</summary>
    public const float MoveSpeed = 2f;

    /// <summary>The yaw (F169: yaw 0 faces +Z) from <paramref name="from"/> to <paramref name="to"/> on the ground plane; null when they are
    /// closer than <paramref name="near"/> (the aim would swing wildly) or not numbers.</summary>
    public static float? YawTo(Vector3 from, Vector3 to, float near)
    {
        float dx = to.X - from.X, dz = to.Z - from.Z;
        if (!float.IsFinite(dx) || !float.IsFinite(dz) || dx * dx + dz * dz <= near * near) return null;
        return MathF.Atan2(dx, dz);
    }

    /// <summary>The signed smallest turn (radians, -pi..pi) from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public static float Delta(float from, float to) => float.IsFinite(from) && float.IsFinite(to) ? MathF.IEEERemainder(to - from, MathF.Tau) : 0f;

    /// <summary>C2: whether <paramref name="aimYaw"/> lies within FireCone of <paramref name="facing"/>.</summary>
    public static bool InCone(float facing, float aimYaw) =>
        float.IsFinite(facing) && float.IsFinite(aimYaw) && MathF.Abs(Delta(facing, aimYaw)) <= FireCone;

    /// <summary>C1: the facing after <paramref name="dt"/> s of turning toward <paramref name="want"/> at TurnRate (never past it).</summary>
    public static float Turn(float facing, float want, float dt)
    {
        if (!float.IsFinite(facing)) return float.IsFinite(want) ? want : 0f;
        float d = Delta(facing, want), step = TurnRate * (float.IsFinite(dt) ? Math.Clamp(dt, 0f, 1f) : 0f);
        float next = MathF.Abs(d) <= step ? facing + d : facing + MathF.CopySign(step, d);
        return MathF.IEEERemainder(next, MathF.Tau);
    }

    // 0.15.4 (user 2026-12-13: "it does no damage unless the target is already hostile"): a Meitou bolt passes a body it does not count as an
    // enemy by the shooter's friendly-fire avoidance, unless that body is its intended target (ProjectileFlight.Step). The round's target is the
    // first body other than the shooter's own faction along its line: that one is hit, fights back and, from the player, is an assault.

    /// <summary>Where a segment from <paramref name="from"/> along <paramref name="seg"/> first enters an upright box standing on
    /// <paramref name="feet"/> of half size <paramref name="half"/> (bottom at the feet), as a share of the segment; null: it misses.
    /// Meitou's click hull test (CombatSystem.HitHull).</summary>
    public static float? EnterBox(Vector3 from, Vector3 seg, Vector3 feet, Vector3 half)
    {
        float t0 = 0f, t1 = 1f;
        if (!Slab(from.X, seg.X, feet.X - half.X, feet.X + half.X, ref t0, ref t1)) return null;
        if (!Slab(from.Y, seg.Y, feet.Y, feet.Y + 2f * half.Y, ref t0, ref t1)) return null;
        if (!Slab(from.Z, seg.Z, feet.Z - half.Z, feet.Z + half.Z, ref t0, ref t1)) return null;
        return t0;
    }

    static bool Slab(float o, float d, float lo, float hi, ref float t0, ref float t1)
    {
        if (!float.IsFinite(o) || !float.IsFinite(d) || !float.IsFinite(lo) || !float.IsFinite(hi)) return false;
        if (MathF.Abs(d) < 1e-8f) return o >= lo && o <= hi;
        float a = (lo - o) / d, b = (hi - o) / d;
        if (a > b) (a, b) = (b, a);
        t0 = MathF.Max(t0, a);
        t1 = MathF.Min(t1, b);
        return t0 <= t1;
    }
}
