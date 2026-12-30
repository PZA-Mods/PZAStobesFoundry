// Stobe's Foundry by PZA: runways in the game (2026-12-26). Author: PZA. Licence: GPLv3 or later.
// The ground is one TerrainPatch and the packed dirt one paint patch of the same name (Meitou keeps both in the save and takes them back exactly). Host frame.
using System.Numerics;
using System.Runtime.CompilerServices;
using Meitou.Data.World;
using Meitou.Modding;
using Meitou.Simulation;

namespace PZA.AirCombat.Meitou;

public sealed class Runways(ModContext context)
{
    public const string Post = "pza_runway_post.mesh", EndBoard = "pza_runway_end.mesh", Bar = "pza_runway_bar.mesh", BarNo = "pza_runway_bar_no.mesh";
    const float Spacing = WorldLayout.SampleSpacing, Dirt = WorldLayout.WorldSize / 8192f;

    /// <summary>The runways lying in the world.</summary>
    public IReadOnlyList<Runway> All { get; private set; } = [];

    int _look, _wait;
    Runway? _next;
    ModMesh[] _marks = [];

    // the last answer of the preview, kept while the pointer rests
    (float X, float Z, float Yaw, bool Long) _asked;
    (Runway Strip, RunwayFit Fit) _answer;
    long _askedAt, _blocksAt;
    Vector3 _blocksOf;
    List<Vector3> _blocks = [];

    public void Reset() => (All, _next, _marks, _look, _asked, _blocksAt) = ([], null, [], 0, default, 0);

    /// <summary>Every frame: what lies there, the markers, and a strip that waits for old craters to be filled in.</summary>
    public void Frame()
    {
        if (context.Terrain is not { } terrain) return;
        if (_look-- <= 0)
        {
            _look = 20;
            var now = Of(terrain.Ids);
            if (!now.SequenceEqual(All)) (All, _marks) = (now, Marks(now));
        }
        if (_marks.Length > 0) context.Meshes.Draw("runway", _marks);
        if (_next is { } r && (Craters(terrain, r).Count == 0 || --_wait <= 0)) { _next = null; Put(terrain, r); }
    }

    public static List<Runway> Of(IEnumerable<string> ids) => [.. ids.Select(Runway.Parse).Where(r => r is not null).Select(r => r!.Value)];

    /// <summary>The runways as the simulation sees them: the same names, in the world's own list.</summary>
    public static List<Runway> Of(World world) => world.Terrain.Any ? Of(world.Terrain.Patches.All.Where(p => p.Id.StartsWith("pza.aircombat/", StringComparison.Ordinal)).Select(p => p.Id)) : [];

    // ---------------------------------------------------------------- choosing the place

    /// <summary>The strip that would be laid here, and why not. Worked out at most ten times a second while it moves.</summary>
    public (Runway Strip, RunwayFit Fit) Ask(Vector3 at, float yaw, bool isLong, AirView view, WorldSnapshot? snapshot)
    {
        var ask = (at.X, at.Z, yaw, isLong);
        long now = Environment.TickCount64;
        if (ask == _asked && now - _askedAt < 1000 || now - _askedAt < 100 && isLong == _asked.Long) return _answer;
        (_asked, _askedAt) = (ask, now);
        return _answer = Work(at, yaw, isLong, view, snapshot, 0f, 36f);
    }

    (Runway, RunwayFit) Work(Vector3 at, float yaw, bool isLong, AirView view, WorldSnapshot? snapshot, float slack, float step)
    {
        try
        {
            if (Environment.TickCount64 - _blocksAt > 1000 || Vector3.DistanceSquared(at, _blocksOf) > 500f * 500f)
                (_blocks, _blocksAt, _blocksOf) = (Blocks(at, view, snapshot), Environment.TickCount64, at);
            var (strip, fit) = Runway.Lay((x, z) => context.Terrain.HeightAt(x, z), at.X, at.Z, yaw, isLong, _blocks, All, slack, step);
            return (strip, fit == RunwayFit.Fits && All.Count >= Runway.Most ? RunwayFit.Full : fit);
        }
        catch (Exception e) { Log.Exception("runway.ask", e); return (default, RunwayFit.NoGround); }
    }

