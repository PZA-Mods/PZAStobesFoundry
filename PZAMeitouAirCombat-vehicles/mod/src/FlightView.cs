// Stobe's Foundry by PZA: the pilot's side of the aircraft (slice 1, 2026-12-25): the chase camera, the mouse aim and the keys. Author: PZA.
// Licence: GPLv3 or later. Host side only: it reads the published PlaneView and sends PlaneCommand "input" once a tick.
//   aim     the mouse is locked (Meitou's own mouse look, as PZA's WASD mod uses it) and turns the aim; the camera looks along the aim, so
//           the crosshair is the middle of the screen, and the craft flies to it. A second mark shows where the nose is (user 2026-12-25:
//           "force the mouse to be dead center using our WASD crosshair ... and if they hold a button they can look around");
//   guns    the left button fires; a third mark shows where to point the nose to hit the flyer nearest to it;
//           "[ ]" shows where the rounds come down, "[*]" when the aim help has an enemy there (Core\GroundFire.cs);
//   strip   what the keys do now, under the readout (FlightStrip.cs);
//   bombs   (a bomber) the right button drops one, held the whole stick; a fourth mark shows where one would land; R switches to
//           the bomb sight, a view from under the belly at that place, and back;
//   hover   (a jump jet) Shift + B swings the pods: hover or wings. Hovering, W / S slide ahead and back, A / D left and right,
//           E / Q (or Up / Down) rise and sink, the mouse turns it on the spot; nothing pressed: it stands still. On the ground E lifts it off;
//   look    C held: the mouse turns the view alone, the craft keeps flying to the aim; let go, the view swings back. C is taken from the
//           game while flying (it is the stats window's key). Alt held: the cursor is free;
//   camera  an ICameraModifier behind the craft; the game's own camera is kept under it, a little ahead, so the world loads where it flies;
//   seat    N, with or without Shift (a craft with a Cabin): the view from the pilot's seat and back. The eye sits in the craft and banks with it, looks along the aim, C turns the
//           head (Core\SeatRule.cs); the dials show what the readout then leaves out;
//   zoom    the middle button and the wheel, on every craft (Core\ZoomRule.cs); the marks, the mouse and the kicks go with it;
//   wheels  U: up or down as set until the next landing (Core\Wheels.cs); S held at no throttle in the air: the airbrake (Flight.BrakeDrag);
//   keys    W / S throttle (S with none: brakes), A / D roll, Q / E rudder, Up / Down pitch; Esc hands the view back (stopped on the
//           ground: the pilot gets out). Nothing while typing or with a window open.
// Without the mouse-look hook (another Meitou) the pointer's place on the screen is the aim, as in the first test build.
using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Game.Host.Input;
using Meitou.Modding;
using Meitou.Simulation;
using PZA.MeitouUi;

namespace PZA.AirCombat.Meitou;

public sealed class FlightView : ICameraModifier
{
    /// <summary>How far above the craft (u; how far behind is the craft's own), the lens (rad), how fast the view swings to the path (1/s), the pointer's dead middle.</summary>
    const float Lens = 1.0f, Swing = 3.5f, Dead = 0.03f;
    /// <summary>Radians a pixel of mouse at mouse speed 1; the steepest aim; how fast the view follows the aim and comes back from a look (1/s).</summary>
    public const float Sensitivity = 0.0022f, SteepAim = 1.35f;
    const float Follow = 22f, Return = 7f;
    /// <summary>How far off the nose the aim may go, rad (69 degrees: every craft turns its hardest well before that), and how fast a hand can turn it, rad/s, with
    /// what may come at once after a rest, rad. Both hold whatever the mouse's DPI is (the user's is very high, 2026-12-26): a flick turns the craft, it does not
    /// throw the aim behind it.</summary>
    public const float AimCone = 1.2f, FlickRate = 2.5f, FlickBurst = 0.25f;
    static float s_spare = FlickBurst;
    static long s_moved;
    /// <summary>How far ahead of the craft the world's 3x3 zone block is centred while flying (s of flight, min/max horizontal lead u;
    /// kept under one zone = 4608 u so the craft's own zone always stays inside the 3x3 block while two zones ahead pre-load for strafing).</summary>
    const float Lead = 5.0f, MinLeadDist = 2000f, MaxLeadDist = 4200f;

    /// <summary>Where the simulation's camera focus should sit so NPCs ahead of a diving/flying craft are already loaded (pure).</summary>
    public static Vector2 LoadFocus(Vector3 at, Vector3 velocity, Vector3 look, Vector3? gunAt, bool flying)
    {
        if (!AirMath.Ok(at)) return Vector2.Zero;
        var here = new Vector2(at.X, at.Z);
        if (!flying) return here;
        if (gunAt is { } g && AirMath.Ok(g))
        {
            var dg = new Vector2(g.X - at.X, g.Z - at.Z);
            float len = dg.Length();
            if (len > 1f) return here + dg * (MathF.Min(len, MaxLeadDist) / len);
        }
        var vel = AirMath.Ok(velocity) ? new Vector2(velocity.X, velocity.Z) : Vector2.Zero;
        float speed = vel.Length();
        var dir = speed > 50f ? vel / speed
            : AirMath.Ok(look) && new Vector2(look.X, look.Z) is var lk && lk.LengthSquared() > 1e-4f ? Vector2.Normalize(lk)
            : Vector2.Zero;
        return dir == Vector2.Zero ? here : here + dir * Math.Clamp(speed * Lead, MinLeadDist, MaxLeadDist);
    }

    static bool s_active, s_ask;
    static readonly Cockpit s_cockpit = new();
    static string s_away = "";
    /// <summary>The rudder key, eased in and out (1/s), the clock it was last turned at (ticks), and where the camera last wanted to look.</summary>
    const float YawEase = 5f;
    static double s_clock;
    static Vector3 s_wantWas;
    static float s_speed, s_pace = 1f, s_load = 1f, s_fovBoost, s_buffetClock;
    static Vector3 s_seen;
    static int s_plane, s_kind;
    static float s_throttle, s_pitch, s_roll, s_yaw;
    static bool s_brake, s_haveLook;
    static Vector3 s_look = Vector3.UnitZ, s_want = Vector3.UnitZ, s_at;
    static Quaternion s_turn = Quaternion.Identity;
    /// <summary>The host's frame object: its snapshots and its place between two ticks are read again when the camera is placed (see Now).</summary>
    static ModFrame? s_frame;
    static float s_ground, s_behind = 170f, s_above = 32f;
    static long s_sent = -1;
    static string s_hud = "";
    /// <summary>The kick (PlaneFeel): how many shots' time the trigger has been down, how much of it shows (eases in and out), the gun, the last hit on the own hull.</summary>
    static double s_shots;
    static float s_kick, s_rate = 10f, s_hull = -1f, s_hurt = 1f;
    static byte s_size;
    static bool s_firing;
    static (string Text, string Arg)? s_say;
    /// <summary>A jump jet: the craft in view is one, the pilot wants it hovering, and the slide keys (left, up, ahead).</summary>
    static bool s_jump, s_hover, s_air, s_heli;
    static Vector3 s_slide;
    /// <summary>The bomb sight: on, its button's last state, where a bomb would land, the eye under the belly, the lens in use, the camera's eye.</summary>
    static bool s_sight, s_midKey;
    static Vector3? s_bomb, s_guns;
    static bool s_gunFoe;
    /// <summary>Rockets are what the right button lets go; where one would come down, and an enemy there.</summary>
    static bool s_rockets = true, s_rocketFoe, s_swap;
    static Vector3? s_rocket;
    static string[] s_strip = [];
    static Vector3 s_eye;
    static float s_lens = Lens;
    /// <summary>The height of the picture now (rad), widening slightly with airspeed for a stronger sense of speed.</summary>
    static float Wide => ZoomRule.Lens((Seated ? Cabin.Lens : s_lens) + (s_lens == Lens ? s_fovBoost * (1f - s_zoomWay) : 0f), s_bigger);
    /// <summary>Peripheral radial speed-rush blur (0..0.52) for BlastShader.uAscentBlur while flying fast.</summary>
    public static float SpeedBlur { get; private set; }
    /// <summary>The zoom: wanted, how far in (0 to 1), and how much bigger things are.</summary>
    static bool s_zoom;
    static float s_zoomWay, s_bigger = 1f;

    static void Zoom(bool wanted)
    {
        if (s_zoom != wanted) Counters.Add(wanted ? "flightview.zoom_in" : "flightview.zoom_out");
        s_zoom = wanted;
    }
    static void Unzoom() => (s_zoom, s_zoomWay, s_bigger) = (false, 0f, 1f);

