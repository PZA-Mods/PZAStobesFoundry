// Stobe's Foundry by PZA: Compact Pinnable Native Meitou HUD Dock (UiSlots.Overlay, UiNode / UiStyle).
// Author: PZA. Licence: GPLv3 or later.
// The Foundry panel (Shift + B), on Meitou's own interface, at the right edge: folds to a pill, six pages: BUILD (0.30.0: place everything the
// Foundry makes), GUNS, EYE, STOBE, LOOK, CUES. Each page is a list of rows (Lines) with two looks: a NarkOS terminal in a rusted monitor
// (FoundryCrt, 0.30.0) or plain dark buttons (the setting "Plain Foundry panel").
using System.Collections.Concurrent;
using System.Numerics;
using Meitou.Game.Ui;
using Meitou.Modding;
using Meitou.Simulation;

namespace PZA.AirCombat.Meitou;

public sealed class FoundryDock(AirFrame frame)
{
    public const string Id = "pza.aircombat.dock";
    const float Width = 560f;   // 0.26.0: was 440 (user: "The menu for foundry will probably need a lot more space!")
    const float Pad = 14f;
    const float Gap = 8f;
    const float BtnH = 38f;
    const float TabH = 34f;
    const float HdrH = 38f;
    const float LblH = 26f;
    const float PillW = 200f;

    enum Tab : byte { Eye = 0, Stobe = 1, Cues = 2, Guns = 3, Look = 4, Build = 5, Kills = 6 }

    bool _visible = true;
    bool _collapsed = true;   // starts as a compact pinned pill on the right edge; click or Shift+B expands, drag header/pill to move anywhere!
    bool _hasPos, _dragMoved;
    float _posX, _posY = 136f, _w = PillW, _h = HdrH;
    float _lastVpW = 1920f, _lastVpH = 1080f;
    Tab _tab = Tab.Build;
    bool _recording;
    readonly List<string> _cues = [];
    string _cuePath = "";
    long _detPrimed, _iedPrimed, _killsPrimed;
    ModContext _ctx = null!;
    string _sPanel = "", _sHeader = "", _sHeaderRec = "", _sTab = "", _sTabOn = "", _sBtn = "", _sEyeBtn = "", _sDanger = "", _sInfo = "";
    readonly ConcurrentQueue<Action<ModFrame>> _todo = new();

    public void Setup(ModContext context)
    {
        _ctx = context;
        _cuePath = Path.Combine(context.Folder, "behemoth_cue.txt");
        LoadCues();
    }

    /// <summary>When REC is ON, records any live action (from the dock OR from ground click-to-target) into behemoth_cue.txt.</summary>
    public void RecordCue(string line)
    {
        if (!_recording || string.IsNullOrWhiteSpace(line)) return;
        _cues.Add(line.Trim());
        SaveCues();
        Counters.Add("dock.cue_record");
    }

    void LoadCues()
    {
        _cues.Clear();
        try
        {
            if (!File.Exists(_cuePath)) return;
            foreach (string raw in File.ReadAllLines(_cuePath))
            {
                string t = raw.Trim();
                if (t.Length == 0 || t.StartsWith('#') || t.StartsWith("//")) continue;
                _cues.Add(t);
            }
        }
        catch { }
    }

    void SaveCues()
    {
        try
        {
            var lines = new List<string>(_cues.Count + 2)
            {
                "# Programmed in-game via Stobe's Foundry Native UI Cue Programmer.",
                "# Press Shift + = (or Shift + Numpad+) to step/play even while HUD is hidden (F7).",
            };
            lines.AddRange(_cues);
            File.WriteAllLines(_cuePath, lines);
        }
        catch (Exception e) { Log.Exception("dock.save_cues", e); }
    }

    public void Register(UiRegistration reg)
    {
        _sPanel     = reg.RegisterStyle("dock.panel",      new UiStyle { Background = new(0.07f, 0.08f, 0.10f, 0.88f), Text = new(0.92f, 0.92f, 0.88f, 1f) });
        _sHeader    = reg.RegisterStyle("dock.header",     new UiStyle { Background = new(0.12f, 0.14f, 0.18f, 0.95f), Hover = new(0.18f, 0.21f, 0.27f, 0.97f), Active = new(0.24f, 0.28f, 0.35f, 1f), Text = new(0.96f, 0.78f, 0.38f, 1f), TextAlign = "Center VCenter", TextScale = 1.04f });
        _sHeaderRec = reg.RegisterStyle("dock.header.rec", new UiStyle { Background = new(0.38f, 0.09f, 0.09f, 0.96f), Hover = new(0.50f, 0.13f, 0.13f, 0.98f), Active = new(0.60f, 0.16f, 0.16f, 1f), Text = new(1.00f, 0.90f, 0.84f, 1f), TextAlign = "Center VCenter", TextScale = 1.02f });
        _sTab    = reg.RegisterStyle("dock.tab",    new UiStyle { Background = new(0.11f, 0.12f, 0.15f, 0.90f), Hover = new(0.18f, 0.20f, 0.25f, 0.95f), Active = new(0.22f, 0.25f, 0.30f, 1f), Text = new(0.78f, 0.80f, 0.84f, 1f), TextAlign = "Center VCenter", TextScale = 0.98f });
        _sTabOn  = reg.RegisterStyle("dock.tab.on", new UiStyle { Background = new(0.24f, 0.21f, 0.14f, 0.96f), Hover = new(0.30f, 0.26f, 0.17f, 0.98f), Active = new(0.34f, 0.29f, 0.19f, 1f), Text = new(1.00f, 0.84f, 0.42f, 1f), TextAlign = "Center VCenter", TextScale = 0.98f });
        _sBtn    = reg.RegisterStyle("dock.btn",    new UiStyle { Background = new(0.14f, 0.16f, 0.20f, 0.92f), Hover = new(0.22f, 0.26f, 0.33f, 0.96f), Active = new(0.28f, 0.33f, 0.42f, 1f), Disabled = new(0.10f, 0.10f, 0.12f, 0.55f), Text = new(0.93f, 0.94f, 0.96f, 1f), TextAlign = "Center VCenter", TextScale = 1.00f });
        _sEyeBtn = reg.RegisterStyle("dock.eye",    new UiStyle { Background = new(0.24f, 0.12f, 0.11f, 0.94f), Hover = new(0.38f, 0.17f, 0.14f, 0.97f), Active = new(0.48f, 0.22f, 0.16f, 1f), Disabled = new(0.14f, 0.10f, 0.10f, 0.55f), Text = new(1.00f, 0.84f, 0.70f, 1f), TextAlign = "Center VCenter", TextScale = 1.00f });
        _sDanger = reg.RegisterStyle("dock.danger", new UiStyle { Background = new(0.36f, 0.10f, 0.10f, 0.95f), Hover = new(0.50f, 0.14f, 0.14f, 0.98f), Active = new(0.62f, 0.18f, 0.18f, 1f), Text = new(1.00f, 0.88f, 0.82f, 1f), TextAlign = "Center VCenter", TextScale = 0.98f });
        _sInfo   = reg.RegisterStyle("dock.info",   new UiStyle { Background = default, Text = new(0.80f, 0.83f, 0.88f, 1f), TextAlign = "Left VCenter", TextScale = 0.94f });

        FoundryCrt.Register(reg, _ctx.Folder);

        string act = reg.RegisterAction("dock.act", OnClick);
        string ctrl = reg.RegisterControl("dock.ctrl", c => Build(c, act));
        reg.Contribute(UiSlots.Overlay, c => c.CreateControl(ctrl));
    }

    /// <summary>Shift+B toggles the compact Native HUD Dock open/collapsed (never opens a giant blocking window).</summary>
    public void Toggle()
    {
        if (NetLink.Joined) { Log.Line(NetLink.Note); return; }
        if (!_visible) { _visible = true; _collapsed = false; }
        else _collapsed = !_collapsed;
        Counters.Add("dock.toggle");
    }

    /// <summary>Test runs: open or folded, and each button's argument with its middle on the screen.</summary>
    public void Fold(bool fold) => (_visible, _collapsed) = (true, fold);
    public string Buttons() => $"panel {_rootX:0},{_rootY:0} {_w:0}x{_h:0} " + string.Join(" ", _hitRects.ToArray().Select(r => $"{r.Arg}@{r.X + r.W / 2:0},{r.Y + r.H / 2:0}"));

    // F7 HUD-hidden direct click & drag support (Meitou's UiHost.ArrangeHudHidden draws ShowWithHudHidden nodes without routing clicks)
    readonly List<(float X, float Y, float W, float H, string Arg, bool Header)> _hitRects = [];
    float _rootX, _rootY;
    bool _f7Down, _f7Drag, _f7Moved;
    Vector2 _f7Start, _f7Prev;

    Vector2 _pointer = new(-1f, -1f);

