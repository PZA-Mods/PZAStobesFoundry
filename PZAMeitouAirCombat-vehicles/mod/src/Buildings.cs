// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// 0.10.0, Levolution slice 1 (user 2026-12-11: "start the player-built wall collapse as this ties into our catapults and other destructive Stobe's
// Foundry things"; plan handoff docs/levolution-feasibility-2026-12-11.md sections 4 and 5): blasts bring down player-built buildings.
// A blast takes build progress off every player-built (or nest) site in its reach (BuildingDamage.Loss, a wall piece's line as the game's wall
// bashing takes it: CombatSystem.StrikeWall). One brought to nothing does not fall at once: it creaks for 1 to 3 s (fx 10), then it falls into the
// game's own ruin (Destroyed, as the bashers' last blow sets it; the game draws its destroyed mesh, moves its collision and paths, saves it, and
// its builders can rebuild it) inside a cloud of dust (fx 11). Town buildings are left alone (that needs Meitou's ruin call public).
// Simulation side, serial phases (AirSystem.SlowWorld): hashed, saved (the falls still to come; the damage itself is the game's saved progress),
// no clock, no Random. At most MaxFallsPerTick falls a tick and one Buildings.Changed() for them all: each fall rebuilds the paths it reaches.
using System.Numerics;
using Meitou.Simulation;

namespace PZA.AirCombat.Meitou;

public sealed class Buildings
{
    /// <summary>Falls carried out in one tick at most (the rest wait for the next), and falls waiting at most.</summary>
    public const int MaxFallsPerTick = 4, MaxFalling = 64;
    /// <summary>A building at or under this progress is brought down (a crumb of progress is kept while it creaks, so it stands till then).</summary>
    const float Standing = 0.001f;

    /// <summary>Blasts damage buildings (the setting "Blasts bring down buildings", by command, so the simulation stays deterministic).</summary>
    public bool On { get; set; } = true;

    readonly record struct Falling(string Id, long Due, Vector3 At);
    readonly List<Falling> _falling = [];

    public int Waiting => _falling.Count;

    /// <summary>A blast of <paramref name="damage"/> and <paramref name="radius"/> (u) with effect kind <paramref name="fx"/> at <paramref name="at"/>.</summary>
    public void Blast(World world, Vector3 at, float radius, float damage, byte fx, string what, Action<string> note, Action<Vector3, byte> show)
    {
        float scale = BuildingDamage.Scale(fx);
        if (!On || !(scale > 0) || !AirMath.Ok(at)) return;
        var all = world.Buildings;
        bool changed = false;
        // 0.16.1: a blast with a roof over it is inside the nearest building (BuildingDamage.Confined)
        string? inside = null;
        if (Walls.Hit(world, at + new Vector3(0, 2f, 0), new Vector3(0, BuildingDamage.RoofReach, 0)) >= 0f)
        {
            float best = BuildingDamage.InsideReach;
            foreach (var s0 in all.All)
            {
                if (s0.LevelPlacement is not null || s0.Destroyed || s0.Parent is not null || s0.MountedOn is not null || s0.Carried is not null) continue;
                float d0 = Vector3.Distance(at, s0.Position);
                if (d0 < best) (best, inside) = (d0, s0.Id);
            }
        }
        foreach (var site in all.All)
        {
            // player-built and nest sites only: a town's own buildings (LevelPlacement) need Meitou's ruin call; furniture inside a building,
            // a piece mounted on another, one carried on a vehicle's deck and a ruin already are left alone
            if (site.LevelPlacement is not null || site.Destroyed || site.Parent is not null || site.MountedOn is not null || site.Carried is not null) continue;
            float d = Vector3.Distance(at, site.Position);
            bool confined = site.Id == inside;
            float loss = confined ? BuildingDamage.ConfinedLoss(radius, damage, scale) : BuildingDamage.Loss(d, radius, damage, scale);
            if (confined) Counters.Add("buildings.inside");
            if (loss <= 0) continue;
            var line = site.WallParent is { } parent && all.Find(parent) is { } p ? p : site;
            if (line.Destroyed || _falling.Any(f => f.Id == line.Id)) continue;
            float before = line.Progress;
            line.Progress = Math.Max(Standing, before - loss);
            changed = true;
            Counters.Add("buildings.hit");
            note($"{what}: building {line.Id} ({line.Record}) {d / 10:0.0} m from the blast{(confined ? ", inside building" : "")}, {loss * 100:0}% off: {before * 100:0}% -> {line.Progress * 100:0}%");
            if (line.Progress > Standing || _falling.Count >= MaxFalling) continue;
            float share = BuildingDamage.Share(d, radius);
            long due = world.Tick + Math.Max(1, (long)MathF.Round(BuildingDamage.WarnSeconds(share) / world.TickSeconds));
            _falling.Add(new Falling(line.Id, due, line.Position));
            show(line.Position, 10);
            Counters.Add("buildings.creak");
            note($"building {line.Id} ({line.Record}) creaks: it falls in {(due - world.Tick) * world.TickSeconds:0.0} s");
        }
        if (changed) all.Changed();
    }

