// Stobe's Foundry by PZA: a real Meitou projectile, launched by the mod. Author: PZA. Licence: GPLv3 or later.
// 0.14.0: the Scrap Carbine's rounds go into Meitou's own projectile list (CombatSystem's private ProjectileFlight, its public Add), so they fly,
// hit and wound as the game's bolts do: swept along each tick's step, armour and toughness, bleeding, the stuck round, the hit feed (PZA's
// Active Ragdoll, CATS, Service Record), the shooter's crime and relations. Meitou keeps the Projectile struct and the list internal, so they
// are reached by name (as ManualCombat does); a missing name turns the carbine off with one log line, nothing else.
// Names read in MeitouClient master 2026-12-12 (src/Meitou.Simulation/Combat/ProjectileFlight.cs, CombatSystem.Ranged.cs) and present in the
// Meitou 0.25.0 build: CombatSystem._projectiles, ProjectileFlight.NextId() / Add(in Projectile), the Projectile fields below.
using System.Numerics;
using System.Reflection;
using Meitou.Simulation.Combat;

namespace PZA.AirCombat.Meitou;

/// <summary>What a launched round carries (world units, units a second).</summary>
public readonly record struct RoundSpec(int Shooter, int ShooterGeneration, int ShooterFaction, bool ShooterIsPlayer, float ShooterSkill,
    Vector3 Position, Vector3 Direction, float Speed, float Range, float Damage, float Avoidance, string Mesh, int Target = -1, int TargetGeneration = 0,
    bool Assault = false);

static class ProjectileLaunch
{
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    static bool s_bound;
    static string? s_missing;
    static FieldInfo? s_flight;
    static MethodInfo? s_add, s_nextId;
    static Type? s_projectile;
    static readonly Dictionary<string, FieldInfo> s_fields = new(StringComparer.Ordinal);
    /// <summary>0.15.4: Projectile.Turret (a turret's shot: a player's aimed hit is an assault, Meitou's "Turret fire is a crime"); optional,
    /// older Meitou has none (the hit then books no crime).</summary>
    static FieldInfo? s_turret;

    static readonly string[] Needed =
        ["Id", "Shooter", "ShooterGeneration", "Target", "TargetGeneration", "ShooterFaction", "ShooterIsPlayer", "ShooterSkill",
         "Position", "Direction", "Speed", "RangeLeft", "Damage", "Avoidance", "Passed", "Mesh"];

    /// <summary>Null when every name was found; otherwise what is missing (said once in the log).</summary>
    public static string? Missing
    {
        get
        {
            Bind();
            return s_missing;
        }
    }

    static void Bind()
    {
        if (s_bound) return;
        s_bound = true;
        var miss = new List<string>();
        s_flight = typeof(CombatSystem).GetField("_projectiles", Any);
        var flightType = s_flight?.FieldType;
        if (flightType is null) miss.Add("CombatSystem._projectiles");
        s_projectile = typeof(CombatSystem).Assembly.GetType("Meitou.Simulation.Combat.Projectile");
        if (s_projectile is null) miss.Add("Projectile");
        if (flightType is not null && s_projectile is not null)
        {
            s_nextId = flightType.GetMethod("NextId", Any, Type.EmptyTypes);
            s_add = flightType.GetMethod("Add", Any, [s_projectile.MakeByRefType()]);
            if (s_nextId is null) miss.Add("ProjectileFlight.NextId");
            if (s_add is null) miss.Add("ProjectileFlight.Add");
            foreach (var name in Needed)
                if (s_projectile.GetField(name, Any) is { } f) s_fields[name] = f;
                else miss.Add("Projectile." + name);
            s_turret = s_projectile.GetField("Turret", Any) is { FieldType: var tt } tf && tt == typeof(bool) ? tf : null;
        }
        s_missing = miss.Count == 0 ? null : string.Join(", ", miss);
        Log.Line(s_missing is null
            ? "carbine: Meitou's projectile list found (the Scrap Carbine fires real rounds)"
            : "carbine: OFF, Meitou's projectile list has changed (missing " + s_missing + "); the Scrap Carbine fires through the game only");
    }

    /// <summary>Puts one round into the game's flight list; its id, or -1 (names missing, or a throw: logged once by Log.Exception).</summary>
    public static int Launch(CombatSystem combat, in RoundSpec r)
    {
        if (Missing is not null) return -1;
        try
        {
            object flight = s_flight!.GetValue(combat)!;
            int id = (int)s_nextId!.Invoke(flight, null)!;
            object p = Activator.CreateInstance(s_projectile!)!;
            Set(p, "Id", id);
            Set(p, "Shooter", r.Shooter);
            Set(p, "ShooterGeneration", r.ShooterGeneration);
            Set(p, "Target", r.Target);
            Set(p, "TargetGeneration", r.TargetGeneration);
            Set(p, "ShooterFaction", r.ShooterFaction);
            Set(p, "ShooterIsPlayer", r.ShooterIsPlayer);
            Set(p, "ShooterSkill", r.ShooterSkill);
            Set(p, "Position", r.Position);
            Set(p, "Direction", r.Direction);
            Set(p, "Speed", r.Speed);
            Set(p, "RangeLeft", r.Range);
            Set(p, "Damage", r.Damage);
            Set(p, "Avoidance", r.Avoidance);
            Set(p, "Passed", -1);
            Set(p, "Mesh", r.Mesh);
            if (r.Assault) s_turret?.SetValue(p, true);
            s_add!.Invoke(flight, [p]);
            return id;
        }
        catch (Exception e)
        {
            Log.Exception("carbine launch", e);
            return -1;
        }
    }

    static void Set(object boxed, string field, object value) => s_fields[field].SetValue(boxed, value);
}
