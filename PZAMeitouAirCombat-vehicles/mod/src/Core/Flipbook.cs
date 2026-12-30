// Stobe's Foundry by PZA: what a blast's flipbook sprites show at an age (0.15.1). Author: PZA. Licence: GPLv3 or later.
// The explosion overhaul, stage 3 (user 2026-12-12: "make all the explosion stuff we're doing in Stobe's Foundry the level of a staple mod"; research
// handoff docs/foundry-explosion-research-2026-12-12.md section 1): a rendered smoke burst (Unity Labs' Explosion01-nofire, CC0, 5 x 5 frames)
// that rises and spreads into the dust column, and a fireball (Unity Labs' FireBall01, CC0, 8 x 8 frames) added as light for its first moment.
// They replace the game's stretched dust-storm wall at a blast's core, the likely cause of the "pixelated when stretched" look. Pure: the fuzz
// checks it.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>One sprite as the pass draws it: the middle (world), its size (u), the smoke frame (0..SmokeFrames-1, fractional: blended), the
/// smoke's opacity, the fireball frame and how bright the fire is (0: none).</summary>
public readonly record struct FlipSprite(Vector3 At, float Size, float SmokeFrame, float SmokeAlpha, float FireFrame, float Fire)
{
    /// <summary>0.17.3: drawn from the high-resolution burst sheet (Explosion02HD: fire turning to smoke, its own colours) at SmokeFrame.</summary>
    public bool Hd { get; init; }
    /// <summary>0.17.8: Fire lights the smoke itself warm from below (a glowing cap), instead of drawing the fireball sheet over it: no
    /// separate fire discs.</summary>
    public bool Ember { get; init; }
}

/// <summary>How one kind of blast plays: the smoke's life (s), its size at the start and at the end (u), how high it climbs (share of the end size),
/// the fire's peak (linear HDR) and its fade (s).</summary>
public readonly record struct FlipLook(float Life, float Start, float End, float Rise, float Fire, float FireFade)
{
    /// <summary>0.17.3 (user 2026-12-13: "I want to see high res, amazing ass explosions"): the high-resolution burst at the blast's core: its
    /// sprite's size (u; the fireball fills about half the frame) and how long its 25 frames play (s); 0: none.</summary>
    public float HdSize { get; init; }
    public float HdLife { get; init; }
    /// <summary>Drawn with the volumetric mushroom too, however long it lasts.</summary>
    public bool Stays { get; init; }
}

public static class Flipbook
{
    public const int SmokeColumns = 5, SmokeFrames = 25, FireColumns = 8, FireFrames = 64;
    /// <summary>The fireball's frames a second, and how long it shows at most (s).</summary>
    public const float FireRate = 40f, FireLast = 0.45f;
    /// <summary>The smoke fades over this last share of its life.</summary>
    public const float FadeShare = 0.35f;

    /// <summary>The look of an effect kind (AirSystem's Fx numbers); null: no flipbook (a muzzle, a whoosh, a building's dust).</summary>
    public static FlipLook? Of(byte kind) => kind switch
    {
        13 => new(2.0f, 22f, 60f, 0.35f, 0f, 0.10f) { HdSize = 170f, HdLife = 1.6f },       // field shell
        14 => new(2.6f, 35f, 95f, 0.40f, 0f, 0.12f) { HdSize = 260f, HdLife = 2.0f },       // howitzer shell
        1 => new(2.2f, 30f, 80f, 0.40f, 0f, 0.12f) { HdSize = 230f, HdLife = 1.8f },        // rocket, warhead
        6 => new(3.0f, 55f, 140f, 0.45f, 0f, 0.14f) { HdSize = 380f, HdLife = 2.2f },       // a classic IED or mine
        9 => new(4.0f, 100f, 260f, 0.50f, 0f, 0.18f) { HdSize = 650f, HdLife = 2.6f },      // a big IED or mine
        16 => new(5.5f, 220f, 520f, 0.45f, 0f, 0.30f) { HdSize = 620f, HdLife = 2.6f },   // 0.17.34: crisp 62 m HD fire core (was stretched 240 m) under the volumetric mushroom
        18 => new(5.5f, 180f, 560f, 0.15f, 0f, 0.25f) { HdSize = 1500f, HdLife = 2.8f },   // 0.17.28: intercepted ballistic missile sky airburst
        17 => new(3.0f, 60f, 220f, 0.20f, 3.0f, 0.30f),    // 0.17.0: a missile's lift-off out of its silo
        AirBombs.Fx => new(4.8f, 130f, 330f, 0.45f, 0f, 0.20f) { HdSize = 850f, HdLife = 2.8f },   // an aircraft's bomb
        11 => new(3.2f, 70f, 210f, 0.25f, 0f, 0.1f),       // building collapse: crisp HD dust dome (no fire; replaces stretched Haboob_cloud)
        2 => new(1.8f, 18f, 55f, 0.25f, 0f, 0.1f),         // a stone landing: dust, no fire
        _ => null,
    };

