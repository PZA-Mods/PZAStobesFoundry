// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// The host thread, once a frame (Meitou API v4 AddFrame), from the snapshot's AirView (ISnapshotSource): nothing here touches the simulation.
// - Missiles as real moving meshes (context.Meshes: the game's harpoon, turned along the flight, with motion vectors), interpolated between
//   ticks; a smoke trail kept on a tracked anchor per missile (KeepEffect + EffectAnchor.Tracked).
// - Each burst once (by sequence): the warhead's explosion, the flak puff, the ground's own dust where a stone lands (GroundEffect, lit).
// - Generated sounds (Synth through context.Streams): a motor that follows each missile, a crack per flak burst and warhead, a thud per stone,
//   a whoosh per launch. Capped: MaxVoices at once.
// Every call is guarded: a missing member or a throw counts and logs once a second (Log.Exception); the simulation goes on.
using System.Numerics;
using Meitou.Game.Ui;
using Meitou.Modding;

namespace PZA.AirCombat.Meitou;

public sealed class AirFrame(ModContext context)
{
    /// <summary>The missile's mesh: Stobe's Foundry's rocket (a Meshy model from PZA's sheet, tools/art/rocket_from_glb.py; nose along +Z,
    /// 1.5 m, its middle at the origin). Until 0.5 it was the game's live harpoon.</summary>
    public const string MissileMesh = "pza_rocket.mesh";
    /// <summary>Christmas demo mode: Santa's Sleigh + Rudolph Reindeer replacing rockets & ballistic missiles (toggleable in STOBE dock).</summary>
    public const string SantaSleighMesh = "pza_santa_sleigh.mesh";
    public const string SantaSleighFarMesh = "pza_santa_sleigh_far.mesh";
    int _sleighs;   // full sleighs drawn this frame (Sleigh.NearMost)

    /// <summary>0.31.0: a missile's model where it stands or flies: the rocket, or at Christmas the sleigh, runners down.</summary>
    ModMesh MissileAt(Vector3 at, Vector3 dir, float scale, float roll = 0f)
    {
        if (!ChristmasMode) return new(MissileMesh, Along(at, dir, scale, roll));
        bool full = Sleigh.Full(Vector3.Distance(_ear, at), scale, _sleighs);
        if (full) _sleighs++;
        return new(full ? SantaSleighMesh : SantaSleighFarMesh, Sleigh.Pose(at, dir, scale));
    }

    /// <summary>Rudolph's red nose: a light that leads the sleigh.</summary>
    void NoseLight(Vector3 at, Vector3 dir, float scale)
    {
        if (!ChristmasMode || _behemothCores.Count >= BlastShader.CoreSlots) return;
        _behemothCores.Add(new BlastShader.CoreNow(Vector3.Transform(Sleigh.Nose, Sleigh.Pose(at, dir, scale)), 0.6f * scale, 2.2f, 18f * scale, 3f));
        Counters.Add("draw.sleigh");
    }
    /// <summary>0.17.0: the ballistic missile is the rocket at this scale; the silo's parts (tools/art/build_silo.py).</summary>
    public const float BallisticScale = 10f;
    public const string SiloCollarMesh = "pza_silo_collar.mesh", SiloDoorMesh = "pza_silo_door.mesh";
    /// <summary>How far a hatch door slides open (u): the shaft's radius and the door's overlap.</summary>
    const float SiloDoorTravel = 38f;

    /// <summary>0.46.0: the carrier's hatch (tools/art/build_ship_hatch.py): a frame with a dark well, and two leaves that swing up about its sides. Shut, only the frame shows: her missile
    /// waits under the deck.</summary>
    public const string HatchFrameMesh = "pza_ship_hatch_frame.mesh", HatchLeafMesh = "pza_ship_hatch_leaf.mesh";
    public const float HatchHinge = 21f, HatchHigh = 1.2f, HatchSwing = 1.9f;

    /// <summary>Its leaves and how high its missile's middle stands over the deck, u: the leaves are up at half the time, only then the missile comes.</summary>
    public static (Matrix4x4 Left, Matrix4x4 Right, float Rise) HatchPose(float open)
    {
        float k = float.IsFinite(open) ? Math.Clamp(open, 0f, 1f) : 0f, first = Math.Clamp(k * 2f, 0f, 1f), then = Math.Clamp(k * 2f - 1f, 0f, 1f);
        var swing = Matrix4x4.CreateRotationZ(-HatchSwing * first * first * (3f - 2f * first)) * Matrix4x4.CreateTranslation(HatchHinge, HatchHigh, 0);
        return (swing, swing * Matrix4x4.CreateRotationY(MathF.PI), -PZA.AirCombat.Meitou.Silos.ShipDepth - 28f * (1f - then));
    }

    /// <summary>0.17.0: each silo: its collar, the two hatch doors slid apart by how open it is, and the missile standing in the shaft while
    /// it is loaded (rising to the hatch as it opens).</summary>
    void Silos(AirView view)
    {
        foreach (var s in view.Silos)
        {
            if (!AirMath.Ok(s.At)) continue;
            var turn = Matrix4x4.CreateRotationY(s.Yaw) * Matrix4x4.CreateTranslation(s.At);
            if (s.OnShip)
            {
                var hatch = HatchPose(s.Hatch);
                List<ModMesh> own = [new(HatchFrameMesh, turn), new(HatchLeafMesh, hatch.Left * turn), new(HatchLeafMesh, hatch.Right * turn)];
                if (s.Hatch > 0f && s.Loaded) own.Add(MissileAt(s.At + new Vector3(0, hatch.Rise, 0), Vector3.UnitY, BallisticScale / 2));
                context.Meshes.Draw($"silo{s.Id}", [.. own]);
                Counters.Add("draw.ship_hatch");
                continue;
            }
            float open = Math.Clamp(s.Hatch, 0f, 1f) * SiloDoorTravel;
            var parts = new List<ModMesh>
            {
                new(SiloCollarMesh, turn),
                new(SiloDoorMesh, Matrix4x4.CreateTranslation(open, 0, 0) * turn),
                new(SiloDoorMesh, Matrix4x4.CreateRotationY(MathF.PI) * Matrix4x4.CreateTranslation(-open, 0, 0) * turn),
            };
            if (s.Loaded && s.Reload <= 0f || s.Hatch > 0f)
                parts.Add(MissileAt(s.At + new Vector3(0, -110f + 70f * s.Hatch, 0), Vector3.UnitY, BallisticScale));
            context.Meshes.Draw($"silo{s.Id}", [.. parts]);
        }
    }

    bool _wasdChecked, _wasdHeld;
    readonly CueSheet _cue = CueSheet.Behemoth();
    /// <summary>0.17.37: the vest run (vest_cue.txt on Shift + - / Shift + Numpad-), and the character it acts for (the first selected).</summary>
    readonly CueSheet _vestCue = CueSheet.Vest();
    global::Meitou.Simulation.CharacterId _steered;
    readonly List<BlastShader.CoreNow> _behemothCores = [];
    readonly BehemothEyes _behemothEyes = new();
    readonly BuildingCollapse _collapse = new();
    readonly TerrainCarver _carver = new();
    public Runways Runways { get; } = new(context);
    ShipShow? _ship;
    bool _shipOff;
    readonly List<(int Id, Vector3 At, double Until)> _laserFires = [];
    int _nextLaserFireId = 1;
    readonly List<BlastShader.BeamNow> _behemothBeams = [];
    readonly List<BlastShader.WakeNow> _missileWakes = [];
    readonly List<BlastShader.TracerNow> _tracers = [];
    readonly List<(CarbineTracer T, double Born, bool Sparked)> _carbineTracers = [];

    /// <summary>2026-12-27: spent cases: where each left the gun, how fast, when, the ground under it and its number (its key; one mesh each, so a new one fades none of the others).</summary>
    readonly List<(SpentCase C, double Born, float Ground, int Slot)> _cases = [];
    const int MaxCases = 64;
    const double CaseLies = 60;
    /// <summary>The muzzle over the shooter's feet (u).</summary>
    const float RangedFeet = 15f;
    int _caseSlot;
    long _handTick;
    /// <summary>The Scrap Pistol has no model yet: a plain stand-in, and a small copy of the shell for a case.</summary>
    const string PistolStandIn = "pza_silo_collar.mesh", CaseMesh = "pza_shell_field.mesh";
    const float CaseScale = 0.12f, StandInScale = 0.02f;

    void DrawHandGuns(AirView view)
    {
        foreach (var p in view.Pistols)
        {
            if (PistolPose.HandsOf(CarbineAimPose.DrawKeyOf(p.Id)) is not { } hands) continue;
            var parts = new List<ModMesh>(2);
            // a driver holds only the one that fires or loads
            bool Shown(Vector3 aim, int hand) => !p.One || p.Loads == hand || AirMath.Ok(aim);
            if (p.Right && Shown(p.AimRight, 0)) parts.Add(new ModMesh(PistolStandIn, Matrix4x4.CreateScale(StandInScale) * hands.Right));
            if (p.Left && Shown(p.AimLeft, 1)) parts.Add(new ModMesh(PistolStandIn, Matrix4x4.CreateScale(StandInScale) * hands.Left));
            if (parts.Count > 0) context.Meshes.Draw($"pistols{p.Id.Slot}", parts);
        }
        while (Pistols.Cases.TryDequeue(out var c))
        {
            if (_cases.Count >= MaxCases) _cases.RemoveAt(0);
            float ground = MathF.Min(c.From.Y, MathF.Max(c.From.Y - RangedFeet, Height(c.From, c.From.Y - RangedFeet)));   // a floor or a roof: the feet; a slope: the terrain
            _cases.Add((c, _simNow, ground, _caseSlot = (_caseSlot + 1) % MaxCases));
        }
        _cases.RemoveAll(c => _simNow - c.Born > CaseLies || _simNow < c.Born);
        foreach (var (c, born, ground, slot) in _cases)
        {
            float t = (float)(_simNow - born);
            var (at, lies) = PistolRules.Case(c.From, c.Thrown, t, ground + 0.08f);
            var turn = lies ? Quaternion.CreateFromYawPitchRoll(slot * 2.4f, MathF.PI / 2, 0) : Quaternion.CreateFromYawPitchRoll(slot * 2.4f + t * 9f, t * 21f, 0);
            context.Meshes.Draw($"case{slot}", [new ModMesh(CaseMesh, Matrix4x4.CreateScale(CaseScale) * Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(at))]);
        }
    }
    readonly Dictionary<int, float> _behemothLastAlt = [];
    double _behemothLastAltAt, _lastORingAt, _stobeTickAt;
    long _stobeTick;
    float _ascentBlur;
    System.Reflection.PropertyInfo? _wasdIntent;
    System.Reflection.MethodInfo? _wasdHold, _wasdRelease;
    Vector2 _lastPilotIntent;

    /// <summary>Shift + = / Shift + Numpad+: start or advance behemoth_cue.txt (works with F7 HUD hidden).</summary>
    public void TriggerBehemothCue() => _cue.Trigger(_last?.Tick ?? 0);

    /// <summary>0.17.37: Shift + - / Shift + Numpad-: start or advance vest_cue.txt (works with F7 HUD hidden).</summary>
    public void TriggerVestCue() => _vestCue.Trigger(_last?.Tick ?? 0);

