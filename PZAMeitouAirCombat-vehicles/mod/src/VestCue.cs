// Stobe's Foundry by PZA: the vest cue sheet's own verbs (vest_cue.txt, Shift + - / Shift + Numpad-). Author: PZA. Licence: GPLv3 or later.
// 0.17.37 (user 2026-12-14: "the sequence should let me use Shift + - (minus) to plant an on command IED, then detonate it on the next press, and
// then finally blow up my tactical vest on the next press"). Each verb sends what the hand route sends, so it behaves the same:
//   plant remote | pressure | timer [s] | mine   the right-click rows on your own selected character ("Plant an IED: on command", ...)
//   detonate last | all                           the "Detonate" row on one IED / "Detonate every IED on command"
//   vest                                          guns window > IED VEST > Detonate (AirCombatApi.VestDetonate: the same ask, kill cam and all)
// The steered character is the first selected one (WASD & Controller Support steers it).
using System.Globalization;
using System.Numerics;
using Meitou.Simulation;

namespace PZA.AirCombat.Meitou;

static class VestCue
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>One vest-sheet line: the command to queue (or null) and what the log says.</summary>
    public static (SimCommand? Command, string Answer) Parse(string[] a, AirView view, CharacterId steered)
    {
        if (NetLink.Joined) return (null, "not available in multiplayer (joined game)");
        long next = view.Tick + 1;
        switch (a[0])
        {
            case "plant" when steered.IsNone:
            case "vest" when steered.IsNone:
                return (null, "refused: select (steer) a character first");
            case "plant":
                return Plant(a, steered, next);
            case "vest":
                if (!view.Charges.Any(c => c.Vest && c.Wearer == steered))
                    return (null, $"refused: c:{steered.Slot}.{steered.Generation} wears no armed IED vest");
                return (null, AirCombatApi.VestDetonate(steered) ? $"vest of c:{steered.Slot}.{steered.Generation} set off" : "refused: too many asks");
            case "detonate" when a.Length > 1 && a[1] == "all":
                return (new ChargeCommand("detonate") { Tick = next }, "every IED on command set off");
            case "detonate":
                return Last(view) is { } id
                    ? (new ChargeCommand("detonate", id) { Tick = next }, $"IED {id} set off")
                    : (null, "refused: no IED on command in the world");
        }
        return (null, "unknown verb");
    }

    static (SimCommand?, string) Plant(string[] a, CharacterId by, long next)
    {
        var at = new Vector3(float.NaN);   // at the planter's feet, as the right-click rows
        string kind = a.Length > 1 ? a[1] : "remote";
        return kind switch
        {
            "remote" or "command" => (new ChargeCommand("plant", 0, at, Trigger.Command, 0, by) { Tick = next }, "IED on command planted"),
            "pressure" => (new ChargeCommand("plant", 0, at, Trigger.Pressure, 0, by) { Tick = next }, "pressure-plate IED planted"),
            "timer" => (new ChargeCommand("plant", 0, at, Trigger.Timer, Seconds(a), by) { Tick = next }, $"IED on a {Seconds(a):0} s timer planted"),
            "mine" => (new ChargeCommand("plant", 0, at, Trigger.Pressure, 0, by, true) { Tick = next }, "mine laid"),
            _ => (null, $"refused: plant {kind}? (remote, pressure, timer [s], mine)"),
        };
    }

    static float Seconds(string[] a) =>
        a.Length > 2 && float.TryParse(a[2], NumberStyles.Float, Inv, out float s) && float.IsFinite(s) ? Math.Clamp(s, 1f, 600f) : 10f;

    /// <summary>The newest IED on command that is not going off already, not a vest, not on an animal and not in a vehicle (charge ids only
    /// grow). 0.17.38 (the user's run, 2026-12-15: "detonate last -> refused: no IED on command in the world" with IED 5 just planted): it asked
    /// for Live, which ChargeRules.Live never is for an IED on command (Live is armed for a plate, run out for a timer), so it found none.</summary>
    public static int? Last(AirView view) => Last(view.Charges);

    public static int? Last(IEnumerable<ChargeView> charges)
    {
        int best = 0;
        foreach (var c in charges)
            if (c.Kind == Trigger.Command && !c.Due && !c.Vest && !c.Carried && c.Vehicle == 0 && !c.Mine && c.Id > best) best = c.Id;
        return best > 0 ? best : null;
    }
}