    /// <summary>The dust and smoke an aircraft's bomb throws up, over its burst: three puffs one above the other, each starting this far up (u), the higher the longer: a
    /// column of about 50 m that can be read from where it was dropped.</summary>
    public static readonly (float Up, FlipLook Look)[] Column =
    [
        (60f, new(6.5f, 90f, 260f, 0.35f, 0f, 0.1f) { Stays = true }),
        (170f, new(8f, 80f, 280f, 0.45f, 0f, 0.1f) { Stays = true }),
        (280f, new(9.5f, 60f, 320f, 0.5f, 0f, 0.1f) { Stays = true }),
    ];

    /// <summary>0.17.3: the high-resolution burst of a blast at <paramref name="at"/> at <paramref name="age"/> s: its 25 frames over HdLife,
    /// sitting a third of its size up (the fireball's middle), fading over its last fifth; null when the look has none or it is over.</summary>
    public static FlipSprite? Burst(in FlipLook look, Vector3 at, float age)
    {
        if (!(look.HdSize > 0f) || !(look.HdLife > 0f) || !(age >= 0f) || age >= look.HdLife || !AirMath.Ok(at)) return null;
        float u = age / look.HdLife;
        float frame = MathF.Min(u * (HdFrames - 1), HdFrames - 1.001f);
        float fade = u < 0.8f ? 1f : (1f - u) / 0.2f;
        return new FlipSprite(at + new Vector3(0, 0.3f * look.HdSize, 0), look.HdSize, frame, Math.Clamp(fade, 0f, 1f), 0f, 0f) { Hd = true };
    }

    public const int HdColumns = 5, HdFrames = 25;

    /// <summary>The sprite of a blast at <paramref name="at"/> of look <paramref name="look"/> at <paramref name="age"/> s; null once it is over
    /// (or not finite).</summary>
    public static FlipSprite? At(in FlipLook look, Vector3 at, float age)
    {
        if (!(age >= 0f) || !(look.Life > 0f) || age >= look.Life || !float.IsFinite(at.X) || !float.IsFinite(at.Y) || !float.IsFinite(at.Z)) return null;
        float u = age / look.Life;
        // fast out, slow in: a burst spreads quickly, then drifts
        float grow = 1f - (1f - u) * (1f - u) * (1f - u);
        float size = look.Start + (look.End - look.Start) * grow;
        float fade = u < 1f - FadeShare ? 1f : (1f - u) / FadeShare;
        float frame = MathF.Min(u * (SmokeFrames - 1), SmokeFrames - 1.001f);
        float fire = age < FireLast && look.Fire > 0f ? look.Fire * MathF.Exp(-age / MathF.Max(look.FireFade, 0.01f)) : 0f;
        float fireFrame = (age * FireRate) % FireFrames;
        var middle = at + new Vector3(0f, look.Rise * look.End * grow + 0.3f * size, 0f);
        return new FlipSprite(middle, size, frame, Math.Clamp(fade, 0f, 1f), fireFrame, fire);
    }
}

