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

/// <summary>The loitering drone for other mods (PZA's NarkOS): launch it, fire, recall it, open the feed, pick the guidance. Version 2.</summary>
public static class DroneApi
{
    public const int Version = 2;
    internal static readonly ConcurrentQueue<(string Ask, Vector3 At, string Mode)> Asks = new();
    const int MaxAsks = 64;

    static void Ask(string ask, Vector3 at = default, string mode = "")
    {
        if (Asks.Count < MaxAsks) Asks.Enqueue((ask, at, mode));
    }

    /// <summary>Launch a drone from the first selected character (or the leader) to circle (x, z) (world units); NaN: where the camera looks.</summary>
    public static string Launch(float x, float z)
    {
        Ask("launch", float.IsFinite(x) && float.IsFinite(z) ? new Vector3(x, float.NaN, z) : new Vector3(float.NaN));
        return "drone launching";
    }

    /// <summary>Version 2: drone <paramref name="drone"/> (0: the feed's, else the first one up) as a camera sees it.</summary>
    public static bool Pose(int drone, out Vector3 eye, out Vector3 mark, out string readout) => DroneFeed.Pose(drone, out eye, out mark, out readout);

    /// <summary>Fire one guided missile from the feed's drone (or the first one) in the feed's mode, or <paramref name="mode"/> (laser, lock, steer).</summary>
    public static string Fire(string mode = "") { Ask("fire", default, mode ?? ""); return "fire asked"; }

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
    public static string Note => s_note;
    public static string PolarityName => s_polarity switch { 0 => "WHOT", 1 => "BHOT", _ => "EO" };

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
        var v = s_last;
        if (v.Length == 0) return false;
        int want = drone != 0 ? drone : s_drone;
        var d = want != 0 && v.Any(x => x.Id == want) ? v.First(x => x.Id == want) : v[0];
        eye = d.At - new Vector3(0, 12f, 0);
        mark = s_active && d.Id == s_drone && s_markInit ? s_mark : (AirMath.Ok(d.Mark) ? d.Mark : new Vector3(d.Center.X, d.At.Y - Drones.Altitude, d.Center.Z));
        readout = $"DRONE {d.Id} {d.StateName.ToUpperInvariant()}  FUEL {d.Fuel / 60:0.0} MIN  MSL {d.Missiles}/{Drones.MissilesEach}  {Name(s_mode)}";
        return AirMath.Ok(eye);
    }

    public static string StatusText()
    {
        var v = s_last;
        if (v.Length == 0) return "no drone in the air" + (s_active ? " (feed open)" : "");
        return string.Join("\n", v.Select(d => $"drone {d.Id}: {d.StateName}, fuel {d.Fuel / 60:0.0} min, {d.Missiles} missile(s), health {d.Health:0}"
            + (d.Id == s_drone && s_active ? $", feed open ({Name(s_mode)})" : "")));
    }

    // ---------------------------------------------------------------- input (InputBindings.Resolve postfix, through CamExit)

    static Vector2 s_mouse, s_keys;
    static float s_wheel;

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
        while (DroneApi.Asks.TryDequeue(out var ask)) Api(ask, view, tick, send, pilot, cameraTarget);
        if (!s_active) return;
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
            // Keep terrain Y synced from the simulation's ground lookup while XZ is player-slewed
            s_mark = new Vector3(s_mark.X, drone.Mark.Y, s_mark.Z);
        }

        // Optical zoom via mouse wheel
        if (s_wheel != 0f) { s_zoom = Math.Clamp(s_zoom * MathF.Pow(1.22f, s_wheel), 1f, 6f); s_wheel = 0f; }

        // Ground-stabilized slewing aligned with current camera facing
        var m = s_mouse; s_mouse = default;
        var k = s_keys;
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

        // Send exact ground mark to the simulation every 3 frames
        if (++s_frames % 3 == 0) send(new DroneCommand("mark", drone.Id, s_mark, Mode: (byte)s_mode) { Tick = tick + 1 });

        DroneShader.On = true;
        DroneShader.Crt = AirSettings.Now.DroneCrt;
        DroneShader.Polarity = s_polarity;
        DroneShader.Zoom = s_zoom;
        DroneShader.Mode = (int)s_mode;
        DroneShader.Clock = (float)(now % 10000.0);
        s_hud = Hud(drone);
    }

    static string s_hud = "";
    /// <summary>The readouts (top left of the feed).</summary>
    public static string HudText => s_hud;

    static string Hud(DroneView d)
    {
        float alt = d.At.Y - (s_markInit ? s_mark.Y : d.At.Y);
        float range = s_markInit ? Vector3.Distance(d.At, s_mark) / 10f : float.NaN;
        return $"DRONE {d.Id}   {d.StateName.ToUpperInvariant()}   [{PolarityName}]\nALT {alt / 10:0} M   RNG {(float.IsFinite(range) ? range.ToString("0") : "---")} M\n"
             + $"FUEL {d.Fuel / 60:0.0} MIN   HP {d.Health:0}\nMSL {d.Missiles}/{Drones.MissilesEach}   {Name(s_mode)}   ZOOM {s_zoom:0.0}x";
    }

    /// <summary>The hint strip: concise controls, clear of squad portraits.</summary>
    public static string Hints() => s_mode switch
    {
        Guidance.Laser => "WASD / Mid-Drag: slew target  |  Wheel: zoom  |  LMB: fire (LASER)  |  RMB: mode  |  T: WHOT/BHOT/EO  |  Esc: exit",
        Guidance.Lock => "WASD / Mid-Drag: slew target  |  Wheel: zoom  |  LMB: fire (LOCK-ON)  |  RMB: mode  |  T: WHOT/BHOT/EO  |  Esc: exit",
        _ => "WASD / Mid-Drag: steer missile  |  Wheel: zoom  |  LMB: fire (STEER)  |  RMB: mode  |  T: WHOT/BHOT/EO  |  Esc: exit",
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

    static void Api((string Ask, Vector3 At, string Mode) a, AirView view, long tick, Action<SimCommand> send, CharacterId pilot, Vector3 cameraTarget)
    {
        int first = s_drone != 0 ? s_drone : view.Drones.FirstOrDefault().Id;
        switch (a.Ask)
        {
            case "launch":
                var spot = float.IsFinite(a.At.X) ? a.At : cameraTarget;
                send(new DroneCommand("launch", 0, spot, pilot) { Tick = tick + 1 });
                break;
            case "fire" when first != 0:
                var mode = Parse(a.Mode) ?? s_mode;
                send(new DroneCommand("fire", first, new Vector3(float.NaN), Mode: (byte)mode) { Tick = tick + 1 });
                break;
            case "recall" when first != 0:
                send(new DroneCommand("recall", first) { Tick = tick + 1 });
                break;
            case "feed": Open(first); break;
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
