// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// Generated sounds (Meitou API v4 context.Streams: an ISampleStream is asked for samples on the audio thread). No recorded files, so nothing to
// license: a missile's motor (low-passed noise over a rumble), a flak crack (a noise snap and a falling thump), a stone's thud, a launch whoosh.
// Deterministic per seed (xorshift), mono; the audio thread only reads its own fields.
using Meitou.Game.Audio;

namespace PZA.AirCombat.Meitou;

public enum SynthKind { Motor, Crack, Thud, Whoosh, Siren, LaserBeam, BeaconBeep, OrbitalCrack, LaserCharge, Zap, Chirp, Geiger }

public sealed class Synth(SynthKind kind, uint seed, int rate = Synth.Rate) : ISampleStream
{
    public const int Rate = 22050;
    uint _x = seed | 1;
    long _n;
    float _lp, _lp2, _phase, _phase2, _phase3;

    /// <summary>How long a one-shot sounds, seconds (a motor: until stopped).</summary>
    public static float Length(SynthKind k) => k switch
    {
        SynthKind.Crack => 0.9f,
        SynthKind.Thud => 1.1f,
        SynthKind.Whoosh => 0.8f,
        SynthKind.Siren => 14.0f,
        SynthKind.LaserBeam => 2.2f,
        SynthKind.BeaconBeep => 0.38f,
        SynthKind.OrbitalCrack => 1.6f,
        SynthKind.LaserCharge => 0.85f,
        SynthKind.Zap => 0.3f,
        SynthKind.Chirp => 1.5f,
        _ => float.PositiveInfinity,
    };

    public void Read(Span<float> buffer)
    {
        for (int i = 0; i < buffer.Length; i++) buffer[i] = Next();
    }

    /// <summary>One sample in [-1, 1].</summary>
    public float Next()
    {
        float t = _n++ / (float)rate;
        float noise = Noise();
        float v = kind switch
        {
            SynthKind.Motor => Motor(t, noise),
            SynthKind.Crack => Crack(t, noise),
            SynthKind.Thud => Thud(t, noise),
            SynthKind.Siren => Siren(t, noise),
            SynthKind.LaserBeam => LaserBeam(t, noise),
            SynthKind.BeaconBeep => BeaconBeep(t),
            SynthKind.OrbitalCrack => OrbitalCrack(t, noise),
            SynthKind.LaserCharge => LaserCharge(t, noise),
            SynthKind.Zap => Zap(t, noise),
            SynthKind.Chirp => Chirp(t, noise),
            SynthKind.Geiger => Geiger(noise),
            _ => Whoosh(t, noise),
        };
        return float.IsFinite(v) ? Math.Clamp(v, -1f, 1f) : 0f;
    }

    /// <summary>0.33.0: the counter's clicks a second (the frame sets it, the audio thread reads it).</summary>
    public volatile float Clicks;
    float _click, _ring;

    /// <summary>0.33.0: a radiation counter: clicks at random moments, Clicks of them a second on average, each a 2 ms snap with a short ring.</summary>
    float Geiger(float noise)
    {
        float per = Clicks;
        if (per > 0f && (Noise() * 0.5f + 0.5f) * rate < MathF.Min(per, 60f)) (_click, _ring) = (1f, 0f);
        if (_click < 0.001f) return 0f;
        _ring += 2f * MathF.PI * 2600f / rate;
        float v = _click * (0.45f * MathF.Cos(_ring) + 0.3f * noise);
        _click *= MathF.Exp(-1f / (0.0016f * rate));
        return v;
    }

    float Noise()
    {
        _x ^= _x << 13;
        _x ^= _x >> 17;
        _x ^= _x << 5;
        return _x / (float)uint.MaxValue * 2f - 1f;
    }

    /// <summary>A roar: noise low-passed twice (~900 Hz) over a 70 Hz rumble that wavers.</summary>
    float Motor(float t, float noise)
    {
        _lp += 0.22f * (noise - _lp);
        _lp2 += 0.22f * (_lp - _lp2);
        _phase += 2 * MathF.PI * (70f + 6f * MathF.Sin(t * 9f)) / rate;
        float fadeIn = MathF.Min(1f, t / 0.15f);
        return fadeIn * (0.55f * _lp2 * 2.2f + 0.25f * MathF.Sin(_phase));
    }

    /// <summary>A crack: 25 ms of bright noise, then a thump falling from 110 to 45 Hz over 0.6 s.</summary>
    float Crack(float t, float noise)
    {
        float snap = t < 0.025f ? noise * (1f - t / 0.025f) : 0f;
        float f = 45f + 65f * MathF.Exp(-t * 6f);
        _phase += 2 * MathF.PI * f / rate;
        _lp += 0.08f * (noise - _lp);
        return 0.9f * snap + MathF.Exp(-t * 5f) * (0.6f * MathF.Sin(_phase) + 0.5f * _lp);
    }

