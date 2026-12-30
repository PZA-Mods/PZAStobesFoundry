// Stobe's Foundry by PZA: the aircraft's voices (2026-12-25). Author: PZA. Licence: GPLv3 or later.
// User after the first flight: "it's VERY LACKING IN SOUND!". Every voice is a stream (ISampleStream, asked for samples on the audio thread) made here, a
// stand-in for a recording: put a WAV with the name in Files into mod/sounds and it is played instead, with the same throttle, speed and distance.
// The host writes the volatile fields (PlaneSound.cs), the audio thread reads them and glides to them, so nothing clicks.
using Meitou.Game.Audio;

namespace PZA.AirCombat.Meitou;

/// <summary>The first nine sound until stopped, the guns while the trigger is down, the rest once.</summary>
public enum PlaneTone { Propeller, Jet, Wind, Stall, Whistle, Siren, Cabin, Hover, Rotor, GunLight, GunHeavy, GunCannon, Hit, Crash, FlyBy, Start, Explode, BombRush, Whizz, HoverStart }

public sealed class PlaneVoice : ISampleStream
{
    public const int MadeRate = 22050, FileRate = 44100;
    /// <summary>A recording's file name under mod/sounds, in PlaneTone's order. 16-bit PCM, mono or stereo, at most 20 s; the first nine should loop.</summary>
    public static readonly string[] Files = ["plane_propeller.wav", "plane_jet.wav", "plane_wind.wav", "plane_stall.wav", "plane_whistle.wav", "plane_siren.wav", "plane_cabin.wav", "plane_hover.wav", "plane_rotor.wav", "plane_gun_light.wav", "plane_gun_heavy.wav",
        "plane_gun_cannon.wav", "plane_hit.wav", "plane_crash.wav", "plane_flyby.wav", "plane_start.wav", "plane_explode.wav", "plane_bomb_rush.wav", "plane_whizz.wav", "plane_hover_start.wav"];
    /// <summary>More single shots of the heavy gun, taken in turn with plane_gun_heavy.wav.</summary>
    public static readonly string[] MoreShots = ["plane_gun_heavy_2.wav", "plane_gun_heavy_3.wav", "plane_gun_heavy_4.wav"];
    /// <summary>The same for the light gun.</summary>
    public static readonly string[] MoreLight = ["plane_gun_light_2.wav", "plane_gun_light_3.wav", "plane_gun_light_4.wav"];
    /// <summary>A jet from the pilot's seat, where plane_cabin.wav is the propeller craft's.</summary>
    public const string JetCabin = "plane_jet_cabin.wav";
    /// <summary>The same for the cannon.</summary>
    public static readonly string[] MoreCannon = ["plane_gun_cannon_2.wav", "plane_gun_cannon_3.wav", "plane_gun_cannon_4.wav"];
    /// <summary>More strikes of rounds on metal, taken in turn with plane_hit.wav.</summary>
    public static readonly string[] MoreHits = ["plane_hit_2.wav", "plane_hit_3.wav", "plane_hit_4.wav"];
    /// <summary>More rounds passing close, taken in turn with plane_whizz.wav; the last holds three cracks and comes half as often.</summary>
    public static readonly string[] MoreWhizzes = ["plane_whizz_2.wav", "plane_whizz_3.wav", "plane_whizz_5.wav", "plane_whizz_4.wav"];
    /// <summary>A craft under steady fire (Core\PlaneFeel.cs, HitRhythm).</summary>
    public const string HitBurst = "plane_hit_burst.wav";
    /// <summary>What rolls off after a burst, heard once the trigger is let go.</summary>
    public const string GunEcho = "plane_gun_echo.wav";
    /// <summary>A gun too fast to hear its shots (Airframe.Roars): its loop, its first moments, its end, and the far echo (may be missing). Made by tools/audio/make_roar.py;
    /// without the first three the gun fires its shots like the others.</summary>
    public static readonly string[] RoarFiles = ["plane_gun_roar.wav", "plane_gun_roar_start.wav", "plane_gun_roar_end.wav", "plane_gun_roar_far.wav"];
    /// <summary>A jet spooling up, where plane_start.wav is the propeller craft's.</summary>
    public const string JetStart = "plane_jet_start.wav";
    /// <summary>More recordings of a propeller craft going by, taken in turn with plane_flyby.wav.</summary>
    public static readonly string[] MorePasses = ["plane_flyby_2.wav", "plane_flyby_3.wav", "plane_flyby_4.wav"];
    /// <summary>The craft is nearest this long after a recorded fly-by begins (s; LEAD in tools/audio/make_p51.py).</summary>
    public const float PassLead = 1.2f;
    /// <summary>The mix: how loud each voice is by itself.</summary>
    /// <summary>The tone plane_whistle.wav holds: played along the made whistle's own fall in pitch.</summary>
    public const float WhistleHertz = 2000f;
    static readonly float[] s_mix = [0.62f, 0.62f, 0.5f, 0.3f, 0.35f, 0.8f, 0.75f, 1f, 0.95f, 0.75f, 0.85f, 1f, 0.8f, 0.95f, 0.7f, 0.62f, 0.95f, 0.45f, 0.9f, 1f];

