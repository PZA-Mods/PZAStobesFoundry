// Stobe's Foundry by PZA: TimeLight Map's live picture for the cockpit's map scope (2026-12-28). Author: PZA. Licence: GPLv3 or later.
// TimeLight Map (pizzy00, GPL-3.0-or-later, Workshop 3839458940) lends its picture of the ground from above through its public TimeLightMap.Embedding (ApiVersion 1): one borrower at a
// time, asked and read on the render thread. Found by type name, no code of it here and no need for it: without it the scope shows our own relief map.
// The one step that is not public in Meitou: a pass takes only a mod's own pixels (PostPassFrame.Bind), so the pass's program is read from the frame's private field and the lent texture
// bound to it. If that field moves, one log line says so and our own map stays.
using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Meitou.Game.Rendering.Gpu;
using Meitou.Modding;

namespace PZA.AirCombat.Meitou;

public static class ScopeLink
{
    /// <summary>The lent picture: the world square it shows, and whether its rows run south to north.</summary>
    public readonly record struct Lent(Vector4 Bounds, bool FlipV);

    const string Us = "pza.aircombat";
    /// <summary>Seconds between two asked squares: a changed one is drawn at once, so this caps what our flying costs.</summary>
    public const double Every = 0.25;

    delegate bool SetMode(string consumer, bool on);
    delegate bool Ask(string consumer, Vector4 bounds, int width, int height);
    delegate bool Get(string consumer, out Vector4 bounds, out GpuTexture texture, out SampledTexture sampled, out bool flipV);

    static SetMode? s_mode;
    static Ask? s_ask;
    static Get? s_get;
    static FieldInfo? s_program;
    static bool s_tried, s_ours, s_bound, s_off;
    static string s_said = "";
    static long s_asked;
    static float s_range;

    /// <summary>Say a state once, each time it changes. Render thread.</summary>
    static void Say(string what) { if (s_said != what) { s_said = what; Log.Line("map scope: " + what); } }

    /// <summary>Finds TimeLight Map's door in <paramref name="type"/> and Meitou's program field. The answer for the log.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static string Bind(Type? type)
    {
        (s_mode, s_ask, s_get) = (null, null, null);
        if (type is null) return "TimeLight Map is not there: our own relief map";
        int version = type.GetField("ApiVersion", BindingFlags.Public | BindingFlags.Static)?.GetRawConstantValue() is int v ? v : 0;
        if (version != 1) return $"TimeLight Map's Embedding has version {version}, not 1: our own relief map";
        T? Make<T>(string name) where T : Delegate => type.GetMethod(name, BindingFlags.Public | BindingFlags.Static) is { } m ? (T?)Delegate.CreateDelegate(typeof(T), m, false) : null;
        (s_mode, s_ask, s_get) = (Make<SetMode>("TrySetEmbeddedMode"), Make<Ask>("TryRequestFrame"), Make<Get>("TryGetFrame"));
        s_program = typeof(PostPassFrame).GetField("_program", BindingFlags.NonPublic | BindingFlags.Instance);
        if (s_program?.FieldType != typeof(LegacyProgram)) return Off("Meitou's pass frame has no program field any more: our own relief map");
        return s_mode is null || s_ask is null || s_get is null ? Off("TimeLight Map's Embedding has changed: our own relief map") : "linked to TimeLight Map (Embedding v1, by pizzy00)";
    }

    static string Off(string why) { (s_mode, s_ask, s_get) = (null, null, null); return why; }

    /// <summary>Whether all of the door was found.</summary>
    public static bool Linked => s_get is not null;

    /// <summary>Each frame of the pass, before it draws. <paramref name="look"/>: the scope as it wants the live picture; null: it does not (the picture is given back). The lent picture,
    /// bound as uLive; null: none now. Render thread.</summary>
    public static Lent? Frame(PostPassFrame f, ScopeShader.Look? look)
    {
        if (s_off || look is null && !s_ours && !s_bound) return null;
        try { return Take(f, look); }
        catch (Exception e)
        {
            s_off = true;
            Log.Exception("map scope: TimeLight Map's picture is off", e);
            try { if (s_ours) s_mode?.Invoke(Us, false); } catch { /* it is off either way */ }
            s_ours = false;
            return null;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static Lent? Take(PostPassFrame f, ScopeShader.Look? look)
    {
        if (look is null)
        {
            if (s_ours) { s_mode!(Us, false); s_ours = false; Say("the live picture given back"); }
            Show(f, default, false);
            return null;
        }
        if (!s_tried) { s_tried = true; Say(Bind(HarmonyLib.AccessTools.TypeByName("TimeLightMap.Embedding"))); }
        if (s_get is null) return null;
        // asked anew every frame: true too while it is ours already, false while another mod has it or its renderer is not ready
        s_ours = s_mode!(Us, true);
        if (!s_ours) { Say("TimeLight Map's picture is not free now: our own relief map"); Show(f, default, false); return null; }
        if (s_asked == 0 || s_range != look.Range || Stopwatch.GetElapsedTime(s_asked).TotalSeconds >= Every)
        {
            int side = f.Height > 1500 ? 512 : 256;
            s_ask!(Us, MapScope.Ask(look.Craft, look.Range), side, side);
            (s_asked, s_range) = (Stopwatch.GetTimestamp(), look.Range);
        }
        if (!s_get(Us, out var bounds, out var texture, out var sampled, out bool flipV) || texture.IsDisposed || sampled.IsNull) { Show(f, default, false); return null; }
        Show(f, sampled, true);
        Say("shows TimeLight Map's live picture");
        return new(bounds, flipV);
    }

    /// <summary>Binds the texture, or the stand-in: a texture its owner may free is never left bound.</summary>
    static void Show(PostPassFrame f, SampledTexture picture, bool there)
    {
        if (!there && !s_bound) return;
        if (s_program?.GetValue(f) is LegacyProgram p) p.Bind(p.Sampler("uLive"), picture);
        s_bound = there;
    }
}
