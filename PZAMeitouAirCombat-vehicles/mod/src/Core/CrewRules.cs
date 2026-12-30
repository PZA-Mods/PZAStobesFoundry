// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// 0.7.0 (the user, 2026-12-07: "put them on it as a job", "haul it around"): the gun-crew job and hauling, the pure rules (fuzzed).
//   J1 the job's site names its gun: "pza.gun.<id>"; anything else is no gun (0).
//   J2 may the job run: not without the gun, not while it is being carried, not while another character mans it, not when its taker is down;
//      it runs already when the taker sits at it or is walking to it; otherwise it starts.
//   J3 a seated gunner gets up: when down; when a new order of the player's arrived; when seated by the job and the job left the list or the
//      jobs switch is off. A gunner seated by hand ignores the job list. Nothing else gets them up.
//   H1 lifting: one gun per character, not a gun someone else mans or carries, and only by a character who is up.
//   H2 a carried gun ends on the ground when its carrier is down or gone, or when they reach where it is to be set down.
namespace PZA.AirCombat.Meitou;

public enum JobAnswer : byte { Start, Running, NoGun, Carried, Taken, Down }

public enum GetUp : byte { Stay, Down, Ordered, JobRemoved, JobsOff }

/// <summary>0.46.3: a gun-crew job in the Foundry's own save: the gun, its taker's name and place.</summary>
public readonly record struct CrewSaved(int Gun, string Name, System.Numerics.Vector3 At);

public static class CrewRules
{
    public const string Prefix = "pza.gun.";
    /// <summary>How near (u, on the ground) a character must be to sit at, lift or set down a gun.</summary>
    public const float Reach = 30f;

    public static string SiteOf(int gun) => Prefix + gun.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>J1: the gun a job site names, or 0.</summary>
    public static int GunOf(string? site) => site is not null && site.StartsWith(Prefix, StringComparison.Ordinal)
        && int.TryParse(site.AsSpan(Prefix.Length), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int n) && n > 0 ? n : 0;

    /// <summary>J4 (0.46.3): Meitou's save drops a job site it does not know, so a loaded gun-crew job names no gun. The Foundry's own save keeps who had which gun (name and place); a loaded
    /// taker gets the nearest unused one of their name within this, u. A save from before has none: then the nearest free gun they were sitting at.</summary>
    public const float Same = 100f;

    /// <summary>J4: which of <paramref name="saved"/> belongs to a character of this name at this place, or -1.</summary>
    public static int Match(IReadOnlyList<CrewSaved> saved, IReadOnlySet<int> used, string name, System.Numerics.Vector3 at)
    {
        int best = -1;
        float near = Same;
        for (int i = 0; i < saved.Count; i++)
        {
            if (used.Contains(i) || saved[i].Name != name) continue;
            float d = new System.Numerics.Vector2(saved[i].At.X - at.X, saved[i].At.Z - at.Z).Length();
            if (d < near) (best, near) = (i, d);
        }
        return best;
    }

    /// <summary>J2.</summary>
    public static JobAnswer Job(bool gun, bool carried, bool mine, bool otherMans, bool able, bool walking)
        => !gun ? JobAnswer.NoGun : !able ? JobAnswer.Down : carried ? JobAnswer.Carried : mine ? JobAnswer.Running
            : otherMans ? JobAnswer.Taken : walking ? JobAnswer.Running : JobAnswer.Start;

    /// <summary>J3.</summary>
    public static GetUp Seated(bool down, bool newOrder, bool byJob, bool jobListed, bool jobsOn)
        => down ? GetUp.Down : newOrder ? GetUp.Ordered : !byJob ? GetUp.Stay : !jobListed ? GetUp.JobRemoved : !jobsOn ? GetUp.JobsOff : GetUp.Stay;

    public const string AlreadyCarrying = "This character is already carrying a gun.";
    public const string GunManned = "Someone else is manning this gun.";
    public const string GunCarried = "Someone else is carrying this gun.";
    public const string CarrierDown = "That character is down.";

    /// <summary>H1: why this character may not lift the gun, or null.</summary>
    public static string? Lift(bool able, bool carryingAnother, bool otherMans, bool otherCarries)
        => !able ? CarrierDown : otherCarries ? GunCarried : otherMans ? GunManned : carryingAnother ? AlreadyCarrying : null;

    /// <summary>H2: whether a carried gun is on the ground now.</summary>
    public static bool Dropped(bool carrierUp, bool setDownOrdered, float toSpot) => !carrierUp || setDownOrdered && toSpot <= Reach;
}
