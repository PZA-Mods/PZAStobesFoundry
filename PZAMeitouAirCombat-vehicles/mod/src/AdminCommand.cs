// Stobe's Foundry by PZA: the "air" console command's admin subcommands (0.17.12, the multiplayer pass). Author: PZA. Licence: GPLv3 or later.
// The same shape as every PZA Meitou mod's admin command (handoff docs/multiplayer-howto.md section 9):
//   air help                 anyone   the subcommands and who may run each
//   air status               anyone   version, on/off, what flies, guns, charges, silos, the server settings (from the snapshot)
//   air charges              anyone   every live charge: number, kind, trigger, where
//   air settings             anyone   the three server settings (big charges, buildings, town buildings) as the world has them
//   air on | off             admin    switch Foundry's world for this world (saved with it): off refuses new shots, guns, charges and
//                                     launches and clears what is flying; placed guns, silos and charges stay
//   air reset [--yes]        admin    clear shots in flight, live charges, falling buildings and the town damage Foundry keeps; without
//                                     --yes it only says what it would clear (guns and silos stay: take them down in the game)
//   air reload               admin    re-read the server's own settings (Settings > Mods on the server) into the world
//   air clear                admin    remove shots in flight and live charges
// Admin subcommands run where the world is (single player, a server's own console) or, from a joined player, as the registered command
// AirAdmin, which the server takes only from an identity on its multiplayer/pza-admins.txt (NetRules.Allow). Every admin command and every
// refusal is logged on the server; the result goes back to the sender's faction messages. The other "air" words (fly, missile, mount, ...)
// are the dev console's, for the local world only.
using System.Reflection;
using Meitou.Modding;
using Meitou.Simulation;

namespace PZA.AirCombat.Meitou;

public static class AdminCommand
{
    public const string Usage = "air help | status | charges | settings | on | off | reset [--yes] | reload | clear  (and the dev words: air fly|missile|...)";

    static readonly string[] Anyone = ["help", "status", "charges", "settings"];
    static readonly string[] Admin = ["on", "off", "reset", "reload", "clear"];

    /// <summary>Whether <paramref name="sub"/> is one of the admin shape's words (the rest of "air" is the dev console).</summary>
    public static bool Takes(string sub) => Anyone.Contains(sub) || Admin.Contains(sub);

    public static string Text(IEnumerable<string> args) => string.Join(" ", args);

    public static string Version =>
        (typeof(AdminCommand).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?").Split('+')[0];

    /// <summary>The console command's admin words (host's thread; never touches the world).</summary>
    public static string Run(IReadOnlyList<string> raw, long tick, WorldSnapshot? snapshot, Action<SimCommand> enqueue)
    {
        var args = raw.Select(a => a.Trim()).Where(a => a.Length > 0).ToArray();
        string sub = args.Length == 0 ? "help" : args[0].ToLowerInvariant();
        var view = snapshot?.Extra<AirView>();
        switch (sub)
        {
            case "help": return Help();
            case "status": return Status(view);
            case "charges": return Charges(view);
            case "settings": return Settings(view);
        }
        if (!Admin.Contains(sub)) return "unknown: air " + sub + "\n" + Usage;
        if (args.Length > AirAdmin.MaxArgs || args.Any(a => a.Length > AirAdmin.MaxArg)) return "air: too many or too long words";
        if (NetLink.Joined && !NetLink.Registered) return NetLink.Note;
        args[0] = sub;
        enqueue(new AirAdmin(args) { Tick = tick + 1 });
        return NetLink.Joined
            ? "sent to the server; the answer comes in your faction's messages (only if you are on its pza-admins.txt)"
            : "done on the next tick; the answer is in the messages and the log";
    }

    public static string Help() => string.Join("\n",
        "air (Stobe's Foundry by PZA " + Version + ")",
        "  air help, air status, air charges, air settings: anyone (read only)",
        "  air on | off: admin; switch Foundry for this world (saved): off refuses new shots, guns, charges and launches and clears what flies",
        "  air reset [--yes]: admin; clear shots in flight, live charges, falling buildings and Foundry's town damage (guns and silos stay)",
        "  air reload: admin; re-read the server's own settings (big charges, buildings, town buildings) into the world",
        "  air clear: admin; remove shots in flight and live charges",
        "Admin: single player or the server's own console; in a joined game, players whose identity is on the server's",
        "multiplayer/pza-admins.txt. The other air words (fly, missile, mount, ...) are the dev console, single player only.");

    static string NoView => NetLink.Joined ? "Foundry runs on the server; its picture does not cross to players yet (ask an admin)" : "no air view yet";

    public static string Status(AirView? v)
    {
        if (v is null) return $"air {Version}: {NoView}";
        return $"air {Version}: {(v.Enabled ? "on" : "off")}; {v.Dots.Length} in flight, {v.Mounts.Length} gun(s), "
             + $"{v.Charges.Count(c => !c.Mine && !c.Vest)} IED(s), {v.Charges.Count(c => c.Mine)} mine(s), {v.Charges.Count(c => c.Vest)} vest(s), "
             + $"{v.Silos.Length} silo(s); " + SettingsLine(v);
    }

    public static string Charges(AirView? v)
    {
        if (v is null) return $"air {Version}: {NoView}";
        if (v.Charges.Length == 0) return "air: no live charges";
        return string.Join("\n", v.Charges.Take(64).Select(c =>
            $"  {c.Id}. {(c.Vest ? "vest" : c.Mine ? "mine" : c.Vehicle != 0 ? "car bomb" : c.Carried ? "strapped IED" : "IED")} {c.Kind}"
            + $" at ({c.At.X / 10:0}, {c.At.Z / 10:0}) m{(c.Live ? "" : ", not armed yet")}"))
            + (v.Charges.Length > 64 ? $"\n  ... and {v.Charges.Length - 64} more" : "");
    }

    public static string Settings(AirView? v) => v is null ? $"air {Version}: {NoView}" : "air settings: " + SettingsLine(v);

    static string SettingsLine(AirView v) =>
        $"charges {(v.BigCharges ? "big" : "classic")}, buildings {(v.BuildingDamage ? "fall" : "stand")}, town buildings {(v.TownDamage ? "fall (experimental)" : "stand")}, missile ruins {(v.MissileRuins ? "on" : "off")}, radiation {(v.RadiationDays < 0 ? "off" : v.RadiationDays + " day(s)")}, flak at {(v.FlakGround ? "air and ground" : "air only")}";
}
