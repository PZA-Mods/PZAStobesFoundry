// Stobe's Foundry by PZA: missile silos and the ballistic missiles they launch (0.17.0). Author: PZA. Licence: GPLv3 or later.
// User 2026-12-13 (through mission control): a ballistic missile launched across the map from a silo, followed by the camera all the way;
// NarkOS's terminal launches it through MissileApi (the contract agreed with the NarkOS session: SiloCount, Silo, CanLaunch, Launch, Status).
// - a silo is placed like a gun (the ground's right-click, "air silo x z"), owned by the placer's faction; "Take the silo down" removes it;
// - a launch (SiloCommand "launch": the silo, the target, the missile id MissileApi gave) opens the hatch for Ballistic.PrepareSeconds, then
//   the missile flies the closed-form arc (Ballistic.At) and bursts on the target: a city-scale blast (one huge, six big around it), in the
//   name of no one (a missile from the sky has no shooter in reach); the silo reloads for Ballistic.ReloadSeconds;
// - in flight it is a Dot (a heavy round, the player's), so the shell camera and PZA's Director's Kit follow it the whole way;
// - silos are saved; missiles in flight are not (a load marks them failed for MissileApi.Status).
using System.Numerics;
using Meitou.Simulation;

namespace PZA.AirCombat.Meitou;

/// <summary>Place a silo (At, Yaw), take one down (Silo), or launch from one (Silo, At = the target, Missile = MissileApi's id).</summary>
public sealed record SiloCommand(string Ask, int Silo = 0, Vector3 At = default, float Yaw = 0, int Missile = 0, CharacterId Placer = default) : SimCommand
{
    /// <summary>0.17.16: a chemical warhead (a small burst and a poison cloud, no mushroom).</summary>
    public bool Gas { get; init; }
    /// <summary>0.17.29: a MIRV bus that splits at apogee into multiple independent reentry warheads.</summary>
    public bool Mirv { get; init; }
}

/// <summary>A silo as the frame and MissileApi see it: its hatch's opening (0 shut, 1 open) and whether the missile is still in it.</summary>
public readonly record struct SiloView(int Id, Vector3 At, float Yaw, int Faction, float Reload, float Hatch, bool Loaded)
{
    /// <summary>0.46.0: the carrier's own hatch (Core\ShipGuns.cs): smaller, and so is its missile.</summary>
    public bool OnShip => ShipGuns.IsSilo(Id);
}

/// <summary>A ballistic missile as MissileApi sees it: state 1 preparing, 2 in flight, 3 impacted, 4 failed.</summary>
public readonly record struct BallisticView(int Id, int Silo, int State, Vector3 Position, Vector3 Velocity, Vector3 Target, float SecondsToImpact, long Dot);

public sealed class Silos
{
    public const int MaxSilos = 8;
    /// <summary>How long a finished missile stays readable (s).</summary>
    public const float KeepFinished = 60f;
    /// <summary>The blast: the huge one at the target and the six big ones in a ring round it (radius, damage, ring's distance; u).</summary>
    public const float MainRadius = 600f, MainDamage = 420f, RingRadius = 220f, RingDamage = 220f, RingAt = 300f;

    sealed class Silo
    {
        public int Id, Faction = -1;
        public Vector3 At;
        public float Yaw, Reload;
    }

    /// <summary>0.17.16: the gas warhead's burst (u, damage at its middle).</summary>
    public const float GasBurstRadius = 120f, GasBurstDamage = 25f;
    /// <summary>0.17.27: ballistic missile air-defense intercept hitbox (u) and hit points (flak / SAMs).</summary>
    public const float InterceptSize = 75f, MissileHealth = 80f, MirvChildHealth = 45f;
    /// <summary>0.17.29: MIRV warhead count, target spread (u), and arrival stagger per warhead (s).</summary>
    public const int MirvCount = 4;
    public const float MirvSpread = 450f, MirvStagger = 0.4f;

