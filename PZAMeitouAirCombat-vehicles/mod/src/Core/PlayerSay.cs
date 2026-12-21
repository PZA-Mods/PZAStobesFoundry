// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// 0.6.0 (the user, 2026-12-07: "so I don't have to keep using the darn console"): what the game tells the player, and how a placed gun faces.
// Pure rules, fuzzed (no game types besides System.Numerics). Texts are the English keys of the mod's translations, with {1}, {2} places.
//   S1 spot words: a spot order says why it will not fire: nobody mans the gun (always first), then the spot is nearer than the gun's least
//      range or farther than its greatest, then (0.6.1) the rocket rack is empty and restocking. A manned, loaded gun with the spot inside
//      its range says nothing. NaN distance: counts as out of reach.
//   S2 facing: a gun placed at <to> by a character standing at <from> faces away from the character, along from -> to on the ground
//      (yaw 0 = +Z, MountAim); the same spot (or a bad point): yaw 0.
using System.Globalization;
using System.Numerics;

namespace PZA.AirCombat.Meitou;

public static class PlayerSay
{
    public const string NoGunner = "nobody mans this gun: it will not fire until a character does (right-click it, Man the gun)";
    public const string TooNear = "{1} m is nearer than this gun's least range ({2} m): it will not fire";
    public const string TooFar = "{1} m is past this gun's range ({2} m): it will not fire";
    public const string Restocking = "out of rockets: the crew is restocking, {1} s more";

    static string N(float v) => v.ToString("0", CultureInfo.InvariantCulture);

    /// <summary>S1: the reasons a spot order <paramref name="off"/> u from the gun will not fire now (min and max in u; ammo below 0: no
    /// magazine).</summary>
    public static IReadOnlyList<(string Text, string[] Args)> SpotWarnings(bool manned, float off, float min, float max, int ammo = -1, float reload = 0f)
    {
        var said = new List<(string, string[])>(3);
        if (!manned) said.Add((NoGunner, []));
        if (!(off >= min)) said.Add((TooNear, [N(off / 10), N(min / 10)]));
        else if (!(off <= max)) said.Add((TooFar, [N(off / 10), N(max / 10)]));
        if (ammo == 0) said.Add((Restocking, [N(MathF.Ceiling(reload))]));
        return said;
    }

    /// <summary>The English line with its places filled (the log, the console, the checks).</summary>
    public static string Fill(string text, IReadOnlyList<string> args)
    {
        for (int i = 0; i < args.Count; i++) text = text.Replace("{" + (i + 1) + "}", args[i], StringComparison.Ordinal);
        return text;
    }

    /// <summary>S2: the yaw a gun placed at <paramref name="to"/> takes when <paramref name="from"/> is where the character stands.</summary>
    public static float FaceYaw(Vector3 from, Vector3 to)
    {
        float dx = to.X - from.X, dz = to.Z - from.Z;
        if (!float.IsFinite(dx) || !float.IsFinite(dz) || dx * dx + dz * dz < 1f) return 0f;
        return MathF.Atan2(dx, dz);
    }
}
