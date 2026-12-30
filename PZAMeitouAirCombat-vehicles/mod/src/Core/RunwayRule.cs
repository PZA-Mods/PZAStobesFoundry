// Stobe's Foundry by PZA: runways (2026-12-26). Author: PZA. Licence: GPLv3 or later.
// User 2026-12-26: "implement a runway to lay down via the menu that would flatten ground a bit". One even slope along the strip, level across, laid through the
// ground's own middle, with soft sides. The strip's whole record is its patch's name, so the save, the load and the removal are the game's own.
// Measured on the game's heightmap (1,450 dry places flat enough to walk on): with these limits a short one fits at 58% of them in some direction, a long one at 30%.
using System.Globalization;
using System.Numerics;

namespace PZA.AirCombat.Meitou;

public enum RunwayFit : byte { Fits, NoGround, Water, Steep, Rough, Blocked, Overlap, Full }

/// <summary>A runway: its middle (u), the way it runs (yaw), short or long, the height of its middle and its rise per u along the yaw. Made by Runway.Lay or Parse,
/// both rounded to what the name holds, so a strip and its name are the same thing.</summary>
public readonly record struct Runway(float X, float Z, float Yaw, bool Long, float Mid, float Grade)
{
    /// <summary>Lengths and half widths, u. Long: every craft lifts off within 400 m with easy handling and stops within 250 m (Flight.RunLength, StopLength), and 100 m more.
    /// Short: the propeller craft that are off within 270 m by their own power.</summary>
    public const float ShortLength = 3000f, LongLength = 5000f, ShortHalf = 120f, LongHalf = 150f;
    /// <summary>Even ground past each end, and how far round it the ground is blended into what was there (u).</summary>
    public const float Overrun = 100f, Feather = 200f;
    /// <summary>The steepest strip, the most it digs or fills (u), and the lowest ground (the water lies at 100).</summary>
    public const float MostGrade = 0.10f, MostMoved = 80f, Lowest = 108f;
    public const int Most = 8;
    public const string Prefix = "runway_";

    public float Length => Long ? LongLength : ShortLength;
    public float Half => Long ? LongHalf : ShortHalf;
    public Vector2 Way => new(MathF.Sin(Yaw), MathF.Cos(Yaw));
    /// <summary>How far from the middle anything of it reaches (u).</summary>
    public float Reach => MathF.Sqrt((Length / 2 + Overrun + Feather) * (Length / 2 + Overrun + Feather) + (Half + Feather) * (Half + Feather));

    /// <summary>A place as metres along (+: the way it runs) and across (+: right of it), in u.</summary>
    public (float Along, float Across) Local(float x, float z)
    {
        var w = Way;
        float dx = x - X, dz = z - Z;
        return (dx * w.X + dz * w.Y, dx * w.Y - dz * w.X);
    }

    public Vector3 Place(float along, float across)
    {
        var w = Way;
        return new(X + w.X * along + w.Y * across, Mid + Grade * along, Z + w.Y * along - w.X * across);
    }

    /// <summary>How far a place is from the even part (0: on it), u.</summary>
    public float Outside(float x, float z)
    {
        var (a, c) = Local(x, z);
        float da = MathF.Max(MathF.Abs(a) - Length / 2 - Overrun, 0), dc = MathF.Max(MathF.Abs(c) - Half, 0);
        return MathF.Sqrt(da * da + dc * dc);
    }

    /// <summary>The strip's share of the ground's height at <paramref name="outside"/> u from it: 1 on it, 0 from Feather on, smooth between.</summary>
    public static float Share(float outside)
    {
        float t = Math.Clamp(outside / Feather, 0f, 1f);
        return 1f - t * t * (3f - 2f * t);
    }

    /// <summary>The ground's height once it is laid.</summary>
    public float Height(float x, float z, float ground)
    {
        float s = Share(Outside(x, z));
        return s <= 0f ? ground : ground + (Mid + Grade * Local(x, z).Along - ground) * s;
    }

    // ---------------------------------------------------------------- its name

    public string Id => string.Create(CultureInfo.InvariantCulture, $"{Prefix}{(Long ? 1 : 0)}_{X:0}_{Z:0}_{MathF.Round(Yaw * 1e4f):0}_{MathF.Round(Mid * 10f):0}_{MathF.Round(Grade * 1e5f):0}");

    /// <summary>The strip a patch's name holds (with or without the mod's prefix), or null.</summary>
    public static Runway? Parse(string? id)
    {
        if (id is null) return null;
        int at = id.LastIndexOf('/') + 1;
        if (string.CompareOrdinal(id, at, Prefix, 0, Prefix.Length) != 0) return null;
        var p = id[(at + Prefix.Length)..].Split('_');
        Span<int> n = stackalloc int[6];
        if (p.Length != 6) return null;
        for (int i = 0; i < 6; i++) if (!int.TryParse(p[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n[i])) return null;
        if (n[0] is not (0 or 1) || Math.Abs((long)n[1]) > 150000 || Math.Abs((long)n[2]) > 150000 || Math.Abs((long)n[3]) > 32000 || n[4] is < 0 or > 98000 || Math.Abs((long)n[5]) > 20000) return null;
        return new(n[1], n[2], n[3] / 1e4f, n[0] == 1, n[4] / 10f, n[5] / 1e5f);
    }

    // ---------------------------------------------------------------- laying it

    /// <summary>The strip that suits the ground at a place, and whether it may be laid there. <paramref name="blocks"/>: what must keep its ground (x, z, radius).
    /// <paramref name="slack"/>: a little more digging allowed than the preview showed (it looks at fewer points).</summary>
    public static (Runway Strip, RunwayFit Fit) Lay(Func<float, float, float> ground, float x, float z, float yaw, bool isLong, IReadOnlyList<Vector3> blocks, IReadOnlyList<Runway> others,
        float slack = 0f, float step = 36f)
    {
        if (!float.IsFinite(x + z + yaw)) return (default, RunwayFit.NoGround);
        yaw = MathF.Round(MathF.IEEERemainder(yaw, 2 * MathF.PI) * 1e4f) / 1e4f;
        var r = new Runway(MathF.Round(x), MathF.Round(z), yaw, isLong, 0, 0);
        const float edge = 147000f;
        if (MathF.Abs(r.X) + r.Reach > edge || MathF.Abs(r.Z) + r.Reach > edge) return (r, RunwayFit.NoGround);
        // the even slope through the ground's middle (least squares)
        float end = r.Length / 2 + Overrun;
        int rows = Math.Max(2, (int)MathF.Ceiling(2 * end / step)), cols = Math.Max(2, (int)MathF.Ceiling(2 * r.Half / (2 * step)));
        double sum = 0, tilt = 0, len = 0;
        float low = float.PositiveInfinity;
        int n = 0;
        for (int i = 0; i <= rows; i++)
            for (int j = 0; j <= cols; j++)
            {
                float a = -end + 2 * end * i / rows;
                var p = r.Place(a, -r.Half + 2 * r.Half * j / cols);
                float h = ground(p.X, p.Z);
                if (!float.IsFinite(h)) return (r, RunwayFit.NoGround);
                (sum, tilt, len, n, low) = (sum + h, tilt + h * a, len + (double)a * a, n + 1, MathF.Min(low, h));
            }
        float grade = MathF.Round((float)(tilt / len) * 1e5f) / 1e5f;
        r = r with { Mid = MathF.Round((float)(sum / n) * 10f) / 10f, Grade = Math.Clamp(grade, -0.19f, 0.19f) };
        // what stands in the way says more to the player than the ground does
        foreach (var o in others)
            for (int i = 0; i <= 40; i++)
            {
                var p = r.Place(-end + 2 * end * i / 40, 0);
                if (o.Outside(p.X, p.Z) < r.Half + 2 * Feather) return (r, RunwayFit.Overlap);
            }
        foreach (var b in blocks) if (r.Outside(b.X, b.Y) < Feather + b.Z) return (r, RunwayFit.Blocked);
        if (low < Lowest) return (r, RunwayFit.Water);
        if (MathF.Abs(grade) > MostGrade) return (r, RunwayFit.Steep);
        return (r, r.Moves(ground, step) > MostMoved + slack ? RunwayFit.Rough : RunwayFit.Fits);
    }

    /// <summary>The most it digs or fills anywhere, its soft sides included (u).</summary>
    public float Moves(Func<float, float, float> ground, float step = 36f)
    {
        float along = Length / 2 + Overrun + 120f, across = Half + 120f, most = 0;
        int rows = (int)MathF.Ceiling(2 * along / step), cols = (int)MathF.Ceiling(2 * across / 60f);
        for (int i = 0; i <= rows; i++)
            for (int j = 0; j <= cols; j++)
            {
                var p = Place(-along + 2 * along * i / rows, -across + 2 * across * j / cols);
                float h = ground(p.X, p.Z);
                most = MathF.Max(most, float.IsFinite(h) ? MathF.Abs(Height(p.X, p.Z, h) - h) : float.PositiveInfinity);
            }
        return most;
    }

    // ---------------------------------------------------------------- using it

    /// <summary>Whether a place is on it, or at most <paramref name="near"/> u beside it.</summary>
    public bool Has(float x, float z, float near = 0f) => Outside(x, z) <= near;

    /// <summary>Where a craft put down by somebody standing at (<paramref name="x"/>, <paramref name="z"/>) starts: at the nearer end, looking down the strip, further on while
    /// another stands there.</summary>
    public (Vector3 At, float Yaw) Start(float x, float z, Func<Vector3, bool>? taken = null)
    {
        float side = Local(x, z).Along > 0 ? 1f : -1f, from = Length / 2 - 60f;
        var at = Place(side * from, 0);
        for (int i = 1; i <= 4 && taken?.Invoke(at) == true; i++) at = Place(side * (from - i * 250f), 0);
        return (at, side < 0 ? Yaw : MathF.IEEERemainder(Yaw + MathF.PI, 2 * MathF.PI));
    }

    /// <summary>The strip nearest to a place (by its edge) within <paramref name="most"/> u, or null.</summary>
    public static Runway? Nearest(IReadOnlyList<Runway> all, float x, float z, float most)
    {
        Runway? best = null;
        foreach (var r in all) if (r.Outside(x, z) is var d && d <= most) (best, most) = (r, d);
        return best;
    }
}
