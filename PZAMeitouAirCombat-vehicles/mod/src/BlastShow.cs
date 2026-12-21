// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// 0.9.3 (user 2026-12-11: "make it look like the explosions in the game Squad"): a big blast as a staged show, display only, on the host thread.
// What a ground blast in that style is: a hard white flash with little fire; a column of the ground's own dirt thrown straight up and spreading as
// it climbs; a low dust wave racing out along the ground (the shock wave made visible); clods and stones thrown in arcs, each trailing dirt,
// landing with a puff. 0.9.4: the dirt is the game's dust-storm wall (Haboob_cloud) shrunk to a dome and a column. Built from the game's own particle systems (PlayEffect, the ground's dust by GroundEffect, tinted
// to dirt) and ribbon trails (KeepTrail on tracked anchors moved along ballistic arcs here). Timed on the simulation's clock (pause and slow
// motion hold it). Caps: the engine's (16 starts a frame, 64 effects, 64 trails); this class keeps at most MaxChunks streamers and MaxDue
// waiting layers, and drops the oldest past them.
using System.Numerics;
using Meitou.Modding;

namespace PZA.AirCombat.Meitou;

sealed class BlastShow(ModContext context)
{
    /// <summary>Streamers alive and layers waiting, at most (the engine keeps 64 trails and 64 effects).</summary>
    public const int MaxChunks = 40, MaxDue = 96;
    /// <summary>Gravity on a clod (u/s², 10 u a metre) and how long one may fly before it is let go (s).</summary>
    const float Gravity = 98f, ChunkLife = 5f;
    /// <summary>Dirt: the hue the column and the streamers are tinted to (a Kenshi desert's brown).</summary>
    static readonly Vector3 Dirt = new(0.46f, 0.37f, 0.27f);

    readonly record struct Due(double At, Action Go);

    sealed class Chunk
    {
        public required string Name;
        public Vector3 P, V;
        public double Born;
        public float Floor, Size;
    }

    readonly List<Due> _due = [];
    readonly List<Chunk> _chunks = [];
    double _last = double.NaN;

    /// <summary>
    /// A blast at <paramref name="at"/> (fx number <paramref name="seq"/>, for its rolls) now (<paramref name="now"/>, sim seconds), at
    /// <paramref name="scale"/> (1: a big IED or mine; about 0.5: a shell). True when anything was started or queued.
    /// </summary>
    // 0.17.3 (the user, 2026-12-13: "the double IED explosion at the hub was just all pixelated", with the full-size particles running
    // (draw.sharp_frames)): it is not the render target but the textures: the flash at 3.6x, the fire at 2.2x, the dust-storm wall squeezed to
    // a dome and the black smoke at 1.6x are the game's small sprites blown up to fill the screen. With the rendered smoke and fireball drawn
    // (rendered: FlipbookShader, at full resolution) the show leaves them out; the sparks stay at most 1.5x and the ground wave is 16 puffs a
    // ring at 2.5-4.5x (was 8 at 7-12x). Without the flipbooks (an older Meitou) the show is as before.
    public bool Big(Vector3 at, long seq, double now, float scale, bool rendered = false)
    {
        float s = Math.Clamp(scale, 0.2f, 2f);
        string dust = context.GroundEffect(at) ?? "Dustkick01";
        var rng = new Random(unchecked((int)(seq * 2654435761L)));
        // t = 0: the flash, hard and short, and a small fire core (the style has more dirt than fire)
        bool any = Play("kenshi_sparks", EffectAnchor.At(at).Sized(rendered ? MathF.Min(3f * s, 1.5f) : 3f * s), 0.4f);
        if (!rendered)
        {
            any |= Play("kenshi_explosion1", EffectAnchor.At(at).Sized(3.6f * s), 0.22f)
                 | Play("kenshi_fire1_small", EffectAnchor.At(at).Sized(2.2f * s), 0.35f);
            // the dirt: a dome of the ground's dust thrown up at once (the game's dust-storm wall, shrunk), then a column of it climbing, thinning
            any |= Play("Haboob_cloud", EffectAnchor.At(at).Lit().Sized(0.2f * s), 0.45f);
            for (int k = 1; k <= 3; k++)
            {
                var p = at + new Vector3(0, 28f * k * s, 0);
                float size = (0.17f - 0.03f * k) * s;
                Later(now + 0.05 * k, () => Play("Haboob_cloud", EffectAnchor.At(p).Lit().Sized(size), 0.3f));
            }
            Later(now + 0.25, () => Play("bigblacksmoke", EffectAnchor.At(at + new Vector3(0, 10f * s, 0)).Sized(1.6f * s), 3f));   // the charge's own smoke
        }
        else Counters.Add("show.blast_rendered");
        // the ground wave: three rings of the ground's dust racing out (8 puffs a ring, turned a little each ring)
        float reach = 150f * s;
        (double T, float R)[] rings = [(0.02, 0.25f), (0.12, 0.55f), (0.3, 0.9f)];
        for (int w = 0; w < rings.Length; w++)
        {
            var (t, r) = rings[w];
            int puffs = rendered && s <= 1.1f ? 12 : 8;
            for (int i = 0; i < puffs; i++)
            {
                double a = (i + 0.5 * w) / puffs * Math.Tau;
                var p = at + new Vector3((float)Math.Cos(a) * reach * r, -2f * s, (float)Math.Sin(a) * reach * r);
                float size = (rendered ? 2.5f + 1f * w : 7f + 2.5f * w) * s;
                Later(now + t, () => Play(dust, EffectAnchor.At(p).Lit().Sized(size), 1.0f));
            }
        }
        // clods and stones: thrown up and out, each trailing dirt
        int n = (int)MathF.Round(14 * s);
        for (int i = 0; i < n; i++)
        {
            double yaw = rng.NextDouble() * Math.Tau;
            float out_ = (50f + 120f * (float)rng.NextDouble()) * MathF.Sqrt(s), up = (80f + 80f * (float)rng.NextDouble()) * MathF.Sqrt(s);
            var v = new Vector3((float)Math.Cos(yaw) * out_, up, (float)Math.Sin(yaw) * out_);
            Add(new Chunk { Name = $"air.d{seq}.{i}", P = at + new Vector3(0, 4f * s, 0), V = v, Born = now, Floor = at.Y - 6f, Size = s });
        }
        Counters.Add("show.blast");
        return any || n > 0;
    }

