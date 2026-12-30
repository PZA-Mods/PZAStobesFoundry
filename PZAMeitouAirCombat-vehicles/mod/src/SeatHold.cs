// Stobe's Foundry by PZA: whoever sits in an aircraft takes up no fight, no job and no walk of their own (2026-12-26). Author: PZA. Licence: GPLv3 or later.
// DocValentine: "I just strafed some reavers real close to the ground and my character stood up and killed a dude with the lever action". The game's hold
// (CharacterCold.ModHold) keeps a body in its place, but nothing there stops it from taking up a task. Every task starts through one door, TaskStart.Start: a fight
// (an order, a defence, a squad's call), a job, first aid. For somebody a craft of ours holds it now answers "not eligible", the game's own answer for a row a chained or
// caged character cannot take. A flak gunner stays at the gun in the same way, but still answers an enemy within arm's reach and the player's own order
// (which takes them off the gun, CrewRules.Seated). Nothing of theirs is changed (RANGED, JOBS, stance), so there is nothing to give back: out of the seat the same door is open again.
using HarmonyLib;
using Meitou.Simulation;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Movement;

namespace PZA.AirCombat.Meitou;

public static class SeatHold
{
    public static string Patch(Harmony h)
    {
        var start = AccessTools.Method(typeof(TaskStart), nameof(TaskStart.Start), [typeof(World), typeof(int), typeof(TaskRequest).MakeByRefType()]);
        if (start is null) return "aircraft seats: TaskStart.Start is missing in this Meitou, people aboard may fight on their own";
        h.Patch(start, prefix: new HarmonyMethod(typeof(SeatHold), nameof(StartPrefix)) { priority = Priority.First });
        return "aircraft seats: nobody aboard takes up a fight or a job, a gunner fights only what is within reach";
    }

    /// <summary>In a seat of one of our aircraft (the flak gunners have carrier numbers of their own).</summary>
    public static bool Seated(CharacterCold? who) => who?.ModHold is { } hold && hold.By == Planes.Owner;

    /// <summary>At one of our guns (flak, howitzer, catapult): their hold has the mount's number.</summary>
    public static bool Gunner(CharacterCold? who) => who?.ModHold is { } hold && hold.By.Owner == Planes.Owner.Owner && hold.By.Number >= Mounts.FirstCarrier;

    /// <summary>How near (u) an enemy must be before a gunner turns from the gun to fight it.</summary>
    public const float ArmsReach = 28f;

    /// <summary>What a gunner may start: anything but a fight of their own far off. <paramref name="away"/>: how far the target is, u.</summary>
    public static bool GunnerMay(CharacterTask task, TaskSource source, bool forced, float away) =>
        forced || task != CharacterTask.Attack || source == TaskSource.Order || away <= ArmsReach;

    static float Away(World world, int slot, CharacterId target) =>
        world.Characters.TryResolveNext(target, out int t) ? System.Numerics.Vector3.Distance(world.Characters.Next[slot].Position, world.Characters.Next[t].Position) : float.PositiveInfinity;

    /// <summary>What someone seated may still start: standing idle, and what the engine does to a body (a stagger).</summary>
    public static bool Allowed(CharacterTask task, bool forced) => forced || task == CharacterTask.Idle;

    static bool StartPrefix(World __0, int __1, ref TaskRequest __2, ref StartResult __result)
    {
        var who = __0.Characters.Cold(__1);
        if (Gunner(who))
        {
            if (__2.Task != CharacterTask.Attack || GunnerMay(__2.Task, __2.Source, Forced(__2), Away(__0, __1, __2.Target))) return true;
            Counters.Add("gun.fight_held");
            __result = StartResult.NotEligible;
            return false;
        }
        if (!Seated(who) || Allowed(__2.Task, Forced(__2))) return true;
        Counters.Add(__2.Task == CharacterTask.Attack ? "plane.fight_held" : "plane.task_held");
        __result = StartResult.NotEligible;
        return false;
    }

    // internal in Meitou; without it nothing counts as forced
    static readonly System.Reflection.PropertyInfo? s_forced = AccessTools.Property(typeof(TaskRequest), "Forced");
    static bool Forced(TaskRequest r) => s_forced?.GetValue(r) is true;

    /// <summary>What they were at ends as with the game's own Stop order: a fight lets go of its target and the weapon.</summary>
    public static void Sit(World world, int slot)
    {
        TaskStart.End(world, slot, TaskEnd.Stopped);
        TaskStart.Stand(world.Characters, slot);
    }

    /// <summary>Each tick: a fight that came by another door ends.</summary>
    public static void Keep(World world, int slot)
    {
        if (world.Characters.Next[slot].Task != (byte)CharacterTask.Attack) return;
        Sit(world, slot);
        Counters.Add("plane.fight_ended");
    }
}