    /// <summary>The wheel before the interface and the game's own camera see it: the pointer is hidden while the mouse is locked, and may lie on a list.</summary>
    static bool WheelPrefix(float __1, ref bool __result)
    {
        if (!Locked) return true;
        if (__1 != 0) Zoom(__1 > 0);
        __result = true;
        return false;
    }
    const float SightLens = SightRule.Lens, SightBoom = 20f, SightHeight = 20f;
    static float s_aimYaw, s_aimPitch, s_lookYaw, s_lookPitch;
    static bool s_hooked, s_lock, s_looking;
    static Vector3 s_nose = Vector3.UnitZ, s_view = Vector3.UnitZ;
    static MethodInfo? s_wasdHold, s_wasdRelease;
    static bool s_wasdChecked;

    public static bool Active => s_active;
    /// <summary>No view is open and a craft of the player's has a pilot: how to get back in (English); else empty.</summary>
    public static string Away => s_away;
    public static string Hud => s_hud;
    /// <summary>What the craft on its wheels still needs to take off (English, with its {1}); null: nothing to say.</summary>
    public static (string Text, string Arg)? Say => s_active ? s_say : null;
    /// <summary>The controls of the moment (FlightStrip), English; empty: switched off.</summary>
    public static string[] Strip => s_active ? s_strip : [];
    /// <summary>The mouse is the stick now (no window open, Alt not held).</summary>
    public static bool Locked => s_active && s_hooked && s_lock;
    public static bool Looking => s_looking;
    /// <summary>The view is open on this craft: its sounds are heard from inside it.</summary>
    public static bool Flies(int id) => s_active && s_plane == id;
    /// <summary>Before other mods' tweaks, and alone: a kill cam or a shake does not move the pilot's view.</summary>
    public int Priority => -50;

    public static string Open()
    {
        s_ask = true;
        return "the flight view opens on the craft with a pilot";
    }

    /// <summary>Shift + B with the view closed: into the cockpit again. False: no craft to get back into.</summary>
    public static bool Back()
    {
        if (s_active || s_away.Length == 0) return false;
        s_ask = true;
        Counters.Add("flightview.back");
        return true;
    }

    /// <summary>Esc: the view back to the game; on the ground and stopped, the pilot gets out.</summary>
    public static bool Esc(Action<SimCommand> send, long tick, AirView? view)
    {
        if (!s_active) return false;
        if (view?.Planes.FirstOrDefault(p => p.Id == s_plane) is { Id: > 0, Flying: false, Speed: < 5f }) send(new PlaneCommand("leave", s_plane) { Tick = tick + 1 });
        s_cockpit.Close();
        Stop("Esc");
        return true;
    }

    static void Stop(string why)
    {
        if (!s_active) return;
        s_active = s_haveLook = s_lock = s_looking = s_sight = false;
        s_frame = null;
        Unzoom();
        (WheelsSet, s_lower) = (null, 0f);
        (s_rocket, s_rockets, s_swap) = (null, true, false);
        (s_bomb, s_guns, s_lens, s_strip, s_say) = (null, null, Lens, [], null);
        (s_shots, s_kick, s_firing, s_hull, s_hurt) = (0, 0f, false, -1f, 1f);
        (s_load, s_fovBoost, s_buffetClock, SpeedBlur) = (1f, 0f, 0f, 0f);
        Wasd(false);
        WasdViewBack();
        s_held = null;
        s_hud = "";
        DroneFeed.FlightCamera(null);
        Counters.Add("flightview.close");
        Log.Line("flight view: closed (" + why + ")");
    }

    // ---------------------------------------------------------------- the locked mouse