    public void Drain(ModFrame f)
    {
        _pointer = new(f.Pointer.X * _lastVpW / MathF.Max(1f, f.ScreenSize.X), f.Pointer.Y * _lastVpH / MathF.Max(1f, f.ScreenSize.Y));
        if (!f.UiVisible && _visible && !NetLink.Joined && !DroneFeed.Active && (!frame.Aiming || frame.AimKeepsPanel) && _hitRects.Count > 0)
        {
            bool down = f.Held(global::Meitou.Game.Host.Input.MouseButton.Left);
            float sx = _lastVpW / MathF.Max(1f, f.ScreenSize.X);
            float sy = _lastVpH / MathF.Max(1f, f.ScreenSize.Y);
            var pt = new Vector2(f.Pointer.X * sx, f.Pointer.Y * sy);
            if (down && !_f7Down)
            {
                for (int i = _hitRects.Count - 1; i >= 0; i--)
                {
                    var r = _hitRects[i];
                    if (pt.X < r.X || pt.X > r.X + r.W || pt.Y < r.Y || pt.Y > r.Y + r.H) continue;
                    if (r.Header)
                    {
                        if (!_hasPos)
                        {
                            float activeW = _w;
                            (_posX, _posY) = (_rootX, _rootY);
                            _hasPos = true;
                        }
                        _f7Drag = true;
                        _f7Moved = false;
                        _f7Start = _f7Prev = pt;
                    }
                    else
                    {
                        DispatchArg(r.Arg);
                        Counters.Add("dock.f7_click");
                    }
                    break;
                }
            }
            else if (down && _f7Drag)
            {
                var delta = pt - _f7Prev;
                _f7Prev = pt;
                float activeW = _w;
                _posX = Math.Clamp(_posX + delta.X, 8f, MathF.Max(8f, _lastVpW - activeW - 8f));
                _posY = Math.Clamp(_posY + delta.Y, 8f, MathF.Max(8f, _lastVpH - _h - 8f));
                _hasPos = true;
                if (Vector2.DistanceSquared(pt, _f7Start) > 25f) _f7Moved = true;
            }
            else if (!down && _f7Down && _f7Drag)
            {
                if (!_f7Moved) { _collapsed = !_collapsed; Counters.Add("dock.collapse"); }
                _f7Drag = false;
                _f7Moved = false;
            }
            _f7Down = down;
        }
        else
        {
            _f7Down = false;
            _f7Drag = false;
        }
        while (_todo.TryDequeue(out var a)) a(f);
    }

    PlaceKind? _picked;

    static bool Primed(long at) => at > 0 && Environment.TickCount64 - at < 3000;

    static DroneView OwnDrone(AirView? v) => v is null ? default : v.Drones.Where(d => d.Faction == v.PlayerFaction && d.State < 2).OrderBy(d => d.Id).FirstOrDefault();

    /// <summary>What the BUILD tab calls it.</summary>
    public static string Title(PlaceKind k) => k switch
    {
        PlaceKind.Flak => "Flak gun", PlaceKind.Field => "Field gun", PlaceKind.Howitzer => "Howitzer", PlaceKind.Rocket => "Rocket launcher",
        PlaceKind.Catapult => "Catapult", PlaceKind.Trebuchet => "Trebuchet", PlaceKind.Silo => "Missile silo", PlaceKind.Mine => "One mine",
        PlaceKind.Minefield => "Minefield", PlaceKind.Bastion => "Bastion", PlaceKind.TrainLoop => "Train loop", _ => "Tunnel loop",
    };

    /// <summary>Two lines and a remark about it (21 letters a line), and the picture's name ("": none).</summary>
    static (string A, string B, string Note, string Pic) About(PlaceKind k) => k switch
    {
        PlaceKind.Flak => ("Shoots at what flies", "and what drives.", "Needs a gunner.", "flak"),
        PlaceKind.Field => ("Shells a spot on", "the ground.", "Needs a gunner.", "field"),
        PlaceKind.Howitzer => ("Lobs shells high,", "over walls and hills.", "Needs a gunner.", "howitzer"),
        PlaceKind.Rocket => ("Fires a salvo of", "rockets.", "Needs a gunner.", "rocket"),
        PlaceKind.Catapult => ("Throws a stone at", "a spot.", "Needs a gunner.", "catapult"),
        PlaceKind.Trebuchet => ("Throws the heaviest", "stones, far.", "Needs a gunner.", "trebuchet"),
        PlaceKind.Silo => ("Launches big missiles", "from the GUNS page.", "Needs no gunner.", "silo"),
        PlaceKind.Mine => ("Goes off when an", "enemy steps near.", "Buried.", "mine"),
        PlaceKind.Minefield => ("Three rows of mines,", "22 m wide.", "Buried.", "mine"),
        PlaceKind.Bastion => ("A concrete wall that", "breaks piece by piece.", "", "bastion"),
        PlaceKind.TrainLoop => ("An oval of track with", "an armoured train.", "92 m across.", "train"),
        _ => ("The train loop, with", "a tunnel over it.", "92 m across.", "train"),
    };

    /// <summary>No more of these fit (the same limits as the placing itself).</summary>
    public bool Full(PlaceKind k, AirView? v) => v is not null && (PlaceRule.IsGun(k) ? GroundGuns(v) >= Mounts.MaxMounts
        : k == PlaceKind.Silo ? v.Silos.Length >= Silos.MaxSilos : k is PlaceKind.Mine or PlaceKind.Minefield && v.Charges.Length >= Charges.MaxCharges);

    static int GroundGuns(AirView v) => v.Mounts.Count(m => !m.OnWall);

    /// <summary>The pointer is over the panel (it takes the clicks there while something is placed or aimed).</summary>
    public bool Over(ModFrame f)
    {
        if (!_visible || NetLink.Joined) return false;
        float px = f.Pointer.X * _lastVpW / MathF.Max(1f, f.ScreenSize.X) - _rootX, py = f.Pointer.Y * _lastVpH / MathF.Max(1f, f.ScreenSize.Y) - _rootY;
        return px >= 0 && py >= 0 && px <= _w && py <= _h;
    }

    // ---- the pages: lists of rows; the two looks below draw them

    enum Look : byte { Normal, On, Fire, Danger }
    enum Row : byte { Head, Note, Small, Buttons, About, Table }
    sealed record Item(string Key, string Text, string Arg, string Tip, Look Look = Look.Normal, bool On = true);
    sealed record Line(Row Kind, string A, string B = "", int Cols = 1, Item[]? Items = null);

    static Line Head(string title, string note = "") => new(Row.Head, title, note);
    static Line Btns(int cols, params Item[] items) => new(Row.Buttons, "", "", cols, items);
    static Look OnIf(bool on) => on ? Look.On : Look.Normal;

    List<Line> Page(AirView? view) => _tab switch
    {
        Tab.Build => BuildPage(view), Tab.Guns => GunsPage(view), Tab.Eye => EyePage(view), Tab.Stobe => StobePage(view), Tab.Look => LookPage(), Tab.Kills => KillsPage(view), _ => CuesPage(),
    };

    List<Line> BuildPage(AirView? view)
    {
        Item P(PlaceKind k, string tip) => new("p_" + k, Title(k), "place:" + k, tip, OnIf(frame.Placing == k), !Full(k, view));
        int guns = view is null ? 0 : GroundGuns(view), mines = view?.Charges.Count(c => c.Mine) ?? 0;
        var lines = new List<Line>
        {
            new(Row.About, ""),
            Head("GUNS", _ctx.Tr("{1} of {2} placed", guns, Mounts.MaxMounts)),
            Btns(2, P(PlaceKind.Flak, "A flak gun: whoever mans it shoots at aircraft, drones and vehicles by itself"), P(PlaceKind.Field, "A field gun: shells a spot you choose on the GUNS page")),
            Btns(2, P(PlaceKind.Howitzer, "A howitzer: high arcs, over walls and hills"), P(PlaceKind.Rocket, "A rocket launcher: a salvo at a spot, then a long reload")),
            Head("SIEGE"),
            Btns(2, P(PlaceKind.Catapult, "A catapult: throws stones at a spot"), P(PlaceKind.Trebuchet, "A counterweight trebuchet: slow, heavy, far")),
            Head("MISSILES", _ctx.Tr("{1} of {2} silos", view?.Silos.Length ?? 0, Silos.MaxSilos)),
            Btns(1, P(PlaceKind.Silo, "A missile silo: launch from the GUNS page")),
            mines > 0 ? Head("MINES", _ctx.Tr("{1} laid", mines)) : Head("MINES"),
            Btns(2, P(PlaceKind.Mine, "One pressure mine"), P(PlaceKind.Minefield, "Three staggered rows, 22 m wide; the arrow points away from its front row")),
            Head("STRUCTURES"),
            Btns(2, P(PlaceKind.Bastion, "A concrete wall in 16 pieces that breaks and collapses under fire"),
                new("p_track", "Railway track", "gun:rail_node", "Click the ground to lay track piece by piece; near the start it closes to a loop", OnIf(frame.LayingTrack))),
            Btns(2, P(PlaceKind.TrainLoop, "An oval of track with an armoured train on it. Replaces the railway that is there"), P(PlaceKind.TunnelLoop, "The same with a tunnel and lamps. Replaces the railway that is there")),
        };
        bool cars = (view?.RailCars.Length ?? 0) > 0;
        if (cars || (view?.RailSegs.Length ?? 0) > 0)
            lines.Add(Btns(2, cars ? new("g_rbrd", "Board / leave", "gun:rail_board", "The selected character gets on the train, or off it") : new("g_rbrd", "Put a train on it", "gun:rail_train", "A train on your own track"),
                new("g_rclr", "Clear railway", "gun:rail_clear", "Removes all track and trains", Look.Danger)));
        if ((view?.FractureChunks.Length ?? 0) > 0) lines.Add(Btns(1, new Item("g_fclr", "Clear bastions", "gun:frac_clear", "Removes every bastion", Look.Danger)));
        return lines;
    }

