// Stobe's Foundry by PZA: Staged Building Collapse (Slice A: aftermath, decals, smoldering smoke, persistent rubble;
// Slice B: progressive BepuPhysics 2.4.0 pre-fractured collapse; Slice C: optional ActiveRagdoll impulse interop).
// Author: PZA. Licence: GPLv3 or later.
// Strictly display-side only (host frame thread): ZERO World.StateHash or simulation impact.
using System.Numerics;
using Meitou.Modding;

namespace PZA.AirCombat.Meitou;

public sealed class BuildingCollapse : IDisposable
{
    public const int MaxSmolder = 6;        // 6 ruins * 2 effects = max 12 effects (well inside Meitou's 64-effect cap)
    public const int MaxDecals = 16;        // display-side collapse scorch footprints merged into CraterShader.Now
    public const int MaxRubbleSites = 6;    // max simultaneous collapse rubble piles
    public const float SmolderSeconds = 42f;
    public const float RubbleSeconds = 90f;

    sealed class Site
    {
        public int Id;
        public Vector3 At;
        public Vector3 BlastDir;
        public double Born;
        public float Seed;
        public Matrix4x4[] StaticRubble = [];
    }

    readonly List<Site> _sites = [];
    readonly List<(Vector3 At, double Now)> _recentBlasts = [];
    readonly BepuCollapseSim _bepu = new();
    double _lastDraw = double.NaN;
    int _nextId = 1;

    /// <summary>Records a recent blast position so a subsequent building collapse knows which side was struck.</summary>
    public void RecordBlast(Vector3 at, double now)
    {
        if (!AirMath.Ok(at)) return;
        _recentBlasts.RemoveAll(b => now - b.Now > 4.5);
        if (_recentBlasts.Count >= 16) _recentBlasts.RemoveAt(0);
        _recentBlasts.Add((at, now));
    }

    /// <summary>
    /// Triggers Slice A staged collapse aftermath at <paramref name="at"/> (fxKind 11 or Meitou 0.33.0 AddBuildingEventFeed Destroyed).
    /// Deduplicates nearby collapses within 28 u / 3 s so Foundry's fx 11 and the engine's BuildingLifecycleEventKind.Destroyed never double-fire.
    /// </summary>
    public bool OnCollapse(Vector3 at, long seq, double now, ModContext? context = null)
    {
        if (!AirMath.Ok(at)) return false;
        for (int i = _sites.Count - 1; i >= 0; i--)
        {
            if (now - _sites[i].Born <= 3.0 && Vector3.DistanceSquared(_sites[i].At, at) <= 28f * 28f)
                return false;
        }

        // Find the most recent nearby blast to establish strike direction (struck side caves in first!)
        Vector3 blastDir = Vector3.Zero;
        float bestD2 = 420f * 420f;
        for (int i = _recentBlasts.Count - 1; i >= 0; i--)
        {
            if (now - _recentBlasts[i].Now > 4.5) continue;
            var d = at - _recentBlasts[i].At;
            d.Y = 0f;
            float d2 = d.LengthSquared();
            if (d2 > 1f && d2 < bestD2)
            {
                bestD2 = d2;
                blastDir = Vector3.Normalize(d);
            }
        }
        if (blastDir.LengthSquared() < 0.1f) blastDir = Vector3.UnitZ;

        uint h = (uint)(seq * 2654435761L) ^ (uint)BitConverter.SingleToInt32Bits(at.X);
        float seed = Hash01(h) * 100f;

        // Stamp native Meitou 0.33.0 terrain scorch/soot decals into TerrainDecalStore (display-side only)
        if (context is not null)
        {
            var dir2 = new Vector2(blastDir.X, blastDir.Z);
            context.AddTerrainDecal(global::Meitou.Data.World.TerrainDecalType.Pool, at, dir2, 85f, 0xCC181512u, 240f);
            for (int d = 0; d < 3; d++)
            {
                uint hd = h ^ (uint)(d * 4099 + 73);
                float a = Hash01(hd) * MathF.Tau;
                float r = 24f + Hash01(hd ^ 0x517cc1b7u) * 34f;
                var dp = at + new Vector3(MathF.Cos(a) * r, 0f, MathF.Sin(a) * r);
                context.AddTerrainDecal(global::Meitou.Data.World.TerrainDecalType.Splash, dp, new Vector2(MathF.Cos(a), MathF.Sin(a)), 38f + Hash01(hd ^ 19u) * 26f, 0xB81E1A16u, 180f);
            }
            Counters.Add("collapse.decal");
        }

        // Build deterministic 12-piece persistent masonry rubble scatter around the ruin footprint
        var rubble = new Matrix4x4[12];
        for (int i = 0; i < rubble.Length; i++)
        {
            uint hi = h ^ (uint)(i * 7919 + 131);
            float ang = Hash01(hi) * MathF.Tau;
            float rad = 18f + Hash01(hi ^ 0x517cc1b7u) * 58f;
            float bias = 10f * Hash01(hi ^ 0x9e3779b9u);
            var pos = at + new Vector3(MathF.Cos(ang) * rad, 1.5f, MathF.Sin(ang) * rad) + blastDir * bias;
            float sx = 1.4f + Hash01(hi ^ 0x85ebca6bu) * 2.4f;
            float sy = 0.55f + Hash01(hi ^ 0xc2b2ae35u) * 0.95f;
            float sz = 1.2f + Hash01(hi ^ 0x27d4eb2fu) * 2.1f;
            var rot = Quaternion.CreateFromYawPitchRoll(Hash01(hi ^ 17u) * MathF.Tau, (Hash01(hi ^ 31u) - 0.5f) * 0.6f, (Hash01(hi ^ 53u) - 0.5f) * 0.6f);
            rubble[i] = Matrix4x4.CreateScale(sx, sy, sz) * Matrix4x4.CreateFromQuaternion(rot) * Matrix4x4.CreateTranslation(pos);
        }

        if (_sites.Count >= MaxDecals) _sites.RemoveAt(0);
        _sites.Add(new Site { Id = _nextId++, At = at, BlastDir = blastDir, Born = now, Seed = seed, StaticRubble = rubble });
        _bepu.Spawn(at, blastDir, seq, now);
        Counters.Add("collapse.slice_a");
        return true;
    }

