// Stobe's Foundry by PZA: the chemical warhead's poison cloud (0.17.16). Author: PZA. Licence: GPLv3 or later.
// User 2026-12-13 ("chemical weapons when?" from the Meitou server; the user: "Interesting because poison clouds exist in the game"): a gas
// missile bursts small and leaves a cloud that spreads, settles and thins over Life seconds. Inside it, every few ticks, a character takes the
// game's own poison gas (MedicalState.Gas, the weather system's rule: blunt damage to the torso, halved while out cold, less by the armour's
// gas protection, WeatherSystem.Protection), and its weather notice says so; a race immune to gas (fishmen, robots, skeletons) and the
// animals the weather leaves alone are left alone too. World side (serial slow world, hashed, not saved: a cloud lasts minutes).
using System.Numerics;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Dialogue;
using Meitou.Simulation.Weather;

namespace PZA.AirCombat.Meitou;

/// <summary>A poison cloud as the frame sees it: where, how old (s), how wide and high (u), how strong (the game's gas strength).</summary>
public readonly record struct GasView(int Id, Vector3 At, float Age, float Radius, float Height, float Strength);

/// <summary>The cloud's shape over its life (pure: the fuzz checks it).</summary>
public static class GasRule
{
    public const float Life = 150f, StartRadius = 300f, EndRadius = 700f, SpreadTau = 25f, StartHeight = 350f, EndHeight = 180f;
    /// <summary>The game's gas strength at the start (weaponized: heavier than a Black Desert cloud) and how it thins.</summary>
    public const float StartStrength = 8f, FadeIn = 3f;
    public const int MaxClouds = 4;

    public static float Radius(float age) => StartRadius + (EndRadius - StartRadius) * (1f - MathF.Exp(-MathF.Max(0f, age) / SpreadTau));
    public static float Height(float age) => EndHeight + (StartHeight - EndHeight) * MathF.Exp(-MathF.Max(0f, age) / SpreadTau);

    /// <summary>The strength at <paramref name="age"/>: in over FadeIn, thinning linearly with the spread, gone at Life.</summary>
    public static float Strength(float age)
    {
        if (!(age >= 0f) || age >= Life) return 0f;
        float spread = StartRadius / Radius(age);
        return StartStrength * MathF.Min(1f, age / FadeIn) * spread * MathF.Min(1f, (Life - age) / 30f);
    }

    /// <summary>Whether <paramref name="p"/> is inside a cloud at <paramref name="at"/> of that age (a cylinder from 2 m under its foot).</summary>
    public static bool Inside(Vector3 at, float age, Vector3 p)
    {
        if (!AirMath.Ok(at) || !AirMath.Ok(p)) return false;
        float dx = p.X - at.X, dz = p.Z - at.Z, r = Radius(age);
        return dx * dx + dz * dz <= r * r && p.Y >= at.Y - 20f && p.Y <= at.Y + Height(age);
    }
}

public sealed class GasClouds
{
    /// <summary>Damage every this many ticks (the weather system's own pace); dialogue event 65 (EV_GAS) every ~8 s.</summary>
    public const int Every = 5, GasDialogueEvent = 65, ShoutSteps = 48;

    sealed class Cloud { public int Id; public Vector3 At; public long Born; }
    readonly List<Cloud> _clouds = [];
    int _next;

    public void Add(World world, Vector3 at, string what, Action<string> note)
    {
        if (!AirMath.Ok(at)) return;
        if (_clouds.Count >= GasRule.MaxClouds) _clouds.RemoveAt(0);
        _clouds.Add(new Cloud { Id = ++_next, At = at, Born = world.Tick });
        Counters.Add("gas.cloud");
        note($"gas: {what} left a poison cloud at {AirSystem.V(at)} ({GasRule.Life / 60:0.#} minutes)");
    }

