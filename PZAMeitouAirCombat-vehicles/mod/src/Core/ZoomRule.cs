// Stobe's Foundry by PZA: the pilot's zoom (2026-12-26, user: "okay first impression I need a middle mouse toggle zoom"). Author: PZA. Licence: GPLv3 or later.
// One press in, the next out, both a quarter of a second, the same for any frame rate. The picture narrows by the tangent, so a thing is Most times as big on the screen
// whatever the lens was, and the hand turns the aim by that much less: the + crosses the screen as before. No game types, no Random, no clock.
namespace PZA.AirCombat.Meitou;

public static class ZoomRule
{
    /// <summary>How much bigger things are, zoomed in; how long the way takes (s).</summary>
    public const float Most = 2.75f, Time = 0.25f;

    /// <summary>How far in the zoom is, 0 to 1, <paramref name="dt"/> s later.</summary>
    public static float Step(float way, bool wanted, float dt)
    {
        if (!float.IsFinite(way)) way = 0f;
        float step = float.IsFinite(dt) ? MathF.Max(0f, dt) / Time : 0f;
        return Math.Clamp(way + (wanted ? step : -step), 0f, 1f);
    }

    /// <summary>The way, soft at both ends.</summary>
    public static float Soft(float way) => way * way * (3f - 2f * way);

    /// <summary>How much bigger things are now: even to the eye, so by powers.</summary>
    public static float Bigger(float way) => MathF.Pow(Most, Soft(way));

    /// <summary>The height of the picture (rad) for a lens and how much bigger things are.</summary>
    public static float Lens(float lens, float bigger) => bigger <= 1f ? lens : 2f * MathF.Atan(MathF.Tan(lens / 2f) / bigger);

    /// <summary>How far behind its point the eye may sit when it looks up by <paramref name="lookY"/> (sine), no lower than <paramref name="gap"/> under that point: zoomed in, it
    /// comes nearer instead of looking lower, or the aim would leave the narrow picture near the ground.</summary>
    public static float Behind(float behind, float lookY, float gap, float way)
    {
        float near = lookY > 0.01f ? Math.Clamp(gap / lookY, 1f, behind) : behind;
        return behind + (near - behind) * Soft(way);
    }
}
