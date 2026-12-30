// Stobe's Foundry by PZA: Wasteland Raillines — terrain-hugging railways, articulated armored trains,
// walkable CarrierFloor flatbed decks, IED/RPG track sabotage, and boiler-blast derailments.
// Author: PZA. Licence: GPLv3 or later.
// Simulation side (serial SlowWorld tick, deterministic, hashed, saved). Renders in AirFrame from snapshots.
using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Carriers;

namespace PZA.AirCombat.Meitou;

/// <summary>Console / Dock command for Raillines: demo_loop, add_node, spawn_train, reverse, stop, start, board, repair, clear.</summary>
public sealed record RailCommand(string Ask, Vector3 At = default, CharacterId Target = default, float Radius = PlaceRule.LoopRadius) : SimCommand
{
    /// <summary>0.32.0: a loop's facing; which end of the track add_node builds on (None: the nearer one).</summary>
    public float Yaw { get; init; }
    public RailEnd End { get; init; }
}

/// <summary>One track segment of about 40 u (4 m) for AirFrame rendering (InTunnel + Portal: 1=entry, 2=exit). 0.32.0: its ends and the way the line runs at
/// each, so that it is drawn from joint to joint along the curve.</summary>
public readonly record struct RailSegView(int Id, Vector3 Pos, float Yaw, float Pitch, bool Broken, bool InTunnel = false, byte Portal = 0)
{
    public Vector3 A { get; init; }
    public Vector3 B { get; init; }
    public Vector3 WayA { get; init; }
    public Vector3 WayB { get; init; }
}

/// <summary>One articulated armored train car (CarIndex 0 = locomotive, 1+ = flatbed gun car) for AirFrame rendering.</summary>
public readonly record struct RailCarView(int Id, int CarIndex, Vector3 Pos, float Yaw, float Pitch, float Roll, bool Moving, bool Derailed, float Hp, float MaxHp);

public sealed class Raillines
{
    public const int MaxNodes = 96;
    public const int MaxSegs = 256;
    public const float SegLen = 40f;            // 4.0 m per rail segment
    public const float CarSpacing = 58f;        // 5.8 m center-to-center car spacing
    public const float CruiseSpeed = 115f;      // ~41 km/h armored train cruise
    public const float TrainMaxHp = 1500f;

    sealed class Seg
    {
        public int Id;
        public Vector3 A, B, Mid, WayA, WayB;
        public float Yaw, Pitch, DistStart, Length;
        public bool Broken;
        public bool InTunnel;
        public byte Portal; // 1 = entry, 2 = exit
    }

    sealed class Train
    {
        public int Id;
        public float S;                 // locomotive arc-length along track
        public float Speed;
        public int Dir = 1;             // +1 forward, -1 reverse
        public bool Running = true;
        public bool Derailed;
        public float Hp = TrainMaxHp;
        public float MaxHp = TrainMaxHp;
        public int CarCount = 3;        // 1 locomotive + 2 armored flatbeds
        public CharacterId Rider = CharacterId.None;
        public Vector3 RiderSeat;
        public float RiderYaw;
        public float RamCooldown;
        public float DerailAge;
        public (Vector3 Pos, float Yaw, float Pitch, float Roll)[] Cars = [];
    }

    readonly List<Vector3> _nodes = [];
    readonly List<Seg> _segs = [];
    bool _loop;
    float _totalLen;
    Train? _train;
    int _nextSegId, _nextTrainId;
    bool _exploding;

    static float GroundAt(World world, float x, float z, float hintY, TerrainExcavation? terrain = null)
    {
        if (terrain?.Natural(world, x, z) is { } natural) return natural;   // as it was before the railway's own cuts
        float gy = world.Walkability.GroundHeight(x, z, float.IsFinite(hintY) ? hintY + 300f : 100000f);
        return float.IsFinite(gy) ? gy : (float.IsFinite(hintY) ? hintY : 0f);
    }

    public bool HasTrack => _segs.Count > 0;
    public bool HasTrain => _train is not null;

