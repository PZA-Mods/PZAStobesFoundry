// Stobe's Foundry by PZA: the blasts' flipbook sprites, drawn in a post pass (0.15.1). Author: PZA. Licence: GPLv3 or later.
// The explosion overhaul, stage 3. Meitou has no flipbook (sub-UV) particles, so the smoke burst and the fireball are drawn here: one Scene-stage
// post pass (before the exposure and bloom, so the fire glows) that puts each live sprite (Flipbook.At) on screen as a camera-facing square:
//   - the smoke: a frame of Unity Labs' Explosion01-nofire (CC0) blended with the next, its colour taken from the picture behind it (so it is
//     neither black at noon nor bright at night), dusty brown, soft against the scene's depth;
//   - the fire: a frame of Unity Labs' FireBall01 (CC0), added as HDR light, only in the first moment.
// Both sheets sit side by side in one 2048 x 1024 texture (mod folder flipbooks\), bound through Meitou's PostTexture (Meitou 0.27.1-nightly.20261207
// and later), reached by name: the mod is built against 0.25.0. Without it (an older Meitou, or the files missing) the pass is not added and
// the blasts look as before. Skipped (Prepare sets Skip) while no sprite is live: nothing between blasts.
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Meitou.Modding;

namespace PZA.AirCombat.Meitou;

public static class FlipbookShader
{
    /// <summary>Sprites drawn at once (uniform slots).</summary>
    public const int Slots = 48;   // 0.17.2: was 6; 0.17.8: 20; 0.17.9: 28; 0.17.13: 40; 0.17.16: 48, a mushroom cloud is 31 sprites and its aftermath 12 (each skips the pixels outside it at once)
    /// <summary>0.17.13: the aftermaths drawn at once (haze volumes; two missiles at most).</summary>
    public const int Hazes = 4;   // 0.17.16: two aftermaths and two poison clouds

    /// <summary>0.17.13: one aftermath's look this frame (world space): the haze cylinder, its density, and at the eye the pall (dark sky) and
    /// the ash. Set by the host's frame with Now.</summary>
    public readonly record struct HazeLook(Vector3 At, float Radius, float Height, float Density, float Pall, float Ash)
    {
        /// <summary>0.17.16: a poison cloud (chlorine yellow-green), not the aftermath's dust.</summary>
        public bool Gas { get; init; }
    }

    /// <summary>0.17.13: the aftermaths to draw (replaced whole) and the game clock for the ash.</summary>
    public static volatile HazeLook[] Haze = [];
    public static volatile float Clock;
    public const string SmokeFile = "flipbooks/explosion01_nofire_5x5.tga", FireFile = "flipbooks/fireball01_8x8.tga";
    /// <summary>0.17.3: the high-resolution burst (Explosion02HD, 2048 x 2048, 5 x 5 frames of 410 px), a texture of its own.</summary>
    public const string HdFile = "flipbooks/explosion02hd_5x5.tga";
    static object? s_hd;
    /// <summary>Whether the high-resolution burst is loaded (without it the bursts are left out and the game's own blast sprites play).</summary>
    public static bool HdReady => s_hd is not null;

    /// <summary>What the host's frame wants drawn (replaced whole, read by the render thread).</summary>
    public static volatile FlipSprite[] Now = [];

    /// <summary>0.17.3: the scene's far plane as the pass last saw it (u), for the mushroom's "near / far" log line.</summary>
    public static volatile float LastFar = float.NaN;

    static object? s_texture;
    static MethodInfo? s_bind;

    /// <summary>Whether the pass can work here: Meitou has PostTexture and the two sheets loaded.</summary>
    public static bool Ready => s_texture is not null;

