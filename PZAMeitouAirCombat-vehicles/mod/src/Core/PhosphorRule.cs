// Stobe's Foundry by PZA: white phosphorus, the rules (pure, no game types). Author: PZA. Licence: GPLv3 or later.
// 0.24.0 (user 2026-12-23: "Stobe's Foundry needs a white phosphor attack next"). A shell bursts in the air over its target and throws
// burning pieces out in an umbrella; each falls on its own arc, trailing white smoke, and where it lands the ground burns for a while.
// It burns people (the game's own burning rule), not walls: an incendiary, no blast.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

public static class PhosphorRule
{
    /// <summary>Pieces a burst throws, the height of the burst over the ground (u), the carrier shell's speed (u/s).</summary>
    public const int Pieces = 60;   // 0.25.1: was 28 (the user's picture: a dense rain of small pieces)
    public const float BurstHeight = 420f, ShellSpeed = 700f;
    /// <summary>A piece's speed out of the burst (u/s, slowest to fastest), how fast the air stops its sideways flight (1/s).</summary>
    public const float SpeedMin = 70f, SpeedMax = 230f, Drag = 0.45f;
    /// <summary>A burning patch: its radius and reach up and down (u), how long it burns (s), how long it takes to catch and to die (s), how
    /// hard it burns at its strongest (the game's burning rate; the missile aftermath's fires are 3.5).</summary>
    public const float PatchRadius = 34f, PatchTall = 70f, PatchLife = 40f, Catch = 1.2f, Die = 8f, BurnStrength = 4.5f;
    /// <summary>The longest a piece can fly before it is dropped (s): a guard, they land in about five.</summary>
    public const float MaxFlight = 20f;

    static uint Mix(uint h)
    {
        h ^= h >> 16; h *= 0x7feb352du; h ^= h >> 15; h *= 0x846ca68bu; h ^= h >> 16;
        return h;
    }

    /// <summary>Piece <paramref name="i"/>'s velocity out of a burst with <paramref name="seed"/>: spread evenly round the compass (the golden
    /// angle), each a little off, thrown between 25 degrees down and 40 degrees up; the upward ones are the slow ones, so the shape is an umbrella.</summary>
    public static Vector3 Launch(int i, uint seed)
    {
        uint h = Mix(seed ^ (uint)(i * 2654435761u)), h2 = Mix(h + 0x9e3779b9u);
        float a = i * 2.39996323f + ((h & 0xffff) / 65536f - 0.5f) * 0.5f;
        float u = ((h >> 16) & 0xffff) / 65536f, w = (h2 & 0xffff) / 65536f;
        float elev = (-25f + 65f * u) * MathF.PI / 180f;
        float speed = SpeedMin + (SpeedMax - SpeedMin) * (0.35f + 0.65f * w) * (1f - 0.45f * u);
        float c = MathF.Cos(elev);
        return new Vector3(MathF.Cos(a) * c, MathF.Sin(elev), MathF.Sin(a) * c) * speed;
    }

    /// <summary>One step of a piece's flight: gravity, and the air stopping its sideways flight.</summary>
    public static (Vector3 Pos, Vector3 Vel) Fly(Vector3 pos, Vector3 vel, float dt)
    {
        if (!(dt > 0f) || !float.IsFinite(dt)) return (pos, vel);
        float keep = MathF.Exp(-Drag * dt);
        vel = new Vector3(vel.X * keep, vel.Y - 98.1f * dt, vel.Z * keep);
        return (pos + vel * dt, vel);
    }

    /// <summary>How hard a patch burns at <paramref name="age"/> s: 0 before it lands and after its life, 1 at its strongest.</summary>
    public static float Burn(float age) =>
        !(age >= 0f) || age >= PatchLife ? 0f : MathF.Min(MathF.Min(1f, age / Catch), MathF.Min(1f, (PatchLife - age) / Die));

    /// <summary>Whether <paramref name="p"/> stands in the patch at <paramref name="at"/>.</summary>
    public static bool In(Vector3 at, Vector3 p)
    {
        float dx = p.X - at.X, dz = p.Z - at.Z;
        return dx * dx + dz * dz <= PatchRadius * PatchRadius && MathF.Abs(p.Y - at.Y) <= PatchTall;
    }
}
