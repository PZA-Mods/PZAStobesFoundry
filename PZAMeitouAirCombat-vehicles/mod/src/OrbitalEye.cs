// Stobe's Foundry by PZA: "The Eye" — Helldivers-style Orbital Strike & Stratagem Beacon system.
// Author: PZA. Licence: GPLv3 or later.
// Simulation side (serial SlowWorld tick, deterministic, state-hashed, multiplayer-safe via EyeCommand).
// Payloads:
//   - Orbital Venge Laser: sweeping/auto-tracking sky-to-ground solar-gold orbital beam (9 s)
//   - Orbital Precision Strike: single hyper-velocity kinetic/HE orbital round + crater + building collapse
//   - Orbital 380mm Barrage: 12 staggered heavy orbital shells across a 38 m dispersion zone (11.5 s)
//   - Orbital MIRV / Hellbomb: orbital reentry warhead splitting into 4 MIRV impacts + mushroom cloud + aftermath
//   - Orbital Venge Gas: 3 orbital gas canisters deploying a lingering corrosive Venge ash/gas screen
using System.Numerics;
using Meitou.Simulation;

namespace PZA.AirCombat.Meitou;

public enum EyeKind : byte
{
    Laser = 0,
    Precision = 1,
    Barrage = 2,
    Mirv = 3,
    Gas = 4,
}

/// <summary>Multiplayer-safe command for The Eye: "throw" (character tosses a beacon), "call" (direct orbital lock), "cancel", "clear".</summary>
public sealed record EyeCommand(string Ask, EyeKind Kind = EyeKind.Laser, Vector3 Target = default,
    CharacterId Thrower = default, string? Town = null) : SimCommand;

public readonly record struct EyeBeaconView(int Id, EyeKind Kind, Vector3 Pos, Vector3 Ground,
    bool InFlight, float Countdown, float MaxCountdown);

public readonly record struct EyeStrikeView(int Id, EyeKind Kind, Vector3 Ground, Vector3 SkyOrigin,
    float Age, float Duration, float Power, float Radius);

public readonly record struct EyeStreakView(int Id, EyeKind Kind, Vector3 From, Vector3 To, float Radius, float Intensity);

public readonly record struct EyeView(EyeBeaconView[] Beacons, EyeStrikeView[] Strikes, EyeStreakView[] Streaks, float[] Cooldowns)
{
    public static readonly EyeView Empty = new([], [], [], new float[5]);
}

public sealed class OrbitalEye
{
    public const int MaxBeacons = 8;
    public const int MaxStrikes = 6;
    public const int MaxStreaks = 24;
    public const float MaxThrowRange = 750f;    // 75 m throw reach
    public const float SkyHeight = 3200f;       // 320 m orbital beam / streak origin altitude
    public const float LaserDuration = 9.0f;
    public const float BarrageDuration = 11.5f;
    public const int BarrageShells = 12;
    public const float BarrageRadius = 380f;    // 38 m dispersion

    static readonly float[] BaseCooldowns = [60f, 15f, 45f, 90f, 20f];
    static readonly float[] Countdowns    = [3.0f, 2.5f, 3.0f, 3.5f, 2.0f];

    sealed class Beacon
    {
        public int Id;
        public EyeKind Kind;
        public Vector3 Start, Ground, Pos;
        public float FlightAge, FlightDur, Apex;
        public bool InFlight;
        public float Countdown, MaxCountdown, NextBeep;
        public int ShooterSlot = -1;
        public int Faction = -1;
    }

    sealed class Strike
    {
        public int Id;
        public EyeKind Kind;
        public Vector3 Anchor, Ground, SkyOrigin;
        public float Age, Duration;
        public float NextTick;
        public int FiredCount;
        public int ShooterSlot = -1;
        public int Faction = -1;
        public uint Seed;
    }

    sealed class Streak
    {
        public int Id;
        public EyeKind Kind;
        public Vector3 Start, End;
        public float Age, Duration;
        public float BlastRadius, Damage, CrushRadius, CrushDamage;
        public byte FxKind;
        public bool SpawnGas;
        public bool SplitMirv;
        public int ShooterSlot = -1;
        public uint Seed;
    }

