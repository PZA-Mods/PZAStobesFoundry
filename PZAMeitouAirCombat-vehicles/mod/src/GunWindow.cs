// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// 0.6.0 (the user, 2026-12-07: "so I don't have to keep using the darn console"): the guns window on PZA's Meitou UI (a real Kenshi window).
// One block per gun you placed (up to six): its name, crew, reload, range and what it shoots at, and four direct buttons: Man (the selected
// character), Leave, Choose spot (artillery) and Take down. Hotkey Shift+B (never Ctrl / Alt, never a Direct Control key), and a row on the F10 menu.
// A pick never closes the window. The window only reads the last snapshot and queues work for the next frame (it never touches the world).
using System.Collections.Concurrent;
using System.Numerics;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;
using Meitou.Simulation;
using PZA.MeitouUi;
using L = PZA.MeitouUi.PzaLayout;

namespace PZA.AirCombat.Meitou;

public sealed class GunWindow(AirFrame frame)
{
    public const string Id = "pza.aircombat.guns";
    public const int Rows = 6;
    public PzaWindow Window { get; private set; } = null!;
    ModContext _ctx = null!;
    readonly ConcurrentQueue<Action<ModFrame>> _todo = new();

    public static string LayoutXml()
    {
        var kids = new List<string>();
        for (int i = 0; i < Rows; i++)
        {
            double y = 0.02 + i * 0.155;
            kids.Add(L.Text("lbG" + i, 0.03, y, 0.94, 0.06));
            string[] b = ["Man", "Spot", "Haul", "Leave", "Down"];
            for (int k = 0; k < b.Length; k++) kids.Add(L.Button(b[k] + "_" + i, 0.03 + k * 0.19, y + 0.065, 0.18, 0.075));
        }
        var eyeKids = new List<string>
        {
            L.Text("lbEye", 0.03, 0.02, 0.94, 0.18),
            L.Button("Eye_0", 0.03, 0.22, 0.45, 0.11),
            L.Button("Eye_1", 0.52, 0.22, 0.45, 0.11),
            L.Button("Eye_2", 0.03, 0.36, 0.45, 0.11),
            L.Button("Eye_3", 0.52, 0.36, 0.45, 0.11),
            L.Button("Eye_4", 0.03, 0.50, 0.45, 0.11),
            L.Button("EyeClear_0", 0.52, 0.50, 0.45, 0.11),
            L.Text("lbEyeHint", 0.03, 0.65, 0.94, 0.30),
        };
        var stobeKids = new List<string>
        {
            L.Text("lbStobe", 0.03, 0.02, 0.94, 0.14),
            // Row 1: Spawn / Clear
            L.Button("BhSpawnIron_0",  0.03, 0.18, 0.22, 0.10),
            L.Button("BhSpawnTitan_0", 0.27, 0.18, 0.22, 0.10),
            L.Button("BhSpawnCanon_0", 0.51, 0.18, 0.22, 0.10),
            L.Button("BhClear_0",      0.75, 0.18, 0.22, 0.10),
            // Row 2: Move & Pilot
            L.Button("BhWalk_0",       0.03, 0.31, 0.22, 0.10),
            L.Button("BhFollow_0",     0.27, 0.31, 0.22, 0.10),
            L.Button("BhMount_0",      0.51, 0.31, 0.22, 0.10),
            L.Button("BhStop_0",       0.75, 0.31, 0.22, 0.10),
            // Row 3: Flight & Stance
            L.Button("BhFlyLow_0",     0.03, 0.44, 0.22, 0.10),
            L.Button("BhFlyHigh_0",    0.27, 0.44, 0.22, 0.10),
            L.Button("BhLand_0",       0.51, 0.44, 0.22, 0.10),
            L.Button("BhKneel_0",      0.75, 0.44, 0.22, 0.10),
            // Row 4: Combat Moves
            L.Button("BhStomp_0",      0.03, 0.57, 0.22, 0.10),
            L.Button("BhSweep_0",      0.27, 0.57, 0.22, 0.10),
            L.Button("BhRockets_0",    0.51, 0.57, 0.22, 0.10),
            L.Button("BhMirv_0",       0.75, 0.57, 0.22, 0.10),
            // Row 5: Specials
            L.Button("BhLaser_0",      0.03, 0.70, 0.30, 0.10),
            L.Button("BhWow_0",        0.35, 0.70, 0.30, 0.10),
            L.Button("BhDetonate_0",   0.67, 0.70, 0.30, 0.10),
            L.Text("lbStobeHint",      0.03, 0.83, 0.94, 0.15),
        };
        return L.Doc(L.Window("Root", "STOBE'S FOUNDRY", 0.24, 0.15, 0.52, 0.70,
            L.Tabs("Tabs", 0.03, 0.02, 0.94, 0.95,
                ("TabGuns", [.. kids]),
                ("TabEye", [.. eyeKids]),
                ("TabStobe", [.. stobeKids]),
                ("TabVest", [L.Text("lbVest", 0.03, 0.03, 0.94, 0.40), L.Button("Boom_0", 0.03, 0.48, 0.45, 0.09), L.Text("lbVestHint", 0.03, 0.60, 0.94, 0.30)]),
                L.HelpList("TabHelp", "lstHelp"))));
    }