    public static bool IsGun(PlaneTone t) => t is PlaneTone.GunLight or PlaneTone.GunHeavy or PlaneTone.GunCannon;
    public static bool IsOnce(PlaneTone t) => t >= PlaneTone.Hit;

    /// <summary>Samples a second.</summary>
    public int Rate { get; }
    /// <summary>A one-shot's length, s.</summary>
    public float Seconds => _clip is null ? float.PositiveInfinity : _clip.Length / (float)Rate;

    // ---- written by the host
    /// <summary>How loud (0..1), how fast it turns (0..1), the pitch (1: as it is; the Doppler shift and slow motion), shots a second, the trigger.</summary>
    volatile float _level, _revs, _pitch = 1f, _shotRate = 10f;
    volatile bool _firing;

    public void Set(float level, float revs, float pitch, float shotRate = 10f, bool firing = false)
    {
        static float In(float v, float lo, float hi, float or) => float.IsFinite(v) ? Math.Clamp(v, lo, hi) : or;
        if (firing && !_firing) _spells++;
        (_level, _revs, _pitch, _shotRate, _firing) = (In(level, 0, 1, 0), In(revs, 0, 1, 0), In(pitch, 0.25f, 2.5f, 1), In(shotRate, 0.5f, 60, 10), firing);
    }

    /// <summary>How often the trigger went down: a tap too short for the audio thread to see still gives its shot.</summary>
    volatile int _spells;
    /// <summary>One shot, of a trigger already up again.</summary>
    public void Shot() => _spells++;

    // ---- the audio thread's own
    int _spellsHeard;
    /// <summary>For the log: shots cut off by later ones, and times the audio came for its samples a quarter of a second late.</summary>
    public int Cut { get; private set; }
    public int Late { get; private set; }
    long _t0;
    double _given, _ahead = double.PositiveInfinity;
    readonly PlaneTone _tone;
    readonly float[]? _clip;
    readonly bool _recorded;
    readonly float _k, _slow;
    readonly double[] _shots = [-1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1];
    float _atLevel, _atRevs, _atPitch = 1f, _lp, _lp2, _lp3;
    AeroFoil.HissFilter _aeroHiss;
    double _a, _b, _c, _play, _toShot;
    int _next;
    /// <summary>A gun's recorded shots (the first is _clip) and which one each place in _shots rings with.</summary>
    readonly float[][] _takes;
    readonly int[] _take = new int[16];
    uint _x;
    /// <summary>Shots begun so far (the fuzz counts them).</summary>
    public int Begun { get; private set; }

    /// <param name="tone">Which voice.</param>
    /// <param name="seed">Its noise.</param>
    /// <param name="recorded">The recording at FileRate, or null: the made voice.</param>
    /// <summary>A gun's echo at FileRate (only with a recorded gun). Before it plays.</summary>
    public float[]? Echo { get; init; }
    /// <summary>Two echoes may overlap: where each is (samples, -1: silent), at the end of its burst.</summary>
    double _echo0 = -1, _echo1 = -1;
    bool _wasFiring;
    /// <summary>The roar's four recordings at FileRate, in RoarFiles' order. Before it plays.</summary>
    public float[][]? Roar { get; init; }
    /// <summary>How much of the far echo is heard (0..1).</summary>
    public float Far { get => _far; set => _far = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0f; }
    volatile float _far = 1f;
    /// <summary>The start's hand-over to the loop, the end's from it, the echo's delay, the shortest burst (s); the first two are cut into the files too.</summary>
    readonly double[] _ends = [-1, -1, -1, -1, -1, -1];   // taps in a row: each end rings out
    const float RoarIn = 0.15f, RoarOut = 0.02f, RoarAway = 0.18f, RoarLeast = 0.12f;
    /// <summary>Samples since the trigger went down, how open the gate is (0..1), where the loop, the end and the echo are.</summary>
    double _on = -1, _gate, _loopAt, _farAt = double.NaN, _hold;

