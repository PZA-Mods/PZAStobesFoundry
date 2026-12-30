// Stobe's Foundry by PZA: real 3D physical crater carving into Kenshi's terrain heightmap via Meitou ModTerrain (API v5+).
// Author: PZA. Licence: GPLv3 or later.
// Carves depressed blast bowls + raised ejecta rims into the real heightmap (updating terrain mesh, navmesh, physics & foliage, saved in saves).
using System.Numerics;
using Meitou.Data.World;
using Meitou.Modding;

namespace PZA.AirCombat.Meitou;

public sealed class TerrainCarver
{
    /// <summary>Maximum simultaneous terrain crater patches kept by Foundry (oldest rotates out cleanly).</summary>
    public const int MaxCarved = 24;
    /// <summary>Its patches' names begin so: only these rotate out, never a railway cut or a runway.</summary>
    public const string Prefix = "crater_";
    /// <summary>Minimum crater radius (u) worth carving into the 18 u heightmap grid (howitzer/rocket/IED/MIRV/orbital).</summary>
    public const float MinRadius = 36f;

    readonly HashSet<ulong> _seen = [];
    int _nextId;

    static ulong KeyOf(CraterView c)
    {
        uint x = (uint)Math.Round(c.At.X);
        uint z = (uint)Math.Round(c.At.Z);
        uint s = (uint)BitConverter.SingleToInt32Bits(c.Seed);
        return ((ulong)x << 32) ^ ((ulong)z << 16) ^ s;
    }

    /// <summary>Pure crater height delta (world units): depressed bowl (0..0.78) + raised ejecta lip (0.78..1.15), 0 outside.</summary>
    public static float ProfileDelta(float rNorm, float depth, float rimHeight)
    {
        if (rNorm < 0f || rNorm >= 1.15f) return 0f;
        if (rNorm < 0.78f)
        {
            float t = rNorm / 0.78f;
            float bowl = 1f - t * t;
            return -depth * MathF.Pow(MathF.Max(0f, bowl), 1.25f);
        }
        float u = (rNorm - 0.78f) / 0.37f;
        float lip = MathF.Sin(Math.Clamp(u, 0f, 1f) * MathF.PI);
        return rimHeight * MathF.Pow(MathF.Max(0f, lip), 1.4f);
    }

    /// <summary>Carves any newly created impact craters from the current snapshot into the real 3D terrain heightmap.</summary>
    public void Sync(ModContext context, CraterView[] craters, ReadOnlySpan<Vector4> extraProtectors = default)
    {
        if (craters.Length == 0 || !AirSettings.Now.Craters) return;
        var terrain = context.Terrain;
        if (terrain is null) return;

        foreach (var c in craters)
        {
            if (c.Radius < MinRadius || !AirMath.Ok(c.At)) continue;
            ulong key = KeyOf(c);
            if (!_seen.Add(key)) continue;
            // Skip craters older than 2.5 s (e.g. restored from save — their TerrainPatches are already saved by Meitou!)
            if (c.Age > 2.5f) continue;

            try
            {
                CarveOne(context, terrain, c, extraProtectors);
            }
            catch (Exception e)
            {
                Log.Exception("terrain.carve", e);
            }
        }
    }