    public static string Fragment(string depthGlsl)
    {
        var s = new StringBuilder();
        s.Append("""
            #version 330 core
            in vec2 vUv;
            out vec4 fragColour;
            uniform sampler2D uImage;
            uniform sampler2D uDepth;
            uniform sampler2D uAtlas;   // left half: the smoke, 5 x 5; right half: the fireball, 8 x 8 (alpha = its brightness)
            uniform sampler2D uHd;      // 0.17.3: the high-resolution burst, 5 x 5 (fire turning to smoke, its own colours)
            uniform vec2 uPlanes;
            uniform vec4 uLens;         // x tan(field of view / 2), y aspect, z 1 when vUv.y 0 is the top row (Metal)

            """);
        for (int i = 0; i < Hazes; i++)
            s.Append($"uniform vec4 uH{i};   // 0.17.13: xyz the haze's foot from the eye in view space, w its radius (0: none)\nuniform vec4 uP{i};   // x height (negative: a poison cloud), y density, z pall, w ash\n");
        s.Append("uniform vec4 uUp;   // xyz the world's up in view space, w the game clock (s)\n");
        s.Append("uniform vec4 uCamR; // 0.17.22: xyz world camera right (for 3D world-anchored ash)\n");
        s.Append("uniform vec4 uCamU; // 0.17.22: xyz world camera up\n");
        s.Append("uniform vec4 uCamF; // 0.17.22: xyz world camera +Z (back)\n");
        s.Append("uniform vec4 uEye;  // 0.17.22: xyz world camera position\n");
        for (int i = 0; i < Slots; i++)
            s.Append($"uniform vec4 uS{i};   // xyz the sprite from the eye in view space, w its size (u; 0: unused; negative: the high-resolution burst)\nuniform vec4 uT{i};   // x smoke frame, y smoke alpha, z fire frame, w fire (negative: the smoke glows warm from below, no fireball)\n");
        s.Append(depthGlsl);
        s.Append("""

            vec4 cell(float frame, float cols, vec2 q, float half_)
            {
                float f = floor(frame);
                vec2 c = vec2(mod(f, cols), floor(f / cols));
                // 0.17.3: kept half a texel inside its cell, so the next frame never shows as a hard line at the sprite's edge
                vec2 uv = (c + clamp(vec2(q.x, 1.0 - q.y), vec2(0.004), vec2(0.996))) / cols;
                return texture(uAtlas, vec2(uv.x * 0.5 + half_, uv.y));
            }

            vec4 hdCell(float frame, vec2 q)
            {
                float f = floor(frame);
                vec2 c = vec2(mod(f, 5.0), floor(f / 5.0));
                return texture(uHd, (c + clamp(vec2(q.x, 1.0 - q.y), vec2(0.002), vec2(0.998))) / 5.0);
            }

            void sprite(vec4 s, vec4 t, vec2 ndc, vec3 ray, float far, vec3 back, inout vec3 col)
            {
                bool hd = s.w < 0.0;
                float size = abs(s.w);
                if (size <= 0.0 || s.z > -1.0) return;
                float depth = -s.z;
                vec2 centre = vec2(s.x / (depth * uLens.x * uLens.y), s.y / (depth * uLens.x));
                float half_ = size * 0.5 / (depth * uLens.x);
                vec2 q = ((ndc - centre) * vec2(uLens.y, 1.0)) / (2.0 * half_) + 0.5;
                if (any(lessThan(q, vec2(0.0))) || any(greaterThan(q, vec2(1.0)))) return;
                float soft = clamp((far - (length(s.xyz) - 0.35 * size)) / (0.4 * size), 0.0, 1.0);
                // 0.17.8: a sprite the eye comes close to thins out (it used to fill the screen, blurred, then vanish in one frame)
                float nearFade = smoothstep(0.08 * size, 0.5 * size, depth);
                // 0.17.3: a soft rim, so a sheet whose frame is not clear to its edge never shows the square
                vec2 rim = smoothstep(vec2(0.0), vec2(0.08), q) * smoothstep(vec2(0.0), vec2(0.08), vec2(1.0) - q);
                soft *= rim.x * rim.y;
                if (soft <= 0.0) return;
                if (hd)
                {
                    // the burst's own colours (sRGB in the file: made linear), its fire bright enough to bloom, its smoke lit by the scene behind
                    vec4 m = mix(hdCell(t.x, q), hdCell(min(t.x + 1.0, 24.0), q), fract(t.x));
                    vec3 lin = pow(max(m.rgb, vec3(0.0)), vec3(2.2));
                    float glow = smoothstep(0.45, 0.95, max(m.r, max(m.g, m.b)));
                    float lum = dot(back, vec3(0.2126, 0.7152, 0.0722));
                    vec3 lit = lin * mix(0.45 + 1.4 * lum, 1.0, glow) + lin * glow * 5.0;
                    col = mix(col, lit, clamp(m.a * t.y * soft * nearFade, 0.0, 1.0));
                    return;
                }
                if (t.y > 0.0)
                {
                    vec4 a = cell(t.x, 5.0, q, 0.0);
                    vec4 b = cell(min(t.x + 1.0, 24.0), 5.0, q, 0.0);
                    vec4 m = mix(a, b, fract(t.x));
                    // 0.17.8: never quite black at night (a dark sky made the smoke hard black blots), and a round falloff, so
                    // neighbouring sprites melt into one cloud instead of showing each puff's outline
                    float lum = max(dot(back, vec3(0.2126, 0.7152, 0.0722)), 0.05);
                    float dens = dot(m.rgb, vec3(0.333));
                    vec3 dust = vec3(0.62, 0.52, 0.40) * (0.35 + 1.3 * dens) * lum * 1.25;
                    if (t.w < 0.0) dust += vec3(1.0, 0.42, 0.12) * (-t.w) * (0.25 + 0.75 * (1.0 - q.y)) * (0.4 + 0.6 * dens);
                    float round_ = 1.0 - smoothstep(0.55, 1.0, length(q - 0.5) * 2.0);
                    col = mix(col, dust, clamp(m.a * t.y * soft * nearFade * round_, 0.0, 1.0));
                }
                if (t.w > 0.0)
                {
                    // 0.17.8: blended with the next frame, like the smoke
                    float f0 = floor(t.z);
                    vec4 f = mix(cell(f0, 8.0, q, 0.5), cell(mod(f0 + 1.0, 64.0), 8.0, q, 0.5), t.z - f0);
                    col += f.rgb * f.a * t.w * soft;
                }
            }

            float hazeHash(vec3 p)
            {
                p = fract(p * 0.3183099 + 0.1);
                p *= 17.0;
                return fract(p.x * p.y * p.z * (p.x + p.y + p.z));
            }

            float hazeNoise(vec3 x)
            {
                vec3 i = floor(x), f = fract(x);
                f = f * f * (3.0 - 2.0 * f);
                return mix(
                    mix(mix(hazeHash(i + vec3(0,0,0)), hazeHash(i + vec3(1,0,0)), f.x),
                        mix(hazeHash(i + vec3(0,1,0)), hazeHash(i + vec3(1,1,0)), f.x), f.y),
                    mix(mix(hazeHash(i + vec3(0,0,1)), hazeHash(i + vec3(1,0,1)), f.x),
                        mix(hazeHash(i + vec3(0,1,1)), hazeHash(i + vec3(1,1,1)), f.x), f.y), f.z);
            }

            // 0.17.13 / 0.17.42: volumetric aftermath dust / poison gas cloud (foot c, radius r, height p.x, density p.y).
            // 6-step soft-feathered volumetric raymarch with 3D drifting billow noise so top & sides roll organically with ZERO flat ceiling/box lines!
            void haze(vec4 h, vec4 p, vec3 ray, float far, float lum, inout vec3 col)
            {
                if (h.w <= 0.0 || p.y <= 0.0) return;
                bool gas = p.x < 0.0;
                p.x = abs(p.x);
                vec3 u = normalize(uUp.xyz), c = h.xyz;
                vec3 a0 = ray - dot(ray, u) * u, b0 = -(c - dot(c, u) * u);
                float A = dot(a0, a0), B = 2.0 * dot(a0, b0), C = dot(b0, b0) - h.w * h.w;
                float t0 = 0.0, t1 = min(far, 1.0e6);
                if (A < 1.0e-6) { if (C > 0.0) return; }
                else
                {
                    float disc = B * B - 4.0 * A * C;
                    if (disc <= 0.0) return;
                    float q = sqrt(disc);
                    t0 = max(t0, (-B - q) / (2.0 * A));
                    t1 = min(t1, (-B + q) / (2.0 * A));
                }
                float du = dot(ray, u), cu = dot(c, u);
                float low = gas ? 0.0 : p.x;   // 0.33.0: dust fills the hollows too, as far below the impact as it stands above it
                if (abs(du) < 1.0e-5) { if (-cu < -low || -cu > p.x) return; }
                else
                {
                    float s0 = (cu - low) / du, s1 = (cu + p.x) / du;
                    t0 = max(t0, min(s0, s1));
                    t1 = min(t1, max(s0, s1));
                }
                float len = t1 - t0;
                if (len <= 0.0) return;

                float dt = len / 6.0;
                float optical = 0.0;
                float clock = uUp.w;
                float invR = 1.0 / max(1.0, h.w);
                float invH = 1.0 / max(1.0, p.x);
                for (int s = 0; s < 6; s++)
                {
                    float t = t0 + (float(s) + 0.5) * dt;
                    vec3 pt = ray * t - c;
                    float hVal = dot(pt, u);
                    float hFrac = hVal * invH;
                    if (!gas && hFrac < 0.0 && hFrac >= -1.0) hFrac = 0.0;
                    float rFrac = length(pt - u * hVal) * invR;
                    if (hFrac < 0.0 || hFrac > 1.0 || rFrac > 1.0) continue;

                    // 3D world-ish billowing cloud noise (drifting slowly with time)
                    vec3 np = pt * (2.6 * invR) + vec3(clock * 0.06, -clock * 0.04, clock * 0.05);
                    float n1 = hazeNoise(np);
                    float n2 = hazeNoise(np * 2.15 + vec3(4.3, 1.7, 7.9));
                    float billow = n1 * 0.65 + n2 * 0.35;

                    // Soft dome-shaped organic falloff: thick low dust bank rolling organically into sky with ZERO flat ceiling or vertical wall!
                    float hWarp = hFrac + (billow - 0.5) * 0.42;
                    float rWarp = rFrac + (billow - 0.5) * 0.34;
                    float dome = hWarp * hWarp * 0.95 + rWarp * rWarp * 0.85;
                    float vFade = 1.0 - smoothstep(0.18, 0.92, hWarp);
                    float rFade = 1.0 - smoothstep(0.28, 0.96, rWarp);
                    float shape = vFade * rFade * (1.0 - smoothstep(0.55, 1.05, dome));
                    optical += shape * (0.55 + 0.95 * billow) * dt;
                }

                float fog = 1.0 - exp(-p.y * optical * 1.45);
                if (fog <= 0.002) return;
                vec3 dust = (gas ? vec3(0.62, 0.70, 0.30) : vec3(0.50, 0.47, 0.33)) * (0.18 + 0.9 * lum);
                col = mix(col, dust, clamp(fog, 0.0, 0.94));
            }

            vec3 hash33(vec3 p)
            {
                p = fract(p * vec3(0.1031, 0.1030, 0.0973));
                p += dot(p, p.yxz + 33.33);
                return fract((p.xxy + p.yxx) * p.zyx);
            }

            // 0.17.22: 3D world-anchored, depth-tested falling ash: 3 depth shells around the camera in world space so turning/panning
            // moves with true parallax and foreground walls/characters/interiors (uDepth) naturally occlude ash behind them
            void ash(float amount, vec3 rd, float far, float t, float lum, inout vec3 col)
            {
                if (amount <= 0.0) return;
                vec3 ashCol = vec3(0.64, 0.61, 0.56) * (0.25 + 0.85 * lum);
                for (int k = 0; k < 3; k++)
                {
                    float dist = k == 0 ? 22.0 : (k == 1 ? 52.0 : 105.0);
                    if (dist >= far) continue;
                    float depthFade = smoothstep(0.0, 10.0, far - dist);
                    float cellSize = k == 0 ? 5.5 : (k == 1 ? 9.5 : 16.0);
                    float fallSpeed = k == 0 ? 1.4 : (k == 1 ? 1.0 : 0.7);
                    vec3 wp = uEye.xyz + rd * dist;
                    vec3 drift = vec3(sin(t * 0.45 + float(k) * 2.1 + wp.y * 0.025) * 0.45,
                                      t * fallSpeed,
                                      cos(t * 0.35 + float(k) * 1.3 + wp.x * 0.02) * 0.35);
                    vec3 g = wp / cellSize + drift;
                    vec3 cell = floor(g), f = fract(g);
                    vec3 r = hash33(cell + float(k) * 19.3);
                    if (r.x > 0.32) continue;
                    vec3 o = vec3(0.18) + 0.64 * r;
                    float rad = k == 0 ? 0.085 : (k == 1 ? 0.075 : 0.065);
                    float fleck = smoothstep(rad, 0.0, length(f - o));
                    float layerAlpha = k == 0 ? 0.68 : (k == 1 ? 0.50 : 0.35);
                    col = mix(col, ashCol, fleck * amount * layerAlpha * depthFade);
                }
            }

            void main()
            {
                vec2 uv = vUv;
                if (uLens.z > 0.5) uv.y = 1.0 - uv.y;
                vec2 ndc = 2.0 * uv - 1.0;
                vec3 ray = normalize(vec3(ndc.x * uLens.x * uLens.y, ndc.y * uLens.x, -1.0));
                float d = texture(uDepth, vUv).r;
                float far = depthIsSky(d) ? 1.0e9 : depthViewZ(d, uPlanes) / max(-ray.z, 0.05);
                vec4 src = texture(uImage, vUv);
                // 0.17.40 (the user, a screenshot of Stobe in the smoke: "optical illusions showing multiples of stobe and the town"): the
                // smoke's light came from four texels 2-3% of the screen around the pixel, which printed four faint copies of the picture
                // into every smoke and haze; it is now the scene's light from 16 fixed points across the screen, the same for every pixel
                vec3 back = vec3(0.0);
                for (int bi = 0; bi < 4; bi++)
                    for (int bj = 0; bj < 4; bj++)
                        back += texture(uImage, vec2(0.125 + 0.25 * float(bi), 0.125 + 0.25 * float(bj))).rgb;
                back *= 1.0 / 16.0;
                vec3 col = src.rgb;

            """);
        for (int i = 0; i < Slots; i++) s.Append($"    sprite(uS{i}, uT{i}, ndc, ray, far, back, col);\n");
        s.Append("""
                float lumB = max(dot(back, vec3(0.2126, 0.7152, 0.0722)), 0.05);
                // 0.17.13: the pall: the sky over an aftermath darkens to brown smoke (the strongest of the two)
                float pall = max(max(uP0.z, uP1.z), max(uP2.z, uP3.z));
                if (pall > 0.0 && far > 1.0e8) col = mix(col, col * vec3(0.50, 0.43, 0.33) * 0.55, clamp(pall * 1.5, 0.0, 1.0));

            """);
        for (int i = 0; i < Hazes; i++) s.Append($"    haze(uH{i}, uP{i}, ray, far, lumB, col);\n");
        s.Append("""
                vec3 rd = normalize(ray.x * uCamR.xyz + ray.y * uCamU.xyz + ray.z * uCamF.xyz);
                ash(max(max(uP0.w, uP1.w), max(uP2.w, uP3.w)), rd, far, uUp.w, lumB, col);
                fragColour = vec4(col, src.a);
            }
            """);
        return s.ToString();
    }