    /// <summary>The hooks: Meitou's mouse look answers yes while flying, its mouse movement comes here too, C's down and up, and the game's
    /// drawn pointer is left out while the mouse is locked. Any of the first two missing: the pointer's place is the aim.</summary>
    public static string Patch(Harmony h)
    {
        var input = AccessTools.TypeByName("Meitou.Game.Host.Input.HostInput");
        var look = input is null ? null : AccessTools.Method(input, "MouseLook", Type.EmptyTypes);
        var move = input is null ? null : AccessTools.Method(input, "AddMouseDelta", [typeof(float), typeof(float)]);
        var key = AccessTools.Method(typeof(InputState), "SetKey", [typeof(Key), typeof(bool)]);
        if (look is null || move is null || key is null) return "flight view: no mouse look here; the pointer's place steers";
        HarmonyMethod Own(string name) => new(typeof(FlightView), name);
        h.Patch(look, postfix: Own(nameof(LookPostfix)));
        h.Patch(move, prefix: Own(nameof(MovePrefix)));
        h.Patch(key, prefix: Own(nameof(KeyPrefix)), postfix: Own(nameof(KeyPostfix)));
        s_hooked = true;
        int doors = 1;
        var handlers = AccessTools.TypeByName("Meitou.Game.Ui.UiHost") is { } host ? AccessTools.Method(host, "KeyInputTaken", [typeof(global::Meitou.Game.Ui.UiKeyInput)]) : null;
        if (handlers?.ReturnType == typeof(bool)) { h.Patch(handlers, prefix: Own(nameof(HandlersPrefix))); doors++; }
        var chord = AccessTools.Method(typeof(InputBindings), "TakeChord", [typeof(Key), typeof(KeyModifiers)]);
        if (chord?.ReturnType == typeof(bool)) { h.Patch(chord, prefix: Own(nameof(ChordPrefix))); doors++; }
        var panel = AccessTools.TypeByName("Meitou.Game.PlayerInterface")?.GetProperty("PointerPanel", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.PropertyType;
        int hidden = 0;
        foreach (var m in panel is null ? [] : AccessTools.GetDeclaredMethods(panel).Where(m => m.Name is "DrawPointer" or "DrawPointerBeside" && m.ReturnType == typeof(void)))
        {
            h.Patch(m, prefix: Own(nameof(PointerPrefix)));
            hidden++;
        }
        var wheel = AccessTools.TypeByName("Meitou.Game.PlayerInterface") is { } ui ? AccessTools.Method(ui, "UiScroll", [typeof(Vector2), typeof(float)]) : null;
        if (wheel is not null && wheel.ReturnType == typeof(bool)) h.Patch(wheel, prefix: Own(nameof(WheelPrefix)));
        else Log.Line("flight view: the wheel is not hooked; it zooms when no panel lies under the pointer");
        return $"flight view: mouse look, movement and C hooked; the plane's keys taken first at {doors} of 3 doors; pointer drawing hooked ({hidden})";
    }

    static void LookPostfix(ref bool __result) => __result |= Locked;
    static bool PointerPrefix() => !Locked;

    static void MovePrefix(float dx, float dy)
    {
        if (!Locked || !float.IsFinite(dx + dy)) return;
        float speed = (float)AirSettings.Now.PlaneMouse * (s_lens != Lens ? 0.5f : 1f) / s_bigger;   // the sight and the zoom are narrow: finer
        bool invert = AirSettings.Now.PlaneInvert;
        if (s_looking)
        {
            float was = s_lookYaw;
            Turn(ref s_lookYaw, ref s_lookPitch, dx, dy, speed, invert, 1.5f);
            if (Seated) s_lookYaw = SeatRule.Turned(was, s_lookYaw);
        }
        else
        {
            long t = System.Diagnostics.Stopwatch.GetTimestamp();
            float share = Flick(ref s_spare, dx, dy, speed, (float)((t - s_moved) / (double)System.Diagnostics.Stopwatch.Frequency));
            s_moved = t;
            if (share < 1) Counters.Add("flightview.flick_held");
            float off = AirMath.Angle(Dir(s_aimYaw, s_aimPitch), s_nose);
            Turn(ref s_aimYaw, ref s_aimPitch, dx * share, dy * share, speed, invert, SteepAim);
            if (Rein(ref s_aimYaw, ref s_aimPitch, s_nose, MathF.Max(AimCone, off))) Counters.Add("flightview.cone_held");
        }
    }

    static void KeyPostfix(Key key, bool down)
    {
        if (!down && s_held == key) s_held = null;
        if (!down) DroneFeed.KeyUp(key);
        if (key == Key.C) s_looking = down && Locked && !PzaUi.Typing;
    }

    /// <summary>The interface's key hook: C while the mouse is locked is the look round, not the game's stats window.</summary>
    public static bool TakeLook(Key key)
    {
        if (key != Key.C || !Locked) return false;
        s_looking = true;
        Counters.Add("flightview.look");
        return true;
    }

    // The game gives a key either to the interface's hooks or to the tick, never to both, and before the hooks to a chord another mod bound (CATS's Shift + N). So the
    // plane's keys are taken at each of the three doors, ahead of every other mod. Until 0.39.0 the hook took Shift + N and Shift + T and the tick was to act on them:
    // neither ever did anything while the interface was shown.

    /// <summary>A key going down with a craft in view: true: it was the plane's, and nobody else gets it.</summary>
    public static bool TakeKey(Key key, bool shift, bool ctrl, bool alt)
    {
        if (Mine(key, shift, ctrl, alt) is not (var what and not PlaneKey.None)) return false;
        if (s_hooked && s_held == key) return true;   // the keyboard's own repeat
        s_held = key;
        if (what == PlaneKey.Supply) s_supply = true;
        else if (what == PlaneKey.Bail) s_bail = true;
        else if (what == PlaneKey.Seat) SwapSeat();
        else if (what == PlaneKey.Wheels)
        {
            if (s_air && Airframe.Of(s_kind).Folding.Length > 0) { WheelsSet = !WheelsUp; Counters.Add("flightview.wheels"); }
        }
        else if (what == PlaneKey.Sight) { s_sight = !s_sight; Counters.Add("flightview.sight"); }
        else if (what == PlaneKey.Weapon) s_swap = true;
        else if (what == PlaneKey.Pods)
        {
            CamExit.MarkShiftB();   // the game's build mode has B
            SwingPods();
        }
        else Counters.Add("flightview.key_quiet");
        Log.Line($"flight view: took {(shift ? "Shift + " : "")}{key} ({what})");
        return true;
    }
    static Key? s_held;
    /// <summary>Test runs only: the key pressed before is up again.</summary>
    public static void LetGo() => s_held = null;
    /// <summary>Test runs only: C held and the mouse moved so far round (rad).</summary>
    public static void LookTo(float yaw, float pitch) => (s_looking, s_lookYaw, s_lookPitch) = (true, yaw, pitch);
    /// <summary>The wheels as the pilot set them (true: up) until the next landing; null: by themselves. And as they are drawn now.</summary>
    public static bool? WheelsSet { get; private set; }
    public static bool WheelsUp;

    static PlaneKey Mine(Key key, bool shift, bool ctrl, bool alt) =>
        !s_active || PzaUi.Typing || CamExit.TextInputFocused ? PlaneKey.None : KeyRule.Of(key, shift, ctrl, alt, s_wasdKeys, s_jump && !s_heli, s_air && Sights(Airframe.Of(s_kind)), Airframe.Of(s_kind) is { Rockets: not null, Bombs: not null });
    /// <summary>It has a bomb sight: bombs in a bay, not one under a fighter.</summary>
    static bool Sights(Airframe craft) => craft is { Bombs: not null, Rockets: null };

    /// <summary>The interface's key handlers, all mods': ours first.</summary>
    static bool HandlersPrefix(global::Meitou.Game.Ui.UiKeyInput __0, ref bool __result)
    {
        if (__0.Kind != global::Meitou.Game.Ui.UiKeyInputKind.Down || !TakeKey(__0.Key, __0.Shift, __0.Ctrl, __0.Alt)) return true;
        __result = true;
        return false;
    }

    /// <summary>Another mod's chord on a key of the plane's: not now. The game then puts the key into the tick, where KeyPrefix takes it.</summary>
    static bool ChordPrefix(Key __0, KeyModifiers __1, ref bool __result)
    {
        if (__1 == KeyModifiers.None || Mine(__0, (__1 & KeyModifiers.Shift) != 0, (__1 & KeyModifiers.Ctrl) != 0, (__1 & KeyModifiers.Alt) != 0) == PlaneKey.None) return true;
        __result = true;
        return false;
    }

    /// <summary>The door to the tick (the interface hidden, or a chord): a key of the plane's never gets in, so no mod's Resolve hook sees it.</summary>
    static bool KeyPrefix(InputState __instance, Key key, bool down)
    {
        if (!down || !s_active) return true;
        bool Held(Key a, Key b) => __instance.IsHeld(a) || __instance.IsHeld(b);
        return !TakeKey(key, Held(Key.LeftShift, Key.RightShift), Held(Key.LeftControl, Key.RightControl), Held(Key.LeftAlt, Key.RightAlt));
    }

    static void SwapSeat()
    {
        if (!s_hooked) return;   // without the mouse look the pointer steers, and it needs the level picture
        if (Airframe.Of(s_kind).Cabin is null) { s_noSeat = true; return; }
        s_inSeat = !s_inSeat;
        s_haveSeat = false;
        Counters.Add(s_inSeat ? "flightview.seat" : "flightview.chase");
        Log.Line(s_inSeat ? "flight view: from the seat" : "flight view: from behind");
    }
    /// <summary>The seat is wanted (kept from craft to craft while the game runs); a craft without a cockpit was asked; the picture has turned to the seat; its roll; a focus set.</summary>
    static bool s_inSeat, s_noSeat, s_haveSeat, s_focus;
    static float s_rollNow;
    public const string NoSeat = "This aircraft has no view from the seat yet";
    /// <summary>The picture is from the pilot's seat now.</summary>
    public static bool Seated => s_active && s_haveLook && s_inSeat && s_hooked && Airframe.Of(s_kind).Cabin is not null;
    /// <summary>True once after the key was pressed in a craft without a cockpit to see.</summary>
    public static bool SeatMissing()
    {
        bool was = s_noSeat;
        s_noSeat = false;
        return was;
    }
    /// <summary>The stick as the pilot moves it: to the right and ahead, -1 to 1: toward the aim, and the keys.</summary>
    public static Vector2 Stick()
    {
        var off = Vector3.Transform(Dir(s_aimYaw, s_aimPitch), Quaternion.Conjugate(s_turn));
        return new(Math.Clamp(-off.X * 2.5f - s_roll, -1f, 1f), Math.Clamp(-off.Y * 2.5f + s_pitch * -1f, -1f, 1f));
    }

    static bool s_supply, s_supplied, s_bail;
    public const string PlaneSupplied = "Aircraft resupplied: guns, bombs, rockets and hull";
    /// <summary>True once after the key was taken: the frame says so on the screen.</summary>
    public static bool Supplied()
    {
        bool was = s_supplied;
        s_supplied = false;
        return was;
    }

    /// <summary>A jump jet's pods the other way (Shift + B). False: nothing here to swing.</summary>
    public static bool SwingPods()
    {
        if (!s_active || !s_jump || s_heli) return false;
        s_hover = !s_hover;
        s_slide = Vector3.Zero;
        s_throttle = s_hover || !s_air ? 0f : 1f;   // to the wings in the air: full thrust; the pilot takes it back when it flies
        Counters.Add("flightview.pods");
        return true;
    }

    /// <summary>The share of a mouse step that the aim takes, <paramref name="dt"/> s after the last one: all of it up to FlickRate, no more than that rate beyond.</summary>
    public static float Flick(ref float spare, float dx, float dy, float speed, float dt)
    {
        spare = Math.Clamp((float.IsFinite(spare) ? spare : 0f) + (dt > 0 ? FlickRate * MathF.Min(dt, 1f) : 0f), 0f, FlickBurst);
        float step = MathF.Sqrt(dx * dx + dy * dy) * Gain(speed);
        if (!(step > 0)) return 1f;
        float share = float.IsFinite(step) ? MathF.Min(1f, spare / step) : 0f;
        spare = MathF.Max(0f, spare - (share < 1 ? spare : step));
        return share;
    }

    /// <summary>The aim no further than <paramref name="cone"/> rad off the nose: at the edge it slides along it. True: it was held.</summary>
    public static bool Rein(ref float yaw, ref float pitch, Vector3 nose, float cone)
    {
        var to = Dir(yaw, pitch);
        if (!AirMath.Ok(nose) || !(nose.LengthSquared() is > 1e-6f and < 1e12f) || !float.IsFinite(cone)) return false;
        nose = Vector3.Normalize(nose);
        if (!(AirMath.Angle(to, nose) > cone)) return false;
        var side = to - nose * Vector3.Dot(to, nose);
        if (!(side.LengthSquared() > 1e-8f)) return false;
        var held = nose * MathF.Cos(cone) + Vector3.Normalize(side) * MathF.Sin(cone);
        (yaw, pitch) = (MathF.Atan2(held.X, held.Z), Math.Clamp(MathF.Asin(Math.Clamp(held.Y, -1f, 1f)), -SteepAim, SteepAim));
        return true;
    }

    /// <summary>Radians a dot of mouse.</summary>
    static float Gain(float speed) => Sensitivity * (float.IsFinite(speed) ? Math.Clamp(speed, 0.005f, 10f) : 1f);

    /// <summary>A mouse step on a heading and a climb: right turns right (the heading falls), down looks down (<paramref name="invert"/>: up).</summary>
    public static void Turn(ref float yaw, ref float pitch, float dx, float dy, float speed, bool invert, float steep)
    {
        if (!float.IsFinite(dx + dy + yaw + pitch)) return;
        float k = Gain(speed);
        dx = Math.Clamp(dx, -2000f, 2000f);
        dy = Math.Clamp(dy, -2000f, 2000f);
        yaw = (float)Flight.Wrap(yaw - dx * k);
        pitch = Math.Clamp(pitch + (invert ? dy : -dy) * k, -steep, steep);
    }

    public static Vector3 Dir(float yaw, float pitch) => new(MathF.Cos(pitch) * MathF.Sin(yaw), MathF.Sin(pitch), MathF.Cos(pitch) * MathF.Cos(yaw));

    /// <summary>Where a direction lies on the screen for a level camera looking along <paramref name="look"/>; null behind it or past the edge.</summary>
    public static Vector2? Project(Vector3 dir, Vector3 look, Vector2 screen, float lens, float roll = 0f)
    {
        if (!AirMath.Ok(dir) || !AirMath.Ok(look) || !(screen.X > 1) || !(screen.Y > 1)) return null;
        var right = Vector3.Cross(look, Vector3.UnitY);
        if (!(right.LengthSquared() > 1e-8f)) return null;
        right = Vector3.Normalize(right);
        var up = Vector3.Cross(right, look);
        float z = Vector3.Dot(dir, look);
        if (!(z > 0.05f)) return null;
        float tan = MathF.Tan(lens / 2), x = Vector3.Dot(dir, right) / z / (tan * screen.X / screen.Y), y = Vector3.Dot(dir, up) / z / tan;
        if (roll != 0f)
        {
            // the camera leans to the right by it: the picture turns the other way
            float wide = screen.X / screen.Y, c = MathF.Cos(roll), s = MathF.Sin(roll);
            (x, y) = ((x * wide * c - y * s) / wide, x * wide * s + y * c);
        }
        return MathF.Abs(x) <= 1 && MathF.Abs(y) <= 1 ? new Vector2((x + 1) / 2 * screen.X, (1 - y) / 2 * screen.Y) : null;
    }

    static Vector3? s_lead;
    static float s_leadRange;
    /// <summary>How far and how far off the nose (rad) a target still gets its lead mark.</summary>
    const float LeadRange = 12000f, LeadCone = 0.6f;

    /// <summary>The lead mark: of the flyers not of the player's side before the nose, the one nearest to it; where the nose must point to hit it.</summary>
    static void FindLead(AirView view, PlaneView own, Vector3 at) => (s_lead, s_leadRange) = LeadOf(view, own, at, s_heli && s_hooked ? Dir(s_aimYaw, s_aimPitch) : s_nose);

    public static (Vector3? Dir, float Range) LeadOf(AirView view, PlaneView own, Vector3 at, Vector3 nose)
    {
        Vector3? found = null;
        float far = 0f;
        var guns = Airframe.Of(own.Kind).Guns;
        float best = LeadCone;
        void Try(Vector3 target, Vector3 its)
        {
            var d = target - at;
            float range = d.Length();
            if (!(range > 1f) || range > LeadRange || AirMath.Angle(nose, d) is var off && off >= best || AirGuns.Lead(at, own.Velocity, target, its, guns.Speed, guns.Life) is not { } lead) return;
            // a turret allows for its own craft's speed and the drop: the aim goes where that brings the round onto the target
            (best, found, far) = (off, Airframe.Of(own.Kind).Heli is null ? lead.Dir : Heli.AimFor(lead.Dir, own.Velocity, guns.Speed), range);
        }
        foreach (var q in view.Planes) if (q.Id != own.Id && q.Flying && q.Health > 0 && q.Faction != own.Faction) Try(q.At, q.Velocity);
        foreach (var q in view.Drones) if (q.State != 3 && q.Faction != own.Faction) Try(q.At, q.Velocity);
        foreach (var q in view.Copters) if (q.Faction != own.Faction) Try(q.At, q.Velocity);
        return (found, far);
    }

    /// <summary>The lead mark on this screen and the target's distance, m; null: no target in reach of the guns.</summary>
    public static (Vector2 At, float Metres)? LeadMark(Vector2 screen) =>
        s_active && s_haveLook && s_lead is { } dir && Project(dir, s_view, screen, Wide, s_rollNow) is { } at ? (at, s_leadRange / 10f) : null;

    /// <summary>The two marks on this screen: the aim (the crosshair; the middle unless looking round) and the nose.</summary>
    public static (Vector2? Aim, Vector2? Nose) Marks(Vector2 screen) => !s_active || !s_haveLook ? (null, null)
        : (s_hooked ? Project(Dir(s_aimYaw, s_aimPitch), s_view, screen, Wide, s_rollNow) : null, Project(s_nose, s_view, screen, Wide, s_rollNow));

    /// <summary>Where a bomb let go now would land, on this screen, and how far off (m); On false: it lies past the edge, the mark waits at the bottom.</summary>
    public static (Vector2 At, float Metres, bool On)? BombMark(Vector2 screen)
    {
        if (!s_active || !s_haveLook || s_bomb is not { } b || !(screen.X > 1) || !(screen.Y > 1)) return null;
        var d = b - s_eye;
        float metres = Vector3.Distance(b, s_at) / 10f;
        return d.LengthSquared() > 1f && Project(Vector3.Normalize(d), s_view, screen, Wide, s_rollNow) is { } at ? (at, metres, true) : (new Vector2(screen.X / 2, screen.Y - 90), metres, false);
    }

    /// <summary>Where the guns' rounds would come down, on this screen, how far off (m), and whether the aim help has an enemy there; null: out of reach or off the picture.</summary>
    public static (Vector2 At, float Metres, bool Foe)? GunMark(Vector2 screen)
    {
        if (!s_active || !s_haveLook || s_guns is not { } g) return null;
        var d = g - s_eye;
        return d.LengthSquared() > 1f && Project(Vector3.Normalize(d), s_view, screen, Wide, s_rollNow) is { } at ? (at, Vector3.Distance(g, s_at) / 10f, s_gunFoe) : null;
    }

    /// <summary>Where a rocket let go now would come down, as GunMark.</summary>
    public static (Vector2 At, float Metres, bool Foe)? RocketMark(Vector2 screen)
    {
        if (!s_active || !s_haveLook || s_rocket is not { } g) return null;
        var d = g - s_eye;
        return d.LengthSquared() > 1f && Project(Vector3.Normalize(d), s_view, screen, Wide, s_rollNow) is { } at ? (at, Vector3.Distance(g, s_at) / 10f, s_rocketFoe) : null;
    }

    /// <summary>The game's windows worked with the cursor (as PZA's WASD mod lists them): the mouse is theirs while one is open.</summary>
    static readonly HashSet<string> CursorWindows =
        ["inventory", "bag", "loot", "loot-bag", "trader", "limbs", "overview", "prospect", "dialogue", "message", "menu", "build", "tutorials", "editor", "stats", "file", "save", "load"];

    static bool MouseFree(ModFrame f) => f.ModalOpen || f.TextInputFocused || f.Alt || f.ContextMenuOpen || f.DialogueOpen || f.PhotoModeActive || f.BuildModeActive || PzaUi.Typing
        || f.OpenScreens.Any(s => CursorWindows.Contains(s) || s.StartsWith("pza.", StringComparison.Ordinal));

    /// <summary>PZA's WASD mod, when it is there: no walking orders for the pilot while flying (a 30-tick hold, renewed each frame).</summary>
    static void Wasd(bool hold) => HoldWalk("pza.flight", hold);

    /// <summary>The game's key door is hooked, so a key's release is seen (KeyPostfix).</summary>
    public static bool SeesKeys => s_hooked;

    /// <summary>The same hold for <paramref name="who"/>: the drone's camera uses the walking keys too.</summary>
    public static void HoldWalk(string who, bool hold)
    {
        if (!s_wasdChecked)
        {
            s_wasdChecked = true;
            var t = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("PZA.WASDControl.Meitou.WasdApi")).FirstOrDefault(x => x is not null);
            s_wasdHold = t?.GetMethod("HoldSteering", [typeof(string), typeof(int)]);
            s_wasdRelease = t?.GetMethod("ReleaseSteering", [typeof(string)]);
            s_wasdNormal = t?.GetMethod("SetNormalView", [typeof(string)]);
            (s_wasdOn, s_wasdActive, s_wasdName, s_wasdList) = (t?.GetProperty("On"), t?.GetProperty("ViewActive"), t?.GetProperty("ViewName"), t?.GetProperty("Keys"));
            s_wasdSet = t?.Assembly.GetType("PZA.WASDControl.Meitou.Views")?.GetMethod("Set");
        }
        try { if (hold) s_wasdHold?.Invoke(null, [who, 30]); else s_wasdRelease?.Invoke(null, [who]); }
        catch (Exception e) { Log.Exception("flight view (WASD hold)", e); s_wasdHold = null; }
    }

