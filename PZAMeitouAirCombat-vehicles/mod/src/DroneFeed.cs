// Stobe's Foundry by PZA: the drone's Reaper FLIR targeting pod and DroneApi (0.17.14, overhauled 0.17.24). Author: PZA. Licence: GPLv3 or later.
// 0.17.24 overhaul:
//   - direct belly-mounted gimbal camera via StrategyCamera (no 3rd-person chase-cam offset, no letterbox bars, and the active drone's own
//     mesh is hidden in AirFrame so wings never block the view);
//   - ground-stabilized slewing: the crosshair stays locked on the ground mark while the drone orbits overhead; WASD (and mouse drag/move)
//     slew the mark smoothly across the terrain, scroll wheel zooms optically (1x..6x) at full resolution;
//   - left click fires, right click cycles LASER / LOCK-ON / STEER, T cycles WHOT / BHOT / EO thermal polarity, Esc exits cleanly.
// DroneApi: what NarkOS (or any mod) calls, by name: Launch, Fire, Recall, Feed, Mode, Status, Pose.
using System.Collections.Concurrent;
using System.Numerics;
using System.Reflection;
using Meitou.Game.Host.Input;
using Meitou.Modding;
using Meitou.Simulation;

namespace PZA.AirCombat.Meitou;

/// <summary>The loitering drone for other mods (PZA's NarkOS): launch, move, slew, PTRK lock, LaserBus PRF, TopAttack/Direct profile, telemetry, fire, recall. Version 3.</summary>
public static class DroneApi
{
    public const int Version = 3;
    internal static readonly ConcurrentQueue<(string Ask, int Drone, Vector3 At, string Mode, int Arg)> Asks = new();
    const int MaxAsks = 64;

    internal static void Clear()
    {
        while (Asks.TryDequeue(out _)) { }
    }

    static void Ask(string ask, int drone = 0, Vector3 at = default, string mode = "", int arg = 0)
    {
        if (Asks.Count < MaxAsks) Asks.Enqueue((ask, drone, at, mode, arg));
    }

    /// <summary>Launch a drone from the first selected character (or the leader) to circle (x, z) (world units); NaN: where the camera looks.</summary>
    public static string Launch(float x, float z)
    {
        Ask("launch", 0, float.IsFinite(x) && float.IsFinite(z) ? new Vector3(x, float.NaN, z) : new Vector3(float.NaN));
        return "drone launching";
    }

    /// <summary>Version 3: launch a drone with a specific munition rack loadout (hellfire, thermo, dagr).</summary>
    public static string LaunchLoadout(float x, float z, string loadout)
    {
        if (LaserRules.ParseLoadout(loadout) is not { } lo) return "loadout: hellfire, thermo or dagr";
        Ask("launch", 0, float.IsFinite(x) && float.IsFinite(z) ? new Vector3(x, float.NaN, z) : new Vector3(float.NaN), "", (int)lo);
        return $"drone launching ({LaserRules.LoadoutTag(lo)})";
    }

    /// <summary>Version 2: drone <paramref name="drone"/> (0: the feed's, else the first one up) as a camera sees it.</summary>
    public static bool Pose(int drone, out Vector3 eye, out Vector3 mark, out string readout) => DroneFeed.Pose(drone, out eye, out mark, out readout);

    /// <summary>Version 3: number of airborne drones right now.</summary>
    public static int Count() => DroneFeed.DroneCount;

    /// <summary>Version 3: full targeting-pod telemetry for drone <paramref name="drone"/> (0: active/first, or 1-based slot index when negative, or exact drone id when positive).</summary>
    public static bool Telemetry(int drone, out int id, out Vector3 pos, out Vector3 center, out Vector3 mark,
        out float fuel, out float fuelMax, out int missiles, out int missilesMax, out float hp, out byte state,
        out int channel, out bool lasing, out bool occluded, out byte trackMode, out byte profile, out byte loadout,
        out float tti, out string trackLabel, out string readout) =>
        DroneFeed.Telemetry(drone, out id, out pos, out center, out mark, out fuel, out fuelMax, out missiles, out missilesMax, out hp, out state,
            out channel, out lasing, out occluded, out trackMode, out profile, out loadout, out tti, out trackLabel, out readout);

    /// <summary>Version 3: re-anchor a drone's loiter orbit to (x, z) (world units).</summary>
    public static string Move(int drone, float x, float z)
    {
        if (!float.IsFinite(x) || !float.IsFinite(z)) return "bad coordinates";
        Ask("move", drone, new Vector3(x, float.NaN, z));
        return $"drone {(drone > 0 ? drone.ToString() : "")} moving".Trim();
    }

