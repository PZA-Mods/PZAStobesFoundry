// Stobe's Foundry by PZA: volumetric raymarched mushroom clouds (0.17.21, prototype). Author: PZA. Licence: GPLv3 or later.
// Scene-stage post pass (Order 53, before flipbooks at 55 and shockwaves at 60) that raymarches each ballistic missile's mushroom cloud
// as a 3D animated volume instead of 31 camera-facing flipbook billboards:
//   - analytic bounding-cylinder + height-slab early-out (pixels outside cost one intersection; skipped when no cloud is live);
//   - smooth-unioned 3D SDF: rising tapered stem, domed cap with toroidally rolling rim, Wilson condensation collar, expanding base surge;
//   - 3-octave 3D fBM billow displacement with poloidal vortex advection in the cap and upward advection in the stem;
//   - Interleaved Gradient Noise ray-start jitter (blue-noise-like dithering, zero texture cost) so 24 steps stay smooth without banding;
//   - Beer's Law transmittance, Inigo Quilez directional-derivative self-shadowing, Henyey-Greenstein sun rim scattering, and blackbody
//     incandescent core/crevice glow that cools over the first 18 s;
//   - ray exit clamped to scene depth (uDepth), so mountains, walls and buildings occlude the cloud naturally while distant clouds draw on sky.
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using Meitou.Modding;

namespace PZA.AirCombat.Meitou;

public static class MushroomShader
{
    /// <summary>Mushroom clouds drawn at once (supports MIRV salvos up to 6 simultaneous plumes).</summary>
    public const int Slots = 6;

    /// <summary>One live mushroom cloud this frame (world foot and age in sim seconds).</summary>
    public readonly record struct CloudLook(Vector3 At, float Age);

    /// <summary>Live clouds (replaced whole on host frame, read on render thread).</summary>
    public static volatile CloudLook[] Now = [];

    /// <summary>Game clock (s) for subtle dither/motion.</summary>
    public static volatile float Clock;

    /// <summary>Own uniforms (checked by fuzz shader compile test).</summary>
    public static readonly string[] OwnUniforms =
        ["uLens", "uRight", "uUp", "uFwd", .. Enumerable.Range(0, Slots).Select(i => "uM" + i)];

