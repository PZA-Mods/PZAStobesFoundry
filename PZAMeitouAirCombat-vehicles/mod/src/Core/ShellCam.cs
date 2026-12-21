// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// 0.5.1: the shell camera's rules (pure; the fuzz target cam.pick). Which shot the camera follows: a player's new shot of an allowed kind,
// only while the camera is free and the cool-down has passed; and where the followed shot is between two snapshots.
// Time (the brief: slow "about the last second before a burst / impact"): Eta works out the game seconds a shot has left (its timer, the ground
// along its arc, its life; a rocket's closing on its target), SlowNow says when PZA's SlowMo is asked to slow: the last SlowLast game seconds
// and the linger on the burst.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>Which shots the camera follows: none, the big ones (rockets, stones, field gun and howitzer shells), or flak as well.</summary>
public enum CamMode : byte { Off, Big, All }

public static class ShellCamCore
{
    /// <summary>The player's choice: Settings > Mods ("Follow your shots", off by default; "Follow flak too"), or the console's
    /// "air cam off|big|all" for a test. Off until the player switches it on.</summary>
    public static volatile CamMode Mode = CamMode.Off;
    /// <summary>Game seconds before a burst or a landing that PZA's SlowMo is asked to slow time (and through the linger on it).</summary>
    public const float SlowLast = 1f;
    /// <summary>The longest look ahead of Eta, game seconds (a howitzer's whole arc fits).</summary>
    public const float EtaMax = 30f;
    /// <summary>Eta's coarse step along the arc (game seconds) and the halvings that refine a crossing (0.2 / 2^7 = 1.6 ms).</summary>
    public const float EtaStep = 0.2f;
    const int EtaHalvings = 7;

    /// <summary>The mode for the two settings.</summary>
    public static CamMode ModeFor(bool follow, bool flak) => !follow ? CamMode.Off : flak ? CamMode.All : CamMode.Big;

    /// <summary>
    /// Game seconds until a shell at <paramref name="p"/> moving at <paramref name="v"/> under <paramref name="g"/> first goes under the ground
    /// (<paramref name="under"/>), or <paramref name="limit"/> (its timer or its life) if sooner. Walks the arc in EtaStep steps and halves the
    /// step that crosses; a crossing is never reported early (any reported time is at or after a real one). NaN for a non-finite shell;
    /// 0 when it is under the ground already.
    /// </summary>
    public static float Eta(Vector3 p, Vector3 v, Vector3 g, float limit, Func<Vector3, bool> under)
    {
        if (!AirMath.Ok(p) || !AirMath.Ok(v) || !AirMath.Ok(g)) return float.NaN;
        limit = float.IsFinite(limit) ? Math.Clamp(limit, 0f, EtaMax) : EtaMax;
        if (under(p)) return 0f;
        Vector3 At(float t) => p + v * t + g * (0.5f * t * t);
        float lo = 0f;
        while (lo < limit)
        {
            float hi = Math.Min(lo + EtaStep, limit);
            if (under(At(hi)))
            {
                for (int i = 0; i < EtaHalvings; i++)
                {
                    float mid = 0.5f * (lo + hi);
                    if (under(At(mid))) hi = mid; else lo = mid;
                }
                return hi;
            }
            lo = hi;
        }
        return limit;
    }

    /// <summary>A rocket's game seconds to its target: the distance over the closing speed (0 or less: NaN, it is not closing), at most
    /// <paramref name="limit"/> (its life left).</summary>
    public static float Closing(Vector3 p, Vector3 v, Vector3 target, Vector3 targetVel, float limit)
    {
        if (!AirMath.Ok(p) || !AirMath.Ok(v) || !AirMath.Ok(target) || !AirMath.Ok(targetVel)) return float.NaN;
        var d = target - p;
        float dist = d.Length();
        if (dist < 1e-3f) return 0f;
        float closing = Vector3.Dot(v - targetVel, d / dist);
        if (!(closing > 1e-3f)) return float.NaN;
        float t = dist / closing;
        return float.IsFinite(limit) ? Math.Clamp(t, 0f, Math.Max(0f, limit)) : t;
    }

    /// <summary>Whether time is slowed now for the followed shot: only with the setting on; while the shot flies, once it has
    /// SlowLast game seconds or less left (an unknown Eta never slows); once it is gone, through the camera's linger on the burst.</summary>
    public static bool SlowNow(bool slowOn, bool gone, float eta) =>
        slowOn && (gone || (float.IsFinite(eta) && eta <= SlowLast));
    /// <summary>Real seconds after a follow ends before the next one may start.</summary>
    public const double Cooldown = 8.0;

    public static CamMode? Parse(string s) => s switch { "off" => CamMode.Off, "big" or "on" => CamMode.Big, "all" => CamMode.All, _ => null };

    public static string Describe(CamMode m) => m switch
    {
        CamMode.Off => "off",
        CamMode.Big => "big (rockets, stones, field gun and howitzer shells; not flak)",
        _ => "all (flak too)",
    };

    /// <summary>Kind 0 is flak, 1 a rocket, 2 a stone or an artillery shell (Dot.Kind).</summary>
    public static bool Allowed(CamMode mode, byte kind) => mode switch
    {
        CamMode.Big => kind is 1 or 2,
        CamMode.All => kind is 0 or 1 or 2,
        _ => false,
    };