    /// <param name="more">A gun's other shots, at FileRate.</param>
    public PlaneVoice(PlaneTone tone, uint seed, float[]? recorded = null, IReadOnlyList<float[]>? more = null)
    {
        (_tone, _x, _recorded) = (tone, seed | 1, recorded is { Length: > 1 });
        Rate = _recorded ? FileRate : MadeRate;
        _clip = _recorded ? recorded : IsGun(tone) || IsOnce(tone) ? Made(tone) : null;
        _takes = _clip is null ? [] : _recorded && more is not null ? [_clip, .. more.Where(m => m.Length > 1)] : [_clip];
        (_k, _slow) = (1 / (0.012f * Rate), 1 / (0.09f * Rate));
        if (IsOnce(tone)) _atLevel = -1;   // takes its level at once
    }

    /// <summary>Begins a one-shot this far in (s), swelling up instead of at once. Before it plays.</summary>
    public void Skip(float seconds)
    {
        if (!IsOnce(_tone) || !(seconds > 0.02f) || !float.IsFinite(seconds)) return;
        (_play, _atLevel) = (seconds * (double)Rate, 0);
    }

    public void Read(Span<float> buffer)
    {
        long t = System.Diagnostics.Stopwatch.GetTimestamp();
        if (_t0 == 0) _t0 = t;
        double behind = (t - _t0) / (double)System.Diagnostics.Stopwatch.Frequency - _given / Rate;
        _ahead = Math.Min(_ahead, behind);
        if (behind - _ahead > 0.25) { Late++; _ahead = behind; }
        _given += buffer.Length;
        for (int i = 0; i < buffer.Length; i++) buffer[i] = Next();
    }

    /// <summary>One sample in [-1, 1].</summary>
    public float Next()
    {
        _atLevel = _atLevel < 0 ? _level : _atLevel + (_level - _atLevel) * _k;
        _atRevs += (_revs - _atRevs) * _slow;
        _atPitch += (_pitch - _atPitch) * _slow;
        float v = _tone switch
        {
            _ when IsGun(_tone) => Guns(),
            _ when IsOnce(_tone) => At(_play, false),
            _ when _recorded => At(_play, true),
            PlaneTone.Propeller => Propeller(),
            PlaneTone.Jet => Jet(),
            PlaneTone.Wind => Wind(),
            PlaneTone.Stall => Stall(),
            PlaneTone.Siren => Siren(),
            PlaneTone.Cabin => Cabin(),
            PlaneTone.Hover => Hum(),
            PlaneTone.Rotor => Blades(),
            _ => Whistle(),
        };
        if (_clip is not null && !IsGun(_tone))
        {
            _play += _atPitch * (_tone is PlaneTone.Propeller or PlaneTone.Jet or PlaneTone.Cabin ? 0.7f + 0.6f * _atRevs : _tone == PlaneTone.Siren ? 0.5f + 0.55f * _atRevs
                : _tone == PlaneTone.Whistle ? (BombWhistles.LowHertz + BombWhistles.HertzSpan * _atRevs) / WhistleHertz
                : _tone == PlaneTone.Hover ? 0.97f + 0.06f * _atRevs : 1f);
            if (!IsOnce(_tone)) _play %= _clip.Length;
        }
        if (_recorded && _tone == PlaneTone.Jet) v *= 1.6f;   // the jet's recording lies 4 dB under the propeller's
        v *= _atLevel * s_mix[(int)_tone];
        return float.IsFinite(v) ? Math.Clamp(v, -1f, 1f) : 0f;
    }

    /// <summary>The clip at a place between two samples; past its end: silence, or its start again.</summary>
    float At(double place, bool loop) => At(_clip!, place, loop);

    static float At(float[] clip, double place, bool loop)
    {
        int i = (int)place;
        if (i >= clip.Length - 1 && !loop || i < 0) return 0f;
        float a = clip[i % clip.Length], b = clip[(i + 1) % clip.Length];
        return a + (b - a) * (float)(place - i);
    }

