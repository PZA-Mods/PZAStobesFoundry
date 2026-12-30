// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// The hit cue (user 2026-12-28: "soft + visible hit markers when we actually get hits"): when a shot the player aims himself (the carbine and the
// pistols by hand, a gun aimed by hand, the guns of the aircraft he flies) hurts somebody or something, a soft thud and a small mark at the
// crosshair: white for a hit, red for one knocked out, killed or shot down. Display only: the simulation hands out what was hit (AirView.Marks)
// and never reads any of it back. The thud is mixed in memory from the player's own copy of the game (HitMix); no recording ships with the mod.
using System.Numerics;
using Meitou.Data.Audio;
using Meitou.Game.Audio;
using Meitou.Modding;
using Meitou.Game.Ui;

namespace PZA.AirCombat.Meitou;

/// <summary>A shot of the player's own that told. Plane: the aircraft whose guns fired it (0: a hand gun or a gun on the ground).</summary>
public readonly record struct HitMark(long Seq, Vector3 At, global::Meitou.Simulation.CharacterId By, int Plane, bool Down);

/// <summary>When a mark is shown and heard: pure, so the fuzz harness can check it.</summary>
public sealed class HitCueRule
{
    /// <summary>How long a mark stays (s), and the least time between two thuds of hits (a machine gun is no drum roll).</summary>
    public const float LightShown = 0.18f, DownShown = 0.4f, LightGap = 0.09f;
    long _last = -1;
    double _until, _heard = double.NegativeInfinity;
    public bool Red { get; private set; }

    /// <summary>A new world: its marks count from the start again.</summary>
    public void Forget() => (_last, _until, _heard, Red) = (-1, 0, double.NegativeInfinity, false);

    /// <summary>This frame's new marks among the last few; what to play: 0 nothing, 1 the light thud, 2 the heavy one. Marks from before the first
    /// look are not shown late.</summary>
    public int Frame(IReadOnlyList<HitMark> marks, double now, Func<HitMark, bool> mine, out HitMark? shown)
    {
        shown = null;
        bool first = _last < 0, hit = false, down = false;
        if (first) _last = 0;
        foreach (var m in marks)
        {
            if (m.Seq <= _last) continue;
            _last = m.Seq;
            if (first || !mine(m)) continue;
            hit = true;
            if (down && !m.Down) continue;   // the kill's place, not the last hit's
            down |= m.Down;
            shown = m;
        }
        if (!hit) return 0;
        // a hit right after a kill leaves the red mark standing
        if (down || !Showing(now)) Red = down;
        _until = Math.Max(_until, now + (down ? DownShown : LightShown));
        if (!down && now - _heard < LightGap) return 0;
        _heard = now;
        return down ? 2 : 1;
    }

    public bool Showing(double now) => now < _until;
    /// <summary>1 when fresh, fading to 0.</summary>
    public float Strength(double now) => (float)Math.Clamp((_until - now) / 0.12, 0, 1);
}

/// <summary>Plays a finished sound once.</summary>
sealed class Clip(float[] samples) : ISampleStream
{
    int _at;
    public void Read(Span<float> buffer)
    {
        int n = Math.Clamp(samples.Length - _at, 0, buffer.Length);
        samples.AsSpan(_at, n).CopyTo(buffer);
        buffer[n..].Clear();
        _at += n;
    }
}

public sealed class HitCue(ModContext context)
{
    readonly HitCueRule _rule = new();
    readonly List<(ModStream Stream, double Until)> _playing = [];
    Task<(float[] Light, float[] Heavy)?>? _made;
    Vector2? _spot;
    double _now;
    bool _said;

    public void Forget() => _rule.Forget();

