// Stobe's Foundry by PZA: the Scrap Carbine's gunshot. Author: PZA. Licence: GPLv3 or later.
// 0.13.4 (user 2026-12-12: "have it use this sound everytime it fires"): Meitou's projectile feed (docs/modding.md "Projectile feed",
// ModContext.AddProjectileFeed, Meitou 0.25.0 and later) tells each shot once, as Fired, with its live ammo mesh. The carbine's round is
// its own zero-size mesh (models/pza_carbine_none.mesh, the record's "live ammo"), so a Fired event with that mesh is a carbine shot, from
// anyone who holds one. The clip plays at the round's first seen place through the game's SFX bus (the player's SFX volume, the pause).
// Limit (the feed's own): a round shot and gone between two shown snapshots (a hit closer than a frame's flight) is never told.
using Meitou.Modding;

namespace PZA.AirCombat.Meitou;

static class CarbineShots
{
    /// <summary>
    /// The carbine round's mesh, as the record names it; matched on the file name, whatever slashes or folder the game reports.
    /// </summary>
    public const string RoundMesh = "pza_carbine_none.mesh";
    /// <summary>
    /// The gunshot, under the mod's folder (sounds/CREDITS.txt).
    /// </summary>
    public const string Sound = "sounds/carbine_fire.wav";

    public static void Attach(ModContext context)
    {
        context.AddProjectileFeed(events =>
        {
            foreach (var e in events)
            {
                if (e.Change != ProjectileChange.Fired || !IsCarbine(e.Mesh)) continue;
                if (Carbines.OwnRounds.TryRemove(e.Id, out _)) continue;   // 0.14.0: fired by hand, heard from its own Fx (close range too)
                Counters.Add(context.PostSound(Sound, EffectAnchor.At(e.Position), 1f) ? "carbine.shot_heard" : "sound.wav_failed");
            }
        });
    }

    /// <summary>
    /// Whether a live ammo mesh path is the carbine's round.
    /// </summary>
    public static bool IsCarbine(string? mesh) =>
        mesh is not null && mesh.Replace('\\', '/').EndsWith("/" + RoundMesh, StringComparison.OrdinalIgnoreCase)
        || string.Equals(mesh, RoundMesh, StringComparison.OrdinalIgnoreCase);
}
