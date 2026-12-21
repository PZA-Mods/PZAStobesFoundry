// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// 0.5.1 (the user, 2026-12-05: "We could probably wire up SlowMo/KillCam to follow the shells/flak huh?"): the host side of the shell camera.
// A player's new shot (ShellCamCore.Pick) goes to PZA's Director's Kit's CameraApi.Follow (0.8.0+), found by type name: the camera chases
// it, lingers on the burst and eases back. Off by default (Settings > Mods, "Follow your shots"). PZA's SlowMo (SlowMoApi.Hold, if installed)
// slows time for about the last game second before the shot bursts or lands and through the linger (ShellCamCore.SlowNow, the shot's Eta);
// released when the follow ends. Neither mod is referenced: without the Kit (or an older one) nothing happens, without SlowMo time is left alone.
// Host thread only (AirFrame.Frame and the camera's own frame both run there). Every call guarded: a throw logs and turns the camera off
// for this session (counter cam.broken).
using System.Numerics;
using System.Reflection;

namespace PZA.AirCombat.Meitou;

sealed class ShellCam
{
    const string Caller = "pza.aircombat", SlowHolder = "pza.aircombat.follow";
    /// <summary>0.17.1: a ballistic missile's follow: asked for the Kit's longest (20 s), renewed every 15 s, and a long linger on the impact (4 s).</summary>
    const double LongSeconds = 20.0, LongRenew = 15.0, LongLinger = 4.0;
    bool _long;
    double _renewedAt;
    /// <summary>0.17.2: how long the camera stays on a missile's mushroom cloud (real seconds), where the missile was last and its heading.</summary>
    /// <summary>0.17.6 (the user: "the camera seems to follow its explosion wayyy after"): 15 s + a 4 s linger became CloudSeconds + CloudLinger.</summary>
    const double CloudSeconds = 6.0, CloudLinger = 1.5;
    // 0.17.3 (the user's first missile: "The cam followed the missile too closely, it was inside the missile"): the Kit's chase sits 42 u behind
    // and 12 u over the point it follows, made for a shell; the missile at ten times the rocket reaches 75 u behind its middle. A missile's
    // follow is given a point behind and over it instead (the Kit's camera then sits behind that), and wider for the last WideEta seconds so
    // the descent and the impact are seen.
    const float ChaseBack = 140f, ChaseUp = 45f, WideBack = 520f, WideUp = 320f, WideEta = 8f;

    Vector3? Chase(int shot)
    {
        if (ShellCamCore.Where(shot, _before, _now, _alpha) is not { } p) return null;
        var h = ShellCamCore.Heading(shot, _now) ?? Vector3.UnitZ;
        float eta = float.NaN;
        bool palm = false;
        if (_now is not null) foreach (var d in _now) if (d.Id == shot) { eta = d.Eta; palm = d.Round == 5; break; }
        float wide = float.IsFinite(eta) ? Math.Clamp(1f - eta / WideEta, 0f, 1f) : 0f;
        float baseBack = palm ? 240f : ChaseBack, baseUp = palm ? 95f : ChaseUp;
        float back = baseBack + (WideBack - baseBack) * wide, up = baseUp + (WideUp - baseUp) * wide;
        // Keep the chase offset mostly horizontal on steep upward boost so the camera never dips underground and stays locked right on the rising missile!
        var flat = new Vector3(h.X, 0f, h.Z);
        var backDir = flat.LengthSquared() > 1e-4f ? Vector3.Normalize(flat) : h;
        float steep = Math.Clamp(h.Y, 0f, 1f);
        var dir = Vector3.Normalize(Vector3.Lerp(h, backDir, steep * 0.85f));
        float lead = palm ? 65f * steep : 0f;   // lead slightly ahead on vertical palm liftoff so Director's Kit's smooth cam keeps up!
        return p + h * lead - dir * back + new Vector3(0, up, 0);
    }
    Vector3 _lastAt = new(float.NaN), _lastDir;
    DateTime _cloudClock;
    double _goneAt;
    /// <summary>Real seconds between looks for the two mods while they are not found.</summary>
    const double LookEvery = 5.0;
    /// <summary>A follow that never shows as running this long after it was taken counts as ended (the camera dropped it).</summary>
    const double StartGrace = 1.0;

