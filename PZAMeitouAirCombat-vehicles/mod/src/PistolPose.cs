// Stobe's Foundry by PZA: the arms of someone with Scrap Pistols (2026-12-27). Author: PZA. Licence: GPLv3 or later.
// Display only, through Meitou's own pose hook, as PilotPose: the body keeps the game's animation (standing, walking, running) and only the arms are laid on it, each
// straight at what its hand aims at; the hand that loads comes in before the chest. A ragdoll or another mod that already poses this person wins.
using System.Collections.Concurrent;
using System.Numerics;
using Meitou.Data.Characters;
using Meitou.Modding;

namespace PZA.AirCombat.Meitou;

public sealed class PistolPose : IPoseModifier
{
    sealed record Hold(PistolView View, float Weight);

    sealed class Body
    {
        public readonly int[] Upper = new int[2], Fore = new int[2], Hand = new int[2];   // 0 right, 1 left (as Pistols)
        public readonly Vector3[] Shoulder = new Vector3[2];
        public readonly float[] UpperLen = new float[2], ForeLen = new float[2];
        public readonly Matrix4x4[] Held = new Matrix4x4[2];
        public volatile bool Measured;
        public required SkeletonRig Rig;
        public required BonePose Pose;
        public bool Arms => Upper[0] >= 0 && Fore[0] >= 0 && Hand[0] >= 0 && Upper[1] >= 0 && Fore[1] >= 0 && Hand[1] >= 0;
    }

    static volatile Dictionary<long, Hold> s_holds = [];
    static readonly ConcurrentDictionary<long, Body> s_bodies = new();

    /// <summary>Once a frame (host thread): who has pistols out; the arms ease up in about a fifth of a second and down again.</summary>
    public static void Publish(PistolView[] views, float dt)
    {
        var was = s_holds;
        if (views.Length == 0 && was.Count == 0) return;
        var next = new Dictionary<long, Hold>();
        foreach (var v in views)
        {
            long key = CarbineAimPose.DrawKeyOf(v.Id);
            float now = was.TryGetValue(key, out var h) ? h.Weight : 0f;
            // the arms come up to aim, to load, or for a moment after a shot; else they hang as the game has them, the pistols in them
            float want = v.Raised || v.Loads >= 0 ? 1f : 0f;
            next[key] = new(v, now + (want - now) * Math.Clamp(dt * 12f, 0f, 1f));
        }
        s_holds = next;
        foreach (long k in s_bodies.Keys) if (!next.ContainsKey(k)) s_bodies.TryRemove(k, out _);
    }

    public static bool Holds(long key) => s_holds.TryGetValue(key & CarbineAimPose.KeyMask, out var h) && h.Weight > 0.02f;

    /// <summary>Where the hands were last drawn (world: +Z along the hand, +Y up from its back); null: not drawn yet.</summary>
    public static (Matrix4x4 Right, Matrix4x4 Left)? HandsOf(long key) =>
        s_bodies.TryGetValue(key & CarbineAimPose.KeyMask, out var b) && b.Measured ? (b.Held[0], b.Held[1]) : null;

    public bool NeedsRepose(long characterKey) => s_holds.ContainsKey(characterKey & CarbineAimPose.KeyMask);

    static Body Read(SkeletonRig rig)
    {
        int H(string name) => rig.Handle("Bip01 " + name) ?? -1;
        var b = new Body { Rig = rig, Pose = new BonePose(rig.BoneCount) };
        for (int s = 0; s < 2; s++) (b.Upper[s], b.Fore[s], b.Hand[s]) = (H(s == 0 ? "R UpperArm" : "L UpperArm"), H(s == 0 ? "R Forearm" : "L Forearm"), H(s == 0 ? "R Hand" : "L Hand"));
        return b;
    }

    /// <summary>The wrist to the middle of a closed hand (u); how much of its reach an aiming arm uses; where the left elbow goes (the right one's is its mirror).</summary>
    const float Palm = 0.9f, Reach = 0.94f, Twist = 0.25f;
    static readonly Vector3 Elbow = new(0.7f, -1f, -0.3f);
    /// <summary>Where the loading hand works, from between the shoulders (u, the left hand's; the right one's is its mirror).</summary>
    static readonly Vector3 Loading = new(0.6f, -2.2f, 3.4f);

