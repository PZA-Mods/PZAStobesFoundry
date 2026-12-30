// Stobe's Foundry by PZA: procedural upper-body ADS aiming pitch for the Scrap Carbine (render-side only, unhashed).
// Author: PZA. Licence: GPLv3 or later.
// Patches CharacterRenderer.Repose (prefix, before scratch.Pose) so a character aiming down the sights with the Scrap Carbine
// smoothly pitches their spine, head, arms, and rifle across -65..+75 deg instead of staying locked to the flat crossbow clip.
// Yields immediately when Live.Bones is already populated (Meitou's ragdoll or ActiveRagdoll wins).
using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Numerics;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Meitou.Data.Characters;
using Meitou.Modding;
using Meitou.Simulation;

namespace PZA.AirCombat.Meitou;

public static class CarbineAimPose
{
    public const long KeyMask = 0x00FFFFFFFFFFFFFFL;

    readonly record struct PoseTarget(float Pitch, float Weight);

    sealed class TrackState
    {
        public float Pitch;
        public float Weight;
        public bool Active;
    }

    // Host thread only (UpdateFrame); replaced as an immutable snapshot for lock-free render-thread reads.
    static readonly Dictionary<long, TrackState> s_tracks = [];
    static volatile Dictionary<long, PoseTarget> s_published = [];

    static readonly ConditionalWeakTable<SkeletonRig, int[]> s_chainHandles = new();
    static readonly ConcurrentDictionary<long, BonePose> s_poseBuffers = new();

    static Type? s_characterRenderer, s_liveType, s_charStateType;
    static FieldInfo? s_rendererLayers, s_liveAsset, s_liveBones, s_liveKey, s_liveLayerStart, s_liveLayerCount;
    static FieldInfo? s_assetRig, s_assetShape;
    static Func<object, long>? s_keyOf;

    /// <summary>0.17.45: Meitou 0.46.0 dropped the frame's shared layer array; a private LayersOf(in Live) builds one character's layers in a per-thread list.</summary>
    delegate ReadOnlySpan<ActiveLayer> LayersOfFn(object renderer, object liveBoxed);
    static LayersOfFn? s_layersOf;
    static long s_exceptions;
    static bool s_leafLinkTried;

    /// <summary>Public Meitou 0.33.0 pose modifier hook replacing the old CharacterRenderer.ChooseReposes Harmony postfix.</summary>
    sealed class ReposeKeepAlive : IPoseModifier
    {
        public bool NeedsRepose(long characterKey) => IsActive(characterKey);
    }

    public static bool IsBound => s_characterRenderer is not null && s_liveType is not null && s_charStateType is not null
                                  && s_liveBones is not null && s_liveKey is not null && s_assetRig is not null
                                  && (s_layersOf is not null || HasLayerArray);

    /// <summary>Meitou up to 0.45: the layers are a slice of CharacterRenderer._layers.</summary>
    static bool HasLayerArray => s_rendererLayers is not null && s_liveLayerStart is not null && s_liveLayerCount is not null;

    /// <summary>True while procedural ADS aim pitch is writing an upright <c>Live.Bones</c> pose for this draw key (for LEAF / ActiveRagdollApi).</summary>
    public static bool IsActive(long drawKeyMasked) => s_published.ContainsKey(drawKeyMasked & KeyMask);
    /// <summary>The same for the ragdoll and cloth mods, with the pilots at their sticks (PilotPose).</summary>
    static bool Upright(long key) => IsActive(key) || PilotPose.Holds(key) || PistolPose.Holds(key);

    static void EnsureActiveRagdollLink()
    {
        if (s_leafLinkTried) return;
        s_leafLinkTried = true;
        try
        {
            var api = AccessTools.TypeByName("PZA.ActiveRagdoll.Meitou.ActiveRagdollApi");
            var reg = api?.GetMethod("RegisterUprightPose", BindingFlags.Public | BindingFlags.Static, null, [typeof(Func<long, bool>)], null);
            reg?.Invoke(null, [(Func<long, bool>)Upright]);
        }
        catch { }
    }

    /// <summary>Draw key without the world-epoch byte (matches CharacterFeed.DrawKey &amp; KeyMask).</summary>
    public static long DrawKeyOf(CharacterId id) => ((((long)id.Slot << 32) | (uint)id.Generation) + 1) & KeyMask;