    static System.Reflection.MethodInfo? s_wasdNormal, s_wasdSet;
    static System.Reflection.PropertyInfo? s_wasdOn, s_wasdActive, s_wasdName, s_wasdList;
    /// <summary>That mod's keys as bound now, its view found at boarding, and the world it was in.</summary>
    static List<Key> s_wasdKeys = [];
    static string s_wasdView = "";
    static int s_wasdWorld, s_world, s_wasdRead;

    /// <summary>The WASD mod's own close view now ("Shoulder", "First", "Gun"), or empty.</summary>
    static string WasdViewNow()
    {
        try { return s_wasdActive?.GetValue(null) is true ? s_wasdName?.GetValue(null) as string ?? "" : ""; }
        catch (Exception e) { Log.Exception("flight view (WASD view)", e); s_wasdActive = null; return ""; }
    }

    /// <summary>Each frame: a view of that mod's steps aside (it writes the lens and hides the pilot's head), however it came on; its keys are read anew every second or so.</summary>
    static void WasdAside()
    {
        try
        {
            if (s_wasdRead-- <= 0) (s_wasdKeys, s_wasdRead) = (KeyRule.Read(s_wasdList?.GetValue(null) as string[]), 60);
            if (WasdViewNow().Length > 0 && s_wasdNormal?.Invoke(null, ["pza.flight"]) is true) Counters.Add("flightview.wasd_aside");
        }
        catch (Exception e) { Log.Exception("flight view (WASD aside)", e); s_wasdNormal = null; s_wasdList = null; }
    }

