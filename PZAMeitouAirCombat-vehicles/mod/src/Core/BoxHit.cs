// PZA's Air Combat for Meitou (PZA, GPLv3). Shots against another mod's vehicles: a vehicle is boxes in its own space (VehicleFramework's
// body box and BodyBoxes), turned by its rotation. Pure maths, no game types; brute-checked by tests/maths/brute_check.py V1 / V2.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>A box of a vehicle: centre and half size in the vehicle's space (units); Solid false for a rotor's sweep (proximity only, no direct hit).</summary>
public readonly record struct HitBox(Vector3 Centre, Vector3 Half, bool Solid);

public static class BoxHit
{
    /// <summary>A direction this short along one axis counts as parallel to that axis's faces.</summary>
    const float Parallel = 1e-9f;

    /// <summary>A point in the box's own space (rotation undone, centre at 0).</summary>
    static Vector3 Local(Vector3 p, Vector3 pos, Quaternion rot, in HitBox box) => Vector3.Transform(p - pos, Quaternion.Conjugate(rot)) - box.Centre;

    /// <summary>
    /// V1: the share of the segment <paramref name="a"/> to <paramref name="b"/> where it first enters <paramref name="box"/> (0 when it starts
    /// inside), or -1 when it never does. A slab test in the box's space; <paramref name="rot"/> is normalised here (a published quaternion may drift).
    /// </summary>
    public static float Segment(Vector3 a, Vector3 b, Vector3 pos, Quaternion rot, in HitBox box)
    {
        if (!Ok(a) || !Ok(b) || !Ok(pos) || !Ok(box.Centre) || !Ok(box.Half) || !(rot.LengthSquared() > 1e-12f) || !float.IsFinite(rot.LengthSquared())) return -1f;
        rot = Quaternion.Normalize(rot);
        var la = Local(a, pos, rot, box);
        var d = Local(b, pos, rot, box) - la;
        float t0 = 0f, t1 = 1f;
        for (int i = 0; i < 3; i++)
        {
            float o = la[i], di = d[i], h = MathF.Abs(box.Half[i]);
            if (MathF.Abs(di) < Parallel)
            {
                if (MathF.Abs(o) > h) return -1f;
                continue;
            }
            float u = (-h - o) / di, v = (h - o) / di;
            if (u > v) (u, v) = (v, u);
            t0 = MathF.Max(t0, u);
            t1 = MathF.Min(t1, v);
            if (t0 > t1) return -1f;
        }
        return t0;
    }

    /// <summary>V2: the distance from <paramref name="p"/> to <paramref name="box"/>'s surface, 0 inside; +inf for bad numbers.</summary>
    public static float Distance(Vector3 p, Vector3 pos, Quaternion rot, in HitBox box)
    {
        if (!Ok(p) || !Ok(pos) || !Ok(box.Centre) || !Ok(box.Half) || !(rot.LengthSquared() > 1e-12f) || !float.IsFinite(rot.LengthSquared())) return float.PositiveInfinity;
        var l = Local(p, pos, Quaternion.Normalize(rot), box);
        var o = Vector3.Max(Vector3.Abs(l) - Vector3.Abs(box.Half), Vector3.Zero);
        return o.Length();
    }

    /// <summary>The first solid box the segment enters: its share along the segment, or -1 when it enters none.</summary>
    public static float First(Vector3 a, Vector3 b, Vector3 pos, Quaternion rot, ReadOnlySpan<HitBox> boxes)
    {
        float best = -1f;
        foreach (var box in boxes)
        {
            if (!box.Solid) continue;
            float t = Segment(a, b, pos, rot, box);
            if (t >= 0 && (best < 0 || t < best)) best = t;
        }
        return best;
    }

    /// <summary>The distance to the nearest box, the rotor's sweep included (a burst by the blades hurts them).</summary>
    public static float Nearest(Vector3 p, Vector3 pos, Quaternion rot, ReadOnlySpan<HitBox> boxes)
    {
        float best = float.PositiveInfinity;
        foreach (var box in boxes) best = MathF.Min(best, Distance(p, pos, rot, box));
        return best;
    }

    static bool Ok(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
}
