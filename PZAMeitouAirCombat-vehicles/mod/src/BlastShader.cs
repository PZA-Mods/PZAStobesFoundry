// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// 0.8.0: the blasts on screen: one post pass in the Scene stage (ModContext.AddPostPass, MeitouClient docs/modding.md "Post passes"),
// linear HDR before the exposure, the bloom and the tone map, under the interface. For each blast (Shockwave.cs):
//   - the shockwave: a shell of bent air, seen as a ring where the view ray passes the blast at the wave's radius (hidden where the scene is
//     nearer), and a sweep where the wave crosses the ground and walls (the surface's distance from the blast is the radius);
//   - the flash: a warm light on the surfaces within its reach, and a glow in the air at the blast (so a burst in the sky shows too);
//   - the jolt: the whole picture shaken and zoomed a little to hide its edges.
// Skipped (Prepare sets Skip) while nothing is live: it costs nothing between blasts.
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using Meitou.Modding;

namespace PZA.AirCombat.Meitou;

public static class BlastShader
{
    /// <summary>A pulsing nuclear reactor core (Mode 0) or living robotic optical eye lens (Mode 1=warm amber, 2=electric cyan, 3=battle crimson; 6 = a warm orange light with no lamp drawn: white phosphorus),
    /// rendered in linear HDR with depth testing. Eye optic styling inspired by TimeLight Living Eyes (pizzy00).</summary>
    public readonly record struct CoreNow(Vector3 At, float Radius, float Intensity, float Reach, float Mode = 0f);

    /// <summary>A volumetric HDR laser beam (Stobe's chest/eye lasers, The Eye orbital Venge beam, stratagem sky-columns, tracers),
    /// rendered in linear HDR with depth occlusion.
    /// Tint: 0 = cyan-blue nuclear beam, 1 = crimson-amber eye beam, 2 = The Eye solar-gold orbital beam, 3 = Stratagem beacon sky-column,
    /// 4 = the glowing edge of Stobe's cleaver, 5 = an electric arc on it (StobeBlade).</summary>
    public readonly record struct BeamNow(Vector3 Start, Vector3 End, float Radius, float Intensity, float Phase, float Tint);

    /// <summary>A supersonic missile's 3D Mach shock-cone refraction + Prandtl-Glauert condensation shroud (air-cutting parallax effect).</summary>
    public readonly record struct WakeNow(Vector3 Nose, Vector3 Dir, float Radius, float Length, float Strength);

    /// <summary>A smooth, tapered 3D volumetric HDR tracer streak (flak, artillery shells, carbine bullets, palm/homing/ballistic rocket plumes).
    /// Hue: 0 = blazing rocket flame, 0.35 = warm brass-gold artillery, 0.65 = crisp AA flak gold, 0.95 = pale-gold carbine bullet.
    /// Style: 0 = sleek ballistic teardrop tracer, 1 = blazing rocket exhaust plume with nozzle flare and Mach shimmer,
    /// 2 = the same, fuller and orange to its core (Stobe's back boosters; style 1 at that size burned out to white).</summary>
    public readonly record struct TracerNow(Vector3 Tail, Vector3 Head, float Radius, float Intensity, float Hue, float Style, float Phase = 0f);

    public const int CoreSlots = 12;
    public const int BeamSlots = 16;
    public const int WakeSlots = 4;
    public const int TracerSlots = 24;

    /// <summary>What the host's frame wants drawn (replaced whole, read by the render thread).</summary>
    public sealed record Scene(BlastNow[] Blasts, Vector2 Jolt, CoreNow[]? Cores = null, float AscentBlur = 0f, BeamNow[]? Beams = null, WakeNow[]? Wakes = null, TracerNow[]? Tracers = null)
    {
        public static readonly Scene Empty = new([], default, null, 0f, null, null, null);
    }

    public static volatile Scene Now = Scene.Empty;

    /// <summary>The game sets uImage, uDepth, uPlanes; these are the pass's own.</summary>
    public static readonly string[] OwnUniforms =
        ["uLens", "uJolt", "uCoreCount", "uAscentBlur", "uBeamCount", "uWakeCount", "uTracerCount",
         .. Enumerable.Range(0, Shockwave.Slots).SelectMany(i => new[] { "uA" + i, "uB" + i }),
         .. Enumerable.Range(0, CoreSlots).SelectMany(i => new[] { "uCA" + i, "uCB" + i }),
         .. Enumerable.Range(0, BeamSlots).SelectMany(i => new[] { "uLA" + i, "uLB" + i, "uLC" + i }),
         .. Enumerable.Range(0, WakeSlots).SelectMany(i => new[] { "uWA" + i, "uWB" + i }),
         .. Enumerable.Range(0, TracerSlots).SelectMany(i => new[] { "uTA" + i, "uTB" + i, "uTC" + i })];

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
            uniform vec4 uLens;     // x tan(field of view / 2), y aspect, z 1 when vUv.y 0 is the top row (Metal), w unused
            uniform vec2 uJolt;     // the picture's shake, a share of the screen
            uniform float uCoreCount;
            uniform float uAscentBlur;
            uniform float uBeamCount;
            uniform float uWakeCount;
            uniform float uTracerCount;

