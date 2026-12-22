// Stobe's Foundry by PZA: Compact Pinnable Native Meitou HUD Dock (UiSlots.Overlay, UiNode / UiStyle).
// Author: PZA. Licence: GPLv3 or later.
// Replaces the clunky large MyGUI popup for day-to-day play with a sleek, slim (228 px) Native Meitou UI widget
// pinned neatly along the right edge: 1-click collapse/expand pill, 3 compact tabs (THE EYE | STOBE | GUNS),
// direct 1-click Stratagem Beacon throws & live Stobe controls, zero screen-blocking popup!
using System.Collections.Concurrent;
using System.Numerics;
using Meitou.Game.Ui;
using Meitou.Modding;
using Meitou.Simulation;

namespace PZA.AirCombat.Meitou;

public sealed class FoundryDock(AirFrame frame)
{
    public const string Id = "pza.aircombat.dock";
    const float Width = 440f;
    const float Pad = 14f;
    const float Gap = 8f;
    const float BtnH = 38f;
    const float TabH = 34f;
    const float HdrH = 38f;
    const float LblH = 26f;
    const float PillW = 200f;

    enum Tab : byte { Eye = 0, Stobe = 1, Cues = 2, Guns = 3 }

    bool _visible = true;
    bool _collapsed = true;   // starts as a compact pinned pill on the right edge; click or Shift+B expands, drag header/pill to move anywhere!
    bool _hasPos, _dragMoved;
    float _posX, _posY = 136f;
    float _lastVpW = 1920f, _lastVpH = 1080f;
    Tab _tab = Tab.Eye;
    bool _recording;
    readonly List<string> _cues = [];
    string _cuePath = "";
    long _detPrimed;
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

    // F7 HUD-hidden direct click & drag support (Meitou's UiHost.ArrangeHudHidden draws ShowWithHudHidden nodes without routing clicks)
    readonly List<(float X, float Y, float W, float H, string Arg, bool Header)> _hitRects = [];
    float _rootX, _rootY;
    bool _f7Down, _f7Drag, _f7Moved;
    Vector2 _f7Start, _f7Prev;

