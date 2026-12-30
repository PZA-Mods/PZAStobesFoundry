// Stobe's Foundry by PZA: the Scrap Pistols and the three grades of Scrap Rounds (2026-12-27, mock-up docs/carbine-2026-12-27, user: "Yes, build it"). Author: PZA.
// Licence: GPLv3 or later. Pure (no game types, no Random, no clock): the fuzz checks it.
//   P1 turns     two loaded pistols fire in turn, half a pistol's own cycle apart; one pistol fires at its own cycle
//   P2 targets   down the sights both hands are on the crosshair's enemy; from the hip a second enemy up to 60 degrees from the first gets the other hand, and
//                the enemy further to the left is the left hand's
//   P3 loading   one hand at a time: the other keeps firing; an empty hand before a half full one
//   P4 the swap  pistols come out with an enemy under 8 m, the carbine again past 12 m (between the two, what is out stays out)
//   P5 grades    a gun loads the best grade carried and fires its best round first; a grade scales damage and range and ignores a share of the armour
//   P6 riding    on a board or in a car's seat nobody is turned round: each arm reaches 110 degrees to its own side and 50 across; a driver fires one hand at a time
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>How good a Scrap Round is.</summary>
public enum RoundGrade : byte { Plain, Fine, Match }

/// <summary>What is in a magazine, by grade.</summary>
public readonly record struct RoundLoad(int Plain, int Fine, int Match)
{
    public int Count => Plain + Fine + Match;
    /// <summary>The grade that fires next: the best one in it.</summary>
    public RoundGrade Next => Match > 0 ? RoundGrade.Match : Fine > 0 ? RoundGrade.Fine : RoundGrade.Plain;
    public RoundLoad With(RoundGrade g, int more) => g switch
    {
        RoundGrade.Match => this with { Match = Math.Max(0, Match + more) },
        RoundGrade.Fine => this with { Fine = Math.Max(0, Fine + more) },
        _ => this with { Plain = Math.Max(0, Plain + more) },
    };
    /// <summary>One round fired.</summary>
    public RoundLoad Fired() => Count > 0 ? With(Next, -1) : this;
}

public static class PistolRules
{
    /// <summary>Rounds one pistol holds.</summary>
    public const int Magazine = 8;
    /// <summary>P1: a pistol's own time between shots (s); two of them take turns at half of it.</summary>
    public const float Cycle = 0.3f;
    /// <summary>P2: how far apart two targets may lie (rad), and how far off the shooter's facing a hand reaches.</summary>
    public const float Split = 60f * MathF.PI / 180f;
    /// <summary>P4 (u): out under the first, away past the second.</summary>
    public const float Out = 80f, Away = 120f;
    /// <summary>Guns top up this long after the last shot (s) with no enemy within <see cref="Quiet"/> (u).</summary>
    public const float TopUpAfter = 5f, Quiet = 300f;
    /// <summary>One pistol loads quicker than the carbine: this share of its magazine change.</summary>
    public const float ReloadShare = 0.8f;

    // P5: first guesses (the mock-up's table)
    public static float Damage(RoundGrade g) => g switch { RoundGrade.Match => 1.2f, RoundGrade.Fine => 1.1f, _ => 1f };
    public static float Range(RoundGrade g) => g switch { RoundGrade.Match => 1.1f, RoundGrade.Fine => 1.05f, _ => 1f };
    /// <summary>The share of worn armour a round ignores.</summary>
    public static float Pierces(RoundGrade g) => g switch { RoundGrade.Match => 0.5f, RoundGrade.Fine => 0.35f, _ => 0.2f };
    /// <summary>A piece's pierce defence against a round that ignores <paramref name="share"/> of it.</summary>
    public static float Defence(float defence, float share) =>
        float.IsFinite(defence) && float.IsFinite(share) ? defence * (1f - Math.Clamp(share, 0f, 1f)) : defence;

    /// <summary>P1: the hand that fires now (0 right, 1 left), or -1: the other one than last time when it can, else the same.</summary>
    public static int Hand(int last, bool right, bool left) =>
        right && left ? last == 0 ? 1 : 0 : right ? 0 : left ? 1 : -1;