    /// <summary>What must keep its ground near a place: buildings of the towns and the player, nests, guns, silos, mines, track (x, z, radius).</summary>
    List<Vector3> Blocks(Vector3 at, AirView view, WorldSnapshot? snapshot)
    {
        const float far = 4000f;
        var list = new List<Vector3>();
        void Add(Vector3 p, float r) { if (MathF.Abs(p.X - at.X) < far && MathF.Abs(p.Z - at.Z) < far) list.Add(new(p.X, p.Z, r)); }
        foreach (var site in context.Population?.Sites ?? [])
        {
            if (MathF.Abs(site.Position.X - at.X) > 24000f || MathF.Abs(site.Position.Z - at.Z) > 24000f) continue;
            foreach (var b in site.Buildings) Add(b.Position, b.Turret is not null ? 35f : 95f);
        }
        foreach (var b in snapshot?.Buildings ?? []) Add(b.Position, b.Parent is null ? 95f : 35f);
        foreach (var b in snapshot?.NestBuildings ?? []) Add(b.Position, 60f);
        foreach (var m in view.Mounts) if (!m.OnWall) Add(m.At, 40f);
        foreach (var s in view.Silos) Add(s.At, 60f);
        foreach (var c in view.Charges) if (!c.Carried) Add(c.At, 5f);
        foreach (var s in view.RailSegs) Add(s.Pos, 30f);
        foreach (var c in view.FractureChunks) Add(c.Position, 30f);
        return list;
    }

    // ---------------------------------------------------------------- laying and removing

    /// <summary>Lays it if it fits; the old craters under it go first.</summary>
    public RunwayFit Lay(Vector3 at, float yaw, bool isLong, AirView view, WorldSnapshot? snapshot)
    {
        _blocksAt = 0;
        var (strip, fit) = Work(at, yaw, isLong, view, snapshot, 10f, 18f);
        if (_next is not null) fit = RunwayFit.Full;
        if (fit != RunwayFit.Fits) { Counters.Add("runway.refused"); Log.Line($"runway: not at {AirSystem.V(at)}: {fit}"); return fit; }
        foreach (var id in Craters(context.Terrain, strip)) context.Terrain.Remove(id);
        (_next, _wait) = (strip, 120);
        return fit;
    }

    void Put(ModTerrain terrain, Runway r)
    {
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var patch = Ground(r, terrain.ReadSamples);
            if (!terrain.Set(patch)) return;
            Counters.Add("runway.laid");
            bool dirt = Paint(r);
            _look = 2;
            Log.Line($"runway: {(r.Long ? "long" : "short")}, middle {r.X:0},{r.Mid:0},{r.Z:0}, yaw {r.Yaw:0.00}, slope {r.Grade * 100:0.0}%, ground patch {patch.Columns} x {patch.Rows}, dirt {dirt}, {clock.Elapsed.TotalMilliseconds:0} ms to work out");
        }
        catch (Exception e) { Log.Exception("runway.lay", e); }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    bool Paint(Runway r)
    {
        try { return context.Maps.Set(Dust(r)); }
        catch (Exception e) { Log.Exception("runway.paint", e); return false; }   // the ground alone is a runway too
    }

    /// <summary>Takes one away: the old ground is back. False when something stands on it that would hang in the air.</summary>
    public bool Remove(Runway r, AirView view, WorldSnapshot? snapshot)
    {
        if (Blocks(new(r.X, 0, r.Z), view, snapshot).Any(b => r.Outside(b.X, b.Y) < Runway.Feather)) { Counters.Add("runway.kept"); return false; }
        foreach (var id in Craters(context.Terrain, r)) context.Terrain.Remove(id);   // they were dug into the strip
        context.Terrain.Remove(r.Id);
        try { context.Maps.Remove(MapKind.Paint, r.Id); }
        catch (Exception e) { Log.Exception("runway.unpaint", e); }
        Counters.Add("runway.removed");
        Log.Line($"runway: removed {r.Id}");
        _look = 2;
        return true;
    }