    readonly List<Beacon> _beacons = [];
    readonly List<Strike> _strikes = [];
    readonly List<Streak> _streaks = [];
    readonly float[] _cooldowns = new float[5];
    int _nextId = 1;

    public static string Name(EyeKind k) => k switch
    {
        EyeKind.Laser => "Orbital Venge Laser",
        EyeKind.Precision => "Orbital Precision Strike",
        EyeKind.Barrage => "Orbital 380mm Barrage",
        EyeKind.Mirv => "Orbital MIRV Hellbomb",
        EyeKind.Gas => "Orbital Venge Gas",
        _ => "Orbital Strike",
    };

    public static float PreviewRadius(EyeKind k) => k switch
    {
        EyeKind.Laser => 140f,
        EyeKind.Precision => 220f,
        EyeKind.Barrage => BarrageRadius,
        EyeKind.Mirv => 340f,
        EyeKind.Gas => 220f,
        _ => 180f,
    };

    public static bool TryParseKind(string? s, out EyeKind kind)
    {
        switch ((s ?? "").Trim().ToLowerInvariant())
        {
            case "laser" or "venge" or "beam": kind = EyeKind.Laser; return true;
            case "precision" or "ops" or "strike" or "rod": kind = EyeKind.Precision; return true;
            case "barrage" or "380" or "380mm": kind = EyeKind.Barrage; return true;
            case "mirv" or "hellbomb" or "nuke": kind = EyeKind.Mirv; return true;
            case "gas" or "smoke": kind = EyeKind.Gas; return true;
            default: kind = EyeKind.Laser; return false;
        }
    }

    public void Command(World world, EyeCommand c, Action<string> note, Action<Vector3, byte> fx,
        Func<float, float, float> groundAt, Func<string, Vector3?> findTown)
    {
        switch (c.Ask)
        {
            case "clear" or "cancel":
                _beacons.Clear();
                _strikes.Clear();
                _streaks.Clear();
                Array.Clear(_cooldowns);
                note("The Eye: all orbital beacons and strikes cleared.");
                Counters.Add("eye.clear");
                return;
            case "throw" or "call":
                break;
            default:
                note("air eye laser|precision|barrage|mirv|gas [Town|x z] | clear");
                return;
        }

        int ki = (int)c.Kind;
        if (ki < 0 || ki >= _cooldowns.Length) ki = 0;
        bool useCd = AirSettings.Now.OrbitalCooldowns;
        if (useCd && _cooldowns[ki] > 0.05f)
        {
            note($"The Eye: {Name(c.Kind)} cooling down ({_cooldowns[ki]:0} s).");
            Counters.Add("eye.cooldown");
            return;
        }
        if (_beacons.Count >= MaxBeacons)
        {
            note("The Eye: too many active stratagem beacons.");
            return;
        }

        Vector3 target = c.Target;
        if (!string.IsNullOrWhiteSpace(c.Town))
        {
            if (findTown(c.Town) is { } tp) target = tp;
            else { note($"The Eye: town '{c.Town}' not found."); return; }
        }
        if (!AirMath.Ok(target.X) || !AirMath.Ok(target.Z))
        {
            note("The Eye: no valid target coordinates.");
            return;
        }

        int shooterSlot = -1, faction = -1;
        Vector3 throwFrom = target;
        bool doThrow = false;
        if (c.Ask == "throw" && !c.Thrower.IsNone && world.Characters.TryResolveNext(c.Thrower, out int slot)
            && world.Characters.Cold(slot) is { Medical: { Dead: false, Incapacitated: false } } cold)
        {
            shooterSlot = slot;
            faction = cold.Faction;
            var chPos = world.Characters.Next[slot].Position;
            throwFrom = chPos + new Vector3(0f, 14f, 0f);
            float dx = target.X - chPos.X, dz = target.Z - chPos.Z;
            float dist = MathF.Sqrt(dx * dx + dz * dz);
            if (dist > MaxThrowRange)
            {
                float s = MaxThrowRange / dist;
                target = new Vector3(chPos.X + dx * s, target.Y, chPos.Z + dz * s);
            }
            doThrow = true;
        }

        float gy = groundAt(target.X, target.Z);
        var ground = new Vector3(target.X, float.IsFinite(gy) ? gy : (float.IsFinite(target.Y) ? target.Y : 0f), target.Z);

        float cd = Countdowns[ki];
        float flightDist = doThrow ? Vector3.Distance(throwFrom, ground) : 0f;
        float flightDur = doThrow ? Math.Clamp(flightDist / 260f, 0.42f, 1.05f) : 0f;
        var b = new Beacon
        {
            Id = _nextId++,
            Kind = c.Kind,
            Start = throwFrom,
            Ground = ground,
            Pos = doThrow ? throwFrom : ground + new Vector3(0f, 2f, 0f),
            FlightDur = flightDur,
            Apex = doThrow ? MathF.Max(40f, flightDist * 0.28f) : 0f,
            InFlight = doThrow,
            Countdown = cd,
            MaxCountdown = cd,
            NextBeep = 0f,
            ShooterSlot = shooterSlot,
            Faction = faction,
        };
        _beacons.Add(b);
        if (useCd) _cooldowns[ki] = BaseCooldowns[ki];
        if (!doThrow) fx(ground + new Vector3(0f, 4f, 0f), 24);
        Counters.Add("eye.call." + c.Kind.ToString().ToLowerInvariant());
        note($"The Eye: {Name(c.Kind)} {(doThrow ? "beacon thrown" : "locked")} at ({ground.X / 10:0}, {ground.Z / 10:0}) — impact in {cd:0.0} s.");
    }