    public void Setup(ModContext context)
    {
        _ctx = context;
        Window = new PzaWindow(Id, LayoutXml) { Bind = Bind, Event = OnEvent };
        PzaUi.Add(Window);
    }

    public void Drain(ModFrame f)
    {
        while (_todo.TryDequeue(out var a)) a(f);
    }

    public void Toggle()
    {
        // 0.17.12: a joined game (multiplayer) has no guns to show: the note instead of the window
        if (NetLink.Joined) { Log.Line(NetLink.Note); Counters.Add("window.joined"); return; }
        Window.Toggle();
        Counters.Add("window.toggle");
    }

    void Bind(UiBindings b)
    {
        var view = frame.Last;
        var guns = view?.Mounts ?? [];
        var names = new List<string> { "CloseButton" };
        b.Text["Root"] = T("STOBE'S FOUNDRY");
        b.Text["TabGuns"] = T("GUNS");
        b.Text["TabEye"] = T("THE EYE");
        b.Text["TabStobe"] = T("STOBE");
        for (int i = 0; i < Rows; i++)
        {
            bool has = i < guns.Length;
            b.Text["lbG" + i] = has ? Describe(guns[i]) : (i == 0 && guns.Length == 0 ? T("No guns yet: open the Foundry panel (Shift + B), pick one on BUILD and click the ground.") : "");
            b.Text["Man_" + i] = has ? T("Man (job)") : "";
            b.Text["Haul_" + i] = has ? T(guns[i].Hauler.IsNone ? "Pick up" : "Set down") : "";
            b.Text["Spot_" + i] = has && guns[i].Kind != GunKind.Flak ? T("Choose spot") : "";
            b.Text["Leave_" + i] = has ? T("Leave") : "";
            b.Text["Down_" + i] = has ? T("Take down") : "";
            if (!has) continue;
            names.Add("Man_" + i);
            names.Add("Leave_" + i);
            names.Add("Haul_" + i);
            names.Add("Down_" + i);
            if (guns[i].Kind != GunKind.Flak && guns[i].Hauler.IsNone) names.Add("Spot_" + i);
            PzaWindow.Tooltip(b, "Man_" + i, T("The first selected character gets the job: they come back to the gun until you press Leave."));
            PzaWindow.Tooltip(b, "Spot_" + i, T("Click the ground to shell it. An empty gun is manned first."));
        }
        // "The Eye" Orbital Strikes tab
        var eye = view?.Eye ?? EyeView.Empty;
        bool useCd = AirSettings.Now.OrbitalCooldowns;
        b.Text["lbEye"] = eye.Beacons.Length > 0 || eye.Strikes.Length > 0
            ? $"THE EYE ONLINE — {eye.Beacons.Length} beacon(s) locked, {eye.Strikes.Length} active strike(s)."
            : $"THE EYE STANDING BY IN ORBIT ({(useCd ? "Tactical Cooldowns" : "Sandbox Mode — Ready")}). Pick a payload and click the ground to throw a Stratagem Beacon.";
        string[] eyeLabels = ["Venge Laser", "Precision Strike", "380mm Barrage", "MIRV Hellbomb", "Venge Gas"];
        for (int k = 0; k < 5; k++)
        {
            float cd = k < eye.Cooldowns.Length ? eye.Cooldowns[k] : 0f;
            bool ready = !useCd || cd <= 0.05f;
            b.Text["Eye_" + k] = ready ? eyeLabels[k] : $"{eyeLabels[k]} ({cd:0}s)";
            if (ready) names.Add("Eye_" + k);
        }
        b.Text["EyeClear_0"] = "Clear Active Strikes";
        names.Add("EyeClear_0");
        b.Text["lbEyeHint"] = "Within 75 m of your selected character: they THROW a glowing Stratagem Beacon that projects a sky-beam lock-on column. Farther than 75 m (or no character selected): direct orbital lock-on.";

        // Live Stobe / Behemoth Control tab (no cue script required!)
        var bhs = view?.Behemoths ?? [];
        var bh = bhs.FirstOrDefault(x => x.HasRider);
        if (bh.Id == 0 && bhs.Length > 0) bh = bhs[0];
        bool hasBh = bh.Id != 0;
        string bhAct = bh.ActionKind switch { 1 => "Stomp", 2 => "Sweep", 3 => "Palm Rockets", 4 => "MIRV Strike", 5 => "Laser Sweep", _ => "Idle" };
        b.Text["lbStobe"] = hasBh
            ? $"Behemoth #{bh.Id} | HP {bh.Hp:0}/{bh.MaxHp:0} | {(bh.Altitude > 5f ? $"Flying {bh.Altitude / 10:0}m" : bh.KneelBlend > 0.5f ? "Kneeling" : "Grounded")} | {(bh.HasRider ? "PILOTED (WASD)" : "Autonomous")} | {bhAct}"
            : "No Behemoth active. Spawn Iron Giant, Titan, or Canon right beside your selected character or camera.";
        b.Text["BhSpawnIron_0"]  = "Spawn Iron";
        b.Text["BhSpawnTitan_0"] = "Spawn Titan";
        b.Text["BhSpawnCanon_0"] = "Spawn Canon";
        b.Text["BhClear_0"]      = "Despawn All";
        b.Text["BhWalk_0"]       = "Walk to Spot";
        b.Text["BhFollow_0"]     = "Follow Selected";
        b.Text["BhMount_0"]      = hasBh && bh.HasRider ? "Dismount" : "Mount Pilot";
        b.Text["BhStop_0"]       = "Stop";
        b.Text["BhFlyLow_0"]     = "Fly (180m)";
        b.Text["BhFlyHigh_0"]    = "High Sky (350m)";
        b.Text["BhLand_0"]       = "Land";
        b.Text["BhKneel_0"]      = hasBh && bh.KneelBlend > 0.5f ? "Stand Up" : "Kneel";
        b.Text["BhStomp_0"]      = "Stomp";
        b.Text["BhSweep_0"]      = "Arm Sweep";
        b.Text["BhRockets_0"]    = "Palm Rockets";
        b.Text["BhMirv_0"]       = "MIRV Strike";
        b.Text["BhLaser_0"]      = "Nuclear Laser Sweep";
        b.Text["BhWow_0"]        = "Roar / Wow";
        bool bhDetPrimed = _bhDetPrimed > 0 && Environment.TickCount64 - _bhDetPrimed < 3000;
        b.Text["BhDetonate_0"]   = bhDetPrimed ? "PRESS AGAIN TO DETONATE" : "Self-Destruct";
        b.Text["lbStobeHint"]    = "Full live control (no cue script needed). Mount Pilot lets you steer with WASD. Walk, Rockets, MIRV, and Laser Sweep let you click any ground target.";
        names.AddRange(["BhSpawnIron_0", "BhSpawnTitan_0", "BhSpawnCanon_0"]);
        if (hasBh)
            names.AddRange(["BhClear_0", "BhWalk_0", "BhFollow_0", "BhMount_0", "BhStop_0", "BhFlyLow_0", "BhFlyHigh_0", "BhLand_0", "BhKneel_0", "BhStomp_0", "BhSweep_0", "BhRockets_0", "BhMirv_0", "BhLaser_0", "BhWow_0", "BhDetonate_0"]);

        // 0.16.0: the Tactical IED Vest
        var vests = (view?.Charges ?? []).Where(c => c.Vest && c.Kind == Trigger.Command).ToArray();
        b.Text["TabVest"] = T("IED VEST");
        b.Text["lbVest"] = vests.Length == 0
            ? T("Nobody in your squad wears a Tactical IED Vest. Shinobi Thieves' traders sell them.")
            : T("{1} of your people wear an armed IED vest.", vests.Length) + "\n" + string.Join("\n", vests.Select(v => T("Vest {1}: {2}", v.Id, v.Due ? T("going off") : T("armed"))));
        bool primed = _ctx is not null && _vestPrimed > 0 && Environment.TickCount64 - _vestPrimed < 3000;
        b.Text["Boom_0"] = vests.Length == 0 ? "" : primed ? T("PRESS AGAIN TO DETONATE") : T("Detonate vest");
        b.Text["lbVestHint"] = T("Detonates the vest of the first selected character (or your only vest wearer). Press twice within 3 seconds. The blast is an IED's, centred on the wearer, and it is a crime like any other attack.");
        if (vests.Length > 0) names.Add("Boom_0");
        PzaWindow.Enable(b, [.. names]);
        Window.Paragraphs(b, "lstHelp", string.Join("\n\n", new[] { Translations.Help1, Translations.Help2, Translations.Help3, Translations.Help4, Translations.Help6, Translations.Help7, Translations.Help8, Translations.Help9, Translations.Help10, Translations.Help25, Translations.Help20, Translations.Help11, Translations.Help15, Translations.Help12, Translations.Help19, Translations.Help14, Translations.Help16, Translations.Help17, Translations.Help21, Translations.Help22, Translations.Help23, Translations.Help24, Translations.Help18, Translations.Help13, Translations.Help5 }.Select(T)));
    }

