// Stobe's Foundry by PZA: the aircraft as models: parts, seat, wheels, camera. Author: PZA. Licence: GPLv3 or later.
// 2026-12-25 (user: "add the Scrap Hawk next (add all them?)"). Flight figures: Core\Flight.cs (Crafts). Places are in the craft's own axes, world units
// (nose +Z, +Y up, left +X), from the models' notes (handoff assets\aircombat\planes-2026-12-25\kenshi\README.md). The clear cab glass of the last three
// is left out: Meitou draws a script material solid or cut out, never see-through.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>One craft: its console word, flight figures, how far the wheels or skid lie under the origin, the pilot's hip point, the propeller
/// (null: a jet), how close a blast must be (u) and how far the camera sits behind (u).</summary>
public sealed record Airframe(string Word, CraftSpec Spec, float Gear, Vector3 Seat, string? Propeller, Vector3 Hub, float Size, float Behind, string[] Parts)
{
    /// <summary>The guns, the health (flight plan section 12) and the boxes a round can hit.</summary>
    public required GunSet Guns { get; init; }
    public float Health { get; init; } = 100f;
    /// <summary>A propeller craft's engine, higher or lower than the recorded one (PZA's P-51, as it is on the SF51).</summary>
    public float EngineTone { get; init; } = 1f;
    /// <summary>Its cannon fires too fast to hear the shots: one roar while the trigger is down (user 2026-12-26: the A-10's). The sound only.</summary>
    public bool Roars { get; init; }
    /// <summary>It carries a dive siren (PlaneFeel.Siren).</summary>
    public bool Siren { get; init; }
    /// <summary>The same recording as what it was, the air whistling over a fast P-51 (PlaneFeel.AirWhistle), under the engine.</summary>
    public bool AirWhistle { get; init; }
    public required HitBox[] Boxes { get; init; }
    /// <summary>Two fans instead of one propeller: the left one's spin axis (its hub is Hub); the right one is its mirror place, the same mesh.</summary>
    public Vector3? FanAxis { get; init; }
    /// <summary>A bomber's bombs (null: none) and the gun in the tail, which fires by itself (every craft has one).</summary>
    public BombLoad? Bombs { get; init; }
    public RearGun? Rear { get; init; }
    /// <summary>Rockets under the wings (null: none).</summary>
    public RocketLoad? Rockets { get; init; }
    /// <summary>Its inside for the view from the seat (null: only the view from behind).</summary>
    public Cabin? Cabin { get; init; }
    /// <summary>A jump jet's jet pods: each mesh's origin is its joint (model axes, as Drop's meshes).</summary>
    public (string Mesh, Vector3 Joint)[] Pods { get; init; } = [];
    /// <summary>It can hover (Core\Hover.cs).</summary>
    public bool Hovers => Pods.Length > 0 || Heli is not null;
    /// <summary>A helicopter (Core\Heli.cs): it always hovers, its guns are a turret.</summary>
    public HeliKit? Heli { get; init; }
    /// <summary>A gun's muzzle in the craft's axes with the turret laid (fixed guns: as it is).</summary>
    public Vector3 Muzzle(Vector3 rest, float yaw, float pitch) => Heli is { } h ? h.Laid(rest + new Vector3(0, Drop, 0), yaw, pitch) - new Vector3(0, Drop, 0) : rest;
    /// <summary>The guns' middle line in the craft's axes.</summary>
    public (Vector3 From, Vector3 Dir) GunLine(float yaw, float pitch)
    {
        if (Heli is null) return GroundFire.Line(Guns);
        var from = Vector3.Zero;
        foreach (var m in Guns.Muzzles) from += Muzzle(m, yaw, pitch);
        return (from / Guns.Muzzles.Length, PZA.AirCombat.Meitou.Heli.Dir(yaw, pitch));
    }
    /// <summary>The pods straight back (wing flight); 0 blows down.</summary>
    public const float PodsBack = MathF.PI / 2;
    /// <summary>A pod's place in the model's axes at an angle.</summary>
    public static Matrix4x4 PodAt(Vector3 joint, float angle) => Matrix4x4.CreateRotationX(angle) * Matrix4x4.CreateTranslation(joint);
    WheelPart[]? _wheels;
    /// <summary>The wheels in parts, when they fold (Core\Wheels.cs); empty: they are one mesh and stay down.</summary>
    public WheelPart[] Folding => _wheels ??= Parts[^1] is var m && m.EndsWith("_wheels.mesh", StringComparison.Ordinal) && Wheels.Of.TryGetValue(m["pza_".Length..^"_wheels.mesh".Length], out var parts) ? parts : [];
    /// <summary>A second person's hip point (null: a one-seater).</summary>
    public Vector3? Second { get; init; }
    /// <summary>How far under the craft's origin (the body's middle line, what it turns about) the meshes' own origin lies (u); see OnGround.</summary>
    public float Drop { get; init; }
    /// <summary>A tail wheel: the main wheels' z, the tail wheel's height over them and its z, the craft level. Null: it stands level.</summary>
    public (float Main, float High, float Tail)? TailWheel { get; init; }
    /// <summary>Other console words for it (small letters and digits only).</summary>
    public string[] Aliases { get; init; } = [];
    /// <summary>How far above the craft the camera looks (u).</summary>
    public float Above { get; init; } = 32f;

