// Stobe's Foundry by PZA: persistent depth-projected impact craters (0.17.30). Author: PZA. Licence: GPLv3 or later.
// Scene-stage post pass (Order 48, before mushrooms at 53, flipbooks at 55, shockwaves at 60) that projects scorched craters, directional
// 3D-bowl rim shading, radial ejecta rays, and cooling glowing embers onto the real terrain/ruins via uDepth:
//   - conforms seamlessly to hills, cliffs, roads, and town rubble with zero floating mesh edges or z-fighting;
//   - uses eye-relative world coordinates (crater.At - eye) so large Kenshi coordinates stay precision-safe;
//   - skips sky pixels and skips the pass entirely when no craters are within render distance;
//   - persisted in AirSystem's IModSaveData and hashed for multiplayer determinism.
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using Meitou.Modding;
using Meitou.Simulation;

namespace PZA.AirCombat.Meitou;

/// <summary>One crater published from the simulation to the frame.</summary>
public readonly record struct CraterView(Vector3 At, float Radius, float Age, float Seed);

/// <summary>Simulation-side persistent crater list (saved, hashed, cleared on "air clear").</summary>
public sealed class Craters
{
    public const int MaxSaved = 48;
    public const float CoolSeconds = 180f;

    sealed class Entry
    {
        public Vector3 At;
        public float Radius, Seed;
        public long Born;
    }

    readonly List<Entry> _list = [];

    /// <summary>Crater radius (u) for an explosion kind; 0 = leaves no crater.</summary>
    public static float RadiusFor(byte fx) => fx switch
    {
        // 0.17.39 b (the user: a few metres, not 15 m): the mark's own size, not the blast's reach
        13 => 28f,    // field shell
        14 => 38f,    // howitzer shell
        1 => 42f,     // rocket / guided warhead
        6 => 48f,     // classic IED / mine
        9 => 60f,     // big IED / mine / vest (0.17.39 d: about 6 m, the user)
        AirBombs.Fx => 78f,   // an aircraft's bomb
        16 => 250f,   // ballistic missile / MIRV warhead
        _ => 0f,
    };

    public void Add(World world, Vector3 at, float radius, long seq)
    {
        if (!AirMath.Ok(at) || !(radius > 0f)) return;
        if (_list.Count >= MaxSaved) _list.RemoveAt(0);
        uint h = (uint)(seq * 2654435761L) ^ (uint)BitConverter.SingleToInt32Bits(at.X);
        h ^= h >> 13; h *= 0x5bd1e995u;
        float seed = (h & 0xffff) / 65536f * 100f;
        _list.Add(new Entry { At = at, Radius = radius, Seed = seed, Born = world.Tick });
        Counters.Add("crater.added");
    }

    public CraterView[] Views(World world) => [.. _list.Select(e =>
        new CraterView(e.At, e.Radius, MathF.Max(0f, (world.Tick - e.Born) / TicksPerSecond), e.Seed))];

    /// <summary>0.17.39 e: a mark's age in seconds at normal speed (30 ticks a second; the world's TickSeconds is game time, which runs faster,
    /// so a 40 s mark was gone in the user's 30 s frame).</summary>
    const float TicksPerSecond = 30f;

    public int Clear()
    {
        int n = _list.Count;
        _list.Clear();
        return n;
    }

    public void Hash(ref StateHasher h)
    {
        h.Add(_list.Count);
        foreach (var e in _list) { h.Add(e.At); h.Add(e.Radius); h.Add(e.Born); }
    }

    public void Write(BinaryWriter w)
    {
        w.Write(1);
        w.Write(_list.Count);
        foreach (var e in _list)
        {
            w.Write(e.At.X); w.Write(e.At.Y); w.Write(e.At.Z);
            w.Write(e.Radius); w.Write(e.Seed); w.Write(e.Born);
        }
    }