    /// <summary>Loads the sheets and makes the texture (Meitou's PostTexture by name). False, with one log line, when this Meitou lacks it or a
    /// file is missing.</summary>
    public static bool Load(string modFolder)
    {
        try
        {
            var asm = typeof(PostPass).Assembly;
            var texType = asm.GetType("Meitou.Modding.PostTexture");
            var fmt = asm.GetType("Meitou.Modding.PostTextureFormat");
            var filt = asm.GetType("Meitou.Modding.PostTextureFilter");
            var frame = asm.GetType("Meitou.Modding.PostPassFrame");
            if (texType is null || fmt is null || filt is null || frame is null)
            {
                Log.Line("flipbooks: off, this Meitou has no PostTexture (needs 0.27.1-nightly.20261207 or later): blasts keep the game's particles only");
                return false;
            }
            s_bind = frame.GetMethod("Bind", [typeof(string), texType]);
            var setPixels = texType.GetMethod("SetPixels", [typeof(ReadOnlySpan<byte>)]);
            var ctor = texType.GetConstructor([typeof(int), typeof(int), fmt, filt]);
            if (s_bind is null || setPixels is null || ctor is null)
            {
                Log.Line("flipbooks: off, Meitou's PostTexture has changed shape");
                return false;
            }
            var smoke = Tga.Read(Path.Combine(modFolder, SmokeFile));
            var fire = Tga.Read(Path.Combine(modFolder, FireFile));
            if (smoke is null || fire is null || smoke.Value.W != 1024 || smoke.Value.H != 1024 || fire.Value.W != 1024 || fire.Value.H != 1024)
            {
                Log.Line("flipbooks: off, the sheets are missing or not 1024 x 1024 (" + SmokeFile + ", " + FireFile + ")");
                return false;
            }
            var atlas = Atlas(smoke.Value.Rgba, fire.Value.Rgba);
            object tex = ctor.Invoke([2048, 1024, Enum.ToObject(fmt, 0), Enum.ToObject(filt, 0)]);
            // SetPixels takes a ReadOnlySpan<byte>: called through a typed delegate (a span cannot be boxed for Invoke)
            ((SetPixelsDelegate)Delegate.CreateDelegate(typeof(SetPixelsDelegate), tex, setPixels))(atlas);
            s_texture = tex;
            Log.Line("flipbooks: smoke and fireball sheets loaded (2048 x 1024): blasts draw a rendered smoke burst and fireball");
            // 0.17.3: the high-resolution burst, its own 2048 x 2048 texture (optional: without it the bursts are left out)
            if (Tga.Read(Path.Combine(modFolder, HdFile)) is { W: 2048, H: 2048 } hd)
            {
                object t2 = ctor.Invoke([2048, 2048, Enum.ToObject(fmt, 0), Enum.ToObject(filt, 0)]);
                ((SetPixelsDelegate)Delegate.CreateDelegate(typeof(SetPixelsDelegate), t2, setPixels))(hd.Rgba);
                s_hd = t2;
                Log.Line("flipbooks: high-resolution burst loaded (2048 x 2048, 410 px frames)");
            }
            else Log.Line("flipbooks: no high-resolution burst (" + HdFile + "): the game's own blast sprites play");
            return true;
        }
        catch (Exception e)
        {
            Log.Exception("flipbooks", e);
            return false;
        }
    }

