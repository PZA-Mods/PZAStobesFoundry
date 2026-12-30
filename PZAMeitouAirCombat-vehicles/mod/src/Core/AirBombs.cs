// Stobe's Foundry by PZA: a bomber's bombs and the gun in every craft's tail, the pure rules (2026-12-25). Author: PZA. Licence: GPLv3 or later.
// User 2026-12-25: "add the Leviathan's bombs and rear gun next". Flight plan, "The bomber: Leviathan":
//   a bomb    leaves with the craft's velocity and falls freely (AirMath.ShellAt; no drag, so the sight and the fall agree exactly);
//   the rack  a tap drops one; held, the rest follow Spacing apart along the ground, each let go at its own moment inside the tick;
//   the sight where a bomb let go now would meet the ground;
//   the gunner looks after the tail by itself: the nearest flyer it can lead inside its cone and range, in bursts, its aim turning at Turn.
// World units (10 to the metre), seconds. No game types, no Random, no clock.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>A craft's bombs: how many, where they leave (craft axes; left and right by turns) and where the bomb sight looks from.</summary>
public sealed record BombLoad(int Count, Vector3 Bay, Vector3 Eye)
{
    public ShellSpec Spec { get; init; } = AirBombs.Bomb;
    /// <summary>It hangs outside, where everybody sees it.</summary>
    public bool Hung { get; init; }
}

/// <summary>A gun looking back: its guns (Converge unused) and the middle of its muzzles.</summary>
public sealed record RearGun(GunSet Guns, Vector3 At);

/// <summary>What is left in the rack, and when the next one falls.</summary>
public struct BombRack
{
    /// <summary>Units between the bombs of a stick; seconds a press must last before the second falls; seconds to load again once empty.</summary>
    public const float Spacing = 140f, Pause = 0.25f, Load = 60f;
    /// <summary>How much faster everything aboard is loaded with a second person in the craft.</summary>
    public const float Hands = 1.5f;
    public int Left;
    public float Cool, Rearm;
    public bool Held;

    /// <summary>One tick: the moments inside it (s from its start) at which a bomb is let go are written to <paramref name="at"/>; how many.</summary>
    public int Step(bool held, int full, float speed, float dt, Span<float> at, bool crewed = false)
    {
        if (Rearm > 0)
        {
            Rearm = MathF.Max(0f, Rearm - dt * (crewed ? Hands : 1f));
            if (Rearm <= 0) Left = full;
        }
        if (!held || Left <= 0) { Held = held && Held; return 0; }
        bool first = !Held;
        if (first) (Held, Cool) = (true, 0f);
        int n = 0;
        while (Cool < dt && Left > 0 && n < at.Length)
        {
            at[n++] = MathF.Max(0f, Cool);
            Left--;
            Cool += first ? Pause : Spacing / MathF.Max(speed, 200f);
            first = false;
        }
        Cool -= dt;
        if (Left == 0) Rearm = Load;
        return n;
    }
}

public static class AirBombs
{
    /// <summary>Its burst's own look and sound (2026-12-26; it was a howitzer shell's), and how far beyond its fire the wave throws people (radii).</summary>
    public const byte Fx = 33;
    public const float Wave = 2.2f;
    /// <summary>A 200 kg bomb: a third above the big IED (150 u, 160), far under the missile (600 u, 420). It bursts on what it strikes first. User 2026-12-26: "dropping
    /// the bombs, so far, hasn't felt impactful ... I'd expect more from StobesFoundry" (it was 120 u, 180).</summary>
    public static readonly ShellSpec Bomb = new() { Speed = 0f, Fuse = 0f, BlastRadius = 180f, Damage = 210f, Spread = 0f, Life = 40f, Name = "bomb", BurstFx = Fx, GroundFx = Fx };

    /// <summary>A 500 lb bomb, the one a fighter carries: a fifth wider and stronger than the bomber's (2026-12-26). The same name, burst and sounds.</summary>
    public static readonly ShellSpec Big = Bomb with { BlastRadius = 215f, Damage = 270f };

