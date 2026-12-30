// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// 0.5.1: the Settings > Mods group (MeitouClient docs/modding.md "Settings"); Meitou saves the values. English labels for now (attributes
// need constants). The shell camera reads them every frame (ShellCam), so a change takes effect at once.
using Meitou.Modding;

namespace PZA.AirCombat.Meitou;

/// <summary>How big the Foundry panel is: the same three as PZA's Duneboard.</summary>
public enum PanelSize { Small, Medium, Large }

public sealed class AirSettings
{
    /// <summary>The live values (AirCombatMod hands this object to context.AddSettings).</summary>
    public static AirSettings Now = new();

    /// <summary>0.26.0: Meitou's own handle on these settings (what AddSettings gave back): a switch flipped on the Foundry window goes through it, so
    /// Meitou keeps it and the Mods page shows it.</summary>
    internal static global::Meitou.Modding.ModSettingsGroup? Group;

    /// <summary>Flips one of the on/off settings by its property name; false when there is none.</summary>
    internal static bool Flip(string key)
    {
        if (typeof(AirSettings).GetProperty(key) is not { } p || p.PropertyType != typeof(bool)) return false;
        bool to = !(bool)p.GetValue(Now)!;
        if (Group?.Settings.FirstOrDefault(s => s.Key == key) is { } s) s.Set(to);
        else p.SetValue(Now, to);
        return true;
    }

    /// <summary>Sets the panel's kept place.</summary>
    internal static void Place(string at)
    {
        if (Group?.Settings.FirstOrDefault(s => s.Key == nameof(PanelPlace)) is { } s) s.Set(at);
        Now.PanelPlace = at;
    }

    /// <summary>0.31.0: puts one of several choices on a setting that is a list; false when there is no such setting or choice.</summary>
    internal static bool Choose(string key, string choice)
    {
        if (typeof(AirSettings).GetProperty(key) is not { PropertyType.IsEnum: true } p || !Enum.TryParse(p.PropertyType, choice, out var to)
            || !Enum.IsDefined(p.PropertyType, to)) return false;
        if (Group?.Settings.FirstOrDefault(s => s.Key == key) is { } s) s.Set(to);
        else p.SetValue(Now, to);
        return true;
    }

    // 0.31.0 (user 2026-12-25: "toggleable but on"): Christmas mode had no switch a player could reach since 0.17
    [Setting("Christmas mode", Hint = "Missiles fly as a sleigh pulled by a mechanical Rudolph, Stobe wears a Santa hat and blasts throw candy canes and presents. Looks only. Auto: all of December by your computer's clock, off by itself after December 31, and off when Christmas is turned off in Meitou's own settings. On: all year. Off: never.")]
    public Christmas ChristmasLooks { get; set; } = Christmas.Auto;

    // 0.30.0 (Doc Valentine 2026-12-24: hold right-click to drive did nothing): any row for bare ground makes Meitou wait for a menu there
    [Setting("Foundry rows in the ground menu", Hint = "On: a right-click on bare ground also offers to place guns, launch missiles and call strikes, as before 0.30. Holding right-click to walk or drive then opens that menu instead. Off (the default): all of it is on the Foundry panel (Shift + B).")]
    public bool GroundMenu { get; set; }

    [Setting("Plain Foundry panel", Hint = "The Foundry panel (Shift + B) as plain dark buttons instead of a NarkOS screen.")]
    public bool PlainPanel { get; set; }

    // user 2026-12-26: "they very big, and there's no way to move them": sizes, the same as DUNEBOARD.EXE's; Large is what it was
    [Setting("Foundry panel size", Hint = "How big the Foundry panel (Shift + B) is. Also S, M and L in its title bar. Not for the plain panel.")]
    public PanelSize PanelSize { get; set; } = PanelSize.Medium;

    /// <summary>Where the player dragged the panel, "x,y" (empty: at the right edge); kept, never shown.</summary>
    [Setting("Foundry panel place", VisibleWhen = nameof(Never))]
    public string PanelPlace { get; set; } = "";
    public bool Never => false;

