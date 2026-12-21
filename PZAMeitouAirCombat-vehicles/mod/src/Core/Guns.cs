// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// Gun kinds (0.4: artillery), the pure rules: no game types. World units (10 to the metre), seconds, radians.
//   E5 ground solution: a ground gun at a target d away moving v takes the lead roots of |d + v t - g t^2/2| = s t (AirMath.LeadRoots,
//      C3 with gravity): the field gun the first (flat) root, the howitzer the last (high) root when its elevation is within the gun's
//      pitch range, else its flat root; the launch u = LaunchFor(d, v, t); the barrels' yaw and pitch are u's angles (MountAim.Angles).
//      No root, or the chosen elevation outside the gun's pitch range, or the target nearer than MinRange or past MaxRange: no shot.
//   E7 line of fire: the shell's path (AirMath.ShellAt) sampled every ClearSpacing u along it up to its meeting time must stay ClearMargin over the
//      ground under it until it is within ArriveWithin of the target (a crest between the gun and a valley: headless 2026-12-04 the howitzer
//      shot a 0.3-degree solution into the hill in front of it); a blocked solution is skipped (the howitzer then tries its other root).
//   E6 laying: the barrels turn toward the solution at TurnRate (yaw by the shortest way round, pitch straight), and fire only once both
//      are within LaidWithin of it (a carriage turns on its wheels: it cannot snap round like the flak mount's swivel).
using System.Numerics;

namespace PZA.AirCombat.Meitou;

public enum GunKind : byte { Flak = 0, Field = 1, Howitzer = 2, Catapult = 3, Rocket = 4, Trebuchet = 5 }

public sealed record GunSpec(GunKind Kind, ShellSpec Shell, bool Lob, float MinRange, float MaxRange, float PitchMin, float PitchMax,
    float Reload, float TurnRate, float LaidWithin)
{
    /// <summary>
    /// The field gun (150 m/s, cinematic; 2026-12-05): a fast flat shot at what comes at you (a 1.2 m impact fuse on a body, a 3.5 m blast), 10-100 m (not
    /// nearer: its blast would reach its own crew; headless run 3 fired at a bandit 8 m off). The howitzer: a slow
    /// lob over walls onto squads, 20-330 m (0.15.3), a 9 m blast. Pitch ranges match the models' (ArtilleryRig).
    /// </summary>
    public static readonly GunSpec Field = new(GunKind.Field,
        new ShellSpec { Speed = 1500f, Fuse = 12f, BlastRadius = 60f, Damage = 110f, Spread = 0.006f, Life = 6f, Name = "field shell", FiredFx = 7, BurstFx = 13, GroundFx = 13 },
        false, 100f, 1500f, -5f * MathF.PI / 180, 40f * MathF.PI / 180, 4f, 0.7f, 0.02f);
    public static readonly GunSpec Howitzer = new(GunKind.Howitzer,
        new ShellSpec { Speed = 640f, Fuse = 0f, BlastRadius = 90f, Damage = 130f, Spread = 0.010f, Life = 30f, Name = "howitzer shell", FiredFx = 8, BurstFx = 14, GroundFx = 14 },
        true, 200f, 3300f, 0f, 65f * MathF.PI / 180, 7f, 0.45f, 0.02f);

    /// <summary>
    /// The catapult (0.5, the Meshy catapult v2): a stone lobbed (ShellSpec.Catapult, 48 m/s since 0.15.3) at what is on the ground, 35-210 m (a stone at
    /// 48 m/s reaches 235 m on flat ground); the arm always throws, so the stone's elevation is the cart's tension, 20-70 degrees, the high
    /// root first; the whole cart turns slowly; 10 s to wind the arm back down.
    /// </summary>
    // 0.12.3: up to 86 degrees (was 70). A 42 m/s stone at 70 degrees at most lands 116 m out, and its flat root needs 20 degrees or more, so
    // 0.5-0.12.2 had no solution at all nearer than 116 m (the user's log, 2026-12-11: "shell here" at 102 m, gun.spot.no_solution every tick).
    // 86 degrees brings the nearest lob in to 25 m, inside the gun's MinRange (30 m).
    public static readonly GunSpec Catapult = new(GunKind.Catapult, ShellSpec.Catapult, true, 350f, 2100f, 20f * MathF.PI / 180, 86f * MathF.PI / 180,
        10f, 0.3f, 0.03f);

    /// <summary>
    /// The rocket launcher (0.6.1, the Meshy rocket rack): a rocket fired flat at a chosen spot or a ground enemy, 20-150 m, a 4.5 m blast;
    /// at a flyer it launches the guided missile instead (Mounts.Ground). Six rockets in the rack (Magazine).
    /// </summary>
    public static readonly GunSpec Rocket = new(GunKind.Rocket,
        new ShellSpec { Speed = 700f, Fuse = 12f, BlastRadius = 60f, Damage = 100f, Spread = 0.015f, Life = 20f, Name = "rocket", FiredFx = 3, BurstFx = 1, GroundFx = 1 },
        false, 200f, 2200f, -5f * MathF.PI / 180, 60f * MathF.PI / 180, Magazine.Between, 0.8f, 0.02f);

    /// <summary>Counterweight Trebuchet: massive high-arc siege boulder / incendiary lobber for smashing walls & Voronoi bastions.</summary>
    public static readonly GunSpec Trebuchet = new(GunKind.Trebuchet,
        new ShellSpec { Speed = 560f, Fuse = 0f, BlastRadius = 115f, Damage = 165f, Spread = 0.014f, Life = 35f, Name = "trebuchet boulder", FiredFx = 4, BurstFx = 14, GroundFx = 14 },
        true, 250f, 2400f, 25f * MathF.PI / 180, 82f * MathF.PI / 180, 11f, 0.25f, 0.03f);

    // 0.12.3 (user 2026-12-12: the crews' shots "seemed to barely graze people around them"; their log: a field shell 3.3 m from a man,
    // 29 damage): bigger, harder blasts: field shell 3.5 -> 6 m and 75 -> 110, howitzer shell 5.5 -> 9 m and 85 -> 130, rocket 4.5 -> 6 m and
    // 70 -> 100. Each blast stays inside its gun's MinRange (10 / 20 / 20 m), so a crew never shells itself.
    // 0.15.3 (user 2026-12-13: "Can we comfortably increase the range on some of those guns? Not too much obviously"): about half as far again,
    // far short of real guns (that would be most of the map). Field gun 100 -> 150 m; howitzer 220 -> 330 m with its shell 52 -> 64 m/s (it
    // reaches 417 m on flat ground at 45 degrees, room for a target uphill); catapult 170 -> 210 m with its stone 42 -> 48 m/s (235 m on the
    // flat); rockets 150 -> 220 m; the catapult's nearest throw moves 30 -> 35 m (its 86-degree lob lands 33 m out at 48 m/s). Flak (180 m at flyers) unchanged. The howitzer's 65-degree limit is its model's (build_artillery.py).
    public static GunSpec? Of(GunKind k) => k switch { GunKind.Field => Field, GunKind.Howitzer => Howitzer, GunKind.Catapult => Catapult, GunKind.Rocket => Rocket, GunKind.Trebuchet => Trebuchet, _ => null };
}

