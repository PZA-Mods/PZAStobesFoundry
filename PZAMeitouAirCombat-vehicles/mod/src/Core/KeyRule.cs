// Stobe's Foundry by PZA: which keys are the plane's own before any other mod sees them (2026-12-26). Author: PZA. Licence: GPLv3 or later.
// User, flying the SF51: "also, problem with cockpit view": N alone opened PZA's WASD mod's first person inside the closed cabin. While a craft is in view N is the
// seat, with or without Shift, and that mod's own keys (on / off, over the shoulder, first person, take control) do nothing.
using Meitou.Game.Host.Input;

namespace PZA.AirCombat.Meitou;

public enum PlaneKey { None, Seat, Supply, Wheels, Pods, Sight, Weapon, Bail, Quiet }

public static class KeyRule
{
    /// <summary>What a key going down means in the plane. <paramref name="wasd"/>: the WASD mod's keys as they are bound now; <paramref name="pods"/>: it swings its pods on
    /// Shift + B, which stays the Foundry panel's in every other craft; <paramref name="sight"/>: it has a bomb sight to look through now;
    /// <paramref name="stores"/>: it carries rockets and a bomb, and the right button needs to know which.</summary>
    public static PlaneKey Of(Key key, bool shift, bool ctrl, bool alt, IReadOnlyList<Key> wasd, bool pods, bool sight, bool stores)
    {
        if (ctrl || alt) return PlaneKey.None;
        if (key == Key.N) return PlaneKey.Seat;
        if (key == Key.U) return PlaneKey.Wheels;   // undercarriage; U leaves a fight in PZA's Souls Combat, Shift + U is PZA's Supply Lines' ledger: on foot they stay so
        if (key == Key.T && shift) return PlaneKey.Supply;
        if (key == Key.Enter && shift) return PlaneKey.Bail;
        if (key == Key.B && shift && pods) return PlaneKey.Pods;
        // on foot R is the game's "stop movement" and Shift + R PZA's Service Record: the first is the plane's while flying, the second stays that mod's
        if (key == Key.R && !shift) return sight ? PlaneKey.Sight : PlaneKey.Quiet;
        // O for ordnance: the game has it for the player list on a server only, PZA's mods not at all without Shift. Not Z: that is the WASD mod's (user 2026-12-26)
        if (key == Key.O && !shift && stores) return PlaneKey.Weapon;
        return !shift && !Flies(key) && wasd.Contains(key) ? PlaneKey.Quiet : PlaneKey.None;
    }

    /// <summary>The keys FlightView.Input and C read from the tick: never kept from it.</summary>
    static bool Flies(Key key) => key is Key.W or Key.A or Key.S or Key.D or Key.Q or Key.E or Key.C or Key.Up or Key.Down or Key.Escape;

    /// <summary>The letters in WasdApi.Keys ("toggle=V", "first=N", "jump=Shift+I", "move=W,A,S,D"): single keys only.</summary>
    public static List<Key> Read(IEnumerable<string>? list)
    {
        var keys = new List<Key>();
        foreach (var item in list ?? [])
            if (item?.Split('=') is [_, { Length: 1 } name] && char.IsAsciiLetterUpper(name[0]) && Enum.TryParse<Key>(name, out var key)) keys.Add(key);
        return keys;
    }

    /// <summary>The WASD mod's view to give back on leaving: one of its two close ones, found at boarding, in the same world, and nothing chosen since.</summary>
    public static bool GiveBack(string found, bool sameWorld, bool on, bool viewNow) => found is "Shoulder" or "First" && sameWorld && on && !viewNow;
}
