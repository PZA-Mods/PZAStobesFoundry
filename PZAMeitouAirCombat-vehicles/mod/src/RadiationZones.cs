// Stobe's Foundry by PZA: radiation after a ballistic missile, world side (0.33.0). Author: PZA. Licence: GPLv3 or later.
// Rules: Core/Radiation.cs. The sickness is one Meitou status effect (shown on the State line, saved with the character): its stacks are the
// level and its time left is the dose, so nothing about a character is kept here. Robots and skeletons are immune (the race's own robot flag;
// "immune to gas" would let fishmen off too); gear that protects from gas cuts the dose. Serial slow world, hashed; the places are saved.
using System.Numerics;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Weather;

namespace PZA.AirCombat.Meitou;

public sealed class RadiationZones
{
    /// <summary>A dose every this many ticks; the levels of those outside are looked at every LevelEvery.</summary>
    public const int Every = 10, LevelEvery = 30;
    const float TicksPerSecond = 30f;
    const int Tag = 0x31444152;   // "RAD1"

    /// <summary>The sickness, registered once at load (null: this Meitou refused it, then nobody gets sick).</summary>
    public static StatusEffect? Sickness { get; private set; }

    public static void Register(global::Meitou.Modding.ModContext context)
    {
        static StatusEffectTerm Less(StatsEnumerated stat) => new(ModifierTarget.Of(stat), ModifierOp.Scale, -RadRule.StatShare);
        try
        {
            Sickness = context.AddStatusEffect(new StatusEffect("pza.aircombat.radiation", "Radiation Sickness")
            {
                Description = "Weaker, clumsier and slower with every level. It gets worse where a missile fell, and wears off away from there.",
                Tone = StatusEffectTone.Bad,
                Stacking = StatusEffectStacking.Stack,
                MaxStacks = RadRule.MaxLevel,
                Terms = [Less(StatsEnumerated.Strength), Less(StatsEnumerated.Toughness), Less(StatsEnumerated.Dexterity), Less(StatsEnumerated.Athletics), Less(StatsEnumerated.MeleeAttack)],
                Tags = ["illness"],
            });
        }
        catch (Exception e) { Log.Line("radiation: no sickness on this Meitou (" + e.GetType().Name + ": " + e.Message + ")"); }
    }

    sealed class Zone { public int Id; public Vector3 At; public long Born; }
    // The world's tick is not the same after a load, so a place is saved by its age: _tick is the last tick seen, _loaded says Born holds minus the age
    long _tick;
    bool _loaded;

    void Now(World world)
    {
        _tick = world.Tick;
        if (!_loaded) return;
        _loaded = false;
        foreach (var z in _zones) z.Born += _tick;
    }

    readonly List<Zone> _zones = [];
    int _next;

    /// <summary>Game days the ground stays hot (0: the haze only); below 0: radiation is off. The host's setting, or the server's own.</summary>
    public int Days { get; set; } = 3;
    public bool On => Days >= 0;

    /// <summary>The setting as one number (what <see cref="Days"/> holds).</summary>
    public static int Wanted(AirSettings s) => s.Aftermath && s.Radiation ? (int)Math.Clamp(double.IsFinite(s.HotGroundDays) ? Math.Round(s.HotGroundDays) : 3, 0, RadRule.MaxDays) : -1;

    static float Age(World world, Zone z) => (world.Tick - z.Born) / TicksPerSecond;

    public void Add(World world, Vector3 at, string what, Action<string> note)
    {
        Now(world);
        if (!On || !AirMath.Ok(at)) return;
        // a place hit again starts over where the newest one fell
        _zones.RemoveAll(z => new Vector2(z.At.X - at.X, z.At.Z - at.Z).Length() < RadRule.MergeWithin);
        if (_zones.Count >= RadRule.MaxZones) _zones.RemoveAt(0);
        _zones.Add(new Zone { Id = ++_next, At = at, Born = world.Tick });
        Counters.Add("radiation.zone");
        note($"radiation: {what} contaminated {AirSystem.V(at)} (the haze, then {Days} game day(s) of hot ground)");
    }

    /// <summary>Test only ("air rad age"): every place is that many game hours older.</summary>
    public void Older(int hours)
    {
        foreach (var z in _zones) z.Born -= (long)(Math.Clamp(hours, 0, 1000) * RadRule.HourSeconds * TicksPerSecond);
    }