    sealed class Missile
    {
        public int Id, Silo, State = 1, Faction = -1;
        public long Dot;
        public Vector3 From, Target;
        public float Age, Flight = float.NaN, Done, Health = MissileHealth;
        public byte Round = 4;   // 4 = silo ICBM (10x), 5 = Behemoth palm missile (2.5x)
        public bool Gas, Mirv, Child, Split, AirDrop;
    }

    readonly List<Silo> _silos = [];
    readonly List<Missile> _missiles = [];
    int _next;

    public void Command(World world, SiloCommand c, Func<long> nextDot, Action<string> note)
    {
        switch (c.Ask)
        {
            case "place":
            {
                if (Placed >= MaxSilos) { note("silo refused: too many silos"); return; }
                var at = c.At;
                if (!AirMath.Ok(new Vector3(at.X, 0, at.Z))) { note("silo refused: not a place"); return; }
                at.Y = world.Walkability.GroundHeight(at.X, at.Z, float.IsFinite(at.Y) ? at.Y + 200f : 100000f);
                if (!float.IsFinite(at.Y)) { note("silo refused: no ground there"); return; }
                int faction = !c.Placer.IsNone && world.Characters.TryResolveNext(c.Placer, out int ps) ? world.Characters.Cold(ps)?.Faction ?? world.Player.Faction : world.Player.Faction;
                _silos.Add(new Silo { Id = ++_next, At = at, Yaw = float.IsFinite(c.Yaw) ? c.Yaw : 0, Faction = faction });
                Counters.Add("silo.placed");
                note($"silo {_next} placed at {AirSystem.V(at)}, faction {faction}");
                return;
            }
            case "remove":
            {
                if (ShipGuns.IsSilo(c.Silo)) { Counters.Add("silo.remove_ship"); note("silo not taken down: it belongs to the carrier"); return; }
                int n = _silos.RemoveAll(s => s.Id == c.Silo);
                foreach (var m in _missiles) if (m.Silo == c.Silo && m.State == 1) (m.State, m.Done) = (4, 0f);
                note(n > 0 ? $"silo {c.Silo} taken down" : $"no silo {c.Silo}");
                return;
            }
            case "launch":
            {
                var silo = _silos.Find(s => s.Id == c.Silo);
                if (silo is null) { Failed(c.Missile, c.Silo, c.At, "no such silo", note); return; }
                var target = c.At;
                target.Y = world.Walkability.GroundHeight(target.X, target.Z, 100000f);
                if (!float.IsFinite(target.Y)) target.Y = silo.At.Y;
                if (Ballistic.Refusal(silo.At, target, silo.Reload, InFlight) is { } why) { Failed(c.Missile, c.Silo, target, why, note); return; }
                silo.Reload = Ballistic.ReloadSeconds;
                _missiles.Add(new Missile { Id = c.Missile, Silo = silo.Id, Faction = silo.Faction, From = silo.At - new Vector3(0, ShipGuns.IsSilo(silo.Id) ? ShipDepth : 40f, 0), Target = target, Gas = c.Gas, Mirv = c.Mirv });
                Counters.Add(c.Mirv ? "silo.launch_mirv" : "silo.launch");
                note($"silo {silo.Id}: {(c.Mirv ? "MIRV " : "")}missile {c.Missile} launching at {AirSystem.V(target)}, {Ballistic.Range(silo.At, target) / 10:0} m off, "
                     + $"{Ballistic.FlightSeconds(Ballistic.Range(silo.At, target)):0} s of flight");
                return;
            }
        }
    }