    // 2026-12-25: fixed-wing flight, slice 1 (off until it has been seen working in a running game)
    [Setting("Aircraft (test)", Hint = "Unfinished. On: the console's \"air plane spawn\" puts a Duster biplane under your selected character (or: hawk, stallion, ram, lance, gnat, landbat, gutterhog, raptor, oldraptor, sf16, sf39, sf26, sf51, leviathan, skimmer, bloodspider, ironspider; add \"air\" to start flying). The mouse aims and the plane flies to the crosshair (left button fires; in the Leviathan the right button drops bombs, held: all of them, and R is the bomb sight in the air; the Leviathan and the Duster take a second selected character along; the Skimmer hovers: E up, Q down, W A S D slide, Shift + B to its wings and back; the SF24 Iron Spider is a helicopter, its chin gun follows the mouse; hold C to look around, Alt for the cursor; the middle button or the wheel zooms; Shift + T fills up guns, bombs and hull); W / S throttle and brakes, A / D roll, Q / E rudder, Up / Down pitch; Esc hands the view back. Single player only.")]
    public bool Planes { get; set; }

    [Setting("Aircraft: easy handling", Hint = "On: the wings never stall. Off: too slow or too hard a pull and it stalls.", VisibleWhen = nameof(Planes))]
    public bool PlaneArcade { get; set; } = true;

    // user after the first flight, 2026-12-25: "mouse control feels sensitive": the default was 1, then 0.5; second flight, 2026-12-26: "mouse doesn't feel calm": 0.35. A value the player set stays as it is
    [Setting("Aircraft: mouse speed", Hint = "How far the aim turns for a mouse movement. 1 is three times the usual speed; lower is calmer. A mouse with a high DPI wants 0.05 to 0.2.", Min = 0.01, Max = 4, Step = 0.01, VisibleWhen = nameof(Planes))]
    public double PlaneMouse { get; set; } = 0.35;

    [Setting("Aircraft: inverted mouse", Hint = "On: pulling the mouse back aims up.", VisibleWhen = nameof(Planes))]
    public bool PlaneInvert { get; set; }

    // 2026-12-25 (user after the first flight: "I don't think the plane is damaging enemies???", then "Guns + controls strip")
    [Setting("Aircraft: aim help against people", Hint = "On: rounds bend a little toward an enemy on the ground close to your aim; the [ ] mark then shows [*]. Never toward neutrals, friends or your own, and never through walls. Off: they fly exactly where the guns point.", VisibleWhen = nameof(Planes))]
    public bool PlaneHelp { get; set; } = true;

    [Setting("Aircraft: gun kick", Hint = "On: the view jolts with your guns and when your plane is hit. It never moves the aim. Off: a steady view.", VisibleWhen = nameof(Planes))]
    public bool PlaneKick { get; set; } = true;

    [Setting("Aircraft: sound volume", Hint = "Engines, guns, wind, stall horn, hits and falling bombs, on top of the game's own effects volume. 0: silent.", Min = 0, Max = 1, Step = 0.05, VisibleWhen = nameof(Planes))]
    public double PlaneSounds { get; set; } = 0.8;

    [Setting("Aircraft: controls on screen", Hint = "A strip under the flight readout says what the keys and the mouse do right now.", VisibleWhen = nameof(Planes))]
    public bool PlaneStrip { get; set; } = true;

    // 2026-12-28 (user: "soft + visible hit markers when we actually get hits"; the sound chosen out of seven): off until seen in a running game
    [Setting("Hit sound", Hint = "A soft thud when a shot you aim yourself hits: the carbine and pistols by hand, a gun aimed by hand, the guns of the aircraft you fly. A heavier one when it knocks out, kills or brings down. Made from the game's own impact sounds.")]
    public bool HitSound { get; set; }

    [Setting("Hit sound volume", Hint = "On top of the game's own effects volume.", Min = 0, Max = 1, Step = 0.05, VisibleWhen = nameof(HitSound))]
    public double HitSoundVolume { get; set; } = 0.7;

    [Setting("Hit mark", Hint = "A small mark at the crosshair when a shot you aim yourself hits: white for a hit, red for one knocked out, killed or brought down.")]
    public bool HitMarks { get; set; }