    public void Step(World world, Action<int> hurt)
    {
        Now(world);
        if (On) _zones.RemoveAll(z => RadRule.Over(Age(world, z), Days));
        bool dose = On && _zones.Count > 0 && world.Tick % Every == 0;
        if (Sickness is not { } sick || (!dose && world.Tick % LevelEvery != 0)) return;
        var constants = world.SystemOf<WeatherSystem>()?.Constants;
        float dt = Every / TicksPerSecond;
        var table = world.Characters;
        for (int s = 0; s < table.HighWater; s++)
        {
            if (!table.Next[s].Alive || table.Cold(s) is not { Medical: { Dead: false } medical, Stats: { } stats } cold) continue;
            float rate = 0f, haze = 0f;
            if (dose && cold.Race is { IsRobot: false })
            {
                var p = table.Next[s].Position;
                foreach (var z in _zones)
                {
                    float dx = p.X - z.At.X, dz = p.Z - z.At.Z, d = MathF.Sqrt(dx * dx + dz * dz), up = p.Y - z.At.Y, age = Age(world, z);
                    rate = MathF.Max(rate, RadRule.Rate(age, Days, d, up));
                    haze = MathF.Max(haze, RadRule.Haze(age, d, up));
                }
            }
            var has = stats.EffectsOrNull is null ? null : sick.On(stats);
            if (!(rate > 0f) && has is null) continue;
            long left = has?.TicksLeft ?? 0, now = left;
            float shield = 0f;
            if (rate > 0f)
            {
                shield = Math.Clamp(WeatherSystem.Protection(cold, WeatherAffecting.Gas), 0f, 1f);
                now = RadRule.Dose(left, rate, dt, shield);
            }
            int level = RadRule.Level(now);
            if (now != left || (has is { } h && h.Stacks != level)) Set(world, sick, table.IdOf(s), now, level, has is not null);
            if (rate > 0f && RadRule.Hurt(level, haze) * (1f - shield) is > 0f and var harm && constants is not null)
            {
                hurt(s);
                medical.Gas(harm * dt / 4f, 0f, constants);   // the game's own gas damage: blunt, to the torso, times 4, half while out cold
                Counters.Add("radiation.hurt");
            }
            if (rate > 0f) Counters.Add(now > left ? "radiation.dosed" : "radiation.full_or_shielded");
        }
    }

    static void Set(World world, StatusEffect sick, CharacterId who, long ticks, int level, bool had)
    {
        if (had) sick.Remove(world, who);
        if (level <= 0) return;
        // half a tick less: Apply rounds up
        double hours = (ticks - 0.5) * world.TickSeconds / RadRule.HourSeconds;
        if (!sick.Apply(world, who, hours, level)) Counters.Add("radiation.refused");
    }

    public RadView[] Views(World world)
    {
        Now(world);
        return On ? [.. _zones.Select(z => new RadView(z.Id, z.At, Age(world, z), Days))] : [];
    }

    public int Clear()
    {
        int n = _zones.Count;
        _zones.Clear();
        return n;
    }

    public void Hash(ref StateHasher h)
    {
        h.Add(Days);
        h.Add(_next);
        h.Add(_zones.Count);
        foreach (var z in _zones) { h.Add(z.Id); h.Add(z.At); h.Add(z.Born); }
    }

    public void Write(BinaryWriter w)
    {
        w.Write(Tag);
        w.Write(_next);
        w.Write(_zones.Count);
        foreach (var z in _zones) { w.Write(z.Id); w.Write(z.At.X); w.Write(z.At.Y); w.Write(z.At.Z); w.Write(_loaded ? -z.Born : _tick - z.Born); }
    }

    public string? Read(BinaryReader r)
    {
        _zones.Clear();
        _next = 0;
        _loaded = true;
        try
        {
            if (r.BaseStream.CanSeek && r.BaseStream.Position >= r.BaseStream.Length) return null;   // saved before 0.33.0
            if (r.ReadInt32() != Tag) return "unknown section";
            _next = r.ReadInt32();
            int n = r.ReadInt32();
            if (n is < 0 or > RadRule.MaxZones) return $"bad count {n}";
            for (int i = 0; i < n; i++)
            {
                var z = new Zone { Id = r.ReadInt32(), At = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()), Born = -r.ReadInt64() };
                if (AirMath.Ok(z.At)) _zones.Add(z);
            }
            return null;
        }
        catch (EndOfStreamException) { return _zones.Count == 0 ? null : "cut short"; }
    }
}
