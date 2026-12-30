// Stobe's Foundry by PZA: how an aircraft's guns look and feel, the pure rules (2026-12-25). Author: PZA. Licence: GPLv3 or later.
// User after the first flight: "Wish it felt smoother and the guns felt weightier". Three gun sizes; each has its kick (the pilot's view only), muzzle
// flash, tracer and strike. Nothing here touches the simulation: the kick turns the picture, never the aim. No game types, no Random, no clock.
namespace PZA.AirCombat.Meitou;

/// <summary>One gun size as it is shown: the kick's turn (rad; a pixel at 1080 lines is about 0.001) and push back (u), the tracer's width and length (u, s of
/// flight), the flash's length and width (u), the dust and the sparks where a round lands (times the effect's own size).</summary>
public readonly record struct GunLook(float Kick, float Push, float Width, float Trail, float Flash, float FlashWidth, float Dust, float Sparks);

public static class PlaneFeel
{
    public const byte Light = 0, Heavy = 1, Cannon = 2;

    /// <summary>A gun's size, by what its round does.</summary>
    public static byte SizeOf(GunSet g) => g.Burst > 0 ? Cannon : g.Damage > 3.5f ? Heavy : Light;

    static readonly GunLook[] s_looks =
    [
        new(0.0020f, 0.8f, 1.1f, 0.013f, 7f, 2.2f, 0.7f, 0.7f),
        new(0.0034f, 1.4f, 1.6f, 0.015f, 10f, 3.0f, 1.1f, 0.9f),
        new(0.0062f, 3.0f, 2.6f, 0.018f, 15f, 4.6f, 1.8f, 1.2f),
    ];

    public static GunLook Look(byte size) => s_looks[Math.Min(size, Cannon)];

    /// <summary>How strong one shot's kick is at <paramref name="phase"/> of the time to the next (0..1): up fast, away slowly, 0 at both ends.</summary>
    public static float Pulse(float phase)
    {
        if (!(phase >= 0) || phase >= 1) return 0;
        const float rise = 0.12f;
        return phase < rise ? phase / rise : MathF.Exp(-(phase - rise) * 4.5f) * (1 - phase) / (1 - rise);
    }

    /// <summary>The kick of a gun that has fired for <paramref name="shots"/> times the gap between two shots: the turn up and to the left (rad) and the push back
    /// (u). Each shot goes a little to its own side; a size's figures are the most it can be.</summary>
    public static (float Up, float Left, float Back) Kick(byte size, double shots, float share)
    {
        if (!double.IsFinite(shots) || shots < 0 || !(share > 0)) return default;
        var look = Look(size);
        double n = Math.Floor(shots);
        float pulse = Pulse((float)(shots - n)) * Math.Min(share, 1f), side = Side((long)n);
        return (look.Kick * pulse * (0.75f - 0.25f * MathF.Abs(side)), look.Kick * pulse * 0.6f * side, look.Push * pulse);
    }

    /// <summary>The flash: how bright this moment (0: dark), and how long it is as a share of the size's; the first third of the gap between two shots.</summary>
    public static (float Glow, float Long) Flash(double shots, int gun)
    {
        if (!double.IsFinite(shots) || shots < 0) return default;
        double n = Math.Floor(shots);
        float phase = (float)(shots - n);
        return phase < 0.35f ? (1f - phase / 0.35f, 0.7f + 0.3f * Side((long)n * 7 + gun)) : default;
    }

    /// <summary>A shake that fades: hits on the pilot's own craft. <paramref name="since"/>: seconds since the hit.</summary>
    public static (float Up, float Left) Knock(float since)
    {
        const float most = 0.012f, lasts = 0.35f;
        if (!(since >= 0) || since >= lasts) return default;
        float left = 1 - since / lasts, size = most * left * left;
        return (size * MathF.Sin(since * 95f), size * 0.7f * MathF.Sin(since * 71f));
    }

    /// <summary>The P-51's own whistle (0..1), air over its gun ports and airframe: it comes with speed alone, from 0.95 of the top speed (level flight barely has it)
    /// to 1.25, which takes a dive; it follows within half a second.</summary>
    public static float AirWhistle(float now, float speed, float top, float dt)
    {
        now = float.IsFinite(now) ? Math.Clamp(now, 0, 1) : 0;
        if (!(dt > 0) || !float.IsFinite(dt)) return now;
        float share = speed / top, want = speed > 1 && top > 1 && float.IsFinite(share) ? Math.Clamp((share - 0.95f) / 0.3f, 0, 1) : 0;
        now += (want - now) * (1 - MathF.Exp(-dt / 0.5f));
        return want <= 0 && now < 0.02f ? 0 : now;
    }

    /// <summary>How much the pilot hears from inside the cab (0..1) after <paramref name="dt"/> seconds: it comes in over two seconds in the air and goes on the ground.</summary>
    public static float Inside(float now, bool flying, float dt)
    {
        now = float.IsFinite(now) ? Math.Clamp(now, 0, 1) : 0;
        return dt > 0 && float.IsFinite(dt) ? Math.Clamp(now + (flying ? dt : -dt) / 2f, 0, 1) : now;
    }