    /// <summary>Host thread (once a frame in AirFrame.Frame): updates per-character ADS pitch and publishes lock-free targets.</summary>
    public static void UpdateFrame(float dt, CarbineView[] carbines, Vector3 cameraEye, Vector3 cameraTarget)
    {
        if (!IsBound) return;
        if (!s_leafLinkTried) EnsureActiveRagdollLink();
        float camPitch = CarbineAimPoseRules.PitchFromLook(cameraEye, cameraTarget);

        foreach (var st in s_tracks.Values) st.Active = false;

        if (carbines is not null)
        {
            for (int i = 0; i < carbines.Length; i++)
            {
                var c = carbines[i];
                if (!c.Held || !c.Ads || c.Pistols || c.Id.IsNone) continue;
                // Prefer WASD's exact 3D crosshair aim point (CarbineAim) from shooter shoulder height (+14 u);
                // StrategyCamera's CameraTarget is a ground-level orbit pivot and does not follow vertical ADS mouse pitch.
                float targetPitch = c.HasAim
                    ? CarbineAimPoseRules.PitchFromLook(c.ShooterPos + new Vector3(0f, 14f, 0f), c.AimPoint)
                    : camPitch;
                long key = DrawKeyOf(c.Id);
                if (!s_tracks.TryGetValue(key, out var st))
                {
                    s_tracks[key] = st = new TrackState { Pitch = targetPitch };
                    Log.Line($"carbine ADS: pitch={targetPitch * 57.2958f:0.0} deg (via {(c.HasAim ? "aim-point" : "camera")})");
                }
                st.Active = true;
                st.Pitch = CarbineAimPoseRules.SmoothPitch(st.Pitch, targetPitch, dt);
            }
        }

        if (s_tracks.Count == 0)
        {
            if (s_published.Count > 0) s_published = [];
            return;
        }

        Dictionary<long, PoseTarget>? next = null;
        List<long>? drop = null;
        foreach (var (k, st) in s_tracks)
        {
            if (!st.Active) st.Pitch = CarbineAimPoseRules.SmoothPitch(st.Pitch, 0f, dt);
            st.Weight = CarbineAimPoseRules.SmoothWeight(st.Weight, st.Active, dt);
            if (st.Weight <= 0.005f && !st.Active)
            {
                (drop ??= []).Add(k);
                continue;
            }
            (next ??= [])[k] = new PoseTarget(st.Pitch, st.Weight);
        }
        if (drop is not null)
            foreach (long k in drop) { s_tracks.Remove(k); s_poseBuffers.TryRemove(k, out _); }

        s_published = next ?? [];
    }

    /// <summary>Clears all active ADS pose states (new game / load).</summary>
    public static void Clear()
    {
        s_tracks.Clear();
        s_published = [];
        s_poseBuffers.Clear();
    }

    public static string Apply(ModContext context)
    {
        ResolveTypes();
        if (!IsBound)
            return "carbine ADS aim pose: not applied (missing CharacterRenderer members on this Meitou)";

        var repose = AccessTools.Method(s_characterRenderer!, "Repose", [s_liveType!.MakeByRefType(), s_charStateType!]);
        if (repose is null)
            return "carbine ADS aim pose: not applied (CharacterRenderer.Repose not found)";

        // ReposePrefix stays on Harmony because PoseModifierContext does not expose ActiveLayer[] / BodyShapeData
        // needed to sample pre-pitch animation rotations before state.Attach; ChooseReposes is now handled by IPoseModifier.NeedsRepose.
        context.Harmony.Patch(repose, prefix: new HarmonyMethod(typeof(CarbineAimPose), nameof(ReposePrefix)) { priority = Priority.High });
        context.AddPoseModifier(new ReposeKeepAlive());
        return "carbine ADS aim pose: patched CharacterRenderer.Repose + registered IPoseModifier.NeedsRepose (procedural -65..+75 deg upper-body pitch)";
    }

    static void ResolveTypes()
    {
        s_characterRenderer = AccessTools.TypeByName("Meitou.Game.Rendering.Characters.CharacterRenderer");
        if (s_characterRenderer is null) return;
        s_liveType = AccessTools.Inner(s_characterRenderer, "Live");
        s_charStateType = AccessTools.Inner(s_characterRenderer, "CharState");
        s_rendererLayers = AccessTools.Field(s_characterRenderer, "_layers");
        if (s_liveType is null) return;

        s_liveAsset = AccessTools.Field(s_liveType, "Asset");
        s_liveBones = AccessTools.Field(s_liveType, "Bones");
        s_liveKey = AccessTools.Field(s_liveType, "Key");
        s_liveLayerStart = AccessTools.Field(s_liveType, "LayerStart");
        s_liveLayerCount = AccessTools.Field(s_liveType, "LayerCount");
        if (s_liveAsset is not null)
        {
            s_assetRig = AccessTools.Field(s_liveAsset.FieldType, "Rig");
            s_assetShape = AccessTools.Field(s_liveAsset.FieldType, "Shape");
        }
        if (!HasLayerArray) s_layersOf = BindLayersOf();
    }

