// Stobe's Foundry by PZA: physical aeroacoustic foil & blade sound synthesis (2026-12-30). Author: PZA. Licence: GPLv3 or later.
// Adapted from the strip-based physical blade/foil aeroacoustic model (Selfridge, Moffat & Reiss 2017; Strouhal shedding after
// Fey, Konig & Eckelmann 1998 and Fage & Johansen 1927; Rossiter 1964 groove singing; Brooks, Pope & Marcolini 1989 trailing-edge
// boundary-layer hiss; Curle 1955 dipole u^3 radiation). Pure C#, allocation-free on the audio thread, deterministic per seed.
using Meitou.Game.Audio;

namespace PZA.AirCombat.Meitou;

public static class AeroFoil
{
    public const double Air = 1.2, Sound = 343.0, KinematicViscosity = 1.5e-5;

    /// <summary>Strouhal number St(Re) behind a blunt trailing edge (Fey, Konig &amp; Eckelmann 1998).</summary>
    public static double Strouhal(double re) =>
        re < 5000.0 ? 0.2040 + 0.3364 / Math.Sqrt(Math.Max(re, 300.0)) : 0.1776 + 2.2023 / Math.Sqrt(re);

    /// <summary>Smoothstep 0..1.</summary>
    public static double Smooth(double a, double b, double x)
    {
        double t = Math.Clamp((x - a) / (b - a), 0.0, 1.0);
        return t * t * (3.0 - 2.0 * t);
    }

    /// <summary>Brooks-Pope-Marcolini (1989) trailing-edge boundary-layer peak frequency (Hz) for speed u (m/s), chord width (m), and separation torn (0..1).</summary>
    public static float TrailingEdgeHertz(double u, double chord, double torn)
    {
        if (!(u > 1.0) || !(chord > 0.005)) return 200f;
        double re = Math.Max(u * chord / KinematicViscosity, 500.0);
        double layer = 0.0601 * Math.Pow(re, -0.114) * chord * (1.0 + 3.0 * Math.Clamp(torn, 0.0, 1.0));
        double mach = Math.Clamp(u / Sound, 0.005, 0.95);
        double hz = 0.02 * Math.Pow(mach, -0.6) * u / Math.Max(layer, 1e-4);
        return (float)Math.Clamp(hz * 0.82, 40.0, 9500.0);
    }

    /// <summary>Two-stage resonant state-variable bandpass filter for trailing-edge turbulent hiss (Brooks-Pope-Marcolini).</summary>
    public struct HissFilter
    {
        float _l1, _m1, _l2, _m2;

        public float Step(float noise, float hz, int rate, float qWidth = 1.1f)
        {
            float ff = Math.Clamp(2f * MathF.Sin(MathF.PI * Math.Clamp(hz, 30f, rate * 0.42f) / (2f * rate)), 0.002f, 0.92f);
            for (int j = 0; j < 2; j++)
            {
                _l1 += ff * _m1;
                _m1 += ff * (qWidth * (noise - _m1) - _l1);
                _l2 += ff * _m2;
                _m2 += ff * (qWidth * (_m1 - _m2) - _l2);
            }
            return _m2;
        }
    }

