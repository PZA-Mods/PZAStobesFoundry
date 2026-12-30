// Stobe's Foundry by PZA (Meitou). Author: PZA. Licence: GPLv3 or later.
// 0.32.0 (user 2026-12-25: "gotta make it so the train tracks snap together"): how a line of track runs through its nodes and where the next click
// joins it. Pure rules, no game types: the simulation lays the track with them and the preview under the pointer draws it with them, so what is shown
// is what gets built. The curve is a centripetal Catmull-Rom spline: it passes through every node, its direction never jumps, and between nodes that
// are unevenly far apart it neither loops nor doubles back.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>An end of an open line of track: the one laid last, or the one laid first.</summary>
public enum RailEnd : byte { None, Last, First }

/// <summary>What a click does: lays a node at <see cref="At"/> beyond <see cref="End"/>, closes the loop, only picks an end up, or nothing.</summary>
public enum RailClick : byte { Lay, Close, Pick, TooNear, Closed, Full }

public static class RailPath
{
    /// <summary>A click this near an end of the track means that end (u); two nodes are at least <see cref="Near"/> apart.</summary>
    public const float SnapReach = 60f, Near = 25f;

    /// <summary>What a click at <paramref name="p"/> does. <paramref name="held"/> is the end being built on (None: not chosen yet, the click chooses).</summary>
    public static (RailClick Does, RailEnd End) Click(IReadOnlyList<Vector3> nodes, bool loop, RailEnd held, Vector3 p, int most)
    {
        if (loop) return (RailClick.Closed, RailEnd.None);
        if (nodes.Count == 0) return (RailClick.Lay, RailEnd.Last);
        if (nodes.Count == 1) return Flat(nodes[0], p) < Near ? (RailClick.TooNear, RailEnd.Last) : (RailClick.Lay, RailEnd.Last);
        float last = Flat(nodes[^1], p), first = Flat(nodes[0], p);
        var near = last <= first ? RailEnd.Last : RailEnd.First;
        if (held == RailEnd.None) return MathF.Min(last, first) < SnapReach ? (RailClick.Pick, near) : (nodes.Count >= most ? RailClick.Full : RailClick.Lay, near);
        float own = held == RailEnd.Last ? last : first, other = held == RailEnd.Last ? first : last;
        if (nodes.Count >= 3 && other < SnapReach && other < own) return (RailClick.Close, held);
        if (own < Near) return (RailClick.TooNear, held);
        return (nodes.Count >= most ? RailClick.Full : RailClick.Lay, held);
    }

    static float Flat(Vector3 a, Vector3 b) => Vector2.Distance(new Vector2(a.X, a.Z), new Vector2(b.X, b.Z));

    /// <summary>The points along span <paramref name="i"/> (node i to node i + 1), both ends included, evenly <paramref name="step"/> apart or a little more or less.</summary>
    public static List<Vector3> Span(IReadOnlyList<Vector3> nodes, bool loop, int i, float step)
    {
        int n = nodes.Count;
        Vector3 b = nodes[i], c = nodes[(i + 1) % n];
        var a = i > 0 ? nodes[i - 1] : loop && n > 2 ? nodes[n - 1] : b + (b - c);
        var d = i + 2 < n ? nodes[i + 2] : loop && n > 2 ? nodes[(i + 2) % n] : c + (c - b);
        const int fine = 24;
        Span<Vector3> at = stackalloc Vector3[fine + 1];
        Span<float> run = stackalloc float[fine + 1];
        for (int k = 0; k <= fine; k++)
        {
            at[k] = Through(a, b, c, d, k / (float)fine);
            if (k > 0) run[k] = run[k - 1] + Vector3.Distance(at[k - 1], at[k]);
        }
        int parts = Math.Clamp((int)MathF.Round(run[fine] / MathF.Max(1f, step)), 1, 4096);
        var made = new List<Vector3>(parts + 1) { b };
        for (int k = 1, j = 1; k < parts; k++)
        {
            float want = run[fine] * k / parts;
            while (j < fine && run[j] < want) j++;
            made.Add(Vector3.Lerp(at[j - 1], at[j], (want - run[j - 1]) / MathF.Max(1e-4f, run[j] - run[j - 1])));
        }
        made.Add(c);
        return made;
    }

    /// <summary>The spline's point between <paramref name="b"/> (0) and <paramref name="c"/> (1).</summary>
    static Vector3 Through(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float u)
    {
        static float Knot(Vector3 p, Vector3 q) => MathF.Max(1e-2f, MathF.Sqrt(Vector3.Distance(p, q)));
        float t1 = Knot(a, b), t2 = t1 + Knot(b, c), t3 = t2 + Knot(c, d), t = t1 + (t2 - t1) * u;
        var ab = Vector3.Lerp(a, b, t / t1);
        var bc = Vector3.Lerp(b, c, (t - t1) / (t2 - t1));
        var cd = Vector3.Lerp(c, d, (t - t2) / (t3 - t2));
        return Vector3.Lerp(Vector3.Lerp(ab, bc, t / t2), Vector3.Lerp(bc, cd, (t - t1) / (t3 - t1)), (t - t1) / (t2 - t1));
    }

