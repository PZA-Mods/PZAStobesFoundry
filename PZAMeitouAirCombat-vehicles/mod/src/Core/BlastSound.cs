// Stobe's Foundry by PZA. Author: PZA. Licence: GPLv3 or later.
// 0.12.0 (user 2026-12-11: "The explosion sounds also need work, and can probably be different based off distance from it"): which recording a
// blast plays for the listener (the camera) by its distance, how loud, and how late (sound travels at 343 m/s: a far blast is seen first and
// heard after). Close: the full crack with its debris tail; middle: the boom; far: a low-passed rumble. A big charge (fx 9) carries farther:
// its bands are 1.5 times wider. Two takes per band, picked by the blast's number, so blasts in a row differ. Pure: the fuzz checks it.
namespace PZA.AirCombat.Meitou;

public readonly record struct BlastHeard(string File, float Volume, float Delay);

public static class BlastSound
{
    /// <summary>The speed of sound (m/s), the bands' edges (m: near under NearEdge, middle under FarEdge, far under Silent) and how much farther a
    /// big charge reaches.</summary>
    public const float SpeedOfSound = 343f, NearEdge = 45f, FarEdge = 160f, Silent = 900f, BigReach = 1.5f;
    /// <summary>0.17.3: a ballistic missile is heard this many times farther (near within 450 m, silent past 9 km).</summary>
    public const float MissileReach = 10f;

    /// <summary>An aircraft's bomb: its boom, not the far rumble, up to where it is dropped from (middle to 480 m, silent past 2.7 km).</summary>
    public const float BombReach = 3f;

    static float Reach(byte fx) => fx switch { 16 => MissileReach, 18 => MissileReach * 0.75f, 9 => BigReach, AirBombs.Fx => BombReach, _ => 1f };

    static readonly string[] Near = ["sounds/blast_near_debris.wav", "sounds/blast_near_loud.wav"];
    static readonly string[] Mid = ["sounds/blast_mid_massive.wav", "sounds/blast_mid_fx.wav"];
    static readonly string[] Far = ["sounds/blast_far_rumble.wav", "sounds/blast_far_thump.wav"];

    /// <summary>Whether this blast kind takes the distance sounds (rocket 1, shell/IED 6, big IED 9, field 13, howitzer 14, missile 16, sky airburst 18).</summary>
    public static bool Takes(byte fx) => fx is 1 or 6 or 9 or 13 or 14 or 16 or 18 or AirBombs.Fx;

    /// <summary>
    /// What the listener at <paramref name="metres"/> from blast <paramref name="seq"/> of kind <paramref name="fx"/> hears; null: nothing (too far,
    /// or not finite).
    /// </summary>
    public static BlastHeard? Pick(byte fx, float metres, long seq)
    {
        if (!Takes(fx) || !float.IsFinite(metres) || metres < 0) return null;
        float reach = Reach(fx), near = NearEdge * reach, far = FarEdge * reach, silent = Silent * reach;
        if (metres >= silent) return null;
        int take = (int)(((seq % 2) + 2) % 2);
        float delay = metres / SpeedOfSound;
        if (metres < near) return new BlastHeard(Near[take], 1f, delay);
        if (metres < far) return new BlastHeard(Mid[take], 1f - 0.25f * (metres - near) / (far - near), delay);
        return new BlastHeard(Far[take], 0.9f - 0.5f * (metres - far) / (silent - far), delay);
    }

    /// <summary>A layer starts only past this share of a band's edge, and the tail under a near blast is this loud.</summary>
    public const float Blend = 0.3f, TailVolume = 0.4f, TailLag = 0.25f;

    /// <summary>
    /// 0.15.0 (the explosion overhaul, stage 2; how staple mods do it: separate near / medium / far recordings mixed by range, and a tail): what
    /// the listener hears as layers. Each band's recording fades in and out across its edges (Blend of the edge either side) instead of one
    /// switching to the next, and a near or middle blast gets the far rumble under it as a tail, TailLag s late, so even a close one rolls away.
    /// Every layer is delayed by the distance (sound at 343 m/s). Empty: nothing (too far, or not a blast that takes these sounds).
    /// </summary>
    public static BlastHeard[] Layers(byte fx, float metres, long seq)
    {
        if (!Takes(fx) || !float.IsFinite(metres) || metres < 0) return [];
        float reach = Reach(fx), near = NearEdge * reach, far = FarEdge * reach, silent = Silent * reach;
        if (metres >= silent) return [];
        int take = (int)(((seq % 2) + 2) % 2);
        float delay = metres / SpeedOfSound;
        float wNear = 1f - Step(near * (1 - Blend), near * (1 + Blend), metres);
        float wFar = Step(far * (1 - Blend), far * (1 + Blend), metres);
        float wMid = 1f - wNear - wFar;
        float fall = 1f - (metres - far) / (silent - far);
        var list = new List<BlastHeard>(4);
        if (wNear > 0.02f) list.Add(new BlastHeard(Near[take], wNear, delay));
        if (wMid > 0.02f) list.Add(new BlastHeard(Mid[take], wMid * (1f - 0.25f * Math.Clamp((metres - near) / (far - near), 0f, 1f)), delay));
        if (wFar > 0.02f) list.Add(new BlastHeard(Far[take], wFar * Math.Clamp(0.4f + 0.5f * fall, 0f, 0.9f), delay));
        if (wFar < 0.5f) list.Add(new BlastHeard(Far[1 - take], TailVolume * (1f - wFar), delay + TailLag));   // the tail rolling away
        return [.. list];
    }

    /// <summary>Smoothstep: 0 below a, 1 above b.</summary>
    static float Step(float a, float b, float x)
    {
        float t = Math.Clamp((x - a) / (b - a), 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