    static void WasdViewBack()
    {
        string found = s_wasdView;
        s_wasdView = "";
        try
        {
            if (s_wasdSet is null || !KeyRule.GiveBack(found, s_wasdWorld == s_world, s_wasdOn?.GetValue(null) is true, WasdViewNow().Length > 0)) return;
            s_wasdSet.Invoke(null, [Enum.Parse(s_wasdSet.GetParameters()[0].ParameterType, found), (Action<string>)(_ => { })]);
            Counters.Add("flightview.wasd_back");
            Log.Line("flight view: the WASD mod's " + found + " view is back");
        }
        catch (Exception e) { Log.Exception("flight view (WASD view back)", e); s_wasdSet = null; }
    }

    /// <summary>A control tick's keys (InputBindings.Resolve postfix, through CamExit).</summary>
    public static void Input(TickInput input)
    {
        if (Locked && !PzaUi.Typing && input.Wheel != 0) Zoom(input.Wheel > 0);   // only where the hook above is missing
        if (!s_active || PzaUi.Typing || input.IsDown(Key.LeftControl) || input.IsDown(Key.RightControl) || input.IsDown(Key.LeftAlt) || input.IsDown(Key.RightAlt))
        {
            // Shift held does not count: many hold it out of habit (it is the throttle or the boost elsewhere), and it took W away
            (s_pitch, s_roll, s_yaw, s_brake, s_slide) = (0, 0, 0, false, Vector3.Zero);
            return;
        }
        float Two(Key plus, Key minus) => (input.IsDown(plus) ? 1f : 0f) - (input.IsDown(minus) ? 1f : 0f);
        const float step = 1f / 45;   // full throttle in about a second and a half of control ticks
        s_slide = Vector3.Zero;
        if (s_heli || s_jump && s_hover)
        {
            s_slide = new Vector3(Two(Key.A, Key.D), Math.Clamp(Two(Key.E, Key.Q) + Two(Key.Up, Key.Down), -1f, 1f), Two(Key.W, Key.S));
            (s_pitch, s_roll, s_yaw, s_brake) = (0, 0, 0, false);
            return;
        }
        s_brake = input.IsDown(Key.S) && s_throttle <= 0f;
        s_throttle = Math.Clamp(s_throttle + Two(Key.W, Key.S) * step, 0f, 1f);
        s_roll = Two(Key.A, Key.D);     // left is the positive bank and the positive heading
        s_yaw += Math.Clamp(Two(Key.Q, Key.E) - s_yaw, -YawEase / 30, YawEase / 30);
        s_pitch = Two(Key.Down, Key.Up);   // Down pulls the stick back
    }