    MethodInfo? _follow, _hold, _release, _camRelease;
    PropertyInfo? _following, _busy;
    double _lookedAt = double.NegativeInfinity;
    bool _broken;

    int _lastSeen = -1, _id;
    double _readyAt, _startedAt;
    bool _running, _seenRunning, _held, _gone;
    (bool Follow, bool Flak)? _applied;
    Dot[]? _before, _now;
    float _alpha;

    public void Frame(AirView view, AirView? before, float alpha, double now)
    {
        if (_broken) return;
        if (DroneFeed.Active) { _lastSeen = Math.Max(_lastSeen, view.Dots.Length == 0 ? _lastSeen : view.Dots.Max(d => d.Id)); return; }   // 0.17.14: the drone feed holds the view
        try
        {
            _now = view.Dots;
            _before = before?.Dots;
            _alpha = alpha;
            Settings();
            Find(now);
            bool holding = !_running && now < _holdUntil;
            CamExit.Active = _running || holding;
            if (_running)
            {
                CamExit.Pad();
                if (CamExit.Take() is { Length: > 0 } why && !(_long && why == "walking key" && now - _startedAt < 0.8)) { Exit(why, now); return; }
                Watch(now);
            }
            else if (holding)
            {
                CamExit.Pad();
                if (CamExit.Take() is { Length: > 0 } why)
                {
                    _holdUntil = double.NegativeInfinity;
                    CamExit.Active = false;
                    _camRelease?.Invoke(null, [Caller]);
                    Counters.Add("cam.exit");
                    Log.Line($"shell camera: the blast hold handed back by the player ({why})");
                    return;
                }
                if (_following?.GetValue(null) is false && now - _holdFrom > StartGrace) _holdUntil = double.NegativeInfinity;   // the Kit ended it
            }
            else { CamExit.Take(); CamExit.Pad(); }   // nothing held: an old press is dropped (Pad notes the camera is not held)
            bool busy = _follow is null || _running || holding || (_busy?.GetValue(null) is true);
            var (id, seen) = ShellCamCore.Pick(view.Dots, _lastSeen, now, _readyAt, busy, ShellCamCore.Mode, AirSettings.Now.FollowMissiles);
            if (_lastSeen < 0) seen = Math.Max(seen, 0);   // the first frame only marks what already flies
            bool first = _lastSeen < 0;
            _lastSeen = seen;
            if (first || id is not { } pick) return;
            Start(pick, now);
        }
        catch (Exception e)
        {
            _broken = true;
            CamExit.Active = false;
            Counters.Add("cam.broken");
            Log.Exception("shell camera (off for this session)", e);
            try { Slow(false); } catch { }
        }
    }

    double _holdUntil = double.NegativeInfinity, _holdFrom;

    /// <summary>0.17.11 (user 2026-12-13: "if you died with the vest on, the cam cuts to the next player character because the person is dead"):
    /// a vest of the player's people went off at <paramref name="at"/>: the Director's Kit holds on a fixed point looking at the blast
    /// (ShellCamCore.BlastView) for BlastSeconds, so the game moving the selection to the next squad member when the wearer dies does not take
    /// the shot away; the Kit eases back to the player's camera (on the new character) after it. Nothing while a shot is followed.</summary>
    public void HoldBlast(Vector3 at, Vector3 eye, double now)
    {
        if (_broken || _follow is null || _running || now < _holdUntil) return;
        if (ShellCamCore.BlastView(at, eye) is not var (point, look)) return;
        try
        {
            if (_follow.Invoke(null, [Caller, (Func<Vector3?>)(() => point), (Func<Vector3?>)(() => look), ShellCamCore.BlastSeconds, ShellCamCore.BlastLinger]) is true)
            {
                (_holdFrom, _holdUntil) = (now, now + ShellCamCore.BlastSeconds + ShellCamCore.BlastLinger);
                Counters.Add("cam.vest_hold");
                Log.Line($"shell camera: holding on the vest's blast at {AirSystem.V(at)} for {ShellCamCore.BlastSeconds:0} s (the wearer's death moves the selection)");
            }
            else Counters.Add("cam.vest_hold_refused");
        }
        catch (Exception e) { Log.Exception("shell camera: vest hold", e); }
    }