    /// <summary>Pre-synthesized physical jet / fast-plane Doppler pass-by clip (PlaneTone.FlyBy):
    /// quiet on approach with a faint air-slice &amp; turbine whine, then erupts into a deep tearing jet-exhaust roar, sub-rumble &amp; afterburner crackle.</summary>
    public static float[] SynthesizeFlyBy(int rate, float seconds = 2.2f)
    {
        int n = Math.Max(64, (int)(seconds * rate));
        var a = new float[n];
        uint seed = 0x5DEECE6Du ^ 0xA3C59AC3u;
        var airRip = new HissFilter();
        var exhaust = new HissFilter();
        var midRoar = new HissFilter();
        double whinePhase = 0.0;
        float sub1 = 0f, sub2 = 0f, crackLp = 0f, burstEnv = 0f;

        const double speed = 195.0;        // ~700 km/h fighter jet pass-by
        const double passDist = 26.0;      // metres at closest approach
        double tMid = seconds * 0.34;      // brief quiet approach, then long thunderous exhaust cone

        for (int i = 0; i < n; i++)
        {
            double t = i / (double)rate;
            double x = (t - tMid) * speed; // negative = approaching, positive = receding
            double away = Math.Sqrt(x * x + passDist * passDist);
            double cosAngle = x / away;    // -1 ahead, 0 overhead, +1 behind (exhaust cone!)
            double near = -cosAngle * (speed / Sound);
            double shift = Math.Clamp(1.0 / Math.Max(0.35, 1.0 - near), 0.50, 1.75);
            double invDist = Math.Pow(passDist / away, 0.85);
            double env = Smooth(0.0, 0.14 * seconds, t) * Smooth(seconds, seconds * 0.70, t);

            double approachMask = Smooth(0.20, -0.75, cosAngle);
            double abeamPeak = Math.Exp(-cosAngle * cosAngle * 3.8);
            double exhaustCone = Smooth(-0.15, 0.45, cosAngle);

            float n1 = (Next01(ref seed) + Next01(ref seed) + Next01(ref seed) - 1.5f) * 2f;
            float n2 = (Next01(ref seed) + Next01(ref seed) + Next01(ref seed) - 1.5f) * 2f;
            float n3 = Next01(ref seed);

            // Bandwidth-compensated gain: keeps low-frequency bands just as loud as high-mid bands!
            static float BandGain(float hz, int r) => MathF.Sqrt(Math.Clamp(r / MathF.Max(hz * 6f, 120f), 1f, 36f));

            // 1. High-speed airframe / wing air-slice whoosh right overhead (sweeps down cleanly)
            float ripHz = (float)Math.Clamp((480.0 + 620.0 * abeamPeak) * shift, 160.0, 2600.0);
            float rip = airRip.Step(n1, ripHz, rate, 0.95f) * BandGain(ripHz, rate) * (float)(0.22 * invDist * (0.20 + 0.95 * abeamPeak));

            // 2. Deep jet exhaust roar (120-260 Hz chesty body + 350-650 Hz turbulent mid-roar)
            float exHz = (float)Math.Clamp(155.0 * shift, 65.0, 420.0);
            float roarLow = exhaust.Step(n2, exHz, rate, 0.85f) * BandGain(exHz, rate) * (float)(0.42 * invDist * (0.12 + 1.15 * exhaustCone));
            float midHz = (float)Math.Clamp(420.0 * shift, 140.0, 1100.0);
            float roarMid = midRoar.Step(n1, midHz, rate, 0.90f) * BandGain(midHz, rate) * (float)(0.30 * invDist * (0.10 + 1.10 * exhaustCone));

            // 3. Chest-rattling sub-rumble (cascaded 2-pole LP at 85->45 Hz, normalized for cutoff!)
            float subCut = (float)Math.Clamp(0.028 * shift, 0.012, 0.06);
            sub1 += subCut * (n2 - sub1);
            sub2 += subCut * (sub1 - sub2);
            float sub = sub2 * (1.25f / MathF.Sqrt(subCut)) * (float)(0.42 * invDist * (0.15 + 1.25 * exhaustCone));

            // 4. Real fighter-jet afterburner shock-cell crackle (asymmetric sharp tearing snaps in the exhaust cone!)
            if (n3 > 0.982f) burstEnv = MathF.Max(burstEnv, 0.7f + 0.6f * Next01(ref seed));
            burstEnv *= 0.965f;
            float snap = (n1 > 0f ? n1 * n1 * n1 : -0.35f * n1 * n1) * (0.35f + 2.2f * burstEnv);
            crackLp += (float)(0.32 * shift) * (snap - crackLp);
            float crackle = MathF.Tanh(crackLp * 1.8f) * (float)(0.58 * invDist * exhaustCone);

            // 5. Faint turbine intake whine only on approach
            whinePhase = (whinePhase + Math.Tau * (1250.0 * shift) / rate) % Math.Tau;
            float whine = (float)(Math.Sin(whinePhase) * 0.025 * invDist * approachMask);

            a[i] = (float)((rip + roarLow + roarMid + sub + crackle + whine) * env);
        }

        // Warm saturation & peak normalize to 0.90
        float peak = 0.001f;
        for (int i = 0; i < n; i++)
        {
            a[i] = MathF.Tanh(a[i] * 1.35f);
            peak = MathF.Max(peak, MathF.Abs(a[i]));
        }
        float gain = 0.90f / peak;
        for (int i = 0; i < n; i++) a[i] *= gain;
        return a;
    }

    static float Next01(ref uint x)
    {
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        return x / (float)uint.MaxValue;
    }
}

/// <summary>
/// Real-time physical aeroacoustic stream for Giant Stobe's massive cleaver (ISampleStream).
/// Driven every frame by the blade's live tip speed (m/s) and flat-to-motion angle (rad):
/// combines Kuramoto-coupled Strouhal vortex shedding (edge + flat bluff roar), Rossiter fuller sing,
/// and Brooks-Pope-Marcolini trailing-edge hiss scaled by Curle's u^3 dipole law.
/// </summary>
public sealed class AeroBladeStream : ISampleStream
{
    public const int Rate = 22050;
    const int Strips = 6;
    // Giant Stobe cleaver dimensions at 1.0x Behemoth scale (~7.5 m blade, 0.95 m wide, 0.14 m spine, 0.22 m fuller groove)
    readonly double _width, _thick, _groove;
    readonly double[] _edgePhase = new double[Strips], _flatPhase = new double[Strips], _groovePhase = new double[Strips];
    AeroFoil.HissFilter _hiss;
    uint _seed;

    volatile float _speed, _angle, _level;
    float _atSpeed, _atAngle, _atLevel;
    readonly float _smooth;

    public AeroBladeStream(uint seed, float scale = 1f)
    {
        _seed = seed | 1;
        double s = Math.Clamp(scale, 0.5, 4.0);
        _width = 0.85 * s;
        _thick = 0.12 * s;
        _groove = 0.20 * s;
        _smooth = 1f / (0.018f * Rate);
        for (int k = 0; k < Strips; k++)
        {
            _edgePhase[k] = Rand01() * Math.Tau;
            _flatPhase[k] = Rand01() * Math.Tau;
            _groovePhase[k] = Rand01() * Math.Tau;
        }
    }

