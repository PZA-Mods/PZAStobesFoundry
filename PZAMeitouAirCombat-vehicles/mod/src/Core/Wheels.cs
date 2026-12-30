// Stobe's Foundry by PZA: wheels that fold in flight (2026-12-26). Author: PZA. Licence: GPLv3 or later.
// The fighters, the jets and the Leviathan (user 2026-12-26); the Duster, the Hawk and the old Swamp Raptor keep theirs down. By themselves, until the pilot presses U: then as set, until the next
// landing. A look only, nothing of the flight
// depends on them. The numbers are the models' own (handoff assets\aircombat\planes-2026-12-25\kenshi\folding-wheels.json), in the model's axes (nose +Z, +Y up, left +X).
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>One part of the wheels: its hinge, how far it turns until it is inside the skin (degrees, 0: it never moves), how far it slides on the way (u), and its side
/// (-1 left, 1 right, 0 nose or tail).</summary>
public sealed record WheelPart(string Mesh, Vector3 Pivot, Vector3 Axis, float Angle, Vector3 Slide, int Side)
{
    /// <summary>Its place in the model with the wheels folded by <paramref name="t"/> (0 down, 1 folded).</summary>
    public Matrix4x4 At(float t) => Angle == 0 || t <= 0 ? Matrix4x4.Identity
        : Matrix4x4.CreateTranslation(-Pivot) * Matrix4x4.CreateFromAxisAngle(Vector3.Normalize(Axis), Angle * t * (MathF.PI / 180f)) * Matrix4x4.CreateTranslation(Pivot + Slide * t);

    /// <summary>Its own share of the way: the left leg goes a little before the right one, and each starts and stops softly.</summary>
    public float Share(float folded)
    {
        float t = Math.Clamp(folded * (1 + Wheels.Lag) - (Side > 0 ? Wheels.Lag : Side == 0 ? Wheels.Lag / 2 : 0), 0f, 1f);
        return t * t * (3 - 2 * t);
    }
}

public static class Wheels
{
    /// <summary>How long they take (s), how much faster they come down once it is on the ground, and how far the right leg runs behind the left.</summary>
    public const float Time = 2.2f, Hurry = 5f, Lag = 0.15f;

    /// <summary>Whether they should be folded. Up: climbing away with power, or high, or fast with power. Down: on the ground, or low, sinking and slow or with the throttle back.
    /// Between the two they stay as they are, so a low fast pass does not bring them out. Speed and stall m/s, above m, climb m/s.</summary>
    public static bool Folded(bool now, bool flying, float above, float climb, float speed, float stall, float throttle)
    {
        if (!flying) return false;
        if (above > 100 || above > 5 && throttle > 0.5f && (climb > 1 || speed > 2 * stall)) return true;
        if (above < 80 && climb <= 0 && (throttle < 0.35f || speed < 1.5f * stall)) return false;
        return now;
    }

    /// <summary>The pilot has set them up and is coming down to land (as Folded would lower them).</summary>
    public static bool Warn(bool? set, bool flying, float above, float climb, float speed, float stall, float throttle) =>
        set == true && flying && !Folded(true, flying, above, climb, speed, stall, throttle);

    /// <summary>How far they are folded after <paramref name="dt"/> seconds.</summary>
    public static float Move(float folded, bool up, bool flying, float dt)
    {
        float step = Math.Max(dt, 0) / Time * (flying ? 1 : Hurry);
        return Math.Clamp(folded + (up ? step : -step), 0f, 1f);
    }