    /// <summary>How far the nose stands up on the ground (rad).</summary>
    public float Stance => TailWheel is { } w ? MathF.Atan2(w.High, w.Main - w.Tail) : 0f;
    /// <summary>How far the origin moves so the main wheels stay on the ground with the nose up by <paramref name="nose"/> (u).</summary>
    public float Sink(float nose) => TailWheel is { } w ? Gear * (MathF.Cos(nose) - 1f) - w.Main * MathF.Sin(nose) : 0f;

    Vector3[]? _wing;
    /// <summary>A very wide craft's wings are tested against walls and ground too, at these places (the others: the body alone, as before).</summary>
    public Vector3[] Wing => _wing ??= Boxes[1].Half.X > 80f ? [.. new[] { -0.95f, -0.5f, 0.5f, 0.95f }.Select(s => new Vector3(s * Boxes[1].Half.X, Boxes[1].Centre.Y, Boxes[1].Centre.Z))] : [];
    float _reach;
    /// <summary>The farthest corner of its boxes from the origin (u).</summary>
    public float Reach => _reach > 0 ? _reach : _reach = Boxes.Max(b => (Vector3.Abs(b.Centre) + b.Half).Length());

    /// <summary>A craft written down in its model's own axes, whose origin lies on the ground under it: everything is moved so the craft turns about its
    /// body's middle, <paramref name="line"/> over the wheels' lowest point.</summary>
    static Airframe OnGround(float line, Airframe a)
    {
        var up = new Vector3(0, line, 0);
        return a with
        {
            Gear = line, Drop = line, Seat = a.Seat - up, Second = a.Second - up, Hub = a.Propeller is null ? default : a.Hub - up,
            Guns = a.Guns with { Muzzles = [.. a.Guns.Muzzles.Select(m => m - up)] }, Boxes = [.. a.Boxes.Select(b => b with { Centre = b.Centre - up })],
            Bombs = a.Bombs is { } l ? l with { Bay = l.Bay - up, Eye = l.Eye - up } : null,
            Rockets = a.Rockets is { } k ? RocketLoad.On([.. k.Rails.Select(m => m - up)]) : null,
            Rear = a.Rear is { } r ? new(r.Guns with { Muzzles = [.. r.Guns.Muzzles.Select(m => m - up)] }, r.At - up) : null,
        };
    }

