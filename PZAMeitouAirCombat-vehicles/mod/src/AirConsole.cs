// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// The dev console command "air" (Meitou API v4 AddConsoleCommand; the agent channel runs it too, so the headless proof needs no file hook).
// It runs on the host thread while a tick may be in flight: it never touches the world, it only parses and queues commands, and reads the
// last snapshot's AirView for "status". Distances in metres; targets as c:<slot>.<generation>, carrier:<owner hex>.<number> or v:<vehicle id>.
//   air fly <id> [radius m] [height m] [speed m/s] | air fly <id> off    the test flier (Flier: ModHold + a carrier floor)
//   air missile <target>          a missile from 2 m over the first player character
//   air flak <target>             a flak shell, led (C3 flat root), timed + proximity fuse
//   air catapult <x m> <z m> [high|low]   a stone onto the ground there
//   air blastnear <id> <dx> <dy> <dz> <radius m> <damage>   a blast offset from the character's chest (the radius test)
//   air mount <x m> <z m> [yaw deg] [flak|field|howitzer|catapult] | air man <mount> <id> | air leave <mount>   guns (Mounts; artillery 0.4)
//   air ied <x m> <z m> [pressure|timer <s>|command] [by <id>] | air mine <x m> <z m> [by <id>]
//   air minefield <x1 m> <z1 m> <x2 m> <z2 m> [rows] [spacing m] [by <id>] | air detonate [charge] | air disarm <charge>   IEDs and mines
//   air strap <animal id> [command|proximity|timer <s>] [by <id>]   an IED on an animal's back (0.5)
//   air spot <gun> <x m> <z m> | air spot <gun> off   an artillery piece shells a point until told to stop
//   air aim <mount> <yaw deg> <pitch deg>   hold a manned gun's aim (FoundryApi.Aim; handled before Parse, in AirCombatMod)
//   air hp <id> | air status | air counters [prefix]
using System.Globalization;
using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Carriers;
using System.Linq;

namespace PZA.AirCombat.Meitou;

public static class AirConsole
{
    /// <summary>2026-12-25: "air plane ...", the aircraft's flight test (Settings > Mods "Aircraft (test)").</summary>
    public static string Plane(string ask, IReadOnlyList<string> words, CharacterId pilot, long tick, AirView? view, Action<SimCommand> send, CharacterId second = default)
    {
        var planes = view?.Planes ?? [];
        switch (ask)
        {
            case "spawn":
                if (!AirSettings.Now.Planes) return "aircraft are off: Settings > Mods > \"Aircraft (test)\"";
                bool air = words.Any(w => w.Equals("air", StringComparison.OrdinalIgnoreCase));
                bool deck = words.Any(w => w.Equals("deck", StringComparison.OrdinalIgnoreCase));
                words = [.. words.Where(w => !w.Equals("deck", StringComparison.OrdinalIgnoreCase))];
                bool target = words.Any(w => w.Equals("target", StringComparison.OrdinalIgnoreCase));
                string name = string.Join("", words.Where(w => !w.Equals("air", StringComparison.OrdinalIgnoreCase) && !w.Equals("target", StringComparison.OrdinalIgnoreCase)));
                bool blood = name.Equals("blood" + Loadouts.Spider, StringComparison.OrdinalIgnoreCase) || name.Equals("sf4", StringComparison.OrdinalIgnoreCase);
                bool spider = !blood && name.Contains(Loadouts.Spider, StringComparison.OrdinalIgnoreCase);   // the Blood Spider's guns, rockets and bomb on a craft that is there
                if (spider) name = name.Replace("blood" + Loadouts.Spider, "", StringComparison.OrdinalIgnoreCase).Replace(Loadouts.Spider, "", StringComparison.OrdinalIgnoreCase);
                int kind = name.Length == 0 ? spider ? Airframe.Find("sf51") : 0 : Airframe.Find(name);
                if (kind < 0) return $"no craft \"{name}\": " + string.Join(", ", Airframe.All.Select(f => f.Word));
                if (spider && (kind = Loadouts.WithSpider(kind)) < 0) return "the Blood Spider's rockets and bomb fit only: " + string.Join(", ", Loadouts.Carriers);
                if (target)
                {
                    send(new PlaneCommand("spawn", 0, pilot) { Tick = tick + 1, Kind = kind, Target = true });
                    return $"queued: a {Airframe.Of(kind).Spec.Name} with nobody in it, circling ahead, to shoot at";
                }
                if (planes.Any(p => p.Pilot == pilot && !pilot.IsNone)) return "that character flies already: air plane remove first";
                FlightView.Open();
                send(new PlaneCommand("spawn", 0, pilot) { Tick = tick + 1, Kind = kind, InAir = air, OnDeck = deck, Second = second });
                return $"queued: {Airframe.Of(kind).Spec.Name}{(air ? $", {Planes.AirStart:0} m up" : "")}, under the first selected character (none: the leader). The mouse aims, the left button fires, hold C to look around, W / S throttle, Esc hands the view back"
                    + (Airframe.Of(kind).Second is null ? "" : second.IsNone ? ". It has a second seat: select two characters first, or on the ground select one and \"air plane board\"" : ". The second selected character takes the second seat")
                    + (Airframe.Of(kind).Heli is not null ? ". A helicopter: E up, Q down, W A S D fly, the mouse turns it and aims the chin gun" : !Airframe.Of(kind).Hovers ? "" : ". It hovers: E up, Q down, W A S D slide, the mouse turns it; Shift + B swings the pods to wing flight and back")
                    + (Airframe.Of(kind).Rear is null ? "" : ". The tail gun fires by itself at flyers of other factions behind you")
                    + (Airframe.Of(kind).Rockets is { } rk ? $". It carries {rk.Rails.Length} rockets" + (Airframe.Of(kind).Bombs is null ? ": the right button lets a pair go (held: more)" : " and a 500 lb bomb: the right button lets them go, O picks which") : Airframe.Of(kind).Bombs is null ? "" : ". The right button drops a bomb (held: all of them), R is the bomb sight in the air")
                    + (Airframe.Of(kind).Spec.Top > 150 ? ". Fast: over about 540 km/h the land ahead may load late" : "");
            case "ship":
                if (!AirSettings.Now.Planes && !words.Any(w => w is "off")) return "aircraft are off: Settings > Mods > \"Aircraft (test)\"";
                if (words.Any(w => w is "aboard" or "ashore"))
                {
                    if (view?.Ships.Length is not > 0) return "no carrier here: air plane ship";
                    string boat = words.First(w => w is "aboard" or "ashore");
                    send(new PlaneCommand(boat, 0, pilot) { Tick = tick + 1 });
                    return $"queued: the first selected character goes {boat}";
                }
                if (words.Any(w => w is "status")) return view?.Ships is [var s, ..] ? $"ship {s.Id} at {AirSystem.V(s.At)}, heading {s.Yaw * 180 / MathF.PI:0} deg, floor on the walking map: {s.Floor}" + Environment.NewLine + Counters.All("ship.") : "no carrier here";
                send(new PlaneCommand("ship", 0, pilot) { Tick = tick + 1, Force = words.Any(w => w is "off") });
                return words.Any(w => w is "off") ? "queued: the carrier goes, everybody on her is put ashore" : "queued: the Leviathan carrier, moored at the nearest place in her list. \"air plane ship aboard | ashore | status | off\"";
            // an air strike: the first selected character calls it, from a vehicle ("now": from anywhere and at once, for tests)
            case "strike":
            {
                if (!AirSettings.Now.Planes) return "aircraft are off: Settings > Mods > \"Aircraft (test)\"";
                if (words.Any(w => w is "back" or "recall")) { send(new PlaneCommand("recall") { Tick = tick + 1 }); return "queued: every strike goes home"; }
                int what = words.Any(w => w is "bombs" or "bomb") ? 2 : words.Any(w => w is "rockets" or "rocket") ? 1 : 0;
                var place = words.Select(w => float.TryParse(w, NumberStyles.Float, Inv, out float n) && float.IsFinite(n) ? n : float.NaN).Where(float.IsFinite).ToArray();
                if (place.Length < 2) return "air plane strike [guns | rockets | bombs] <x> <z> [now] | back";
                send(new PlaneCommand("strike", 0, pilot) { Tick = tick + 1, Kind = what, Aim = new Vector3(place[0], 0, place[1]), Force = words.Any(w => w is "now") });
                return $"queued: {(StrikeKind)what} at {place[0]:0} {place[1]:0}, called by the first selected character";
            }
            // a deck to try the wheels on; there is no ship to see yet
            case "deck":
                if (!AirSettings.Now.Planes) return "aircraft are off: Settings > Mods > \"Aircraft (test)\"";
                if (words.Any(w => w.Equals("off", StringComparison.OrdinalIgnoreCase))) { send(new PlaneCommand("deck") { Tick = tick + 1, Force = true }); return "queued: the deck goes"; }
                float way = words.Select(w => float.TryParse(w, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float n) ? n : 0f).FirstOrDefault();
                send(new PlaneCommand("deck", 0, pilot) { Tick = tick + 1, Speed = way });
                return $"queued: a ship's deck over the selected character (nothing to see: only its floor is there), {way:0.#} m/s. \"air plane spawn sf51 deck\" puts a craft on its catapult, \"air plane deck off\" takes it away";
            case "board":
                if (pilot.IsNone) return "select the character who gets in";
                // the craft with a second seat still free
                if (planes.FirstOrDefault(p => !p.Pilot.IsNone && p.Second.IsNone && Airframe.Of(p.Kind).Second is not null) is not { Id: > 0 } free) return "no craft here has a free second seat (the Leviathan and the Duster have two)";
                send(new PlaneCommand("board", free.Id, pilot) { Tick = tick + 1 });
                return $"queued: the first selected character gets into plane {free.Id}'s second seat (it must stand still, within {Planes.BoardReach / 10:0} m)";
            case "view": return FlightView.Open();
            case "leave" when planes.Length > 0:
                send(new PlaneCommand("leave", planes[0].Id) { Tick = tick + 1 });
                return "queued (it must stand on the ground)";
            case "resupply" when planes.Length > 0:
                int fill = Planes.Mine(planes, pilot);
                send(new PlaneCommand("resupply", fill) { Tick = tick + 1 });
                return $"queued: plane {fill}'s guns, bombs, rockets and hull are filled up";
            case "remove" when planes.Length > 0:
                send(new PlaneCommand("remove", planes[0].Id) { Tick = tick + 1 });
                return "queued: the craft goes, the pilot is put on the ground below";
            default:
                return (planes.Length == 0 ? "no aircraft" : string.Join(Environment.NewLine, planes.Select(p =>
                    $"plane {p.Id} ({Airframe.Of(p.Kind).Spec.Name}): {(p.Flying ? "flying" : "on the ground")} at {AirSystem.V(p.At)}, {p.Speed * 3.6f:0} km/h, {p.Above:0} m up, {p.Load:0.0} g, hull {p.Health:0}{(p.Second.IsNone ? "" : ", two aboard")}{(Airframe.Of(p.Kind).Bombs is null ? "" : $", bombs {p.Bombs}")}{(Airframe.Of(p.Kind).Rockets is null ? "" : $", rockets {p.Rockets}")}{(p.Stalled ? ", stalled" : "")}")))
                    + Environment.NewLine + Counters.All("plane.") + Environment.NewLine + "air plane spawn [" + string.Join(" | ", Airframe.All.Select(f => f.Word)) + "] [spider] [air | target] | board | view | resupply | leave | remove | status";
        }
    }