    public string? Read(BinaryReader r)
    {
        _list.Clear();
        try
        {
            if (r.BaseStream.CanSeek && r.BaseStream.Position >= r.BaseStream.Length) return null;
            if (r.ReadInt32() != 1) return "unknown crater version";
            int n = r.ReadInt32();
            if (n < 0 || n > MaxSaved) return $"bad crater count {n}";
            for (int i = 0; i < n; i++)
            {
                var at = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                float rad = r.ReadSingle(), seed = r.ReadSingle();
                long born = r.ReadInt64();
                if (AirMath.Ok(at) && float.IsFinite(rad) && rad > 0f && rad < 2000f)
                    _list.Add(new Entry { At = at, Radius = rad, Seed = float.IsFinite(seed) ? seed : 0f, Born = born });
            }
            return null;
        }
        catch (EndOfStreamException) { return null; }
        catch (Exception e) { return e.GetType().Name; }
    }
}

public static class CraterShader
{
    /// <summary>Nearest craters drawn at once (uniform slots).</summary>
    public const int Slots = 24;
    /// <summary>Max distance from camera (u) to bother sending a crater to the shader (2.5 km).</summary>
    public const float DrawRange = 25000f;

    public static volatile CraterView[] Now = [];
    public static volatile float Clock;

    public static readonly string[] OwnUniforms =
        ["uLens", "uRight", "uUp", "uFwd", .. Enumerable.Range(0, Slots).SelectMany(i => new[] { "uC" + i, "uH" + i })];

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
            s.Append($"uniform vec4 uC{i};      // xyz (crater.At - eye) in world units, w radius (<= 0 unused)\nuniform vec4 uH{i};      // x heat (0..1), y seed, z strength, w unused\n");
        s.Append(depthGlsl);
        s.Append("""

            float hash21(vec2 p)
            {
                p = fract(p * vec2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return fract(p.x * p.y);
            }

            float vnoise2(vec2 p)
            {
                vec2 i = floor(p), f = fract(p);
                f = f * f * (3.0 - 2.0 * f);
                return mix(mix(hash21(i), hash21(i + vec2(1.0, 0.0)), f.x),
                           mix(hash21(i + vec2(0.0, 1.0)), hash21(i + vec2(1.0, 1.0)), f.x), f.y);
            }

            float fbm3(vec2 p)
            {
                float v = 0.0, a = 0.52;
                for (int i = 0; i < 3; i++)
                {
                    v += a * vnoise2(p);
                    p = p * 2.07 + vec2(17.3, 31.7);
                    a *= 0.48;
                }
                return v;
            }

            // Ground-projected impact crater with jagged blast perimeter, radial ejecta/soot rays, 3D concave bowl & raised rim shading,
            // charred vitrified pit floor, and crisp glowing ember fissure cracks (stays strictly on ground band so characters/walls stay clean).
            void applyCrater(vec4 c, vec4 h, vec3 wp, float clock, float near, inout vec3 col)
            {
                float r = c.w;
                if (r <= 0.0) return;
                vec3 d = wp - c.xyz;
                float rawDist = length(d.xz) / r;
                if (rawDist >= 1.28) return;
                float ground = (1.0 - smoothstep(0.6, 3.2, d.y)) * (1.0 - smoothstep(r * 0.35, r * 0.65, -d.y));
                float w = h.z * near * ground;
                if (w <= 0.001) return;

                vec2 p = d.xz / r;
                float ang = atan(p.y, p.x);
                vec2 seedOff = vec2(h.y * 1.73, h.y * 3.11);

                // Jagged blast rim + crisp directional radial soot/ejecta rays
                float rayN = vnoise2(vec2(ang * 4.5 + h.y * 2.1, rawDist * 1.6)) * 0.65
                           + vnoise2(vec2(ang * 11.0 - h.y * 1.3, rawDist * 3.2)) * 0.35;
                float edgeRough = fbm3(p * 4.2 + seedOff);
                float rimShape = 0.84 + 0.24 * rayN + 0.14 * (edgeRough - 0.5);
                float dist = rawDist / max(0.55, rimShape);
                if (dist >= 1.18) return;

                // Fine charred earth & ash grain inside the crater
                float grit = fbm3(p * 11.0 + seedOff * 1.9);
                float rays = smoothstep(0.45, 0.85, rayN) * smoothstep(0.42, 0.72, dist) * (1.0 - smoothstep(0.82, 1.18, dist));

                // 3D synthetic crater bowl & raised ejecta rim slope shading (sunlight from (+0.65, +0.55, -0.52))
                vec2 radDir = rawDist > 1e-3 ? (p / rawDist) : vec2(0.0);
                float bowlSlope = smoothstep(0.10, 0.68, dist) * (1.0 - smoothstep(0.68, 0.90, dist));
                float rimSlope  = smoothstep(0.72, 0.88, dist) * (1.0 - smoothstep(0.88, 1.08, dist));
                float sunDot = dot(radDir, vec2(0.72, -0.69));
                // Inner crater wall facing sun catches warm desert bounce; opposite wall falls into deep shadow!
                float relief = (bowlSlope * (-sunDot * 0.42 - 0.18) + rimSlope * (sunDot * 0.32 + 0.08)) * (0.75 + 0.5 * grit);

                // Charred vitrified obsidian-black pit -> dark scorched charcoal -> ragged radial soot apron
                float pitMask   = 1.0 - smoothstep(0.32, 0.72, dist);
                float charMask  = 1.0 - smoothstep(0.62, 1.02, dist);
                float sootMask  = clamp(charMask * (0.78 + 0.30 * grit) + rays * 0.52, 0.0, 1.0);
                vec3 pitCol     = vec3(0.022, 0.018, 0.016);
                vec3 scorchCol  = vec3(0.062, 0.048, 0.038) * (0.75 + 0.55 * grit);
                vec3 rimDustCol = col * (0.86 + relief * 0.55);
                vec3 craterBase = mix(scorchCol, pitCol, pitMask);
                craterBase *= clamp(1.0 + relief * 0.85, 0.42, 1.48);
                col = mix(rimDustCol, craterBase, 0.92 * sootMask * w);

                // Crisp glowing ember fissures (ridge-noise cracks concentrated inside the hot charred pit floor!)
                if (h.x > 0.01 && dist < 0.76)
                {
                    vec2 crackUv = p * 7.5 + seedOff * 2.3 + vec2(edgeRough * 0.85, -grit * 0.85);
                    float c1 = 1.0 - abs(vnoise2(crackUv) * 2.0 - 1.0);
                    float c2 = 1.0 - abs(vnoise2(crackUv * 1.95 + vec2(9.4, 4.1)) * 2.0 - 1.0);
                    float veins = pow(clamp(c1, 0.0, 1.0), 5.5) * 0.85 + pow(clamp(c2, 0.0, 1.0), 7.0) * 0.55;
                    float coreBed = (1.0 - smoothstep(0.0, 0.42, dist)) * (0.35 + 0.65 * grit);
                    float crackZone = 1.0 - smoothstep(0.28, 0.76, dist);
                    float emberMask = clamp(veins * crackZone * 1.35 + coreBed * 0.38, 0.0, 1.4);
                    float heat = clamp(h.x, 0.0, 1.0);
                    float breath = 0.82 + 0.18 * sin(clock * 2.6 + h.y * 5.0 + grit * 6.0);
                    vec3 emberCol = mix(vec3(1.15, 0.14, 0.015), vec3(3.2, 1.25, 0.22), clamp(heat * 1.15 + veins * 0.35, 0.0, 1.0));
                    col += emberCol * emberMask * heat * breath * w * 1.35;
                }
            }

            void main()
            {
                vec4 src = texture(uImage, vUv);
                float d = texture(uDepth, vUv).r;
                if (depthIsSky(d)) { fragColour = src; return; }

                vec2 uv = vUv;
                if (uLens.z > 0.5) uv.y = 1.0 - uv.y;
                vec2 ndc = 2.0 * uv - 1.0;
                vec3 ray = normalize(vec3(ndc.x * uLens.x * uLens.y, ndc.y * uLens.x, -1.0));
                float far = depthViewZ(d, uPlanes) / max(-ray.z, 0.05);
                vec3 rd = normalize(ray.x * uRight.xyz + ray.y * uUp.xyz + ray.z * uFwd.xyz);
                vec3 wp = rd * far;

                vec3 col = src.rgb;
                float near = smoothstep(3.0, 12.0, far);
            """);
        // 0.17.39 e: near was 25-80 u, which hid the small mark from the over-the-shoulder view. (No GLSL comment on that last line: the
        // applyCrater calls below are appended to it, and a // there commented them all out, no mark at all; crater.shader now checks it.)
        s.Append('\n');   // the raw string above ends without one: each call on a line of its own
        for (int i = 0; i < Slots; i++)
            s.Append($"    applyCrater(uC{i}, uH{i}, wp, uLens.w, near, col);\n");
        s.Append("""
                fragColour = vec4(col, src.a);
            }
            """);
        return s.ToString();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static PostPass MakePass() => new("pza aircombat craters", Fragment(PostPass.DepthGlsl))
    {
        Stage = PostStage.Scene,
        Order = 48,   // before mushrooms (53), flipbooks (55) and shockwaves (60), so smoke and waves draw over ground craters
        Prepare = Prepare,
    };

