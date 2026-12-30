// Stobe's Foundry by PZA: Physical Terrain Carving (Meitou 0.39.0+ TerrainPatch API).
// Author: PZA. Licence: GPLv3 or later.
// Uses Meitou's public save-persisted TerrainPatch / SetTerrainPatch / RemoveTerrainPatch API
// (zero Harmony patches!) to:
//   1. Carve real walkable 3D bomb & artillery craters (bowl + raised ejecta rim) into Kenshi's heightmap.
//   2. Grade real excavated mountain/hillside cuts beneath Wasteland Raillines tracks.
using System.Numerics;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Ground;

namespace PZA.AirCombat.Meitou;

public sealed class TerrainExcavation
{
    public const int MaxCraters = 48;
    const float LowestFloor = 112f; // water sits at 100; keep carved craters/cuts dry and walkable
    const string ModPrefix = "pza.aircombat/";

    /// <summary>Terrain sample reader wired from ModContext.Terrain.ReadSamples at startup (null in offline fuzz tests).</summary>
    public static Func<int, int, int, int, ushort[]>? ReadSamples { get; set; }

    readonly List<string> _craterIds = [];
    readonly List<string> _railCutIds = [];
    int _nextCrater;
    int _nextRailCut;

    /// <summary>Pure radial crater height delta (bowl for r &lt; 0.72*R, raised blast rim for 0.72*R..R).</summary>
    public static float CraterDelta(float r, float radius, float depth)
    {
        if (r >= radius || radius <= 1e-3f || depth <= 0f) return 0f;
        float bowl = radius * 0.72f;
        if (r < bowl)
        {
            float c = MathF.Cos((r / bowl) * (MathF.PI * 0.5f));
            return -depth * c * c;
        }
        float t = (r - bowl) / (radius - bowl);
        return depth * 0.16f * MathF.Sin(t * MathF.PI);
    }

    /// <summary>Carves a real walkable 3D crater bowl + rim into the heightmap at <paramref name="at"/>.</summary>
    public bool CarveCrater(World world, Vector3 at, float blastRadius, float damage)
    {
        var reader = ReadSamples;
        if (reader is null || !AirMath.Ok(at) || blastRadius < 35f || damage < 25f) return false;

        float radius = Math.Clamp(blastRadius * 0.72f, 34f, 175f);
        // Keep max wall slope comfortably under 34 deg so squads and vehicles walk cleanly through craters
        float depth = Math.Clamp(radius * 0.26f * Math.Clamp(damage / 75f, 0.65f, 1.35f), 9f, 36f);

        var (c0d, r0d) = WorldLayout.ToSample(at.X - radius - 18f, at.Z - radius - 18f);
        var (c1d, r1d) = WorldLayout.ToSample(at.X + radius + 18f, at.Z + radius + 18f);
        int max = WorldLayout.HeightmapSize - 1;
        int col = Math.Clamp((int)Math.Floor(c0d), 0, max);
        int row = Math.Clamp((int)Math.Floor(r0d), 0, max);
        int cols = Math.Clamp((int)Math.Ceiling(c1d), 0, max) - col + 1;
        int rows = Math.Clamp((int)Math.Ceiling(r1d), 0, max) - row + 1;
        if (cols < 2 || rows < 2 || cols > 48 || rows > 48) return false;

        ushort[] ground;
        try { ground = reader(col, row, cols, rows); }
        catch { return false; }
        if (ground.Length != cols * rows) return false;

        var samples = (ushort[])ground.Clone();
        var changed = new bool[samples.Length];
        int touched = 0;

        for (int rz = 0; rz < rows; rz++)
        {
            for (int cx = 0; cx < cols; cx++)
            {
                var (wx, wz) = WorldLayout.FromSample(col + cx, row + rz);
                float dx = (float)wx - at.X;
                float dz = (float)wz - at.Z;
                float dist = MathF.Sqrt(dx * dx + dz * dz);
                if (dist >= radius) continue;

                float delta = CraterDelta(dist, radius, depth);
                if (MathF.Abs(delta) < 0.35f) continue;

                int idx = rz * cols + cx;
                float h0 = WorldLayout.RawToHeight(ground[idx]);
                if (h0 <= LowestFloor + 1f && delta < 0f) continue;
                float h1 = MathF.Max(LowestFloor, h0 + delta);
                ushort raw = WorldLayout.HeightToRaw(h1);
                if (raw != samples[idx])
                {
                    samples[idx] = raw;
                    changed[idx] = true;
                    touched++;
                }
            }
        }

        if (touched == 0) return false;

        string id = $"{ModPrefix}crater_{++_nextCrater}";
        if (_craterIds.Count >= MaxCraters)
        {
            string oldest = _craterIds[0];
            _craterIds.RemoveAt(0);
            world.Defer(new RemoveTerrainPatch(oldest) { Tick = world.Tick + 1 });
        }
        _craterIds.Add(id);

        var patch = new TerrainPatch(id, col, row, cols, rows, samples, changed);
        world.Defer(new SetTerrainPatch(patch) { Tick = world.Tick + 1 });
        Counters.Add("terrain.crater");
        return true;
    }

