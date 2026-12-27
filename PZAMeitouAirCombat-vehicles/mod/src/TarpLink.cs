// Stobe's Foundry by PZA. Author: PZA. Licence: GPLv3 or later.
// 0.28.0 (user 2026-12-24, with a picture: "blast-tarp? asymmetric?" / "LEAF?" / "Yes, build it"): Stobe Mk II's blast tarp, a torn canvas over his left
// shoulder. The cloth is LEAF's (LeafApi version 4, TarpMeshes / TarpStep / TarpPush), found by type name; neither mod references the other. Without LEAF,
// or with an older one, there is no tarp and he keeps his left shoulder plate. Display only. Host thread only (AirFrame).
using System.Numerics;
using System.Reflection;
using Meitou.Modding;

namespace PZA.AirCombat.Meitou;

sealed class TarpLink
{
    const string ApiType = "PZA.LEAF.Meitou.Cloth.LeafApi", Owner = "pza.aircombat";
    const double LookEvery = 5.0;

    delegate string[]? MeshesCall(string owner, string material, int cols, int rows);
    delegate bool StepCall(string owner, string key, int cols, int rows, float width, float length, float weight, Vector3[] pins,
        Vector3[] capA, Vector3[] capB, float[] capR, Vector3 fall, Matrix4x4[] into);
    delegate void PushCall(string owner, Vector3 at, float reach, float speed);

    MeshesCall? _meshes;
    StepCall? _step;
    PushCall? _push;
    string[]? _files;
    double _lookedAt = double.NegativeInfinity;
    bool _said;
    readonly Matrix4x4[] _into = new Matrix4x4[2 * StobeTarp.Cols * StobeTarp.Rows];
    readonly Vector3[] _pins = new Vector3[StobeTarp.Cols + 1];

    /// <summary>LEAF is there and its meshes are written: a tarp can be drawn.</summary>
    public bool On => _files is not null;

    public void Look(double now)
    {
        if (_files is not null || now - _lookedAt < LookEvery) return;
        _lookedAt = now;
        try
        {
            if (_step is null)
            {
                var t = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(ApiType)).FirstOrDefault(x => x is not null);
                int version = t?.GetField("Version", BindingFlags.Public | BindingFlags.Static)?.GetRawConstantValue() is int v ? v : 0;
                if (t is null || version < 4) { Say(t is null ? "LEAF is not there" : $"this LEAF's door is version {version}, a tarp needs 4"); return; }
                T Door<T>(string name) where T : Delegate => (T)Delegate.CreateDelegate(typeof(T), t.GetMethod(name, BindingFlags.Public | BindingFlags.Static)!);
                (_meshes, _push) = (Door<MeshesCall>("TarpMeshes"), Door<PushCall>("TarpPush"));
                _step = Door<StepCall>("TarpStep");
            }
            _files = _meshes!(Owner, StobeTarp.Material, StobeTarp.Cols, StobeTarp.Rows);
            if (_files is { Length: 2 * StobeTarp.Cols * StobeTarp.Rows }) Log.Line($"tarp: LEAF hangs it ({_files.Length} pieces)");
            else _files = null;   // LEAF switched off: asked again later
        }
        catch (Exception e) { Say($"LEAF's door did not open ({e.GetType().Name}: {e.Message})"); _step = null; }
    }

    void Say(string why)
    {
        if (_said) return;
        _said = true;
        Log.Line($"tarp: none ({why}); Stobe Mk II keeps his left shoulder plate");
    }

    /// <summary>One Stobe's tarp this frame, or false (then he wears the plate).</summary>
    public bool Draw(ModMeshes meshes, in BehemothView b, (string Mesh, Vector3 Pos, Quaternion Rot, PartBox Box)[] parts, bool swordOnBack)
    {
        if (_files is null || _step is null || parts.Length < 15) return false;
        StobeTarp.Pins(parts[1].Pos, parts[1].Rot, b.Scale, _pins);
        var bars = StobeTarp.Bars(parts, b.Scale, b.Lost, swordOnBack);
        var a = new Vector3[bars.Count]; var c = new Vector3[bars.Count]; var r = new float[bars.Count];
        for (int i = 0; i < bars.Count; i++) (a[i], c[i], r[i]) = bars[i];
        if (!_step(Owner, "stobe" + b.Id, StobeTarp.Cols, StobeTarp.Rows, StobeTarp.Width * b.Scale, StobeTarp.Length * b.Scale, StobeTarp.Weight, _pins, a, c, r,
                Vector3.Transform(new Vector3(0.95f, 0.30f, 0f), parts[1].Rot), _into)) return false;
        var list = new List<ModMesh>(_into.Length);
        for (int i = 0; i < _into.Length; i++) list.Add(new ModMesh(_files[i], _into[i]));
        meshes.Draw($"behemothtarp{b.Id}", list);
        Counters.Add("draw.tarp");
        return true;
    }

    /// <summary>A blast's wave throws every tarp near it.</summary>
    public void Blast(byte kind, Vector3 at)
    {
        if (_push is null || _files is null || StobeTarp.Wave(kind) is not { } w) return;
        _push(Owner, at, w.Reach, w.Speed);
        Counters.Add("tarp.blast");
    }
}
