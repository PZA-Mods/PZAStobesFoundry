// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// 0.8.0: the numbers of a blast's shockwave, flash and screen jolt (pure, no game types; the screen pass is BlastShader.cs).
// World units: 10 u = 1 m. Ages are simulation seconds, so pause and slow motion hold the wave as they hold the shells.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>One kind of blast: how far its wave runs (u) and for how long (s), how hard it bends the picture (0..1), its light (linear HDR
/// brightness) and the light's reach (u), and how hard it jolts the screen (share of the screen's height).</summary>
public readonly record struct BlastLook(float Reach, float Life, float Bend, float Light, float LightReach, float Jolt);

/// <summary>One blast as the screen pass draws it now.</summary>
public readonly record struct BlastNow(Vector3 At, float Radius, float Bend, float Light, float LightReach);

public static class Shockwave
{
    /// <summary>Blasts drawn at once (the shader has this many slots).</summary>
    public const int Slots = 8;
    /// <summary>The flash's e-folding time (s) and how long it is drawn.</summary>
    public const float FlashFade = 0.09f, FlashLast = 0.45f;
    /// <summary>The jolt's e-folding time (s), how long it lasts, and the speed the blow travels to the camera (u/s: 340 m/s).</summary>
    public const float JoltFade = 0.12f, JoltLast = 0.5f, Sound = 3400f;
    /// <summary>The camera feels a blast within this many of its reaches.</summary>
    public const float JoltReaches = 3f;
    /// <summary>The jolt of all blasts together never passes this share of the screen's height.</summary>
    public const float MaxJolt = 0.012f;

    /// <summary>The look of an effect kind (AirSystem's Fx numbers); null: no blast (a whoosh, a launch).</summary>
    public static BlastLook? Of(byte kind) => kind switch
    {
        0 => new(140f, 0.45f, 0.7f, 2.0f, 160f, 0.004f),     // flak burst
        1 => new(280f, 0.65f, 0.9f, 3.0f, 340f, 0.007f),     // warhead, rocket
        6 => new(450f, 0.85f, 1.0f, 3.5f, 520f, 0.011f),     // a classic IED or mine
        13 => new(120f, 0.35f, 0.55f, 1.6f, 160f, 0.003f),   // 0.14.1: a field shell (was kind 6's 45 m wave; user: "the explosions look huge")
        14 => new(200f, 0.5f, 0.75f, 2.4f, 260f, 0.006f),    // 0.14.1: a howitzer shell
        9 => new(900f, 1.3f, 0.6f, 2.6f, 700f, 0.016f),     // a big IED or mine: 90 m of wave, a long flash, a hard jolt
        AirBombs.Fx => new(1500f, 1.5f, 0.7f, 3.4f, 1100f, 0.024f),   // an aircraft's bomb: seen and felt from where it was dropped
        11 => new(240f, 0.75f, 0.55f, 1.8f, 260f, 0.011f),  // Slice A building collapse: warm dust flash, shockwave, seismic jolt
        16 => new(4800f, 3.6f, 2.2f, 6.5f, 3200f, 0.032f),  // 0.17.25: ballistic missile: 480 m pressure dome over 3.6 s, blinding flash, seismic jolt
        18 => new(3200f, 2.4f, 1.8f, 5.2f, 2600f, 0.026f),  // 0.17.28: intercepted ballistic missile sky airburst: 320 m shock dome & flash
        26 => new(360f, 0.8f, 1.0f, 0f, 0f, 0.013f),         // 0.20.0: Stobe's ground slam: bent air and a hard jolt, no flash
        27 => new(260f, 0.45f, 1.0f, 0f, 0f, 0.012f),        // 0.21.0: Stobe's lightning palm: a sharp ring and a jolt; its own light flashes
        30 => new(300f, 0.3f, 0f, 0f, 0f, 0.012f),          // 0.22.0: Stobe sets a foot down, by his size (BehemothPace.StepFx): only a shake
        31 => new(550f, 0.3f, 0f, 0f, 0f, 0.015f),
        32 => new(1000f, 0.3f, 0f, 0f, 0f, 0.019f),
        2 => new(110f, 0.35f, 0.35f, 0f, 0f, 0.004f),        // a stone landing: a thump, no fire
        5 => new(0f, 0f, 0f, 0.6f, 60f, 0f),                 // flak muzzle: a flicker only (it fires every 0.3 s)
        7 => new(70f, 0.25f, 0.4f, 1.4f, 120f, 0.002f),      // field gun muzzle
        8 => new(110f, 0.35f, 0.55f, 2.0f, 180f, 0.004f),    // howitzer muzzle
        3 => new(0f, 0f, 0f, 1.0f, 100f, 0f),                // a rocket leaving
        _ => null,
    };