    public const string Usage = "air fly|missile|flak|catapult|blastnear|mount|gun|spot|strap|man|leave|ied|mine|minefield|vest|silo|launch|behemoth|detonate|disarm|hp|cam|status|guns|hands|counters ...";
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly bool Testing = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PZA_AIR_TEST_DIR"));   // set by our own test runner only

    /// <summary>
    /// One console line (the words after "air"): the command to queue for tick <paramref name="tick"/> + 1 (null: none) and the answer.
    /// Pure: the fuzz harness calls it with random words.
    /// </summary>
    public static (SimCommand? Command, string Answer) Parse(IReadOnlyList<string> a, long tick, AirView? view)
    {
        if (a.Count == 0) return (null, Usage);
        long due = tick + 1;
        switch (a[0])
        {
            // 0.29.0, test runs only (tests/headless/wallflak_take.py): a wall with the Twin Flak Turret on it, and a character marked as caged
            case "testwall" when Testing && a.Count >= 4 && Num(a[1]) is { } twx && Num(a[2]) is { } twy && Num(a[3]) is { } twz:
                var foot = new Vector3(twx, twy, twz);
                return (new global::Meitou.Simulation.Construction.DebugPlacePlayerBuildings([
                    new("3004-Walls.mod", foot, Quaternion.Identity),
                    new(Mounts.WallRecord, foot + new Vector3(-1.27f, 47.8f, 80.5f), Quaternion.Identity),
                ]) { Tick = due }, "queued");
            case "testrail" when Testing && TerrainExcavation.ReadSamples is { } read:   // 0.32.0 (rail_take.py): how far the ground stands over each piece of track
            {
                var over = (view?.RailSegs ?? []).Where(g => !g.InTunnel).Select((g, n) =>
                {
                    float most = -999f, drawn = -999f;
                    foreach (float side in (float[])[-16f, -8f, 0f, 8f, 16f])
                    foreach (float along in (float[])[-22f, -11f, 0f, 11f, 22f])   // the joints too, not only the middle
                    {
                        var p = g.Pos + new Vector3(g.WayA.Z, 0, -g.WayA.X) * side + g.WayA * along;
                        var (cd, rd) = global::Meitou.Data.World.WorldLayout.ToSample(p.X, p.Z);
                        int c = (int)Math.Floor(cd), r = (int)Math.Floor(rd);
                        var h = read(c, r, 2, 2).Select(global::Meitou.Data.World.WorldLayout.RawToHeight).ToArray();
                        float u = (float)(cd - c), v = (float)(rd - r);
                        most = MathF.Max(most, float.Lerp(float.Lerp(h[0], h[1], u), float.Lerp(h[2], h[3], u), v) - p.Y);
                        if (RailTunnelView.DrawnHeight(p.X, p.Z) is { } dh) drawn = MathF.Max(drawn, dh - p.Y);
                    }
                    return (n, g.Pos, most, drawn);
                }).ToList();
                return (null, $"{over.Count} open pieces, {over.Count(o => o.most > 0f)} under ground: " + string.Join(" ", over.Select(o => $"{o.n}@{o.Pos.X:0},{o.Pos.Z:0}={o.most.ToString("0.0", Inv)}/{o.drawn.ToString("0.0", Inv)}")));
            }
            case "panel" when Testing:   // 0.30.0 (tests/headless/build_take.py): open or fold the panel, and where its buttons are
                if (a.Count > 1 && a[1] is "open" or "fold") AirUi.Dock?.Fold(a[1] == "fold");
                return (null, AirUi.Dock?.Buttons() ?? "no panel");
            case "testfloor" when Testing && a.Count >= 2 && Num(a[1]) is { } trial: ShipShow.Trial = (int)trial; return (null, $"deck shape {(int)trial}");
            case "testground" when Testing && a.Count >= 4 && Num(a[1]) is { } gx && Num(a[2]) is { } gz && Num(a[3]) is { } gy:   // what the walking map says there
                return (new PlaneCommand("ground") { Tick = due, Aim = new((float)gx, (float)gy, (float)gz) }, "queued: see the log");
            case "testaloft" when Testing && a.Count >= 2 && Num(a[1]) is { } up:   // bomb_take.py: the first craft this high over the ground
                return (new PlaneCommand("aloft", view?.Planes is [var high, ..] ? high.Id : 0) { Tick = due, Speed = (float)up }, view?.Planes.Length > 0 ? "queued" : "no aircraft");
            case "testkey" when Testing && a.Count >= 2 && Enum.TryParse<global::Meitou.Game.Host.Input.Key>(a[1], true, out var pressed):   // the channel has no key presses
                FlightView.LetGo();
                return (null, FlightView.TakeKey(pressed, false, false, false) ? $"{pressed}: the plane's" : $"{pressed}: not the plane's");
            case "testlook" when Testing && a.Count >= 3 && Num(a[1]) is { } round && Num(a[2]) is { } over:   // spider_take.py: the craft from all sides (degrees)
                FlightView.LookTo((float)round * MathF.PI / 180, (float)over * MathF.PI / 180);
                return (null, "looking round");
            case "testcircuit" when Testing: return (new PlaneCommand("circuit", view?.Planes is [var own, ..] ? own.Id : 0) { Tick = due }, view?.Planes.Length > 0 ? "queued: it flies a circuit from the carrier" : "no aircraft");
            case "testunlock" when Testing:   // Prototype Harpoon Turrets, the research the turret comes with
                return (new DebugResearch(DebugResearchAction.Unlock, "3002-gamedata.base") { Tick = due }, "queued");
            case "testput" when Testing && a.Count >= 5 && Id(a[1]) is { } put && Num(a[2]) is { } tpx && Num(a[3]) is { } tpy && Num(a[4]) is { } tpz:
                return (new DebugTeleport([put], new Vector3(tpx, tpy, tpz)) { Tick = due }, "queued");
            case "testman" when Testing && a.Count >= 3 && Id(a[1]) is { } man:   // what a right click on the turret sends
                return (new global::Meitou.Simulation.Production.UseTurretOrder([man], a[2]) { Tick = due }, "queued");
            case "testcage" when Testing && a.Count >= 2 && Id(a[1]) is { } caged:
                return (new MountCommand("testcage", 0, Gunner: caged) { Tick = due }, "queued");
            case "fly" when a.Count >= 3 && a[2] == "off" && Id(a[1]) is { } off:
                return (new FlierCommand(off, false) { Tick = due }, "queued");
            case "fly" when a.Count >= 2 && Id(a[1]) is { } id:
                return (new FlierCommand(id, true, M(a, 2, 30), M(a, 3, 40), Speed(a, 4, 9)) { Tick = due }, "queued");
            case "missile" when a.Count >= 2 && Aim(a[1]) is { } t:
                return (new MissileCommand(null, t) { Tick = due }, "queued");
            case "flak" when a.Count >= 2 && Aim(a[1]) is { } t2:
                return (new ShellCommand(null, t2, null, false, true) { Tick = due }, "queued");
            case "catapult" when a.Count >= 3 && Num(a[1]) is { } x && Num(a[2]) is { } z:
                return (new ShellCommand(null, null, new Vector3(x * 10, float.NaN, z * 10), a.Count < 4 || a[3] != "low", false) { Tick = due }, "queued");
            case "catapult" when a.Count < 3 || Num(a[1]) is null || Num(a[2]) is null:
                return (null, "air gun catapult : place a catapult (then right-click it, Man the gun, Choose a spot); air catapult <x> <z> [low] : a direct shot at that spot, in metres");
            case "blastnear" when a.Count >= 7 && Id(a[1]) is { } n && Num(a[2]) is { } dx && Num(a[3]) is { } dy && Num(a[4]) is { } dz
                                  && Num(a[5]) is { } r && Num(a[6]) is { } dmg && r > 0 && dmg >= 0:
                return (new BlastCommand(n, new Vector3(dx, dy, dz) * 10, r * 10, dmg) { Tick = due }, "queued");
            case "mount" when a.Count >= 3 && Num(a[1]) is { } mx && Num(a[2]) is { } mz:
                return (new MountCommand("place", 0, new Vector3(mx * 10, float.NaN, mz * 10), (a.Count > 3 && Num(a[3]) is { } deg ? deg : 0) * MathF.PI / 180)
                {
                    Tick = due, Kind = a.Count > 4 ? KindOf(a[4]) : GunKind.Flak,
                }, "queued");
            case "man" when a.Count >= 3 && int.TryParse(a[1], NumberStyles.Integer, Inv, out int mm) && mm > 0 && Id(a[2]) is { } gunner:
                return (new MountCommand("man", mm, Gunner: gunner) { Tick = due }, "queued");
            case "job" when a.Count >= 3 && int.TryParse(a[1], NumberStyles.Integer, Inv, out int jm) && jm > 0 && Id(a[2]) is { } crew:   // 0.44.0
                return (new MountCommand("job", jm, Gunner: crew) { Tick = due }, "queued");
            case "spot" when a.Count >= 3 && int.TryParse(a[1], NumberStyles.Integer, Inv, out int sm) && sm > 0 && a[2] == "off":
                return (new MountCommand("unspot", sm) { Tick = due }, "queued");
            case "spot" when a.Count >= 4 && int.TryParse(a[1], NumberStyles.Integer, Inv, out int sm2) && sm2 > 0 && Num(a[2]) is { } sx && Num(a[3]) is { } sz:
                return (new MountCommand("spot", sm2, new Vector3(sx * 10, float.NaN, sz * 10)) { Tick = due }, "queued");
            case "leave" when a.Count >= 2 && int.TryParse(a[1], NumberStyles.Integer, Inv, out int ml) && ml > 0:
                return (new MountCommand("leave", ml) { Tick = due }, "queued");
            case "ied" when a.Count >= 3 && Num(a[1]) is { } ix && Num(a[2]) is { } iz:
            {
                var (kind, timer) = a.Count > 3 && a[3] == "timer" ? (Trigger.Timer, a.Count > 4 && Num(a[4]) is { } sec ? sec : 10f)
                    : a.Count > 3 && a[3] == "command" ? (Trigger.Command, 0f) : (Trigger.Pressure, 0f);
                return (new ChargeCommand("plant", 0, new Vector3(ix * 10, float.NaN, iz * 10), kind, timer, By(a)) { Tick = due }, "queued");
            }
            case "mine" when a.Count >= 3 && Num(a[1]) is { } nx && Num(a[2]) is { } nz:
                return (new ChargeCommand("plant", 0, new Vector3(nx * 10, float.NaN, nz * 10), Trigger.Pressure, 0, By(a), true) { Tick = due }, "queued");
            case "minefield" when a.Count >= 5 && Num(a[1]) is { } x1 && Num(a[2]) is { } z1 && Num(a[3]) is { } x2 && Num(a[4]) is { } z2:
                return (new ChargeCommand("minefield", 0, new Vector3(x1 * 10, 0, z1 * 10), Trigger.Pressure, 0, By(a), true)
                {
                    Tick = due, To = new Vector3(x2 * 10, 0, z2 * 10),
                    Rows = a.Count > 5 && int.TryParse(a[5], NumberStyles.Integer, Inv, out int rows) ? rows : 4,
                    Spacing = (a.Count > 6 && Num(a[6]) is { } sp && sp > 0 ? sp : 3f) * 10,
                }, "queued");
            case "strap" when a.Count >= 2 && Id(a[1]) is { } beast:
            {
                var kind = a.Count > 2 && a[2] == "proximity" ? Trigger.Proximity : a.Count > 2 && a[2] == "timer" ? Trigger.Timer : Trigger.Command;
                float secs = kind == Trigger.Timer && a.Count > 3 && Num(a[3]) is { } sec ? sec : 20f;
                return (new ChargeCommand("strap", 0, default, kind, secs, By(a)) { Tick = due, Carrier = beast }, "queued");
            }
            case "silo" when a.Count >= 3 && Num(a[1]) is { } sx && Num(a[2]) is { } sz:   // 0.17.0: place a missile silo (metres, as mount)
                return (new SiloCommand("place", 0, new Vector3(sx * 10f, float.NaN, sz * 10f), 0f, Placer: By(a)) { Tick = due }, "queued");
            case "fracture":
            {
                if (a.Count >= 2 && a[1].Equals("clear", StringComparison.OrdinalIgnoreCase))
                    return (new FractureCommand("clear") { Tick = due }, "queued");
                bool isBlast = a.Count >= 2 && a[1].Equals("blast", StringComparison.OrdinalIgnoreCase);
                int off = isBlast || (a.Count >= 2 && a[1].Equals("spawn", StringComparison.OrdinalIgnoreCase)) ? 2 : 1;
                var at = a.Count >= off + 2 && Num(a[off]) is { } fx && Num(a[off + 1]) is { } fz
                    ? new Vector3(fx * 10f, float.NaN, fz * 10f)
                    : new Vector3(0f, float.NaN, 0f);
                string kit = isBlast && a.Count >= off + 3 ? a[off + 2] : (isBlast ? "watchtower" : "");
                return (new FractureCommand(isBlast ? "blast" : "spawn", at, 0f, kit) { Tick = due },
                    isBlast ? $"queued Blast {kit} fracture structure" : "queued destructible Voronoi bastion");
            }
            case "skirmish":
            {
                if (a.Count >= 2 && a[1].Equals("clear", StringComparison.OrdinalIgnoreCase))
                    return (new SkirmishCommand("clear") { Tick = due }, "queued");
                bool heavy = a.Any(x => x.Equals("heavy", StringComparison.OrdinalIgnoreCase));
                var nums = a.Skip(1).Where(x => !x.Equals("heavy", StringComparison.OrdinalIgnoreCase)).ToList();
                var at = nums.Count >= 2 && Num(nums[0]) is { } skx && Num(nums[1]) is { } skz
                    ? new Vector3(skx * 10f, float.NaN, skz * 10f)
                    : new Vector3(0f, float.NaN, 0f);
                return (new SkirmishCommand("start", at, 0f, heavy) { Tick = due }, heavy ? "queued heavy UC vs HN skirmish" : "queued UC vs HN skirmish");
            }
            case "rail" when a.Count >= 2 && (a[1] == "loop" || a[1] == "tunnel"):
            {
                var at = a.Count >= 4 && Num(a[2]) is { } rx && Num(a[3]) is { } rz ? new Vector3(rx * 10f, float.NaN, rz * 10f) : new Vector3(0f, float.NaN, 0f);
                return (new RailCommand(a[1] == "tunnel" ? "tunnel_loop" : "demo_loop", at) { Tick = due }, "queued");
            }
            case "rail" when a.Count >= 4 && a[1] == "node" && Num(a[2]) is { } rnx && Num(a[3]) is { } rnz:
                return (new RailCommand("add_node", new Vector3(rnx * 10f, float.NaN, rnz * 10f)) { Tick = due }, "queued");
            case "rail" when a.Count >= 2 && a[1] is "train" or "reverse" or "stop" or "start" or "board" or "repair" or "clear":
                return (new RailCommand(a[1] == "train" ? "spawn_train" : a[1]) { Tick = due }, "queued");
            case "rpg" when a.Count >= 3 && Num(a[1]) is { } rx && Num(a[2]) is { } rz:
                return (new RpgCommand(new Vector3(rx * 10f, float.NaN, rz * 10f)) { Tick = due }, "queued");
            case "wp" when a.Count >= 2 && a[1] == "clear":
                return (new WpCommand("clear") { Tick = due }, "queued");
            case "wp" when a.Count >= 3 && Num(a[1]) is { } wpx && Num(a[2]) is { } wpz:   // air wp <x_m> <z_m>: a white phosphorus burst over that spot
                return (new WpCommand("burst", new Vector3(wpx * 10f, 0f, wpz * 10f)) { Tick = due }, "queued");
            case "smoke" when a.Count >= 2 && a[1] == "clear":
                return (new SmokeCommand("clear") { Tick = due }, "queued");
            case "smoke" when a.Count >= 4 && Num(a[2]) is { } sx && Num(a[3]) is { } sz:
            {
                byte scol = a[1].Equals("red", StringComparison.OrdinalIgnoreCase) ? (byte)1
                          : a[1].Equals("green", StringComparison.OrdinalIgnoreCase) ? (byte)2 : (byte)0;
                return (new SmokeCommand("throw", new Vector3(sx * 10f, float.NaN, sz * 10f), scol) { Tick = due }, "queued");
            }
            case "behemoth" when a.Count >= 2 && a[1].Equals("assault", StringComparison.OrdinalIgnoreCase):
            {
                string? town = a.Count >= 3 ? string.Join(" ", a.Skip(2)) : null;
                return (new BehemothCommand("assault", 0, default, BehemothRig.ScaleIronGiant, Town: town) { Tick = due },
                    town is null ? "queued 2x Stobe assault on nearest Holy Nation city" : $"queued 2x Stobe assault on {town}");
            }
            case "behemoth" when a.Count >= 2 && a[1] == "spawn" && a.Count >= 4 && Num(a[2]) is { } bx && Num(a[3]) is { } bz:
            {
                float bsc = BehemothRig.ScaleIronGiant;
                bool cyl = false;
                float face = 0f;
                for (int i = 4; i < a.Count; i++)
                {
                    if (a[i].StartsWith("yaw") && Num(a[i][3..]) is { } turned) face = turned * MathF.PI / 180f;
                    else if (a[i] == "iron") bsc = BehemothRig.ScaleIronGiant;
                    else if (a[i] == "titan") bsc = BehemothRig.ScaleTitan;
                    else if (a[i] == "canon") bsc = BehemothRig.ScaleCanon;
                    else if (a[i] == "cyl") cyl = true;
                    else if (Num(a[i]) is { } sc && sc > 0f) bsc = sc;
                }
                return (new BehemothCommand("spawn", 0, new Vector3(bx * 10f, float.NaN, bz * 10f), bsc, cyl, face) { Tick = due }, "queued");
            }
            case "behemoth" when a.Count >= 4 && a[1] == "walk" && Num(a[2]) is { } wx && Num(a[3]) is { } wz:
                return (new BehemothCommand("walk", a.Count >= 5 && int.TryParse(a[4], NumberStyles.Integer, Inv, out int wid) ? wid : 0, new Vector3(wx * 10f, float.NaN, wz * 10f)) { Tick = due }, "queued");
            case "behemoth" when a.Count >= 2 && a[1] == "follow":
            {
                var who = a.Count >= 3 && Id(a[2]) is { } fid ? fid : CharacterId.None;
                int bid = a.Count >= 4 && int.TryParse(a[3], NumberStyles.Integer, Inv, out int bfid) ? bfid
                        : a.Count >= 3 && who.IsNone && int.TryParse(a[2], NumberStyles.Integer, Inv, out int bfid2) ? bfid2 : 0;
                return (new BehemothCommand("follow", bid, Target: who) { Tick = due }, "queued");
            }
            case "behemoth" when a.Count >= 2 && a[1] == "fly":
            {
                float alt = 2200f;
                int bid = 0;
                if (a.Count >= 3 && Num(a[2]) is { } altM && altM > 0f)
                {
                    alt = altM * 10f;
                    if (a.Count >= 4 && int.TryParse(a[3], NumberStyles.Integer, Inv, out int fbid)) bid = fbid;
                }
                return (new BehemothCommand("fly", bid, Altitude: alt) { Tick = due }, "queued");
            }
            case "behemoth" when a.Count >= 2 && a[1] == "boost":
                return (new BehemothCommand("boost", a.Count >= 3 && int.TryParse(a[2], NumberStyles.Integer, Inv, out int bstId) ? bstId : 0) { Tick = due }, "queued");
            case "behemoth" when a.Count >= 2 && a[1] == "armguns":
                return (new BehemothCommand("armguns", a.Count >= 3 && int.TryParse(a[2], NumberStyles.Integer, Inv, out int agId) ? agId : 0) { Tick = due }, "queued");
            case "behemoth" when a.Count >= 2 && a[1] == "auto":
                return (new BehemothCommand("auto", a.Count >= 3 && int.TryParse(a[2], NumberStyles.Integer, Inv, out int autoId) ? autoId : 0) { Tick = due }, "queued");
            case "behemoth" when a.Count >= 2 && a[1] == "faction":
            {
                int fbid = 0, fid = -1;
                var who = CharacterId.None;
                for (int i = 2; i < a.Count; i++)
                {
                    if (a[i].Equals("rogue", StringComparison.OrdinalIgnoreCase)) fid = -2;
                    else if (Id(a[i]) is { } cid) who = cid;
                    else if (int.TryParse(a[i], NumberStyles.Integer, Inv, out int n))
                    {
                        if (fbid == 0 && a.Count >= 4 && i == 2) fbid = n;
                        else fid = n;
                    }
                }
                return (new BehemothCommand("faction", fbid, Target: who, Faction: fid) { Tick = due }, "queued");
            }
            case "behemoth" when a.Count >= 2 && a[1] is "duel" or "rival":
            {
                float dsc = BehemothRig.ScaleIronGiant;
                if (a.Count >= 3)
                {
                    if (a[2] == "titan") dsc = BehemothRig.ScaleTitan;
                    else if (a[2] == "canon") dsc = BehemothRig.ScaleCanon;
                }
                return (new BehemothCommand(a[1] == "rival" ? "spawn_rival" : "duel", 0, new Vector3(float.NaN, float.NaN, float.NaN), dsc) { Tick = due }, "queued");
            }
            case "behemoth" when a.Count >= 2 && a[1] == "land":
                return (new BehemothCommand("land", a.Count >= 3 && int.TryParse(a[2], NumberStyles.Integer, Inv, out int lid) ? lid : 0) { Tick = due }, "queued");
            case "behemoth" when a.Count >= 2 && a[1] is "kneel" or "stand" or "sit" or "power" or "stomp" or "sweep" or "slam" or "wow" or "roar" or "flourish":
                return (new BehemothCommand(a[1] == "roar" ? "wow" : a[1], a.Count >= 3 && int.TryParse(a[2], NumberStyles.Integer, Inv, out int aid) ? aid : 0) { Tick = due }, "queued");
            case "behemoth" when a.Count >= 2 && a[1] == "mount":
            {
                var who = a.Count >= 3 && Id(a[2]) is { } mid ? mid : CharacterId.None;
                int bid = a.Count >= 4 && int.TryParse(a[3], NumberStyles.Integer, Inv, out int bmid) ? bmid
                        : a.Count >= 3 && who.IsNone && int.TryParse(a[2], NumberStyles.Integer, Inv, out int bmid2) ? bmid2 : 0;
                return (new BehemothCommand("mount", bid, Target: who) { Tick = due }, "queued");
            }
            case "behemoth" when a.Count >= 2 && a[1] == "dismount":
                return (new BehemothCommand("dismount", a.Count >= 3 && int.TryParse(a[2], NumberStyles.Integer, Inv, out int dmid) ? dmid : 0) { Tick = due }, "queued");
            case "behemoth" when a.Count >= 4 && a[1] == "drive" && Num(a[2]) is { } dfwd && Num(a[3]) is { } dturn:
                return (new BehemothCommand("drive", a.Count >= 5 && int.TryParse(a[4], NumberStyles.Integer, Inv, out int drid) ? drid : 0, Forward: dfwd, Turn: dturn) { Tick = due }, "queued");
            case "behemoth" when a.Count >= 2 && a[1] is "fire" or "wp" or "strike" or "laser" or "palm" or "field" or "flak":
            {
                Vector3 aim = default;
                int fid = 0;
                string? town = null;
                if (a.Count >= 4 && Num(a[2]) is { } fxm && Num(a[3]) is { } fzm)
                {
                    aim = new Vector3(fxm * 10f, float.NaN, fzm * 10f);
                    if (a.Count >= 5 && int.TryParse(a[4], NumberStyles.Integer, Inv, out int fbid)) fid = fbid;
                }
                else if (a.Count >= 3 && int.TryParse(a[2], NumberStyles.Integer, Inv, out int fbid2))
                {
                    fid = fbid2;
                }
                else if (a.Count >= 3)
                {
                    // Town name target! e.g. "air behemoth strike Stack" or "air behemoth strike Blister Hill"
                    town = string.Join(' ', a.Skip(2));
                }
                return (new BehemothCommand(a[1], fid, aim, Town: town) { Tick = due }, "queued");
            }
            case "behemoth" when a.Count >= 2 && a[1] == "stop":
                return (new BehemothCommand("stop", a.Count >= 3 && int.TryParse(a[2], NumberStyles.Integer, Inv, out int sid) ? sid : 0) { Tick = due }, "queued");
            case "behemoth" when a.Count >= 2 && a[1] == "detonate":
                return (new BehemothCommand("detonate", a.Count >= 3 && int.TryParse(a[2], NumberStyles.Integer, Inv, out int did) ? did : 0) { Tick = due }, "queued");
            case "behemoth" when a.Count >= 2 && a[1] == "roam":   // 2026-12-28: roam now [town] | roam leave | roam
                if (a.Count >= 3 && a[2] is "now" or "leave")
                    return (new BehemothCommand("roam", a[2] == "leave" ? 1 : 0, Town: a.Count > 3 ? string.Join(' ', a.Skip(3)) : null) { Tick = due }, "queued");
                return (null, view?.Roam is not { } ro ? "roaming behemoth: off" : ro.Phase < RoamPhase.March ? $"roaming behemoth: {ro.Phase}, next visit in {ro.NextHours.ToString("0.0", Inv)} h, health {(ro.Share * 100).ToString("0", Inv)}%"
                    : string.Create(Inv, $"roaming behemoth: {ro.Phase} {ro.Town} at {ro.At.X / 10:0} {ro.At.Z / 10:0} m, {Vector3.Distance(ro.At, ro.TownAt) / 10:0} m from the town, {ro.Minutes:0.0} min, health {ro.Share * 100:0}%"));
            case "behemoth" when a.Count >= 2 && a[1] == "clear":
                return (new BehemothCommand("clear") { Tick = due }, "queued");
            case "behemoth":
                return (null, "air behemoth roam [now [Town]|leave] | spawn <x> <z> [iron|titan|canon|cyl] [yaw<degrees>] | walk <x> <z> | follow | mount | dismount | drive <fwd> <turn> | fly [alt_m] | land | kneel | stand | stomp | sweep | slam | wow | flourish | fire [x z] | strike <Town|x z> | laser [Town|x z] | palm [x z] | stop | detonate | clear");
            case "eye" when a.Count >= 2 && a[1] is "clear" or "cancel":
                return (new EyeCommand("clear") { Tick = due }, "queued");
            case "eye" when a.Count >= 2 && OrbitalEye.TryParseKind(a[1], out var eyeKind):
            {
                Vector3 aim = default;
                string? town = null;
                if (a.Count >= 4 && Num(a[2]) is { } ex && Num(a[3]) is { } ez)
                    aim = new Vector3(ex * 10f, float.NaN, ez * 10f);
                else if (a.Count >= 3)
                    town = string.Join(' ', a.Skip(2));
                else
                    return (null, "air eye laser|precision|barrage|mirv|gas <Town|x z> | clear");
                return (new EyeCommand("call", eyeKind, aim, Town: town) { Tick = due }, $"queued {OrbitalEye.Name(eyeKind)}");
            }
            case "eye":
                return (null, "air eye laser|precision|barrage|mirv|gas <Town|x z> | clear");
            case "launch" when a.Count >= 4 && int.TryParse(a[1], NumberStyles.Integer, Inv, out int ls) && Num(a[2]) is { } lx && Num(a[3]) is { } lz:
            {
                int mid = MissileApi.Launch(ls, new Vector3(lx * 10f, 0, lz * 10f));
                return (null, mid > 0 ? $"missile {mid} launching from silo {ls}" : MissileApi.CanLaunch(ls, new Vector3(lx * 10f, 0, lz * 10f), out var why) ? "refused" : "refused: " + why);
            }
            // 2026-12-27 (dev, the headless proofs): what is in <who>'s hands, watched as WASD does; "load": the Reload button's ask; "fire x y z": a press from the hip
            case "hands" when a.Count >= 6 && Id(a[1]) is { } hip && a[2] == "fire" && Num(a[3]) is { } hx && Num(a[4]) is { } hy && Num(a[5]) is { } hz:
                return (null, FoundryApi.CarbineFire(hip, new Vector3(hx, hy, hz), false) ? "fire asked" : "refused (reloading, cycling or too many asks)");
            case "hands" when a.Count >= 3 && Id(a[1]) is { } loader && a[2] == "load":
                return (null, FoundryApi.CarbineReload(loader) ? "reload asked" : "refused");
            case "hands" when a.Count >= 2 && Id(a[1]) is { } armed:
            {
                FoundryApi.CarbineWatch(armed, false);
                string state = FoundryApi.CarbineState(armed, out int rounds, out int magazine, out float reload, out float cycle, out bool noAmmo)
                    ? string.Create(Inv, $"rounds {rounds}/{magazine} reload {reload:0.00} cycle {cycle:0.00} no_ammo {noAmmo}") : "no gun up";
                string pair = view?.Pistols.Where(p => p.Id == armed).Select(p => string.Create(Inv, $"pistols right {p.Right} left {p.Left} loads {p.Loads} raised {p.Raised} rides {p.Rides} drives {p.One} yaw {p.Yaw:0.000}")).FirstOrDefault() ?? "pistols away";
                return (null, $"hands: {state}; {pair}; switch {(Pistols.On ? "on" : "off")}");
            }
            case "carbine" when a.Count >= 5 && Id(a[1]) is { } shooter && Num(a[2]) is { } cx && Num(a[3]) is { } cy && Num(a[4]) is { } cz:
                // 0.17.39 (dev, the headless proofs): <shooter> fires the Scrap Carbine down the sights at the point (u), as WASD's CarbineFire
                return (null, FoundryApi.CarbineFire(shooter, new Vector3(cx, cy, cz), true) ? "fire asked" : "refused (reloading, cycling or too many asks)");
            case "vest" when a.Count >= 2 && Id(a[1]) is { } wearer:   // 0.16.0: set off the IED vest a character wears
                return (new ChargeCommand("vest") { Tick = due, Carrier = wearer }, "queued");
            case "detonate":
                return (new ChargeCommand("detonate", a.Count > 1 && int.TryParse(a[1], NumberStyles.Integer, Inv, out int dn) && dn > 0 ? dn : 0) { Tick = due }, "queued");
            case "disarm" when a.Count >= 2 && int.TryParse(a[1], NumberStyles.Integer, Inv, out int dd) && dd > 0:
                return (new ChargeCommand("disarm", dd) { Tick = due }, "queued");
            case "hp" when a.Count >= 2 && Id(a[1]) is { } h:
                return (new ReportCommand(h) { Tick = due }, "queued (read it with: air status)");
            case "status":
                return (null, view is null ? "no air view yet" : $"tick {view.Tick}: {view.Dots.Length} in flight, {view.Flier}, mounts: "
                    + string.Join("; ", view.Mounts.Select(m => $"{m.Id} gunner c:{m.Gunner.Slot}.{m.Gunner.Generation} target '{m.Target}' fired {m.Fired} chance {m.Chance:0.00}"))
                    + $"; charges: {view.Charges.Count(c => !c.Mine)} IEDs, {view.Charges.Count(c => c.Mine)} mines"
                    + "\n" + string.Join("\n", view.Report));
            case "guns":   // 0.46.2: "air status" is the admin's line in the game, so the guns had no way to be read one by one
                return (null, view is null ? "no air view yet" : view.Mounts.Length == 0 ? "no guns" : string.Join("\n", view.Mounts.Select(m =>
                    string.Create(Inv, $"gun {m.Id} {Mounts.Name(m.Kind)} gunner {(m.Gunner.IsNone ? "none" : $"c:{m.Gunner.Slot}.{m.Gunner.Generation}")} target '{m.Target}' fired {m.Fired} reload {m.Reload:0.0}"))));
            case "cam" when a.Count >= 2 && ShellCamCore.Parse(a[1]) is { } mode:
                ShellCamCore.Mode = mode;
                return (null, "shell camera: " + ShellCamCore.Describe(mode));
            case "cam":
                return (null, "shell camera: " + ShellCamCore.Describe(ShellCamCore.Mode) + " (air cam off|big|all)");
            case "rad" when a.Count >= 3 && a[1] == "age" && int.TryParse(a[2], NumberStyles.Integer, Inv, out int older):   // 0.33.0, test only
                return (new ChargeCommand("radage", older) { Tick = tick + 1 }, $"every radiation zone {older} game hours older");
            case "rad":
                return (null, view is null ? "no air view yet" : $"radiation {(view.RadiationDays < 0 ? "off" : $"on, {view.RadiationDays} day(s) of hot ground")}, {view.Radiation.Length} zone(s)" + string.Concat(view.Radiation.Select(z =>
                    string.Create(Inv, $"\n  {z.Id} at ({z.At.X / 10:0}, {z.At.Z / 10:0}) m, age {z.Age:0} s, haze {RadRule.Haze(z.Age, 0, 0):0.00}, ground {RadRule.Ground(z.Age, z.Days, 0, 0):0.00} over {RadRule.GroundReach(z.Age, z.Days) / 10:0} m"))));
            case "counters":
                return (null, Counters.All(a.Count > 1 ? a[1] : ""));
        }
        return (null, "unknown or incomplete: " + string.Join(' ', a) + "\nusage: " + Usage);
    }

