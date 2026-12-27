// Stobe's Foundry by PZA: HUD-free machinima cue-sheet runner. Author: PZA. Licence: GPLv3 or later.
// Two sheets (0.17.37, user 2026-12-14: a second one for a vest run): behemoth_cue.txt on Shift + = / Shift + Numpad+ (Gemini's, the Behemoth)
// and vest_cue.txt on Shift + - / Shift + Numpad- (plant an on-command IED, set it off, set off the steered character's vest).
// Reads its file from the mod folder (reloaded fresh whenever a run starts, so you can edit it without restarting Meitou).
// Line formats (# comments and blank lines ignored):
//   <seconds> <cmd>   runs at <seconds> of game time after the cue sheet starts (or after a 'wait' resumes); works with SlowMo!
//   wait              pauses the cue sheet until you press its key again
//   <cmd>             (no leading number) step-by-step cue: runs immediately, then waits for the next press of its key
// Commands: full "air ..." lines ("air cam big") in either sheet; in the Behemoth sheet short Behemoth verbs ("spawn -5080 293 titan", "walk ...",
// "strike ...", "stomp", "detonate"); in the vest sheet the steered character's verbs (Steered: the first selected character, as WASD steers):
//   plant remote | plant pressure | plant timer [s] | plant mine   an IED at their feet, as the right-click "Plant an IED" rows
//   detonate last     the newest on-command IED they planted goes off (the guns window's "Detonate" on it)
//   detonate all      every on-command IED of the player's goes off, never a worn vest ("Detonate every IED on command")
//   vest              their Tactical IED Vest goes off (guns window > IED VEST > Detonate: the same ask, kill cam and all)
using System.Globalization;
using Meitou.Simulation;

namespace PZA.AirCombat.Meitou;

public sealed class CueSheet(string file, string label, bool vestVerbs)
{
    readonly record struct Entry(float Delay, bool WaitOnly, bool AutoWaitAfter, string[] Args);

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    readonly List<Entry> _entries = [];
    int _index;
    bool _active, _waiting, _finished;
    long _baseTick = -1;
    long _lastTriggerMs;
    long _lastWriteUtc;
    string _path = "";

    public bool Active => _active;

    /// <summary>The Behemoth sheet (Shift + =) and the vest sheet (Shift + -).</summary>
    public static CueSheet Behemoth() => new("behemoth_cue.txt", "behemoth cue", false);
    public static CueSheet Vest() => new("vest_cue.txt", "vest cue", true);

    /// <summary>The verbs only the vest sheet runs itself (the rest go to the "air" console).</summary>
    static readonly string[] VestVerbs = ["plant", "detonate", "vest"];

    string CuePath()
    {
        string dir = Path.GetDirectoryName(typeof(CueSheet).Assembly.Location) ?? ".";
        return Path.Combine(dir, file);
    }

    /// <summary>Called on the sheet's key. Starts (reloading the file) or resumes past a wait/step cue (0.4 s debounce).</summary>
    public void Trigger(long currentTick)
    {
        long nowMs = Environment.TickCount64;
        if (nowMs - _lastTriggerMs < 400) return;   // ignore key-repeat so one press never skips multiple waits!
        _lastTriggerMs = nowMs;
        if (_active && _waiting)
        {
            _waiting = false;
            _baseTick = currentTick;
            Log.Line($"{label}: resumed at step {_index + 1}/{_entries.Count}");
            return;
        }
        // Start from disk (never auto-loop after finishing unless behemoth_cue.txt was edited & saved)
        _path = CuePath();
        if (!File.Exists(_path))
        {
            Log.Line($"{label}: no file at {_path}");
            return;
        }
        long writeUtc = File.GetLastWriteTimeUtc(_path).Ticks;
        if (_finished && writeUtc == _lastWriteUtc)
        {
            Log.Line($"{label}: already finished (edit/save {file} to run again)");
            return;
        }
        _lastWriteUtc = writeUtc;
        _finished = false;
        _entries.Clear();
        _index = 0;
        _active = false;
        _waiting = false;
        try
        {
            foreach (string raw in File.ReadAllLines(_path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#') || line.StartsWith("//")) continue;
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) continue;
                if (parts[0].Equals("wait", StringComparison.OrdinalIgnoreCase))
                {
                    _entries.Add(new Entry(0f, true, false, []));
                    continue;
                }
                if (float.TryParse(parts[0], NumberStyles.Float, Inv, out float secs) && float.IsFinite(secs) && secs >= 0f && parts.Length >= 2)
                {
                    _entries.Add(new Entry(secs, false, false, NormalizeArgs(parts[1..])));
                }
                else
                {
                    // Plain command without timestamp: step-by-step (runs on press, then waits for next Shift + +)
                    _entries.Add(new Entry(0f, false, true, NormalizeArgs(parts)));
                }
            }
        }
        catch (Exception e)
        {
            Log.Exception(label + " read", e);
            return;
        }
        if (_entries.Count == 0)
        {
            Log.Line($"{label}: {_path} has no cues");
            return;
        }
        _active = true;
        _baseTick = currentTick;
        Log.Line($"{label}: started {_entries.Count} cues from {_path}");
    }

    string[] NormalizeArgs(string[] parts)
    {
        if (parts[0].Equals("air", StringComparison.OrdinalIgnoreCase))
            return parts[1..];
        if (vestVerbs) return [.. parts.Select(p => p.ToLowerInvariant())];
        if (parts[0].Equals("behemoth", StringComparison.OrdinalIgnoreCase) || parts[0].Equals("cam", StringComparison.OrdinalIgnoreCase)
            || parts[0].Equals("silo", StringComparison.OrdinalIgnoreCase) || parts[0].Equals("launch", StringComparison.OrdinalIgnoreCase)
            || parts[0].Equals("eye", StringComparison.OrdinalIgnoreCase))
            return parts;
        // Shorthand: "spawn -5080 293 titan" -> "behemoth spawn -5080 293 titan"
        return ["behemoth", .. parts];
    }

    /// <summary>Called each host frame with the latest simulation view. Dispatches due cues without touching the HUD.</summary>
    public void Frame(AirView view, Action<SimCommand> enqueue, CharacterId steered = default)
    {
        if (!_active || _waiting) return;
        if (_baseTick < 0 || view.Tick < _baseTick) _baseTick = view.Tick;
        float elapsed = (view.Tick - _baseTick) / 30f;   // 30 sim ticks per game second (tracks SlowMo cleanly!)

        while (_index < _entries.Count)
        {
            var e = _entries[_index];
            if (e.WaitOnly)
            {
                _index++;
                _waiting = true;
                Log.Line($"{label}: waiting for its key (next step {_index + 1}/{_entries.Count})");
                return;
            }
            if (elapsed + 1e-4f < e.Delay) return;

            var (cmd, ans) = vestVerbs && VestVerbs.Contains(e.Args[0]) ? VestCue.Parse(e.Args, view, steered) : AirConsole.Parse(e.Args, view.Tick, view);
            if (cmd is not null) enqueue(cmd);
            Log.Line($"{label} [{_index + 1}/{_entries.Count}]: {string.Join(' ', e.Args)} -> {ans}");
            _index++;

            if (e.AutoWaitAfter && _index < _entries.Count)
            {
                _waiting = true;
                return;
            }
        }

        _active = false;
        _finished = true;
        Log.Line($"{label}: sequence finished (locked against re-loop until cue file is edited)");
    }
}
