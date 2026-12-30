// Stobe's Foundry by PZA: what the aircraft sound like from here (2026-12-25). Author: PZA. Licence: GPLv3 or later.
// Host side only: reads the published views, keeps one PlaneVoice for each engine, gun, bomb and for the pilot's own wind and stall horn, and moves them with
// the craft. A voice is placed as the other sounds are: as far from the ear the game listens with as the thing is from the camera.
using System.Numerics;
using Meitou.Modding;
using Meitou.Simulation;

namespace PZA.AirCombat.Meitou;

public sealed class PlaneSound(ModContext context)
{
    const int MaxVoices = 18;
    readonly BombWhistles _bombs = new();
    /// <summary>The roars that play, by bomb.</summary>
    readonly Dictionary<int, Playing> _roars = [];
    readonly RoundPasses _near = new();
    long _nearTick = -1;
    /// <summary>Sound's speed (u/s).</summary>
    const float Sound = 3400f;
    /// <summary>A fly-by: nearer than this at the closest (u), and faster past the ear than this (u/s).</summary>
    public const float PassNear = 900f, PassFast = 500f;

    sealed class Playing { public required ModStream S; public required PlaneVoice V; public double Seen, Until; public int Begun, Cut, Late; }

    readonly Dictionary<(int Id, PlaneTone Tone, bool Rear), Playing> _voices = [];
    readonly List<Playing> _once = [];
    readonly Dictionary<int, (Vector3 At, float Speed, float Health, float Range, bool Coming)> _seen = [];
    /// <summary>How fast each craft's dive siren turns (0..1).</summary>
    readonly Dictionary<int, float> _sirens = [];
    readonly Dictionary<int, HoverHum> _hovers = [];
    /// <summary>Each gun's volleys and whether it fired, a frame ago (the tail gun: the negative number).</summary>
    readonly Dictionary<int, (int Volleys, bool Firing)> _guns = [];
    /// <summary>Whose engine ran in the last frame, how long ago one was started (s, game time), when each last went by.</summary>
    readonly Dictionary<int, bool> _ran = [];
    readonly Dictionary<int, float> _started = [];
    readonly Dictionary<int, double> _passedAt = [];
    readonly List<float[]> _passes = [];
    float[]? _jetStart, _jetCabin, _hitBurst;
    /// <summary>Each craft's hits, and the long recording while it plays on one.</summary>
    readonly Dictionary<int, (HitRhythm Rhythm, Playing? Long)> _hurt = [];
    readonly List<float[]> _shots = [], _cannon = [], _light = [], _hits = [], _whizzes = [];
    float[]? _echo;
    /// <summary>PlaneVoice.RoarFiles, or null: the gun that roars fires single shots like the others.</summary>
    float[][]? _roar;
    /// <summary>How long a gun's voice lives on after its last shot (s): its echo.</summary>
    const double RingsOut = 1.6;
    /// <summary>How far the pilot's ears are inside the cab (PlaneFeel.Inside).</summary>
    float _inside;
    readonly float[]?[] _files = new float[PlaneVoice.Files.Length][];
    bool _loaded;
    Vector3 _lastEar;
    double _deaf;
    /// <summary>Seconds of recording gone by: slower in slow motion, still in a pause.</summary>
    double _played;
    int _made, _struck;

    public int Count => _voices.Count + _once.Count;