    public void Drain(ModFrame f)
    {
        if (!f.UiVisible && _visible && !NetLink.Joined && !DroneFeed.Active && !frame.Aiming && _hitRects.Count > 0)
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
                            float activeW = _collapsed ? PillW : Width;
                            _posX = MathF.Max(12f, _lastVpW - activeW - (_collapsed ? 18f : 16f));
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
                float activeW = _collapsed ? PillW : Width;
                _posX = Math.Clamp(_posX + delta.X, 8f, MathF.Max(8f, _lastVpW - activeW - 8f));
                _posY = Math.Clamp(_posY + delta.Y, 8f, MathF.Max(8f, _lastVpH - HdrH - 12f));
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

    UiNode Build(UiFrameContext c, string act)
    {
        _hitRects.Clear();
        if (!_visible || NetLink.Joined || DroneFeed.Active || frame.Aiming)
            return new UiNode(Id) { Pickable = false };

        _lastVpW = MathF.Max(400f, c.Viewport.Width);
        _lastVpH = MathF.Max(300f, c.Viewport.Height);
        float activeW = _collapsed ? PillW : Width;
        if (!_hasPos)
        {
            _posX = MathF.Max(12f, _lastVpW - Width - 16f);
            _posY = 136f;
        }
        float x = _hasPos
            ? Math.Clamp(_posX, 8f, MathF.Max(8f, _lastVpW - activeW - 8f))
            : (_collapsed ? Math.Max(12f, _lastVpW - PillW - 18f) : Math.Max(12f, _lastVpW - Width - 16f));
        float y = Math.Clamp(_posY, 8f, MathF.Max(8f, _lastVpH - HdrH - 12f));
        _rootX = x;
        _rootY = y;

        // Collapsed state: clean movable pill (drag to move, click or Shift+B to expand; stays visible & clickable on F7!)
        if (_collapsed)
        {
            _hitRects.Add((x, y, PillW, HdrH, "toggle", true));
            var pill = new UiNode(Id, UiNodeKind.Button)
            {
                Style = _recording ? _sHeaderRec : _sHeader,
                Text = _recording ? $"● REC ({_cues.Count}) ▸" : "FOUNDRY  ▸",
                Tooltip = "Click to expand (Shift+B) • Drag to move",
                Action = act,
                Argument = "toggle",
                Pointer = UiPointerEvents.Drag | UiPointerEvents.Release,
                ShowWithHudHidden = true,
                Placement = new UiPlacement(PillW, HdrH, x, y),
            };
            return pill;
        }

        // Expanded pinned Native Meitou UI card (drag header bar to move anywhere; stays visible on F7!)
        var view = frame.Last;
        var root = new UiNode(Id, UiNodeKind.Panel)
        {
            Style = _sPanel,
            Pickable = true,
            ShowWithHudHidden = true,
            Placement = new UiPlacement(Width, 380f, x, y),
        };

        float cy = Pad;
        float innerW = Width - Pad * 2f;

        // Header bar (click to collapse back to pill; drag to move anywhere on screen; glows red while REC is active!)
        _hitRects.Add((_rootX + Pad, _rootY + cy, innerW, HdrH, "toggle", true));
        root.Children.Add(new UiNode(Id + ".hdr", UiNodeKind.Button)
        {
            Style = _recording ? _sHeaderRec : _sHeader,
            Text = _recording ? $"● REC ({_cues.Count} CUES)   ▾" : "STOBE'S FOUNDRY   ▾",
            Tooltip = "Click to collapse (Shift+B) • Drag to move",
            Action = act,
            Argument = "toggle",
            Pointer = UiPointerEvents.Drag | UiPointerEvents.Release,
            Placement = new UiPlacement(innerW, HdrH, Pad, cy),
        });
        cy += HdrH + Gap;

        // 4 roomy mode tabs: EYE | STOBE | CUES | GUNS
        float tabW = (innerW - Gap * 3f) / 4f;
        AddBtn(root, "t_eye",   "EYE",   _tab == Tab.Eye   ? _sTabOn : _sTab, act, "tab:eye",   Pad,                    cy, tabW, TabH, "The Eye orbital strikes");
        AddBtn(root, "t_stobe", "STOBE", _tab == Tab.Stobe ? _sTabOn : _sTab, act, "tab:stobe", Pad + tabW + Gap,       cy, tabW, TabH, "Live Behemoth controls");
        AddBtn(root, "t_cues",  "CUES",  _tab == Tab.Cues  ? _sTabOn : _sTab, act, "tab:cues",  Pad + (tabW + Gap) * 2, cy, tabW, TabH, "Program F7 hotkey cue script");
        AddBtn(root, "t_guns",  "GUNS",  _tab == Tab.Guns  ? _sTabOn : _sTab, act, "tab:guns",  Pad + (tabW + Gap) * 3, cy, tabW, TabH, "Artillery & IEDs");
        cy += TabH + Gap + 3f;

        float halfW = (innerW - Gap) * 0.5f;

        if (_tab == Tab.Eye)
        {
            var eye = view?.Eye ?? EyeView.Empty;
            bool useCd = AirSettings.Now.OrbitalCooldowns;
            string status = eye.Beacons.Length > 0 || eye.Strikes.Length > 0
                ? $"Active: {eye.Beacons.Length} beacon, {eye.Strikes.Length} strike"
                : useCd ? "Orbital: Cooldowns ON" : "Orbital: Ready (Click spot)";
            AddLabel(root, "eye_st", status, Pad, cy, innerW, LblH);
            cy += LblH + Gap;

            (string Label, int Kind, string Tip)[] strikes =
            [
                ("Venge Laser",      0, "9 s sweeping solar-gold orbital beam + fires"),
                ("Precision Strike", 1, "Hyper-velocity orbital shell + crater"),
                ("380mm Barrage",    2, "12 staggered heavy shells across 38 m"),
                ("MIRV Hellbomb",    3, "Splitting reentry warhead + mushroom cloud"),
                ("Venge Gas",        4, "3 canisters deploying corrosive ash/gas"),
            ];
            for (int i = 0; i < strikes.Length; i++)
            {
                var (lbl, kind, tip) = strikes[i];
                float cd = kind < eye.Cooldowns.Length ? eye.Cooldowns[kind] : 0f;
                bool ready = !useCd || cd <= 0.05f;
                AddBtn(root, "eye_" + i, ready ? lbl : $"{lbl} ({cd:0}s)", _sEyeBtn, act, "eye:" + kind, Pad, cy, innerW, BtnH, tip, enabled: ready);
                cy += BtnH + Gap;
            }
            AddBtn(root, "eye_clr", "Clear Active Strikes", _sBtn, act, "eye:clear", Pad, cy, innerW, TabH, "Cancel active beacons & orbital strikes");
            cy += TabH + Pad;
        }
        else if (_tab == Tab.Stobe)
        {
            var bhs = view?.Behemoths ?? [];
            var bh = bhs.FirstOrDefault(x => x.HasRider);
            if (bh.Id == 0) bh = bhs.FirstOrDefault(x => x.Team == 0);
            if (bh.Id == 0 && bhs.Length > 0) bh = bhs[0];
            if (bh.Id == 0)
            {
                AddLabel(root, "bh_none", "No Behemoth active — spawn:", Pad, cy, innerW, LblH);
                cy += LblH + Gap;
                AddBtn(root, "sp_iron",  "Spawn Iron Giant",      _sBtn,    act, "bh:spawn_iron",  Pad, cy, innerW, BtnH, "23 m Iron Giant scale"); cy += BtnH + Gap;
                AddBtn(root, "sp_titan", "Spawn Titan",           _sBtn,    act, "bh:spawn_titan", Pad, cy, innerW, BtnH, "50 m Titan scale");      cy += BtnH + Gap;
                AddBtn(root, "sp_canon", "Spawn Canon",           _sBtn,    act, "bh:spawn_canon", Pad, cy, innerW, BtnH, "106 m Canon scale");     cy += BtnH + Gap;
                AddBtn(root, "sp_duel",  "Spawn Kaiju Duel (2x)", _sDanger, act, "bh:duel",        Pad, cy, innerW, BtnH, "Spawn Stobe vs Crimson Rival Behemoth with autonomous duel AI!"); cy += BtnH + Gap;
                AddBtn(root, "sp_siege", "2x Stobe City Siege",   _sEyeBtn, act, "bh:assault",     Pad, cy, innerW, BtnH, "Deploy Alpha & Bravo Stobes outside the nearest Holy Nation city to level it autonomously!"); cy += BtnH + Gap;
                if (StobeWalker.Available)
                {
                    AddBtn(root, "sp_vf", "Spawn Stobe (VF 6-Slot)", _sTabOn, act, "bh:spawn_vf", Pad, cy, innerW, BtnH, "Spawn Stobe as a native 6-slot VehicleFramework Walker (Arms + Shoulders + Core + Armor)");
                    cy += BtnH + Gap;
                    AddBtn(root, "sp_spd", "Spider-Stobe", _sTabOn, act, "bh:spawn_spider", Pad, cy, halfW, TabH, "Spawn 4-legged IK Spider-Stobe Siege Walker (pza-spider-stobe)");
                    AddBtn(root, "sp_str", "Scrap Strider", _sTabOn, act, "bh:spawn_strider", Pad + halfW + Gap, cy, halfW, TabH, "Spawn compact light Scrap Strider Exo-Walker (pza-scout-strider)");
                    cy += TabH + Pad;
                }
                else if (StobeWalker.Missing is { } why)
                {
                    AddLabel(root, "sp_vfno", why, Pad, cy, innerW, LblH);
                    cy += LblH + Pad;
                }
                else
                {
                    cy += Pad - Gap;
                }
            }
            else
            {
                var rival = bhs.FirstOrDefault(x => x.Team != 0);
                string st = rival.Id != 0 && bh.Team == 0
                    ? $"DUEL: #{bh.Id} ({bh.Hp:0}) vs #{rival.Id} ({rival.Hp:0})"
                    : $"#{bh.Id} HP {bh.Hp:0} | {(bh.Altitude > 5f ? $"Air {bh.Altitude / 10:0}m" : bh.KneelBlend > 0.5f ? "Kneel" : "Ground")}{(bh.HasRider ? " | WASD" : "")}{(bh.Autonomous ? " | AUTO" : "")}";
                AddLabel(root, "bh_st", st, Pad, cy, innerW, LblH);
                cy += LblH + Gap;

                void Row(string id1, string l1, string a1, string s1, string id2, string l2, string a2, string s2)
                {
                    AddBtn(root, id1, l1, s1, act, a1, Pad, cy, halfW, BtnH, l1);
                    AddBtn(root, id2, l2, s2, act, a2, Pad + halfW + Gap, cy, halfW, BtnH, l2);
                    cy += BtnH + Gap;
                }

                Row("b_auto",  bh.Autonomous ? "Auto AI: ON" : "Auto AI: OFF", "bh:auto", bh.Autonomous ? _sTabOn : _sBtn,
                    "b_duel",  rival.Id != 0 ? "+ Spawn Rival" : "Kaiju Duel!", "bh:duel", _sDanger);
                AddBtn(root, "b_siege", "2x Stobe City Siege (HN)", _sEyeBtn, act, "bh:assault", Pad, cy, innerW, TabH, "Task Alpha & Bravo Stobes to march on and level the nearest Holy Nation city!");
                cy += TabH + Gap;

                Row("b_walk",  "Walk",        "bh:walk",   _sBtn, "b_fol",  "Follow",                              "bh:follow", _sBtn);
                Row("b_mnt",   bh.HasRider ? "Dismount" : "Mount", "bh:mount", _sBtn, "b_stp", "Stop",             "bh:stop",   _sBtn);
                Row("b_fly1",  "Fly 180m",    "bh:fly180", _sBtn, "b_fly2", "Sky 350m",                            "bh:fly350", _sBtn);
                Row("b_bst",   bh.Boost ? "TURBO: ON" : "Turbo Boost", "bh:boost", bh.Boost ? _sTabOn : _sBtn, "b_land", "Land", "bh:land", _sBtn);
                Row("b_knl",   bh.KneelBlend > 0.5f ? "Stand" : "Kneel", "bh:kneel", _sBtn, "b_wow", "Roar",       "bh:wow",    _sBtn);
                Row("b_stmp",  "Stomp",       "bh:stomp",  _sEyeBtn, "b_swp", "Sweep",                             "bh:sweep",  _sEyeBtn);
                Row("b_rkt",   "Rockets",     "bh:fire",   _sEyeBtn, "b_mrv", "MIRV",                              "bh:strike", _sEyeBtn);
                AddBtn(root, "b_fld", "Field Gun (L)", _sEyeBtn, act, "bh:field", Pad, cy, halfW, BtnH, "Fire left-arm kitbashed Field Gun artillery shell", enabled: bh.ArmGuns);
                AddBtn(root, "b_flk", "Flak Burst (R)", _sEyeBtn, act, "bh:flak", Pad + halfW + Gap, cy, halfW, BtnH, "Fire right-arm kitbashed 5-round AA Flak burst", enabled: bh.ArmGuns);
                cy += BtnH + Gap;
                bool primed = _detPrimed > 0 && Environment.TickCount64 - _detPrimed < 3000;
                Row("b_las",   "Laser",       "bh:laser",  _sEyeBtn, "b_det", primed ? "CONFIRM!" : "Detonate",    "bh:detonate", _sDanger);
                AddBtn(root, "b_arm", bh.ArmGuns ? "Arm Guns: ON" : "Arm Guns: OFF", bh.ArmGuns ? _sTabOn : _sBtn, act, "bh:armguns", Pad, cy, innerW, TabH, "Attach/detach modular forearm Field Gun & Flak Gun");
                cy += TabH + Gap;
                if (StobeWalker.Available)
                {
                    AddBtn(root, "b_vf", "Spawn VF MechFight", _sTabOn, act, "bh:spawn_vf", Pad, cy, halfW, TabH, "Spawn Stobe as a native VehicleFramework Walker (MechFight AI)");
                    AddBtn(root, "b_clr", "Despawn All", _sBtn, act, "bh:clear", Pad + halfW + Gap, cy, halfW, TabH, "Remove all Foundry Behemoths");
                }
                else
                {
                    AddBtn(root, "b_clr", "Despawn All", _sBtn, act, "bh:clear", Pad, cy, halfW * 2 + Gap, TabH, "Remove all Behemoths");
                }
                cy += TabH + Pad;
            }
        }
        else if (_tab == Tab.Cues)
        {
            // Native UI Cue Script Programmer: toggle REC, perform actions in EYE/STOBE, then hit F7 + Shift+= to play!
            AddLabel(root, "c_hdr", _recording ? "RECORDING: do actions in EYE/STOBE" : $"Cue Script: {_cues.Count} step(s) (F7 + Shift+=)", Pad, cy, innerW, LblH);
            cy += LblH + Gap;
            AddBtn(root, "c_rec", _recording ? "■ STOP REC" : "● REC ACTIONS", _recording ? _sDanger : _sEyeBtn, act, "cue:rec", Pad, cy, halfW, BtnH, "Record every Stobe & Eye action you take into behemoth_cue.txt");
            AddBtn(root, "c_play", "Play (Shift+=)", _sTabOn, act, "cue:play", Pad + halfW + Gap, cy, halfW, BtnH, "Run/advance script now (works with F7 HUD hidden!)");
            cy += BtnH + Gap;
            float triW = (innerW - Gap * 2f) / 3f;
            AddBtn(root, "c_wait", "+ Wait", _sBtn, act, "cue:wait",  Pad,                    cy, triW, TabH, "Pause until next Shift+= press");
            AddBtn(root, "c_undo", "Undo",   _sBtn, act, "cue:undo",  Pad + triW + Gap,       cy, triW, TabH, "Remove last cue step", enabled: _cues.Count > 0);
            AddBtn(root, "c_clr",  "Clear",  _sBtn, act, "cue:clear", Pad + (triW + Gap) * 2, cy, triW, TabH, "Clear all steps", enabled: _cues.Count > 0);
            cy += TabH + Gap + 3f;

            int showMax = 7;
            int start = Math.Max(0, _cues.Count - showMax);
            if (_cues.Count == 0)
            {
                AddLabel(root, "c_empty", "Empty. Click REC, do moves, press F7.", Pad, cy, innerW, LblH);
                cy += LblH + Pad;
            }
            else
            {
                for (int i = start; i < _cues.Count; i++)
                {
                    string line = $"{i + 1}. {_cues[i]}";
                    if (line.Length > 44) line = line[..43] + "…";
                    AddLabel(root, "c_l" + i, line, Pad, cy, innerW, 20f);
                    cy += 20f + 3f;
                }
                cy += Pad - 3f;
            }
        }
        else
        {
            var guns = view?.Mounts ?? [];
            AddLabel(root, "g_st", guns.Length == 0 ? "No guns placed (right-click ground)" : $"{guns.Length} gun(s) deployed", Pad, cy, innerW, LblH);
            cy += LblH + Gap;
            for (int i = 0; i < guns.Length && i < 4; i++)
            {
                var g = guns[i];
                AddBtn(root, "gs_" + i, $"{Mounts.Name(g.Kind)} #{g.Id}: Spot", _sBtn, act, "gun:spot:" + g.Id, Pad, cy, innerW, BtnH, "Click ground to shell", enabled: g.Kind != GunKind.Flak && g.Hauler.IsNone);
                cy += BtnH + Gap;
            }
            AddBtn(root, "g_rpg", "Fire Scrap RPG (Anti-Armor)", _sEyeBtn, act, "gun:rpg", Pad, cy, innerW, BtnH, "Shoulder-fired anti-vehicle rocket with backblast (click target)");
            cy += BtnH + Gap;
            float triW = (innerW - Gap * 2f) / 3f;
            AddBtn(root, "g_sm0", "Smoke (W)", _sBtn, act, "gun:smoke:0", Pad,                  cy, triW, TabH, "Throw White tactical concealment smoke grenade");
            AddBtn(root, "g_sm1", "Red Flare", _sDanger, act, "gun:smoke:1", Pad + triW + Gap,     cy, triW, TabH, "Throw Red signal smoke grenade (mark ambush / strike zone)");
            AddBtn(root, "g_sm2", "Green LZ",  _sTabOn,  act, "gun:smoke:2", Pad + (triW + Gap) * 2, cy, triW, TabH, "Throw Green signal smoke grenade (mark LZ / rally)");
            cy += TabH + Gap;
            int mineCnt = view?.Charges.Count(c => c.Mine) ?? 0;
            AddBtn(root, "g_mine", mineCnt > 0 ? $"Plant Mine ({mineCnt})" : "Plant Mine", _sBtn, act, "gun:mine", Pad, cy, halfW, TabH, "Plant a visible pressure landmine at camera target");
            AddBtn(root, "g_mfld", "Lay Minefield (3x)", _sDanger, act, "gun:minefield", Pad + halfW + Gap, cy, halfW, TabH, "Lay a 3-row staggered pressure minefield across camera target!");
            cy += TabH + Gap;
            bool hasRail = (view?.RailSegs.Length ?? 0) > 0;
            bool hasTrain = (view?.RailCars.Length ?? 0) > 0;
            AddBtn(root, "g_rloop", "Train Loop", _sTabOn, act, "gun:rail_loop", Pad, cy, triW, TabH, "Lay a terrain-hugging oval railway loop + spawn a 3-car Armored Train!");
            AddBtn(root, "g_rtun", "Tunnel Loop", _sEyeBtn, act, "gun:rail_tunnel", Pad + triW + Gap, cy, triW, TabH, "Lay a railway loop with an enclosed mountain tunnel, concrete portals, and hanging lamps!");
            AddBtn(root, "g_rnode", "Lay Node", _sBtn, act, "gun:rail_node", Pad + (triW + Gap) * 2, cy, triW, TabH, "Click ground to lay custom railway track waypoints");
            cy += TabH + Gap;
            if (hasRail || hasTrain)
            {
                AddBtn(root, "g_rbrd", hasTrain ? "Board / Exit Train" : "Spawn Train", _sBtn, act, hasTrain ? "gun:rail_board" : "gun:rail_train", Pad, cy, halfW, TabH, "Board selected character onto Armored Train flatbed (or spawn train on custom track)");
                AddBtn(root, "g_rclr", "Clear Rail", _sDanger, act, "gun:rail_clear", Pad + halfW + Gap, cy, halfW, TabH, "Remove all railway tracks & trains");
                cy += TabH + Gap;
            }
            AddBtn(root, "g_skm", "UC vs HN Skirmish", _sEyeBtn, act, "gun:skirmish", Pad, cy, halfW, TabH, "Spawn opposing UC & Holy Nation mechanized columns (armed technicals, walkers, artillery) right at camera!");
            AddBtn(root, "g_skh", "Heavy (+Behemoths)", _sDanger, act, "gun:skirmish_heavy", Pad + halfW + Gap, cy, halfW, TabH, "Full combined-arms battle: UC vs HN vehicles, walkers, artillery AND rival Kaiju Behemoths!");
            cy += TabH + Gap;
            AddBtn(root, "g_skc", "Clear Skirmish", _sBtn, act, "gun:skirmish_clear", Pad, cy, innerW, TabH, "Despawn active skirmish platoons & vehicles");
            cy += TabH + Gap;
            AddBtn(root, "g_frac", "Destructible Bastion", _sTabOn, act, "gun:frac_spawn", Pad, cy, halfW, TabH, "Spawn a 16-chunk 3D Voronoi concrete bastion wall with structural collapse!");
            AddBtn(root, "g_treb", "Place Trebuchet", _sBtn, act, "gun:trebuchet", Pad + halfW + Gap, cy, halfW, TabH, "Place an animated 3-part Counterweight Trebuchet at camera target!");
            cy += TabH + Gap;
            AddBtn(root, "g_fclr", "Clear Bastions", _sBtn, act, "gun:frac_clear", Pad, cy, innerW, TabH, "Remove all spawned destructible bastions");
            cy += TabH + Gap;
            AddBtn(root, "g_win", "Open Full Guns / IED Window", _sBtn, act, "gun:window", Pad, cy, innerW, BtnH, "Opens the classic Guns & IED Vest window");
            cy += BtnH + Pad;
        }

        // Exact tight height so the card hugs its contents with zero wasted space!
        return new UiNode(Id, UiNodeKind.Panel)
        {
            Style = _sPanel,
            Pickable = true,
            ShowWithHudHidden = true,
            Placement = new UiPlacement(Width, cy, x, y),
            Children = { },
        }.WithChildren(root.Children);
    }

    void AddBtn(UiNode parent, string key, string text, string style, string act, string arg, float x, float y, float w, float h, string tip, bool enabled = true)
    {
        if (enabled) _hitRects.Add((_rootX + x, _rootY + y, w, h, arg, false));
        parent.Children.Add(new UiNode(Id + "." + key, UiNodeKind.Button)
        {
            Style = style, Text = text, Action = act, Argument = arg, Tooltip = tip, Enabled = enabled,
            Placement = new UiPlacement(w, h, x, y),
        });
    }

    void AddLabel(UiNode parent, string key, string text, float x, float y, float w, float h)
    {
        parent.Children.Add(new UiNode(Id + "." + key, UiNodeKind.Label)
        {
            Style = _sInfo, Text = text, Pickable = false,
            Placement = new UiPlacement(w, h, x, y),
        });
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
                    float activeW = _collapsed ? PillW : Width;
                    _posX = MathF.Max(12f, _lastVpW - activeW - (_collapsed ? 18f : 16f));
                    _hasPos = true;
                }
                _dragMoved = false;
                return;
            }
            if (a.Kind == UiEventKind.Drag)
            {
                float activeW = _collapsed ? PillW : Width;
                _posX = Math.Clamp(_posX + a.Delta.X, 8f, MathF.Max(8f, _lastVpW - activeW - 8f));
                _posY = Math.Clamp(_posY + a.Delta.Y, 8f, MathF.Max(8f, _lastVpH - HdrH - 12f));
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
        if (arg == "tab:eye")   { _tab = Tab.Eye; return; }
        if (arg == "tab:stobe") { _tab = Tab.Stobe; return; }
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
        if (arg == "gun:mine" || arg == "gun:minefield")
        {
            bool field = arg == "gun:minefield";
            _todo.Enqueue(f =>
            {
                var who = f.Selected.Count > 0 ? f.Selected[0] : CharacterId.None;
                var t = f.CameraTarget;
                if (field)
                    _ctx.Enqueue(new ChargeCommand("minefield", 0, new Vector3(t.X - 110f, float.NaN, t.Z), Trigger.Pressure, 0, who, Mine: true)
                    { To = new Vector3(t.X + 110f, float.NaN, t.Z), Rows = 3, Spacing = 45f, Tick = _ctx.Tick + 1 });
                else
                    _ctx.Enqueue(new ChargeCommand("plant", 0, new Vector3(t.X, float.NaN, t.Z), Trigger.Pressure, 0, who, Mine: true)
                    { Tick = _ctx.Tick + 1 });
            });
            return;
        }
        if (arg == "gun:rail_loop")
        {
            _todo.Enqueue(f => _ctx.Enqueue(new RailCommand("demo_loop", new Vector3(f.CameraTarget.X, float.NaN, f.CameraTarget.Z)) { Tick = _ctx.Tick + 1 }));
            return;
        }
        if (arg == "gun:rail_tunnel")
        {
            _todo.Enqueue(f => _ctx.Enqueue(new RailCommand("tunnel_loop", new Vector3(f.CameraTarget.X, float.NaN, f.CameraTarget.Z)) { Tick = _ctx.Tick + 1 }));
            return;
        }
        if (arg == "gun:rail_node")
        {
            _todo.Enqueue(f => frame.StartRailAim(_ctx.Enqueue, () => _ctx.Tick));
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
        if (arg == "gun:trebuchet")
        {
            _todo.Enqueue(f => _ctx.Enqueue(new MountCommand("place", 0, new Vector3(f.CameraTarget.X, float.NaN, f.CameraTarget.Z), 0f) { Kind = GunKind.Trebuchet, Tick = _ctx.Tick + 1 }));
            return;
        }
        if (arg == "gun:frac_spawn")
        {
            _todo.Enqueue(f => _ctx.Enqueue(new FractureCommand("spawn", new Vector3(f.CameraTarget.X, float.NaN, f.CameraTarget.Z)) { Tick = _ctx.Tick + 1 }));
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
                if (_detPrimed == 0 || Environment.TickCount64 - _detPrimed > 3000) { _detPrimed = Environment.TickCount64; return; }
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
            case "stomp":       if (id != 0) { _ctx.Enqueue(new BehemothCommand("stomp", id) { Tick = _ctx.Tick + 1 }); RecordCue("stomp"); } break;
            case "sweep":       if (id != 0) { _ctx.Enqueue(new BehemothCommand("sweep", id) { Tick = _ctx.Tick + 1 }); RecordCue("sweep"); } break;
            case "fire":        if (id != 0) frame.StartBehemothAim(id, "fire", _ctx.Enqueue, () => _ctx.Tick); break;
            case "strike":      if (id != 0) frame.StartBehemothAim(id, "strike", _ctx.Enqueue, () => _ctx.Tick); break;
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

static class UiNodeExt
{
    public static UiNode WithChildren(this UiNode node, List<UiNode> kids)
    {
        foreach (var k in kids) node.Children.Add(k);
        return node;
    }
}
