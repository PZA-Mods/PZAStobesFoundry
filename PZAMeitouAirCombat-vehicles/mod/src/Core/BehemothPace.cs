// Stobe's Foundry by PZA (PZA's Air Combat for Meitou). Author: PZA. Licence: GPLv3 or later.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>0.22.0: how fast Stobe moves for his size. A body k times as tall falls its own height in sqrt(k) times the time, so the bigger he is the
/// slower his moves run. The clips keep their own clock (a move's events stay where they are in it); this says how fast that clock runs. Pure.</summary>
public static class BehemothPace
{
    /// <summary>Real gravity (u/s2; 10 u = 1 m).</summary>
    public const float Gravity = 98.1f;
    /// <summary>How much slower than its clip a heavy part runs on the smallest preset, and how that grows with size (sqrt would be the full rule:
    /// a move of the 106 m one would last over half a minute).</summary>
    public const float Base = 1.5f, Power = 0.35f;

    /// <summary>How many times longer than its clip a heavy part of a move lasts.</summary>
    public static float Heavy(float scale) => Base * MathF.Pow(BehemothMath.ClampScale(scale) / BehemothRig.ScaleIronGiant, Power);

    /// <summary>0.23.0: the shares of his health at which the left hand, forearm and upper arm break off (the right holds the cleaver).</summary>
    public const float HandOff = 0.75f, ForearmOff = 0.55f, ArmOff = 0.35f;

    /// <summary>How much of the left arm is gone at this health: 0 none, 1 the hand, 2 the forearm too, 3 the whole arm. Never less as health falls.</summary>
    public static byte ArmLost(float hp, float maxHp)
    {
        if (!(maxHp > 0f) || !float.IsFinite(hp)) return 0;
        float share = hp / maxHp;
        return (byte)(share <= ArmOff ? 3 : share <= ForearmOff ? 2 : share <= HandOff ? 1 : 0);
    }

    /// <summary>Whether part <paramref name="part"/> of the drawn body (3 upper arm, 4 forearm, 5 hand, all left) is gone.</summary>
    public static bool Gone(byte lost, int part) => part == 5 && lost >= 1 || part == 4 && lost >= 2 || part == 3 && lost >= 3;

    /// <summary>The slam's clip: the top of the leap, where the fall begins (0..1).</summary>
    public const float TopU = 95f / (BehemothSlam.Frames - 1);

    static float Lasts(byte action, float u, float heavy) => action switch
    {
        Behemoths.Palm when u < BehemothPalm.ChargeU => 1f + 0.3f * (heavy - 1f),                              // his fingers stay quick
        Behemoths.Palm when u >= BehemothPalm.DashU && u < BehemothPalm.StrikeU => 1f + 0.6f * (heavy - 1f),   // the dash is his jets' work
        1 or 2 or Behemoths.Flourish or Behemoths.Slam or Behemoths.Palm or Behemoths.Fall or Behemoths.SitDown or Behemoths.SitUp or Behemoths.PowerDown or Behemoths.WakeUp => heavy,            // stomp, sweep, the cleaver, his own fall
        _ => 1f,                                                                                                // guns, laser, roar: their own time
    };

    /// <summary>The move's age on its clip's clock one tick later. The slam's fall is a real one: from the top of the leap he drops as a stone would.</summary>
    public static float Step(byte action, float age, float dt, float scale)
    {
        if (!float.IsFinite(age) || !(dt > 0f) || !float.IsFinite(dt)) return float.IsFinite(age) ? MathF.Max(0f, age) : 0f;
        age = MathF.Max(0f, age);
        float whole = action switch { Behemoths.Slam => BehemothSlam.Duration, Behemoths.Palm => BehemothPalm.Duration, Behemoths.Flourish => BehemothFlourish.Duration, _ => 0f };
        float u = whole > 0f ? age / whole : 0f, heavy = Heavy(scale);
        if (action == Behemoths.Slam && u >= TopU && u < BehemothSlam.LandU) return MathF.Max(age, Fall(u, dt, BehemothMath.ClampScale(scale)) * whole);
        float next = age + dt / Lasts(action, u, heavy);
        return action == Behemoths.Slam && u < TopU ? MathF.Min(next, (TopU + Nudge) * whole) : next;
    }

    /// <summary>A hair past the top and past the blow, so rounding never holds him there.</summary>
    const float Nudge = 1e-4f;

    static float Height(float u) => BehemothSlam.Sample(u, []).Pelvis.Y;

    /// <summary>How long he falls from the top to the blow at this size (s).</summary>
    public static float FallTime(float scale) => MathF.Sqrt(2f * (Height(TopU) - Height(BehemothSlam.LandU)) * BehemothMath.ClampScale(scale) / Gravity);

    static float Fall(float u, float dt, float scale)
    {
        float top = Height(TopU), t = MathF.Sqrt(MathF.Max(0f, 2f * (top - Height(u)) * scale / Gravity)) + dt;
        float want = top - 0.5f * Gravity * t * t / scale;
        if (want <= Height(BehemothSlam.LandU)) return BehemothSlam.LandU + Nudge;
        float a = u, b = BehemothSlam.LandU;                                  // the pelvis only falls between the two
        for (int i = 0; i < 24; i++) { float m = (a + b) * 0.5f; if (Height(m) > want) a = m; else b = m; }
        return b;
    }

    /// <summary>How long a whole move lasts in the game (s).</summary>
    public static float Length(byte action, float clip, float scale)
    {
        float age = 0f, t = 0f;
        for (; age < clip && t < 120f; t += 1f / 30f) age = Step(action, age, 1f / 30f, scale);
        return t;
    }

    /// <summary>How long one step's swing takes (s).</summary>
    public static float Swing(float scale) => Math.Clamp(0.68f * MathF.Sqrt(BehemothMath.ClampScale(scale) / BehemothRig.ScaleIronGiant), 0.5f, 1.75f);

    /// <summary>How fast his body gives and comes back after a foot lands (1/s): slower the bigger he is.</summary>
    public static float Settle(float scale) => 7.5f / Heavy(scale);

    /// <summary>How hard a hit throws him (0: he does not feel it, 1: he goes down on a knee), by its share of his full health.</summary>
    public static float Reel(float damage, float maxHp)
    {
        float share = maxHp > 0f && float.IsFinite(damage) && float.IsFinite(maxHp) ? damage / maxHp : 0f;
        return share < 0.03f ? 0f : Math.Clamp(share / 0.2f, 0.25f, 1f);
    }

    /// <summary>How far the hit still bends him (0..1) this long after it: quickly in, slowly out, slower the bigger he is.</summary>
    public static float Reeling(float since, float scale) => BehemothMath.PelvisDip(since, 1f, 4f / Heavy(scale));

    /// <summary>How fast the hit shoves him back (1/s: a share of the whole shove; it adds up to 1).</summary>
    public static float Shove(float since, float scale)
    {
        float w = 4f / Heavy(scale);
        return float.IsFinite(since) && since > 0f && since * w < 40f ? w * w * since * MathF.Exp(-w * since) : 0f;
    }

    /// <summary>How long he stays down on a knee after the hardest hits (s).</summary>
    public static float KneeTime(float scale) => 1.6f * Heavy(scale);

    /// <summary>What a foot of his coming down looks like by his size (Shockwave's kinds 30 to 32: dust and a shake of the picture, heard elsewhere).</summary>
    public static byte StepFx(float scale) => scale < 0.36f ? (byte)30 : scale < 0.75f ? (byte)31 : (byte)32;
}