    public const string RailTunnelPrefix = ModPrefix + "railtunnel_";

    /// <summary>Grades a walkable excavated rail-bed cut along track segments where ridges rise above the rail line.</summary>
    public int CarveRailCut(World world, IReadOnlyList<(Vector3 A, Vector3 B, bool InTunnel)> segs)
    {
        var reader = ReadSamples;
        if (reader is null || segs.Count == 0) return 0;
        ClearRailCuts(world);

        const float flatHalfW = 32f;   // 3.2 m flat trackbed half-width
        const float bankHalfW = 68f;   // smooth sloped cut banks out to 6.8 m

        // Process in chunks of up to 8 segments per TerrainPatch (keeping tunnel vs open cuts in separate patches)
        int carved = 0;
        const int batch = 8;
        int start = 0;
        while (start < segs.Count)
        {
            bool isTunnel = segs[start].InTunnel;
            int end = start + 1;
            while (end < segs.Count && end - start < batch && segs[end].InTunnel == isTunnel)
                end++;

            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            for (int i = start; i < end; i++)
            {
                var (a, b, _) = segs[i];
                minX = MathF.Min(minX, MathF.Min(a.X, b.X) - bankHalfW);
                maxX = MathF.Max(maxX, MathF.Max(a.X, b.X) + bankHalfW);
                minZ = MathF.Min(minZ, MathF.Min(a.Z, b.Z) - bankHalfW);
                maxZ = MathF.Max(maxZ, MathF.Max(a.Z, b.Z) + bankHalfW);
            }

            var (c0d, r0d) = WorldLayout.ToSample(minX, minZ);
            var (c1d, r1d) = WorldLayout.ToSample(maxX, maxZ);
            int max = WorldLayout.HeightmapSize - 1;
            int col = Math.Clamp((int)Math.Floor(c0d), 0, max);
            int row = Math.Clamp((int)Math.Floor(r0d), 0, max);
            int cols = Math.Clamp((int)Math.Ceiling(c1d), 0, max) - col + 1;
            int rows = Math.Clamp((int)Math.Ceiling(r1d), 0, max) - row + 1;
            // the pieces before and after this stretch count too (a cut's bank reaches less than four pieces along): where two stretches' patches overlap both
            // must say the same, or the later one's shallow end fills the earlier one's bed (0.32.0: track that sank for a few metres at every joint)
            bool ring = segs.Count > 2 && Vector3.Distance(segs[0].A, segs[^1].B) < 1f;
            int from = ring ? start - 4 : Math.Max(0, start - 4), to = ring ? end + 4 : Math.Min(segs.Count, end + 4);
            start = end;
            if (cols < 2 || rows < 2 || cols > 96 || rows > 96) continue;

            ushort[] ground;
            try { ground = reader(col, row, cols, rows); }
            catch { continue; }
            if (ground.Length != cols * rows) continue;
            for (int i = 0; i < ground.Length; i++)
                if (Uncut(world, col + i % cols, row + i / cols) is { } was) ground[i] = was;

            var samples = (ushort[])ground.Clone();
            var changed = new bool[samples.Length];
            int touched = 0;

            for (int rz = 0; rz < rows; rz++)
            {
                for (int cx = 0; cx < cols; cx++)
                {
                    var (wx, wz) = WorldLayout.FromSample(col + cx, row + rz);
                    var p = new Vector2((float)wx, (float)wz);
                    float bestD = float.MaxValue;
                    float targetY = 0f;
                    for (int i = from; i < to; i++)
                    {
                        var (a, b, inTunnel) = segs[(i + segs.Count * 4) % segs.Count];
                        if (inTunnel != isTunnel) continue;
                        var a2 = new Vector2(a.X, a.Z);
                        var ab = new Vector2(b.X - a.X, b.Z - a.Z);
                        float len2 = ab.LengthSquared();
                        float t = len2 > 1e-3f ? Math.Clamp(Vector2.Dot(p - a2, ab) / len2, 0f, 1f) : 0f;
                        float d = Vector2.Distance(p, a2 + ab * t);
                        if (d < bestD)
                        {
                            bestD = d;
                            targetY = a.Y + (b.Y - a.Y) * t;
                        }
                    }

                    if (bestD >= bankHalfW) continue;
                    int idx = rz * cols + cx;
                    float h0 = WorldLayout.RawToHeight(ground[idx]);
                    float bedY = MathF.Max(LowestFloor, targetY - 3.5f);   // the track's bed stands clear of it: at -1.5 the ground's own relief hid the sleepers
                    if (h0 <= bedY) continue;

                    float blend = bestD <= flatHalfW ? 1f : 0.5f * (1f + MathF.Cos(((bestD - flatHalfW) / (bankHalfW - flatHalfW)) * MathF.PI));
                    float h1 = h0 + (bedY - h0) * blend;
                    ushort raw = WorldLayout.HeightToRaw(h1);
                    if (raw < samples[idx])
                    {
                        samples[idx] = raw;
                        changed[idx] = true;
                        touched++;
                        _uncut[(long)(row + rz) << 32 | (uint)(col + cx)] = (ground[idx], long.MaxValue);
                    }
                }
            }

            if (touched == 0) continue;
            string id = $"{(isTunnel ? RailTunnelPrefix : ModPrefix + "railcut_")}{++_nextRailCut}";
            _railCutIds.Add(id);
            world.Defer(new SetTerrainPatch(new TerrainPatch(id, col, row, cols, rows, samples, changed)) { Tick = world.Tick + 1 });
            carved++;
            Counters.Add(isTunnel ? "terrain.railtunnel" : "terrain.railcut");
        }
        return carved;
    }