    delegate void SetPixelsDelegate(ReadOnlySpan<byte> data);

    /// <summary>The two 1024 x 1024 RGBA sheets side by side, top row first; the fireball's alpha is its brightest channel (the sheet is RGB on black).</summary>
    public static byte[] Atlas(byte[] smoke, byte[] fire)
    {
        var a = new byte[2048 * 1024 * 4];
        for (int y = 0; y < 1024; y++)
        {
            Buffer.BlockCopy(smoke, y * 4096, a, y * 8192, 4096);
            for (int x = 0; x < 1024; x++)
            {
                int s = y * 4096 + x * 4, t = y * 8192 + 4096 + x * 4;
                byte r = fire[s], g = fire[s + 1], b = fire[s + 2];
                a[t] = r; a[t + 1] = g; a[t + 2] = b;
                a[t + 3] = Math.Max(r, Math.Max(g, b));
            }
        }
        return a;
    }

    /// <summary>The pass, not yet registered.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static PostPass MakePass() => new("pza aircombat flipbooks", Fragment(PostPass.DepthGlsl))
    {
        Stage = PostStage.Scene,
        Order = 55,   // before the shockwave pass (60), so its ring bends the smoke too
        Prepare = Prepare,
    };

    static void Prepare(PostPassFrame f)
    {
        var sprites = Now;
        var hazes = Haze;
        if (!f.HasScene || sprites.Length == 0 && hazes.Length == 0 || s_texture is null || s_bind is null)
        {
            f.Skip = true;
            return;
        }
        s_bind.Invoke(f, ["uAtlas", s_texture]);
        if (s_hd is not null) s_bind.Invoke(f, ["uHd", s_hd]);
        LastFar = f.Far;
        f.Set("uLens", new Vector4(MathF.Tan(f.FieldOfView / 2f), f.Aspect, f.TopDown ? 1f : 0f, 0f));
        // 0.17.13: the aftermaths: the haze's foot in view space, the world's up in view space
        var up = Vector3.TransformNormal(Vector3.UnitY, f.View);
        f.Set("uUp", new Vector4(float.IsFinite(up.X + up.Y + up.Z) && up.LengthSquared() > 1e-6f ? Vector3.Normalize(up) : Vector3.UnitY, Clock));
        var (camR, camU, camF) = MushroomShader.Basis(f.View);
        f.Set("uCamR", new Vector4(camR, 0f));
        f.Set("uCamU", new Vector4(camU, 0f));
        f.Set("uCamF", new Vector4(camF, 0f));
        f.Set("uEye", new Vector4(AirMath.Ok(f.Eye) ? f.Eye : default, 0f));
        for (int i = 0; i < Hazes; i++)
        {
            var (h, p) = i < hazes.Length ? HazeSlot(hazes[i], f.Eye, f.View) : default;
            f.Set("uH" + i, h);
            f.Set("uP" + i, p);
        }
        for (int i = 0; i < Slots; i++)
        {
            var (a, b) = i < sprites.Length && (s_hd is not null || !sprites[i].Hd) ? Slot(sprites[i], f.Eye, f.View) : default;
            f.Set("uS" + i, a);
            f.Set("uT" + i, b);
        }
        Counters.Add("draw.flipbook_frames");
    }