    public void Command(World world, RailCommand c, Action<string> note, Action<Vector3, byte> fx, TerrainExcavation? terrain = null)
    {
        switch (c.Ask)
        {
            case "demo_loop":
            case "tunnel_loop":
            {
                bool forceTunnel = c.Ask == "tunnel_loop";
                if (!AirMath.Ok(new Vector3(c.At.X, 0f, c.At.Z))) { note("rail loop: bad coordinates"); return; }
                ClearInternal(world, note, terrain);
                float rx = Math.Clamp(c.Radius, 240f, 1200f);
                foreach (var p in RailPath.Oval(c.At, rx, c.Yaw)) _nodes.Add(p with { Y = GroundAt(world, p.X, p.Z, c.At.Y, terrain) });
                if (forceTunnel)   // level through whatever rises between its two mouths; over open ground it stands as a gallery
                    for (int i = TunnelFrom + 1; i < TunnelTo; i++)
                        _nodes[i] = _nodes[i] with { Y = MathF.Min(_nodes[i].Y, float.Lerp(_nodes[TunnelFrom].Y, _nodes[TunnelTo].Y, (i - TunnelFrom) / (float)(TunnelTo - TunnelFrom))) };
                _loop = true;
                RebuildSegments(world, terrain, forceTunnel);
                SpawnTrainInternal(note, fx);
                Counters.Add(forceTunnel ? "rail.tunnel_loop" : "rail.demo_loop");
                int tCount = _segs.Count(s => s.InTunnel);
                note($"raillines: built {(_totalLen / 10f):0} m loop ({_segs.Count} segs, {tCount} tunnel segs) + 3-car Armored Train!");
                return;
            }
            case "add_node":
            {
                if (!AirMath.Ok(new Vector3(c.At.X, 0f, c.At.Z))) { note("rail add_node: bad coordinates"); return; }
                var p = c.At;
                p.Y = GroundAt(world, p.X, p.Z, p.Y, terrain);
                var (does, end) = RailPath.Click(_nodes, _loop, c.End, p, MaxNodes);
                if (does is RailClick.TooNear or RailClick.Pick) { note("rail add_node: too close to the end of the track"); return; }
                if (does == RailClick.Closed) { note("rail add_node: the track is a closed loop (clear it to lay another)"); return; }
                bool close = does == RailClick.Close;
                if (does == RailClick.Full || RailPath.Line(Joined(p, end, close), close, SegLen).Count - 1 > MaxSegs)
                {
                    note("rail add_node: the track is as long as it gets");
                    return;
                }
                if (close)
                {
                    _loop = true;
                    RebuildSegments(world, terrain);
                    fx(p, 2);
                    Counters.Add("rail.closed");
                    note($"raillines: closed loop ({_segs.Count} segments, {_totalLen / 10f:0} m)!");
                    return;
                }
                if (end == RailEnd.First)
                {
                    _nodes.Insert(0, p);
                    if (_train is { } moved) moved.S += Vector3.Distance(p, _nodes[1]);   // the line's start moved: the train stays where it is (nearly)
                }
                else _nodes.Add(p);
                RebuildSegments(world, terrain);
                fx(p, 2);
                Counters.Add("rail.add_node");
                note($"raillines: node #{_nodes.Count} laid at {AirSystem.V(p)}{(end == RailEnd.First ? " at the first end" : "")} ({_segs.Count} segments)");
                return;
            }
            case "spawn_train":
            {
                if (_segs.Count < 3) { note("rail spawn_train: lay at least 2 nodes (or click Armored Train Loop) first"); return; }
                SpawnTrainInternal(note, fx);
                return;
            }
            case "reverse":
            {
                if (_train is null || _train.Derailed) { note("rail reverse: no active train"); return; }
                _train.Dir = -_train.Dir;
                _train.Running = true;
                note($"raillines: train #{_train.Id} reversed");
                return;
            }
            case "stop":
            {
                if (_train is not null) _train.Running = false;
                note("raillines: train braking to a halt");
                return;
            }
            case "start":
            {
                if (_train is not null && !_train.Derailed) _train.Running = true;
                note("raillines: train throttling up");
                return;
            }
            case "board":
            {
                if (_train is null || _train.Derailed || _train.Cars.Length < 2) { note("rail board: no active train"); return; }
                if (!_train.Rider.IsNone)
                {
                    Dismount(world, _train, note, eject: false);
                    return;
                }
                var who = c.Target.IsNone ? FirstPlayer(world) : c.Target;
                if (who.IsNone || !world.Characters.TryResolveNext(who, out int slot)
                    || world.Characters.Cold(slot) is not { Medical: { Dead: false, Incapacitated: false } } cold)
                {
                    note("rail board: no valid character selected");
                    return;
                }
                _train.Rider = who;
                global::Meitou.Simulation.Ai.TaskStart.Stand(world.Characters, slot);
                cold.ModHold = new CharacterHold(CarrierId.Of("pza.rail", _train.Id * 10 + 1));
                Counters.Add("rail.boarded");
                note($"raillines: c:{who.Slot}.{who.Generation} boarded Armored Train #{_train.Id} flatbed!");
                return;
            }
            case "repair":
            {
                int fixedCount = 0;
                foreach (var s in _segs) if (s.Broken) { s.Broken = false; fixedCount++; }
                if (_train is { Derailed: true }) SpawnTrainInternal(note, fx);
                note($"raillines: repaired {fixedCount} broken track segment(s)");
                return;
            }
            case "clear":
            {
                ClearInternal(world, note, terrain);
                note("raillines: cleared all tracks and trains");
                return;
            }
        }
    }