    /// <summary>A span cannot come back through MethodInfo.Invoke, so a small dynamic method unboxes the Live and makes the call.</summary>
    static LayersOfFn? BindLayersOf()
    {
        var m = s_characterRenderer!.GetMethod("LayersOf", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, [s_liveType!.MakeByRefType()], null);
        if (m is null || m.ReturnType != typeof(ReadOnlySpan<ActiveLayer>)) return null;
        var d = new DynamicMethod("PzaLayersOf", typeof(ReadOnlySpan<ActiveLayer>), [typeof(object), typeof(object)], typeof(CarbineAimPose).Module, skipVisibility: true);
        var il = d.GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Castclass, s_characterRenderer);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Unbox, s_liveType);
        il.Emit(OpCodes.Call, m);
        il.Emit(OpCodes.Ret);
        return d.CreateDelegate<LayersOfFn>();
    }

    /// <summary>The character's animation layers this frame; false when the array and the slice disagree. The span holds until this thread's next call.</summary>
    internal static bool TryLayers(object renderer, object liveBoxed, out ReadOnlySpan<ActiveLayer> span)
    {
        span = default;
        if (s_layersOf is { } layersOf) { span = layersOf(renderer, liveBoxed); return true; }
        if (s_rendererLayers?.GetValue(renderer) is not ActiveLayer[] layers) return false;
        int start = (int)s_liveLayerStart!.GetValue(liveBoxed)!;
        int count = (int)s_liveLayerCount!.GetValue(liveBoxed)!;
        if (start < 0 || count < 0 || start + count > layers.Length) return false;
        span = layers.AsSpan(start, count);
        return true;
    }

    static long KeyOf(object liveBoxed)
    {
        var get = s_keyOf;
        if (get is null)
        {
            var p = Expression.Parameter(typeof(object), "o");
            var body = Expression.Field(Expression.Convert(p, s_liveType!), s_liveKey!);
            s_keyOf = get = Expression.Lambda<Func<object, long>>(Expression.Convert(body, typeof(long)), p).Compile();
        }
        return get(liveBoxed);
    }

    static int[] ChainHandlesOf(SkeletonRig rig) => s_chainHandles.GetValue(rig, static r =>
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int h = 0; h < r.BoneCount; h++)
            if (r.ByHandle[h]?.Name is { Length: > 0 } name) map[name] = h;
        var handles = new int[CarbineAimPoseRules.Chain.Length];
        for (int i = 0; i < handles.Length; i++)
            handles[i] = map.TryGetValue(CarbineAimPoseRules.Chain[i].Bone, out int found) ? found : -1;
        return handles;
    });

    static void ReposePrefix(object __instance, object[] __args)
    {
        var pub = s_published;
        if (pub.Count == 0 || __args is null || __args.Length < 1 || __args[0] is null) return;
        try
        {
            object liveBoxed = __args[0];
            long key = KeyOf(liveBoxed) & KeyMask;
            if (!pub.TryGetValue(key, out var target) || target.Weight <= 0.005f) return;

            // Yield to Meitou's ragdoll or ActiveRagdoll if one already wrote Bones this frame.
            if (s_liveBones!.GetValue(liveBoxed) is not null) return;

            var asset = s_liveAsset?.GetValue(liveBoxed);
            if (asset is null || s_assetRig?.GetValue(asset) is not SkeletonRig skelRig) return;
            if (!TryLayers(__instance, liveBoxed, out var layers)) return;

            var shape = s_assetShape?.GetValue(asset) as BodyShapeData;
            int[] handles = ChainHandlesOf(skelRig);
            var bonePose = s_poseBuffers.GetOrAdd(key, static _ => new BonePose(0));
            if (bonePose.Set.Length != skelRig.BoneCount)
            {
                bonePose = new BonePose(skelRig.BoneCount);
                s_poseBuffers[key] = bonePose;
            }
            Array.Clear(bonePose.Set, 0, bonePose.Set.Length);

            var scratch = skelRig.Rent();
            try
            {
                // Sample with pitch=(0,0) so we replace Meitou's flat/clamped crossbow HeadPitch with our full procedural arc.
                scratch.PoseDerived(shape, layers, overrides: null, pitch: (0f, 0f));
                for (int i = 0; i < handles.Length; i++)
                {
                    int h = handles[i];
                    if (h < 0 || h >= skelRig.BoneCount) continue;
                    bonePose.Set[h] = true;
                    bonePose.Rotation[h] = CarbineAimPoseRules.ApplyPitch(
                        scratch.DerivedRotation[h], target.Pitch, CarbineAimPoseRules.Chain[i].Share);
                }
            }
            finally
            {
                skelRig.Return(scratch);
            }

            bonePose.Weight = target.Weight;
            s_liveBones.SetValue(liveBoxed, bonePose);
            __args[0] = liveBoxed;
            Counters.Add("carbine.ads_pose");
        }
        catch (Exception ex)
        {
            if (Interlocked.Increment(ref s_exceptions) <= 5)
                Log.Line($"carbine ADS ReposePrefix exception #{s_exceptions}: {ex.Message}");
        }
    }
}
