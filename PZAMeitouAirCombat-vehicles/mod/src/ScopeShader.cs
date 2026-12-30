// Stobe's Foundry by PZA: the cockpit's map scope on screen (2026-12-28, a trial in the SF51). Author: PZA. Licence: GPLv3 or later.
// A mod's mesh cannot carry a live picture, so the scope is drawn by a Scene pass: where the view ray meets the scope's disc, unless the scene is nearer there (the stick, a hand,
// the window frame). The disc lies relative to the eye, never by world places, so it does not tremble far from the map's middle. On only from the seat.
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using Meitou.Modding;

namespace PZA.AirCombat.Meitou;

public static class ScopeShader
{
    /// <summary>What to draw: the disc's middle from the eye, its right and up (world axes), its radius (u); the craft, its forward on the ground, the range (u), the hull left (0 to 1),
    /// our own map, whether TimeLight Map's picture is wanted, and the marks.</summary>
    public sealed record Look(Vector3 Middle, Vector3 Right, Vector3 Up, float Radius, Vector3 Craft, Vector2 Forward, float Range, float Hull, ReliefMap.Sheet? Sheet, bool Live, ScopeMark[] Marks);

    /// <summary>Set by the host's frame; null: no scope.</summary>
    public static volatile Look? Now;

    static PostTexture? s_texture;
    static ReliefMap.Sheet? s_sheet;

    public static readonly string[] OwnUniforms = ["uDisc", "uRight", "uUp", "uSheet", "uLiveAt", "uWay", "uLens", .. Enumerable.Range(0, MapScope.Marks).Select(i => "uM" + i)];