    public void Step(World world, float dt, Action<string> note, Action<Vector3, byte> fx,
        Action<Vector3, float, float, string, byte> blast,
        Action<Vector3, float, float, string> crush,
        Action<Vector3, string> addGas,
        Func<float, float, float> groundAt)
    {
        if (dt <= 0f) return;
        for (int i = 0; i < _cooldowns.Length; i++)
            if (_cooldowns[i] > 0f) _cooldowns[i] = MathF.Max(0f, _cooldowns[i] - dt);

        // 1. Step beacons (arc throw -> lock-on sky-beam countdown -> fire!)
        for (int i = _beacons.Count - 1; i >= 0; i--)
        {
            var b = _beacons[i];
            if (b.InFlight)
            {
                b.FlightAge += dt;
                float u = b.FlightDur > 0.01f ? Math.Clamp(b.FlightAge / b.FlightDur, 0f, 1f) : 1f;
                var p = Vector3.Lerp(b.Start, b.Ground + new Vector3(0f, 2f, 0f), u);
                p.Y += 4f * b.Apex * u * (1f - u);
                b.Pos = p;
                if (u >= 1f)
                {
                    b.InFlight = false;
                    b.Pos = b.Ground + new Vector3(0f, 2f, 0f);
                    b.NextBeep = 0.65f;
                    fx(b.Pos, 24);   // lock-on ping the instant the beacon sticks
                }
                continue;
            }

            b.Countdown -= dt;
            b.NextBeep -= dt;
            if (b.Countdown > 0.05f && b.NextBeep <= 0f)
            {
                fx(b.Pos, 24);
                b.NextBeep = b.Countdown < 1.2f ? 0.30f : 0.72f;
            }
            if (b.Countdown <= 0f)
            {
                TriggerStrike(world, b, note, fx, groundAt);
                _beacons.RemoveAt(i);
            }
        }

        // 2. Step active orbital strikes (Venge Laser & 380mm Barrage)
        for (int i = _strikes.Count - 1; i >= 0; i--)
        {
            var s = _strikes[i];
            s.Age += dt;
            if (s.Kind == EyeKind.Laser)
            {
                StepVengeLaser(world, s, dt, blast, crush, groundAt);
            }
            else if (s.Kind == EyeKind.Barrage)
            {
                s.NextTick -= dt;
                if (s.FiredCount < BarrageShells && s.NextTick <= 0f)
                {
                    s.FiredCount++;
                    s.NextTick = (BarrageDuration - 1.0f) / BarrageShells;
                    var offset = Scatter(s.Seed ^ (uint)(s.FiredCount * 7919), BarrageRadius);
                    float tx = s.Anchor.X + offset.X, tz = s.Anchor.Z + offset.Z;
                    float ty = groundAt(tx, tz);
                    var pt = new Vector3(tx, float.IsFinite(ty) ? ty : s.Anchor.Y, tz);
                    SpawnStreak(EyeKind.Barrage, pt + new Vector3(110f, SkyHeight, -70f), pt, 0.52f,
                        180f, 195f, 190f, 950f, fxKind: 14, spawnGas: false, splitMirv: false, s.ShooterSlot, s.Seed ^ (uint)s.FiredCount);
                }
            }
            if (s.Age >= s.Duration) _strikes.RemoveAt(i);
        }

        // 3. Step descending orbital streaks (Precision, Barrage shells, MIRV warheads, Gas canisters)
        for (int i = _streaks.Count - 1; i >= 0; i--)
        {
            var k = _streaks[i];
            k.Age += dt;
            if (k.SplitMirv && k.Age >= k.Duration * 0.62f)
            {
                k.SplitMirv = false;
                var splitPos = Vector3.Lerp(k.Start, k.End, 0.62f);
                fx(splitPos, 0);   // high-altitude MIRV bus separation flash
                // 4 diverging MIRV reentry sub-warheads around the primary target
                for (int m = 0; m < 4; m++)
                {
                    float ang = m * MathF.PI * 0.5f + 0.35f;
                    float rad = 165f + (Hash01(k.Seed ^ (uint)(m * 3571)) * 90f);
                    float mx = k.End.X + MathF.Cos(ang) * rad, mz = k.End.Z + MathF.Sin(ang) * rad;
                    float my = groundAt(mx, mz);
                    var mp = new Vector3(mx, float.IsFinite(my) ? my : k.End.Y, mz);
                    SpawnStreak(EyeKind.Mirv, splitPos, mp, 0.58f + m * 0.06f,
                        240f, 240f, 260f, 1500f, fxKind: 9, spawnGas: false, splitMirv: false, k.ShooterSlot, k.Seed ^ (uint)(m + 101));
                }
            }
            if (k.Age >= k.Duration)
            {
                if (k.SpawnGas)
                {
                    fx(k.End, 6);
                    addGas(k.End, "The Eye orbital gas");
                }
                else
                {
                    blast(k.End, k.BlastRadius, k.Damage, Name(k.Kind), k.FxKind);
                    if (k.CrushDamage > 0f) crush(k.End, k.CrushRadius, k.CrushDamage, Name(k.Kind));
                }
                Counters.Add("eye.impact." + k.Kind.ToString().ToLowerInvariant());
                _streaks.RemoveAt(i);
            }
        }
    }

