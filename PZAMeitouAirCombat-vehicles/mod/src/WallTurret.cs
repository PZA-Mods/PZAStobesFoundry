// Stobe's Foundry by PZA: the picture of the Twin Flak Turret, the flak gun on the game's own turret spots. Author: PZA. Licence: GPLv3 or later.
// 0.29.0 (Doc Valentine, 2026-12-24: "some of the guns should be adopted to the vanilla turret base"; user: "Build the flak"): the turret is a
// building of the game's own turret kind (PZAStobesFoundry.mod), so the game snaps it to walls, builds, mans, saves and draws it. Mounts aims
// and fires. The game publishes a manned turret's part angles (CombatSystem.TurretOf) for its renderer; ours are put in their place there. That
// is a copy made for the picture: nothing of the simulation is changed, so runs stay the same.
using HarmonyLib;
using Meitou.Simulation.Combat;

namespace PZA.AirCombat.Meitou;

internal static class WallTurret
{
    public static string Patch(Harmony h)
    {
        var m = AccessTools.Method(typeof(CombatSystem), nameof(CombatSystem.TurretOf), [typeof(string)]);
        if (m is null || m.ReturnType != typeof(TurretView?)) return "wall flak: CombatSystem.TurretOf is not as known: the gun works, its barrels stand still in the picture";
        h.Patch(m, postfix: new HarmonyMethod(typeof(WallTurret), nameof(Shown)));
        return "wall flak: its barrels are shown at our aim";
    }

    static void Shown(string? key, ref TurretView? __result)
    {
        if (key is null || __result is not { } view || !Mounts.WallAngles.TryGetValue(key, out var ours)) return;
        __result = view with { Angles = ours.Angles, Aim = ours.Aim };
        Counters.Add("wall_gun.shown");
    }
}