    /// <summary>The propeller's or the two fans' places in the craft's axes at a spin angle; empty for a jet.</summary>
    public Matrix4x4[] Spinners(float spin)
    {
        if (Propeller is null) return [];
        if (FanAxis is not { } axis) return [Matrix4x4.CreateRotationZ(spin) * Matrix4x4.CreateTranslation(Hub)];
        Matrix4x4 Fan(Vector3 hub, Vector3 along, float turn) => Matrix4x4.CreateRotationZ(turn) * Matrix4x4.CreateFromQuaternion(AirFrame.FromTo(Vector3.UnitZ, Vector3.Normalize(along))) * Matrix4x4.CreateTranslation(hub);
        return [Fan(Hub, axis, spin), Fan(new(-Hub.X, Hub.Y, Hub.Z), new(-axis.X, axis.Y, axis.Z), axis.X == 0 ? spin : -spin)];   // the Gnat's turn against each other, the Leviathan's alike
    }

    /// <summary>Both wings: each place and its mirror, left first.</summary>
    internal static Vector3[] Both(params Vector3[] left) => [.. left.SelectMany(v => new[] { v, v with { X = -v.X } })];
    /// <summary>The tubes of the seven-rocket pods on the left and their mirrors, in the order they fire: one from each side, the outer pods first (a rocket sits 2.9 ahead of its pod's middle).</summary>
    static Vector3[] Tubes(params Vector3[] left) => Both([.. left.SelectMany(p => new Vector3[] { new(0, 0, 2.9f), new(0, 1.66f, 2.9f), new(0, -1.66f, 2.9f), new(1.44f, 0.83f, 2.9f), new(-1.44f, 0.83f, 2.9f), new(1.44f, -0.83f, 2.9f), new(-1.44f, -0.83f, 2.9f) }.Select(t => p + t))]);
    /// <summary>One 500 lb bomb under the belly. (The Leviathan's six are 200 kg.)</summary>
    internal static BombLoad HeavyBomb(Vector3 under) => new(1, under, under + new Vector3(0, -13, 10)) { Spec = AirBombs.Big, Hung = true };

    static GunSet Light(float converge, params Vector3[] at) => new("light guns", at, 7500f, 11f, 400, 2.5f, 0.0035f, converge, 1.3f) { Reach = 12f };
    internal static GunSet Heavy(float converge, params Vector3[] at) => new("heavy guns", at, 8200f, 10f, 300, 4.5f, 0.003f, converge, 1.5f) { Reach = 14f };
    static GunSet Cannon(float converge, params Vector3[] at) => new("cannon", at, 7000f, 7f, 120, 12f, 0.004f, converge, 1.6f) { Reach = 10f, Burst = 30f };
    /// <summary>A fighter's gun in the tail (user 2026-12-25: "add rear guns to the other planes next"): one light gun, half the bomber's fire. Its place is
    /// behind all of the model (checked on the meshes: nothing of the craft within its cone); the SF39's sits in the propeller's hub, behind the blades.</summary>
    static RearGun Tail(float y, float z) => new(new("tail gun", [new(0, y, z)], 7500f, 10f, 300, 2.5f, 0.012f, 3000f, 0.9f), new(0, y, z));
    /// <summary>Two engines on the back, both sides, as one box.</summary>
    static HitBox Engines(float x, float low, float high, float back, float front) => new(new(0, (low + high) / 2, (back + front) / 2), new(x, (high - low) / 2, (front - back) / 2), true);
    static string[] Six(string name, string gear = "wheels") => [.. new[] { "fuselage", "left_wing", "right_wing", "engine", "tail", gear }.Select(p => $"pza_{name}_{p}.mesh")];
    static HitBox[] Box(float bodyX, float bodyLow, float bodyHigh, float tail, float nose, float span, float wingLow, float wingHigh, float wingBack, float wingFront) =>
    [
        new(new(0, (bodyLow + bodyHigh) / 2, (tail + nose) / 2), new(bodyX, (bodyHigh - bodyLow) / 2, (nose - tail) / 2), true),
        new(new(0, (wingLow + wingHigh) / 2, (wingBack + wingFront) / 2), new(span, (wingHigh - wingLow) / 2, (wingFront - wingBack) / 2), true),
    ];

