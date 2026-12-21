// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// 0.9.2 (user 2026-12-11: "we have Euphoria active ragdolls and I'm surprised the character to the left wasn't even stumbled"; "the shockwave
// knockdown needs to be doing the stuff it's not"): the link to PZA's Active Ragdoll. That mod reacts to the game's combat hit feed
// (ActiveRagdollMod.Hits, a HitBridge whose OnCombatHits takes CombatHit records); a blast is no combat hit, so each body that felt one (AirView.Felt)
// is handed to the same door as a hit on the chest, travelling away from the blast, as hard as the wave was (its damage field only sizes the
// ragdoll's push: nothing here hurts anyone; the hurt was done in the simulation). Found by type name; neither mod references the other.
// Without it (or with a version whose door moved) nothing happens: one log line says why. Host thread only (AirFrame.Frame).
using System.Numerics;
using System.Reflection;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;

namespace PZA.AirCombat.Meitou;

sealed class RagdollLink
{
    const string ModType = "PZA.ActiveRagdoll.Meitou.ActiveRagdollMod";
    /// <summary>Real seconds between looks for the mod while it is not found.</summary>
    const double LookEvery = 5.0;
    /// <summary>The ragdoll's push for a wave of strength 1 (its hits' damage scale: 5 to 120 is a light to a heavy blow).</summary>
    const float FullWave = 120f;
    /// <summary>The chest (the medical part the ragdoll maps to its upper spine).</summary>
    const int Chest = 1;

    PropertyInfo? _hits;
    MethodInfo? _feed;
    double _lookedAt = double.NegativeInfinity;
    bool _said, _broken;
    long _last = -1, _run;

    public bool Linked => _feed is not null;

    /// <summary>Hands each new felt blast of <paramref name="view"/> to the ragdoll; a load (numbers going back) starts over.</summary>
    public void Frame(AirView view, double now)
    {
        if (_broken) return;
        long newest = view.Felt.Length > 0 ? view.Felt[^1].Seq : 0;
        bool newRun = view.Run != _run;
        if (_last < 0 || (!newRun && newest < _last))
        {
            _run = view.Run;
            _last = newest;   // the first frame only marks what was felt before
            return;
        }
        if (newRun)
        {
            // 0.12.2: a load makes a new simulation whose numbers start again at 1: everything it has felt is new
            _run = view.Run;
            _last = 0;
        }
        if (view.Felt.Length == 0) return;
        Find(now);
        var hits = new List<CombatHit>();
        foreach (var f in view.Felt)
        {
            if (f.Seq <= _last) continue;
            _last = f.Seq;
            if (_feed is null) { Counters.Add("ragdoll.missing"); continue; }
            var travel = Vector3.Normalize(f.Away + new Vector3(0, f.Down ? 0.5f : 0.15f, 0));
            hits.Add(new CombatHit(view.Tick, CombatHitSource.Projectile, CharacterId.None, f.Id, 0, -1, Chest,
                new HitDamage(0, MathF.Max(6f, FullWave * f.Strength), 0), default, f.Feet, travel, 0f, -1, false, false, true, false));
        }
        if (hits.Count == 0 || _feed is null) return;
        try
        {
            if (_hits!.GetValue(null) is not { } bridge) { Counters.Add("ragdoll.no_bridge"); return; }
            _feed.Invoke(bridge, [hits]);
            Counters.Add("ragdoll.sent", hits.Count);
            Log.Line($"ragdoll: {hits.Count} bodies felt the blast (handed to PZA's Active Ragdoll)");
        }
        catch (Exception e)
        {
            _broken = true;
            Counters.Add("ragdoll.broken");
            Log.Exception("active ragdoll link (off for this session)", e);
        }
    }

    /// <summary>Slice C: display-side directional collapse / falling-debris impulse to PZAMeitouActiveRagdoll (if loaded, zero StateHash impact).</summary>
    public void EmitCollapseImpulse(long tick, WorldSnapshot? snap, Vector3 at, float radius, float strength, bool knockDown, double now)
    {
        if (_broken || snap is null || !AirMath.Ok(at) || !(radius > 0f)) return;
        Find(now);
        if (_feed is null) return;
        var hits = new List<CombatHit>();
        foreach (var ch in snap.Characters)
        {
            var off = (ch.Position + new Vector3(0f, 10f, 0f)) - at;
            float d = off.Length();
            if (d > radius) continue;
            float share = AirMath.Falloff(d, radius);
            if (share <= 0.05f) continue;
            var away = d > 1e-3f ? off / d : Vector3.UnitY;
            var travel = Vector3.Normalize(away + new Vector3(0f, knockDown && share >= 0.4f ? 0.35f : 0.12f, 0f));
            hits.Add(new CombatHit(tick, CombatHitSource.Projectile, CharacterId.None, ch.Id, 0, -1, Chest,
                new HitDamage(0, MathF.Max(8f, FullWave * strength * share), 0), default, ch.Position, travel, 0f, -1, false, false, true, false));
        }
        if (hits.Count == 0) return;
        try
        {
            if (_hits!.GetValue(null) is not { } bridge) return;
            _feed.Invoke(bridge, [hits]);
            Counters.Add("ragdoll.collapse_impulse", hits.Count);
        }
        catch (Exception e)
        {
            _broken = true;
            Counters.Add("ragdoll.broken");
            Log.Exception("active ragdoll collapse impulse (off for this session)", e);
        }
    }

    void Find(double now)
    {
        if (_feed is not null || now - _lookedAt < LookEvery) return;
        _lookedAt = now;
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (a.GetType(ModType) is not { } t) continue;
            var hits = t.GetProperty("Hits", BindingFlags.Public | BindingFlags.Static);
            var feed = hits?.PropertyType.GetMethod("OnCombatHits", [typeof(IReadOnlyList<CombatHit>)]);
            if (hits is null || feed is null)
            {
                if (!_said) Log.Line("ragdoll: PZA's Active Ragdoll found, but not its hit door (ActiveRagdollMod.Hits.OnCombatHits): blasts stay without its reactions");
                _said = true;
                return;
            }
            (_hits, _feed) = (hits, feed);
            Log.Line("ragdoll: PZA's Active Ragdoll found: bodies a blast reaches stagger or are flung by it");
            return;
        }
    }
}
