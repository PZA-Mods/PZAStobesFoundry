// Stobe's Foundry by PZA: Enclosed Mountain Rail Tunnel Renderer (Meitou 0.39.0+).
// Author: PZA. Licence: GPLv3 or later.
// Strictly display-side (host frame thread): ZERO World.StateHash or simulation impact.
// Applies the 3-layer excavation pattern:
//   1. Simulation terrain trench (pza.aircombat/railtunnel_*) stays walkable for trains & squads.
//   2. Rendered mountain overhead stays intact via a filtered TerrainEditLayer (excluding railtunnel_*).
//   3. Portal mouths punch cleanly through the mountain skin via Meitou's InteriorVolume mask.
using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Data.World;
using Meitou.Game.Rendering.Objects;
using Meitou.Game.Rendering.Terrain;
using Meitou.Modding;

namespace PZA.AirCombat.Meitou;

public static class RailTunnelView
{
    static readonly TerrainEditLayer SurfaceLayer = new();
    static readonly FieldInfo? EditsField = AccessTools.Field(typeof(TerrainHeightmap), "<Edits>k__BackingField");
    static readonly FieldInfo? StreamerMapField = AccessTools.Field(typeof(TerrainStreamer), "_map");
    static readonly FieldInfo? TerrainHostField = AccessTools.Field(typeof(ModTerrain), "_host");

    static ModContext? _ctx;
    static volatile InteriorVolume[] _masks = [];
    static volatile bool _hasTunnels;
    static long _lastSig;
    static TerrainPatches? _seenPatches;
    static GroundMaps? _seenMaps;

    public static void Install(ModContext context)
    {
        _ctx = context;
        try
        {
            var follow = AccessTools.Method(typeof(TerrainStreamer), "FollowPatches");
            var masks = AccessTools.Method(typeof(WorldObjectRenderer), "InteriorMasks");
            if (follow is not null)
                context.Harmony.Patch(follow, prefix: new HarmonyMethod(typeof(RailTunnelView), nameof(SwapSurfaceLayer)));
            if (masks is not null)
                context.Harmony.Patch(masks, postfix: new HarmonyMethod(typeof(RailTunnelView), nameof(AddPortalMasks)));
            Log.Line("raillines: enclosed mountain tunnel view hooks active (Meitou 0.39.0)");
        }
        catch (Exception e)
        {
            Log.Line($"raillines: tunnel surface hook skipped ({e.Message})");
        }
    }

    public static void Sync(RailSegView[] segs)
    {
        long sig = 17;
        int tunnelCount = 0;
        for (int i = 0; i < segs.Length; i++)
        {
            if (!segs[i].InTunnel) continue;
            tunnelCount++;
            sig = sig * 31 + segs[i].Id * 7 + segs[i].Portal;
        }
        if (sig == _lastSig) return;
        _lastSig = sig;
        _hasTunnels = tunnelCount > 0;

        if (tunnelCount == 0)
        {
            _masks = [];
            return;
        }

        var list = new List<InteriorVolume>(tunnelCount);
        for (int i = 0; i < segs.Length; i++)
        {
            var s = segs[i];
            if (!s.InTunnel || !AirMath.Ok(s.Pos)) continue;
            var rot = Quaternion.CreateFromAxisAngle(Vector3.UnitY, s.Yaw) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, s.Pitch);
            var o = new Vector2(s.Pos.X, s.Pos.Z);
            const float a = 42f;
            list.Add(new InteriorVolume($"pza.rail/tunnel_{s.Id}",
                [o + new Vector2(-a, -a), o + new Vector2(a, -a), o + new Vector2(a, a), o + new Vector2(-a, a)],
                s.Pos.Y - 10f, s.Pos.Y + 64f)
            {
                MaskMeshes = ["pza_tunnel_arch.mesh"],
                Node = Matrix4x4.CreateFromQuaternion(rot) * Matrix4x4.CreateTranslation(s.Pos),
            });
        }
        _masks = [.. list];
    }

    static void SwapSurfaceLayer(TerrainStreamer __instance)
    {
        if (!_hasTunnels || _ctx is null || EditsField is null || StreamerMapField is null) return;
        try
        {
            if (StreamerMapField.GetValue(__instance) is not TerrainHeightmap map) return;
            var host = TerrainHostField?.GetValue(_ctx.Terrain);
            var gameLayer = host?.GetType().GetProperty("Edits", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(host) as TerrainEditLayer;
            if (gameLayer is not null && (!ReferenceEquals(gameLayer.Current, _seenPatches) || !ReferenceEquals(gameLayer.Maps, _seenMaps)))
            {
                _seenPatches = gameLayer.Current;
                _seenMaps = gameLayer.Maps;
                var filtered = gameLayer.Current;
                foreach (var p in gameLayer.Current.All)
                {
                    if (p.Id.StartsWith(TerrainExcavation.RailTunnelPrefix, StringComparison.Ordinal))
                        filtered = filtered.Without(p.Id);
                }
                SurfaceLayer.Publish(filtered);
                SurfaceLayer.PublishMaps(gameLayer.Maps);
            }
            if (!ReferenceEquals(map.Edits, SurfaceLayer))
                EditsField.SetValue(map, SurfaceLayer);
        }
        catch { }
    }

    static void AddPortalMasks(Vector3 eye, float range, List<InteriorVolume> into)
    {
        var masks = _masks;
        if (masks.Length == 0) return;
        float maxDist = range + 1000f;
        for (int i = 0; i < masks.Length; i++)
        {
            var m = masks[i];
            if (Vector3.Distance(m.Node.Translation, eye) < maxDist)
                into.Add(m);
        }
    }
}