    /// <summary>Version 3: ground-stabilized slew by (dx, dz) world units; breaks PTRK back to ATRK.</summary>
    public static string Slew(int drone, float dx, float dz)
    {
        if (!float.IsFinite(dx) || !float.IsFinite(dz)) return "bad slew";
        Ask("slew", drone, new Vector3(dx, 0f, dz));
        return "slewed";
    }

    /// <summary>Version 3: toggle PTRK point-track lock on the nearest vehicle/behemoth/plane/character under the crosshair.</summary>
    public static string ToggleTrack(int drone = 0)
    {
        Ask("lock", drone);
        return "track toggled";
    }

    /// <summary>Version 3: arm (true) or standby (false) the drone's laser designator.</summary>
    public static string SetLaser(int drone, bool on)
    {
        Ask("lase", drone, default, "", on ? 1 : 2);
        return on ? "laser ARMED" : "laser STBY";
    }

    /// <summary>Version 3: switch the drone's LaserBus PRF channel (1..4 -> 1681..1684; 0 cycles).</summary>
    public static string SetChannel(int drone, int ch)
    {
        int c = ch == 0 ? 0 : LaserRules.ClampChannel(ch);
        Ask("channel", drone, default, "", c);
        return c == 0 ? "channel cycled" : $"laser L{LaserRules.PrfCode(c)}";
    }

    /// <summary>Version 3: set attack profile (top, dir, or toggle).</summary>
    public static string SetProfile(int drone, string profile)
    {
        string p = (profile ?? "").Trim().ToLowerInvariant();
        if (p is "" or "toggle") { Ask("profile", drone, default, "", 255); return "profile toggled"; }
        if (LaserRules.ParseProfile(p) is not { } parsed) return "profile: top or dir";
        Ask("profile", drone, default, "", (int)parsed);
        return "profile " + LaserRules.ProfileTag(parsed);
    }

    /// <summary>Fire one guided missile from the feed's drone (or the first one) in the feed's mode, or <paramref name="mode"/> (laser, lock, steer).</summary>
    public static string Fire(string mode = "") { Ask("fire", 0, default, mode ?? ""); return "fire asked"; }

    /// <summary>Send the drone home.</summary>
    public static string Recall() { Ask("recall"); return "recall asked"; }

    /// <summary>Open (true) or close the FLIR targeting pod feed.</summary>
    public static string Feed(bool on) { Ask(on ? "feed" : "unfeed"); return on ? "feed opening" : "feed closing"; }

    /// <summary>The guidance for the next shots: laser, lock or steer.</summary>
    public static string Mode(string mode)
    {
        if (DroneFeed.Parse(mode) is not { } m) return "laser, lock or steer";
        DroneFeed.SetMode(m);
        return "mode " + DroneFeed.Name(m);
    }

    /// <summary>The drones in the air and the feed, one line each.</summary>
    public static string Status() => DroneFeed.StatusText();
}

public enum PodKey { Track, Laser, Profile, Picture, Channel1, Channel2, Channel3, Channel4 }

/// <summary>The targeting pod's own keys.</summary>
public static class PodKeys
{
    public static PodKey? Of(global::Meitou.Game.Host.Input.Key key) => key switch
    {
        global::Meitou.Game.Host.Input.Key.G => PodKey.Track,
        global::Meitou.Game.Host.Input.Key.L => PodKey.Laser,
        global::Meitou.Game.Host.Input.Key.V => PodKey.Profile,
        global::Meitou.Game.Host.Input.Key.T => PodKey.Picture,
        >= global::Meitou.Game.Host.Input.Key.D1 and <= global::Meitou.Game.Host.Input.Key.D4 => PodKey.Channel1 + (key - global::Meitou.Game.Host.Input.Key.D1),
        _ => null,
    };
}

public static class DroneFeed
{
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    const float SlewSpeed = 420f;   // u/s ground slew at 1x zoom (42 m/s), inversely scaled by zoom
    const float MouseSlew = 0.85f;  // u per mouse pixel at 1x zoom
    const float MaxRangeFromCenter = 3500f;

    static volatile bool s_active;
    static int s_drone;
    static Guidance s_mode = Guidance.Laser;
    static int s_polarity;          // 0 WHOT, 1 BHOT, 2 EO
    static float s_zoom = 1f;
    static Vector3 s_mark;
    static bool s_markInit;
    static float s_lastYaw;
    static double s_lastNow = double.NaN;
    static int s_frames, s_ridingMissile;
    static DroneView[] s_last = [];
    static Dot[] s_lastDots = [];
    static string s_note = "";

