// Stobe's Foundry by PZA (Meitou). Author: PZA. Licence: GPLv3 or later.
// 0.30.0 (the user, 2026-12-24: "Can the Foundry.exe also track Combatant and Non-Combatant Deaths", "in general, categorized by all kills"): every
// death in the world by what caused it and who died. Pure rules and the book itself, no game types (the fuzz checks them).
//   K1  what died is settled when the Foundry first wounds it (its arm may be gone by the time it dies), else when it dies
//   K2  a death the game names no step for (a blast, bleeding out) is the last Foundry weapon's that wounded it within Window; else "wounds"
//   K3  a blow, a bolt, an execution, ... is that step's, whoever wounded it before; a bolt of the Scrap Carbine's is the carbine's
//   K4  every death told counts once
namespace PZA.AirCombat.Meitou;

public enum KillCause : byte
{
    Flak, FieldGun, Howitzer, Siege, Rockets, Missiles, Drones, Carbine, Ieds, Mines, GasFire, Stobe, Eye, OtherFoundry, Radiation,
    Melee, Bolts, Wounds, Captives, FarAway,
}

/// <summary>Who died: a combatant (armed or fighting), a non-combatant (neither, or a slave or a prisoner), an animal.</summary>
public enum KillSide : byte { Combatant, NonCombatant, Animal }

/// <summary>Where the game says a death came from (its DeathSite, by number: 0 none named, 1 melee, 2 bolt, 3 execution, 4 butchered, 5 eaten, 6 rack, 7 off screen).</summary>
public sealed class KillBook
{
    public const int Causes = 20, Sides = 3, Foundry = (int)KillCause.Melee;
    /// <summary>How long after a Foundry wound a death with no other cause is still that weapon's (ticks: ten minutes at normal speed).</summary>
    public const long Window = 18000;
    public const int MaxMarks = 4096;
    /// <summary>Saved before 0.33.0: 19 causes, without Radiation.</summary>
    const int OldCauses = 19;
    const byte Version = 1;

    readonly long[] _counts = new long[Causes * Sides];
    readonly Dictionary<ulong, (KillCause Cause, KillSide Side, long Tick)> _marks = [];
    long[] _view = new long[Causes * Sides];
    bool _changed;

    public long this[KillCause c, KillSide s] => _counts[(int)c * Sides + (int)s];
    public int Marks => _marks.Count;

    public static KillSide SideOf(bool animal, bool captive, bool fighting, bool armed) =>
        animal ? KillSide.Animal : !captive && (fighting || armed) ? KillSide.Combatant : KillSide.NonCombatant;

    /// <summary>The cause of a blast by the name it carries in the notes (AirSystem.Blast's "what").</summary>
    public static KillCause Of(string what)
    {
        bool Is(string s) => what.StartsWith(s, StringComparison.Ordinal);
        return Is("flak") ? KillCause.Flak : Is("field shell") ? KillCause.FieldGun : Is("howitzer") ? KillCause.Howitzer : Is("stone") || Is("trebuchet") ? KillCause.Siege
            : Is("rocket") || Is("rpg") ? KillCause.Rockets : Is("missile") || Is("MIRV") ? KillCause.Missiles : Is("a drone") ? KillCause.Drones
            : Is("IED") ? KillCause.Ieds : Is("mine") ? KillCause.Mines : Is("behemoth") ? KillCause.Stobe : Is("The Eye") ? KillCause.Eye : KillCause.OtherFoundry;
    }

    /// <summary>A Foundry weapon wounds someone alive.</summary>
    public void Wounded(ulong who, KillCause cause, KillSide side, long tick)
    {
        if (_marks.TryGetValue(who, out var m) && tick - m.Tick <= Window) side = m.Side;   // K1
        else if (_marks.Count >= MaxMarks) Prune(tick);
        if (_marks.Count < MaxMarks || _marks.ContainsKey(who)) _marks[who] = (cause, side, tick);
    }

    void Prune(long tick)
    {
        foreach (var k in _marks.Where(m => tick - m.Value.Tick > Window).Select(m => m.Key).ToList()) _marks.Remove(k);
    }

    /// <summary>Someone died. Returns what it was put down to.</summary>
    public (KillCause Cause, KillSide Side) Died(ulong who, KillSide side, int site, bool byCarbine, long tick)
    {
        bool marked = _marks.Remove(who, out var m) && tick - m.Tick <= Window;
        if (marked) side = m.Side;
        var cause = site switch
        {
            1 => KillCause.Melee, 2 => byCarbine ? KillCause.Carbine : KillCause.Bolts, 3 or 4 or 5 or 6 => KillCause.Captives, 7 => KillCause.FarAway,
            _ => marked ? m.Cause : KillCause.Wounds,
        };
        _counts[(int)cause * Sides + (int)side]++;
        _changed = true;
        return (cause, side);
    }

    /// <summary>The counts, cause by cause (Sides numbers each); a new array only after a change.</summary>
    public long[] View()
    {
        if (_changed) (_view, _changed) = ([.. _counts], false);
        return _view;
    }

    public void Reset()
    {
        Array.Clear(_counts);
        _marks.Clear();
        _changed = true;
    }

    /// <summary>One number for the state hash, whatever order the marks lie in.</summary>
    public ulong Sum()
    {
        ulong h = 14695981039346656037UL, marks = 0;
        foreach (long n in _counts) h = (h ^ (ulong)n) * 1099511628211UL;
        foreach (var (who, m) in _marks) marks += (((who * 1099511628211UL) ^ (ulong)m.Tick) * 1099511628211UL ^ ((ulong)m.Cause << 8 | (ulong)m.Side)) * 1099511628211UL;
        return h ^ marks;
    }

    /// <summary>Saved: the counts. Not who is wounded: characters get other numbers in a loaded game.</summary>
    public void Write(BinaryWriter w)
    {
        w.Write(Version);
        w.Write((byte)Causes);
        foreach (long n in _counts) w.Write(n);
    }

    public string? Read(BinaryReader r)
    {
        Reset();
        try
        {
            if (r.BaseStream.CanSeek && r.BaseStream.Position >= r.BaseStream.Length) return null;   // saved before 0.30.0
            byte version = r.ReadByte(), causes = r.ReadByte();
            if (version != Version || causes is not (Causes or OldCauses)) return $"unknown version {version} ({causes} causes)";
            for (int c = 0; c < causes; c++)
                for (int s = 0; s < Sides; s++) _counts[(causes == OldCauses && c >= (int)KillCause.Radiation ? c + 1 : c) * Sides + s] = Math.Max(0, r.ReadInt64());
            return null;
        }
        catch (EndOfStreamException) { return "cut short"; }
    }
}