    long _vestPrimed, _bhDetPrimed;

    /// <summary>0.16.0: the Vest tab's button: the first press primes it, a second within 3 s sets the vest off.</summary>
    void Boom()
    {
        if (_vestPrimed == 0 || Environment.TickCount64 - _vestPrimed > 3000) { _vestPrimed = Environment.TickCount64; Counters.Add("window.vest_primed"); return; }
        _vestPrimed = 0;
        _todo.Enqueue(f =>
        {
            var vests = (frame.Last?.Charges ?? []).Where(c => c.Vest && c.Kind == Trigger.Command).ToArray();
            CharacterId who = default;
            foreach (var s in f.Selected) if (vests.Any(v => v.Wearer == s)) { who = s; break; }
            if (who.IsNone && vests.Length == 1) who = vests[0].Wearer;
            if (who.IsNone) { f.Notify(T("Select the character whose vest should go off."), true); Counters.Add("window.vest_noselect"); return; }
            FoundryApi.VestDetonate(who);
            Counters.Add("window.vest_boom");
        });
    }

    string T(string english) => _ctx.Tr(english);
    string T(string english, params object[] args) => _ctx.Tr(english, args);

    string Describe(MountView m)
    {
        var spec = GunSpec.Of(m.Kind);
        string min = ((spec?.MinRange ?? 0f) / 10).ToString("0"), max = ((spec?.MaxRange ?? Mounts.Range) / 10).ToString("0");
        string load = m.Reload > 0.05f ? T("reload {1} s", m.Reload.ToString("0")) : T("ready");
        if (m.Kind == GunKind.Rocket)
            load = m.Ammo == 0 ? T("restocking {1} s", MathF.Ceiling(m.Reload).ToString("0")) : T("rockets {1}/{2}", m.Ammo, Magazine.Size) + ", " + load;
        string target = m.HasSpot ? T("shelling a spot {1} m off", (Vector3.Distance(m.Spot, m.At) / 10).ToString("0"))
            : m.Target.Length > 0 ? m.Target : m.Kind == GunKind.Flak ? T("watching the sky") : T("no spot chosen");
        return T("{1} {2}  |  crew: {3}  |  {4}  |  {5}-{6} m  |  {7}", T(Mounts.Name(m.Kind)), m.Id, T(!m.Hauler.IsNone ? "being carried" : m.Gunner.IsNone ? "NONE" : m.ByJob ? "on the job" : "yes"), load, min, max, target);
    }