    /// <summary>
    /// 0.10.0: a building falling into ruin at <paramref name="at"/>: a dome of its dust (big enough to hide the swap to the ruin's mesh), a ring
    /// of dust rolling out low, a second puff as the walls settle, and a few clods.
    /// </summary>
    public bool Collapse(Vector3 at, long seq, double now, bool rendered = false)
    {
        string dust = context.GroundEffect(at) ?? "Dustkick01";
        bool any = false;
        if (!rendered)
        {
            any = Play("Haboob_cloud", EffectAnchor.At(at + new Vector3(0, 15f, 0)).Lit().Sized(0.28f), 0.6f)
                | Play("DustKick_Wisps", EffectAnchor.At(at).Lit().Sized(8f), 2.5f);
            Later(now + 0.35, () => Play("Haboob_cloud", EffectAnchor.At(at + new Vector3(0, 40f, 0)).Lit().Sized(0.2f), 0.4f));
        }
        else Counters.Add("show.collapse_rendered");
        float ringSize = rendered ? 2.2f : 8f;
        for (int i = 0; i < 8; i++)
        {
            double a = i / 8.0 * Math.Tau;
            var p = at + new Vector3((float)Math.Cos(a) * 90f, -2f, (float)Math.Sin(a) * 90f);
            Later(now + 0.15, () => Play(dust, EffectAnchor.At(p).Lit().Sized(ringSize), 1.2f));
        }
        var rng = new Random(unchecked((int)(seq * 40503L)));
        for (int i = 0; i < 6; i++)
        {
            double yaw = rng.NextDouble() * Math.Tau;
            var v = new Vector3((float)Math.Cos(yaw) * 70f, 60f + 50f * (float)rng.NextDouble(), (float)Math.Sin(yaw) * 70f);
            Add(new Chunk { Name = $"air.b{seq}.{i}", P = at + new Vector3(0, 30f, 0), V = v, Born = now, Floor = at.Y - 6f, Size = 0.6f });
        }
        Counters.Add("show.collapse");
        return any || rendered;
    }