    // 2026-12-28 (user: "wired into the cockpit view", "ok just for poc"): off until it has been seen working in a running game
    [Setting("Aircraft: map scope (test)", Hint = "Unfinished. On: the SF51's cockpit gets a round map scope, your heading up: hills, height lines and water, 1, 2 or 4 km across by your height. Arrows: aircraft, green your own faction, red any other. Yellow dot: missile. Bar: ship. Diamond: Behemoth. Orange wedge: north. The hull dial's reading runs round the rim.", VisibleWhen = nameof(Planes))]
    public bool PlaneMap { get; set; }

    [Setting("Aircraft: map scope uses TimeLight Map", Hint = "Unfinished. On: if the mod TimeLight Map (by pizzy00) is there, the scope shows its live picture of the ground, and its own corner map is hidden while you sit in the cockpit. This costs frame time. Off: Foundry's own relief map.", VisibleWhen = nameof(PlaneMap))]
    public bool PlaneMapLive { get; set; }

    [Setting("Shockwaves and flashes", Hint = "Blasts bend the air in a spreading ring and light what is around them.")]
    public bool Shockwaves { get; set; } = true;

    [Setting("Follow ballistic missiles", Hint = "The camera follows a ballistic missile from its silo to the impact (PZA's Director's Kit), even with \"Follow your shots\" off, and slows time for the impact (PZA's SlowMo). Esc, a right click, a walking key or a controller stick hands the camera back at once.")]
    public bool FollowMissiles { get; set; } = true;

    [Setting("IED vest dead-man switch", Hint = "An IED vest goes off by itself when its wearer is knocked out or killed. Off: it stays on the body until someone sets it off or takes it.")]
    public bool VestDeadMan { get; set; }

    [Setting("Sharp explosions", Hint = "For a few seconds after a blast, every particle is drawn at full resolution, so the dust and fire do not turn blocky. Costs some speed while it lasts. Has no effect when Meitou's particles setting is not \"by size\".")]
    public bool SharpBlasts { get; set; } = true;

    [Setting("Rendered smoke and fireballs", Hint = "Blasts show a rendered smoke burst that rises and spreads, and a fireball in their first moment. Needs Meitou 0.27.1 or later; off, they keep the game's dust only.")]
    public bool Flipbooks { get; set; } = true;

    [Setting("Full mushroom stem", Hint = "A ballistic missile's mushroom cloud has a solid stem that reaches up under the cap. Off: a lighter stem of separate puffs (fewer sprites to draw).")]
    public bool FullStem { get; set; } = true;

    // 0.17.38 (user 2026-12-14): the Scrap Carbine
    [Setting("Carbine fires only on your command", Hint = "Your own characters with the Scrap Carbine equipped shoot only when you fire (WASD & Controller Support), and stay put: the game's Ranged order is kept off and they are set Passive and Block (no attack on sight, no melee at all: they stand and block what comes). Those orders go back off when the carbine comes off. Off: the game's own orders.")]
    public bool CarbineCommandOnly { get; set; } = true;

    [Setting("Carbine feel", Hint = "Lethal: one and a half times the damage (about two body shots), a head shot bursts the head, a big hit on an arm or leg takes it off (the game's Dismemberment setting permitting), a shot every 0.15 s. Game: the crossbow's own damage and reload, no gore. Custom: the sliders below.")]
    public CarbineFeel CarbineFeel { get; set; } = CarbineFeel.Lethal;

    [Setting("Carbine damage (Custom)", Hint = "Times the Scrap Carbine's own damage (64-73 pierce).", Min = 0.25, Max = 6, Step = 0.25)]
    public double CarbineDamage { get; set; } = 1.5;

    [Setting("Carbine head burst at (Custom)", Hint = "A head shot that does at least this much damage after armour bursts the head. 0: never.", Min = 0, Max = 200, Step = 5)]
    public double CarbineHeadBurst { get; set; } = 40;

    [Setting("Carbine limb off at (Custom)", Hint = "An arm or leg shot that does at least this much damage after armour may take the limb off (even chance there, certain at twice it). 0: never.", Min = 0, Max = 200, Step = 5)]
    public double CarbineLimbOff { get; set; } = 50;

    [Setting("Carbine time between shots (Custom)", Hint = "Seconds before the next round can fire. 0.05: as fast as you can click.", Min = 0.05, Max = 2, Step = 0.05)]
    public double CarbineCycle { get; set; } = 0.15;