    static void Prepare(PostPassFrame f)
    {
        var all = Now;
        if (!f.HasScene || all.Length == 0 || !AirSettings.Now.Craters)
        {
            f.Skip = true;
            return;
        }
        var eye = f.Eye;
        float maxD2 = DrawRange * DrawRange;
        var near = all.Where(c => AirMath.Ok(c.At) && Vector3.DistanceSquared(c.At, eye) <= maxD2)
            .OrderBy(c => Vector3.DistanceSquared(c.At, eye))
            .Take(Slots)
            .ToArray();
        if (near.Length == 0)
        {
            f.Skip = true;
            return;
        }
        f.Set("uLens", new Vector4(MathF.Tan(f.FieldOfView / 2f), f.Aspect, f.TopDown ? 1f : 0f, Clock));
        var (r, u, fwd) = MushroomShader.Basis(f.View);
        f.Set("uRight", new Vector4(r, 0f));
        f.Set("uUp", new Vector4(u, 0f));
        f.Set("uFwd", new Vector4(fwd, 0f));
        for (int i = 0; i < Slots; i++)
        {
            var (c, h) = i < near.Length ? Slot(near[i], eye) : default;
            f.Set("uC" + i, c);
            f.Set("uH" + i, h);
        }
        Counters.Add("draw.crater_frames");
    }

