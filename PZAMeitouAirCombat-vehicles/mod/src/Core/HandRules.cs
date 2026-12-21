// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// 0.5.3: why a player's hand on a gun (AirCombatApi.Aim / Fire / Leave) is refused. Pure: no game types. 2026-12-06: a manned flak gun's hand-fired
// shot vanished with no counter and no line (the Gun view's left click); every refusal now has a reason, a counter and one log line.
namespace PZA.AirCombat.Meitou;

/// <summary>Why a hand ask is refused (None: taken).</summary>
public enum HandRefusal
{
    None,
    /// <summary>No mount with that number (never placed, or gone).</summary>
    NoMount,
    /// <summary>The mount stands empty: nobody mans it.</summary>
    NoGunner,
    /// <summary>A fire ask while the gun reloads.</summary>
    Reloading,
    /// <summary>Aim angles that are not numbers.</summary>
    BadAngles,
    /// <summary>The ask queue is full (a caller asking faster than the ticks drain it).</summary>
    QueueFull,
}

public static class HandRules
{
    /// <summary>The fire ask's verdict, in the order a player meets the gun: a mount, a gunner, a loaded breech, room in the queue.</summary>
    public static HandRefusal Fire(bool mountFound, bool manned, float reload, int queued, int maxQueued)
    {
        if (!mountFound) return HandRefusal.NoMount;
        if (!manned) return HandRefusal.NoGunner;
        if (reload > 0 || float.IsNaN(reload)) return HandRefusal.Reloading;
        return queued >= maxQueued ? HandRefusal.QueueFull : HandRefusal.None;
    }

    /// <summary>The aim ask's verdict: a mount, a gunner, angles that are numbers, room in the queue.</summary>
    public static HandRefusal Aim(bool mountFound, bool manned, bool anglesOk, int queued, int maxQueued)
    {
        if (!mountFound) return HandRefusal.NoMount;
        if (!manned) return HandRefusal.NoGunner;
        if (!anglesOk) return HandRefusal.BadAngles;
        return queued >= maxQueued ? HandRefusal.QueueFull : HandRefusal.None;
    }

    /// <summary>The counter a refused <paramref name="verb"/> ("fire", "aim", "leave") counts: api.fire.refused.reloading.</summary>
    public static string Rule(string verb, HandRefusal why) => $"api.{verb}.refused.{Word(why)}";

    /// <summary>The counter when the gun's own step takes an ask that came too late to use (the hold lapsed before the fire ask).</summary>
    public const string DroppedNoHold = "mount.fire_dropped.no_hold";

    public static string Word(HandRefusal why) => why switch
    {
        HandRefusal.NoMount => "no_mount",
        HandRefusal.NoGunner => "no_gunner",
        HandRefusal.Reloading => "reloading",
        HandRefusal.BadAngles => "bad_angles",
        HandRefusal.QueueFull => "queue_full",
        _ => "none",
    };

    /// <summary>The words of the one log line a refusal says the first time.</summary>
    public static string Say(string verb, HandRefusal why, int mount) => why switch
    {
        HandRefusal.NoMount => $"{verb} refused: no mount {mount}",
        HandRefusal.NoGunner => $"{verb} refused: mount {mount} is not manned",
        HandRefusal.Reloading => $"{verb} refused: mount {mount} is still reloading",
        HandRefusal.BadAngles => $"{verb} refused: the angles are not numbers",
        HandRefusal.QueueFull => $"{verb} refused: the ask queue is full",
        _ => $"{verb} taken",
    };
}