    /// <summary>The host frame: opens on the player's craft, eases the view, sends the stick once a tick.</summary>
    public static void Frame(AirView view, AirView? before, ModFrame f, Action<SimCommand> send)
    {
        s_world = f.WorldNumber;
        var mine = f.TitleOpen ? [] : view.Planes.Where(v => !v.Pilot.IsNone && v.Faction == view.PlayerFaction && !FoundryApi.IsPlaneViewHeld(v.Id, f.Tick)).ToArray();
        if (mine.Length == 0) { Stop("no craft with a pilot"); s_cockpit.Clear(); (s_ask, s_away) = (false, ""); return; }
        static long Who(CharacterId id) => id.IsNone ? 0 : ((long)(id.Slot + 1) << 32) | (uint)id.Generation;
        var (seat, why) = s_cockpit.Next([.. mine.Select(v => new Seat(v.Id, Who(v.Pilot), Who(v.Second)))], [.. f.Selected.Select(Who)], s_ask);
        s_ask = false;
        if (why.Length > 0) { Log.Line($"flight view: {why}: {(seat == 0 ? "handed back, the craft flies on level" : $"plane {seat}")}"); Counters.Add("flightview.switched"); }
        if (f.Tick != s_sent)
            // every craft nobody looks out of holds its heading, level, at the throttle it had; its trigger is up
            foreach (var q in mine)
                if (q.Id != seat) send(new PlaneCommand("input", q.Id) { Tick = f.Tick + 1, Throttle = q.Throttle, Arcade = AirSettings.Now.PlaneArcade, Brake = !q.Flying, Hover = q.HoverWanted });
        if (seat == 0)
        {
            Stop(why.Length > 0 ? why : "no craft");
            (s_sent, s_away) = (f.Tick, "Shift + B, or select the pilot: back into the cockpit");
            return;
        }
        s_away = "";
        var p = mine.First(v => v.Id == seat);
        if (!s_active)
        {
            (s_wasdView, s_wasdWorld) = ("", s_world);
            Wasd(true);   // finds the mod
            if (WasdViewNow() is { Length: > 0 } theirs) { s_wasdView = theirs; Log.Line("flight view: the WASD mod's " + theirs + " view waits until the craft is left"); }
            (s_active, s_plane, s_throttle, s_haveLook) = (true, p.Id, p.Throttle, false);
            Counters.Add("flightview.open");
            Log.Line($"flight view: open on plane {p.Id}");
        }
        if (s_plane != p.Id) Unzoom();
        if (s_plane != p.Id || !p.Flying) WheelsSet = null;
        if (s_plane != p.Id) (s_haveLook, s_throttle) = (false, p.Throttle);   // another craft: its own aim and throttle
        if (s_plane != p.Id || !s_haveLook) s_hover = p.HoverWanted;
        (s_plane, s_kind) = (p.Id, p.Kind);
        (s_jump, s_air, s_heli) = (Airframe.Of(p.Kind).Hovers, p.Flying, Airframe.Of(p.Kind).Heli is not null);
        if (s_heli) (s_hover, s_throttle) = (true, 0f);
        s_frame = f;
        (s_speed, s_pace, s_load) = (p.Velocity.Length(), f.Paused ? 0f : (float)f.Speed, p.Load);
        float speedK = Math.Clamp((p.Speed - 100f) / 120f, 0f, 1f);
        float lowBonus = p.Flying && p.Above < 60f ? (1f - p.Above / 60f) * 0.22f : 0f;
        float gBonus = Math.Clamp((MathF.Abs(p.Load) - 3.5f) / 5f, 0f, 0.20f);
        SpeedBlur = p.Flying && !p.Hovering ? Math.Clamp(speedK * (0.36f + lowBonus) + gBonus, 0f, 0.52f) * (1f - 0.7f * s_zoomWay) : 0f;
        // the rudder turns the craft flat: the aim goes with it, by the craft's own clock, so nothing is left to bank for
        double clock = f.Tick + Math.Clamp(f.Alpha, 0f, 1f), gone = Math.Clamp(clock - s_clock, 0, 6);
        s_clock = clock;
        if (s_haveLook && p.Flying && !p.Hovering && s_yaw != 0) { s_aimYaw = (float)Flight.Wrap(s_aimYaw + s_yaw * Flight.RudderTurn(Airframe.Of(p.Kind).Spec, p.Speed) * gone / 30); Counters.Add("flightview.rudder_frames"); }
        var (at, turn, ground) = Place(p, before, f.Alpha);
        (s_at, s_turn, s_ground) = (at, turn, ground);
        (s_behind, s_above) = (Airframe.Of(p.Kind).Behind, Airframe.Of(p.Kind).Above);
        float dt = (float)Math.Clamp(f.Seconds, 0, 0.1);
        s_nose = Vector3.Transform(Vector3.UnitZ, turn);
        var load = Airframe.Of(p.Kind).Bombs;
        s_bomb = p.BombAt is { } b1 && before?.Planes.FirstOrDefault(q => q.Id == p.Id).BombAt is { } b0 ? Vector3.Lerp(b0, b1, Math.Clamp(f.Alpha, 0f, 1f)) : p.BombAt;
        // carried from tick to tick like the craft; a jump (from a wall to the ground behind it) is not smoothed
        s_guns = p.GunAt is { } g1 && before?.Planes.FirstOrDefault(q => q.Id == p.Id).GunAt is { } g0 && Vector3.Distance(g0, g1) < 400f ? Vector3.Lerp(g0, g1, Math.Clamp(f.Alpha, 0f, 1f)) : p.GunAt;
        s_gunFoe = p.GunFoe;
        bool mid = Locked && f.Held(MouseButton.Middle);
        // with rockets and a bomb aboard the right button lets the rockets go first, then the bomb; O picks (while the button is down it waits)
        var rails = Airframe.Of(p.Kind).Rockets;
        if (rails is not null)
        {
            bool was = s_rockets;
            bool held = Locked && f.Held(MouseButton.Right);
            s_rockets = AirRockets.Pick(s_rockets, s_swap, held, p.Rockets, p.Bombs);
            s_swap &= held;
            if (was != s_rockets) Counters.Add("flightview.stores");
            if (s_rockets) s_bomb = null;
        }
        s_rocket = p.RocketAt is { } r1 && before?.Planes.FirstOrDefault(q => q.Id == p.Id).RocketAt is { } r0 && Vector3.Distance(r0, r1) < 400f ? Vector3.Lerp(r0, r1, Math.Clamp(f.Alpha, 0f, 1f)) : p.RocketAt;
        s_rocketFoe = p.RocketFoe;
        if (mid && !s_midKey) Zoom(!s_zoom);
        s_midKey = mid;
        bool sight = s_sight && s_hooked && load is not null && rails is null && p.Flying && p.Above > SightHeight;
        s_lens = sight ? SightLens : Lens;
        var belly = load is null ? Vector3.Zero : Vector3.Transform(load.Eye, turn);
        Wasd(true);
        WasdAside();
        bool free = !f.ModalOpen && !f.TextInputFocused;
        Vector3 want, aim;
        if (s_hooked)
        {
            if (!s_haveLook) (s_aimYaw, s_aimPitch, s_lookYaw, s_lookPitch) = (MathF.Atan2(s_nose.X, s_nose.Z), Math.Clamp(MathF.Asin(Math.Clamp(s_nose.Y, -1f, 1f)), -SteepAim, SteepAim), 0f, 0f);
            bool lockNow = !MouseFree(f);
            if (lockNow != s_lock)
            {
                Counters.Add(lockNow ? "flightview.locked" : "flightview.unlocked");
                Log.Line(lockNow ? "flight view: mouse locked" : $"flight view: mouse free (Alt {f.Alt}, modal {f.ModalOpen}, typing {f.TextInputFocused}, menu {f.ContextMenuOpen}, talk {f.DialogueOpen}, windows {string.Join(",", f.OpenScreens)})");
            }
            s_lock = lockNow;
            if (!s_lock) s_looking = false;
            if (!s_looking) (s_lookYaw, s_lookPitch) = (s_lookYaw * MathF.Exp(-Return * dt), s_lookPitch * MathF.Exp(-Return * dt));
            aim = Dir(s_aimYaw, s_aimPitch);
            float lower = s_bomb is { } mark && !s_looking && !sight && !Seated && Vector3.Distance(mark, at) > 10f ? SightRule.Lower(s_aimPitch, MathF.Asin(Math.Clamp((mark.Y - at.Y) / Vector3.Distance(mark, at), -1f, 1f)), s_zoomWay) : 0f;
            s_lower = lower + (s_lower - lower) * MathF.Exp(-3f * dt);
            want = Wanted(turn);
            // the sight looks where a bomb would land; none left: ahead and down, as the last one fell
            if (sight && !s_looking) want = s_bomb is { } land && Vector3.Distance(land, at + belly) > 10f ? Over(land - at - belly) : Dir(MathF.Atan2(s_nose.X, s_nose.Z), -0.5f);
        }
        else
        {
            want = p.Velocity.LengthSquared() > 25f ? Vector3.Normalize(p.Velocity) : s_nose;
            aim = Vector3.Zero;
        }
        s_want = want;   // the camera eases toward it (ModifyCamera)
        if (!s_haveLook) s_view = s_look = s_wantWas = want;
        s_haveLook = true;
        var focus = LoadFocus(at, p.Velocity, s_look, s_guns, p.Flying);
        DroneFeed.FlightCamera((focus, MathF.Atan2(-s_look.X, -s_look.Z)));
        if (!s_hooked) aim = free ? Aim(s_look, f.Pointer, f.ScreenSize, Lens) : s_look;

        if (s_bail)
        {
            s_bail = false;
            send(new PlaneCommand("bail", p.Id) { Tick = f.Tick + 1 });
            s_cockpit.Close();
            Stop("bail");
            Counters.Add("flightview.bail");
            return;
        }
        if (s_supply)
        {
            s_supply = false;
            send(new PlaneCommand("resupply", p.Id) { Tick = f.Tick + 1 });
            s_supplied = true;
            Counters.Add("flightview.supply");
        }
        if (f.Tick != s_sent)
        {
            s_sent = f.Tick;
            send(new PlaneCommand("input", p.Id)
            {
                Tick = f.Tick + 1, Aim = aim, Throttle = s_throttle, Pitch = free ? s_pitch : 0, Roll = free ? s_roll : 0, Yaw = free ? s_yaw : 0,
                Brake = s_brake, Arcade = AirSettings.Now.PlaneArcade, Fire = free && Locked && f.Held(MouseButton.Left), Drop = free && Locked && f.Held(MouseButton.Right), Rockets = rails is not null && s_rockets,
                Help = AirSettings.Now.PlaneHelp, Hover = s_jump && s_hover, Slide = free ? s_slide : Vector3.Zero,
            });
        }
        var guns = Airframe.Of(p.Kind).Guns;
        (s_firing, s_rate, s_size) = (p.Firing && !f.Paused, guns.Rate * (float)Math.Clamp(f.Speed, 0.1, 3), PlaneFeel.SizeOf(guns));
        if (s_hull >= 0 && p.Health < s_hull - 0.01f && !f.Paused) s_hurt = 0f;
        s_hull = p.Health;
        FindLead(view, p, at);
        s_strip = AirSettings.Now.PlaneStrip ? FlightStrip.For(new StripState(p.Flying, s_jump, s_hover, load is not null, sight, s_lock, s_hooked, p.Speed < 2f) { Heli = s_heli, Rockets = rails is not null, Picked = s_rockets, Cabin = Airframe.Of(p.Kind).Cabin is not null, Seated = Seated, Zoomed = s_zoom, Idle = s_throttle <= 0f, Folding = Airframe.Of(p.Kind).Folding.Length > 0, WheelsUp = WheelsUp }) : [];
        s_say = Wheels.Warn(WheelsSet, p.Flying, p.Above, p.Velocity.Y / Planes.U, p.Speed, (float)Airframe.Of(p.Kind).Spec.Stall(), p.Throttle) ? (FlightStrip.WheelsWarning, "")
            : p.Flying || s_jump && s_hover ? null : FlightStrip.Roll(p.Speed, s_throttle, (float)(Flight.LiftOff * Airframe.Of(p.Kind).Spec.Stall(p.At.Y / Planes.U)), aim.Y > 0.03f || s_pitch > 0);
        bool dials = Seated;   // the dials say speed, height, throttle, rounds and hull
        s_hud = dials ? $"{p.Load:0.0} g" + (p.Rearm > 0 ? $"   loading {p.Rearm:0} s" : "") : $"{p.Speed * 3.6f:0} km/h   {p.Above:0} m   {p.Load:0.0} g{(s_heli ? "" : $"   throttle {s_throttle * 100:0}%")}   hull {(p.HealthFull > 0 ? 100 * p.Health / p.HealthFull : 0):0}%   {(p.Rearm > 0 ? $"loading {p.Rearm:0} s" : $"rounds {p.Rounds}")}";
        s_hud += (rails is null ? "" : Store("rockets", p.Rockets, p.RocketsRearm, s_rockets))
                + (load is null ? "" : rails is not null ? Store("bomb", p.Bombs, p.BombsRearm, !s_rockets) : p.BombsRearm > 0 ? $"   bombs in {p.BombsRearm:0} s" : $"   bombs {p.Bombs}") + (p.RearFiring ? "   rear gun" : "") + (p.Second.IsNone ? "" : "   two aboard") + (sight ? "   bomb sight" : "")
                + (p.Hits > 0 ? $"   hits {p.Hits}" : "") + (p.Kills > 0 ? $"   down {p.Kills}" : "")
                + (!s_jump ? "" : s_heli ? p.Flying ? "" : "   E: up" : p.Hovering ? s_hover ? "   HOVER" : "   hover to wings" : !p.Flying ? s_hover ? "   pods down (E: up)" : "   pods back" : s_hover ? "   slowing for the hover" : "")
                + (p.Stalled ? "   STALL" : "") + (p.Flying ? s_brake ? "   AIRBRAKE" : "" : s_brake ? "   brakes" : "   on the ground") + (s_looking ? "   looking round" : "");
    }