    /// <summary>Whether anything of the blast still shows at <paramref name="age"/> (the jolt arrives late at a far camera).</summary>
    public static bool Over(in BlastLook look, float age) => !(age <= MathF.Max(look.Life, MathF.Max(FlashLast, JoltReaches * look.Reach / Sound + JoltLast)));

    /// <summary>The wave and flash at <paramref name="age"/> s, or null when neither shows. The radius grows as age^0.4 (a blast wave
    /// slows as it spreads), the bend falls as (1 - age/life)^2, the light as exp(-age / FlashFade).</summary>
    public static BlastNow? At(in BlastLook look, Vector3 at, float age)
    {
        if (!(age >= 0f) || !float.IsFinite(at.X) || !float.IsFinite(at.Y) || !float.IsFinite(at.Z)) return null;
        float radius = 0f, bend = 0f, light = 0f;
        if (look.Life > 0f && age < look.Life)
        {
            float u = age / look.Life, left = 1f - u;
            radius = look.Reach * MathF.Pow(u, 0.4f);
            bend = look.Bend * left * left;
        }
        if (look.Light > 0f && age < FlashLast) light = look.Light * MathF.Exp(-age / FlashFade);
        return bend > 0f || light > 0f ? new BlastNow(at, radius, bend, light, look.LightReach) : null;
    }

    /// <summary>The screen's jolt from one blast for a camera <paramref name="distance"/> u away, as a share of the screen: nothing until the
    /// blow arrives, then a shake dying away; weaker with distance, none past JoltReaches reaches.</summary>
    public static Vector2 Jolt(in BlastLook look, float distance, float age)
    {
        if (!(look.Jolt > 0f) || !(look.Reach > 0f) || !(distance >= 0f)) return default;
        float t = age - distance / Sound, near = 1f - distance / (JoltReaches * look.Reach);
        if (!(t >= 0f && t < JoltLast && near > 0f)) return default;
        float a = look.Jolt * near * near * MathF.Exp(-t / JoltFade);
        return new Vector2(a * MathF.Sin(t * 61f), a * MathF.Cos(t * 47f));
    }

    /// <summary>The sum of the jolts, held to MaxJolt.</summary>
    public static Vector2 Held(Vector2 jolt)
    {
        float n = jolt.Length();
        return !float.IsFinite(n) ? default : n > MaxJolt ? jolt * (MaxJolt / n) : jolt;
    }
}

/// <summary>The live blasts of the host's frame: added once each, aged by the simulation's ticks, the brightest and strongest
/// Shockwave.Slots drawn.</summary>
public sealed class BlastList
{
    const int Keep = 64;

    sealed class Live(BlastLook look, Vector3 at, double born)
    {
        public readonly BlastLook Look = look;
        public readonly Vector3 At = at;
        public readonly double Born = born;
        /// <summary>The blow has reached the camera and added its trauma.</summary>
        public bool Felt;
    }

    readonly List<Live> _live = [];
    /// <summary>0.15.0: the camera's shake (Trauma): each blow adds once, when it arrives.</summary>
    readonly Trauma _trauma = new();

    public int Count => _live.Count;
    public float TraumaNow => _trauma.Now;

    public void Clear()
    {
        _live.Clear();
        _trauma.Clear();
    }

    public bool Add(byte kind, Vector3 at, double now)
    {
        if (Shockwave.Of(kind) is not { } look) return false;
        if (_live.Count >= Keep) _live.RemoveAt(0);
        _live.Add(new Live(look, at, now));
        return true;
    }

    /// <summary>This frame's blasts and jolt at simulation time <paramref name="now"/> (s) for a camera at <paramref name="eye"/>. The jolt is
    /// the trauma shake (0.15.0; was each blast's own sine wobble summed): a blow adds its trauma when it reaches the camera at the speed of sound.</summary>
    public (BlastNow[] Blasts, Vector2 Jolt) Step(double now, Vector3 eye)
    {
        _live.RemoveAll(b => now < b.Born - 1 || Shockwave.Over(b.Look, (float)(now - b.Born)));
        var shown = new List<BlastNow>();
        foreach (var b in _live)
        {
            float age = MathF.Max(0f, (float)(now - b.Born)), distance = Vector3.Distance(eye, b.At);
            if (Shockwave.At(b.Look, b.At, age) is { } s) shown.Add(s);
            if (!b.Felt && age >= distance / Shockwave.Sound)
            {
                b.Felt = true;
                _trauma.Add(Trauma.Of(b.Look, distance));
            }
        }
        if (shown.Count > Shockwave.Slots)
            shown = [.. shown.OrderByDescending(b => (b.Bend + b.Light) * MathF.Max(b.Radius, b.LightReach) / (100f + Vector3.Distance(eye, b.At))).Take(Shockwave.Slots)];
        return ([.. shown], Shockwave.Held(_trauma.Step(now, Shockwave.MaxJolt)));
    }
}