    /// <summary>Immediate ballistic launch from an arbitrary world point (e.g. a Behemoth's raised palm) — skips silo hatch prep and
    /// gives ShellCam / Director's Kit a live Dot to follow all the way across the map to impact. Supports MIRV apogee split!</summary>
    public bool LaunchFrom(World world, Vector3 from, Vector3 target, Func<long> nextDot, Action<Vector3, byte> fx, Action<string> note, string label, bool mirv = true)
    {
        if (!AirMath.Ok(from) || !AirMath.Ok(new Vector3(target.X, 0f, target.Z))) { note($"{label}: bad coordinates"); return false; }
        target.Y = world.Walkability.GroundHeight(target.X, target.Z, 100000f);
        if (!float.IsFinite(target.Y)) target.Y = from.Y;
        float range = Ballistic.Range(from, target);
        float flight = Ballistic.FlightSeconds(range);
        long dot = nextDot();
        int mid = (int)(dot & 0x7FFFFFFF);
        // Start State=2 immediately with 0.55 s ignition spool-up (t < 0 clamped at palm) so ShellCam locks onto the palm BEFORE vertical liftoff!
        _missiles.Add(new Missile { Id = mid, Silo = 0, State = 2, Dot = dot, From = from, Target = target, Age = Ballistic.PrepareSeconds - 0.55f, Flight = flight, Round = 5, Mirv = mirv, AirDrop = false });
        fx(from, 17);
        Counters.Add(mirv ? "behemoth.strike_mirv" : "behemoth.strike");
        note($"{label}: {(mirv ? "MIRV " : "")}ballistic missile {mid} launched at {AirSystem.V(target)} ({range / 10:0} m off, {flight:0} s flight)");
        return true;
    }

    /// <summary>0.46.0: how far under her deck the carrier's missile stands when its engine lights, u (its nose is out of the hatch by then).</summary>
    public const float ShipDepth = 20f;

    /// <summary>The placed silos: the carrier's own does not count to MaxSilos.</summary>
    int Placed => _silos.Count(s => !ShipGuns.IsSilo(s.Id));

    /// <summary>0.46.0: each step: the carrier's hatch is on her deck, the player's, and nowhere without her (a missile still waiting in it goes with her). A save keeps its reload.</summary>
    public void Fit(Deck? ship, int faction, Action<string> note)
    {
        var s = _silos.Find(x => ShipGuns.IsSilo(x.Id));
        if (ship is null)
        {
            if (s is null) return;
            _silos.Remove(s);
            foreach (var m in _missiles) if (ShipGuns.IsSilo(m.Silo) && m.State == 1) (m.State, m.Done) = (4, 0f);
            Counters.Add("ship.silo_gone");
            note("the carrier's missile hatch went with her");
            return;
        }
        if (s is null)
        {
            _silos.Add(s = new Silo { Id = ShipGuns.SiloId });
            Counters.Add("ship.silo");
            note($"ship {ship.Id}: a missile hatch on her deck");
        }
        (s.At, s.Yaw, s.Faction) = (ship.Place(ShipGuns.Hatch), (float)ship.Yaw, faction);
    }

    int InFlight => _missiles.Count(m => !m.Child && m.State is 1 or 2);

    static Vector3 PosOf(Missile m, float t)
    {
        if (m.Child || m.AirDrop) return Ballistic.ReentryAt(m.From, m.Target, MathF.Max(0f, t), m.Flight);
        // Behemoth palm launch (Round 5): gentler cubic liftoff ramp over BoostSeconds so ShellCam never falls behind on vertical ignition!
        if (m.Round == 5 && t <= Ballistic.BoostSeconds)
        {
            float k = Math.Clamp(t / Ballistic.BoostSeconds, 0f, 1f);
            return m.From + new Vector3(0f, Ballistic.BoostHeight * k * k * k, 0f);
        }
        return Ballistic.At(m.From, m.Target, MathF.Max(0f, t));
    }

    static Vector3 VelOf(Missile m, float t)
    {
        if (m.Child || m.AirDrop) return Ballistic.ReentryVelocity(m.From, m.Target, MathF.Max(0f, t), m.Flight);
        if (m.Round == 5 && t <= 0.1f) return new Vector3(0f, 25f, 0f);   // upright heading during palm ignition spool-up
        if (m.Round == 5 && t <= Ballistic.BoostSeconds)
        {
            float k = Math.Clamp(t / Ballistic.BoostSeconds, 0f, 1f);
            return new Vector3(0f, MathF.Max(25f, 3f * Ballistic.BoostHeight * k * k / Ballistic.BoostSeconds), 0f);
        }
        return Ballistic.Velocity(m.From, m.Target, MathF.Max(0f, t));
    }
    static float FlightTime(Missile m) => (m.Child || m.AirDrop) ? m.Age : m.Age - Ballistic.PrepareSeconds;