    /// <summary>
    /// The in-play shorthands, turned into the full words Parse takes (null: nothing to run; <paramref name="note"/> says why or what was
    /// picked). For a player in the real game, with no map coordinates or character ids to hand:
    ///   air mount [yaw deg]        a flak gun where the camera looks (its target on the ground)
    ///   air gun field|howitzer|catapult|flak [yaw deg]   that gun where the camera looks
    ///   air man                    the first selected character mans the nearest gun to the camera target
    ///   air fly near [r h speed]   the nearest character to the camera target outside the player's factions becomes the test flier
    ///   air missile|flak near      a shot at that character
    ///   air spot [gun] | air spot off   a field gun or howitzer shells where the camera looks, until "off" (the gun: the one given, the
    ///                              selected character's, or the only one)
    ///   air strap [command|proximity|timer s]   an IED on your animal nearest the camera target
    ///   air ied|mine [kind]        at the camera target, planted by the first selected character (named for the blast)
    /// </summary>
    public static IReadOnlyList<string>? InPlay(IReadOnlyList<string> a, Vector3 target, WorldSnapshot? snap, IReadOnlyList<CharacterId> selected,
        out string? note)
    {
        note = null;
        string X() => (target.X / 10).ToString("0.0", Inv);
        string Z() => (target.Z / 10).ToString("0.0", Inv);
        string Who(CharacterId id) => $"c:{id.Slot}.{id.Generation}";
        if (a.Count == 0) return a;
        switch (a[0])
        {
            case "fracture" when a.Count == 1 || (a.Count == 2 && a[1].Equals("spawn", StringComparison.OrdinalIgnoreCase)):
                note = "destructible 16-chunk Voronoi bastion where the camera looks";
                return ["fracture", "spawn", X(), Z()];
            case "skirmish" when a.Count == 1:
                note = "UC vs HN mechanized skirmish where the camera looks";
                return ["skirmish", X(), Z()];
            case "skirmish" when a.Count == 2 && a[1].Equals("heavy", StringComparison.OrdinalIgnoreCase):
                note = "heavy UC vs HN skirmish (+Behemoths) where the camera looks";
                return ["skirmish", "heavy", X(), Z()];
            case "mount" when a.Count <= 2 && (a.Count == 1 || Num(a[1]) is not null):
                note = "a flak gun where the camera looks";
                return ["mount", X(), Z(), a.Count == 2 ? a[1] : "0"];
            case "gun" when a.Count is 2 or 3 && (a.Count == 2 || Num(a[2]) is not null):
                note = $"a {(KindOf(a[1]) == GunKind.Flak ? "flak gun" : Mounts.Name(KindOf(a[1])))} where the camera looks";
                return ["mount", X(), Z(), a.Count == 3 ? a[2] : "0", a[1]];
            case "man" when a.Count == 1:
            {
                if (selected.Count == 0) { note = "select the character who should man the gun first"; return null; }
                var view = snap?.Extra<AirView>();
                var gun = view?.Mounts.OrderBy(m => Vector3.DistanceSquared(m.At, target)).FirstOrDefault();
                if (gun is not { Id: > 0 } g) { note = "no flak gun yet: place one with  air mount"; return null; }
                note = $"{Who(selected[0])} mans flak gun {g.Id}";
                return ["man", g.Id.ToString(Inv), Who(selected[0])];
            }
            case "fly" or "missile" or "flak" when a.Count >= 2 && a[1] == "near":
            {
                if (Nearest(snap, target) is not { } t) { note = "no character outside your factions near the camera target"; return null; }
                note = $"target {t.Name} ({Who(t.Id)})";
                var rest = new List<string> { a[0], Who(t.Id) };
                rest.AddRange(a.Skip(2));
                return rest;
            }
            case "spot" when a.Count <= 2 && (a.Count == 1 || a[1] == "off" || int.TryParse(a[1], out _)):
            {
                // the gun: the one given, else the one the selected character mans, else the only artillery piece
                var view = snap?.Extra<AirView>();
                var guns = view?.Mounts.Where(m => m.Kind != GunKind.Flak).ToArray() ?? [];
                int id = a.Count == 2 && int.TryParse(a[1], out int given) ? given
                    : guns.FirstOrDefault(m => selected.Count > 0 && m.Gunner == selected[0]).Id is int mine && mine > 0 ? mine
                    : guns.Length == 1 ? guns[0].Id : 0;
                if (id == 0) { note = guns.Length == 0 ? "no field gun or howitzer yet: place one with  air gun howitzer" : "which gun? select its gunner, or  air spot <gun>"; return null; }
                if (a.Count == 2 && a[1] == "off") { note = $"gun {id} ceases fire at its spot"; return ["spot", id.ToString(Inv), "off"]; }
                note = $"gun {id} shells where the camera looks";
                return ["spot", id.ToString(Inv), X(), Z()];
            }
            case "strap" when a.Count < 2 || Id(a[1]) is null:
            {
                // your animal nearest the camera target (the game's animal flag, a player character's faction)
                if (snap is null) { note = "no world yet"; return null; }
                var mine = snap.Characters.Where(c => c.IsPlayer).Select(c => c.Faction).ToHashSet();
                var beast = snap.Characters.Where(c => c.Animal && mine.Contains(c.Faction)).OrderBy(c => Vector3.DistanceSquared(c.Position, target)).FirstOrDefault();
                if (beast is null) { note = "none of your animals near the camera target"; return null; }
                note = $"an IED strapped to {beast.Name} ({Who(beast.Id)})";
                var rest = new List<string> { "strap", Who(beast.Id) };
                rest.AddRange(a.Skip(1));
                if (selected.Count > 0) rest.AddRange(["by", Who(selected[0])]);
                return rest;
            }
            case "ied" or "mine" when a.Count <= 3 && (a.Count < 2 || Num(a[1]) is null):
            {
                var rest = new List<string> { a[0], X(), Z() };
                rest.AddRange(a.Skip(1));
                if (selected.Count > 0) rest.AddRange(["by", Who(selected[0])]);
                note = $"{a[0]} where the camera looks{(selected.Count > 0 ? ", planted by " + Who(selected[0]) : "")}";
                return rest;
            }
        }
        return a;
    }