    void ClearInternal(World world, Action<string> note, TerrainExcavation? terrain = null)
    {
        if (_train is not null && !_train.Rider.IsNone) Dismount(world, _train, note, eject: false);
        _nodes.Clear();
        _segs.Clear();
        _loop = false;
        _totalLen = 0f;
        _train = null;
        world.CarrierSpaces.SetFloors(CarrierId.Of("pza.rail", 1).Owner, []);
        terrain?.ClearRailCuts(world);
    }

    void SpawnTrainInternal(Action<string> note, Action<Vector3, byte> fx)
    {
        int id = ++_nextTrainId;
        var t = new Train { Id = id, S = MathF.Min(CarSpacing * 2.5f, _totalLen * 0.5f), Speed = CruiseSpeed * 0.4f, Dir = 1, Running = true, CarCount = 3 };
        t.Cars = new (Vector3, float, float, float)[t.CarCount];
        UpdateCarPoses(t);
        _train = t;
        if (t.Cars.Length > 0) fx(t.Cars[0].Pos, 2);
        Counters.Add("rail.train_spawned");
        note($"raillines: Armored Train #{id} (3 cars, {t.MaxHp:0} HP) rolling on the line!");
    }

    /// <summary>The ready-made tunnel's mouths: from which node of the oval to which.</summary>
    const int TunnelFrom = 3, TunnelTo = 9;

    /// <summary>The nodes with one more at that end (closing: as they are).</summary>
    List<Vector3> Joined(Vector3 p, RailEnd end, bool close) => close ? _nodes : end == RailEnd.First ? [p, .. _nodes] : [.. _nodes, p];

    public Vector3[] NodeViews() => [.. _nodes];
    public bool Loop => _loop;

    void RebuildSegments(World world, TerrainExcavation? terrain = null, bool forceTunnelSpan = false)
    {
        _segs.Clear();
        _totalLen = 0f;
        if (_nodes.Count < 2) return;

        int spanCount = _loop ? _nodes.Count : _nodes.Count - 1;
        var line = new List<Vector3> { _nodes[0] };
        var spanOf = new List<int>();
        for (int i = 0; i < spanCount; i++)
            foreach (var q in RailPath.Span(_nodes, _loop, i, SegLen).Skip(1)) { line.Add(q); spanOf.Add(i); }
        var ground = line.Select(q => GroundAt(world, q.X, q.Z, q.Y, terrain)).ToArray();
        RailPath.Grade(line, ground, _loop);
        var ways = RailPath.Ways(line, _loop);
        float dist = 0f;
        var cutPairs = new List<(Vector3 A, Vector3 B, bool InTunnel)>();
        for (int i = 0; i + 1 < line.Count && _segs.Count < MaxSegs; i++)
        {
            Vector3 p0 = line[i], p1 = line[i + 1], d = p1 - p0;
            float len = d.Length(), cover = (ground[i] - p0.Y + ground[i + 1] - p1.Y) * 0.5f;
            if (len < 1f) continue;
            bool inTunnel = cover >= 14f || (forceTunnelSpan && spanOf[i] >= TunnelFrom && spanOf[i] < TunnelTo);
            _segs.Add(new Seg
            {
                Id = ++_nextSegId,
                A = p0,
                B = p1,
                WayA = ways[i],
                WayB = ways[i + 1],
                Mid = (p0 + p1) * 0.5f,
                Yaw = MathF.Atan2(d.X, d.Z),
                Pitch = -MathF.Atan2(d.Y, MathF.Max(1f, MathF.Sqrt(d.X * d.X + d.Z * d.Z))),
                DistStart = dist,
                Length = len,
                InTunnel = inTunnel,
            });
            cutPairs.Add((p0, p1, inTunnel));
            dist += len;
        }
        // Tag entry (1) & exit (2) portals on contiguous tunnel runs
        int n = _segs.Count;
        for (int i = 0; i < n; i++)
        {
            if (!_segs[i].InTunnel) continue;
            bool prevIn = i > 0 ? _segs[i - 1].InTunnel : (_loop && n > 1 && _segs[n - 1].InTunnel);
            bool nextIn = i + 1 < n ? _segs[i + 1].InTunnel : (_loop && n > 1 && _segs[0].InTunnel);
            if (!prevIn) _segs[i].Portal = 1;
            else if (!nextIn) _segs[i].Portal = 2;
        }
        _totalLen = dist;
        if (terrain is not null && cutPairs.Count > 0)
            terrain.CarveRailCut(world, cutPairs);
    }