    // Saved player camera state restored when closing the feed
    static object? s_host;
    static bool s_hadSaved;
    static Vector2 s_savedPivot;
    static float s_savedYaw, s_savedPitch, s_savedDist;
    static object? s_savedFollow;

    public static bool Active => s_active;
    public static Guidance Mode => s_mode;
    public static float Zoom => s_zoom;
    public static int DroneId => s_drone;
    public static int DroneCount => s_last.Length;
    public static bool ActiveLaser => PickDrone(s_drone) is { Id: > 0 } d && d.Lasing;
    public static string Note => s_note;
    public static string PolarityName => s_polarity switch { 0 => "WHOT", 1 => "BHOT", _ => "EO" };

    static DroneView PickDrone(int drone)
    {
        var v = s_last;
        if (v.Length == 0) return default;
        if (drone < 0)
        {
            int idx = -drone - 1;
            return idx >= 0 && idx < v.Length ? v[idx] : default;
        }
        int want = drone != 0 ? drone : s_drone;
        return want != 0 && v.Any(x => x.Id == want) ? v.First(x => x.Id == want) : v[0];
    }

    static float BestTti(Vector3 target)
    {
        var dots = s_lastDots;
        if (dots.Length == 0 || !AirMath.Ok(target)) return -1f;
        float best = -1f;
        for (int i = 0; i < dots.Length; i++)
        {
            if (dots[i].Kind != 1 || !dots[i].Player) continue;
            float t = LaserRules.EstimatedTti(dots[i].Position, dots[i].Velocity, target);
            if (t >= 0f && (best < 0f || t < best)) best = t;
        }
        return best;
    }

    public static string TrackTag(TrackMode m) => m switch { TrackMode.Point => "PTRK", TrackMode.Coast => "COAST", _ => "ATRK" };

    /// <summary>Capture the game host once from ModFrame so we can drive StrategyCamera directly (belly gimbal, no chase-cam).</summary>
    public static void BindHost(ModFrame f)
    {
        if (s_host is not null) return;
        s_host = typeof(ModFrame).GetField("_host", Any)?.GetValue(f);
    }

    public static Guidance? Parse(string s) => (s ?? "").Trim().ToLowerInvariant() switch
    {
        "laser" or "l" => Guidance.Laser, "lock" or "lockon" or "lock-on" => Guidance.Lock, "steer" or "tv" or "manual" => Guidance.Steer, _ => null,
    };

    public static string Name(Guidance g) => g switch { Guidance.Laser => "LASER", Guidance.Lock => "LOCK-ON", _ => "STEER" };

    public static void SetMode(Guidance g) { s_mode = g; s_note = "MODE: " + Name(g); Counters.Add("feed.mode." + g.ToString().ToLowerInvariant()); }

    public static void CyclePolarity()
    {
        s_polarity = (s_polarity + 1) % 3;
        s_note = "FLIR: " + PolarityName;
        Counters.Add("feed.polarity");
    }

    public static bool Pose(int drone, out Vector3 eye, out Vector3 mark, out string readout)
    {
        (eye, mark, readout) = (default, default, "");
        var d = PickDrone(drone);
        if (d.Id == 0) return false;
        eye = d.At - new Vector3(0, 12f, 0);
        mark = s_active && d.Id == s_drone && s_markInit ? s_mark : (AirMath.Ok(d.Mark) ? d.Mark : new Vector3(d.Center.X, d.At.Y - Drones.Altitude, d.Center.Z));
        float tti = BestTti(mark);
        string laser = d.Occluded ? "OCCL" : (d.Lasing ? "ARMED" : "STBY");
        readout = $"DRONE {d.Id} {d.StateName.ToUpperInvariant()}  L{LaserRules.PrfCode(d.Channel)} {laser}  {TrackTag(d.TrackMode)}  {LaserRules.ProfileTag(d.Profile)}  MSL {d.Missiles}/{d.MissilesMax}"
            + (tti >= 0f ? $"  TTI {tti:0.0}s" : "");
        return AirMath.Ok(eye);
    }