    /// <summary>One tick: the falls whose time has come (at most MaxFallsPerTick), then one Changed() for them all.</summary>
    public void Step(World world, Action<string> note, Action<Vector3, byte> show)
    {
        if (_falling.Count == 0) return;
        var all = world.Buildings;
        int fell = 0;
        for (int i = 0; i < _falling.Count && fell < MaxFallsPerTick;)
        {
            var f = _falling[i];
            if (f.Due > world.Tick) { i++; continue; }
            _falling.RemoveAt(i);
            if (all.Find(f.Id) is not { Destroyed: false } site)
            {
                Counters.Add("buildings.fall_gone");
                continue;
            }
            if (site.Progress > Standing * 2)
            {
                // repaired while it creaked: it stands
                Counters.Add("buildings.fall_repaired");
                note($"building {f.Id} was mended before it fell");
                continue;
            }
            site.Progress = 0;
            site.Destroyed = true;
            int cleared = ClearAttachments(world, site);
            int dropped = DropElevatedItems(world, site.Position, 95f);
            show(site.Position, 11);
            fell++;
            Counters.Add("buildings.fell");
            if (cleared > 0) Counters.Add("buildings.children_cleared", cleared);
            if (dropped > 0) Counters.Add("buildings.items_dropped", dropped);
            note($"building {f.Id} ({site.Record}) fell into ruin at {AirSystem.V(site.Position)}{(cleared > 0 ? $" ({cleared} mounted/interior pieces cleared)" : "")}");
        }
        if (fell > 0) all.Changed();
    }

    /// <summary>
    /// Cleans up child BuildSites attached to a collapsed building (rooftop/wall turrets, interior furniture, wall segments)
    /// so nothing stays floating in mid-air above the ruin.
    /// </summary>
    int ClearAttachments(World world, global::Meitou.Simulation.Construction.BuildSite root)
    {
        var all = world.Buildings;
        var collapsedIds = new HashSet<string>(StringComparer.Ordinal) { root.Id };
        var toRemove = new List<global::Meitou.Simulation.Construction.BuildSite>();
        bool expanded;
        do
        {
            expanded = false;
            foreach (var s in all.All)
            {
                if (collapsedIds.Contains(s.Id)) continue;
                if (s.WallParent is { } wp && collapsedIds.Contains(wp))
                {
                    s.Progress = 0;
                    s.Destroyed = true;
                    collapsedIds.Add(s.Id);
                    expanded = true;
                }
                else if ((s.Parent is { } p && collapsedIds.Contains(p))
                      || (s.MountedOn is { } m && collapsedIds.Contains(m)))
                {
                    collapsedIds.Add(s.Id);
                    toRemove.Add(s);
                    expanded = true;
                }
            }
        }
        while (expanded);

        foreach (var child in toRemove)
        {
            all.Remove(child);
            _falling.RemoveAll(x => x.Id == child.Id);
        }
        return toRemove.Count;
    }

    /// <summary>Drops loose ground items sitting on upper floors/rooftops of a collapsed building onto the ground below.</summary>
    internal static int DropElevatedItems(World world, Vector3 center, float radius)
    {
        float r2 = radius * radius;
        List<global::Meitou.Simulation.Items.GroundItemMove>? moves = null;
        var items = world.GroundItems.All;
        for (int i = 0; i < items.Count; i++)
        {
            var g = items[i];
            if (g.Camp is not null) continue;
            float dx = g.Position.X - center.X;
            float dz = g.Position.Z - center.Z;
            if (dx * dx + dz * dz > r2) continue;
            float gy = world.Walkability.GroundHeight(g.Position.X, g.Position.Z, g.Position.Y + 10f);
            if (!float.IsFinite(gy) || g.Position.Y - gy <= 5f) continue;
            moves ??= [];
            moves.Add(new global::Meitou.Simulation.Items.GroundItemMove(g.Id, new Vector3(g.Position.X, gy + 0.4f, g.Position.Z), g.Rotation));
        }
        if (moves is null || moves.Count == 0) return 0;
        return world.GroundItems.Move(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(moves));
    }

    public void Clear() => _falling.Clear();

    public void Hash(ref StateHasher h)
    {
        h.Add(On);
        h.Add(_falling.Count);
        foreach (var f in _falling)
        {
            h.Add(f.Id.Length); foreach (char c in f.Id) h.Add(c);
            h.Add(f.Due); h.Add(f.At);
        }
    }

    /// <summary>The save: version 1, the switch, then the falls still to come (id, due tick, place).</summary>
    public void Write(BinaryWriter w)
    {
        w.Write(1);
        w.Write(On);
        w.Write(_falling.Count);
        foreach (var f in _falling)
        {
            w.Write(f.Id); w.Write(f.Due); w.Write(f.At.X); w.Write(f.At.Y); w.Write(f.At.Z);
        }
    }

    /// <summary>Reads what <see cref="Write"/> wrote; nothing there (an older save) is no falls; bad entries are dropped, never thrown.</summary>
    public string? Read(BinaryReader r)
    {
        _falling.Clear();
        try
        {
            if (r.BaseStream.CanSeek && r.BaseStream.Position >= r.BaseStream.Length) return null;
            int version = r.ReadInt32();
            if (version != 1) return "unknown version";
            On = r.ReadBoolean();
            int n = r.ReadInt32();
            if (n < 0 || n > MaxFalling) return $"bad count {n}";
            for (int i = 0; i < n; i++)
            {
                string id = r.ReadString();
                long due = r.ReadInt64();
                var at = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                if (id.Length == 0 || id.Length > 128 || !AirMath.Ok(at) || _falling.Any(f => f.Id == id)) continue;
                _falling.Add(new Falling(id, due, at));
            }
            return null;
        }
        catch (EndOfStreamException)
        {
            return "cut short";
        }
    }
}