public static class GunAim
{
    /// <summary>E7: sampling spacing along the path (u), height over the ground the path keeps (u), how near the target the ground may come (u).</summary>
    public const float ClearSpacing = 5f, ClearMargin = 2f, ArriveWithin = 40f;

    /// <summary>
    /// E7: does a shell from <paramref name="from"/> launched at <paramref name="u"/> stay over the ground until it is within ArriveWithin of
    /// where it meets the target at <paramref name="t"/>? <paramref name="ground"/> gives the ground's height under (x, z) at height y.
    /// </summary>
    public static bool Clear(Vector3 from, Vector3 u, float t, Func<float, float, float, float> ground)
    {
        if (!AirMath.Ok(from) || !AirMath.Ok(u) || !(t > 0) || !float.IsFinite(t)) return false;
        var end = AirMath.ShellAt(from, u, t);
        // by distance, not time: a fast field shell covers 45 u in 0.05 s and stepped over thin walls (fuzz, 2026-12-04)
        int n = Math.Clamp((int)MathF.Ceiling(u.Length() * t / ClearSpacing), 1, 4000);
        for (int i = 1; i <= n; i++)
        {
            var p = AirMath.ShellAt(from, u, t * i / n);
            if (Vector3.Distance(p, end) <= ArriveWithin) return true;
            float g = ground(p.X, p.Z, p.Y + 50f);
            if (float.IsFinite(g) && p.Y < g + ClearMargin) return false;
        }
        return true;
    }

    /// <summary>E8: marching step along the sight line (u) and the bisection steps that refine where it meets the ground.</summary>
    public const float SightStep = 10f;
    const int SightRefine = 12;