/// <summary>The blasts whose flipbooks are playing; Step gives the nearest few as sprites (FlipbookShader.Slots).</summary>
public sealed class FlipList
{
    const int Keep = 32;
    readonly List<(FlipLook Look, Vector3 At, double Born)> _live = [];
    /// <summary>0.17.2: the missiles' mushroom clouds (at most two: two missiles in flight at most).</summary>
    readonly List<(Vector3 At, double Born)> _clouds = [];
    /// <summary>0.17.13: the missiles' aftermaths (haze, pall, fires, ash), at most two, kept for Aftermath.AfterLife.</summary>
    readonly List<(Vector3 At, double Born)> _after = [];

    public int Count => _live.Count;
    public void Clear() { _live.Clear(); _clouds.Clear(); _after.Clear(); }

    /// <summary>0.17.13: the aftermaths alive at <paramref name="now"/>: where and how old (s).</summary>
    public (Vector3 At, float Age)[] Aftermaths(double now)
    {
        _after.RemoveAll(c => !(now >= c.Born - 1) || now - c.Born >= Aftermath.AfterLife);
        return [.. _after.Select(c => (c.At, (float)Math.Max(0, now - c.Born)))];
    }

    /// <summary>0.17.21: the mushroom clouds alive at <paramref name="now"/>: where and how old (s), for volumetric raymarching.</summary>
    public (Vector3 At, float Age)[] Clouds(double now)
    {
        _clouds.RemoveAll(c => !(now >= c.Born - 1) || now - c.Born >= Mushroom.Life);
        return [.. _clouds.Select(c => (c.At, (float)Math.Max(0, now - c.Born)))];
    }

    public bool Add(byte kind, Vector3 at, double now)
    {
        if (kind == 16 && double.IsFinite(now) && AirMath.Ok(at))
        {
            if (_clouds.Count >= 6) _clouds.RemoveAt(0);
            _clouds.Add((at, now));
            if (_after.Count >= 2) _after.RemoveAt(0);
            _after.Add((at, now));
        }
        if (Flipbook.Of(kind) is not { } look || !double.IsFinite(now)) return false;
        if (_live.Count >= Keep) _live.RemoveAt(0);
        _live.Add((look, at, now));
        if (kind == AirBombs.Fx)
            foreach (var (up, puff) in Flipbook.Column)
            {
                if (_live.Count >= Keep) _live.RemoveAt(0);
                _live.Add((puff, at + new Vector3(0, up, 0), now));
            }
        return true;
    }

    /// <summary>The live sprites at simulation time <paramref name="now"/>, at most <paramref name="max"/>, nearest the eye first.</summary>
    public FlipSprite[] Step(double now, Vector3 eye, int max, bool fullStem = true, float fires = 0f, bool mushroomSprites = true)
    {
        _after.RemoveAll(c => !(now >= c.Born - 1) || now - c.Born >= Aftermath.AfterLife);
        _live.RemoveAll(b => !(now >= b.Born - 1) || now - b.Born >= b.Look.Life);
        _clouds.RemoveAll(c => !(now >= c.Born - 1) || now - c.Born >= Mushroom.Life);
        if (_live.Count == 0 && (!mushroomSprites || _clouds.Count == 0) && (_after.Count == 0 || !(fires > 0f)) || max <= 0) return [];
        // a mushroom's sprites come first (they make one shape: none of them is dropped for a nearer puff), then the nearest puffs
        var cloud = new List<FlipSprite>();
        if (mushroomSprites) foreach (var c in _clouds) cloud.AddRange(Mushroom.Sprites(c.At, (float)Math.Max(0, now - c.Born), fullStem));
        // 0.17.13: the aftermath's fires and smoke come next (one shape with the cloud: kept before nearer puffs)
        if (fires > 0f) foreach (var c in _after) cloud.AddRange(Aftermath.Sprites(c.At, (float)Math.Max(0, now - c.Born), fires));
        if (cloud.Count > max) cloud.RemoveRange(max, cloud.Count - max);
        var shown = new List<FlipSprite>(_live.Count);
        foreach (var b in _live)
        {
            float age = (float)Math.Max(0, now - b.Born);
            // 0.17.34: keep the crisp 62 m HD fire burst on impact, skip only the redundant low-res smoke puff when volumetric mushroom is on
            if (mushroomSprites || b.Look.Stays || b.Look.Life < 5.0f)
                if (Flipbook.At(b.Look, b.At, age) is { } s) shown.Add(s);
            if (Flipbook.Burst(b.Look, b.At, age) is { } hd) shown.Add(hd);
        }
        shown.Sort((x, y) => Vector3.DistanceSquared(x.At, eye).CompareTo(Vector3.DistanceSquared(y.At, eye)));
        if (shown.Count > max - cloud.Count) shown.RemoveRange(Math.Max(0, max - cloud.Count), shown.Count - Math.Max(0, max - cloud.Count));
        shown.AddRange(cloud);
        // drawn far to near, so the nearer smoke covers the farther
        shown.Sort((x, y) => Vector3.DistanceSquared(y.At, eye).CompareTo(Vector3.DistanceSquared(x.At, eye)));
        return [.. shown];
    }
}