    List<Line> GunsPage(AirView? view)
    {
        var lines = new List<Line>();
        var spots = (view?.Mounts ?? []).Where(g => g.Kind != GunKind.Flak && g.Hauler.IsNone).Take(6).ToArray();
        lines.Add(Head("YOUR GUNS", _ctx.Tr(spots.Length > 0 ? "pick one, click the ground" : "none to aim: see BUILD")));
        if (spots.Length > 0)
            lines.Add(Btns(2, [.. spots.Select(g => new Item("gs_" + g.Id, $"{_ctx.Tr(GunTitle(g.Kind))} {g.Id}", "gun:spot:" + g.Id, "Then click the ground: its gunner shells that spot"))]));
        var silos = (view?.Silos ?? []).Where(s => s.Faction == view!.PlayerFaction).ToArray();
        bool ready = silos.Any(s => s.Reload <= 0f);
        lines.Add(Head("MISSILES", silos.Length == 0 ? _ctx.Tr("no silo: see BUILD") : ready ? _ctx.Tr("silo ready") : _ctx.Tr("reloading, {1} s", silos.Min(s => s.Reload).ToString("0"))));
        int war = frame.AimingWarhead;
        lines.Add(Btns(3, new("m_0", "Missile", "launch:0", "A big missile from the nearest ready silo: then click the target", war == 0 ? Look.On : Look.Fire, ready),
            new("m_1", "Gas", "launch:1", "A gas missile: a cloud that lingers", war == 1 ? Look.On : Look.Fire, ready),
            new("m_2", "MIRV", "launch:2", "A missile that splits into several warheads", war == 2 ? Look.On : Look.Fire, ready)));
        var drone = OwnDrone(view);
        lines.Add(Head("DRONE", drone.Id > 0 ? _ctx.Tr(drone.State == 0 ? "one on its way" : "one circling") : ""));
        lines.Add(drone.Id > 0
            ? Btns(2, new("d_go", "Send it to...", "drone:go", "Then click where it should circle", OnIf(frame.AimingDrone)), new("d_cam", "Open its camera", "drone:feed", "Look through the drone and fire its missiles"))
            : Btns(1, new Item("d_go", "Launch a drone", "drone:go", "Then click where it should circle. The selected character launches it", OnIf(frame.AimingDrone))));
        lines.Add(Head("BY HAND"));
        lines.Add(Btns(1, new Item("g_rpg", "Fire Scrap RPG", "gun:rpg", "The selected character fires a shoulder rocket at the spot you click: mind the backblast", Look.Fire)));
        lines.Add(Btns(3, new("g_sm0", "White smk", "gun:smoke:0", "Throw a white smoke grenade: cover"), new("g_sm1", "Red smk", "gun:smoke:1", "Throw a red smoke grenade: marks a target"),
            new("g_sm2", "Green smk", "gun:smoke:2", "Throw a green smoke grenade: marks a landing or meeting place")));
        bool any = FoundryApi.CommandCharges(out int planted, out int cars);
        lines.Add(Head("IEDS", any ? cars > 0 ? _ctx.Tr("{1} planted, {2} in cars", planted, cars) : _ctx.Tr("{1} planted", planted) : _ctx.Tr("none on command")));
        lines.Add(Btns(1, new Item("ied_all", any && Primed(_iedPrimed) ? _ctx.Tr("PRESS AGAIN TO SET OFF {1}", planted + cars) : _ctx.Tr("DETONATE ALL ON COMMAND ({1})", planted + cars), "ied:all",
            "Sets off every IED of yours that waits for a command, also on animals and in cars, even the one you sit in. Press twice. Never a worn vest", any && Primed(_iedPrimed) ? Look.Danger : Look.Fire, any)));
        lines.Add(Head("BATTLES"));
        lines.Add(Btns(2, new("g_skm", "UC vs HN", "gun:skirmish", "United Cities and Holy Nation columns with armed vehicles, walkers and guns, where the camera looks", Look.Fire),
            new("g_skh", "With Behemoths", "gun:skirmish_heavy", "The same battle with a Behemoth on each side", Look.Fire)));
        lines.Add(Btns(1, new Item("g_skc", "Clear the battle", "gun:skirmish_clear", "Removes the battle's squads and vehicles")));
        lines.Add(Btns(1, new Item("g_win", "Guns and vest window", "gun:window", "The full list of guns and IEDs, and the vest")));
        return lines;
    }

    static string GunTitle(GunKind k) => Title(k switch
    {
        GunKind.Field => PlaceKind.Field, GunKind.Howitzer => PlaceKind.Howitzer, GunKind.Rocket => PlaceKind.Rocket,
        GunKind.Catapult => PlaceKind.Catapult, GunKind.Trebuchet => PlaceKind.Trebuchet, _ => PlaceKind.Flak,
    });

    static List<Line> EyePage(AirView? view)
    {
        var eye = view?.Eye ?? EyeView.Empty;
        bool useCd = AirSettings.Now.OrbitalCooldowns;
        var lines = new List<Line>
        {
            Head("THE EYE", eye.Beacons.Length > 0 || eye.Strikes.Length > 0 ? $"{eye.Beacons.Length} beacon, {eye.Strikes.Length} strike" : useCd ? "cooldowns on" : "ready"),
        };
        (string Label, int Kind, string Tip)[] strikes =
        [
            ("Venge Laser",      0, "9 s sweeping solar-gold orbital beam + fires"),
            ("Precision Strike", 1, "Hyper-velocity orbital shell + crater"),
            ("380mm Barrage",    2, "12 staggered heavy shells across 38 m"),
            ("MIRV Hellbomb",    3, "Splitting reentry warhead + mushroom cloud"),
            ("Venge Gas",        4, "3 canisters deploying corrosive ash/gas"),
        ];
        foreach (var (lbl, kind, tip) in strikes)
        {
            float cd = kind < eye.Cooldowns.Length ? eye.Cooldowns[kind] : 0f;
            bool ready = !useCd || cd <= 0.05f;
            lines.Add(Btns(1, new Item("eye_" + kind, ready ? lbl : $"{lbl} ({cd:0}s)", "eye:" + kind, tip, Look.Fire, ready)));
        }
        lines.Add(Btns(1, new Item("eye_clr", "Clear active strikes", "eye:clear", "Cancel active beacons & orbital strikes")));
        return lines;
    }