    /// <summary>0.17.13: an aftermath's two uniforms (the haze's foot in view space and radius; height, density, pall, ash), zero when not finite.</summary>
    public static (Vector4 H, Vector4 P) HazeSlot(in HazeLook h, Vector3 eye, Matrix4x4 view)
    {
        var at = Vector3.TransformNormal(h.At - eye, view);
        bool ok = float.IsFinite(at.X + at.Y + at.Z + h.Radius + h.Height + h.Density + h.Pall + h.Ash) && h.Radius > 0f && h.Height > 0f;
        return ok ? (new Vector4(at, h.Radius), new Vector4(h.Gas ? -h.Height : h.Height, MathF.Max(0f, h.Density), Math.Clamp(h.Pall, 0f, 1f), Math.Clamp(h.Ash, 0f, 1f))) : default;
    }

    /// <summary>A sprite's two uniforms for a camera at <paramref name="eye"/> turned by <paramref name="view"/>.</summary>
    public static (Vector4 S, Vector4 T) Slot(in FlipSprite p, Vector3 eye, Matrix4x4 view)
    {
        var at = Vector3.TransformNormal(p.At - eye, view);
        return float.IsFinite(at.X) && float.IsFinite(at.Y) && float.IsFinite(at.Z) && p.Size > 0f
            ? (new Vector4(at, p.Hd ? -p.Size : p.Size), new Vector4(p.SmokeFrame, p.SmokeAlpha, p.FireFrame, p.Ember ? -p.Fire : p.Fire))
            : default;
    }
}