    public static readonly Airframe[] All =
    [
        new("duster", Crafts.Duster, 15f, new(0, -0.8f, -16.8f), "pza_duster_propeller.mesh", new(0, 0, 21.5f), 45f, 170f,
            ["pza_duster_fuselage.mesh", "pza_duster_left_wing.mesh", "pza_duster_right_wing.mesh", "pza_duster_engine.mesh", "pza_duster_tail.mesh", "pza_duster_wheels.mesh"]) { Rear = Tail(-1, -59), Guns = Light(2000f, new(4, 7, 20), new(-4, 7, 20)), Second = new(0, -0.8f, -4.8f), EngineTone = 0.9f, Health = 150f, Boxes = Box(6, -11, 13, -57, 22, 57, -5, 16, -11, 8), TailWheel = (6f, 9.9f, -55.5f) },
        new("hawk", Crafts.ScrapHawk, 17.5f, new(0, 1.3f, -9.7f), "pza_scrap_hawk_propeller.mesh", new(0, 0, 20.75f), 38f, 155f,
            ["pza_scrap_hawk_fuselage.mesh", "pza_scrap_hawk_left_wing.mesh", "pza_scrap_hawk_right_wing.mesh", "pza_scrap_hawk_engine.mesh", "pza_scrap_hawk_tail.mesh", "pza_scrap_hawk_wheels.mesh"]) { Rear = Tail(2, -39), Guns = Light(3000f, new(14, -7, 8), new(-14, -7, 8), new(18, -6.6f, 7.5f), new(-18, -6.6f, 7.5f)), EngineTone = 1.12f, Health = 300f, Boxes = Box(8, -8, 14, -37, 22, 45, -9, -2, -14, 9), TailWheel = (0.5f, 11.2f, -31.5f) },
        new("stallion", Crafts.ScrapStallion, 19f, new(0, 0.9f, -4.5f), "pza_scrap_stallion_propeller.mesh", new(0, 0, 30.8f), 48f, 190f,
            ["pza_scrap_stallion_fuselage.mesh", "pza_scrap_stallion_left_wing.mesh", "pza_scrap_stallion_right_wing.mesh", "pza_scrap_stallion_engine.mesh", "pza_scrap_stallion_tail.mesh", "pza_scrap_stallion_wheels.mesh"]) { Rear = Tail(3, -65), Guns = Heavy(3500f, new(16, -5, 10), new(-16, -5, 10), new(20, -4.7f, 9.5f), new(-20, -4.7f, 9.5f), new(24, -4.3f, 9), new(-24, -4.3f, 9)), EngineTone = 0.95f, Health = 380f, Boxes = Box(6, -9, 14, -63, 34, 56, -7, 0, -18, 12), TailWheel = (0.6f, 11.5f, -49.5f) },
        new("ram", Crafts.StobeRam, 10.5f, new(0, 7.6f, 18.5f), null, default, 40f, 180f,
            ["pza_stobe_ram_fuselage.mesh", "pza_stobe_ram_left_wing.mesh", "pza_stobe_ram_right_wing.mesh", "pza_stobe_ram_engine.mesh", "pza_stobe_ram_tail.mesh", "pza_stobe_ram_skid.mesh"]) { Rear = Tail(7.5f, -48), Guns = Cannon(4000f, new(12, -1, 10), new(-12, -1, 10), new(16, -1, 9), new(-16, -1, 9)), Health = 420f, Boxes = Box(11, -8, 18, -46, 44, 36, -5, 5, -9, 9), Aliases = ["sf104", "stoberam"] },
        new("lance", Crafts.OkransLance, 10.5f, new(0, 6.4f, 12.5f), null, default, 42f, 180f,
            ["pza_okrans_lance_fuselage.mesh", "pza_okrans_lance_left_wing.mesh", "pza_okrans_lance_right_wing.mesh", "pza_okrans_lance_engine.mesh", "pza_okrans_lance_tail.mesh", "pza_okrans_lance_skid.mesh"]) { Rear = Tail(7, -45), Guns = Cannon(3500f, new(14, -2.4f, 10), new(-14, -2.4f, 10)), Health = 320f, Boxes = Box(10, -8, 17, -43, 47, 42, -9, 0, -9, 9), Aliases = ["okranslance"] },
        new("gnat", Crafts.DustGnat, 13.3f, new(0, -4f, 5.2f), "pza_dust_gnat_fan.mesh", new(23.35f, 0.4f, 1f), 30f, 130f,
            ["pza_dust_gnat_fuselage.mesh", "pza_dust_gnat_left_wing.mesh", "pza_dust_gnat_right_wing.mesh", "pza_dust_gnat_engine.mesh", "pza_dust_gnat_tail.mesh", "pza_dust_gnat_skid.mesh"])
            { Rear = Tail(2, -36), Guns = Light(2500f, new(5, -7, 14), new(-5, -7, 14)), EngineTone = 1.3f, Health = 90f, Boxes = Box(8, -9, 9, -34, 16, 34, -10, 11, -4, 6), FanAxis = new(0.2382f, 0.1736f, 0.9556f) },
        // the creature planes: their models' origin lies on the ground
        OnGround(18f, new("landbat", Crafts.Landbat, 0, new(0, 18f, -1.3f), null, default, 44f, 180f, Six("landbat"))
            { Rear = Tail(22.5f, -54.5f), Guns = Cannon(3000f, new(4, 12, 36), new(-4, 12, 36)), Health = 340f, Boxes = Box(8, 10, 30, -52, 43, 50, 11, 18, -14, 12) }),
        OnGround(19f, new("gutterhog", Crafts.BeakThingHog, 0, new(0, 17.1f, 4.8f), null, default, 52f, 205f, Six("beak_thing_hog"))
            { Roars = true, Rear = Tail(21, -71), Guns = Cannon(3500f, new(1, 15.5f, 43), new(-1, 15.5f, 43), new(1, 17.5f, 43), new(-1, 17.5f, 43)), Health = 650f, Boxes = [.. Box(6.5f, 12, 30, -69, 43, 63, 11, 19, -26, 5), Engines(18, 20, 35, -48, -20)], Aliases = ["hog", "beakthinghog"] }),
        OnGround(22f, new("raptor", Crafts.SwampRaptorJet, 0, new(0, 23.7f, 21.7f), null, default, 52f, 205f, Six("swamp_raptor_jet"))
            { Rear = Tail(18.5f, -69.5f), Guns = Cannon(3500f, new(3.5f, 19, 44), new(-3.5f, 19, 44)), Health = 350f, Boxes = [.. Box(6.5f, 14, 34, -67, 45, 63, 15, 22, -22, 8), Engines(18.5f, 19, 33, -46, -18)], Aliases = ["swampraptorjet"] }),
        OnGround(22f, new("oldraptor", Crafts.OldSwampRaptor, 0, new(0, 21.3f, -9.8f), "pza_swamp_raptor_old_propeller.mesh", new(0, 24.56f, 28.5f), 46f, 180f, Six("swamp_raptor_old"))
            { Rear = Tail(20, -67), Guns = Light(2500f, new(22, 17, 6.5f), new(-22, 17, 6.5f), new(26, 17.6f, 6.3f), new(-26, 17.6f, 6.3f)), EngineTone = 1.05f, Health = 290f, Boxes = Box(6, 12, 31, -62, 29, 54, 15, 21, -16, 7), TailWheel = (9.9f, 7.9f, -51.4f), Aliases = ["sf40", "oldswampraptor"] }),
        OnGround(20f, new("sf16", Crafts.BeakThingJet, 0, new(0, 21.4f, 32.6f), null, default, 48f, 200f, Six("beak_thing_jet"))
            { Rear = Tail(27.5f, -60), Guns = Cannon(4000f, new(6.5f, 17, 40), new(-6.5f, 17, 40)), Health = 330f, Boxes = Box(11, 10.5f, 32, -57, 66, 43, 19, 22.6f, -14, 10), Aliases = ["beakthing", "beakthingjet"] }),
        OnGround(20f, new("sf39", Crafts.OldBeakThing, 0, new(0, 20.1f, 8.5f), "pza_beak_thing_old_propeller.mesh", new(0, 21.1f, -39f), 42f, 165f, Six("beak_thing_old"))
            { Rear = Tail(21.1f, -44.7f), Guns = Heavy(3000f, new(14, 15, 6), new(-14, 15, 6), new(18, 15.5f, 5.7f), new(-18, 15.5f, 5.7f)), EngineTone = 1.08f, Health = 260f, Boxes = Box(6, 11.5f, 31, -39, 45, 49, 13, 18.5f, -16, 6), Aliases = ["oldbeakthing"] }),
        OnGround(20f, new("sf26", Crafts.BonedogJet, 0, new(0, 21.3f, 31.2f), null, default, 48f, 200f, Six("bonedog_jet"))
            { Rear = Tail(28, -60), Guns = Cannon(3500f, new(6.5f, 17, 40), new(-6.5f, 17, 40)), Health = 360f, Boxes = Box(11, 10.5f, 32, -57, 61, 44, 18.5f, 22.5f, -16, 10), Aliases = ["bonedog", "bonedogjet"] }),
        OnGround(17.5f, new("sf51", Crafts.OldBonedog, 0, new(0, 15.9f, -7f), "pza_bonedog_old_propeller.mesh", new(0, 17.5f, 25.4f), 45f, 175f, Six("bonedog_old"))
            { Rear = Tail(19, -60), Guns = Heavy(3000f, new(18, 13.5f, 5.6f), new(-18, 13.5f, 5.6f), new(22, 13.8f, 5.5f), new(-22, 13.8f, 5.5f), new(26, 14.2f, 5.2f), new(-26, 14.2f, 5.2f)), AirWhistle = true, Health = 400f, Boxes = Box(7, 11, 28, -57, 25, 53, 11, 18, -17, 7), TailWheel = (6.2f, 11.5f, -47.6f), Cabin = Cabin.Sf51, Aliases = ["oldbonedog"] }),
        // the bomber: two propellers, two seats, six bombs under the belly and two light guns in the tail tip
        OnGround(26f, new("leviathan", Crafts.Leviathan, 0, new(0, 20.6f, 38.5f), "pza_leviathan_propeller.mesh", new(34.5f, 25.7f, 23.2f), 85f, 340f,
            [.. new[] { "fuselage", "inside", "left_wing", "right_wing", "left_engine", "right_engine", "tail", "wheels" }.Select(p => $"pza_leviathan_{p}.mesh")])
            { Guns = Light(3000f, new(4, 14, 56), new(-4, 14, 56)), Siren = true, EngineTone = 0.76f, Health = 1200f, Boxes = [.. Box(17, 6, 46, -98, 55, 107, 22, 31, -28, 9), Engines(48, 12, 40, -39, 26)], TailWheel = (6f, 9.5f, -78.9f), FanAxis = Vector3.UnitZ, Above = 50f,
                Second = new(0, 20.6f, 26), Bombs = new(6, new(5, 2, -5), new(0, -8, 10)), Rear = new(new("rear guns", [new(1.5f, 26, -100), new(-1.5f, 26, -100)], 7500f, 10f, 500, 2.5f, 0.009f, 3000f, 0.9f), new(0, 26, -100)), Aliases = ["sf17"] }),
        // the jump jet: it hovers on its four pods and swings them back to fly; the skids stand level
        OnGround(18f, new("skimmer", Crafts.Skimmer, 0, new(0, 11.3f, 8.5f), null, default, 44f, 180f, Six("skimmer", "legs"))
            { Rear = Tail(13, -48), Guns = Cannon(3000f, new(4.8f, 7, 27), new(-4.8f, 7, 27)), Health = 220f, Boxes = [.. Box(9, 5.4f, 27, -44, 35.5f, 45, 3, 17, -9.5f, 12.6f), Engines(28, 8, 19, -22, 16)],
                Pods = [("pza_skimmer_pod_fl.mesh", new(20.55f, 12.9f, 15)), ("pza_skimmer_pod_fr.mesh", new(-20.55f, 12.9f, 15)), ("pza_skimmer_pod_rl.mesh", new(14.25f, 13.9f, -15)), ("pza_skimmer_pod_rr.mesh", new(-14.25f, 13.9f, -15))], Aliases = ["sf8"] }),
        // the carrier fighter (user 2026-12-26: "Yes, add it"): model and wheels from the notes, the rest measured on the mesh; last, as a craft's place here is its number in a save
        OnGround(21f, new("bloodspider", Crafts.BloodSpider, 0, new(0, 18.7f, -15f), "pza_blood_spider_propeller.mesh", new(0, 22.5f, 28.7f), 50f, 190f, Six("blood_spider"))
            { Rear = Tail(15.5f, -69), Guns = Heavy(3000f, Both(new(22, 13.1f, 7), new(25, 13.6f, 6.8f), new(28, 14, 6.7f))), EngineTone = 0.9f, Health = 520f, Boxes = Box(8, 11, 31, -63, 28, 58, 11, 20, -20, 8), TailWheel = (5.6f, 5.6f, -50f),
                Rockets = RocketLoad.On(Both(new(45, 13.8f, -1), new(40, 12.9f, -1), new(35, 12, -1), new(30, 11.2f, -1))), Bombs = HeavyBomb(new(0, 9.6f, -2)), Cabin = Cabin.Sf4, Aliases = ["sf4"] }),
        // the helicopter (user 2026-12-28: "Add it"): places from the model's notes; the glass is left out as on the others
        OnGround(21f, new("ironspider", Crafts.IronSpider, 0, new(0, 14, 26.8f), null, default, 48f, 200f,
            [.. new[] { "fuselage", "left_shield", "right_shield", "left_wing", "right_wing", "tail", "door_left", "door_right", "leg_front_left", "leg_front_right", "leg_rear_left", "leg_rear_right" }.Select(p => $"pza_iron_spider_{p}.mesh")])
            { Guns = Cannon(PZA.AirCombat.Meitou.Heli.Range, Both(new Vector3(0.8f, 7.19f, 52.08f))), Health = 480f, Above = 40f, Aliases = ["sf24", "helicopter", "heli"],
                Boxes = [new(new(0, 21.8f, 9), new(10, 14.1f, 30), true), new(new(0, 20, -1.3f), new(41, 3.8f, 6.3f), true), new(new(0, 24, -40), new(5, 8, 21), true), new(new(0, 20, 9), new(22.6f, 12, 6), true)],
                Rockets = RocketLoad.On(Tubes(new(35.6f, 12.98f, 0), new(27.8f, 14.27f, 0))),
                Heli = new("pza_iron_spider_rotor.mesh", new(0, 40.8f, 0), "pza_iron_spider_tail_rotor.mesh", new(1.5f, 32.3f, -58.3f),
                    "pza_iron_spider_arms_chin_turret.mesh", new(0, 10, 33.3f), "pza_iron_spider_arms_chin_gun.mesh", new(0, 7.19f, 34.18f),
                    "pza_iron_spider_arms_rocket_pod.mesh", Both(new(35.6f, 12.98f, 0), new(27.8f, 14.27f, 0)), "pza_iron_spider_arms_rocket.mesh") }),
    ];

    /// <summary>The craft of a kind number (nasty: the Duster).</summary>
    public static Airframe Of(int kind) => Loadouts.Of(kind) ?? All[kind >= 0 && kind < All.Length ? kind : 0];

    /// <summary>The kind number itself when there is such a craft (nasty: the Duster's).</summary>
    public static int Kind(int kind) => Loadouts.Of(kind) is not null || kind >= 0 && kind < All.Length ? kind : 0;

    /// <summary>The kind of a console word: the short word, an alias or the craft's name in any case, -1 for none.</summary>
    public static int Find(string word)
    {
        static string Plain(string? s) => new([.. (s ?? "").Where(char.IsAsciiLetterOrDigit).Select(char.ToLowerInvariant)]);
        string w = Plain(word);
        return w.Length == 0 ? -1 : Array.FindIndex(All, a => a.Word == w || Plain(a.Spec.Name) == w || a.Aliases.Contains(w));
    }
}