    void Load()
    {
        _loaded = true;
        int found = 0;
        for (int i = 0; i < _files.Length; i++)
        {
            try
            {
                string path = Path.Combine(context.Folder, "sounds", PlaneVoice.Files[i]);
                if (!File.Exists(path)) continue;
                _files[i] = PlaneVoice.Wav(File.ReadAllBytes(path));
                if (_files[i] is null) Log.Line($"plane sounds: {PlaneVoice.Files[i]} is no 16-bit PCM WAV of at most 20 s; the made sound plays instead");
                else found++;
            }
            catch (Exception e) { Log.Exception("plane sounds", e); }
        }
        if (_files[(int)PlaneTone.FlyBy] is { } first) _passes.Add(first);
        if (_files[(int)PlaneTone.Hit] is { } strike) _hits.Add(strike);
        if (_files[(int)PlaneTone.Whizz] is { } whizz) _whizzes.Add(whizz);
        foreach (string name in PlaneVoice.MorePasses.Concat(PlaneVoice.MoreShots).Concat(PlaneVoice.MoreCannon).Concat(PlaneVoice.MoreHits).Concat(PlaneVoice.MoreLight).Concat(PlaneVoice.MoreWhizzes).Append(PlaneVoice.JetStart).Append(PlaneVoice.JetCabin).Append(PlaneVoice.HitBurst).Append(PlaneVoice.GunEcho))
        {
            try
            {
                string path = Path.Combine(context.Folder, "sounds", name);
                if (File.Exists(path) && PlaneVoice.Wav(File.ReadAllBytes(path)) is { } more)
                {
                    if (name == PlaneVoice.JetStart) _jetStart = more;
                    else if (name == PlaneVoice.JetCabin) _jetCabin = more;
                    else if (name == PlaneVoice.HitBurst) _hitBurst = more;
                    else if (PlaneVoice.MoreLight.Contains(name)) _light.Add(more);
                    else if (PlaneVoice.MoreShots.Contains(name)) _shots.Add(more);
                    else if (PlaneVoice.MoreCannon.Contains(name)) _cannon.Add(more);
                    else if (PlaneVoice.MoreHits.Contains(name)) _hits.Add(more);
                    else if (PlaneVoice.MoreWhizzes.Contains(name)) _whizzes.Add(more);
                    else if (name == PlaneVoice.GunEcho) _echo = more;
                    else _passes.Add(more);
                }
            }
            catch (Exception e) { Log.Exception("plane sounds", e); }
        }
        try
        {
            var roar = PlaneVoice.RoarFiles.Select(n => Path.Combine(context.Folder, "sounds", n)).Select(q => File.Exists(q) ? PlaneVoice.Wav(File.ReadAllBytes(q)) : null).ToArray();
            if (roar[0] is not null && roar[1] is not null && roar[2] is not null) _roar = [.. roar.Select(c => c ?? [])];
        }
        catch (Exception e) { Log.Exception("plane sounds", e); }
        Log.Line($"plane sounds: the gun that roars {(_roar is null ? "has no recording: single shots" : _roar[3].Length > 0 ? "has its recording and echo" : "has its recording, no echo")}");
        Log.Line($"plane sounds: {found} recorded, {_files.Length - found} made here");
    }

    /// <summary>How the pitch shifts for something moving at <paramref name="vel"/> seen along <paramref name="d"/> from an ear moving at <paramref name="own"/>.</summary>
    public static float Doppler(Vector3 d, Vector3 vel, Vector3 own)
    {
        float r = d.Length();
        if (!(r > 1f) || !float.IsFinite(r) || !AirMath.Ok(vel) || !AirMath.Ok(own)) return 1f;
        float away = Vector3.Dot(vel - own, d / r);
        return float.IsFinite(away) ? Math.Clamp(Sound / MathF.Max(Sound + away, 1f), 0.6f, 1.7f) : 1f;
    }

    /// <summary>It came nearer until the last frame and goes away now, close and fast enough to hear it pass.</summary>
    public static bool Passed(float before, bool coming, float range, float dt) => coming && range > before && before < PassNear && dt > 0 && (range - before) / dt < 40000f;

    /// <summary>In how many seconds something at <paramref name="d"/> from the ear, moving at <paramref name="rel"/> past it, is nearest, and where that is from the
    /// ear; null: not within <paramref name="lead"/> seconds, or no fly-by (too far off, too slow, going away).</summary>
    public static (float In, Vector3 At)? Passing(Vector3 d, Vector3 rel, float lead)
    {
        float fast = rel.LengthSquared();
        if (!AirMath.Ok(d) || !AirMath.Ok(rel) || !(fast > PassFast * PassFast) || !float.IsFinite(fast)) return null;
        float t = -Vector3.Dot(d, rel) / fast;
        if (!(t > 0 && t <= lead)) return null;
        var at = d + rel * t;
        return at.LengthSquared() < PassNear * PassNear ? (t, at) : null;
    }

