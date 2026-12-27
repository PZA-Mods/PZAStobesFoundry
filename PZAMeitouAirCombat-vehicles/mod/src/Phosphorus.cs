// Stobe's Foundry by PZA: white phosphorus (0.24.0). Author: PZA. Licence: GPLv3 or later.
// Simulation side (serial SlowWorld tick, deterministic, hashed; not saved: it is over in under a minute). The rules are Core/PhosphorRule.cs.
// A carrier shell flies to a point over its target and bursts; its pieces fall on their own arcs; where one lands the ground burns
// (the game's burning rule, as the missile aftermath's fires: armour and race protection count). AirFrame draws it from WpView.
using System.Numerics;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Dialogue;
using Meitou.Simulation.Weather;

namespace PZA.AirCombat.Meitou;

/// <summary>White phosphorus: Ask = "burst" (over At, at once) | "shell" (a carrier from From to over At) | "clear".</summary>
public sealed record WpCommand(string Ask, Vector3 At = default, Vector3 From = default) : SimCommand;

/// <summary>What AirFrame draws: Kind 0 the carrier shell, 1 a falling piece, 2 a burning patch (Age in s, Vel zero).</summary>
public readonly record struct WpView(int Id, byte Kind, Vector3 Pos, Vector3 Vel, float Age);

public sealed class Phosphorus
{
    public const int MaxPieces = 240, MaxPatches = 180, MaxShells = 8, Every = 5, BurnDialogueEvent = 69, ShoutSteps = 48;

    sealed class Piece { public int Id; public Vector3 Pos, Vel; public float Age; }
    sealed class Patch { public int Id; public Vector3 At; public float Age; }
    sealed class Carrier { public int Id; public Vector3 Pos, To; public float Age; }

    readonly List<Piece> _pieces = [];
    readonly List<Patch> _patches = [];
    readonly List<Carrier> _shells = [];
    int _nextId;

    public int Count => _pieces.Count + _patches.Count + _shells.Count;

    public void Command(World world, WpCommand c, Action<string> note, Action<Vector3, byte> fx, Func<float, float, float> ground)
    {
        if (c.Ask == "clear") { note($"white phosphorus: {Clear()} cleared"); return; }
        if (!AirMath.Ok(new Vector3(c.At.X, 0f, c.At.Z))) { note("white phosphorus: needs a place"); return; }
        var over = new Vector3(c.At.X, ground(c.At.X, c.At.Z) + PhosphorRule.BurstHeight, c.At.Z);
        if (!AirMath.Ok(over)) { note("white phosphorus: no ground there"); return; }
        if (c.Ask == "shell" && AirMath.Ok(c.From)) Launch(c.From, over, note, fx);
        else Burst(world, over, note, fx);
    }

    /// <summary>A carrier shell from <paramref name="from"/> to the point <paramref name="over"/> the target, where it bursts.</summary>
    public void Launch(Vector3 from, Vector3 over, Action<string> note, Action<Vector3, byte> fx)
    {
        if (!AirMath.Ok(from) || !AirMath.Ok(over)) return;
        if (_shells.Count >= MaxShells) _shells.RemoveAt(0);
        _shells.Add(new Carrier { Id = ++_nextId, Pos = from, To = over });
        fx(from, 3);
        Counters.Add("wp.shell");
        note($"white phosphorus shell away, {Vector3.Distance(from, over) / 10:0} m to its burst");
    }

    void Burst(World world, Vector3 over, Action<string> note, Action<Vector3, byte> fx)
    {
        uint seed = unchecked((uint)world.Seed * 2246822519u ^ (uint)world.Tick * 3266489917u ^ (uint)_nextId);
        for (int i = 0; i < PhosphorRule.Pieces; i++)
        {
            if (_pieces.Count >= MaxPieces) _pieces.RemoveAt(0);
            _pieces.Add(new Piece { Id = ++_nextId, Pos = over, Vel = PhosphorRule.Launch(i, seed) });
        }
        fx(over, 0);
        Counters.Add("wp.burst");
        note($"white phosphorus burst at {AirSystem.V(over)}: {PhosphorRule.Pieces} burning pieces");
    }

