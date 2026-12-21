// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// 0.6.1: the rocket launcher's magazine (pure, fuzzed).
//   M1 a rocket leaves only with ammo left and the reload run out; each shot takes one; the next is Between seconds later.
//   M2 the last rocket starts a restock of Restock seconds; the rack is full again only when that has run out, never before.
namespace PZA.AirCombat.Meitou;

public static class Magazine
{
    public const int Size = 6;
    public const float Between = 3f, Restock = 20f;

    /// <summary>M1 / M2: one shot, if the rack can give one.</summary>
    public static bool Fire(ref int ammo, ref float reload)
    {
        if (ammo <= 0 || !(reload <= 0f)) return false;
        ammo = Math.Min(ammo, Size) - 1;
        reload = ammo == 0 ? Restock : Between;
        return true;
    }

    /// <summary>One tick: the reload runs down; an empty rack fills when it has run out.</summary>
    public static void Step(ref int ammo, ref float reload, float dt)
    {
        if (!float.IsFinite(reload)) reload = Between;
        if (dt > 0f && float.IsFinite(dt)) reload = MathF.Max(0f, reload - dt);
        if (reload <= 0f && ammo <= 0) ammo = Size;
    }
}