    List<Line> StobePage(AirView? view)
    {
        var lines = new List<Line>();
        var bhs = view?.Behemoths ?? [];
        var bh = bhs.FirstOrDefault(x => x.HasRider);
        if (bh.Id == 0) bh = bhs.FirstOrDefault(x => x.Team == 0);
        if (bh.Id == 0 && bhs.Length > 0) bh = bhs[0];
        if (bh.Id == 0)
        {
            lines.Add(Head("STOBE", "none here yet"));
            lines.Add(Btns(1, new Item("sp_iron", "Spawn Iron Giant", "bh:spawn_iron", "23 m Iron Giant scale")));
            lines.Add(Btns(1, new Item("sp_titan", "Spawn Titan", "bh:spawn_titan", "50 m Titan scale")));
            lines.Add(Btns(1, new Item("sp_canon", "Spawn Canon", "bh:spawn_canon", "106 m Canon scale")));
            lines.Add(Btns(1, new Item("sp_duel", "Spawn Kaiju Duel (2x)", "bh:duel", "Spawn Stobe vs Crimson Rival Behemoth with autonomous duel AI!", Look.Danger)));
            lines.Add(Btns(1, new Item("sp_siege", "2x Stobe City Siege", "bh:assault", "Deploy Alpha & Bravo Stobes outside the nearest Holy Nation city to level it autonomously!", Look.Fire)));
            if (StobeWalker.Available)
            {
                lines.Add(Btns(1, new Item("sp_vf", "Spawn Stobe (VF 6-Slot)", "bh:spawn_vf", "Spawn Stobe as a native 6-slot VehicleFramework Walker (Arms + Shoulders + Core + Armor)")));
                lines.Add(Btns(2, new("sp_spd", "Spider-Stobe", "bh:spawn_spider", "Spawn 4-legged IK Spider-Stobe Siege Walker (pza-spider-stobe)"),
                    new("sp_str", "Scrap Strider", "bh:spawn_strider", "Spawn compact light Scrap Strider Exo-Walker (pza-scout-strider)")));
            }
            else if (StobeWalker.Missing is { } why) lines.Add(new Line(Row.Note, why));
            return lines;
        }
        var rival = bhs.FirstOrDefault(x => x.Team != 0);
        lines.Add(rival.Id != 0 && bh.Team == 0
            ? Head("DUEL", $"#{bh.Id} ({bh.Hp:0}) vs #{rival.Id} ({rival.Hp:0})")
            : Head("STOBE", $"#{bh.Id} HP {bh.Hp:0}, {(bh.Altitude > 5f ? $"air {bh.Altitude / 10:0} m" : bh.KneelBlend > 0.5f ? "kneeling" : "ground")}{(bh.HasRider ? ", WASD" : "")}{(bh.Autonomous ? ", AUTO" : "")}"));
        var cells = new List<Item>();
        void Cell(string id, string label, Look look, string arg, string tip, bool enabled = true) => cells.Add(new Item(id, label, arg, tip, look, enabled));
        Cell("b_auto", bh.Autonomous ? "Auto AI: ON" : "Auto AI: OFF", OnIf(bh.Autonomous), "bh:auto", "He walks and fights by himself");
        Cell("b_duel", rival.Id != 0 ? "+ Spawn Rival" : "Kaiju Duel!", Look.Danger, "bh:duel", "Another Behemoth to fight him");
        Cell("b_siege", "City Siege (HN)", Look.Fire, "bh:assault", "Task Alpha & Bravo Stobes to march on and level the nearest Holy Nation city!");
        Cell("b_walk", "Walk", Look.Normal, "bh:walk", "Then click where he should go");
        Cell("b_fol", "Follow", Look.Normal, "bh:follow", "He follows the selected character");
        Cell("b_mnt", bh.HasRider ? "Dismount" : "Mount", Look.Normal, "bh:mount", "The selected character gets on or off");
        Cell("b_stp", "Stop", Look.Normal, "bh:stop", "Stop");
        Cell("b_fly1", "Fly 180m", Look.Normal, "bh:fly180", "Fly 180m");
        Cell("b_fly2", "Sky 350m", Look.Normal, "bh:fly350", "Sky 350m");
        Cell("b_bst", bh.Boost ? "TURBO: ON" : "Turbo Boost", OnIf(bh.Boost), "bh:boost", "Faster in the air");
        Cell("b_land", "Land", Look.Normal, "bh:land", "Land");
        Cell("b_knl", bh.KneelBlend > 0.5f ? "Stand" : "Kneel", Look.Normal, "bh:kneel", "Kneel down or stand up");
        bool sat = bh.ActionKind is Behemoths.SitDown or Behemoths.Sitting, off = bh.ActionKind is Behemoths.PowerDown or Behemoths.PowerOff;
        Cell("b_sit", sat ? "Get Up" : "Sit Down", OnIf(sat), "bh:sit", "Stobe sits down, facing the nearest camp fire if there is one close by. Left alone near a fire at night he does it by himself. Any order gets him up again");
        Cell("b_pwr", off ? "Wake Up" : "Power Down", OnIf(off), "bh:power", "Stobe's lights go out and he slumps to the ground like an old wreck. He stays that way, also in a saved game, until you wake him, give him an order, or something hits him");
        Cell("b_wow", "Roar", Look.Normal, "bh:wow", "Roar");
        Cell("b_stmp", "Stomp", Look.Fire, "bh:stomp", "Stomp");
        Cell("b_swp", "Sweep", Look.Fire, "bh:sweep", "Sweep");
        Cell("b_rkt", "Rockets", Look.Fire, "bh:fire", "Then click the target");
        Cell("b_mrv", "MIRV", Look.Fire, "bh:strike", "Then click the target");
        Cell("b_fld", "Field Gun (L)", Look.Fire, "bh:field", bh.Lost >= 2 ? "Gone with his left forearm (broken off below 55% health)" : "Fire left-arm kitbashed Field Gun artillery shell. Lost when his left forearm breaks off (below 55% health)", bh.ArmGuns && bh.Lost < 2);
        Cell("b_flk", "Flak Burst (R)", Look.Fire, "bh:flak", "Fire right-arm kitbashed 5-round AA Flak burst", bh.ArmGuns);
        Cell("b_las", "Laser", Look.Fire, "bh:laser", "Then click the target");
        Cell("b_det", Primed(_detPrimed) ? "CONFIRM!" : "Detonate", Look.Danger, "bh:detonate", "Blows Stobe himself up. Press twice");
        Cell("b_slm", "Ground Slam", Look.Fire, "bh:slam", "Stobe leaps and drives the cleaver into the ground: hurts those near it and knocks over everyone further out. A quarter weaker once his left hand is gone (below 75% health)");
        Cell("b_flr", "Sword Flourish", Look.Fire, "bh:flourish", "Stobe draws the cleaver from his back, shows off and hangs it up again. Any order or hit stops him");
        Cell("b_wp", "White Phosphorus", Look.Fire, "bh:wp", "Stobe fires one shell from his right palm at the spot you click. It bursts in the air and rains burning pieces that set the ground alight for 40 seconds: it burns people (armour and race protection count), not walls");
        Cell("b_plm", "Lightning Palm", Look.Fire, "bh:palm", "Seven hand signs, a charge, then Stobe dashes at the spot you click and drives a palm full of lightning into who stands there. Needs both hands: not possible once his left hand has broken off (below 75% health)", bh.Lost < 1);
        Cell("b_arm", bh.ArmGuns ? "Arm Guns: ON" : "Arm Guns: OFF", OnIf(bh.ArmGuns), "bh:armguns", "Attach/detach modular forearm Field Gun & Flak Gun");
        if (StobeWalker.Available) Cell("b_vf", "VF MechFight", Look.Normal, "bh:spawn_vf", "Spawn Stobe as a native VehicleFramework Walker (MechFight AI)");
        Cell("b_clr", "Despawn All", Look.Normal, "bh:clear", "Remove all Foundry Behemoths");
        lines.Add(new Line(Row.Buttons, "", "", 3, [.. cells]));
        return lines;
    }

    static readonly string[] s_causes =
    [
        "Flak", "Field guns", "Howitzers", "Siege", "Rockets", "Missiles", "Drones", "Carbine", "IEDs", "Mines", "Gas and fire", "Stobe", "The Eye", "Other",
        "Melee", "Bolts", "Wounds", "Captives", "Far away",
    ];

    /// <summary>0.30.0: every death in this world, by cause and by who died (KillBook).</summary>
    List<Line> KillsPage(AirView? view)
    {
        long[] k = view is { Kills.Length: KillBook.Causes * KillBook.Sides } ? view.Kills : new long[KillBook.Causes * KillBook.Sides];
        long[] Sum(int from, int to) => [.. Enumerable.Range(0, KillBook.Sides).Select(s => Enumerable.Range(from, to - from).Sum(c => k[c * KillBook.Sides + s]))];
        static Line Row3(string name, long[] n) => new(Row.Table, name, string.Join("|", n));
        var lines = new List<Line>();
        void Group(string title, string total, int from, int to)
        {
            lines.Add(Head(title, "since this count began"));
            lines.Add(new Line(Row.Table, "", "Combatant|Non-combatant|Animal"));
            for (int c = from; c < to; c++)
                if (Sum(c, c + 1) is var n && n.Any(x => x > 0)) lines.Add(Row3(s_causes[c], n));
            lines.Add(Row3(total, Sum(from, to)));
        }
        Group("BY THE FOUNDRY", "Total", 0, KillBook.Foundry);
        Group("BY EVERYTHING ELSE", "Total", KillBook.Foundry, KillBook.Causes);
        lines.Add(new Line(Row.Note, "Combatant: armed or fighting."));
        lines.Add(new Line(Row.Note, "Slaves and prisoners are not."));
        lines.Add(Btns(1, new Item("k_reset", Primed(_killsPrimed) ? "PRESS AGAIN TO START AT 0" : "Start the count again", "kills:reset",
            "Sets every number on this page to 0. Press twice", Primed(_killsPrimed) ? Look.Danger : Look.Normal, k.Any(x => x > 0))));
        return lines;
    }