            """);
        for (int i = 0; i < Shockwave.Slots; i++)
            s.Append($"uniform vec4 uA{i};   // xyz the blast from the eye in view space, w the wave's radius\nuniform vec4 uB{i};   // x bend, y light, z light's reach, w 1 when the slot is used\n");
        for (int i = 0; i < CoreSlots; i++)
            s.Append($"uniform vec4 uCA{i};  // xyz reactor core from eye in view space, w sphere radius\nuniform vec4 uCB{i};  // x intensity, y light reach, z unused, w 1 when active\n");
        for (int i = 0; i < BeamSlots; i++)
            s.Append($"uniform vec4 uLA{i};  // xyz start in view space, w beam radius\nuniform vec4 uLB{i};  // xyz end in view space, w intensity\nuniform vec4 uLC{i};  // x phase, y tint (0=cyan, 1=crimson), z unused, w 1 when active\n");
        for (int i = 0; i < WakeSlots; i++)
            s.Append($"uniform vec4 uWA{i};  // xyz nose in view space, w max cone radius\nuniform vec4 uWB{i};  // xyz unit flight dir in view space, w cone length * strength sign\n");
        for (int i = 0; i < TracerSlots; i++)
            s.Append($"uniform vec4 uTA{i};  // xyz tail in view space, w radius\nuniform vec4 uTB{i};  // xyz head in view space, w intensity\nuniform vec4 uTC{i};  // x hue, y style (0=ballistic teardrop, 1=rocket plume), z phase, w 1 when active\n");
        s.Append(depthGlsl);
        s.Append("""