    void TriggerStrike(World world, Beacon b, Action<string> note, Action<Vector3, byte> fx, Func<float, float, float> groundAt)
    {
        uint seed = (uint)world.Seed ^ ((uint)b.Id * 2654435761u) ^ (uint)world.Tick;
        var sky = b.Ground + new Vector3(135f, SkyHeight, -95f);
        switch (b.Kind)
        {
            case EyeKind.Laser:
                if (_strikes.Count < MaxStrikes)
                {
                    _strikes.Add(new Strike
                    {
                        Id = _nextId++, Kind = EyeKind.Laser, Anchor = b.Ground, Ground = b.Ground, SkyOrigin = sky,
                        Duration = LaserDuration, NextTick = 0f, ShooterSlot = b.ShooterSlot, Faction = b.Faction, Seed = seed,
                    });
                    fx(b.Ground, 22);   // sky-rending orbital ignition crack + plasma hum
                    note("The Eye: ORBITAL VENGE LASER ENGAGED!");
                }
                break;

            case EyeKind.Precision:
                SpawnStreak(EyeKind.Precision, sky, b.Ground, 0.42f,
                    220f, 280f, 240f, 1600f, fxKind: 9, spawnGas: false, splitMirv: false, b.ShooterSlot, seed);
                note("The Eye: Orbital Precision Strike inbound!");
                break;

            case EyeKind.Barrage:
                if (_strikes.Count < MaxStrikes)
                {
                    _strikes.Add(new Strike
                    {
                        Id = _nextId++, Kind = EyeKind.Barrage, Anchor = b.Ground, Ground = b.Ground, SkyOrigin = sky,
                        Duration = BarrageDuration, NextTick = 0f, ShooterSlot = b.ShooterSlot, Faction = b.Faction, Seed = seed,
                    });
                    note("The Eye: ORBITAL 380MM BARRAGE INBOUND — CLEAR THE AREA!");
                }
                break;

            case EyeKind.Mirv:
                // Primary Hellbomb warhead (fxKind 16 = raymarched mushroom cloud + TownRuins + Aftermath) that splits into 4 MIRVs mid-descent!
                SpawnStreak(EyeKind.Mirv, sky + new Vector3(80f, 800f, -60f), b.Ground, 1.05f,
                    380f, 340f, 400f, 2600f, fxKind: 16, spawnGas: false, splitMirv: true, b.ShooterSlot, seed);
                note("The Eye: ORBITAL MIRV HELLBOMB DROPPING!");
                break;

            case EyeKind.Gas:
                for (int g = 0; g < 3; g++)
                {
                    float ang = g * (2f * MathF.PI / 3f);
                    float r = g == 0 ? 0f : 115f;
                    float gx = b.Ground.X + MathF.Cos(ang) * r, gz = b.Ground.Z + MathF.Sin(ang) * r;
                    float gy = groundAt(gx, gz);
                    var gp = new Vector3(gx, float.IsFinite(gy) ? gy : b.Ground.Y, gz);
                    SpawnStreak(EyeKind.Gas, sky, gp, 0.45f + g * 0.12f,
                        0f, 0f, 0f, 0f, fxKind: 6, spawnGas: true, splitMirv: false, b.ShooterSlot, seed ^ (uint)(g + 17));
                }
                note("The Eye: Orbital Venge Gas canisters inbound!");
                break;
        }
    }