    public static bool Telemetry(int drone, out int id, out Vector3 pos, out Vector3 center, out Vector3 mark,
        out float fuel, out float fuelMax, out int missiles, out int missilesMax, out float hp, out byte state,
        out int channel, out bool lasing, out bool occluded, out byte trackMode, out byte profile, out byte loadout,
        out float tti, out string trackLabel, out string readout)
    {
        id = 0; pos = center = mark = default;
        fuel = fuelMax = hp = 0f; missiles = missilesMax = channel = 0;
        state = trackMode = profile = loadout = 0; lasing = occluded = false; tti = -1f;
        trackLabel = readout = "";
        var d = PickDrone(drone);
        if (d.Id == 0) return false;
        id = d.Id;
        pos = d.At;
        center = d.Center;
        mark = s_active && d.Id == s_drone && s_markInit ? s_mark : (AirMath.Ok(d.Mark) ? d.Mark : new Vector3(d.Center.X, d.At.Y - Drones.Altitude, d.Center.Z));
        fuel = d.Fuel;
        fuelMax = d.FuelFull > 0f ? d.FuelFull : Drones.Fuel;
        missiles = d.Missiles;
        missilesMax = d.MissilesMax > 0 ? d.MissilesMax : Drones.MissilesEach;
        hp = d.Health;
        state = d.State;
        channel = d.Channel;
        lasing = d.Lasing;
        occluded = d.Occluded;
        trackMode = (byte)d.TrackMode;
        profile = (byte)d.Profile;
        loadout = (byte)d.Loadout;
        tti = BestTti(mark);
        trackLabel = d.TrackLabel ?? "";
        string laser = d.Occluded ? "OCCL" : (d.Lasing ? "ARMED" : "STBY");
        readout = $"DRONE {d.Id} {d.StateName.ToUpperInvariant()}  L{LaserRules.PrfCode(d.Channel)} {laser}  {TrackTag(d.TrackMode)}  {LaserRules.ProfileTag(d.Profile)}  {LaserRules.LoadoutTag(d.Loadout)} {d.Missiles}/{missilesMax}"
            + (tti >= 0f ? $"  TTI {tti:0.0}s" : "");
        return AirMath.Ok(pos);
    }

    public static string StatusText()
    {
        var v = s_last;
        if (v.Length == 0) return "no drone in the air" + (s_active ? " (feed open)" : "");
        return string.Join("\n", v.Select(d =>
            $"drone {d.Id}: {d.StateName}, {LaserRules.LoadoutTag(d.Loadout)} {d.Missiles}/{d.MissilesMax}, {LaserRules.ProfileTag(d.Profile)}, L{LaserRules.PrfCode(d.Channel)} {(d.Occluded ? "OCCL" : d.Lasing ? "ARMED" : "STBY")}, {TrackTag(d.TrackMode)}{(string.IsNullOrEmpty(d.TrackLabel) ? "" : " " + d.TrackLabel)}, fuel {d.Fuel / 60:0.0} min, hp {d.Health:0}"
            + (d.Id == s_drone && s_active ? $", feed open ({Name(s_mode)})" : "")));
    }

    // ---------------------------------------------------------------- input (InputBindings.Resolve postfix, through CamExit)

    static Vector2 s_mouse, s_keys, s_slew;
    static float s_wheel;

    static global::Meitou.Game.Host.Input.Key? s_heldKey;

    /// <summary>A pod key going down while the feed is open (never with Shift: those chords are other mods'); true: taken. The keyboard's own repeat is taken and does nothing.</summary>
    public static bool TakeKey(global::Meitou.Game.Host.Input.Key key, bool shift)
    {
        if (!s_active || shift || PodKeys.Of(key) is not { } what) return false;
        if (FlightView.SeesKeys && s_heldKey == key) return true;
        s_heldKey = key;
        switch (what)
        {
            case PodKey.Track: DroneApi.ToggleTrack(s_drone); break;
            case PodKey.Laser: DroneApi.SetLaser(s_drone, !ActiveLaser); break;
            case PodKey.Profile: DroneApi.SetProfile(s_drone, "toggle"); break;
            case PodKey.Picture: CyclePolarity(); break;
            default: DroneApi.SetChannel(s_drone, 1 + (what - PodKey.Channel1)); break;
        }
        return true;
    }

    public static void KeyUp(global::Meitou.Game.Host.Input.Key key) { if (s_heldKey == key) s_heldKey = null; }

    /// <summary>Control tick input while the feed is open: WASD slews the ground target, middle/right drag slews, wheel zooms optically.</summary>
    public static void Input(TickInput input, ActionState? act)
    {
        if (!s_active || input is null) return;
        float sx = 0f, sy = 0f;
        if (act is not null)
        {
            if (act.Held(InputAction.MoveRight)) sx += 1f;
            if (act.Held(InputAction.MoveLeft)) sx -= 1f;
            if (act.Held(InputAction.MoveForward)) sy += 1f;
            if (act.Held(InputAction.MoveBack)) sy -= 1f;
        }
        s_keys = new Vector2(sx, sy);
        if (input.IsDown(MouseButton.Middle)) s_mouse += input.MouseDelta;
        s_wheel += input.Wheel;
    }