    public static string Fragment(string depthGlsl)
    {
        var s = new StringBuilder();
        s.Append("""
            #version 330 core
            in vec2 vUv;
            out vec4 fragColour;
            uniform sampler2D uImage;
            uniform sampler2D uDepth;
            uniform sampler2D uRelief;
            uniform sampler2D uLive;
            uniform vec2 uPlanes;
            uniform vec2 uViewport;
            uniform vec4 uDisc;     // view space: the middle, w the radius
            uniform vec4 uRight;    // view space, w the hull left 0..1
            uniform vec4 uUp;       // view space, w 1: our own map is there
            uniform vec4 uSheet;    // our map: the craft's place, one radius
            uniform vec4 uLiveAt;   // the live picture: the same (0: none)
            uniform vec4 uWay;      // forward on the ground (x, z), z 1: the live picture's rows run south to north
            uniform vec3 uLens;     // tan of half the height, aspect, 1: rows from the top

            """);
        for (int i = 0; i < MapScope.Marks; i++) s.Append($"uniform vec4 uM{i};\n");
        s.Append(depthGlsl);
        s.Append("""

            float g_px;   // a pixel's size on the disc, in radii
            float ink(float d) { return 1.0 - smoothstep(-g_px, g_px, d); }
            float seg(vec2 p, vec2 a, vec2 b, float w) { vec2 q = p - a, l = b - a; return length(q - l * clamp(dot(q, l) / dot(l, l), 0.0, 1.0)) - w; }

            void mark(vec4 m, vec2 q, inout vec3 col)
            {
                if (m.z < 0.5) return;
                vec2 p = q - m.xy;
                if (dot(p, p) > 0.04) return;
                float c = cos(m.w), s = sin(m.w);
                p = vec2(c * p.x - s * p.y, s * p.x + c * p.y);   // ahead of the thing is up
                float d; vec3 tint;
                if (m.z < 2.5) { d = min(seg(p, vec2(0.0, 0.055), vec2(0.045, -0.045), 0.012), seg(p, vec2(0.0, 0.055), vec2(-0.045, -0.045), 0.012)); tint = m.z < 1.5 ? vec3(0.45, 1.0, 0.55) : vec3(1.0, 0.42, 0.2); }
                else if (m.z < 3.5) { d = length(p) - 0.02; tint = vec3(1.0, 0.85, 0.3); }
                else if (m.z < 4.5) { d = abs(p.x) + abs(p.y) - 0.075; d = max(d, -(d + 0.035)); tint = vec3(1.0, 0.42, 0.2); }
                else { d = max(abs(p.x) - 0.022, abs(p.y) - 0.07); tint = vec3(0.45, 1.0, 0.55); }
                col = mix(mix(col, vec3(0.0), 0.7 * ink(d - 0.014)), tint, ink(d));
            }

            void main()
            {
                vec4 src = texture(uImage, vUv);
                fragColour = src;
                vec2 uv = vUv;
                if (uLens.z > 0.5) uv.y = 1.0 - uv.y;
                vec2 ndc = 2.0 * uv - 1.0;
                vec3 ray = vec3(ndc.x * uLens.x * uLens.y, ndc.y * uLens.x, -1.0);
                vec3 n = cross(uRight.xyz, uUp.xyz);
                float facing = dot(ray, n);
                if (facing > -1.0e-4) return;
                float t = dot(uDisc.xyz, n) / facing;   // along the ray, and the distance along the view (ray.z is -1)
                if (t <= 0.0) return;
                vec3 on = ray * t - uDisc.xyz;
                vec2 q = vec2(dot(on, uRight.xyz), dot(on, uUp.xyz)) / uDisc.w;
                float r = length(q);
                g_px = max(t * 2.0 * uLens.x / (uViewport.y * uDisc.w), 1.0e-4);
                if (r > 1.13 + g_px) return;
                float d = texture(uDepth, vUv).r;
                if (!depthIsSky(d) && depthViewZ(d, uPlanes) < t - 0.05) return;

                // as bright as the picture round it: a fixed glow would burn at night and be black at noon
                float lum = 0.0;
                for (int i = 0; i < 4; i++)
                    for (int j = 0; j < 4; j++)
                        lum += dot(texture(uImage, vec2(0.125 + 0.25 * float(i), 0.125 + 0.25 * float(j))).rgb, vec3(0.2126, 0.7152, 0.0722));
                lum = clamp(lum / 16.0, 0.03, 6.0);

                // the rim: old steel, lit from above
                float ring = clamp((r - 1.0) / 0.13, 0.0, 1.0);
                vec3 steel = vec3(0.30, 0.27, 0.24) * (0.35 + 0.5 * sin(ring * 3.14159) + 0.35 * q.y / max(r, 0.01) * (ring - 0.35));

                // the picture: heading up
                vec2 ahead = uWay.xy, side = vec2(-ahead.y, ahead.x);
                vec2 off = q.x * side + q.y * ahead;
                vec3 col = vec3(0.010, 0.014, 0.045);
                if (uUp.w > 0.5)
                {
                    vec2 at = uSheet.xy + off * uSheet.zw;
                    vec4 m = texture(uRelief, at);
                    if (all(greaterThan(at, vec2(0.0))) && all(lessThan(at, vec2(1.0))) && m.a > 0.01)
                    {
                        vec3 land = mix(vec3(0.02, 0.03, 0.11), vec3(0.22, 0.28, 0.72), smoothstep(0.15, 0.85, m.r));
                        col = mix(land, vec3(0.005, 0.01, 0.03), m.b);
                        col += vec3(0.35, 0.40, 0.75) * m.g * 0.55;
                    }
                }
                if (uLiveAt.z > 0.0)
                {
                    vec2 at = uLiveAt.xy + off * uLiveAt.zw;
                    if (all(greaterThan(at, vec2(0.0))) && all(lessThan(at, vec2(1.0))))
                    {
                        if (uWay.z > 0.5) at.y = 1.0 - at.y;
                        col = pow(max(texture(uLive, at).rgb, vec3(0.0)), vec3(2.2)) * 1.3;
                    }
                }
                vec3 pale = vec3(0.80, 0.86, 1.0);
                col += pale * 0.22 * ink(abs(r - 0.5) - 0.003);

            """);
        for (int i = 0; i < MapScope.Marks; i++) s.Append($"    mark(uM{i}, q, col);\n");
        s.Append("""
                // own craft
                float own = min(min(seg(q, vec2(0.0, 0.07), vec2(0.0, -0.06), 0.012), seg(q, vec2(-0.065, 0.012), vec2(0.065, 0.012), 0.012)), seg(q, vec2(-0.028, -0.055), vec2(0.028, -0.055), 0.009));
                col = mix(mix(col, vec3(0.0), 0.7 * ink(own - 0.014)), pale, ink(own));
                // north (-Z) at the rim: a wedge
                vec2 north = vec2(dot(vec2(0.0, -1.0), side), dot(vec2(0.0, -1.0), ahead));
                vec2 w = vec2(dot(q, vec2(north.y, -north.x)), dot(q, north));
                float wedge = max(abs(w.x) - (0.88 - w.y) * 0.5, 0.76 - w.y);
                col = mix(col, vec3(1.0, 0.42, 0.2), ink(wedge));
                // the hull left: a bar round the rim, from lower left over the top to lower right
                float round01 = (atan(q.x, q.y) / 2.35619 + 1.0) * 0.5;
                if (abs(r - 0.95) < 0.025 && round01 > 0.0 && round01 < 1.0)
                    col = round01 < uRight.w ? mix(vec3(1.0, 0.25, 0.12), vec3(0.45, 1.0, 0.55), smoothstep(0.25, 0.6, uRight.w)) * 0.8 : vec3(0.05, 0.06, 0.12);
                col *= 1.0 - 0.35 * r * r;                                   // the glass is darker to its edge
                col += vec3(0.05) * smoothstep(0.35, 0.0, length(q - vec2(-0.45, 0.55)));   // a dull shine
                col = mix(col * lum * 1.5, steel * lum, smoothstep(1.0 - g_px, 1.0 + g_px, r));
                fragColour = vec4(mix(src.rgb, col, ink(r - 1.13)), src.a);
            }
            """);
        return s.ToString();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static PostPass MakePass() => new("pza aircombat map scope", Fragment(PostPass.DepthGlsl))
    {
        Stage = PostStage.Scene,
        Order = 45,   // under the smoke, the flashes and the craters' glow
        Prepare = Prepare,
    };

    /// <summary>A direction in the view's axes.</summary>
    static Vector3 In(Vector3 v, in Matrix4x4 view) => Vector3.TransformNormal(v, view);

    static void Prepare(PostPassFrame f)
    {
        var look = Now;
        // the live picture is asked for only while the scope shows: TimeLight Map's own corner map is hidden meanwhile
        var live = ScopeLink.Frame(f, f.HasScene && look is { Live: true } ? look : null);
        if (look is null || !f.HasScene) { f.Skip = true; return; }
        if (look.Sheet is { } sheet)
        {
            s_texture ??= new PostTexture(ReliefMap.Side, ReliefMap.Side);
            if (!ReferenceEquals(sheet, s_sheet)) { s_texture.SetPixels(sheet.Pixels); s_sheet = sheet; }
            f.Bind("uRelief", s_texture);
        }
        f.Set("uDisc", new Vector4(In(look.Middle, f.View), look.Radius));
        f.Set("uRight", new Vector4(In(look.Right, f.View), look.Hull));
        f.Set("uUp", new Vector4(In(look.Up, f.View), look.Sheet is null ? 0f : 1f));
        f.Set("uSheet", look.Sheet is { } s ? MapScope.Place(s.Bounds, look.Craft, look.Range) : default);
        f.Set("uLiveAt", live is { } l ? MapScope.Place(l.Bounds, look.Craft, look.Range) : default);
        f.Set("uWay", new Vector4(look.Forward, live is { FlipV: true } ? 1f : 0f, 0f));
        f.Set("uLens", new Vector3(MathF.Tan(f.FieldOfView / 2f), f.Aspect, f.TopDown ? 1f : 0f));
        for (int i = 0; i < MapScope.Marks; i++)
            f.Set("uM" + i, i < look.Marks.Length ? new Vector4(look.Marks[i].Right, look.Marks[i].Ahead, (float)look.Marks[i].Kind, look.Marks[i].Points) : default);
        Counters.Add(live is null ? "draw.scope_frames" : "draw.scope_live_frames");
    }
}