    /// <summary>P6: how far an arm reaches to its own side and across the body from a seat (rad).</summary>
    public const float SeatOut = 110f * MathF.PI / 180f, SeatIn = 50f * MathF.PI / 180f;
    /// <summary>P6: whether a hand (0 right, 1 left) reaches <paramref name="point"/> from a seat facing <paramref name="facing"/>; yaw grows to the left.</summary>
    public static bool Reaches(int hand, float facing, Vector3 from, Vector3 point)
    {
        if (!float.IsFinite(facing) || CarbineRules.YawTo(from, point, 1f) is not { } way) return false;
        float off = CarbineRules.Delta(facing, way);
        if (hand == 0) off = -off;
        return off >= -SeatIn && off <= SeatOut;
    }

    /// <summary>P1: the wait of the other hand after a shot: never sooner than half a cycle, never shorter than it already had.</summary>
    public static float OtherWait(float left) => Math.Max(float.IsFinite(left) ? left : 0f, Cycle * 0.5f);

    /// <summary>P3: the hand that starts loading now, or -1. Rounds in each, whether each is loading, hands in use; <paramref name="topUp"/>: half full ones too.</summary>
    public static int Loads(int right, int left, bool rightLoading, bool leftLoading, bool twoHands, bool topUp)
    {
        if (rightLoading || leftLoading) return -1;
        if (right <= 0) return 0;
        if (twoHands && left <= 0) return 1;
        if (!topUp) return -1;
        if (right < Magazine && (!twoHands || right <= left)) return 0;
        return twoHands && left < Magazine ? 1 : right < Magazine ? 0 : -1;
    }

    /// <summary>P4: whether the pistols are out, from the nearest enemy (u; infinity: none) and whether they were.</summary>
    public static bool Drawn(bool was, float nearest) => !float.IsNaN(nearest) && (nearest < Out || was && nearest <= Away);

    /// <summary>P2: the second target: the nearest of <paramref name="others"/> (where they stand) within Split of the first's way and of the facing; -1: none.</summary>
    public static int Second(Vector3 from, float facing, Vector3 first, IReadOnlyList<Vector3> others, float reach)
    {
        if (CarbineRules.YawTo(from, first, 1f) is not { } main) return -1;
        int best = -1;
        float near = reach;
        for (int i = 0; i < others.Count; i++)
        {
            if (CarbineRules.YawTo(from, others[i], 1f) is not { } yaw) continue;
            if (MathF.Abs(CarbineRules.Delta(main, yaw)) > Split || MathF.Abs(CarbineRules.Delta(facing, yaw)) > Split) continue;
            float far = new Vector2(others[i].X - from.X, others[i].Z - from.Z).Length();
            if (far < near) (best, near) = (i, far);
        }
        return best;
    }

    /// <summary>P2: whether the left hand takes <paramref name="b"/> (then the right one takes <paramref name="a"/>): yaw grows to the left (+X is a person's left at yaw 0).</summary>
    public static bool LeftTakesSecond(Vector3 from, Vector3 a, Vector3 b) =>
        CarbineRules.YawTo(from, a, 0f) is not { } ya || CarbineRules.YawTo(from, b, 0f) is not { } yb || CarbineRules.Delta(ya, yb) >= 0f;

    /// <summary>A spent case <paramref name="t"/> s after it left: thrown, falling, lying where it met the ground.</summary>
    public static (Vector3 At, bool Lies) Case(Vector3 from, Vector3 thrown, float t, float ground)
    {
        if (!(t > 0f)) return (from, false);
        const float g = 98f;
        var at = from + thrown * t + new Vector3(0, -0.5f * g * t * t, 0);
        if (!float.IsFinite(ground) || at.Y > ground) return (at, false);
        // when it met the ground: from.Y + vy t - g t^2 / 2 = ground
        float h = Math.Max(0f, from.Y - ground), land = (thrown.Y + MathF.Sqrt(Math.Max(0f, thrown.Y * thrown.Y + 2f * g * h))) / g;
        return (new Vector3(from.X + thrown.X * land, ground, from.Z + thrown.Z * land), true);
    }
}
