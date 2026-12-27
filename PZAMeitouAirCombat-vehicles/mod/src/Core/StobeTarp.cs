// Stobe's Foundry by PZA (PZA's Air Combat for Meitou). Author: PZA. Licence: GPLv3 or later.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>
/// 0.28.0: where Stobe Mk II's blast tarp hangs and what it cannot pass through (the cloth itself is LEAF's: TarpLink). Units at 1.0x in his parts'
/// own axes (+X his left, +Y up, +Z his front). It is pinned along a line from his left chest over the collar to the back of the shoulder and falls
/// outward over the shoulder and down the arm: his core, his right side and the sword's way out stay clear.
/// </summary>
public static class StobeTarp
{
    public const string Material = "pza_stobe_tarp";
    public const int Cols = 12, Rows = 10;
    public const float Width = 330f, Length = 300f, Weight = 28f;

    static readonly Vector3[] s_edge = [new(80f, 146f, 100f), new(62f, 194f, 74f), new(48f, 218f, 34f), new(48f, 216f, -8f), new(56f, 206f, -36f), new(74f, 188f, -56f)];

    /// <summary>The pinned edge at <paramref name="u"/> 0 (chest) to 1 (back), in the torso's axes: a smooth curve through the points above.</summary>
    public static Vector3 Edge(float u)
    {
        float t = Math.Clamp(float.IsFinite(u) ? u : 0f, 0f, 1f) * (s_edge.Length - 1);
        int i = Math.Min((int)t, s_edge.Length - 2);
        t -= i;
        Vector3 P(int k) => s_edge[Math.Clamp(k, 0, s_edge.Length - 1)];
        Vector3 p0 = P(i - 1), p1 = P(i), p2 = P(i + 1), p3 = P(i + 2);
        return 0.5f * (2f * p1 + (p2 - p0) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * (t * t) + (3f * p1 - p0 - 3f * p2 + p3) * (t * t * t));
    }

    public static void Pins(Vector3 torso, Quaternion turn, float scale, Vector3[] into)
    {
        for (int i = 0; i < into.Length; i++) into[i] = torso + Vector3.Transform(Edge(i / (float)(into.Length - 1)) * scale, turn);
    }

    /// <summary>The bars it slides over: chest, belly, collar, shoulder, what is left of the arm, the left thigh, and the sword while it hangs on his back.</summary>
    public static List<(Vector3 A, Vector3 B, float R)> Bars((string Mesh, Vector3 Pos, Quaternion Rot, PartBox Box)[] parts, float scale, byte lost, bool swordOnBack)
    {
        var bars = new List<(Vector3, Vector3, float)>(9);
        var (_, at, turn, _) = parts[1];
        void Torso(Vector3 a, Vector3 b, float r) => bars.Add((at + Vector3.Transform(a * scale, turn), at + Vector3.Transform(b * scale, turn), r * scale));
        Torso(new(-50f, 128f, 12f), new(64f, 128f, 12f), 88f);
        Torso(new(-40f, 24f, 8f), new(54f, 24f, 8f), 76f);
        Torso(new(56f, 180f, -4f), new(118f, 160f, -10f), 36f);
        if (!BehemothPace.Gone(lost, 3)) bars.Add((parts[3].Pos, parts[4].Pos, 66f * scale));
        if (!BehemothPace.Gone(lost, 4)) bars.Add((parts[4].Pos, parts[5].Pos, 34f * scale));
        bars.Add((parts[9].Pos, parts[10].Pos, 46f * scale));   // 0.28.2: his left thigh, for when he sits, kneels or folds
        if (swordOnBack)   // the blade behind the shoulder: two thick bars sunk behind its face, so it keeps the cloth in front and never carries it on top
        {
            Torso(new(10f, 250f, -206f), new(232f, 26f, -236f), 78f);
            Torso(new(-30f, 200f, -204f), new(170f, 0f, -232f), 78f);
        }
        return bars;
    }

    /// <summary>How far a blast throws the tarp and how hard (u, u/s) by its fx kind; none for what is no wave (footsteps, muzzles, small thumps).</summary>
    public static (float Reach, float Speed)? Wave(byte kind)
    {
        if (kind is 30 or 31 or 32 or 2 or 3 or 5 or 7 or 8 || Shockwave.Of(kind) is not { } look || look.Reach < 100f) return null;
        return (MathF.Min(2.2f * look.Reach, 6000f), MathF.Min(1.1f * look.Reach + 150f, 1200f));
    }
}