/// <summary>
/// 0.17.2 (user 2026-12-13: "Does the ballistic missile have a mushroom cloud?"): the ballistic missile's mushroom cloud, as flipbook sprites,
/// a closed form of its age (pure: the fuzz checks it):
///   M1 flash: a fireball at the ground for FlashSeconds, bright;
///   M2 stem: StemSprites smoke sprites stacked from the ground to the cap, the cap's height H(a) = Rise (1 - e^(-a / RiseTau));
///   M3 cap: a sprite at the top and CapSprites round it on a ring that widens, R(a) = CapStart + CapSpread (1 - e^(-a / SpreadTau)),
///      its underside glowing (fire) for the first CapGlowSeconds, its smoke churning slowly through the sheet's middle frames;
///   M4 base surge: SurgeSprites on the ground on a ring racing out and slowing, gone by SurgeSeconds;
///   everything fades over the last FadeSeconds of Life. Units u (10 a metre), seconds of game time.
/// </summary>
public static class Mushroom
{
    public const float Life = 50f, FadeSeconds = 15f, FlashSeconds = 1.6f;
    // 0.17.3 (user 2026-12-13, "Yes, add it": visible across the map): 500 m tall (was 250), the cap and the stem half as wide again. The
    // cloud is a screen pass, not world geometry: the game's view distance and particle culling never apply, past the far plane the depth
    // reads as sky (drawn), a hill nearer than it still hides it; its colour is taken from what is behind it, so fog tints it but never hides it.
    public const float Rise = 5000f, RiseTau = 8f;
    // 0.17.16 (Meitou's lead on the user's clip, 2026-12-13: "need more of a mushroom cloud"): a wider, domed cap with a second ring rolling
    // under its rim (the toroid), its underside fiery for longer, on a narrower stem
    public const float CapStart = 500f, CapSpread = 1300f, SpreadTau = 10f, CapGlowSeconds = 12f;
    /// <summary>The cap's size (u) is Scale x (CapBase + CapGrow x the spread); CapSizeMax at full spread.</summary>
    public const float CapBase = 600f, CapGrow = 1100f;
    public const float CapSizeMax = Scale * (CapBase + CapGrow);
    /// <summary>The under-rolling ring: its sprites, how far in (share of the cap ring) and how far under the cap's middle (share of the cap size).</summary>
    public const int UnderSprites = 5;
    public const float UnderIn = 0.72f, UnderDrop = 0.32f, DomeUp = 0.28f;
    /// <summary>The stem's and cap's sizes are this many times the 0.17.2 ones.</summary>
    public const float Scale = 1.5f;
    public const float SurgeStart = 300f, SurgeEnd = 1600f, SurgeTau = 6f, SurgeSeconds = 24f;
    // 0.17.8 (user 2026-12-13: "can the explosion (from mushroom cloud) be made to look 'smoother'"; the clips showed a cap of six separate
    // fireballs with white cores and a stem of beads with gaps): more sprites, each stem sprite at least StemOverlap times the gap to the next,
    // the surge's sprites sized to their share of the ring, the cap's glow on the smoke (Ember), everything fading in.
    public const int StemSprites = 7, CapSprites = 6, SurgeSprites = 5;
    /// <summary>0.17.9 (user 2026-12-13, after the 0.17.8 clip: the stem still a stack of puffs with a gap under the cap; "Yes as an optional and
    /// on by default feature"): the full stem, the setting "Full mushroom stem": more, closer sprites (a sprite's smoke fills only about half its
    /// square, so 1.8 gaps still showed sky), reaching up under the cap.</summary>
    public const int StemSpritesFull = 11;
    public const float StemOverlapFull = 2.6f, StemReachFull = 0.94f;
    /// <summary>The cap's middle sprite and its ring sprites, in cap sizes.</summary>
    public const float CapMiddle = 1.7f, CapRingSize = 1.35f;
    public const float StemOverlap = 1.8f, SurgeOverlap = 0.8f, CapFadeIn = 1.2f, SurgeFadeIn = 0.6f, CapGlow = 2.0f;
    /// <summary>The most sprites one cloud draws.</summary>
    public const int MaxSprites = 2 + StemSpritesFull + 2 + CapSprites + UnderSprites + SurgeSprites;

