// Stobe's Foundry by PZA: where the pictures look so that the bomb mark can be seen (2026-12-26, DocValentine: "the bomb sight reticle should also have far more range").
// Author: PZA. Licence: GPLv3 or later. The place is worked out for 40 s of fall, about 7.8 km; what ended was the picture: from behind the mark left it at the bottom above 300 to
// 500 m, and the sight looked at that place alone. Pitches in rad, up is positive. No game types.
namespace PZA.AirCombat.Meitou;

public static class SightRule
{
    /// <summary>The sight's picture (rad high), how far over the mark it looks, and the most it does so up to.</summary>
    public const float Lens = 0.9f, Ahead = 0.2f;
    /// <summary>From behind: how far under the aim the mark may lie before the view gives way, and how far it gives way.</summary>
    /// Seen in the game 2026-12-26: the bottom fifth of the picture is the game's own panel, and the mark lay under it: it stays above that now.
    public const float Room = 0.2f, Most = 0.44f;

    /// <summary>How far under the aim the view from behind looks. <paramref name="way"/>: zoomed in it is along the aim again.</summary>
    public static float Lower(float aim, float mark, float way) =>
        float.IsFinite(aim) && float.IsFinite(mark) ? Math.Clamp(aim - mark - Room, 0f, Most) * (1f - ZoomRule.Soft(way)) : 0f;

    /// <summary>The sight's pitch: over the mark, so what comes next is in the picture; zoomed in on the mark itself. Never over the horizon for it.</summary>
    public static float Pitch(float mark, float way) => MathF.Max(mark, MathF.Min(0f, mark + Ahead * (1f - ZoomRule.Soft(way))));
}
