// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// 0.11.0, proof of concept (user 2026-12-11: "we need to obviously build the working code first as proof of concept and then yeah, we PR engine
// hooks to make our stuff work"): blasts bring down TOWN buildings too. Meitou has no health on a town building and no public way to ruin one
// (research: docs/meitou-building-destruction-proposal-2026-12-11.md), so this keeps a health per town building in the mod's save and, at zero,
// calls the engine's own private FixtureRegistry.SetRuin (found by name and shape; what town overrides use). Everything after that is the
// engine's: the building is emptied as a ruin is, its destroyed meshes drawn, its paths, sight and lamps follow, and the save keeps it with the
// original's own key. Once Meitou has a public building damage call, this file goes and that call takes its place.
// Off unless the player turns on "Town buildings too (experimental)": a ruin made this way stays in the save. Left alone: buildings the player
// owns, shops and bars (a ruin would orphan their stock), buildings with no ruin in the game's data (ResidentRuins.CanBeDestroyed), ruins.
// Simulation side, serial phases (AirSystem.SlowWorld): hashed, saved; the creak and the fall are Buildings' (fx 10, 11).
using System.Numerics;
using System.Reflection;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace PZA.AirCombat.Meitou;

public sealed class TownRuins
{
    /// <summary>A town building stands farther out from its middle than a hut (u).</summary>
    public const float Reach = 120f;
    /// <summary>A town building takes this share of what a player's site takes (stone and brick, not a half-built shack).</summary>
    public const float Toughness = 0.5f;
    /// <summary>Falls in one tick at most, and town buildings with damage kept at most (the oldest healed first past it).</summary>
    public const int MaxFallsPerTick = 2, MaxDamaged = 512;

    /// <summary>The setting "Town buildings too (experimental)", by command (the simulation stays deterministic).</summary>
    public bool On { get; set; }

    /// <summary>0.17.13: the setting "Missile aftermath: ruins" (on by default): a ballistic missile's burst flattens the town around it, with
    /// MissileReach times its radius and MissileHard times its damage, even with "Town buildings too" off.</summary>
    public bool MissileRuins { get; set; } = true;
    public const float MissileReach = 2f, MissileHard = 1.5f;

    readonly SortedDictionary<string, float> _health = new(StringComparer.Ordinal);
    /// <summary>0.14.1 (user 2026-12-12: the gate was "seemingly doing nothing" at 44%): the town buildings the guns have hurt, where they stand and
    /// their condition as last read (the engine's, or _health without the public hook), for the frame's smoke (TownHurt). Saved; a building
    /// repaired to full or fallen leaves the list (Step reads the conditions every RereadTicks).</summary>
    readonly SortedDictionary<string, (Vector3 At, float Condition)> _hurt = new(StringComparer.Ordinal);
    const int RereadTicks = 30;
    readonly record struct Falling(string Key, int Site, long Due, Vector3 At);
    readonly List<Falling> _falling = [];
    MethodInfo? _setRuin, _isPlayers;
    // 0.12.1: Meitou's public building damage hook, preferred when the engine has it: the engine keeps the condition and does the ruin
    MethodInfo? _canRuin, _setRuined, _damageBuilding, _condition;
    bool _tried, _broken;

