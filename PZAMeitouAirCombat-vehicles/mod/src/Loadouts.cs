// Stobe's Foundry by PZA: what a craft carries, as data any craft can be given (2026-12-26). Author: PZA. Licence: GPLv3 or later.
// User 2026-12-26: "just get the blood spider bombs and other loadout installed". Her guns, rockets and bomb can be tried on two other craft too ("air plane spawn sf51 spider");
// what those carry otherwise is unchanged. She herself is a craft like the others since 0.43.0 (Airframes.cs).
using System.Numerics;

namespace PZA.AirCombat.Meitou;

public static class Loadouts
{
    /// <summary>A craft with a loadout has its own kind number: this many higher.</summary>
    public const int Step = 1000;
    public const string Spider = "spider";
    /// <summary>The Blood Spider's number before she had a model (0.35.0 to 0.42.0, the SF51's body): a save from then gets her own.</summary>
    public const int Blood = 2 * Step;

    static Vector3[] Both(params Vector3[] left) => Airframe.Both(left);

    /// <summary>The craft it can be tried on: six heavy guns, eight rockets and the bomb, in each model's own axes (the wing's underside measured on the meshes).</summary>
    static readonly (string Craft, Vector3[] Guns, float Converge, Vector3[] Rails, Vector3 Bomb)[] Trials =
    [
        ("sf51", Both(new(18, 13.5f, 5.6f), new(22, 13.8f, 5.5f), new(26, 14.2f, 5.2f)), 3000f,
            Both(new(45, 13.9f, -1), new(40, 13.3f, -1), new(35, 12.7f, -1), new(30, 12.2f, -1)), new(0, 8.4f, -2)),
        ("stallion", Both(new(16, -5, 10), new(20, -4.7f, 9.5f), new(24, -4.3f, 9)), 3500f,
            Both(new(45, -4.9f, 1), new(40, -5.4f, 1), new(35, -5.9f, 1), new(30, -6.4f, 1)), new(0, -9, 3)),
    ];

    static readonly Dictionary<int, Airframe> s_made = Make();

    static Dictionary<int, Airframe> Make()
    {
        var made = new Dictionary<int, Airframe>();
        foreach (var t in Trials)
        {
            int kind = Airframe.Find(t.Craft);
            var a = Airframe.All[kind];
            var up = new Vector3(0, a.Drop, 0);
            var bomb = Airframe.HeavyBomb(t.Bomb);
            made[Step + kind] = a with
            {
                Guns = Airframe.Heavy(t.Converge, [.. t.Guns.Select(g => g - up)]), Rockets = RocketLoad.On([.. t.Rails.Select(r => r - up)]),
                Bombs = bomb with { Bay = bomb.Bay - up, Eye = bomb.Eye - up },
            };
        }
        made[Blood] = Airframe.All[Airframe.Find("bloodspider")];
        return made;
    }

    /// <summary>The craft of a kind number that carries a loadout, or null.</summary>
    public static Airframe? Of(int kind) => s_made.GetValueOrDefault(kind);
    /// <summary>The kind number of a craft with the Blood Spider's loadout; -1: it cannot carry it.</summary>
    public static int WithSpider(int kind) => s_made.ContainsKey(Step + kind) ? Step + kind : -1;
    public static IEnumerable<string> Carriers => Trials.Select(t => t.Craft);
}
