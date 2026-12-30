// Stobe's Foundry by PZA: the Scrap Pistols, one in each hand (2026-12-27; rules Core/PistolRules.cs). Author: PZA. Licence: GPLv3 or later.
// Off until ready: Settings > Mods "Scrap Pistols". They are fired as the Scrap Carbine is (FoundryApi.CarbineFire / CarbineFireRay), so WASD & Controller Support needs
// no change: while they are out, the carbine's state it reads is theirs. Two worn on the hip leave the back to the carbine. An NPC with one uses it as the game's own
// crossbow. Magazines are not saved: a load finds them full, as the carbine's.
using System.Numerics;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Items;
using Meitou.Simulation.Population;

namespace PZA.AirCombat.Meitou;

/// <summary>Someone's pistols for the picture: which hands hold one, where each points (world, unit), the hand that loads now (-1: none) and how far it is (0..1).</summary>
public readonly record struct PistolView(CharacterId Id, bool Right, bool Left, Vector3 AimRight, Vector3 AimLeft, int Loads, float Loaded, bool Raised)
{
    /// <summary>A driver: one hand at a time, the other one steers and holds nothing.</summary>
    public bool One { get; init; }
    /// <summary>On a board or in a seat; which way they face (rad).</summary>
    public bool Rides { get; init; }
    public float Yaw { get; init; }
}

/// <summary>Where someone rides: held by a mod (a board, a car's seat); at the wheel; everyone in the same vehicle.</summary>
public readonly record struct Ride(bool Held, bool Drives, CharacterId[] Mates)
{
    public static readonly Ride None = new(false, false, []);
}

/// <summary>A case thrown out by a shot: where from and how fast (u, u/s).</summary>
public readonly record struct SpentCase(Vector3 From, Vector3 Thrown);

sealed class Pistols(PopulationData data)
{
    public const string PistolId = "21-PZAStobesFoundry.mod";
    public const string PlainId = "1-PZAStobesFoundry.mod", FineId = "19-PZAStobesFoundry.mod", MatchId = "20-PZAStobesFoundry.mod";
    static readonly (RoundGrade Grade, string Id)[] BestFirst = [(RoundGrade.Match, MatchId), (RoundGrade.Fine, FineId), (RoundGrade.Plain, PlainId)];
    public static bool On => AirSettings.Now.ScrapPistols;
    /// <summary>Whether a crossbow record is one of the Foundry's hand guns.</summary>
    public static bool Ours(string? record) => record == Carbines.CrossbowId || On && record == PistolId;

    /// <summary>Hand 0 is the right one, 1 the left one.</summary>
    public sealed class Pair
    {
        public readonly RoundLoad[] Load = [new(PistolRules.Magazine, 0, 0), new(PistolRules.Magazine, 0, 0)];
        public readonly float[] Cycle = new float[2], Reload = new float[2], Full = [1f, 1f];
        public readonly bool[] Has = new bool[2];
        public readonly Vector3[] Aim = new Vector3[2];
        public int Last = 1;
        public long Shots;
        public float SinceShot = 1000f, Nearest = float.PositiveInfinity;
        public bool Out, Asked, NoAmmo;
        public Ride Ride = Ride.None;
        public CrossbowInstance? Gun;
        public bool Any => Has[0] || Has[1];
        public int Rounds => (Has[0] ? Load[0].Count : 0) + (Has[1] ? Load[1].Count : 0);
        public int Holds => ((Has[0] ? 1 : 0) + (Has[1] ? 1 : 0)) * PistolRules.Magazine;
        public bool Ready(int h) => Has[h] && Load[h].Count > 0 && Reload[h] <= 0f && Cycle[h] <= 0f;
    }

    readonly SortedDictionary<long, Pair> _pairs = [];
    const int MaxPairs = 64, Look = 5;

