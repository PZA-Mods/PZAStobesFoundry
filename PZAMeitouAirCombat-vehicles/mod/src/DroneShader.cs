// Stobe's Foundry by PZA: the drone feed's FLIR targeting pod look (0.17.14, overhauled 0.17.24). Author: PZA. Licence: GPLv3 or later.
// One screen pass, on only while the feed is open (DroneShader.On): clean Reaper / AC-130 FLIR targeting pod with optical zoom (camera
// moves along the line of sight instead of blurry digital UV crop), selectable WHOT (white-hot), BHOT (black-hot) and EO (daylight) modes,
// high-contrast S-curve thermal grading, subtle CRT scanlines/grain, and a crisp military targeting reticle with range ticks.
using System.Numerics;
using System.Runtime.CompilerServices;
using Meitou.Modding;

namespace PZA.AirCombat.Meitou;

public static class DroneShader
{
    public static volatile bool On;
    public static volatile float Zoom = 1f, Clock;
    public static volatile int Mode;
    /// <summary>0.17.24: FLIR polarity: 0 = WHOT (white-hot), 1 = BHOT (black-hot), 2 = EO (daylight colour).</summary>
    public static volatile int Polarity;
    /// <summary>The CRT/FLIR look on (false: plain EO picture with the reticle only).</summary>
    public static volatile bool Crt = true;
    /// <summary>Targeting pod LaserBus symbology: TrackMode (0 ATRK, 1 PTRK, 2 COAST), Lasing, Occluded, and drone azimuth bearing (rad).</summary>
    public static volatile int TrackMode;
    public static volatile bool Lasing = true, Occluded;
    public static volatile float OrbitBearing;