    public static string Fragment(string depthGlsl)
    {
        var s = new StringBuilder();
        s.Append("""
            #version 330 core
            in vec2 vUv;
            out vec4 fragColour;
            uniform sampler2D uImage;
            uniform sampler2D uDepth;
            uniform vec2 uPlanes;
            uniform vec4 uLens;     // x tan(fov/2), y aspect, z 1 when vUv.y 0 is top (Metal), w clock
            uniform vec4 uRight;    // xyz world camera right
            uniform vec4 uUp;       // xyz world camera up
            uniform vec4 uFwd;      // xyz world camera +Z (back)

            """);
        for (int i = 0; i < Slots; i++)
            s.Append($"uniform vec4 uM{i};      // xyz (eye - cloud.At) in cloud-local world units, w age (s; <= 0 unused)\n");
        s.Append(depthGlsl);
        s.Append("""

            float hash31(vec3 p)
            {
                p = fract(p * 0.1031);
                p += dot(p, p.yzx + 33.33);
                return fract((p.x + p.y) * p.z);
            }

            float vnoise(vec3 p)
            {
                vec3 i = floor(p);
                vec3 f = fract(p);
                f = f * f * (3.0 - 2.0 * f);
                float n000 = hash31(i + vec3(0.0, 0.0, 0.0));
                float n100 = hash31(i + vec3(1.0, 0.0, 0.0));
                float n010 = hash31(i + vec3(0.0, 1.0, 0.0));
                float n110 = hash31(i + vec3(1.0, 1.0, 0.0));
                float n001 = hash31(i + vec3(0.0, 0.0, 1.0));
                float n101 = hash31(i + vec3(1.0, 0.0, 1.0));
                float n011 = hash31(i + vec3(0.0, 1.0, 1.0));
                float n111 = hash31(i + vec3(1.0, 1.0, 1.0));
                float nx00 = mix(n000, n100, f.x);
                float nx10 = mix(n010, n110, f.x);
                float nx01 = mix(n001, n101, f.x);
                float nx11 = mix(n011, n111, f.x);
                return mix(mix(nx00, nx10, f.y), mix(nx01, nx11, f.y), f.z);
            }

            // Fast 2-octave shadow turbulence for directional sun self-shadowing (soft low-frequency shadows look identical at ~half the GPU cost!)
            float fbm2(vec3 p)
            {
                float n0 = vnoise(p);
                float v = 0.56 * (1.0 - abs(2.0 * n0 - 1.0));
                p = p * 2.08 + vec3(13.1, 7.3, 19.7);
                float n1 = vnoise(p);
                return v + 0.34 * (1.0 - abs(2.0 * n1 - 1.0));
            }

            // 0.17.34: 4-octave billowy cauliflower turbulence (crisp sculpted folds instead of soft blurry fog)
            float fbm3(vec3 p)
            {
                float v = 0.0;
                float a = 0.50;
                float n0 = vnoise(p); v += a * (1.0 - abs(2.0 * n0 - 1.0)); p = p * 2.08 + vec3(13.1, 7.3, 19.7); a *= 0.52;
                float n1 = vnoise(p); v += a * (1.0 - abs(2.0 * n1 - 1.0)); p = p * 2.05 + vec3(5.9, 23.4, 11.2); a *= 0.50;
                float n2 = vnoise(p); v += a * n2; p = p * 2.12 + vec3(17.4, 3.1, 9.8); a *= 0.48;
                v += a * vnoise(p);
                return v;
            }

            float smin(float a, float b, float k)
            {
                float h = clamp(0.5 + 0.5 * (b - a) / k, 0.0, 1.0);
                return mix(b, a, h) - k * h * (1.0 - h);
            }

            float hgPhase(float cosTheta, float g)
            {
                float g2 = g * g;
                return (1.0 - g2) / (4.0 * 3.14159265 * pow(max(1.0 + g2 - 2.0 * g * cosTheta, 0.05), 1.5));
            }

            // Interleaved Gradient Noise (Jimenez 2014): blue-noise-like spatial spectrum with zero texture fetch
            float ign(vec2 px)
            {
                return fract(52.9829189 * fract(dot(px, vec2(0.06711056, 0.00583715))));
            }

            // Mushroom cloud 3D density, internal heat, and white Wilson condensation-ring share at cloud-local p (units u, 10 u = 1 m)
            float sampleCloud(vec3 p, float age, float H, float grow, float capR, float capH, float surgeR, bool shadowOnly, out float heat, out float vapor)
            {
                heat = 0.0;
                vapor = 0.0;
                float r = length(p.xz);
                float y = p.y;

                // 1. Cap dome (oblate ellipsoid) + toroidal rolling rim
                vec3 dp = vec3(p.x / (capR * 0.92), (y - (H + 0.10 * capH)) / (capH * 0.78), p.z / (capR * 0.92));
                float dDome = (length(dp) - 1.0) * min(capR * 0.92, capH * 0.78);

                float rTorus = capR * 0.66;
                float yRim = H - 0.14 * capH;
                vec2 qRim = vec2(r - rTorus, y - yRim);
                float dRim = length(qRim) - capH * 0.48;
                float dCap = smin(dDome, dRim, capH * 0.45);

                // 2. Rising tapered stem (flared at base, narrower waist, reaches cap)
                float stemY = clamp(y, 0.0, max(H, 10.0));
                float stemR = 260.0 + 130.0 * grow + 320.0 * exp(-max(y, 0.0) / 480.0);
                float dStem = length(vec2(r, y - stemY)) - stemR;

                float d = smin(dCap, dStem, 320.0);

                // 3. Two crisp Wilson condensation smoke rings around the rising stem (upper neck ring + wider mid ring)
                float ringFade = smoothstep(1.2, 3.8, age) * (1.0 - smoothstep(20.0, 32.0, age));
                float dRing = 1.0e6;
                if (ringFade > 0.01 && H > 700.0)
                {
                    float rCol1 = stemR * 2.25 + 260.0 * grow;
                    float dCol1 = length(vec2(r - rCol1, (y - H * 0.50) * 2.6)) - (165.0 * ringFade);
                    float rCol2 = stemR * 1.85 + 210.0 * grow;
                    float dCol2 = length(vec2(r - rCol2, (y - H * 0.78) * 2.8)) - (145.0 * ringFade);
                    dRing = min(dCol1, dCol2);
                    d = smin(d, dRing, 110.0);
                }

                // 4. Ground base surge ring (0..26 s)
                float surgeFade = smoothstep(0.0, 0.7, age) * (1.0 - smoothstep(16.0, 26.0, age));
                if (surgeFade > 0.01 && y < 850.0)
                {
                    float dSurge = length(vec2(r - surgeR, (y - 105.0) * 1.35)) - (230.0 + 130.0 * surgeFade);
                    d = smin(d, dSurge, 210.0);
                }

                // Skip expensive 3D fBM when well outside the displaced shell
                float maxDisp = 360.0 + 260.0 * grow;
                if (d > maxDisp) return 0.0;

                // Advected 3D noise coordinates: poloidal vortex roll in cap, upward draft in stem
                vec3 np = p * 0.0022;
                float inCap = smoothstep(H - capH * 0.9, H - capH * 0.1, y);
                if (inCap > 0.01)
                {
                    float ang = age * 0.52;
                    float ca = cos(ang), sa = sin(ang);
                    vec2 rot = vec2(ca * qRim.x - sa * qRim.y, sa * qRim.x + ca * qRim.y);
                    vec2 dirXZ = r > 1.0 ? p.xz / r : vec2(1.0, 0.0);
                    vec3 capP = vec3(dirXZ.x * (rTorus + rot.x), yRim + rot.y, dirXZ.y * (rTorus + rot.x));
                    np = mix(np - vec3(0.0, age * 0.45, 0.0), capP * 0.0021, inCap);
                }
                else
                {
                    np.y -= age * 0.55;
                }

                float n = shadowOnly ? fbm2(np) : fbm3(np);
                // Keep Wilson condensation rings sleeker/whiter than the heavily billowed dust stem
                vapor = ringFade * smoothstep(260.0, -40.0, dRing);
                float dispScale = mix(maxDisp, 140.0, vapor * 0.7);
                float billow = (n - 0.52) * dispScale * 1.15;
                float dNoisy = d - billow;
                if (dNoisy >= 0.0) return 0.0;

                // 0.17.34: tighter, crisper volumetric edge so the cauliflower smoke folds read sharply instead of hazy
                float dens = smoothstep(0.0, mix(145.0 + 95.0 * grow, 95.0, vapor * 0.65), -dNoisy);
                // Fade in fast at ignition and dissipate over final 15 s
                float lifeFade = smoothstep(0.0, 0.25, age) * (1.0 - smoothstep(35.0, 50.0, age));
                dens *= lifeFade * (0.72 + 0.55 * n);
                if (shadowOnly) return dens;

                // Incandescent heat: boiling white-orange ignition fireball early, glowing fissures through dark smoke
                float earlyFire = exp(-age / 4.0);
                float cool = clamp(1.0 - age / 20.0, 0.0, 1.0);
                float capCore = exp(-dot(vec2(r / (capR * 0.74), (y - (H - 0.16 * capH)) / (capH * 0.62)),
                                         vec2(r / (capR * 0.74), (y - (H - 0.16 * capH)) / (capH * 0.62))));
                float stemCore = exp(-r * r / (stemR * stemR * 0.85)) * smoothstep(H + 100.0, 0.0, y);
                float groundFlash = exp(-length(p - vec3(0.0, 260.0, 0.0)) / 820.0) * exp(-age / 2.2);
                heat = (capCore * 1.85 + stemCore * 0.95) * cool * cool + (capCore + stemCore) * earlyFire * 3.2 + groundFlash * 5.5;
                heat *= (1.0 - vapor * 0.85);
                return dens;
            }

            void marchCloud(vec4 m, vec3 rd, float far, float lum, float jitter, inout vec3 col)
            {
                float age = m.w;
                if (age <= 0.0 || age >= 50.0) return;

                float H = 5000.0 * (1.0 - exp(-age / 8.0));
                float grow = 1.0 - exp(-age / 10.0);
                float capR = 550.0 + 1450.0 * grow;
                float capH = 420.0 + 680.0 * grow;
                float surgeR = age < 24.0 ? 300.0 + 1600.0 * (1.0 - exp(-age / 6.0)) : 0.0;

                // Analytic bounding cylinder + vertical slab early-out
                float boundR = max(capR * 1.48, surgeR + 520.0);
                float boundY0 = -120.0;
                float boundY1 = max(H + capH * 1.55, 1300.0);

                vec3 ro = m.xyz;
                float A = dot(rd.xz, rd.xz);
                float B = 2.0 * dot(ro.xz, rd.xz);
                float C = dot(ro.xz, ro.xz) - boundR * boundR;
                float t0 = 0.0;
                float t1 = min(far, 1.0e6);

                if (A < 1.0e-6)
                {
                    if (C > 0.0) return;
                }
                else
                {
                    float disc = B * B - 4.0 * A * C;
                    if (disc <= 0.0) return;
                    float sq = sqrt(disc);
                    t0 = max(t0, (-B - sq) / (2.0 * A));
                    t1 = min(t1, (-B + sq) / (2.0 * A));
                }

                if (abs(rd.y) < 1.0e-5)
                {
                    if (ro.y < boundY0 || ro.y > boundY1) return;
                }
                else
                {
                    float sy0 = (boundY0 - ro.y) / rd.y;
                    float sy1 = (boundY1 - ro.y) / rd.y;
                    t0 = max(t0, min(sy0, sy1));
                    t1 = min(t1, max(sy0, sy1));
                }

                if (t1 <= t0) return;

                int steps = uRight.w > 1.5 ? 16 : 22;
                float dt = (t1 - t0) / float(steps);
                float t = t0 + jitter * dt;

                vec3 sunDir = normalize(vec3(0.55, 0.72, 0.42));
                float cosTheta = dot(rd, sunDir);
                float phase = mix(0.25, hgPhase(cosTheta, 0.45), 0.65);

                // Daylight/nighttime adapted smoke palette
                float dayScale = max(lum, 0.06);
                vec3 sunTint = vec3(1.15, 0.96, 0.78) * dayScale;
                vec3 darkSmoke = vec3(0.20, 0.17, 0.15) * dayScale;
                vec3 lightSmoke = vec3(0.84, 0.76, 0.66) * dayScale;

                vec3 accum = vec3(0.0);
                float trans = 1.0;
                float sigma = 0.0040;
                float sunStep = 140.0;

                for (int i = 0; i < 22; i++)
                {
                    if (i >= steps) break;
                    vec3 p = ro + rd * t;
                    float heat, vapor;
                    float dens = sampleCloud(p, age, H, grow, capR, capH, surgeR, false, heat, vapor);
                    if (dens > 0.004)
                    {
                        // Directional derivative toward sun (2-octave shadowOnly skips 4-octave FBM + heat math for ~40% faster MIRV salvos!)
                        float diff = 0.45;
                        if (dens > 0.035 && trans > 0.12)
                        {
                            float dummyHeat, dummyVapor;
                            float dSun = sampleCloud(p + sunDir * sunStep, age, H, grow, capR, capH, surgeR, true, dummyHeat, dummyVapor);
                            diff = clamp((dens - dSun) * 1.9 + 0.35, 0.0, 1.0);
                        }

                        // Vertical height ambient gradient (brighter cap top, dustier shadowed underside) + bright white-silver Wilson rings
                        float hGrad = clamp(p.y / max(H + capH, 600.0), 0.0, 1.0);
                        vec3 baseCol = mix(darkSmoke, lightSmoke, 0.25 + 0.55 * hGrad);
                        vec3 vaporCol = vec3(1.12, 1.14, 1.18) * dayScale;
                        baseCol = mix(baseCol, vaporCol, clamp(vapor * 0.85, 0.0, 1.0));
                        vec3 lit = baseCol * (0.45 + 0.55 * diff) + sunTint * diff * phase * (0.9 + 0.6 * vapor);

                        // Blackbody fireball glow bleeding through thinner smoke crevices
                        if (heat > 0.01)
                        {
                            float crack = 0.35 + 0.65 * (1.0 - smoothstep(0.18, 0.85, dens));
                            vec3 fireCol = mix(vec3(1.0, 0.28, 0.04), vec3(1.4, 0.92, 0.55), clamp(heat * 0.45, 0.0, 1.0));
                            lit += fireCol * heat * crack * 2.2;
                        }

                        float stepT = exp(-dens * dt * sigma);
                        accum += trans * lit * (1.0 - stepT);
                        trans *= stepT;
                        if (trans < 0.04) break;
                    }
                    t += dt;
                }

                col = col * trans + accum;
            }

            void main()
            {
                vec2 uv = vUv;
                if (uLens.z > 0.5) uv.y = 1.0 - uv.y;
                vec2 ndc = 2.0 * uv - 1.0;
                vec3 ray = normalize(vec3(ndc.x * uLens.x * uLens.y, ndc.y * uLens.x, -1.0));
                vec3 rd = normalize(ray.x * uRight.xyz + ray.y * uUp.xyz + ray.z * uFwd.xyz);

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
                float lum = dot(back, vec3(0.2126, 0.7152, 0.0722));
                float jitter = ign(gl_FragCoord.xy + vec2(fract(uLens.w * 7.13) * 37.0, 0.0));

                vec3 col = src.rgb;
            """);
        for (int i = 0; i < Slots; i++)
            s.Append($"    marchCloud(uM{i}, rd, far, lum, jitter, col);\n");
        s.Append("""
                fragColour = vec4(col, src.a);
            }
            """);
        return s.ToString();
    }