    /// <summary>A thud: a 55 Hz knock with a short gravel noise.</summary>
    float Thud(float t, float noise)
    {
        _phase += 2 * MathF.PI * 55f / rate;
        _lp += 0.05f * (noise - _lp);
        return MathF.Exp(-t * 7f) * (0.8f * MathF.Sin(_phase)) + MathF.Exp(-t * 14f) * 0.7f * _lp;
    }

    /// <summary>A whoosh: noise whose band rises, swelling for 0.15 s then dying away (fuzz find 2026-12-04: a sine fade was still loud when the
    /// host stops the stream at Length, a click).</summary>
    float Whoosh(float t, float noise)
    {
        float k = 0.04f + 0.3f * MathF.Min(1f, t / 0.5f);
        _lp += k * (noise - _lp);
        float env = MathF.Min(1f, t / 0.15f) * MathF.Exp(-MathF.Max(0f, t - 0.15f) * 7f);
        return env * 0.9f * _lp;
    }

    /// <summary>
    /// 0.17.24 / 0.17.41: V1/V2 incoming ballistic missile scream (up to 14 s so SlowMo/KillCam never cuts it short; AirFrame stops it cleanly on impact):
    /// raspy V1 pulse-jet buzz that sputters and cuts out around 1.8 s, followed by a haunting, piercing V2/Jericho aerodynamic dive scream + supersonic wind rush.
    /// </summary>
    float Siren(float t, float noise)
    {
        if (t >= 14.0f) return 0f;
        float envIn = MathF.Min(1f, t / 0.18f);
        float envOut = t < 13.6f ? 1f : MathF.Max(0f, (13.95f - t) / 0.35f);
        envOut *= envOut;
        float approach = 0.55f + 0.45f * MathF.Pow(Math.Clamp(t / 5.0f, 0f, 1f), 1.1f);

        // V1 Argus pulse-jet buzz (~44 Hz) that sputters and cuts dead around 1.5..1.95 s
        float buzz = 0f;
        if (t < 1.95f)
        {
            float cut = t < 1.55f ? 1f : MathF.Max(0f, 1f - (t - 1.55f) / 0.40f) * (0.45f + 0.55f * MathF.Sin(t * 78f));
            _phase3 += 2f * MathF.PI * (44f + 3f * MathF.Sin(t * 14f)) / rate;
            float sq = MathF.Sign(MathF.Sin(_phase3)) * 0.55f + MathF.Sin(_phase3 * 2f) * 0.35f;
            buzz = cut * sq * 0.58f;
        }

        // Piercing V2 / Jericho aerodynamic dive whistle: rises to ~1140 Hz, then sustains/Doppler-sweeps down during plunge
        float fMain = t < 2.6f
            ? 500f + 640f * MathF.Pow(t / 2.6f, 1.25f)
            : 1140f - 540f * MathF.Pow(Math.Clamp((t - 2.6f) / 4.0f, 0f, 1f), 1.2f);
        _phase  += 2f * MathF.PI * fMain / rate;
        _phase2 += 2f * MathF.PI * (fMain * 1.498f) / rate;   // eerie fifth harmonic -> unmistakable dive siren
        float whistle = (0.72f * MathF.Sin(_phase) + 0.30f * MathF.Sin(_phase2)) * (t < 1.85f ? 0.55f : 1.0f);

        // Supersonic air rush
        _lp += 0.16f * (noise - _lp);
        float rush = _lp * (0.35f + 0.65f * Math.Clamp((t - 1.5f) / 2.5f, 0f, 1f));

        return envIn * envOut * approach * (buzz + 0.78f * whistle + 0.42f * rush);
    }

    /// <summary>Sci-fi high-energy plasma / orbital laser hum (2.2 s): deep resonant sub-bass beam + ionized air crackle (never a gunshot).</summary>
    float LaserBeam(float t, float noise)
    {
        if (t >= 2.2f) return 0f;
        float envIn = MathF.Min(1f, t / 0.14f);
        float envOut = t < 1.92f ? 1f : MathF.Max(0f, (2.18f - t) / 0.26f);
        envOut *= envOut;
        // Deep harmonic plasma hum (68 Hz fundamental + 136 Hz + 204 Hz overtone with subtle LFO)
        float f0 = 68f + 5f * MathF.Sin(t * 11f);
        _phase  += 2f * MathF.PI * f0 / rate;
        _phase2 += 2f * MathF.PI * (f0 * 2.01f) / rate;
        _phase3 += 2f * MathF.PI * (f0 * 3.03f) / rate;
        float hum = 0.52f * MathF.Sin(_phase) + 0.28f * MathF.Sin(_phase2) + 0.14f * MathF.Sin(_phase3);
        // Ionized plasma crackle (band-passed noise modulated at 42 Hz)
        _lp += 0.32f * (noise - _lp);
        _lp2 += 0.08f * (_lp - _lp2);
        float sizzle = (_lp - _lp2) * (0.65f + 0.35f * MathF.Sin(t * 42f * 2f * MathF.PI));
        return envIn * envOut * (0.62f * hum + 0.48f * sizzle);
    }