    /// <summary>The spent cases since the last frame (the picture's).</summary>
    public static readonly System.Collections.Concurrent.ConcurrentQueue<SpentCase> Cases = new();
    public static void Throw(Vector3 from, float yaw, ulong roll)
    {
        // out to the right and up, never twice the same (a hash of the shot, so nothing here is random)
        float a = (roll & 0xff) / 255f, b = (roll >> 8 & 0xff) / 255f;
        var right = new Vector3(-MathF.Cos(yaw), 0, MathF.Sin(yaw));
        var back = new Vector3(-MathF.Sin(yaw), 0, -MathF.Cos(yaw));
        Cases.Enqueue(new(from, right * (11f + 8f * a) + back * (3f * b) + new Vector3(0, 17f + 8f * b, 0)));
        while (Cases.Count > 64) Cases.TryDequeue(out _);
    }

    /// <summary>The best grade carried; null: none (with the pistols off only the plain ones count).</summary>
    public static bool Carries(Inventory? inv) => BestFirst.Any(g => (On || g.Grade == RoundGrade.Plain) && Ammunition.Find(inv, g.Id) is not null);

    /// <summary>P5: rounds from the inventory into a magazine up to <paramref name="size"/>, the best first.</summary>
    public static RoundLoad Fill(Inventory? inv, RoundLoad load, int size)
    {
        foreach (var (grade, id) in BestFirst)
            if (On || grade == RoundGrade.Plain)
                while (load.Count < size && Ammunition.UseOne(inv, id)) load = load.With(grade, 1);
        return load;
    }

    /// <summary>Someone's pistols when they are out; null: the carbine (or nothing) is.</summary>
    public Pair? OutOf(long key) => _pairs.TryGetValue(key, out var p) && p.Out ? p : null;