    /// <summary>The pass, not yet registered (public for the fuzz compile check).</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static PostPass MakePass() => new("pza aircombat mushroom", Fragment(PostPass.DepthGlsl))
    {
        Stage = PostStage.Scene,
        Order = 53,   // before flipbooks (55) and shockwaves (60), so shockwaves bend it and drone feed (95) sees it
        Prepare = Prepare,
    };

    static void Prepare(PostPassFrame f)
    {
        var clouds = Now;
        if (!f.HasScene || clouds.Length == 0 || !AirSettings.Now.VolumetricMushroom)
        {
            f.Skip = true;
            return;
        }
        FlipbookShader.LastFar = f.Far;
        f.Set("uLens", new Vector4(MathF.Tan(f.FieldOfView / 2f), f.Aspect, f.TopDown ? 1f : 0f, Clock));
        var (right, up, fwd) = Basis(f.View);
        f.Set("uRight", new Vector4(right, Math.Min(clouds.Length, Slots)));
        f.Set("uUp", new Vector4(up, 0f));
        f.Set("uFwd", new Vector4(fwd, 0f));
        for (int i = 0; i < Slots; i++)
            f.Set("uM" + i, i < clouds.Length ? Slot(clouds[i], f.Eye) : default);
        Counters.Add("draw.mushroom_vol_frames");
    }

    /// <summary>World-space camera basis vectors from an orthonormal world-to-view matrix (columns of View = rows of View^T).</summary>
    public static (Vector3 Right, Vector3 Up, Vector3 Fwd) Basis(Matrix4x4 view)
    {
        var r = new Vector3(view.M11, view.M21, view.M31);
        var u = new Vector3(view.M12, view.M22, view.M32);
        var f = new Vector3(view.M13, view.M23, view.M33);
        bool ok = AirMath.Ok(r) && AirMath.Ok(u) && AirMath.Ok(f)
            && r.LengthSquared() > 1e-6f && u.LengthSquared() > 1e-6f && f.LengthSquared() > 1e-6f;
        return ok ? (Vector3.Normalize(r), Vector3.Normalize(u), Vector3.Normalize(f)) : (Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);
    }

    /// <summary>One cloud's uniform: (eye - cloud.At, age), zero when invalid or expired.</summary>
    public static Vector4 Slot(in CloudLook c, Vector3 eye)
    {
        var rel = eye - c.At;
        return AirMath.Ok(rel) && float.IsFinite(c.Age) && c.Age > 0f && c.Age < Mushroom.Life
            ? new Vector4(rel, c.Age)
            : default;
    }
}