            float beamHash(vec2 p)
            {
                p = fract(p * vec2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return fract(p.x * p.y);
            }

            float beamNoise(vec2 p)
            {
                vec2 i = floor(p);
                vec2 f = fract(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = beamHash(i);
                float b = beamHash(i + vec2(1.0, 0.0));
                float c = beamHash(i + vec2(0.0, 1.0));
                float d = beamHash(i + vec2(1.0, 1.0));
                return mix(mix(a, b, f.x), mix(c, d, f.x), f.y);
            }

            float beamFbm(vec2 p)
            {
                return beamNoise(p) * 0.65 + beamNoise(p * 2.13 + vec2(4.7, 1.9)) * 0.35;
            }

            void reactorCore(vec4 a, vec4 b, vec3 ray, float far, bool sky, inout vec2 bend, inout vec3 add)
            {
                if (b.w < 0.5) return;
                vec3 c = a.xyz;
                float r = max(a.w, 1.0);
                float reach = max(b.y, r * 2.0);
                float along = dot(c, ray);
                float past = length(c - ray * along);
                float maxR = max(r * 2.2, reach);
                if (past > maxR) return;   // fast bounding-sphere reject (>96% of screen pixels skip all exp/length ALU!)
                float intensity = b.x;
                if (along > 0.0 && past < r * 2.6 && b.z < 5.5)   // mode 6 (0.25.2, white phosphorus): a light with no lamp to see
                {
                    float mode = b.z;
                    float vis = smoothstep(along - r * (mode > 0.5 ? 1.55 : 0.95), along + r * 0.20, far);
                    if (vis > 0.001)
                    {
                        if (mode > 3.5 && mode < 4.5)
                        {
                            // Organic translucent swirling plasma charge vortex (no opaque disk, no perfect circles!)
                            vec3 off = ray * along - c;
                            float ang = atan(off.y, off.x);
                            float rn = past / r;
                            // Spiral inward-pulling fBm plasma tendrils (animated by radius/intensity phase)
                            float swirl = beamFbm(vec2(ang * 2.4 + rn * 1.9, rn * 2.6 + intensity * 2.5));
                            float rays  = beamFbm(vec2(ang * 5.0 - intensity * 3.2, rn * 1.4));
                            float edgeWobble = 0.72 + 0.55 * swirl;
                            float core   = exp(-(rn * rn) / (0.20 * edgeWobble));
                            float plasma = exp(-rn / (0.78 * edgeWobble)) * smoothstep(0.28, 0.78, swirl);
                            float wisps  = exp(-pow((rn - 1.05 - 0.35 * swirl) / 0.42, 2.0)) * smoothstep(0.42, 0.82, rays) * 0.65;
                            vec3 cHot = vec3(1.15, 1.32, 1.65);
                            vec3 cOut = vec3(0.10, 0.68, 1.55);
                            vec3 glow = cHot * (core * 0.95 + plasma * 0.25)
                                      + cOut * (plasma * 0.72 + wisps);
                            add += glow * (0.45 + 0.35 * intensity) * vis;
                            // Very subtle swirling light refraction around the charging core pulse
                            if (rn > 0.22 && rn < 2.35)
                            {
                                float refEnv = smoothstep(0.22, 0.75, rn) * (1.0 - smoothstep(1.15, 2.35, rn));
                                vec2 rDir = normalize(off.xy + vec2(1e-4, 1e-4));
                                vec2 swirlDir = vec2(-rDir.y, rDir.x) * 0.6 + rDir * 0.4;
                                bend += swirlDir * (0.0055 * refEnv * (swirl - 0.42) * min(intensity, 2.5)) * vis;
                            }
                        }
                        else if (mode > 0.5)
                        {
                            // Living Robot Optic Lens (adapted from TimeLight Living Eyes SkeletonOptics.glsl by pizzy00):
                            // crisp multi-coated optical core + Fresnel ring glint + subtle horizontal emitter rail leak
                            vec3 lensCol = mode > 4.5 ? vec3(0.08, 1.68, 0.22)
                                         : mode > 2.5 ? vec3(1.55, 0.12, 0.06)
                                         : mode > 1.5 ? vec3(0.08, 0.78, 1.45)
                                         :              vec3(1.42, 0.88, 0.24);
                            vec3 hotCol  = mode > 4.5 ? vec3(0.72, 1.88, 0.78)
                                         : mode > 2.5 ? vec3(1.55, 0.72, 0.45)
                                         : mode > 1.5 ? vec3(0.85, 0.98, 1.45)
                                         :              vec3(1.50, 1.38, 0.98);
                            float kPupil = past / (0.28 * r);
                            float kLens  = past / (0.68 * r);
                            float kRim   = (past - 0.58 * r) / (0.16 * r);
                            float kHalo  = past / (1.35 * r);
                            vec3 glow = hotCol  * exp(-kPupil * kPupil) * 1.35
                                      + lensCol * (exp(-kLens * kLens) * 0.82 + exp(-kRim * kRim) * 0.42 + exp(-kHalo * kHalo) * 0.26);
                            add += glow * intensity * vis;
                        }
                        else
                        {
                            // Compact depth-tested recessed Cherenkov / blue-phosphorous reactor core (no blinding blown-out halo!)
                            float kCore = past / (0.34 * r);
                            float kHalo = past / (0.92 * r);
                            vec3 glow = vec3(0.42, 0.82, 1.15) * exp(-kCore * kCore) * 0.85
                                      + vec3(0.04, 0.44, 1.05) * exp(-kHalo * kHalo) * 0.48;
                            add += glow * intensity * vis;
                        }
                    }
                }
                if (!sky && past < reach)
                {
                    // Tight localized bounce light on Stobe's inner chest ribs or facial optic housing
                    float mode = b.z;
                    vec3 bounce = mode > 5.5 ? vec3(1.30, 0.50, 0.13)
                                : mode > 4.5 ? vec3(0.08, 1.25, 0.18)
                                : mode > 2.5 ? vec3(1.25, 0.14, 0.06)
                                : mode > 1.5 ? vec3(0.08, 0.65, 1.25)
                                : mode > 0.5 ? vec3(1.15, 0.72, 0.20)
                                :              vec3(0.05, 0.45, 1.05);
                    float near = clamp(1.0 - length(ray * far - c) / reach, 0.0, 1.0);
                    add += bounce * intensity * near * near * near * (mode > 0.5 ? 0.22 : 0.34);
                }
            }

            void blast(vec4 a, vec4 b, vec2 uv, vec3 ray, float far, bool sky, inout vec2 bend, inout vec3 add, inout float edge)
            {
                if (b.w < 0.5) return;
                vec3 c = a.xyz;
                float along = dot(c, ray);
                float past = length(c - ray * along);       // how near the view ray passes the blast
                float r = a.w, width = max(0.14 * r, 3.0);
                float ring = 0.0;
                if (b.x > 0.0)
                {
                    if (along > 0.0)
                    {
                        float k = (past - r) / width;
                        ring = exp(-k * k) * smoothstep(along - 2.0 * width, along - width, far);
                    }
                    if (!sky)
                    {
                        float k = (length(ray * far - c) - r) / width;
                        ring = max(ring, exp(-k * k));
                    }
                    ring *= b.x;
                    if (ring > 0.001)
                    {
                        // the picture is pushed out from the blast's place on screen
                        vec2 centre = c.z < -1.0 ? vec2(c.x / (-c.z * uLens.x * uLens.y), c.y / (-c.z * uLens.x)) * 0.5 + 0.5 : vec2(0.5);
                        vec2 d = (uv - centre) * vec2(uLens.y, 1.0);
                        float n = length(d);
                        if (n > 0.0001) bend += d / n * ring * 0.018 / vec2(uLens.y, 1.0);
                        edge += ring;
                        // 0.17.25: visible Mach condensation / pressure shell on big blast waves (ballistic missiles, big IEDs)
                        float mega = smoothstep(300.0, 900.0, r);
                        if (mega > 0.0)
                        {
                            float shell = clamp(ring * 0.42, 0.0, 0.85) * mega;
                            add += vec3(0.88, 0.86, 0.82) * shell * 0.55;
                        }
                    }
                }
                if (b.y > 0.0 && b.z > 0.0)
                {
                    bool nuke = b.z > 2000.0;
                    // 0.17.26: ballistic missile blinding white-gold initial flash (visible even kilometers away on the horizon)
                    vec3 warm = nuke ? mix(vec3(1.0, 0.68, 0.35), vec3(1.4, 1.35, 1.25), clamp(b.y / 5.5, 0.0, 1.0)) : vec3(1.0, 0.55, 0.2);
                    if (along > 0.0)
                    {
                        float k = past / ((nuke ? 0.24 : 0.12) * b.z);
                        add += warm * b.y * exp(-k * k) * smoothstep(along - 0.15 * b.z, along, far);
                        if (nuke)
                        {
                            // Full-screen nuclear flash wash that fades cleanly with distance & viewing angle
                            float dist = max(length(c), 1.0);
                            float facing = clamp(dot(normalize(c), ray) * 0.5 + 0.5, 0.0, 1.0);
                            float wash = clamp(1.0 - dist / 45000.0, 0.0, 1.0);
                            add += vec3(1.25, 1.20, 1.10) * b.y * 0.22 * wash * (0.25 + 0.75 * facing * facing);
                        }
                    }
                    if (!sky)
                    {
                        float near = clamp(1.0 - length(ray * far - c) / b.z, 0.0, 1.0);
                        add += warm * b.y * near * near * (0.15 + 1.5 * dot(texture(uImage, vUv).rgb, vec3(0.2126, 0.7152, 0.0722)));
                    }
                }
            }

            void laserBeam(vec4 a, vec4 b, vec4 c, vec3 ray, float far, bool sky, inout vec2 bend, inout vec3 add)
            {
                if (c.w < 0.5 || b.w <= 0.001) return;
                vec3 p0 = a.xyz, p1 = b.xyz;
                vec3 seg = p1 - p0;
                float dd = dot(seg, seg);
                if (dd < 1.0) return;
                float r = max(a.w, 0.6);
                float dr = dot(seg, ray);
                float ad = dot(p0, seg);
                float ar = dot(p0, ray);
                float denom = max(dd - dr * dr, 1e-4);
                float u = clamp((dr * ar - ad) / denom, 0.0, 1.0);
                vec3 q = p0 + seg * u;
                float t = dot(q, ray);
                if (t <= 0.1) return;
                if (!sky && t > far + r * 3.0) return;
                vec3 radial = ray * t - q;
                float dist = length(radial);
                if (dist > r * 8.5) return;
                float len = sqrt(dd);
                float tint = c.y;
                if (tint > 3.5)
                {
                    // Stobe's cleaver: 4 a soft glowing line (its edge), 5 a thin jagged arc that jumps about it
                    bool isArc = tint > 4.5;
                    float zAt = u * len / r;
                    float join = (u <= 0.0 || u >= 1.0) ? 0.5 : 1.0;   // two lines meet at a joint: half from each
                    float beat = 1.0;
                    if (isArc)
                    {
                        vec3 along = seg / len;
                        vec3 side = normalize(cross(along, abs(along.y) < 0.9 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0)));
                        vec3 up = cross(along, side);
                        float strike = floor(c.x * 17.0);
                        float pin = r * 9.0 * sqrt(max(u * (1.0 - u), 0.0));
                        vec2 jag = vec2(beamNoise(vec2(zAt * 0.10, strike * 3.7)), beamNoise(vec2(zAt * 0.10 + 41.0, strike * 5.3))) - 0.5
                                 + 0.45 * (vec2(beamNoise(vec2(zAt * 0.42, strike * 7.1)), beamNoise(vec2(zAt * 0.42 + 19.0, strike * 2.9))) - 0.5);
                        radial -= (side * jag.x + up * jag.y) * pin;
                        dist = length(radial);
                        beat = beamHash(vec2(strike, 3.0)) < 0.28 ? 0.0 : 0.6 + 0.6 * beamHash(vec2(strike, 9.0));
                    }
                    else beat = 0.82 + 0.36 * (beamNoise(vec2(zAt * 0.16 - c.x * 9.0, c.x * 2.0)) - 0.5);
                    float line = exp(-(dist * dist) / (r * r * (isArc ? 0.22 : 0.40)));
                    float soft = exp(-dist / (r * (isArc ? 1.1 : 1.7))) * (isArc ? 0.38 : 0.42) * (1.0 - smoothstep(r * 5.0, r * 8.5, dist));
                    add += (vec3(0.95, 1.15, 1.55) * line * 1.5 + vec3(0.10, 0.52, 1.35) * soft) * b.w * beat * join;
                    return;
                }
                bool isBeacon = tint > 2.5;
                bool isEye = tint > 1.5 && tint <= 2.5;
                bool isTracer = r < 0.9;
                vec3 colCyan   = vec3(0.12, 0.74, 1.65);
                vec3 colRed    = vec3(1.65, 0.24, 0.06);
                vec3 colSolar  = vec3(1.75, 0.78, 0.14);
                vec3 colBeacon = vec3(1.55, 0.20, 0.12);
                vec3 beamCol = isBeacon ? colBeacon : isEye ? colSolar : mix(colCyan, colRed, clamp(tint, 0.0, 1.0));
                vec3 hotCol  = isBeacon ? vec3(1.45, 0.86, 0.58)
                             : isEye    ? vec3(1.85, 1.72, 1.38)
                             : mix(vec3(0.95, 1.05, 1.55), vec3(1.65, 1.02, 0.68), clamp(tint, 0.0, 1.0));
                if (isBeacon)
                {
                    // Helldivers-style Stratagem Lock-On Sky Column: crisp vertical laser + upward-streaming pulse rings + sky fade
                    float skyFade = 1.0 - smoothstep(0.65, 1.0, u);
                    float pulse = 0.78 + 0.22 * sin(c.x * 16.0 - u * 42.0);
                    float ring = pow(max(0.0, sin(u * 26.0 - c.x * 9.0)), 8.0) * 0.65;
                    float filament = exp(-(dist * dist) / (r * r * 0.18));
                    float sheath   = exp(-(dist * dist) / (r * r * 0.75)) * (0.65 + ring);
                    float corona   = exp(-dist / (r * 2.6)) * 0.34;
                    add += (hotCol * filament * 1.9 + beamCol * (sheath + corona)) * b.w * pulse * skyFade;
                    float t0 = dot(p0, ray);
                    if (t0 > 0.1 && (sky || t0 <= far + r * 4.0))
                    {
                        float d0 = length(ray * t0 - p0);
                        float orbR = r * 2.8;
                        if (d0 < orbR * 3.0)
                        {
                            float g0 = exp(-d0 / orbR);
                            add += (hotCol * 1.2 + beamCol * 0.8) * g0 * g0 * b.w * (0.85 + 0.35 * sin(c.x * 20.0));
                        }
                    }
                    return;
                }
                if (isTracer)
                {
                    // Fast crisp bullet tracer (keep lightweight)
                    float core = exp(-(dist * dist) / (r * r * 0.45));
                    float halo = exp(-dist / (r * 1.8)) * 0.45;
                    add += (hotCol * core * 2.0 + beamCol * halo) * b.w;
                    return;
                }

                // Anime-style multi-shell energy beam (Kamehameha / Bijuu Dama / Orbital Venge Beam):
                // 3D cylindrical coordinates along beam axis for scrolling domain-warped plasma, helical ribbons, shock rings & screen refraction!
                vec3 axis = seg / len;
                vec3 refV = abs(axis.y) < 0.9 ? vec3(0.0, 1.0, 0.0) : vec3(1.0, 0.0, 0.0);
                vec3 tang = normalize(cross(axis, refV));
                vec3 bitang = cross(axis, tang);
                float zCoord = u * len;
                float phase = c.x;

                // Subtle organic plasma oscillation along the shaft (pinned to 0 at emitter p0 so eye/chest origins stay locked!)
                float oscPin = smoothstep(0.0, 0.14, u);
                float oscAmp = r * 0.28 * oscPin;
                radial -= tang   * (sin(zCoord * 0.022 - phase * 14.0) * oscAmp)
                        + bitang * (cos(zCoord * 0.017 - phase * 11.5) * oscAmp * 0.7);
                dist = length(radial);
                float theta = atan(dot(radial, bitang), dot(radial, tang));

                // Domain-warped scrolling fBm plasma turbulence
                vec2 nUv = vec2(theta * 1.25, zCoord * 0.028 - phase * 24.0);
                float warp = beamNoise(nUv * 0.8 + vec2(phase * 3.0, -phase * 9.0));
                float pNoise = beamFbm(nUv + vec2(warp * 1.4, -warp * 1.1));

                // Subtle start/end taper & core breathing pinch
                float endTaper = smoothstep(0.0, 0.02, u) * (1.0 - 0.15 * smoothstep(0.95, 1.0, u));
                float jitter = 1.0 + 0.08 * sin(phase * 48.0 - zCoord * 0.11) + 0.06 * (pNoise - 0.5);
                float rEff = r * jitter * max(0.35, endTaper);

                // Shell 1: Blown-out stepped white-hot anime inner core (crisp stylized luminance step!)
                float coreStep = smoothstep(rEff * 0.62, rEff * 0.22, dist);
                float corePeak = exp(-(dist * dist) / (rEff * rEff * 0.12));

                // Shell 2: Churning domain-warped outer plasma sheath with sharp thresholded tendrils
                float rAura = rEff * (1.18 + 0.72 * pNoise);
                float auraStep = smoothstep(rAura, rAura * 0.42, dist);
                float plasmaCrack = smoothstep(0.42, 0.72, pNoise) * auraStep;

                // Shell 3: Dual counter-rotating helical energy ribbons wrapping the outer plasma
                float h1 = pow(max(0.0, sin(theta * 2.0 + zCoord * 0.052 - phase * 22.0)), 6.0);
                float h2 = pow(max(0.0, sin(theta * 3.0 - zCoord * 0.070 - phase * 30.0)), 8.0);
                float ribbonMask = exp(-pow((dist - rEff * 1.25) / max(rEff * 0.42, 0.4), 2.0));
                float helix = (h1 * 0.85 + h2 * 0.65) * ribbonMask;

                // Shell 4: Periodic expanding Mach / energy shock rings racing down the beam
                float ringWave = pow(max(0.0, sin(zCoord * 0.036 - phase * 17.0)), 14.0);
                float shockRing = ringWave * exp(-pow((dist - rEff * 1.95) / max(rEff * 0.48, 0.5), 2.0));

                // Shell 5: Tight, noise-feathered atmospheric scatter corona guaranteed to fade to 0 well before the 8.5*r cutoff (no cylinder edge!)
                float outerFade = 1.0 - smoothstep(r * 4.2, r * 8.0, dist);
                float corona = exp(-dist / (rEff * 1.45)) * (isEye ? 0.38 : 0.32) * (0.76 + 0.24 * pNoise) * outerFade;

                // Kenshi-style rising dual-flow heat haze tightly masked to the EXACT oscillating beam SDF!
                // (dist already includes oscOff, so the thermal shimmer undulates in lockstep with the beam.)
                if (dist > rEff * 0.40 && dist < rEff * 5.2)
                {
                    float heatEnv = smoothstep(rEff * 0.40, rEff * 1.15, dist) * (1.0 - smoothstep(rEff * 1.85, rEff * 5.2, dist));
                    vec2 screenFlow1 = vec2(zCoord * 0.045 - phase * 14.0, (dist / max(rEff, 0.5)) * 2.2 - phase * 9.0);
                    vec2 screenFlow2 = vec2(theta * 2.5 + phase * 6.5, zCoord * 0.032 - phase * 19.0);
                    float hx = beamNoise(screenFlow1) - 0.5;
                    float hy = beamNoise(screenFlow2) - 0.5;
                    vec2 thermal = vec2(hx, hy * 1.25 - 0.15) * (0.018 * heatEnv);
                    vec2 dir2 = normalize(radial.xy + vec2(1e-4, 1e-4));
                    bend += (thermal + dir2 * (0.012 * shockRing)) * min(b.w, 2.2);
                }

                vec3 shellCol = hotCol * (corePeak * 2.4 + coreStep * 1.25 + helix * 1.15 + shockRing * 1.35)
                              + beamCol * (auraStep * 1.15 + plasmaCrack * 0.95 + helix * 0.90 + shockRing * 0.95 + corona);
                add += shellCol * b.w;

                // Emitter muzzle plasma eruption at p0 (for Stobe chest/eyes; skipped for orbital sky origin far above)
                if (!isEye)
                {
                    float tStart = dot(p0, ray);
                    if (tStart > 0.1 && (sky || tStart <= far + r * 4.5))
                    {
                        float dStart = length(ray * tStart - p0);
                        float mR = r * 2.6;
                        if (dStart < mR * 3.2)
                        {
                            float fm = exp(-dStart / mR);
                            float mCore = smoothstep(mR * 0.68, mR * 0.18, dStart);
                            add += (hotCol * (mCore * 1.35 + fm * fm * 0.85) + beamCol * fm * fm * 0.75) * b.w * 1.05;
                        }
                    }
                }
                // Impact climax: feathered, noise-modulated ground plasma splash at p1 (no hard circular orb!)
                float tEnd = dot(p1, ray);
                if (tEnd > 0.1 && (sky || tEnd <= far + r * 8.0))
                {
                    vec3 endOff = ray * tEnd - p1;
                    float dEnd = length(endOff);
                    float flareR = r * (isEye ? 3.2 : 2.8);
                    if (dEnd < flareR * 3.6)
                    {
                        float impAng = atan(endOff.y, endOff.x);
                        float impRays = beamFbm(vec2(impAng * 3.2 + phase * 4.5, (dEnd / max(flareR, 1.0)) * 1.6 - phase * 7.0));
                        float dWarp = dEnd / (0.78 + 0.44 * impRays);
                        float impFade = 1.0 - smoothstep(flareR * 2.1, flareR * 3.5, dEnd);
                        float hotCenter = exp(-(dWarp * dWarp) / (flareR * flareR * 0.22));
                        float splash = exp(-dWarp / (flareR * 0.68)) * (0.65 + 0.55 * impRays);
                        float bloom = exp(-dEnd / (flareR * 1.25)) * 0.38;
                        add += (hotCol * (hotCenter * 1.65 + splash * 0.65) + beamCol * (splash * 0.95 + bloom)) * impFade * b.w * (isEye ? 1.25 : 1.15);
                    }
                }
            }

            void machWake(vec4 a, vec4 b, vec3 ray, float far, bool sky, inout vec2 bend, inout vec3 add)
            {
                float len = b.w;
                if (len <= 1.0) return;
                vec3 nose = a.xyz;
                vec3 fwd = b.xyz;
                vec3 tail = nose - fwd * len;
                vec3 seg = tail - nose;
                float dd = dot(seg, seg);
                if (dd < 1.0) return;
                float dr = dot(seg, ray);
                float ad = dot(nose, seg);
                float ar = dot(nose, ray);
                float denom = max(dd - dr * dr, 1e-4);
                float u = clamp((dr * ar - ad) / denom, 0.0, 1.0);
                vec3 q = nose + seg * u;
                float t = dot(q, ray);
                if (t <= 0.1 || (!sky && t > far + a.w)) return;
                vec3 off = ray * t - q;
                float dist = length(off);
                float coneR = a.w * (0.14 + 0.86 * u);
                if (dist > coneR * 2.2) return;
                // 0.17.40 (the user, 2026-12-15: likes the spin and the air-cutting look, "but NOT that they refract or bend light"): the
                // shock-cone rim no longer bends the picture behind it; the white vapour cone below and the fin-tip slipstream stay
                // Crisp translucent white Prandtl-Glauert Mach vapor cone near the nose/fins
                float vapor = exp(-pow((dist - coneR * 0.88) / max(coneR * 0.28, 0.8), 2.0)) * smoothstep(0.05, 0.22, u) * (1.0 - smoothstep(0.42, 0.85, u));
                add += vec3(0.42, 0.46, 0.52) * vapor * 0.42;
            }

            void tracerStreak(vec4 a, vec4 b, vec4 c, vec3 ray, float far, bool sky, inout vec3 add)
            {
                if (c.w < 0.5 || a.w <= 0.01) return;
                vec3 p0 = a.xyz;    // tail (fades to zero)
                vec3 p1 = b.xyz;    // head / nozzle (incandescent tip)
                vec3 seg = p1 - p0;
                float dd = dot(seg, seg);
                if (dd < 0.25) return;
                float r = a.w;
                float dr = dot(seg, ray);
                float ad = dot(p0, seg);
                float ar = dot(p0, ray);
                float denom = dd - dr * dr;
                if (denom < 1e-4) return;
                float u = clamp((dr * ar - ad) / denom, 0.0, 1.0);
                vec3 q = p0 + seg * u;
                float t = dot(q, ray);
                if (t <= 0.1) return;
                if (!sky && t > far + r * 2.5) return;
                float dist = length(ray * t - q);
                if (dist > r * 6.0) return;

                float hue = clamp(c.x, 0.0, 1.0);
                bool isPlume = c.y > 0.5;
                float phase = c.z;

                // Smooth color palette: blazing rocket orange -> brass artillery -> golden AA flak -> hot white-gold carbine
                vec3 colFlame = vec3(1.85, 0.56, 0.10);
                vec3 colGold  = vec3(1.70, 1.15, 0.34);
                vec3 colPale  = vec3(1.55, 1.42, 0.92);
                vec3 outerCol = hue < 0.5
                    ? mix(colFlame, colGold, hue * 2.0)
                    : mix(colGold, colPale, (hue - 0.5) * 2.0);
                vec3 coreCol  = vec3(1.95, 1.82, 1.48);

                if (isPlume)
                {
                    // Rocket / palm-missile exhaust flame: sleek hot jet spear with subtle Mach flicker & soft tail dissolution (no giant round flare ball!)
                    float shimmer = 1.0 + 0.14 * sin(u * 20.0 - phase * 36.0) + 0.08 * sin(u * 37.0 - phase * 58.0);
                    float tipPinch = 1.0 - 0.35 * smoothstep(0.92, 1.0, u);
                    float rEff = max(0.18, r * (0.20 + 0.72 * pow(u, 0.60)) * shimmer * tipPinch);
                    float axial = smoothstep(0.0, 0.16, u) * pow(u, 0.95);
                    float core = exp(-(dist * dist) / (rEff * rEff * 0.24));
                    float halo = exp(-dist / (rEff * 1.15)) * 0.22;
                    if (c.y > 1.5) add += (mix(outerCol, coreCol, 0.55 * core * core) * core * 0.95 + outerCol * halo * 2.4) * axial * b.w;
                    else add += (coreCol * core * 1.35 + outerCol * halo) * axial * b.w;
                }
                else
                {
                    // Sleek aerodynamic teardrop tracer (flak / artillery shell / carbine bullet): razor-smooth tail taper, rounded incandescent tip
                    float noseRound = 1.0 - 0.55 * smoothstep(0.88, 1.0, u);
                    float rEff = max(0.12, r * (0.12 + 0.88 * pow(u, 0.65)) * noseRound);
                    float axial = smoothstep(0.0, 0.10, u) * pow(u, 1.25) * (1.0 - 0.35 * smoothstep(0.95, 1.0, u));
                    float core = exp(-(dist * dist) / (rEff * rEff * 0.24));
                    float halo = exp(-dist / (rEff * 1.65)) * 0.52;
                    add += (coreCol * core * 2.0 + outerCol * halo) * axial * b.w;
                }
            }

            void main()
            {
                vec2 shaken = 0.5 + (vUv - 0.5) * (1.0 - 2.0 * min(length(uJolt), 0.05)) + uJolt;
                vec2 uv = shaken;
                if (uLens.z > 0.5) uv.y = 1.0 - uv.y;
                vec3 ray = normalize(vec3((2.0 * uv.x - 1.0) * uLens.x * uLens.y, (2.0 * uv.y - 1.0) * uLens.x, -1.0));
                float d = texture(uDepth, shaken).r;
                bool sky = depthIsSky(d);
                float far = sky ? 1.0e9 : depthViewZ(d, uPlanes) / max(-ray.z, 0.05);
                vec2 bend = vec2(0.0);
                vec3 add = vec3(0.0);
                float edge = 0.0;

            """);
        for (int i = 0; i < Shockwave.Slots; i++) s.Append($"    blast(uA{i}, uB{i}, uv, ray, far, sky, bend, add, edge);\n");
        for (int i = 0; i < CoreSlots; i++) s.Append($"    if (uCoreCount > {i}.5) reactorCore(uCA{i}, uCB{i}, ray, far, sky, bend, add);\n");
        for (int i = 0; i < BeamSlots; i++) s.Append($"    if (uBeamCount > {i}.5) laserBeam(uLA{i}, uLB{i}, uLC{i}, ray, far, sky, bend, add);\n");
        for (int i = 0; i < WakeSlots; i++) s.Append($"    if (uWakeCount > {i}.5) machWake(uWA{i}, uWB{i}, ray, far, sky, bend, add);\n");
        for (int i = 0; i < TracerSlots; i++) s.Append($"    if (uTracerCount > {i}.5) tracerStreak(uTA{i}, uTB{i}, uTC{i}, ray, far, sky, add);\n");
        s.Append("""
                if (uLens.z > 0.5) bend.y = -bend.y;
                vec2 baseUv = clamp(shaken - bend, vec2(0.0), vec2(1.0));
                vec4 src = texture(uImage, baseUv);
                if (uAscentBlur > 0.005)
                {
                    // Radial + downward-streak ascent motion blur: keeps Stobe sharp in the center, streaks the periphery during liftoff!
                    vec2 delta = baseUv - vec2(0.5);
                    float dist = length(delta * vec2(uLens.y, 1.0));
                    float mask = smoothstep(0.16, 0.72, dist) * uAscentBlur;
                    if (mask > 0.002)
                    {
                        float ySign = uLens.z > 0.5 ? 1.0 : -1.0;
                        vec2 dir = (delta * 0.85 + vec2(0.0, ySign * 0.24)) * (0.042 * mask);
                        vec3 acc = src.rgb;
                        acc += texture(uImage, clamp(baseUv - dir * 0.16, vec2(0.0), vec2(1.0))).rgb;
                        acc += texture(uImage, clamp(baseUv - dir * 0.32, vec2(0.0), vec2(1.0))).rgb;
                        acc += texture(uImage, clamp(baseUv - dir * 0.48, vec2(0.0), vec2(1.0))).rgb;
                        acc += texture(uImage, clamp(baseUv - dir * 0.64, vec2(0.0), vec2(1.0))).rgb;
                        acc += texture(uImage, clamp(baseUv - dir * 0.80, vec2(0.0), vec2(1.0))).rgb;
                        acc += texture(uImage, clamp(baseUv - dir * 0.96, vec2(0.0), vec2(1.0))).rgb;
                        acc += texture(uImage, clamp(baseUv - dir * 1.12, vec2(0.0), vec2(1.0))).rgb;
                        src.rgb = acc * 0.125;
                    }
                }
                fragColour = vec4(src.rgb * (1.0 + 0.14 * min(edge, 1.8)) + max(add, vec3(0.0)), src.a);
            }
            """);
        return s.ToString();
    }

    /// <summary>The pass, not yet registered (public for the compile check).</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static PostPass MakePass() => new("pza aircombat blasts", Fragment(PostPass.DepthGlsl))
    {
        Stage = PostStage.Scene,
        Order = 60,
        Prepare = Prepare,
    };

    static void Prepare(PostPassFrame f)
    {
        var scene = Now;
        var settings = AirSettings.Now;
        var jolt = settings.Jolt ? scene.Jolt : default;
        bool waves = settings.Shockwaves && scene.Blasts.Length > 0;
        bool cores = scene.Cores is { Length: > 0 };
        bool beams = scene.Beams is { Length: > 0 };
        bool wakes = scene.Wakes is { Length: > 0 };
        bool tracers = scene.Tracers is { Length: > 0 };
        bool blur = scene.AscentBlur > 0.005f;
        if (!f.HasScene || (!waves && !cores && !beams && !wakes && !tracers && !blur && jolt == default))
        {
            f.Skip = true;
            return;
        }
        f.Set("uLens", new Vector4(MathF.Tan(f.FieldOfView / 2f), f.Aspect, f.TopDown ? 1f : 0f, 0f));
        f.Set("uJolt", jolt);
        int activeCores = cores ? Math.Min(scene.Cores!.Length, CoreSlots) : 0;
        int activeBeams = beams ? Math.Min(scene.Beams!.Length, BeamSlots) : 0;
        int activeWakes = wakes ? Math.Min(scene.Wakes!.Length, WakeSlots) : 0;
        int activeTracers = tracers ? Math.Min(scene.Tracers!.Length, TracerSlots) : 0;
        f.Set("uCoreCount", (float)activeCores);
        f.Set("uBeamCount", (float)activeBeams);
        f.Set("uWakeCount", (float)activeWakes);
        f.Set("uTracerCount", (float)activeTracers);
        f.Set("uAscentBlur", blur ? Math.Clamp(scene.AscentBlur, 0f, 1f) : 0f);
        for (int i = 0; i < Shockwave.Slots; i++)
        {
            var (a, b) = waves && i < scene.Blasts.Length ? Slot(scene.Blasts[i], f.Eye, f.View) : default;
            f.Set("uA" + i, a);
            f.Set("uB" + i, b);
        }
        for (int i = 0; i < CoreSlots; i++)
        {
            Vector4 ca = default, cb = default;
            if (cores && i < scene.Cores!.Length)
            {
                var c = scene.Cores[i];
                var at = Vector3.TransformNormal(c.At - f.Eye, f.View);
                if (float.IsFinite(at.X) && float.IsFinite(at.Y) && float.IsFinite(at.Z))
                {
                    ca = new Vector4(at, c.Radius);
                    cb = new Vector4(c.Intensity, c.Reach, c.Mode, 1f);
                }
            }
            f.Set("uCA" + i, ca);
            f.Set("uCB" + i, cb);
        }
        for (int i = 0; i < BeamSlots; i++)
        {
            Vector4 la = default, lb = default, lc = default;
            if (beams && i < scene.Beams!.Length)
            {
                var bm = scene.Beams[i];
                var s0 = Vector3.TransformNormal(bm.Start - f.Eye, f.View);
                var s1 = Vector3.TransformNormal(bm.End - f.Eye, f.View);
                if (float.IsFinite(s0.X) && float.IsFinite(s0.Y) && float.IsFinite(s0.Z)
                    && float.IsFinite(s1.X) && float.IsFinite(s1.Y) && float.IsFinite(s1.Z))
                {
                    la = new Vector4(s0, bm.Radius);
                    lb = new Vector4(s1, bm.Intensity);
                    lc = new Vector4(bm.Phase, bm.Tint, 0f, 1f);
                }
            }
            f.Set("uLA" + i, la);
            f.Set("uLB" + i, lb);
            f.Set("uLC" + i, lc);
        }
        for (int i = 0; i < WakeSlots; i++)
        {
            Vector4 wa = default, wb = default;
            if (wakes && i < scene.Wakes!.Length)
            {
                var w = scene.Wakes[i];
                var nose = Vector3.TransformNormal(w.Nose - f.Eye, f.View);
                var dir = Vector3.TransformNormal(w.Dir, f.View);
                float dlen = dir.Length();
                if (dlen > 1e-4f && float.IsFinite(nose.X) && float.IsFinite(nose.Y) && float.IsFinite(nose.Z))
                {
                    wa = new Vector4(nose, w.Radius);
                    wb = new Vector4(dir / dlen, w.Length * Math.Clamp(w.Strength, 0f, 1.5f));
                }
            }
            f.Set("uWA" + i, wa);
            f.Set("uWB" + i, wb);
        }
        for (int i = 0; i < TracerSlots; i++)
        {
            Vector4 ta = default, tb = default, tc = default;
            if (tracers && i < scene.Tracers!.Length)
            {
                var tr = scene.Tracers[i];
                var s0 = Vector3.TransformNormal(tr.Tail - f.Eye, f.View);
                var s1 = Vector3.TransformNormal(tr.Head - f.Eye, f.View);
                if (float.IsFinite(s0.X) && float.IsFinite(s0.Y) && float.IsFinite(s0.Z)
                    && float.IsFinite(s1.X) && float.IsFinite(s1.Y) && float.IsFinite(s1.Z))
                {
                    ta = new Vector4(s0, tr.Radius);
                    tb = new Vector4(s1, tr.Intensity);
                    tc = new Vector4(tr.Hue, tr.Style, tr.Phase, 1f);
                }
            }
            f.Set("uTA" + i, ta);
            f.Set("uTB" + i, tb);
            f.Set("uTC" + i, tc);
        }
        if (activeTracers > 0) Counters.Add("draw.tracers");
        Counters.Add("draw.blast_frames");
    }

    /// <summary>A blast's two uniforms for a camera at <paramref name="eye"/> turned by <paramref name="view"/>. Pure (the fuzz checks it).</summary>
    public static (Vector4 A, Vector4 B) Slot(in BlastNow blast, Vector3 eye, Matrix4x4 view)
    {
        var at = Vector3.TransformNormal(blast.At - eye, view);
        return float.IsFinite(at.X) && float.IsFinite(at.Y) && float.IsFinite(at.Z)
            ? (new Vector4(at, blast.Radius), new Vector4(blast.Bend, blast.Light, blast.LightReach, 1f))
            : default;
    }
}