    /// <summary>0.17.12 (admin "air clear" / "air off"): the missiles preparing or flying are dropped (no impact); the silos stay. How many.</summary>
    public int ClearFlying() => _missiles.RemoveAll(m => m.State is 1 or 2);

    void Failed(int id, int silo, Vector3 target, string why, Action<string> note)
    {
        if (id > 0) _missiles.Add(new Missile { Id = id, Silo = silo, Target = target, State = 4 });
        Counters.Add("silo.refused");
        note($"silo {silo}: launch refused: {why}");
    }

    /// <summary>One tick: silos reload; missiles open their hatch, fly, and burst (through <paramref name="blast"/>: at, radius, damage, what,
    /// effect kind); finished ones are kept KeepFinished seconds for MissileApi.Status.</summary>
    public void Step(float dt, Func<long> nextDot, Action<Vector3, float, float, string, byte> blast, Action<Vector3, byte> fx, Action<string> note,
        Func<Vector3, string>? nearestTown = null, Action<Vector3, string>? gas = null, Func<float, float, float>? groundAt = null)
    {
        foreach (var s in _silos) if (s.Reload > 0) s.Reload = MathF.Max(0f, s.Reload - dt);
        var spawned = new List<Missile>();
        foreach (var m in _missiles)
        {
            if (m.State is 3 or 4) { m.Done += dt; continue; }
            m.Age += dt;
            if (m.State == 1)
            {
                if (m.Age < Ballistic.PrepareSeconds) continue;
                m.State = 2;
                m.Dot = nextDot();   // a shot number taken at lift-off, newer than any shot seen before it: the shell camera takes it
                m.Flight = Ballistic.FlightSeconds(Ballistic.Range(m.From, m.Target));
                fx(m.From + new Vector3(0, ShipGuns.IsSilo(m.Silo) ? ShipDepth : 40f, 0), 17);
                Counters.Add("silo.lift_off");
                note($"missile {m.Id}: lift-off");
            }
            float t = FlightTime(m);
            // 0.17.29: MIRV bus separation at apogee (~48% along the arc, or 40% along a downward air-drop dive): splits into MirvCount reentry vehicles
            float splitAt = m.AirDrop ? m.Flight * 0.40f : Ballistic.BoostSeconds + (m.Flight - Ballistic.BoostSeconds) * 0.48f;
            if (m.Mirv && !m.Child && !m.Split && (m.AirDrop || m.Flight > Ballistic.BoostSeconds) && t >= splitAt)
            {
                m.Split = true;
                m.State = 3;
                m.Done = 0f;
                var busPos = PosOf(m, t);
                float left = MathF.Max(2.5f, m.Flight - t);
                fx(busPos, 1);   // staging flash in the upper sky
                var targets = Ballistic.MirvTargets(m.Target, MirvCount, MirvSpread);
                for (int k = 0; k < targets.Length; k++)
                {
                    var tgt = targets[k];
                    if (groundAt is not null) { float gy = groundAt(tgt.X, tgt.Z); if (float.IsFinite(gy)) tgt.Y = gy; }
                    spawned.Add(new Missile
                    {
                        Id = m.Id * 100 + k + 1,
                        Silo = m.Silo,
                        State = 2,
                        Faction = m.Faction,
                        Dot = nextDot(),
                        From = busPos,
                        Target = tgt,
                        Age = 0f,
                        Flight = left + k * MirvStagger,
                        Health = MirvChildHealth,
                        Round = m.Round,
                        Child = true,
                    });
                }
                Counters.Add("silo.mirv_split");
                note($"MIRV missile {m.Id}: separated at apogee ({busPos.Y / 10:0} m) into {targets.Length} reentry warheads!");
                continue;
            }
            if (t < m.Flight) continue;
            m.State = 3;
            Counters.Add("silo.impact");
            note($"{(m.Child ? "MIRV warhead" : "missile")} {m.Id}: impact at {AirSystem.V(m.Target)}{(nearestTown?.Invoke(m.Target) is { } town ? ", " + town : "")}");
            if (m.Gas)
            {
                // 0.17.16: the chemical warhead: a small burst that opens the canisters, then the cloud (no mushroom, no ring)
                blast(m.Target, GasBurstRadius, GasBurstDamage, $"missile {m.Id} (gas)", 6);
                gas?.Invoke(m.Target, $"missile {m.Id}");
                continue;
            }
            float rScale = m.Child ? 0.78f : 1f, dScale = m.Child ? 0.85f : 1f;
            blast(m.Target, MainRadius * rScale, MainDamage * dScale, $"missile {m.Id}", 16);
        }
        if (spawned.Count > 0) _missiles.AddRange(spawned);
        _missiles.RemoveAll(m => m.State is 3 or 4 && m.Done > KeepFinished);
    }