    /// <summary>The mod's craters that reach into the ground a strip changes.</summary>
    static List<string> Craters(ModTerrain terrain, Runway r)
    {
        var hit = new List<string>();
        foreach (var id in terrain.Ids)
            if (id.StartsWith(TerrainCarver.Prefix, StringComparison.Ordinal) && terrain.Find(id) is { } p && Touches(r, p)) hit.Add(id);
        return hit;
    }

    public static bool Touches(Runway r, GridPatch p)
    {
        float x = (p.Column0 + (p.Columns - 1) / 2f) * Spacing - WorldLayout.HalfWorldSize, z = (p.Row0 + (p.Rows - 1) / 2f) * Spacing - WorldLayout.HalfWorldSize;
        return r.Outside(x, z) < Runway.Feather + MathF.Max(p.Columns, p.Rows) * Spacing / 2f;
    }

    // ---------------------------------------------------------------- the two patches

    static (int Col, int Row, int Cols, int Rows) Window(Runway r, float cell, int size, float along, float across)
    {
        var w = r.Way;
        float ex = MathF.Abs(w.X) * along + MathF.Abs(w.Y) * across, ez = MathF.Abs(w.Y) * along + MathF.Abs(w.X) * across;
        int At(float v) => Math.Clamp((int)MathF.Floor((v + WorldLayout.HalfWorldSize) / cell), 0, size - 1);
        int c0 = At(r.X - ex), r0 = At(r.Z - ez), c1 = Math.Min(At(r.X + ex) + 1, size - 1), r1 = Math.Min(At(r.Z + ez) + 1, size - 1);
        return (c0, r0, c1 - c0 + 1, r1 - r0 + 1);
    }

    /// <summary>The strip's ground as the heightmap's samples; only what it changes is its own.</summary>
    public static TerrainPatch Ground(Runway r, Func<int, int, int, int, ushort[]> read)
    {
        var (col, row, cols, rows) = Window(r, Spacing, WorldLayout.HeightmapSize, r.Length / 2 + Runway.Overrun + Runway.Feather, r.Half + Runway.Feather);
        var raw = read(col, row, cols, rows);
        var own = new bool[raw.Length];
        for (int j = 0; j < rows; j++)
            for (int i = 0; i < cols; i++)
            {
                float x = (col + i) * Spacing - WorldLayout.HalfWorldSize, z = (row + j) * Spacing - WorldLayout.HalfWorldSize;
                if (r.Outside(x, z) >= Runway.Feather) continue;
                int k = j * cols + i;
                (raw[k], own[k]) = (WorldLayout.HeightToRaw(r.Height(x, z, WorldLayout.RawToHeight(raw[k]))), true);
            }
        return new TerrainPatch(r.Id, col, row, cols, rows, raw, own);
    }

    /// <summary>Packed dirt: the game's own road paint, which also keeps its plants and stones off, with worn, broken edges. A pixel is R | G &lt;&lt; 8 | B &lt;&lt; 16 | A &lt;&lt; 24:
    /// grass, grass, dirt, road.</summary>
    public static MapPatch Dust(Runway r)
    {
        var (col, row, cols, rows) = Window(r, Dirt, 8192, r.Length / 2 + 60f, r.Half + 40f);
        var px = new uint[cols * rows];
        var own = new bool[px.Length];
        for (int j = 0; j < rows; j++)
            for (int i = 0; i < cols; i++)
            {
                float x = (col + i + .5f) * Dirt - WorldLayout.HalfWorldSize, z = (row + j + .5f) * Dirt - WorldLayout.HalfWorldSize;
                var (a, c) = r.Local(x, z);
                uint h = (uint)(col + i) * 73856093u ^ (uint)(row + j) * 19349663u;
                h = (h ^ h >> 13) * 1274126177u;
                h ^= h >> 16;
                float rough = (h & 255) / 255f, inside = MathF.Min(r.Length / 2 + 40f - MathF.Abs(a), r.Half + 20f - MathF.Abs(c)) - rough * 45f;
                if (inside < 0f) continue;
                uint road = inside < 30f ? 110u + (h >> 8 & 63) : 215u + (h >> 8 & 31), dirt = inside < 30f ? 170u : 60u;
                int k = j * cols + i;
                (px[k], own[k]) = (dirt << 16 | road << 24, true);
            }
        return new MapPatch(MapKind.Paint, r.Id, col, row, cols, rows, px, own);
    }