    /// <summary>Shots at their rate while the trigger is down, each ringing out over the next ones.</summary>
    float Guns()
    {
        if (Roar is { Length: 4 } roar && roar[0].Length > 1) return Roaring(roar);
        bool fires = _firing, tap = _spells != _spellsHeard;
        _toShot = Math.Max(_toShot - _shotRate / Rate, fires ? -1 : 0);
        if (fires || tap)
        {
            fires = true;
            if (_toShot <= 0)
            {
                _spellsHeard = _spells;
                _toShot = Math.Max(_toShot + 1, 0);
                if (_shots[_next] >= 0) Cut++;
                (_shots[_next], _take[_next]) = (0, Begun % _takes.Length);
                _next = (_next + 1) % _shots.Length;
                Begun++;
            }
        }
        float sum = 0;
        if (Echo is { Length: > 1 } echo && _recorded)
        {
            // each on a free place: one that still rolls is never cut off
            if (_wasFiring && !fires && Begun > 0) { if (_echo0 < 0) _echo0 = 0; else if (_echo1 < 0) _echo1 = 0; }
            _wasFiring = fires;
            double step = _atPitch * (_tone == PlaneTone.GunCannon ? 0.85 : 1);   // the bigger gun's rolls lower
            if (_echo0 >= 0) { sum += At(echo, _echo0, false); _echo0 = _echo0 + step < echo.Length ? _echo0 + step : -1; }
            if (_echo1 >= 0) { sum += At(echo, _echo1, false); _echo1 = _echo1 + step < echo.Length ? _echo1 + step : -1; }
        }
        for (int i = 0; i < _shots.Length; i++)
        {
            if (_shots[i] < 0) continue;
            var shot = _takes[_take[i]];
            sum += At(shot, _shots[i], false);
            _shots[i] += _atPitch * (1f + 0.03f * ((i * 5 % 8) / 3.5f - 1f));   // no two shots quite alike
            if (_shots[i] >= shot.Length) _shots[i] = -1;
        }
        return Soft(sum);
    }

    /// <summary>One unbroken roar while the trigger is down: its start, then the loop for as long as it takes, its end, and the burst's echo from far off.</summary>
    float Roaring(float[][] r)
    {
        if (_spells != _spellsHeard) { _spellsHeard = _spells; _hold = RoarLeast * Rate; }
        bool fires = _firing || _hold > 0;
        _hold = Math.Max(0, _hold - 1);
        // the shots are counted, not heard: the log compares them with the rounds fired
        _toShot = Math.Max(_toShot - _shotRate / Rate, fires ? -1 : 0);
        if (fires && _toShot <= 0) { _toShot += 1; Begun++; }
        if (fires && !_wasFiring) { if (_gate <= 0) _on = 0; if (_farAt < 0) _farAt = double.NaN; }   // on again before its echo came: it is still the same burst
        if (!fires && _wasFiring) { int free = Array.FindIndex(_ends, e => e < 0); if (free >= 0) _ends[free] = 0; if (!(_farAt >= 0)) _farAt = -RoarAway * Rate; }
        _wasFiring = fires;
        double step = _atPitch;
        float sum = 0;
        if (_on >= 0)
        {
            _gate = fires ? _on == 0 ? 1 : Math.Min(1, _gate + 1 / (RoarOut * Rate)) : Math.Max(0, _gate - 1 / (RoarOut * Rate));   // let go and pressed at once: no step
            float stays = MathF.Sin((float)_gate * MathF.PI / 2);
            float swell = Math.Clamp((float)((_on - (r[1].Length - RoarIn * Rate)) / (RoarIn * Rate)), 0f, 1f);
            sum += stays * (At(r[1], _on, false) + MathF.Sin(swell * MathF.PI / 2) * At(r[0], _loopAt, true));
            _loopAt = (_loopAt + step) % r[0].Length;
            _on = _gate > 0 ? _on + step : -1;
        }
        for (int i = 0; i < _ends.Length; i++)
        {
            if (_ends[i] < 0) continue;
            sum += At(r[2], _ends[i], false);
            _ends[i] = _ends[i] + step < r[2].Length ? _ends[i] + step : -1;
        }
        if (!double.IsNaN(_farAt))
        {
            if (_farAt >= 0) sum += _far * At(r[3], _farAt, false);
            _farAt = _farAt + step < r[3].Length ? _farAt + step : double.NaN;
        }
        return Soft(sum);
    }