    // ---------------------------------------------------------------- open / close

    public static void Open(int drone = 0)
    {
        if (!s_active)
        {
            s_savedFollow = SuspendFollow();
            s_hadSaved = ReadCamera(out s_savedPivot, out s_savedYaw, out s_savedPitch, out s_savedDist);
        }
        s_drone = drone;
        s_active = true;
        s_markInit = false;
        s_lastNow = double.NaN;
        s_zoom = 1f;
        s_note = "TARGETING POD ONLINE";
        Counters.Add("feed.open");
        Log.Line("drone feed: open" + (drone > 0 ? " on drone " + drone : ""));
    }

    public static void Close(string why)
    {
        if (!s_active) return;
        s_active = false;
        s_heldKey = null;
        FlightView.HoldWalk("pza.drone_feed", false);
        s_ridingMissile = 0;
        s_markInit = false;
        s_keys = default;
        s_mouse = default;
        s_wheel = 0f;
        DroneShader.On = false;
        if (s_hadSaved) { PlaceCamera(s_savedPivot, s_savedYaw, s_savedPitch, s_savedDist); s_hadSaved = false; }
        RestoreFollow(s_savedFollow);
        s_savedFollow = null;
        Counters.Add("feed.close");
        Log.Line("drone feed: closed (" + why + ")");
    }

    // ---------------------------------------------------------------- host frame

    public static void Frame(AirView view, AirView? before, float alpha, double now, long tick, Action<SimCommand> send, CharacterId pilot, Vector3 cameraTarget)
    {
        s_last = view.Drones;
        s_lastDots = view.Dots;
        while (DroneApi.Asks.TryDequeue(out var ask)) Api(ask, view, tick, send, pilot, cameraTarget);
        if (!s_active) return;
        FlightView.HoldWalk("pza.drone_feed", true);   // the walking keys move the crosshair, not the character PZA's WASD mod steers
        var drone = view.Drones.FirstOrDefault(d => d.Id == s_drone);
        if (drone.Id == 0 && s_drone == 0 && view.Drones.Length > 0) drone = view.Drones[0];
        if (drone.Id == 0) { Close("no drone in the air"); return; }
        s_drone = drone.Id;

        float dt = double.IsFinite(s_lastNow) ? (float)Math.Clamp(now - s_lastNow, 0.0, 0.1) : 0.016f;
        s_lastNow = now;

        if (!s_markInit)
        {
            s_mark = AirMath.Ok(drone.Mark) ? drone.Mark : new Vector3(drone.Center.X, drone.At.Y - Drones.Altitude, drone.Center.Z);
            s_markInit = true;
        }
        else if (AirMath.Ok(drone.Mark))
        {
            // In PTRK/COAST the simulation tracks the moving target; in ATRK keep terrain Y synced while XZ is player-slewed
            s_mark = drone.TrackMode != TrackMode.Area ? drone.Mark : new Vector3(s_mark.X, drone.Mark.Y, s_mark.Z);
        }

        // Optical zoom via mouse wheel
        if (s_wheel != 0f) { s_zoom = Math.Clamp(s_zoom * MathF.Pow(1.22f, s_wheel), 1f, 6f); s_wheel = 0f; }

        // Ground-stabilized slewing aligned with current camera facing
        var m = s_mouse; s_mouse = default;
        var k = s_keys;
        bool slewed = false;
        if (k.LengthSquared() > 1e-4f || m.LengthSquared() > 1e-4f)
        {
            var fwd = new Vector2(-MathF.Sin(s_lastYaw), -MathF.Cos(s_lastYaw));
            var right = new Vector2(MathF.Cos(s_lastYaw), -MathF.Sin(s_lastYaw));
            var move = (right * k.X + fwd * k.Y) * (SlewSpeed * dt / s_zoom)
                     + (right * m.X - fwd * m.Y) * (MouseSlew / s_zoom);
            var next = new Vector2(s_mark.X + move.X, s_mark.Z + move.Y);
            var off = next - new Vector2(drone.Center.X, drone.Center.Z);
            if (off.Length() > MaxRangeFromCenter) next = new Vector2(drone.Center.X, drone.Center.Z) + Vector2.Normalize(off) * MaxRangeFromCenter;
            s_mark = new Vector3(next.X, s_mark.Y, next.Y);
            slewed = move.LengthSquared() > 0f;
            s_slew = move;
        }

        // Camera origin: belly gimbal under the drone (or the steered missile's nose)
        var at = drone.At;
        if (before?.Drones.FirstOrDefault(d => d.Id == drone.Id) is { Id: > 0 } b) at = Vector3.Lerp(b.At, drone.At, Math.Clamp(alpha, 0f, 1f));
        var eye = at - new Vector3(0, 12f, 0);
        int riding = s_mode == Guidance.Steer && drone.Steered != 0 && view.Dots.Any(d => d.Id == drone.Steered) ? drone.Steered : 0;
        if (riding != 0)
        {
            var dot = view.Dots.First(d => d.Id == riding);
            eye = dot.Position;
            if (s_ridingMissile != riding) { s_ridingMissile = riding; s_note = "STEERING MISSILE — WASD TO GUIDE"; }
        }
        else if (s_ridingMissile != 0) { s_ridingMissile = 0; s_note = "BACK ON DRONE GIMBAL"; }

        // Direct StrategyCamera placement: pivot on s_mark, looking from belly gimbal, optical zoom via distance
        var dvec = s_mark - eye;
        float len = dvec.Length();
        if (float.IsFinite(len) && len > 1f)
        {
            float flat = MathF.Sqrt(dvec.X * dvec.X + dvec.Z * dvec.Z);
            float yaw = MathF.Atan2(-dvec.X, -dvec.Z);
            float pitch = Math.Clamp(MathF.Atan2(-dvec.Y, flat), 0.08f, 1.48f);
            float dist = Math.Max(35f, len / s_zoom);
            s_lastYaw = yaw;
            PlaceCamera(new Vector2(s_mark.X, s_mark.Z), yaw, pitch, dist);
        }

        // Send exact ground mark to the simulation every 3 frames (or break PTRK immediately if player slewed)
        if (slewed && drone.TrackMode != TrackMode.Area)
            send(new DroneCommand("slew", drone.Id, new Vector3(s_slew.X, 0f, s_slew.Y)) { Tick = tick + 1 });   // moving the crosshair lets go of a lock
        else if (++s_frames % 3 == 0 && drone.TrackMode == TrackMode.Area)
            send(new DroneCommand("mark", drone.Id, s_mark, Mode: (byte)s_mode) { Tick = tick + 1 });

        DroneShader.On = true;
        DroneShader.Crt = AirSettings.Now.DroneCrt;
        DroneShader.Polarity = s_polarity;
        DroneShader.Zoom = s_zoom;
        DroneShader.Mode = (int)s_mode;
        DroneShader.Clock = (float)(now % 10000.0);
        DroneShader.TrackMode = (int)drone.TrackMode;
        DroneShader.Lasing = drone.Lasing;
        DroneShader.Occluded = drone.Occluded;
        DroneShader.OrbitBearing = MathF.Atan2(at.X - s_mark.X, at.Z - s_mark.Z) - s_lastYaw;
        s_hud = Hud(drone);
    }

