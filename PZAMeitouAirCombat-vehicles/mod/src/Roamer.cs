// Stobe's Foundry by PZA: the roaming Behemoth (2026-12-28; plan: handoff docs roaming-behemoth-plan-2026-12-27.md). Author: PZA. Licence: GPLv3 or later.
// User 2026-12-28: "yeah build it the behemoth". The small first version: one Titan, single player, off by default (Settings > Mods "Roaming Behemoth").
//   Rest    until his next visit; Look: a town near the player's people and a dry straight way to it, one try a tick;
//   March   3 km on foot, on the map; Siege: people and buildings in turn, aimed by GunnerRules; nobody of the player's near: he waits outside;
//   Leave   hurt (only half healed at the next visit), after his time, or when nothing is left to break: back the way he came, and gone.
// No road finding, no far-away dot, no network: a server never starts him.
using System.Numerics;
using Meitou.Modding;
using Meitou.Simulation;

namespace PZA.AirCombat.Meitou;

public readonly record struct RoamOptions(bool On, GunnerHand Hand, float Days, float Stay)
{
    public static RoamOptions Now(AirSettings s) => new(s.RoamingBehemoth, GunnerRules.Of(s.RoamAim, s.RoamLate, s.RoamRange, s.RoamSpeed, s.RoamSpread),
        (float)Math.Clamp(s.RoamDays, 0.25, 30), (float)Math.Clamp(s.RoamStay, 1, 60) * 60f);
}

public sealed partial class Behemoths
{
    const int RoamTag = 0x4D414F52;   // "ROAM"
    const byte RoamRole = 3;
    RoamPhase _roam;
    int _roamId, _roamTry;
    double _roamNext = double.NaN;    // the world's hours at his next visit
    string _roamTown = "", _roamAsked = "";
    Vector3 _roamTownAt, _roamFrom, _roamBest;
    float _roamShare = 1f, _roamClock, _roamRough;
    bool _roamForced, _roamNear, _roamHold, _roamDead, _roamBroke;
    readonly HashSet<string> _roamNoWay = [];
    GunnerHand _roamHand = GunnerRules.Of(GunnerSkill.Steady, 0, 0, 0, 0);
    readonly GunnerTrack _roamTrack = new();
    CharacterId _roamMark = CharacterId.None;
    bool _roamAir;

    /// <summary>For the tests: a town where there is no town data.</summary>
    internal Func<World, (string Name, Vector3 At)?>? RoamTownFor { get; set; }

    bool Roams(Behemoth b) => _roamId != 0 && b.Id == _roamId;

