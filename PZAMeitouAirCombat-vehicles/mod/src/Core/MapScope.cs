// Stobe's Foundry by PZA: the cockpit's map scope, the pure rules (2026-12-28). Author: PZA. Licence: GPLv3 or later.
// User: "I want to know if Pizzy's 3D Map thing can be wired into the cockpit view on some of our more advanced aircraft?", then for a trial in the SF51: "ok just for poc".
// A round scope, heading up, over our own relief map (drawn from the ground's heights, a few rows a frame) or over TimeLight Map's live picture (ScopeLink).
// Places are the world's (u; 10 u = 1 m): north is -Z, east +X. A heading's forward is (sin yaw, cos yaw) in (X, Z), as the aircraft's.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

public enum MarkOf : byte { Friend = 1, Foe = 2, Missile = 3, Behemoth = 4, Ship = 5 }

/// <summary>A mark on the scope: right and ahead of the middle in scope radii, what it is, and where it points (rad, 0 ahead, to the right positive).</summary>
public readonly record struct ScopeMark(float Right, float Ahead, MarkOf Kind, float Points);

public static class MapScope
{
    /// <summary>What the scope's radius shows (u): 500 m, 1 km, 2 km. The widest keeps TimeLight Map's request (5 km at most) legal.</summary>
    public static readonly float[] Ranges = [5000f, 10000f, 20000f];
    /// <summary>Heights over the ground (m) to change the range at, and how far under one of them it changes back.</summary>
    static readonly float[] Steps = [150f, 600f];
    const float Back = 0.8f;
    public const int Marks = 16;
    /// <summary>The asked picture's half width over the scope's radius: room for the craft's way between two pictures.</summary>
    public const float LiveMargin = 1.15f;
    public const float LiveMost = 50000f;

    /// <summary>The range (an index) for a height over the ground in m.</summary>
    public static int Range(int now, float above)
    {
        now = Math.Clamp(now, 0, Ranges.Length - 1);
        if (!float.IsFinite(above)) return now;
        while (now < Steps.Length && above > Steps[now]) now++;
        while (now > 0 && above < Steps[now - 1] * Back) now--;
        return now;
    }

    /// <summary>The heading's forward on the ground (X, Z); straight up or down, <paramref name="before"/>.</summary>
    public static Vector2 Forward(Vector3 nose, Vector2 before)
    {
        var f = new Vector2(nose.X, nose.Z);
        return float.IsFinite(f.X + f.Y) && f.LengthSquared() > 1e-4f ? Vector2.Normalize(f) : before.LengthSquared() > 0.5f ? before : Vector2.UnitY;
    }

    /// <summary>The pilot's right on the ground.</summary>
    public static Vector2 RightOf(Vector2 forward) => new(-forward.Y, forward.X);

    /// <summary>A place on the scope, in radii: right and ahead.</summary>
    public static Vector2 On(Vector3 place, Vector3 craft, Vector2 forward, float range)
    {
        var d = new Vector2(place.X - craft.X, place.Z - craft.Z) / range;
        return new(Vector2.Dot(d, RightOf(forward)), Vector2.Dot(d, forward));
    }

    /// <summary>The mark of a thing, or none when it lies outside; <paramref name="pin"/>: then held at the rim.</summary>
    public static ScopeMark? Mark(Vector3 place, Vector3 way, MarkOf kind, Vector3 craft, Vector2 forward, float range, bool pin)
    {
        var at = On(place, craft, forward, range);
        if (!float.IsFinite(at.X + at.Y)) return null;
        const float rim = 0.86f;
        if (at.Length() is var far && far > rim)
        {
            if (!pin) return null;
            at *= rim / far;
        }
        var w = new Vector2(way.X, way.Z);
        float points = float.IsFinite(w.X + w.Y) && w.LengthSquared() > 1e-4f ? MathF.Atan2(Vector2.Dot(w, RightOf(forward)), Vector2.Dot(w, forward)) : 0f;
        return new(at.X, at.Y, kind, points);
    }

    /// <summary>The world square to ask a live picture of: least X, least Z, most X, most Z.</summary>
    public static Vector4 Ask(Vector3 craft, float range)
    {
        float half = MathF.Min(range * LiveMargin, LiveMost * 0.499f);
        return new(craft.X - half, craft.Z - half, craft.X + half, craft.Z + half);
    }