    public static float WrapArc(float s, float total, bool loop)
    {
        if (!float.IsFinite(s) || !float.IsFinite(total) || total <= 1f) return 0f;
        if (loop) return ((s % total) + total) % total;
        return Math.Clamp(s, 0f, total);
    }

    (Vector3 Pos, int SegIdx) Sample(float s)
    {
        if (_segs.Count == 0 || _totalLen <= 1f) return (default, -1);
        float w = WrapArc(s, _totalLen, _loop);
        for (int i = 0; i < _segs.Count; i++)
        {
            var seg = _segs[i];
            if (w <= seg.DistStart + seg.Length || i == _segs.Count - 1)
            {
                float u = Math.Clamp((w - seg.DistStart) / MathF.Max(0.1f, seg.Length), 0f, 1f);
                return (Vector3.Lerp(seg.A, seg.B, u), i);
            }
        }
        return (_segs[^1].B, _segs.Count - 1);
    }

    void UpdateCarPoses(Train t)
    {
        for (int c = 0; c < t.CarCount; c++)
        {
            float cs = t.S - c * CarSpacing * t.Dir;
            var (front, _) = Sample(cs + 18f * t.Dir);
            var (rear, _) = Sample(cs - 18f * t.Dir);
            var mid = (front + rear) * 0.5f;
            var d = front - rear;
            float horiz = MathF.Sqrt(d.X * d.X + d.Z * d.Z);
            float yaw = horiz > 0.1f ? MathF.Atan2(d.X, d.Z) : 0f;
            float pitch = -MathF.Atan2(d.Y, MathF.Max(1f, horiz));
            t.Cars[c] = (mid, yaw, pitch, 0f);
        }
        if (t.Cars.Length >= 2)
        {
            var deck = t.Cars[1];
            t.RiderSeat = deck.Pos + new Vector3(0f, 11.4f, 0f);
            t.RiderYaw = deck.Yaw;
        }
    }

    /// <summary>Blasts within range break track segments (creating derailment traps!) and damage the Armored Train.</summary>
    public void ApplyBlast(World world, Vector3 at, float radius, float damage, string what, Action<string> note,
        Action<Vector3, byte> fx, Action<Vector3, float, float, string, byte> blast)
    {
        if (_exploding || damage <= 15f || radius <= 0f) return;
        float trackReach = radius + 28f;
        float trackReach2 = trackReach * trackReach;
        foreach (var seg in _segs)
        {
            if (seg.Broken) continue;
            if (Vector3.DistanceSquared(seg.Mid, at) <= trackReach2)
            {
                seg.Broken = true;
                fx(seg.Mid + new Vector3(0f, 6f, 0f), 23);
                Counters.Add("rail.track_blown");
                note($"{what}: BLEW OUT rail track segment #{seg.Id} at {AirSystem.V(seg.Mid)}!");
            }
        }

        if (_train is not { Derailed: false } t) return;
        float bestShare = 0f;
        foreach (var car in t.Cars)
        {
            float d = Vector3.Distance(car.Pos + new Vector3(0f, 12f, 0f), at);
            float share = AirMath.Falloff(d, radius + 28f);
            if (share > bestShare) bestShare = share;
        }
        if (bestShare <= 0f) return;
        float dmg = damage * bestShare;
        t.Hp = MathF.Max(0f, t.Hp - dmg);
        fx(at, 23);
        Counters.Add("rail.train_hit");
        note($"{what}: Armored Train #{t.Id} took {dmg:0} damage (HP {t.Hp:0}/{t.MaxHp:0})");
        if (t.Hp <= 0f)
            Derail(world, t, "destroyed by enemy fire", note, fx, blast);
    }

