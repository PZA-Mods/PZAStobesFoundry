// Stobe's Foundry by PZA: Guerilla Smoke Grenades (White concealment, Red ambush/target signal, Green LZ signal)
// and Scrap RPG command types. Author: PZA. Licence: GPLv3 or later.
// Simulation side (serial SlowWorld tick, deterministic, hashed). Renders in AirFrame from SmokeView snapshots.
using System.Numerics;
using Meitou.Simulation;

namespace PZA.AirCombat.Meitou;

/// <summary>Shoulder-fired anti-armor Scrap RPG command: shoots from Shooter's shoulder toward At with backblast.</summary>
public sealed record RpgCommand(Vector3 At, CharacterId Shooter = default) : SimCommand;

/// <summary>Smoke grenade command: Ask = "throw" | "clear", Color = 0 (White tactical), 1 (Red signal), 2 (Green LZ).</summary>
public sealed record SmokeCommand(string Ask, Vector3 At = default, byte Color = 0, CharacterId Thrower = default) : SimCommand;

/// <summary>One active smoke grenade cloud as AirFrame sees it.</summary>
public readonly record struct SmokeView(int Id, Vector3 At, float Radius, float Strength, byte Color);

public sealed class SmokeClouds
{
    public const int MaxClouds = 12;
    public const float FuseSeconds = 0.45f;
    public const float BloomSeconds = 2.5f;
    public const float LifeSeconds = 28f;
    public const float FadeSeconds = 6f;
    public const float CloudRadius = 95f;

    sealed class Cloud
    {
        public int Id;
        public Vector3 At;
        public byte Color;
        public float Age;
        public bool Popped;
    }

    readonly List<Cloud> _clouds = [];
    int _nextId;

    public static string ColorName(byte color) => color switch
    {
        1 => "Red Signal",
        2 => "Green LZ",
        _ => "White Tactical",
    };

    public static float StrengthOf(float age)
    {
        if (!float.IsFinite(age) || age < FuseSeconds || age >= FuseSeconds + LifeSeconds) return 0f;
        float t = age - FuseSeconds;
        float up = Math.Clamp(t / BloomSeconds, 0f, 1f);
        float down = Math.Clamp((LifeSeconds - t) / FadeSeconds, 0f, 1f);
        return MathF.Min(up, down);
    }

    public void Command(World world, SmokeCommand c, Action<string> note, Action<Vector3, byte> fx)
    {
        if (c.Ask == "clear")
        {
            int n = _clouds.Count;
            _clouds.Clear();
            note($"smoke cleared ({n} cloud(s))");
            return;
        }
        var at = c.At;
        if (!AirMath.Ok(new Vector3(at.X, 0f, at.Z))) { note("smoke refused: bad coordinates"); return; }
        float gy = world.Walkability.GroundHeight(at.X, at.Z, float.IsFinite(at.Y) ? at.Y + 300f : 100000f);
        at.Y = float.IsFinite(gy) ? gy : (float.IsFinite(at.Y) ? at.Y : 0f);
        byte col = c.Color <= 2 ? c.Color : (byte)0;
        if (_clouds.Count >= MaxClouds) _clouds.RemoveAt(0);
        var cloud = new Cloud { Id = ++_nextId, At = at, Color = col };
        _clouds.Add(cloud);
        Counters.Add("smoke.thrown");
        note($"{ColorName(col)} smoke grenade thrown to {AirSystem.V(at)}");
    }

    public void Step(float dt, Action<Vector3, byte> fx)
    {
        if (dt <= 0f || _clouds.Count == 0) return;
        for (int i = _clouds.Count - 1; i >= 0; i--)
        {
            var c = _clouds[i];
            c.Age += dt;
            if (!c.Popped && c.Age >= FuseSeconds)
            {
                c.Popped = true;
                fx(c.At + new Vector3(0f, 6f, 0f), 2);
                Counters.Add("smoke.popped");
            }
            if (c.Age >= FuseSeconds + LifeSeconds)
                _clouds.RemoveAt(i);
        }
    }

    public SmokeView[] Views()
    {
        if (_clouds.Count == 0) return [];
        var list = new List<SmokeView>(_clouds.Count);
        foreach (var c in _clouds)
        {
            float str = StrengthOf(c.Age);
            if (str > 0.01f)
                list.Add(new SmokeView(c.Id, c.At, CloudRadius * (0.45f + 0.55f * str), str, c.Color));
        }
        return [.. list];
    }

    public int Clear()
    {
        int n = _clouds.Count;
        _clouds.Clear();
        return n;
    }

    public void Hash(ref StateHasher h)
    {
        h.Add(_clouds.Count);
        foreach (var c in _clouds) { h.Add(c.Id); h.Add(c.At); h.Add(c.Color); h.Add(c.Age); }
    }
}