    /// <summary>The in-flight missiles as dots (heavy rounds, the player's, the camera's to follow).</summary>
    /// <summary>0.17.27: in-flight ballistic missiles for flak and SAM air-defense tracking.</summary>
    public IEnumerable<(int Id, Vector3 At, Vector3 Vel, Vector3 Target, int Faction)> Flying()
    {
        foreach (var m in _missiles)
        {
            if (m.State != 2) continue;
            float t = FlightTime(m);
            yield return (m.Id, PosOf(m, t), VelOf(m, t), m.Target, m.Faction);
        }
    }

    /// <summary>0.17.27: position and velocity of in-flight ballistic missile <paramref name="id"/> (for flak lead and SAM homing).</summary>
    public bool Where(int id, out Vector3 at, out Vector3 vel)
    {
        (at, vel) = (default, default);
        var m = _missiles.Find(x => x.Id == id && x.State == 2);
        if (m is null) return false;
        float t = FlightTime(m);
        at = PosOf(m, t);
        vel = VelOf(m, t);
        return AirMath.Ok(at);
    }

    /// <summary>0.17.27: flak airbursts and SAMs can intercept in-flight ballistic missiles mid-air (Iron Dome).</summary>
    public void Hit(Vector3 at, float radius, float damage, string what, Action<Vector3, byte> fx, Action<string> note, Action<bool, string, string[]> say, Action<Vector3, bool, string>? airburst = null)
    {
        if (!AirMath.Ok(at) || !(radius > 0f) || !(damage > 0f)) return;
        foreach (var m in _missiles)
        {
            if (m.State != 2) continue;
            float t = FlightTime(m);
            var pos = PosOf(m, t);
            float dist = Vector3.Distance(pos, at);
            if (dist > radius + InterceptSize) continue;
            float loss = damage * AirMath.Falloff(MathF.Max(0f, dist - InterceptSize), radius);
            if (!(loss > 0f)) continue;
            m.Health -= loss;
            Counters.Add("silo.missile_hit");
            note($"{(m.Child ? "MIRV warhead" : "ballistic missile")} {m.Id}: hit in flight by {what} ({dist / 10:0.0} m off, {loss:0} dmg, {MathF.Max(0f, m.Health):0} hp left)");
            if (m.Health <= 0f)
            {
                m.State = 4;
                m.Done = 0f;
                fx(pos, 18);   // 0.17.28: massive high-altitude warhead sky airburst (flash, 320 m shock dome, delayed thunder)
                airburst?.Invoke(pos, m.Gas, $"{(m.Child ? "MIRV warhead" : "ballistic missile")} {m.Id} (airburst)");
                Counters.Add("silo.intercepted");
                note($"{(m.Child ? "MIRV warhead" : "ballistic missile")} {m.Id}: INTERCEPTED in mid-air by {what} at {AirSystem.V(pos)}!");
                say(false, m.Child ? "MIRV warhead intercepted!" : "Ballistic missile intercepted!", []);
            }
        }
    }

    public IEnumerable<Dot> Dots()
    {
        foreach (var m in _missiles)
        {
            if (m.State != 2) continue;
            float t = FlightTime(m);
            yield return new Dot((int)m.Dot, PosOf(m, t), VelOf(m, t), 2)
            {
                Player = true, Eta = MathF.Max(0f, m.Flight - t), Round = m.Round, Small = ShipGuns.IsSilo(m.Silo),
            };
        }
    }