    [Setting("Carbine full auto", Hint = "Holding fire keeps shooting at the time between shots, until the magazine is empty (needs WASD & Controller Support 0.13 or later). Off: one round a press.")]
    public bool CarbineFullAuto { get; set; }

    // 2026-12-27: off until it is ready (the user: "Yes, build it"; features go into the existing mod, switched off)
    [Setting("Scrap Pistols", Hint = "In work. Wear a Scrap Pistol, or two for one in each hand: they come out when an enemy is within 8 m. Scrap Rounds come in three grades and go through part of the armour, guns top up between fights, and spent cases fall. Off: the Scrap Carbine works as before.")]
    public bool ScrapPistols { get; set; }

    // 2026-12-28 (the user: "yeah build it the behemoth"): off until it is ready
    [Setting("Roaming Behemoth", Hint = "In work, single player only. A 53 m Behemoth walks 3 km to the town nearest to your people and attacks it. A message warns you and the map shows it (Overview, Map). It leaves when badly hurt or after its time, and returns not fully healed. It breaks buildings for good and kills people. The first comes about a minute after you switch this on. Off: it turns away.")]
    public bool RoamingBehemoth { get; set; }

    [Setting("Roaming Behemoth: aim", Hint = "How well it shoots at people. It sees late, guesses distance and speed, and gets a little better with each miss. A shell at a runner 80 m away lands near enough in about 19 (Green), 37 (Steady) or 61 (Veteran) of 100 first shots. Custom: the four sliders below.")]
    public GunnerSkill RoamAim { get; set; } = GunnerSkill.Steady;

    [Setting("Roaming Behemoth: reaction (Custom)", Hint = "Seconds it sees behind what you do. More is easier for you.", Min = 0, Max = 2, Step = 0.1)]
    public double RoamLate { get; set; } = 0.8;

    [Setting("Roaming Behemoth: distance error % (Custom)", Hint = "How wrong its guess of the distance is.", Min = 0, Max = 50, Step = 1)]
    public double RoamRange { get; set; } = 12;

    [Setting("Roaming Behemoth: speed error % (Custom)", Hint = "How wrong its guess of your speed is.", Min = 0, Max = 100, Step = 5)]
    public double RoamSpeed { get; set; } = 35;

    [Setting("Roaming Behemoth: spread (Custom)", Hint = "How far its shells scatter: metres for each 100 m.", Min = 0, Max = 10, Step = 0.2)]
    public double RoamSpread { get; set; } = 1.6;

    [Setting("Roaming Behemoth: days between visits", Hint = "Game days from the end of one visit to the next.", Min = 0.25, Max = 14, Step = 0.25)]
    public double RoamDays { get; set; } = 3;

    [Setting("Roaming Behemoth: stays (minutes)", Hint = "Minutes at normal game speed it attacks the town before it walks away.", Min = 1, Max = 30, Step = 1)]
    public double RoamStay { get; set; } = 10;

    /// <summary>0.17.38: the carbine's numbers now.</summary>
    public CarbineTuning Carbine => CarbineRules.Tuning(CarbineFeel, CarbineDamage, CarbineHeadBurst, CarbineLimbOff, CarbineCycle);

    [Setting("Volumetric mushroom clouds (experimental)", Hint = "Draws ballistic missile mushroom clouds as a 3D raymarched volume with self-shadowing, toroidal cap roll and incandescent core instead of flipbook billboards. Off: classic flipbook mushroom cloud.")]
    public bool VolumetricMushroom { get; set; } = true;

    [Setting("Crater marks", Hint = "Shells, IEDs, vests and missiles leave a round, soft scorch on the ground that fades out (a shell's or an IED's in about 40 s, a missile's in 3 minutes; saved with the game). Off: no marks.")]
    public bool Craters { get; set; } = true;

    // 0.17.13: a ballistic missile's aftermath (user 2026-12-13, "Yes to both": a ruined skyline under a brown-green haze, a dark sky, fires)
    [Setting("Missile aftermath", Hint = "After a ballistic missile's mushroom cloud, the place stays hit for about five minutes: the town around the impact falls into ruins, a brown-green dust haze settles low over it (you can walk into it), the sky darkens nearby, fires smoulder in the ruins and ash falls. Off: none of it. The parts below switch each one off.")]
    public bool Aftermath { get; set; } = true;

