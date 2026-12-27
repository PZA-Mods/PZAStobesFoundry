// Stobe's Foundry by PZA (PZA's Air Combat for Meitou). Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using static PZA.AirCombat.Meitou.BehemothMoves;

namespace PZA.AirCombat.Meitou;

/// <summary>
/// 0.25.0: Stobe's whole pose at one moment: where his pelvis and ankles are and how the nine upper parts and both feet are turned. The places of all
/// other joints follow from it (<see cref="Joints"/>), so nothing can come off its joint, however the turns are blended. Pure; the tick and the drawing use the same.
/// </summary>
public sealed class StobePose
{
    public const int Turns = 11, FootL = 9, FootR = 10;
    public readonly Quaternion[] Turn = new Quaternion[Turns];
    /// <summary>Pelvis, left ankle, right ankle: world.</summary>
    public readonly Vector3[] At = new Vector3[3];

    /// <summary>How much his feet hold him up (0..1): none in the air, none in the slam and the palm, whose leaps carry their own legs.</summary>
    public static float Stands(in BehemothView b) => (1f - Math.Clamp(b.FlightBlend, 0f, 1f)) * (Behemoths.FullClip(b.ActionKind) ? 1f - Behemoths.ClipWeight(b) : 1f);

    public void CopyFrom(StobePose o) { o.Turn.CopyTo(Turn, 0); o.At.CopyTo(At, 0); }

    const float Leg = BehemothRig.ThighLen + BehemothRig.ShinLen, Reach = Leg - 2f, Soft = 15f;

    /// <summary>How far the pelvis must come down for this leg to reach its foot: nothing while the knee is bent, growing smoothly as it gets straight.</summary>
    static float Short(Vector3 hip, Vector3 ankle, float s)
    {
        var d = hip - ankle;
        float len = d.Length() / s, over = len - Reach;
        if (over <= -Soft || d.Y <= 0f) return 0f;
        float by = over < Soft ? (over + Soft) * (over + Soft) / (4f * Soft) : over;
        return MathF.Min(by * len * s / MathF.Max(d.Y / s, 0.4f * len), 160f * s);
    }