    static List<Line> LookPage()
    {
        // 0.26.0: what Stobe wears. Every switch is one of Meitou's own mod settings, so it is kept and shows on the Mods page too
        var now = AirSettings.Now;
        bool on = now.StobeCanon;
        (string Key, string Name, bool On, string Tip)[] looks =
        [
            (nameof(now.LookShoulders), "Shoulder plates", now.LookShoulders, "Flat plates over his shoulders, three more down each upper arm"),
            (nameof(now.LookTarp), "Blast tarp (L)", now.LookTarp, "A torn canvas over his left shoulder: it swings, blows in the wind and is thrown by blasts. Needs PZA's LEAF"),
            (nameof(now.LookCore), "Exposed core", now.LookCore, "His core in an open ringed housing under his chest grilles"),
            (nameof(now.LookHowitzer), "Howitzer (R)", now.LookHowitzer, "A short howitzer on his right forearm. Same flak burst"),
            (nameof(now.LookFieldGun), "Field gun (L)", now.LookFieldGun, "A slim field gun on his left forearm. Same shell"),
            (nameof(now.LookThighs), "Thigh plating", now.LookThighs, "Riveted plates with red and teal patches, and a grab rail"),
            (nameof(now.LookShins), "Shin plating", now.LookShins, "Teal scrap plates round his shins"),
            (nameof(now.LookThrusters), "New thrusters", now.LookThrusters, "Cased rocket engines in place of the older back boosters"),
            (nameof(now.LookSkin), "Rust-tan skin", now.LookSkin, "His own metal in the rust and tan of the new parts"),
        ];
        return
        [
            Head("STOBE MK II"),
            Btns(1, new Item("l_all", on ? "STOBE MK II: ON" : "STOBE MK II: OFF", "look:" + nameof(AirSettings.StobeCanon), "Stobe as the Machinists of World's End put him back together: all his new parts at once. Off: he looks as he did before", OnIf(on))),
            Head("PARTS", on ? "each on its own" : "turn Mk II on first"),
            Btns(2, [.. looks.Select(l => new Item("l_" + l.Key, $"{l.Name}: {(l.On ? "ON" : "OFF")}", "look:" + l.Key, l.Tip, OnIf(on && l.On), on)),
                new Item("l_jets", now.StobeBoosters ? "Back thrusters: ON" : "Back thrusters: OFF", "look:" + nameof(now.StobeBoosters), "The engines on his back, old or new. Off: none", OnIf(now.StobeBoosters))]),
        ];
    }

    List<Line> CuesPage()
    {
        // record actions, then play them with Shift + = (also with the HUD hidden)
        var lines = new List<Line>
        {
            Head("CUES", _recording ? "recording: use EYE and STOBE" : $"{_cues.Count} step(s), Shift + = plays"),
            Btns(2, new("c_rec", _recording ? "Stop recording" : "Record", "cue:rec", "Record every Stobe & Eye action you take into behemoth_cue.txt", _recording ? Look.Danger : Look.Fire),
                new("c_play", "Play", "cue:play", "Run/advance script now (works with F7 HUD hidden!)")),
            Btns(3, new("c_wait", "+ Wait", "cue:wait", "Pause until next Shift+= press"), new("c_undo", "Undo", "cue:undo", "Remove last cue step", Look.Normal, _cues.Count > 0),
                new("c_clr", "Clear", "cue:clear", "Clear all steps", Look.Normal, _cues.Count > 0)),
        };
        if (_cues.Count == 0) lines.Add(new Line(Row.Small, "Empty: record, make moves, press F7."));
        for (int i = Math.Max(0, _cues.Count - 7); i < _cues.Count; i++)
        {
            string line = $"{i + 1}. {_cues[i]}";
            lines.Add(new Line(Row.Small, line.Length > 42 ? line[..39] + "..." : line));
        }
        return lines;
    }

    // ---- drawing

    static readonly (Tab Tab, string Name, string Arg, string Tip)[] s_tabs =
    [
        (Tab.Build, "BUILD", "tab:build", "Place guns, silos, mines and structures"), (Tab.Guns, "GUNS", "tab:guns", "Fire what you built: guns, missiles, drones, IEDs"),
        (Tab.Eye, "EYE", "tab:eye", "The Eye orbital strikes"), (Tab.Stobe, "STOBE", "tab:stobe", "Live Behemoth controls"),
        (Tab.Look, "LOOK", "tab:look", "What Stobe wears: switch each new part on or off"), (Tab.Cues, "CUES", "tab:cues", "Program F7 hotkey cue script"),
        (Tab.Kills, "KILLS", "tab:kills", "Who died in this world and what killed them: combatants, non-combatants, animals"),
    ];

    const string PillTip = "Click to expand (Shift+B) • Drag to move", BarTip = "Click to collapse (Shift+B) • Drag to move";

    UiNode Build(UiFrameContext c, string act)
    {
        _hitRects.Clear();
        if (!_visible || NetLink.Joined || DroneFeed.Active || (frame.Aiming && !frame.AimKeepsPanel))
        {
            (_w, _h) = (0f, 0f);
            return new UiNode(Id) { Pickable = false };
        }
        _lastVpW = MathF.Max(400f, c.Viewport.Width);
        _lastVpH = MathF.Max(300f, c.Viewport.Height);
        return AirSettings.Now.PlainPanel ? Plain(c, act) : Crt(c, act);
    }

    /// <summary>Puts a panel of this size on the screen, all of it: where the player left it, else at the right edge.</summary>
    void Spot(float w, float h, float top)
    {
        (_w, _h) = (w, h);
        _rootX = MathF.Round(Math.Clamp(_hasPos ? _posX : _lastVpW - w - 16f, 8f, MathF.Max(8f, _lastVpW - w - 8f)));
        _rootY = MathF.Round(Math.Clamp(_hasPos ? _posY : top, 8f, MathF.Max(8f, _lastVpH - h - 8f)));
    }

    UiNode Root(string style, float w, float h) =>
        new(Id, UiNodeKind.Panel) { Style = style, Pickable = true, ShowWithHudHidden = true, Placement = new UiPlacement(w, h, _rootX, _rootY) };

    // the terminal: every measure below is in u, half a dot: a pixel of the approved drawing at 1080 lines
    const float CrtLeft = 74f, CrtTop = 92f, CrtW = 660f, CrtTail = 98f;
    const int CrtCells = 43;
    /// <summary>The cell each column of numbers ends at (KILLS).</summary>
    static readonly int[] s_ends = [22, 36, 43];