    /// <summary>The recordings out of the game's own bank, mixed once, off the frame's thread; null when this copy of the game has them not.</summary>
    static (float[], float[])? Make()
    {
        try
        {
            if (global::Meitou.Content.GameInstall.Locate() is not { } install || WwiseCodebookLibrary.Load(install.Executable) is not { } library) return null;
            var bank = WwiseBank.ReadFile(Path.Combine(install.DataDirectory, "audio", "SFX_General_Bank.bnk"));
            var all = new Dictionary<uint, (float[], int)?>();
            foreach (uint id in HitMix.Needed)
            {
                if (bank.FindMedia(id) is not { } media) { Log.Line($"hit sound: the game's recording {id} is not there, no sound"); return null; }
                var v = WwiseVorbis.Read(bank.MediaBytes(media));
                var x = v.Decode(library);
                var mono = new float[x.Length / v.Channels];
                for (int i = 0; i < mono.Length; i++) { for (int c = 0; c < v.Channels; c++) mono[i] += x[i * v.Channels + c]; mono[i] /= v.Channels; }
                all[id] = (mono, v.SampleRate);
            }
            (float[], int)? Of(uint id) => all.GetValueOrDefault(id);
            return HitMix.Hit(HitMix.Light, HitMix.LightSeconds, Of) is { } light && HitMix.Hit(HitMix.Heavy, HitMix.HeavySeconds, Of) is { } heavy ? (light, heavy) : null;
        }
        catch (Exception e) { Log.Exception("hit sound", e); return null; }
    }

    /// <summary>Once a frame: the new marks of the player's own shots.</summary>
    public void Frame(AirView view, ModFrame frame, Vector3 ear, double now)
    {
        _now = now;
        var s = AirSettings.Now;
        for (int i = _playing.Count - 1; i >= 0; i--)
            if (now >= _playing[i].Until) { context.Streams.Stop(_playing[i].Stream, 0f); _playing.RemoveAt(i); }
        if (s.HitSound && s.HitSoundVolume > 0) _made ??= Task.Run(Make);
        int play = _rule.Frame(view.Marks, now, m => m.Plane != 0 ? FlightView.Flies(m.Plane) : view.Alone || frame.Selected.Contains(m.By), out var shown);
        if (shown is { } mark)
        {
            // at the crosshair: where the carbine is aimed; else where it hit
            var aim = mark.At;
            if (mark.Plane == 0) foreach (var c in view.Carbines) if (c.Id == mark.By && c.HasAim) aim = c.AimPoint;
            _spot = frame.Project(aim);
        }
        if (play == 0 || !s.HitSound || !(s.HitSoundVolume > 0) || _made is not { IsCompletedSuccessfully: true, Result: { } sounds }) return;
        if (!_said) { _said = true; Log.Line("hit sound: ready"); }
        if (_playing.Count >= 4) return;
        var clip = play == 2 ? sounds.Heavy : sounds.Light;
        float db = 20f * MathF.Log10((float)Math.Clamp(s.HitSoundVolume, 0.01, 1)) - (play == 2 ? 6f : 9f);
        if (context.Streams.Play(new Clip(clip), HitMix.Rate, ear, db, 900f) is not { } stream) { Counters.Add("sound.none"); return; }
        _playing.Add((stream, now + (double)clip.Length / HitMix.Rate + 0.05));
        Counters.Add(play == 2 ? "hitcue.heavy" : "hitcue.light");
    }

    /// <summary>The mark: four short strokes round the crosshair, open in the middle so the target stays in sight.</summary>
    public UiNode Node(UiFrameContext c, string white, string red)
    {
        const string id = "pza.aircombat.hit";
        var root = new UiNode(id) { Pickable = false };
        if (!AirSettings.Now.HitMarks || !_rule.Showing(_now)) return root;
        var screen = new Vector2(c.Viewport.Width, c.Viewport.Height);
        var at = (FlightView.Active ? FlightView.GunMark(screen)?.At : null) ?? _spot ?? screen / 2;
        float unit = MathF.Max(1f, MathF.Round(screen.Y / 720f)), wide = 2f * unit;
        int dots = _rule.Strength(_now) > 0.5f ? 4 : 2;   // it closes as it goes
        for (int arm = 0; arm < 4; arm++)
            for (int k = 0; k < dots; k++)
            {
                float d = (4 + 2 * k) * unit;
                var p = at + new Vector2(arm % 2 == 0 ? -d : d, arm < 2 ? -d : d) - new Vector2(wide / 2);
                root.Children.Add(new UiNode($"{id}.{arm}{k}") { Style = _rule.Red ? red : white, Pickable = false, Placement = new UiPlacement(wide, wide, p.X, p.Y) });
            }
        return root;
    }
}
