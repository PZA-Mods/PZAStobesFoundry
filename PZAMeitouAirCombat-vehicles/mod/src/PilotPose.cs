// Stobe's Foundry by PZA: a pilot's hands on the stick and the throttle, and the head out of the seat view's way (2026-12-26). Author: PZA. Licence: GPLv3 or later.
// Display only, through Meitou's own pose hook (ModContext.AddPoseModifier). The chair clip gives the body; the arms are laid on top of it. Seen from the seat, the eye is where
// the head is: the head (with its hair and hat) is folded down into the back, for that picture only; portraits are posed by the game on their own and keep it.
// A ragdoll or another mod that already poses this person wins.
using System.Collections.Concurrent;
using System.Numerics;
using Meitou.Data.Characters;
using Meitou.Modding;
using PZA.MeitouUi;

namespace PZA.AirCombat.Meitou;

public sealed class PilotPose : IPoseModifier
{
    /// <summary>What one pilot does this frame: the grips from the seat's root (the person's axes, u), where that root is and how the craft turns and moves in its own axes, the head away.</summary>
    public readonly record struct Hold(Vector3 Left, Vector3 Right, Vector3 Root, Quaternion Turn, Vector3 Velocity, bool HeadAway);

    /// <summary>The bones and, as last drawn, the shoulders and the arms' lengths (model axes).</summary>
    sealed class Body
    {
        public int Neck, Head;
        public readonly int[] Upper = new int[2], Fore = new int[2], Hand = new int[2];
        public readonly Vector3[] Shoulder = new Vector3[2];
        public readonly float[] UpperLen = new float[2], ForeLen = new float[2];
        public bool Measured;
        public required SkeletonRig Rig;
        public required BonePose Pose;
        public bool Arms => Upper[0] >= 0 && Fore[0] >= 0 && Hand[0] >= 0 && Upper[1] >= 0 && Fore[1] >= 0 && Hand[1] >= 0;
    }

    static volatile Dictionary<long, Hold> s_holds = [];
    static readonly ConcurrentDictionary<long, Body> s_bodies = new();

    public static void Publish(Dictionary<long, Hold> holds)
    {
        if (holds.Count == 0 && s_holds.Count == 0) return;
        s_holds = holds;
        foreach (long k in s_bodies.Keys) if (!holds.ContainsKey(k)) s_bodies.TryRemove(k, out _);
    }

    /// <summary>For the ragdoll and cloth mods: this pose is a person sitting up, not a falling one.</summary>
    public static bool Holds(long key) => s_holds.ContainsKey(key & CarbineAimPose.KeyMask);

    public bool NeedsRepose(long characterKey) => Holds(characterKey);

    static Body Read(SkeletonRig rig)
    {
        int H(string name) => rig.Handle("Bip01 " + name) ?? -1;
        var b = new Body { Rig = rig, Pose = new BonePose(rig.BoneCount), Neck = H("Neck"), Head = H("Head") };
        for (int s = 0; s < 2; s++) (b.Upper[s], b.Fore[s], b.Hand[s]) = (H(s == 0 ? "L UpperArm" : "R UpperArm"), H(s == 0 ? "L Forearm" : "R Forearm"), H(s == 0 ? "L Hand" : "R Hand"));
        return b;
    }

    /// <summary>The wrist to the middle of a closed hand (u); how far the head folds back; where the left elbow goes (the right one's is its mirror).</summary>
    const float Palm = 0.9f, FoldBack = -2.6f;
    static readonly Vector3 Elbow = new(0.7f, -1f, -0.3f);
    /// <summary>The throttle's grip lies across: that hand turns its back up; the stick's stands.</summary>
    const float LeftTwist = 1.4f, RightTwist = -0.25f;

    public BonePose? ResolveBonePose(in PoseModifierContext context, BonePose? current)
    {
        if (current is not null || context.IsPortrait || !s_holds.TryGetValue(context.CharacterKey & CarbineAimPose.KeyMask, out var hold)) return current;
        var rig = context.Rig;
        long key = context.CharacterKey & CarbineAimPose.KeyMask;
        if (!s_bodies.TryGetValue(key, out var b) || !ReferenceEquals(b.Rig, rig)) s_bodies[key] = b = Read(rig);
        var pose = b.Pose;
        Array.Clear(pose.Set);
        bool any = false;
        void Put(int bone, Quaternion turn)
        {
            // from how the skeleton is made (its model-space rotation) by the turn
            pose.Set[bone] = any = true;
            pose.Rotation[bone] = Quaternion.Normalize(turn * Quaternion.Conjugate(rig.BindRotationInverse[bone]));
        }
        if (hold.HeadAway && b.Neck >= 0 && b.Head >= 0)
        {
            var fold = Quaternion.CreateFromAxisAngle(Vector3.UnitX, FoldBack);
            Put(b.Neck, fold);
            Put(b.Head, fold);
        }
        if (b.Measured && b.Arms)
        {
            float scale = context.Scale > 0.01f ? context.Scale : 1f;
            var back = Quaternion.Conjugate(hold.Turn);
            var low = SeatRule.Lowered(Vector3.Transform(context.World.Translation - hold.Root, back), hold.Velocity);
            for (int s = 0; s < 2; s++)
            {
                var grip = ((s == 0 ? hold.Left : hold.Right) - low) / scale;
                var elbow = s == 0 ? Elbow : Elbow with { X = -Elbow.X };
                var (upper, fore) = SeatRule.Arm(b.Shoulder[s], b.UpperLen[s], b.ForeLen[s] + Palm, grip, elbow);
                var hinge = SeatRule.Hinge(upper, fore, elbow);
                float twist = s == 0 ? LeftTwist : RightTwist;
                Put(b.Upper[s], SeatRule.Limb(upper, hinge));
                Put(b.Fore[s], SeatRule.Limb(fore, hinge, twist * 0.5f));
                Put(b.Hand[s], SeatRule.Limb(fore, hinge, twist));
            }
        }
        return any ? pose : current;
    }

    public void ModifyPalette(in PoseModifierContext context, Span<Matrix4x4> palette)
    {
        if (context.IsPortrait || !s_bodies.TryGetValue(context.CharacterKey & CarbineAimPose.KeyMask, out var b) || !b.Arms || !ReferenceEquals(b.Rig, context.Rig)) return;
        Vector3 At(int bone, Span<Matrix4x4> p) => Vector3.Transform(b.Rig.BindPosition[bone], p[bone]);   // a skin matrix takes a joint from where it was made to where it is
        for (int s = 0; s < 2; s++)
        {
            Vector3 up = At(b.Upper[s], palette), fore = At(b.Fore[s], palette), hand = At(b.Hand[s], palette);
            (b.Shoulder[s], b.UpperLen[s], b.ForeLen[s]) = (up, Vector3.Distance(up, fore), Vector3.Distance(fore, hand));
        }
        b.Measured = true;
    }
}