    static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = Math.Clamp((x - edge0) / MathF.Max(1e-3f, edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>
    /// Collects nearby buildings, walls, turrets, and static placements whose fixed world Y would float if
    /// terrain were carved out underneath them. Each entry is (X, Z, InnerFlatRadius, OuterFeatherRadius).
    /// </summary>
    static List<Vector4> CollectProtectors(ModContext context, Vector3 at, float outer, ReadOnlySpan<Vector4> extra)
    {
        var list = new List<Vector4>();
        float searchR = outer + 220f;
        float searchR2 = searchR * searchR;

        if (context.Population is { } pop)
        {
            foreach (var site in pop.Sites)
            {
                float sdx = site.Position.X - at.X;
                float sdz = site.Position.Z - at.Z;
                if (sdx * sdx + sdz * sdz > 20000f * 20000f) continue;
                foreach (var b in site.Buildings)
                {
                    float dx = b.Position.X - at.X;
                    float dz = b.Position.Z - at.Z;
                    if (dx * dx + dz * dz > searchR2) continue;
                    bool small = b.Turret is not null;
                    list.Add(new Vector4(b.Position.X, b.Position.Z, small ? 35f : 95f, small ? 75f : 165f));
                }
            }
        }

        for (int i = 0; i < extra.Length; i++)
        {
            var e = extra[i];
            float dx = e.X - at.X;
            float dz = e.Y - at.Z;
            if (dx * dx + dz * dz <= searchR2)
                list.Add(e);
        }
        return list;
    }

    void CarveOne(ModContext context, ModTerrain terrain, CraterView c, ReadOnlySpan<Vector4> extraProtectors)
    {
        float outer = c.Radius * 1.18f;
        var protectors = CollectProtectors(context, c.At, outer, extraProtectors);
        float cx = (c.At.X + WorldLayout.HalfWorldSize) / WorldLayout.SampleSpacing;
        float cz = (c.At.Z + WorldLayout.HalfWorldSize) / WorldLayout.SampleSpacing;
        float sr = outer / WorldLayout.SampleSpacing;

        int col0 = Math.Clamp((int)MathF.Floor(cx - sr) - 1, 0, WorldLayout.HeightmapSize - 1);
        int row0 = Math.Clamp((int)MathF.Floor(cz - sr) - 1, 0, WorldLayout.HeightmapSize - 1);
        int col1 = Math.Clamp((int)MathF.Ceiling(cx + sr) + 1, 0, WorldLayout.HeightmapSize - 1);
        int row1 = Math.Clamp((int)MathF.Ceiling(cz + sr) + 1, 0, WorldLayout.HeightmapSize - 1);
        int cols = col1 - col0 + 1;
        int rows = row1 - row0 + 1;
        if (cols < 2 || rows < 2 || cols > ModTerrain.MaxSide || rows > ModTerrain.MaxSide) return;

        var raw = terrain.ReadSamples(col0, row0, cols, rows);
        var owned = new bool[cols * rows];
        float depth = Math.Clamp(c.Radius * 0.16f, 6f, 42f);
        float rim = depth * 0.28f;
        bool any = false;

        for (int j = 0; j < rows; j++)
        {
            float wz = (row0 + j) * WorldLayout.SampleSpacing - WorldLayout.HalfWorldSize;
            float dz = wz - c.At.Z;
            for (int i = 0; i < cols; i++)
            {
                float wx = (col0 + i) * WorldLayout.SampleSpacing - WorldLayout.HalfWorldSize;
                float dx = wx - c.At.X;
                float dist = MathF.Sqrt(dx * dx + dz * dz);
                float ang = MathF.Atan2(dz, dx);
                float jag = 0.92f + 0.08f * MathF.Sin(ang * 5f + c.Seed * 1.7f) + 0.05f * MathF.Cos(ang * 9f - c.Seed * 2.3f);
                float rNorm = dist / MathF.Max(1f, c.Radius * jag);
                if (rNorm >= 1.15f) continue;

                float protectMask = 1f;
                for (int p = 0; p < protectors.Count; p++)
                {
                    var pr = protectors[p];
                    float pdx = wx - pr.X;
                    float pdz = wz - pr.Y;
                    float pd = MathF.Sqrt(pdx * pdx + pdz * pdz);
                    if (pd < pr.W)
                    {
                        protectMask = MathF.Min(protectMask, SmoothStep(pr.Z, pr.W, pd));
                        if (protectMask <= 0.001f) break;
                    }
                }
                if (protectMask <= 0.001f) continue;

                int idx = j * cols + i;
                float baseH = WorldLayout.RawToHeight(raw[idx]);
                float delta = ProfileDelta(rNorm, depth, rim) * protectMask;
                if (MathF.Abs(delta) < 0.05f) continue;
                raw[idx] = WorldLayout.HeightToRaw(baseH + delta);
                owned[idx] = true;
                any = true;
            }
        }
        if (!any) return;

        // Keep total mod patches bounded cleanly within MaxCarved
        var ids = terrain.Ids.Where(i => i.StartsWith(Prefix, StringComparison.Ordinal)).ToArray();
        if (ids.Length >= MaxCarved)
        {
            for (int k = 0; k <= ids.Length - MaxCarved; k++)
                terrain.Remove(ids[k]);
        }

        string id = $"{Prefix}{++_nextId}_{(int)(c.Seed * 100f)}";
        if (terrain.Set(new TerrainPatch(id, col0, row0, cols, rows, raw, owned)))
            Counters.Add("terrain.crater_carved");
    }

    public void Reset() => _seen.Clear();
}