    /// <summary>One tick for one character: what they wear, whether the pistols are out, the cycles and the loading.</summary>
    public Pair? Step(World world, long key, CharacterId id, float dt, Action<string> note, Action<bool, string, string[]> say, bool asked, Ride ride)
    {
        if (!On || !world.Characters.TryResolveNext(id, out int slot) || world.Characters.Cold(slot) is not { Inventory: { } inv, Medical: { } med } cold)
        {
            _pairs.Remove(key);
            return null;
        }
        int worn = 0, level = 0;
        foreach (var i in inv.Items)
            if (i.Record == PistolId && i.Section is "hip" or "back") { worn += Math.Max(1, i.Quantity); level = Math.Max(level, i.Level); }
        if (worn == 0) { _pairs.Remove(key); return null; }
        if (!_pairs.TryGetValue(key, out var p))
        {
            if (_pairs.Count >= MaxPairs) { Counters.Add("pistol.refused_cap"); return null; }
            _pairs[key] = p = new Pair();
        }
        bool up = !med.Dead && !med.Incapacitated, rightArm = med.ArmWorks(left: false), leftArm = med.ArmWorks(left: true);
        // one pistol goes to a hand that works, the right one first; two need both
        p.Has[0] = up && rightArm;
        p.Has[1] = up && leftArm && (worn >= 2 || !rightArm);
        if (p.Gun is null || p.Gun.Quality != level * 0.01f)
            p.Gun = data.Combat.Crossbow(PistolId) is { } record
                ? CrossbowInstance.Create(level * 0.01f, record, data.Combat.Constants, data.Bodies.Options.GlobalDamageMultiplier, 1.2f, false) : null;
        if (p.Gun is null) { p.Out = false; return null; }
        if (asked) { p.Asked = true; Counters.Add("pistol.reload_asked"); }
        // the carbine, or any other crossbow on the back: the pistols come out only up close
        bool carbine = up && rightArm && leftArm && cold.Fighter?.Crossbow is { } other && other.Data.StringId != PistolId;
        if ((world.Tick + slot) % Look == 0) p.Nearest = Nearest(world, slot, cold);
        bool was = p.Out;
        if (p.Ride.Held != ride.Held)
        {
            Counters.Add(ride.Held ? "pistol.rides" : "pistol.on_foot");
            note($"pistols: c:{id.Slot}.{id.Generation} {(ride.Held ? ride.Drives ? "rides, at the wheel (one hand at a time)" : "rides" : "on foot")}");
        }
        p.Ride = ride;
        // on a board or in a seat the two-handed carbine stays away while a pistol is worn
        p.Out = p.Any && (ride.Held || !carbine || PistolRules.Drawn(was, p.Nearest));
        if (p.Out != was)
        {
            Counters.Add(p.Out ? "pistol.out" : "pistol.away");
            note($"pistols: c:{id.Slot}.{id.Generation} {(p.Out ? "out" : "away")} ({(p.Has[0] ? 1 : 0) + (p.Has[1] ? 1 : 0)} in hand, nearest enemy {p.Nearest / 10f:0.0} m)");
        }
        p.SinceShot = MathF.Min(1000f, p.SinceShot + dt);
        for (int h = 0; h < 2; h++)
        {
            p.Cycle[h] = MathF.Max(0f, p.Cycle[h] - dt);
            if (p.Reload[h] <= 0f) continue;
            if (!p.Has[h]) { p.Reload[h] = 0f; continue; }   // the arm went, or they fell: nothing goes in
            if ((p.Reload[h] -= dt) > 0f) continue;
            p.Reload[h] = 0f;
            int before = p.Load[h].Count;
            p.Load[h] = Fill(inv, p.Load[h], PistolRules.Magazine);
            Counters.Add(p.Load[h].Count > before ? "pistol.reloaded" : "pistol.reload_no_ammo");
        }
        bool quiet = p.SinceShot >= PistolRules.TopUpAfter && p.Nearest > PistolRules.Quiet;
        if (p.Out || quiet || p.Asked)
        {
            int right = p.Has[0] ? p.Load[0].Count : PistolRules.Magazine, left = p.Has[1] ? p.Load[1].Count : PistolRules.Magazine;
            int h = PistolRules.Loads(right, left, p.Reload[0] > 0f, p.Reload[1] > 0f, p.Has[1], quiet || p.Asked);
            if (h < 0) { if (p.Reload[0] <= 0f && p.Reload[1] <= 0f) p.Asked = false; }
            else if (!Carries(inv))
            {
                if (!p.NoAmmo && p.Rounds == 0) say(true, "No Scrap Rounds left.", []);
                p.NoAmmo = p.Rounds == 0;
                p.Asked = false;
            }
            else if (p.Has[h])
            {
                p.NoAmmo = false;
                float blend = CarbineRules.Blend(StatGetter.Get(cold, StatsEnumerated.Crossbows, false), StatGetter.Get(cold, StatsEnumerated.Dexterity, false));
                p.Reload[h] = p.Full[h] = CarbineRules.MagazineReload(blend) * PistolRules.ReloadShare;
                Counters.Add(p.Ready(1 - h) ? "pistol.loads_one_fires" : "pistol.loads");
            }
        }
        return p;
    }

    /// <summary>Whether someone's pistols are not full or still loading: they are kept, as a new pair is a full one.</summary>
    public bool Busy(long key) => _pairs.TryGetValue(key, out var p) && (p.Rounds < p.Holds || p.Reload[0] > 0f || p.Reload[1] > 0f);

    /// <summary>Forgets everyone not in <paramref name="watched"/>.</summary>
    public void Forget(ICollection<long> watched)
    {
        foreach (long k in _pairs.Keys.ToArray())
            if (!watched.Contains(k)) _pairs.Remove(k);
    }

    bool Enemy(int mine, CharacterCold other) =>
        other.Faction != mine && global::Meitou.Simulation.Aggro.AggroSystem.IsEnemy(data.Relations, mine, other.Faction);