    void OnEvent(MyGuiEvent e)
    {
        string a = e.Action ?? "";
        Counters.Add("window.event");
        if (a == "Boom_0") { Boom(); return; }
        if (a == "EyeClear_0")
        {
            _todo.Enqueue(_ => _ctx.Enqueue(new EyeCommand("clear") { Tick = _ctx.Tick + 1 }));
            return;
        }
        if (a.StartsWith("Eye_", StringComparison.Ordinal) && int.TryParse(a[4..], out int ek) && ek is >= 0 and <= 4)
        {
            var kind = (EyeKind)ek;
            _todo.Enqueue(f =>
            {
                var who = f.Selected.Count > 0 ? f.Selected[0] : CharacterId.None;
                frame.StartEyeAim(kind, who, _ctx.Enqueue, () => _ctx.Tick);
            });
            return;
        }
        if (a.StartsWith("Bh", StringComparison.Ordinal))
        {
            HandleBehemothButton(a);
            return;
        }
        int u = a.IndexOf('_');
        if (u < 0 || !int.TryParse(a[(u + 1)..], out int row) || row < 0) return;
        string verb = a[..u];
        _todo.Enqueue(f =>
        {
            var guns = frame.Last?.Mounts ?? [];
            if (row >= guns.Length) return;
            int n = guns[row].Id;
            var who = f.Selected.Count > 0 ? f.Selected[0] : default;
            switch (verb)
            {
                case "Man":
                    if (f.Selected.Count == 0) { f.Notify(T("Select the character who should man the gun first."), true); Counters.Add("window.man_noselect"); return; }
                    _ctx.Enqueue(new MountCommand("job", n, Gunner: who) { Tick = _ctx.Tick + 1 });
                    break;
                case "Haul":
                    if (!guns[row].Hauler.IsNone) { _ctx.Enqueue(new MountCommand("setdown", n, new Vector3(float.NaN), Gunner: guns[row].Hauler) { Tick = _ctx.Tick + 1 }); break; }
                    if (f.Selected.Count == 0) { f.Notify(T("Select the character who should carry the gun first."), true); return; }
                    _ctx.Enqueue(new MountCommand("lift", n, Gunner: who) { Tick = _ctx.Tick + 1 });
                    break;
                case "Leave": _ctx.Enqueue(new MountCommand("leave", n) { Tick = _ctx.Tick + 1 }); break;
                case "Down": _ctx.Enqueue(new MountCommand("remove", n) { Tick = _ctx.Tick + 1 }); break;
                case "Spot":
                    if (f.Selected.Count > 0 && guns[row].Gunner.IsNone) _ctx.Enqueue(new MountCommand("man", n, Gunner: who) { Tick = _ctx.Tick + 1 });
                    frame.StartAim(n, _ctx.Enqueue, () => _ctx.Tick);
                    break;
            }
            Counters.Add("window.pick." + verb);
        });
    }

