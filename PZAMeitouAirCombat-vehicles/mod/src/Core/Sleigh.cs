// Stobe's Foundry by PZA: Christmas mode's date rule and the sleigh that flies in place of a missile. Author: PZA. Licence: GPLv3 or later.
// 0.31.0 (user 2026-12-25: "a coded thing that goes off on 12/31/2026 based off time zone", "toggleable but on"). Looks only: nothing here
// reaches the world's state, so it may read the player's own clock. Pure (the fuzz checks it).
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>The Christmas switch: Auto follows the calendar.</summary>
public enum Christmas : byte { Auto, On, Off }

public static class Sleigh
{
    /// <summary>pza_santa_sleigh.mesh (tools/art/build_sleigh_missile.py): the lamp of Rudolph's nose, and the sleigh's back behind its middle (u).</summary>
    public static readonly Vector3 Nose = new(0f, 3.574f, 11.076f);
    public const float Tail = 11.4f;
    /// <summary>The full model up to this many of its own sizes from the camera, and for this many sleighs at once; the simple one after that.</summary>
    public const float NearSizes = 250f;
    public const int NearMost = 6;

    /// <summary>Auto: all of December by the player's own clock and time zone, off once December 31 is over, back the next December; never while Christmas is off in
    /// Meitou itself (<paramref name="meitouOff"/>). On and Off are the player's own choice.</summary>
    public static bool Festive(Christmas choice, DateTime local, bool meitouOff) => choice == Christmas.On || choice == Christmas.Auto && local.Month == 12 && !meitouOff;

    /// <summary>Where the sleigh is drawn: Rudolph first along the flight, runners down whatever way it flies. Straight up or down: its back to the south.</summary>
    public static Matrix4x4 Pose(Vector3 at, Vector3 dir, float scale)
    {
        float l = dir.Length();
        var f = float.IsFinite(l) && l > 1e-6f ? dir / l : Vector3.UnitZ;
        var side = new Vector3(f.Z, 0f, -f.X);   // up x forward
        float flat = side.Length();
        side = flat > 1e-3f ? side / flat : Vector3.UnitX;
        var up = Vector3.Normalize(Vector3.Cross(f, side));
        side = Vector3.Cross(up, f);
        side *= scale; up *= scale; f *= scale;
        return new Matrix4x4(side.X, side.Y, side.Z, 0f, up.X, up.Y, up.Z, 0f, f.X, f.Y, f.Z, 0f, at.X, at.Y, at.Z, 1f);
    }

    /// <summary>True: draw the full model. <paramref name="drawn"/>: how many full ones this frame has already.</summary>
    public static bool Full(float distance, float scale, int drawn) => drawn < NearMost && distance <= NearSizes * scale;
}