    UiNode Crt(UiFrameContext c, string act)
    {
        float dot = FoundryCrt.Dot(_lastVpH), u = dot / 2f;
        FoundryCrt.Calibrate(c, dot);
        const UiPointerEvents drag = UiPointerEvents.Drag | UiPointerEvents.Release;
        if (_collapsed)
        {
            string name = _recording ? $" FOUNDRY.EXE  * REC {_cues.Count}  [+]" : " FOUNDRY.EXE  [+]";
            float pw = MathF.Round((name.Length * FoundryCrt.CellW + 5) * dot), ph = MathF.Round(17 * dot);
            Spot(pw, ph, 136f);
            _hitRects.Add((_rootX, _rootY, pw, ph, "toggle", true));
            var pill = Root(FoundryCrt.Solid, pw, ph);
            pill.Children.Add(FoundryCrt.Box(Id + ".pg", FoundryCrt.Screen, dot, dot, pw - 2 * dot, ph - 2 * dot));
            pill.Children.Add(FoundryCrt.Button(Id + ".pill", name, FoundryCrt.Row, _recording ? FoundryCrt.Hot : FoundryCrt.Pale, 2 * dot, 5 * dot, dot, name.Length, act, "toggle", PillTip, true, drag));
            return pill;
        }

        var view = frame.Last;
        var lines = Page(view);
        // first how high it all is (the panel must be on the screen before its buttons' places are known to F7), then the drawing
        var kids = new List<UiNode>();
        var hits = new List<(float X, float Y, float W, float H, string Arg, bool Header)>();
        float y = CrtTop;
        string hint = "";            // of the button under the pointer: on the panel's own last lines, so that it covers nothing
        int hintLines = 1;           // room for the longest hint of this page, so that nothing moves while the pointer does
        void Text(string id, string text, float cell, float at, Vector4 colour) => kids.Add(FoundryCrt.Text(Id + "." + id, text, (CrtLeft + cell * 12f) * u, at * u, dot, colour));
        void Button(string id, string text, string style, Vector4? colour, float cell, int cells, string arg, string tip, bool on, UiPointerEvents pointer = default)
        {
            float x = CrtLeft + cell * 12f;
            float bx = x * u, by = (y - 6f) * u, bw = (cells * 12f + 2f) * u, bh = 26f * u, px = _pointer.X - _rootX - bx, py = _pointer.Y - _rootY - by;
            if (on) hits.Add((bx, by, bw, bh, arg, arg == "toggle"));
            var says = FoundryCrt.Wrap(_ctx.Tr(tip), CrtCells - 2);
            hintLines = Math.Max(hintLines, says.Count);
            if (px >= 0f && py >= 0f && px < bw && py < bh)
            {
                hint = string.Join('\n', says);
                if (on && style == FoundryCrt.Row && colour != FoundryCrt.Ink) kids.Add(FoundryCrt.Box(Id + ".lit", FoundryCrt.Lit, bx, by, bw, bh));
            }
            kids.Add(FoundryCrt.Button(Id + "." + id, text, style, colour, bx, y * u, dot, cells, act, arg, "", on, pointer));
        }
        void Rule(string id) { kids.Add(FoundryCrt.Box(Id + "." + id, FoundryCrt.Thin, CrtLeft * u, (y + 5f) * u, (CrtCells * 12f - 4f) * u, dot)); y += 16f; }

        string title = _recording ? $" FOUNDRY.EXE  * REC {_cues.Count}" : " FOUNDRY.EXE";
        Button("hdr", title.PadRight(CrtCells - 4) + "[_]", FoundryCrt.Inverse, null, 0, CrtCells, "toggle", BarTip, true, drag);
        y += 38f;
        float p = 0;
        foreach (var (tab, name, arg, tip) in s_tabs)
        {
            bool on = _tab == tab;
            if (on) kids.Add(FoundryCrt.Box(Id + ".tab", FoundryCrt.InverseRow, (CrtLeft + p * 12f) * u, (y - 6f) * u, (name.Length * 12f + 6f) * u, 27f * u));
            Button("t_" + name, name, FoundryCrt.Row, on ? FoundryCrt.Ink : FoundryCrt.Pale, p + 0.33f, name.Length, arg, tip, true);
            p += name.Length + 2f;
        }
        y += 30f;
        Rule("r0");

        int n = 0;
        foreach (var line in lines)
        {
            string id = "l" + n++;
            switch (line.Kind)
            {
                case Row.Head:
                {
                    string a = _ctx.Tr(line.A), b = _ctx.Tr(line.B);
                    y += 5f;
                    Text(id, a, 0, y, FoundryCrt.Green);
                    if (b.Length > 0) Text(id + "b", b, a.Length + 2, y, FoundryCrt.Dim);
                    y += 27f;
                    break;
                }
                case Row.Note: Text(id, _ctx.Tr(line.A), 0, y, FoundryCrt.Dim); y += 27f; break;
                case Row.Small: Text(id, _ctx.Tr(line.A), 0, y, FoundryCrt.Pale); y += 22f; break;
                case Row.Table:
                {
                    bool top = line.A.Length == 0, sum = line.A == "Total";
                    if (!top) Text(id, _ctx.Tr(line.A), 0, y, sum ? FoundryCrt.Green : FoundryCrt.Pale);
                    var cells = line.B.Split('|');
                    for (int i = 0; i < cells.Length; i++)
                    {
                        string t = _ctx.Tr(cells[i]);
                        Text(id + "c" + i, t, s_ends[i] - t.Length, y, top || t == "0" ? FoundryCrt.Dim : sum ? FoundryCrt.Green : FoundryCrt.Pale);
                    }
                    y += 22f;
                    break;
                }
                case Row.About:
                {
                    var (name, a, b, note, pic) = Shown();
                    if (pic.Length > 0) kids.Add(FoundryCrt.Picture(Id + ".pic", $"pic_{pic}.png", (CrtLeft + 6f) * u, (y + 2f) * u, 240f * u, 140f * u));
                    Text(id + "t", _ctx.Tr(name).ToUpperInvariant(), 22, y + 12f, FoundryCrt.Green);
                    Text(id + "a", _ctx.Tr(a), 22, y + 42f, FoundryCrt.Pale);
                    Text(id + "b", _ctx.Tr(b), 22, y + 64f, FoundryCrt.Pale);
                    if (note.Length > 0) Text(id + "n", _ctx.Tr(note), 22, y + 92f, FoundryCrt.Dim);
                    y += 150f;
                    Rule("r1");
                    break;
                }
                default:
                {
                    var items = line.Items!;
                    var texts = items.Select(i => _ctx.Tr(i.Text)).ToArray();
                    int cols = line.Cols;
                    while (cols > 1 && texts.Any(t => t.Length > CrtCells / cols - 4)) cols--;
                    int room = CrtCells / cols - 3;
                    for (int i = 0; i < items.Length; i++)
                    {
                        var it = items[i];
                        string t = texts[i].Length > room - 1 ? texts[i][..(room - 1)] : texts[i];
                        t = FoundryCrt.Encode(t) is null ? $"[ {t} ]" : "[" + (" " + t).PadRight(room) + "]";
                        var (style, colour) = !it.On ? (FoundryCrt.Row, FoundryCrt.Off) : it.Look switch
                        {
                            Look.On => (FoundryCrt.Inverse, (Vector4?)null), Look.Fire or Look.Danger => (FoundryCrt.Row, FoundryCrt.Hot), _ => (FoundryCrt.Row, FoundryCrt.Pale),
                        };
                        Button(it.Key, t, style, colour, i % cols * MathF.Floor((float)CrtCells / cols + 0.4f), room + 2, it.Arg, it.Tip, it.On);
                        if (i % cols == cols - 1 || i == items.Length - 1) y += 29f;
                    }
                    break;
                }
            }
        }
        y += 6f;
        Rule("r2");
        var says = (hint.Length > 0 ? hint : Doing()).Split('\n');
        y += 4f;
        Text("prompt", ">", 0, y, FoundryCrt.Pale);
        for (int i = 0; i < says.Length; i++) if (says[i].Length > 0) Text("says" + i, says[i], 2, y + i * 22f, FoundryCrt.Pale);
        if (hint.Length == 0 && Environment.TickCount64 / 530 % 2 == 0)
            kids.Add(FoundryCrt.Box(Id + ".cursor", FoundryCrt.Solid, (CrtLeft + (2 + says[0].Length + (says[0].Length > 0 ? 1 : 0)) * 12f) * u, (y - 2f) * u, 10f * u, 18f * u));
        y += (hintLines - 1) * 22f;
        y += 26f;

        float h = y + CrtTail, W = MathF.Round(CrtW * u), H = MathF.Round(h * u);
        Spot(W, H, 14f * u);
        foreach (var r in hits) _hitRects.Add((_rootX + r.X, _rootY + r.Y, r.W, r.H, r.Arg, r.Header));
        var root = Root("", W, H);
        float gx = 52f * u, gy = 46f * u, gw = 560f * u, gh = (h - 86f) * u;
        root.Children.Add(FoundryCrt.Picture(Id + ".glass", "foundry_glass.png", gx, gy, gw, gh));
        root.Children.AddRange(kids);
        root.Children.Add(FoundryCrt.Picture(Id + ".scan", "foundry_scan.png", gx, gy, gw, gh, UiImageCrop.Pixels(0, 0, 4, MathF.Min(2048f, h - 86f))));
        FoundryCrt.Frame(root.Children, Id, W, H, dot);
        return root;
    }

    /// <summary>The BUILD tab's picture and lines: what is being placed, else what was picked last.</summary>
    (string Name, string A, string B, string Note, string Pic) Shown()
    {
        if (frame.LayingTrack) return ("Railway track", "Click to click, track", "over any ground.", "Close it to a loop.", "track");
        if ((frame.Placing ?? _picked) is not { } k) return ("Foundry", "Pick something, then", "click the ground.", "Hold to turn it.", "field");
        var (a, b, note, pic) = About(k);
        return (Title(k), a, b, note, pic);
    }

    string Doing() => frame.Placing is { } k ? _ctx.Tr("place {1}", _ctx.Tr(Title(k)).ToLowerInvariant()) : frame.LayingTrack ? _ctx.Tr("lay track")
        : frame.AimingWarhead >= 0 ? _ctx.Tr("choose the target") : frame.AimingDrone ? _ctx.Tr("choose where it circles") : "";

    UiNode Plain(UiFrameContext c, string act)
    {
        const UiPointerEvents drag = UiPointerEvents.Drag | UiPointerEvents.Release;
        if (_collapsed)
        {
            Spot(PillW, HdrH, 136f);
            _hitRects.Add((_rootX, _rootY, PillW, HdrH, "toggle", true));
            return new UiNode(Id, UiNodeKind.Button)
            {
                Style = _recording ? _sHeaderRec : _sHeader, Text = _recording ? $"● REC ({_cues.Count}) ▸" : "FOUNDRY  ▸", Tooltip = PillTip, Action = act, Argument = "toggle",
                Pointer = drag, ShowWithHudHidden = true, Placement = new UiPlacement(PillW, HdrH, _rootX, _rootY),
            };
        }
        var kids = new List<UiNode>();
        var hits = new List<(float X, float Y, float W, float H, string Arg, bool Header)>();
        float y = Pad, inner = Width - Pad * 2f;
        void Btn(string key, string text, string style, string arg, float x, float w, float h, string tip, bool on = true, UiPointerEvents pointer = default)
        {
            if (on) hits.Add((x, y, w, h, arg, arg == "toggle"));
            kids.Add(new UiNode(Id + "." + key, UiNodeKind.Button)
            {
                Style = style, Text = text, Action = act, Argument = arg, Tooltip = tip, Enabled = on, Pointer = pointer, Placement = new UiPlacement(w, h, x, y),
            });
        }
        void Label(string key, string text, float h) =>
            kids.Add(new UiNode(Id + "." + key, UiNodeKind.Label) { Style = _sInfo, Text = text, Pickable = false, Placement = new UiPlacement(inner, h, Pad, y) });

        Btn("hdr", _recording ? $"● REC ({_cues.Count} CUES)   ▾" : "STOBE'S FOUNDRY   ▾", _recording ? _sHeaderRec : _sHeader, "toggle", Pad, inner, HdrH, BarTip, true, drag);
        y += HdrH + Gap;
        float tabW = (inner - Gap * (s_tabs.Length - 1)) / s_tabs.Length;
        for (int i = 0; i < s_tabs.Length; i++)
            Btn("t_" + s_tabs[i].Name, s_tabs[i].Name, _tab == s_tabs[i].Tab ? _sTabOn : _sTab, s_tabs[i].Arg, Pad + (tabW + Gap) * i, tabW, TabH, s_tabs[i].Tip);
        y += TabH + Gap;
        int n = 0;
        foreach (var line in Page(frame.Last))
        {
            string id = "l" + n++;
            switch (line.Kind)
            {
                case Row.Head: Label(id, line.B.Length == 0 ? _ctx.Tr(line.A) : $"{_ctx.Tr(line.A)}: {_ctx.Tr(line.B)}", 22f); y += 24f; break;
                case Row.Note: Label(id, line.A, LblH); y += LblH + 2f; break;
                case Row.Small: Label(id, line.A, 20f); y += 22f; break;
                case Row.Table:
                {
                    if (line.A.Length > 0) Label(id, line.A, 20f);
                    var cells = line.B.Split('|');
                    for (int i = 0; i < cells.Length; i++)
                        kids.Add(new UiNode(Id + "." + id + "c" + i, UiNodeKind.Label) { Style = _sInfo, Text = _ctx.Tr(cells[i]), Pickable = false, Placement = new UiPlacement(inner * 0.24f, 20f, Pad + inner * (0.28f + 0.24f * i), y) });
                    y += 22f;
                    break;
                }
                case Row.About:
                    var (name, a, b, note, _) = Shown();
                    Label(id, $"{_ctx.Tr(name)}: {_ctx.Tr(a)} {_ctx.Tr(b)} {_ctx.Tr(note)}", LblH);
                    y += LblH + 2f;
                    break;
                default:
                    float w = (inner - Gap * (line.Cols - 1)) / line.Cols;
                    for (int i = 0; i < line.Items!.Length; i++)
                    {
                        var it = line.Items[i];
                        Btn(it.Key, it.Text, it.Look switch { Look.On => _sTabOn, Look.Fire => _sEyeBtn, Look.Danger => _sDanger, _ => _sBtn }, it.Arg, Pad + (w + Gap) * (i % line.Cols), w, TabH, it.Tip, it.On);
                        if (i % line.Cols == line.Cols - 1 || i == line.Items.Length - 1) y += TabH + 6f;
                    }
                    break;
            }
        }
        y += Pad - 6f;
        Spot(Width, y, 60f);
        foreach (var r in hits) _hitRects.Add((_rootX + r.X, _rootY + r.Y, r.W, r.H, r.Arg, r.Header));
        var root = Root(_sPanel, Width, y);
        root.Children.AddRange(kids);
        return root;
    }