    /// <summary>The whole line's points in order (a loop's first point again at its end).</summary>
    public static List<Vector3> Line(IReadOnlyList<Vector3> nodes, bool loop, float step)
    {
        var made = new List<Vector3>();
        int spans = nodes.Count < 2 ? 0 : loop ? nodes.Count : nodes.Count - 1;
        for (int i = 0; i < spans; i++)
        {
            var span = Span(nodes, loop, i, step);
            made.AddRange(i == 0 ? span : span.Skip(1));
        }
        return made;
    }

    /// <summary>The way the line runs at each of its points: along its neighbours, so that two pieces that meet have one direction there.</summary>
    public static Vector3[] Ways(IReadOnlyList<Vector3> line, bool loop)
    {
        var made = new Vector3[line.Count];
        for (int i = 0; i < made.Length; i++)
        {
            var before = i > 0 ? line[i - 1] : loop && made.Length > 2 ? line[^2] : line[0];
            var after = i + 1 < made.Length ? line[i + 1] : loop && made.Length > 2 ? line[1] : line[^1];
            var way = after - before;
            made[i] = way.LengthSquared() > 1e-6f ? Vector3.Normalize(way) : Vector3.UnitZ;
        }
        return made;
    }

    /// <summary>
    /// A piece of track from <paramref name="a"/> to <paramref name="b"/>, laid as straight models each <paramref name="model"/> u long: one, or two that
    /// meet on the curve when it bends. Every model is stretched to end exactly where the next begins.
    /// </summary>
    public static int Lay(Vector3 a, Vector3 b, Vector3 wayA, Vector3 wayB, float model, Span<Matrix4x4> into)
    {
        float len = Vector3.Distance(a, b);
        if (Vector3.Dot(wayA, wayB) > 0.9998f) { into[0] = Between(a, b, model); return 1; }
        var mid = (a + b) * 0.5f + (wayA - wayB) * (len / 8f);
        (into[0], into[1]) = (Between(a, mid, model), Between(mid, b, model));
        return 2;
    }

    /// <summary>The place of a model that runs along Z, <paramref name="model"/> u long about its middle, so that it reaches from a to b, upright.</summary>
    public static Matrix4x4 Between(Vector3 a, Vector3 b, float model)
    {
        var d = b - a;
        float flat = MathF.Sqrt(d.X * d.X + d.Z * d.Z);
        return Matrix4x4.CreateScale(1f, 1f, d.Length() / model) * Matrix4x4.CreateRotationX(-MathF.Atan2(d.Y, MathF.Max(1e-3f, flat)))
            * Matrix4x4.CreateRotationY(MathF.Atan2(d.X, d.Z)) * Matrix4x4.CreateTranslation((a + b) * 0.5f);
    }

    public const int LoopNodes = 24;

    /// <summary>The ready-made loop: an oval about <paramref name="at"/>, turned by <paramref name="yaw"/> (its long way across the facing). Heights are the caller's.</summary>
    public static Vector3[] Oval(Vector3 at, float radius, float yaw)
    {
        var made = new Vector3[LoopNodes];
        var (s, c) = MathF.SinCos(float.IsFinite(yaw) ? yaw : 0f);
        for (int i = 0; i < made.Length; i++)
        {
            var (z, x) = MathF.SinCos(i * MathF.Tau / LoopNodes);
            (x, z) = (x * radius, z * radius * 0.72f);
            made[i] = new Vector3(at.X + x * c + z * s, at.Y, at.Z - x * s + z * c);
        }
        return made;
    }

    /// <summary>The bed's heights along a line over <paramref name="ground"/>: never more than <paramref name="up"/> above it, and bumps shorter than a few
    /// pieces smoothed out (where the bed is lower than the ground, the ground is cut).</summary>
    public static void Grade(List<Vector3> line, IReadOnlyList<float> ground, bool loop, float up = 3f)
    {
        int n = line.Count;
        if (n < 3) return;
        var y = new float[n];
        for (int pass = 0; pass < 3; pass++)
        {
            for (int i = 0; i < n; i++)
            {
                float before = i > 0 ? line[i - 1].Y : loop ? line[n - 2].Y : line[0].Y, after = i + 1 < n ? line[i + 1].Y : loop ? line[1].Y : line[n - 1].Y;
                y[i] = MathF.Min(ground[i] + up, line[i].Y * 0.5f + (before + after) * 0.25f);
            }
            for (int i = 0; i < n; i++) line[i] = line[i] with { Y = y[i] };
            if (loop) line[n - 1] = line[0];
        }
    }
}
