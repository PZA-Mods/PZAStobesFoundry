// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// The link to PZA's Wildlife for Meitou's WildlifeApi v1 (Wildlife 0.16.0, 2026-12-04: shooting birds out of the sky): found by type name
// "PZA.Wildlife.Meitou.WildlifeApi", neither mod references the other; without it (or older) nothing happens.
// Host thread only (WildlifeApi's rule). Birds(into): the birds in the air within 400 m of the camera, one bird step stale. Hit(at, radius):
// queued on Wildlife's bird step, returns an estimate. TakeDowned(into): birds that hit the ground since the last call (the kill feed).
using System.Numerics;
using System.Reflection;

namespace PZA.AirCombat.Meitou;

public static class BirdLink
{
    static Action<List<(long Id, Vector3 Position, Vector3 Velocity)>>? s_birds;
    static Func<Vector3, float, int>? s_hit;
    static Action<List<(long Id, Vector3 At)>>? s_downed;
    static bool s_tried;

    /// <summary>WildlifeApi v1+ is there and bound.</summary>
    public static bool Linked { get; private set; }

    /// <summary>Once: finds WildlifeApi and binds its three members; one log line either way.</summary>
    public static bool Bind()
    {
        if (s_tried) return Linked;
        s_tried = true;
        try
        {
            var t = HarmonyLib.AccessTools.TypeByName("PZA.Wildlife.Meitou.WildlifeApi");
            if (t is null)
            {
                Log.Line("birds: PZA's Wildlife (WildlifeApi) not found: no birds to shoot");
                return false;
            }
            int version = t.GetField("Version", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is int v ? v : 0;
            s_birds = Make<Action<List<(long Id, Vector3 Position, Vector3 Velocity)>>>(t, "Birds");
            s_hit = Make<Func<Vector3, float, int>>(t, "Hit");
            s_downed = Make<Action<List<(long Id, Vector3 At)>>>(t, "TakeDowned");
            Linked = version >= 1 && s_birds is not null && s_hit is not null;
            Log.Line(Linked ? $"birds: linked to PZA's Wildlife (WildlifeApi v{version}): bursts knock birds out of the air, an idle flak mount takes a bird"
                            : $"birds: WildlifeApi v{version} lacks {(s_birds is null ? "Birds " : "")}{(s_hit is null ? "Hit " : "")}: not linked");
        }
        catch (Exception e)
        {
            Log.Exception("birds.bind", e);
        }
        return Linked;
    }

    static T? Make<T>(Type t, string name) where T : Delegate
    {
        var invoke = typeof(T).GetMethod("Invoke")!;
        var args = invoke.GetParameters().Select(p => p.ParameterType).ToArray();
        var m = t.GetMethod(name, BindingFlags.Public | BindingFlags.Static, args);
        return m is not null && m.ReturnType == invoke.ReturnType ? (T)m.CreateDelegate(typeof(T)) : null;
    }

    public static void Birds(List<(long Id, Vector3 Position, Vector3 Velocity)> into)
    {
        into.Clear();
        if (Linked) s_birds!(into);
    }

    public static int Hit(Vector3 at, float radius) => Linked ? s_hit!(at, radius) : 0;

    public static void TakeDowned(List<(long Id, Vector3 At)> into)
    {
        into.Clear();
        if (Linked) s_downed?.Invoke(into);
    }
}
