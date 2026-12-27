// Stobe's Foundry by PZA (PZA's Air Combat for Meitou). Author: PZA. Licence: GPLv3 or later.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>
/// 0.26.0: Stobe's canon look (user 2026-12-23, with a design sheet: "this is what I want stobe to look like scaled up to his canon size. It's a
/// toggleable option"): parts bolted onto his own (tools/art/build_stobe_parts.py), each with its switch, and a rust-tan skin. Looks only: the
/// simulation, his hits and where his shells start stay as they were, so players with different switches still see the same fight.
/// </summary>
public static class StobeLook
{
    /// <summary>A plate or fitting on one body part: the part's index in Behemoths.BuildParts, left and right.</summary>
    public static readonly (string Left, string Right, int L, int R)[] Shoulders =
        [("pza_stobe_part_shoulder_l.mesh", "pza_stobe_part_shoulder_r.mesh", 1, 1), ("pza_stobe_part_pauldron_l.mesh", "pza_stobe_part_pauldron_r.mesh", 3, 6)];
    public static readonly (string Left, string Right, int L, int R)[] Thighs = [("pza_stobe_part_thigh_l.mesh", "pza_stobe_part_thigh_r.mesh", 9, 12)];
    public static readonly (string Left, string Right, int L, int R)[] Shins = [("pza_stobe_part_shin_l.mesh", "pza_stobe_part_shin_r.mesh", 10, 13)];

    public const string Core = "pza_stobe_part_reactor.mesh", ThrusterL = "pza_stobe_part_thruster_l.mesh", ThrusterR = "pza_stobe_part_thruster_r.mesh",
        FieldGun = "pza_stobe_part_fieldgun.mesh", FieldBarrel = "pza_stobe_part_fieldgun_barrel.mesh", Howitzer = "pza_stobe_part_howitzer.mesh", HowitzerBarrel = "pza_stobe_part_howitzer_barrel.mesh";

    /// <summary>The bulb of his core in the torso's own axes, and how big its glow is (units at 1.0x). His own core glows at (0, 122, 60), 24 wide.</summary>
    public static readonly Vector3 CoreAt = new(0f, 46f, 82f);
    public const float CoreGlow = 17f;

    /// <summary>The thrusters: how big against the older boosters, their mount, the axis over it.</summary>
    public const float ThrusterSize = 0.74f, ThrusterAxis = 66f;

    /// <summary>The bore's height over the forearm, where the barrel ends and how far it slides back at a shot, on the left (field gun) and right (howitzer).</summary>
    public static (float Axis, float MuzzleZ, float Slide) Gun(bool left) => left ? (32f, 213f, 17f) : (43.5f, 214f, 20f);

    /// <summary>The body mesh a plate's part index stands for (Behemoths.BuildParts' order; only the ones that carry plates).</summary>
    public static string PartMesh(int part) => part switch
    {
        1 => BehemothRig.Torso, 3 => BehemothRig.UpperArmL, 6 => BehemothRig.UpperArmR,
        9 => BehemothRig.ThighL, 10 => BehemothRig.ShinL, 12 => BehemothRig.ThighR, 13 => BehemothRig.ShinR, _ => "",
    };

    /// <summary>The same part with the rust-tan skin: every pza_behemoth_ mesh has a twin (tools/art/parts_out.py; mod/build.ps1 checks it).</summary>
    public static string Skin(string mesh) => mesh.StartsWith("pza_behemoth_", StringComparison.Ordinal) ? string.Concat("pza_canonbody_", mesh.AsSpan(13)) : mesh;
}