    [Setting("Aftermath strength", Hint = "How thick the haze, how dark the sky, how much ash and how big the fires (1 = as designed).", Min = 0.1, Max = 1.5, Step = 0.1)]
    public double AftermathStrength { get; set; } = 1;

    [Setting("Aftermath: ruins", Hint = "The missile brings down the town buildings around its impact: those near it fall into the game's ruins, those further out are left damaged. Not shops, bars or what a player owns. Ruins stay in the save. On a server, the server's setting counts.")]
    public bool AftermathRuins { get; set; } = true;

    [Setting("Aftermath: haze", Hint = "A low brown-green dust haze over the impact that spreads and settles over a few minutes.")]
    public bool AftermathHaze { get; set; } = true;

    [Setting("Aftermath: darker sky", Hint = "The sky turns dark brown with smoke while you are near the impact.")]
    public bool AftermathSky { get; set; } = true;

    [Setting("Aftermath: fires", Hint = "Small fires smoulder in the ruins with smoke rising over them for about four minutes.")]
    public bool AftermathFires { get; set; } = true;

    [Setting("Aftermath: falling ash", Hint = "Grey flecks of ash drift down the screen while you are inside the haze.")]
    public bool AftermathAsh { get; set; } = true;

    // 0.33.0: the missile's radiation (Core/Radiation.cs)
    [Setting("Radiation", Hint = "The haze a ballistic missile leaves makes people sick, and can kill those who stay in it. Afterwards the ground around the impact stays hot for days: sickness, no damage. Sickness weakens someone level by level and wears off away from there. Skeletons and robots are immune; gear against gas helps. Needs \"Missile aftermath\". On a server, the server's setting counts.")]
    public bool Radiation { get; set; } = true;

    [Setting("Radiation: hot ground (days)", Hint = "How many game days the ground around a missile's impact stays hot, weaker and smaller every day (0 = only the haze is dangerous).", Min = 0, Max = 10, Step = 1)]
    public double HotGroundDays { get; set; } = 3;

    [Setting("Radiation: counter clicks", Hint = "A clicking counter when a selected character is near radiation, quicker the worse it is there.")]
    public bool RadiationSounds { get; set; } = true;

    // 0.17.14: the loitering drone's feed
    [Setting("Drone feed: CRT look", Hint = "The drone's feed looks like an old thermal camera on a CRT (grain, scanlines, white-hot). Off: the plain picture with the crosshair and readouts.")]
    public bool DroneCrt { get; set; } = true;

    [Setting("Drone feed: invert up and down", Hint = "Moving the mouse up turns the drone's camera down (as a flight stick).")]
    public bool DroneInvert { get; set; }

    [Setting("Flak guns shoot at ground targets", Hint = "On: with nothing in the air, a flak gun fires at enemies on the ground (people, crewed vehicles, Behemoths), and holds its fire while a friend or a bystander stands inside the burst. Off: flak shoots only at what flies.")]
    public bool FlakGround { get; set; } = true;

    [Setting("Blasts bring down buildings", Hint = "Catapult stones, shells, rockets, IEDs and car bombs wear down the buildings you and the nests built; one worn to nothing creaks for a moment, then falls into ruin in a cloud of dust (your builders can rebuild it). Town buildings are not touched.")]
    public bool BuildingDamage { get; set; } = true;

    [Setting("Town buildings too (experimental)", Hint = "Blasts also wear down town buildings that have a ruin in the game's data (not shops, bars or what you own); one worn to nothing falls into its ruin. A ruin stays in your save. A proof of concept: it uses a private part of Meitou until Meitou has a building damage call.")]
    public bool TownDamage { get; set; }

    [Setting("Classic-size IEDs and mines", Hint = "Off (the default): IEDs and mines are far bigger: a 15 m blast that wrecks a car, throws its riders and sets it burning. On: the old, small size.")]
    public bool ClassicCharges { get; set; }

    // 0.26.0: Stobe's canon look: one switch for the set, one for each part of it (also on the Foundry window's LOOK page)
    [Setting("Stobe Mk II", Hint = "Stobe as the Machinists of World's End put him back together. Bolts new parts onto Stobe: shoulder plates, thigh and shin plating, an exposed core, new thrusters and a rust-tan skin. Each has its own switch below. Off: he looks as he did before. Looks only.")]
    public bool StobeCanon { get; set; } = true;