    /// <summary>For the shader: a picture of the square <paramref name="bounds"/>: the craft's place on it (0 to 1 from west, from north) and one scope radius on it.</summary>
    public static Vector4 Place(Vector4 bounds, Vector3 craft, float range)
    {
        var size = new Vector2(bounds.Z - bounds.X, bounds.W - bounds.Y);
        return size.X > 0 && size.Y > 0 ? new((craft.X - bounds.X) / size.X, (craft.Z - bounds.Y) / size.Y, range / size.X, range / size.Y) : default;
    }
}

/// <summary>Our own map: the ground's shape round the craft as pixels, west to east, north to south: light on the slopes (R), contour lines (G), water (B), known (A).
/// Made over several frames in the back while the last one shows. Host thread.</summary>
public sealed class ReliefMap
{
    public const int Side = 224;
    /// <summary>The map's width over the scope's radius, and how much of the width the craft may go before the next one is begun.</summary>
    public const float Wide = 3.5f, Away = 0.1f;
    /// <summary>Rows of heights a frame: whole in 16 frames. With Wide and Away: at 240 m/s and 30 frames a second the next map is there before the glass reaches this one's edge.</summary>
    public const int Rows = 14;
    public const float Sea = 100f;

    public sealed record Sheet(byte[] Pixels, Vector4 Bounds);
    /// <summary>The last whole map; null before the first.</summary>
    public Sheet? Now { get; private set; }

    readonly float[] _heights = new float[Side * Side];
    Vector2 _corner;
    float _width;
    int _row = -1;

    public void Clear() { Now = null; _row = -1; }

    /// <summary>One frame: begins a map when it is due and reads on. True: a new map is there.</summary>
    public bool Step(Vector3 craft, float range, Func<float, float, float> height)
    {
        if (!AirMath.Ok(craft) || !(range > 0)) return false;
        float width = range * Wide;
        if (_row < 0)
        {
            if (Now is { } n && MathF.Abs(n.Bounds.Z - n.Bounds.X - width) < width * 0.01f
                && MathF.Max(MathF.Abs((n.Bounds.X + n.Bounds.Z) / 2 - craft.X), MathF.Abs((n.Bounds.Y + n.Bounds.W) / 2 - craft.Z)) < width * Away) return false;
            (_corner, _width, _row) = (new(craft.X - width / 2, craft.Z - width / 2), width, 0);
        }
        float cell = _width / Side;
        for (int end = Math.Min(Side, _row + Rows); _row < end; _row++)
            for (int x = 0; x < Side; x++)
            {
                float h = height(_corner.X + (x + 0.5f) * cell, _corner.Y + (_row + 0.5f) * cell);
                _heights[_row * Side + x] = h;
            }
        if (_row < Side) return false;
        _row = -1;
        Now = new(Paint(_heights, Side, cell), new(_corner.X, _corner.Y, _corner.X + _width, _corner.Y + _width));
        return true;
    }

    /// <summary>The pixels of a field of heights (u, <paramref name="cell"/> apart).</summary>
    public static byte[] Paint(float[] h, int side, float cell)
    {
        var px = new byte[side * side * 4];
        float low = float.MaxValue, high = float.MinValue;
        foreach (float v in h) if (float.IsFinite(v)) (low, high) = (MathF.Min(low, MathF.Max(v, Sea)), MathF.Max(high, v));
        float step = MathF.Max(100f, (high - low) / 9f);   // contour lines 10 m apart at least
        for (int z = 0; z < side; z++)
            for (int x = 0; x < side; x++)
            {
                int i = z * side + x;
                float v = h[i];
                if (!float.IsFinite(v)) continue;   // unknown ground: all zero
                float east = h[z * side + Math.Min(x + 1, side - 1)], south = h[Math.Min(z + 1, side - 1) * side + x];
                if (!float.IsFinite(east)) east = v;
                if (!float.IsFinite(south)) south = v;
                bool wet = v < Sea;
                // the light comes from the north-west: ground that rises to the south-east is lit
                float slope = (east - v + south - v) / cell;
                float light = 0.5f + 0.5f * (slope * 2f / (1f + MathF.Abs(slope * 2f)));
                bool line = !wet && (MathF.Floor(v / step) != MathF.Floor(east / step) || MathF.Floor(v / step) != MathF.Floor(south / step));
                px[i * 4] = (byte)(wet ? 0 : Math.Clamp(light, 0f, 1f) * 255f);
                px[i * 4 + 1] = (byte)(line ? 255 : 0);
                px[i * 4 + 2] = (byte)(wet ? 255 : 0);
                px[i * 4 + 3] = 255;
            }
        return px;
    }
}