    void Start(int id, double now)
    {
        int shot = id;
        _long = _now?.Any(d => d.Id == id && d.Round is 4 or 5) == true;
        Func<Vector3?> where = _long ? () => Chase(shot) : () => ShellCamCore.Where(shot, _before, _now, _alpha);
        Func<Vector3?> heading = () => ShellCamCore.Heading(shot, _now);
        bool taken = _follow!.Invoke(null, [Caller, where, heading, _long ? LongSeconds : 0.0, _long ? LongLinger : -1.0]) is true;
        if (!taken)
        {
            Counters.Add("cam.refused");
            _readyAt = now + 1.0;   // the Kit's switch is off or another caller holds it: look again in a second
            return;
        }
        (_id, _running, _seenRunning, _startedAt, _gone, _renewedAt) = (id, true, false, now, false, now);
        Counters.Add("cam.follow");
        Log.Line($"shell camera: following shot {id}");
    }

    void Watch(double now)
    {
        bool following = _following?.GetValue(null) is true;
        if (following) _seenRunning = true;
        if (following || (!_seenRunning && now - _startedAt < StartGrace))
        {
            float eta = float.NaN;
            bool there = false;
            if (_now is not null) foreach (var d in _now) if (d.Id == _id) { (eta, there) = (d.Eta, true); break; }
            if (there && _now is not null) foreach (var d in _now) if (d.Id == _id) { (_lastAt, _lastDir) = (d.Position, d.Velocity); break; }
            if (!there && !_gone && _long && _now is not null && AirMath.Ok(_lastAt))
            {
                // MIRV bus split handoff: if a freshly spawned MIRV warhead is right near where the bus vanished, follow it all the way to impact!
                int childId = 0;
                float bestD2 = 300f * 300f;
                foreach (var d in _now)
                {
                    if (d.Round is not (4 or 5) || d.Id == _id) continue;
                    float d2 = Vector3.DistanceSquared(d.Position, _lastAt);
                    if (d2 < bestD2) { bestD2 = d2; childId = d.Id; }
                }
                if (childId > 0)
                {
                    _id = childId;
                    there = true;
                    _renewedAt = now;
                    int nextShot = childId;
                    _follow!.Invoke(null, [Caller, (Func<Vector3?>)(() => Chase(nextShot)), (Func<Vector3?>)(() => ShellCamCore.Heading(nextShot, _now)), LongSeconds, LongLinger]);
                    Log.Line($"shell camera: MIRV split -> tracking reentry warhead {childId}");
                }
            }
            if (!there && !_gone)
            {
                (_gone, _goneAt) = (true, now);
                Log.Line($"shell camera: shot {_id} burst or landed");
                // 0.17.2: after a missile's impact the camera stays on its mushroom cloud: a follow of the rising cap, seen from the way the
                // missile came, for CloudSeconds (the Kit's own linger is 5 s at most)
                if (_long && AirMath.Ok(_lastAt))
                {
                    var at = new Vector3(_lastAt.X, _lastAt.Y, _lastAt.Z);
                    var dir = new Vector3(_lastDir.X, 0, _lastDir.Z);
                    if (!(dir.LengthSquared() > 1e-4f)) dir = Vector3.UnitZ;
                    double from = now;
                    // 0.17.10 (user 2026-12-13: "I didn't even see the explosion when the first one hit this time"): the follow was the rising cap
                    // itself, so the Kit's camera stood a few metres from the blast's middle, inside the burst, which 0.17.8 fades near the eye.
                    // Now the camera's point stands back along the way the missile came (CloudView: 300 m, more as the cap rises), level with the
                    // middle of the cloud, looking at it
                    var flat = Vector3.Normalize(dir);
                    Func<Vector3?> cap = () => ShellCamCore.CloudView(at, flat, (float)Math.Min(Mushroom.Life, (DateTime.UtcNow - _cloudClock).TotalSeconds));
                    _cloudClock = DateTime.UtcNow;
                    if (_follow!.Invoke(null, [Caller, cap, (Func<Vector3?>)(() => flat), CloudSeconds, CloudLinger]) is true)
                    {
                        Counters.Add("cam.follow_cloud");
                        Log.Line("shell camera: staying on the mushroom cloud");
                    }
                }
            }
            // 0.17.1 (user 2026-12-13: "the KillCam will follow the trajectory of it right?"): a ballistic missile flies 30 s to 2 minutes and
            // the Director's Kit keeps one follow 20 s at most; the same caller asking again while it runs carries the chase on (no cut, no ease
            // back), so a missile's follow is renewed every LongRenew real seconds until it lands
            if (there && _long && now - _renewedAt >= LongRenew)
            {
                _renewedAt = now;
                int shot = _id;
                if (_follow!.Invoke(null, [Caller, (Func<Vector3?>)(() => Chase(shot)), (Func<Vector3?>)(() => ShellCamCore.Heading(shot, _now)), LongSeconds, LongLinger]) is true)
                    Counters.Add("cam.follow_renewed");
                else Counters.Add("cam.follow_renew_refused");
            }
            bool slow = ShellCamCore.SlowNow(AirSettings.Now.SlowLast, _gone, eta) && !(_long && _gone && now - _goneAt > 3.0);   // 0.17.2: the cloud plays at speed
            if (slow && !_held) Log.Line($"shell camera: the last second{(_gone ? " (the burst)" : $" ({eta:0.00} s to go)")}: slowing time");
            Slow(slow);
            return;
        }
        CamExit.Active = _running = false;
        double cool = AirSettings.Now.Cooldown;
        _readyAt = now + (double.IsFinite(cool) ? Math.Clamp(cool, 0, 60) : ShellCamCore.Cooldown);
        Slow(false);
        Log.Line($"shell camera: shot {_id} done");
    }