    /// <summary>How loud the start and the running engine are (0..1 each) <paramref name="since"/> seconds after somebody started it, with a recording of
    /// <paramref name="whole"/> seconds. The engine takes over as the
    /// start runs out, or at once when the pilot opens the throttle.</summary>
    public static (float Start, float Engine) Starting(float since, float throttle, float whole)
    {
        if (!(since >= 0 && since < whole && whole < 60)) return (0, 1);
        float t = Math.Clamp((since / whole - 0.52f) / 0.35f, 0, 1), hurry = float.IsFinite(throttle) ? Math.Clamp((throttle - 0.25f) / 0.35f, 0, 1) : 0;
        float engine = MathF.Max(t * t * (3 - 2 * t), hurry);
        return (MathF.Sqrt(1 - engine), engine);
    }

    /// <summary>How much of a jet's own sound its closed cockpit keeps out, and how much of the wind the pilot hears once inside (a propeller craft's cab lets it all in).</summary>
    public const float JetShut = 0.985f;
    public static float WindIn(float inside, bool blades) => blades || !float.IsFinite(inside) ? 1f : 1f - 0.4f * Math.Clamp(inside, 0f, 1f);

    /// <summary>The dive siren's spin (0..1) after <paramref name="dt"/> seconds: the air turns it once the craft dives by more than 30 degrees (a bombing run is not a dive) and flies faster than
    /// 0.6 of its top speed (full at 50 degrees and 1.1), it runs up in about a second and runs down more slowly after the pull-out.</summary>
    public static float Siren(float spin, float fall, float speed, float top, float dt)
    {
        spin = float.IsFinite(spin) ? Math.Clamp(spin, 0, 1) : 0;
        if (!(dt > 0) || !float.IsFinite(dt)) return spin;
        const float from = 0.5f, full = 0.766f;   // the sines of 30 and 50 degrees
        float steep = fall / speed, share = speed / top, want = 0;
        if (speed > 1 && top > 1 && float.IsFinite(steep + share)) want = Math.Clamp((steep - from) / (full - from), 0, 1) * Math.Clamp((share - 0.6f) / 0.5f, 0, 1);
        spin += (want - spin) * (1 - MathF.Exp(-dt / (want > spin ? 0.9f : 1.6f)));
        return want <= 0 && spin < 0.02f ? 0 : spin;
    }

    /// <summary>A number in [-1, 1] that only depends on <paramref name="n"/>.</summary>
    static float Side(long n)
    {
        ulong z = (ulong)n * 0x9E3779B97F4A7C15UL + 0x632BE59BD9B4E019UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        return ((z ^ (z >> 27)) >> 40) / (float)(1 << 23) - 1f;
    }
}

/// <summary>What is heard of the rounds that land on one craft: a clip for a hit now and then, one long recording under steady fire. Seconds are the listener's.</summary>
public sealed class HitRhythm
{
    /// <summary>One clip stands for this long; this many hits within Window are steady fire; the long recording's hits last Rain, all of it Whole; with no hit for Quiet
    /// it is faded.</summary>
    public const double Gap = 0.15, Window = 0.5, Rain = 2.6, Whole = 3.83, Quiet = 0.6;
    public const int Steady = 5;
    public enum Say { Nothing, One, Long, Fade }

    readonly Queue<double> _hits = new();
    double _one = double.NegativeInfinity, _long = double.NegativeInfinity, _last = double.NegativeInfinity;
    bool _raining;

    /// <summary>Asked every frame. <paramref name="hits"/>: rounds that landed since the last one; <paramref name="hasLong"/>: there is a long recording.</summary>
    public Say Next(double now, int hits, bool hasLong)
    {
        if (!double.IsFinite(now)) return Say.Nothing;
        for (int i = Math.Min(hits, Steady); i > 0; i--) _hits.Enqueue(now);
        while (_hits.Count > 0 && (now - _hits.Peek() > Window || _hits.Count > 4 * Steady)) _hits.Dequeue();
        if (hits > 0) _last = now;
        if (_raining)
        {
            if (now - _long >= Whole) _raining = false;
            else if (now - _long < Rain - 0.3 && now - _last > Quiet) { _raining = false; return Say.Fade; }
            else return Say.Nothing;
        }
        if (hits <= 0) return Say.Nothing;
        if (hasLong && _hits.Count >= Steady) { (_raining, _long, _one) = (true, now, now); return Say.Long; }
        if (now - _one < Gap) return Say.Nothing;
        _one = now;
        return Say.One;
    }
}

/// <summary>A jump jet's thrusters while it hovers: their hum swells up, fades when it flies off or lands, and begins with a burst.</summary>
public sealed class HoverHum
{
    /// <summary>Seconds of the swell and of the fade, the shortest time between two bursts, and how much of the jet's own voice is taken away under the hum.</summary>
    public const float Swell = 1.8f, Fade = 0.9f, Again = 5f, Duck = 0.8f;

    float _share, _since = 99f;
    bool _was;

    /// <summary>How much of the hum is heard (0..1), and whether the burst sounds now. <paramref name="known"/>: false for a craft first seen: one that already hovers
    /// makes no burst.</summary>
    public (float Share, bool Burst) Next(bool hovers, bool known, float dt)
    {
        if (!(dt >= 0) || !float.IsFinite(dt)) dt = 0;
        _since = MathF.Min(_since + dt, 99f);
        bool burst = hovers && !_was && known && _since >= Again;
        if (burst) _since = 0;
        _was = hovers;
        _share = Math.Clamp(_share + (hovers ? dt / Swell : -dt / Fade), 0f, 1f);
        return (_share, burst);
    }
}