    /// <summary>One store in the readout; the picked one in brackets.</summary>
    static string Store(string name, int left, float rearm, bool picked)
    {
        string t = rearm > 0 ? $"{name} in {rearm:0} s" : $"{name} {left}";
        return picked ? $"   [{t}]" : "   " + t;
    }

    public static (Vector3 At, Quaternion Turn) At(PlaneView p, AirView? before, float alpha)
    {
        var (at, turn, _) = Place(p, before, alpha);
        return (at, turn);
    }

    /// <summary>A helicopter's chin gun in the picture, between the two last ticks.</summary>
    public static (float Yaw, float Pitch) GunTurn(PlaneView p, AirView? before, float alpha)
    {
        if (before?.Planes.FirstOrDefault(b => b.Id == p.Id) is not { Id: > 0 } b) return (p.GunYaw, p.GunPitch);
        float a = float.IsFinite(alpha) ? Math.Clamp(alpha, 0f, 1f) : 1f;
        return ((float)Flight.Wrap(b.GunYaw + Flight.Wrap(p.GunYaw - b.GunYaw) * a), b.GunPitch + (p.GunPitch - b.GunPitch) * a);
    }

    /// <summary>Where the craft is between the two last ticks, and the ground under it there. The picture and the camera both use this.</summary>
    public static (Vector3 At, Quaternion Turn, float Ground) Place(PlaneView p, AirView? before, float alpha)
    {
        if (before?.Planes.FirstOrDefault(b => b.Id == p.Id) is not { Id: > 0 } b) return (p.At, p.Turn, p.Ground);
        float a = float.IsFinite(alpha) ? Math.Clamp(alpha, 0f, 1f) : 1f;
        return (Vector3.Lerp(b.At, p.At, a), Quaternion.Slerp(b.Turn, p.Turn, a), b.Ground + (p.Ground - b.Ground) * a);
    }

    /// <summary>The craft in the picture that is about to be drawn. The host places the camera after this frame's ticks and before the mods' own frame;
    /// until 2026-12-25 the camera guessed the place from the frame before, which is right while the ticks keep up and shakes by metres when they do not
    /// (tests/maths/camera_jitter.py; user after the first flight: "idk if some of it is camera jitter"). The host's frame object answers with the live
    /// snapshots, the very ones the craft is drawn with a moment later, so the two cannot differ. Should it ever fail: the last drawn place.</summary>
    static (Vector3 At, Quaternion Turn, float Ground) Now()
    {
        try
        {
            if (s_frame is { } f && f.Snapshot.Extra<AirView>() is { } view && view.Planes.FirstOrDefault(p => p.Id == s_plane) is { Id: > 0 } p)
                return Place(p, f.PreviousSnapshot?.Extra<AirView>(), f.Alpha);
        }
        catch (Exception e) { Log.Exception("flight view (camera)", e); s_frame = null; }
        return (s_at, s_turn, s_ground);
    }

    /// <summary>The view eased toward where it should look, the same for any frame rate.</summary>
    public static Vector3 Ease(Vector3 look, Vector3 want, float rate, float dt)
    {
        var eased = look + (want - look) * (1f - MathF.Exp(-rate * Math.Clamp(dt, 0f, 0.1f)));
        return AirMath.Ok(eased) && eased.LengthSquared() > 1e-4f ? Vector3.Normalize(eased) : want;
    }

    /// <summary>The same, toward a direction that moved evenly from <paramref name="was"/> to <paramref name="want"/> during the frame: exact, so a hand that turns
    /// evenly turns the picture evenly however uneven the frames are. (Taken at its end alone, the view lagged by less after a long frame than after a short one.)</summary>
    public static Vector3 Ease(Vector3 look, Vector3 was, Vector3 want, float rate, float dt)
    {
        dt = Math.Clamp(dt, 0f, 0.1f);
        if (!(rate * dt > 1e-3f)) return AirMath.Ok(look) ? look : want;
        float left = MathF.Exp(-rate * dt);
        var behind = (want - was) / (rate * dt);
        var eased = want - behind + (look - was + behind) * left;
        return AirMath.Ok(eased) && eased.LengthSquared() > 1e-4f ? Vector3.Normalize(eased) : AirMath.Ok(want) ? want : look;
    }

    /// <summary>The camera's pitch (down is positive) to look along <paramref name="look"/> from <paramref name="behind"/> u behind a point, its eye never
    /// lower than <paramref name="gap"/> under that point (a steep climb right after take-off).</summary>
    public static float PitchFor(Vector3 look, float gap, float behind)
    {
        float pitch = MathF.Asin(Math.Clamp(-look.Y, -1f, 1f)), low = -gap / MathF.Max(behind, 1f);
        return low > -1f ? MathF.Max(pitch, MathF.Asin(Math.Clamp(low, -1f, 0.9f))) : pitch;
    }

    /// <summary>The guns' kick and a hit's knock on the view this frame (rad, rad, u); nothing with the setting off. The aim is not touched: the marks are
    /// placed by what the camera really shows.</summary>
    static (float Up, float Left, float Back) Jolt(float dt)
    {
        if (!AirSettings.Now.PlaneKick) { (s_kick, s_shots, s_hurt) = (0f, 0, 1f); return default; }
        s_kick += ((s_firing ? 1f : 0f) - s_kick) * (1f - MathF.Exp(-(s_firing ? 30f : 14f) * dt));
        if (s_kick < 0.01f) (s_kick, s_shots) = (0f, 0);
        else s_shots += s_rate * dt;
        s_hurt += dt;
        var (up, left, back) = PlaneFeel.Kick(s_size, s_shots, s_kick);
        var (kup, kleft) = PlaneFeel.Knock(s_hurt);
        // High-speed & high-G airframe buffet (subtle micro-vibration above ~380 km/h or 3g)
        float speedB = Math.Clamp((s_speed / 10f - 105f) / 110f, 0f, 1f);
        float loadB = Math.Clamp((MathF.Abs(s_load) - 3.0f) / 4.0f, 0f, 1f);
        float b = Math.Clamp(speedB * speedB * 0.65f + loadB * 0.75f, 0f, 1f) * (1f - 0.65f * s_zoomWay);
        s_buffetClock += dt * (24f + 18f * b);
        float bUp = b * 0.0028f * (MathF.Sin(s_buffetClock * 1.37f) + 0.5f * MathF.Sin(s_buffetClock * 2.91f));
        float bLeft = b * 0.0022f * (MathF.Cos(s_buffetClock * 1.73f) + 0.5f * MathF.Cos(s_buffetClock * 3.19f));
        float bBack = b * 2.8f * MathF.Sin(s_buffetClock * 1.11f);
        return (up + kup + bUp, left + kleft + bLeft, back + bBack);
    }