    void Derail(World world, Train t, string why, Action<string> note, Action<Vector3, byte> fx,
        Action<Vector3, float, float, string, byte> blast)
    {
        if (t.Derailed) return;
        t.Derailed = true;
        t.Running = false;
        t.Speed = 0f;
        t.DerailAge = 0f;
        if (!t.Rider.IsNone) Dismount(world, t, note, eject: true);
        // Jackknife & tilt the derailed cars dramatically!
        for (int i = 0; i < t.Cars.Length; i++)
        {
            var c = t.Cars[i];
            float sign = (i % 2 == 0) ? 1f : -1f;
            t.Cars[i] = (c.Pos + new Vector3(sign * (6f + i * 3f), 0f, 0f), c.Yaw + sign * (0.28f + i * 0.14f), c.Pitch + 0.12f * sign, sign * (0.48f + i * 0.15f));
        }
        Counters.Add("rail.derailed");
        _exploding = true;
        try
        {
            var boom = t.Cars.Length > 0 ? t.Cars[0].Pos + new Vector3(0f, 15f, 0f) : default;
            if (AirMath.Ok(boom))
            {
                blast(boom, 180f, 190f, $"armored train #{t.Id} boiler derailment", 3);
                fx(boom, 3);
            }
        }
        finally { _exploding = false; }
        note($"ARMORED TRAIN #{t.Id} DERAILED ({why})!");
    }

    public void Step(World world, float dt, Action<string> note, Action<Vector3, byte> fx,
        Action<Vector3, float, float, string, byte> blast,
        Action<Vector3, float, float, bool>? stumble = null)
    {
        if (dt <= 0f) return;
        var floors = new List<CarrierFloor>();
        if (_train is { } t)
        {
            if (t.Derailed)
            {
                t.DerailAge += dt;
            }
            else if (_segs.Count >= 2 && _totalLen > 10f)
            {
                // Drop rider if dead/incapacitated
                if (!t.Rider.IsNone && (!world.Characters.TryResolveNext(t.Rider, out int rslot)
                    || world.Characters.Cold(rslot) is not { Medical: { Dead: false, Incapacitated: false } }))
                {
                    Dismount(world, t, note, eject: true);
                }

                float wantSpd = t.Running ? CruiseSpeed : 0f;
                float accel = wantSpd > t.Speed ? 38f : 65f;
                t.Speed = t.Speed < wantSpd ? MathF.Min(wantSpd, t.Speed + accel * dt) : MathF.Max(wantSpd, t.Speed - accel * dt);
                t.S += t.Speed * t.Dir * dt;

                if (_loop)
                {
                    t.S = WrapArc(t.S, _totalLen, true);
                }
                else
                {
                    float margin = CarSpacing * (t.CarCount - 1) + 25f;
                    if (t.Dir > 0 && t.S >= _totalLen - 25f) { t.S = _totalLen - 25f; t.Dir = -1; }
                    else if (t.Dir < 0 && t.S <= margin) { t.S = margin; t.Dir = 1; }
                }

                UpdateCarPoses(t);

                // Check if locomotive hit a blown track segment!
                var (_, segIdx) = Sample(t.S + 16f * t.Dir);
                if (segIdx >= 0 && segIdx < _segs.Count && _segs[segIdx].Broken && t.Speed > 20f)
                {
                    Derail(world, t, $"hit blown track segment #{_segs[segIdx].Id}", note, fx, blast);
                }
                else if (t.Speed > 30f)
                {
                    // Cowcatcher ramming: knock down anyone standing on the rails!
                    t.RamCooldown = MathF.Max(0f, t.RamCooldown - dt);
                    if (t.RamCooldown <= 0f && t.Cars.Length > 0)
                    {
                        t.RamCooldown = 0.20f;
                        var prow = t.Cars[0].Pos + new Vector3(MathF.Sin(t.Cars[0].Yaw), 0f, MathF.Cos(t.Cars[0].Yaw)) * 32f;
                        stumble?.Invoke(prow, 24f, 1.0f, true);
                    }
                }

                // Publish walkable CarrierFloor for each flatbed car + pin boarded rider
                for (int c = 1; c < t.Cars.Length; c++)
                {
                    var car = t.Cars[c];
                    var cid = CarrierId.Of("pza.rail", t.Id * 10 + c);
                    floors.Add(new CarrierFloor(cid, car.Pos + new Vector3(0f, 11.0f, 0f),
                        Quaternion.CreateFromAxisAngle(Vector3.UnitY, car.Yaw), car.Pos.Y + 11.0f,
                        [new FloorArea(new Vector2(-11f, -24f), new Vector2(11f, 24f))]));
                }
                if (!t.Rider.IsNone && world.Characters.TryResolveNext(t.Rider, out int rs2) && world.Characters.Cold(rs2) is { } rc2)
                {
                    var cid = CarrierId.Of("pza.rail", t.Id * 10 + 1);
                    if (rc2.ModHold is null) rc2.ModHold = new CharacterHold(cid);
                    if (rc2.CentreOfMovement is not null) rc2.CentreOfMovement = t.RiderSeat;
                    if (rc2.HoldPoint is not null) rc2.HoldPoint = t.RiderSeat;
                }
            }
        }
        world.CarrierSpaces.SetFloors(CarrierId.Of("pza.rail", 1).Owner, [.. floors]);
    }