    /// <summary>
    /// E8 (0.12.3): where a sight line from <paramref name="eye"/> along <paramref name="dir"/> first meets the ground, out to
    /// <paramref name="reach"/> u; null when it does not (it looks at the sky, or past the reach). Marched every SightStep u, then bisected
    /// between the last point over the ground and the first under it. A hand-aimed artillery piece lays a ballistic solution for this point
    /// (the player's crosshair) instead of firing along the sight, which dropped every shell short or wide.
    /// </summary>
    public static Vector3? SightPoint(Vector3 eye, Vector3 dir, float reach, Func<float, float, float, float> ground) => SightPoint(eye, dir, reach, ground, null);

    /// <summary>
    /// 0.14.1 (user 2026-12-12: "I'm firing at the gates with a field gun and it's seemingly doing nothing"; every hand shot at the gate logged
    /// "along the sight (no ground point in range)"): as above, but the line also stops at the first wall <paramref name="wall"/> reports along it
    /// (the fraction of a segment, -1 for none). A sight on a gate gives the point on the gate, not the ground far behind it, which the shell
    /// either fell short of along the sight or sailed over.
    /// </summary>
    public static Vector3? SightPoint(Vector3 eye, Vector3 dir, float reach, Func<float, float, float, float> ground, Func<Vector3, Vector3, float>? wall)
    {
        if (!AirMath.Ok(eye) || !AirMath.Ok(dir) || dir.LengthSquared() < 1e-8f || !(reach > 0) || !float.IsFinite(reach)) return null;
        dir = Vector3.Normalize(dir);
        float u = wall is null ? -1f : wall(eye, dir * reach);
        bool walled = u is >= 0f and <= 1f;
        if (walled) reach *= u;
        if (SightGround(eye, dir, reach, ground) is { } p) return p;
        return walled ? eye + dir * reach : null;
    }

    static Vector3? SightGround(Vector3 eye, Vector3 dir, float reach, Func<float, float, float, float> ground)
    {
        if (!(reach > 0)) return null;
        int n = Math.Clamp((int)MathF.Ceiling(reach / SightStep), 1, 4000);
        float before = 0;
        for (int i = 1; i <= n; i++)
        {
            float s = MathF.Min(reach, i * SightStep);
            if (!Under(eye + dir * s, ground)) { before = s; continue; }
            float lo = before, hi = s;
            for (int k = 0; k < SightRefine; k++)
            {
                float mid = 0.5f * (lo + hi);
                if (Under(eye + dir * mid, ground)) hi = mid; else lo = mid;
            }
            var p = eye + dir * hi;
            float g = ground(p.X, p.Z, p.Y + 50f);
            return float.IsFinite(g) ? new Vector3(p.X, g, p.Z) : p;
        }
        return null;
    }

    static bool Under(Vector3 p, Func<float, float, float, float> ground)
    {
        float g = ground(p.X, p.Z, p.Y + 50f);
        return float.IsFinite(g) && p.Y <= g;
    }

    /// <summary>E5: the shot at a target <paramref name="d"/> away moving <paramref name="v"/>, or null (out of reach, range or pitch).</summary>
    public static (Vector3 Launch, float Time, float Yaw, float Pitch)? Solve(GunSpec g, Vector3 d, Vector3 v) => Solve(g, d, v, null, default);

    /// <summary>E5 + E7: as Solve, each root also checked for a line of fire from <paramref name="from"/> over <paramref name="ground"/> (null: no check).</summary>
    public static (Vector3 Launch, float Time, float Yaw, float Pitch)? Solve(GunSpec g, Vector3 d, Vector3 v, Func<float, float, float, float>? ground, Vector3 from)
    {
        if (!AirMath.Ok(d) || !AirMath.Ok(v)) return null;
        float range = new Vector2(d.X, d.Z).Length();
        if (range < g.MinRange || range > g.MaxRange) return null;
        Span<float> roots = stackalloc float[4];
        int n = AirMath.LeadRoots(d, v, g.Shell.Speed, roots);
        if (n == 0) return null;
        // the howitzer tries its high root first, then the flat one; the field gun only the flat one
        for (int pass = 0; pass < (g.Lob ? 2 : 1); pass++)
        {
            float t = g.Lob && pass == 0 ? roots[n - 1] : roots[0];
            var u = AirMath.LaunchFor(d, v, t);
            if (!AirMath.Ok(u) || MountAim.Angles(u) is not { } a) continue;
            if (a.Pitch < g.PitchMin || a.Pitch > g.PitchMax) continue;
            if (ground is not null && !Clear(from, u, t, ground)) continue;
            return (u, t, a.Yaw, a.Pitch);
        }
        return null;
    }