    public void Step(World world, float dt, Action<string> note, Action<Vector3, byte> fx, Func<float, float, float> ground, Action<int>? hurt = null)
    {
        if (Count == 0) return;
        for (int i = _shells.Count - 1; i >= 0; i--)
        {
            var s = _shells[i];
            s.Age += dt;
            var to = s.To - s.Pos;
            float left = to.Length(), go = PhosphorRule.ShellSpeed * dt;
            if (left <= go || s.Age > PhosphorRule.MaxFlight || !AirMath.Ok(s.Pos))
            {
                _shells.RemoveAt(i);
                Burst(world, s.To, note, fx);
            }
            else s.Pos += to / left * go;
        }
        int landed = 0;
        for (int i = _pieces.Count - 1; i >= 0; i--)
        {
            var p = _pieces[i];
            p.Age += dt;
            (p.Pos, p.Vel) = PhosphorRule.Fly(p.Pos, p.Vel, dt);
            if (!AirMath.Ok(p.Pos) || p.Age > PhosphorRule.MaxFlight) { _pieces.RemoveAt(i); Counters.Add("wp.piece_lost"); continue; }
            float g = ground(p.Pos.X, p.Pos.Z);
            if (p.Pos.Y > g) continue;
            _pieces.RemoveAt(i);
            if (_patches.Count >= MaxPatches) _patches.RemoveAt(0);
            _patches.Add(new Patch { Id = p.Id, At = new Vector3(p.Pos.X, g, p.Pos.Z) });
            landed++;
        }
        if (landed > 0)
        {
            Counters.Add("wp.patch", landed);
            if (_pieces.Count == 0) note($"white phosphorus: {_patches.Count} patches burning");
        }
        for (int i = _patches.Count - 1; i >= 0; i--)
        {
            _patches[i].Age += dt;
            if (_patches[i].Age >= PhosphorRule.PatchLife) _patches.RemoveAt(i);
        }
        if (_patches.Count == 0 || world.Tick % Every != 0) return;
        float step = world.TickSeconds * Every;
        var table = world.Characters;
        for (int i = 0; i < table.HighWater; i++)
        {
            if (!table.Next[i].Alive || table.Cold(i) is not { Medical: { Dead: false } medical } cold || cold.Race is not { } race) continue;
            if (race.ImmuneTo(WeatherAffecting.Burning)) continue;
            var at = table.Next[i].Position;
            float burn = 0f;
            foreach (var p in _patches)
                if (PhosphorRule.In(p.At, at)) burn = MathF.Max(burn, PhosphorRule.Burn(p.Age) * PhosphorRule.BurnStrength);
            if (!(burn > 0f)) continue;
            float protection = WeatherSystem.Protection(cold, WeatherAffecting.Burning);
            if (medical.Burning(step * burn, protection))
            {
                cold.WeatherNotice = WeatherNotice.Burning;
                cold.WeatherNoticeProtection = protection;
                if ((world.Tick / Every + i * 7) % ShoutSteps == 0)
                    world.Defer(new DialogueEvent(table.IdOf(i), CharacterId.None, BurnDialogueEvent, null) { Tick = world.Tick + 1 });
                hurt?.Invoke(i);   // 0.30.0: the kill count
                Counters.Add("wp.burned");
            }
            else Counters.Add("wp.touched");
        }
    }

    public WpView[] Views() => Count == 0 ? [] :
    [
        .. _shells.Select(s => new WpView(s.Id, 0, s.Pos, Vector3.Normalize(s.To - s.Pos) * PhosphorRule.ShellSpeed, s.Age)),
        .. _pieces.Select(p => new WpView(p.Id, 1, p.Pos, p.Vel, p.Age)),
        .. _patches.Select(p => new WpView(p.Id, 2, p.At, Vector3.Zero, p.Age)),
    ];

    public int Clear()
    {
        int n = Count;
        _pieces.Clear(); _patches.Clear(); _shells.Clear();
        return n;
    }

    public void Hash(ref StateHasher h)
    {
        h.Add(_shells.Count); h.Add(_pieces.Count); h.Add(_patches.Count);
        foreach (var s in _shells) { h.Add(s.Id); h.Add(s.Pos); }
        foreach (var p in _pieces) { h.Add(p.Id); h.Add(p.Pos); }
        foreach (var p in _patches) { h.Add(p.Id); h.Add(p.At); h.Add(p.Age); }
    }
}