    void StepVengeLaser(World world, Strike s, float dt,
        Action<Vector3, float, float, string, byte> blast,
        Action<Vector3, float, float, string> crush,
        Func<float, float, float> groundAt)
    {
        // Auto-track nearest living hostile (non-player-faction) within 420 u of anchor; otherwise sweep a dramatic scorching spiral!
        Vector3 want = s.Anchor + new Vector3(MathF.Cos(s.Age * 1.15f) * 110f, 0f, MathF.Sin(s.Age * 1.15f) * 110f);
        float bestDist = 420f;
        var table = world.Characters;
        for (int slot = 0; slot < table.Count; slot++)
        {
            var cold = table.Cold(slot);
            if (cold is not { Medical: { Dead: false } }) continue;
            if (s.Faction >= 0 && cold.Faction == s.Faction) continue;
            var cp = table.Next[slot].Position;
            float da = Vector2.Distance(new Vector2(cp.X, cp.Z), new Vector2(s.Anchor.X, s.Anchor.Z));
            if (da > 420f) continue;
            float db = Vector2.Distance(new Vector2(cp.X, cp.Z), new Vector2(s.Ground.X, s.Ground.Z));
            if (db < bestDist)
            {
                bestDist = db;
                want = cp;
            }
        }

        var delta = new Vector2(want.X - s.Ground.X, want.Z - s.Ground.Z);
        float dlen = delta.Length();
        float maxStep = 62f * dt;
        if (dlen > 1f)
        {
            var step = delta * (MathF.Min(dlen, maxStep) / dlen);
            s.Ground.X += step.X;
            s.Ground.Z += step.Y;
        }
        float gy = groundAt(s.Ground.X, s.Ground.Z);
        if (float.IsFinite(gy)) s.Ground.Y = gy + 2f;
        s.SkyOrigin = s.Ground + new Vector3(135f, SkyHeight, -95f);

        s.NextTick -= dt;
        if (s.NextTick <= 0f)
        {
            s.NextTick = 0.22f;
            blast(s.Ground, 80f, 120f, "The Eye orbital laser", 20);
            crush(s.Ground, 95f, 240f, "The Eye orbital laser");
            Counters.Add("eye.laser_tick");
        }
    }