    public void StepRoam(World world, float dt, RoamOptions o, Action<string> note, Action<Vector3, byte> fx)
    {
        bool on = o.On && world.Settings.Server is null;
        _roamHand = o.Hand;
        if (_roam == RoamPhase.Rest && !on && !_roamForced) { _roamNext = double.NaN; return; }
        var b = _roamId != 0 ? _list.Find(x => x.Id == _roamId) : null;
        _roamClock += dt;
        void To(RoamPhase p) { _roam = p; _roamClock = 0f; note($"roaming behemoth: {p}"); Counters.Add("roam." + p.ToString().ToLowerInvariant()); }
        void Rest(double hours)
        {
            _roamId = 0; _roamForced = false; _roamAsked = ""; _roamHold = _roamNear = _roamDead = _roamBroke = false; _roamMark = CharacterId.None; _roamTrack.Clear();
            _roamNext = world.GameHours + hours;
            To(RoamPhase.Rest);
        }
        void Turn(string why) { world.Post(why); _roamHold = false; if (b is not null) { b.AssaultTown = ""; b.AssaultRole = 0; b.AssaultBuildingKey = ""; } To(RoamPhase.Leave); }

        if (_roam >= RoamPhase.March && b is null)
        {
            bool dead = _roamDead;
            if (dead) { _roamShare = 1f; world.Post("The Behemoth is dead."); Counters.Add("roam.killed"); }
            Rest(o.Days * 24);
            return;
        }
        switch (_roam)
        {
            case RoamPhase.Rest:
                if (double.IsNaN(_roamNext)) { _roamNext = world.GameHours + RoamRules.FirstWait; note($"roaming behemoth: on, first visit in {RoamRules.FirstWait} h"); }
                if (world.GameHours < _roamNext && !_roamForced) return;
                if (RoamPickTown(world) is not { } town)
                {
                    note("roaming behemoth: no town to go to");
                    _roamNoWay.Clear();
                    Rest(1);
                    return;
                }
                (_roamTown, _roamTownAt) = town;
                (_roamTry, _roamRough) = (0, float.MaxValue);
                To(RoamPhase.Look);
                return;
            case RoamPhase.Look:
                if (_roamTry < 2 * RoamRules.Ways)
                {
                    int n = _roamTry++;
                    if (n == RoamRules.Ways && _roamRough < float.MaxValue) { _roamTry = 2 * RoamRules.Ways; return; }   // found one 3 km out
                    var from = RoamRules.Start(_roamTownAt, n);
                    if (NearOtherTown(world, from) || NearestOwn(world, from) < RoamRules.Sight) return;
                    if (RoamRules.Way(from, _roamTownAt, Planes.Water, world.Walkability.TerrainHeight) is not { } rough) return;
                    rough += 0.3f * RoamEven(world, n);   // not the same way every time
                    if (rough < _roamRough) (_roamRough, _roamBest) = (rough, from);
                    return;
                }
                if (_roamRough == float.MaxValue)
                {
                    note($"roaming behemoth: no dry, level way to {_roamTown}");
                    _roamNoWay.Add(_roamTown);
                    _roam = RoamPhase.Rest;   // the next nearest town, next tick
                    _roamNext = world.GameHours;
                    return;
                }
                float yaw = MathF.Atan2(_roamTownAt.X - _roamBest.X, _roamTownAt.Z - _roamBest.Z);
                if (SpawnOne(world, _roamBest, RoamRules.Scale, false, yaw, team: 1, autonomous: true, -2, note, fx) is not { } made) { Rest(1); return; }
                made.Hp = MathF.Max(1f, made.MaxHp * (_roamShare = MathF.Max(RoamRules.Mended, _roamShare)));
                made.Lost = BehemothPace.ArmLost(made.Hp, made.MaxHp);
                (_roamId, _roamFrom) = (made.Id, made.Pos);
                _roamNoWay.Clear();
                float km = Flat(made.Pos, _roamTownAt) / 10000f;
                world.Post($"A Behemoth is walking towards {_roamTown}: {km:0.0} km away, there in about {MathF.Max(1f, RoamMinutes(made)):0} minutes. It is on your map.");
                To(RoamPhase.March);
                return;
        }

        // he is out there
        float dist = Flat(b!.Pos, _roamTownAt);
        _roamShare = b.Hp / MathF.Max(1f, b.MaxHp);
        if (_roam != RoamPhase.Leave)
        {
            if (b.AssaultTown != _roamTown) { b.AssaultTown = _roamTown; b.AssaultRole = RoamRole; }   // also after a load: the save keeps it here
            b.Autonomous = true;
            RoamWatch(world, b);
            if (!on && !_roamForced) Turn("The Behemoth turns away.");
            else if (_roamShare <= RoamRules.TurnBack) Turn("The Behemoth is badly hurt and turns back. It will return, not fully healed.");
            else if (_roamBroke) Turn($"The Behemoth has broken {_roamTown} and walks away.");
            else if (_roam == RoamPhase.Siege && _roamClock > o.Stay) Turn("The Behemoth has had enough and walks away.");
            else if (_roam == RoamPhase.March && _roamClock > RoamRules.LongestMarch) Turn("The Behemoth has lost its way and turns back.");
            if (_roam == RoamPhase.March && !_roamNear && dist < RoamRules.Warn) { _roamNear = true; world.Post($"The Behemoth is 1 km from {_roamTown}."); }
            if (_roam == RoamPhase.March && dist < RoamRules.Gate) To(RoamPhase.Siege);
            if (world.Tick % 30 == 0) _roamHold = _roam == RoamPhase.Siege && NearestOwn(world, _roamTownAt) > RoamRules.Watch;
            return;
        }
        if (!RoamRules.Gone(dist, NearestOwn(world, b.Pos), _roamClock)) return;
        if (!b.Rider.IsNone) Dismount(world, b, note);
        _list.Remove(b);
        world.Post("The Behemoth is gone.");
        Rest(o.Days * 24);
    }