    /// <summary>Runs what is due and moves the streamers (each frame; <paramref name="now"/> in sim seconds).</summary>
    public void Step(double now)
    {
        if (double.IsNaN(_last) || now < _last - 1.0) { _last = now; Clear(); return; }   // a load: start clean
        float dt = (float)Math.Clamp(now - _last, 0, 0.1);
        _last = now;
        for (int i = 0; i < _due.Count;)
        {
            if (_due[i].At > now) { i++; continue; }
            var go = _due[i].Go;
            _due.RemoveAt(i);
            go();
        }
        for (int i = 0; i < _sounds.Count;)
        {
            if (_sounds[i].At > now) { i++; continue; }
            var go = _sounds[i].Go;
            _sounds.RemoveAt(i);
            go();
        }
        for (int i = 0; i < _chunks.Count;)
        {
            var c = _chunks[i];
            c.V.Y -= Gravity * dt;
            c.P += c.V * dt;
            var anchor = EffectAnchor.Tracked(c.Name, c.P);
            bool landed = c.P.Y <= c.Floor && c.V.Y < 0, old = now - c.Born > ChunkLife;
            if (landed || old)
            {
                context.StopTrail(anchor);
                if (landed) Play(context.GroundEffect(c.P) ?? "Dustkick01", EffectAnchor.At(c.P).Lit().Sized(1.6f * c.Size), 0.6f);
                _chunks.RemoveAt(i);
                Counters.Add(landed ? "show.chunk_landed" : "show.chunk_old");
                continue;
            }
            context.KeepTrail(anchor, Streak(c.Size), 0.25f);
            i++;
        }
    }

    /// <summary>Everything stops (a load, a new world).</summary>
    public void Clear()
    {
        foreach (var c in _chunks) context.StopTrail(EffectAnchor.Tracked(c.Name, c.P));
        _chunks.Clear();
        _due.Clear();
        _sounds.Clear();
    }

    /// <summary>A clod's dirt streamer: the game's alpha-blended smoke (kenshi_smoke1; 0.9.3 had none, so Meitou's additive streak drew it as
    /// pale scratches: the user's "distinct lines"), dirt-brown, widening as it fades.</summary>
    static TrailStyle Streak(float s) => new()
    {
        Width = 5f * s, EndWidth = 16f * s, Seconds = 1.2f, Material = "kenshi_smoke1",
        Colour = new Vector4(0.52f, 0.43f, 0.33f, 0.85f), EndColour = new Vector4(0.62f, 0.54f, 0.43f, 0f),
    };

    bool Play(string name, EffectAnchor anchor, float seconds, Vector3? tint = null)
    {
        bool ok = tint is { } t ? context.PlayEffect(name, anchor, seconds, t) : context.PlayEffect(name, anchor, seconds);
        Counters.Add(ok ? "show.layer" : "show.layer_missing");
        return ok;
    }

    /// <summary>Runs <paramref name="go"/> at <paramref name="at"/> (sim seconds): a far blast's sound arriving late.</summary>
    public void After(double at, Action go) => Later(at, go);

    // 0.17.3 (the user's first missile, 2026-12-13: "I didn't hear something I'd expect to be a big bang"; the log: show.due_dropped=101 in the
    // impact's tick): a blast's sound arriving late from afar waited in the show's list, and the missile's seven shows pushed it out. Sounds now
    // wait in a list of their own, which effects cannot fill.
    public const int MaxSounds = 192;
    readonly List<Due> _sounds = [];

    /// <summary>Plays <paramref name="go"/> (a sound) at sim second <paramref name="at"/>; its own list (MaxSounds, the oldest dropped first).</summary>
    public void AfterSound(double at, Action go)
    {
        if (_sounds.Count >= MaxSounds) { _sounds.RemoveAt(0); Counters.Add("show.sound_dropped"); }
        _sounds.Add(new Due(at, go));
    }

    void Later(double at, Action go)
    {
        if (_due.Count >= MaxDue) { _due.RemoveAt(0); Counters.Add("show.due_dropped"); }
        _due.Add(new Due(at, go));
    }

    void Add(Chunk c)
    {
        if (_chunks.Count >= MaxChunks)
        {
            context.StopTrail(EffectAnchor.Tracked(_chunks[0].Name, _chunks[0].P));
            _chunks.RemoveAt(0);
            Counters.Add("show.chunk_dropped");
        }
        _chunks.Add(c);
    }
}