    /// <summary>Under 1 whatever comes in, untouched up to 0.75, without a step or a kink between.</summary>
    public static float Soft(float x)
    {
        const float from = 0.75f;
        float a = MathF.Abs(x);
        return a <= from ? x : MathF.CopySign(from + (1 - from) * MathF.Tanh((a - from) / (1 - from)), x);
    }

    float Noise() => Noise(ref _x);

    static float Noise(ref uint x)
    {
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        return x / (float)uint.MaxValue * 2f - 1f;
    }

    static float Turn(ref double phase, double hertz, int rate)
    {
        phase = (phase + hertz / rate) % 1;
        return MathF.Sin((float)(phase * Math.Tau));
    }

    /// <summary>A piston engine and its blades: a buzz of pulses (32 a second idling, 94 flat out) with a rougher one half as fast, and air chopped by them.</summary>
    float Propeller()
    {
        double hertz = (32 + 62 * _atRevs) * _atPitch;
        _a = (_a + hertz / Rate) % 1;
        float w = (float)(_a * Math.Tau), rough = Turn(ref _b, hertz * 0.503, Rate);
        float buzz = MathF.Sin(w) + 0.62f * MathF.Sin(2 * w + 0.4f) + 0.45f * MathF.Sin(3 * w + 1.1f) + 0.3f * MathF.Sin(4 * w) + 0.2f * MathF.Sin(6 * w + 0.7f) + 0.13f * MathF.Sin(9 * w);
        _lp += (0.1f + 0.12f * _atRevs) * (Noise() - _lp);
        float chop = 0.5f + 0.5f * MathF.Sin(w);
        return MathF.Tanh(0.95f * buzz + 0.45f * rough) * 0.62f + _lp * chop * (0.5f + 0.9f * _atRevs);
    }

    /// <summary>The propeller's engine from the pilot's seat, without its recording: the same one through the cab's walls.</summary>
    float Cabin()
    {
        _lp2 += 0.1f * (Propeller() - _lp2);
        return 1.4f * _lp2;
    }

    /// <summary>A jet: a roar that opens up with the throttle over a deep rumble, and the turbine's whine.</summary>
    float Jet()
    {
        float n = Noise();
        _lp += (0.05f + 0.2f * _atRevs) * (n - _lp);
        _lp2 += 0.35f * (_lp - _lp2);
        _lp3 += 0.012f * (n - _lp3);
        double hertz = (620 + 1500 * _atRevs) * _atPitch;
        float whine = Turn(ref _a, hertz, Rate) + 0.5f * Turn(ref _b, hertz * 1.51, Rate);
        return _lp2 * (0.9f + 0.9f * _atRevs) + _lp3 * 2.6f + whine * (0.07f - 0.03f * _atRevs);
    }

    /// <summary>The air past the wings and cab: physical Brooks-Pope-Marcolini trailing-edge turbulent hiss + subtle Strouhal air-whistle rising with airspeed.</summary>
    float Wind()
    {
        float n = (Noise() + Noise() + Noise()) * 0.58f;
        float speedMps = 30f + 195f * _atRevs;
        float hz = AeroFoil.TrailingEdgeHertz(speedMps, 1.35, 0.14) * _atPitch;
        float rush = _aeroHiss.Step(n, hz, Rate, 1.05f);
        float shed = Turn(ref _c, (340.0 + 680.0 * _atRevs) * _atPitch, Rate) * (0.04f * _atRevs * _atRevs);
        float breathe = 1.0f + 0.04f * Turn(ref _a, 0.7, Rate) + 0.025f * Turn(ref _b, 2.3, Rate);
        return (rush * 1.15f + shed) * breathe;
    }

    /// <summary>The stall horn: a reedy tone, five times a second.</summary>
    float Stall()
    {
        _c = (_c + 5.0 / Rate) % 1;
        float gate = Math.Clamp((float)Math.Min(_c, 0.55 - _c) * 40f, 0f, 1f);
        float tone = Turn(ref _a, 740, Rate) + 0.5f * Turn(ref _b, 1480, Rate) + 0.25f * Turn(ref _play, 2220, Rate);
        return gate * tone * 0.55f;
    }

