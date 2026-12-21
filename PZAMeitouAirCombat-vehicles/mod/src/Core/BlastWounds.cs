// Stobe's Foundry by PZA. Author: PZA. Licence: GPLv3 or later.
// 0.12.0 (user 2026-12-11 after the first in-game IED: "my guy didn't die from the blast. Nobody died from the blast. Nobody lost limbs"): what a
// blast does to each part of a body. 0.11 split its damage over two parts picked as blows are, so no part ever came near Meitou's limits
// (MedicalState.CheckPart: a part is destroyed when its flesh minus its stun falls under minus its maximum, i.e. after about twice its health in one
// go; a destroyed vital part kills, a destroyed limb is cut off by the game's Dismemberment rule, Rare by default). A blast reaches the whole body:
// every part takes the blast's damage times its exposure, rising steeply toward the centre (share x (Near + Steep x share)), 60% as cut
// (fragments) and 40% blunt (the wave). A big IED (160) kills an ordinary body within about two fifths of its radius and tears its limbs off,
// knocks out and wounds in the middle of it, and only bruises at the edge; toughness (a part's maximum) still counts. Pure: the fuzz checks it.
namespace PZA.AirCombat.Meitou;

public static class BlastWounds
{
    /// <summary>The blast's factor at full share is Near + Steep (1.8): the core of a big charge is far past any part's limit.</summary>
    public const float Near = 0.5f, Steep = 1.3f;
    /// <summary>The share of a part's damage that is cut (fragments); the rest is blunt.</summary>
    public const float CutShare = 0.6f;

    /// <summary>How much of the blast a part takes: the torso all, legs and stomach nearly all, the head and arms a little less.</summary>
    public static float Exposure(int partType) => partType switch
    {
        0 => 1f,      // torso
        1 => 0.95f,   // leg
        2 => 0.85f,   // arm
        3 => 0.8f,    // head
        _ => 0.85f,
    };

    /// <summary>The blast's factor at <paramref name="share"/> (0 to 1): 0 at the edge's zero share, 1.8 at the centre, never falling toward it.</summary>
    public static float Factor(float share)
    {
        if (!float.IsFinite(share) || share <= 0) return 0f;
        float s = Math.Min(share, 1f);
        return s * (Near + Steep * s);
    }

    /// <summary>One part's (cut, blunt) from a blast of <paramref name="damage"/> at <paramref name="share"/>; (0, 0) for anything not finite.</summary>
    public static (float Cut, float Blunt) Part(float damage, float share, int partType)
    {
        if (!float.IsFinite(damage) || damage <= 0) return (0f, 0f);
        float total = damage * Factor(share) * Exposure(partType);
        if (!float.IsFinite(total) || total <= 0) return (0f, 0f);
        return (total * CutShare, total * (1f - CutShare));
    }

    // 0.17.4 (user 2026-12-13: "limbs aren't being severed when theses bombs go off - right next to people!"; the test log: 5 heads lost,
    // no limb lost): the parts were hurt in the body's order, head and chest first, and the loop stopped at death, so a near blast killed before
    // it reached an arm or a leg; and a limb is only cut off once destroyed, which a blast's damage spread over the body rarely does. Now the
    // limbs are hurt first, and a blast tears each arm and leg off with SeverChance(share): none past SeverFrom, rising to SeverMost at the core
    // (a big IED: about 2 m in, most limbs; 5 m, now and then). The game's Dismemberment setting still rules: Never cuts nothing.
    public const float SeverFrom = 0.35f, SeverMost = 0.85f;

    /// <summary>The chance (0 to SeverMost) one arm or leg is torn off by a blast reaching the body with <paramref name="share"/>.</summary>
    public static float SeverChance(float share) =>
        float.IsFinite(share) ? SeverMost * Math.Clamp((share - SeverFrom) / (1f - SeverFrom), 0f, 1f) : 0f;

    /// <summary>A limb (an arm or a leg: the parts a blast tears off), by its body part type number.</summary>
    public static bool IsLimb(int partType) => partType is 1 or 2;
}