    /// <summary>Updates live blade tip speed (m/s), flat-angle-of-attack (rad, 0=edge-on, pi/2=flat-on), and mix level (0..1).</summary>
    public void Set(float speedMps, float angleRad, float level)
    {
        _speed = float.IsFinite(speedMps) ? Math.Clamp(speedMps, 0f, 180f) : 0f;
        _angle = float.IsFinite(angleRad) ? Math.Clamp(angleRad, 0f, MathF.PI * 0.5f) : 0.25f;
        _level = float.IsFinite(level) ? Math.Clamp(level, 0f, 1f) : 0f;
    }

    public void Read(Span<float> buffer)
    {
        for (int i = 0; i < buffer.Length; i++) buffer[i] = Next();
    }

    float Next()
    {
        _atSpeed += (_speed - _atSpeed) * _smooth;
        _atAngle += (_angle - _atAngle) * _smooth;
        _atLevel += (_level - _atLevel) * _smooth;
        if (_atLevel < 0.001f || _atSpeed < 3.5f) return 0f;

        double uTip = _atSpeed;
        double angle = _atAngle;
        double torn = AeroFoil.Smooth(7.0, 16.0, angle * 180.0 / Math.PI);
        // Curle u^3 loudness compressed gently for game speakers
        double energy = Math.Clamp(Math.Pow(uTip / 42.0, 2.2), 0.0, 1.35);

        double sum = 0.0;
        for (int k = 0; k < Strips; k++)
        {
            double frac = (k + 0.5) / Strips;
            double u = uTip * (0.28 + 0.72 * frac);   // root moves slower than tip
            if (u < 2.5) continue;
            double taper = 1.0 - 0.30 * frac;
            double wStrip = _width * taper;
            double th = _thick * taper;
            double seen = wStrip * Math.Sin(angle) + th * Math.Cos(angle);

            // Edge-on Strouhal shedding
            double st = AeroFoil.Strouhal(u * th / AeroFoil.KinematicViscosity);
            double fEdge = Math.Min(st * u / th, Rate * 0.40);
            double pullE = (k > 0 ? Math.Sin(_edgePhase[k - 1] - _edgePhase[k]) : 0.0)
                         + (k + 1 < Strips ? Math.Sin(_edgePhase[k + 1] - _edgePhase[k]) : 0.0);
            _edgePhase[k] = (_edgePhase[k] + (Math.Tau * fEdge / Rate) * (1.0 + 0.03 * pullE + (Rand01() - 0.5) * 0.035)) % Math.Tau;
            double wE = Math.Sin(_edgePhase[k]);
            sum += 0.14 * Math.Sqrt(1.0 - torn) * wE * (1.0 + 0.25 * wE * wE);

            // Flat-on bluff-body deep roar (Fage & Johansen St = 0.16)
            double fFlat = Math.Clamp(0.16 * u / Math.Max(seen, 0.04), 24.0, Rate * 0.35);
            double pullF = (k > 0 ? Math.Sin(_flatPhase[k - 1] - _flatPhase[k]) : 0.0)
                         + (k + 1 < Strips ? Math.Sin(_flatPhase[k + 1] - _flatPhase[k]) : 0.0);
            _flatPhase[k] = (_flatPhase[k] + (Math.Tau * fFlat / Rate) * (1.0 + 0.03 * pullF + (Rand01() - 0.5) * 0.09)) % Math.Tau;
            double wF = Math.Sin(_flatPhase[k]);
            sum += 0.24 * Math.Sqrt(torn) * wF * (1.0 + 0.25 * wF * wF);

            // Rossiter groove / fuller metallic sing
            double fGroove = Math.Clamp(u / _groove * 0.75 / (u / AeroFoil.Sound + 1.75), 60.0, Rate * 0.40);
            _groovePhase[k] = (_groovePhase[k] + (Math.Tau * fGroove / Rate) * (1.0 + (Rand01() - 0.5) * 0.02)) % Math.Tau;
            sum += 0.055 * Math.Sqrt(1.0 - torn) * Math.Sin(_groovePhase[k]);
        }

        // Trailing-edge turbulent boundary-layer hiss
        float noise = (Rand01() + Rand01() + Rand01() - 1.5f) * 2f;
        float hissHz = AeroFoil.TrailingEdgeHertz(uTip * 0.75, _width, torn);
        float rush = _hiss.Step(noise, hissHz, Rate, 1.05f) * 0.52f;

        float outSample = (float)((sum * 0.55 + rush) * energy * _atLevel);
        return float.IsFinite(outSample) ? PlaneVoice.Soft(outSample) : 0f;
    }

    float Rand01()
    {
        _seed ^= _seed << 13;
        _seed ^= _seed >> 17;
        _seed ^= _seed << 5;
        return _seed / (float)uint.MaxValue;
    }
}