    static string s_hud = "";
    /// <summary>The readouts (top left of the feed).</summary>
    public static string HudText => s_hud;

    static string Hud(DroneView d)
    {
        float alt = d.At.Y - (s_markInit ? s_mark.Y : d.At.Y);
        float range = s_markInit ? Vector3.Distance(d.At, s_mark) / 10f : float.NaN;
        float tti = BestTti(s_markInit ? s_mark : d.Mark);
        string laser = d.Occluded ? "OCCLUDED" : (d.Lasing ? "ARMED" : "STBY");
        string trk = TrackTag(d.TrackMode) + (string.IsNullOrEmpty(d.TrackLabel) ? "" : " [" + d.TrackLabel + "]");
        return $"DRONE {d.Id}   {d.StateName.ToUpperInvariant()}   [{PolarityName}]   {trk}\n"
             + $"L {LaserRules.PrfCode(d.Channel)} {laser}   ALT {alt / 10:0} M   RNG {(float.IsFinite(range) ? range.ToString("0") : "---")} M\n"
             + $"{LaserRules.LoadoutTag(d.Loadout)} {d.Missiles}/{d.MissilesMax}   {LaserRules.ProfileTag(d.Profile)}   {Name(s_mode)}   ZOOM {s_zoom:0.0}x"
             + (tti >= 0f ? $"   TTI {tti:0.0}S" : "")
             + $"\nFUEL {d.Fuel / 60:0.0} MIN   HP {d.Health:0}";
    }