    /// <summary>Appends display-side collapse scorch/rubble footprints to the simulation craters for CraterShader.</summary>
    public CraterView[] MergeCraters(CraterView[] simCraters, double now)
    {
        if (_sites.Count == 0) return simCraters;
        var list = new List<CraterView>(simCraters.Length + _sites.Count);
        list.AddRange(simCraters);
        foreach (var s in _sites)
            list.Add(new CraterView(s.At, 78f, (float)Math.Max(0.0, now - s.Born), s.Seed));
        return [.. list];
    }

    /// <summary>Renders Slice A aftermath (smoldering smoke/embers + static rubble) and steps Slice B BepuPhysics 2.4.0 chunks.</summary>
    public void Draw(ModContext context, double now, Action<Vector3, float, float, bool>? onHeavyImpact = null)
    {
        float dt = double.IsNaN(_lastDraw) ? 0.016f : (float)Math.Clamp(now - _lastDraw, 0.001, 0.05);
        _lastDraw = now;
        _bepu.StepAndDraw(context, dt, now, onHeavyImpact);
        for (int i = _sites.Count - 1; i >= 0; i--)
        {
            if (now - _sites[i].Born > RubbleSeconds) _sites.RemoveAt(i);
        }
        if (_sites.Count == 0) return;

        // Budget-capped smoldering smoke/ember columns on the newest MaxSmolder ruins
        int smoldering = 0;
        var meshes = new List<ModMesh>(MaxRubbleSites * 12);
        for (int i = _sites.Count - 1; i >= 0; i--)
        {
            var s = _sites[i];
            float age = (float)(now - s.Born);
            if (age < SmolderSeconds && smoldering < MaxSmolder)
            {
                smoldering++;
                float fade = Math.Clamp(1f - age / SmolderSeconds, 0.18f, 1f);
                var smkA = EffectAnchor.Tracked($"col.smk{s.Id}", s.At + new Vector3(0f, 12f, 0f)).Sized(2.2f * fade);
                if (AirSettings.Now.SharpBlasts) smkA = smkA.AtFullResolution();
                context.KeepEffect("kenshi_smoke1", smkA, 0.9f);
                if (age < SmolderSeconds * 0.65f)
                {
                    var embA = EffectAnchor.Tracked($"col.emb{s.Id}", s.At + new Vector3(0f, 4f, 0f)).Sized(1.3f * fade);
                    if (AirSettings.Now.SharpBlasts) embA = embA.AtFullResolution();
                    context.KeepEffect("kenshi_fire1_small", embA, 0.7f);
                }
            }
            if (_sites.Count - 1 - i < MaxRubbleSites)
            {
                for (int ri = 0; ri < s.StaticRubble.Length; ri++)
                {
                    string rmesh = (ri % 3) switch { 0 => "pza_rubble_wall.mesh", 1 => "pza_rubble_slab.mesh", _ => "pza_rubble_corner.mesh" };
                    meshes.Add(new ModMesh(rmesh, Matrix4x4.CreateScale(3.6f) * s.StaticRubble[ri]));
                }
            }
        }
        if (meshes.Count > 0)
            context.Meshes.Draw("collapse.rubble", meshes);
    }

    public void Clear()
    {
        _sites.Clear();
        _recentBlasts.Clear();
        _bepu.Dispose();
        _lastDraw = double.NaN;
    }

    public void Dispose() => Clear();

    static float Hash01(uint x)
    {
        x ^= x >> 16; x *= 0x7feb352du; x ^= x >> 15; x *= 0x846ca68bu; x ^= x >> 16;
        return (x & 0xFFFFFFu) / (float)0x1000000u;
    }
}