    // ---------------------------------------------------------------- what is drawn

    static Matrix4x4 Stand(Runway r, float along, float across, float turn, float down) =>
        Matrix4x4.CreateRotationY(r.Yaw + turn) * Matrix4x4.CreateTranslation(r.Place(along, across) - new Vector3(0, down, 0));

    /// <summary>Scrap posts along both sides every 50 m, leaning a little, and a striped board at each corner.</summary>
    static ModMesh[] Marks(IReadOnlyList<Runway> all)
    {
        var made = new List<ModMesh>();
        foreach (var r in all)
            foreach (int side in new[] { -1, 1 })
            {
                float across = side * (r.Half + 14f);
                for (float a = -r.Length / 2 + 500f; a < r.Length / 2 - 250f; a += 500f)
                    made.Add(new ModMesh(Post, Matrix4x4.CreateRotationX(MathF.Sin(a * 1.7f + side) * .07f) * Matrix4x4.CreateRotationZ(MathF.Sin(a * 2.3f - side) * .07f) * Stand(r, a, across, side * .6f + a, 0)));
                foreach (int end in new[] { -1, 1 }) made.Add(new ModMesh(EndBoard, Stand(r, end * r.Length / 2, across, end > 0 ? 0 : MathF.PI, 0)));
            }
        return [.. made];
    }

    /// <summary>The strip that would be laid: dashes along its edges on the ground, green when it fits.</summary>
    public ModMesh[] Ghost(Runway r, bool fits)
    {
        var made = new List<ModMesh>();
        void Dash(float along, float across, bool cross)
        {
            var p = r.Place(along, across);
            float h = context.Terrain.HeightAt(p.X, p.Z);
            p.Y = (float.IsFinite(h) ? MathF.Max(h, p.Y) : p.Y) + 4f;
            made.Add(new ModMesh(fits ? Bar : BarNo, Matrix4x4.CreateScale(4f, 3f, 80f) * Matrix4x4.CreateRotationX(-MathF.Atan(cross ? 0 : r.Grade)) * Matrix4x4.CreateRotationY(r.Yaw + (cross ? MathF.PI / 2 : 0)) * Matrix4x4.CreateTranslation(p)));
        }
        try
        {
            for (float a = -r.Length / 2 + 62.5f; a < r.Length / 2; a += 125f) { Dash(a, -r.Half, false); Dash(a, r.Half, false); }
            for (float c = -r.Half + 60f; c <= r.Half - 59f; c += (2 * r.Half - 120f) / 2f) { Dash(-r.Length / 2, c, true); Dash(r.Length / 2, c, true); }
        }
        catch (Exception e) { Log.Exception("runway.ghost", e); }
        return [.. made];
    }

    /// <summary>Why it cannot lie there, for the player.</summary>
    public static string Why(RunwayFit f) => f switch
    {
        RunwayFit.Water => "No runway here: too close to the water", RunwayFit.Steep => "No runway here: too steep. Turn it along the slope's side",
        RunwayFit.Rough => "No runway here: too uneven. Move it or turn it", RunwayFit.Blocked => "No runway here: buildings, guns, mines or track in the way",
        RunwayFit.Overlap => "No runway here: too close to another runway", RunwayFit.Full => "No more runways: remove one first", RunwayFit.NoGround => "No runway here: no ground for it",
        _ => "",
    };
}
