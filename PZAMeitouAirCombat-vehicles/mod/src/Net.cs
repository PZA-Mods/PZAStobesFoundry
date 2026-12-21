// Stobe's Foundry by PZA: multiplayer, phase 1 (0.17.12, the multiplayer pass). Author: PZA. Licence: GPLv3 or later.
// The world lives on the server; every player, the host's own game too, holds only a picture of it (the snapshot).
// Phase 1 (this file):
// - a joined game says once that the guns, charges, silos and the dev console need the game's own world, and refuses them locally
//   (nothing is sent into the void: the server drops a mod command it does not know);
// - the "air" admin subcommands cross as one registered command, AirAdmin, which the server takes only from its own seat or from an identity
//   on its multiplayer/pza-admins.txt (NetRules.Allow); every admin command and every refusal is logged on the server.
// The codec and the registering live in PZAAirCombat.Net.dll (mod/net), built against a Meitou with the networked mod API (0.27.1 nightlies);
// this assembly loads it by name only where ModContext has RegisterCommand, so Meitou 0.25.0-0.27.0 never touches it. Nothing here names a
// multiplayer type. The guns, shells and charges themselves as player commands, and the air view as a snapshot extra, are the later port.
using System.Reflection;
using System.Runtime.Loader;
using Meitou.Modding;
using Meitou.Simulation;

namespace PZA.AirCombat.Meitou;

/// <summary>An "air" admin subcommand for the world (the words after "air").</summary>
public sealed record AirAdmin(string[] Args) : SimCommand
{
    public const int MaxArgs = 4, MaxArg = 200;
}

/// <summary>The seat a command came over: its number (0 is the server / world), its faction and its verified identity (key_... / steam_...).</summary>
public sealed record SeatInfo(int Id, int Faction, string? PlayerId);

public static class NetRules
{
    /// <summary>Set by PZAAirCombat.Net.dll (seats exist only on a Meitou with multiplayer).</summary>
    public static Func<World, SimCommand, SeatInfo?>? SeatOf;

    /// <summary>Set by PZAAirCombat.Net.dll: posts to the faction of the seat that gave the command (world.Post(command, text)).</summary>
    public static Action<World, SimCommand, string>? Reply;

    /// <summary>An admin command from another machine: the server / world's own seat, or a seat whose verified identity is on the server's
    /// pza-admins.txt. (A command typed where the world is never comes through here.)</summary>
    public static bool Allow(World world, AirAdmin c)
    {
        if (SeatOf?.Invoke(world, c) is not { } seat) return false;
        if (c.Args.Length is 0 or > AirAdmin.MaxArgs) return false;
        if (seat.Id == 0) return true;
        if (seat.PlayerId is { Length: > 0 } id && AdminList.Contains(id)) return true;
        Log.Line($"admin: refused \"air {AdminCommand.Text(c.Args)}\" from {seat.PlayerId ?? "seat " + seat.Id} (not on pza-admins.txt)");
        Counters.Add("admin.refused");
        return false;
    }

    /// <summary>Who ran an admin command, for the server's log line.</summary>
    public static string Who(World world, SimCommand c) =>
        SeatOf?.Invoke(world, c) is { } seat ? (seat.Id == 0 ? "server" : seat.PlayerId ?? "seat " + seat.Id) : "single player";
}

/// <summary>The admin command's payload (written by the codec in PZAAirCombat.Net.dll).</summary>
public static class CommandWire
{
    const byte Format = 1;

    public static void Write(BinaryWriter w, AirAdmin c)
    {
        w.Write(Format);
        int n = Math.Min(c.Args.Length, AirAdmin.MaxArgs);
        w.Write((byte)n);
        for (int i = 0; i < n; i++) w.Write(c.Args[i].Length <= AirAdmin.MaxArg ? c.Args[i] : c.Args[i][..AirAdmin.MaxArg]);
    }

    public static AirAdmin ReadAdmin(BinaryReader r, long tick)
    {
        if (r.ReadByte() != Format) throw new InvalidDataException("Foundry admin: unknown format");
        int n = r.ReadByte();
        if (n is 0 or > AirAdmin.MaxArgs) throw new InvalidDataException("Foundry admin: bad argument count");
        var args = new string[n];
        for (int i = 0; i < n; i++) args[i] = WireText.Read(r, AirAdmin.MaxArg);
        return new AirAdmin(args) { Tick = tick };
    }
}

/// <summary>A length-prefixed string from the wire: a damaged length is an InvalidDataException, and no string longer than
/// <paramref name="max"/> characters is read at all.</summary>
public static class WireText
{
    public static string Read(BinaryReader r, int max)
    {
        int len;
        try { len = r.Read7BitEncodedInt(); }
        catch (FormatException) { throw new InvalidDataException("bad string length"); }
        if (len < 0 || len > max * 4) throw new InvalidDataException("string too long");
        var bytes = r.ReadBytes(len);
        if (bytes.Length != len) throw new EndOfStreamException();
        try { return new System.Text.UTF8Encoding(false, true).GetString(bytes); }
        catch (ArgumentException) { throw new InvalidDataException("bad text"); }
    }
}