    void RoamCommand(World world, BehemothCommand c, Action<string> note)
    {
        if (world.Settings.Server is not null) { note("roaming behemoth: not on a server yet"); return; }
        if (c.Id == 1)
        {
            if (_roam is RoamPhase.March or RoamPhase.Siege) _roamClock = 1e6f;   // his time is over
            note(_roam is RoamPhase.March or RoamPhase.Siege ? "roaming behemoth: told to leave" : "roaming behemoth: he is not out");
            return;
        }
        if (_roam != RoamPhase.Rest) { note($"roaming behemoth: already {_roam}"); return; }
        (_roamForced, _roamAsked) = (true, c.Town ?? "");
        _roamNoWay.Clear();
        note("roaming behemoth: comes now");
    }

    /// <summary>His orders before any target: leaving or waiting outside.</summary>
    bool RoamOrders(Behemoth b)
    {
        if (!Roams(b) || !(_roam == RoamPhase.Leave || _roamHold)) return false;
        b.HasAiLookAt = false;
        b.HasGoal = _roam == RoamPhase.Leave;
        if (b.HasGoal) b.Goal = _roamFrom + Vector3.Normalize(new Vector3(_roamFrom.X - _roamTownAt.X, 0f, _roamFrom.Z - _roamTownAt.Z)) * 3000f;
        return true;
    }

    /// <summary>On the march with nobody to fight: on to the town.</summary>
    bool RoamMarches(Behemoth b, bool noTown = false)
    {
        if (!Roams(b) || _roam != RoamPhase.March && !noTown || !_roamMark.IsNone) return false;
        (b.Goal, b.HasGoal, b.HasAiLookAt) = (_roamTownAt, true, false);
        return true;
    }

    /// <summary>The one he fights, where he last saw them, and whether they fly; null: he goes for the buildings.</summary>
    Vector3? RoamTarget(World world, out bool air)
    {
        air = _roamAir;
        return _roamMark.IsNone || !_roamTrack.Any ? null : _roamTrack.Last;
    }

    bool RoamReady(Behemoth b) => !Roams(b) || _roamMark.IsNone || _roamTrack.Ready(_roamHand);

    /// <summary>Just before a shell leaves: his guess of where it has to go. Everyone but him keeps the aim they have.</summary>
    void RoamLay(Behemoth b, Vector3 muzzle, float speed)
    {
        if (!Roams(b) || _roamMark.IsNone || !_roamTrack.Any || !b.HasFireAim) return;
        var (at, vel) = _roamTrack.Seen(_roamHand);
        int misses = b.ActionFiredCount == 0 ? _roamTrack.Fires(vel) : Math.Max(0, _roamTrack.Misses - 1);
        float N() => GunnerRules.Normal(NextAi01(ref b.AiRng), NextAi01(ref b.AiRng));
        var aim = GunnerRules.Aim(_roamHand, misses, muzzle, at, vel, speed, _roamAir, N(), N(), N(), N());
        if (AirMath.Ok(aim)) b.FireAim = aim;
        Counters.Add("roam.shot");
    }