    public BonePose? ResolveBonePose(in PoseModifierContext context, BonePose? current)
    {
        long key = context.CharacterKey & CarbineAimPose.KeyMask;
        if (current is not null || context.IsPortrait || context.IsRagdoll || !s_holds.TryGetValue(key, out var hold)) return current;
        var rig = context.Rig;
        if (!s_bodies.TryGetValue(key, out var b) || !ReferenceEquals(b.Rig, rig)) s_bodies[key] = b = Read(rig);
        if (hold.Weight <= 0.02f || !b.Measured || !b.Arms || !Matrix4x4.Invert(context.World, out var inverse)) return current;
        var pose = b.Pose;
        Array.Clear(pose.Set);
        pose.Weight = hold.Weight;
        void Put(int bone, Quaternion turn)
        {
            pose.Set[bone] = true;
            pose.Rotation[bone] = Quaternion.Normalize(turn * Quaternion.Conjugate(rig.BindRotationInverse[bone]));
        }
        var between = (b.Shoulder[0] + b.Shoulder[1]) * 0.5f;
        bool any = false;
        for (int s = 0; s < 2; s++)
        {
            bool loads = hold.View.Loads == s;
            if (!(s == 0 ? hold.View.Right : hold.View.Left)) continue;
            var way = Vector3.TransformNormal(s == 0 ? hold.View.AimRight : hold.View.AimLeft, inverse);
            if (!AirMath.Ok(way) || !(way.LengthSquared() > 1e-8f)) continue;
            float whole = b.UpperLen[s] + b.ForeLen[s] + Palm;
            var mine = s == 1 ? Loading : Loading with { X = -Loading.X };
            // it goes to the chest and comes back within the loading time
            float inward = loads ? Math.Clamp(MathF.Min(hold.View.Loaded, 1f - hold.View.Loaded) * 6f, 0f, 1f) : 0f;
            var grip = Vector3.Lerp(b.Shoulder[s] + Vector3.Normalize(way) * whole * Reach, between + mine, inward);
            var elbow = s == 1 ? Elbow : Elbow with { X = -Elbow.X };
            var (upper, fore) = SeatRule.Arm(b.Shoulder[s], b.UpperLen[s], b.ForeLen[s] + Palm, grip, elbow);
            var hinge = SeatRule.Hinge(upper, fore, elbow);
            float twist = s == 1 ? Twist : -Twist;
            Put(b.Upper[s], SeatRule.Limb(upper, hinge));
            Put(b.Fore[s], SeatRule.Limb(fore, hinge, twist * 0.5f));
            Put(b.Hand[s], SeatRule.Limb(fore, hinge, twist));
            any = true;
        }
        return any ? pose : current;
    }

    public void ModifyPalette(in PoseModifierContext context, Span<Matrix4x4> palette)
    {
        if (context.IsPortrait || !s_bodies.TryGetValue(context.CharacterKey & CarbineAimPose.KeyMask, out var b) || !b.Arms || !ReferenceEquals(b.Rig, context.Rig)) return;
        Vector3 At(int bone, Span<Matrix4x4> p) => Vector3.Transform(b.Rig.BindPosition[bone], p[bone]);
        for (int s = 0; s < 2; s++)
        {
            Vector3 up = At(b.Upper[s], palette), fore = At(b.Fore[s], palette), hand = At(b.Hand[s], palette);
            (b.Shoulder[s], b.UpperLen[s], b.ForeLen[s]) = (up, Vector3.Distance(up, fore), Vector3.Distance(fore, hand));
            var along = Vector3.TransformNormal(hand - fore, context.World);
            var at = Vector3.Transform(hand + (hand - fore) * (Palm / Math.Max(0.1f, b.ForeLen[s])), context.World);
            if (!(along.LengthSquared() > 1e-8f) || !AirMath.Ok(at)) continue;
            along = Vector3.Normalize(along);
            var side = Vector3.Cross(Vector3.UnitY, along);
            side = side.LengthSquared() > 1e-4f ? Vector3.Normalize(side) : Vector3.UnitX;
            var top = Vector3.Cross(along, side);
            b.Held[s] = new Matrix4x4(side.X, side.Y, side.Z, 0, top.X, top.Y, top.Z, 0, along.X, along.Y, along.Z, 0, at.X, at.Y, at.Z, 1);
        }
        b.Measured = true;
    }
}