public static class NetLink
{
    public const string Note = "multiplayer: Stobe's Foundry's guns, charges, silos and dev console are not available in a joined game (they need the game's own world); they stay off until you play single player. Admins: \"air help\".";
    public const string Row = "Not available in multiplayer (joined game)";

    /// <summary>Whether this Meitou took the multiplayer registrations (PZAAirCombat.Net.dll).</summary>
    public static bool Registered { get; private set; }

    /// <summary>Register the admin command (in Initialize). False on a Meitou without the networked mod API.</summary>
    public static bool Register(ModContext context)
    {
        if (typeof(ModContext).GetMethod("RegisterCommand") is null)
        {
            Log.Line("multiplayer: this Meitou has no networked mod API; single player only");
            return false;
        }
        try
        {
            // by name: the net DLL references this one, so this one cannot reference it; Meitou's mod load context finds it in the mod folder
            var net = AssemblyLoadContext.GetLoadContext(typeof(NetLink).Assembly)!.LoadFromAssemblyName(new AssemblyName("PZAAirCombat.Net"));
            net.GetType("PZA.AirCombat.Meitou.Net.Hook", throwOnError: true)!.GetMethod("Register")!.Invoke(null, [context]);
            Log.Line("multiplayer: the \"air\" admin command registered (remote admins from multiplayer/pza-admins.txt)");
            return Registered = true;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Log.Line($"multiplayer not registered: {(e.InnerException ?? e).GetType().Name}: {(e.InnerException ?? e).Message}");
            return false;
        }
    }

    static FieldInfo? s_hostField;
    static bool s_bound, s_noted;
    static volatile bool s_joined;

    /// <summary>This game is a joined player (no world on this machine), as the host's frame last saw it.</summary>
    public static bool Joined => s_joined;

    /// <summary>Each host frame: whether the session is a joined one; the note is logged once per join.</summary>
    public static void Frame(ModFrame frame)
    {
        bool joined = IsJoined(frame);
        if (joined && !s_joined) s_noted = false;
        s_joined = joined;
        if (joined && !s_noted)
        {
            s_noted = true;
            Counters.Add("mp.joined");
            Log.Line(Note);
        }
    }

    /// <summary>Whether the frame's session is not a WorldSession. A failed read counts as not joined.</summary>
    static bool IsJoined(ModFrame frame)
    {
        try
        {
            if (!s_bound)
            {
                s_hostField = typeof(ModFrame).GetField("_host", BindingFlags.Instance | BindingFlags.NonPublic);
                s_bound = true;
            }
            var host = s_hostField?.GetValue(frame);
            if (host is null) return false;
            var t = host.GetType();
            object? session = t.GetProperty("Session", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(host)
                ?? t.GetField("Session", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(host);
            return session is not null && session.GetType().Name != "WorldSession";
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return false; }
    }
}

/// <summary>The server's list of PZA admins: multiplayer/pza-admins.txt in Meitou's data folder, one identity a line, '#' starts a comment.
/// Re-read when the file changes; a missing or unreadable file means no remote admins.</summary>
public static class AdminList
{
    public const int MaxIds = 4096, MaxLine = 200;
    static readonly object s_lock = new();
    static HashSet<string> s_ids = new(StringComparer.Ordinal);
    static DateTime s_stamp;
    static long s_nextLook;

    /// <summary>multiplayer/pza-admins.txt in Meitou's data folder (beside Meitou's own allowlist.txt).</summary>
    public static string Path => global::Meitou.Content.DataFolder.Folder("multiplayer", "pza-admins.txt");

    /// <summary>The identities in a pza-admins.txt text (never throws; at most MaxIds; overlong lines and ones with spaces skipped).</summary>
    public static HashSet<string> Parse(string? text)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(text)) return ids;
        foreach (var raw in text.Split('\n'))
        {
            int hash = raw.IndexOf('#');
            var line = (hash >= 0 ? raw[..hash] : raw).Trim();
            if (line.Length is 0 or > MaxLine || line.Any(char.IsWhiteSpace) || line.Any(char.IsControl)) continue;
            ids.Add(line);
            if (ids.Count >= MaxIds) break;
        }
        return ids;
    }

    public static bool Contains(string id)
    {
        lock (s_lock)
        {
            if (Environment.TickCount64 >= s_nextLook)
            {
                s_nextLook = Environment.TickCount64 + 2000;
                try
                {
                    var path = Path;
                    var stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
                    if (stamp != s_stamp)
                    {
                        s_stamp = stamp;
                        s_ids = stamp == DateTime.MinValue ? new(StringComparer.Ordinal) : Parse(File.ReadAllText(path));
                        Log.Line($"admin: {s_ids.Count} identit{(s_ids.Count == 1 ? "y" : "ies")} on pza-admins.txt");
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { s_ids = new(StringComparer.Ordinal); }
            }
            return s_ids.Contains(id);
        }
    }
}