    /// <summary>M2: the cap's height over the ground (u) at <paramref name="age"/> s.</summary>
    public static float Height(float age) => age > 0 && float.IsFinite(age) ? Rise * (1f - MathF.Exp(-age / RiseTau)) : 0f;

    /// <summary>The gap between two stem sprites (u) at <paramref name="age"/> s.</summary>
    public static float StemGap(float age, bool full = false) => Height(age) * (full ? StemReachFull / StemSpritesFull : 0.92f / StemSprites);

    /// <summary>The number of stem sprites.</summary>
    public static int Stems(bool full) => full ? StemSpritesFull : StemSprites;

    /// <summary>The height (share of the cap's) of stem sprite <paramref name="i"/>.</summary>
    public static float StemAt(int i, bool full) => full ? 0.03f + StemReachFull * (i + 0.5f) / StemSpritesFull : 0.92f * (i + 0.5f) / StemSprites;

    /// <summary>M2: the size of stem sprite <paramref name="i"/> (0 at the foot): thinner at the bottom, never smaller than StemOverlap gaps, so
    /// the stem is one column, not beads.</summary>
    public static float StemSize(float age, int i, bool full = false)
    {
        if (!(age > 0f) || !float.IsFinite(age)) return Scale * 180f;
        float k = (i + 0.5f) / Stems(full), grow = 1f - MathF.Exp(-age / SpreadTau);
        return MathF.Max(Scale * (180f + 260f * k * MathF.Min(1f, age / 4f) + 120f * grow), (full ? StemOverlapFull : StemOverlap) * StemGap(age, full));
    }

    /// <summary>The cap's middle (for the camera's look at the cloud).</summary>
    public static Vector3 Cap(Vector3 at, float age) => at + new Vector3(0, Height(age), 0);