    public void ClearRailCuts(World world)
    {
        foreach (string id in _railCutIds)
            world.Defer(new RemoveTerrainPatch(id) { Tick = world.Tick + 1 });
        _railCutIds.Clear();
        foreach (long at in _uncut.Keys.ToArray())   // the cuts are gone two ticks from now: until then the ground still reads as cut
            if (_uncut[at] is var (raw, until) && until == long.MaxValue) _uncut[at] = (raw, world.Tick + 2);
            else if (until < world.Tick) _uncut.Remove(at);
    }

    /// <summary>The ground under the railway's own cuts as it was before them. 0.32.0: the whole line is laid anew with every piece added; measured on the
    /// ground its last cuts had left, it found nothing to cut, the old cuts were taken away, and the earth closed over the track.</summary>
    readonly Dictionary<long, (ushort Raw, long Until)> _uncut = [];

    ushort? Uncut(World world, int col, int row) => _uncut.TryGetValue((long)row << 32 | (uint)col, out var u) && u.Until >= world.Tick ? u.Raw : null;

    /// <summary>The height before the railway's cuts at a point they reach, or null where they do not.</summary>
    public float? Natural(World world, float x, float z)
    {
        if (_uncut.Count == 0 || ReadSamples is not { } read) return null;
        var (cd, rd) = WorldLayout.ToSample(x, z);
        int max = WorldLayout.HeightmapSize - 2, c = Math.Clamp((int)Math.Floor(cd), 0, max), r = Math.Clamp((int)Math.Floor(rd), 0, max);
        if (Uncut(world, c, r) is null && Uncut(world, c + 1, r) is null && Uncut(world, c, r + 1) is null && Uncut(world, c + 1, r + 1) is null) return null;
        try
        {
            var g = read(c, r, 2, 2);
            float H(int i, int j) => WorldLayout.RawToHeight(Uncut(world, c + i, r + j) ?? g[j * 2 + i]);
            float u = (float)Math.Clamp(cd - c, 0, 1), v = (float)Math.Clamp(rd - r, 0, 1);
            return float.Lerp(float.Lerp(H(0, 0), H(1, 0), u), float.Lerp(H(0, 1), H(1, 1), u), v);
        }
        catch { return null; }
    }

    public void ClearAll(World world)
    {
        foreach (string id in _craterIds)
            world.Defer(new RemoveTerrainPatch(id) { Tick = world.Tick + 1 });
        _craterIds.Clear();
        ClearRailCuts(world);
    }
}
