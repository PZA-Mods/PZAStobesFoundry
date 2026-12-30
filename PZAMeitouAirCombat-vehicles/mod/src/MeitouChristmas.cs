// Stobe's Foundry by PZA: Meitou's own Christmas switch (2026-12-26). Author: PZA. Licence: GPLv3 or later.
// DocValentine: "uh, christmas, despite the fact I have christmas disabled": our Auto asked the calendar alone. Meitou 0.50 has "Disable Christmas" on its settings (UserConfig); it is
// not open to mods, so it is read by name, every frame. An older Meitou has none: then the calendar alone, as before.
using System.Reflection;

namespace PZA.AirCombat.Meitou;

public static class MeitouChristmas
{
    /// <summary>The player has turned Christmas off in Meitou.</summary>
    public static bool Off { get; private set; }
    static string s_said = "";

    /// <summary>Once a frame, with the mod's ModMeshes: the way to the running game's settings.</summary>
    public static void Look(object? meshes)
    {
        bool? off = Read(meshes);
        Off = off == true;
        string say = off is null ? "Meitou's switch not found, Auto goes by the calendar" : off == true ? "off in Meitou" : "not off in Meitou";
        if (say != s_said) Log.Line("christmas: " + (s_said = say));
    }

    /// <summary>ModMeshes._host.Host.Config.DisableChristmas; null when any of it is not there.</summary>
    public static bool? Read(object? meshes)
    {
        object? at = meshes;
        foreach (string name in Way)
        {
            if (at is null) return null;
            try { at = Member(at.GetType(), name) switch { FieldInfo f => f.GetValue(at), PropertyInfo p => p.GetValue(at), _ => null }; }
            catch (Exception) { return null; }
        }
        return at as bool?;
    }

    public static readonly string[] Way = ["_host", "Host", "Config", "DisableChristmas"];
    static readonly Dictionary<(Type, string), MemberInfo?> s_members = [];

    public static MemberInfo? Member(Type type, string name)
    {
        const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        if (!s_members.TryGetValue((type, name), out var m)) s_members[(type, name)] = m = (MemberInfo?)type.GetField(name, All) ?? type.GetProperty(name, All);
        return m;
    }
}