    /// <summary>The living character nearest <paramref name="p"/> that is not of any player character's faction.</summary>
    static CharacterSnapshot? Nearest(WorldSnapshot? snap, Vector3 p)
    {
        if (snap is null) return null;
        var mine = snap.Characters.Where(c => c.IsPlayer).Select(c => c.Faction).ToHashSet();
        return snap.Characters.Where(c => !c.IsPlayer && !mine.Contains(c.Faction)).OrderBy(c => Vector3.DistanceSquared(c.Position, p)).FirstOrDefault();
    }

    /// <summary>"c:12.3" or "12.3" -> CharacterId; null when not one.</summary>
    public static CharacterId? Id(string s)
    {
        if (s.StartsWith("c:", StringComparison.Ordinal)) s = s[2..];
        var p = s.Split('.');
        return p.Length == 2 && int.TryParse(p[0], NumberStyles.Integer, Inv, out int slot) && int.TryParse(p[1], NumberStyles.Integer, Inv, out int gen)
               && slot >= 0 ? new CharacterId(slot, gen) : null;
    }

    /// <summary>A character (c:slot.gen), a carrier (carrier:ownerhex.number, or "flier" for this mod's test flier's carrier) or a VehicleFramework
    /// vehicle (v:id, as the framework's console "vehicles" lists them).</summary>
    public static AimAt? Aim(string s)
    {
        if (s == "flier") return AimAt.Of(Flier.Carrier);
        if (s.StartsWith("v:", StringComparison.Ordinal))
            return int.TryParse(s[2..], NumberStyles.Integer, Inv, out int vid) && vid > 0 ? AimAt.OfVehicle(vid) : null;
        if (s.StartsWith("carrier:", StringComparison.Ordinal))
        {
            var p = s[8..].Split('.');
            return p.Length == 2 && uint.TryParse(p[0], NumberStyles.HexNumber, Inv, out uint owner) && owner != 0
                   && int.TryParse(p[1], NumberStyles.Integer, Inv, out int num) ? AimAt.Of(new CarrierId(owner, num)) : null;
        }
        return Id(s) is { } id ? AimAt.Of(id) : null;
    }