    /// <summary>0.17.6: the player's way out: the Kit eases back to the player's camera, time runs at speed again, and no new shot is picked
    /// for the cooldown (the cloud keeps rising where it is, to be looked at from the player's own camera).</summary>
    void Exit(string why, double now)
    {
        CamExit.Active = _running = false;
        _camRelease?.Invoke(null, [Caller]);
        Slow(false);
        double cool = AirSettings.Now.Cooldown;
        _readyAt = now + Math.Max(3.0, double.IsFinite(cool) ? Math.Clamp(cool, 0, 60) : ShellCamCore.Cooldown);
        Counters.Add("cam.exit");
        Log.Line($"shell camera: shot {_id} handed back by the player ({why})");
    }

    void Slow(bool on)
    {
        if (on && !_held && _hold is not null)
        {
            double speed = AirSettings.Now.SlowSpeed;
            _held = _hold.Invoke(null, [SlowHolder, double.IsFinite(speed) ? Math.Clamp(speed, 0.05, 1) : 0.25]) is true;
            if (_held) Counters.Add("cam.slow");
        }
        else if (!on && _held)
        {
            _held = false;
            _release?.Invoke(null, [SlowHolder]);
        }
    }

    /// <summary>The two switches into the mode, when they change (so a console "air cam" for a test stays until the player moves one).</summary>
    void Settings()
    {
        var now = (AirSettings.Now.Follow, AirSettings.Now.FollowFlak);
        if (_applied == now) return;
        _applied = now;
        ShellCamCore.Mode = ShellCamCore.ModeFor(now.Follow, now.FollowFlak);
        Log.Line("shell camera: " + ShellCamCore.Describe(ShellCamCore.Mode) + " (Settings > Mods)");
    }

    void Find(double now)
    {
        if (_follow is not null && (_hold is not null || now - _lookedAt < LookEvery * 12)) return;
        if (now - _lookedAt < LookEvery) return;
        _lookedAt = now;
        foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (_follow is null && a.GetType("PZA.Camera.Meitou.CameraApi") is { } cam
                && cam.GetMethod("Follow", BindingFlags.Public | BindingFlags.Static) is { } f && f.GetParameters().Length == 5)
            {
                (_follow, _following, _busy) = (f, cam.GetProperty("Following"), cam.GetProperty("Holding"));
                _camRelease = cam.GetMethod("Release", BindingFlags.Public | BindingFlags.Static, [typeof(string)]);
                Log.Line("shell camera: PZA's Director's Kit found (CameraApi.Follow)");
            }
            if (_hold is null && a.GetType("PZA.SlowMotion.Meitou.SlowMoApi") is { } slow
                && slow.GetMethod("Hold", [typeof(string), typeof(double)]) is { } h && slow.GetMethod("Release", [typeof(string)]) is { } r)
            {
                (_hold, _release) = (h, r);
                Log.Line("shell camera: PZA's SlowMo found (SlowMoApi.Hold)");
            }
        }
    }
}
