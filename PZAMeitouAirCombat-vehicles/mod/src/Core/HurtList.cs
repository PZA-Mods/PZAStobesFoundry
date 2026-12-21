// Stobe's Foundry by PZA: the list of town buildings the guns have hurt, re-read. Author: PZA. Licence: GPLv3 or later.
// 0.14.2 (the user's town-damage test 2026-12-12 20:08: a gate fell and "my cannon is gone catapult is gone"): 0.14.1's re-read wrote the new
// condition into the list it was walking (SortedDictionary: "Collection was modified after the enumerator was instantiated"), the slow world
// threw, and Meitou stopped the whole 'air' system for that world. The re-read now only plans (Plan, pure: the fuzz drives it); the list is
// changed after the walk (Apply).
namespace PZA.AirCombat.Meitou;

public static class HurtList
{
    /// <summary>
    /// What a re-read changes: each entry's condition read again (<paramref name="read"/>); not finite, back to full (0.999 or more) or at 0 and
    /// not falling (it fell) leaves the list (<c>Gone</c>); a changed one is updated (<c>Updates</c>). Reads only, never touches the list.
    /// </summary>
    public static (List<(string Key, float Condition)> Updates, List<string> Gone) Plan<T>(IEnumerable<KeyValuePair<string, T>> entries,
        Func<T, float> was, Func<string, float> read, Func<string, bool> falling)
    {
        var updates = new List<(string, float)>();
        var gone = new List<string>();
        foreach (var (key, value) in entries)
        {
            float c = read(key);
            if (!float.IsFinite(c) || c >= 0.999f || c <= 0f && !falling(key)) gone.Add(key);
            else if (c != was(value)) updates.Add((key, Math.Clamp(c, 0f, 1f)));
        }
        return (updates, gone);
    }

    /// <summary>Applies a plan after the walk: the updates (only to entries still there), then the removals. Returns how many left.</summary>
    public static int Apply<T>(SortedDictionary<string, T> list, List<(string Key, float Condition)> updates, List<string> gone, Func<T, float, T> with)
    {
        foreach (var (k, c) in updates)
            if (list.TryGetValue(k, out var v)) list[k] = with(v, c);
        int n = 0;
        foreach (var k in gone)
            if (list.Remove(k)) n++;
        return n;
    }
}