    public SiloView[] Views() => [.. _silos.Select(s =>
    {
        var m = _missiles.FirstOrDefault(x => !x.Child && x.Silo == s.Id && x.State is 1 or 2);
        float hatch = m is null ? 0f : m.State == 1 ? Math.Clamp(m.Age / Ballistic.PrepareSeconds, 0f, 1f) : 1f;
        return new SiloView(s.Id, s.At, s.Yaw, s.Faction, s.Reload, hatch, m is not { State: 2 });
    })];

    public BallisticView[] Ballistics() => [.. _missiles.Select(m =>
    {
        float t = FlightTime(m);
        var at = m.State == 2 ? PosOf(m, t) : m.State == 3 ? m.Target : m.From;
        var vel = m.State == 2 ? VelOf(m, t) : Vector3.Zero;
        float left = m.State == 1 ? Ballistic.PrepareSeconds - m.Age + Ballistic.FlightSeconds(Ballistic.Range(m.From, m.Target))
            : m.State == 2 ? MathF.Max(0f, m.Flight - t) : 0f;
        return new BallisticView(m.Id, m.Silo, m.State, at, vel, m.Target, left, m.Dot);
    })];

    public void Hash(ref StateHasher h)
    {
        h.Add(_next); h.Add(_silos.Count);
        foreach (var s in _silos) { h.Add(s.Id); h.Add(s.At); h.Add(s.Yaw); h.Add(s.Faction); h.Add(s.Reload); }
        h.Add(_missiles.Count);
        foreach (var m in _missiles) { h.Add(m.Id); h.Add(m.Silo); h.Add(m.State); h.Add(m.Faction); h.Add(m.Age); h.Add(m.Done); h.Add(m.Health); h.Add(m.Target); h.Add(m.Mirv); h.Add(m.Child); h.Add(m.Split); }
    }

    /// <summary>The save: version 1, the next id, then each silo's id, place, yaw, faction and reload. Missiles in flight are not kept.</summary>
    public void Write(BinaryWriter w)
    {
        w.Write(1);
        w.Write(_next);
        w.Write(_silos.Count);
        foreach (var s in _silos) { w.Write(s.Id); w.Write(s.At.X); w.Write(s.At.Y); w.Write(s.At.Z); w.Write(s.Yaw); w.Write(s.Faction); w.Write(s.Reload); }
    }

    /// <summary>Reads what Write wrote; nothing there (an older save) is no silos; bad entries are dropped, never thrown.</summary>
    public string? Read(BinaryReader r)
    {
        _silos.Clear();
        _missiles.Clear();
        _next = 0;
        try
        {
            if (r.BaseStream.CanSeek && r.BaseStream.Position >= r.BaseStream.Length) return null;
            if (r.ReadInt32() != 1) return "unknown version";
            int next = r.ReadInt32(), n = r.ReadInt32();
            if (n < 0 || n > MaxSilos + 1) return $"bad count {n}";
            for (int i = 0; i < n; i++)
            {
                var s = new Silo { Id = r.ReadInt32(), At = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()), Yaw = r.ReadSingle(), Faction = r.ReadInt32(), Reload = r.ReadSingle() };
                if (AirMath.Ok(s.At) && s.Id > 0 && !_silos.Any(o => o.Id == s.Id) && (ShipGuns.IsSilo(s.Id) || Placed < MaxSilos)) { s.Reload = float.IsFinite(s.Reload) ? Math.Clamp(s.Reload, 0f, Ballistic.ReloadSeconds) : 0f; _silos.Add(s); }
            }
            _next = Math.Max(next, _silos.Where(s => !ShipGuns.IsSilo(s.Id)).Select(s => s.Id).DefaultIfEmpty(0).Max());
            return null;
        }
        catch (EndOfStreamException) { return null; }
        catch (Exception e) { return e.GetType().Name; }
    }
}