    /// <summary>0.15.2: why Solve with a ground check finds no shot, in words (null: it finds one). Each root says what stops it: too steep
    /// or too flat for the gun, or where its path meets the ground (that point, the ground's height and the shell's). Pure.</summary>
    public static string? WhyNot(GunSpec g, Vector3 d, Vector3 v, Func<float, float, float, float> ground, Vector3 from)
    {
        if (!AirMath.Ok(d) || !AirMath.Ok(v)) return "not a number";
        float range = new Vector2(d.X, d.Z).Length();
        if (range < g.MinRange) return $"nearer ({range / 10:0} m) than the gun's {g.MinRange / 10:0} m";
        if (range > g.MaxRange) return $"past the gun's {g.MaxRange / 10:0} m ({range / 10:0} m)";
        Span<float> roots = stackalloc float[4];
        int n = AirMath.LeadRoots(d, v, g.Shell.Speed, roots);
        if (n == 0) return "out of the shell's reach";
        var why = new List<string>();
        for (int pass = 0; pass < (g.Lob ? 2 : 1); pass++)
        {
            float t = g.Lob && pass == 0 ? roots[n - 1] : roots[0];
            string name = g.Lob ? (pass == 0 ? "high" : "flat") : "flat";
            var u = AirMath.LaunchFor(d, v, t);
            if (!AirMath.Ok(u) || MountAim.Angles(u) is not { } a) { why.Add(name + ": no launch"); continue; }
            float deg = a.Pitch * 180f / MathF.PI;
            if (a.Pitch > g.PitchMax) { why.Add($"{name}: {deg:0} degrees, steeper than the gun's {g.PitchMax * 180f / MathF.PI:0}"); continue; }
            if (a.Pitch < g.PitchMin) { why.Add($"{name}: {deg:0} degrees, lower than the gun's {g.PitchMin * 180f / MathF.PI:0}"); continue; }
            if (Blocked(from, u, t, ground) is { } b)
            {
                why.Add($"{name} ({deg:0} degrees): its path meets the ground {Vector2.Distance(new(from.X, from.Z), new(b.At.X, b.At.Z)) / 10:0} m out at ({b.At.X:0},{b.At.Z:0}): " +
                        $"shell at height {b.At.Y:0}, ground {b.Ground:0}");
                continue;
            }
            return null;
        }
        return string.Join("; ", why);
    }

    /// <summary>The first point where Clear fails (null: the path is clear), with the ground's height there.</summary>
    public static (Vector3 At, float Ground)? Blocked(Vector3 from, Vector3 u, float t, Func<float, float, float, float> ground)
    {
        if (!AirMath.Ok(from) || !AirMath.Ok(u) || !(t > 0) || !float.IsFinite(t)) return (from, float.NaN);
        var end = AirMath.ShellAt(from, u, t);
        int n = Math.Clamp((int)MathF.Ceiling(u.Length() * t / ClearSpacing), 1, 4000);
        for (int i = 1; i <= n; i++)
        {
            var p = AirMath.ShellAt(from, u, t * i / n);
            if (Vector3.Distance(p, end) <= ArriveWithin) return null;
            float gh = ground(p.X, p.Z, p.Y + 50f);
            if (float.IsFinite(gh) && p.Y < gh + ClearMargin) return (p, gh);
        }
        return null;
    }

    /// <summary>E6: one step of laying from (yaw, pitch) toward (wantYaw, wantPitch) at the gun's turn rate; true once laid.</summary>
    public static (float Yaw, float Pitch, bool Laid) Lay(GunSpec g, float yaw, float pitch, float wantYaw, float wantPitch, float dt)
    {
        if (!float.IsFinite(yaw)) yaw = 0;
        if (!float.IsFinite(pitch)) pitch = 0;
        if (!float.IsFinite(wantYaw) || !float.IsFinite(wantPitch) || !(dt >= 0)) return (yaw, pitch, false);
        float step = g.TurnRate * dt;
        float dy = MathF.IEEERemainder(wantYaw - yaw, 2 * MathF.PI);
        float dp = wantPitch - pitch;
        yaw = MathF.IEEERemainder(yaw + Math.Clamp(dy, -step, step), 2 * MathF.PI);
        pitch = Math.Clamp(pitch + Math.Clamp(dp, -step, step), g.PitchMin, g.PitchMax);
        bool laid = MathF.Abs(MathF.IEEERemainder(wantYaw - yaw, 2 * MathF.PI)) <= g.LaidWithin && MathF.Abs(wantPitch - pitch) <= g.LaidWithin;
        return (yaw, pitch, laid);
    }
}