    /// <summary>A falling bomb: high when it is let go (revs 1), lower as it falls faster.</summary>
    float Whistle()
    {
        double hertz = (480 + 1150 * _atRevs) * _atPitch * (1 + 0.006 * Turn(ref _b, 6.5, Rate));
        _lp += 0.25f * (Noise() - _lp);
        return 0.7f * Turn(ref _a, hertz, Rate) + 0.18f * Turn(ref _c, hertz * 2.02, Rate) + 0.35f * _lp;
    }

    /// <summary>A jump jet's thrusters without their recording: a hum at 109 Hz in rough air.</summary>
    float Hum()
    {
        double hertz = 109 * (0.97 + 0.06 * _atRevs) * _atPitch;
        _lp += 0.08f * (Noise() - _lp);
        return 0.12f * Turn(ref _a, hertz, Rate) + 0.06f * Turn(ref _b, hertz * 2, Rate) + 0.5f * _lp;
    }

    /// <summary>A helicopter's main rotor (physical aeroacoustic blade-pass + trailing-edge vortex rush): 9 beats/s starting and 18 in flight,
    /// combining periodic blade-pass thump with Brooks-Pope-Marcolini turbulent blade-tip air cut.</summary>
    float Blades()
    {
        double hertz = (9 + 9 * _atRevs) * _atPitch;
        float n = Noise();
        _lp += 0.12f * (n - _lp);
        float beat = 0.5f + 0.5f * Turn(ref _a, hertz, Rate), slap = beat * beat * beat;
        slap *= slap;
        float tipSpeed = 75f + 125f * _atRevs;
        float rushHz = AeroFoil.TrailingEdgeHertz(tipSpeed, 0.52, 0.24) * _atPitch * (0.85f + 0.35f * beat);
        float aeroRush = _aeroHiss.Step(n, rushHz, Rate, 1.0f);
        return slap * (0.52f * Turn(ref _b, 62 * _atPitch, Rate) + 0.28f * Turn(ref _c, 104 * _atPitch, Rate) + 0.75f * _lp + 0.65f * aeroRush) + 0.14f * _lp + 0.22f * aeroRush;
    }

    /// <summary>The dive siren without its recording (PZA's, plane_siren.wav at 1,170 Hz): the same tone, its overtones and its flutter.</summary>
    float Siren()
    {
        double hertz = 1170 * (0.5 + 0.55 * _atRevs) * _atPitch * (1 + 0.012 * Turn(ref _b, 11, Rate));
        float w = Turn(ref _a, hertz, Rate);
        return 0.55f * w + 0.3f * Turn(ref _c, hertz * 2, Rate) * (0.6f + 0.4f * w);
    }

    static readonly float[]?[] s_made = new float[Files.Length][];

