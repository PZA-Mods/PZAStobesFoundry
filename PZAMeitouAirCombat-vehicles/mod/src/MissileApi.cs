// Stobe's Foundry by PZA: the launch door for the ballistic missile (0.17.0). Author: PZA. Licence: GPLv3 or later.
// The contract agreed with the NarkOS session (2026-12-13, "MissileApi v1"): NarkOS's terminal finds this class by type name (no reference
// either way). Only int, float, bool, string and System.Numerics.Vector3 in the signatures; nothing throws; safe from the UI thread: reads
// the last published view (FoundryApi.Latest), and a launch is queued to the next tick (AirSystem.Inputs). World units, 10 to the metre.
using System.Collections.Concurrent;
using System.Numerics;

namespace PZA.AirCombat.Meitou;

public static class MissileApi
{
    public const int Version = 1;

    internal readonly record struct LaunchAsk(int Id, int Silo, Vector3 Target, bool Gas = false, bool Mirv = false);
    static readonly ConcurrentQueue<LaunchAsk> s_launch = new();
    /// <summary>Launches asked but not yet seen in a published view (Status answers "preparing" for them).</summary>
    static readonly ConcurrentDictionary<int, (int Silo, Vector3 Target)> s_pending = new();
    static int s_nextId;

    static AirView? View => FoundryApi.Latest;

    /// <summary>Launches the published view already has (or refused) leave the pending list.</summary>
    static void Prune()
    {
        if (View is not { } v || s_pending.IsEmpty) return;
        foreach (var b in v.Ballistics) s_pending.TryRemove(b.Id, out _);
    }

    static SiloView[] Mine()
    {
        Prune();
        var v = View;
        if (v is null) return [];
        try { return [.. v.Silos.Where(s => s.Faction == v.PlayerFaction).OrderBy(s => s.Id)]; }
        catch { return []; }
    }

    /// <summary>The player's built silos.</summary>
    public static int SiloCount => Mine().Length;

    /// <summary>The player's silo at <paramref name="index"/> (0 to SiloCount - 1): its id, place, whether it is loaded and ready, and the
    /// seconds until it is (-1 would mean it needs a missile: none in this version, a silo reloads by itself).</summary>
    public static bool Silo(int index, out int siloId, out Vector3 position, out bool ready, out float secondsToReady)
    {
        (siloId, position, ready, secondsToReady) = (0, default, false, 0f);
        try
        {
            var mine = Mine();
            if (index < 0 || index >= mine.Length) return false;
            var s = mine[index];
            bool busy = View?.Ballistics.Any(b => b.Silo == s.Id && b.State == 1) == true || s_pending.Values.Any(p => p.Silo == s.Id);
            (siloId, position, secondsToReady) = (s.Id, s.At, s.Reload);
            ready = s.Reload <= 0f && !busy;
            return true;
        }
        catch { return false; }
    }

    /// <summary>Whether <paramref name="siloId"/> can launch at <paramref name="target"/> now (Y ignored); false with a short English line.</summary>
    public static bool CanLaunch(int siloId, Vector3 target, out string why)
    {
        why = "";
        try
        {
            var s = Mine().FirstOrDefault(x => x.Id == siloId);
            if (s.Id == 0) { why = "no such silo"; return false; }
            int flying = (View?.Ballistics.Count(b => b.State is 1 or 2) ?? 0) + s_pending.Count;
            bool busy = s_pending.Values.Any(p => p.Silo == siloId);
            var refusal = Ballistic.Refusal(s.At, new Vector3(target.X, s.At.Y, target.Z), busy ? Ballistic.ReloadSeconds : s.Reload, flying);
            if (refusal is not null) { why = refusal; return false; }
            return true;
        }
        catch (Exception e) { why = "error: " + e.GetType().Name; return false; }
    }

    /// <summary>Launches from <paramref name="siloId"/> at <paramref name="target"/>: the missile's id (above 0), or 0 when refused (see CanLaunch).</summary>
    public static int Launch(int siloId, Vector3 target) => Launch(siloId, target, false, false);

    /// <summary>0.17.16: as Launch, with a chemical warhead: a small burst and a poison cloud that lasts about two and a half minutes.</summary>
    public static int LaunchGas(int siloId, Vector3 target) => Launch(siloId, target, true, false);

    /// <summary>0.17.29: as Launch, with a MIRV bus that splits at apogee into 4 independent reentry warheads.</summary>
    public static int LaunchMirv(int siloId, Vector3 target) => Launch(siloId, target, false, true);

    static int Launch(int siloId, Vector3 target, bool gas, bool mirv)
    {
        if (!CanLaunch(siloId, target, out _)) { Counters.Add("missileapi.refused"); return 0; }
        int id = Interlocked.Increment(ref s_nextId);
        s_pending[id] = (siloId, target);
        s_launch.Enqueue(new LaunchAsk(id, siloId, target, gas, mirv));
        Counters.Add("missileapi.launch");
        return id;
    }

    /// <summary>Missile <paramref name="missileId"/>'s state (1 preparing, 2 in flight, 3 impacted, 4 failed), where it is, the seconds to
    /// impact and its target. A finished missile stays readable for 60 s.</summary>
    public static bool Status(int missileId, out int state, out Vector3 position, out float secondsToImpact, out Vector3 target)
    {
        (state, position, secondsToImpact, target) = (0, default, 0f, default);
        try
        {
            var v = View;
            if (v is not null)
                foreach (var b in v.Ballistics)
                {
                    if (b.Id != missileId) continue;
                    s_pending.TryRemove(missileId, out _);
                    (state, position, secondsToImpact, target) = (b.State, b.Position, b.SecondsToImpact, b.Target);
                    return true;
                }
            if (s_pending.TryGetValue(missileId, out var p))
            {
                state = 1;
                target = p.Target;
                position = Mine().FirstOrDefault(s => s.Id == p.Silo).At;
                secondsToImpact = Ballistic.PrepareSeconds + Ballistic.FlightSeconds(Ballistic.Range(position, target));
                return true;
            }
            return false;
        }
        catch { return false; }
    }

    internal static bool TakeLaunch(out LaunchAsk ask) => s_launch.TryDequeue(out ask);

    internal static void Clear()
    {
        s_pending.Clear();
        while (s_launch.TryDequeue(out _)) { }
    }
}
