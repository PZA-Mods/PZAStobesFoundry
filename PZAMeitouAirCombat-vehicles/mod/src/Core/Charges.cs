// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// IEDs (planted charges), the pure rules: no game types. Units are world units (10 to the metre), seconds.
//   E1 pressure: ANY body sets a plate off (a plate cannot tell friend from foe: user 2026-12-05, "the pressure plates aren't activating
//      when i or any NPC runs over them"; 0.3-0.4 spared the planter's faction, and the 0.8 m height band and 0.6 m mine plate missed
//      runners on slopes: now 2 m and 1 m) when, somewhere on the tick's step from -> to, its feet are within TriggerRadius of the charge on
//      the ground plane AND within TriggerHeight over or under it: the on-plate stretch [lo, hi] of the step solves a quadratic in u, and
//      the feet's height (linear in u) must meet the band there (testing the height only at the closest point missed sloped steps: fuzz).
//      Checking the segment, not the end point, catches a runner who crosses the plate between two ticks.
//   E2 arming: a plate is dead for ArmSeconds after planting (the planter walks off); a timer goes at its seconds; a command charge never
//      goes by itself.
//   E3 chain: a blast sets off every other charge within ChainRadius of its centre, the next tick (never the same tick, so a chain is a
//      breadth-first wave and terminates: each charge goes once). The chain radius is the exploding charge's.
//   E8 strapped (0.5, user 2026-12-05: "rig animals with an IED"): a charge rides an animal's back; a proximity charge goes when an enemy's
//      chest is within ProximityRadius of it (after ArmSeconds, so it never goes at the strapping); the animal down or dead: the charge drops
//      where it fell and waits for a command.
//   E4 minefield: k staggered rows of mines along a line, spacing s in a row, row i shifted i s / k along it, rows g apart. A straight
//      crossing at right angles to the rows meets a plate (radius r) with chance P = min(1, k 2r / s) over where it crosses (the k rows'
//      covered stretches, each 2r of every s, tile the line without overlap while k 2r <= s). Defaults: r 6, s 30, k 4 -> P = 1.6 -> 1.
//      Mines are spaced past each other's chain radius, so one mine never takes the field with it (an IED's bigger chain does).
using System.Numerics;

namespace PZA.AirCombat.Meitou;

public enum Trigger : byte { Pressure = 0, Timer = 1, Command = 2, Proximity = 3 }

public sealed class ChargeSpec
{
    /// <summary>An IED: a pot of blasting powder, any trigger. A mine: buried, pressure only, a smaller blast and chain.</summary>
    public static readonly ChargeSpec Ied = new(), Mine = new()
    {
        TriggerRadius = 10f, TriggerHeight = 20f, BlastRadius = 40f, Damage = 75f, BlastUp = 2f, ChainRadius = 15f,
    };

    /// <summary>
    /// 0.9.0 (user 2026-12-11: "make the explosion far bigger"): the big charges, the default. An IED reaches 15 m and hurts 160 at the centre, a
    /// mine 9 m and 120; with the vehicle scale of <see cref="Charges.VehicleScale"/> either wrecks a car close in (the framework then blows the
    /// wreck itself: riders thrown, the body flung, fire). The classic ones (<see cref="Ied"/>, <see cref="Mine"/>) stay as an option.
    /// </summary>
    public static readonly ChargeSpec IedBig = new() { BlastRadius = 150f, Damage = 160f, BlastUp = 6f, ChainRadius = 60f },
        MineBig = new() { TriggerRadius = 10f, TriggerHeight = 20f, BlastRadius = 90f, Damage = 120f, BlastUp = 3f, ChainRadius = 25f };

    /// <summary>The plate's reach on the ground (u), the height band of feet over / under it (u), seconds before a plate is live.</summary>
    public float TriggerRadius = 12f, TriggerHeight = 20f, ArmSeconds = 5f;
    /// <summary>The blast: radius (u), damage at the centre, its centre over the charge (u, a body's chest is hit at full share up close).</summary>
    public float BlastRadius = 80f, Damage = 90f, BlastUp = 4f;
    /// <summary>Another charge within this of a blast goes off the next tick (u).</summary>
    public float ChainRadius = 40f;
    /// <summary>A proximity charge (strapped to an animal, 0.5) goes when an enemy is within this of it (u).</summary>
    public float ProximityRadius = 30f;
    /// <summary>The longest timer (s): longer asks are clamped.</summary>
    public float MaxTimer = 600f;
}

public static class ChargeRules
{
    /// <summary>0.30.0: does "detonate every IED on command" set this charge off? The player's own on-command charges, strapped ones and car bombs
    /// too (and one nobody owns: planted from the console with nobody selected). Never a worn vest, never another faction's.</summary>
    public static bool GoesOnCommand(Trigger kind, bool vest, int faction, int player) => kind == Trigger.Command && !vest && (faction < 0 || faction == player);

