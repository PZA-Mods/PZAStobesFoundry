// Stobe's Foundry by PZA: when the flight view is open and on which craft, the pure rule (2026-12-26). Author: PZA. Licence: GPLv3 or later.
// User after the second flight: "if you glitch out while in a plane and try to go back to the person piloting ... it completely fucks control (losing it
// entirely)". Esc in the air closed the view for good: only the Foundry's panel opened it again. Now selecting the pilot opens it, or a key; selecting
// somebody else hands the view over; the craft left alone flies on level (Planes, FlightView.Leave).
namespace PZA.AirCombat.Meitou;

/// <summary>A craft of the player's with somebody at the stick: its id and who sits in it (the second seat 0 when empty).</summary>
public readonly record struct Seat(int Id, long Pilot, long Second = 0)
{
    public bool Holds(long who) => who != 0 && (who == Pilot || who == Second);
}

public sealed class Cockpit
{
    readonly HashSet<(int, long)> _known = [];
    long[] _selected = [];
    int _last;

    /// <summary>The craft whose view is open; 0: none.</summary>
    public int Now { get; private set; }

    /// <summary>Once a frame. <paramref name="ask"/>: the key or the panel wants the view back. The craft to look out of (0: none) and why it changed ("": it did not).</summary>
    public (int Id, string Why) Next(IReadOnlyList<Seat> seats, IReadOnlyList<long> selected, bool ask)
    {
        int Of(Func<long, bool> counts) => selected.Where(counts).Select(w => seats.FirstOrDefault(s => s.Holds(w)).Id).FirstOrDefault(id => id != 0);
        var before = _selected;
        bool changed = !before.SequenceEqual(selected);
        if (changed) _selected = [.. selected];
        int fresh = 0;
        foreach (var s in seats) if (_known.Add((s.Id, s.Pilot)) && (fresh == 0 || selected.Any(s.Holds))) fresh = s.Id;
        _known.RemoveWhere(k => !seats.Any(s => (s.Id, s.Pilot) == k));
        (int, string) To(int id, string why) { Now = id; if (id != 0) _last = id; return (id, why); }

        var here = seats.FirstOrDefault(s => s.Id == Now);
        if (Now != 0 && here.Id == 0) To(0, "");   // it is gone, or nobody is at its stick
        int mine = Of(_ => true);
        if (Now != 0)
        {
            if (fresh != 0 && fresh != Now && mine == fresh) return To(fresh, "a new craft");
            // the selection moved away from everybody aboard: to another pilot, or to somebody on the ground
            if (!changed || selected.Count == 0 || selected.Any(here.Holds)) return (Now, "");
            return mine != 0 ? To(mine, "another pilot selected") : To(0, "somebody else selected");
        }
        if (fresh != 0) return To(fresh, "a new craft");
        if (seats.Count == 0) return (0, "");
        if (ask) return To(mine != 0 ? mine : seats.Any(s => s.Id == _last) ? _last : seats[^1].Id, "asked for");
        int again = changed ? Of(w => !before.Contains(w)) : 0;
        return again != 0 ? To(again, "the pilot selected") : (0, "");
    }

    /// <summary>Esc: closed until it is asked for, or somebody aboard is selected anew.</summary>
    public void Close() => Now = 0;

    /// <summary>No world.</summary>
    public void Clear() { _known.Clear(); (_selected, _last, Now) = ([], 0, 0); }
}