    /// <summary>0.17.39 b: marks this wide and over are a missile's (a faint warm centre, the long life); smaller ones last SmallLife s.</summary>
    public const float MissileEmbers = 200f, SmallLife = 40f;

    public static (Vector4 C, Vector4 H) Slot(in CraterView v, Vector3 eye)
    {
        var rel = v.At - eye;
        if (!AirMath.Ok(rel) || !(v.Radius > 0f) || !float.IsFinite(v.Radius)) return default;
        // 0.17.39 b/c: a mark fades over its life (SmallLife s for a shell's, IED's or vest's, Craters.CoolSeconds for a missile's); its hot spot
        // (the original ember orange) cools over the same life, faster at first
        bool big = v.Radius >= MissileEmbers;
        float life = big ? Craters.CoolSeconds : SmallLife;
        float age = float.IsFinite(v.Age) && v.Age >= 0f ? v.Age : life;
        // 0.17.39 d: the burn holds at full until the last quarter of its life, then fades; the glow cools by three quarters of it (30 s of 40)
        float fade = age >= life ? 0f : age <= 0.75f * life ? 1f : (life - age) / (0.25f * life);
        float heat = age < 0.75f * life ? MathF.Pow(1f - age / (0.75f * life), 1.2f) : 0f;
        float strength = fade;
        return (new Vector4(rel, v.Radius), new Vector4(heat, float.IsFinite(v.Seed) ? v.Seed : 0f, strength, 0f));
    }
}