    /// <summary>Whom he fights: the nearest person he can see, the player's own first; 20 s people, 10 s buildings, but always who stands at his feet.</summary>
    void RoamWatch(World world, Behemoth b)
    {
        var table = world.Characters;
        var eye = b.Pos + new Vector3(0f, b.Altitude + 850f * b.Scale, 0f);
        bool Sees(Vector3 p) => !RoamRules.Hidden(eye, p, world.Walkability.TerrainHeight);
        bool Fit(int s) => table.Next[s].Alive && table.Cold(s) is { Medical: { Dead: false, Incapacitated: false } };
        bool people = world.Tick % 900 < 600;
        if (!_roamMark.IsNone)
        {
            if (!table.TryResolveNext(_roamMark, out int m) || !Fit(m)) Drop();
            else
            {
                var p = table.Next[m].Position;
                _roamTrack.Look(p + new Vector3(0f, 12f, 0f), AirMath.Ok(p) && Sees(p + new Vector3(0f, 12f, 0f)));
                if (AirMath.Ok(p)) _roamAir = p.Y > world.Walkability.TerrainHeight(p.X, p.Z) + 150f;
                float d = Flat(p, b.Pos);
                if (_roamTrack.Lost || !(d < RoamRules.Sight * 1.2f) || !people && d > 400f && !_roamAir) Drop();
            }
        }
        if (!_roamMark.IsNone || world.Tick % 10 != 0) return;
        float best = float.MaxValue;
        int pick = -1;
        for (int s = 0; s < table.HighWater; s++)
        {
            if (!Fit(s)) continue;
            var cold = table.Cold(s)!;
            var p = table.Next[s].Position;
            if (!AirMath.Ok(p)) continue;
            float d = Flat(p, b.Pos), score = cold.Faction == world.Player.Faction ? d * 0.8f : d;
            if (d > (people ? RoamRules.Sight : 400f) || score >= best || global::Meitou.Simulation.Factions.SquadRegistry.IsAnimal(cold) || !Sees(p + new Vector3(0f, 12f, 0f))) continue;
            (best, pick) = (score, s);
        }
        if (pick >= 0) { _roamTrack.Clear(); _roamMark = table.IdOf(pick); }
        void Drop() { _roamMark = CharacterId.None; _roamTrack.Clear(); _roamAir = false; }
    }

    static float Flat(Vector3 a, Vector3 b) => Vector2.Distance(new(a.X, a.Z), new(b.X, b.Z));

    static float RoamEven(World world, int n)
    {
        uint x = unchecked((uint)(long)world.GameHours * 2654435761u ^ (uint)(n + 1) * 0x9E3779B9u);
        NextAi01(ref x);
        return NextAi01(ref x);
    }

    float RoamMinutes(Behemoth b) => MathF.Max(0f, Flat(b.Pos, _roamTownAt) - RoamRules.Gate) / (BehemothMath.BaseWalkSpeed * MathF.Sqrt(b.Scale / BehemothRig.ScaleIronGiant)) / 60f;

    static float NearestOwn(World world, Vector3 at)
    {
        var table = world.Characters;
        float best = float.MaxValue;
        for (int s = 0; s < table.HighWater; s++)
            if (table.Next[s].Alive && table.Cold(s) is { } c && c.Faction == world.Player.Faction && AirMath.Ok(table.Next[s].Position))
                best = MathF.Min(best, Flat(table.Next[s].Position, at));
        return best;
    }

    static global::Meitou.Simulation.Population.PopulationData? RoamTowns(World world) => world.SystemOf<global::Meitou.Simulation.Aggro.AggroSystem>()?.Towns;

    bool NearOtherTown(World world, Vector3 at) =>
        RoamTowns(world) is { } data && data.Sites.Any(s => s.Buildings.Count >= 4 && Flat(s.Position, at) < RoamRules.Sight);