    public void Frame(AirView view, AirView? before, ModFrame f, Vector3 ear, Vector3 audioEar, double now)
    {
        float loud = (float)Math.Clamp(AirSettings.Now.PlaneSounds, 0, 1), dt = (float)(Math.Clamp(f.Seconds, 0, 0.1) * f.Speed);
        if (view.Planes.Length == 0 && Count == 0 || loud <= 0 || !AirMath.Ok(ear) || !AirMath.Ok(audioEar)) { Silence(); _seen.Clear(); _bombs.Clear(); _roars.Clear(); _near.Clear(); _lastEar = ear; return; }
        if (!_loaded) Load();
        var own = dt > 1e-4f && Vector3.Distance(ear, _lastEar) < 500f ? (ear - _lastEar) / dt : Vector3.Zero;
        _lastEar = ear;
        float quiet = f.Paused ? 0f : loud, slow = f.Paused ? 1f : Math.Clamp((float)f.Speed, 0.35f, 1.3f);
        if (!f.Paused) _played += Math.Clamp(f.Seconds, 0, 0.1) * slow;
        Vector3 Heard(Vector3 at) => audioEar + (at - ear);

        void Keep(int id, PlaneTone tone, bool rear, Vector3 at, float level, float revs, float pitch, float reach, float rate = 10f, bool firing = false, float[]? take = null, bool tap = false, float[][]? roar = null)
        {
            var key = (id, tone, rear);
            if (_voices.TryGetValue(key, out var v) && !v.S.Alive) { _voices.Remove(key); v = null; }   // the main menu or another audio stopped it
            if (v is null)
            {
                if (level <= 0 && !firing && !tap || Count >= MaxVoices || now < _deaf) return;
                var voice = new PlaneVoice(tone, (uint)(++_made) * 2654435761u, take ?? _files[(int)tone], tone == PlaneTone.GunHeavy ? _shots : tone == PlaneTone.GunCannon ? _cannon : tone == PlaneTone.GunLight ? _light : null) { Roar = roar, Echo = PlaneVoice.IsGun(tone) ? _echo : null };
                voice.Set(level * quiet, revs, pitch * slow, rate * slow, firing && !f.Paused);
                if (context.Streams.Play(voice, voice.Rate, Heard(at), PlaneVoice.IsGun(tone) ? 3f : 0f, reach) is not { } s) { _deaf = now + 2; Counters.Add("sound.none"); return; }
                _voices[key] = v = new() { S = s, V = voice };
                Counters.Add("plane.voices");
            }
            else context.Streams.Move(v.S, Heard(at));
            v.V.Set(level * quiet, revs, pitch * slow, rate * slow, firing && !f.Paused);
            v.Seen = now;
        }
        Playing? Once(PlaneTone tone, Vector3 at, float level, float reach, float pitch = 1f, float[]? take = null, float skip = 0)
        {
            if (Count >= MaxVoices || now < _deaf || quiet <= 0) return null;
            var voice = new PlaneVoice(tone, (uint)(++_made) * 2654435761u, take ?? (tone == PlaneTone.FlyBy ? null : _files[(int)tone]));
            voice.Set(level * quiet, 0, pitch * slow);
            voice.Skip(skip);
            if (context.Streams.Play(voice, voice.Rate, Heard(at), 2f, reach) is not { } s) { _deaf = now + 2; Counters.Add("sound.none"); return null; }
            var one = new Playing { S = s, V = voice, Until = now + voice.Seconds / Math.Max(0.25f, pitch * slow) };
            _once.Add(one);
            Counters.Add("plane.sound_" + tone.ToString().ToLowerInvariant());
            return one;
        }

        var here = new HashSet<int>();
        // a gun that went off and was let go between two frames is heard too; the log gets shots fired against shots heard
        void Gun(int id, bool rear, int volleys, bool firing)
        {
            int key = rear ? -id : id;
            var (last, was) = _guns.GetValueOrDefault(key, (volleys, firing));
            _guns[key] = (volleys, firing);
            var heard = _voices.FirstOrDefault(v => v.Key.Id == id && v.Key.Rear == rear && PlaneVoice.IsGun(v.Key.Tone)).Value;
            if (volleys > last) Counters.Add("plane.gun_volleys", volleys - last);
            if (heard is null) return;
            if (volleys > last && !firing && !was) { heard.V.Shot(); Counters.Add("plane.gun_taps"); }
            var (begun, cut, late) = (heard.V.Begun, heard.V.Cut, heard.V.Late);
            if (begun > heard.Begun) Counters.Add("plane.gun_heard", begun - heard.Begun);
            if (cut > heard.Cut) Counters.Add("plane.gun_cut", cut - heard.Cut);
            if (late > heard.Late) Counters.Add("plane.audio_late", late - heard.Late);
            (heard.Begun, heard.Cut, heard.Late) = (begun, cut, late);
        }
        bool Tapped(int key, int volleys, bool firing) => !firing && _guns.TryGetValue(key, out var g) && !g.Firing && volleys > g.Volleys;

        foreach (var drawn in view.Planes)
        {
            // where it is in this picture, as the ear is: between the ticks its engine and guns would jump to and fro
            var p = drawn with { At = FlightView.At(drawn, before, f.Alpha).At };
            if (!AirMath.Ok(p.At) || !AirMath.Ok(p.Velocity)) continue;
            here.Add(p.Id);
            var frame = Airframe.Of(p.Kind);
            bool mine = FlightView.Flies(p.Id);
            float range = Vector3.Distance(p.At, ear), pitch = mine ? 1f : Doppler(p.At - ear, p.Velocity, own), fast = Math.Clamp(p.Speed / (float)frame.Spec.Top, 0f, 1.2f);
            bool runs = !p.Pilot.IsNone || p.Throttle > 0;
            // the engine: the throttle first, a little of the speed (a windmilling propeller, the ram air)
            float revs = Math.Clamp(0.78f * p.Throttle + 0.22f * fast, 0f, 1f);
            if (p.Hovering) revs = MathF.Max(revs, 0.8f);
            bool blades = frame.Spec.Power > 0;
            // somebody starts it: the recording, then the running engine (a craft first seen running was started long ago)
            var turnOver = blades ? _files[(int)PlaneTone.Start] : _jetStart;
            float tune = blades ? frame.EngineTone : 1f;
            if (runs && !p.Flying && _ran.TryGetValue(p.Id, out bool ran) && !ran && turnOver is not null) { _started[p.Id] = 0; Counters.Add("plane.starts"); }
            _ran[p.Id] = runs;
            float engine = 1;
            if (_started.TryGetValue(p.Id, out float since) && turnOver is not null)
            {
                float whole = turnOver.Length / (float)PlaneVoice.FileRate;
                (float start, engine) = PlaneFeel.Starting(since, p.Throttle, whole);
                if (runs && since < whole)
                {
                    Keep(p.Id, PlaneTone.Start, false, p.At, start * (mine ? 0.6f : 0.8f) * (blades ? 1f : 0.5f), 0, pitch * tune, blades ? 6000f : 9000f, take: turnOver);
                    _started[p.Id] = since + dt * tune;
                }
                else _started.Remove(p.Id);
            }
            if (frame.Heli is not null)
            {
                // the rotor over its turbine, which stays under it
                float turns = p.Flying ? 0.85f + 0.15f * fast : runs ? 0.35f : 0f;
                Keep(p.Id, PlaneTone.Rotor, false, p.At, runs ? (mine ? 0.75f : 1f) * (p.Flying ? 1f : 0.6f) : 0f, turns, pitch, 11000f);
                engine *= 0.45f;
                Counters.Add("plane.rotor_frames");
            }
            else if (frame.Hovers)
            {
                // a jump jet on its pods: the thrusters, and the jet's own voice well under them; a little higher as it climbs
                if (!_hovers.TryGetValue(p.Id, out var hum)) _hovers[p.Id] = hum = new();
                var (share, burst) = hum.Next(p.Hovering && p.Flying && runs, _seen.ContainsKey(p.Id), f.Paused ? 0 : dt);
                float size = mine ? 0.7f : 0.9f;
                if (burst && _files[(int)PlaneTone.HoverStart] is not null) Once(PlaneTone.HoverStart, p.At, size, 7000f, pitch);
                if (share > 0) { Keep(p.Id, PlaneTone.Hover, false, p.At, size * share, Math.Clamp(0.5f + p.Velocity.Y / 200f, 0f, 1f), pitch, 7000f); Counters.Add("plane.hover_frames"); }
                engine *= 1 - HoverHum.Duck * share;
            }
            // the pilot in the air hears the engine from the seat, the one outside only faintly behind it
            float outside = 1;
            if (mine)
            {
                var seat = blades ? _files[(int)PlaneTone.Cabin] : _jetCabin;
                _inside = seat is null ? 0 : PlaneFeel.Inside(_inside, p.Flying, dt);
                outside = MathF.Sqrt(1 - (blades ? 0.93f : PlaneFeel.JetShut) * _inside);   // a jet's whine stays outside
                if (_inside > 0) { Keep(p.Id, PlaneTone.Cabin, false, p.At, runs ? engine * MathF.Sqrt(_inside) * 0.45f * (0.45f + 0.55f * revs) : 0f, revs, tune, 6000f, take: seat); Counters.Add("plane.cabin_frames"); }
            }
            Keep(p.Id, blades ? PlaneTone.Propeller : PlaneTone.Jet, false, p.At, runs ? outside * engine * (mine ? 0.45f : 0.7f) * (0.45f + 0.55f * revs) : 0f, revs, pitch * tune, blades ? 6000f : 9000f);
            var gun = PlaneTone.GunLight + PlaneFeel.SizeOf(frame.Guns);
            var roar = frame.Roars && gun == PlaneTone.GunCannon ? _roar : null;
            bool rings = _voices.TryGetValue((p.Id, gun, false), out var g) && now - g.Until < (roar is null ? RingsOut : RingsOut / slow);   // the last shot rings out
            bool tapped = Tapped(p.Id, p.Volleys, p.Firing);
            if (p.Firing || rings || tapped) Keep(p.Id, gun, false, p.At, mine ? 0.8f : 1f, 0, pitch, 9000f, frame.Guns.Rate, p.Firing, tap: tapped, roar: roar);
            if (roar is not null && _voices.TryGetValue((p.Id, gun, false), out var roars)) roars.V.Far = mine ? 0.5f : 1f;   // from the seat the far echo is fainter
            Gun(p.Id, false, p.Volleys, p.Firing);
            if ((p.Firing || tapped) && _voices.TryGetValue((p.Id, gun, false), out g)) g.Until = now;
            if (frame.Rear is { } rear)
            {
                bool still = _voices.TryGetValue((p.Id, PlaneTone.GunLight, true), out var r) && now - r.Until < 1.0;
                bool one = Tapped(-p.Id, p.RearVolleys, p.RearFiring);
                if (p.RearFiring || still || one) Keep(p.Id, PlaneTone.GunLight, true, p.At, 0.55f, 0, pitch * 0.92f, 6000f, rear.Guns.Rate, p.RearFiring, tap: one);
                Gun(p.Id, true, p.RearVolleys, p.RearFiring);
                if ((p.RearFiring || one) && _voices.TryGetValue((p.Id, PlaneTone.GunLight, true), out r)) r.Until = now;
            }
            if (frame.Siren || frame.AirWhistle)
            {
                float spun = _sirens.GetValueOrDefault(p.Id), speed = p.Flying ? p.Velocity.Length() : 0, top = (float)frame.Spec.Top * (float)Planes.U;
                float spin = frame.Siren ? PlaneFeel.Siren(spun, -p.Velocity.Y, speed, top, dt) : PlaneFeel.AirWhistle(spun, speed, top, dt);
                float size = frame.Siren ? mine ? 0.6f : 1f : mine ? 0.22f : 0.5f;   // the air's whistle lies under the engine
                _sirens[p.Id] = spin;
                if (spin > 0) { Keep(p.Id, PlaneTone.Siren, false, p.At, size * MathF.Sqrt(spin), spin, pitch, 14000f); Counters.Add("plane.siren_frames"); }
            }
            if (mine)
            {
                Keep(p.Id, PlaneTone.Wind, false, ear, (p.Flying ? Math.Clamp(fast * fast * 0.75f, 0f, 0.75f) : fast * 0.3f) * PlaneFeel.WindIn(_inside, blades), Math.Clamp(fast, 0, 1), 1f, 3000f);
                bool horn = p.Flying && !p.Hovering && !p.HoverWanted && (p.Stalled || p.Speed < 1.12f * (float)frame.Spec.Stall(p.At.Y / Planes.U));
                Keep(p.Id, PlaneTone.Stall, false, ear, horn ? p.Stalled ? 0.8f : 0.5f : 0f, 0, 1f, 3000f);
            }
            if (_seen.TryGetValue(p.Id, out var was) && !f.Paused)
            {
                // rounds on the own craft, close to the ear, and on the others, where they are; one frame may hold several
                float lost = was.Health - p.Health;
                int hits = lost > 0.01f ? Math.Max(1, (int)MathF.Round(lost / 4.5f)) : 0;
                if (hits > 0 || _hurt.ContainsKey(p.Id))
                {
                    var (rhythm, rain) = _hurt.GetValueOrDefault(p.Id, (new HitRhythm(), null));
                    var at = mine ? ear + (p.At - ear) * 0.3f : p.At;
                    float level = mine ? 0.75f : 0.65f, reach = mine ? 3000f : 6000f;
                    var say = rhythm.Next(_played, hits, _hitBurst is not null);
                    if (say == HitRhythm.Say.One) Once(PlaneTone.Hit, at, level, reach, 0.95f + 0.1f * (_made % 5) / 4f, _hits.Count > 0 ? _hits[_struck++ % _hits.Count] : null);
                    if (say == HitRhythm.Say.Long)
                    {
                        rain = Once(PlaneTone.Hit, at, level, reach, 1f, _hitBurst);
                        if (rain is null) rhythm = new();   // no voice free: asked again at the next hits
                        else Counters.Add("plane.hit_bursts");
                    }
                    else if (rain is not null && !_once.Contains(rain)) rain = null;
                    else if (rain is not null && say == HitRhythm.Say.Fade) { context.Streams.Stop(rain.S, 0.3f); _once.Remove(rain); rain = null; }
                    else if (rain is not null) context.Streams.Move(rain.S, Heard(at));
                    _hurt[p.Id] = (rhythm, rain);
                }
                if (p.Flying && was.Health > 0 && p.Health <= 0) Once(PlaneTone.Explode, p.At, 1f, 14000f);
                var rel = p.Velocity - own;
                float run = Math.Clamp(rel.Length() / 1500f, 0.85f, 1.2f) * frame.EngineTone;
                if (blades && _passes.Count > 0)
                {
                    // the recording begins before the pass, so that its nearest moment falls on the real one
                    if (!mine && now - _passedAt.GetValueOrDefault(p.Id, -9) > 4 && Passing(p.At - ear, rel, PlaneVoice.PassLead / run) is { } pass)
                    {
                        _passedAt[p.Id] = now;
                        Once(PlaneTone.FlyBy, ear + pass.At, 1f - 0.6f * pass.At.Length() / PassNear, 4000f, run, _passes[_made % _passes.Count], PlaneVoice.PassLead - pass.In * run);
                    }
                }
                else if (!mine && Passed(was.Range, was.Coming, range, dt) && (p.Velocity - own).Length() > PassFast) Once(PlaneTone.FlyBy, p.At, 1f - 0.6f * was.Range / PassNear, 4000f, Math.Clamp((p.Velocity - own).Length() / 1500f, 0.7f, 1.4f));
            }
            _seen[p.Id] = (p.At, p.Speed, p.Health, range, f.Paused ? was.Coming : range < was.Range || !_seen.ContainsKey(p.Id));
        }
        foreach (int id in _seen.Keys.Where(k => !here.Contains(k)).ToList())
        {
            // gone while it moved: it came down (one put away stands still)
            var was = _seen[id];
            if (was.Speed > 8f) Once(PlaneTone.Crash, was.At, 1f, 12000f);
            _seen.Remove(id);
            _sirens.Remove(id);
            _hovers.Remove(id);
            _guns.Remove(id);
            _guns.Remove(-id);
            _ran.Remove(id);
            _hurt.Remove(id);
            _started.Remove(id);
            _passedAt.Remove(id);
        }
        bool aloft = view.Planes.Any(p => p.Flying && FlightView.Flies(p.Id));
        var bombs = _bombs.Next([.. view.Dots.Where(d => d.Round == 6).Select(d => (d.Id, d.Position, d.Velocity, d.Eta))], ear, own, f.Paused ? 0 : dt, (float)f.Speed / slow);
        foreach (var b in bombs)
        {
            // only people near where it lands hear it whistle, and only at the end; in the air nobody does
            float eta = b.Left is null ? float.NaN : 0f;
            var lands = b.At;
            if (b.Left is null)
                foreach (var d in view.Dots)
                    if (d.Round == 6 && d.Id == b.Id && AirMath.Ok(d.Velocity) && float.IsFinite(d.Eta)) (eta, lands) = (d.Eta, AirMath.ShellAt(d.Position, d.Velocity, d.Eta));
            float near = BombWhistles.Loud(lands, eta, ear, aloft);
            if (near > 0)
            {
                Keep(-b.Id, PlaneTone.Whistle, false, b.At, 0.55f * near * (0.35f + 0.65f * b.Falls), 1f - b.Falls, 1f, 7000f);
                Counters.Add("plane.whistle_heard");
                if (b.Left is not null) Counters.Add("plane.whistle_to_blast");
            }
            // the roar of its last moments, timed to end in the blast
            if (b.Roar is { } into && _files[(int)PlaneTone.BombRush] is { } rush && Once(PlaneTone.BombRush, b.At, 1f, 5000f, 1f, rush, into) is { } roar) _roars[b.Id] = roar;
            else if (_roars.TryGetValue(b.Id, out var on) && _once.Contains(on)) context.Streams.Move(on.S, Heard(b.At));
        }
        if (bombs.Count > 0) Counters.Add("plane.whistle_frames");
        foreach (var (id, roar) in _roars.Where(r => !bombs.Any(b => b.Id == r.Key)).ToList())
        {
            // its blast is heard: what is left of the roar goes under it
            if (_once.Remove(roar)) context.Streams.Stop(roar.S, 0.2f);
            _roars.Remove(id);
        }
        if (view.Tick != _nearTick && !f.Paused)
        {
            // rounds that pass the ear and struck nothing; never those of the craft it sits in
            _nearTick = view.Tick;
            if (_near.Next([.. view.PlanePaths.Where(r => !FlightView.Flies(r.Plane)).Select(r => (r.Id, r.At, r.Velocity))], ear, own, _played) is { } pass && _whizzes.Count > 0)
            {
                int n = pass.Number, turn = n % (2 * _whizzes.Count - 1) % _whizzes.Count;   // the last of them once a round, the others twice
                Once(PlaneTone.Whizz, ear + pass.At, (0.55f + 0.45f * pass.Close) * (0.75f + 0.25f * (n * 3 % 5) / 4f), 2000f, 0.9f + 0.2f * (n * 7 % 11) / 10f, _whizzes[turn]);
            }
        }
        Tidy(now);
    }

    void Tidy(double now)
    {
        foreach (var (key, v) in _voices.Where(v => v.Value.Seen < now).ToList())
        {
            context.Streams.Stop(v.S, 0.25f);
            _voices.Remove(key);
        }
        for (int i = _once.Count - 1; i >= 0; i--)
        {
            if (_once[i].Until > now && _once[i].S.Alive) continue;
            context.Streams.Stop(_once[i].S, 0.05f);
            _once.RemoveAt(i);
        }
    }

    /// <summary>Another world: the craft of the last one did not crash.</summary>
    public void Forget()
    {
        Silence();
        _bombs.Clear();
        _roars.Clear();
        _near.Clear();
        _seen.Clear();
        _sirens.Clear();
        _hovers.Clear();
        _guns.Clear();
        _ran.Clear();
        _hurt.Clear();
        _started.Clear();
        _passedAt.Clear();
        _inside = 0;
    }

    /// <summary>Everything off (the setting, no craft left, no world).</summary>
    public void Silence()
    {
        if (Count == 0) return;
        foreach (var v in _voices.Values) context.Streams.Stop(v.S, 0.25f);
        foreach (var v in _once) context.Streams.Stop(v.S, 0.25f);
        _voices.Clear();
        _once.Clear();
    }
}