    public static string Fragment() => """
        #version 330 core
        in vec2 vUv;
        out vec4 fragColour;
        uniform sampler2D uImage;
        uniform vec4 uDrone;   // x polarity (0 WHOT, 1 BHOT, 2 EO), y mode (0 laser, 1 lock, 2 steer), z clock (s), w zoom (1..6)
        uniform vec2 uAspect;  // x width / height, y 1: FLIR/CRT look (0: plain EO)
        uniform vec4 uTrack;   // x trackMode (0 ATRK, 1 PTRK, 2 COAST), y lasing (0/1), z occluded (0/1), w orbitBearing (rad)

        float hash12(vec2 p) { vec3 q = fract(vec3(p.xyx) * 0.1031); q += dot(q, q.yzx + 33.33); return fract((q.x + q.y) * q.z); }

        void main()
        {
            vec2 uv = vUv;
            vec2 c = uv - 0.5;
            vec3 src = texture(uImage, uv).rgb;
            vec3 col = src;

            bool flir = uAspect.y > 0.5 && uDrone.x < 1.5;
            if (flir)
            {
                // High-contrast FLIR curve (S-curve + local luminance pop so characters, fires and lights stand out cleanly at night)
                float lum = dot(src, vec3(0.2126, 0.7152, 0.0722));
                float heat = clamp(pow(max(lum * 2.1, 0.0), 0.72), 0.0, 1.0);
                heat = smoothstep(0.03, 0.96, heat);
                if (uDrone.x > 0.5) heat = 1.0 - heat;   // BHOT (black-hot)
                vec3 coldCol = vec3(0.03, 0.045, 0.04);
                vec3 hotCol  = vec3(0.92, 0.98, 0.93);
                col = mix(coldCol, hotCol, heat);

                vec2 px = uv * vec2(textureSize(uImage, 0));
                float g = hash12(floor(px * 0.5) + floor(uDrone.z * 24.0) * 7.31) - 0.5;
                col += g * 0.045;
                float scan = 0.91 + 0.09 * sin(px.y * 3.14159);
                col *= scan;
                // Gentle optical vignette
                col *= smoothstep(1.25, 0.45, length(c * vec2(uAspect.x * 0.65, 1.0)) * 1.15);
            }

            // LITENING / Reaper targeting pod reticle: centre pip, gapped cross, range ticks, dynamic ATRK/PTRK/COAST track gate, orbit compass tick
            vec3 tint = uDrone.y < 0.5 ? vec3(1.0, 0.32, 0.25) : uDrone.y < 1.5 ? vec3(1.0, 0.82, 0.25) : vec3(0.35, 0.95, 1.0);
            if (uTrack.z > 0.5) tint = vec3(1.0, 0.52, 0.15);   // amber warning when laser LOS is occluded
            else if (uTrack.x > 0.5 && uTrack.x < 1.5) tint = vec3(0.35, 1.0, 0.55);   // crisp green PTRK lock
            vec2 p = c * vec2(uAspect.x, 1.0);
            vec2 ap = abs(p);
            float lw = 0.0014;
            float pulse = 0.5 + 0.5 * sin(uDrone.z * 11.0);
            float pip = length(p) < (uTrack.y > 0.5 ? 0.0030 : 0.0020) ? (uTrack.y > 0.5 ? (0.65 + 0.35 * pulse) : 0.55) : 0.0;
            float cross = (ap.y < lw && ap.x > 0.014 && ap.x < 0.075) || (ap.x < lw && ap.y > 0.014 && ap.y < 0.075) ? 1.0 : 0.0;
            // Subtle range tick marks along the crosshairs
            float ticks = ((abs(ap.x - 0.035) < lw || abs(ap.x - 0.055) < lw) && ap.y < 0.006)
                       || ((abs(ap.y - 0.035) < lw || abs(ap.y - 0.055) < lw) && ap.x < 0.006) ? 0.7 : 0.0;
            // Dynamic inner track gate: tight solid corners in PTRK, dashed/blinking in COAST, subtle wide corners in ATRK
            float gs = uTrack.x > 0.5 ? (uTrack.x < 1.5 ? 0.024 : 0.032) : 0.044;
            float gl = uTrack.x > 0.5 ? 0.010 : 0.008;
            float gateRaw = ((abs(ap.x - gs) < lw && ap.y > gs - gl && ap.y < gs)
                          || (abs(ap.y - gs) < lw && ap.x > gs - gl && ap.x < gs)) ? 1.0 : 0.0;
            float gate = uTrack.x > 1.5 ? gateRaw * step(0.4, pulse) : (uTrack.x > 0.5 ? gateRaw : gateRaw * 0.45);
            // Outer framing brackets (tighten subtly with zoom)
            float bx = mix(0.16, 0.11, clamp((uDrone.w - 1.0) / 5.0, 0.0, 1.0));
            float by = bx * 0.72;
            float br = ((abs(ap.x - bx) < lw && ap.y > by - 0.032 && ap.y < by)
                     || (abs(ap.y - by) < lw && ap.x > bx - 0.032 && ap.x < bx)) ? 1.0 : 0.0;
            // Top azimuth compass caret showing drone orbit bearing around target
            float bearingX = clamp(sin(uTrack.w) * bx * 0.85, -bx * 0.85, bx * 0.85);
            float caret = (abs(p.x - bearingX) < 0.0022 && p.y > -by - 0.012 && p.y < -by + 0.002) ? 0.9 : 0.0;
            float ret = max(max(pip, cross), max(max(ticks, br), max(gate, caret)));
            col = mix(col, tint, ret * 0.92);
            fragColour = vec4(col, 1.0);
        }
        """;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static PostPass MakePass() => new("pza aircombat drone feed", Fragment())
    {
        Stage = PostStage.Scene,
        Order = 95,   // after the smoke (55) and the shockwave (60): the feed sees them through its camera
        Prepare = Prepare,
    };

    static void Prepare(PostPassFrame f)
    {
        if (!On || !f.HasScene) { f.Skip = true; return; }
        f.Set("uDrone", new Vector4(Polarity, Mode, Clock, Zoom));
        f.Set("uAspect", new Vector2(f.Aspect, Crt ? 1f : 0f));
        f.Set("uTrack", new Vector4(TrackMode, Lasing ? 1f : 0f, Occluded ? 1f : 0f, OrbitBearing));
        Counters.Add("draw.drone_feed_frames");
    }
}