    void HandleBehemothButton(string a)
    {
        if (a == "BhDetonate_0")
        {
            if (_bhDetPrimed == 0 || Environment.TickCount64 - _bhDetPrimed > 3000) { _bhDetPrimed = Environment.TickCount64; return; }
            _bhDetPrimed = 0;
        }
        _todo.Enqueue(f =>
        {
            var bhs = frame.Last?.Behemoths ?? [];
            var bh = bhs.FirstOrDefault(x => x.HasRider);
            if (bh.Id == 0 && bhs.Length > 0) bh = bhs[0];
            int id = bh.Id;
            var who = f.Selected.Count > 0 ? f.Selected[0] : CharacterId.None;
            Vector3 spawnAt = f.CameraTarget + new Vector3(120f, float.NaN, 0f);
            if (!who.IsNone) spawnAt = f.CameraTarget + new Vector3(85f, float.NaN, 85f);
            switch (a)
            {
                case "BhSpawnIron_0":  _ctx.Enqueue(new BehemothCommand("spawn", 0, spawnAt, BehemothRig.ScaleIronGiant) { Tick = _ctx.Tick + 1 }); break;
                case "BhSpawnTitan_0": _ctx.Enqueue(new BehemothCommand("spawn", 0, spawnAt, BehemothRig.ScaleTitan) { Tick = _ctx.Tick + 1 }); break;
                case "BhSpawnCanon_0": _ctx.Enqueue(new BehemothCommand("spawn", 0, spawnAt, BehemothRig.ScaleCanon) { Tick = _ctx.Tick + 1 }); break;
                case "BhClear_0":      _ctx.Enqueue(new BehemothCommand("clear") { Tick = _ctx.Tick + 1 }); break;
                case "BhWalk_0":       if (id != 0) frame.StartBehemothAim(id, "walk", _ctx.Enqueue, () => _ctx.Tick); break;
                case "BhFollow_0":     if (id != 0) _ctx.Enqueue(new BehemothCommand("follow", id, Target: who) { Tick = _ctx.Tick + 1 }); break;
                case "BhMount_0":
                    if (id == 0) break;
                    if (bh.HasRider) _ctx.Enqueue(new BehemothCommand("dismount", id) { Tick = _ctx.Tick + 1 });
                    else _ctx.Enqueue(new BehemothCommand("mount", id, Target: who) { Tick = _ctx.Tick + 1 });
                    break;
                case "BhStop_0":       if (id != 0) _ctx.Enqueue(new BehemothCommand("stop", id) { Tick = _ctx.Tick + 1 }); break;
                case "BhFlyLow_0":     if (id != 0) _ctx.Enqueue(new BehemothCommand("fly", id, Altitude: 1800f) { Tick = _ctx.Tick + 1 }); break;
                case "BhFlyHigh_0":    if (id != 0) _ctx.Enqueue(new BehemothCommand("fly", id, Altitude: 3500f) { Tick = _ctx.Tick + 1 }); break;
                case "BhLand_0":       if (id != 0) _ctx.Enqueue(new BehemothCommand("land", id) { Tick = _ctx.Tick + 1 }); break;
                case "BhKneel_0":      if (id != 0) _ctx.Enqueue(new BehemothCommand(bh.KneelBlend > 0.5f ? "stand" : "kneel", id) { Tick = _ctx.Tick + 1 }); break;
                case "BhStomp_0":      if (id != 0) _ctx.Enqueue(new BehemothCommand("stomp", id) { Tick = _ctx.Tick + 1 }); break;
                case "BhSweep_0":      if (id != 0) _ctx.Enqueue(new BehemothCommand("sweep", id) { Tick = _ctx.Tick + 1 }); break;
                case "BhRockets_0":    if (id != 0) frame.StartBehemothAim(id, "fire", _ctx.Enqueue, () => _ctx.Tick); break;
                case "BhMirv_0":       if (id != 0) frame.StartBehemothAim(id, "strike", _ctx.Enqueue, () => _ctx.Tick); break;
                case "BhLaser_0":      if (id != 0) frame.StartBehemothAim(id, "laser", _ctx.Enqueue, () => _ctx.Tick); break;
                case "BhWow_0":        if (id != 0) _ctx.Enqueue(new BehemothCommand("wow", id) { Tick = _ctx.Tick + 1 }); break;
                case "BhDetonate_0":   if (id != 0) _ctx.Enqueue(new BehemothCommand("detonate", id) { Tick = _ctx.Tick + 1 }); break;
            }
            Counters.Add("window.stobe." + a);
        });
    }
}
