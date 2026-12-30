// Stobe's Foundry by PZA: rockets under a craft's wings, and which of its stores the pilot lets go (2026-12-26). Author: PZA. Licence: GPLv3 or later.
// User 2026-12-26, of the Blood Spider: "the only thing its missing is rockets or a slot for a 500lb".
//   a rocket  leaves its rail with the craft's velocity plus Speed along the sight line, then flies the exact parabola (as the rounds and the bombs do), so the mark on the
//             ground is where it lands; bursts on what it meets first;
//   the rack  a press lets a pair go, one from each wing; held, the next pairs follow;
//   the pick  one button for rockets and bomb, another says which; an empty rack hands over to the other, but never while the button is down.
// World units (10 to the metre), seconds. No game types, no Random, no clock.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>A craft's rockets: how they fly (as a gun each rail of which holds one round; its Damage is the blast's) and the rails in the order they are used, in pairs
/// left and right (craft axes, a rocket's middle).</summary>
public sealed record RocketLoad(GunSet Fly)
{
    public Vector3[] Rails => Fly.Muzzles;
    public static RocketLoad On(params Vector3[] rails) => new(new GunSet("rockets", rails, AirRockets.Speed, 1f, 1, AirRockets.Rocket.Damage, AirRockets.Rocket.Spread, 6000f, AirRockets.Rocket.Life));
}

public static class AirRockets
{
    /// <summary>What the motor adds to the craft's own speed (u/s): 420 m/s.</summary>
    public const float Speed = 4200f;
    /// <summary>A 12.7 cm rocket: a hair under a howitzer shell in width (90 u, 130). Its name begins with "rocket": its kills are the rockets'.</summary>
    public static readonly ShellSpec Rocket = new() { Speed = Speed, Fuse = 12f, BlastRadius = 75f, Damage = 125f, Spread = 0.004f, Life = 5f, Name = "rocket from an aircraft", FiredFx = 3, BurstFx = 1, GroundFx = 1 };

    /// <summary>Which store the button lets go after this frame: true the rockets, false the bomb.</summary>
    public static bool Pick(bool rockets, bool asked, bool held, int left, int bombs)
    {
        if (held) return rockets;
        if (asked) rockets = !rockets;
        return rockets ? left > 0 || bombs <= 0 : bombs <= 0 && left > 0;
    }
}

/// <summary>What hangs under the wings still, and when the next pair goes.</summary>
public struct RocketRack
{
    /// <summary>Seconds a press must last before the second pair goes, between the pairs after that, and to load again once empty.</summary>
    public const float Pause = 0.35f, Every = 0.2f, Load = 60f;
    public int Left;
    public float Cool, Rearm;
    public bool Held;

    /// <summary>One tick: how many go now (a pair, or none).</summary>
    public int Step(bool held, int full, float dt, bool crewed = false)
    {
        if (Rearm > 0)
        {
            Rearm = MathF.Max(0f, Rearm - dt * (crewed ? BombRack.Hands : 1f));
            if (Rearm <= 0) Left = full;
        }
        if (!held || Left <= 0) { Held = held && Held; return 0; }
        bool first = !Held;
        if (!first && (Cool -= dt) > 0) return 0;
        (Held, Cool) = (true, first ? Pause : Every);
        int n = Math.Min(2, Left);
        Left -= n;
        if (Left == 0) Rearm = Load;
        return n;
    }
}