    /// <summary>The hint strip: concise controls, clear of squad portraits.</summary>
    public static string Hints() => s_mode switch
    {
        Guidance.Laser => "WASD/Mid-Drag: slew  |  Wheel: zoom  |  G: PTRK  |  L: laser  |  V: TOP/DIR  |  1-4: PRF  |  LMB: fire  |  RMB: mode  |  T: FLIR  |  Esc: exit",
        Guidance.Lock => "WASD/Mid-Drag: slew  |  Wheel: zoom  |  G: PTRK  |  L: laser  |  V: TOP/DIR  |  1-4: PRF  |  LMB: fire (LOCK)  |  RMB: mode  |  T: FLIR  |  Esc: exit",
        _ => "WASD/Mid-Drag: steer  |  Wheel: zoom  |  G: PTRK  |  L: laser  |  V: TOP/DIR  |  1-4: PRF  |  LMB: fire (STEER)  |  RMB: mode  |  T: FLIR  |  Esc: exit",
    };

    /// <summary>The feed overlay's click: left fires, right switches the mode.</summary>
    public static void Click(bool right, long tick, Action<SimCommand> send)
    {
        if (!s_active || s_drone == 0) return;
        if (right) { SetMode((Guidance)(((int)s_mode + 1) % 3)); return; }
        send(new DroneCommand("fire", s_drone, s_markInit ? s_mark : new Vector3(float.NaN), Mode: (byte)s_mode) { Tick = tick + 1 });
        s_note = Name(s_mode) + ": MISSILE AWAY";
        Counters.Add("feed.fire");
    }

    static void Api((string Ask, int Drone, Vector3 At, string Mode, int Arg) a, AirView view, long tick, Action<SimCommand> send, CharacterId pilot, Vector3 cameraTarget)
    {
        int target = a.Drone != 0 ? a.Drone : (s_drone != 0 ? s_drone : view.Drones.FirstOrDefault().Id);
        switch (a.Ask)
        {
            case "launch":
                var spot = float.IsFinite(a.At.X) ? a.At : cameraTarget;
                send(new DroneCommand("launch", 0, spot, pilot) { Tick = tick + 1, Loadout = (byte)Math.Clamp(a.Arg, 0, 2) });
                break;
            case "move" when target != 0:
                send(new DroneCommand("move", target, a.At) { Tick = tick + 1 });
                break;
            case "slew" when target != 0:
                send(new DroneCommand("slew", target, a.At) { Tick = tick + 1 });
                break;
            case "lock" when target != 0:
                send(new DroneCommand("lock", target, s_active && target == s_drone && s_markInit ? s_mark : new Vector3(float.NaN)) { Tick = tick + 1 });
                break;
            case "lase" when target != 0:
                send(new DroneCommand("lase", target) { Tick = tick + 1, Flag = (byte)Math.Clamp(a.Arg, 0, 2) });
                break;
            case "channel" when target != 0:
                send(new DroneCommand("channel", target) { Tick = tick + 1, Channel = (byte)Math.Clamp(a.Arg, 0, LaserRules.Channels) });
                break;
            case "profile" when target != 0:
                send(new DroneCommand("profile", target) { Tick = tick + 1, Profile = (byte)(a.Arg is 0 or 1 ? a.Arg : 255) });
                break;
            case "fire" when target != 0:
                var mode = Parse(a.Mode) ?? s_mode;
                send(new DroneCommand("fire", target, new Vector3(float.NaN), Mode: (byte)mode) { Tick = tick + 1 });
                break;
            case "recall" when target != 0:
                send(new DroneCommand("recall", target) { Tick = tick + 1 });
                break;
            case "feed": Open(target); break;
            case "unfeed": Close("asked"); break;
        }
    }

    // ---------------------------------------------------------------- StrategyCamera direct rig (same pattern as NarkOS HostAccess)