    public static readonly IReadOnlyDictionary<string, WheelPart[]> Of = new Dictionary<string, WheelPart[]>
    {
        ["scrap_stallion"] =
        [
            new("pza_scrap_stallion_leg_left.mesh", new(19.54f, -4.63f, 0.53f), new(-0.005f, -0.0201f, -0.9998f), 84.6f, default, -1),
            new("pza_scrap_stallion_leg_right.mesh", new(-19.54f, -4.63f, 0.53f), new(-0.005f, 0.0201f, 0.9998f), 84.6f, default, 1),
            new("pza_scrap_stallion_brace_left.mesh", new(14.69f, -5.66f, -0.96f), new(0.9991f, -0.0351f, 0.0245f), 115.7f, default, -1),
            new("pza_scrap_stallion_brace_right.mesh", new(-14.69f, -5.66f, -0.96f), new(0.9991f, 0.0351f, -0.0245f), 115.7f, default, 1),
        ],
        ["landbat"] =
        [
            new("pza_landbat_leg_left.mesh", new(15.61f, 14.82f, -3.88f), new(-0.2612f, 0.2858f, -0.922f), 89.7f, new(0.01f, 0.17f, 1.45f), -1),
            new("pza_landbat_leg_right.mesh", new(-15.61f, 14.82f, -3.88f), new(-0.2612f, -0.2858f, 0.922f), 89.7f, new(-0.01f, 0.17f, 1.45f), 1),
            new("pza_landbat_brace_left.mesh", new(10.14f, 14.06f, -2.68f), new(-0.9968f, 0.0772f, 0.02f), 101.9f, default, -1),
            new("pza_landbat_brace_right.mesh", new(-10.14f, 14.06f, -2.68f), new(-0.9968f, -0.0772f, -0.02f), 101.9f, default, 1),
            new("pza_landbat_leg_nose.mesh", new(0, 10.77f, 28.03f), new(1, 0, 0), 116.7f, default, 0),
            new("pza_landbat_leg_fixed.mesh", default, new(1, 0, 0), 0, default, 0),
        ],
        ["beak_thing_hog"] =
        [
            new("pza_beak_thing_hog_leg_left.mesh", new(20.68f, 14.47f, -3.98f), new(0.1592f, -0.1817f, -0.9704f), 88.3f, default, -1),
            new("pza_beak_thing_hog_leg_right.mesh", new(-20.68f, 14.47f, -3.98f), new(0.1592f, 0.1817f, 0.9704f), 88.3f, default, 1),
            new("pza_beak_thing_hog_brace_left.mesh", new(20.91f, 11.89f, -9.18f), new(-0.0297f, -0.0461f, -0.9985f), 120.9f, default, -1),
            new("pza_beak_thing_hog_brace_right.mesh", new(-20.91f, 11.89f, -9.18f), new(-0.0297f, 0.0461f, 0.9985f), 120.9f, default, 1),
            new("pza_beak_thing_hog_leg_nose.mesh", new(0, 12.79f, 22.81f), new(-1, 0, 0), 104.7f, default, 0),
            new("pza_beak_thing_hog_brace_nose.mesh", new(0, 12.77f, 19.06f), new(-1, 0, 0), 116.7f, default, 0),
        ],
        ["beak_thing_jet"] =
        [
            new("pza_beak_thing_jet_leg_left.mesh", new(9.03f, 13.24f, -6.36f), new(-0.9454f, -0.0735f, -0.3175f), 123, default, -1),
            new("pza_beak_thing_jet_leg_right.mesh", new(-9.03f, 13.24f, -6.36f), new(-0.9454f, 0.0735f, 0.3175f), 123, default, 1),
            new("pza_beak_thing_jet_brace_left.mesh", new(6.39f, 12.27f, -10.53f), new(0.9876f, 0.1559f, -0.0164f), 113.9f, default, -1),
            new("pza_beak_thing_jet_brace_right.mesh", new(-6.39f, 12.27f, -10.53f), new(0.9876f, -0.1559f, 0.0164f), 113.9f, default, 1),
            new("pza_beak_thing_jet_leg_nose.mesh", new(0, 13.51f, 35.87f), new(-1, 0, 0), 101.8f, default, 0),
            new("pza_beak_thing_jet_brace_nose.mesh", new(0, 10.7f, 29.88f), new(-1, 0, 0), 94.2f, default, 0),
        ],
        ["beak_thing_old"] =
        [
            new("pza_beak_thing_old_leg_left.mesh", new(12.96f, 13.11f, -7.38f), new(-0.2337f, -0.2601f, 0.9369f), 100, new(-2.78f, -0.52f, 0.42f), -1),
            new("pza_beak_thing_old_leg_right.mesh", new(-12.96f, 13.11f, -7.38f), new(-0.2337f, 0.2601f, -0.9369f), 100, new(2.78f, -0.52f, 0.42f), 1),
            new("pza_beak_thing_old_brace_left.mesh", new(9.86f, 14.35f, -4.95f), new(-0.9996f, 0.008f, -0.0257f), 102.4f, default, -1),
            new("pza_beak_thing_old_brace_right.mesh", new(-9.86f, 14.35f, -4.95f), new(-0.9996f, -0.008f, 0.0257f), 102.4f, default, 1),
            new("pza_beak_thing_old_leg_nose.mesh", new(0, 12.3f, 17.82f), new(-1, 0, 0), 97.2f, new(0, -0.12f, -0.61f), 0),
            new("pza_beak_thing_old_brace_nose.mesh", new(0, 12.87f, 13.73f), new(1, 0, 0), 120.1f, default, 0),
        ],
        ["bonedog_old"] =
        [
            new("pza_bonedog_old_leg_left.mesh", new(15.51f, 13.89f, 3.88f), new(0.4142f, -0.4017f, -0.8167f), 94.6f, new(0.03f, 0, -0.48f), -1),
            new("pza_bonedog_old_leg_right.mesh", new(-15.51f, 13.89f, 3.88f), new(0.4142f, 0.4017f, 0.8167f), 94.6f, new(-0.03f, 0, -0.48f), 1),
            new("pza_bonedog_old_brace_left.mesh", new(10.93f, 12.98f, 2.23f), new(0.1019f, 0.056f, -0.9932f), 120.6f, default, -1),
            new("pza_bonedog_old_brace_right.mesh", new(-10.93f, 12.98f, 2.23f), new(0.1019f, -0.056f, 0.9932f), 120.6f, default, 1),
            new("pza_bonedog_old_leg_tail.mesh", new(0, 17.51f, -46.11f), new(-1, 0, 0), 117.7f, default, 0),
        ],
        ["bonedog_jet"] =
        [
            new("pza_bonedog_jet_leg_left.mesh", new(8.57f, 13.77f, -7.58f), new(-0.9664f, -0.2567f, -0.0154f), 111.6f, default, -1),
            new("pza_bonedog_jet_leg_right.mesh", new(-8.57f, 13.77f, -7.58f), new(-0.9664f, 0.2567f, 0.0154f), 111.6f, default, 1),
            new("pza_bonedog_jet_brace_left.mesh", new(6.95f, 12.59f, -10.68f), new(0.9651f, 0.2373f, -0.1111f), 116.2f, default, -1),
            new("pza_bonedog_jet_brace_right.mesh", new(-6.95f, 12.59f, -10.68f), new(0.9651f, -0.2373f, 0.1111f), 116.2f, default, 1),
            new("pza_bonedog_jet_leg_nose.mesh", new(0, 9.74f, 30.64f), new(-1, 0, 0), 97.6f, default, 0),
            new("pza_bonedog_jet_brace_nose.mesh", new(0, 10.75f, 28.43f), new(-1, 0, 0), 99.1f, default, 0),
        ],
        ["swamp_raptor_jet"] =
        [
            new("pza_swamp_raptor_jet_leg_left.mesh", new(22.4f, 16.51f, -5.1f), new(-0.1002f, 0.1545f, -0.9829f), 94, default, -1),
            new("pza_swamp_raptor_jet_leg_right.mesh", new(-22.4f, 16.51f, -5.1f), new(-0.1002f, -0.1545f, 0.9829f), 94, default, 1),
            new("pza_swamp_raptor_jet_brace_left.mesh", new(22.08f, 15.63f, -9.74f), new(-0.9987f, -0.0411f, 0.029f), 69.9f, default, -1),
            new("pza_swamp_raptor_jet_brace_right.mesh", new(-22.08f, 15.63f, -9.74f), new(-0.9987f, 0.0411f, -0.029f), 69.9f, default, 1),
            new("pza_swamp_raptor_jet_leg_nose.mesh", new(0, 17.83f, 12.53f), new(-1, 0, 0), 81.3f, default, 0),
            new("pza_swamp_raptor_jet_brace_nose.mesh", new(0, 18.26f, 4.09f), new(1, 0, 0), 123.5f, new(0, 0, -2.21f), 0),
        ],
        ["blood_spider"] =
        [
            new("pza_blood_spider_leg_left.mesh", new(16.8f, 12.9f, 5.6f), new(0.5932f, -0.6399f, -0.4885f), 127.3f, new(0, 0.14f, -0.02f), -1),
            new("pza_blood_spider_leg_right.mesh", new(-16.8f, 12.9f, 5.6f), new(0.5932f, 0.6399f, 0.4885f), 127.3f, new(0, 0.14f, -0.02f), 1),
            new("pza_blood_spider_brace_left.mesh", new(14.7f, 12.9f, 3.6f), new(0.9707f, -0.149f, 0.1884f), 114.2f, default, -1),
            new("pza_blood_spider_brace_right.mesh", new(-14.7f, 12.9f, 3.6f), new(0.9707f, 0.149f, -0.1884f), 114.2f, default, 1),
            new("pza_blood_spider_door_in_left.mesh", new(14.9f, 11.2f, 0), new(-0.0865f, -0.0542f, 0.9948f), 99.4f, new(2.73f, 0.56f, 0.03f), -1),
            new("pza_blood_spider_door_in_right.mesh", new(-14.9f, 11.2f, 0), new(-0.0865f, 0.0542f, -0.9948f), 99.4f, new(-2.73f, 0.56f, 0.03f), 1),
            new("pza_blood_spider_door_out_left.mesh", new(18.7f, 11.2f, 0), new(0.0017f, -0.0081f, -1), 89.2f, new(0, 0.42f, 0.06f), -1),
            new("pza_blood_spider_door_out_right.mesh", new(-18.7f, 11.2f, 0), new(0.0017f, 0.0081f, 1), 89.2f, new(0, 0.42f, 0.06f), 1),
            new("pza_blood_spider_leg_tail.mesh", new(0, 12, -49.8f), new(1, -0.0003f, 0.0001f), 131.6f, new(0, 2.86f, -0.79f), 0),
            new("pza_blood_spider_brace_tail.mesh", new(0, 12.9f, -53.9f), new(-1, 0, 0), 124.9f, new(0, 0.26f, 0.01f), 0),
            new("pza_blood_spider_door_tail_left.mesh", new(1.1f, 12.1f, -50), new(0.0612f, 0.002f, 0.9981f), 126.1f, new(0.15f, 0.98f, -0.44f), 0),
            new("pza_blood_spider_door_tail_right.mesh", new(-1.1f, 12.1f, -50), new(0.0612f, -0.002f, -0.9981f), 126.1f, new(-0.15f, 0.98f, -0.44f), 0),
        ],
        ["leviathan"] =
        [
            new("pza_leviathan_leg_left.mesh", new(40.31f, 15.29f, 6.68f), new(0.0013f, 0.0159f, -0.9999f), 121.5f, default, -1),
            new("pza_leviathan_leg_right.mesh", new(-40.31f, 15.29f, 6.68f), new(0.0013f, -0.0159f, 0.9999f), 121.5f, default, 1),
            new("pza_leviathan_strut_left.mesh", new(37.79f, 17.1f, 3.09f), new(0.0264f, -0.1033f, -0.9943f), 122.4f, default, -1),
            new("pza_leviathan_strut_right.mesh", new(-37.79f, 17.1f, 3.09f), new(0.0264f, 0.1033f, 0.9943f), 122.4f, default, 1),
            new("pza_leviathan_leg_tail.mesh", new(0, 22.8f, -76.46f), new(-1, 0, 0), 124.2f, default, 0),
            new("pza_leviathan_leg_fixed.mesh", default, new(1, 0, 0), 0, default, 0),
        ],
    };
}
