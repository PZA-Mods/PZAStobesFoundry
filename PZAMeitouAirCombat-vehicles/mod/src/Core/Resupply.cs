// Stobe's Foundry by PZA: an aircraft filled up and patched (2026-12-26). Author: PZA. Licence: GPLv3 or later.
// User 2026-12-26: "Also need a button/resupply thing. Eventually we can build infrastructure to make this mechanical". One rule for whoever does it: the panel's
// button and the key now (Planes.Resupply), an airfield, crates or a ground crew later.
namespace PZA.AirCombat.Meitou;

public static class Resupply
{
    /// <summary>All guns, the tail gun, the rockets and the bombs full and ready at once, the hull whole.</summary>
    public static void Fill(Airframe f, ref int rounds, ref float rearm, ref RearGunner rear, ref BombRack rack, ref RocketRack rockets, ref float health)
    {
        (rounds, rearm) = (f.Guns.Rounds * f.Guns.Muzzles.Length, 0f);
        (rear.Rounds, rear.Rearm) = (f.Rear is { } r ? r.Guns.Rounds * r.Guns.Muzzles.Length : 0, 0f);
        (rack.Left, rack.Rearm) = (f.Bombs?.Count ?? 0, 0f);
        (rockets.Left, rockets.Rearm) = (f.Rockets?.Rails.Length ?? 0, 0f);
        health = f.Health;
    }
}