    /// <summary>A gun's word: field, howitzer, anything else flak.</summary>
    static GunKind KindOf(string w) => w switch { "field" => GunKind.Field, "howitzer" or "how" => GunKind.Howitzer, "catapult" or "cat" => GunKind.Catapult, "trebuchet" or "treb" => GunKind.Trebuchet, "rocket" or "rack" => GunKind.Rocket, _ => GunKind.Flak };

    /// <summary>"... by c:1.0" at the end of a line: the planter (named for the blast; a plate goes off under anyone); none otherwise.</summary>
    static CharacterId By(IReadOnlyList<string> a) => a.Count >= 2 && a[^2] == "by" && Id(a[^1]) is { } who ? who : CharacterId.None;

    static float? Num(string s) => float.TryParse(s, NumberStyles.Float, Inv, out float v) && float.IsFinite(v) && MathF.Abs(v) < 1e6f ? v : null;

    /// <summary>Argument i as a speed in m/s, as world units; 0 is allowed (the flier hovers: joint run 2026-12-04, where 0 fell back to 9 m/s).</summary>
    static float Speed(IReadOnlyList<string> a, int i, float metres) => (a.Count > i && Num(a[i]) is { } v && v >= 0 ? v : metres) * 10;

    /// <summary>Argument i in metres as world units (default when missing or not a positive number).</summary>
    static float M(IReadOnlyList<string> a, int i, float metres) => (a.Count > i && Num(a[i]) is { } v && v > 0 ? v : metres) * 10;
}