    /// <summary>Where a bomb let go at <paramref name="from"/> with <paramref name="vel"/> meets the ground, and after how long; null: not within its life.</summary>
    public static (Vector3 At, float Time)? Fall(Vector3 from, Vector3 vel, Func<float, float, float> ground)
    {
        if (!AirMath.Ok(from) || !AirMath.Ok(vel)) return null;
        const float step = 1f / 15;
        float a = 0f;
        bool Under(float t)
        {
            var p = AirMath.ShellAt(from, vel, t);
            return p.Y <= ground(p.X, p.Z);   // no ground known (NaN): not under it
        }
        for (int k = 1; k * step <= Bomb.Life; k++)
        {
            float b = k * step;
            if (!Under(b)) { a = b; continue; }
            for (int i = 0; i < 12; i++) { float m = (a + b) / 2; if (Under(m)) b = m; else a = m; }
            return (AirMath.ShellAt(from, vel, b), b);
        }
        return null;
    }
}

/// <summary>The rear gunner's state: where the gun points (craft axes), its rounds, and the burst it is in.</summary>
public struct RearGunner
{
    /// <summary>The cone round straight back and the turn rate (rad, rad/s), how near the lead the aim must be to fire (rad), the farthest target (u), the burst and the break (s).</summary>
    public const float Cone = 1.0f, Turn = 1.6f, Close = 0.03f, Range = 5000f, Burst = 1.2f, Break = 0.8f;
    /// <summary>With somebody at the gun: turn rate, reach, and the scatter's share.</summary>
    public const float TurnCrewed = 2.6f, RangeCrewed = 6000f, ScatterCrewed = 0.55f;
    public Vector3 Aim;
    public float Cool, Clock, Rearm;
    public int Rounds;
    public long Shots;

    /// <summary>One tick of looking and turning; true: the trigger is down, <see cref="Aim"/> is the way.</summary>
    public bool Look(Vector3 at, Quaternion turn, Vector3 own, List<(Vector3 At, Vector3 Vel)> foes, GunSet g, float dt, bool crewed = false)
    {
        if (!AirMath.Ok(Aim) || Aim.LengthSquared() < 0.5f) Aim = -Vector3.UnitZ;
        var back = Quaternion.Conjugate(turn);
        Vector3? want = null;
        float near = crewed ? RangeCrewed : Range;
        foreach (var f in foes)
        {
            float d = Vector3.Distance(f.At, at);
            if (!(d < near) || AirGuns.Lead(at, own, f.At, f.Vel, g.Speed, g.Life) is not { } lead) continue;
            var dir = Vector3.Transform(lead.Dir, back);
            if (AirMath.Angle(-Vector3.UnitZ, dir) > Cone) continue;
            (near, want) = (d, dir);
        }
        Aim = Toward(Aim, want ?? -Vector3.UnitZ, (crewed ? TurnCrewed : Turn) * dt);
        if (want is not { } w || AirMath.Angle(Aim, w) > Close) { Clock = 0f; return false; }
        Clock = (Clock + dt) % (Burst + Break);
        return Clock <= Burst;
    }

    /// <summary>A direction turned towards another by at most <paramref name="most"/> rad.</summary>
    public static Vector3 Toward(Vector3 from, Vector3 to, float most)
    {
        float angle = AirMath.Angle(from, to);
        if (!(angle > most)) return Vector3.Normalize(to);
        var axis = Vector3.Cross(from, to);
        if (axis.LengthSquared() < 1e-10f) axis = Vector3.Cross(from, MathF.Abs(from.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX);
        return Vector3.Normalize(Vector3.Transform(from, Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), most)));
    }
}

/// <summary>
/// Which falling bombs are heard whistling. One that has begun keeps its voice until its blast is heard: not taken by a nearer one, and not stopped where it lands
/// while the sound of the blast is still on its way (user: "yes but it gets cut off"). The nearest get the free voices.
/// </summary>
public sealed class BombWhistles
{
    public const int Most = 4;
    /// <summary>No blast of a bomb is heard later than this (s): from farther off it is silent.</summary>
    public const float Latest = BlastSound.Silent * BlastSound.BombReach / BlastSound.SpeedOfSound;

    /// <summary>Who hears the whistle (2026-12-26, user: "not a huge fan of the falling bombs weird high pitch siren"): people on the ground this near where it lands (u), in
    /// its last seconds; nobody in the air. It follows the made whistle's fall, but deeper (Hertz).</summary>
    public const float NearFall = 2500f, LastSeconds = 3f, LowHertz = 260f, HertzSpan = 480f;

    /// <summary>How loud (0..1) for an ear at <paramref name="ear"/>; <paramref name="eta"/>: seconds until it lands (0: it has), NaN: not known.</summary>
    public static float Loud(Vector3 lands, float eta, Vector3 ear, bool aloft)
    {
        float far = Vector3.Distance(lands, ear);
        if (aloft || !float.IsFinite(far) || !(eta >= 0 && eta < LastSeconds)) return 0f;
        return Math.Clamp(1f - far / NearFall, 0f, 1f) * Math.Clamp((LastSeconds - eta) / 1.2f, 0f, 1f);
    }