    void OnClick(UiActionContext a)
    {
        string arg = a.Argument ?? "";
        if (arg == "toggle")
        {
            if (a.Kind == UiEventKind.Press)
            {
                if (!_hasPos)
                {
                    float activeW = _w;
                    (_posX, _posY) = (_rootX, _rootY);
                    _hasPos = true;
                }
                _dragMoved = false;
                return;
            }
            if (a.Kind == UiEventKind.Drag)
            {
                float activeW = _w;
                _posX = Math.Clamp(_posX + a.Delta.X, 8f, MathF.Max(8f, _lastVpW - activeW - 8f));
                _posY = Math.Clamp(_posY + a.Delta.Y, 8f, MathF.Max(8f, _lastVpH - _h - 8f));
                _hasPos = true;
                if (Vector2.DistanceSquared(a.Position, a.Start) > 25f) _dragMoved = true;
                return;
            }
            if (a.Kind == UiEventKind.Release)
            {
                if (!_dragMoved)
                {
                    _collapsed = !_collapsed;
                    Counters.Add("dock.collapse");
                }
                _dragMoved = false;
                return;
            }
            return;
        }
        if (a.Kind != UiEventKind.Press) return;
        DispatchArg(arg);
    }

    void DispatchArg(string arg)
    {
        if (arg == "tab:build") { _tab = Tab.Build; return; }
        if (arg.StartsWith("place:", StringComparison.Ordinal) && Enum.TryParse<PlaceKind>(arg[6..], out var pk))
        {
            _picked = pk;
            _todo.Enqueue(_ => { if (frame.Placing == pk) frame.CancelAim(); else frame.StartPlace(pk, _ctx.Enqueue, () => _ctx.Tick); });
            return;
        }
        if (arg.StartsWith("launch:", StringComparison.Ordinal) && byte.TryParse(arg[7..], out byte warhead) && warhead <= 2)
        {
            _todo.Enqueue(_ => { if (frame.AimingWarhead == warhead) frame.CancelAim(); else frame.StartMissileAim(warhead, _ctx.Enqueue, () => _ctx.Tick); });
            return;
        }
        if (arg == "drone:go")
        {
            _todo.Enqueue(f =>
            {
                if (frame.AimingDrone) { frame.CancelAim(); return; }
                frame.StartDroneAim(OwnDrone(frame.Last).Id, f.Selected.Count > 0 ? f.Selected[0] : CharacterId.None, _ctx.Enqueue, () => _ctx.Tick);
            });
            return;
        }
        if (arg == "drone:feed") { _todo.Enqueue(_ => { if (OwnDrone(frame.Last).Id is > 0 and var d) DroneFeed.Open(d); }); return; }
        if (arg == "ied:all")
        {
            // two presses: it can include the car they sit in
            if (!Primed(_iedPrimed)) { _iedPrimed = Environment.TickCount64; return; }
            _iedPrimed = 0;
            Log.Line(FoundryApi.DetonateCommandCharges() ? "panel: every IED on command goes" : "panel: no IED on command to set off");
            return;
        }
        if (arg == "tab:kills") { _tab = Tab.Kills; return; }
        if (arg == "kills:reset")
        {
            if (!Primed(_killsPrimed)) { _killsPrimed = Environment.TickCount64; return; }
            _killsPrimed = 0;
            _todo.Enqueue(_ => _ctx.Enqueue(new AirAdmin(["killreset"]) { Tick = _ctx.Tick + 1 }));
            return;
        }
        if (arg == "tab:eye")   { _tab = Tab.Eye; return; }
        if (arg == "tab:stobe") { _tab = Tab.Stobe; return; }
        if (arg == "tab:look")  { _tab = Tab.Look; return; }
        if (arg.StartsWith("look:", StringComparison.Ordinal)) { if (AirSettings.Flip(arg[5..])) Counters.Add("dock.look"); return; }
        if (arg == "tab:cues")  { LoadCues(); _tab = Tab.Cues; return; }
        if (arg == "tab:guns")  { _tab = Tab.Guns; return; }
        if (arg == "gun:window") { frame.Guns?.Toggle(); return; }
        if (arg == "cue:rec")   { _recording = !_recording; Counters.Add(_recording ? "dock.rec_on" : "dock.rec_off"); return; }
        if (arg == "cue:play")  { _recording = false; SaveCues(); frame.TriggerBehemothCue(); return; }
        if (arg == "cue:wait")  { _cues.Add("wait"); SaveCues(); return; }
        if (arg == "cue:undo")  { if (_cues.Count > 0) { _cues.RemoveAt(_cues.Count - 1); SaveCues(); } return; }
        if (arg == "cue:clear") { _cues.Clear(); SaveCues(); return; }

        if (arg == "eye:clear")
        {
            _todo.Enqueue(_ => _ctx.Enqueue(new EyeCommand("clear") { Tick = _ctx.Tick + 1 }));
            return;
        }
        if (arg.StartsWith("eye:", StringComparison.Ordinal) && int.TryParse(arg[4..], out int ek) && ek is >= 0 and <= 4)
        {
            var kind = (EyeKind)ek;
            _todo.Enqueue(f => frame.StartEyeAim(kind, f.Selected.Count > 0 ? f.Selected[0] : CharacterId.None, _ctx.Enqueue, () => _ctx.Tick));
            return;
        }
        if (arg == "gun:rpg")
        {
            _todo.Enqueue(f => frame.StartRpgAim(f.Selected.Count > 0 ? f.Selected[0] : CharacterId.None, _ctx.Enqueue, () => _ctx.Tick));
            return;
        }
        if (arg.StartsWith("gun:smoke:", StringComparison.Ordinal) && byte.TryParse(arg[10..], out byte sc) && sc <= 2)
        {
            _todo.Enqueue(f => frame.StartSmokeAim(sc, f.Selected.Count > 0 ? f.Selected[0] : CharacterId.None, _ctx.Enqueue, () => _ctx.Tick));
            return;
        }
        if (arg == "gun:rail_node")
        {
            _todo.Enqueue(_ => { if (frame.LayingTrack) frame.CancelAim(); else frame.StartRailAim(_ctx.Enqueue, () => _ctx.Tick); });
            return;
        }
        if (arg == "gun:rail_train")
        {
            _todo.Enqueue(_ => _ctx.Enqueue(new RailCommand("spawn_train") { Tick = _ctx.Tick + 1 }));
            return;
        }
        if (arg == "gun:rail_board")
        {
            _todo.Enqueue(f => _ctx.Enqueue(new RailCommand("board", Target: f.Selected.Count > 0 ? f.Selected[0] : CharacterId.None) { Tick = _ctx.Tick + 1 }));
            return;
        }
        if (arg == "gun:rail_clear")
        {
            _todo.Enqueue(_ => _ctx.Enqueue(new RailCommand("clear") { Tick = _ctx.Tick + 1 }));
            return;
        }
        if (arg == "gun:skirmish" || arg == "gun:skirmish_heavy")
        {
            bool heavy = arg == "gun:skirmish_heavy";
            _todo.Enqueue(f => _ctx.Enqueue(new SkirmishCommand("start", new Vector3(f.CameraTarget.X, float.NaN, f.CameraTarget.Z), 0f, heavy) { Tick = _ctx.Tick + 1 }));
            return;
        }
        if (arg == "gun:skirmish_clear")
        {
            _todo.Enqueue(_ => _ctx.Enqueue(new SkirmishCommand("clear") { Tick = _ctx.Tick + 1 }));
            return;
        }
        if (arg == "gun:frac_clear")
        {
            _todo.Enqueue(_ => _ctx.Enqueue(new FractureCommand("clear") { Tick = _ctx.Tick + 1 }));
            return;
        }
        if (arg.StartsWith("gun:spot:", StringComparison.Ordinal) && int.TryParse(arg[9..], out int gid))
        {
            _todo.Enqueue(f => frame.StartAim(gid, _ctx.Enqueue, () => _ctx.Tick));
            return;
        }
        if (arg.StartsWith("bh:", StringComparison.Ordinal))
        {
            string v = arg[3..];
            if (v == "detonate")
            {
                if (!Primed(_detPrimed)) { _detPrimed = Environment.TickCount64; return; }
                _detPrimed = 0;
            }
            _todo.Enqueue(f => RunBehemoth(f, v));
        }
    }

