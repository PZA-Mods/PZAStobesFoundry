// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// The mod's log (ModContext.Log) and rule counters: every rule counts when it fires (adversarial method: a rule that never logs is a failed test).
using System.Diagnostics;
using System.Text;

namespace PZA.AirCombat.Meitou;

public static class Counters
{
    static readonly object s_lock = new();
    static readonly Dictionary<string, long> s_counts = new(StringComparer.Ordinal);
    static readonly Dictionary<string, long> s_reported = new(StringComparer.Ordinal);

    public static void Add(string rule, long n = 1)
    {
        lock (s_lock) s_counts[rule] = s_counts.GetValueOrDefault(rule) + n;
    }

    public static long Get(string rule)
    {
        lock (s_lock) return s_counts.GetValueOrDefault(rule);
    }

    /// <summary>Every counter whose name starts with <paramref name="prefix"/>, "name=n" joined by spaces.</summary>
    public static string All(string prefix = "")
    {
        lock (s_lock)
            return string.Join(" ", s_counts.Where(p => p.Key.StartsWith(prefix, StringComparison.Ordinal)).OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => p.Key + "=" + p.Value));
    }

    /// <summary>"rule=total(+new)" for each rule that fired since the last call; null when none did.</summary>
    public static string? Changes()
    {
        lock (s_lock)
        {
            var sb = new StringBuilder();
            foreach (var (rule, n) in s_counts.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                long before = s_reported.GetValueOrDefault(rule);
                if (n == before) continue;
                sb.Append(sb.Length == 0 ? "" : " ").Append(rule).Append('=').Append(n).Append("(+").Append(n - before).Append(')');
                s_reported[rule] = n;
            }
            return sb.Length == 0 ? null : sb.ToString();
        }
    }
}

public static class Log
{
    public static Action<string> Sink = _ => { };
    static long s_lastReport = Stopwatch.GetTimestamp();
    static long s_lastException;
    /// <summary>0.49.4: the first throws at a place are logged with the way there (method, file line or IL offset; never a folder).</summary>
    const int WithStack = 3, StackFrames = 8;
    static readonly Dictionary<string, int> s_stacks = new(StringComparer.Ordinal);

    public static void Line(string text) => Sink("Stobe's Foundry: " + text);

    static readonly HashSet<string> s_said = new(StringComparer.Ordinal);

    /// <summary>A refusal: counted every time, said in the log the first time only (so a held button cannot flood it). True the first time.</summary>
    public static bool Refused(string rule, string text)
    {
        Counters.Add(rule);
        lock (s_said)
        {
            if (s_said.Count >= 256 || !s_said.Add(rule)) return false;
        }
        Line(text + " (counter " + rule + ")");
        return true;
    }

    /// <summary>Once a tick: the 5 s counter line, when anything fired.</summary>
    public static void Tick()
    {
        long now = Stopwatch.GetTimestamp();
        if (Stopwatch.GetElapsedTime(s_lastReport, now).TotalSeconds < 5) return;
        s_lastReport = now;
        if (Counters.Changes() is { } changes) Line(changes);
    }

    static string Way(Exception e)
    {
        var frames = new StackTrace(e, true).GetFrames().Take(StackFrames).Select(f =>
        {
            var m = f.GetMethod();
            string line = f.GetFileLineNumber() > 0 ? $"{System.IO.Path.GetFileName(f.GetFileName())}:{f.GetFileLineNumber()}" : $"IL {f.GetILOffset():x}";
            return $"{m?.DeclaringType?.Name}.{m?.Name} ({line})";
        });
        return " at " + string.Join(" < ", frames);
    }

    /// <summary>A throw from a patch: counted always, logged at most once a second.</summary>
    public static void Exception(string where, Exception e)
    {
        Counters.Add("error." + where);
        long now = Stopwatch.GetTimestamp();
        bool way;
        lock (s_stacks)
        {
            int n = s_stacks.GetValueOrDefault(where);
            way = n < WithStack;
            if (way) s_stacks[where] = n + 1;
        }
        if (!way && Stopwatch.GetElapsedTime(s_lastException, now).TotalSeconds < 1) return;
        s_lastException = now;
        Line("error in " + where + ": " + e.GetType().Name + ": " + e.Message + (way ? Way(e) : ""));
    }
}
