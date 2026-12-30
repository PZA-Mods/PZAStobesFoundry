// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// 0.10.0, Levolution slice 1 (user 2026-12-11: "start the player-built wall collapse as this ties into our catapults and other destructive Stobe's
// Foundry things"; plan handoff docs/levolution-feasibility-2026-12-11.md sections 4 and 5): what a blast takes off a player-built building.
// A building's health is its build progress (0 to 1, as the game's own wall bashing takes it off: CombatSystem.StrikeWall); at 0 it falls into the
// game's own ruin. Pure (no game types): the fuzz checks it.
namespace PZA.AirCombat.Meitou;

public static class BuildingDamage
{
    /// <summary>Progress a blast takes off per point of its damage, times the weapon's scale, at full share.</summary>
    public const float PerPoint = 0.002f;
    /// <summary>A building is reached this much farther than a body (u): its walls stand out from its middle.</summary>
    public const float Reach = 50f;
    /// <summary>The creak before a building falls, seconds: the least (a full hit) and the most (a glancing one).</summary>
    public const float WarnLeast = 1f, WarnMost = 3f;

    /// <summary>
    /// How much a weapon is made for walls (its scale on <see cref="PerPoint"/>), by the blast's effect kind: a catapult stone is a siege
    /// weapon (3), a big IED or mine (2.5), shells and rockets (1.5), a flak burst in the air nothing.
    /// </summary>
    public static float Scale(byte fx) => fx switch
    {
        2 => 3f,
        9 or AirBombs.Fx => 2.5f,
        16 => 4f,   // 0.17.0: a ballistic missile
        1 or 6 or 13 or 14 => 1.5f,   // 13, 14: the field and howitzer shells' own look since 0.14.1, the same weight on walls
        _ => 0f,
    };

    // 0.16.1 (user 2026-12-13, the town-damage test: "I would have expected the bomb I placed in the Hub bar to have ruined it"; the log: an IED
    // 5.3 m from a house took 40%): a blast inside a building (a roof over it) is confined: its wave is held in by the walls, so the building it
    // is in takes Confined times the loss (a classic IED inside: 0.225 x 5 > 1, the building falls; open air unchanged).
    public const float Confined = 5f;
    /// <summary>How far over a blast a roof counts as over it (u), and how far from a building's middle the blast may be to be in it (u).</summary>
    public const float RoofReach = 150f, InsideReach = 400f;

    /// <summary>The loss for a blast inside the building (Confined times, at the share of a hit at its middle, capped at 1).</summary>
    public static float ConfinedLoss(float radius, float damage, float scale) => Loss(0f, radius, damage, scale * Confined);

    /// <summary>The share of a blast at <paramref name="distance"/> (u) from a building's middle, by the blast's <paramref name="radius"/>.</summary>
    public static float Share(float distance, float radius) => radius > 0 ? AirMath.Falloff(distance, radius + Reach) : 0f;

    /// <summary>The progress taken off, 0 to 1 (0 for anything not finite or not positive).</summary>
    public static float Loss(float distance, float radius, float damage, float scale)
    {
        if (!(damage > 0) || !(scale > 0) || !float.IsFinite(damage) || !float.IsFinite(scale)) return 0f;
        float loss = damage * scale * Share(distance, radius) * PerPoint;
        return float.IsFinite(loss) ? Math.Clamp(loss, 0f, 1f) : 0f;
    }

    /// <summary>How long a falling building creaks first: a full hit 1 s, a glancing one up to 3 s.</summary>
    public static float WarnSeconds(float share) => float.IsFinite(share) ? WarnLeast + (WarnMost - WarnLeast) * (1f - Math.Clamp(share, 0f, 1f)) : WarnMost;
}
