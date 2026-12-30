// Stobe's Foundry by PZA: the roaming Behemoth on the world map (2026-12-28). Author: PZA. Licence: GPLv3 or later.
// Meitou's own marker call (AddMapMarkers), on the host's thread from the published view only. An older Meitou without it: no marker, the messages stay.
using System.Numerics;
using System.Runtime.CompilerServices;
using Meitou.Game.Ui;

namespace PZA.AirCombat.Meitou;

static class RoamMap
{
    public static void Register(UiRegistration reg, Func<AirView?> last, Func<string, string> tr)
    {
        try { Add(reg, last, tr); }
        catch (Exception e) when (e is MissingMemberException or TypeLoadException) { Log.Line("no map markers in this Meitou: the roaming Behemoth has none"); }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Add(UiRegistration reg, Func<AirView?> last, Func<string, string> tr) => reg.AddMapMarkers(_ => Markers(last()?.Roam, tr));

    static UiMapMarker[] Markers(RoamView? r, Func<string, string> tr)
    {
        if (r is null || r.Phase < RoamPhase.March) return [];
        var red = new Vector4(1f, 0.25f, 0.15f, 1f);
        Vector2 at = new(r.At.X, r.At.Z), town = new(r.TownAt.X, r.TownAt.Z);
        string name = tr("Behemoth");
        string tip = $"{name}\n{tr("Health")}\t{r.Share * 100:0}%\n" + (r.Phase == RoamPhase.Leave ? tr("Walks away")
            : $"{tr("Walks to")}\t{r.Town}" + (r.Phase == RoamPhase.March ? $"\n{tr("Minutes left")}\t{MathF.Max(1f, r.Minutes):0}" : ""));
        var marks = new List<UiMapMarker> { new(at, "Nest", red, name, tip, 0, 1.6f) };
        if (r.Phase == RoamPhase.March)   // a few dots ahead of him: which way he walks
            for (int i = 1; i <= 4; i++) marks.Add(new(Vector2.Lerp(at, town, i / 5f), "Movement", red with { W = 0.7f }, null, null, 1, 0.5f));
        return [.. marks];
    }
}