    /// <summary>E1: did feet moving from <paramref name="from"/> to <paramref name="to"/> this tick cross the plate at <paramref name="at"/>?</summary>
    public static bool Stepped(Vector3 at, Vector3 from, Vector3 to, ChargeSpec spec)
    {
        if (!AirMath.Ok(at) || !AirMath.Ok(from) || !AirMath.Ok(to)) return false;
        // the stretch u in [lo, hi] of the step whose feet are within the plate's reach on (x, z): |r0 + d u| <= R, a quadratic in u
        double rx = from.X - at.X, rz = from.Z - at.Z, dx = to.X - from.X, dz = to.Z - from.Z, R = spec.TriggerRadius;
        double qa = dx * dx + dz * dz, qb = 2 * (rx * dx + rz * dz), qc = rx * rx + rz * rz - R * R;
        double lo, hi;
        if (qa < 1e-12)
        {
            if (qc > 0) return false;
            (lo, hi) = (0, 1);
        }
        else
        {
            double disc = qb * qb - 4 * qa * qc;
            if (disc < 0) return false;
            double sq = Math.Sqrt(disc);
            lo = Math.Max(0, (-qb - sq) / (2 * qa));
            hi = Math.Min(1, (-qb + sq) / (2 * qa));
            if (lo > hi) return false;
        }
        // the feet's height is linear in u: on that stretch it must meet the band at.Y +- TriggerHeight
        double y0 = from.Y + (to.Y - from.Y) * lo, y1 = from.Y + (to.Y - from.Y) * hi;
        return Math.Min(y0, y1) <= at.Y + spec.TriggerHeight && Math.Max(y0, y1) >= at.Y - spec.TriggerHeight;
    }

    /// <summary>E2: is a charge of this kind live at <paramref name="age"/> seconds (timer: due)?</summary>
    public static bool Live(Trigger kind, float age, float timer, ChargeSpec spec) => kind switch
    {
        Trigger.Pressure or Trigger.Proximity => age >= spec.ArmSeconds,
        Trigger.Timer => age >= timer,
        _ => false,
    };

    /// <summary>E8: does a proximity charge at <paramref name="at"/> go for someone at <paramref name="p"/> (their chest within its radius, 3D)?</summary>
    public static bool Near(Vector3 at, Vector3 p, ChargeSpec spec) => AirMath.Ok(at) && AirMath.Ok(p) && Vector3.Distance(at, p) <= spec.ProximityRadius;

    /// <summary>E3: is a charge at <paramref name="charge"/> set off by a blast at <paramref name="blast"/>?</summary>
    public static bool Chained(Vector3 blast, Vector3 charge, ChargeSpec spec)
        => AirMath.Ok(blast) && AirMath.Ok(charge) && Vector3.Distance(blast, charge) <= spec.ChainRadius;

    /// <summary>A timer asked for (s) as kept: finite, at least one tick's worth, at most MaxTimer.</summary>
    public static float ClampTimer(float seconds, ChargeSpec spec) => float.IsFinite(seconds) ? Math.Clamp(seconds, 0.1f, spec.MaxTimer) : spec.ArmSeconds;

    /// <summary>E4: a minefield's mine places (y as given: the caller puts them on the ground), rows left of a -> b, at most <paramref name="max"/>.</summary>
    public static List<Vector3> Minefield(Vector3 a, Vector3 b, int rows, float spacing, int max)
    {
        var list = new List<Vector3>();
        var along = new Vector3(b.X - a.X, 0, b.Z - a.Z);
        float len = along.Length();
        if (!AirMath.Ok(a) || !AirMath.Ok(b) || !(len > 0) || !(spacing > 0) || !float.IsFinite(spacing) || rows < 1 || max < 1) return list;
        var u = along / len;
        var side = new Vector3(-u.Z, 0, u.X);
        float gap = spacing * 0.75f;
        for (int i = 0; i < rows && list.Count < max; i++)
        {
            float shift = i * spacing / rows;
            for (float t = shift; t <= len && list.Count < max; t += spacing)
                list.Add(a + u * t + side * (i * gap));
        }
        return list;
    }

    /// <summary>E4: a minefield's spacing as laid: finite, wide enough that no two mines (rows 0.75 s apart) are within a mine's chain radius.</summary>
    public static float MineSpacing(float spacing)
    {
        float least = ChargeSpec.Mine.ChainRadius / 0.75f + 1f;
        return float.IsFinite(spacing) ? Math.Clamp(spacing, least, 500f) : 30f;
    }

    /// <summary>E4: the chance a straight crossing at right angles to the rows meets a plate.</summary>
    public static float CrossChance(int rows, float spacing, float radius) => rows < 1 || !(spacing > 0) ? 0 : Math.Min(1f, rows * 2f * radius / spacing);
}