    public void Step(World world, Action<int>? hurt = null)
    {
        if (_clouds.Count == 0) return;
        _clouds.RemoveAll(c => (world.Tick - c.Born) * world.TickSeconds >= GasRule.Life);
        if (_clouds.Count == 0 || world.Tick % Every != 0) return;
        var constants = world.SystemOf<WeatherSystem>()?.Constants;
        if (constants is null) { Counters.Add("gas.no_weather"); return; }
        float dt = world.TickSeconds * Every;
        var table = world.Characters;
        for (int s = 0; s < table.HighWater; s++)
        {
            if (!table.Next[s].Alive || table.Cold(s) is not { Medical: { Dead: false } medical } cold || cold.Race is not { } race) continue;
            if (race.ImmuneTo(WeatherAffecting.Gas) || global::Meitou.Simulation.Factions.SquadRegistry.IsAnimal(cold)) continue;
            var p = table.Next[s].Position;
            float strength = 0f;
            foreach (var c in _clouds)
            {
                float age = (world.Tick - c.Born) * world.TickSeconds;
                if (GasRule.Inside(c.At, age, p)) strength = MathF.Max(strength, GasRule.Strength(age));
            }
            if (!(strength > 0f)) continue;
            float protection = WeatherSystem.Protection(cold, WeatherAffecting.Gas);
            if (medical.Gas(dt * strength, protection, constants))
            {
                cold.WeatherNotice = WeatherNotice.Gas;
                cold.WeatherNoticeProtection = protection;
                if ((world.Tick / Every + s * 7) % ShoutSteps == 0)
                    world.Defer(new DialogueEvent(table.IdOf(s), CharacterId.None, GasDialogueEvent, null) { Tick = world.Tick + 1 });
                hurt?.Invoke(s);   // 0.30.0: the kill count
                Counters.Add("gas.hurt");
            }
            else Counters.Add("gas.touched");
        }
    }

    public GasView[] Views(World world) => [.. _clouds.Select(c =>
    {
        float age = (world.Tick - c.Born) * world.TickSeconds;
        return new GasView(c.Id, c.At, age, GasRule.Radius(age), GasRule.Height(age), GasRule.Strength(age));
    })];

    public int Clear()
    {
        int n = _clouds.Count;
        _clouds.Clear();
        return n;
    }

    public void Hash(ref StateHasher h)
    {
        h.Add(_next);
        h.Add(_clouds.Count);
        foreach (var c in _clouds) { h.Add(c.Id); h.Add(c.At); h.Add(c.Born); }
    }
}

/// <summary>
/// 0.17.22: burn damage for the ballistic missile aftermath's smouldering fires (Aftermath.FireAt). Uses the game's own burning weather
/// rule (MedicalState.Burning + WeatherAffecting.Burning protection + WeatherNotice.Burning) so characters running through the flames
/// actually take burn damage, mitigated by burn-resistant armour and race immunities. Hashed, not saved (lasts FireLife = 4 min).
/// </summary>
public sealed class AftermathFires
{
    public const int Every = 5, MaxSites = 2, BurnDialogueEvent = 69, ShoutSteps = 48;

    sealed class Site { public Vector3 At; public long Born; }
    readonly List<Site> _sites = [];

    public void Add(World world, Vector3 at)
    {
        if (!AirMath.Ok(at)) return;
        if (_sites.Count >= MaxSites) _sites.RemoveAt(0);
        _sites.Add(new Site { At = at, Born = world.Tick });
        Counters.Add("aftermath.fire_site");
    }

    public void Step(World world, Action<int>? hurt = null)
    {
        if (_sites.Count == 0) return;
        _sites.RemoveAll(s => (world.Tick - s.Born) * world.TickSeconds >= Aftermath.FireLife);
        if (_sites.Count == 0 || world.Tick % Every != 0) return;
        float dt = world.TickSeconds * Every;
        var table = world.Characters;
        for (int i = 0; i < table.HighWater; i++)
        {
            if (!table.Next[i].Alive || table.Cold(i) is not { Medical: { Dead: false } medical } cold || cold.Race is not { } race) continue;
            if (race.ImmuneTo(WeatherAffecting.Burning)) continue;
            var p = table.Next[i].Position;
            float burn = 0f;
            foreach (var site in _sites)
            {
                float age = (world.Tick - site.Born) * world.TickSeconds;
                if (Aftermath.InFire(site.At, age, p)) burn = MathF.Max(burn, Aftermath.FireBurn(age) * Aftermath.FireBurnStrength);
            }
            if (!(burn > 0f)) continue;
            float protection = WeatherSystem.Protection(cold, WeatherAffecting.Burning);
            if (medical.Burning(dt * burn, protection))
            {
                cold.WeatherNotice = WeatherNotice.Burning;
                cold.WeatherNoticeProtection = protection;
                if ((world.Tick / Every + i * 7) % ShoutSteps == 0)
                    world.Defer(new DialogueEvent(table.IdOf(i), CharacterId.None, BurnDialogueEvent, null) { Tick = world.Tick + 1 });
                hurt?.Invoke(i);
                Counters.Add("aftermath.fire_hurt");
            }
            else Counters.Add("aftermath.fire_touched");
        }
    }

    public int Clear()
    {
        int n = _sites.Count;
        _sites.Clear();
        return n;
    }

    public void Hash(ref StateHasher h)
    {
        h.Add(_sites.Count);
        foreach (var s in _sites) { h.Add(s.At); h.Add(s.Born); }
    }
}