    /// <summary>Helldivers-style Stratagem Beacon lock-on chirp (0.38 s): crisp ascending dual-tone telemetry ping.</summary>
    float BeaconBeep(float t)
    {
        if (t >= 0.38f) return 0f;
        float f = t < 0.10f ? 1120f : 1520f;
        _phase += 2f * MathF.PI * f / rate;
        _phase2 += 2f * MathF.PI * (f * 2f) / rate;
        float env = MathF.Min(1f, t / 0.012f) * MathF.Exp(-MathF.Max(0f, t - 0.08f) * 11f);
        return env * (0.58f * MathF.Sin(_phase) + 0.16f * MathF.Sin(_phase2));
    }

    /// <summary>Atmospheric sky-rending orbital strike sonic boom (1.6 s): blinding crack + descending sub-bass thunder.</summary>
    float OrbitalCrack(float t, float noise)
    {
        if (t >= 1.6f) return 0f;
        float snap = t < 0.045f ? noise * (1f - t / 0.045f) : 0f;
        float f = 32f + 78f * MathF.Exp(-t * 3.2f);
        _phase += 2f * MathF.PI * f / rate;
        _lp += 0.12f * (noise - _lp);
        float env = MathF.Exp(-t * 2.4f);
        return 0.92f * snap + env * (0.72f * MathF.Sin(_phase) + 0.45f * _lp);
    }

    /// <summary>Anime plasma beam charge-up whine (0.85 s): rising exponential energy sweep + sub-harmonic power hum + smooth tail (zero click).</summary>
    float LaserCharge(float t, float noise)
    {
        if (t >= 0.85f) return 0f;
        float u = t / 0.85f;
        float fadeOut = u < 0.78f ? 1f : MathF.Max(0f, (0.98f - u) / 0.20f);
        fadeOut *= fadeOut * fadeOut;
        float env = MathF.Min(1f, t / 0.05f) * (0.45f + 0.55f * u * u) * fadeOut;
        float f = 140f + 1340f * u * u;
        _phase  += 2f * MathF.PI * f / rate;
        _phase2 += 2f * MathF.PI * (f * 0.5f) / rate;
        _lp += 0.28f * (noise - _lp);
        float crackle = _lp * (0.35f + 0.65f * u);
        return env * (0.55f * MathF.Sin(_phase) + 0.30f * MathF.Sin(_phase2) + 0.35f * crackle);
    }

    /// <summary>0.21.0: a short electric zap: a buzz that falls from 1400 to 300 Hz, broken by noise.</summary>
    float Zap(float t, float noise)
    {
        if (t >= 0.3f) return 0f;
        float env = MathF.Min(1f, t / 0.004f) * MathF.Exp(-t * 15f) * MathF.Min(1f, (0.3f - t) / 0.05f);
        _phase += 2f * MathF.PI * (300f + 1100f * MathF.Exp(-t * 14f)) / rate;
        float buzz = MathF.Sign(MathF.Sin(_phase)) * (0.5f + 0.5f * MathF.Sin(t * 2f * MathF.PI * 90f));
        _lp += 0.45f * (noise - _lp);
        return env * (0.38f * buzz + 0.75f * _lp);
    }

    /// <summary>0.21.0: held lightning: about 17 quick chirps a second, each sweeping up somewhere between 2 and 5 kHz, over a crackle and a low hum.</summary>
    float Chirp(float t, float noise)
    {
        if (t >= 1.5f) return 0f;
        float env = MathF.Min(1f, t / 0.12f) * MathF.Min(1f, (1.5f - t) / 0.35f);
        float beat = t * 17f, n = MathF.Floor(beat), part = beat - n;
        float pick = MathF.Abs(MathF.Sin((n + 1f + seed % 97u) * 12.9898f) * 43758.547f) % 1f;
        float f = (2000f + 1900f * pick) * (1f + 0.35f * part);
        _phase += 2f * MathF.PI * f / rate;
        _phase2 += 2f * MathF.PI * 118f / rate;
        float gate = MathF.Sin(MathF.PI * MathF.Min(1f, part / 0.72f));
        _lp += 0.5f * (noise - _lp);
        float crackle = MathF.Abs(noise) > 0.965f ? noise : 0f;
        return env * (0.30f * gate * gate * MathF.Sin(_phase) + 0.14f * MathF.Sin(_phase2) + 0.22f * _lp * (0.4f + 0.6f * pick) + 0.45f * crackle);
    }
}
