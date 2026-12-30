// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// The hit cue's sound (user 2026-12-28: "metal fleshy woody thuds"; "those are perfect"): one thud out of three of the game's own impact recordings,
// a blade on a body for the flesh, a punch for the weight and metal for the edge. Pure: it only mixes what it is handed. The recordings are the
// game's, read from the player's own install when the cue is switched on (HitCue); none of them ships with the mod.
namespace PZA.AirCombat.Meitou;

public static class HitMix
{
    public const int Rate = 44100;
    public const float LightSeconds = 0.22f, HeavySeconds = 0.42f;

    /// <summary>One recording in a layer: its number in SFX_General_Bank, how fast it plays, its level, and when it starts in the layer (samples; below 0: already under way).</summary>
    public readonly record struct Take(uint Media, float Speed, float Level, int At);

    /// <summary>A layer: its recordings and the band it keeps (Hz; 0: open), its share of the mix, and how fast it fades by itself (s; 0: with the rest).</summary>
    public readonly record struct Layer(Take[] Takes, float Above, float Below, float Share, float Fade);

    // the takes of the two hits the user chose (found again in the game's bank by comparing the sound, 2026-12-28)
    public static readonly Layer[] Light =
    [
        new([new(286207990, 0.7985f, 1f, -3549)], 250f, 3200f, 0.8f, 0f),
        new([new(114661436, 1.3235f, 1f, -2053)], 0f, 900f, 1f, 0f),
        new([new(53491765, 1.2465f, 1f, -2318)], 1800f, 0f, 0.45f, 0.05f),
    ];
    public static readonly Layer[] Heavy =
    [
        new([new(947677207, 0.9845f, 0.929f, -9370), new(891871, 0.8255f, 0.390f, -3230), new(766353233, 0.8855f, 1f, 3938)], 250f, 3200f, 0.8f, 0f),
        new([new(769998873, 1.1410f, 0.995f, -8229), new(811097956, 1.0660f, 1f, -2086), new(344099095, 1.0745f, 0.999f, 5082)], 0f, 900f, 1f, 0f),
        new([new(296017297, 1.2900f, 0.950f, -8141), new(214746501, 1.3520f, 0.865f, -1998), new(1009444546, 1.3570f, 1f, 5170)], 1800f, 0f, 0.45f, 0.09f),
    ];

    /// <summary>Every recording the two hits need.</summary>
    public static IEnumerable<uint> Needed => Light.Concat(Heavy).SelectMany(l => l.Takes).Select(t => t.Media).Distinct();

    /// <summary>One hit, mono in [-1, 1] at <see cref="Rate"/>: each layer in its band, evened to the same loudness at the strike, pressed together
    /// and faded as one. Null when a recording is missing or empty.</summary>
    public static float[]? Hit(Layer[] layers, float seconds, Func<uint, (float[] Mono, int Rate)?> recording)
    {
        int n = (int)(seconds * Rate), lead = (int)(0.05f * Rate);
        var sum = new float[n];
        foreach (var layer in layers)
        {
            var x = new float[n];
            foreach (var t in layer.Takes)
            {
                if (recording(t.Media) is not { Mono.Length: > 1, Rate: > 0 } r) return null;
                double step = (double)t.Speed * r.Rate / Rate;
                for (int i = Math.Max(0, t.At); i < n; i++)
                {
                    double at = (i - t.At) * step;
                    int a = (int)at;
                    if (a + 1 >= r.Mono.Length) break;
                    float w = (float)(at - a), v = r.Mono[a] * (1 - w) + r.Mono[a + 1] * w;
                    x[i] += (float.IsFinite(v) ? v : 0f) * t.Level;
                }
            }
            if (layer.Above > 0) Band(x, layer.Above, true);
            if (layer.Below > 0) Band(x, layer.Below, false);
            double power = 0;
            for (int i = 0; i < lead; i++) power += x[i] * x[i];
            float loud = (float)Math.Sqrt(power / lead);
            if (!(loud > 1e-7f)) return null;
            for (int i = 0; i < n; i++) sum[i] += x[i] / loud * layer.Share * (layer.Fade > 0 ? MathF.Exp(-(float)i / Rate / layer.Fade) : 1f);
        }
        float peak = 0f;
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / Rate;
            sum[i] = MathF.Tanh(0.55f * sum[i]) * MathF.Exp(-MathF.Max(0f, t - 0.03f) / (seconds / 4)) * MathF.Min(1f, i / 60f) * MathF.Min(1f, (n - i) / 900f);
            peak = MathF.Max(peak, MathF.Abs(sum[i]));
        }
        if (!(peak > 0)) return null;
        for (int i = 0; i < n; i++) sum[i] /= peak;
        return sum;
    }

    /// <summary>A second-order Butterworth filter over the whole, in place.</summary>
    static void Band(float[] x, float hz, bool high)
    {
        double w = 2 * Math.PI * hz / Rate, c = Math.Cos(w), al = Math.Sin(w) / 1.414, k = high ? (1 + c) / 2 : (1 - c) / 2;
        double b1 = high ? -2 * k : 2 * k, a0 = 1 + al, a1 = -2 * c, a2 = 1 - al, x1 = 0, x2 = 0, y1 = 0, y2 = 0;
        for (int i = 0; i < x.Length; i++)
        {
            double v = x[i], y = (k * v + b1 * x1 + k * x2 - a1 * y1 - a2 * y2) / a0;
            (x2, x1, y2, y1) = (x1, v, y1, y);
            x[i] = (float)y;
        }
    }
}