    void RunBehemoth(ModFrame f, string verb)
    {
        var bhs = frame.Last?.Behemoths ?? [];
        var bh = bhs.FirstOrDefault(x => x.HasRider);
        if (bh.Id == 0) bh = bhs.FirstOrDefault(x => x.Team == 0);
        if (bh.Id == 0 && bhs.Length > 0) bh = bhs[0];
        int id = bh.Id;
        var who = f.Selected.Count > 0 ? f.Selected[0] : CharacterId.None;
        var spawnAt = f.CameraTarget + new Vector3(95f, float.NaN, 80f);
        switch (verb)
        {
            case "spawn_iron":  _ctx.Enqueue(new BehemothCommand("spawn", 0, spawnAt, BehemothRig.ScaleIronGiant) { Tick = _ctx.Tick + 1 }); RecordCue($"spawn {spawnAt.X / 10:0} {spawnAt.Z / 10:0} iron"); break;
            case "spawn_titan": _ctx.Enqueue(new BehemothCommand("spawn", 0, spawnAt, BehemothRig.ScaleTitan) { Tick = _ctx.Tick + 1 }); RecordCue($"spawn {spawnAt.X / 10:0} {spawnAt.Z / 10:0} titan"); break;
            case "spawn_canon": _ctx.Enqueue(new BehemothCommand("spawn", 0, spawnAt, BehemothRig.ScaleCanon) { Tick = _ctx.Tick + 1 }); RecordCue($"spawn {spawnAt.X / 10:0} {spawnAt.Z / 10:0} canon"); break;
            case "spawn_vf":
                if (StobeWalker.MakeSpawnCommand(spawnAt, 0f, who, _ctx.Tick + 1, StobeWalker.VehicleId) is { } vfCmd)
                    _ctx.Enqueue(vfCmd);
                break;
            case "spawn_spider":
                if (StobeWalker.MakeSpawnCommand(spawnAt, 0f, who, _ctx.Tick + 1, StobeWalker.SpiderId) is { } spCmd)
                    _ctx.Enqueue(spCmd);
                break;
            case "spawn_strider":
                if (StobeWalker.MakeSpawnCommand(spawnAt, 0f, who, _ctx.Tick + 1, StobeWalker.StriderId) is { } stCmd)
                    _ctx.Enqueue(stCmd);
                break;
            case "duel":
                if (id == 0)
                    _ctx.Enqueue(new BehemothCommand("duel", 0, spawnAt, BehemothRig.ScaleIronGiant) { Tick = _ctx.Tick + 1 });
                else
                    _ctx.Enqueue(new BehemothCommand("spawn_rival", id, spawnAt, bh.Scale) { Tick = _ctx.Tick + 1 });
                break;
            case "assault":
                _ctx.Enqueue(new BehemothCommand("assault", 0, f.CameraTarget, id != 0 ? bh.Scale : BehemothRig.ScaleIronGiant) { Tick = _ctx.Tick + 1 });
                break;
            case "auto":        if (id != 0) _ctx.Enqueue(new BehemothCommand("auto", id) { Tick = _ctx.Tick + 1 }); break;
            case "clear":       _ctx.Enqueue(new BehemothCommand("clear") { Tick = _ctx.Tick + 1 }); RecordCue("clear"); break;
            case "walk":        if (id != 0) frame.StartBehemothAim(id, "walk", _ctx.Enqueue, () => _ctx.Tick); break;
            case "follow":      if (id != 0) { _ctx.Enqueue(new BehemothCommand("follow", id, Target: who) { Tick = _ctx.Tick + 1 }); RecordCue("follow"); } break;
            case "mount":
                if (id == 0) break;
                if (bh.HasRider) { _ctx.Enqueue(new BehemothCommand("dismount", id) { Tick = _ctx.Tick + 1 }); RecordCue("dismount"); }
                else { _ctx.Enqueue(new BehemothCommand("mount", id, Target: who) { Tick = _ctx.Tick + 1 }); RecordCue("mount"); }
                break;
            case "stop":        if (id != 0) { _ctx.Enqueue(new BehemothCommand("stop", id) { Tick = _ctx.Tick + 1 }); RecordCue("stop"); } break;
            case "fly180":      if (id != 0) { _ctx.Enqueue(new BehemothCommand("fly", id, Altitude: 1800f) { Tick = _ctx.Tick + 1 }); RecordCue("fly 180"); } break;
            case "fly350":      if (id != 0) { _ctx.Enqueue(new BehemothCommand("fly", id, Altitude: 3500f) { Tick = _ctx.Tick + 1 }); RecordCue("fly 350"); } break;
            case "boost":       if (id != 0) { _ctx.Enqueue(new BehemothCommand("boost", id) { Tick = _ctx.Tick + 1 }); RecordCue("boost"); } break;
            case "land":        if (id != 0) { _ctx.Enqueue(new BehemothCommand("land", id) { Tick = _ctx.Tick + 1 }); RecordCue("land"); } break;
            case "kneel":       if (id != 0) { string kv = bh.KneelBlend > 0.5f ? "stand" : "kneel"; _ctx.Enqueue(new BehemothCommand(kv, id) { Tick = _ctx.Tick + 1 }); RecordCue(kv); } break;
            case "sit" or "power": if (id != 0) { _ctx.Enqueue(new BehemothCommand(verb, id) { Tick = _ctx.Tick + 1 }); RecordCue(verb); } break;
            case "stomp":       if (id != 0) { _ctx.Enqueue(new BehemothCommand("stomp", id) { Tick = _ctx.Tick + 1 }); RecordCue("stomp"); } break;
            case "flourish":    if (id != 0) { _ctx.Enqueue(new BehemothCommand("flourish", id) { Tick = _ctx.Tick + 1 }); RecordCue("flourish"); } break;
            case "slam":        if (id != 0) { _ctx.Enqueue(new BehemothCommand("slam", id) { Tick = _ctx.Tick + 1 }); RecordCue("slam"); } break;
            case "sweep":       if (id != 0) { _ctx.Enqueue(new BehemothCommand("sweep", id) { Tick = _ctx.Tick + 1 }); RecordCue("sweep"); } break;
            case "fire":        if (id != 0) frame.StartBehemothAim(id, "fire", _ctx.Enqueue, () => _ctx.Tick); break;
            case "strike":      if (id != 0) frame.StartBehemothAim(id, "strike", _ctx.Enqueue, () => _ctx.Tick); break;
            case "palm":        if (id != 0) frame.StartBehemothAim(id, "palm", _ctx.Enqueue, () => _ctx.Tick); break;
            case "wp":          if (id != 0) frame.StartBehemothAim(id, "wp", _ctx.Enqueue, () => _ctx.Tick); break;
            case "laser":       if (id != 0) frame.StartBehemothAim(id, "laser", _ctx.Enqueue, () => _ctx.Tick); break;
            case "field":       if (id != 0) frame.StartBehemothAim(id, "field", _ctx.Enqueue, () => _ctx.Tick); break;
            case "flak":        if (id != 0) frame.StartBehemothAim(id, "flak", _ctx.Enqueue, () => _ctx.Tick); break;
            case "armguns":     if (id != 0) { _ctx.Enqueue(new BehemothCommand("armguns", id) { Tick = _ctx.Tick + 1 }); RecordCue("armguns"); } break;
            case "hat":         AirFrame.ChristmasMode = !AirFrame.ChristmasMode; break;
            case "wow":         if (id != 0) { _ctx.Enqueue(new BehemothCommand("wow", id) { Tick = _ctx.Tick + 1 }); RecordCue("wow"); } break;
            case "detonate":    if (id != 0) { _ctx.Enqueue(new BehemothCommand("detonate", id) { Tick = _ctx.Tick + 1 }); RecordCue("detonate"); } break;
        }
        Counters.Add("dock.stobe." + verb);
    }
}