    [Setting("Stobe Mk II: shoulder plates", Hint = "Flat plates over his shoulders and three overlapping ones down each upper arm.", VisibleWhen = nameof(StobeCanon))]
    public bool LookShoulders { get; set; } = true;

    [Setting("Stobe Mk II: blast tarp", Hint = "A torn canvas over his left shoulder that swings, blows in the wind and is thrown by blasts. It needs PZA's LEAF (a version that hangs tarps); without it he wears the left shoulder plate.", VisibleWhen = nameof(StobeCanon))]
    public bool LookTarp { get; set; } = true;

    [Setting("Stobe Mk II: thigh plating", Hint = "Riveted plates with red and teal patches round his thighs, with a grab rail.", VisibleWhen = nameof(StobeCanon))]
    public bool LookThighs { get; set; } = true;

    [Setting("Stobe Mk II: shin plating", Hint = "Teal scrap plates round his shins.", VisibleWhen = nameof(StobeCanon))]
    public bool LookShins { get; set; } = true;

    [Setting("Stobe Mk II: exposed core", Hint = "His glowing core in an open ringed housing under his chest grilles. Off: the core glows from inside his chest, as before.", VisibleWhen = nameof(StobeCanon))]
    public bool LookCore { get; set; } = true;

    [Setting("Stobe: howitzer (right arm)", Hint = "A short howitzer on his right forearm in place of the older cannon, with Mk II on or off. It fires the same flak burst.")]
    public bool LookHowitzer { get; set; } = true;

    [Setting("Stobe: field gun (left arm)", Hint = "A slim field gun on his left forearm in place of the older cannon, with Mk II on or off. It fires the same shell.")]
    public bool LookFieldGun { get; set; } = true;

    [Setting("Stobe Mk II: new thrusters", Hint = "Cased rocket engines with hoses in place of the older back boosters. Needs \"Stobe: back jet boosters\".", VisibleWhen = nameof(StobeCanon))]
    public bool LookThrusters { get; set; } = true;

    [Setting("Stobe Mk II: rust-tan skin", Hint = "His own metal in the warm rust and tan of the new parts instead of pale grey-blue.", VisibleWhen = nameof(StobeCanon))]
    public bool LookSkin { get; set; } = true;

    [Setting("Stobe: back jet boosters", Hint = "The canon look: a rocket engine on each side of Stobe's back. They fire, with his foot jets, when he flies, leaps into the Ground Slam or dashes with the Lightning Palm. Looks only.")]
    public bool StobeBoosters { get; set; } = true;

    [Setting("Screen jolt", Hint = "A short shake of the picture when a blast, or one of Stobe's feet, comes down close to the camera.")]
    public bool Jolt { get; set; } = true;

    [Setting("Follow your shots", Hint = "Needs PZA's Director's Kit. The camera rides behind a shot you fired yourself (a gun you aim, a spot you chose to shell): rockets, catapult stones, field gun and howitzer shells. It lingers on the burst, then comes back to your camera. Esc, a right click, a walking key or a controller stick hands it back at once. One at a time, with a pause between.")]
    public bool Follow { get; set; }

    [Setting("Follow flak too", Hint = "Also follow your hand-fired flak shells (they come fast: the pause between follows still applies).")]
    public bool FollowFlak { get; set; }

    [Setting("Slow the last second", Hint = "With PZA's SlowMo: time slows for about the last second before the followed shot bursts or lands, and while the camera watches the burst.")]
    public bool SlowLast { get; set; } = true;

    [Setting("Last-second speed", Hint = "How slow the last second runs (1 = normal speed).", Min = 0.1, Max = 1, Step = 0.05)]
    public double SlowSpeed { get; set; } = 0.25;

    [Setting("Pause between follows", Hint = "Real seconds after a follow before the camera takes the next shot.", Min = 0, Max = 60, Step = 1)]
    public double Cooldown { get; set; } = 8;

    [Setting("The Eye: orbital cooldowns", Hint = "Off (default): sandbox mode — call The Eye's orbital strikes anytime. On: tactical Helldivers-style cooldowns per strike (15-90 s).")]
    public bool OrbitalCooldowns { get; set; }
}