    /// <summary>All 15 parts' places and turns from this pose. On the ground the pelvis sinks where a leg would be too short for its foot.</summary>
    public void Joints(float s, float onGround, Span<(Vector3 Pos, Quaternion Rot)> parts)
    {
        var pelvis = At[0];
        for (int i = 0; i < 2 && onGround > 0f; i++)
            pelvis.Y -= onGround * MathF.Max(Short(pelvis + Vector3.Transform(BehemothRig.HipL * s, Turn[0]), At[1], s), Short(pelvis + Vector3.Transform(BehemothRig.HipR * s, Turn[0]), At[2], s));
        var torso = pelvis + Vector3.Transform(BehemothRig.Waist * s, Turn[0]);
        parts[0] = (pelvis, Turn[0]);
        parts[1] = (torso, Turn[1]);
        parts[2] = (torso + Vector3.Transform(BehemothRig.Neck * s, Turn[1]), Turn[2]);
        for (int k = 0; k < 2; k++)
        {
            float side = k == 0 ? 1f : -1f;
            int up = 3 + k * 3;
            var shoulder = torso + Vector3.Transform((k == 0 ? BehemothRig.ShoulderL : BehemothRig.ShoulderR) * s, Turn[1]);
            var elbow = shoulder + Vector3.Transform(new Vector3(0.50f * side, -0.866f, 0f) * (BehemothRig.UpperArmLen * s), Turn[up]);
            parts[up] = (shoulder, Turn[up]);
            parts[up + 1] = (elbow, Turn[up + 1]);
            parts[up + 2] = (elbow + Vector3.Transform(new Vector3(0.45f * side, -0.892f, 0.05f) * (BehemothRig.ForearmLen * s), Turn[up + 1]), Turn[up + 2]);
            // the leg: its knee points between the way the hips and the foot face
            var hip = pelvis + Vector3.Transform((k == 0 ? BehemothRig.HipL : BehemothRig.HipR) * s, Turn[0]);
            var ahead = Flat(Vector3.Transform(Vector3.UnitZ, Turn[0])) + Flat(Vector3.Transform(Vector3.UnitZ, Turn[FootL + k]));
            ahead = ahead.LengthSquared() > 1e-3f ? Vector3.Normalize(ahead) : Flat(Vector3.Transform(Vector3.UnitZ, Turn[0]));
            // off the ground it is the foot that gives way: a leg eases out to its full length and never snaps straight
            var foot = At[1 + k];
            float len = Vector3.Distance(hip, foot) / s, over = len - Reach;
            if (onGround < 1f && over > -Soft) foot = Vector3.Lerp(foot, hip, (1f - onGround) * MathF.Min(0.9f, (over < Soft ? (over + Soft) * (over + Soft) / (4f * Soft) : over) / len));
            // a knee is a hinge across him: with the leg out in front it goes up, lying on his front it goes down
            var way = foot - hip;
            var hinge = way.LengthSquared() > 1e-4f ? Vector3.Cross(Vector3.Normalize(way), new Vector3(ahead.Z, 0f, -ahead.X)) : ahead;
            var bend = hinge.LengthSquared() > 0.04f ? Vector3.Normalize(hinge) : ahead;
            var leg = BehemothMath.SolveLegIk(hip, foot, bend, BehemothRig.ThighLen * s, BehemothRig.ShinLen * s);
            var facing = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(ahead.X, ahead.Z));
            int thigh = 9 + k * 3;
            parts[thigh] = (hip, Along(facing, hip, leg.Knee));
            // his shin's tube ends a little in front of its joint: with the leg folded it is turned back and slid down onto the ankle
            float folded = Ease((0.90f - Vector3.Distance(hip, foot) / ((BehemothRig.ThighLen + BehemothRig.ShinLen) * s)) / 0.2f);
            parts[thigh + 1] = (leg.Knee + Vector3.Normalize(leg.Foot - leg.Knee) * ((k == 0 ? 8f : 22f) * folded * s), Along(facing, leg.Knee, leg.Foot) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.158f * folded));
            parts[thigh + 2] = (leg.Foot, Turn[FootL + k]);
        }
    }

    static Vector3 Flat(Vector3 v) { v.Y = 0f; return v.LengthSquared() > 1e-6f ? Vector3.Normalize(v) : Vector3.UnitZ; }

    static Quaternion Along(Quaternion facing, Vector3 from, Vector3 to)
    {
        var d = to - from;
        if (d.LengthSquared() < 1e-6f) return facing;
        return Quaternion.Normalize(facing * AirFrame.FromTo(-Vector3.UnitY, Vector3.Transform(Vector3.Normalize(d), Quaternion.Conjugate(facing))));
    }

    static float Ease(float t) { float c = Math.Clamp(t, 0f, 1f); return c * c * (3f - 2f * c); }
    static Quaternion Ypr(float yaw, float pitch, float roll) => Quaternion.CreateFromYawPitchRoll(yaw, pitch, roll);
    static Quaternion Mix(Quaternion a, Quaternion b, float w) => w <= 0f ? a : w >= 1f ? b : Quaternion.Normalize(Quaternion.Slerp(a, b, w));

    /// <summary>The move that carries this action, and how far it is in; null: his stance, his walk, his flight, or one of the older whole-clip moves.</summary>
    public static (Move Move, float U)? MoveOf(in BehemothView b) => b.ActionKind switch
    {
        1 => (Move.Stomp, b.ActionU),
        2 => (b.PunchHigh ? Move.Punch : Move.PunchLow, b.ActionU),
        3 => (Move.PalmRockets, b.ActionU),
        4 => (Move.Strike, b.ActionU),
        5 => (Move.Laser, b.ActionU),
        6 => (Move.CannonLeft, b.ActionU),
        7 => (Move.CannonRight, b.ActionU),
        8 => (Move.Roar, b.ActionU),
        9 => (Move.Landing, b.ActionU),
        Behemoths.Fall => (Move.Fall, b.ActionU),
        Behemoths.Crash => (Move.Crash, b.ActionU),
        Behemoths.SitDown => (Move.SitDown, b.ActionU),
        Behemoths.Sitting => (Move.Sitting, b.ActionU),
        Behemoths.SitUp => (Move.SitUp, b.ActionU),
        Behemoths.PowerDown or Behemoths.PowerOff => (Move.PowerDown, b.ActionU),
        Behemoths.WakeUp => (Move.WakeUp, b.ActionU),
        0 when b.TakeoffU > 0f => (Move.Takeoff, b.TakeoffU),
        0 when b.Extra != 0 && b.ExtraW > 0f => ((Move)b.Extra, b.ExtraU),
        _ => null,
    };

    /// <summary>How much of the aim (how high or low the target is) is in the move now (0..1), and how much of it the chest takes.</summary>
    static (float Now, float Chest) Aim(Move move, float u) => move switch
    {
        Move.PalmRockets => (Ease((u - 0.05f) / 0.20f) * Ease((0.90f - u) / 0.20f), 0.35f),
        Move.CannonLeft => (Ease((u - 0.04f) / 0.19f) * Ease((0.88f - u) / 0.22f), 0.35f),
        Move.CannonRight => (Ease((u - 0.03f) / 0.15f) * Ease((0.90f - u) / 0.18f), 0.35f),
        Move.Laser => (Ease((u - 0.20f) / 0.06f) * Ease((0.94f - u) / 0.07f), 0.55f),
        _ => (0f, 0f),
    };

    /// <summary>His pose for this view.</summary>
    public void Set(in BehemothView b)
    {
        float s = b.Scale, inAir = Math.Clamp(b.FlightBlend, 0f, 1f), ground = 1f - inAir, kneel = Math.Clamp(b.KneelBlend, 0f, 1f);
        var yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, b.Yaw);
        var tilted = Quaternion.Normalize(yaw * Quaternion.CreateFromAxisAngle(Vector3.UnitX, b.PitchTilt));
        var fwd = Vector3.Transform(Vector3.UnitZ, yaw);
        var left = Vector3.Transform(Vector3.UnitX, yaw);

        // ---- where his feet are around him: the walk comes from them, so it can never be out of step
        Vector3 aL = b.AnkleL, aR = b.AnkleR;
        float zL = Vector3.Dot(aL - b.Pos, fwd) / s, zR = Vector3.Dot(aR - b.Pos, fwd) / s, floor = MathF.Min(aL.Y, aR.Y);
        float upL = Math.Clamp((aL.Y - floor) / (92f * s), 0f, 1f), upR = Math.Clamp((aR.Y - floor) / (92f * s), 0f, 1f);
        float gait = Ease(b.Speed / (150f * MathF.Max(s, 0.01f))) * ground * (1f - kneel);
        float stride = Math.Clamp((zL - zR) / 190f, -1.2f, 1.2f) * gait, lift = (upR - upL) * gait;   // + : left foot ahead; + : right foot up, his weight on the left
        float pivot = 0f;
        var span = aL - aR;
        if (ground > 0.05f && span.X * span.X + span.Z * span.Z > 1f)
            pivot = Math.Clamp(BehemothMath.WrapAngle(MathF.Atan2(-span.Z, span.X) - b.Yaw), -0.35f, 0.35f) * ground * (1f - gait);

        // ---- pelvis
        float standY = MathF.Min(b.Pos.Y, floor - BehemothRig.AnkleHeight * s + 15f * s) + (BehemothRig.PelvisHeight - 20f * gait) * s - b.Dip - BehemothRig.PelvisHeight * 0.42f * s * kneel;
        float airY = b.Pos.Y + b.Altitude + BehemothRig.PelvisHeight * s + inAir * MathF.Sin(b.FlightPhase * 2.1f) * 14f * s;
        var pelvis = new Vector3(b.Pos.X, standY + (airY - standY) * inAir, b.Pos.Z);
        pelvis += (left * (lift * 30f) + fwd * (Math.Clamp((zL + zR) * 0.5f, -120f, 120f) * 0.55f * gait)) * s;   // his hips stay over his feet
        // 0.28.0: badly hurt he limps: he sinks over the right leg and gets off it as soon as he can
        float limp = Behemoths.Limp(b.Hp, b.MaxHp) * ground, onBad = limp * gait * Ease(upL);
        pelvis += (new Vector3(0f, -36f, 0f) * onBad - left * (22f * onBad) - new Vector3(0f, 9f * limp * (1f - kneel), 0f)) * s;
        float hipYaw = -stride * 0.17f;
        var q = Turn;
        q[0] = Quaternion.Normalize(yaw * Ypr(hipYaw + pivot * 0.55f, b.PitchTilt, inAir * MathF.Sin(b.FlightPhase * 1.3f) * 0.055f + lift * 0.055f - onBad * 0.07f));

        // ---- chest and head
        float speed = Math.Clamp(b.Speed / 120f, 0f, 1f) * ground;
        float lean = limp * 0.10f + speed * 0.06f + gait * 0.035f * MathF.Abs(stride) + kneel * 0.22f + inAir * MathF.Sin(b.FlightPhase * 1.7f) * 0.045f;
        q[1] = Quaternion.Normalize(q[0] * Ypr(stride * 0.33f - pivot * 0.45f, lean, -lift * 0.085f));
        float rise = Math.Clamp(b.AscentPose, 0f, 1f), fall = Math.Clamp(b.DescentPose, 0f, 1f);
        q[2] = Quaternion.Normalize(q[1] * Ypr(b.HeadYaw - stride * 0.15f, b.HeadPitch + fall * 0.28f - rise * 0.28f - lean * 0.5f, lift * 0.03f));

        // ---- arms: they swing against the legs; in the air they steady him, one goes up as he climbs, both as he comes down
        for (int k = 0; k < 2; k++)
        {
            float side = k == 0 ? 1f : -1f, swing = k == 0 ? stride : -stride, off = k * 0.8f;   // + : this arm goes back
            float free = Math.Clamp(1f - fall - (k == 1 ? rise : 0f), 0f, 1f);
            float pitch = swing * 0.42f + inAir * free * (0.18f + MathF.Sin(b.FlightPhase * 1.9f + off) * 0.08f) + fall * -2.35f + rise * (k == 0 ? 0.28f : -2.85f);
            float roll = side * (-0.10f * gait - inAir * free * (0.24f + MathF.Sin(b.FlightPhase * 1.4f + off) * 0.05f) - fall * 0.42f + (k == 1 ? rise * 0.18f : 0f));
            float bend = (-0.18f - gait * (0.16f + 0.30f * Math.Clamp(-swing, -0.4f, 1f)) - inAir * 0.36f * (k == 1 ? 1f - rise : 1f)) * (1f - fall) - fall * 0.38f;
            int up = 3 + k * 3;
            q[up] = Quaternion.Normalize(q[1] * Ypr(0f, pitch, roll));
            q[up + 1] = Quaternion.Normalize(q[up] * Quaternion.CreateFromAxisAngle(Vector3.UnitX, bend));
            q[up + 2] = Quaternion.Normalize(q[up + 1] * Quaternion.CreateFromAxisAngle(Vector3.UnitX, -gait * 0.10f * swing));
        }

        // ---- feet: a foot leaves heel first and comes down on its heel; in the air the toes hang
        float toeL = gait * upL * Math.Clamp(0.12f - (zL - 40f) / 260f, -0.30f, 0.60f), toeR = gait * upR * Math.Clamp(0.12f - (zR - 40f) / 260f, -0.30f, 0.60f);
        q[FootL] = Quaternion.Normalize(yaw * Ypr(b.FootTurnL * ground, toeL + inAir * (0.42f + b.PitchTilt), 0f));
        q[FootR] = Quaternion.Normalize(yaw * Ypr(b.FootTurnR * ground, toeR + inAir * (0.55f + b.PitchTilt), 0f));

        // ---- his own moves
        Span<Quaternion> clip = stackalloc Quaternion[Parts];
        if (MoveOf(b) is var (move, u))
        {
            float w = Weight(move, u) * (move == Move.Takeoff ? Ease((1f - u) / 0.22f) : 1f);
            bool over = b.ActionKind == 0 && move != Move.Takeoff;      // a flinch, his guard, an idle habit: over his walk and his kneeling, not in place of them
            if (over) w *= Math.Clamp(b.ExtraW, 0f, 1f);
            float legs = over ? (1f - gait) * (1f - kneel) : 1f, whole = move == Move.Crash ? 1f : ground, onLegs = w * legs * whole;
            var p = Sample(move, u, clip);
            pelvis += Vector3.Transform(p.Pelvis, yaw) * (s * w * legs * (0.3f + 0.7f * whole));
            if (b.Slope != 0f)
            {
                pelvis.Y += b.Slope * p.Pelvis.Z * s * w;
                aL.Y += b.Slope * p.AnkleL.Z * s * w;
                aR.Y += b.Slope * p.AnkleR.Z * s * w;
            }
            aL += Vector3.Transform(p.AnkleL, yaw) * (s * onLegs);
            aR += Vector3.Transform(p.AnkleR, yaw) * (s * onLegs);
            q[FootL] = Quaternion.Normalize(q[FootL] * Ypr(p.FootL.Y * onLegs, p.FootL.X * onLegs, 0f));
            q[FootR] = Quaternion.Normalize(q[FootR] * Ypr(p.FootR.Y * onLegs, p.FootR.X * onLegs, 0f));
            var (aimNow, chest) = Aim(move, u);
            for (int i = 0; i < Parts; i++)
            {
                float take = aimNow * (i switch { 0 => 0.10f, 1 => chest, 2 => 0.7f, _ => 1f });
                bool aims = i < 3 || (move == Move.CannonLeft ? i < 6 : move is Move.CannonRight or Move.PalmRockets && i >= 6);
                if (!aims) take = aimNow * chest;   // the other arm goes with the chest
                var turn = take > 0f ? tilted * (Ypr(b.AimYaw * take, (b.AimPitch - b.PitchTilt) * take, 0f) * clip[i]) : tilted * clip[i];
                q[i] = Mix(q[i], Quaternion.Normalize(turn), i == 0 ? w * legs : w);
            }
            q[2] = Quaternion.Normalize(q[2] * Ypr(b.HeadYaw * 0.5f * w, b.HeadPitch * 0.4f * w, 0f));
        }

        // ---- the sword moves and the palm: whole turns over the stance, by their own weight
        float full = b.ActionKind == Behemoths.Flourish ? BehemothFlourish.Weight(b.ActionU) * ground : Behemoths.ClipWeight(b);
        if (full > 0f)
        {
            if (Behemoths.FullClip(b.ActionKind)) pelvis = Behemoths.SlamPelvis(b, pelvis, clip);
            else pelvis += Vector3.Transform(BehemothFlourish.Sample(b.ActionU, clip), yaw) * (s * full);
            for (int i = 0; i < Parts; i++) q[i] = Mix(q[i], yaw * clip[i], full);
        }

        // ---- a blow from another Stobe bends him over all of it
        if (b.ReelPitch != 0f || b.ReelRoll != 0f)
        {
            float bent = b.ActionKind == 0 && (Move)b.Extra is >= Move.HitBack and <= Move.HitRight ? 0.4f : 1f;   // the flinch has most of it
            var reel = q[1] * Ypr(0f, b.ReelPitch * 0.45f * bent, b.ReelRoll * 0.35f * bent) * Quaternion.Conjugate(q[1]);
            for (int i = 1; i < Parts; i++) q[i] = Quaternion.Normalize(reel * q[i]);
            q[2] = Quaternion.Normalize(q[2] * Ypr(0f, b.ReelPitch * 0.4f, 0f));
        }
        At[0] = pelvis;
        At[1] = aL;
        At[2] = aR;
    }

    /// <summary>His hands shut into fists in these moves (left, right). The palm weapons keep the right one open; the sword moves have their own rule.</summary>
    public static (bool Left, bool Right) Fists(in BehemothView b) => MoveOf(b) is var (move, u) && u is > 0.05f and < 0.93f
        ? move switch
        {
            Move.PalmRockets or Move.Strike => (true, false),
            Move.Landing => (false, u < 0.55f),
            Move.Fall or Move.Crash or Move.Stump or Move.IdleLook or Move.IdleRoll or Move.IdlePeer or Move.SitDown or Move.Sitting or Move.SitUp or Move.PowerDown or Move.WakeUp => (false, false),
            Move.HitBack or Move.HitFront or Move.HitLeft or Move.HitRight => (false, false),
            Move.IdleHand => (false, u is > 0.46f and < 0.53f or > 0.60f and < 0.68f),
            Move.Shield => (b.ExtraW > 0.5f, b.ExtraW > 0.5f),
            Move.Takeoff => (u < 0.6f, u < 0.6f),
            _ => (true, true),
        }
        : (false, false);
}