    /// <summary>How far the nearest enemy on their feet is (u; infinity: none within Quiet).</summary>
    public float Nearest(World world, int slot, CharacterCold cold)
    {
        float best = float.PositiveInfinity;
        foreach (var at in Enemies(world, slot, cold.Faction, PistolRules.Quiet * 1.1f)) best = MathF.Min(best, Vector3.Distance(at, world.Characters.Next[slot].Position));
        return best;
    }

    /// <summary>Where the enemies on their feet within <paramref name="reach"/> stand.</summary>
    List<Vector3> Enemies(World world, int slot, int faction, float reach)
    {
        var table = world.Characters;
        var here = table.Next[slot].Position;
        var found = new List<Vector3>();
        for (int s = 0; s < table.HighWater; s++)
            if (s != slot && table.Next[s].Alive && Vector3.DistanceSquared(table.Next[s].Position, here) < reach * reach
                && table.Cold(s) is { Medical: { Dead: false, Incapacitated: false }, CarriedBy.IsNone: true } c && Enemy(faction, c)) found.Add(table.Next[s].Position);
        return found;
    }

    /// <summary>One press at <paramref name="point"/>: the hand whose turn it is, at its own target (P1, P2). <paramref name="fire"/> puts the round in the world.</summary>
    public void Fire(World world, Pair p, CharacterId id, int slot, CharacterCold cold, Vector3 point, bool ads, Action<string> note, FireRound fire)
    {
        // P6: from a seat only an arm that reaches the point fires
        bool rides = p.Ride.Held;
        bool Can(int h) => p.Ready(h) && (!rides || PistolRules.Reaches(h, world.Characters.Next[slot].Yaw, world.Characters.Next[slot].Position, point));
        int hand = PistolRules.Hand(p.Last, Can(0), Can(1));
        if (hand < 0 && rides && (p.Ready(0) || p.Ready(1))) { Counters.Add("pistol.refused.reach"); return; }
        if (hand < 0) { Counters.Add(p.Rounds == 0 ? "pistol.empty_press" : "pistol.refused"); return; }
        ref var hot = ref world.Characters.Next[slot];
        var feet = hot.Position;
        float facing = hot.Yaw;   // a rider is never turned: the vehicle or the board owns the yaw
        if (CarbineRules.YawTo(feet, point, 5f) is { } yaw) { if (rides) facing = yaw; else hot.Yaw = facing = yaw; }
        else point = feet + new Vector3(MathF.Sin(hot.Yaw), 0, MathF.Cos(hot.Yaw)) * 100f + new Vector3(0, RangedTuning.BarrelHeight, 0);
        float range = p.Gun!.Stats.Range;
        (p.Aim[0], p.Aim[1]) = (point, point);
        if (!ads && p.Has[0] && p.Has[1] && !p.Ride.Drives)
        {
            var others = Enemies(world, slot, cold.Faction, range);
            others.RemoveAll(o => new Vector2(o.X - point.X, o.Z - point.Z).Length() < 12f);   // the one the crosshair is on
            if (PistolRules.Second(feet, facing, point, others, range) is var s and >= 0
                && (!rides || PistolRules.Reaches(PistolRules.LeftTakesSecond(feet, point, others[s]) ? 1 : 0, hot.Yaw, feet, others[s])))
            {
                var second = others[s] + new Vector3(0, 11.5f, 0);
                p.Aim[PistolRules.LeftTakesSecond(feet, point, second) ? 1 : 0] = second;
                Counters.Add("pistol.two_targets");
            }
        }
        var ahead = new Vector3(MathF.Sin(facing), 0, MathF.Cos(facing));
        var side = new Vector3(ahead.Z, 0, -ahead.X) * (hand == 1 ? 2f : -2f);
        float near = 0.5f * new Vector2(p.Aim[hand].X - feet.X, p.Aim[hand].Z - feet.Z).Length();
        var muzzle = feet + ahead * MathF.Min(RangedTuning.BarrelForward, near) + side + new Vector3(0, rides ? SeatedBarrel : RangedTuning.BarrelHeight, 0);
        var to = p.Aim[hand] - muzzle;
        if (!(to.LengthSquared() > 1e-4f) || !AirMath.Ok(to)) return;
        var grade = p.Load[hand].Next;
        if (!fire(p.Gun.Stats, muzzle, Vector3.Normalize(to), grade, (2UL << 40) | ((ulong)p.Shots << 3))) return;
        p.Load[hand] = p.Load[hand].Fired();
        p.Shots++;
        p.SinceShot = 0f;
        p.Last = hand;
        p.Cycle[hand] = PistolRules.Cycle;
        p.Cycle[1 - hand] = PistolRules.OtherWait(p.Cycle[1 - hand]);
        Counters.Add(hand == 0 ? "pistol.shot_right" : "pistol.shot_left");
        if (p.Shots <= 4 || p.Shots % 25 == 0)
            note($"pistols: c:{id.Slot}.{id.Generation} shot {p.Shots}, {(hand == 0 ? "right" : "left")} hand, {grade} round, R {p.Load[0].Count} L {p.Load[1].Count}{(p.Aim[0] == p.Aim[1] ? "" : ", two targets")}");
    }