    /// <summary>The town asked for, or the one nearest to the player's people that has something to break.</summary>
    (string Name, Vector3 At)? RoamPickTown(World world)
    {
        if (RoamTownFor is { } test) return test(world) is { } t && !_roamNoWay.Contains(t.Name) ? t : null;
        if (RoamTowns(world) is not { } data) return null;
        if (_roamAsked.Length > 0)
            return FindAssaultSite(data, _roamAsked, default) is { } asked && !_roamNoWay.Contains(asked.Town.Name) ? (asked.Town.Name, asked.Position) : null;
        foreach (var s in data.Sites.Where(s => s.Buildings.Count >= 4 && !s.Town.IsSecret && s.Town.Name.Length > 0 && !_roamNoWay.Contains(s.Town.Name)
                && s.Town.Type is global::Meitou.Data.Gameplay.TownType.Outpost or global::Meitou.Data.Gameplay.TownType.Town or global::Meitou.Data.Gameplay.TownType.Village)
            .Select(s => (Site: s, D: NearestOwn(world, s.Position))).OrderBy(x => x.D).ThenBy(x => x.Site.Index).Take(6))
            if (s.D < 100000f && CountIntactBuildings(world, data, s.Site) > 0) return (s.Site.Town.Name, s.Site.Position);
        return null;
    }

    public RoamView? RoamNow(World world)
    {
        if (_roam < RoamPhase.March) return double.IsNaN(_roamNext) && _roam == RoamPhase.Rest ? null : new(_roam, default, _roamTown, _roamTownAt, _roamShare, 0f, Math.Max(0, _roamNext - world.GameHours));
        return _list.Find(Roams) is { } b ? new(_roam, b.Pos, _roamTown, _roamTownAt, b.Hp / MathF.Max(1f, b.MaxHp), _roam == RoamPhase.March ? RoamMinutes(b) : 0f, 0) : null;
    }

    void HashRoam(ref StateHasher h)
    {
        h.Add((int)_roam); h.Add(_roamId); h.Add(_roamTry); h.Add(_roamShare); h.Add(_roamClock); h.Add(_roamTrack.Misses); h.Add(_roamHold);
        if (!double.IsNaN(_roamNext)) h.Add((float)_roamNext);
    }

    public void WriteRoam(BinaryWriter w)
    {
        w.Write(RoamTag);
        w.Write((byte)(_roam == RoamPhase.Look ? RoamPhase.Rest : _roam));
        w.Write(_roamId); w.Write(_roamNext); w.Write(_roamTown); w.Write(_roamShare); w.Write(_roamClock); w.Write(_roamNear); w.Write(_roamForced);
        foreach (var v in new[] { _roamTownAt, _roamFrom }) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
    }

    public string? ReadRoam(BinaryReader r)
    {
        ForgetRoam();
        try
        {
            if (r.BaseStream.CanSeek && r.BaseStream.Position >= r.BaseStream.Length) return null;   // saved before 2026-12-28
            if (r.ReadInt32() != RoamTag) return "unknown section";
            byte phase = r.ReadByte();
            int id = r.ReadInt32();
            double next = r.ReadDouble();
            string town = r.ReadString();
            float share = r.ReadSingle(), clock = r.ReadSingle();
            bool near = r.ReadBoolean(), forced = r.ReadBoolean();
            var at = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            var from = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            if (phase > (byte)RoamPhase.Leave || !float.IsFinite(share) || !float.IsFinite(clock) || double.IsInfinity(next)) return "bad values";
            _roamShare = Math.Clamp(share, 0.01f, 1f);
            _roamNext = next;
            if ((RoamPhase)phase < RoamPhase.March) { _roamForced = forced; return null; }
            if (!AirMath.Ok(at) || !AirMath.Ok(from) || _list.Find(x => x.Id == id) is null) return "he is not there";
            (_roam, _roamId, _roamTown, _roamClock, _roamNear, _roamForced, _roamTownAt, _roamFrom) = ((RoamPhase)phase, id, town, clock, near, forced, at, from);
            return null;
        }
        catch (Exception e) when (e is EndOfStreamException or FormatException or IOException) { return "cut short"; }
    }

    void ForgetRoam()
    {
        (_roam, _roamId, _roamTry, _roamNext, _roamTown, _roamAsked, _roamShare, _roamClock) = (RoamPhase.Rest, 0, 0, double.NaN, "", "", 1f, 0f);
        _roamForced = _roamNear = _roamHold = _roamDead = _roamBroke = _roamAir = false;
        _roamMark = CharacterId.None;
        _roamTrack.Clear();
        _roamNoWay.Clear();
    }
}