    void PollBehemothPilot(AirView view, int mountedId)
    {
        if (!_wasdChecked)
        {
            _wasdChecked = true;
            var t = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("PZA.WASDControl.Meitou.WasdApi")).FirstOrDefault(x => x is not null);
            if (t is not null)
            {
                _wasdIntent = t.GetProperty("Intent");
                // WasdApi.HoldSteering(string caller, int ticks = 30): reflection requires both parameter types!
                _wasdHold = t.GetMethod("HoldSteering", [typeof(string), typeof(int)]) ?? t.GetMethod("HoldSteering", [typeof(string)]);
                _wasdRelease = t.GetMethod("ReleaseSteering", [typeof(string)]);
            }
        }
        if (_wasdIntent is null) return;
        if (mountedId <= 0)
        {
            if (_wasdHeld) { _wasdHeld = false; try { _wasdRelease?.Invoke(null, ["pza.behemoth"]); } catch { } }
            return;
        }
        // Refresh the 30-tick HoldSteering lease every frame while mounted so WASD never walks/ledge-falls the shoulder rider!
        _wasdHeld = true;
        try
        {
            if (_wasdHold is not null)
                _wasdHold.Invoke(null, _wasdHold.GetParameters().Length == 2 ? ["pza.behemoth", 30] : ["pza.behemoth"]);
        }
        catch { }
        try
        {
            if (_wasdIntent.GetValue(null) is Vector2 intent && Vector2.DistanceSquared(intent, _lastPilotIntent) > 0.0025f)
            {
                _lastPilotIntent = intent;
                context.Enqueue(new BehemothCommand("drive", mountedId, Forward: intent.Y, Turn: -intent.X) { Tick = view.Tick + 1 });
            }
        }
        catch { }
    }

    readonly Dictionary<int, StobeDrawer> _stobes = [];   // each one's smoothing between the ticks
    readonly Dictionary<int, (Vector3 Point, float Power)> _behemothEdge = [];   // where the cleaver's point was last frame, and its glow
    readonly Dictionary<int, float> _behemothHold = [];   // where each Stobe's cleaver is: 0 on his back, 1 in his hand, eased per frame

    public const string SwordMesh = "pza_stobe_sword.mesh", RackMesh = "pza_stobe_rack.mesh";

    /// <summary>His right hand folded round the sword's grip (tools/art/build_stobe_fist.py), drawn while the sword is in it.</summary>
    internal const string FistMesh = "pza_behemoth_hand_r_grip.mesh";
    /// <summary>The left one, the right mirrored: both hands are on the grip in the ground slam.</summary>
    internal const string LeftFistMesh = "pza_behemoth_hand_l_grip.mesh";

    /// <summary>The cleaver is in his hand: in the flourish (action 10) or the ground slam (11).</summary>
    public static bool SwordOut(byte action, float u) =>
        action == global::PZA.AirCombat.Meitou.Behemoths.Flourish ? BehemothFlourish.InHand(u) : action == global::PZA.AirCombat.Meitou.Behemoths.Slam && BehemothSlam.InHand(u);

    /// <summary>
    /// 0.19.0: the cleaver's place from his torso and right hand; <paramref name="hold"/> is 0 on his back, 1 in his hand. Between the two it
    /// swings out behind him in an arc as wide as they are apart: nothing at the draw (they meet there), a short flight home when he is stopped.
    /// </summary>
    public static (Vector3 Pos, Quaternion Rot) SwordPlace(Vector3 torso, Quaternion torsoTurn, Vector3 hand, Quaternion handTurn, float scale, float hold)
    {
        var backAt = torso + Vector3.Transform(BehemothFlourish.CarryPlace * scale, torsoTurn);
        var backTurn = Quaternion.Normalize(torsoTurn * BehemothFlourish.CarryTurn);
        if (!(hold > 0f)) return (backAt, backTurn);
        var handAt = hand + Vector3.Transform(BehemothFlourish.HoldPlace * scale, handTurn);
        var inHand = Quaternion.Normalize(handTurn * BehemothFlourish.HoldTurn);
        if (hold >= 1f) return (handAt, inHand);
        float e = hold * hold * (3f - 2f * hold), apart = Vector3.Distance(backAt, handAt);
        var outward = Vector3.Transform(new Vector3(-0.35f, 0.45f, -0.82f), torsoTurn);
        float r = Math.Clamp(e / 0.62f, 0f, 1f); r = r * r * (3f - 2f * r);   // clear of his arm first, then it turns
        return (Vector3.Lerp(backAt, handAt, e) + outward * (apart * 0.75f * MathF.Sin(e * MathF.PI)), Quaternion.Normalize(Quaternion.Slerp(backTurn, inHand, r)));
    }

    /// <summary>How the sword's place moves on in one frame: over to his hand or back in a blink while he shows off, a half-second flight home when he is stopped.</summary>
    public static float HoldStep(float hold, bool flourish, bool inHand, float dt)
    {
        float want = flourish && inHand ? 1f : 0f, step = (flourish ? 12f : 2f) * Math.Clamp(dt, 0f, 0.25f);
        return Math.Clamp(hold + Math.Clamp(want - hold, -step, step), 0f, 1f);
    }

    /// <summary>His fingers are closed: the sword is in his hand, or he shows off and his hand is on the grip where it hangs.</summary>
    public static bool FistShut(Vector3 torso, Quaternion torsoTurn, Vector3 hand, Quaternion handTurn, float scale, float hold, bool flourish) =>
        hold > 0.85f || flourish && Vector3.Distance(SwordPlace(torso, torsoTurn, hand, handTurn, scale, 0f).Pos, SwordPlace(torso, torsoTurn, hand, handTurn, scale, 1f).Pos) < 22f * scale;

    static Matrix4x4 Place((Vector3 Pos, Quaternion Rot) at, float scale) =>
        Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(at.Rot) * Matrix4x4.CreateTranslation(at.Pos);

    readonly Dictionary<int, (ModStream S, AeroBladeStream V)> _bladeWhoosh = [];

    /// <summary>0.49.17: live physical aeroacoustic air-cut sound for Giant Stobe's massive cleaver during Flourish &amp; Slam.</summary>
    void UpdateBladeWhoosh(int id, Vector3 tip, Vector3 lastTip, in Matrix4x4 sword, float scale, float blade, float dt, bool paused)
    {
        if (blade < 0.5f || paused || !AirMath.Ok(tip) || !(dt > 1e-4f))
        {
            if (_bladeWhoosh.TryGetValue(id, out var cur)) cur.V.Set(0f, 0.25f, 0f);
            return;
        }
        var delta = tip - lastTip;
        float dist = delta.Length();
        float speedMps = dist / (dt * 10f);
        float angleRad = 0.28f;
        if (dist > 0.2f)
        {
            var velDir = delta / dist;
            var flat = Vector3.TransformNormal(Vector3.UnitX, sword);
            if (flat.LengthSquared() > 1e-4f) angleRad = MathF.Asin(Math.Clamp(MathF.Abs(Vector3.Dot(Vector3.Normalize(flat), velDir)), 0f, 1f));
        }
        if (!_bladeWhoosh.TryGetValue(id, out var voice) || !voice.S.Alive)
        {
            if (speedMps < 8f || Voices() >= MaxVoices) return;
            var stream = new AeroBladeStream((uint)id * 2654435761u ^ 0x51A7B1ADu, scale);
            stream.Set(speedMps, angleRad, 0.92f);
            if (context.Streams.Play(stream, AeroBladeStream.Rate, PlaceSound(tip, 1f).At, 2f, 2400f) is not { } s) return;
            _bladeWhoosh[id] = (s, stream);
            Counters.Add("sound.blade_whoosh");
        }
        else
        {
            context.Streams.Move(voice.S, PlaceSound(tip, 1f).At);
            voice.V.Set(speedMps, angleRad, 0.92f);
        }
    }

    void StopBladeWhoosh(int id)
    {
        if (!_bladeWhoosh.Remove(id, out var cur)) return;
        context.Streams.Stop(cur.S, 0.15f);
    }

    /// <summary>0.18.0: the cleaver's edge glows (brighter the faster it swings) and arcs jump from its coils. Three beam slots stay free for his lasers.</summary>
    void BladeLight(int id, in Matrix4x4 sword, float scale, float blade, float dt, bool paused)
    {
        var point = Vector3.Transform(StobeBlade.Edge[^1], sword);
        var (last, power) = _behemothEdge.GetValueOrDefault(id, (point, StobeBlade.Power(0f)));
        UpdateBladeWhoosh(id, point, last, sword, scale, blade, dt, paused);
        float want = StobeBlade.Power(Vector3.Distance(point, last) / MathF.Max(dt, 0.005f) / (600f * MathF.Max(scale, 0.01f)));
        power += (want - power) * (1f - MathF.Exp(-(want > power ? 14f : 4f) * dt));   // wakes at once, dies away slowly
        _behemothEdge[id] = (point, power);
        if (blade < 0.5f || _behemothBeams.Count + StobeBlade.Beams > BlastShader.BeamSlots - 3) return;
        float phase = (float)(_now % 1000.0), glow = power * (blade * 2f - 1f);
        for (int i = 0; i + 1 < StobeBlade.Edge.Length; i++)
            _behemothBeams.Add(new BlastShader.BeamNow(Vector3.Transform(StobeBlade.Edge[i], sword), Vector3.Transform(StobeBlade.Edge[i + 1], sword), 5.5f * scale, glow, phase, StobeBlade.EdgeTint));
        for (int i = 0; i < StobeBlade.Arcs; i++)
        {
            var (from, to) = StobeBlade.Arc(i, _now);
            _behemothBeams.Add(new BlastShader.BeamNow(Vector3.Transform(from, sword), Vector3.Transform(to, sword), 3.2f * scale, 0.35f + 0.9f * glow, phase + i * 0.37f, StobeBlade.ArcTint));
        }
    }

    /// <summary>0.20.0: where the slam's blade went in, glowing cracks run out over the ground and die away, with an arc or two between them.</summary>
    void SlamCracks(in BehemothView b)
    {
        float age = (b.ActionU - BehemothSlam.LandU) * BehemothSlam.Duration;
        var hit = global::PZA.AirCombat.Meitou.Behemoths.SlamHit(b) + new Vector3(0f, 6f * b.Scale + 0.6f, 0f);
        float phase = (float)(_now % 1000.0);
        for (int i = 0; i < StobeBlade.CrackBeams && _behemothBeams.Count < BlastShader.BeamSlots - 3; i++)
            if (StobeBlade.Crack(i, age, b.Id) is { } c)
                _behemothBeams.Add(new BlastShader.BeamNow(hit + c.From * b.Scale, hit + c.To * b.Scale, c.Width * b.Scale, c.Power, phase + i * 0.29f, c.Arc ? StobeBlade.ArcTint : StobeBlade.EdgeTint));
    }

    readonly Dictionary<int, float> _palmU = [];   // the lightning palm's time per Stobe, eased between ticks: his fingers and light move by it

    // by name, so the build's own check finds a missing one
    static readonly string[][] s_fingerMeshes =
    [
        ["pza_behemoth_lh_palm.mesh", "pza_behemoth_lh_i1.mesh", "pza_behemoth_lh_i2.mesh", "pza_behemoth_lh_m1.mesh", "pza_behemoth_lh_m2.mesh", "pza_behemoth_lh_r1.mesh", "pza_behemoth_lh_r2.mesh", "pza_behemoth_lh_t1.mesh", "pza_behemoth_lh_t2.mesh"],
        ["pza_behemoth_rh_palm.mesh", "pza_behemoth_rh_i1.mesh", "pza_behemoth_rh_i2.mesh", "pza_behemoth_rh_m1.mesh", "pza_behemoth_rh_m2.mesh", "pza_behemoth_rh_r1.mesh", "pza_behemoth_rh_r2.mesh", "pza_behemoth_rh_t1.mesh", "pza_behemoth_rh_t2.mesh"],
    ];

    /// <summary>How small a hand shape that is not shown is drawn: too small for a pixel, and still a transform that can be inverted.</summary>
    const float HiddenScale = 1e-3f;

    /// <summary>0.21.0: a hand in all its shapes, always the same meshes in the same order: open, closed round the grip, and in nine pieces
    /// (tools/art/build_stobe_fingers.py) with its fingers where the lightning palm has them. Only one is shown; the others are drawn tiny inside the
    /// wrist. The game makes a key's meshes again and fades them in over half a second when its list changes (ModMeshHost.Draw, AppearWeight), so a
    /// swapped hand made the whole of Stobe see-through.</summary>
    static void DrawHand(List<ModMesh> draw, in BehemothView b, float u, bool left, string mesh, bool signs, Vector3 pos, Quaternion rot)
    {
        string fist = left ? LeftFistMesh : FistMesh, open = left ? BehemothRig.HandL : BehemothRig.HandR;
        bool shut = mesh == fist, pieces = signs && !shut;
        var hand = Place((pos, rot), b.Scale);
        var hidden = Matrix4x4.CreateScale(HiddenScale) * hand;
        draw.Add(new ModMesh(open, shut || pieces ? hidden : hand));
        draw.Add(new ModMesh(fist, shut ? hand : hidden));
        Span<Quaternion> turns = stackalloc Quaternion[BehemothPalm.Fingers];
        Span<Vector3> places = stackalloc Vector3[BehemothPalm.Fingers];
        if (pieces) BehemothPalm.Hand(u, b.PalmLow, left, BehemothPalm.Weight(u), turns, places);
        var names = s_fingerMeshes[left ? 0 : 1];
        draw.Add(new ModMesh(names[0], pieces ? hand : hidden));
        for (int i = 0; i < turns.Length; i++)
            draw.Add(new ModMesh(names[i + 1], pieces ? Matrix4x4.CreateFromQuaternion(turns[i]) * Matrix4x4.CreateTranslation(places[i]) * hand : hidden));
    }

    /// <summary>0.21.0: the lightning palm's light: a spark on each sign, the ball in his palm and its arcs, the burst at the blow.</summary>
    void PalmLight(in BehemothView b, float u, Vector3 left, Vector3 hand, Quaternion handTurn)
    {
        float s = b.Scale, glow = BehemothPalm.Glow(u), sign = StobeLightning.Sign(u), flash = StobeLightning.Flash(u), sNorm = Math.Clamp(s / BehemothRig.ScaleIronGiant, 0.4f, 4f);
        var palm = hand + Vector3.Transform(BehemothPalm.PalmAt * s, handTurn);
        var ball = palm + Vector3.Transform(BehemothPalm.PalmOut * (30f * s), handTurn);
        float flicker = 1f + 0.16f * MathF.Sin((float)(_now % 1000.0) * 53f) + 0.09f * MathF.Sin((float)(_now % 1000.0) * 91f);
        if (_behemothCores.Count < BlastShader.CoreSlots)
        {
            if (sign > 0.02f) _behemothCores.Add(new BlastShader.CoreNow((left + hand) * 0.5f, 20f * s * (0.6f + 0.4f * sign), 2.6f * sign, 200f * s, 4f));
            else if (flash > 0.03f) _behemothCores.Add(new BlastShader.CoreNow(ball, (150f - 70f * flash) * s, 6f * flash, 900f * s, 4f));
            else if (glow > 0.02f) _behemothCores.Add(new BlastShader.CoreNow(ball, (12f + 40f * glow) * s * flicker, (1.2f + 3.4f * glow) * flicker, (180f + 320f * glow) * s, 4f));
        }
        float phase = (float)(_now % 1000.0);
        for (int i = 0; i < StobeLightning.Arcs && _behemothBeams.Count < BlastShader.BeamSlots - 3; i++)
            if (StobeLightning.Arc(i, u, _now, (palm.Y - b.Pos.Y) / MathF.Max(s, 0.01f), b.Id) is { } a)
                _behemothBeams.Add(new BlastShader.BeamNow(ball, ball + a.To * s, a.Width * s, a.Power, phase + i * 0.31f, StobeBlade.ArcTint));
        if (glow > 0.6f && u < BehemothPalm.StrikeU) context.KeepEffect("kenshi_sparks", EffectAnchor.Tracked($"bh.palm{b.Id}", ball).Sized(0.8f * sNorm), 0.2f);
    }

    /// <summary>0.26.0: for each of his new arm guns: where the simulation starts its shells, where its barrel is drawn to end, how near a flash must be.</summary>
    readonly List<(Vector3 From, Vector3 To, float Near)> _muzzles = [];

    /// <summary>A gun's flash (5: flak, 7: field gun) moved to the mouth of the barrel it came from.</summary>
    Vector3 AtMuzzle(in Fx fx)
    {
        if (fx.Kind is not (5 or 7)) return fx.At;
        // 0.27.2: at the mouth itself, of the nearest gun: moved by the difference it hung past the barrel (the arm drawn is not quite the simulation's)
        var at = fx.At;
        float best = float.MaxValue;
        foreach (var (from, to, near) in _muzzles)
            if (Vector3.DistanceSquared(fx.At, from) is var d && d < near * near && d < best) (best, at) = (d, to);
        return at;
    }

    /// <summary>0.27.2 (user: "Yes, fix that": Mk II burst into his old grey pieces): what a piece of him that came off still wears: Mk II's plates,
    /// core and skin by their switches, his back thrusters on the torso, the arm guns on the forearms (they used to vanish with the burst).</summary>
    void PieceLook(in BehemothDebrisView d, in Matrix4x4 at, List<ModMesh> piece)
    {
        var now = AirSettings.Now;
        bool mk2 = now.StobeCanon;
        string mesh = d.Mesh;
        bool torso = mesh == BehemothRig.Torso;
        if (mk2)
        {
            foreach (var (on, set) in new[] { (now.LookShoulders, StobeLook.Shoulders), (now.LookThighs, StobeLook.Thighs), (now.LookShins, StobeLook.Shins) })
                if (on)
                    foreach (var (left, right, l, r) in set)
                    {
                        if (StobeLook.PartMesh(l) == mesh && !(now.LookTarp && _tarps.On && left == StobeLook.Shoulders[0].Left)) piece.Add(new ModMesh(left, at));
                        if (StobeLook.PartMesh(r) == mesh) piece.Add(new ModMesh(right, at));
                    }
            if (now.LookThighs && mesh is (BehemothRig.ThighL or BehemothRig.ThighR)) piece.RemoveAt(0);   // the plating carries its own beam
            if (torso && now.LookCore) piece.Add(new ModMesh(StobeLook.Core, at));
        }
        if (torso && now.StobeBoosters)
            for (int k = 0; k < 2; k++)
            {
                bool cased = mk2 && now.LookThrusters;
                piece.Add(new ModMesh(!cased ? StobeBooster.Mesh : k == 0 ? StobeLook.ThrusterL : StobeLook.ThrusterR, StobeBooster.Place(d.Pos, d.Rot, k == 0, d.Scale, cased)));
            }
        if (d.Guns && mesh is (BehemothRig.ForearmL or BehemothRig.ForearmR))
        {
            bool left = mesh == BehemothRig.ForearmL, fresh = left ? now.LookFieldGun : now.LookHowitzer;   // 0.48.2: either Stobe
            var wrist = d.Pos + Vector3.Transform(new Vector3(left ? 0.45f : -0.45f, -0.892f, 0.05f), d.Rot) * (BehemothRig.ForearmLen * d.Scale);
            var (cradle, barrel) = StobeCannon.Place(d.Pos, d.Rot, wrist, left, d.Scale, 0f);
            piece.Add(new ModMesh(!fresh ? StobeCannon.Mesh : left ? StobeLook.FieldGun : StobeLook.Howitzer, cradle));
            piece.Add(new ModMesh(!fresh ? StobeCannon.BarrelMesh : left ? StobeLook.FieldBarrel : StobeLook.HowitzerBarrel, barrel));
        }
        if (mk2 && now.LookSkin) for (int i = 0; i < piece.Count; i++) piece[i] = piece[i] with { Mesh = StobeLook.Skin(piece[i].Mesh) };
    }

    /// <summary>0.26.0: the parts of the canon look on one Stobe, by their switches; a part goes with the piece of his arm it sits on.</summary>
    void CanonLook(in BehemothView b, (string Mesh, Vector3 Pos, Quaternion Rot, PartBox Box)[] parts, List<ModMesh> draw, bool tarp)
    {
        var now = AirSettings.Now;
        var on = new List<ModMesh>(9);
        int lost = b.Lost;
        float scale = b.Scale;
        void Add((string Left, string Right, int L, int R)[] set)
        {
            foreach (var (left, right, l, r) in set)
            {
                if (!BehemothPace.Gone((byte)lost, l)) on.Add(new ModMesh(left, Place((parts[l].Pos, parts[l].Rot), scale)));
                on.Add(new ModMesh(right, Place((parts[r].Pos, parts[r].Rot), scale)));
            }
        }
        if (now.LookShoulders) Add(StobeLook.Shoulders);
        if (tarp) on.RemoveAll(m => m.Mesh == StobeLook.Shoulders[0].Left);   // the flat plate would stand through it
        if (now.LookThighs)
        {
            Add(StobeLook.Thighs);
            draw.RemoveAll(m => m.Mesh is BehemothRig.ThighL or BehemothRig.ThighR);   // the plating carries its own beam
        }
        if (now.LookShins) Add(StobeLook.Shins);
        if (now.LookCore) on.Add(new ModMesh(StobeLook.Core, Place((parts[1].Pos, parts[1].Rot), scale)));
        if (now.LookSkin) for (int i = 0; i < draw.Count; i++) draw[i] = draw[i] with { Mesh = StobeLook.Skin(draw[i].Mesh) };
        context.Meshes.Draw($"behemothlook{b.Id}", on);   // a key of its own: a switch flipped does not fade the rest of him
    }

    /// <summary>0.25.2: the back boosters' flames, kept until the tracer list is filled (Missiles empties it after Behemoths has run).</summary>
    readonly List<BlastShader.TracerNow> _boosterFlames = [];

    void Behemoths(AirView view)
    {
        _boosterFlames.Clear();
        _muzzles.Clear();
        _behemothCores.Clear();
        _behemothBeams.Clear();
        int mountedId = 0;
        float dtAlt = (float)Math.Clamp(_now - _behemothLastAltAt, 0.005, 0.25);
        _behemothLastAltAt = _now;
        if (view.Tick != _stobeTick) (_stobeTick, _stobeTickAt) = (view.Tick, _now);
        bool alive = _now - _stobeTickAt < 0.25;   // paused: he does not even breathe
        float wantBlur = 0f;
        foreach (var b in view.Behemoths)
        {
            if (!AirMath.Ok(b.Pos)) continue;
            if (b.HasRider && mountedId == 0) mountedId = b.Id;
            if (_behemothLastAlt.TryGetValue(b.Id, out float prevAlt))
            {
                float climbRate = (b.Altitude - prevAlt) / dtAlt;
                if (climbRate > 120f)
                {
                    float dist = Vector3.Distance(_ear, b.Pos + new Vector3(0f, b.Altitude + 80f * b.Scale, 0f));
                    float near = Math.Clamp(1f - dist / 1400f, 0f, 1f);
                    wantBlur = MathF.Max(wantBlur, Math.Clamp((climbRate - 120f) / 480f, 0f, 1f) * near);
                }
            }
            _behemothLastAlt[b.Id] = b.Altitude;
            var parts = global::PZA.AirCombat.Meitou.Behemoths.BuildParts(b);
            // the pose between the ticks, and the carry-over from one move into the next
            if (!_stobes.TryGetValue(b.Id, out var stobe)) _stobes[b.Id] = stobe = new StobeDrawer();
            var shown = stobe.Step(b, dtAlt, alive);
            for (int i = 0; i < parts.Length && i < shown.Length; i++) parts[i] = (parts[i].Mesh, shown[i].Pos, shown[i].Rot, parts[i].Box);
            if (parts.Length >= 9)
            {
                if (stobe.FistL) parts[5] = (LeftFistMesh, parts[5].Pos, parts[5].Rot, parts[5].Box);
                if (stobe.FistR) parts[8] = (FistMesh, parts[8].Pos, parts[8].Rot, parts[8].Box);
            }
            // His cleaver: on the two magnets on his back, or in the drawn (smoothed) right hand while he shows off
            bool armed = b.ActionKind is global::PZA.AirCombat.Meitou.Behemoths.Flourish or global::PZA.AirCombat.Meitou.Behemoths.Slam;
            float hold = HoldStep(_behemothHold.GetValueOrDefault(b.Id), armed, SwordOut(b.ActionKind, b.ActionU), dtAlt);
            _behemothHold[b.Id] = hold;
            if (parts.Length >= 9 && FistShut(parts[1].Pos, parts[1].Rot, parts[8].Pos, parts[8].Rot, b.Scale, hold, armed)) parts[8] = (FistMesh, parts[8].Pos, parts[8].Rot, parts[8].Box);   // his fingers closed round the grip
            if (b.ActionKind == global::PZA.AirCombat.Meitou.Behemoths.Slam && b.ActionU is >= BehemothSlam.TwoHandsU and <= BehemothSlam.OneHandU) parts[5] = (LeftFistMesh, parts[5].Pos, parts[5].Rot, parts[5].Box);
            var draw = new List<ModMesh>(parts.Length + 4);
            bool signs = b.ActionKind == global::PZA.AirCombat.Meitou.Behemoths.Palm;
            float palmU = 0f;
            if (signs)
            {
                palmU = _palmU.GetValueOrDefault(b.Id, b.ActionU);
                palmU = palmU > b.ActionU || b.ActionU - palmU > 0.05f ? b.ActionU : palmU + (b.ActionU - palmU) * (1f - MathF.Exp(-40f * dtAlt));
                _palmU[b.Id] = palmU;
            }
            else _palmU.Remove(b.Id);
            for (int i = 0; i < parts.Length; i++)
            {
                var (mesh, pos, rot, _) = parts[i];
                if (BehemothPace.Gone(b.Lost, i)) continue;   // 0.23.0: that piece of his left arm has broken off
                if (i is 5 or 8 && parts.Length >= 9) { DrawHand(draw, b, palmU, i == 5, mesh, signs, pos, rot); continue; }
                draw.Add(new ModMesh(mesh, Matrix4x4.CreateScale(b.Scale) * Matrix4x4.CreateFromQuaternion(rot) * Matrix4x4.CreateTranslation(pos)));
            }
            if (parts.Length >= 9)
            {
                var sword = Place(SwordPlace(parts[1].Pos, parts[1].Rot, parts[8].Pos, parts[8].Rot, b.Scale, hold), b.Scale);
                draw.Add(new ModMesh(SwordMesh, sword));
                draw.Add(new ModMesh(RackMesh, Place(SwordPlace(parts[1].Pos, parts[1].Rot, parts[8].Pos, parts[8].Rot, b.Scale, 0f), b.Scale)));
                if (hold > 0f) BladeLight(b.Id, sword, b.Scale, hold, dtAlt, dtAlt <= 1e-5f);
                else { _behemothEdge.Remove(b.Id); StopBladeWhoosh(b.Id); }
                if (b.ActionKind == global::PZA.AirCombat.Meitou.Behemoths.Slam) SlamCracks(b);
                if (signs) PalmLight(b, palmU, parts[5].Pos, parts[8].Pos, parts[8].Rot);
                if (b.Lost is >= 1 and <= 3) _show.Stump(b.Id, parts[6 - b.Lost].Pos, b.Scale);   // the stump smokes as he moves
            }
            // Festive display-only PZA Santa Hat fitted snugly onto Stobe's head with live LEAF-style 2-link wind + inertia cloth physics!
            if (ChristmasMode && parts.Length >= 3)
            {
                var headPos = parts[2].Pos;
                var headRot = parts[2].Rot;
                var hatLocal = b.CylinderHead ? new Vector3(-16f, 224f, 76f) : new Vector3(14f, 118f, 38f);
                var hatTilt = Quaternion.CreateFromYawPitchRoll(0.18f, -0.14f, -0.16f);
                var hatRot = Quaternion.Normalize(headRot * hatTilt);
                var hatPos = headPos + Vector3.Transform(hatLocal * b.Scale, headRot);
                draw.Add(new ModMesh("pza_santa_hat.mesh", Matrix4x4.CreateScale(b.Scale) * Matrix4x4.CreateFromQuaternion(hatRot) * Matrix4x4.CreateTranslation(hatPos)));

                // Step 2-link spring-pendulum cloth chain reacting to Meitou 0.33.0 live wind + Stobe head velocity/acceleration + flutter
                var midAnchor = hatPos + Vector3.Transform(new Vector3(0f, 46f * b.Scale, 0f), hatRot);
                if (!_hatCloth.TryGetValue(b.Id, out var hc))
                {
                    hc = new HatClothState
                    {
                        PrevAnchor = midAnchor,
                        MidDir = Vector3.Normalize(Vector3.Transform(new Vector3(-0.35f, 0.85f, -0.35f), hatRot)),
                        TipDir = Vector3.Normalize(Vector3.Transform(new Vector3(-0.72f, 0.22f, -0.65f), hatRot)),
                    };
                    _hatCloth[b.Id] = hc;
                }
                float hdt = Math.Clamp(dtAlt, 0.002f, 0.04f);
                var headVel = (midAnchor - hc.PrevAnchor) / hdt;
                if (headVel.LengthSquared() > 4000f * 4000f) headVel = Vector3.Zero; // teleport guard
                var headAcc = (headVel - hc.PrevVel) / hdt;
                if (headAcc.LengthSquared() > 2500f * 2500f) headAcc = Vector3.Normalize(headAcc) * 2500f;
                hc.PrevAnchor = midAnchor;
                hc.PrevVel = headVel;

                // Relative airflow = Kenshi weather wind - Stobe's flight/walk velocity + turbulent cloth flutter
                var relAir = _wind - headVel * 0.85f;
                float airSpd = relAir.Length();
                float fltPhase = (float)(_now * (5.5 + Math.Min(airSpd * 0.03, 14.0)) + b.Id * 2.1);
                var flutter = new Vector3(MathF.Sin(fltPhase), MathF.Cos(fltPhase * 1.37f) * 0.55f, MathF.Cos(fltPhase * 0.83f))
                    * (1.6f + MathF.Min(airSpd * 0.035f, 9.5f));
                var force = relAir * 0.042f - headAcc * 0.0085f + flutter + new Vector3(0f, -6.5f, 0f);

                static Vector3 ClampCone(Vector3 dir, Vector3 axis, float maxRad)
                {
                    var d = Vector3.Normalize(dir);
                    var a = Vector3.Normalize(axis);
                    float dot = Math.Clamp(Vector3.Dot(d, a), -1f, 1f);
                    float cosMax = MathF.Cos(maxRad);
                    if (dot >= cosMax) return d;
                    var perp = d - a * dot;
                    float pl = perp.Length();
                    if (pl < 1e-5f) return a;
                    return Vector3.Normalize(a * cosMax + (perp / pl) * MathF.Sin(maxRad));
                }

                // Link 1 (mid crimson cone): stiffer cloth spring clamped within 46 deg of crown axis (smooth continuous fold!)
                var hatUp = Vector3.Transform(Vector3.UnitY, hatRot);
                var restMid = Vector3.Normalize(Vector3.Transform(new Vector3(-0.30f, 0.90f, -0.32f), hatRot));
                var midTarget = ClampCone(restMid * 18f + force * 0.72f, hatUp, 0.80f);
                hc.MidVel += (midTarget - hc.MidDir) * (42f * hdt);
                hc.MidVel *= MathF.Exp(-7.0f * hdt);
                hc.MidDir = ClampCone(hc.MidDir + hc.MidVel * hdt, hatUp, 0.82f);
                var midRot = FromToY(hc.MidDir, hatRot);
                draw.Add(new ModMesh("pza_santa_hat_mid.mesh", Matrix4x4.CreateScale(b.Scale) * Matrix4x4.CreateFromQuaternion(midRot) * Matrix4x4.CreateTranslation(midAnchor)));

                // Link 2 (upper drooping tail + pom-pom): looser cloth fold clamped within 64 deg of mid axis (graceful S-curve, never kinks!)
                var tipAnchor = midAnchor + hc.MidDir * (82f * b.Scale);
                var restTip = Vector3.Normalize(Vector3.Transform(new Vector3(-0.74f, -0.18f, -0.64f), hatRot));
                var tipTarget = ClampCone(restTip * 9.5f + force * 1.45f + flutter * 0.55f, hc.MidDir, 1.12f);
                hc.TipVel += (tipTarget - hc.TipDir) * (28f * hdt);
                hc.TipVel *= MathF.Exp(-5.0f * hdt);
                hc.TipDir = ClampCone(hc.TipDir + hc.TipVel * hdt, hc.MidDir, 1.15f);
                var tipRot = FromToY(hc.TipDir, midRot);
                draw.Add(new ModMesh("pza_santa_hat_tip.mesh", Matrix4x4.CreateScale(b.Scale) * Matrix4x4.CreateFromQuaternion(tipRot) * Matrix4x4.CreateTranslation(tipAnchor)));
            }
            // 0.25.2: his back jet boosters (the canon look, a setting): an engine on each side of his back, alight when his jets are
            bool canon = AirSettings.Now.StobeCanon;
            if (AirSettings.Now.StobeBoosters && parts.Length >= 2)
            {
                bool cased = canon && AirSettings.Now.LookThrusters;
                float jet = cased ? StobeLook.ThrusterSize : 1f;
                var jets = new List<ModMesh>(2);
                for (int k = 0; k < 2; k++)
                {
                    jets.Add(new ModMesh(!cased ? StobeBooster.Mesh : k == 0 ? StobeLook.ThrusterL : StobeLook.ThrusterR, StobeBooster.Place(parts[1].Pos, parts[1].Rot, k == 0, b.Scale, cased)));
                    if (!b.ThrustersOn) continue;
                    var (mouth, dir) = StobeBooster.Mouth(parts[1].Pos, parts[1].Rot, k == 0, b.Scale, cased);
                    float t = (float)(_now % 1000.0), beat = 1f + 0.10f * MathF.Sin(t * 37f + k * 2f + b.Id) + 0.06f * MathF.Sin(t * 83f + k);
                    _boosterFlames.Add(new BlastShader.TracerNow(mouth + dir * (330f * b.Scale * jet * beat), mouth - dir * (30f * b.Scale * jet), 52f * b.Scale * jet, 1.5f * beat, 0.03f, 2f, t * 5f + k * 1.7f + b.Id));
                }
                context.Meshes.Draw($"behemothjets{b.Id}", jets);
            }
            // His arm cannons: one heavy barrel on the back of each forearm, over the fist; the barrel slides back as it fires
            if (b.ArmGuns && parts.Length >= 9)
            {
                var guns = new List<ModMesh>(4);   // a key of their own: bolted on or off, the rest of him does not fade
                for (int k = 0; k < 2; k++)
                {
                    int arm = k == 0 ? 4 : 7;
                    if (BehemothPace.Gone(b.Lost, arm)) continue;   // it went with his forearm
                    bool fresh = k == 0 ? AirSettings.Now.LookFieldGun : AirSettings.Now.LookHowitzer;   // 0.48.2 (user): the same guns with Mk II on or off
                    var gun = StobeLook.Gun(k == 0);
                    var (cradle, barrel) = StobeCannon.Place(parts[arm].Pos, parts[arm].Rot, parts[arm + 1].Pos, k == 0, b.Scale, StobeCannon.Kick(b, k == 0), fresh ? gun.Slide : StobeCannon.Slide);
                    guns.Add(new ModMesh(!fresh ? StobeCannon.Mesh : k == 0 ? StobeLook.FieldGun : StobeLook.Howitzer, cradle));
                    guns.Add(new ModMesh(!fresh ? StobeCannon.BarrelMesh : k == 0 ? StobeLook.FieldBarrel : StobeLook.HowitzerBarrel, barrel));
                    if (fresh)   // the shell starts where the older, longer barrel ended (the simulation's place): its flash is drawn at this one's mouth
                        _muzzles.Add((StobeCannon.Muzzle(parts[arm].Pos, parts[arm].Rot, parts[arm + 1].Pos, k == 0, b.Scale).Pos,
                            StobeCannon.Muzzle(parts[arm].Pos, parts[arm].Rot, parts[arm + 1].Pos, k == 0, b.Scale, gun.Axis, gun.MuzzleZ).Pos, 240f * b.Scale));   // as far as the wrist: a shot at something close starts there
                }
                context.Meshes.Draw($"behemothguns{b.Id}", guns);
            }
            bool tarp = false;
            if (canon && AirSettings.Now.LookTarp)   // 0.28.0: the cloth is LEAF's; without it he keeps the plate
            {
                _tarps.Look(_now);
                tarp = _tarps.Draw(context.Meshes, b, parts, hold < 0.05f);
            }
            if (canon && parts.Length >= 15) CanonLook(b, parts, draw, tarp);
            context.Meshes.Draw($"behemoth{b.Id}", [.. draw]);
            // Compact recessed blue-phosphorous nuclear chest core with strong heartbeat pulse (parts[1] = Torso)
            Vector3 chestCenter = default;
            if (parts.Length >= 2 && _behemothCores.Count < BlastShader.CoreSlots)
            {
                bool open = canon && AirSettings.Now.LookCore;   // 0.26.0: the bulb in its housing
                chestCenter = parts[1].Pos + Vector3.Transform((open ? StobeLook.CoreAt : new Vector3(0f, 122f, 60f)) * b.Scale, parts[1].Rot);
                bool surge = b.ThrustersOn || b.ActionKind is 3 or 4 or 5;
                float speed = b.ActionKind == 5 ? 9.5f : surge ? 4.4f : 2.1f;
                float wave = 0.5f + 0.5f * MathF.Sin((float)_now * speed + b.Id * 1.7f);
                float beat = wave * wave * wave;   // dramatic dim-to-bright nuclear reactor heartbeat pulse!
                float pulse = b.ActionKind == 5 ? (1.45f + 1.15f * beat) : surge ? (0.62f + 0.92f * beat) : (0.32f + 0.96f * beat);
                pulse *= BehemothEyes.Power(b, _now);
                _behemothCores.Add(new BlastShader.CoreNow(chestCenter, (open ? StobeLook.CoreGlow : 24f) * b.Scale, pulse, 145f * b.Scale, b.Team != 0 ? 3f : 0f));
            }
            // Living Robot Eyes (adapted from TimeLight Living Eyes by pizzy00): breathing optical lenses, shutter blinks,
            // ballistic saccades, voice-reactive flare, and calm-amber -> alert-cyan -> battle-crimson mood shift!
            // Anchored directly to the exact round eye-bulb caps on pza_behemoth_head.mesh:
            //   +X (viewer right / tilted lower): (33.6, 44.5, 114.5)
            //   -X (viewer left  / tilted higher): (-39.8, 61.9, 110.5)
            if (parts.Length >= 3 && _behemothCores.Count + 2 <= BlastShader.CoreSlots)
            {
                var eyeOut = _behemothEyes.Step(b, parts[2].Pos, parts[2].Rot, _ear, _now);
                var eyeL = parts[2].Pos + Vector3.Transform((new Vector3(33.6f, 44.5f, 114.5f) + eyeOut.LocalOffsetL) * b.Scale, parts[2].Rot);
                var eyeR = parts[2].Pos + Vector3.Transform((new Vector3(-39.8f, 61.9f, 110.5f) + eyeOut.LocalOffsetR) * b.Scale, parts[2].Rot);
                float eyeRad = 11.5f * b.Scale * eyeOut.RadiusScale;
                float eyeReach = 68f * b.Scale;
                float eyeModeL = eyeOut.Mode, eyeModeR = eyeOut.Mode, eyeInt = eyeOut.Intensity * BehemothEyes.Power(b, _now);
                if (ChristmasMode && b.ActionKind is 3 or 4)
                {
                    // Christmas missile launch flicker: alternating crimson RED (3) and emerald GREEN (5)!
                    bool flip = ((int)(_now * 14.0) & 1) == 0;
                    eyeModeL = flip ? 3f : 5f;
                    eyeModeR = flip ? 5f : 3f;
                    eyeInt = MathF.Max(eyeInt, 2.25f);
                }
                _behemothCores.Add(new BlastShader.CoreNow(eyeL, eyeRad, eyeInt, eyeReach, eyeModeL));
                _behemothCores.Add(new BlastShader.CoreNow(eyeR, eyeRad, eyeInt, eyeReach, eyeModeR));
            }
            // Anime Beam Charge Sphere (state-driven telegraphing during the 0.75 s buildup before beam eruption!)
            if (b.LaserChargeU > 0.01f && parts.Length >= 2 && _behemothCores.Count < BlastShader.CoreSlots)
            {
                float cu = b.LaserChargeU;
                float sNorm = Math.Clamp(b.Scale / BehemothRig.ScaleIronGiant, 0.4f, 4f);
                var chargeAt = parts[1].Pos + Vector3.Transform(new Vector3(0f, 122f, 88f) * b.Scale, parts[1].Rot);
                float jitter = 1f + 0.14f * MathF.Sin((float)_now * 48f);
                // Swells to peak energy then compresses slightly right before climax ignition!
                float rCharge = (16f + 36f * MathF.Sin(cu * MathF.PI * 0.78f)) * b.Scale * jitter;
                _behemothCores.Add(new BlastShader.CoreNow(chargeAt, rCharge, 1.4f + 3.2f * cu * cu, 220f * b.Scale, 4f));
                context.KeepEffect("kenshi_sparks", EffectAnchor.Tracked($"bh.lchg{b.Id}", chargeAt).Sized(0.8f + 1.1f * cu * sNorm), 0.25f);
            }
            // Volumetric HDR Nuclear Chest Beam + Twin Eye Lasers (ActionKind == 5)!
            if (b.LaserActive && b.LaserPower > 0.01f && parts.Length >= 3 && AirMath.Ok(b.LaserEnd) && _behemothBeams.Count + 3 <= BlastShader.BeamSlots)
            {
                float sNorm = Math.Clamp(b.Scale / BehemothRig.ScaleIronGiant, 0.4f, 4f);
                float phase = (float)_now;
                var eyeL = parts[2].Pos + Vector3.Transform(new Vector3(33.6f, 44.5f, 114.5f) * b.Scale, parts[2].Rot);
                var eyeR = parts[2].Pos + Vector3.Transform(new Vector3(-39.8f, 61.9f, 110.5f) * b.Scale, parts[2].Rot);
                // Main nuclear chest reactor beam (cyan-blue for Stobe, searing crimson-amber for Rival Behemoth!)
                _behemothBeams.Add(new BlastShader.BeamNow(chestCenter, b.LaserEnd, 14f * b.Scale, 2.2f * b.LaserPower, phase, b.Team != 0 ? 1f : 0f));
                // Twin searing crimson-amber Iron Giant eye beams converging on the exact sweep point
                _behemothBeams.Add(new BlastShader.BeamNow(eyeL, b.LaserEnd, 5.5f * b.Scale, 1.85f * b.LaserPower, phase * 1.3f, 1f));
                _behemothBeams.Add(new BlastShader.BeamNow(eyeR, b.LaserEnd, 5.5f * b.Scale, 1.85f * b.LaserPower, phase * 1.3f + 1.2f, 1f));
                // Scorching smoke & sparks rising where the beam slices the ground
                context.KeepEffect("kenshi_sparks", EffectAnchor.Tracked($"bh.lspk{b.Id}", b.LaserEnd).Sized(1.2f * sNorm), 0.35f);
                context.KeepEffect("kenshi_smoke1", EffectAnchor.Tracked($"bh.lsmk{b.Id}", b.LaserEnd).Sized(1.4f * sNorm), 0.45f);
            }
            // Visual battle-damage telegraph: smoking & sparking when wounded by Foundry guns!
            if (b.MaxHp > 0f && b.Hp < b.MaxHp * 0.65f && parts.Length >= 2)
            {
                float sNorm = Math.Clamp(b.Scale / BehemothRig.ScaleIronGiant, 0.4f, 4f);
                var dmgAt = parts[1].Pos + Vector3.Transform(new Vector3(20f, 110f, 20f) * b.Scale, parts[1].Rot);
                context.KeepEffect("kenshi_smoke1", EffectAnchor.Tracked($"bh.dsmk{b.Id}", dmgAt).Sized(1.1f * sNorm), 0.6f);
                if (b.Hp < b.MaxHp * 0.35f)
                {
                    var dmgAt2 = parts[1].Pos + Vector3.Transform(new Vector3(-28f, 145f, 15f) * b.Scale, parts[1].Rot);
                    context.KeepEffect("bigblacksmoke", EffectAnchor.Tracked($"bh.dblk{b.Id}", dmgAt2).Sized(0.95f * sNorm), 0.6f);
                    context.KeepEffect("kenshi_sparks", EffectAnchor.Tracked($"bh.dspk{b.Id}", dmgAt2).Sized(1.0f * sNorm), 0.45f);
                }
            }
            // Blue-phosphorous HDR jet thruster plumes + thin smoke ribbons + billowing O-ring plumes on ascent!
            if (b.ThrustersOn && parts.Length >= 15)
            {
                float sNorm = Math.Clamp(b.Scale / BehemothRig.ScaleIronGiant, 0.4f, 4f);
                var backDir = Vector3.Transform(new Vector3(0f, -0.55f, -0.83f), parts[11].Rot);
                var jetL = parts[11].Pos + Vector3.Transform(new Vector3(26f, -35f, -45f) * b.Scale, parts[11].Rot);
                var jetR = parts[14].Pos + Vector3.Transform(new Vector3(-26f, -35f, -45f) * b.Scale, parts[14].Rot);
                float jetPulse = 1.55f + 0.35f * MathF.Sin((float)_now * 24f + b.Id);
                if (_behemothCores.Count + 6 <= BlastShader.CoreSlots)
                {
                    // 3-node electric-blue Mach diamond jet plume trailing cleanly out of each heel booster bell!
                    _behemothCores.Add(new BlastShader.CoreNow(jetL, 22f * b.Scale, jetPulse, 155f * b.Scale));
                    _behemothCores.Add(new BlastShader.CoreNow(jetL + backDir * (30f * b.Scale), 17f * b.Scale, jetPulse * 0.78f, 100f * b.Scale));
                    _behemothCores.Add(new BlastShader.CoreNow(jetL + backDir * (64f * b.Scale), 13f * b.Scale, jetPulse * 0.50f, 65f * b.Scale));
                    _behemothCores.Add(new BlastShader.CoreNow(jetR, 22f * b.Scale, jetPulse, 155f * b.Scale));
                    _behemothCores.Add(new BlastShader.CoreNow(jetR + backDir * (30f * b.Scale), 17f * b.Scale, jetPulse * 0.78f, 100f * b.Scale));
                    _behemothCores.Add(new BlastShader.CoreNow(jetR + backDir * (64f * b.Scale), 13f * b.Scale, jetPulse * 0.50f, 65f * b.Scale));
                }
                // Thin rocket smoke ribbons trailing behind both heel nozzles
                context.KeepEffect("kenshi_smoke3_small", EffectAnchor.Tracked($"bh.sl{b.Id}", jetL + backDir * (48f * b.Scale)).Sized(0.75f * sNorm), 0.55f);
                context.KeepEffect("kenshi_smoke3_small", EffectAnchor.Tracked($"bh.sr{b.Id}", jetR + backDir * (48f * b.Scale)).Sized(0.75f * sNorm), 0.55f);

                // Billowing horizontal O-ring smoke plume + condensation ring every 0.35 s during high-speed ascent!
                if (b.AscentPose > 0.35f && _now - _lastORingAt >= 0.35)
                {
                    _lastORingAt = _now;
                    var ringCenter = (jetL + jetR) * 0.5f - new Vector3(0f, 38f * b.Scale, 0f);
                    float ringR = 52f * b.Scale;
                    const int puffs = 8;
                    for (int k = 0; k < puffs; k++)
                    {
                        float a = k * (MathF.Tau / puffs) + (float)_now;
                        var pt = ringCenter + new Vector3(MathF.Cos(a) * ringR, 0f, MathF.Sin(a) * ringR);
                        Layer("kenshi_smoke3_small", pt, 1.4f, 0.65f * sNorm);
                    }
                    _blasts.Add(0, ringCenter, SimSeconds(view.Tick, 0f));   // crisp refractive Mach condensation O-ring!
                }
            }
        }
        wantBlur = MathF.Max(wantBlur, FlightView.SpeedBlur);
        _ascentBlur += (wantBlur - _ascentBlur) * MathF.Min(1f, dtAlt * 7f);
        if (_ascentBlur < 0.004f && wantBlur == 0f) _ascentBlur = 0f;
        PollBehemothPilot(view, mountedId);
        if (CamExit.TakeCue()) TriggerBehemothCue();
        if (CamExit.TakeVestCue()) TriggerVestCue();
        _cue.Frame(view, cmd => context.Enqueue(cmd));
        _vestCue.Frame(view, cmd => context.Enqueue(cmd), _steered);
        foreach (var d in view.BehemothDebris)
        {
            if (!AirMath.Ok(d.Pos)) continue;
            var m = Matrix4x4.CreateScale(d.Scale) * Matrix4x4.CreateFromQuaternion(d.Rot) * Matrix4x4.CreateTranslation(d.Pos);
            var piece = new List<ModMesh>(6) { new(d.Mesh, m) };
            if (d.Mesh == BehemothRig.Torso) piece.Add(new ModMesh(RackMesh, Place(SwordPlace(d.Pos, d.Rot, default, Quaternion.Identity, d.Scale, 0f), d.Scale)));
            PieceLook(d, m, piece);
            context.Meshes.Draw($"bdebris{d.Id}", piece);
        }
    }
    /// <summary>Display-only Christmas mode (0.31.0: the setting Auto / On / Off; Auto: December by the player's own clock): Stobe's Santa Hat + Santa's Sleigh & Rudolph Reindeer missiles + Candy Cane & Present bursts (out in 0.40.2, back since 0.40.4; only while this is true, and gone at once when it is not; zero StateHash impact).</summary>
    public static bool ChristmasMode => Sleigh.Festive(AirSettings.Now.ChristmasLooks, DateTime.Now, MeitouChristmas.Off);

    sealed class XmasProp { public Vector3 Pos, Vel, Ang, Spin; public float FloorY, Scale; public double Born; public bool IsCane; }
    readonly List<XmasProp> _xmasProps = [];
    double _xmasLast;
    const int MaxXmasProps = 96;

    void SpawnXmasBurst(Vector3 at, byte fxKind, long seq)
    {
        if (!ChristmasMode || !AirMath.Ok(at)) return;
        int count = fxKind == 16 ? 26 : fxKind is 9 or 14 or 18 or AirBombs.Fx ? 16 : 10;
        float speedBase = fxKind == 16 ? 260f : fxKind is 9 or 14 or 18 or AirBombs.Fx ? 165f : 115f;
        float scaleBase = fxKind == 16 ? 2.4f : fxKind is 9 or 14 or 18 or AirBombs.Fx ? 1.55f : 1.15f;
        uint h = (uint)(seq * 2654435761L) ^ (uint)BitConverter.SingleToInt32Bits(at.X);
        static float H01(uint x) { x ^= x >> 16; x *= 0x7feb352du; x ^= x >> 15; x *= 0x846ca68bu; x ^= x >> 16; return (x & 0xFFFFFFu) / (float)0x1000000u; }
        for (int i = 0; i < count; i++)
        {
            if (_xmasProps.Count >= MaxXmasProps) _xmasProps.RemoveAt(0);
            uint hi = h ^ (uint)(i * 7919 + 37);
            float ang = H01(hi) * MathF.Tau;
            float spd = speedBase * (0.45f + 0.85f * H01(hi ^ 0x517cc1b7u));
            float vy = speedBase * (0.65f + 0.95f * H01(hi ^ 0x9e3779b9u));
            _xmasProps.Add(new XmasProp
            {
                Pos = at + new Vector3(MathF.Cos(ang) * 8f, 6f, MathF.Sin(ang) * 8f),
                Vel = new Vector3(MathF.Cos(ang) * spd, vy, MathF.Sin(ang) * spd),
                Ang = new Vector3(H01(hi ^ 11u) * MathF.Tau, H01(hi ^ 23u) * MathF.Tau, H01(hi ^ 37u) * MathF.Tau),
                Spin = new Vector3((H01(hi ^ 53u) - 0.5f) * 11f, (H01(hi ^ 71u) - 0.5f) * 11f, (H01(hi ^ 89u) - 0.5f) * 11f),
                FloorY = at.Y + 2f,
                Scale = scaleBase * (0.75f + 0.65f * H01(hi ^ 107u)),
                Born = _now,
                IsCane = (i & 1) == 0,
            });
        }
    }

    void StepXmasProps()
    {
        if (!ChristmasMode) { _xmasProps.Clear(); return; }
        if (_xmasProps.Count == 0) { _xmasLast = _now; return; }
        float dt = _xmasLast > 0 ? (float)Math.Clamp(_now - _xmasLast, 0.001, 0.05) : 0.016f;
        _xmasLast = _now;
        var meshes = new List<ModMesh>(_xmasProps.Count);
        for (int i = _xmasProps.Count - 1; i >= 0; i--)
        {
            var p = _xmasProps[i];
            float age = (float)(_now - p.Born);
            if (age > 9.0f) { _xmasProps.RemoveAt(i); continue; }
            p.Vel.Y -= 260f * dt;
            p.Pos += p.Vel * dt;
            p.Ang += p.Spin * dt;
            if (p.Pos.Y < p.FloorY)
            {
                p.Pos.Y = p.FloorY;
                p.Vel.Y = MathF.Abs(p.Vel.Y) * 0.42f;
                p.Vel.X *= 0.72f;
                p.Vel.Z *= 0.72f;
                p.Spin *= 0.68f;
            }
            float fade = age > 7.5f ? Math.Clamp((9.0f - age) / 1.5f, 0.01f, 1f) : 1f;
            var rot = Quaternion.CreateFromYawPitchRoll(p.Ang.Y, p.Ang.X, p.Ang.Z);
            var m = Matrix4x4.CreateScale(p.Scale * fade) * Matrix4x4.CreateFromQuaternion(rot) * Matrix4x4.CreateTranslation(p.Pos);
            meshes.Add(new ModMesh(p.IsCane ? "pza_candy_cane.mesh" : "pza_christmas_present.mesh", m));
        }
        if (meshes.Count > 0) context.Meshes.Draw("xmas.burst", meshes);
    }

    sealed class HatClothState { public Vector3 PrevAnchor, PrevVel, MidDir, MidVel, TipDir, TipVel; }
    readonly Dictionary<int, HatClothState> _hatCloth = [];
    Vector3 _wind;

    static Quaternion FromToY(Vector3 dir, Quaternion refRot)
    {
        var up = Vector3.Normalize(dir);
        var refFwd = Vector3.Transform(Vector3.UnitZ, refRot);
        var right = Vector3.Cross(up, refFwd);
        if (right.LengthSquared() < 1e-4f) right = Vector3.Cross(up, Vector3.UnitX);
        right = Vector3.Normalize(right);
        var fwd = Vector3.Cross(right, up);
        var m = new Matrix4x4(
            right.X, right.Y, right.Z, 0f,
            up.X,    up.Y,    up.Z,    0f,
            fwd.X,   fwd.Y,   fwd.Z,   0f,
            0f,      0f,      0f,      1f);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
    }

    /// <summary>The nozzle behind the rocket's middle (u): the smoke trail starts there.</summary>
    public const float RocketTail = 7.5f;
    const int MaxVoices = 32;
    readonly Dictionary<int, ModStream> _motors = [];
    readonly List<(ModStream S, double Until)> _shots = [];
    readonly HashSet<int> _trails = [];
    long _lastFx = -1;
    readonly BlastList _blasts = new();
    readonly FlipList _flips = new();
    static double SimSeconds(long tick, float alpha) => (tick + (double)Math.Clamp(alpha, 0f, 1f)) / 30.0;
    /// <summary>The player's factions in the last frame's snapshot (the right-click menu asks: is this animal yours?).</summary>
    HashSet<int> _lastSnapshotFactions = [];
    int _frames;
    readonly List<(long Id, Vector3 Position, Vector3 Velocity)> _birdList = [];
    readonly List<(long Id, Vector3 At)> _downed = [];
    /// <summary>Frames between bird copies sent to the simulation, and how far past a mount's range a bird is still sent (u).</summary>
    const int BirdEvery = 6;
    const float BirdMargin = 200f;
    volatile AirView? _last;
    /// <summary>The last snapshot's view (the guns window reads it).</summary>
    public AirView? Last => _last;
    /// <summary>0.6.0: the guns window's queued picks run in the frame (<see cref="GunWindow.Drain"/>).</summary>
    public GunWindow? Guns { get; set; }
    public FoundryDock? Dock { get; set; }
    global::Meitou.Simulation.WorldSnapshot? _snapshot;
    public global::Meitou.Simulation.WorldSnapshot? Snapshot => _snapshot;
    long _saidSeen, _run;
    Vector3 _ear, _audioEar;
    static readonly System.Reflection.FieldInfo? s_frameHost = typeof(ModFrame).GetField("_host", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
    static System.Reflection.PropertyInfo? s_hostConfig, s_hearSelected;
    static bool s_hearChecked;

    Vector3 ResolveAudioEar(ModFrame f)
    {
        if (!s_hearChecked && s_frameHost is not null)
        {
            s_hearChecked = true;
            try
            {
                var host = s_frameHost.GetValue(f);
                s_hostConfig = host?.GetType().GetProperty("Config");
                var cfg = s_hostConfig?.GetValue(host);
                s_hearSelected = cfg?.GetType().GetProperty("HearFromSelected");
            }
            catch { }
        }
        bool hearSel = false;
        if (s_hearSelected is not null && s_frameHost is not null && s_hostConfig is not null)
        {
            try
            {
                var host = s_frameHost.GetValue(f);
                var cfg = host is not null ? s_hostConfig.GetValue(host) : null;
                hearSel = cfg is not null && s_hearSelected.GetValue(cfg) is true;
            }
            catch { }
        }
        if (hearSel && f.Selected.Count > 0 && _snapshot is { } snap)
        {
            var leadId = f.Selected[0];
            for (int i = 0; i < snap.Characters.Count; i++)
            {
                if (snap.Characters[i].Id == leadId)
                    return snap.Characters[i].Position + new Vector3(0f, 17f, 0f);
            }
        }
        return f.CameraEye;
    }

    /// <summary>
    /// Computes distance/volume from what the camera sees (_ear) while placing the 3D emitter relative to Meitou's
    /// actual audio listener (_audioEar = selected character when HearFromSelected is ON, else CameraEye),
    /// so WwisePlayer's 100 m LooseReach never silences distant bombs/MIRVs/artillery!
    /// </summary>
    (Vector3 At, float Volume) PlaceSound(Vector3 fxAt, float vol)
    {
        var near = Gunnery.Heard(_ear, fxAt, vol);
        return (_audioEar + (near.At - _ear), near.Volume);
    }
    readonly ShellCam _shellCam = new();
    double _now;
    bool _said;

    /// <summary>0.6.0: each line the simulation said to the player is shown once on the interface's notice line (a refusal in red). A first
    /// frame after a load shows nothing old: the numbers start again with the simulation.</summary>
    void Said(AirView view, ModFrame frame)
    {
        if (view.Said.Length > 0 && view.Said[^1].Seq < _saidSeen) _saidSeen = 0;   // a new game or load restarted the numbers
        foreach (var (seq, bad, text, args) in view.Said)
        {
            if (seq <= _saidSeen) continue;
            // the gun's name among the places is translated too
            frame.Notify(context.Tr(text, [.. args.Select(a => (object)context.Tr(a))]), bad);
            Counters.Add(bad ? "say.error" : "say.info");
            _saidSeen = seq;
        }
    }

    public void Frame(ModFrame frame)
    {
        try
        {
            // 0.9.2: ModFrame.Seconds is the time since the last frame, not a clock (0.5.1-0.9.1 used it as one: the shell camera's pause
            // between follows never ended, so it followed only once a session); the clock is their sum
            _now += frame.Seconds;
            MeitouChristmas.Look(context.Meshes);
            // 0.17.12: a joined game (multiplayer) has no world here: the note once, and the settings are the server's own
            NetLink.Frame(frame);
            if (!NetLink.Joined) s_drove = Environment.TickCount64;
            _lastSnapshotFactions = [.. frame.Snapshot.Characters.Where(c => c.IsPlayer).Select(c => c.Faction)];
            var view = frame.Snapshot.Extra<AirView>();
            if (view is null) return;
            if (view.Run != _run)
            {
                // 0.12.2: a load or new game made a new simulation, whose burst numbers start again at 1. 0.7.1-0.12.1 only noticed when the
                // newest number was below the last one seen, so a load that came after more bursts than the new world had made skipped every
                // blast until the new numbers passed the old ones (the user's log, 2026-12-11: after a reload, four IEDs went off and none drew)
                if (_run != 0) Counters.Add("draw.new_run");
                _run = view.Run;
                _lastFx = -1;
                _saidSeen = 0;
                _blasts.Clear();
                _flips.Clear();
                _showMade?.Clear();
                _planeSound?.Forget();
                Hits.Forget();
                CarbineAimPose.Clear();
                PistolPose.Publish([], 0f);
                _cases.Clear();
                _collapse.Clear();
                PilotPose.Publish([]);
            }
            CamExit.TextInputFocused = frame.TextInputFocused;
            _last = view;
            _snapshot = frame.Snapshot;
            StrikeCaller = CallerOf(view, frame.Selected);
            _ear = frame.CameraEye;
            _audioEar = ResolveAudioEar(frame);
            var w = frame.Weather;
            _wind = new Vector3(w.WindDirection.X, 0f, w.WindDirection.Y) * w.WindSpeed;
            // paused and stepped tick by tick (tests, filming): the ticks are the clock
            PistolPose.Publish(view.Pistols, frame.Paused ? Math.Clamp((view.Tick - _handTick) / 30f, 0f, 0.25f) : (float)Math.Clamp(frame.Seconds, 0.0, 0.25));
            _handTick = view.Tick;
            DrawHandGuns(view);
            Hits.Frame(view, frame, _audioEar, _now);
            CarbineAimPose.UpdateFrame((float)Math.Clamp(frame.Seconds, 0.0, 0.25), view.Carbines, frame.CameraEye, frame.CameraTarget);
            DroneFeed.BindHost(frame);   // 0.17.24: direct StrategyCamera belly gimbal for the targeting pod
            Guns?.Drain(frame);
            Dock?.Drain(frame);
            // 0.9.0: the charges' size follows the setting (a command, so the simulation stays deterministic); asked again at most once a second
            bool wantBig = !AirSettings.Now.ClassicCharges;
            if (!NetLink.Joined && view.BigCharges != wantBig && _now - _sizeAsked > 1.0)
            {
                _sizeAsked = _now;
                context.Enqueue(new ChargeCommand("size", wantBig ? 1 : 0) { Tick = frame.Tick + 1 });
            }
            // 0.16.0: the vests' dead-man switch follows its setting the same way
            bool wantDeadMan = AirSettings.Now.VestDeadMan;
            if (!NetLink.Joined && view.VestDeadMan != wantDeadMan && _now - _deadManAsked > 1.0)
            {
                _deadManAsked = _now;
                context.Enqueue(new ChargeCommand("deadman", wantDeadMan ? 1 : 0) { Tick = frame.Tick + 1 });
            }
            VestLights(view);
            VestWatch(view);
            bool wantTown = AirSettings.Now.TownDamage;
            if (!NetLink.Joined && view.TownDamage != wantTown && _now - _townAsked > 1.0)
            {
                _townAsked = _now;
                context.Enqueue(new ChargeCommand("town", wantTown ? 1 : 0) { Tick = frame.Tick + 1 });
            }
            bool wantFlak = AirSettings.Now.FlakGround;
            if (!NetLink.Joined && view.FlakGround != wantFlak && _now - _flakAsked > 1.0)
            {
                _flakAsked = _now;
                context.Enqueue(new ChargeCommand("flakground", wantFlak ? 1 : 0) { Tick = frame.Tick + 1 });
            }
            bool wantFalls = AirSettings.Now.BuildingDamage;
            if (!NetLink.Joined && view.BuildingDamage != wantFalls && _now - _fallsAsked > 1.0)
            {
                _fallsAsked = _now;
                context.Enqueue(new ChargeCommand("buildings", wantFalls ? 1 : 0) { Tick = frame.Tick + 1 });
            }
            // 0.17.13: the missile's ruins follow "Missile aftermath" + "Aftermath: ruins" the same way (a server reads its own)
            bool wantRuins = AirSettings.Now.Aftermath && AirSettings.Now.AftermathRuins;
            if (!NetLink.Joined && view.MissileRuins != wantRuins && _now - _ruinsAsked > 1.0)
            {
                _ruinsAsked = _now;
                context.Enqueue(new ChargeCommand("missileruins", wantRuins ? 1 : 0) { Tick = frame.Tick + 1 });
            }
            // 0.33.0: the radiation setting the same way (days of hot ground, -1 off)
            int wantRad = RadiationZones.Wanted(AirSettings.Now);
            if (!NetLink.Joined && view.RadiationDays != wantRad && _now - _radAsked > 1.0)
            {
                _radAsked = _now;
                context.Enqueue(new ChargeCommand("radiation", wantRad) { Tick = frame.Tick + 1 });
            }
            Counter(view, frame);
            _steered = frame.Selected.Count > 0 ? frame.Selected[0] : global::Meitou.Simulation.CharacterId.None;
            Said(view, frame);
            Aim(view, frame);
            Mounts(view);
            _sleighs = 0;
            Silos(view);   // 0.17.0
            Behemoths(view);
            Charges(view);
            Birds(view);
            Visuals.Dots = view.Dots;
            var before = frame.PreviousSnapshot?.Extra<AirView>();
            Missiles(view, before, frame.Alpha);
            // 0.17.14: the drone feed (before the shell camera, which stands aside while it is open); its exits are the camera's: Esc, a walking
            // key, the pad (a right click is the feed's mode switch)
            if (!NetLink.Joined)
            {
                DroneFeed.Frame(view, before, frame.Alpha, _now, frame.Tick, c => context.Enqueue(c), frame.Selected.Count > 0 ? frame.Selected[0] : global::Meitou.Simulation.CharacterId.None, frame.CameraTarget);
                if (DroneFeed.Active)
                {
                    CamExit.Active = true;
                    CamExit.Pad();
                    if (CamExit.Take() is { Length: > 0 } why && why != "right click" && why != "walking key") DroneFeed.Close(why);
                }
            }
            if (!NetLink.Joined) FlightView.Frame(view, before, frame, c => context.Enqueue(c));
            if (FlightView.SeatMissing()) frame.Notify(context.Tr(FlightView.NoSeat), false);
            if (FlightView.Supplied()) frame.Notify(context.Tr(FlightView.PlaneSupplied), false);
            DrawPlanes(view, before, frame);
            if (!_shipOff)
                try { (_ship ??= new ShipShow(context)).Frame(view, before, frame); }
                catch (Exception e) { Log.Exception("ship", e); _shipOff = true; }
            DrawDrones(view, before, frame.Alpha);
            _shellCam.Frame(view, before, frame.Alpha, _now);
            _simNow = SimSeconds(view.Tick, frame.Alpha);
            Bursts(view);
        DrawHurt(view);
            _show.Step(_simNow);
            StepXmasProps();
            _ragdoll.Frame(view, _now);   // 0.9.2: the bodies a blast reached, to PZA's Active Ragdoll
            // 0.8.0: the shockwaves age on the simulation's clock (pause and slow motion hold them)
            var (blasts, jolt) = _blasts.Step(SimSeconds(view.Tick, frame.Alpha), _ear);
            // Drain and animate Scrap Carbine high-speed golden-white bullet tracers + impact sparks
            while (Carbines.Tracers.TryDequeue(out var tr))
                _carbineTracers.Add((tr, _simNow, false));
            for (int i = _carbineTracers.Count - 1; i >= 0; i--)
            {
                var (tr, born, sparked) = _carbineTracers[i];
                var seg = tr.To - tr.From;
                float dist = seg.Length();
                float flight = dist > 1f ? dist / MathF.Max(200f, tr.Speed) : 0.02f;
                float age = (float)Math.Max(0.0, _simNow - born);
                if (age >= flight && !sparked)
                {
                    sparked = true;
                    _carbineTracers[i] = (tr, born, true);
                    if (tr.BodyHit)
                    {
                        Layer("kenshi_sparks", tr.To, 0.25f, 0.85f);
                        if (_behemothCores.Count < BlastShader.CoreSlots)
                            _behemothCores.Add(new BlastShader.CoreNow(tr.To, 2.5f, 1.4f, 12f));
                    }
                    else if (tr.GroundHit)
                    {
                        string gd = GroundDust.At(context, tr.To);
                        Layer("kenshi_sparks", tr.To, 0.22f, 0.7f);
                        Layer(gd, tr.To, 0.45f, 0.65f, true);
                    }
                }
                if (age > flight + 0.055f) { _carbineTracers.RemoveAt(i); continue; }
                if (dist > 2f && _tracers.Count < BlastShader.TracerSlots)
                {
                    var dir = seg / dist;
                    float headDist = MathF.Min(dist, age * tr.Speed);
                    float tailDist = MathF.Max(0f, headDist - MathF.Min(dist, 36f));
                    if (headDist - tailDist > 1.2f)
                    {
                        float fade = age <= flight ? 1f : Math.Clamp(1f - (age - flight) / 0.055f, 0f, 1f);
                        _tracers.Add(new BlastShader.TracerNow(tr.From + dir * tailDist, tr.From + dir * headDist, 0.55f, 2.3f * fade, 0.95f, 0f, age * 4f));
                    }
                }
            }
            // "The Eye" — Helldivers-style Stratagem Beacons, Orbital Venge Laser, and Descending Orbital Reentry Streaks!
            var eye = view.Eye;
            float eyePhase = (float)(_simNow % 1000.0);
            var eyeRings = new List<ModMesh>();
            foreach (var b in eye.Beacons)
            {
                if (_behemothCores.Count < BlastShader.CoreSlots)
                    _behemothCores.Add(new BlastShader.CoreNow(b.Pos, b.InFlight ? 3.2f : 4.5f, b.InFlight ? 1.8f : 2.4f, 22f));
                if (b.InFlight)
                {
                    context.KeepEffect("kenshi_sparks", EffectAnchor.Tracked($"eye.bcn{b.Id}", b.Pos).Sized(0.45f), 0.18f);
                }
                else
                {
                    // Towering vertical crimson/gold Stratagem Lock-On Sky Column shooting straight up into the clouds!
                    if (_behemothBeams.Count < BlastShader.BeamSlots)
                        _behemothBeams.Add(new BlastShader.BeamNow(b.Ground + new Vector3(0f, 2f, 0f), b.Ground + new Vector3(0f, 2600f, 0f), 4.2f, 1.85f, eyePhase, 3f));
                    float pr = OrbitalEye.PreviewRadius(b.Kind);
                    eyeRings.Add(new ModMesh(AimRingFar, Matrix4x4.CreateScale(pr, 1f, pr) * Matrix4x4.CreateTranslation(b.Ground + new Vector3(0f, 2.5f, 0f))));
                    eyeRings.Add(new ModMesh(AimRing, Matrix4x4.CreateScale(12f, 1f, 12f) * Matrix4x4.CreateTranslation(b.Ground + new Vector3(0f, 3f, 0f))));
                }
            }
            foreach (var s in eye.Strikes)
            {
                if (s.Kind == EyeKind.Laser && s.Power > 0.01f && _behemothBeams.Count < BlastShader.BeamSlots)
                {
                    // Blinding Solar-Gold Orbital Venge Laser descending from orbit!
                    _behemothBeams.Add(new BlastShader.BeamNow(s.SkyOrigin, s.Ground, s.Radius, 2.55f * s.Power, eyePhase * 1.15f, 2f));
                    context.KeepEffect("kenshi_sparks", EffectAnchor.Tracked($"eye.lspk{s.Id}", s.Ground).Sized(1.6f), 0.35f);
                    context.KeepEffect("kenshi_smoke1", EffectAnchor.Tracked($"eye.lsmk{s.Id}", s.Ground).Sized(1.9f), 0.45f);
                    context.KeepEffect("kenshi_fire1_small", EffectAnchor.Tracked($"eye.lfir{s.Id}", s.Ground).Sized(1.4f), 0.40f);
                }
            }
            foreach (var k in eye.Streaks)
            {
                if (_behemothBeams.Count < BlastShader.BeamSlots)
                    _behemothBeams.Add(new BlastShader.BeamNow(k.From, k.To, k.Radius, k.Intensity, eyePhase * 1.6f, 2f));
            }
            // Colossal Second Empire Orbital Satellite ("The Eye") hovering high in the sky over active strikes/beacons!
            Vector3? eyeSkyAnchor = null;
            if (eye.Strikes.Length > 0) eyeSkyAnchor = eye.Strikes[0].Ground;
            else if (eye.Beacons.Length > 0) eyeSkyAnchor = eye.Beacons[0].Ground;
            else if (eye.Streaks.Length > 0) eyeSkyAnchor = eye.Streaks[0].To;
            if (eyeSkyAnchor is { } anchor && AirMath.Ok(anchor))
            {
                var satPos = new Vector3(anchor.X, anchor.Y + 2400f, anchor.Z);
                var satRot = Quaternion.CreateFromAxisAngle(Vector3.UnitY, eyePhase * 0.14f);
                // Uses Kenshi's native Eye satellite mesh ("JunkSat01.mesh") loaded directly from base game data!
                eyeRings.Add(new ModMesh("JunkSat01.mesh", Matrix4x4.CreateScale(2.0f) * Matrix4x4.CreateFromQuaternion(satRot) * Matrix4x4.CreateTranslation(satPos)));
                if (_behemothCores.Count < BlastShader.CoreSlots)
                    _behemothCores.Add(new BlastShader.CoreNow(satPos + new Vector3(0f, -155f, 0f), 115f, 2.3f, 22f));
            }
            if (eyeRings.Count > 0) context.Meshes.Draw("eyering", eyeRings);

            // Persistent burning fires lit along Stobe's laser & The Eye's Venge orbital beam paths (18 s burn + rising smoke)
            for (int i = _laserFires.Count - 1; i >= 0; i--)
            {
                var lf = _laserFires[i];
                if (_now >= lf.Until) { _laserFires.RemoveAt(i); continue; }
                float rem = (float)Math.Clamp((lf.Until - _now) / 4.0, 0.25, 1.0);
                context.KeepEffect("kenshi_fire1_small", EffectAnchor.Tracked($"lf.f{lf.Id}", lf.At).Sized(1.35f * rem), 0.65f);
                context.KeepEffect("kenshi_smoke1", EffectAnchor.Tracked($"lf.s{lf.Id}", lf.At + new Vector3(0f, 6f, 0f)).Sized(1.1f * rem), 0.85f);
            }

            foreach (var f in _boosterFlames) if (_tracers.Count < BlastShader.TracerSlots) _tracers.Add(f);
            PhosphorStreaks(view, frame.Alpha);   // 0.25.1: before the scene is handed over: its streaks ride in the tracer slots
            BlastShader.Now = new BlastShader.Scene(blasts, jolt, _behemothCores.Count > 0 ? [.. _behemothCores] : null, _ascentBlur, _behemothBeams.Count > 0 ? [.. _behemothBeams] : null, _missileWakes.Count > 0 ? [.. _missileWakes] : null, _tracers.Count > 0 ? [.. _tracers] : null);
            // 0.15.1: the rendered smoke burst and fireball (FlipbookShader)
            var st = AirSettings.Now;
            float after = st.Aftermath ? (float)Math.Clamp(double.IsFinite(st.AftermathStrength) ? st.AftermathStrength : 1, 0, 1.5) : 0f;
            double sim = SimSeconds(view.Tick, frame.Alpha);
            float clock = (float)(sim % 100000.0);
            CraterShader.Clock = clock;
            CraterShader.Now = st.Craters ? _collapse.MergeCraters(view.Craters, _now) : [];
            Runways.Frame();
            if (st.Craters) _carver.Sync(context, view.Craters, view.BuildProtectors);
            _collapse.Draw(context, _now, (at, rad, str, down) => _ragdoll.EmitCollapseImpulse(view.Tick, _snapshot, at, rad, str, down, _now));
            MushroomShader.Clock = clock;
            MushroomShader.Now = st.VolumetricMushroom
                ? [.. _flips.Clouds(sim).Take(MushroomShader.Slots).Select(c => new MushroomShader.CloudLook(c.At, c.Age))]
                : [];
            FlipbookShader.Now = st.Flipbooks ? _flips.Step(sim, _ear, FlipbookShader.Slots, st.FullStem, st.AftermathFires ? after : 0f, !st.VolumetricMushroom) : [];
            // 0.17.13: the aftermath's haze, dark sky and ash (the pass draws them; the fires are sprites above)
            FlipbookShader.Clock = clock;
            FlipbookShader.Haze = st.Flipbooks ? [.. (after > 0f ? Hazes(_flips.Aftermaths(sim), after, st) : []), .. GasLooks(view)] : [];
            if (st.Flipbooks && after > 0f && FlipbookShader.Haze.Length < FlipbookShader.Hazes && Wisps(view) is { } wisps) FlipbookShader.Haze = [.. FlipbookShader.Haze, wisps];   // 0.33.0
            if (st.Flipbooks && FlipbookShader.Haze.Length < FlipbookShader.Hazes)
            {
                var wash = PlaneWashHazes(view, frame.PreviousSnapshot?.Extra<AirView>(), frame.Alpha, FlipbookShader.Hazes - FlipbookShader.Haze.Length);
                if (wash.Length > 0) FlipbookShader.Haze = [.. FlipbookShader.Haze, .. wash];
            }
            GasEffects(view);
            SmokeEffects(view);
            PhosphorEffects(view, frame.Alpha, st.Flipbooks);
            DrawRaillines(view);
            DrawFractureBastions(view);
            DrawShoulderRpg();
            Expire();
            if (!_said && view.Dots.Length > 0)
            {
                _said = true;
                Log.Line($"frame: drawing from the snapshot (missile mesh {MissileMesh}, explosion effect {(context.HasEffect("kenshi_explosion1") ? "found" : "MISSING")})");
            }
        }
        catch (Exception e)
        {
            Log.Exception("frame", e);
        }
    }

    readonly HashSet<int> _shellTrails = [];

    /// <summary>0.14.3: the rounds' models (tools/art/build_shells.py), by Dot.Round.</summary>
    public const string FieldShellMesh = "pza_shell_field.mesh", HowShellMesh = "pza_shell_how.mesh", StoneMesh = "pza_stone.mesh";

    /// <summary>
    /// 0.14.3 (user 2026-12-12: "in slow mo some of the tracers (ie. Howitzer's) looks like a square and is very boring - do we not have a shell
    /// asset for that?"): a shell or stone in flight is its model, placed between the last two published ticks like the rocket, pointing along its
    /// flight; the stone tumbles end over end.
    /// </summary>
    void Round(Dot d, AirView? before, float alpha, float phase)
    {
        if (!AirMath.Ok(d.Position) || !AirMath.Ok(d.Velocity) || d.Velocity.LengthSquared() < 1f) return;
        var at = d.Position;
        if (before is not null && Array.Find(before.Dots, b => b.Id == d.Id) is { Id: > 0 } b) at = Vector3.Lerp(b.Position, d.Position, Math.Clamp(alpha, 0f, 1f));
        string mesh = d.Round switch { 1 => FieldShellMesh, 2 or 6 => HowShellMesh, _ => StoneMesh };
        float rScale = d.Round == 4 ? BallisticScale * (d.Small ? 0.5f : 1f) : d.Round == 5 ? (ChristmasMode ? 3.2f : 2.5f) : d.Round == 6 ? 2f : 1f;   // the bomb: the howitzer's shell twice as big, 1.5 m
        // Rifled barrel spin around +Z flight axis (Christmas mode's sleigh flies upright: MissileAt)
        float spinRate = d.Round is 4 or 5 ? 16f : d.Round is 1 or 2 ? 28f : 0f;
        float roll = spinRate > 0f ? (float)((_simNow * spinRate + d.Id * 1.13) % MathF.Tau) : 0f;
        var pose = Along(at, d.Velocity, rScale, roll);
        if (d.Round is 4 or 5) NoseLight(at, d.Velocity, rScale);
        float spd = d.Velocity.Length();
        var fwd = d.Velocity / spd;
        if (d.Round is 4 or 5)
        {
            // 0.17.0: the ballistic missile (10x silo ICBM, 2.5x Behemoth palm missile): smooth HDR exhaust plume, flame, thick smoke, helical fin-tip vortex, and Mach shock-cone wake!
            var tail = at - fwd * ((ChristmasMode ? Sleigh.Tail : RocketTail) * rScale);
            float fxScale = d.Round != 4 ? 0.45f : d.Small ? 0.6f : 1f;
            context.KeepEffect("kenshi_fire1_small", EffectAnchor.Tracked($"air.bf{d.Id}", tail).Sized(4f * fxScale), 0.4f);
            context.KeepEffect("bigblacksmoke", EffectAnchor.Tracked($"air.bs{d.Id}", tail).Sized(2f * fxScale), 0.6f);
            // Helical corkscrew slipstream spiraling off the spinning tail fins
            var sideA = MathF.Abs(fwd.Y) < 0.9f ? Vector3.Normalize(Vector3.Cross(fwd, Vector3.UnitY)) : Vector3.UnitX;
            var sideB = Vector3.Cross(fwd, sideA);
            var finTip = tail + (sideA * MathF.Cos(roll) + sideB * MathF.Sin(roll)) * (4.2f * rScale);
            context.KeepEffect("kenshi_smoke3_small", EffectAnchor.Tracked($"air.bv{d.Id}", finTip).Sized(0.75f * fxScale), 0.45f);
            // Smooth 60-144 FPS tapered HDR rocket exhaust plume trailing cleanly out of the nozzle (zero laggy squares!)
            if (_tracers.Count < BlastShader.TracerSlots)
            {
                float plumeLen = d.Round == 4 ? Math.Clamp(spd * 0.055f, 75f, 140f) * (d.Small ? 0.6f : 1f) : Math.Clamp(spd * 0.042f, 24f, 48f);
                float plumeRad = d.Round == 4 ? (d.Small ? 3.8f : 7.2f) : 2.5f;
                float plumeInt = d.Round == 4 ? 2.35f : 2.15f;
                _tracers.Add(new BlastShader.TracerNow(tail - fwd * plumeLen, tail, plumeRad, plumeInt, d.Round == 4 ? 0.0f : 0.06f, 1f, phase + d.Id * 0.71f));
            }
            // Supersonic Mach shock-cone air refraction + Prandtl-Glauert vapor shroud for cutting-through-air parallax!
            if (_missileWakes.Count < BlastShader.WakeSlots && d.Velocity.LengthSquared() > 4000f)
                _missileWakes.Add(new BlastShader.WakeNow(at + fwd * (6f * rScale), fwd, 11f * rScale, 36f * rScale, 1f));
        }
        else if (d.Round is 1 or 2 && _tracers.Count < BlastShader.TracerSlots)
        {
            // Smooth tapered HDR ballistic teardrop tracer behind field artillery (1) and howitzer (2) shells
            var basePt = at - fwd * 3.5f;
            float len = d.Round == 1 ? Math.Clamp(spd * 0.032f, 22f, 46f) : Math.Clamp(spd * 0.026f, 16f, 32f);
            float rad = d.Round == 1 ? 1.15f : 1.25f;
            float intensity = d.Round == 1 ? 2.05f : 1.65f;
            float hue = d.Round == 1 ? 0.42f : 0.28f;
            _tracers.Add(new BlastShader.TracerNow(basePt - fwd * len, basePt, rad, intensity, hue, 0f, phase));
        }
        if (d.Round == 3) pose = Matrix4x4.CreateRotationX((float)(_simNow * 7.0 + d.Id * 0.7) % MathF.Tau) * pose;
        context.Meshes.Draw($"r{d.Id}", [d.Round is 4 or 5 ? MissileAt(at, d.Velocity, rScale, roll) : new ModMesh(mesh, pose)]);
        Counters.Add("draw.round");
    }

    void Missiles(AirView view, AirView? before, float alpha)
    {
        _missileWakes.Clear();
        _tracers.Clear();
        float tPhase = (float)(SimSeconds(view.Tick, alpha) % 1000.0);
        var live = new HashSet<int>();
        var shells = new HashSet<int>();
        foreach (var d in view.Dots)
        {
            if (d.Round > 0) Round(d, before, alpha, tPhase);
            if (!AirMath.Ok(d.Position) || !AirMath.Ok(d.Velocity)) continue;
            var at = d.Position;
            if (before is not null && Array.Find(before.Dots, b => b.Id == d.Id) is { Id: > 0 } bPrev)
                at = Vector3.Lerp(bPrev.Position, d.Position, Math.Clamp(alpha, 0f, 1f));
            float spd = d.Velocity.Length();
            if (d.Kind == 2 && spd > 1f)
            {
                // 0.8.2: a howitzer shell or a stone trails smoke, anchored smoothly at frame-interpolated position
                shells.Add(d.Id);
                var sa = EffectAnchor.Tracked($"air.s{d.Id}", at - (d.Velocity / spd) * 8f);
                if (context.KeepEffect("kenshi_smoke3_small", sa, 0.5f)) _shellTrails.Add(d.Id);
                continue;
            }
            if (d.Kind == 0 && d.Round == 0 && spd > 1f)
            {
                // Smooth tapered HDR AA flak teardrop tracer (overflow routes to Meitou 0.33.0 native AddTracer!)
                var ffwd = d.Velocity / spd;
                float flen = Math.Clamp(spd * 0.036f, 24f, 54f);
                if (_tracers.Count < BlastShader.TracerSlots)
                    _tracers.Add(new BlastShader.TracerNow(at - ffwd * flen, at, 1.10f, 2.25f, 0.65f, 0f, tPhase));
                else
                    context.AddTracer(at, at - ffwd * flen, 0.85f, new Vector4(1.0f, 0.82f, 0.42f, 0.92f));
                continue;
            }
            if (d.Kind != 1) continue;
            live.Add(d.Id);
            float rRoll = (float)((_simNow * 22.0 + d.Id * 1.37) % MathF.Tau);
            float mScale = ChristmasMode ? 1.85f : 1f;
            context.Meshes.Draw($"m{d.Id}", [MissileAt(at, d.Velocity, mScale, rRoll)]);
            NoseLight(at, d.Velocity, mScale);
            var rfwd = spd > 1e-3f ? d.Velocity / spd : Vector3.UnitZ;
            var rtail = at - rfwd * (ChristmasMode ? Sleigh.Tail * mScale : RocketTail);   // the flame starts behind the sleigh, not inside it
            if (spd > 1f)
            {
                float rlen = Math.Clamp(spd * 0.042f, 20f, 40f);
                if (_tracers.Count < BlastShader.TracerSlots)
                    _tracers.Add(new BlastShader.TracerNow(rtail - rfwd * rlen, rtail, 1.65f, 2.0f, 0.10f, 1f, tPhase + d.Id * 0.53f));
                else
                    context.AddTracer(rtail, rtail - rfwd * rlen, 1.25f, new Vector4(1.0f, 0.55f, 0.18f, 0.95f));
            }
            if (_missileWakes.Count < BlastShader.WakeSlots && d.Velocity.LengthSquared() > 2500f)
                _missileWakes.Add(new BlastShader.WakeNow(at + rfwd * 6f, rfwd, 9f, 28f, 0.85f));
            var anchor = EffectAnchor.Tracked($"air.m{d.Id}", rtail);
            context.KeepEffect("kenshi_smoke3_small", anchor, 0.5f);
            _trails.Add(d.Id);
            if (!_motors.TryGetValue(d.Id, out var motor))
            {
                if (Voices() < MaxVoices && context.Streams.Play(new Synth(SynthKind.Motor, (uint)d.Id * 2654435761u), Synth.Rate, at, -2f, 900f) is { } s)
                {
                    _motors[d.Id] = s;
                    Counters.Add("sound.motor");
                }
                else Counters.Add("sound.none");   // no stream (no audio device, e.g. headless; or the voices are full)
            }
            else context.Streams.Move(motor, at);
        }
        foreach (var id in _motors.Keys.Where(k => !live.Contains(k)).ToList())
        {
            context.Streams.Stop(_motors[id], 0.3f);
            _motors.Remove(id);
        }
        foreach (var id in _shellTrails.Where(k => !shells.Contains(k)).ToList())
        {
            context.StopEffect("kenshi_smoke3_small", EffectAnchor.Tracked($"air.s{id}", Vector3.Zero));
            _shellTrails.Remove(id);
        }
        foreach (var id in _trails.Where(k => !live.Contains(k)).ToList())
        {
            context.StopEffect("kenshi_smoke3_small", EffectAnchor.Tracked($"air.m{id}", Vector3.Zero));
            _trails.Remove(id);
        }
        if (live.Count > 0) Counters.Add("draw.missile_frames");
    }

    /// <summary>The most damaged town buildings that smoke at once (the nearest to the camera), and how far away one still does (u).</summary>
    const int MaxHurtShown = 12;
    const float HurtSight = 6000f;

    /// <summary>
    /// 0.14.1 (user 2026-12-12: the gate at 44% looked untouched, "seemingly doing nothing"): a town building the guns hurt smokes by how bad it is,
    /// kept every frame from the published condition (so a load shows it again and a repair puts it out): under 75% a thin grey smoke, under 50%
    /// a dark column too, under 25% fire as well. Each effect sits on a tracked anchor named by the building's key, renewed while it applies.
    /// </summary>
    void DrawHurt(AirView view)
    {
        if (view.TownHurt.Length == 0) return;
        int shown = 0;
        foreach (var (key, at, c) in view.TownHurt.OrderBy(s => Vector3.DistanceSquared(s.At, _ear)))
        {
            if (shown >= MaxHurtShown || Vector3.Distance(at, _ear) > HurtSight) break;
            if (!AirMath.Ok(at) || !(c < 0.75f)) continue;
            shown++;
            var top = at + new Vector3(0, TownRuins.HurtHeight, 0);
            context.KeepEffect("kenshi_smoke1", EffectAnchor.Tracked($"air.hurt.{key}.a", top).Sized(1.4f), 0.5f);
            if (c < 0.5f) context.KeepEffect("bigblacksmoke", EffectAnchor.Tracked($"air.hurt.{key}.b", top + new Vector3(0, 10f, 0)).Sized(0.9f), 0.5f);
            if (c < 0.25f) context.KeepEffect("kenshi_fire1_small", EffectAnchor.Tracked($"air.hurt.{key}.c", top - new Vector3(0, 10f, 0)).Sized(1.2f), 0.5f);
        }
        if (shown > 0) Counters.Add("draw.town_hurt");
    }

    /// <summary>One layer of a blast: the named system at <paramref name="at"/>, <paramref name="size"/> times its own size (full-res via Meitou 0.33.0 AtFullResolution when SharpBlasts is on).</summary>
    bool Layer(string name, Vector3 at, float seconds, float size, bool lit = false)
    {
        var anchor = EffectAnchor.At(at).Sized(size);
        if (lit) anchor = anchor.Lit();
        if (AirSettings.Now.SharpBlasts) anchor = anchor.AtFullResolution();
        return context.PlayEffect(name, anchor, seconds);
    }

    /// <summary>
    /// 0.8.2 (user 2026-12-09: the howitzer's shot "looks lame coming out"; "really good particle effects"): every blast is several of the game's
    /// own particle systems layered (flash, fire, a smoke column that lingers, sparks, a kicked-up dust ring), sized by the weapon.
    /// </summary>
    bool Burst(Fx fx, AirView view)
    {
        var at = fx.At;
        string dust = GroundDust.At(context, at);
        switch (fx.Kind)
        {
            case 0:   // flak burst
                return Layer("kenshi_explosion1", at, 0.4f, 0.8f) | Layer("kenshi_smoke_with_sparks", at, 1.0f, 0.7f) | Layer("kenshi_smoke1", at, 1.4f, 0.8f);
            case 1:   // warhead, rocket
                return Layer("kenshi_explosion1", at, 0.8f, 1.5f) | Layer("kenshi_fire1_small", at, 0.7f, 1.3f) | Layer("bigblacksmoke", at, 3.0f, 1.0f)
                     | Layer("kenshi_smoke_with_sparks", at, 1.2f, 1.2f) | Layer(dust, at, 1.0f, 3.5f, true);
            case 2:   // a stone landing
                return Layer(dust, at, 1.0f, 4.5f, true) | Layer("DustKick_Wisps", at, 1.5f, 3.0f, true) | Layer("kenshi_smoke1", at, 1.0f, 0.6f);
            case 7:   // field gun muzzle
                return Layer("kenshi_explosion1", at, 0.3f, 0.7f) | Layer("kenshi_fire1_small", at, 0.3f, 0.8f) | Layer("kenshi_smoke_with_sparks", at, 0.8f, 1.1f)
                     | Layer("kenshi_smoke1", at, 1.8f, 1.2f) | Layer(dust, at, 0.8f, 3.0f, true);
            case 8:   // howitzer muzzle
                return Layer("kenshi_explosion1", at, 0.4f, 1.1f) | Layer("kenshi_fire1_small", at, 0.4f, 1.5f) | Layer("kenshi_smoke_with_sparks", at, 1.0f, 1.6f)
                     | Layer("bigblacksmoke", at, 2.5f, 1.0f) | Layer(dust, at, 1.0f, 5.5f, true) | Layer("DustKick_Wisps", at, 1.5f, 3.5f, true);
            case 6:   // a big shell, a classic IED or mine: the show at half size
                return _show.Big(at, fx.Seq, _simNow, 0.5f, Rendered);
            case 26:  // 0.20.0: Stobe's ground slam: a wall of the ground's dust rolls out, no fire
                return _show.Slam(at, fx.Seq, _simNow, SlamScale(view, at));
            case 30 or 31 or 32:  // 0.22.0: Stobe sets a foot down (its sound is the footstep blast's)
                return _show.Step(at, _simNow, fx.Kind == 30 ? BehemothRig.ScaleIronGiant : fx.Kind == 31 ? BehemothRig.ScaleTitan : BehemothRig.ScaleCanon);
            case 27:  // 0.21.0: Stobe's lightning palm lands: sparks and dust, no fire (its light is PalmLight's)
            {
                float size = MathF.Min(MathF.Sqrt(Math.Clamp(SlamScale(view, at) / BehemothRig.ScaleIronGiant, 0.3f, 4.5f)), 1.8f);
                return Layer("kenshi_sparks", at, 0.6f, 2.4f * size) | Layer("kenshi_smoke_with_sparks", at, 0.8f, 1.3f * size) | Layer(dust, at, 0.9f, 3.2f * size, true)
                     | Layer("DustKick_Wisps", at, 1.4f, 2.4f * size, true);
            }
            case 28:  // a hand sign locks: a spark between his hands
                return Layer("kenshi_sparks", at, 0.15f, 0.5f);
            case 29:  // the lightning's chirp: heard only
                return true;
            case 9:   // a big IED or mine (0.9.3: the staged show in the style the user asked for, BlastShow)
                return _show.Big(at, fx.Seq, _simNow, 1f, Rendered);
            case AirBombs.Fx:   // an aircraft's bomb: the big show, larger, its dust column with it (Flipbook.Column)
                return _show.Big(at, fx.Seq, _simNow, 1.3f, Rendered);
            case 16:  // 0.17.32: with volumetric/HD blasts on, skip the 3 giant legacy full-res particle emitters that caused impact-frame overdraw
                return Rendered || AirSettings.Now.VolumetricMushroom
                    ? _show.Big(at, fx.Seq, _simNow, 1.25f, true)
                    : _show.Big(at, fx.Seq, _simNow, 2f, false) | Layer("kenshi_explosion1", at + new Vector3(0, 60f, 0), 0.6f, 4f)
                        | Layer("bigblacksmoke", at + new Vector3(0, 120f, 0), 8f, 4f) | Layer("bigblacksmoke", at + new Vector3(0, 400f, 0), 10f, 3f);
            case 17:  // 0.17.0: a missile leaves its silo: fire out of the shaft, a cloud of dust and smoke rolling out over the collar
                return Layer("kenshi_fire1_small", at, 1.5f, 3f) | Layer("bigblacksmoke", at, 4f, 2.5f) | Layer(dust, at, 3f, 9f, true)
                     | Layer("DustKick_Wisps", at, 3f, 5f, true);
            case 10:  // 0.10.0: a building creaks before it falls: dust trickling off it (kept crisp near native sprite scale)
                return Layer(dust, at, 1.5f, 1.8f, true) | Layer("DustKick_Wisps", at + new Vector3(0, 30f, 0), 2f, 1.8f, true);
            case 11:  // a building falls: crisp HD flipbook dust dome hides the swap to the ruin
                return _show.Collapse(at, fx.Seq, _simNow, Rendered);
            case 21:  // 0.17.38: a carbine head burst or a limb shot off (AirSystem.CarbineGore): a red spray
                return context.PlayEffect("kenshi_smoke1", EffectAnchor.At(at).Sized(0.45f), 0.6f, new Vector3(0.55f, 0.02f, 0.02f))
                    | context.PlayEffect("kenshi_smoke3_small", EffectAnchor.At(at).Sized(0.35f), 0.9f, new Vector3(0.4f, 0.01f, 0.01f));
            case 12:  // 0.14.0: the Scrap Carbine's muzzle (Carbines): a short flash and a puff
                return Layer("kenshi_sparks", at, 0.15f, 0.35f) | Layer("kenshi_smoke1", at, 0.25f, 0.8f);
            // 0.14.1 (user 2026-12-12: "the explosions look huge and the particle effect looks super pixellated"): a shell was the big IED show at half
            // size (kind 6), its sprites blown up past their texture's sharpness. A shell's own blast now: each system near its own size (about 1),
            // where the game's textures stay crisp, short, and sized by the shell (field 6 m, howitzer 9 m of damage, BlastRadius unchanged)
            case 13:  // a field shell
                return Layer("kenshi_explosion1", at, 0.35f, 0.9f) | Layer("kenshi_fire1_small", at, 0.3f, 0.7f) | Layer("kenshi_smoke_with_sparks", at, 0.9f, 0.9f)
                     | Layer("kenshi_smoke1", at, 2.2f, 1.1f) | Layer(dust, at, 1.0f, 1.8f, true);
            case 14:  // a howitzer shell
                return Layer("kenshi_explosion1", at, 0.45f, 1.2f) | Layer("kenshi_fire1_small", at, 0.4f, 1.0f) | Layer("kenshi_smoke_with_sparks", at, 1.1f, 1.2f)
                     | Layer("bigblacksmoke", at, 3.0f, 0.8f) | Layer(dust, at, 1.2f, 2.6f, true);
            case 15:  // 0.14.1: a town building hit (TownRuins): dust and grit off its face
                return Layer(dust, at, 1.0f, 1.6f, true) | Layer("DustKick_Wisps", at, 1.4f, 1.4f, true) | Layer("kenshi_sparks", at, 0.3f, 0.6f);
            case 19:  // Behemoth custom audio cue (sounds/behemoth_wow.wav): audio only, no explosion particles
                return true;
            case 20:  // Laser scorch / plasma burn (Stobe & The Eye): sparks + smoke + lights a persistent 18 s ground fire along the path!
                if (!_laserFires.Any(f => Vector3.DistanceSquared(f.At, at) < 16f * 16f))
                {
                    if (_laserFires.Count >= 48) _laserFires.RemoveAt(0);
                    _laserFires.Add((_nextLaserFireId++, at, _now + 18.0));
                }
                return Layer("kenshi_sparks", at, 0.35f, 1.1f) | Layer("kenshi_smoke_with_sparks", at, 0.7f, 0.9f) | Layer("kenshi_fire1_small", at, 0.8f, 1.2f);
            case 22:  // The Eye orbital ignition / atmospheric entry flash
                return Layer("kenshi_explosion1", at, 0.5f, 1.4f) | Layer("kenshi_sparks", at, 0.5f, 1.6f) | Layer(dust, at, 1.0f, 3.2f, true);
            case 23:  // Metallic armor impact sparks (Behemoth hit): sparks only, no carbine gunshot
                return Layer("kenshi_sparks", at, 0.25f, 0.9f);
            case 24:  // Stratagem Beacon lock-on ping flash
                return Layer("kenshi_sparks", at, 0.18f, 0.45f);
            case 25:  // Anime plasma beam charge-up spark burst
                return Layer("kenshi_sparks", at, 0.4f, 1.2f);
            default:  // rocket launch, flak muzzle
                return Layer("kenshi_sparks", at, 0.3f, 1.0f) | (fx.Kind == 3 && Layer("kenshi_smoke1", at, 1.2f, 1.0f));
        }
    }

    double _lastLaserSound = double.NegativeInfinity;
    double _sizeAsked = double.NegativeInfinity, _flakAsked = double.NegativeInfinity, _fallsAsked = double.NegativeInfinity, _townAsked = double.NegativeInfinity, _deadManAsked = double.NegativeInfinity;
    double _vestBlink = double.NegativeInfinity, _ruinsAsked = double.NegativeInfinity;
    /// <summary>0.17.11: the player's people's vests as last seen (id -> where); one gone with an IED blast beside it went off (ShellCam.HoldBlast).</summary>
    readonly Dictionary<int, Vector3> _vests = [];

    void VestWatch(AirView view)
    {
        foreach (var (id, at) in _vests.ToArray())
        {
            bool still = false;
            foreach (var c in view.Charges) if (c.Id == id) { still = true; break; }
            if (still) continue;
            _vests.Remove(id);
            foreach (var f in view.Fx)
                if (f.Kind is 6 or 9 && Vector3.DistanceSquared(f.At, at) < 150f * 150f) { _shellCam.HoldBlast(f.At, _ear, _now); break; }
        }
        foreach (var c in view.Charges)
            if (c.Vest && c.Kind == Trigger.Command && !c.Wearer.IsNone) _vests[c.Id] = c.At;
    }
    /// <summary>0.17.3: the rendered smoke and fireball draw the core of a big blast (FlipbookShader), so the show leaves out the stretched sprites.</summary>
    static bool Rendered => AirSettings.Now.Flipbooks && FlipbookShader.Ready && FlipbookShader.HdReady;   // the high-resolution burst draws the core

    /// <summary>
    /// Meitou 0.33.0 (#2700) AddBuildingEventFeed handler: triggers Foundry's staged masonry collapse, scorch decals,
    /// and ActiveRagdoll impulse whenever ANY building transitions to Destroyed (including vanilla siege/wall-bashing),
    /// deduplicated in BuildingCollapse so Foundry's own fx 11 collapses never double-fire.
    /// </summary>
    internal void OnBuildingEvents(IReadOnlyList<BuildingLifecycleEvent> events)
    {
        for (int i = 0; i < events.Count; i++)
        {
            var ev = events[i];
            if (ev.Kind != BuildingLifecycleEventKind.Destroyed || !AirMath.Ok(ev.Position)) continue;
            long seq = (long)ev.Id.GetHashCode(StringComparison.Ordinal) ^ _lastFx;
            if (_collapse.OnCollapse(ev.Position, seq, _now, context))
            {
                _ragdoll.EmitCollapseImpulse(_snapshot?.Tick ?? 0L, _snapshot, ev.Position, 180f, 0.80f, true, _now);
                Counters.Add("collapse.feed_destroyed");
            }
        }
    }

    /// <summary>Display-only hook for VehicleFrameworkMod.AddBlastEffect (PR #7): draws Foundry shockwaves, HD flipbooks and BlastShow
    /// for vehicle primary/secondary blasts and shell bursts, returning true to replace the stock particles while keeping sound and debris.</summary>
    internal bool OnVehicleBlast(Vector3 at, float size, int seed, bool first, bool underwater)
    {
        if (underwater || !(size > 0f) || !AirMath.Ok(at)) return false;
        byte kind = size >= 2.2f ? (byte)9 : size >= 1.2f ? (byte)14 : (byte)13;
        _blasts.Add(kind, at, _simNow);
        _flips.Add(kind, at, _simNow);
        // Meitou 0.33.0 AtFullResolution handles crisp blast plumes directly on EffectAnchor (no ParticleRenderer Harmony patch needed).
        _show.Big(at, seed, _simNow, Math.Clamp(size * (first ? 0.55f : 0.38f), 0.35f, 1.3f), Rendered);
        Counters.Add("vehicles.blast_fx");
        return true;
    }

    /// <summary>0.16.0: an armed IED vest blinks red on its wearer's body slot (Meitou's glow), once a second; one about to go, fast and bright.</summary>
    void VestLights(AirView view)
    {
        bool any = false;
        foreach (var c in view.Charges) if (c.Vest) { any = true; break; }
        if (!any || _now - _vestBlink < 0.25) return;
        _vestBlink = _now;
        bool on = ((long)(_now * 4)) % 4 == 0;
        foreach (var c in view.Charges)
        {
            if (!c.Vest || c.Wearer.IsNone) continue;
            if (c.Due || on)
                context.Glow(GlowTarget.Worn(c.Wearer, global::Meitou.Data.Characters.AttachSlot.Body), c.Due ? new Vector3(4f, 0.4f, 0.1f) : new Vector3(2.5f, 0.15f, 0.08f), 0.2f, c.Due ? 2f : 0.8f);
        }
    }
    readonly RagdollLink _ragdoll = new();
    readonly TarpLink _tarps = new();   // 0.28.0
    BlastShow? _showMade;
    BlastShow _show => _showMade ??= new BlastShow(context);
    double _simNow;

    /// <summary>The scale of the Behemoth whose slam struck at <paramref name="at"/>.</summary>
    static float SlamScale(AirView view, Vector3 at)
    {
        float scale = BehemothRig.ScaleIronGiant, best = float.MaxValue;
        foreach (var b in view.Behemoths)
            if (global::PZA.AirCombat.Meitou.Behemoths.FullClip(b.ActionKind) && Vector3.DistanceSquared(b.Pos, at) is var d && d < best) { best = d; scale = b.Scale; }
        return scale;
    }

    void Bursts(AirView view)
    {
        // 0.7.1: a load restarts the numbers: without this nothing was drawn or heard until they passed the old game's last
        if (view.Fx.Length > 0 && view.Fx[^1].Seq < _lastFx) { _lastFx = -1; _blasts.Clear(); _flips.Clear(); _collapse.Clear(); }
        foreach (var raw in view.Fx)
        {
            if (raw.Seq <= _lastFx) continue;
            var fx = raw with { At = AtMuzzle(raw) };
            _lastFx = fx.Seq;
            _blasts.Add(fx.Kind, fx.At, SimSeconds(view.Tick, 0f));
            _tarps.Blast(fx.Kind, fx.At);
            _flips.Add(fx.Kind, fx.At, SimSeconds(view.Tick, 0f));
            if (fx.Kind == 16)
            {
                // 0.17.3: how far the eye is from the missile's cloud, and whether it stands inside the scene's far plane or past it (drawn on the sky)
                float eye = Vector3.Distance(_ear, fx.At), farPlane = FlipbookShader.LastFar;
                Log.Line($"mushroom cloud: the eye is {eye / 10:0} m off, drawn {(float.IsFinite(farPlane) && eye > farPlane ? "far (past the far plane, on the sky)" : "near")}"
                         + (float.IsFinite(farPlane) ? $", far plane {farPlane / 10:0} m" : ""));
                Counters.Add(float.IsFinite(farPlane) && eye > farPlane ? "draw.cloud_far" : "draw.cloud_near");
            }
            if (fx.Kind is 1 or 6 or 9 or 13 or 14 or 16 or 18 or AirBombs.Fx)
            {
                _collapse.RecordBlast(fx.At, _now);
                // Stamp native Meitou 0.33.0 terrain scorch decal on ground-level heavy blasts
                float decalSz = fx.Kind == 16 ? 160f : fx.Kind == AirBombs.Fx ? 105f : fx.Kind is 9 or 14 or 18 ? 72f : 42f;
                context.AddTerrainDecal(global::Meitou.Data.World.TerrainDecalType.Pool, fx.At, Vector2.UnitY, decalSz, 0xC8141210u, 220f);
            }
            if (fx.Kind == 27)
            {
                // a scorch under the palm when it lands near the ground
                float size = 90f * SlamScale(view, fx.At) + 20f;
                foreach (var b in view.Behemoths)
                    if (b.ActionKind == global::PZA.AirCombat.Meitou.Behemoths.Palm && b.PalmLow && Vector3.Distance(b.Pos, fx.At) < 900f * b.Scale)
                    {
                        context.AddTerrainDecal(global::Meitou.Data.World.TerrainDecalType.Pool, fx.At with { Y = b.Pos.Y }, Vector2.UnitY, size, 0xB4141216u, 160f);
                        break;
                    }
            }
            if (fx.Kind == 26)
            {
                // the split ground: a dark mark at the blade and streaks out of it
                float size = 230f * SlamScale(view, fx.At);
                context.AddTerrainDecal(global::Meitou.Data.World.TerrainDecalType.Pool, fx.At, Vector2.UnitY, size, 0xB4181512u, 200f);
                for (int i = 0; i < 5; i++)
                {
                    float a = (i + 0.3f * (fx.Seq % 7)) * MathF.Tau / 5f;
                    var dir = new Vector2(MathF.Cos(a), MathF.Sin(a));
                    context.AddTerrainDecal(global::Meitou.Data.World.TerrainDecalType.Splash, fx.At + new Vector3(dir.X, 0f, dir.Y) * (size * 0.7f), dir, size * 0.6f, 0xA01A1714u, 160f);
                }
            }
            if (fx.Kind == 11)
            {
                if (_collapse.OnCollapse(fx.At, fx.Seq, _now, context))
                    _ragdoll.EmitCollapseImpulse(view.Tick, _snapshot, fx.At, 190f, 0.85f, true, _now);
            }
            if (ChristmasMode && fx.Kind is 0 or 1 or 2 or 6 or 9 or 11 or 13 or 14 or 16 or 18 or AirBombs.Fx)
                SpawnXmasBurst(fx.At, fx.Kind, fx.Seq);
            bool played = Burst(fx, view);
            Counters.Add(played ? "draw.burst" : "draw.burst_missing");
            if (fx.Kind is 10 or 15 or 23 or 30 or 31 or 32) continue;   // 10: building creak (no synth thud); 15: building puff; 23: metallic armor spark
            if (fx.Kind == 20)
            {
                // Continuous sci-fi plasma laser hum (throttled so 0.22 s damage ticks never stack or play gunshots!)
                if (_now - _lastLaserSound >= 1.35 && Voices() < MaxVoices
                    && context.Streams.Play(new Synth(SynthKind.LaserBeam, (uint)fx.Seq * 1640531527u), Synth.Rate, PlaceSound(fx.At, 1f).At, 2f, 2200f) is { } ls)
                {
                    _lastLaserSound = _now;
                    _shots.Add((ls, _now + Synth.Length(SynthKind.LaserBeam)));
                    Counters.Add("sound.laserbeam");
                }
                continue;
            }
            if (fx.Kind == 24)
            {
                if (Voices() < MaxVoices && context.Streams.Play(new Synth(SynthKind.BeaconBeep, (uint)fx.Seq * 2654435761u), Synth.Rate, PlaceSound(fx.At, 1f).At, 3f, 1800f) is { } bs)
                {
                    _shots.Add((bs, _now + Synth.Length(SynthKind.BeaconBeep)));
                    Counters.Add("sound.beaconbeep");
                }
                continue;
            }
            if (fx.Kind is 27 or 28 or 29)
            {
                // 0.21.0: the lightning palm: a zap on each sign, the chirping charge and dash, a crack of it over the blow
                var arc = fx.Kind == 28 ? SynthKind.Zap : SynthKind.Chirp;
                if (Voices() < MaxVoices && context.Streams.Play(new Synth(arc, (uint)fx.Seq * 2654435761u), Synth.Rate, PlaceSound(fx.At, 1f).At, fx.Kind == 28 ? 0f : 4f, 2200f) is { } zs)
                {
                    _shots.Add((zs, _now + Synth.Length(arc)));
                    Counters.Add("sound." + arc.ToString().ToLowerInvariant());
                }
                if (fx.Kind != 27) continue;
            }
            if (fx.Kind == 25)
            {
                if (Voices() < MaxVoices && context.Streams.Play(new Synth(SynthKind.LaserCharge, (uint)fx.Seq * 2654435761u), Synth.Rate, PlaceSound(fx.At, 1f).At, 4f, 2200f) is { } lc)
                {
                    _shots.Add((lc, _now + Synth.Length(SynthKind.LaserCharge)));
                    Counters.Add("sound.lasercharge");
                }
                continue;
            }
            if (fx.Kind == 22)
            {
                if (Voices() < MaxVoices && context.Streams.Play(new Synth(SynthKind.OrbitalCrack, (uint)fx.Seq * 2246822519u), Synth.Rate, PlaceSound(fx.At, 1f).At, 5f, 3500f) is { } oc)
                {
                    _shots.Add((oc, _now + Synth.Length(SynthKind.OrbitalCrack)));
                    Counters.Add("sound.orbitalcrack");
                }
                continue;
            }
            if (fx.Kind is 0 or 1 or 6 or 9 or 13 or 14 or AirBombs.Fx && BirdLink.Linked)
            {
                // a burst in the air knocks Wildlife's birds out of it (queued on its bird step; the count is its estimate)
                int n = BirdLink.Hit(fx.At, fx.Kind switch { 0 => ShellSpec.Flak.BlastRadius, 6 => ChargeSpec.Ied.BlastRadius, 9 => ChargeSpec.IedBig.BlastRadius,
                    13 => GunSpec.Field.Shell.BlastRadius, 14 => GunSpec.Howitzer.Shell.BlastRadius, AirBombs.Fx => AirBombs.Bomb.BlastRadius, _ => new MissileSpec().BlastRadius });
                if (n > 0) Counters.Add("birds.hit_estimate");
            }
            if (Recorded(fx)) continue;
            var kind = fx.Kind switch { 0 or 1 or 6 or 9 or 13 or 14 or AirBombs.Fx => SynthKind.Crack, 2 or 10 or 11 or 26 or 27 => SynthKind.Thud, _ => SynthKind.Whoosh };
            if (Voices() < MaxVoices && context.Streams.Play(new Synth(kind, (uint)fx.Seq * 2246822519u), Synth.Rate, PlaceSound(fx.At, 1f).At, kind == SynthKind.Crack ? 2f : -2f, 1200f) is { } s)
            {
                _shots.Add((s, _now + Synth.Length(kind)));
                Counters.Add("sound." + kind.ToString().ToLowerInvariant());
            }
            else Counters.Add("sound.none");
        }
    }

    /// <summary>
    /// The recorded sounds (mod/sounds, CREDITS.txt) through ModContext.PostSound: the game's SFX bus, so the player's SFX volume and the pause
    /// ducking apply, placed at the event. Flak fired: a cannon shot; flak burst: the anti-air burst; a warhead or a stone landing: the big
    /// blast. False (no file, an older Meitou): the generated sound plays instead.
    /// </summary>
    bool Recorded(Fx fx)
    {
        // 0.12.0: blasts sound by the listener's distance, and arrive late from afar (BlastSound); the sound is placed by Gunnery.Heard as before
        // 0.15.0: the layers crossfaded by distance, with the rolling tail (BlastSound.Layers; was one recording per band)
        var layers = BlastSound.Layers(fx.Kind, Vector3.Distance(_ear, fx.At) / 10f, fx.Seq);
        if (layers.Length > 0)
        {
            foreach (var heard in layers)
            {
                var fxAt = fx.At;
                float vol = heard.Volume;
                string file = heard.File;
                void Play()
                {
                    // Recompute spatial placement against CURRENT _ear & _audioEar at playback time (fixes silent bombs/MIRVs with HearFromSelected or moving camera!)
                    var near = PlaceSound(fxAt, vol);
                    bool played = context.PostSound(file, EffectAnchor.At(near.At), near.Volume);
                    Counters.Add(played ? "sound.blast_" + (file.Contains("near") ? "near" : file.Contains("mid") ? "mid" : "far") : "sound.wav_failed");
                }
                if (heard.Delay < 0.05f) Play();
                else _show.AfterSound(_simNow + heard.Delay, Play);
            }
            Counters.Add("sound.blast_layers", layers.Length);
            return true;
        }
        if (fx.Kind == 19)
        {
            _behemothEyes.PulseVoice();
            // Non-spatial interface channel so Stobe's roar is ALWAYS heard at full volume even when flying 350 m up or with HearFromSelected on!
            context.PostInterfaceSound("sounds/behemoth_wow.wav");
            Counters.Add("sound.behemoth_wow");
            return true;
        }
        if (BlastSound.Takes(fx.Kind)) { Counters.Add("sound.blast_silent"); return true; }   // too far to hear
        (string File, float Volume)? sound = fx.Kind switch
        {
            5 => ("sounds/flak_fire.wav", 0.9f),
            7 => ("sounds/flak_fire.wav", 1.0f),
            8 => ("sounds/blast_big.wav", 0.8f),
            0 => ("sounds/flak_burst.wav", 1.0f),
            1 => ("sounds/blast_big.wav", 1.0f),
            2 => ("sounds/blast_big.wav", 0.6f),
            6 => ("sounds/blast_big.wav", 1.0f),
            9 => ("sounds/blast_big.wav", 1.0f),
            11 => ("sounds/blast_big.wav", 0.55f),
            27 => ("sounds/blast_big.wav", 0.75f),  // 0.21.0: the lightning palm, under its crackle
            26 => ("sounds/blast_big.wav", 0.9f),   // 0.20.0: the ground slam, with the debris after it
            12 => (CarbineShots.Sound, 1.0f),   // 0.14.0: the Scrap Carbine fired by hand (Carbines)
            _ => null,
        };
        if (sound is not { } s) return false;
        var (at, volume) = PlaceSound(fx.At, s.Volume);
        bool ok = context.PostSound(s.File, EffectAnchor.At(at), volume);
        Counters.Add(ok ? "sound.wav" : "sound.wav_failed");
        if (ok && fx.Kind == 26) _show.AfterSound(_simNow + 0.12, () => context.PostSound("sounds/blast_near_debris.wav", EffectAnchor.At(PlaceSound(fx.At, 0.7f).At), 0.7f));
        return ok;
    }

    void Expire()
    {
        for (int i = _shots.Count - 1; i >= 0; i--)
        {
            if (_shots[i].Until > _now && _shots[i].S.Alive) continue;
            if (_shots[i].S.Alive) context.Streams.Stop(_shots[i].S, 0.05f);
            _shots.RemoveAt(i);
        }
    }

    int Voices() => _motors.Count + _shots.Count + (_planeSound?.Count ?? 0);

    /// <summary>
    /// PZA's Wildlife's birds (BirdLink): every BirdEvery frames, while a mount is manned, the birds within its range (+ BirdMargin) go to the
    /// simulation as a BirdsCommand (input, so the world stays deterministic); every frame, the birds that came down are the kill feed.
    /// </summary>
    void Birds(AirView view)
    {
        if (NetLink.Joined || !BirdLink.Bind()) return;   // 0.17.12: a joined player's birds are its own picture, never the server's
        BirdLink.TakeDowned(_downed);
        foreach (var (id, at) in _downed)
        {
            Counters.Add("birds.downed");
            Log.Line($"bird {id} shot down, fell at {AirSystem.V(at)}");
        }
        if (++_frames % BirdEvery != 0) return;
        var manned = view.Mounts.Where(m => !m.Gunner.IsNone).ToArray();
        if (manned.Length == 0) return;
        BirdLink.Birds(_birdList);
        var near = _birdList.Where(b => manned.Any(m => Vector3.Distance(b.Position, m.At) < global::PZA.AirCombat.Meitou.Mounts.Range + BirdMargin))
            .Take(32).ToArray();
        context.Enqueue(new BirdsCommand([.. near.Select(b => b.Id)], [.. near.Select(b => b.Position)], [.. near.Select(b => b.Velocity)]) { Tick = context.Tick + 1 });
        if (near.Length > 0) Counters.Add("birds.sent");
    }

    // ------------------------------------------------------------------------------------------------ flak mounts (API v4 world objects)

    /// <summary>The flak cannon's meshes (models/, made by tools/art/build_flak.py from the Meshy model; the pivots in FlakRig.cs): the
    /// sandbag base keeps the mount's placed facing; the carriage (pedestal, seat, shade) turns to the barrels' yaw; the barrels also tilt
    /// about the trunnion; the strut's foot stays on the carriage and its head rides the barrels (stretched between: it clipped the barrels
    /// as one rigid piece, user 2026-12-04); the elevation handwheels spin with the pitch, the traverse handwheel with the yaw (user:
    /// "the little wheels on it should rotate as the barrel goes up and down"). Their +Z is the game's yaw 0 (F169).</summary>
    public static readonly string[] FlakMeshes =
        ["pza_flak_base.mesh", "pza_flak_carriage.mesh", "pza_flak_barrels.mesh", "pza_flak_strut.mesh", "pza_flak_ewheel.mesh", "pza_flak_twheel.mesh"];

    /// <summary>0.45.0 (user: "really this should have 4"): the carrier's own flak, four barrels (tools/art/build_ship_flak.py): the first three of FlakPose's parts.</summary>
    public static readonly string[] ShipFlakMeshes = ["pza_ship_flak_base.mesh", "pza_ship_flak_carriage.mesh", "pza_ship_flak_barrels.mesh"];

    /// <summary>The carriage without the rear rack, stakes and cloth (FlakMeshes[1] with them): drawn while a player holds the gun's aim (WASD's
    /// Gun view), so the third-person camera behind the gunner sees through where they stand (user 2026-12-06).</summary>
    public const string FlakOpenCarriage = "pza_flak_carriage_open.mesh";
    /// <summary>0.17.20: uniform scale of the flak cannon on a vehicle roof (36 u base -> ~20 u, trunnion 17.6 u -> ~9.7 u, fitting a 21 u roof and seated gunner).</summary>
    public const float VehicleFlakScale = 0.55f;

    /// <summary>Handwheel turns per radian of pitch and per radian of yaw (whole numbers, so a full turn of the gun brings the wheel back).</summary>
    public const float ElevationGear = 8f, TraverseGear = 4f;

    /// <summary>The strut's head in the carriage's frame at <paramref name="pitch"/> (the barrels' frame turned, over the trunnion).</summary>
    public static Vector3 StrutHeadAt(float pitch) => Vector3.Transform(FlakRig.StrutHead, Matrix4x4.CreateRotationX(-pitch) * Matrix4x4.CreateTranslation(0, FlakRig.Trunnion, 0));

    /// <summary>The open carriage (no rack or cloth) shows while a gunner holds the aim by hand; an unmanned gun, or one on its own aim, keeps its shade.</summary>
    public static bool FlakOpen(bool held, bool unmanned) => held && !unmanned;

    /// <summary>The parts' transforms for a mount at <paramref name="at"/>, in FlakMeshes' order. Pure (the fuzz checks it).</summary>
    public static Matrix4x4[] FlakPose(Vector3 at, float baseYaw, float aimYaw, float pitch)
    {
        var place = Matrix4x4.CreateTranslation(at);
        var turn = Matrix4x4.CreateRotationY(aimYaw) * place;
        var d = StrutHeadAt(pitch) - FlakRig.StrutFoot;
        float len = d.Length();
        var strut = len > 1e-3f
            ? Matrix4x4.CreateScale(1, 1, len / FlakRig.StrutLength) * Matrix4x4.CreateFromQuaternion(FromTo(Vector3.UnitZ, d / len)) * Matrix4x4.CreateTranslation(FlakRig.StrutFoot) * turn
            : Matrix4x4.CreateTranslation(FlakRig.StrutFoot) * turn;
        return
        [
            Matrix4x4.CreateRotationY(baseYaw) * place,
            turn,
            Matrix4x4.CreateRotationX(-pitch) * Matrix4x4.CreateTranslation(0, FlakRig.Trunnion, 0) * turn,
            strut,
            Matrix4x4.CreateRotationX(ElevationGear * pitch) * Matrix4x4.CreateTranslation(FlakRig.ElevationHub) * turn,
            Matrix4x4.CreateRotationZ(TraverseGear * aimYaw) * Matrix4x4.CreateTranslation(FlakRig.TraverseHub) * turn,
        ];
    }

    /// <summary>The trebuchet's three parts, its arm at <paramref name="arm"/> rad; the counterweight hangs plumb from the short arm's hinge.</summary>
    static ModMesh[] TrebuchetParts(Vector3 at, float yaw, float arm)
    {
        var frameX = Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(at);
        var axle = new Vector3(0f, 48f, 2f);
        var hinge = axle + Vector3.Transform(new Vector3(0f, 0f, 14f), Matrix4x4.CreateRotationX(arm));
        return
        [
            new("pza_treb_frame.mesh", frameX), new("pza_treb_arm.mesh", Matrix4x4.CreateRotationX(arm) * Matrix4x4.CreateTranslation(axle) * frameX),
            new("pza_treb_weight.mesh", Matrix4x4.CreateTranslation(hinge) * frameX),
        ];
    }

    /// <summary>Each mount drawn as the flak cannon, carriage and barrels following its aim every frame (manned or not).</summary>
    void Mounts(AirView view)
    {
        foreach (var m in view.Mounts)
        {
            if (m.OnWall) continue;   // 0.29.0: a building of the game's: it draws it (WallTurret.cs turns its parts)
            // 0.7.0: a carried gun is drawn small on its carrier's back
            var haul = m.Hauler.IsNone ? Matrix4x4.Identity : OnBack(m.At, m.Yaw);
            if (m.Kind == GunKind.Trebuchet)
            {
                float age = m.FiredTick < 0 ? 99f : (view.Tick - m.FiredTick) * TickSeconds;
                float reload = GunSpec.Trebuchet.Reload;
                // Cocked at -0.82 rad (weight raised, arm down); whips to +1.42 rad on fire (0..0.60 s), holds, then ratchets back down!
                float armPitch;
                if (age < 0.60f)
                {
                    float t = age / 0.60f;
                    armPitch = -0.82f + (1.42f - (-0.82f)) * (t * t * (3f - 2f * t));
                }
                else if (age < 1.6f)
                {
                    armPitch = 1.42f - 0.14f * MathF.Sin((age - 0.60f) * MathF.PI);
                }
                else if (age < reload)
                {
                    float t = Math.Clamp((age - 1.6f) / MathF.Max(1f, reload - 1.6f), 0f, 1f);
                    armPitch = 1.42f + (-0.82f - 1.42f) * t;
                }
                else armPitch = -0.82f;

                context.Meshes.Draw($"mount{m.Id}", [.. TrebuchetParts(m.At, m.AimYaw, armPitch).Select(p => p with { Transform = p.Transform * haul })]);
                Counters.Add("draw.trebuchet");
                continue;
            }
            if (m.Kind == GunKind.Catapult)
            {
                float age = m.FiredTick < 0 ? 99f : (view.Tick - m.FiredTick) * TickSeconds;
                var cp = CatapultPose(m.At, m.AimYaw, ArmAngle(age, GunSpec.Catapult.Reload));
                context.Meshes.Draw($"mount{m.Id}", [new ModMesh(CatapultRig.Frame, cp[0] * haul), new ModMesh(CatapultRig.Arm, cp[1] * haul)]);
                Counters.Add("draw.catapult");
                continue;
            }
            if (m.Kind == GunKind.Rocket)
            {
                var rp = RackPose(m.At, m.Yaw, m.AimYaw, m.Pitch);
                context.Meshes.Draw($"mount{m.Id}", [new ModMesh(RackRig.Base, rp[0] * haul), new ModMesh(RackRig.Head, rp[1] * haul), new ModMesh(RackRig.Rails, rp[2] * haul), new ModMesh(RackRig.Wheel, rp[3] * haul)]);
                Counters.Add("draw.rack");
                continue;
            }
            if (m.Kind != GunKind.Flak)
            {
                var rig = m.Kind == GunKind.Howitzer ? ArtilleryRig.Howitzer : ArtilleryRig.Field;
                float roll = Roll(m.Id, m.AimYaw);
                float age = m.FiredTick < 0 ? 99f : (view.Tick - m.FiredTick) * TickSeconds;
                var ap = ArtilleryPose(m.Kind, m.At, m.AimYaw, m.Pitch, RecoilBack(rig.RecoilKick, age), roll);
                string[] names = [ArtilleryRig.Carriage, rig.Barrel, rig.Recoil, ArtilleryRig.Wheel, ArtilleryRig.Wheel, ArtilleryRig.Handwheel];
                var gun = new ModMesh[names.Length];
                for (int i = 0; i < gun.Length; i++) gun[i] = new ModMesh(names[i], ap[i] * haul);
                // 0.17.19: on a vehicle the carriage, its trail (45 u) and wheels would hang over the cab and the sides: the barrel and its
                // cradle sit on the rocket rack's pedestal (17 u across) at the gun's rest facing instead
                if (m.Vehicle > 0) gun = [new ModMesh(RackRig.Base, Matrix4x4.CreateRotationY(m.Yaw) * Matrix4x4.CreateTranslation(m.At)), gun[1], gun[2], gun[5]];
                context.Meshes.Draw($"mount{m.Id}", gun);
                Counters.Add("draw.gun");
                continue;
            }
            var pose = FlakPose(m.At, m.Yaw, m.AimYaw, m.Pitch);
            if (m.OnShip)
            {
                context.Meshes.Draw($"mount{m.Id}", [.. ShipFlakMeshes.Select((mesh, i) => new ModMesh(mesh, pose[i]))]);
                Counters.Add("draw.ship_flak");
                continue;
            }
            // 0.17.20: on a vehicle, scale the whole flak assembly uniformly about m.At so carriage, shield and barrels fit the roof (not only the cross base)
            var fit = m.Vehicle > 0
                ? Matrix4x4.CreateTranslation(-m.At) * Matrix4x4.CreateScale(VehicleFlakScale) * Matrix4x4.CreateTranslation(m.At)
                : haul;
            var parts = new ModMesh[FlakMeshes.Length];
            for (int i = 0; i < parts.Length; i++) parts[i] = new ModMesh(FlakMeshes[i], pose[i] * fit);
            if (FlakOpen(m.Held, m.Gunner.IsNone))
            {
                parts[1] = new ModMesh(FlakOpenCarriage, pose[1] * fit);
                Counters.Add("draw.mount_open");
            }
            context.Meshes.Draw($"mount{m.Id}", parts);
            Counters.Add("draw.mount");
        }
    }

    // ------------------------------------------------------------------------------------------------ artillery (0.4)

    /// <summary>Seconds a tick (Meitou's simulation runs at 30 Hz).</summary>
    const float TickSeconds = 1f / 30f;

    /// <summary>How far the barrel is back at <paramref name="age"/> s after a shot: straight back at once, easing home (e-folding 0.25 s).</summary>
    public static float RecoilBack(float kick, float age) => age < 0 || age > 2f || !float.IsFinite(age) ? 0f : kick * MathF.Exp(-age / 0.25f);

    /// <summary>The road wheels' turn for a carriage that has turned through yaw (the left wheel's; the right one turns the other way):
    /// each wheel rolls its arc, half the track times the turn, over its radius.</summary>
    public static float WheelTurn(float yawTurned) => yawTurned * MathF.Abs(ArtilleryRig.WheelLeft.X) / ArtilleryRig.WheelRadius;

    readonly Dictionary<int, (float Yaw, float Turned)> _rolled = [];

    /// <summary>A mount's carriage turn so far, unwrapped (the shortest step each frame), as the road wheels' roll.</summary>
    float Roll(int id, float yaw)
    {
        if (!_rolled.TryGetValue(id, out var r)) r = (yaw, 0f);
        float d = MathF.IEEERemainder(yaw - r.Yaw, 2 * MathF.PI);
        r = (yaw, r.Turned + (float.IsFinite(d) ? d : 0f));
        _rolled[id] = r;
        return WheelTurn(r.Turned);
    }

    /// <summary>
    /// An artillery piece's parts for a gun at <paramref name="at"/>, in this order: carriage, barrel, recoil cylinder, left wheel, right wheel,
    /// handwheel. The carriage turns to the aim yaw; the cradle pitches about the trunnion (ArtilleryRig); the barrel slides back along its
    /// bore by <paramref name="back"/>; the wheels roll by <paramref name="roll"/> (the right one turned to face out, rolling the other way);
    /// the elevation handwheel turns with the pitch. Pure (the fuzz checks it).
    /// </summary>
    public static Matrix4x4[] ArtilleryPose(GunKind kind, Vector3 at, float yaw, float pitch, float back, float roll)
    {
        var rig = kind == GunKind.Howitzer ? ArtilleryRig.Howitzer : ArtilleryRig.Field;
        var turn = Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(at);
        var cradle = Matrix4x4.CreateRotationX(-pitch) * Matrix4x4.CreateTranslation(ArtilleryRig.Trunnion) * turn;
        var face = Matrix4x4.CreateRotationY(MathF.PI);
        return
        [
            turn,
            Matrix4x4.CreateTranslation(0, 0, -back) * cradle,
            Matrix4x4.CreateTranslation(rig.RecoilAt) * cradle,
            face * Matrix4x4.CreateRotationX(roll) * Matrix4x4.CreateTranslation(ArtilleryRig.WheelLeft) * turn,
            Matrix4x4.CreateRotationX(-roll) * Matrix4x4.CreateTranslation(ArtilleryRig.WheelRight) * turn,
            Matrix4x4.CreateRotationX(ElevationGear * pitch) * face * Matrix4x4.CreateTranslation(ArtilleryRig.HandwheelHub) * turn,
        ];
    }

    /// <summary>0.6.1: the rocket rack's parts: the tripod at the placed facing, the head at the aim yaw, the rails and handwheels on the
    /// elevation axle (RackRig). Pure (the fuzz checks it).</summary>
    public static Matrix4x4[] RackPose(Vector3 at, float placedYaw, float aimYaw, float pitch)
    {
        var turn = Matrix4x4.CreateRotationY(aimYaw) * Matrix4x4.CreateTranslation(at);
        return
        [
            Matrix4x4.CreateRotationY(placedYaw) * Matrix4x4.CreateTranslation(at),
            turn,
            Matrix4x4.CreateRotationX(-pitch) * Matrix4x4.CreateTranslation(RackRig.Axle) * turn,
            Matrix4x4.CreateRotationX(ElevationGear * pitch) * Matrix4x4.CreateTranslation(RackRig.Axle) * turn,
        ];
    }

    /// <summary>How small a carried gun is drawn, how high on the carrier's back (u) and how far behind the middle.</summary>
    public const float HaulScale = 0.35f, HaulHeight = 11f, HaulBehind = 3.5f;

    /// <summary>0.7.0: from a gun standing at <paramref name="at"/> to the same gun on the back of a character there facing
    /// <paramref name="yaw"/>. Pure (the fuzz checks it).</summary>
    public static Matrix4x4 OnBack(Vector3 at, float yaw) => Matrix4x4.CreateTranslation(-at) * Matrix4x4.CreateScale(HaulScale)
        * Matrix4x4.CreateTranslation(at + new Vector3(-MathF.Sin(yaw) * HaulBehind, HaulHeight, -MathF.Cos(yaw) * HaulBehind));

    // ------------------------------------------------------------------------------------------------ free aim (0.5)
    // The user (2026-12-05): "freely fire arced shots in hopes of blowing something up". "Choose a spot to shell" on a field gun's,
    // howitzer's or catapult's right-click menu starts aiming: a ring the size of the shell's blast follows the ground under the pointer
    // (yellow in range, red out of it) and a full-screen overlay takes the next click: left on the ground orders the gun onto that spot
    // (MountCommand "spot", as the console's "air spot"), right cancels. No new key (every free Shift letter is taken by PZA's mods).

    enum AimMode : byte { None, Gun, Eye, Behemoth, Rpg, Smoke, Rail, Place, Missile, Drone, Strike }
    AimMode _aimMode;
    int _aimGun;
    EyeKind _aimEyeKind;
    byte _aimSmokeColor;
    global::Meitou.Simulation.CharacterId _aimThrower;
    int _aimBehemothId;
    string _aimBehemothVerb = "";
    bool _aimWaitRelease, _f7AimLmb, _f7AimRmb;
    Action<global::Meitou.Simulation.SimCommand>? _aimSend;
    Func<long>? _aimTick;
    Vector3? _aimPoint;
    bool _aimInRange;
    float _aimRange;

    /// <summary>Whether a gun, The Eye beacon, or Stobe strike is being aimed by hand now (the overlay shows).</summary>
    public bool Aiming => _aimMode != AimMode.None;

    /// <summary>Starts aiming gun <paramref name="gun"/>; the order goes out through <paramref name="send"/> at <paramref name="tick"/>() + 1.</summary>
    public void StartAim(int gun, Action<global::Meitou.Simulation.SimCommand> send, Func<long> tick)
    {
        CancelAim();
        (_aimMode, _aimGun, _aimSend, _aimTick, _aimPoint) = (AimMode.Gun, gun, send, tick, null);
        _aimWaitRelease = true;
        send(new MountCommand("hold", gun) { Tick = tick() + 1 });   // 0.17.1: the gun holds its fire while the spot is chosen
        FoundryApi.AimingNow = true;   // 0.8.1: WASD's Gun view stays out while a spot is being chosen
        Counters.Add("aim.start");
        Log.Line($"aim: choosing a spot for gun {gun}");
    }

    /// <summary>Starts click-to-throw Stratagem Beacon targeting for The Eye.</summary>
    public void StartEyeAim(EyeKind kind, global::Meitou.Simulation.CharacterId thrower, Action<global::Meitou.Simulation.SimCommand> send, Func<long> tick)
    {
        CancelAim();
        (_aimMode, _aimEyeKind, _aimThrower, _aimSend, _aimTick, _aimPoint) = (AimMode.Eye, kind, thrower, send, tick, null);
        _aimWaitRelease = true;
        FoundryApi.AimingNow = true;
        Counters.Add("aim.eye_start");
        Log.Line($"aim: choosing orbital target for {OrbitalEye.Name(kind)}");
    }

    /// <summary>Starts click-to-target ground aiming for a live Stobe / Behemoth move ("walk", "fire", "strike", "laser").</summary>
    public void StartBehemothAim(int behemothId, string verb, Action<global::Meitou.Simulation.SimCommand> send, Func<long> tick)
    {
        CancelAim();
        (_aimMode, _aimBehemothId, _aimBehemothVerb, _aimSend, _aimTick, _aimPoint) = (AimMode.Behemoth, behemothId, verb, send, tick, null);
        _aimWaitRelease = true;
        FoundryApi.AimingNow = true;
        Counters.Add("aim.behemoth_start");
        Log.Line($"aim: choosing spot for behemoth {behemothId} {verb}");
    }

    /// <summary>Starts click-to-fire ground/vehicle aiming for the shoulder-fired Scrap RPG.</summary>
    public void StartRpgAim(global::Meitou.Simulation.CharacterId shooter, Action<global::Meitou.Simulation.SimCommand> send, Func<long> tick)
    {
        CancelAim();
        (_aimMode, _aimThrower, _aimSend, _aimTick, _aimPoint) = (AimMode.Rpg, shooter, send, tick, null);
        _aimWaitRelease = true;
        FoundryApi.AimingNow = true;
        Counters.Add("aim.rpg_start");
        Log.Line("aim: choosing target for Scrap RPG");
    }

    /// <summary>Starts click-to-throw aiming for a Guerilla Smoke Grenade (0=White, 1=Red Signal, 2=Green LZ).</summary>
    public void StartSmokeAim(byte color, global::Meitou.Simulation.CharacterId thrower, Action<global::Meitou.Simulation.SimCommand> send, Func<long> tick)
    {
        CancelAim();
        (_aimMode, _aimSmokeColor, _aimThrower, _aimSend, _aimTick, _aimPoint) = (AimMode.Smoke, color, thrower, send, tick, null);
        _aimWaitRelease = true;
        FoundryApi.AimingNow = true;
        Counters.Add("aim.smoke_start");
        Log.Line($"aim: choosing spot for {SmokeClouds.ColorName(color)} smoke grenade");
    }

    /// <summary>Starts click-to-lay waypoint aiming for Wasteland Raillines.</summary>
    public void StartRailAim(Action<global::Meitou.Simulation.SimCommand> send, Func<long> tick)
    {
        CancelAim();
        (_aimMode, _aimSend, _aimTick, _aimPoint) = (AimMode.Rail, send, tick, null);
        _aimWaitRelease = true;
        _railEnd = RailEnd.None;
        FoundryApi.AimingNow = true;
        Counters.Add("aim.rail_start");
        Log.Line("aim: click ground to lay rail track node");
    }

    // 0.30.0: the BUILD tab: PlaceRule's things under the pointer. A press takes the spot, the release places it; dragged in between, it turns
    PlaceKind _placeKind;
    byte _launchWarhead;
    int _aimDrone, _placeIdle;
    bool _placeHeld, _placeShift;
    RunwayFit _runwayFit;
    float? _placeTurned;   // 0.32.0: the facing the player chose with the turning keys, the panel or a drag: it stays for the next ones
    int _turnAsked;
    bool _turnFine;
    RailEnd _railEnd;
    Vector3 _placeAt;
    float _placeYaw;

    /// <summary>What is being placed now (null: nothing).</summary>
    public PlaceKind? Placing => _aimMode == AimMode.Place ? _placeKind : null;
    /// <summary>The panel stays open during this aim: it takes the clicks on itself (0.30.0).</summary>
    public bool AimKeepsPanel => _aimMode is AimMode.Place or AimMode.Missile or AimMode.Drone or AimMode.Rail or AimMode.Strike;
    /// <summary>The railway's track nodes are being laid.</summary>
    public bool LayingTrack => _aimMode == AimMode.Rail;
    /// <summary>The warhead being aimed (0 missile, 1 gas, 2 MIRV; -1: none), and whether a drone's spot is.</summary>
    public int AimingWarhead => _aimMode == AimMode.Missile ? _launchWarhead : -1;
    public bool AimingDrone => _aimMode == AimMode.Drone;

    // 2026-12-27 (user: "we'll need a way, via Foundry, to call in CAS/other air strikes from these vehicles", "Yes, do both"): air strikes, from the
    // GUNS page and from the ground's right-click menu
    int _strikeKind;
    /// <summary>The strike whose spot is being chosen (0 guns, 1 rockets, 2 bombs; -1: none).</summary>
    public int AimingStrike => _aimMode == AimMode.Strike ? _strikeKind : -1;
    /// <summary>The first selected character who sits in a vehicle (none: nobody can call a strike now).</summary>
    public global::Meitou.Simulation.CharacterId StrikeCaller { get; private set; } = global::Meitou.Simulation.CharacterId.None;

    static global::Meitou.Simulation.CharacterId CallerOf(AirView? v, IEnumerable<global::Meitou.Simulation.CharacterId> selected)
    {
        if (v is not null) foreach (var s in selected) if (v.Riders.Contains(s)) return s;
        return global::Meitou.Simulation.CharacterId.None;
    }

    /// <summary>Starts choosing the spot of an air strike that <paramref name="caller"/> calls from a vehicle.</summary>
    public void StartStrikeAim(int kind, global::Meitou.Simulation.CharacterId caller, Action<global::Meitou.Simulation.SimCommand> send, Func<long> tick)
    {
        CancelAim();
        (_aimMode, _strikeKind, _aimThrower, _aimSend, _aimTick, _aimPoint) = (AimMode.Strike, kind, caller, send, tick, null);
        _aimWaitRelease = true;
        FoundryApi.AimingNow = true;
        Counters.Add("aim.strike_start");
    }

    /// <summary>Starts placing <paramref name="kind"/>: the ring follows the pointer, a click puts it there.</summary>
    public void StartPlace(PlaceKind kind, Action<global::Meitou.Simulation.SimCommand> send, Func<long> tick)
    {
        CancelAim();
        (_aimMode, _placeKind, _aimSend, _aimTick, _aimPoint, _placeHeld) = (AimMode.Place, kind, send, tick, null, false);
        _aimWaitRelease = true;
        FoundryApi.AimingNow = true;
        Counters.Add("place.start");
        (_placeTurned, _turnAsked, _runwayFit) = (null, 0, RunwayFit.Fits);
        Log.Line($"place: choosing a spot for a {kind}");
    }

    /// <summary>Starts choosing the target of the nearest ready silo's missile (0 the big one, 1 gas, 2 MIRV).</summary>
    public void StartMissileAim(byte warhead, Action<global::Meitou.Simulation.SimCommand> send, Func<long> tick)
    {
        CancelAim();
        (_aimMode, _launchWarhead, _aimSend, _aimTick, _aimPoint) = (AimMode.Missile, warhead, send, tick, null);
        _aimWaitRelease = true;
        FoundryApi.AimingNow = true;
        Counters.Add("aim.missile_start");
    }

    /// <summary>Starts choosing where a drone circles: drone <paramref name="drone"/>, or (0) a new one launched by <paramref name="pilot"/>.</summary>
    public void StartDroneAim(int drone, global::Meitou.Simulation.CharacterId pilot, Action<global::Meitou.Simulation.SimCommand> send, Func<long> tick)
    {
        CancelAim();
        (_aimMode, _aimDrone, _aimThrower, _aimSend, _aimTick, _aimPoint) = (AimMode.Drone, drone, pilot, send, tick, null);
        _aimWaitRelease = true;
        FoundryApi.AimingNow = true;
        Counters.Add("aim.drone_start");
    }

    /// <summary>The player's nearest silo that is ready to fire at <paramref name="at"/> (0: none; <paramref name="near"/>: one is, but too close).</summary>
    static int ReadySilo(AirView v, Vector3 at, out bool near)
    {
        var own = v.Silos.Where(s => s.Faction == v.PlayerFaction && s.Reload <= 0f).OrderBy(s => Vector3.Distance(s.At, at)).ToArray();
        int id = own.FirstOrDefault(s => Ballistic.Range(s.At, at) >= Ballistic.MinRange).Id;
        near = own.Length > 0 && id == 0;
        return id;
    }

    /// <summary>One frame of placing: the ring and the arrow, and the held click's turn and end.</summary>
    void PlaceFrame(AirView view, ModFrame f)
    {
        if (Dock?.Full(_placeKind, view) == true) { CancelAim(); return; }
        _placeShift = f.Shift;
        var at = _placeHeld ? _placeAt : _aimPoint;
        if (at is not { } p) return;
        float rest;
        if (_placeHeld) rest = _placeYaw;
        else
        {
            var stander = f.Selected.Count > 0 ? _snapshot?.Characters.FirstOrDefault(c => c.Id == f.Selected[0]) : null;
            _placeYaw = rest = _placeTurned ?? PlayerSay.FaceYaw(stander?.Position ?? f.CameraEye, p);
        }
        if (Interlocked.Exchange(ref _turnAsked, 0) is var turns && turns != 0 && PlaceRule.Turns(_placeKind))
        {
            _placeTurned = _placeYaw = rest = PlaceRule.Turn(rest, turns, PlaceRule.TurnStep(_turnFine));
            Counters.Add("place.turned");
        }
        float yaw = PlaceRule.Yaw(_placeKind, p, _placeHeld ? _aimPoint : null, rest), r = PlaceRule.Radius(_placeKind);
        bool over = !_placeHeld && Dock?.Over(f) == true;
        if (!over)
        {
            var lie = (X: 0f, Z: 0f, Lift: 0f);
            try { lie = PlaceRule.Lie(context.Terrain.HeightAt, p, r); }
            catch (Exception e) { Log.Exception("place.lie", e); }
            var slope = Matrix4x4.Identity;
            (slope.M12, slope.M32) = (lie.X, lie.Z);   // leans with the ground; from above it stays a circle
            var spot = Matrix4x4.CreateScale(r, 1, r) * Matrix4x4.CreateRotationY(yaw) * slope * Matrix4x4.CreateTranslation(p + new Vector3(0, 2f + lie.Lift, 0));
            context.Meshes.Draw("aimring", [new ModMesh(PlaceRing, spot), .. PlaceRule.Turns(_placeKind) ? [new ModMesh(PlaceArrow, spot)] : Array.Empty<ModMesh>()]);
            Counters.Add("draw.placering");
            if (PlaceRule.IsRunway(_placeKind))
            {
                var (strip, fit) = Runways.Ask(p, yaw, _placeKind == PlaceKind.RunwayLong, view, _snapshot);
                _runwayFit = fit;
                if (fit != RunwayFit.NoGround) context.Meshes.Draw("placeghost", Runways.Ghost(strip, fit == RunwayFit.Fits));
            }
            var ghost = Ghost(_placeKind, p, yaw);
            if (ghost.Length > 0) { context.Meshes.Draw("placeghost", ghost); Counters.Add("draw.placeghost"); }
        }
        if (!_placeHeld) return;
        // the overlay's own release ends it (AimClick); with the HUD hidden, or if that event went elsewhere, the button itself does
        _placeIdle = f.Held(global::Meitou.Game.Host.Input.MouseButton.Left) ? 0 : _placeIdle + 1;
        if (_placeIdle >= (f.UiVisible ? 4 : 1)) PlaceDone();
    }

    /// <summary>The click on the ground: the spot is taken; the thing is placed when the button goes up.</summary>
    void PlacePress()
    {
        if (_placeHeld) return;
        if (_aimPoint is not { } p) { Counters.Add("aim.click_refused"); return; }
        (_placeHeld, _placeAt, _placeIdle) = (true, p, 0);
    }

    void PlaceDone()
    {
        if (!_placeHeld || _aimSend is not { } send || _aimTick is not { } tick) return;
        _placeHeld = false;
        float yaw = PlaceRule.Yaw(_placeKind, _placeAt, _aimPoint, _placeYaw);
        if (yaw != _placeYaw) _placeTurned = yaw;   // dragged: the next one faces the same way
        var at = new Vector3(_placeAt.X, float.NaN, _placeAt.Z);
        if (PlaceRule.IsRunway(_placeKind))
        {
            if (_last is not { } seen) return;
            _runwayFit = Runways.Lay(_placeAt, yaw, _placeKind == PlaceKind.RunwayLong, seen, _snapshot);
            if (_runwayFit == RunwayFit.Fits && !_placeShift) EndAim();   // refused: it says why, and the pointer is free to try elsewhere
            return;
        }
        long next = tick() + 1;
        var who = _placer;
        global::Meitou.Simulation.SimCommand cmd = _placeKind switch
        {
            PlaceKind.Silo => new SiloCommand("place", 0, at, yaw, Placer: who) { Tick = next },
            PlaceKind.Mine => new ChargeCommand("plant", 0, at, Trigger.Pressure, 0, who, Mine: true) { Tick = next },
            PlaceKind.Minefield when PlaceRule.Field(at, yaw) is var (from, to) => new ChargeCommand("minefield", 0, from, Trigger.Pressure, 0, who, Mine: true)
                { To = to, Rows = PlaceRule.FieldRows, Spacing = PlaceRule.FieldSpacing, Tick = next },
            PlaceKind.Bastion => new FractureCommand("spawn", at, yaw) { Tick = next },
            PlaceKind.TrainLoop => new RailCommand("demo_loop", at) { Yaw = yaw, Tick = next },
            PlaceKind.TunnelLoop => new RailCommand("tunnel_loop", at) { Yaw = yaw, Tick = next },
            PlaceKind.IedCommand => new ChargeCommand("plant", 0, at, Trigger.Command, 0, who) { Tick = next },
            PlaceKind.IedPlate => new ChargeCommand("plant", 0, at, Trigger.Pressure, 0, who) { Tick = next },
            PlaceKind.IedTimer => new ChargeCommand("plant", 0, at, Trigger.Timer, PlaceRule.IedSeconds, who) { Tick = next },
            _ => new MountCommand("place", 0, at, yaw) { Kind = PlaceRule.Gun(_placeKind), Tick = next },
        };
        send(cmd);
        Counters.Add("place." + _placeKind.ToString().ToLowerInvariant());
        Log.Line($"place: {_placeKind} at {AirSystem.V(_placeAt)} facing {yaw:0.00} rad{(_placeShift ? ", another one next" : "")}");
        if (_placeShift && _placeKind is not (PlaceKind.TrainLoop or PlaceKind.TunnelLoop)) return;   // Shift: another one (a loop clears the one before)
        EndAim();
    }

    /// <summary>Whether a turning key would turn something now, and the turn itself: + is clockwise from above on the screen's compass (yaw grows).</summary>
    public bool CanTurn => _aimMode == AimMode.Place && PlaceRule.Turns(_placeKind) && !_placeHeld;
    public void AskTurn(int steps, bool fine)
    {
        _turnFine = fine;
        Interlocked.Add(ref _turnAsked, steps);
    }

    /// <summary>A key while something is being placed: the game's own build keys (Meitou's Controls page: Rotate left / right, comma and period unless the
    /// player changed them) turn it. True when it was one of them.</summary>
    public bool TurnKey(global::Meitou.Game.Host.Input.Key key, bool fine)
    {
        if (!CanTurn || _turnKeys is not var (left, right)) return false;
        int way = right.Contains(key) ? 1 : left.Contains(key) ? -1 : 0;
        if (way == 0) return false;
        AskTurn(way, fine);
        return true;
    }

    (global::Meitou.Game.Host.Input.Key[] Left, global::Meitou.Game.Host.Input.Key[] Right)? _turnKeys;
    string _turnHelp = "";

    void ReadTurnKeys(ModFrame f)
    {
        global::Meitou.Game.Host.Input.Key[] Keys(global::Meitou.Game.Host.Input.InputAction a) => [.. f.Bindings(a).Where(b => !b.IsMouse).Select(b => b.Key)];
        var (left, right) = (Keys(global::Meitou.Game.Host.Input.InputAction.BuildRotateLeft), Keys(global::Meitou.Game.Host.Input.InputAction.BuildRotateRight));
        static string Name(global::Meitou.Game.Host.Input.Key k) => k switch
        {
            global::Meitou.Game.Host.Input.Key.Comma => ",", global::Meitou.Game.Host.Input.Key.Period => ".", _ => k.ToString(),
        };
        _turnKeys = (left, right);
        _turnHelp = left.Length > 0 && right.Length > 0 ? $"{Name(left[0])} {Name(right[0])}" : "";
    }

    /// <summary>The thing itself where it would stand, from the same models and poses it is drawn with once it is there.</summary>
    ModMesh[] Ghost(PlaceKind kind, Vector3 at, float yaw)
    {
        var turn = Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(at);
        ModMesh[] Of(string[] names, Matrix4x4[] pose) => [.. names.Select((n, i) => new ModMesh(n, pose[i]))];
        switch (kind)
        {
            case PlaceKind.Flak: return Of(FlakMeshes, FlakPose(at, yaw, yaw, 0f));
            case PlaceKind.Field: case PlaceKind.Howitzer:
                var rig = kind == PlaceKind.Howitzer ? ArtilleryRig.Howitzer : ArtilleryRig.Field;
                return Of([ArtilleryRig.Carriage, rig.Barrel, rig.Recoil, ArtilleryRig.Wheel, ArtilleryRig.Wheel, ArtilleryRig.Handwheel], ArtilleryPose(PlaceRule.Gun(kind), at, yaw, 0f, 0f, 0f));
            case PlaceKind.Rocket: return Of([RackRig.Base, RackRig.Head, RackRig.Rails, RackRig.Wheel], RackPose(at, yaw, yaw, 0f));
            case PlaceKind.Catapult: return Of([CatapultRig.Frame, CatapultRig.Arm], CatapultPose(at, yaw, CatapultRig.Rest));
            case PlaceKind.Trebuchet: return TrebuchetParts(at, yaw, -0.82f);
            case PlaceKind.Silo: return [new(SiloCollarMesh, turn), new(SiloDoorMesh, turn), new(SiloDoorMesh, Matrix4x4.CreateRotationY(MathF.PI) * turn)];
            case PlaceKind.Mine: return [new("pza_mine.mesh", turn)];
            case PlaceKind.IedPlate: return [new(IedBuriedMesh, turn)];
            case PlaceKind.IedCommand: case PlaceKind.IedTimer: return [new(IedKegMesh, turn)];
            case PlaceKind.Minefield:
                var (from, to) = PlaceRule.Field(at, yaw);
                return [.. ChargeRules.Minefield(from, to, PlaceRule.FieldRows, ChargeRules.MineSpacing(PlaceRule.FieldSpacing), 256)
                    .Select(m => new ModMesh("pza_mine.mesh", Matrix4x4.CreateTranslation(m with { Y = Height(m, at.Y) })))];
            case PlaceKind.Bastion: return [.. FractureData.BastionChunks.Select(c => new ModMesh(c.Mesh, Matrix4x4.CreateTranslation(c.LocalOffset) * turn))];
            case PlaceKind.TrainLoop: case PlaceKind.TunnelLoop:
                return TrackGhost(RailPath.Line(RailPath.Oval(at, PlaceRule.LoopRadius, yaw), true, Raillines.SegLen), true);
            default: return [];
        }
    }

    float Height(Vector3 at, float or)
    {
        try { return context.Terrain.HeightAt(at.X, at.Z) is var h && float.IsFinite(h) ? h : or; }
        catch (Exception e) { Log.Exception("place.height", e); return or; }
    }

    /// <summary>Track along a line that is not laid yet.</summary>
    ModMesh[] TrackGhost(List<Vector3> line, bool loop)
    {
        var ground = line.Select(q => Height(q, q.Y)).ToArray();
        for (int i = 0; i < line.Count; i++) line[i] = line[i] with { Y = ground[i] };
        RailPath.Grade(line, ground, loop);
        var ways = RailPath.Ways(line, loop);
        var made = new List<ModMesh>(line.Count * 2);
        for (int i = 0; i + 1 < line.Count && made.Count < 600; i++) AddTrack(made, RailSegMesh, RailHalfMesh, line[i], line[i + 1], ways[i], ways[i + 1]);
        return [.. made];
    }

    /// <summary>A segment from joint to joint: the 40 u model when it is straight, two 20 u ones along the curve when it bends.</summary>
    static void AddTrack(List<ModMesh> into, string whole, string half, Vector3 a, Vector3 b, Vector3 wayA, Vector3 wayB)
    {
        Span<Matrix4x4> at = stackalloc Matrix4x4[2];
        if (RailPath.Lay(a, b, wayA, wayB, 20f, at) == 1) { into.Add(new ModMesh(whole, RailPath.Between(a, b, Raillines.SegLen))); return; }
        into.Add(new ModMesh(half, at[0]));
        into.Add(new ModMesh(half, at[1]));
    }

    RailClick _railDoes;

    /// <summary>Laying track: a ring on each open end, and the piece the click would lay, from the end it snaps to.</summary>
    void RailFrame(AirView view, Vector3 p)
    {
        (_railDoes, var end) = RailPath.Click(view.RailNodes, view.RailLoop, _railEnd, p, Raillines.MaxNodes);
        var nodes = view.RailNodes;
        var rings = new List<ModMesh>();
        void Ring(Vector3 at, float r, string mesh) => rings.Add(new ModMesh(mesh, Matrix4x4.CreateScale(r, 1, r) * Matrix4x4.CreateTranslation(at + new Vector3(0, 6f, 0))));
        bool snaps = _railDoes is RailClick.Close or RailClick.Pick;
        if (!snaps) Ring(p, 24f, _railDoes == RailClick.Lay ? AimRing : AimRingFar);
        if (nodes.Length > 0 && !view.RailLoop)
        {
            bool closing = _railDoes == RailClick.Close;
            Ring(nodes[^1], end == RailEnd.Last || closing ? 34f : 22f, end == RailEnd.Last || closing ? PlaceRing : AimRing);
            if (nodes.Length > 1) Ring(nodes[0], end == RailEnd.First || closing ? 34f : 22f, end == RailEnd.First || closing ? PlaceRing : AimRing);
        }
        context.Meshes.Draw("aimring", [.. rings]);
        Counters.Add("draw.railring");
        if (nodes.Length == 0 || _railDoes is not (RailClick.Lay or RailClick.Close)) return;
        List<Vector3> all = _railDoes == RailClick.Close ? [.. nodes] : end == RailEnd.First ? [p, .. nodes] : [.. nodes, p];
        int span = _railDoes == RailClick.Close ? all.Count - 1 : end == RailEnd.First ? 0 : all.Count - 2;
        context.Meshes.Draw("placeghost", TrackGhost(RailPath.Span(all, _railDoes == RailClick.Close, span, Raillines.SegLen), false));
        Counters.Add("draw.railghost");
    }

    global::Meitou.Simulation.CharacterId _placer = global::Meitou.Simulation.CharacterId.None;

    /// <summary>Stops aiming without an order.</summary>
    public void CancelAim()
    {
        if (_aimMode == AimMode.None) return;
        Counters.Add("aim.cancel");
        if (_aimMode == AimMode.Gun && _aimGun != 0 && _aimSend is { } send && _aimTick is { } tick)
            send(new MountCommand("unhold", _aimGun) { Tick = tick() + 1 });   // 0.17.1
        EndAim();
    }

    void EndAim()
    {
        _aimMode = AimMode.None;
        _placeHeld = false;
        _aimGun = 0;
        _aimBehemothId = 0;
        _aimBehemothVerb = "";
        FoundryApi.AimingNow = false;
    }

    /// <summary>This frame's ground point under the pointer and its ring, while aiming.</summary>
    void Aim(AirView view, ModFrame f)
    {
        if (_aimMode == AimMode.None) return;
        _overPanel = AimKeepsPanel && Dock?.Over(f) == true;
        _aimPoint = (MovePoint(f) is { } hit && AirMath.Ok(hit) ? (Vector3?)hit : null)
            ?? GroundAim.Under(f.Project, f.CameraEye, f.CameraTarget, f.Pointer, f.CameraTarget.Y);
        _placer = f.Selected.Count > 0 ? f.Selected[0] : global::Meitou.Simulation.CharacterId.None;
        if (_aimMode == AimMode.Place)
        {
            ReadTurnKeys(f);
            PlaceFrame(view, f);
            if (_aimMode == AimMode.Place && !f.UiVisible && !_placeHeld) HiddenClicks(f);
            else (_f7AimLmb, _f7AimRmb) = (true, true);
            return;
        }
        if (_aimPoint is not { } p) return;

        float r;
        if (_aimMode == AimMode.Missile)
        {
            int silo = ReadySilo(view, p, out _);
            _aimRange = view.Silos.FirstOrDefault(s => s.Id == silo) is { Id: > 0 } sv ? Ballistic.Range(sv.At, p) : 0f;
            _aimInRange = silo != 0;
            r = _launchWarhead == 1 ? 300f : 700f;
        }
        else if (_aimMode == AimMode.Drone)
        {
            (_aimRange, _aimInRange, r) = (0f, true, 300f);
        }
        else if (_aimMode == AimMode.Strike)
        {
            var caller = _snapshot?.Characters.FirstOrDefault(c => c.Id == _aimThrower);
            if (caller is null || !view.Riders.Contains(_aimThrower)) { CancelAim(); return; }   // they got out
            _aimRange = Vector2.Distance(new Vector2(p.X, p.Z), new Vector2(caller.Position.X, caller.Position.Z));
            _aimInRange = StrikePilot.Near(caller.Position, p);
            r = StrikePilot.Safe((StrikeKind)_strikeKind);   // with your people inside this ring it holds its fire
        }
        else if (_aimMode == AimMode.Gun)
        {
            var m = view.Mounts.FirstOrDefault(x => x.Id == _aimGun);
            if (m.Id != _aimGun || GunSpec.Of(m.Kind) is not { } g) { CancelAim(); return; }
            _aimRange = Vector2.Distance(new Vector2(p.X, p.Z), new Vector2(m.At.X, m.At.Z));
            _aimInRange = _aimRange >= g.MinRange && _aimRange <= g.MaxRange;
            r = g.Shell.BlastRadius;
        }
        else if (_aimMode == AimMode.Eye)
        {
            var thrower = _snapshot?.Characters.FirstOrDefault(c => c.Id == _aimThrower);
            _aimRange = thrower is not null ? Vector2.Distance(new Vector2(p.X, p.Z), new Vector2(thrower.Position.X, thrower.Position.Z)) : 0f;
            _aimInRange = true;   // within 75 m = character throws beacon; farther = direct orbital lock-on!
            r = OrbitalEye.PreviewRadius(_aimEyeKind);
        }
        else if (_aimMode == AimMode.Rpg)
        {
            var shooter = _snapshot?.Characters.FirstOrDefault(c => c.Id == _aimThrower);
            _aimRange = shooter is not null ? Vector2.Distance(new Vector2(p.X, p.Z), new Vector2(shooter.Position.X, shooter.Position.Z)) : 0f;
            _aimInRange = _aimRange <= 1600f;
            r = 60f;
        }
        else if (_aimMode == AimMode.Smoke)
        {
            var thrower = _snapshot?.Characters.FirstOrDefault(c => c.Id == _aimThrower);
            _aimRange = thrower is not null ? Vector2.Distance(new Vector2(p.X, p.Z), new Vector2(thrower.Position.X, thrower.Position.Z)) : 0f;
            _aimInRange = true;
            r = SmokeClouds.CloudRadius;
        }
        else if (_aimMode == AimMode.Rail)
        {
            _aimRange = 0f;
            _aimInRange = true;
            if (!_overPanel) RailFrame(view, p);
            if (!f.UiVisible) HiddenClicks(f); else (_f7AimLmb, _f7AimRmb) = (false, false);
            return;
        }
        else
        {
            var bh = view.Behemoths.FirstOrDefault(b => _aimBehemothId == 0 || b.Id == _aimBehemothId);
            if (bh.Id == 0) { CancelAim(); return; }
            _aimRange = Vector2.Distance(new Vector2(p.X, p.Z), new Vector2(bh.Pos.X, bh.Pos.Z));
            _aimInRange = true;
            r = _aimBehemothVerb switch { "strike" => 320f, "laser" => 150f, "palm" => 70f, "wp" => 420f, "fire" => 95f, _ => 55f };
        }
        // the blast's own ring, and a marker ring that grows with the distance from the eye (about 1/25 of it) so the spot reads from afar
        float far = Vector3.Distance(f.CameraEye, p), mark = Math.Max(r * 1.6f, far / 25f);
        var mesh = _aimMode == AimMode.Eye ? AimRingFar : _aimInRange ? AimRing : AimRingFar;
        context.Meshes.Draw("aimring", [new ModMesh(mesh, Matrix4x4.CreateScale(r, 1, r) * Matrix4x4.CreateTranslation(p + new Vector3(0, 2f, 0))),
                                        new ModMesh(mesh, Matrix4x4.CreateScale(mark, 1, mark) * Matrix4x4.CreateTranslation(p + new Vector3(0, 2f, 0)))]);
        Counters.Add("draw.aimring");

        // F7 HUD-hidden direct fire/cancel: UiHost.ArrangeHudHidden doesn't route clicks to AimClick while HUD is hidden
        if (!f.UiVisible) HiddenClicks(f);
        else
        {
            _f7AimLmb = false;
            _f7AimRmb = false;
        }
    }

    void HiddenClicks(ModFrame f)
    {
        {
            bool lmb = f.Held(global::Meitou.Game.Host.Input.MouseButton.Left);
            bool rmb = f.Held(global::Meitou.Game.Host.Input.MouseButton.Right);
            if (_aimWaitRelease)
            {
                if (!lmb) _aimWaitRelease = false;
            }
            else if (rmb && !_f7AimRmb)
            {
                CancelAim();
            }
            else if (lmb && !_f7AimLmb && !(AimKeepsPanel && Dock?.Over(f) == true))
            {
                if (_aimMode == AimMode.Place) PlacePress(); else ConfirmAimClick();
            }
            _f7AimLmb = lmb;
            _f7AimRmb = rmb;
        }
    }

    static readonly System.Reflection.MethodInfo? s_movePoint = typeof(ModFrame).GetMethod("MovePoint", [typeof(Vector2)]);

    /// <summary>ModFrame.MovePoint (the ground a right click would send someone to; newer Meitou than 0.25.0), found by name so the mod still loads without it.</summary>
    static Vector3? MovePoint(ModFrame f)
    {
        try { return s_movePoint?.Invoke(f, [f.Pointer]) as Vector3?; }
        catch { return null; }
    }

    public const string AimRing = "pza_aim_ring.mesh", AimRingFar = "pza_aim_ring_far.mesh", PlaceRing = "pza_place_ring.mesh", PlaceArrow = "pza_place_arrow.mesh";

    /// <summary>The overlay while aiming (and live Helldivers-style Eye beacon countdown callout at top-center).</summary>
    public global::Meitou.Game.Ui.UiNode AimNode(global::Meitou.Game.Ui.UiFrameContext c, string action)
    {
        const string id = "pza.aircombat.aim";
        var beacons = _last?.Eye.Beacons ?? [];
        if (_aimMode == AimMode.None && beacons.Length == 0)
            return new global::Meitou.Game.Ui.UiNode(id) { Pickable = false };

        var root = _aimMode != AimMode.None
            ? new global::Meitou.Game.Ui.UiNode(id) { Pickable = true, ShowWithHudHidden = true, Action = action, Pointer = global::Meitou.Game.Ui.UiPointerEvents.Buttons | global::Meitou.Game.Ui.UiPointerEvents.Release }
            : new global::Meitou.Game.Ui.UiNode(id) { Pickable = false, ShowWithHudHidden = true };

        if (_aimMode != AimMode.None)
        {
            string help, more = "";
            if (_aimMode == AimMode.Place)
            {
                bool turns = PlaceRule.Turns(_placeKind);
                help = context.Tr(turns ? "{1}: click to place it as you see it, or hold and drag" : "{1}: click to place", context.Tr(FoundryDock.Title(_placeKind)));
                if (PlaceRule.IsRunway(_placeKind) && _runwayFit != RunwayFit.Fits) help = context.Tr(Runways.Why(_runwayFit));
                string turn = turns && _turnHelp.Length > 0 ? context.Tr("{1}: turn it", _turnHelp) + "      " : "";
                more = turn + (PlaceRule.IsLoop(_placeKind) ? context.Tr("Right-click: stop") : context.Tr("Shift+click: place more      Right-click: stop"));
            }
            else if (_aimMode == AimMode.Missile)
            {
                bool close = false;
                bool any = _last is { } lv && _aimPoint is { } mp && (ReadySilo(lv, mp, out close) != 0 || close);
                help = _aimPoint is null ? context.Tr("Point at the ground to hit it")
                    : _aimInRange ? context.Tr("Click to launch at this spot, {1} m off", (_aimRange / 10).ToString("0"))
                    : any ? context.Tr("Too close: a missile flies at least {1} m", (Ballistic.MinRange / 10).ToString("0")) : context.Tr("No silo is ready");
                more = context.Tr("Right-click: stop");
            }
            else if (_aimMode == AimMode.Drone)
            {
                help = context.Tr("Click where the drone should circle");
                more = context.Tr("Right-click: stop");
            }
            else if (_aimMode == AimMode.Strike)
            {
                help = _aimPoint is null || _aimInRange ? context.Tr("Air strike, {1}: click the spot", context.Tr(StrikeNames[_strikeKind]).ToLowerInvariant())
                    : context.Tr("Too far: {1} m off, at most {2} m", (_aimRange / 10).ToString("0"), (StrikePilot.Reach / 10).ToString("0"));
                more = context.Tr("Keep your people out of the ring      Right-click: stop");
            }
            else if (_aimMode == AimMode.Rail)
            {
                help = context.Tr(_railDoes switch
                {
                    RailClick.Pick => "Click this end to build on from it", RailClick.Close => "Click to close the loop", RailClick.TooNear => "Too short: point further away",
                    RailClick.Closed => "The track is a closed loop. Clear it to lay another", RailClick.Full => "The track is as long as it gets",
                    _ => (_last?.RailNodes.Length ?? 0) == 0 ? "Click where the track starts" : "Click to lay the track you see",
                });
                more = context.Tr("Right-click: stop");
            }
            else if (_aimMode == AimMode.Eye)
            {
                bool willThrow = !_aimThrower.IsNone && _aimRange <= OrbitalEye.MaxThrowRange;
                help = _aimPoint is null
                    ? $"THE EYE: Point at the ground for {OrbitalEye.Name(_aimEyeKind)} (right-click to cancel)"
                    : willThrow
                        ? $"THE EYE: Click to THROW {OrbitalEye.Name(_aimEyeKind)} beacon ({_aimRange / 10:0} m) — right-click to cancel"
                        : $"THE EYE: Click to LOCK {OrbitalEye.Name(_aimEyeKind)} from orbit ({_aimRange / 10:0} m) — right-click to cancel";
            }
            else if (_aimMode == AimMode.Rpg)
            {
                help = _aimPoint is null
                    ? "SCRAP RPG: Point at a target to fire anti-armor rocket (right-click to cancel)"
                    : _aimInRange
                        ? $"SCRAP RPG: Click to FIRE ({_aimRange / 10:0} m) — watch backblast! (right-click to cancel)"
                        : $"SCRAP RPG: Out of range ({_aimRange / 10:0} m, max 160 m) — right-click to cancel";
            }
            else if (_aimMode == AimMode.Smoke)
            {
                string cname = SmokeClouds.ColorName(_aimSmokeColor).ToUpperInvariant();
                help = _aimPoint is null
                    ? $"SMOKE ({cname}): Point at the ground to throw grenade (right-click to cancel)"
                    : $"SMOKE ({cname}): Click to THROW ({_aimRange / 10:0} m) — right-click to cancel";
            }
            else if (_aimMode == AimMode.Behemoth)
            {
                string act = _aimBehemothVerb switch { "walk" => "WALK HERE", "fire" => "PALM ROCKETS", "strike" => "MIRV STRIKE", "laser" => "LASER SWEEP", "palm" => "LIGHTNING PALM", "wp" => "WHITE PHOSPHORUS", _ => _aimBehemothVerb.ToUpperInvariant() };
                help = _aimPoint is null
                    ? $"STOBE: Point at the ground for {act} (right-click to cancel)"
                    : $"STOBE: Click for {act}, {_aimRange / 10:0} m off (right-click to cancel)";
            }
            else
            {
                help = _aimPoint is null ? context.Tr("Point at the ground to shell it (right-click to cancel)")
                    : _aimInRange ? context.Tr("Click to shell this spot, {1} m off (right-click to cancel)", (_aimRange / 10).ToString("0"))
                    : context.Tr("Out of range: {1} m off (right-click to cancel)", (_aimRange / 10).ToString("0"));
            }
            if (more.Length > 0) FoundryCrt.Banner(root, c, id + ".help", help, more, !AirSettings.Now.PlainPanel, _aimMode is AimMode.Missile or AimMode.Strike && !_aimInRange && _aimPoint is not null);
            var size = c.Measure(help);
            if (more.Length == 0) root.Children.Add(new global::Meitou.Game.Ui.UiNode(id + ".help", global::Meitou.Game.Ui.UiNodeKind.Label)
            {
                Text = help, Pickable = false,
                TextColour = _aimMode == AimMode.Eye ? new Vector4(1f, 0.42f, 0.22f, 1f)
                           : _aimInRange || _aimPoint is null ? new Vector4(1f, 0.85f, 0.3f, 1f) : new Vector4(1f, 0.35f, 0.25f, 1f),
                Placement = new global::Meitou.Game.Ui.UiPlacement(size.X + 8, size.Y + 4, (c.Viewport.Width - size.X) / 2, 90),
            });
        }

        // Live Helldivers-style Stratagem Beacon ETA banners
        float by = _aimMode != AimMode.None ? 124f : 72f;
        for (int i = 0; i < beacons.Length && i < 3; i++)
        {
            var b = beacons[i];
            string txt = b.InFlight
                ? $"THE EYE: {OrbitalEye.Name(b.Kind).ToUpperInvariant()} — BEACON IN FLIGHT"
                : $"THE EYE: {OrbitalEye.Name(b.Kind).ToUpperInvariant()} — IMPACT IN {b.Countdown:0.0} s";
            var sz = c.Measure(txt);
            root.Children.Add(new global::Meitou.Game.Ui.UiNode($"{id}.eye{i}", global::Meitou.Game.Ui.UiNodeKind.Label)
            {
                Text = txt, Pickable = false,
                TextColour = new Vector4(1f, 0.32f, 0.18f, 1f),
                Placement = new global::Meitou.Game.Ui.UiPlacement(sz.X + 10, sz.Y + 4, (c.Viewport.Width - sz.X) / 2, by),
            });
            by += sz.Y + 8f;
        }
        return root;
    }

    /// <summary>0.17.14: the drone feed's overlay: the readouts (top left), the last thing that happened, and the hint strip (bottom); it takes
    /// the clicks while the feed is open.</summary>
    public global::Meitou.Game.Ui.UiNode FeedNode(global::Meitou.Game.Ui.UiFrameContext c, string action)
    {
        const string id = "pza.aircombat.feed";
        if (!DroneFeed.Active) return new global::Meitou.Game.Ui.UiNode(id) { Pickable = false };
        var root = new global::Meitou.Game.Ui.UiNode(id) { Pickable = true, Action = action, Pointer = global::Meitou.Game.Ui.UiPointerEvents.Buttons };
        var green = new Vector4(0.75f, 1f, 0.75f, 1f);
        void Label(string key, string text, float x, float y, Vector4 colour)
        {
            var size = c.Measure(text);
            root.Children.Add(new global::Meitou.Game.Ui.UiNode(id + "." + key, global::Meitou.Game.Ui.UiNodeKind.Label)
            {
                Text = text, Pickable = false, TextColour = colour, Placement = new global::Meitou.Game.Ui.UiPlacement(size.X + 8, size.Y + 4, x, y),
            });
        }
        var hudSize = c.Measure(DroneFeed.HudText);
        Label("hud", DroneFeed.HudText, 28, 28, green);
        if (DroneFeed.Note.Length > 0) Label("note", DroneFeed.Note, 28, 28 + hudSize.Y + 14, new Vector4(1f, 0.85f, 0.3f, 1f));
        var hints = context.Tr(DroneFeed.Hints());
        var hs = c.Measure(hints);
        Label("hints", hints, (c.Viewport.Width - hs.X) / 2, 56, green);
        return root;
    }

    /// <summary>0.17.14: the feed's click: left fires, right switches the guidance.</summary>
    public void FeedClick(global::Meitou.Game.Ui.UiActionContext a)
    {
        if (!DroneFeed.Active || a.Kind != global::Meitou.Game.Ui.UiEventKind.Press) return;
        DroneFeed.Click(a.Button == global::Meitou.Game.Host.Input.MouseButton.Right, context.Tick, c => context.Enqueue(c));
    }

    /// <summary>The overlay's click: left on a ground point executes the gun / Eye / Stobe order, right cancels.</summary>
    public void AimClick(global::Meitou.Game.Ui.UiActionContext a)
    {
        if (_aimMode == AimMode.Place && a.Kind == global::Meitou.Game.Ui.UiEventKind.Release) { PlaceDone(); return; }
        if (_aimMode == AimMode.None || a.Kind != global::Meitou.Game.Ui.UiEventKind.Press) return;
        if (a.Button == global::Meitou.Game.Host.Input.MouseButton.Right)
        {
            CancelAim();
            return;
        }
        if (_overPanel) { Counters.Add("aim.click_on_panel"); return; }   // the panel's own blank parts: nothing goes down behind it
        if (a.Button != global::Meitou.Game.Host.Input.MouseButton.Left) Counters.Add("aim.click_other_button");
        if (_aimMode == AimMode.Place) PlacePress(); else ConfirmAimClick();
    }

    bool _overPanel;

    void ConfirmAimClick()
    {
        if (_aimPoint is not { } p || !_aimInRange || _aimSend is null || _aimTick is null)
        {
            Counters.Add("aim.click_refused");
            string why = _aimPoint is null ? "no_ground" : !_aimInRange ? "out_of_range" : _aimSend is null || _aimTick is null ? "no_sender" : "other";
            Counters.Add("aim.refused." + why);
            Log.Line($"aim: click refused ({why}): point {(_aimPoint is { } q ? AirSystem.V(q) : "none")}, {_aimRange / 10:0} m");
            return;
        }
        if (_aimMode == AimMode.Missile)
        {
            int silo = _last is { } lv ? ReadySilo(lv, p, out _) : 0;
            int mid = silo == 0 ? 0 : _launchWarhead switch { 1 => MissileApi.LaunchGas(silo, p), 2 => MissileApi.LaunchMirv(silo, p), _ => MissileApi.Launch(silo, p) };
            Counters.Add(mid > 0 ? "aim.launch" : "aim.launch_refused");
            Log.Line($"aim: silo {silo}, warhead {_launchWarhead}, at {AirSystem.V(p)}: {(mid > 0 ? "missile " + mid : "refused")}");
        }
        else if (_aimMode == AimMode.Drone)
        {
            _aimSend(new DroneCommand(_aimDrone == 0 ? "launch" : "move", _aimDrone, p, _aimThrower) { Tick = _aimTick() + 1 });
            Counters.Add(_aimDrone == 0 ? "aim.drone_launch" : "aim.drone_move");
        }
        else if (_aimMode == AimMode.Strike)
        {
            _aimSend(new PlaneCommand("strike", 0, _aimThrower) { Tick = _aimTick() + 1, Kind = _strikeKind, Aim = p });
            Counters.Add("aim.strike");
            Log.Line($"aim: air strike {(StrikeKind)_strikeKind} at {AirSystem.V(p)}, {_aimRange / 10:0} m off");
        }
        else if (_aimMode == AimMode.Eye)
        {
            bool doThrow = !_aimThrower.IsNone && _aimRange <= OrbitalEye.MaxThrowRange;
            _aimSend(new EyeCommand(doThrow ? "throw" : "call", _aimEyeKind, new Vector3(p.X, float.NaN, p.Z), _aimThrower) { Tick = _aimTick() + 1 });
            Dock?.RecordCue($"eye {_aimEyeKind.ToString().ToLowerInvariant()} {p.X / 10:0} {p.Z / 10:0}");
            Counters.Add("aim.eye");
            Log.Line($"aim: The Eye {OrbitalEye.Name(_aimEyeKind)} {(doThrow ? "thrown" : "called")} at {AirSystem.V(p)}");
        }
        else if (_aimMode == AimMode.Rpg)
        {
            _aimSend(new RpgCommand(new Vector3(p.X, p.Y + 12f, p.Z), _aimThrower) { Tick = _aimTick() + 1 });
            var sh = _snapshot?.Characters.FirstOrDefault(c => c.Id == _aimThrower);
            if (sh is not null)
            {
                var d = new Vector3(p.X, p.Y + 12f, p.Z) - (sh.Position + new Vector3(0f, 14.8f, 0f));
                _rpgLingerShooter = _aimThrower;
                _rpgLingerDir = d.LengthSquared() > 1f ? Vector3.Normalize(d) : new Vector3(MathF.Sin(sh.Yaw), 0f, MathF.Cos(sh.Yaw));
                _rpgLingerAt = _now;
            }
            Counters.Add("aim.rpg");
            Log.Line($"aim: Scrap RPG fired at {AirSystem.V(p)}");
        }
        else if (_aimMode == AimMode.Smoke)
        {
            _aimSend(new SmokeCommand("throw", new Vector3(p.X, float.NaN, p.Z), _aimSmokeColor, _aimThrower) { Tick = _aimTick() + 1 });
            Counters.Add("aim.smoke");
            Log.Line($"aim: {SmokeClouds.ColorName(_aimSmokeColor)} smoke thrown at {AirSystem.V(p)}");
        }
        else if (_aimMode == AimMode.Rail)
        {
            var (does, end) = RailPath.Click(_last?.RailNodes ?? [], _last?.RailLoop ?? false, _railEnd, p, Raillines.MaxNodes);
            Counters.Add("aim.rail_" + does.ToString().ToLowerInvariant());
            if (does is RailClick.Lay or RailClick.Close or RailClick.Pick) _railEnd = end;
            if (does is RailClick.Lay or RailClick.Close)
            {
                _aimSend(new RailCommand("add_node", new Vector3(p.X, float.NaN, p.Z)) { End = end, Tick = _aimTick() + 1 });
                Counters.Add("aim.rail");
            }
            Log.Line($"aim: track {does} ({end} end) at {AirSystem.V(p)}");
            if (does == RailClick.Close) EndAim();
            return;   // 0.30.0: the next node; a right-click stops
        }
        else if (_aimMode == AimMode.Behemoth)
        {
            _aimSend(new BehemothCommand(_aimBehemothVerb, _aimBehemothId, new Vector3(p.X, float.NaN, p.Z)) { Tick = _aimTick() + 1 });
            Dock?.RecordCue($"{_aimBehemothVerb} {p.X / 10:0} {p.Z / 10:0}");
            Counters.Add("aim.behemoth." + _aimBehemothVerb);
            Log.Line($"aim: behemoth {_aimBehemothId} {_aimBehemothVerb} at {AirSystem.V(p)}");
        }
        else
        {
            _aimSend(new MountCommand("spot", _aimGun, new Vector3(p.X, float.NaN, p.Z)) { Tick = _aimTick() + 1 });
            Counters.Add("aim.spot");
            Log.Line($"aim: gun {_aimGun} ordered onto {AirSystem.V(p)} ({_aimRange / 10:0} m)");
        }
        EndAim();
    }

    // ------------------------------------------------------------------------------------------------ catapult (0.5)

    /// <summary>Seconds the arm takes to whip up to the crossbar, and how long it stays there before the crew starts winding it down.</summary>
    public const float ArmThrow = 0.25f, ArmHold = 0.6f;

    /// <summary>
    /// The catapult's arm at <paramref name="age"/> s after a throw (radians, CatapultRig: 0 lying back, Rest wound down, Strike against the
    /// crossbar): it whips up from Rest to Strike in ArmThrow s (quadratic: it speeds up as the torsion lets go), stays at the crossbar for
    /// ArmHold s, then the crew winds it down at an even rate, back at Rest by 80% of the reload. Never thrown, or a bad age: at Rest.
    /// </summary>
    public static float ArmAngle(float age, float reload)
    {
        float rest = CatapultRig.Rest, strike = CatapultRig.Strike;
        if (!float.IsFinite(age) || age < 0) return rest;
        if (age < ArmThrow) { float u = age / ArmThrow; return rest + (strike - rest) * u * u; }
        float down = MathF.Max(ArmThrow + ArmHold + 0.1f, 0.8f * reload);
        if (age < ArmThrow + ArmHold) return strike;
        if (age < down) return strike - (strike - rest) * (age - ArmThrow - ArmHold) / (down - ArmThrow - ArmHold);
        return rest;
    }

    /// <summary>The arm's direction in the cart's frame at <paramref name="angle"/>: its mesh lies along -Z, CreateRotationX raises it.</summary>
    public static Vector3 ArmDir(float angle) => new(0f, MathF.Sin(angle), -MathF.Cos(angle));

    /// <summary>The catapult's parts for a cart at <paramref name="at"/> turned to <paramref name="yaw"/>: the cart, then the arm about its
    /// axle at <paramref name="arm"/> radians. Pure (the fuzz checks it).</summary>
    public static Matrix4x4[] CatapultPose(Vector3 at, float yaw, float arm)
    {
        var turn = Matrix4x4.CreateRotationY(yaw) * Matrix4x4.CreateTranslation(at);
        return [turn, Matrix4x4.CreateRotationX(arm) * Matrix4x4.CreateTranslation(CatapultRig.Axle) * turn];
    }

    // ------------------------------------------------------------------------------------------------ IEDs and mines

    /// <summary>An IED's look (Meshy models from PZA's sheets, tools/art/glb_to_ogre.py): a pressure plate is the buried one (a sand
    /// mound with the hinged plate on top, 1.4 m across, sunk a little so it meets the ground); a timer or a charge on command is the keg
    /// (0.6 m). Mines are buried: not drawn.</summary>
    public const string IedKegMesh = "pza_ied_keg.mesh", IedBuriedMesh = "pza_ied_buried.mesh";

    /// <summary>0.12.0: the timer charges that have beeped their last seconds (the user's countdown clip, 1.85 s long).</summary>
    readonly HashSet<int> _beeped = [];
    const float BeepLead = 1.85f;

    void Charges(AirView view)
    {
        foreach (var c in view.Charges)
        {
            if (c.Kind == Trigger.Timer && c.Timer - c.Age is var left && left > 0 && left <= BeepLead && _beeped.Add(c.Id))
            {
                var (at, volume) = PlaceSound(c.At, 0.8f);
                Counters.Add(context.PostSound("sounds/countdown_beeps.wav", EffectAnchor.At(at), volume) ? "sound.countdown" : "sound.wav_failed");
            }
        }
        if (_beeped.Count > 0) _beeped.RemoveWhere(id => !view.Charges.Any(c => c.Id == id));
        List<ModMesh>? mineDraw = null;
        foreach (var c in view.Charges)
        {
            if (c.Mine)
            {
                if (!AirMath.Ok(c.At)) continue;
                mineDraw ??= new List<ModMesh>(16);
                mineDraw.Add(new ModMesh("pza_mine.mesh", Matrix4x4.CreateRotationY(c.Id * 1.9f) * Matrix4x4.CreateTranslation(c.At)));
                Counters.Add("draw.mine");
                continue;
            }
            if (c.Vest) continue;   // worn Tactical IED Vest is already drawn by the character's armour slot, never float a keg in their body
            if (c.Carried)
            {
                // strapped (E8): the keg rides the animal's back, a little smaller, turned with it
                context.Meshes.Draw($"ied{c.Id}", [new ModMesh(IedKegMesh, Matrix4x4.CreateScale(0.75f) * Matrix4x4.CreateRotationY(c.Yaw) * Matrix4x4.CreateTranslation(c.At - new Vector3(0, 2f, 0)))]);
                Counters.Add("draw.ied_strapped");
                continue;
            }
            bool buried = c.Kind == Trigger.Pressure;
            var at = c.At - new Vector3(0, buried ? 1.2f : 0.3f, 0);
            context.Meshes.Draw($"ied{c.Id}", [new ModMesh(buried ? IedBuriedMesh : IedKegMesh, Matrix4x4.CreateRotationY(c.Id * 2.4f) * Matrix4x4.CreateTranslation(at))]);
            Counters.Add("draw.ied");
        }
        if (mineDraw is { Count: > 0 })
            context.Meshes.Draw("mines", [.. mineDraw]);
    }

    static bool Ray(UiPickContext pick, Vector3 centre, float radius, out float t)
    {
        var oc = pick.Origin - centre;
        float b = Vector3.Dot(oc, pick.Direction), c = Vector3.Dot(oc, oc) - radius * radius, disc = b * b - c;
        t = disc < 0 ? -1 : -b - MathF.Sqrt(disc);
        return t >= 0 && !pick.Obscured(t);
    }

    /// <summary>The nearest mount along a pick's ray (a 3 m sphere round its middle), for the right-click menu and selection.</summary>
    public UiWorldObject? Pick(UiPickContext pick)
    {
        if (_last is not { } view) return null;
        UiWorldObject? best = null;
        foreach (var m in view.Mounts)
        {
            if (m.OnWall) continue;            // the game's own building: its own click, menu and panel
            if (!m.Hauler.IsNone) continue;   // a carried gun is not clicked: the click is the carrier's
            var centre = m.At + new Vector3(0, 15, 0);
            var oc = pick.Origin - centre;
            float b = Vector3.Dot(oc, pick.Direction), c = Vector3.Dot(oc, oc) - 30f * 30f, disc = b * b - c;
            if (disc < 0) continue;
            float t = -b - MathF.Sqrt(disc);
            if (t < 0 || (best is not null && t >= best.T) || pick.Obscured(t)) continue;
            best = new UiWorldObject($"mount{m.Id}", GunTitle(m), centre, t);
        }
        foreach (var ch in view.Charges)
        {
            var centre = ch.At + new Vector3(0, ch.Mine ? 1.5f : 3f, 0);
            if (!Ray(pick, centre, ch.Mine ? 4.5f : 6f, out float t) || (best is not null && t >= best.T)) continue;
            best = new UiWorldObject($"ied{ch.Id}", ch.Mine ? $"Landmine {ch.Id}" : context.Tr("IED {1}", ch.Id), centre, t);
        }
        return best;
    }

    /// <summary>A selected mount's panel: gunner, target, shots, the burst chance and the reload.</summary>
    public UiObjectPanel? Panel(string id)
    {
        if (id.StartsWith("ied", StringComparison.Ordinal) && int.TryParse(id[3..], out int ied) && _last is { } v)
        {
            foreach (var ch in v.Charges)
            {
                if (ch.Id != ied) continue;
                string how = ch.Kind switch
                {
                    Trigger.Pressure => context.Tr("Pressure plate (goes off under anyone)"),
                    Trigger.Timer => context.Tr("Timer: {1} s left", MathF.Max(0, ch.Timer - ch.Age).ToString("0")),
                    Trigger.Proximity => context.Tr("Proximity: goes when an enemy is within {1} m", (ChargeSpec.Ied.ProximityRadius / 10).ToString("0")),
                    _ => context.Tr("On command"),
                };
                return new UiObjectPanel(context.Tr("IED {1}", ch.Id))
                {
                    Lines = [(context.Tr("Trigger"), how), (context.Tr("Blast"), $"{(_last?.BigCharges != false ? ChargeSpec.IedBig : ChargeSpec.Ied).BlastRadius / 10:0} m"),
                             (context.Tr("Where"), ch.Carried ? context.Tr("strapped to an animal") : context.Tr("on the ground"))],
                    Status = ch.Kind == Trigger.Command ? context.Tr("Waiting") : ch.Live ? context.Tr("Armed") : context.Tr("Arming"),
                    Bad = ch.Live,
                };
            }
            return null;
        }
        if (_last is not { } view || !id.StartsWith("mount", StringComparison.Ordinal) || !int.TryParse(id[5..], out int n)) return null;
        foreach (var m in view.Mounts)
        {
            if (m.Id != n) continue;
            bool manned = !m.Gunner.IsNone;
            return new UiObjectPanel(GunTitle(m))
            {
                Lines =
                [
                    (context.Tr("Gunner"), manned ? $"c:{m.Gunner.Slot}.{m.Gunner.Generation}" : context.Tr("none")),
                    (context.Tr("Target"), m.HasSpot ? context.Tr("shelling a spot {1} m off", (Vector3.Distance(m.Spot, m.At) / 10).ToString("0"))
                        : m.Target.Length > 0 ? m.Target : m.Kind == GunKind.Flak && !view.FlakGround ? context.Tr("no flyer in range") : context.Tr("no enemy in range")),
                    (context.Tr("Hit chance"), $"{m.Chance * 100:0}%"),
                    (context.Tr("Shots fired"), m.Fired.ToString()),
                ],
                Status = manned ? context.Tr("Manned") : context.Tr("Unmanned"),
                Bad = !manned,
                Condition = new UiConditionRow(context.Tr("Reload"), 1f - Math.Clamp(m.Reload / (GunSpec.Of(m.Kind)?.Reload ?? global::PZA.AirCombat.Meitou.Mounts.Reload), 0f, 1f),
                    $"{m.Reload:0.0} s", context.Tr("Seconds to the next shell")),
            };
        }
        return null;
    }

    /// <summary>The right-click rows on a mount: man it with the first selected character, or leave it.</summary>
    /// <summary>0.17.14: the drones, turned along their flight (0.17.16: their own model).</summary>
    void DrawDrones(AirView view, AirView? before, float alpha)
    {
        foreach (var d in view.Drones)
        {
            if (!AirMath.Ok(d.At) || DroneFeed.Active && DroneFeed.DroneId == d.Id) continue;
            var at = d.At;
            if (before?.Drones.FirstOrDefault(b => b.Id == d.Id) is { Id: > 0 } b) at = Vector3.Lerp(b.At, d.At, Math.Clamp(alpha, 0f, 1f));
            var dir = d.Velocity.LengthSquared() > 1f ? d.Velocity : Vector3.UnitZ;
            context.Meshes.Draw($"drone{d.Id}", [new ModMesh(DroneMesh, Along(at, dir, DroneScale))]);
        }
        if (view.Drones.Length > 0) Counters.Add("draw.drone_frames");
    }

    // ---------------------------------------------------------------- 2026-12-25: the aircraft

    readonly Dictionary<int, float> _propellers = [];
    readonly Dictionary<int, CabinShow> _cabins = [];
    /// <summary>Each craft's folding wheels: whether they go up, and how far they are.</summary>
    readonly Dictionary<int, (bool Up, float Folded)> _wheels = [];

    readonly ReliefMap _relief = new();
    int _scopeRange;
    Vector2 _scopeForward = Vector2.UnitY;

    /// <summary>2026-12-28: the map scope of the craft flown from the seat, for ScopeShader.</summary>
    ScopeShader.Look? Scope(AirView view, in PlaneView p, Vector3 at, Quaternion turn, Cabin cabin)
    {
        if (cabin.Scope is not { } scope || !AirSettings.Now.PlaneMap || !AirMath.Ok(at)) return null;
        _scopeRange = MapScope.Range(_scopeRange, p.Above);
        float range = MapScope.Ranges[_scopeRange];
        var forward = _scopeForward = MapScope.Forward(Vector3.Transform(Vector3.UnitZ, turn), _scopeForward);
        if (_relief.Step(at, range, context.Terrain.HeightAt)) Counters.Add("scope.reliefs");
        var marks = new List<ScopeMark>(MapScope.Marks);
        void Add(Vector3 place, Vector3 way, MarkOf kind, bool pin)
        {
            if (marks.Count < MapScope.Marks && MapScope.Mark(place, way, kind, at, forward, range, pin) is { } m) marks.Add(m);
        }
        // the big things first: they are never crowded out, and beyond the edge they wait at the rim
        foreach (var b in view.Behemoths) Add(b.Pos, new(MathF.Sin(b.Yaw), 0, MathF.Cos(b.Yaw)), MarkOf.Behemoth, true);
        foreach (var s in view.Ships) Add(s.At, new(MathF.Sin(s.Yaw), 0, MathF.Cos(s.Yaw)), MarkOf.Ship, true);
        foreach (var o in view.Planes) if (o.Id != p.Id && !o.Pilot.IsNone) Add(o.At, o.Velocity, o.Faction == p.Faction ? MarkOf.Friend : MarkOf.Foe, false);
        foreach (var d in view.Dots) if (d.Kind == 1) Add(d.Position, d.Velocity, MarkOf.Missile, false);
        float c = MathF.Cos(scope.Lean), n = MathF.Sin(scope.Lean);
        Vector3 Out(Vector3 v) => Vector3.Transform(v, turn);
        return new(Out(scope.At - cabin.Eye), Out(-Vector3.UnitX), Out(new(0, c, n)), scope.Radius, at, forward, range,
            p.HealthFull > 0 ? Math.Clamp(p.Health / p.HealthFull, 0f, 1f) : 0f, _relief.Now, AirSettings.Now.PlaneMapLive, [.. marks]);
    }

    void DrawPlanes(AirView view, AirView? before, ModFrame f)
    {
        ScopeShader.Look? map = null;
        try { EachPlane(view, before, f, ref map); }
        finally { ScopeShader.Now = map; }
    }

    void EachPlane(AirView view, AirView? before, ModFrame f, ref ScopeShader.Look? map)
    {
        DrawPlaneRounds(view, f);
        if (!_planeSoundOff)
            try { (_planeSound ??= new PlaneSound(context)).Frame(view, before, f, _ear, _audioEar, _now); }
            catch (Exception e) { Log.Exception("plane sounds", e); _planeSoundOff = true; }   // the planes fly on, silent
        if (view.Planes.Length == 0) { if (_propellers.Count > 0) { _propellers.Clear(); _wheels.Clear(); } PilotPose.Publish([]); return; }
        var holds = new Dictionary<long, PilotPose.Hold>();
        foreach (var p in view.Planes)
        {
            if (!AirMath.Ok(p.At)) continue;
            var (at, turn) = FlightView.At(p, before, f.Alpha);
            var body = Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(at);
            float rate = p.Pilot.IsNone && !p.Strike ? p.Speed * 0.4f : 6f + 34f * p.Throttle;   // rad/s: slower than true, so it does not strobe
            float spin = _propellers.GetValueOrDefault(p.Id) + (f.Paused ? 0f : rate * (float)(Math.Clamp(f.Seconds, 0, 0.1) * f.Speed));
            var frame = Airframe.Of(p.Kind);
            if (frame.Heli is not null)
            {
                // a heavy rotor: it winds up and runs down over seconds, and never so fast that it seems to stand still
                float full = p.Flying ? 26f : p.Pilot.IsNone ? 0f : 14f, step = f.Paused ? 0f : (float)(Math.Clamp(f.Seconds, 0, 0.1) * f.Speed);
                float had = _rotors.TryGetValue(p.Id, out float r) ? r : full, now = had + Math.Clamp(full - had, -6f * step, 6f * step);
                _rotors[p.Id] = now;
                spin = _propellers.GetValueOrDefault(p.Id) + now * step;
            }
            _propellers[p.Id] = spin % (10 * MathF.Tau);   // ten turns: a whole number of the tail rotor's too
            var whole = FlightView.Hull(frame, at, turn);
            bool seated = FlightView.Seated && FlightView.Flies(p.Id);
            if (frame.Cabin is { } cabin && !p.Pilot.IsNone)
            {
                if (!_cabins.TryGetValue(p.Id, out var show)) _cabins[p.Id] = show = new CabinShow();
                show.Step(p, frame.Guns, FlightView.Flies(p.Id) ? FlightView.Stick() : default, f.Paused ? 0f : (float)Math.Clamp(f.Seconds, 0, 0.1));
                if (FlightView.Flies(p.Id)) context.Meshes.Draw($"cabin{p.Id}", [.. show.Pieces(cabin, p.Throttle, cabin.Scope is not null && AirSettings.Now.PlaneMap).Select(x => new ModMesh(x.Mesh, PlaneLook.Show(seated, x.At * whole, body)))]);   // ready before the seat is taken
                if (seated) map = Scope(view, p, at, turn, cabin);
                // the hands' places from the person's own root (the chair clip's, HipHeight under the hips)
                var (ahead, right) = show.Stick;
                var root = frame.Seat - new Vector3(0, Planes.HipHeight, 0);
                var drop = new Vector3(0, frame.Drop, 0) + root;
                var shown = at + Vector3.Transform(root, turn);
                holds[CarbineAimPose.DrawKeyOf(p.Pilot)] = new(cabin.LeverHold(p.Throttle) - drop, cabin.StickHold(ahead, right) - drop, shown, turn, Vector3.Transform(p.Velocity, Quaternion.Conjugate(turn)), seated);
            }
            float folded = 0f;
            if (frame.Folding.Length > 0)
            {
                bool mine = FlightView.Flies(p.Id), known = _wheels.TryGetValue(p.Id, out var w);
                bool up = p.Flying && mine && FlightView.WheelsSet is { } set ? set
                    : Wheels.Folded(w.Up, p.Flying, p.Above, p.Velocity.Y / Planes.U, p.Speed, (float)frame.Spec.Stall(), p.Throttle);
                folded = known ? Wheels.Move(w.Folded, up, p.Flying, f.Paused ? 0f : (float)(Math.Clamp(f.Seconds, 0, 0.1) * f.Speed)) : up ? 1f : 0f;
                if (known && up != w.Up) Counters.Add(up ? "draw.wheels_up" : "draw.wheels_down");
                _wheels[p.Id] = (up, folded);
                if (mine) FlightView.WheelsUp = up;
            }
            context.Meshes.Draw($"plane{p.Id}", PlaneLook.Parts(frame, p, seated, folded, spin, whole, body, MissileMesh, HowShellMesh, FlightView.GunTurn(p, before, f.Alpha)));
            // rotor/jet downwash & low-pass sand kickup (particles + swirling wisps; paired with volumetric haze in PlaneWashHazes)
            if (p.Hovering && p.Above < (frame.Heli is null ? 24f : 36f) && _now - _jetDust.GetValueOrDefault(p.Id, -1) > 0.14)
            {
                _jetDust[p.Id] = _now;
                float ceiling = frame.Heli is null ? 24f : 36f;
                float k = Math.Clamp(1f - p.Above / ceiling, 0.15f, 1f);
                var under = at with { Y = p.Ground };
                string gd = GroundDust.At(context, under);
                float ringR = (frame.Heli is null ? 45f : 75f) * (0.6f + 0.5f * k);
                float ang = (float)(_now * 4.5 + p.Id * 2.1);
                for (int r = 0; r < 2; r++)
                {
                    float a = ang + r * MathF.PI;
                    var spot = under + new Vector3(MathF.Cos(a) * ringR, 0f, MathF.Sin(a) * ringR);
                    Layer(gd, spot, 1.0f, (frame.Heli is null ? 1.1f : 1.9f) * (0.5f + 0.6f * k), true);
                }
                Layer("DustKick_Wisps", under, 1.2f, (frame.Heli is null ? 1.3f : 2.2f) * k, true);
            }
            else if (p.Flying && !p.Hovering && p.Above < 28f && p.Speed > 25f && _now - _jetDust.GetValueOrDefault(p.Id, -1) > 0.12)
            {
                _jetDust[p.Id] = _now;
                float k = Math.Clamp(1f - p.Above / 28f, 0.15f, 1f) * Math.Clamp((p.Speed - 20f) / 60f, 0.35f, 1.35f);
                var flatVel = new Vector3(p.Velocity.X, 0f, p.Velocity.Z);
                var back = flatVel.LengthSquared() > 1f ? -Vector3.Normalize(flatVel) : -Vector3.Transform(Vector3.UnitZ, turn) with { Y = 0f };
                var under = at with { Y = p.Ground } + back * 45f;
                string gd = GroundDust.At(context, under);
                Layer(gd, under, 1.1f, 2.0f * k, true);
                Layer("DustKick_Wisps", under, 1.3f, 2.4f * k, true);
            }
            // wingtip air-cutting vapor ribbons at high speed or high-G pulls
            if (p.Flying && !p.Hovering && frame.Boxes.Length > 1 && !f.Paused)
            {
                float vK = Math.Clamp((p.Speed - 65f) / 115f, 0f, 1f);
                float gK = Math.Clamp((MathF.Abs(p.Load) - 1.8f) / 3.5f, 0f, 1f);
                float trailAlpha = Math.Clamp(vK * 0.55f + gK * 0.75f, 0f, 0.92f);
                if (trailAlpha > 0.05f)
                {
                    var wb = frame.Boxes[1];
                    float tipX = wb.Half.X * 0.96f, tipY = wb.Centre.Y, tipZ = wb.Centre.Z - wb.Half.Z * 0.65f;
                    var tipL = at + Vector3.Transform(new Vector3(tipX, tipY, tipZ), turn);
                    var tipR = at + Vector3.Transform(new Vector3(-tipX, tipY, tipZ), turn);
                    if (!_wingTrails.TryGetValue(p.Id, out var q)) _wingTrails[p.Id] = q = (new(16), new(16));
                    if (q.Left.Count > 0 && Vector3.DistanceSquared(q.Left[^1], tipL) > 350f * 350f) { q.Left.Clear(); q.Right.Clear(); }
                    if (q.Left.Count == 0 || Vector3.DistanceSquared(q.Left[^1], tipL) > 16f)
                    {
                        q.Left.Add(tipL);
                        q.Right.Add(tipR);
                        if (q.Left.Count > 14) { q.Left.RemoveAt(0); q.Right.RemoveAt(0); }
                    }
                    DrawWingRibbon(q.Left, tipL, trailAlpha);
                    DrawWingRibbon(q.Right, tipR, trailAlpha);
                }
                else _wingTrails.Remove(p.Id);
            }
            else if (!p.Flying || p.Hovering) _wingTrails.Remove(p.Id);
        }
        if (_cabins.Count > 0) foreach (int id in _cabins.Keys.Where(k => !view.Planes.Any(p => p.Id == k)).ToList()) _cabins.Remove(id);
        if (_wingTrails.Count > 0) foreach (int id in _wingTrails.Keys.Where(k => !view.Planes.Any(p => p.Id == k)).ToList()) _wingTrails.Remove(id);
        PilotPose.Publish(holds);
        Counters.Add("draw.plane_frames");
        MuzzleFlashes(view, before, f);
    }

    /// <summary>How many shots' time each craft's guns (and its tail gun, the negative number) have been firing.</summary>
    readonly Dictionary<int, double> _flashes = [];
    /// <summary>How fast each helicopter's rotor turns (rad/s).</summary>
    readonly Dictionary<int, float> _rotors = [];

    /// <summary>The muzzle flashes: two short streaks at each firing gun, moving with the craft, bright for the first third of the time between two shots.</summary>
    void MuzzleFlashes(AirView view, AirView? before, ModFrame f)
    {
        foreach (var p in view.Planes)
        {
            var frame = Airframe.Of(p.Kind);
            for (int side = 0; side < 2; side++)
            {
                var guns = side == 0 ? frame.Guns : frame.Rear?.Guns;
                int key = side == 0 ? p.Id : -p.Id;
                if (guns is null || !(side == 0 ? p.Firing : p.RearFiring) || !AirMath.Ok(p.At)) { _flashes.Remove(key); continue; }
                double shots = _flashes.GetValueOrDefault(key);
                _flashes[key] = shots + (f.Paused ? 0 : guns.Rate * Math.Clamp(f.Seconds, 0, 0.1) * f.Speed);
                var (at, turn) = FlightView.At(p, before, f.Alpha);
                var look = PlaneFeel.Look(PlaneFeel.SizeOf(guns));
                var laid = FlightView.GunTurn(p, before, f.Alpha);
                var along = Vector3.Transform(side == 1 ? -Vector3.UnitZ : frame.Heli is null ? Vector3.UnitZ : Heli.Dir(laid.Yaw, laid.Pitch), turn);
                for (int k = 0; k < guns.Muzzles.Length; k++)
                {
                    var (glow, len) = PlaneFeel.Flash(shots, k);
                    if (glow <= 0) break;
                    var muzzle = at + Vector3.Transform(side == 0 ? frame.Muzzle(guns.Muzzles[k], laid.Yaw, laid.Pitch) : guns.Muzzles[k], turn);
                    context.AddTracer(muzzle + along * (look.Flash * len), muzzle - along * 1f, look.FlashWidth * (0.6f + 0.4f * glow), new Vector4(1f, 0.55f, 0.18f, 0.9f * glow));
                    context.AddTracer(muzzle + along * (look.Flash * len * 0.5f), muzzle - along * 1f, look.FlashWidth * 0.5f, new Vector4(1f, 0.93f, 0.75f, glow));
                }
                Counters.Add("draw.plane_flashes");
            }
        }
    }

    long _planeHits = -1;
    readonly Dictionary<int, double> _jetDust = [];
    readonly Dictionary<int, (List<Vector3> Left, List<Vector3> Right)> _wingTrails = [];

    void DrawWingRibbon(List<Vector3> pts, Vector3 tip, float strength)
    {
        int n = pts.Count;
        if (n == 0) return;
        for (int i = 0; i < n; i++)
        {
            var a = pts[i];
            var b = i + 1 < n ? pts[i + 1] : tip;
            if (Vector3.DistanceSquared(a, b) < 1f) continue;
            float t = (i + 1f) / (n + 1f);   // 0 at tail -> 1 at wingtip
            float w = 0.25f + 1.35f * t;
            float alpha = strength * 0.68f * t * t;
            context.AddTracer(b, a, w, new Vector4(0.88f, 0.94f, 1.0f, alpha));
        }
    }
    PlaneSound? _planeSound;
    /// <summary>2026-12-28: the hit cue.</summary>
    public HitCue Hits { get; } = new(context);
    bool _planeSoundOff;

    /// <summary>2026-12-25: the glowing rounds, the sparks and dust where rounds strike.</summary>
    void DrawPlaneRounds(AirView view, ModFrame f)
    {
        foreach (var r in view.PlaneRounds)
        {
            if (!AirMath.Ok(r.At) || !AirMath.Ok(r.Velocity)) continue;
            var head = r.At - r.Velocity * ((1f - Math.Clamp(f.Alpha, 0f, 1f)) / 30f);   // between the ticks, as the craft
            var look = PlaneFeel.Look(r.Size);
            var trail = head - r.Velocity * look.Trail;
            context.AddTracer(head, trail, look.Width, new Vector4(1f, 0.66f, 0.26f, 0.85f));
            if (view.PlaneRounds.Length <= 80) context.AddTracer(head, Vector3.Lerp(head, trail, 0.6f), look.Width * 0.45f, new Vector4(1f, 0.95f, 0.8f, 1f));   // the white-hot core (the host draws 256 streaks a frame at most)
        }
        if (view.PlaneHits.Length > 0 && _planeHits > view.PlaneHits[^1].Seq) _planeHits = -1;   // a new game or a load
        int drawn = 0;
        foreach (var h in view.PlaneHits)
        {
            if (h.Seq <= _planeHits) continue;
            _planeHits = h.Seq;
            if (_planeHits < 0 || ++drawn > 12 || !AirMath.Ok(h.At)) continue;
            var look = PlaneFeel.Look(h.Size);
            bool cannon = h.Size == PlaneFeel.Cannon;
            Layer("kenshi_sparks", h.At, cannon ? 0.35f : 0.24f, look.Sparks * (h.Kind == 1 ? 1.4f : 1f));
            if (h.Kind is 0 or 3 || cannon) Layer(GroundDust.At(context, h.At), h.At, cannon ? 0.95f : 0.5f, cannon ? look.Dust * 1.15f : look.Dust, true);
            if (cannon) { Layer("kenshi_explosion1", h.At, 0.24f, h.Kind == 2 ? 0.42f : 0.58f); Layer("kenshi_smoke1", h.At, 0.85f, h.Kind == 2 ? 0.50f : 0.72f); }
            else if (h.Kind == 1) Layer("kenshi_smoke1", h.At, 0.3f, 0.35f);
        }
    }

    /// <summary>Esc in the flight view.</summary>
    public bool FlightEsc() => FlightView.Esc(c => context.Enqueue(c), context.Tick, _last);

    /// <summary>The style behind the controls strip (AirUi registers it).</summary>
    public string StripBack = "";

    /// <summary>The flight readout and the marks: the crosshair (where it will fly) and the nose (where it points). While the mouse is
    /// locked it takes the clicks, so none orders the squad about at the hidden pointer.</summary>
    public global::Meitou.Game.Ui.UiNode FlightNode(global::Meitou.Game.Ui.UiFrameContext c, string click)
    {
        const string id = "pza.aircombat.flight";
        if (!FlightView.Active && FlightView.Away.Length > 0)
        {
            // the view is closed and a craft of the player's flies on: how to get back in
            var note = new global::Meitou.Game.Ui.UiNode(id) { Pickable = false };
            string back = context.Tr(FlightView.Away);
            var wide = c.Measure(back);
            var spot = new global::Meitou.Game.Ui.UiPlacement(wide.X + 20, wide.Y + 4, (c.Viewport.Width - wide.X) / 2 - 10, 66f);
            note.Children.Add(new global::Meitou.Game.Ui.UiNode(id + ".away.back") { Style = StripBack, Pickable = false, Placement = spot });
            note.Children.Add(new global::Meitou.Game.Ui.UiNode(id + ".away", global::Meitou.Game.Ui.UiNodeKind.Label) { Text = back, Pickable = false, TextColour = new Vector4(1f, 0.92f, 0.7f, 1f), Placement = spot with { Left = (c.Viewport.Width - wide.X) / 2 } });
            return note;
        }
        if (!FlightView.Active || FlightView.Hud.Length == 0) return new global::Meitou.Game.Ui.UiNode(id) { Pickable = false };
        var root = FlightView.Locked
            ? new global::Meitou.Game.Ui.UiNode(id) { Pickable = true, Action = click, Pointer = global::Meitou.Game.Ui.UiPointerEvents.Buttons }
            : new global::Meitou.Game.Ui.UiNode(id) { Pickable = false };
        void Label(string key, string text, Vector2 centre, Vector4 colour)
        {
            var size = c.Measure(text);
            root.Children.Add(new global::Meitou.Game.Ui.UiNode(id + "." + key, global::Meitou.Game.Ui.UiNodeKind.Label)
            {
                Text = text, Pickable = false, TextColour = colour, Placement = new global::Meitou.Game.Ui.UiPlacement(size.X + 8, size.Y + 4, centre.X - size.X / 2, centre.Y - size.Y / 2),
            });
        }
        var (aim, nose) = FlightView.Marks(new Vector2(c.Viewport.Width, c.Viewport.Height));
        if (FlightView.LeadMark(new Vector2(c.Viewport.Width, c.Viewport.Height)) is { } lead)
        {
            Label("lead", "x", lead.At, new Vector4(1f, 0.35f, 0.3f, 1f));
            Label("range", $"{lead.Metres:0} m", lead.At + new Vector2(0, 20), new Vector4(1f, 0.5f, 0.45f, 0.9f));
        }
        if (FlightView.BombMark(new Vector2(c.Viewport.Width, c.Viewport.Height)) is { } bomb)
        {
            // seen from behind the mark lies on the craft's own pale tail: a dark twin under the mark, a plate under the number
            string sign = bomb.On ? "( . )" : "v", far = $"bomb {bomb.Metres:0} m";
            var under = bomb.At + new Vector2(0, bomb.On ? 22 : -22);
            var wide = c.Measure(far);
            foreach (var (k, off) in new[] { ("a", new Vector2(1, 1)), ("b", new Vector2(-1, -1)) }) Label("bombdark" + k, sign, bomb.At + off, new Vector4(0f, 0f, 0f, 0.85f));
            Label("bomb", sign, bomb.At, new Vector4(0.55f, 1f, 0.55f, 1f));
            root.Children.Add(new global::Meitou.Game.Ui.UiNode(id + ".bombrange.back") { Style = StripBack, Pickable = false, Placement = new global::Meitou.Game.Ui.UiPlacement(wide.X + 16, wide.Y + 2, under.X - wide.X / 2 - 8, under.Y - wide.Y / 2 - 1) });
            Label("bombrange", far, under, new Vector4(0.55f, 1f, 0.55f, 1f));
        }
        if (FlightView.GunMark(new Vector2(c.Viewport.Width, c.Viewport.Height)) is { } guns)
        {
            var tint = guns.Foe ? new Vector4(1f, 0.45f, 0.15f, 1f) : new Vector4(0.55f, 0.85f, 1f, 1f);
            Label("guns", guns.Foe ? "[*]" : "[  ]", guns.At, tint);
            Label("gunsrange", $"{guns.Metres:0} m", guns.At + new Vector2(0, 20), tint with { W = 0.9f });
        }
        if (FlightView.RocketMark(new Vector2(c.Viewport.Width, c.Viewport.Height)) is { } rocket)
        {
            var tint = rocket.Foe ? new Vector4(1f, 0.45f, 0.15f, 1f) : new Vector4(1f, 0.85f, 0.4f, 1f);
            Label("rocket", rocket.Foe ? "<*>" : "<  >", rocket.At, tint);
            Label("rocketrange", $"rockets {rocket.Metres:0} m", rocket.At - new Vector2(0, 20), tint with { W = 0.9f });
        }
        if (nose is { } n) Label("nose", "o", n, new Vector4(1f, 0.8f, 0.35f, 1f));
        if (aim is { } a) Label("aim", "+", a, new Vector4(1f, 1f, 1f, 1f));
        if (FlightView.Say is { } say) Label("say", context.Tr(say.Text, say.Arg), new Vector2(c.Viewport.Width / 2f, c.Viewport.Height * 0.62f), new Vector4(1f, 0.85f, 0.35f, 1f));
        Label("hud", FlightView.Hud, new Vector2(c.Viewport.Width / 2f, 66f), new Vector4(1f, 0.92f, 0.7f, 1f));
        // the controls: under the readout, centred, two lines at most (the squad's portraits are at the bottom)
        const float small = 0.85f;
        var strip = FlightStrip.Fit([.. FlightView.Strip.Select(t => context.Tr(t))], c.Viewport.Width * 0.7f, t => c.Measure(t, scale: small).X);
        float top = 66f + c.Measure(FlightView.Hud).Y / 2 + 8f;
        for (int k = 0; k < strip.Count; k++)
        {
            var size = c.Measure(strip[k], scale: small);
            var box = new global::Meitou.Game.Ui.UiPlacement(size.X + 20, size.Y + 4, (c.Viewport.Width - size.X) / 2 - 10, top);
            root.Children.Add(new global::Meitou.Game.Ui.UiNode($"{id}.strip{k}.back") { Style = StripBack, Pickable = false, Placement = box });
            root.Children.Add(new global::Meitou.Game.Ui.UiNode($"{id}.strip{k}", global::Meitou.Game.Ui.UiNodeKind.Label)
            {
                Text = strip[k], TextScale = small, Pickable = false, TextColour = new Vector4(0.92f, 0.9f, 0.84f, 0.95f), Placement = box with { Left = (c.Viewport.Width - size.X) / 2 },
            });
            top += size.Y + 5;
        }
        if (strip.Count > 0) Counters.Add("flightview.strip_frames");
        return root;
    }

    /// <summary>0.17.16: the drone's own model (tools/art/build_drone.py: an MQ-9-like loiterer, true size, +Z forward).</summary>
    public const string DroneMesh = "pza_drone.mesh";
    const float DroneScale = 1f;

    /// <summary>0.17.16: the poison clouds as fog volumes (yellow-green; at most two, the newest).</summary>
    static FlipbookShader.HazeLook[] GasLooks(AirView view) => [.. view.Gas.TakeLast(2).Select(g =>
        new FlipbookShader.HazeLook(g.At, g.Radius, g.Height, GasDensity * MathF.Min(1f, g.Strength / GasRule.StartStrength * 2.5f), 0f, 0f) { Gas = true })];

    /// <summary>The poison cloud's fog per u at its strongest (thinner than the aftermath's dust: you see into it).</summary>
    const float GasDensity = 0.0012f;

    /// <summary>0.49.14: volumetric raymarched sand/dust haze under hovering rotorcraft/jump jets and low-flying planes.</summary>
    FlipbookShader.HazeLook[] PlaneWashHazes(AirView view, AirView? before, float alpha, int max)
    {
        if (max <= 0 || view.Planes.Length == 0) return [];
        var list = new List<FlipbookShader.HazeLook>(Math.Min(max, view.Planes.Length));
        foreach (var p in view.Planes)
        {
            if (list.Count >= max || !AirMath.Ok(p.At)) continue;
            var frame = Airframe.Of(p.Kind);
            var (at, turn) = FlightView.At(p, before, alpha);
            if (p.Hovering && p.Above < (frame.Heli is null ? 26f : 42f))
            {
                float ceiling = frame.Heli is null ? 26f : 42f;
                float k = Math.Clamp(1f - p.Above / ceiling, 0f, 1f);
                if (k <= 0.02f) continue;
                float radius = (frame.Heli is null ? 170f : 250f) * (0.65f + 0.50f * k);
                float height = (frame.Heli is null ? 65f : 100f) * (0.50f + 0.60f * k);
                list.Add(new FlipbookShader.HazeLook(at with { Y = p.Ground - 4f }, radius, height, 0.0044f * k, 0f, 0f));
            }
            else if (p.Flying && !p.Hovering && p.Above < 32f && p.Speed > 25f)
            {
                float k = Math.Clamp(1f - p.Above / 32f, 0f, 1f) * Math.Clamp((p.Speed - 20f) / 65f, 0.30f, 1.25f);
                if (k <= 0.02f) continue;
                var flatVel = new Vector3(p.Velocity.X, 0f, p.Velocity.Z);
                var back = flatVel.LengthSquared() > 1f ? -Vector3.Normalize(flatVel) : -Vector3.Transform(Vector3.UnitZ, turn) with { Y = 0f };
                var under = at with { Y = p.Ground - 4f } + back * 55f;
                list.Add(new FlipbookShader.HazeLook(under, 195f * (0.65f + 0.45f * k), 80f * (0.50f + 0.55f * k), 0.0038f * k, 0f, 0f));
            }
        }
        return [.. list];
    }

    /// <summary>0.33.0: the thin fog low over the nearest hot ground (within 1.5 km).</summary>
    FlipbookShader.HazeLook? Wisps(AirView view)
    {
        FlipbookShader.HazeLook? best = null;
        float near = 15000f;
        foreach (var z in view.Radiation)
        {
            float d = new Vector2(_ear.X - z.At.X, _ear.Z - z.At.Z).Length(), density = RadRule.WispDensity(z.Age, z.Days);
            if (d >= near || !(density > 0f)) continue;
            near = d;
            best = new FlipbookShader.HazeLook(z.At - new Vector3(0, 15f, 0), RadRule.GroundReach(z.Age, z.Days), RadRule.WispHeight, density, 0f, 0f);
        }
        if (best is not null) Counters.Add("draw.radiation_wisps");
        return best;
    }

    Synth? _counter;
    ModStream? _counterStream;
    long _counterTick = -1;
    double _counterMoved, _radAsked;

    /// <summary>0.33.0: the counter clicks for the selected character in the worst place; silent while the game is paused.</summary>
    void Counter(AirView view, ModFrame frame)
    {
        float clicks = 0f;
        if (view.Tick != _counterTick) (_counterTick, _counterMoved) = (view.Tick, _now);
        if (AirSettings.Now.RadiationSounds && view.Radiation.Length > 0 && _now - _counterMoved < 0.4 && _snapshot is { } snap && frame.Selected.Count > 0)
            foreach (var c in snap.Characters)
            {
                if (!frame.Selected.Contains(c.Id)) continue;
                foreach (var z in view.Radiation)
                    clicks = MathF.Max(clicks, RadRule.Clicks(z.Age, z.Days, new Vector2(c.Position.X - z.At.X, c.Position.Z - z.At.Z).Length(), c.Position.Y - z.At.Y));
            }
        if (clicks > 0f && _counterStream is null && Voices() < MaxVoices)
        {
            var synth = new Synth(SynthKind.Geiger, 0x9e3779b9u);
            if (context.Streams.Play(synth, Synth.Rate, _audioEar, -18f, 900f) is { } s)
            {
                (_counter, _counterStream) = (synth, s);
                Counters.Add("sound.counter");
            }
            else Counters.Add("sound.none");
        }
        if (_counter is not null) _counter.Clicks = clicks;
        if (_counterStream is not { } playing) return;
        if (clicks > 0f || view.Radiation.Length > 0) context.Streams.Move(playing, _audioEar);
        else
        {
            context.Streams.Stop(playing, 0.2f);
            (_counter, _counterStream) = (null, null);
        }
    }

    readonly HashSet<int> _gasShown = [];

    /// <summary>0.17.16: the game's own poison gas particles (Poison_Gas_White), tinted yellow-green, kept at the cloud's middle and on a ring.</summary>
    void GasEffects(AirView view)
    {
        var live = new HashSet<int>();
        foreach (var g in view.Gas)
        {
            if (!AirMath.Ok(g.At) || g.Strength <= 0f) continue;
            live.Add(g.Id);
            var tint = new Vector3(0.75f, 0.9f, 0.4f);
            context.KeepEffect(GasEffect, EffectAnchor.Tracked($"air.gas{g.Id}", g.At + new Vector3(0, 30f, 0)).Sized(3f), 1.5f, tint);
            for (int k = 0; k < 6; k++)
            {
                float a = k / 6f * MathF.Tau + g.Id;
                var p = g.At + new Vector3(MathF.Cos(a) * g.Radius * 0.6f, 25f, MathF.Sin(a) * g.Radius * 0.6f);
                context.KeepEffect(GasEffect, EffectAnchor.Tracked($"air.gas{g.Id}.{k}", p).Sized(2f), 1.5f, tint);
            }
            if (_gasShown.Add(g.Id)) Counters.Add("draw.gas_cloud");
        }
        foreach (var id in _gasShown.Where(i => !live.Contains(i)).ToList())
        {
            context.StopEffect(GasEffect, EffectAnchor.Tracked($"air.gas{id}", Vector3.Zero));
            for (int k = 0; k < 6; k++) context.StopEffect(GasEffect, EffectAnchor.Tracked($"air.gas{id}.{k}", Vector3.Zero));
            _gasShown.Remove(id);
        }
    }

    readonly HashSet<int> _smokeShown = [];

    /// <summary>0.17.42: billowing tactical/signal smoke grenade plumes (White, Red Signal, Green LZ) + glowing canister flare.</summary>
    /// <summary>0.25.1 (the user's night picture: a dense rain of small white-hot streaks in a warm glow): each falling piece is a short
    /// glowing streak along its flight (the shells' tracer pass, pale gold), the nearest to the camera first, in the slots the guns leave free.</summary>
    void PhosphorStreaks(AirView view, float alpha)
    {
        if (view.Wp.Length == 0) return;
        PhosphorGlow(view);
        int free = BlastShader.TracerSlots - _tracers.Count;
        if (free <= 0) return;
        float dt = Math.Clamp(alpha, 0f, 1f) / 30f;
        foreach (var w in view.Wp.Where(w => w.Kind != 2 && AirMath.Ok(w.Pos)).OrderBy(w => Vector3.DistanceSquared(_ear, w.Pos)).Take(free))
        {
            var p = w.Pos + w.Vel * dt;
            float sp = w.Vel.Length();
            var dir = sp > 1f ? w.Vel / sp : -Vector3.UnitY;
            // 0.25.3 (user, with the streaks boxed in a night still: "can we fix this"): at 3 u wide and up to 40 long each streak drew as a
            // cone of light over its piece. A third as wide, shorter and dimmer: a small bright dash, as in the user's reference picture
            float len = Math.Clamp(sp * 0.07f, 9f, 24f);
            _tracers.Add(new BlastShader.TracerNow(p - dir * len, p, w.Kind == 0 ? 1.1f : 0.9f, 2.4f, 0.95f, 0f, (float)_simNow * 6f + w.Id));
        }
    }

    /// <summary>0.25.2 (user: "add the warm orange glow to the white phosphorus", after a night picture of it): the burning pieces and
    /// patches light the ground and walls around them warm orange. Not one light each: they are gathered by 40 m squares, and the fullest
    /// squares (at most GlowLights, and only in the glow slots Stobe's eyes and jets leave free) each get one flickering warm light
    /// with next to no visible lamp, brighter and wider the more burns in it.</summary>
    void PhosphorGlow(AirView view)
    {
        int free = Math.Min(GlowLights, BlastShader.CoreSlots - _behemothCores.Count);
        if (free <= 0) return;
        var cells = new Dictionary<(int, int), (Vector3 Sum, float Heat)>();
        foreach (var w in view.Wp)
        {
            if (!AirMath.Ok(w.Pos)) continue;
            float heat = w.Kind == 2 ? PhosphorRule.Burn(w.Age) : w.Kind == 1 ? 0.5f : 0f;   // falling pieces are high up: they light the ground only a little
            if (!(heat > 0f)) continue;
            var key = ((int)MathF.Floor(w.Pos.X / GlowCell), (int)MathF.Floor(w.Pos.Z / GlowCell));
            var c = cells.GetValueOrDefault(key);
            cells[key] = (c.Sum + (w.Pos + new Vector3(0f, w.Kind == 2 ? 25f : 0f, 0f)) * heat, c.Heat + heat);
        }
        float t = (float)(_now % 1000.0);
        int n = 0;
        foreach (var (key, c) in cells.OrderByDescending(c => c.Value.Heat).ThenBy(c => c.Key.Item1).ThenBy(c => c.Key.Item2).Take(free))
        {
            float flicker = 1f + 0.12f * MathF.Sin(t * 17f + n * 2.1f) + 0.07f * MathF.Sin(t * 41f + n);
            // the first try (9 at its brightest, amber, 90 m) washed walls and ground flat yellow in the night test: a sixth of that, orange, tighter
            _behemothCores.Add(new BlastShader.CoreNow(c.Sum / c.Heat, 1.5f, MathF.Min(1.5f, 0.35f + 0.06f * c.Heat) * flicker, MathF.Min(520f, 260f + 14f * c.Heat), 6f));
            n++;
        }
        Counters.Add("draw.wp_glow", n);
    }

    /// <summary>The most warm lights one frame's white phosphorus gets, and the side of the squares it is gathered by (u).</summary>
    const int GlowLights = 5;
    const float GlowCell = 400f;

    /// <summary>0.24.0: white phosphorus: each falling piece a bright head with a thick white smoke trail, each patch a small fire under
    /// white smoke. The fire is flipbook sprites (the nearest to the camera first, in the slots the blasts leave free).</summary>
    void PhosphorEffects(AirView view, float alpha, bool flips)
    {
        if (view.Wp.Length == 0) return;
        var fire = new List<(float D, FlipSprite S)>();
        float t = (float)_simNow, dt = Math.Clamp(alpha, 0f, 1f) / 30f;
        foreach (var w in view.Wp)
        {
            if (!AirMath.Ok(w.Pos)) continue;
            if (w.Kind == 2)
            {
                float burn = PhosphorRule.Burn(w.Age);
                if (!(burn > 0f)) continue;
                // 0.25.1 (user: "make the white smoke thinner"; 28 patches each with its own cloud greyed out the whole view in five seconds):
                // one patch in six smokes, and with a small cloud (one in three still hid the lower half of the picture in the test game)
                if (w.Id % 6 == 0) context.KeepEffect(GasEffect, EffectAnchor.Tracked($"air.wpp{w.Id}", w.Pos + new Vector3(0f, 30f, 0f)).Sized(0.25f + 0.2f * burn), 1.5f, new Vector3(1f, 0.95f, 0.87f));   // 0.25.2: lit a little warm by its fire
                float flick = 0.75f + 0.25f * MathF.Sin(t * (7f + w.Id % 5) + w.Id);
                float size = 30f + 5f * (w.Id % 4);   // 0.25.1: smaller and more of them
                fire.Add((Vector3.DistanceSquared(_ear, w.Pos), new FlipSprite(w.Pos + new Vector3(0f, size * 0.34f, 0f), size, 0f, 0f, (t * 20f + 9f * w.Id) % Flipbook.FireFrames, 2.3f * burn * flick)));
                continue;
            }
            var p = w.Pos + w.Vel * dt;
            bool shell = w.Kind == 0;
            context.KeepTrail(EffectAnchor.Tracked($"air.wp{w.Id}", p), new TrailStyle
            {
                Width = shell ? 8f : 14f, EndWidth = shell ? 20f : 60f, Seconds = shell ? 1.5f : 7f, Material = "kenshi_smoke1",
                Colour = new Vector4(1f, 1f, 1f, 1f), EndColour = new Vector4(0.95f, 0.95f, 0.96f, 0f),
            }, 1.0f);   // 0.25.1: kept a full second (0.25 s let the ribbon die between two drawn frames when the game ran slowly)
            fire.Add((Vector3.DistanceSquared(_ear, p) * 0.25f, new FlipSprite(p, shell ? 20f : 22f, 0f, 0f, (t * 24f + 5f * w.Id) % Flipbook.FireFrames, 3.6f)));
        }
        if (!flips || fire.Count == 0) return;
        int free = FlipbookShader.Slots - FlipbookShader.Now.Length;
        if (free <= 0) return;
        fire.Sort((a, b) => a.D.CompareTo(b.D));
        FlipbookShader.Now = [.. FlipbookShader.Now, .. fire.Take(free).Select(f => f.S)];
    }

    void SmokeEffects(AirView view)
    {
        var live = new HashSet<int>();
        foreach (var s in view.Smokes)
        {
            if (!AirMath.Ok(s.At) || s.Strength <= 0f) continue;
            live.Add(s.Id);
            var tint = s.Color switch
            {
                1 => new Vector3(1.0f, 0.16f, 0.12f),
                2 => new Vector3(0.18f, 0.95f, 0.28f),
                _ => new Vector3(0.92f, 0.93f, 0.95f),
            };
            float sz = 1.6f + 1.4f * s.Strength;
            context.KeepEffect(GasEffect, EffectAnchor.Tracked($"air.smk{s.Id}", s.At + new Vector3(0f, 22f, 0f)).Sized(sz), 1.5f, tint);
            for (int k = 0; k < 4; k++)
            {
                float a = k / 4f * MathF.Tau + s.Id * 0.9f;
                var p = s.At + new Vector3(MathF.Cos(a) * s.Radius * 0.48f, 18f + (k % 2) * 14f, MathF.Sin(a) * s.Radius * 0.48f);
                context.KeepEffect(GasEffect, EffectAnchor.Tracked($"air.smk{s.Id}.{k}", p).Sized(sz * 0.85f), 1.5f, tint);
            }
            if (s.Color is 1 or 2 && _behemothCores.Count < BlastShader.CoreSlots)
            {
                float flareMode = s.Color == 1 ? 3f : 5f;
                _behemothCores.Add(new BlastShader.CoreNow(s.At + new Vector3(0f, 5f, 0f), 5.5f, 1.35f * s.Strength, 42f, flareMode));
            }
            if (_smokeShown.Add(s.Id)) Counters.Add("draw.smoke_cloud");
        }
        foreach (var id in _smokeShown.Where(i => !live.Contains(i)).ToList())
        {
            context.StopEffect(GasEffect, EffectAnchor.Tracked($"air.smk{id}", Vector3.Zero));
            for (int k = 0; k < 4; k++) context.StopEffect(GasEffect, EffectAnchor.Tracked($"air.smk{id}.{k}", Vector3.Zero));
            _smokeShown.Remove(id);
        }
    }

    const string RpgMesh = "pza_rpg.mesh";
    const string RailSegMesh = "pza_rail_seg.mesh", RailLocoMesh = "pza_rail_loco.mesh", RailCarMesh = "pza_rail_car.mesh", RailHalfMesh = "pza_rail_half.mesh", RailWreckMesh = "pza_rail_wreck.mesh";

    readonly BlastSwap _blastSwap = new();

    void DrawFractureBastions(AirView view)
    {
        if (view.SwappedBuildings.Length > 0)
            _blastSwap.Sync(context, view.SwappedBuildings);
        if (view.FractureChunks.Length == 0) return;
        var list = new List<ModMesh>(view.FractureChunks.Length);
        foreach (var c in view.FractureChunks)
        {
            if (string.IsNullOrEmpty(c.Mesh) || !AirMath.Ok(c.Position)) continue;
            var xf = Matrix4x4.CreateFromQuaternion(c.Rotation) * Matrix4x4.CreateTranslation(c.Position);
            list.Add(new ModMesh(c.Mesh, xf));
        }
        if (list.Count > 0) context.Meshes.Draw("fracture_bastions", [.. list]);
    }

    const string TunnelArchMesh = "pza_tunnel_arch.mesh";
    const string TunnelPortalMesh = "pza_tunnel_portal.mesh", TunnelBayMesh = "pza_tunnel_bay.mesh", TunnelHalfMesh = "pza_tunnel_half.mesh";

    /// <summary>0.17.43: draws terrain-hugging steel railway track segments, enclosed mountain tunnel arches + portals + hanging lamps, and articulated Armored Train cars.</summary>
    void DrawRaillines(AirView view)
    {
        RailTunnelView.Sync(view.RailSegs);
        if (view.RailSegs.Length > 0)
        {
            var segDraw = new List<ModMesh>(view.RailSegs.Length);
            var tunnelDraw = new List<ModMesh>();
            var lamps = new List<global::Meitou.Data.World.WorldLight>();
            int tunnelIdx = 0;
            foreach (var s in view.RailSegs)
            {
                if (!AirMath.Ok(s.Pos)) continue;
                var rot = Quaternion.CreateFromAxisAngle(Vector3.UnitY, s.Yaw) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, s.Pitch);
                if (s.Broken) segDraw.Add(new ModMesh(RailWreckMesh, RailPath.Between(s.A, s.B, Raillines.SegLen)));   // 0.32.0: blown rails, no longer a hole
                else AddTrack(segDraw, RailSegMesh, RailHalfMesh, s.A, s.B, s.WayA, s.WayB);
                if (s.InTunnel)
                {
                    AddTrack(tunnelDraw, TunnelBayMesh, TunnelHalfMesh, s.A, s.B, s.WayA, s.WayB);
                    if (s.Portal == 1)
                    {
                        var fwd = Vector3.Transform(Vector3.UnitZ, rot);
                        var pRot = Quaternion.CreateFromAxisAngle(Vector3.UnitY, s.Yaw + MathF.PI);
                        tunnelDraw.Add(new ModMesh(TunnelPortalMesh, Matrix4x4.CreateFromQuaternion(pRot) * Matrix4x4.CreateTranslation(s.A + fwd * 3f)));
                    }
                    else if (s.Portal == 2)
                    {
                        var fwd = Vector3.Transform(Vector3.UnitZ, rot);
                        var pRot = Quaternion.CreateFromAxisAngle(Vector3.UnitY, s.Yaw);
                        tunnelDraw.Add(new ModMesh(TunnelPortalMesh, Matrix4x4.CreateFromQuaternion(pRot) * Matrix4x4.CreateTranslation(s.B - fwd * 3f)));
                    }
                    // Warm flickering amber hanging tunnel lamp every 2nd arch segment (every 8 m)
                    if ((tunnelIdx++ & 1) == 0 && lamps.Count < 24)
                    {
                        var lampPos = s.Pos + Vector3.Transform(new Vector3(0f, 45f, 0f), rot);
                        float flicker = 0.92f + 0.08f * MathF.Sin((float)_now * 5.2f + s.Id * 1.7f);
                        lamps.Add(new global::Meitou.Data.World.WorldLight(
                            lampPos, new Vector3(1.0f, 0.66f, 0.26f), 2.8f * flicker, 120f,
                            global::Meitou.Data.World.WorldLightType.Point, -Vector3.UnitY,
                            0f, 0f, 1.2f, global::Meitou.Data.World.WorldLightEffect.None,
                            global::Meitou.Data.World.WorldLightRule.WhenBuildingOn,
                            false, 0, "pza_tunnel_lamp", "pza_tunnel", $"pza_rail_lamp_{s.Id}", true));
                    }
                }
            }
            if (segDraw.Count > 0) context.Meshes.Draw("raillines_track", [.. segDraw]);
            if (tunnelDraw.Count > 0) context.Meshes.Draw("raillines_tunnels", [.. tunnelDraw]);
            if (lamps.Count > 0) context.Meshes.Lamps(lamps);
        }

        if (view.RailCars.Length > 0)
        {
            var carDraw = new List<ModMesh>(view.RailCars.Length);
            foreach (var c in view.RailCars)
            {
                if (!AirMath.Ok(c.Pos)) continue;
                var rot = Quaternion.CreateFromAxisAngle(Vector3.UnitY, c.Yaw)
                        * Quaternion.CreateFromAxisAngle(Vector3.UnitX, c.Pitch)
                        * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, c.Roll);
                string mesh = c.CarIndex == 0 ? RailLocoMesh : RailCarMesh;
                carDraw.Add(new ModMesh(mesh, Matrix4x4.CreateFromQuaternion(rot) * Matrix4x4.CreateTranslation(c.Pos)));
                if (c.CarIndex == 0 && (c.Moving || c.Derailed))
                {
                    var stack = c.Pos + Vector3.Transform(new Vector3(0f, 34f, 19f), rot);
                    string fxName = c.Derailed ? "kenshi_smoke_dark" : "kenshi_smoke_light";
                    if (context.HasEffect(fxName))
                        context.KeepEffect(fxName, EffectAnchor.Tracked($"air.rail_smk{c.Id}", stack).Sized(c.Derailed ? 1.8f : 0.9f), 0.5f);
                }
            }
            if (carDraw.Count > 0) context.Meshes.Draw("raillines_train", [.. carDraw]);
        }
    }
    global::Meitou.Simulation.CharacterId _rpgLingerShooter;
    Vector3 _rpgLingerDir;
    double _rpgLingerAt = -10.0;

    /// <summary>0.17.42: draws the 3D Scrap RPG launcher tube on the shooter's right shoulder while aiming and during post-fire recoil.</summary>
    void DrawShoulderRpg()
    {
        global::Meitou.Simulation.CharacterId who = default;
        Vector3 dir = default;
        float recoilBack = 0f, recoilPitch = 0f;

        if (_aimMode == AimMode.Rpg && !_aimThrower.IsNone)
        {
            who = _aimThrower;
            var ch = _snapshot?.Characters.FirstOrDefault(c => c.Id == who);
            if (ch is null) return;
            var shoulder = ch.Position + new Vector3(0f, 14.8f, 0f);
            if (_aimPoint is { } ap && AirMath.Ok(ap))
            {
                var d = new Vector3(ap.X, ap.Y + 12f, ap.Z) - shoulder;
                dir = d.LengthSquared() > 1f ? Vector3.Normalize(d) : new Vector3(MathF.Sin(ch.Yaw), 0f, MathF.Cos(ch.Yaw));
            }
            else
            {
                dir = new Vector3(MathF.Sin(ch.Yaw), 0f, MathF.Cos(ch.Yaw));
            }
        }
        else if (!_rpgLingerShooter.IsNone && _now - _rpgLingerAt is >= 0.0 and < 2.2)
        {
            who = _rpgLingerShooter;
            dir = _rpgLingerDir;
            float age = (float)(_now - _rpgLingerAt);
            float kick = MathF.Exp(-age * 6.5f);
            recoilBack = kick * 2.8f;
            recoilPitch = kick * 0.14f;
        }
        else
        {
            return;
        }

        var shooter = _snapshot?.Characters.FirstOrDefault(c => c.Id == who);
        if (shooter is null || !AirMath.Ok(shooter.Position)) return;
        if (!AirMath.Ok(dir) || dir.LengthSquared() < 1e-4f) return;
        dir = Vector3.Normalize(dir);

        float yaw = MathF.Atan2(dir.X, dir.Z);
        float pitch = Math.Clamp(-MathF.Asin(Math.Clamp(dir.Y, -0.95f, 0.95f)) - recoilPitch, -1.1f, 1.1f);
        var right = new Vector3(-MathF.Cos(yaw), 0f, MathF.Sin(yaw));
        var at = shooter.Position + new Vector3(0f, 14.8f, 0f) + right * 2.4f - dir * recoilBack;
        var rot = Quaternion.CreateFromAxisAngle(Vector3.UnitY, yaw) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, pitch);
        var mat = Matrix4x4.CreateFromQuaternion(rot) * Matrix4x4.CreateTranslation(at);
        context.Meshes.Draw("rpg_tube", [new ModMesh(RpgMesh, mat)]);
        Counters.Add("draw.rpg_tube");
    }

    const string GasEffect = "Poison_Gas_White";

    /// <summary>0.17.13: each aftermath's look this frame, from its age and how far the camera is (level) from the impact.</summary>
    FlipbookShader.HazeLook[] Hazes((Vector3 At, float Age)[] list, float strength, AirSettings st)
    {
        if (list.Length == 0) return [];
        var looks = new FlipbookShader.HazeLook[Math.Min(list.Length, FlipbookShader.Hazes)];
        for (int i = 0; i < looks.Length; i++)
        {
            var (at, age) = list[list.Length - 1 - i];
            float d = new Vector2(_ear.X - at.X, _ear.Z - at.Z).Length();
            looks[i] = new FlipbookShader.HazeLook(at, Aftermath.HazeRadius(age), Aftermath.HazeHeight(age),
                st.AftermathHaze ? Aftermath.HazeDensity(age, strength) : 0f,
                st.AftermathSky ? Aftermath.Pall(age, d, strength) : 0f,
                st.AftermathAsh ? Aftermath.AshAt(age, d, strength) : 0f);
        }
        if (looks.Any(l => l.Density > 0 || l.Pall > 0)) Counters.Add("draw.aftermath_frames");
        return looks;
    }

    /// <summary>The strikes by StrikeKind: the panel's buttons and the ground menu's rows.</summary>
    public static readonly string[] StrikeNames = ["Guns", "Rockets", "Bombs"], StrikeRows = ["Air strike here: guns", "Air strike here: rockets", "Air strike here: bombs"];

    /// <summary>0.17.12: the right-click rows; in a joined game one row that says they are not available there (nothing is sent).</summary>
    public IEnumerable<UiMenuVerb> Verbs(UiMenuTargetContext ctx)
    {
        if (!NetLink.Joined) return LocalVerbs(ctx);
        return LocalVerbs(ctx).Any() ? [new UiMenuVerb(context.Tr(NetLink.Row), () => Log.Line(NetLink.Note))] : [];
    }

    /// <summary>The time a frame last ran in a game with its own world (single player): the settings then go by command (AirSystem.Drives).</summary>
    static long s_drove = long.MinValue / 2;

    /// <summary>0.17.12: a single-player frame ran in the last 5 s, so it sends the settings; otherwise (a server, a joined player's machine)
    /// the world system reads the server's own.</summary>
    public static bool Drives => Environment.TickCount64 - s_drove < 5000;

    IEnumerable<UiMenuVerb> LocalVerbs(UiMenuTargetContext ctx)
    {
        long next = ctx.Tick + 1;
        // on one of your animals, with a character selected: strap an IED to it (E8)
        if (ctx.Target.Kind == UiMenuTargetKind.Character && ctx.Target.Character is { Animal: true } beast && ctx.Selected.Count > 0
            && _lastSnapshotFactions.Contains(beast.Faction) && _last?.Charges.Any(c => c.Carried && Vector3.Distance(c.At, beast.Position) < 25f) != true)
        {
            var by = ctx.Selected[0];
            yield return new UiMenuVerb(context.Tr("Strap an IED: on command"), () => ctx.Enqueue(new ChargeCommand("strap", 0, default, Trigger.Command, 0, by) { Tick = next, Carrier = beast.Id }));
            yield return new UiMenuVerb(context.Tr("Strap an IED: by proximity"), () => ctx.Enqueue(new ChargeCommand("strap", 0, default, Trigger.Proximity, 0, by) { Tick = next, Carrier = beast.Id }));
            yield return new UiMenuVerb(context.Tr("Strap an IED: 20 s timer"), () => ctx.Enqueue(new ChargeCommand("strap", 0, default, Trigger.Timer, 20, by) { Tick = next, Carrier = beast.Id }));
            yield break;
        }
        // on your own selected character: plant at their feet, or lay a minefield ahead of them
        if (ctx.Target.Kind == UiMenuTargetKind.Character && ctx.Target.Character is { } me && ctx.Selected.Count > 0 && ctx.Selected[0] == me.Id)
        {
            var nan = new Vector3(float.NaN);
            yield return new UiMenuVerb(context.Tr("Plant an IED: pressure plate"), () => ctx.Enqueue(new ChargeCommand("plant", 0, nan, Trigger.Pressure, 0, me.Id) { Tick = next }));
            yield return new UiMenuVerb(context.Tr("Plant an IED: 10 s timer"), () => ctx.Enqueue(new ChargeCommand("plant", 0, nan, Trigger.Timer, 10, me.Id) { Tick = next }));
            yield return new UiMenuVerb(context.Tr("Plant an IED: on command"), () => ctx.Enqueue(new ChargeCommand("plant", 0, nan, Trigger.Command, 0, me.Id) { Tick = next }));
            yield return new UiMenuVerb(context.Tr("Lay a mine"), () => ctx.Enqueue(new ChargeCommand("plant", 0, nan, Trigger.Pressure, 0, me.Id, true) { Tick = next }));
            yield return new UiMenuVerb(context.Tr("Lay a minefield ahead (10 m, 4 rows)"), () => ctx.Enqueue(new ChargeCommand("minefield", 0, nan, Trigger.Pressure, 0, me.Id, true) { Tick = next }));
            if (FoundryApi.CommandCharges(out _, out _))   // 0.30.0: the same rule as the command's (never a worn vest)
                yield return new UiMenuVerb(context.Tr("Detonate every IED on command"), () => ctx.Enqueue(new ChargeCommand("detonate") { Tick = next }));
            yield break;
        }
        // 0.9.7, the car bomb: on a VehicleFramework vehicle's own menu (its target is "VehicleFramework" / "vehicle <n>"), rig it with a big IED,
        // or set off the one in it; works for its driver too (right-click the car you sit in)
        if (ctx.Target.Kind == UiMenuTargetKind.ModObject && ctx.Target.Record == "VehicleFramework" && ctx.Target.Id is { } vref
            && vref.StartsWith("vehicle ", StringComparison.Ordinal) && int.TryParse(vref.AsSpan(8), out int vid) && vid > 0)
        {
            var rigged = _last?.Charges.FirstOrDefault(c => c.Vehicle == vid) ?? default;
            if (rigged.Vehicle == vid)
            {
                int bomb = rigged.Id;
                yield return new UiMenuVerb(context.Tr("Set off the car bomb"), () => ctx.Enqueue(new ChargeCommand("detonate", bomb) { Tick = next }));
                yield return new UiMenuVerb(context.Tr("Disarm the car bomb"), () => ctx.Enqueue(new ChargeCommand("disarm", bomb) { Tick = next }));
            }
            else if (ctx.Selected.Count > 0)
            {
                var by = ctx.Selected[0];
                yield return new UiMenuVerb(context.Tr("Rig with an IED: on command"), () => ctx.Enqueue(new ChargeCommand("rig", 0, default, Trigger.Command, 0, by) { Tick = next, Vehicle = vid }));
                yield return new UiMenuVerb(context.Tr("Rig with an IED: when enemies come near"), () => ctx.Enqueue(new ChargeCommand("rig", 0, default, Trigger.Proximity, 0, by) { Tick = next, Vehicle = vid }));
                yield return new UiMenuVerb(context.Tr("Rig with an IED: 30 s timer"), () => ctx.Enqueue(new ChargeCommand("rig", 0, default, Trigger.Timer, 30, by) { Tick = next, Vehicle = vid }));
            }
        }
        if (ctx.Target.Kind == UiMenuTargetKind.ModObject && ctx.Target.Record == context.Id && ctx.Target.Id is { } iid
            && iid.StartsWith("ied", StringComparison.Ordinal) && int.TryParse(iid[3..], out int ied))
        {
            yield return new UiMenuVerb(context.Tr("Detonate"), () => ctx.Enqueue(new ChargeCommand("detonate", ied) { Tick = next }));
            yield return new UiMenuVerb(context.Tr("Disarm"), () => ctx.Enqueue(new ChargeCommand("disarm", ied) { Tick = next }));
            yield break;
        }
        // 0.6.0: the ground: place a gun there (it faces away from the selected character)
        if (ctx.Target.Kind == UiMenuTargetKind.WorldPoint && ctx.Selected.Count > 0 && ctx.Target.Position is { } ground)
        {
            var carrier = ctx.Selected[0];
            if (_last?.Mounts.Any(g => g.Hauler == carrier) == true)
                yield return new UiMenuVerb(context.Tr("Set the carried gun down here"),
                    () => ctx.Enqueue(new MountCommand("setdown", 0, new Vector3(ground.X, float.NaN, ground.Z), Gunner: carrier) { Tick = ctx.Tick + 1 }));
            // 2026-12-27: air strikes, for someone in a vehicle. Only while Shift is held: any row here makes a held right-click open the menu, and that is
            // how one drives (the comment below); without Shift nothing changes
            var caller = CallerOf(_last, ctx.Selected);
            if (!caller.IsNone && (ctx.Shift || AirSettings.Now.GroundMenu) && AirSettings.Now.Planes && _last is { Enabled: true } sky)
            {
                if (sky.Planes.Any(q => q.Strike))
                    yield return new UiMenuVerb(context.Tr("Call back the air strike"), () => { ctx.Enqueue(new PlaneCommand("recall") { Tick = ctx.Tick + 1 }); Counters.Add("menu.strike_recall"); });
                else
                    for (int k = 0; k < StrikeNames.Length; k++)
                    {
                        int kind = k;
                        yield return new UiMenuVerb(context.Tr(StrikeRows[k]), () =>
                        {
                            ctx.Enqueue(new PlaneCommand("strike", 0, caller) { Tick = ctx.Tick + 1, Kind = kind, Aim = ground });   // too soon or too far: the screen says so
                            Counters.Add("menu.strike");
                        });
                    }
            }
            // 0.30.0: any row here makes Meitou wait for a menu, so a held right-click neither walks nor drives (Doc Valentine 2026-12-24): all of it
            // is on the panel, and the rows come back only by the setting, never for someone who sits in a vehicle
            if (!AirSettings.Now.GroundMenu || _last?.Riders.Contains(carrier) == true) yield break;
            float yaw = _snapshot?.Characters.FirstOrDefault(c => c.Id == ctx.Selected[0]) is { } stander ? PlayerSay.FaceYaw(stander.Position, ground) : 0f;
            var at = new Vector3(ground.X, float.NaN, ground.Z);
            // 0.17.0: a missile silo here, and a launch at this spot from the player's nearest ready silo
            yield return new UiMenuVerb(context.Tr("Place a missile silo here"), () =>
            {
                ctx.Enqueue(new SiloCommand("place", 0, at, yaw, Placer: carrier) { Tick = ctx.Tick + 1 });
                Counters.Add("menu.silo");
            });
            if (_last is { } lv && lv.Silos.Where(s => s.Faction == lv.PlayerFaction && s.Reload <= 0f)
                    .OrderBy(s => Vector3.Distance(s.At, ground)).FirstOrDefault() is { Id: > 0 } silo && Ballistic.Range(silo.At, ground) >= Ballistic.MinRange)
            {
                yield return new UiMenuVerb(context.Tr("Launch the missile at this spot"), () =>
                {
                    int mid = MissileApi.Launch(silo.Id, ground);
                    Counters.Add(mid > 0 ? "menu.launch" : "menu.launch_refused");
                });
                // 0.17.16: the chemical warhead
                yield return new UiMenuVerb(context.Tr("Launch a gas missile at this spot"), () =>
                {
                    int mid = MissileApi.LaunchGas(silo.Id, ground);
                    Counters.Add(mid > 0 ? "menu.launch_gas" : "menu.launch_refused");
                });
                // 0.17.29: MIRV bus (splits at apogee into 4 independent reentry warheads)
                yield return new UiMenuVerb(context.Tr("Launch a MIRV missile at this spot"), () =>
                {
                    int mid = MissileApi.LaunchMirv(silo.Id, ground);
                    Counters.Add(mid > 0 ? "menu.launch_mirv" : "menu.launch_refused");
                });
            }
            // 0.17.14: the loitering drone: launch one to circle here, or (one up already) send it here / open its feed
            var mine = _last?.Drones.Where(dv => dv.Faction == _last.PlayerFaction).ToArray() ?? [];
            if (mine.Length == 0)
                yield return new UiMenuVerb(context.Tr("Launch a drone to circle here"), () =>
                {
                    ctx.Enqueue(new DroneCommand("launch", 0, ground, carrier) { Tick = ctx.Tick + 1 });
                    Counters.Add("menu.drone_launch");
                });
            else
            {
                int dId = mine[0].Id;
                yield return new UiMenuVerb(context.Tr("Drone: circle here instead"), () => ctx.Enqueue(new DroneCommand("move", dId, ground) { Tick = ctx.Tick + 1 }));
                yield return new UiMenuVerb(context.Tr("Drone: open the CRT feed"), () => DroneFeed.Open(dId));
            }
            // "The Eye" orbital strikes: throw Stratagem Beacon right here (or orbital lock if >75 m)
            foreach (var (elabel, ekind) in new[] {
                ("The Eye: Orbital Venge Laser here", EyeKind.Laser),
                ("The Eye: Orbital Precision Strike here", EyeKind.Precision),
                ("The Eye: Orbital 380mm Barrage here", EyeKind.Barrage),
                ("The Eye: Orbital MIRV Hellbomb here", EyeKind.Mirv),
                ("The Eye: Orbital Venge Gas here", EyeKind.Gas) })
            {
                var ek = ekind;
                yield return new UiMenuVerb(context.Tr(elabel), () =>
                {
                    var whoAt = _snapshot?.Characters.FirstOrDefault(c => c.Id == carrier)?.Position;
                    bool inThrow = whoAt is { } wp && Vector2.Distance(new Vector2(wp.X, wp.Z), new Vector2(ground.X, ground.Z)) <= OrbitalEye.MaxThrowRange;
                    ctx.Enqueue(new EyeCommand(inThrow ? "throw" : "call", ek, at, carrier) { Tick = ctx.Tick + 1 });
                    Counters.Add("menu.eye");
                });
            }
            // Live Stobe / Behemoth ground orders (no cue script needed!)
            if (_last?.Behemoths is { Length: > 0 } bhs)
            {
                int bhId = bhs.FirstOrDefault(b => b.HasRider).Id;
                if (bhId == 0) bhId = bhs[0].Id;
                yield return new UiMenuVerb(context.Tr("Stobe: Walk here"), () => ctx.Enqueue(new BehemothCommand("walk", bhId, at) { Tick = ctx.Tick + 1 }));
                yield return new UiMenuVerb(context.Tr("Stobe: Palm Rockets here"), () => ctx.Enqueue(new BehemothCommand("fire", bhId, at) { Tick = ctx.Tick + 1 }));
                yield return new UiMenuVerb(context.Tr("Stobe: MIRV Strike here"), () => ctx.Enqueue(new BehemothCommand("strike", bhId, at) { Tick = ctx.Tick + 1 }));
                yield return new UiMenuVerb(context.Tr("Stobe: Laser Sweep here"), () => ctx.Enqueue(new BehemothCommand("laser", bhId, at) { Tick = ctx.Tick + 1 }));
                yield return new UiMenuVerb(context.Tr("Stobe: Lightning Palm here"), () => ctx.Enqueue(new BehemothCommand("palm", bhId, at) { Tick = ctx.Tick + 1 }));
                yield return new UiMenuVerb(context.Tr("Stobe: White Phosphorus here"), () => ctx.Enqueue(new BehemothCommand("wp", bhId, at) { Tick = ctx.Tick + 1 }));
            }
            foreach (var (label, kind) in new[] { ("Place a flak gun here", GunKind.Flak), ("Place a field gun here", GunKind.Field),
                         ("Place a howitzer here", GunKind.Howitzer), ("Place a catapult here", GunKind.Catapult), ("Place a trebuchet here", GunKind.Trebuchet), ("Place a rocket launcher here", GunKind.Rocket) })
            {
                var k = kind;
                yield return new UiMenuVerb(context.Tr(label), () =>
                {
                    ctx.Enqueue(new MountCommand("place", 0, at, yaw) { Tick = ctx.Tick + 1, Kind = k });
                    Counters.Add("menu.place");
                });
            }
            yield break;
        }
        // 0.17.0: a silo: take it down
        if (ctx.Target.Kind == UiMenuTargetKind.ModObject && ctx.Target.Record == context.Id && ctx.Target.Id is { } sid
            && sid.StartsWith("silo", StringComparison.Ordinal) && int.TryParse(sid[4..], out int siloId))
        {
            if (ShipGuns.IsSilo(siloId)) yield break;   // 0.46.0: the carrier's own hatch stays with her
            yield return new UiMenuVerb(context.Tr("Take the silo down"), () => ctx.Enqueue(new SiloCommand("remove", siloId) { Tick = ctx.Tick + 1 }));
            yield break;
        }
        if (ctx.Target.Kind != UiMenuTargetKind.ModObject || ctx.Target.Record != context.Id || ctx.Target.Id is not { } id
            || !id.StartsWith("mount", StringComparison.Ordinal) || !int.TryParse(id[5..], out int n) || ctx.Selected.Count == 0)
            yield break;
        var who = ctx.Selected[0];
        // Shift on "Man the gun" gives the job, as the row below does
        yield return new UiMenuVerb(context.Tr("Man the gun"), () => ctx.Enqueue(new MountCommand(ctx.Shift ? "job" : "man", n, Gunner: who) { Tick = ctx.Tick + 1 }));
        yield return new UiMenuVerb(context.Tr("Man this gun as a job"), () => ctx.Enqueue(new MountCommand("job", n, Gunner: who) { Tick = ctx.Tick + 1 }));
        if (!ShipGuns.Is(n)) yield return new UiMenuVerb(context.Tr("Pick up the gun"), () => ctx.Enqueue(new MountCommand("lift", n, Gunner: who) { Tick = ctx.Tick + 1 }));
        yield return new UiMenuVerb(context.Tr("Leave the gun"), () => ctx.Enqueue(new MountCommand("leave", n) { Tick = ctx.Tick + 1 }));
        if (!ShipGuns.Is(n)) yield return new UiMenuVerb(context.Tr("Take the gun down"), () => { ctx.Enqueue(new MountCommand("remove", n) { Tick = ctx.Tick + 1 }); Counters.Add("menu.remove"); });
        if (_last?.Mounts.FirstOrDefault(m => m.Id == n) is { Kind: not GunKind.Flak })
            yield return new UiMenuVerb(context.Tr("Choose a spot to shell"), () =>
            {
                // 0.5.3 (2026-12-06 log: the gunner had left with B, then two spots were ordered and nothing fired: an empty gun never shoots):
                // an empty gun is manned by the selected character first
                if (_last?.Mounts.FirstOrDefault(g => g.Id == n) is { } gun && gun.Gunner.IsNone)
                {
                    ctx.Enqueue(new MountCommand("man", n, Gunner: who) { Tick = ctx.Tick + 1 });
                    Counters.Add("aim.auto_man");
                }
                StartAim(n, ctx.Enqueue, () => ctx.Tick);
            });
        if (_last?.Mounts.FirstOrDefault(m => m.Id == n) is { HasSpot: true })
            yield return new UiMenuVerb(context.Tr("Cease fire at the spot"), () => ctx.Enqueue(new MountCommand("unspot", n) { Tick = ctx.Tick + 1 }));
    }

    /// <summary>A gun's title on its panel and pick: Stobe's Foundry's maker's name and the gun (design doc section 14).</summary>
    string GunTitle(MountView m) => m.Kind switch
    {
        GunKind.Field => context.Tr("Stobe's Foundry Field Gun {1}", m.Id),
        GunKind.Howitzer => context.Tr("Stobe's Foundry Howitzer {1}", m.Id),
        GunKind.Catapult => context.Tr("Catapult {1}", m.Id),
        GunKind.Trebuchet => $"Counterweight Trebuchet {m.Id}",
        GunKind.Rocket => context.Tr("Stobe's Foundry Rocket Rack {1}", m.Id),
        _ => context.Tr("Stobe's Foundry Flak Cannon {1}", m.Id),
    };

    /// <summary>A transform that scales by <paramref name="scale"/>, turns the mesh's +Z along <paramref name="dir"/>, and places it.</summary>
    public static Matrix4x4 Along(Vector3 at, Vector3 dir, float scale, float roll = 0f)
    {
        var f = dir.LengthSquared() > 1e-6f ? Vector3.Normalize(dir) : Vector3.UnitZ;
        var rot = Quaternion.Normalize(FromTo(Vector3.UnitZ, f));
        var m = Matrix4x4.CreateScale(scale);
        if (roll != 0f) m *= Matrix4x4.CreateRotationZ(roll);
        return m * Matrix4x4.CreateFromQuaternion(rot) * Matrix4x4.CreateTranslation(at);
    }

    /// <summary>The shortest turn taking unit <paramref name="a"/> onto unit <paramref name="b"/>.</summary>
    public static Quaternion FromTo(Vector3 a, Vector3 b)
    {
        float d = Vector3.Dot(a, b);
        if (d < -0.9999f) return Quaternion.CreateFromAxisAngle(MathF.Abs(a.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY, MathF.PI);
        var c = Vector3.Cross(a, b);
        return Quaternion.Normalize(new Quaternion(c, 1 + d));
    }
}
