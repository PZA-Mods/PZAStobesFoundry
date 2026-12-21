// Stobe's Foundry by PZA: Display-side Auto-Swap Hook for NVIDIA Blast Building Fracturing.
// Author: PZA. Licence: GPLv3 or later.
// Strictly display-side (host frame thread): ZERO World.StateHash or simulation impact.
// When a vanilla or modded building is hit and matched to a local Blast fracture cache kit,
// this hook hides the intact Ogre building visual via Meitou's WorldObjectRenderer.SetCleared /
// RemoveRuntime so the live Voronoi chunk structure seamlessly takes its place in-world.
using System.Reflection;
using Meitou.Data.World;
using Meitou.Modding;

namespace PZA.AirCombat.Meitou;

public readonly record struct SwappedBuildingView(
    string Key,
    string InstanceId,
    BuildingPlacement? Placement,
    bool IsRuntime);

public sealed class BlastSwap
{
    readonly HashSet<string> _hidden = new(StringComparer.Ordinal);
    bool _bound;
    object? _renderer;
    MethodInfo? _setCleared;
    MethodInfo? _removeRuntime;

    static object? GetMember(object? obj, string name)
    {
        if (obj is null) return null;
        const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var t = obj.GetType();
        if (t.GetField(name, any) is { } f) return f.GetValue(obj);
        if (t.GetProperty(name, any) is { } p) return p.GetValue(obj);
        return null;
    }

    void Bind(ModMeshes meshes)
    {
        if (_bound) return;
        _bound = true;
        try
        {
            var meshHost = GetMember(meshes, "_host");
            var gameHost = GetMember(meshHost, "Host");
            var gpu = GetMember(gameHost, "Gpu");
            var objects = GetMember(gpu, "Objects");
            if (objects is null) return;

            var rt = objects.GetType();
            _setCleared = rt.GetMethod("SetCleared", [typeof(BuildingPlacement), typeof(bool)]);
            _removeRuntime = rt.GetMethod("RemoveRuntime", [typeof(string)]);
            _renderer = objects;
            if (_setCleared is not null || _removeRuntime is not null)
                Log.Line("blast-swap: linked to WorldObjectRenderer (SetCleared/RemoveRuntime)");
        }
        catch (Exception e)
        {
            Log.Line($"blast-swap: bind skipped ({e.Message})");
        }
    }

    public void Sync(ModContext context, SwappedBuildingView[] swapped)
    {
        if (swapped.Length == 0) return;
        Bind(context.Meshes);
        if (_renderer is null) return;

        for (int i = 0; i < swapped.Length; i++)
        {
            var s = swapped[i];
            if (string.IsNullOrEmpty(s.Key) || !_hidden.Add(s.Key)) continue;
            try
            {
                if (s.IsRuntime && _removeRuntime is not null)
                {
                    _removeRuntime.Invoke(_renderer, [s.InstanceId]);
                    Counters.Add("fracture.hidden");
                }
                else if (s.Placement is { } pl && _setCleared is not null)
                {
                    _setCleared.Invoke(_renderer, [pl, true]);
                    Counters.Add("fracture.hidden");
                }
            }
            catch (Exception e)
            {
                Log.Line($"blast-swap: hide '{s.Key}' failed ({e.Message})");
            }
        }
    }

    public void Reset() => _hidden.Clear();
}