    /// <summary>Act: pins any boarded rider smoothly onto the moving armored flatbed deck.</summary>
    public void Write(World world, Partition partition)
    {
        if (_train is not { Derailed: false } t || t.Rider.IsNone) return;
        var table = world.Characters;
        if (!table.TryResolveNext(t.Rider, out int slot) || slot < partition.Start || slot >= partition.End) return;
        ref var m = ref table.Next[slot];
        m.Position = t.RiderSeat;
        m.Velocity = Vector3.Zero;
        m.Yaw = t.RiderYaw;
    }

    void Dismount(World world, Train t, Action<string> note, bool eject)
    {
        var who = t.Rider;
        if (who.IsNone) return;
        t.Rider = CharacterId.None;
        if (world.Characters.TryResolveNext(who, out int slot) && world.Characters.Cold(slot) is { } cold)
        {
            cold.ModHold = null;
            var side = t.RiderSeat + new Vector3(MathF.Cos(t.RiderYaw), 0f, -MathF.Sin(t.RiderYaw)) * 22f;
            side.Y = GroundAt(world, side.X, side.Z, t.RiderSeat.Y);
            if (eject)
            {
                cold.Launch = Vector3.Normalize(side - t.RiderSeat + Vector3.UnitY * 14f) * 95f;
            }
            else
            {
                world.Characters.Next[slot].Position = side;
                world.Characters.Next[slot].Velocity = Vector3.Zero;
                if (cold.CentreOfMovement is not null) cold.CentreOfMovement = side;
                if (cold.HoldPoint is not null) cold.HoldPoint = side;
            }
        }
        note($"raillines: c:{who.Slot}.{who.Generation} {(eject ? "thrown from" : "stepped off")} train #{t.Id}");
    }

    static CharacterId FirstPlayer(World world)
    {
        for (int s = 0; s < world.Characters.HighWater; s++)
        {
            var cid = world.Characters.IdOf(s);
            if (!cid.IsNone && world.Characters.Cold(s)?.Faction == world.Player.Faction) return cid;
        }
        return CharacterId.None;
    }

    public RailSegView[] SegViews() => _segs.Count == 0 ? [] :
        [.. _segs.Select(s => new RailSegView(s.Id, s.Mid, s.Yaw, s.Pitch, s.Broken, s.InTunnel, s.Portal) { A = s.A, B = s.B, WayA = s.WayA, WayB = s.WayB })];

    public RailCarView[] CarViews()
    {
        if (_train is not { } t || t.Cars.Length == 0) return [];
        var arr = new RailCarView[t.Cars.Length];
        bool moving = !t.Derailed && t.Speed > 5f;
        for (int i = 0; i < t.Cars.Length; i++)
        {
            var c = t.Cars[i];
            arr[i] = new RailCarView(t.Id * 10 + i, i, c.Pos, c.Yaw, c.Pitch, c.Roll, moving, t.Derailed, t.Hp, t.MaxHp);
        }
        return arr;
    }

    public void Hash(ref StateHasher h)
    {
        h.Add(_nodes.Count);
        foreach (var q in _nodes) { h.Add(q.X); h.Add(q.Z); }
        h.Add(_loop);
        h.Add(_segs.Count);
        foreach (var s in _segs) { h.Add(s.Id); h.Add(s.Broken); }
        h.Add(_train is not null);
        if (_train is { } t) { h.Add(t.Id); h.Add(t.S); h.Add(t.Speed); h.Add(t.Dir); h.Add(t.Derailed); h.Add(t.Hp); }
    }
}