    public bool Linked(World world)
    {
        if (_tried) return (_setRuin is not null || Public) && !_broken;
        _tried = true;
        var t = world.Fixtures.GetType();
        const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        _setRuin = t.GetMethod("SetRuin", any, [typeof(World), typeof(PopulationData), typeof(int), typeof(TownBuilding), typeof(bool)]);
        _isPlayers = t.GetMethod("IsPlayers", any, [typeof(PopulationData), typeof(int), typeof(TownBuilding), typeof(int)]);
        const BindingFlags pub = BindingFlags.Instance | BindingFlags.Public;
        _canRuin = t.GetMethod("CanRuin", pub, [typeof(World), typeof(string)]);
        _setRuined = t.GetMethod("SetRuined", pub, [typeof(World), typeof(string), typeof(bool)]);
        _damageBuilding = t.GetMethod("DamageBuilding", pub, [typeof(World), typeof(string), typeof(float), typeof(int)]);
        _condition = t.GetMethod("Condition", pub, [typeof(string)]);
        if (Public) Log.Line("town ruins: Meitou's public building damage hook found (CanRuin / DamageBuilding / SetRuined): the engine keeps the condition");
        if (!Public) Log.Line(_setRuin is null
            ? "town ruins: this Meitou has no FixtureRegistry.SetRuin of the expected shape: town buildings stay standing"
            : $"town ruins: linked to the engine's ruin call{(_isPlayers is null ? " (no ownership check found: every town building counts as not the player's)" : "")}");
        return _setRuin is not null || Public;
    }

    /// <summary>0.17.12 (admin "air reset --yes"): forget the damage Foundry keeps (its own health per building and the hurt list); the
    /// engine's own conditions and ruins stay. How many buildings it knew.</summary>
    public int ClearDamage()
    {
        int n = Math.Max(_health.Count, _hurt.Count);
        _health.Clear();
        _hurt.Clear();
        _falling.Clear();
        return n;
    }

    /// <summary>0.14.2: something in here threw (AirSystem's guard caught it): town damage is off for this world, the guns go on.</summary>
    public void Fault(Exception e)
    {
        if (_broken) return;
        _broken = true;
        Counters.Add("town.fault");
        Log.Exception("town damage (off for this world; the guns go on)", e);
    }

    bool Public => _canRuin is not null && _setRuined is not null && _damageBuilding is not null && _condition is not null;

    static PopulationData? Data(World world) => world.SystemOf<global::Meitou.Simulation.Aggro.AggroSystem>()?.Towns;

    /// <summary>A blast (as Buildings.Blast): town buildings in reach lose health; one at zero creaks (fx 10) and falls later (fx 11).</summary>
    public void Blast(World world, Vector3 at, float radius, float damage, byte fx, string what, Action<string> note, Action<Vector3, byte> show,
        Action<bool, string, string[]>? say = null, bool force = false)
    {
        int said = 0;
        float scale = BuildingDamage.Scale(fx) * Toughness;
        if (!(On || force) || _broken || !(scale > 0) || !AirMath.Ok(at) || !Linked(world) || Data(world) is not { } data) return;
        int player = world.Player.Faction;
        // 0.16.1: a blast with a roof over it is inside the nearest building (BuildingDamage.Confined)
        bool covered = Walls.Hit(world, at + new Vector3(0, 2f, 0), new Vector3(0, BuildingDamage.RoofReach, 0)) >= 0f;
        string? inside = null;
        if (covered)
        {
            float best = BuildingDamage.InsideReach;
            foreach (var site in data.Sites)
            {
                if (Vector3.Distance(site.Position, at) > 20000f) continue;
                foreach (var b in site.Buildings)
                {
                    float d0 = Vector3.Distance(at, b.Position);
                    if (d0 < best && !world.Fixtures.IsDestroyed(b)) (best, inside) = (d0, b.Key);
                }
            }
        }
        foreach (var site in data.Sites)
        {
            if (Vector3.Distance(site.Position, at) > 20000f) continue;   // a town's buildings lie within 2 km of its middle
            foreach (var b in site.Buildings)
            {
                float d = Vector3.Distance(at, b.Position);
                if (d > radius + Reach) continue;
                bool confined = b.Key == inside;
                // a shop or bar is left standing by open-air blasts; a charge set off inside one may bring it down (if Meitou lets it fall)
                if ((!confined && (b.IsShop || b.IsBar)) || world.Fixtures.IsDestroyed(b) || _falling.Any(f => f.Key == b.Key)) continue;
                if (Public)
                {
                    if (_canRuin!.Invoke(world.Fixtures, [world, b.Key]) is not true) { Counters.Add("town.cannot_fall"); continue; }
                }
                else
                {
                    if (data.Db.Find(b.BuildingId) is not { } record || !ResidentRuins.CanBeDestroyed(data.Db, record)) { Counters.Add("town.cannot_fall"); continue; }
                    if (_isPlayers?.Invoke(world.Fixtures, [data, site.Index, b, player]) is true) continue;
                }
                float loss = confined ? BuildingDamage.ConfinedLoss(radius, damage, scale)
                    : BuildingDamage.Loss(MathF.Max(0f, d - (Reach - BuildingDamage.Reach)), radius, damage, scale);
                if (confined) Counters.Add("town.inside");
                if (loss <= 0) continue;
                float before = Public ? (float)_condition!.Invoke(world.Fixtures, [b.Key])! : _health.GetValueOrDefault(b.Key, 1f);
                float now = MathF.Max(0f, before - loss);
                if (Public)
                {
                    // the engine keeps the condition; a crumb stays until the creak is over, then SetRuined brings it down
                    float take = MathF.Min(loss, MathF.Max(0f, before - 0.001f));
                    if (take > 0) _damageBuilding!.Invoke(world.Fixtures, [world, b.Key, take, -1]);
                }
                else _health[b.Key] = now;
                Counters.Add("town.hit");
                note($"{what}: town building {b.Key} ({b.Name}) {d / 10:0.0} m from the blast{(confined ? ", inside building" : "")}, {loss * 100:0}% off: {before * 100:0}% -> {now * 100:0}%");
                // 0.14.1: the hit shows: a puff of dust and grit on the building (fx 15), its damage kept for the frame's smoke, and a line for the
                // player with what it lost (at most two a blast, the first hit)
                _hurt[b.Key] = (b.Position, now);
                show(b.Position + new Vector3(0, HurtHeight, 0), 15);
                if (say is not null && said++ < 2)
                    say(false, "{1}: {2}% off, {3}% left", [b.Name, MathF.Max(1f, MathF.Round(loss * 100)).ToString("0"), MathF.Round(now * 100).ToString("0")]);
                if (now > 0) continue;
                long due = world.Tick + Math.Max(1, (long)MathF.Round(BuildingDamage.WarnSeconds(BuildingDamage.Share(d, radius + Reach)) / world.TickSeconds));
                _falling.Add(new Falling(b.Key, site.Index, due, b.Position));
                show(b.Position, 10);
                Counters.Add("town.creak");
                note($"town building {b.Key} ({b.Name}) creaks: it falls in {(due - world.Tick) * world.TickSeconds:0.0} s");
            }
        }
        while (_health.Count > MaxDamaged) _health.Remove(_health.Keys.First());
        while (_hurt.Count > MaxDamaged) _hurt.Remove(_hurt.Keys.First());
    }

    /// <summary>How high over a town building's middle its hit puff and smoke sit (u).</summary>
    public const float HurtHeight = 35f;

    /// <summary>The hurt buildings for the frame: where, the condition (0 to 1), the building's key (a stable name for its effects).</summary>
    public (string Key, Vector3 At, float Condition)[] Hurt() => [.. _hurt.Select(kv => (kv.Key, kv.Value.At, kv.Value.Condition))];

    /// <summary>Every RereadTicks: each one's condition read again; repaired to full, fallen, or gone from the town: it leaves.</summary>
    void Reread(World world)
    {
        if (_hurt.Count == 0 || world.Tick % RereadTicks != 0) return;
        // 0.14.2: plan while walking, change the list after (0.14.1 wrote into it mid-walk and the throw stopped the whole air system)
        var (updates, gone) = HurtList.Plan(_hurt, s => s.Condition, Read, key => _falling.Any(f => f.Key == key));
        int left = HurtList.Apply(_hurt, updates, gone, (s, c) => (s.At, c));
        if (left > 0) Counters.Add("town.hurt_healed", left);

        float Read(string key)
        {
            try { return Public ? (float)_condition!.Invoke(world.Fixtures, [key])! : _health.GetValueOrDefault(key, 1f); }
            catch (Exception e)
            {
                Log.Exception("town damage", e);
                return 1f;
            }
        }
    }

    /// <summary>One tick: the town buildings whose creak is over fall into their ruins (at most MaxFallsPerTick).</summary>
    public void Step(World world, Action<string> note, Action<Vector3, byte> show)
    {
        if (!_broken && Linked(world)) Reread(world);
        if (_falling.Count == 0 || _broken || !Linked(world) || Data(world) is not { } data) return;
        int fell = 0;
        for (int i = 0; i < _falling.Count && fell < MaxFallsPerTick;)
        {
            var f = _falling[i];
            if (f.Due > world.Tick) { i++; continue; }
            _falling.RemoveAt(i);
            if (f.Site < 0 || f.Site >= data.Sites.Count || data.Sites[f.Site].Buildings.FirstOrDefault(b => b.Key == f.Key) is not { } b || world.Fixtures.IsDestroyed(b))
            {
                Counters.Add("town.fall_gone");
                continue;
            }
            try
            {
                if (Public) _setRuined!.Invoke(world.Fixtures, [world, f.Key, true]);
                else _setRuin!.Invoke(world.Fixtures, [world, data, f.Site, b, true]);
                int cleared = ClearTownAttachments(world, data, f.Site, b);
                int dropped = Buildings.DropElevatedItems(world, b.Position, 105f);
                if (cleared > 0) Counters.Add("town.children_cleared", cleared);
                if (dropped > 0) Counters.Add("town.items_dropped", dropped);
            }
            catch (Exception e)
            {
                _broken = true;
                Counters.Add("town.broken");
                Log.Exception("town ruins (off for this session)", e);
                return;
            }
            _health.Remove(f.Key);
            _hurt.Remove(f.Key);
            show(f.At, 11);
            fell++;
            Counters.Add("town.fell");
            note($"town building {f.Key} ({b.Name}) fell into ruin");
        }
    }

    /// <summary>
    /// Cleans up rooftop/wall turrets and player-placed furniture/turrets attached to a collapsed town building
    /// so nothing stays floating in mid-air above the ruin.
    /// </summary>
    int ClearTownAttachments(World world, PopulationData data, int siteIdx, TownBuilding parent)
    {
        int cleared = 0;
        // 1. Cascade ruin to town-level turrets mounted on (or perched atop) this building
        var site = data.Sites[siteIdx];
        foreach (var child in site.Buildings)
        {
            if (child.Key == parent.Key || world.Fixtures.IsDestroyed(child)) continue;
            bool mounted = child.Turret is { } tp && string.Equals(tp.MountedOn, parent.Key, StringComparison.Ordinal);
            float tdx = child.Position.X - parent.Position.X;
            float tdz = child.Position.Z - parent.Position.Z;
            bool rooftopTurret = !mounted && child.Turret is not null
                && tdx * tdx + tdz * tdz <= 115f * 115f
                && child.Position.Y > parent.Position.Y + 12f;
            if (!mounted && !rooftopTurret) continue;
            try
            {
                if (Public)
                {
                    if (_canRuin!.Invoke(world.Fixtures, [world, child.Key]) is true)
                    {
                        _setRuined!.Invoke(world.Fixtures, [world, child.Key, true]);
                        cleared++;
                    }
                }
                else if (data.Db.Find(child.BuildingId) is { } rec && ResidentRuins.CanBeDestroyed(data.Db, rec))
                {
                    _setRuin!.Invoke(world.Fixtures, [world, data, siteIdx, child, true]);
                    cleared++;
                }
            }
            catch { /* non-fatal: continue cleaning other attachments */ }
        }

        // 2. Remove player-built turrets/furniture parented to or mounted on this town building
        var toRemove = new List<global::Meitou.Simulation.Construction.BuildSite>();
        foreach (var bs in world.Buildings.All)
        {
            if (string.Equals(bs.Parent, parent.Key, StringComparison.Ordinal)
                || string.Equals(bs.MountedOn, parent.Key, StringComparison.Ordinal))
            {
                toRemove.Add(bs);
            }
        }
        if (toRemove.Count > 0)
        {
            foreach (var bs in toRemove) world.Buildings.Remove(bs);
            world.Buildings.Changed();
            cleared += toRemove.Count;
        }
        return cleared;
    }

    public void Hash(ref StateHasher h)
    {
        h.Add(On);
        h.Add(MissileRuins);
        h.Add(_health.Count);
        foreach (var (k, v) in _health) { h.Add(k.Length); foreach (char c in k) h.Add(c); h.Add(v); }
        h.Add(_falling.Count);
        foreach (var f in _falling) { h.Add(f.Key.Length); foreach (char c in f.Key) h.Add(c); h.Add(f.Site); h.Add(f.Due); }
        h.Add(_hurt.Count);
        foreach (var (k, s) in _hurt) { h.Add(k.Length); foreach (char c in k) h.Add(c); h.Add(s.At); h.Add(s.Condition); }
    }

    /// <summary>The save: version 2, the switch, the damaged buildings' health, the falls still to come, then (0.14.1) the hurt buildings.</summary>
    public void Write(BinaryWriter w)
    {
        w.Write(2);
        w.Write(On);
        w.Write(_health.Count);
        foreach (var (k, v) in _health) { w.Write(k); w.Write(v); }
        w.Write(_falling.Count);
        foreach (var f in _falling) { w.Write(f.Key); w.Write(f.Site); w.Write(f.Due); w.Write(f.At.X); w.Write(f.At.Y); w.Write(f.At.Z); }
        w.Write(_hurt.Count);
        foreach (var (k, s) in _hurt) { w.Write(k); w.Write(s.At.X); w.Write(s.At.Y); w.Write(s.At.Z); w.Write(s.Condition); }
    }

    public string? Read(BinaryReader r)
    {
        _health.Clear();
        _falling.Clear();
        _hurt.Clear();
        try
        {
            if (r.BaseStream.CanSeek && r.BaseStream.Position >= r.BaseStream.Length) return null;
            int version = r.ReadInt32();
            if (version is not (1 or 2)) return "unknown version";
            On = r.ReadBoolean();
            int n = r.ReadInt32();
            if (n < 0 || n > MaxDamaged) return $"bad count {n}";
            for (int i = 0; i < n; i++)
            {
                string k = r.ReadString();
                float v = r.ReadSingle();
                if (k.Length is > 0 and <= 256 && float.IsFinite(v) && v is >= 0 and <= 1) _health[k] = v;
            }
            int m = r.ReadInt32();
            if (m < 0 || m > 64) return $"bad fall count {m}";
            for (int i = 0; i < m; i++)
            {
                string k = r.ReadString();
                int site = r.ReadInt32();
                long due = r.ReadInt64();
                var at = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                if (k.Length is > 0 and <= 256 && AirMath.Ok(at)) _falling.Add(new Falling(k, site, due, at));
            }
            if (version < 2) return null;
            int s = r.ReadInt32();
            if (s < 0 || s > MaxDamaged) return $"bad damage count {s}";
            for (int i = 0; i < s; i++)
            {
                string k = r.ReadString();
                var at = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                float c = r.ReadSingle();
                if (k.Length is > 0 and <= 256 && AirMath.Ok(at) && float.IsFinite(c) && c is >= 0 and < 1) _hurt[k] = (at, c);
            }
            return null;
        }
        catch (EndOfStreamException)
        {
            return "cut short";
        }
    }
}
