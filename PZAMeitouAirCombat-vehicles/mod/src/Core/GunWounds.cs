// Stobe's Foundry by PZA: what an aircraft's round does to a body, the pure rules (2026-12-26). Author: PZA. Licence: GPLv3 or later.
// User 2026-12-26, after strafing a gate: "they all largely survived the 50cal machine gun attack lmao. I'd expect 50 cal to take limbs off". A round was one
// wound of 35 to 120 in a random part, under what destroys an ordinary part (about 200), past armour and toughness. Now it goes the way of the game's own bolts:
//   the wound    Pierce by the gun's size, through the armour that covers the part and the toughness (HitResolver.Land); Delivered is what is left of it;
//   a limb       comes off with LimbChance(delivered): a heavy round nearly always, a light one now and then;
//   the head     Kills from Fatal on;
//   all three    are measured against the part's own health (Felt), so a great beast does not fold like a guard;
//   the shock    whoever takes Shock or more anywhere, or loses a limb, goes down.
// The game's Dismemberment setting Never keeps every limb on (the caller asks). No game types, no Random, no clock.
namespace PZA.AirCombat.Meitou;

public static class GunWounds
{
    /// <summary>The pierce damage of a light, a heavy (.50 cal) and a cannon round before armour and toughness.</summary>
    public const float Light = 70f, Heavy = 250f, Cannon = 340f;
    /// <summary>What must arrive for a head hit to kill, and for any hit to put a body down.</summary>
    public const float Fatal = 90f, Shock = 120f;
    /// <summary>No limb comes off under LimbFrom delivered; LimbMost of them do from LimbSure on.</summary>
    public const float LimbFrom = 30f, LimbSure = 200f, LimbMost = 0.95f;

    /// <summary>What a hit is to the part it struck: an ordinary part has 100 health; a great beast's have many times that and feel it as much less.</summary>
    public static float Felt(float delivered, float partHealth) => float.IsFinite(partHealth) && delivered > 0 ? delivered * 100f / MathF.Max(partHealth, 50f) : 0f;

    /// <summary>A round's pierce by its size (PlaneFeel); <paramref name="share"/>: a burst beside the body does less.</summary>
    public static float Pierce(byte size, float share) =>
        float.IsFinite(share) ? Math.Clamp(share, 0f, 1f) * (size switch { PlaneFeel.Light => Light, PlaneFeel.Heavy => Heavy, _ => Cannon }) : 0f;

    /// <summary>The chance the arm or leg it struck comes off.</summary>
    public static float LimbChance(float delivered) =>
        float.IsNaN(delivered) ? 0f : LimbMost * MathF.Pow(Math.Clamp((delivered - LimbFrom) / (LimbSure - LimbFrom), 0f, 1f), 1.3f);

    public static bool Kills(int partType, float delivered) => partType == 3 && delivered >= Fatal;

    public static bool Downs(float delivered, bool limbLost) => limbLost || delivered >= Shock;
}
