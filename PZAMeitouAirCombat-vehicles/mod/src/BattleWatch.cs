// Stobe's Foundry by PZA. Author: PZA. Licence: GPLv3 or later.
// 0.49.4: why the battle's guns and vehicles fire or hold fire, in the log (a line only when the answer changes). It reads, it decides nothing.
using System.Numerics;
using System.Runtime.CompilerServices;
using Meitou.Simulation;
#if HAS_VEHICLE_FRAMEWORK
using VehicleFramework.Vehicles;
#endif

namespace PZA.AirCombat.Meitou;

sealed class BattleWatch
{
    public const int Every = 150;   // ticks (5 s)
    const int MostLines = 400;
    readonly Dictionary<string, string> _said = new(StringComparer.Ordinal);
    int _lines;
    bool _broken;

    public void Clear() { _said.Clear(); _lines = 0; }

    void Say(string who, string state, string detail)
    {
        if (_said.GetValueOrDefault(who) == state || _lines >= MostLines) return;
        _said[who] = state;
        _lines++;
        Log.Line($"battle: {who}: {state}{(detail.Length > 0 ? " (" + detail + ")" : "")}");
    }

    public void Guns(World world, AirSystem air, Mounts mounts, IEnumerable<int> ids)
    {
        var views = mounts.Views(world.Tick);
        foreach (int id in ids)
        {
            int i = Array.FindIndex(views, v => v.Id == id);
            if (i < 0) continue;
            var m = views[i];
            string who = $"{Mounts.Name(m.Kind)} {id}";
            if (m.Gunner.IsNone || !world.Characters.TryResolveNext(m.Gunner, out int slot) || world.Characters.Cold(slot) is not { } cold)
            {
                Say(who, "nobody mans it", $"{m.Fired} shots so far");
                continue;
            }
            float range = GunSpec.Of(m.Kind)?.MaxRange ?? Mounts.Range;
            var (foot, seated, giant) = Nearest(world, air, cold.Faction, m.At);
            float near = MathF.Min(foot, MathF.Min(seated, giant));
            string state = m.Target.Length > 0 ? "has a target"
                : near > range ? "holds fire: no enemy in range"
                : "holds fire: enemies in range, but a hill, a wall or its own people are in the way";
            Say(who, state, $"{m.Target} {m.Fired} shots so far; range {range / 10:0} m; {Near(foot, seated, giant)}".TrimStart());
        }
    }

    static string Near(float foot, float seated, float giant)
    {
        static string M(float d) => d < float.MaxValue ? $"{d / 10:0} m" : "none";
        return $"nearest enemy on foot {M(foot)}, in a vehicle {M(seated)}, Behemoth {M(giant)}";
    }

    static (float Foot, float Seated, float Giant) Nearest(World world, AirSystem air, int faction, Vector3 at)
    {
        float foot = float.MaxValue, seated = float.MaxValue, giant = float.MaxValue;
        var table = world.Characters;
        for (int s = 0; s < table.HighWater; s++)
        {
            if (!table.Next[s].Alive || table.Cold(s) is not { Medical: { Dead: false, Incapacitated: false } } c || c.Faction == faction || !air.IsEnemy(faction, c.Faction)) continue;
            float d = Vector3.Distance(table.Next[s].Position, at);
            if (c.Riding is null) foot = MathF.Min(foot, d);
            else seated = MathF.Min(seated, d);
        }
        foreach (var (_, aim, bf, _, _) in air.BehemothTargets())
            if (bf != faction && (bf == -2 || air.IsEnemy(faction, bf))) giant = MathF.Min(giant, Vector3.Distance(aim, at));
        return (foot, seated, giant);
    }

    public void Vehicles(World world, AirSystem air, object? vehicleSystem, IReadOnlyList<int> ids)
    {
#if HAS_VEHICLE_FRAMEWORK
        if (_broken || ids.Count == 0 || !StobeWalker.Available) return;
        try { VehiclesImpl(world, air, vehicleSystem, ids); }
        catch (Exception e) { _broken = true; Log.Exception("battle_watch", e); }   // another VehicleFramework: no more lines, the battle goes on
#endif
    }

#if HAS_VEHICLE_FRAMEWORK
    [MethodImpl(MethodImplOptions.NoInlining)]
    void VehiclesImpl(World world, AirSystem air, object? vehicleSystem, IReadOnlyList<int> ids)
    {
        var vs = vehicleSystem as VehicleSystem ?? world.SystemOf<VehicleSystem>();
        if (vs is null) return;
        foreach (int id in ids)
        {
            if (vs.View(world, new VehicleId(id)) is not { } v) continue;
            string who = $"vehicle {id} ({v.Definition.Id})";
            var guns = v.Stations;
            int worked = guns.Count(g => g.Worked), dark = guns.Count(g => g.Unpowered), aiming = guns.Count(g => g.Aiming), bears = guns.Count(g => g.Bears), shots = guns.Sum(g => g.Shots.Sum());
            var by = guns.Select(g => g.Operator).FirstOrDefault(o => !o.IsNone);
            string near = by.IsNone || !world.Characters.TryResolveNext(by, out int slot) || world.Characters.Cold(slot) is not { } cold ? "no gunner"
                : Near(Nearest(world, air, cold.Faction, v.Position));
            string state = v.Destroyed ? "destroyed" : guns.Length == 0 ? "has no guns" : dark > 0 && worked == 0 ? "holds fire: no electricity for its guns"
                : worked == 0 ? "holds fire: nobody works its guns" : aiming == 0 ? "holds fire: the game's target choice gives its guns nobody"
                : bears == 0 ? "holds fire: it has a target its guns cannot turn to or reach" : "its guns bear on a target";
            Say(who, state, $"{guns.Length} guns, {worked} worked, {dark} without power, {aiming} aiming, {bears} on target, {shots} shots so far; {near}");
        }
    }

    static string Near((float Foot, float Seated, float Giant) n) => Near(n.Foot, n.Seated, n.Giant);
#endif
}