    /// <summary>
    /// The shot to follow now (null: none) and the highest shot number seen (every shot, so one fired while the camera was busy is never
    /// picked late). A pick is a player's shot newer than <paramref name="lastSeen"/>, of an allowed kind, at a finite place and velocity;
    /// the newest such. None while <paramref name="busy"/> (any caller holds the camera), before <paramref name="readyAt"/>, or with the
    /// mode Off.
    /// </summary>
    public static (int? Id, int LastSeen) Pick(IReadOnlyList<Dot> dots, int lastSeen, double now, double readyAt, bool busy, CamMode mode, bool missiles = false)
    {
        int seen = lastSeen;
        int? pick = null;
        // 0.17.1: a ballistic missile (Round 4) is followed with its own setting, whatever the shots' mode
        bool free = (mode != CamMode.Off || missiles) && !busy && now >= readyAt;
        foreach (var d in dots)
        {
            if (d.Id <= lastSeen) continue;
            if (d.Id > seen) seen = d.Id;
            if (!free || !d.Player || !(Allowed(mode, d.Kind) || missiles && d.Round is 4 or 5) || !AirMath.Ok(d.Position) || !AirMath.Ok(d.Velocity)) continue;
            if (pick is null || d.Id > pick) pick = d.Id;
        }
        return (pick, seen);
    }

    /// <summary>The followed shot's place between the last two snapshots (<paramref name="alpha"/> 0..1); null when it is gone (burst,
    /// landed) or not finite. Without it in the earlier snapshot: the latest place.</summary>
    public static Vector3? Where(int id, IReadOnlyList<Dot>? before, IReadOnlyList<Dot>? now, float alpha)
    {
        if (now is null) return null;
        Dot? cur = null, old = null;
        foreach (var d in now) if (d.Id == id) { cur = d; break; }
        if (cur is not { } c || !AirMath.Ok(c.Position)) return null;
        if (before is not null) foreach (var d in before) if (d.Id == id) { old = d; break; }
        if (old is not { } o || !AirMath.Ok(o.Position) || !float.IsFinite(alpha)) return c.Position;
        var at = Vector3.Lerp(o.Position, c.Position, Math.Clamp(alpha, 0f, 1f));
        return AirMath.Ok(at) ? at : c.Position;
    }

    /// <summary>The followed shot's direction of flight now (null: gone or not moving).</summary>
    /// <summary>0.17.10: how far the mushroom cloud's camera point stands back from the cloud (u): CloudBack, plus CloudBackPerHeight for every
    /// unit the cap has risen (so the whole cloud stays in a 45-degree view), and how high it is: CloudUp over the ground plus CloudMid of the
    /// cap's height.</summary>
    public const float CloudBack = 3000f, CloudBackPerHeight = 1.25f, CloudUp = 400f, CloudMid = 0.45f;

    /// <summary>0.17.10: the point the Director's Kit follows while the camera stays on a mushroom cloud at <paramref name="at"/>
    /// <paramref name="age"/> s after the impact, the missile having come along <paramref name="flat"/> (level, unit): back along that line, level
    /// with the cloud's middle. Null when anything is not a number.</summary>
    public static Vector3? CloudView(Vector3 at, Vector3 flat, float age)
    {
        if (!AirMath.Ok(at) || !AirMath.Ok(flat) || !(flat.LengthSquared() > 1e-6f) || !float.IsFinite(age)) return null;
        var d = Vector3.Normalize(new Vector3(flat.X, 0, flat.Z));
        if (!AirMath.Ok(d)) return null;
        float h = Mushroom.Height(MathF.Max(0f, age));
        return at - d * (CloudBack + CloudBackPerHeight * h) + new Vector3(0, CloudUp + CloudMid * h, 0);
    }

    /// <summary>0.17.11: how far back and how high the camera's point stands from a blast it holds on (a vest of the player's people), and for
    /// how long (real seconds, then the Kit's linger).</summary>
    public const float BlastBack = 700f, BlastUp = 250f;
    public const double BlastSeconds = 4.0, BlastLinger = 1.0;

    /// <summary>0.17.11: the fixed point the Director's Kit holds on for a blast at <paramref name="at"/>, seen from the side the camera
    /// <paramref name="eye"/> is on (level), and the way it looks. Null when anything is not a number.</summary>
    public static (Vector3 Point, Vector3 Look)? BlastView(Vector3 at, Vector3 eye)
    {
        if (!AirMath.Ok(at)) return null;
        var flat = AirMath.Ok(eye) ? new Vector3(at.X - eye.X, 0, at.Z - eye.Z) : Vector3.UnitZ;
        if (!(flat.LengthSquared() > 1f)) flat = Vector3.UnitZ;
        flat = Vector3.Normalize(flat);
        return (at - flat * BlastBack + new Vector3(0, BlastUp, 0), flat);
    }

    public static Vector3? Heading(int id, IReadOnlyList<Dot>? now)
    {
        if (now is null) return null;
        foreach (var d in now)
            if (d.Id == id)
                return AirMath.Ok(d.Velocity) && d.Velocity.LengthSquared() > 1e-4f ? Vector3.Normalize(d.Velocity) : null;
        return null;
    }
}