    /// <summary>The roar of a bomb's last moments (plane_bomb_rush.wav) ends as its blast is heard: it begins this long before (s), for one landing within RushNear (u),
    /// and no sooner than RushGap (s) after the last one's: a stick shares one.</summary>
    public const float Rush = 1.3f, RushNear = 3000f, RushGap = 0.5f;

    /// <summary>One heard: where it is or landed, how fast it falls or fell (0..1), the seconds until its blast is heard once it has landed (null: still falling), and
    /// how far into the roar to begin it now (s; null: not now).</summary>
    public readonly record struct Voice(int Id, Vector3 At, float Falls, float? Left, float? Roar = null);

    readonly List<Voice> _now = [];
    readonly HashSet<int> _roared = [];
    float _sinceRoar = 99f;

    /// <summary>Asked every frame with every bomb in the air and the seconds until it lands (NaN: not known); <paramref name="own"/>: the ear's velocity;
    /// <paramref name="dt"/>: the game's seconds since the last one (0 in a pause); <paramref name="pace"/>: game seconds to one second of a recording.</summary>
    public IReadOnlyList<Voice> Next(IReadOnlyList<(int Id, Vector3 At, Vector3 Vel, float Lands)> air, Vector3 ear, Vector3 own, float dt, float pace = 1f)
    {
        if (!(dt >= 0) || !float.IsFinite(dt)) dt = 0;
        if (!(pace > 0) || !float.IsFinite(pace)) pace = 1f;
        _sinceRoar = MathF.Min(_sinceRoar + dt / pace, 99f);
        static float Falls(float down) => float.IsFinite(down) ? Math.Clamp(down / 1500f, 0f, 1f) : 0f;
        var falling = new Dictionary<int, (Vector3 At, float Down)>();
        foreach (var b in air) if (AirMath.Ok(b.At)) falling[b.Id] = (b.At, -b.Vel.Y);
        for (int i = _now.Count - 1; i >= 0; i--)
        {
            var v = _now[i];
            if (falling.Remove(v.Id, out var b)) { _now[i] = new(v.Id, b.At, Falls(b.Down), null); continue; }
            float far = Vector3.Distance(v.At, ear) / 10f / BlastSound.SpeedOfSound;
            float left = v.Left is { } l ? l - dt : float.IsFinite(far) ? Math.Min(far, Latest) : 0f;
            if (left > 0) _now[i] = v with { Left = left, Roar = null }; else { _now.RemoveAt(i); _roared.Remove(v.Id); }
        }
        if (falling.Count > 0 && _now.Count < Most)
            foreach (var (id, b) in falling.OrderBy(b => Vector3.DistanceSquared(b.Value.At, ear)).ThenBy(b => b.Key).Take(Most - _now.Count))
                _now.Add(new(id, b.At, Falls(b.Down), null));
        if (dt <= 0 || _sinceRoar < RushGap) return _now;
        for (int i = 0; i < _now.Count; i++)
        {
            var v = _now[i];
            if (_roared.Contains(v.Id)) continue;
            // the blast is heard late by the distance the ear will have from it then
            float? heard = v.Left;
            var lands = v.At;
            if (heard is null)
            {
                var b = air.First(b => b.Id == v.Id);
                if (!(b.Lands >= 0) || !float.IsFinite(b.Lands) || !AirMath.Ok(b.Vel)) continue;
                lands = AirMath.ShellAt(b.At, b.Vel, b.Lands);
                heard = b.Lands + Vector3.Distance(lands, ear + (AirMath.Ok(own) ? own * b.Lands : default)) / 10f / BlastSound.SpeedOfSound;
            }
            if (!(Vector3.Distance(lands, ear) < RushNear) || !(heard <= Rush * pace)) continue;
            _roared.Add(v.Id);
            float late = Rush - heard.Value / pace;
            if (late > 0.7f * Rush) continue;   // known too late: the end of it alone would be a bang of its own
            _now[i] = v with { Roar = MathF.Max(late, 0f) };
            _sinceRoar = 0f;
            break;
        }
        return _now;
    }

    public void Clear() { _now.Clear(); _roared.Clear(); _sinceRoar = 99f; }
}