    static object? Get(object? o, string name)
    {
        if (o is null) return null;
        try
        {
            for (var ty = o.GetType(); ty is not null; ty = ty.BaseType)
            {
                if (ty.GetField(name, Any | BindingFlags.DeclaredOnly) is { } f) return f.GetValue(o);
                if (ty.GetProperty(name, Any | BindingFlags.DeclaredOnly) is { } p && p.GetIndexParameters().Length == 0) return p.GetValue(o);
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        return null;
    }

    static object? StrategyCamera() => Get(Get(Get(s_host, "Session"), "Camera"), "Strategy");

    static bool ReadCamera(out Vector2 pivotXz, out float yaw, out float pitch, out float distance)
    {
        pivotXz = Vector2.Zero; yaw = pitch = distance = 0f;
        var cam = StrategyCamera();
        if (cam is null) return false;
        if (Get(cam, "PivotXz") is Vector2 px && Get(cam, "Yaw") is float y && Get(cam, "Pitch") is float p && Get(cam, "Distance") is float d)
        {
            pivotXz = px; yaw = y; pitch = p; distance = d;
            return true;
        }
        return false;
    }

    static void PlaceCamera(Vector2 pivotXz, float yaw, float pitch, float distance)
    {
        var cam = StrategyCamera();
        if (cam is null) return;
        try
        {
            var m4 = cam.GetType().GetMethod("Place", Any, [typeof(Vector2), typeof(float), typeof(float), typeof(float)]);
            if (m4 is not null) { m4.Invoke(cam, [pivotXz, yaw, pitch, distance]); return; }
            var m5 = cam.GetType().GetMethod("Place", Any, [typeof(Vector2), typeof(float), typeof(float), typeof(float), typeof(float?)]);
            if (m5 is not null) m5.Invoke(cam, [pivotXz, yaw, pitch, distance, null]);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { }
    }

    static bool s_flight;
    static object? s_flightFollow;
    static (Vector2 Pivot, float Yaw, float Pitch, float Dist)? s_flightSaved;
    /// <summary>0.49.6: minimum character draw & lifted-eye reach while flying (u; 900 m). Meitou's EyeLift clamps CharacterRenderer to
    /// LiftedReach = 3000 u (300 m) above 184 m AGL, which hid ground NPCs during strafing runs; restored on exit.</summary>
    public const float FlightNpcReach = 9000f;
    static (object Chars, float Draw, float Lifted)? s_flightChars;

    /// <summary>2026-12-25, the aircraft: keeps the game's own camera (what the world loads round) over a point, at the player's own pitch and
    /// distance; null gives back the follow and the zoom, over the last point.</summary>
    internal static void FlightCamera((Vector2 Pivot, float Yaw)? to)
    {
        if (to is { } t)
        {
            if (!s_flight)
            {
                s_flight = true;
                s_flightFollow = SuspendFollow();
                s_flightSaved = ReadCamera(out var pv, out float y, out float p, out float d) ? (pv, y, p, d) : null;
            }
            RaiseFlightNpcReach();
            if (s_flightSaved is { } s) PlaceCamera(t.Pivot, t.Yaw, s.Pitch, s.Dist);
            return;
        }
        if (!s_flight) return;
        s_flight = false;
        s_flightSaved = null;
        RestoreFlightNpcReach();
        RestoreFollow(s_flightFollow);
        s_flightFollow = null;
    }

    static object? ActiveCharacters() => Get(s_host, "ActiveCharacters") ?? Get(Get(s_host, "Gpu"), "Characters");

    static void RaiseFlightNpcReach()
    {
        if (s_flightChars is not null) return;
        var chars = ActiveCharacters();
        if (chars is null) return;
        try
        {
            var ty = chars.GetType();
            var drawProp = ty.GetProperty("DrawDistance", Any);
            var liftedProp = ty.GetProperty("LiftedReach", Any);
            if (drawProp?.GetValue(chars) is not float draw || liftedProp?.GetValue(chars) is not float lifted) return;
            s_flightChars = (chars, draw, lifted);
            if (drawProp.CanWrite && draw < FlightNpcReach) drawProp.SetValue(chars, FlightNpcReach);
            if (liftedProp.CanWrite && lifted < FlightNpcReach) liftedProp.SetValue(chars, FlightNpcReach);
            Counters.Add("flightview.npc_reach_raised");
        }
        catch (Exception e) when (e is not OutOfMemoryException) { }
    }

    static void RestoreFlightNpcReach()
    {
        if (s_flightChars is not { } saved) return;
        s_flightChars = null;
        try
        {
            var ty = saved.Chars.GetType();
            var drawProp = ty.GetProperty("DrawDistance", Any);
            var liftedProp = ty.GetProperty("LiftedReach", Any);
            if (drawProp?.CanWrite == true) drawProp.SetValue(saved.Chars, saved.Draw);
            if (liftedProp?.CanWrite == true) liftedProp.SetValue(saved.Chars, saved.Lifted);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { }
    }

    static object? SuspendFollow()
    {
        var player = Get(s_host, "Player");
        var prop = player?.GetType().GetProperty("Follow", Any);
        if (prop is null || !prop.CanWrite) return null;
        try
        {
            var prev = prop.GetValue(player);
            if (prev is not null) prop.SetValue(player, null);
            return prev;
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }

    static void RestoreFollow(object? saved)
    {
        if (saved is null) return;
        var player = Get(s_host, "Player");
        try { player?.GetType().GetProperty("Follow", Any)?.SetValue(player, saved); }
        catch (Exception e) when (e is not OutOfMemoryException) { }
    }
}
