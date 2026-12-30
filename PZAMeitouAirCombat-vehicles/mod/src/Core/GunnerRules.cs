// Stobe's Foundry by PZA: how a gunner who is not a machine aims (2026-12-28). Author: PZA. Licence: GPLv3 or later.
// User 2026-12-27: "not AI aim hack accurate, like, same problems the player might have accurate". Used by the roaming Behemoth (Roamer.cs).
// He sees late, guesses how far and how fast, leads by the guess, and his hand and the gun spread add to it. Each miss makes the guess better, down to
// Floor of the first error and no further; a target that turns, or that he loses, starts him over. The hit shares are in tests/maths/behemoth_aim.py.
// World units (10 to the metre), seconds. No game types, no Random, no clock.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

public enum GunnerSkill { Green, Steady, Veteran, Custom }

/// <summary>Late: seconds he sees behind. Range, Speed: how wrong the guesses are (1 = 100 %, one standard deviation). Spread: hand and gun (rad).
/// Better: what one miss leaves of the error.</summary>
public readonly record struct GunnerHand(float Late, float Range, float Speed, float Spread, float Better);

public static class GunnerRules
{
    public const float Floor = 0.7f, MaxLate = 2f, LostAfter = 4f, Turned = 40f;

    public static GunnerHand Of(GunnerSkill s, double late, double range, double speed, double spread) => s switch
    {
        GunnerSkill.Green => new(1.2f, .18f, .45f, .022f, .85f),
        GunnerSkill.Veteran => new(.5f, .08f, .25f, .011f, .75f),
        GunnerSkill.Custom => new(In(late, 0, MaxLate, .8f), In(range / 100, 0, .5, .12f), In(speed / 100, 0, 1, .35f), In(spread / 100, 0, .1, .016f), .8f),
        _ => new(.8f, .12f, .35f, .016f, .80f),
    };

    static float In(double v, double lo, double hi, float bad) => double.IsFinite(v) ? (float)Math.Clamp(v, lo, hi) : bad;

    /// <summary>What is left of the first error after that many misses.</summary>
    public static float Left(GunnerHand h, int misses) => MathF.Max(Floor, MathF.Pow(Math.Clamp(h.Better, 0f, 1f), Math.Clamp(misses, 0, 50)));

    /// <summary>Where he points. <paramref name="seen"/> and <paramref name="vel"/> are what he saw Late seconds ago; g1..g4 are normal draws.
    /// On the ground a wrong distance puts the shell short or long; in the air it makes the lead wrong.</summary>
    public static Vector3 Aim(GunnerHand h, int misses, Vector3 muzzle, Vector3 seen, Vector3 vel, float shellSpeed, bool air, float g1, float g2, float g3, float g4)
    {
        var to = seen - muzzle;
        var flat = new Vector3(to.X, 0f, to.Z);
        float far = to.Length(), across = flat.Length();
        if (!AirMath.Ok(seen) || !AirMath.Ok(muzzle) || far < 1f || across < 1f || !(shellSpeed > 1f)) return seen;
        if (!AirMath.Ok(vel)) vel = default;
        float left = Left(h, misses), guess = Math.Clamp(1f + D(g1) * h.Range * left, 0.3f, 2f);
        var lead = vel * (1f + D(g2) * h.Speed * left) * (h.Late + far * guess / shellSpeed);
        var dir = flat / across;
        var side = new Vector3(dir.Z, 0f, -dir.X);
        var at = seen + lead + side * (D(g3) * h.Spread * far);
        return air ? at + new Vector3(0f, D(g4) * h.Spread * far, 0f) : at + dir * (across * (guess - 1f) + D(g4) * h.Spread * far);
    }

    static float D(float g) => float.IsFinite(g) ? Math.Clamp(g, -3f, 3f) : 0f;

    /// <summary>Two even draws (0..1) to one normal one.</summary>
    public static float Normal(float a, float b) => MathF.Sqrt(-2f * MathF.Log(MathF.Max(a, 1e-6f))) * MathF.Cos(2f * MathF.PI * b);
}

/// <summary>What the gunner has seen of one target: a place for each tick, the last one again while he cannot see it.</summary>
public sealed class GunnerTrack
{
    const int Size = 80, Rate = 30, Over = 9;
    readonly Vector3[] _at = new Vector3[Size];
    int _n, _hidden;
    Vector3 _shotVel;
    bool _shot;
    public int Misses { get; private set; }
    public bool Any => _n > 0;
    public bool Lost => _hidden > GunnerRules.LostAfter * Rate;
    public Vector3 Last => _n > 0 ? _at[(_n - 1) % Size] : default;

    public void Clear() { _n = _hidden = Misses = 0; _shot = false; }

    public void Look(Vector3 at, bool sees)
    {
        if (!AirMath.Ok(at)) sees = false;
        if (!sees && _n == 0) return;
        if (sees && _hidden > Rate / 2) Misses = 0;
        _hidden = sees ? 0 : _hidden + 1;
        var now = sees ? at : Last;
        _at[_n % Size] = now;
        _n++;
        if (_n >= Size * 1000) _n = Size + _n % Size;   // the ring goes on, the number stays small
    }

    static int Ticks(GunnerHand h) => Math.Clamp((int)MathF.Round(h.Late * Rate), 0, Size - Over - 2);

    /// <summary>He has watched it for his reaction time.</summary>
    public bool Ready(GunnerHand h) => _n > Ticks(h) + Over;

    public (Vector3 At, Vector3 Vel) Seen(GunnerHand h)
    {
        if (_n == 0) return default;
        int back = Math.Min(Ticks(h), _n - 1), was = Math.Min(back + Over, _n - 1);
        var at = _at[(_n - 1 - back) % Size];
        return (at, was > back ? (at - _at[(_n - 1 - was) % Size]) * ((float)Rate / (was - back)) : default);
    }

    /// <summary>He fires: a target that moves another way than at his last shot starts him over.</summary>
    public int Fires(Vector3 vel)
    {
        if (_shot && Vector3.Distance(vel, _shotVel) > GunnerRules.Turned) Misses = 0;
        (_shot, _shotVel) = (true, vel);
        return Misses++;
    }
}