    void SpawnStreak(EyeKind kind, Vector3 start, Vector3 end, float dur, float blastR, float dmg, float crushR, float crushDmg,
        byte fxKind, bool spawnGas, bool splitMirv, int shooterSlot, uint seed)
    {
        if (_streaks.Count >= MaxStreaks) return;
        _streaks.Add(new Streak
        {
            Id = _nextId++, Kind = kind, Start = start, End = end, Duration = dur,
            BlastRadius = blastR, Damage = dmg, CrushRadius = crushR, CrushDamage = crushDmg,
            FxKind = fxKind, SpawnGas = spawnGas, SplitMirv = splitMirv, ShooterSlot = shooterSlot, Seed = seed,
        });
    }

    static float Hash01(uint x)
    {
        x ^= x >> 16; x *= 0x7feb352du; x ^= x >> 15; x *= 0x846ca68bu; x ^= x >> 16;
        return (x & 0xFFFFFFu) / (float)0x1000000u;
    }

    static Vector3 Scatter(uint seed, float radius)
    {
        float a = Hash01(seed) * MathF.PI * 2f;
        float r = MathF.Sqrt(Hash01(seed ^ 0x9e3779b9u)) * radius;
        return new Vector3(MathF.Cos(a) * r, 0f, MathF.Sin(a) * r);
    }

    public EyeView Snapshot()
    {
        var beacons = _beacons.Count == 0 ? [] : _beacons.Select(b =>
            new EyeBeaconView(b.Id, b.Kind, b.Pos, b.Ground, b.InFlight, b.Countdown, b.MaxCountdown)).ToArray();
        var strikes = _strikes.Count == 0 ? [] : _strikes.Select(s =>
        {
            float fadeIn = Math.Clamp(s.Age / 0.22f, 0f, 1f);
            float fadeOut = Math.Clamp((s.Duration - s.Age) / 0.55f, 0f, 1f);
            float power = s.Kind == EyeKind.Laser ? fadeIn * fadeOut : 0f;
            return new EyeStrikeView(s.Id, s.Kind, s.Ground, s.SkyOrigin, s.Age, s.Duration, power, s.Kind == EyeKind.Laser ? 24f : 0f);
        }).ToArray();
        var streaks = _streaks.Count == 0 ? [] : _streaks.Select(k =>
        {
            float u = k.Duration > 0.01f ? Math.Clamp(k.Age / k.Duration, 0f, 1f) : 1f;
            float tailU = MathF.Max(0f, u - 0.32f);
            var from = Vector3.Lerp(k.Start, k.End, tailU);
            var to = Vector3.Lerp(k.Start, k.End, u);
            float rad = k.Kind switch { EyeKind.Mirv => 9f, EyeKind.Precision => 7.5f, EyeKind.Barrage => 5.5f, _ => 4f };
            return new EyeStreakView(k.Id, k.Kind, from, to, rad, 2.2f);
        }).ToArray();
        return new EyeView(beacons, strikes, streaks, [.. _cooldowns]);
    }

    public void Hash(ref StateHasher h)
    {
        h.Add(_beacons.Count);
        foreach (var b in _beacons)
        {
            h.Add(b.Id); h.Add((byte)b.Kind); h.Add(b.Pos); h.Add(b.Countdown); h.Add(b.InFlight);
        }
        h.Add(_strikes.Count);
        foreach (var s in _strikes)
        {
            h.Add(s.Id); h.Add((byte)s.Kind); h.Add(s.Ground); h.Add(s.Age); h.Add(s.FiredCount);
        }
        h.Add(_streaks.Count);
        foreach (var k in _streaks)
        {
            h.Add(k.Id); h.Add((byte)k.Kind); h.Add(k.Age); h.Add(k.End);
        }
        foreach (var cd in _cooldowns) h.Add(cd);
    }
}