/// <summary>An uncompressed TGA (type 2, 24 or 32 bits) as RGBA, top row first.</summary>
static class Tga
{
    public static (int W, int H, byte[] Rgba)? Read(string path)
    {
        if (!File.Exists(path)) return null;
        var b = File.ReadAllBytes(path);
        if (b.Length < 18 || b[2] != 2) return null;
        int idLen = b[0], w = b[12] | b[13] << 8, h = b[14] | b[15] << 8, bpp = b[16], desc = b[17];
        if (bpp is not (24 or 32) || w < 1 || h < 1) return null;
        int px = bpp / 8, start = 18 + idLen + (b[1] != 0 ? (b[5] | b[6] << 8) * ((b[7] + 7) / 8) : 0);
        if (start + w * h * px > b.Length) return null;
        bool top = (desc & 0x20) != 0;
        var rgba = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            int sy = top ? y : h - 1 - y;
            for (int x = 0; x < w; x++)
            {
                int s = start + (sy * w + x) * px, t = (y * w + x) * 4;
                rgba[t] = b[s + 2]; rgba[t + 1] = b[s + 1]; rgba[t + 2] = b[s];
                rgba[t + 3] = px == 4 ? b[s + 3] : (byte)255;
            }
        }
        return (w, h, rgba);
    }
}