    /// <summary>The muzzle over a rider's place (u; standing it is RangedTuning.BarrelHeight, 15).</summary>
    const float SeatedBarrel = 13f;

    public delegate bool FireRound(in global::Meitou.Data.Gameplay.Combat.CrossbowStats stats, Vector3 muzzle, Vector3 dir, RoundGrade grade, ulong counter);

    public PistolView? View(World world, long key, CharacterId id, Vector3 aim, bool aiming, bool raised)
    {
        if (OutOf(key) is not { } p || !world.Characters.TryResolveNext(id, out int slot)) return null;
        ref var hot = ref world.Characters.Next[slot];
        var chest = hot.Position + new Vector3(0, 14f, 0);
        var ahead = new Vector3(MathF.Sin(hot.Yaw), 0, MathF.Cos(hot.Yaw));
        bool recent = p.SinceShot < CarbineRules.HoldRaised;
        int loads = p.Reload[0] > 0f ? 0 : p.Reload[1] > 0f ? 1 : -1;
        var (feet, yaw) = (hot.Position, hot.Yaw);
        Vector3 Way(int h)
        {
            var at = recent ? p.Aim[h] : aiming ? aim : new Vector3(float.NaN);
            bool good = AirMath.Ok(at) && (at - chest).LengthSquared() > 4f;
            if (p.Ride.Held && h != loads && (p.Ride.Drives && h != p.Last || good && !PistolRules.Reaches(h, yaw, feet, at))) return new Vector3(float.NaN);   // the wheel, or out of reach: the arm stays as the seat has it
            return good && (h != loads || !p.Ride.Held) ? Vector3.Normalize(at - chest) : ahead;
        }
        return new(id, p.Has[0], p.Has[1], Way(0), Way(1), loads, loads < 0 ? 0f : Math.Clamp(1f - p.Reload[loads] / p.Full[loads], 0f, 1f), raised || recent) { One = p.Ride.Drives, Rides = p.Ride.Held, Yaw = hot.Yaw };
    }

    public void Hash(ref StateHasher h)
    {
        h.Add(_pairs.Count);
        foreach (var (k, p) in _pairs)
        {
            h.Add(k); h.Add(p.Out); h.Add(p.Asked); h.Add(p.Last); h.Add(p.Shots); h.Add(p.SinceShot); h.Add(p.Nearest);
            for (int i = 0; i < 2; i++) { h.Add(p.Load[i].Plain); h.Add(p.Load[i].Fine); h.Add(p.Load[i].Match); h.Add(p.Cycle[i]); h.Add(p.Reload[i]); }
        }
    }
}
