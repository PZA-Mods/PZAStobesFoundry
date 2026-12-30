// Stobe's Foundry by PZA. Author: PZA. Licence: GPLv3 or later.
namespace PZA.AirCombat.Meitou;

public enum SquadWaitStep { Wait, Say, GiveUp }

/// <summary>0.49.5: how long a battle waits for a squad the game has not made yet (it makes one only once the area's walking map is ready).
/// Before, it gave up without a word after 12 s.</summary>
public static class SquadWait
{
    public const long FirstWord = 360, Between = 900, Most = 5400;   // ticks: 12 s, then every 30 s, up to 3 min

    public static SquadWaitStep At(long waited) =>
        waited > Most ? SquadWaitStep.GiveUp
        : waited >= FirstWord && (waited - FirstWord) % Between == 0 ? SquadWaitStep.Say
        : SquadWaitStep.Wait;
}
