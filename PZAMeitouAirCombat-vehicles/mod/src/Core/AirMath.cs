// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// The closed forms every weapon uses (pure, no game types; fuzzed in tests\fuzz, each one first checked by brute force in tests\maths\brute_check.py).
// Units: Kenshi world units (10 to the metre), seconds; gravity 98.1 u/s^2 straight down (Meitou's physics).
using System.Numerics;

namespace PZA.AirCombat.Meitou;

public static class AirMath
{
    /// <summary>Meitou's gravity, world units/s^2, as a vector.</summary>
    public static readonly Vector3 Gravity = new(0, -98.1f, 0);

    /// <summary>Longest flight time any solver looks at, seconds.</summary>
    public const float MaxTime = 30f;

    /// <summary>A number is usable: finite.</summary>
    public static bool Ok(float x) => float.IsFinite(x);

    /// <summary>A vector is usable: every part finite.</summary>
    public static bool Ok(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    /// <summary>
    /// 0.14.1: where the segment <paramref name="from"/> + t <paramref name="seg"/>, t in [0, 1], crosses the triangle (a, b, c), either side
    /// (Moller-Trumbore); -1 when it does not (parallel, outside the triangle, or off the segment's ends). The walls test of the sight and the shells.
    /// </summary>
    public static float SegmentTriangle(Vector3 from, Vector3 seg, Vector3 a, Vector3 b, Vector3 c)
    {
        var e1 = b - a;
        var e2 = c - a;
        var p = Vector3.Cross(seg, e2);
        float det = Vector3.Dot(e1, p);
        if (!(MathF.Abs(det) > 1e-9f)) return -1f;
        float inv = 1f / det;
        var s = from - a;
        float u = Vector3.Dot(s, p) * inv;
        if (u < 0f || u > 1f) return -1f;
        var q = Vector3.Cross(s, e1);
        float v = Vector3.Dot(seg, q) * inv;
        if (v < 0f || u + v > 1f) return -1f;
        float t = Vector3.Dot(e2, q) * inv;
        return t is >= 0f and <= 1f ? t : -1f;
    }

    /// <summary>
    /// C1: the smallest t in (0, MaxTime] with |D + V t| = s t (a straight shot of speed s from the origin meets a target at D moving at V): the
    /// root of (V.V - s^2) t^2 + 2 (D.V) t + D.D = 0. Null when the target outruns the shot, or on bad input. Double precision inside.
    /// </summary>
    public static float? Intercept(Vector3 d, Vector3 v, float s)
    {
        if (!Ok(d) || !Ok(v) || !Ok(s) || s <= 0) return null;
        double a = Vector3.Dot(v, v) - (double)s * s, b = 2.0 * Vector3.Dot(d, v), c = Vector3.Dot(d, d);
        double t;
        if (Math.Abs(a) < 1e-9)
        {
            if (b >= 0) return null;
            t = -c / b;
        }
        else
        {
            double disc = b * b - 4 * a * c;
            if (disc < 0) return null;
            double q = Math.Sqrt(disc);
            double t1 = (-b - q) / (2 * a), t2 = (-b + q) / (2 * a);
            double lo = Math.Min(t1, t2), hi = Math.Max(t1, t2);
            t = lo > 0 ? lo : hi;
        }
        return t > 0 && t <= MaxTime ? (float)t : null;
    }

    /// <summary>
    /// C2: the two launch angles (radians above the horizon) that put a shot of speed v onto a point x away and y up, gravity g:
    /// tan(th) = (v^2 -/+ sqrt(v^4 - g (g x^2 + 2 y v^2))) / (g x). Low first. Null when out of reach or on bad input.
    /// </summary>
    public static (float Low, float High)? Arcs(float x, float y, float v, float g = 98.1f)
    {
        if (!Ok(x) || !Ok(y) || !Ok(v) || !Ok(g) || x <= 0 || v <= 0 || g <= 0) return null;
        double v2 = (double)v * v, disc = v2 * v2 - g * (g * (double)x * x + 2.0 * y * v2);
        if (disc < 0) return null;
        double q = Math.Sqrt(disc);
        return ((float)Math.Atan2(v2 - q, g * (double)x), (float)Math.Atan2(v2 + q, g * (double)x));
    }

    /// <summary>
    /// C3 / C10: the times t in (0, MaxTime] at which a shell of speed s, fired from the origin under gravity, can meet a target at D moving at V
    /// and accelerating at A: |D + V t + (A - G) t^2 / 2| = s t, a quartic in t, found by a sign scan on <paramref name="cells"/> cells then 60
    /// bisections. Writes up to 4 roots into <paramref name="roots"/> in time order; returns how many. The first is the flat (flak) shot, the last
    /// the lob (catapult). A turning flyer needs A (headless 2026-12-04: a straight lead burst 6.8 m off a flier on a 25 m circle; C10: the
    /// acceleration lead's median miss on circles is 0.2 of the straight lead's and never worse).
    /// </summary>
    public static int LeadRoots(Vector3 d, Vector3 v, float s, Span<float> roots, int cells = 600, Vector3 acc = default)
    {
        if (!Ok(d) || !Ok(v) || !Ok(acc) || !Ok(s) || s <= 0 || roots.Length == 0) return 0;
        cells = Math.Clamp(cells, 8, 4000);
        var g = Gravity - acc;
        int n = 0;
        double a = 1e-6, fa = Lead(d, v, g, s, a);
        for (int i = 1; i <= cells && n < roots.Length; i++)
        {
            double b = MaxTime * (double)i / cells, fb = Lead(d, v, g, s, b);
            if (fa > 0 != fb > 0)
            {
                double lo = a, hi = b, flo = fa;
                for (int k = 0; k < 60; k++)
                {
                    double m = 0.5 * (lo + hi), fm = Lead(d, v, g, s, m);
                    if (fm > 0 == flo > 0) (lo, flo) = (m, fm);
                    else hi = m;
                }
                roots[n++] = (float)(0.5 * (lo + hi));
            }
            (a, fa) = (b, fb);
        }
        return n;
    }

    /// <summary>|D + V t - g t^2 / 2|^2 - s^2 t^2 in double precision (C3's quartic; g = gravity minus the target's acceleration).</summary>
    static double Lead(Vector3 d, Vector3 v, Vector3 g, float s, double t)
    {
        double half = 0.5 * t * t;
        double x = d.X + v.X * t - g.X * half, y = d.Y + v.Y * t - g.Y * half, z = d.Z + v.Z * t - g.Z * half;
        return x * x + y * y + z * z - (double)s * s * t * t;
    }

    /// <summary>The launch velocity that meets the target at time t (C3 / C10): (D + V t + (A - G) t^2 / 2) / t.</summary>
    public static Vector3 LaunchFor(Vector3 d, Vector3 v, float t, Vector3 acc = default) => (d + v * t + (acc - Gravity) * (0.5f * t * t)) / t;

    /// <summary>A shell's place t seconds after leaving p0 at velocity u (exact, no integration error).</summary>
    public static Vector3 ShellAt(Vector3 p0, Vector3 u, float t) => p0 + u * t + Gravity * (0.5f * t * t);

    /// <summary>
    /// C4: the closest distance of r0 + d u for u in [0, 1] (r0 the relative position at a step's start, d the relative travel over the step),
    /// and that u. A proximity fuse fires inside a step when this is under its radius, even if the step jumps past the target.
    /// </summary>
    public static (float Miss, float U) Closest(Vector3 r0, Vector3 d)
    {
        float dd = Vector3.Dot(d, d);
        float u = dd > 0 && float.IsFinite(dd) ? Math.Clamp(-Vector3.Dot(r0, d) / dd, 0f, 1f) : 0f;
        if (!float.IsFinite(u)) u = 0f;
        return ((r0 + d * u).Length(), u);
    }

    /// <summary>
    /// C5: the line of sight's turn rate (rad/s, a vector: Omega = r x vr / |r|^2) and the closing speed (Vc = -(r . vr) / |r|), r = target - missile,
    /// vr = target velocity - missile velocity. Zero on a degenerate r.
    /// </summary>
    public static (Vector3 Omega, float Closing) LineOfSight(Vector3 r, Vector3 vr)
    {
        float rr = Vector3.Dot(r, r);
        if (!(rr > 1e-6f) || !float.IsFinite(rr)) return (Vector3.Zero, 0f);
        return (Vector3.Cross(r, vr) / rr, -Vector3.Dot(r, vr) / MathF.Sqrt(rr));
    }

    /// <summary>Rodrigues: <paramref name="v"/> turned by |rate| dt radians about rate's axis; its length is kept.</summary>
    public static Vector3 Rotate(Vector3 v, Vector3 rate, float dt)
    {
        float ang = rate.Length() * dt;
        if (!(ang > 0) || !float.IsFinite(ang)) return v;
        var k = Vector3.Normalize(rate);
        float c = MathF.Cos(ang), s = MathF.Sin(ang);
        return v * c + Vector3.Cross(k, v) * s + k * (Vector3.Dot(k, v) * (1 - c));
    }

    /// <summary>The angle between two directions, radians (0 for a zero vector).</summary>
    public static float Angle(Vector3 a, Vector3 b)
    {
        float la = a.Length(), lb = b.Length();
        if (!(la > 0) || !(lb > 0)) return 0f;
        return MathF.Acos(Math.Clamp(Vector3.Dot(a, b) / (la * lb), -1f, 1f));
    }

    /// <summary>C8: the chance a burst of radius R lands on a target when the aim error is a circular Gaussian of sigma: 1 - exp(-R^2 / (2 sigma^2)).</summary>
    public static float BurstChance(float radius, float sigma)
    {
        if (!(radius > 0)) return 0f;
        if (!(sigma > 0)) return 1f;
        return Math.Clamp(1f - MathF.Exp(-radius * radius / (2f * sigma * sigma)), 0f, 1f);
    }

    /// <summary>C9: a blast's share at distance d: 1 at the centre, <paramref name="edge"/> at the radius, 0 past it (Meitou's own explosion uses 0.35).</summary>
    public static float Falloff(float d, float radius, float edge = 0.35f)
    {
        if (!(radius > 0) || !(d <= radius) || !float.IsFinite(d)) return 0f;
        // fuzz find 2026-12-04: Math.Clamp passes NaN through (a NaN edge gave a NaN share); a bad edge is Meitou's own 0.35
        float e = float.IsFinite(edge) ? Math.Clamp(edge, 0f, 1f) : 0.35f;
        return Math.Clamp(1f - (1f - e) * Math.Max(d, 0f) / radius, 0f, 1f);
    }
}