    /// <summary>M1-M4: the cloud's sprites at <paramref name="age"/> s after the impact at <paramref name="at"/>; none past its life.</summary>
    public static List<FlipSprite> Sprites(Vector3 at, float age, bool full = true)
    {
        var list = new List<FlipSprite>(MaxSprites);
        if (!(age >= 0f) || age >= Life || !AirMath.Ok(at)) return list;
        float fade = age < Life - FadeSeconds ? 1f : (Life - age) / FadeSeconds;
        float h = Height(age), grow = 1f - MathF.Exp(-age / SpreadTau);
        // M1 the flash
        if (age < FlashSeconds)
            list.Add(new FlipSprite(at + new Vector3(0, 200f, 0), 900f + 1200f * age / FlashSeconds, 0f, 0f, (age * Flipbook.FireRate) % Flipbook.FireFrames,
                6f * (1f - age / FlashSeconds)));
        // 0.17.3: the high-resolution burst at its foot, 3.5 s, under the stem
        if (age < 3.5f)
            list.Add(new FlipSprite(at + new Vector3(0, 700f, 0), 2400f, MathF.Min(age / 3.5f * (Flipbook.HdFrames - 1), Flipbook.HdFrames - 1.001f),
                Math.Clamp(age < 2.8f ? 1f : (3.5f - age) / 0.7f, 0f, 1f), 0f, 0f) { Hd = true });
        // M2 the stem: thinner at the bottom, its smoke a little ahead in the sheet higher up
        for (int i = 0, n = Stems(full); i < n; i++)
        {
            float size = StemSize(age, i, full);
            list.Add(new FlipSprite(at + new Vector3(0, h * StemAt(i, full), 0), size, Churn(age, i), Math.Clamp(fade * MathF.Min(1f, age / 0.8f), 0f, 1f), 0f, 0f));
        }
        // M3 the cap: a middle and a ring round it, rolling outward; its underside lit by the fire for the first seconds
        float capSize = Scale * (CapBase + CapGrow * grow);
        float cool = age < CapGlowSeconds ? 1f - age / CapGlowSeconds : 0f;
        float glow = CapGlow * cool * cool;   // eases out: no step where it ends
        float capIn = Math.Clamp(fade * MathF.Min(1f, age / CapFadeIn), 0f, 1f);
        // 0.17.9: the middle and the ring sprites larger (1.7 and 1.35 cap sizes, were 1.2 and 1): seen from the side, the ring's outer puffs
        // stood apart from the middle like ears (a sprite's smoke fills about half its square)
        list.Add(new FlipSprite(at + new Vector3(0, h, 0), capSize * CapMiddle, Churn(age, 7), capIn, 0f, glow) { Ember = true });
        // 0.17.16: the dome over the middle (no glow: the top is the cooled smoke)
        list.Add(new FlipSprite(at + new Vector3(0, h + DomeUp * capSize, 0), capSize * 1.25f, Churn(age, 9), capIn, 0f, 0f));
        float ring = CapStart + CapSpread * grow;
        // 0.17.16: the under-rolling ring: in from the rim and below, turning the other way, the fire's glow strongest there
        for (int i = 0; i < UnderSprites; i++)
        {
            float a = (i + 0.5f) / UnderSprites * MathF.Tau - 0.2f * age;
            var p = at + new Vector3(MathF.Cos(a) * ring * UnderIn, h - UnderDrop * capSize, MathF.Sin(a) * ring * UnderIn);
            list.Add(new FlipSprite(p, capSize * 1.05f, Churn(age, 31 + i), capIn, 0f, glow * 1.1f) { Ember = true });
        }
        for (int i = 0; i < CapSprites; i++)
        {
            float a = i / (float)CapSprites * MathF.Tau + 0.15f * age;   // the roll: the ring turns slowly
            var p = at + new Vector3(MathF.Cos(a) * ring, h - 0.12f * capSize, MathF.Sin(a) * ring);
            list.Add(new FlipSprite(p, capSize * CapRingSize, Churn(age, 11 + i), capIn, 0f, glow * 0.7f) { Ember = true });
        }
        // M4 the base surge: dust racing out over the ground, slowing, thinning
        if (age < SurgeSeconds)
        {
            float r = SurgeStart + (SurgeEnd - SurgeStart) * (1f - MathF.Exp(-age / SurgeTau));
            float thin = Math.Clamp((1f - age / SurgeSeconds) * MathF.Min(1f, age / SurgeFadeIn), 0f, 1f) * fade;
            float size = 380f + SurgeOverlap * MathF.Tau * r / SurgeSprites;   // each sprite covers its share of the ring
            for (int i = 0; i < SurgeSprites; i++)
            {
                float a = (i + 0.5f) / SurgeSprites * MathF.Tau;
                list.Add(new FlipSprite(at + new Vector3(MathF.Cos(a) * r, 60f, MathF.Sin(a) * r), size, Churn(age, 21 + i), thin, 0f, 0f));
            }
        }
        return list;
    }

    /// <summary>A sprite's smoke frame: through the sheet's billowing middle (frames 4-18) and back, slowly, offset per sprite. 0.17.8: a
    /// cosine, not a triangle, so the smoke eases to a stop and back instead of snapping into reverse.</summary>
    static float Churn(float age, int n)
    {
        float u = (age * 0.35f + n * 0.37f) % 2f;
        return 4f + 14f * (0.5f - 0.5f * MathF.Cos(MathF.PI * u));
    }
}
