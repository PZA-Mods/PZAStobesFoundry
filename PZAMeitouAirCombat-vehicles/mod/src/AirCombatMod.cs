// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// The code mod's entry (meitou.json "entry"). 0.2.0: missiles, flak and catapult stones as simulation on Meitou's code-mod API v4 (console
// command, snapshot extra, carriers, moving meshes, effects, generated sounds, ModBlow); no turret building, no AI crew, no key yet (the
// console command fires them). Plan: handoff docs/air-combat-design-2026-12-04.md.
using System.Reflection;
using Meitou.Modding;
using Meitou.Simulation;
using PZA.MeitouUi;

namespace PZA.AirCombat.Meitou;

public sealed class AirCombatMod : IMod, IModDataPhase
{
    public void EditData(ModDataContext context)
    {
        Log.Sink = LogWriter.To(context.Log);   // 0.17.42: this runs before Initialize; without a sink here a failure was never logged
        StobeWalker.TryEditData(context);
    }

    public void Initialize(ModContext context)
    {
        Log.Sink = LogWriter.To(context.Log);
        string version = typeof(AirCombatMod).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "?";
        int plus = version.IndexOf('+');
        if (plus >= 0) version = version[..plus];
        Log.Line($"{version} for Meitou, by PZA: missiles (PN, seeker cone, proximity fuses), flak (led, timed + proximity fuse), catapult stones"
                 + "; console: " + AirConsole.Usage);
        Translations.Register(context);
        AirSettings.Group = context.AddSettings(AirSettings.Now);   // 0.5.1: the shell camera's switches (saved values are applied before this returns)
        TerrainExcavation.ReadSamples = context.Terrain.ReadSamples;
        context.AddJobType(Mounts.JobType, "Man a gun");
        context.AddSystem("air", b => new AirSystem(b.Data, b.Find<global::Meitou.Simulation.Population.PopulationSystem>()), SystemAnchor.End);
        StobeWalker.TryRegister(context);
        NetLink.Register(context);   // 0.17.12: multiplayer (a Meitou with the networked mod API only): the "air" admin command
        context.AddConsoleCommand("air", AdminCommand.Usage, "Stobe's Foundry by PZA: \"air help\" for the admin subcommands (status, charges, settings, on, off, reset, reload, clear); the dev words fire missiles, flak and stones",
            ctx =>
            {
                // 0.17.12: the admin shape every PZA multiplayer mod has (help, status, ..., clear); the dev words below need the local world
                if (ctx.Arguments.Count == 0 || AdminCommand.Takes(ctx.Arguments[0].Trim().ToLowerInvariant()))
                    return AdminCommand.Run(ctx.Arguments, ctx.Tick, ctx.Snapshot, ctx.Enqueue);
                if (NetLink.Joined) return NetLink.Note;
                // 0.17.14: "air drone launch [x z] | feed | close | fire [laser|lock|steer] | mode <m> | recall | status" (DroneApi, as NarkOS calls it)
                if (ctx.Arguments.Count > 0 && ctx.Arguments[0] == "drone" && ctx.Arguments.Skip(1).ToArray() is var dr)
                    return dr switch
                    {
                        ["launch"] => DroneApi.Launch(ctx.Target.X, ctx.Target.Z) + " to circle where the camera looks",
                        ["launch", var lx, var lz] when float.TryParse(lx, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float mx)
                            && float.TryParse(lz, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float mz) => DroneApi.Launch(mx * 10, mz * 10),
                        ["feed"] => DroneApi.Feed(true),
                        ["close"] => DroneApi.Feed(false),
                        ["fire"] => DroneApi.Fire(),
                        ["fire", var dmode] => DroneApi.Fire(dmode),
                        ["mode", var mm] => DroneApi.Mode(mm),
                        ["recall"] => DroneApi.Recall(),
                        _ => DroneApi.Status() + "\nair drone launch [x z] | feed | close | fire [laser|lock|steer] | mode laser|lock|steer | recall",
                    };
                // "air aim <mount> <yaw deg> <pitch deg>": a player's hold through FoundryApi.Aim (as WASD's Gun view does; held HoldTicks)
                if (ctx.Arguments is ["aim", var am, var ay, var ap] && int.TryParse(am, out int mount)
                    && float.TryParse(ay, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float yawDeg)
                    && float.TryParse(ap, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float pitchDeg))
                    return FoundryApi.Aim(mount, yawDeg * MathF.PI / 180, pitchDeg * MathF.PI / 180) ? "held" : "no such manned mount";
                // 0.12.3: "air fire <mount>": a player's shot through FoundryApi.Fire (as WASD's Gun view asks it), for the headless takes
                if (ctx.Arguments is ["fire", var fm] && int.TryParse(fm, out int fmount))
                    return FoundryApi.Fire(fmount) ? "asked" : "refused (reloading, no gunner or no such mount)";
                var args = AirConsole.InPlay(ctx.Arguments, ctx.Target, ctx.Snapshot, ctx.Selected, out string? note);
                if (args is null) return note ?? AirConsole.Usage;
                var (command, answer) = AirConsole.Parse(args, ctx.Tick, ctx.Snapshot?.Extra<AirView>());
                if (note is not null) answer = note + Environment.NewLine + answer;
                if (command is not null) ctx.Enqueue(command);
                return answer;
            });
        // 0.8.0: shockwaves, flashes and the screen jolt (one screen pass; without it the blasts keep their particles)
        try
        {
            context.AddPostPass(BlastShader.MakePass());
        }
        catch (Exception e)
        {
            Log.Line("no shockwaves: " + e.GetType().Name + ": " + e.Message);
        }
        // 0.17.14: the drone feed's CRT look
        try { context.AddPostPass(DroneShader.MakePass()); }
        catch (Exception e) { Log.Line("no drone feed look: " + e.GetType().Name + ": " + e.Message); }
        // 0.17.30: persistent depth-projected impact craters with cooling embers (Scene pass 48, under smoke and shockwaves)
        try { context.AddPostPass(CraterShader.MakePass()); }
        catch (Exception e) { Log.Line("no craters: " + e.GetType().Name + ": " + e.Message); }
        // 0.17.21: volumetric raymarched mushroom clouds (Scene pass 53, before flipbooks and shockwaves)
        try { context.AddPostPass(MushroomShader.MakePass()); }
        catch (Exception e) { Log.Line("no volumetric mushroom: " + e.GetType().Name + ": " + e.Message); }
        // 0.15.1: the rendered smoke burst and fireball (CC0 flipbooks; needs Meitou's PostTexture, else the blasts look as before)
        try
        {
            if (FlipbookShader.Load(context.Folder)) context.AddPostPass(FlipbookShader.MakePass());
        }
        catch (Exception e)
        {
            Log.Line("no flipbooks: " + e.GetType().Name + ": " + e.Message);
        }
        // 0.15.4: the Scrap Carbine's shooter plays the game's crossbow clips (aim, shot, reload)
        context.AddCombatMove(Carbines.Move);
        var frame = new AirFrame(context);
        // 0.6.0: the guns window (PZA's Meitou UI), Shift+B and a row on the F10 menu
        PzaUi.Log = line => Log.Line(line);
        var guns = new GunWindow(frame);
        guns.Setup(context);
        frame.Guns = guns;
        var dock = new FoundryDock(frame);
        dock.Setup(context);
        frame.Dock = dock;
        PzaUi.Install(context);
        context.AddDebugCommand("Stobe's Foundry by PZA: pinned HUD dock", _ => { dock.Toggle(); return "Foundry HUD dock toggled (Shift+B)"; });
        context.AddDebugCommand("Stobe's Foundry by PZA: guns window", _ => { guns.Toggle(); return "guns window toggled"; });
        context.AddDebugCommand("Stobe's Foundry by PZA: drone feed", _ => DroneFeed.Active ? DroneApi.Feed(false) : DroneApi.Feed(true));
        AirUi.Guns = guns;
        AirUi.Dock = dock;
        context.AddFrame(frame.Frame);
        context.AddBuildingEventFeed(frame.OnBuildingEvents);
        VehicleLink.AttachBlastEffect(context, frame.OnVehicleBlast);
        CarbineShots.Attach(context);   // 0.13.4: the Scrap Carbine's gunshot on every shot (the projectile feed)
        context.AddWorldObjects(frame.Pick);
        context.AddObjectPanels(frame.Panel);
        context.AddUi(new AirUi(frame));
        try
        {
            Log.Line("vfx: using Meitou 0.33.0 public hooks (AtFullResolution, AddTracer, AddTerrainDecal, AddBuildingEventFeed)");
            Log.Line(CamExit.Patch(context.Harmony));
            Log.Line(WallTurret.Patch(context.Harmony));
            Log.Line(CarbineAimPose.Apply(context));
            Log.Line(Carbines.ApplyNoMelee(context.Harmony));
            RailTunnelView.Install(context);
        }
        catch (Exception e)
        {
            Log.Line("no pictures: " + e.GetType().Name + ": " + e.Message);
        }
    }
}

