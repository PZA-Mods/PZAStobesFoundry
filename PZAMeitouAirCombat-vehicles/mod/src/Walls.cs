// Stobe's Foundry by PZA: buildings' walls for the guns. Author: PZA. Licence: GPLv3 or later.
// 0.14.1 (user 2026-12-12: "I'm firing at the gates with a field gun and it's seemingly doing nothing"): the hand sight and the shells knew only
// the ground, so a sight on a gate found no ground point (the shell fired along the sight and fell short or sailed over), and a shell passed
// through walls and burst on the ground behind them (13-17 m from the gate in the log). Both now meet the first building collision along their
// line: the triangles Meitou's public IRagdollEnvironment.Buildings hands out (CombatSystem.Buildings: the same collision its bolts strike),
// in pieces of Chunk units, crossed by AirMath.SegmentTriangle. Simulation thread only (one reused list); -1 while the collision is still being read.
using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Combat;

namespace PZA.AirCombat.Meitou;

static class Walls
{
    /// <summary>The length (u) of one query box along a line.</summary>
    const float Chunk = 150f;
    /// <summary>The longest line tested (u); past it, no wall.</summary>
    const float MaxLength = 6000f;
    static readonly List<Vector3> s_tris = [];

    /// <summary>The fraction of <paramref name="seg"/> from <paramref name="from"/> where it first meets a building's collision, -1 for none.</summary>
    public static float Hit(World world, Vector3 from, Vector3 seg) => Hit(world, from, seg, out _);

    /// <summary>As above; <paramref name="unread"/>: some of the collision along it is still being read, so "no wall" is not certain.</summary>
    public static float Hit(World world, Vector3 from, Vector3 seg, out bool unread)
    {
        unread = false;
        if (!AirMath.Ok(from) || !AirMath.Ok(seg)) return -1f;
        float length = seg.Length();
        if (!(length > 1e-3f) || length > MaxLength || world.SystemOf<CombatSystem>()?.Buildings is not { } env) return -1f;
        int pieces = Math.Max(1, (int)MathF.Ceiling(length / Chunk));
        for (int k = 0; k < pieces; k++)
        {
            float t0 = k / (float)pieces, t1 = (k + 1) / (float)pieces;
            Vector3 a = from + seg * t0, b = from + seg * t1;
            s_tris.Clear();
            try
            {
                if (!env.Buildings(Vector3.Min(a, b) - Vector3.One, Vector3.Max(a, b) + Vector3.One, s_tris)) { unread = true; Counters.Add("walls.reading"); }
            }
            catch (Exception e)
            {
                Log.Exception("walls", e);
                return -1f;
            }
            float best = float.PositiveInfinity;
            for (int i = 0; i + 2 < s_tris.Count; i += 3)
            {
                float t = AirMath.SegmentTriangle(from, seg, s_tris[i], s_tris[i + 1], s_tris[i + 2]);
                if (t >= 0f && t < best) best = t;
            }
            // a crossing found in this piece's box may lie past the piece (a big triangle): the nearest one up to this piece's end wins
            if (best <= t1) return best;
        }
        return -1f;
    }
}