    /// <summary>For the log: pictures in which the craft moved on by less than half, or by more than one and a half times, of what its speed says for the time since
    /// the last one (ticks that came late), and pictures that took longer than 50 ms.</summary>
    static void Paced(Vector3 at, float dt)
    {
        float went = Vector3.Distance(at, s_seen), due = s_speed * s_pace * dt;
        s_seen = at;
        if (!(due > 1f)) return;
        Counters.Add("flightview.frames");
        if (dt > 0.05f) Counters.Add("flightview.slow_frames");
        if (went < 0.5f * due) Counters.Add("flightview.held_frames");
        else if (went > 1.5f * due) Counters.Add("flightview.jump_frames");
    }

    /// <summary>The camera's eye stays this far over the ground under the craft (u).</summary>
    const float EyeOver = 12f;

    /// <summary>The direction under a pointer for a level camera looking along <paramref name="look"/> with the lens <paramref name="lens"/>
    /// (vertical, rad); the dead middle and nasty input give the look itself.</summary>
    public static Vector3 Aim(Vector3 look, Vector2 pointer, Vector2 screen, float lens)
    {
        if (!(screen.X > 1) || !(screen.Y > 1) || !float.IsFinite(pointer.X + pointer.Y) || !AirMath.Ok(look) || !(look.LengthSquared() is > 1e-6f and < 1e6f) || !float.IsFinite(screen.X / screen.Y) || screen.X / screen.Y > 100) return AirMath.Ok(look) ? look : Vector3.UnitZ;
        look = Vector3.Normalize(look);
        float x = Math.Clamp(2 * pointer.X / screen.X - 1, -1, 1), y = Math.Clamp(1 - 2 * pointer.Y / screen.Y, -1, 1);
        if (x * x + y * y < Dead * Dead) return look;
        var right = Vector3.Cross(look, Vector3.UnitY);
        right = right.LengthSquared() > 1e-6f ? Vector3.Normalize(right) : Vector3.UnitX;
        var up = Vector3.Cross(right, look);
        float tan = MathF.Tan(lens / 2);
        return Vector3.Normalize(look + right * (x * tan * screen.X / screen.Y) + up * (y * tan));
    }

    const float SeatBoom = 1f, SeatFocus = 3000f;

    /// <summary>The craft's meshes' own origin as they are drawn.</summary>
    public static Matrix4x4 Hull(Airframe craft, Vector3 at, Quaternion turn) => Matrix4x4.CreateTranslation(0, -craft.Drop, 0) * (Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(at));

    /// <summary>How far under the aim the view from behind looks, for the bomb mark (SightRule).</summary>
    static float s_lower;
    /// <summary>The sight's look for a mark that lies <paramref name="to"/> from the eye.</summary>
    static Vector3 Over(Vector3 to) => Dir(MathF.Atan2(to.X, to.Z), SightRule.Pitch(MathF.Asin(Math.Clamp(to.Y / to.Length(), -1f, 1f)), s_zoomWay));

    /// <summary>Where the view should look: along the aim, and round from there.</summary>
    static Vector3 Wanted(Quaternion turn) => Seated ? SeatRule.Look(Dir(s_aimYaw, s_aimPitch), s_lookYaw, s_lookPitch - Cabin.Down * (1f - ZoomRule.Soft(s_zoomWay)), turn)
        : Dir(s_aimYaw + s_lookYaw, Math.Clamp(s_aimPitch - s_lower + s_lookPitch, -1.45f, 1.45f));

    public void ModifyCamera(ref CameraModifierContext context)
    {
        if (s_focus && !Seated) { context.FocusDistance = null; context.Camera.Roll = s_rollNow = 0f; s_focus = false; }   // what the seat set stays on the camera until taken back
        if (!s_active || !s_haveLook || context.IsPhotoModeActive || context.IsFreeCamera || context.IsCinemaActive) return;
        var (at, turn, ground) = Now();
        float camDt = (float)Math.Clamp(context.DeltaTime, 0, 0.1);
        float wantFovBoost = Math.Clamp((s_speed / 10f - 65f) / 145f, 0f, 1f) * 0.22f;
        s_fovBoost += (wantFovBoost - s_fovBoost) * (1f - MathF.Exp(-4.5f * camDt));
        s_zoomWay = ZoomRule.Step(s_zoomWay, s_zoom, (float)context.DeltaTime);
        s_bigger = ZoomRule.Bigger(s_zoomWay);
        bool sight = s_lens != Lens;
        // the mouse was read just before this: the view turns with it in this picture, not the next one
        var want = s_hooked && (!sight || s_looking) ? Wanted(turn) : s_want;
        bool seated = Seated;
        if (seated != s_haveSeat) (s_look, s_wantWas, s_haveSeat) = (want, want, seated);   // a cut, not a swing through the cabin
        s_look = Ease(s_look, s_wantWas, want, s_hooked ? Follow : Swing, (float)context.DeltaTime);
        s_wantWas = want;
        Paced(at, (float)context.DeltaTime);
        var over = new Vector3(0, s_above, 0);
        // zoomed in, the point over the craft goes by the picture's own up: the craft stays at its lower edge in a dive too, out of the aim's way
        if (s_zoomWay > 0 && Vector3.Cross(Vector3.Cross(s_look, Vector3.UnitY), s_look) is var top && top.LengthSquared() > 1e-4f)
            over = Vector3.Lerp(over, Vector3.Normalize(top) * (s_above * 1.25f), ZoomRule.Soft(s_zoomWay));
        var target = at + over;
        float gap = target.Y - ground - EyeOver, boom = ZoomRule.Behind(s_behind, s_look.Y, gap, s_zoomWay);
        float pitch = PitchFor(s_look, gap, boom);
        var camera = context.Camera;
        if (sight)
        {
            // the bomb sight: the eye under the belly, looking along s_look
            (boom, pitch) = (SightBoom, MathF.Asin(Math.Clamp(-s_look.Y, -1f, 1f)));
            target = at + Vector3.Transform(Airframe.Of(s_kind).Bombs?.Eye ?? Vector3.Zero, turn) + s_look * boom;
        }
        var (up, left, back) = Jolt((float)Math.Clamp(context.DeltaTime, 0, 0.1));
        (up, left) = (up / s_bigger, left / s_bigger);   // the same kick on the screen
        if (seated && Airframe.Of(s_kind) is { Cabin: { } cabin } craft)
        {
            // the eye goes with the cabin as it is drawn (Hull): the two rounded alike, so nothing trembles against the frame far from the map's middle
            var hull = Hull(craft, at, turn);
            var eye = Vector3.Transform(cabin.Eye, turn);
            var shown = Vector3.Normalize(s_look);
            camera.Yaw = MathF.Atan2(-shown.X, -shown.Z) + left * 0.5f;
            camera.Pitch = Math.Clamp(MathF.Asin(Math.Clamp(-shown.Y, -1f, 1f)) - up * 0.5f, -1.55f, 1.55f);
            s_view = -Dir(camera.Yaw, camera.Pitch);
            s_eye = hull.Translation + eye;
            camera.Distance = SeatBoom;   // the near plane follows it: a panel half a metre off is not cut
            camera.Target = s_eye + s_view * SeatBoom;
            camera.PreciseEye = ((double)hull.M41 + eye.X, (double)hull.M42 + eye.Y, (double)hull.M43 + eye.Z);
            camera.Roll = s_rollNow = SeatRule.Roll(s_view, turn);
            context.FocusDistance = SeatFocus;
            s_focus = true;
            context.FieldOfViewOverride = Wide;
            context.Exclusive = true;
            Counters.Add("flightview.seat_frames");
            return;
        }
        s_rollNow = 0f;
        boom += back;
        camera.Target = target;
        camera.Yaw = MathF.Atan2(-s_look.X, -s_look.Z) + left;
        camera.Pitch = Math.Clamp(pitch - up, -1.5f, 1.5f);
        s_view = -Dir(camera.Yaw, camera.Pitch);   // what the screen really shows, for the marks
        camera.Distance = boom;
        s_eye = target - s_view * boom;
        camera.Roll = 0;
        context.FieldOfViewOverride = Wide;
        context.Exclusive = true;
    }
}