    /// <summary>The made shot, hit, crash or fly-by (kept: the same every time).</summary>
    public static float[] Made(PlaneTone tone)
    {
        if (s_made[(int)tone] is { } done) return done;
        if (tone == PlaneTone.FlyBy) return s_made[(int)tone] = AeroFoil.SynthesizeFlyBy(MadeRate, 2.2f);
        // seconds, the thump's first and last pitch (Hz), how fast it dies (1/s), its share, the crack's length (s) and share, the tail's share
        var (secs, from, to, dies, thump, snap, crack, tail) = tone switch
        {
            PlaneTone.GunLight => (0.16f, 190f, 95f, 30f, 0.55f, 0.010f, 0.65f, 0.35f),
            PlaneTone.GunHeavy => (0.26f, 130f, 58f, 17f, 0.8f, 0.014f, 0.7f, 0.45f),
            PlaneTone.GunCannon => (0.5f, 92f, 36f, 8.5f, 1.0f, 0.02f, 0.75f, 0.6f),
            PlaneTone.Hit => (0.3f, 160f, 80f, 20f, 0.5f, 0.012f, 0.6f, 0.2f),
            PlaneTone.Crash => (1.6f, 70f, 28f, 3.2f, 0.9f, 0.05f, 0.7f, 0.9f),
            PlaneTone.Explode => (1.4f, 80f, 30f, 3.5f, 1f, 0.04f, 0.8f, 0.9f),
            PlaneTone.Whizz => (0.35f, 900f, 300f, 12f, 0.1f, 0.008f, 1f, 0.4f),
            _ => (1.2f, 0f, 0f, 0f, 0f, 0f, 0f, 1f),
        };
        var a = new float[(int)(secs * MadeRate)];
        uint x = 0x5DEECE6Du + (uint)tone * 7919u;
        double phase = 0, p1 = 0, p2 = 0, p3 = 0;
        float lp = 0, lp2 = 0;
        for (int i = 0; i < a.Length; i++)
        {
            float t = i / (float)MadeRate, n = Noise(ref x), v;
            float end = Math.Clamp((secs - t) / (0.25f * secs), 0f, 1f);   // silent at its end: no click
            if (tone == PlaneTone.FlyBy)
            {
                // a swell of air whose edge falls as it goes away
                float u = t / secs, swell = MathF.Pow(MathF.Sin(MathF.PI * MathF.Pow(u, 0.7f)), 2);
                lp += (0.42f - 0.33f * u) * (n - lp);
                lp2 += 0.02f * (n - lp2);
                v = swell * (1.1f * lp + 2.2f * lp2);
            }
            else
            {
                float die = MathF.Exp(-t * dies);
                lp += (tone == PlaneTone.GunLight ? 0.3f : 0.14f) * (n - lp);
                v = thump * die * Turn(ref phase, to + (from - to) * MathF.Exp(-t * dies * 1.6f), MadeRate) + (t < snap ? crack * n * (1 - t / snap) : 0) + tail * lp * MathF.Exp(-t * dies * 0.7f);
                if (tone == PlaneTone.Hit) v += MathF.Exp(-t * 16) * (0.3f * Turn(ref p1, 431, MadeRate) + 0.22f * Turn(ref p2, 1127, MadeRate)) + MathF.Exp(-t * 30) * 0.18f * Turn(ref p3, 1873, MadeRate);
                if (tone == PlaneTone.Crash) v += lp * MathF.Exp(-t * 2.2f) * (MathF.Abs(MathF.Sin(t * 23f + 3f * MathF.Sin(t * 9f))) > 0.72f ? 1.3f : 0.2f);   // tearing metal in bites
            }
            a[i] = Math.Clamp(v * MathF.Sqrt(end), -1f, 1f);
        }
        return s_made[(int)tone] = a;
    }

    /// <summary>A 16-bit PCM WAV as one channel at FileRate; null: no such thing, or longer than 20 s.</summary>
    public static float[]? Wav(ReadOnlySpan<byte> file)
    {
        static uint U4(ReadOnlySpan<byte> b) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(b);
        static int U2(ReadOnlySpan<byte> b) => System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(b);
        if (file.Length < 44 || !file[..4].SequenceEqual("RIFF"u8) || !file[8..12].SequenceEqual("WAVE"u8)) return null;
        int channels = 0, rate = 0;
        for (long at = 12; at + 8 <= file.Length;)
        {
            var head = file[(int)at..];
            long size = U4(head[4..]);
            var body = head[8..];
            if (head[..4].SequenceEqual("fmt "u8))
            {
                if (size < 16 || body.Length < 16 || U2(body[14..]) != 16 || U2(body) is not (1 or 0xFFFE)) return null;
                (channels, rate) = (U2(body[2..]), (int)Math.Min(U4(body[4..]), 1000000u));
                if (channels is not (1 or 2) || rate is < 8000 or > 96000) return null;
            }
            else if (head[..4].SequenceEqual("data"u8))
            {
                if (channels == 0) return null;
                int frames = (int)(Math.Min(size, body.Length) / (2 * channels));
                if (frames < 2 || frames > 20L * rate) return null;
                var one = new float[frames];
                for (int i = 0; i < frames; i++)
                {
                    float v = 0;
                    for (int c = 0; c < channels; c++) v += System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(body[(2 * (i * channels + c))..]);
                    one[i] = v / (32768f * channels);
                }
                if (rate == FileRate) return one;
                var made = new float[Math.Max(2, (int)((long)frames * FileRate / rate))];
                for (int i = 0; i < made.Length; i++)
                {
                    double place = (double)i * rate / FileRate;
                    int k = Math.Min((int)place, frames - 1), l = Math.Min(k + 1, frames - 1);
                    made[i] = one[k] + (one[l] - one[k]) * (float)Math.Clamp(place - k, 0, 1);
                }
                return made;
            }
            at += 8 + size + (size & 1);
        }
        return null;
    }
}