/// <summary>The mod's interface extension: the flak mounts' right-click rows.</summary>
sealed class AirUi(AirFrame frame) : global::Meitou.Game.Ui.IUiExtension
{
    public static GunWindow? Guns;
    public static FoundryDock? Dock;
    public string Id => "pza.aircombat";
    public void Register(global::Meitou.Game.Ui.UiRegistration registration)
    {
        registration.AddMenuVerbs(frame.Verbs);
        // Shift + B opens the guns window (never Ctrl / Alt, never a Direct Control key; the game gives no key while a text box has them)
        registration.AddKeyInput(k =>
        {
            // 0.17.24: while the drone targeting pod is open, Esc exits it and T cycles WHOT/BHOT/EO FLIR polarity
            if (DroneFeed.Active && k.Kind == global::Meitou.Game.Ui.UiKeyInputKind.Down && !k.Ctrl && !k.Alt && !PzaUi.Typing)
            {
                if (k.Key == global::Meitou.Game.Host.Input.Key.Escape) { DroneFeed.Close("Esc"); return true; }
                if (k.Key == global::Meitou.Game.Host.Input.Key.T) { DroneFeed.CyclePolarity(); return true; }
            }
            // 0.17.6: Esc while the shell camera holds the view hands it back (and does not also open the menu)
            if (k.Kind == global::Meitou.Game.Ui.UiKeyInputKind.Down && CamExit.Key(k.Key, k.Shift, k.Ctrl, k.Alt)) return true;
            // Shift + = (Shift + +) or Shift + Numpad+: start / advance HUD-free Behemoth machinima cue sheet (behemoth_cue.txt)
            if (k.Kind == global::Meitou.Game.Ui.UiKeyInputKind.Down
                && (k.Key == global::Meitou.Game.Host.Input.Key.Equal || k.Key == global::Meitou.Game.Host.Input.Key.KeypadAdd)
                && k.Shift && !k.Ctrl && !k.Alt && !PzaUi.Typing)
            {
                frame.TriggerBehemothCue();
                return true;
            }
            // 0.17.37: Shift + - or Shift + Numpad-: start / advance the vest run (vest_cue.txt)
            if (k.Kind == global::Meitou.Game.Ui.UiKeyInputKind.Down
                && (k.Key == global::Meitou.Game.Host.Input.Key.Minus || k.Key == global::Meitou.Game.Host.Input.Key.KeypadSubtract)
                && k.Shift && !k.Ctrl && !k.Alt && !PzaUi.Typing)
            {
                frame.TriggerVestCue();
                return true;
            }
            if (k.Kind != global::Meitou.Game.Ui.UiKeyInputKind.Down || k.Key != global::Meitou.Game.Host.Input.Key.B || !k.Shift || k.Ctrl || k.Alt || PzaUi.Typing) return false;
            CamExit.MarkShiftB();
            Dock?.Toggle();
            return true;
        });
        // 0.17.14: the drone feed's overlay: readouts, the hint strip, and the clicks (left fires, right switches the guidance)
        string feedClick = registration.RegisterAction("dronefeed", frame.FeedClick);
        string feedControl = registration.RegisterControl("dronefeed", c => frame.FeedNode(c, feedClick));
        registration.Contribute(global::Meitou.Game.Ui.UiSlots.Overlay, c => c.CreateControl(feedControl));
        // free aim (0.5): the full-screen overlay that takes the click while a gun is aimed by hand
        string click = registration.RegisterAction("aim", frame.AimClick);
        string control = registration.RegisterControl("aim", c => frame.AimNode(c, click));
        registration.Contribute(global::Meitou.Game.Ui.UiSlots.Overlay, c => c.CreateControl(control));
        Dock?.Register(registration);   // 0.30.0: after the aim's overlay, so the panel lies on top of it and keeps its clicks while something is placed
    }
}
