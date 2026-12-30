// Stobe's Foundry by PZA: VehicleFramework Walker ("pza-stobe-walker") + drop-in Foundry Weapon Components.
// Author: PZA. Licence: GPLv3 or later.
// Registers:
//   1. Four drop-in VehicleFramework "turret" (4x6) weapon components compatible with ALL MadBeep vehicles & StobeWalker:
//        - pza-turret-flak     (Foundry Twin Flak Cannon)
//        - pza-turret-field    (Foundry Field Gun)
//        - pza-turret-howitzer (Foundry Heavy Howitzer)
//        - pza-turret-rockets  (Foundry 6-Tube Rocket Pod)
//   2. Stobe Behemoth ("pza-stobe-walker"): bipedal VehicleFramework walker with modular Left/Right arm turret slots
//      so MechFight AI, recoil, balance/stagger/fall physics, Parts doll swapping, templates, and saves work natively!
// Guarded by HAS_VEHICLE_FRAMEWORK + NoInlining so PZAStobesFoundry still loads cleanly without VehicleFramework.
using System.Numerics;
using System.Runtime.CompilerServices;
using Meitou.Modding;
using Meitou.Simulation;
#if HAS_VEHICLE_FRAMEWORK
using VehicleFramework;
using VehicleFramework.Audio;
using VehicleFramework.Vehicles;
#endif

namespace PZA.AirCombat.Meitou;

public static class StobeWalker
{
    public const string VehicleId = "pza-stobe-walker";
    public const string SpiderId = "pza-spider-stobe";
    public const string StriderId = "pza-scout-strider";
    public static bool Available { get; private set; }
    /// <summary>0.17.42: VehicleFramework is loaded but the walkers are not: the short reason for the dock; null when they are in, or without the framework.</summary>
    public static string? Missing { get; private set; }

    /// <summary>Data phase (IModDataPhase.EditData): adds FCS item records for our VehicleFramework weapon components when VF is loaded.</summary>
    public static void TryEditData(ModDataContext context)
    {
#if HAS_VEHICLE_FRAMEWORK
        try
        {
            if (!IsVfLoaded() || !HasComponents()) return;   // TryRegister says why
            EditDataTrampoline(context);
        }
        catch (Exception e)
        {
            Log.Line($"stobe-walker: skipped VehicleFramework EditData ({e.GetType().Name}: {e.Message})");
        }
#endif
    }

    public static void TryRegister(ModContext context)
    {
#if HAS_VEHICLE_FRAMEWORK
        try
        {
            if (!IsVfLoaded() || context.Dependency<object>("VehicleFramework") is null) return;
            if (!HasComponents())
            {
                // the Workshop's 0.2.1 (2026-12-06) is from before its vehicle components (player's log, 2026-12-21)
                Missing = "Walkers: VehicleFramework too old";
                Log.Line("stobe-walker: off: this VehicleFramework is too old (it has no vehicle components; 0.2.1 is, 0.3.2 has them): no walkers and no bolt-on turrets, the rest of the mod works");
                return;
            }
            RegisterTrampoline(context);
            Available = true;
            Log.Line($"stobe-walker: registered 3 modular walkers ('{VehicleId}', '{SpiderId}', '{StriderId}') + 9 drop-in Foundry components on VehicleFramework");
        }
        catch (Exception e)
        {
            Available = false;
            Missing = "Walkers: VehicleFramework mismatch";
            Log.Line($"stobe-walker: skipped VehicleFramework registration ({e.GetType().Name}: {e.Message})");
        }
#endif
    }

    public static SimCommand? MakeSpawnCommand(Vector3 position, float yaw, CharacterId driver, long tick, string? vehicleId = null)
    {
#if HAS_VEHICLE_FRAMEWORK
        if (!Available) return null;
        try { return MakeSpawnTrampoline(vehicleId ?? VehicleId, position, yaw, driver, tick); }
        catch { return null; }
#else
        return null;
#endif
    }

    internal static string? ValidateDefinition()
    {
#if HAS_VEHICLE_FRAMEWORK
        try { return ValidateTrampoline(); }
        catch (Exception e) { return $"{e.GetType().Name}: {e.Message}"; }
#else
        return null;
#endif
    }

#if HAS_VEHICLE_FRAMEWORK
    static bool IsVfLoaded() =>
        AppDomain.CurrentDomain.GetAssemblies().Any(a => string.Equals(a.GetName().Name, "VehicleFramework", StringComparison.OrdinalIgnoreCase));

    /// <summary>0.17.42: whether the loaded framework has the component system the walkers and turrets are built from (asked by name: no type of it is touched).</summary>
    static bool HasComponents() =>
        AppDomain.CurrentDomain.GetAssemblies().Any(a => string.Equals(a.GetName().Name, "VehicleFramework", StringComparison.OrdinalIgnoreCase)
            && a.GetType("VehicleFramework.Vehicles.ComponentDefinition") is not null);

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void EditDataTrampoline(ModDataContext context) => VfImpl.EditData(context);

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void RegisterTrampoline(ModContext context) => VfImpl.Register(context);

    [MethodImpl(MethodImplOptions.NoInlining)]
    static SimCommand MakeSpawnTrampoline(string id, Vector3 position, float yaw, CharacterId driver, long tick) =>
        VfImpl.MakeSpawn(id, position, yaw, driver, tick);

    [MethodImpl(MethodImplOptions.NoInlining)]
    static string? ValidateTrampoline() => VfImpl.Validate();

    // Isolated nested class: ALL VehicleFramework type references & static initializers live strictly inside VfImpl
    // so PZAStobesFoundry loads 100% cleanly even if VehicleFramework is absent or an incompatible version!
    static class VfImpl
    {
        /// <summary>Where the elbow stands from the shoulder, on an arm held out along +Z at 1.0x: the upper arm slopes down by just the gun's height, so
        /// the barrel is level with the shoulder and turns about it, on the aim's own line.</summary>
        static readonly Vector3 GunElbow = new(0f, -StobeCannon.Axis, MathF.Sqrt(BehemothRig.UpperArmLen * BehemothRig.UpperArmLen - StobeCannon.Axis * StobeCannon.Axis));

        /// <summary>0.25.0 (user 2026-12-23, with a picture of the arm cannon: "Like this sir!"): the whole arm from the shoulder, straight out, fist closed.
        /// The meshes' own bones lean out (the upper arm by 30 degrees, the forearm by 27), so each is turned from its own line and they meet.</summary>
        static VehiclePart[] GunArm(bool left, float s)
        {
            var fore = StobeCannon.Level(left);
            return
            [
                new VehiclePart(left ? BehemothRig.UpperArmL : BehemothRig.UpperArmR) { Rotation = StobeCannon.UpperArm(left, GunElbow), Scale = s },
                new VehiclePart(left ? BehemothRig.ForearmL : BehemothRig.ForearmR) { Offset = GunElbow * s, Rotation = fore, Scale = s },
                new VehiclePart(left ? AirFrame.LeftFistMesh : AirFrame.FistMesh) { Offset = (GunElbow + new Vector3(0f, 0f, BehemothRig.ForearmLen)) * s, Rotation = fore, Scale = s },
            ];
        }

        /// <summary>0.25.0 (user 2026-12-23: "our Howitzer/Flak Cannon/Field Gun Loadouts to be using that animation by default"): these three are his arm
        /// cannon, one heavy barrel over a closed fist (<paramref name="at"/> the elbow), and each shot throws the arm up and rocks the whole body back.
        /// Null for any other weapon.</summary>
        static ComponentDefinition? ArmCannon(ComponentDefinition comp, float s, Vector3 at, VehiclePart[] arm)
        {
            if (comp.Weapon is null || comp.Id is not ("pza-turret-howitzer" or "pza-turret-field" or "pza-turret-flak")) return null;
            float k = s / 0.22f;   // the smaller walkers rock less far
            return comp with
            {
                Weapon = comp.Weapon with
                {
                    Carriage = null,
                    Parts = [.. arm, new VehiclePart(StobeCannon.Mesh) { Offset = at, Scale = s }, new VehiclePart(StobeCannon.BarrelMesh) { Offset = at, Scale = s }],
                    Muzzle = at + new Vector3(0f, StobeCannon.Axis, StobeCannon.MuzzleZ) * s,
                    Recoil = comp.Id switch
                    {
                        "pza-turret-howitzer" => new RecoilDefinition { Kick = 0.24f, Shake = 0.12f, Push = 7.5f * k, Tip = 0.090f, KickSeconds = 0.06f, BodySeconds = 0.22f },
                        "pza-turret-field" => new RecoilDefinition { Kick = 0.18f, Shake = 0.15f, Push = 5.5f * k, Tip = 0.065f, KickSeconds = 0.05f, BodySeconds = 0.20f },
                        _ => new RecoilDefinition { Kick = 0.07f, Shake = 0.25f, Push = 1.8f * k, Tip = 0.022f, KickSeconds = 0.035f, BodySeconds = 0.16f },   // five shots a second add up
                    },
                },
            };
        }

        public static void EditData(ModDataContext context) =>
            VehicleComponents.AddRecords(context, AllComponents);

        public static SimCommand MakeSpawn(string id, Vector3 position, float yaw, CharacterId driver, long tick) =>
            new SpawnVehicle(id, position, yaw) { Driver = driver, Tick = tick };

        public static string? Validate()
        {
            foreach (var comp in AllComponents)
                if (comp.Problem() is { } cp) return $"component '{comp.Id}': {cp}";
            foreach (var v in new[] { BuildDefinition(), BuildSpiderDefinition(), BuildStriderDefinition() })
                if (v.Problem() is { } vp) return $"vehicle '{v.Id}': {vp}";
            return null;
        }

        public static void Register(ModContext context)
        {
            var vf = context.Dependency<VehicleFrameworkMod>(VehicleFrameworkMod.Id)
                ?? throw new InvalidOperationException("VehicleFrameworkMod not found.");
            var weapons = FoundryTurrets.Select(c => c with { PickerCategory = "Stobe's Foundry", PickerSubCategory = "Weapons" }).ToArray();
            var modules = FoundryModules.Select(c => c with { PickerCategory = "Stobe's Foundry", PickerSubCategory = "Cores & Armor" }).ToArray();
            var accessories = FoundryAccessories.Select(c => c with { PickerCategory = "Stobe's Foundry", PickerSubCategory = "Accessories" }).ToArray();
            var all = weapons.Concat(modules).Concat(accessories).ToArray();
            foreach (var comp in all) vf.AddComponent(comp);
            VehicleComponents.AddPickerCategories(context, all);
            vf.AddVehicle(BuildDefinition());
            vf.AddVehicle(BuildSpiderDefinition());
            vf.AddVehicle(BuildStriderDefinition());
        }

    // ---------------------------------------------------------
    // Four drop-in VehicleFramework "turret" (4x6) components
    // (Matches MadBeep's TurretWidth=4, TurretHeight=6, Kind="turret")
    // ---------------------------------------------------------

    static CarriageDefinition Pintle(float up = 1.15f, float down = 0.45f, float turnRate = 2.0f, bool shielded = true) => new()
    {
        Elbow = new Vector3(0f, 6.2f, 0f),
        Left = MathF.PI,
        Right = MathF.PI,
        Down = down,
        Up = up,
        TurnRate = turnRate,
        Fixed = [new VehiclePart("pza_vf_pedestal.mesh")],
        Turning = [new VehiclePart("pza_vf_cradle.mesh")],
        Tilting = shielded ? [new VehiclePart("pza_vf_shield.mesh")] : [],
    };

    public static readonly ComponentDefinition TwinFlakTurret = new("pza-turret-flak")
    {
        Name = "Foundry Twin Flak Cannon",
        Description = "Twin-barrel autocannon for infantry, vehicles and aircraft on a raised armored pintle. Fits any standard vehicle turret mount or Stobe arm slot.",
        Kind = "turret",
        Width = 4,
        Height = 6,
        Weight = 85f,
        Value = 8500,
        Mesh = "pza_flak_barrels.mesh",
        Weapon = GunWeapon.Of(new GunDefinition
        {
            Range = 1650f,
            ShotSpeed = 3400f,
            Interval = 0.18f,
            DamageMin = 95f,
            DamageMax = 145f,
            Spread = 1.6f,
            Deviation = 1.2f,
            TracerLength = 24f,
        }) with
        {
            Carriage = Pintle(up: 1.35f, down: 0.40f, turnRate: 2.6f, shielded: true),
            Parts = [new VehiclePart("pza_flak_barrels.mesh") { Offset = new Vector3(0f, 0.5f, 1.2f), Scale = 0.58f }],
            Muzzle = new Vector3(0f, 0.5f, 13.5f),
            Sound = new ShotSoundDefinition { Calibre = 1.4f },
            Recoil = new RecoilDefinition { Kick = 0.07f, Shake = 0.4f, Push = 1.2f, Tip = 0.02f },
        },
    };

    public static readonly ComponentDefinition FieldGunTurret = new("pza-turret-field")
    {
        Name = "Foundry Field Gun",
        Description = "High-velocity direct-fire artillery cannon on a raised armored pintle. Launches explosive shells with heavy vehicle knockback.",
        Kind = "turret",
        Width = 4,
        Height = 6,
        Weight = 110f,
        Value = 9500,
        Mesh = "pza_field_barrel.mesh",
        Weapon = FoundryShellCannon.FieldWeapon with
        {
            Carriage = Pintle(up: 1.10f, down: 0.35f, turnRate: 2.0f, shielded: true),
            Parts = [new VehiclePart("pza_field_barrel.mesh") { Offset = new Vector3(0f, 0.5f, 1.4f), Scale = 0.52f }],
            Muzzle = new Vector3(0f, 0.5f, 15.0f),
        },
    };

    public static readonly ComponentDefinition HowitzerTurret = new("pza-turret-howitzer")
    {
        Name = "Foundry Heavy Howitzer",
        Description = "High-arc siege howitzer on a raised armored pintle. Lobs heavy shells over walls and hills with a wide blast radius.",
        Kind = "turret",
        Width = 4,
        Height = 6,
        Weight = 135f,
        Value = 12000,
        Mesh = "pza_how_barrel.mesh",
        Weapon = FoundryShellCannon.HowitzerWeapon with
        {
            Carriage = Pintle(up: 1.25f, down: 0.25f, turnRate: 1.35f, shielded: true),
            Parts = [new VehiclePart("pza_how_barrel.mesh") { Offset = new Vector3(0f, 0.6f, 1.0f), Scale = 0.55f }],
            Muzzle = new Vector3(0f, 0.6f, 14.5f),
        },
    };

    public static readonly ComponentDefinition RocketPodTurret = new("pza-turret-rockets")
    {
        Name = "Foundry 6-Tube MLRS Rocket Pod",
        Description = "Armored 6-tube technical MLRS rocket pod on a raised pintle mount. Fires a rapid 6-rocket salvo onto enemy concentrations.",
        Kind = "turret",
        Width = 4,
        Height = 6,
        Weight = 95f,
        Value = 11000,
        Mesh = "pza_vf_rockets.mesh",
        Weapon = FoundryRocketPod.Weapon with
        {
            Carriage = Pintle(up: 1.20f, down: 0.30f, turnRate: 1.8f, shielded: false),
            Parts = [new VehiclePart("pza_vf_rockets.mesh") { Offset = new Vector3(0f, 0.6f, 0.0f), Scale = 1.0f }],
            Muzzle = new Vector3(0f, 0.6f, 8.2f),
        },
    };

    public static readonly ComponentDefinition[] FoundryTurrets =
    [
        TwinFlakTurret,
        FieldGunTurret,
        HowitzerTurret,
        RocketPodTurret,
    ];

    // ---------------------------------------------------------
    // Modular Skeleton Power Cores ("stobe_core", 3x3) & Armor ("stobe_armor", 4x4)
    // ---------------------------------------------------------

    public static readonly ComponentDefinition CoreStandard = new("pza-core-standard")
    {
        Name = "Ancient Skeleton Core",
        Description = "Balanced Second Empire power dynamo. Fits any modular Stobe, Spider-Stobe, or Scrap Strider core bay.",
        Kind = "stobe_core",
        Width = 3,
        Height = 3,
        Weight = 180f,
        Value = 9000,
        Mesh = "pza_vf_pedestal.mesh",
        Watts = 900000f,
        Details = [new ComponentDetail("Output", "900 kW (Balanced)")],
    };

    public static readonly ComponentDefinition CoreOverclock = new("pza-core-overclock")
    {
        Name = "Overclocked Cat-Lon Reactor",
        Description = "Stripped high-output skeleton reactor: +35% top speed and rapid acceleration, at the cost of lighter structural bracing (-12% HP).",
        Kind = "stobe_core",
        Width = 3,
        Height = 3,
        Weight = 110f,
        Value = 16500,
        Mesh = "pza_vf_pedestal.mesh",
        Watts = 1400000f,
        Apply = v => v with
        {
            TopSpeed = v.TopSpeed * 1.35f,
            Health = MathF.Max(800f, v.Health * 0.88f),
        },
        Details =
        [
            new ComponentDetail("Top Speed", "+35%"),
            new ComponentDetail("Chassis HP", "-12%"),
        ],
    };

    public static readonly ComponentDefinition CoreSiege = new("pza-core-siege")
    {
        Name = "Heavy Siege Dynamo",
        Description = "Reinforced high-torque skeleton core: +1,200 chassis HP and heavy load rating, trading 10% top speed.",
        Kind = "stobe_core",
        Width = 3,
        Height = 3,
        Weight = 340f,
        Value = 15000,
        Mesh = "pza_vf_pedestal.mesh",
        Watts = 1150000f,
        Apply = v => v with
        {
            TopSpeed = v.TopSpeed * 0.90f,
            Health = v.Health + 1200f,
            DesignLoad = v.DesignLoad + 800f,
        },
        Details =
        [
            new ComponentDetail("Chassis HP", "+1,200"),
            new ComponentDetail("Top Speed", "-10%"),
        ],
    };

    public static readonly ComponentDefinition ArmorScrap = new("pza-armor-scrap")
    {
        Name = "Scrap Plate Harness",
        Description = "Riveted desert steel plating bolted over the skeleton frame. Grants armoured protection (+900 HP).",
        Kind = "stobe_armor",
        Width = 4,
        Height = 4,
        Weight = 450f,
        Value = 6500,
        Mesh = "pza_vf_shield.mesh",
        Armour = true,
        Apply = v => v with { Health = v.Health + 900f },
        Details = [new ComponentDetail("Armour HP", "+900 (Armoured)")],
    };

    public static readonly ComponentDefinition ArmorHeavy = new("pza-armor-heavy")
    {
        Name = "Foundry Bastion Plate",
        Description = "Thick reactive bastion armor slabs for assault walkers. Grants heavy armoured protection (+2,200 HP).",
        Kind = "stobe_armor",
        Width = 4,
        Height = 4,
        Weight = 1100f,
        Value = 14000,
        Mesh = "pza_vf_shield.mesh",
        Armour = true,
        Apply = v => v with { Health = v.Health + 2200f },
        Details = [new ComponentDetail("Armour HP", "+2,200 (Heavy Armoured)")],
    };

    public static readonly ComponentDefinition[] FoundryModules =
    [
        CoreStandard,
        CoreOverclock,
        CoreSiege,
        ArmorScrap,
        ArmorHeavy,
    ];

    // ---------------------------------------------------------
    // Accessory fitting standard, v1 (handoff docs/3dbuilds-fittings-2026-12-24.md): one bolt plate for unarmed add-ons, the same
    // on every host. Plate 6 x 6 x 0.4 units, four bolts at (+-2.3, +-2.3), origin at the middle of its top face, y up, z forward.
    // A host draws the plate (AccessoryPlateMesh) at the slot's Mount; an add-on's mesh origin is the middle of its underside.
    // Its slots are Kind "accessory" and are apart from the "turret" slots.
    // ---------------------------------------------------------
    public const string AccessoryKind = "accessory";
    public const string AccessoryPlateMesh = "pza_fit_plate.mesh";

    public static SlotDefinition AccessorySlot(string id, Vector3 mount, ComponentDefinition? stock = null) => new(id)
    {
        Name = "Accessory Plate",
        Kind = AccessoryKind,
        Width = 2,
        Height = 2,
        Stock = stock,
        Mount = mount,
    };

    // Survey Dish: a dish antenna on a mast (designed in 3D Builds: mast base, yoke, dish). The yoke and the dish turn about the mast
    // with the engine running (PartInput.Engine, drawn only); the dish stands tilted 15 degrees up (a part has one motion, so its
    // tilt in the yoke, -60 to +10 degrees in the design, is not driven yet). Pivots from radar_kenshi.json: the yoke turns about
    // y at (0, 11, 0), the dish tilts about x 5.6 above that.
    const float DishSpinPerCrankTurn = 0.05f;
    static readonly PartMotion DishSpin = new(PartInput.Engine) { Pivot = new Vector3(0f, 11f, 0f), Axis = Vector3.UnitY, Turn = DishSpinPerCrankTurn };

    public static readonly ComponentDefinition RadarDish = new("pza-accessory-dish")
    {
        Name = "Survey Dish",
        Description = "A rusted dish antenna on a mast. Bolts onto any accessory plate and turns while the engine runs. It only looks around: it finds and aims nothing.",
        Kind = AccessoryKind,
        Width = 2,
        Height = 2,
        Weight = 480f,
        Value = 2400,
        Mesh = "pza_radar_base.mesh",
        Parts =
        [
            new VehiclePart("pza_radar_base.mesh"),
            new VehiclePart("pza_radar_yoke.mesh") { Offset = new Vector3(0f, 11f, 0f), Motion = DishSpin },
            new VehiclePart("pza_radar_dish.mesh") { Offset = new Vector3(0f, 16.6f, 0f), Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -15f * MathF.PI / 180f), Motion = DishSpin },
        ],
        Details = [new ComponentDetail("Fits", "Accessory plate (v1)")],
    };

    public static readonly ComponentDefinition[] FoundryAccessories =
    [
        RadarDish,
    ];

    public static readonly ComponentDefinition[] AllComponents =
    [
        .. FoundryTurrets,
        .. FoundryModules,
        .. FoundryAccessories,
    ];

    // ---------------------------------------------------------
    // Stobe Behemoth VehicleFramework Walker ("pza-stobe-walker")
    // ---------------------------------------------------------

    // How far the Stobe's and the Strider's ankles tilt. VehicleFramework 0.5 holds a foot on a slope only that far, so at the default 30
    // degrees they climbed at half speed and refused 28 degree slopes. 0.4 keeps its 30: there the figure also decides which slopes a route
    // may take. WalkerDefinition.Dig came with 0.5.0.
    static float ClimbAnkle() => (typeof(WalkerDefinition).GetProperty("Dig") is null ? 30f : 40f) * MathF.PI / 180f;

    static VehicleDefinition BuildDefinition()
    {
        const float S = BehemothRig.ScaleIronGiant;   // 0.22x (~23.3 m Iron Giant scale)
        const float PelvisY = -28f;                   // bottom of the 56 u physics core box

        var waist = new Vector3(0f, PelvisY + BehemothRig.Waist.Y * S, 0f);
        var neck = waist + BehemothRig.Neck * S;
        var shL = waist + BehemothRig.ShoulderL * S;
        var shR = waist + BehemothRig.ShoulderR * S;
        var seatL = waist + (BehemothRig.ShoulderSeatL + new Vector3(0f, 10f, 0f)) * S;

        var elbowAt = GunElbow * S;

        // Adapt any installed turret component so it mounts cleanly onto Stobe's left/right forearm carriage
        static ComponentDefinition AdaptArm(ComponentDefinition comp)
        {
            if (comp.Weapon is null) return comp;
            if (ArmCannon(comp, S, Vector3.Zero, []) is { } cannon) return cannon;
            var off = new Vector3(0f, 46f * S, BehemothRig.ForearmLen * 0.35f * S);
            var scaledParts = comp.Weapon.Parts.Select(p => p with { Offset = off, Scale = p.Scale * 0.95f }).ToArray();
            return comp with
            {
                Weapon = comp.Weapon with
                {
                    Carriage = null,   // Stobe's elbow carriage aims the weapon (no vehicle pedestal/shield on Stobe's arm!)
                    Parts = scaledParts,
                    Muzzle = new Vector3(0f, 46f * S, BehemothRig.ForearmLen * S + 10f),
                },
            };
        }

        // Adapt any installed turret component so it mounts cleanly onto Stobe's shoulder pods
        static ComponentDefinition AdaptShoulder(ComponentDefinition comp, float scaleMult)
        {
            if (comp.Weapon is null) return comp;
            var scaledParts = comp.Weapon.Parts.Select(p => p with { Offset = new Vector3(0f, 2f, 0f), Scale = p.Scale * scaleMult }).ToArray();
            return comp with
            {
                Weapon = comp.Weapon with
                {
                    Carriage = null,
                    Parts = scaledParts,
                    Muzzle = new Vector3(0f, 2f, 12f * scaleMult),
                },
            };
        }

        var leftShoulderStation = new WeaponStationDefinition("left_shoulder_station", shL + new Vector3(6f * S, 24f * S, -4f * S), 0f)
        {
            Name = "Left Shoulder Pod",
            Operator = WeaponOperator.Driver,
            Carriage = new CarriageDefinition { Left = 0.65f, Right = 0.65f, Down = 0.35f, Up = 1.15f, TurnRate = 2.0f },
            Places = [new WeaponPlace(Vector3.Zero) { Slot = "left_shoulder" }],
        };
        var rightShoulderStation = new WeaponStationDefinition("right_shoulder_station", shR + new Vector3(-6f * S, 24f * S, -4f * S), 0f)
        {
            Name = "Right Shoulder Pod",
            Operator = WeaponOperator.Driver,
            Carriage = new CarriageDefinition { Left = 0.65f, Right = 0.65f, Down = 0.35f, Up = 1.15f, TurnRate = 2.0f },
            Places = [new WeaponPlace(Vector3.Zero) { Slot = "right_shoulder" }],
        };

        var leftArmStation = new WeaponStationDefinition("left_arm_station", shL, 0f)
        {
            Name = "Left Arm Mount",
            Operator = WeaponOperator.Driver,
            Carriage = new CarriageDefinition
            {
                Left = 1.25f,
                Right = 0.55f,
                Down = 0.90f,
                Up = 1.25f,
                TurnRate = 2.2f,
                Tilting =
GunArm(true, S),
            },
            Places = [new WeaponPlace(elbowAt) { Slot = "left_arm" }],
        };

        var rightArmStation = new WeaponStationDefinition("right_arm_station", shR, 0f)
        {
            Name = "Right Arm Mount",
            Operator = WeaponOperator.Driver,
            Carriage = new CarriageDefinition
            {
                Left = 0.55f,
                Right = 1.25f,
                Down = 0.90f,
                Up = 1.25f,
                TurnRate = 2.6f,
                Tilting =
GunArm(false, S),
            },
            Places = [new WeaponPlace(elbowAt) { Slot = "right_arm" }],
        };

        var walker = new WalkerDefinition
        {
            Stand = 0.90f,
            StepHeight = 20f,
            Stomp = 0.80f,
            Flight = 0.0f,
            TurnRate = 1.15f,
            Acceleration = 55f,
            BackShare = 0.65f,
            AnkleTilt = ClimbAnkle(),
            KnockSpeed = 120f,
            Recovery = 0.8f,
            RiseSeconds = 3.5f,
            Legs =
            [
                new LegDefinition(new Vector3(BehemothRig.HipL.X * S, PelvisY, 0f))
                {
                    Thigh = BehemothRig.ThighLen * S,
                    Shin = BehemothRig.ShinLen * S,
                    Ankle = BehemothRig.AnkleHeight * S,
                    Sole = new Vector2(18f, 30f),
                    SoleAhead = 4f,
                    Group = 0,
                    Knee = KneeBend.Forward,
                    ThighMesh = "pza_stobe_vf_thigh_l.mesh",
                    ShinMesh = "pza_stobe_vf_shin_l.mesh",
                    FootMesh = "pza_stobe_vf_foot_l.mesh",
                },
                new LegDefinition(new Vector3(BehemothRig.HipR.X * S, PelvisY, 0f))
                {
                    Thigh = BehemothRig.ThighLen * S,
                    Shin = BehemothRig.ShinLen * S,
                    Ankle = BehemothRig.AnkleHeight * S,
                    Sole = new Vector2(18f, 30f),
                    SoleAhead = 4f,
                    Group = 1,
                    Knee = KneeBend.Forward,
                    ThighMesh = "pza_stobe_vf_thigh_r.mesh",
                    ShinMesh = "pza_stobe_vf_shin_r.mesh",
                    FootMesh = "pza_stobe_vf_foot_r.mesh",
                },
            ],
        }.Paced(110f);

        return new VehicleDefinition(VehicleId)
        {
            Name = "Stobe Behemoth",
            Size = new Vector3(46f, 56f, 36f),
            Mass = 18000f,
            DesignLoad = 2000f,
            Power = VehiclePower.Engine(900000f),
            TopSpeed = 110f,
            Health = 3500f,
            Walker = walker,
            Impacts = new CharacterImpacts { MinSpeed = 20f, HeavyMass = 4000f, Blunt = 180f, Cut = 40f },
            Blast = ShellDefinition.Warhead with { Reach = 140f, Blunt = 320f, Cut = 180f, Damage = 260f, Impulse = 6000f },
            EngineSound = new EngineSoundDefinition(600f, 2400f) { Kind = EngineKind.DieselV12 },
            Parts =
            [
                new VehiclePart(BehemothRig.Pelvis)    { Offset = new Vector3(0f, PelvisY, 0f), Scale = S },
                new VehiclePart(BehemothRig.Torso)     { Offset = waist, Scale = S },
                new VehiclePart(BehemothRig.Head)      { Offset = neck,  Scale = S },
            ],
            Seats =
            [
                new SeatDefinition(seatL) { Name = "Shoulder Pilot", Driver = true, Secured = true, Sheltered = false },
            ],
            Slots =
            [
                new SlotDefinition("left_arm")
                {
                    Name = "Left Arm Weapon",
                    Kind = "turret",
                    Width = 4,
                    Height = 6,
                    Stock = FieldGunTurret,
                    Draws = false,
                    Adapt = AdaptArm,
                },
                new SlotDefinition("right_arm")
                {
                    Name = "Right Arm Weapon",
                    Kind = "turret",
                    Width = 4,
                    Height = 6,
                    Stock = TwinFlakTurret,
                    Draws = false,
                    Adapt = AdaptArm,
                },
                new SlotDefinition("left_shoulder")
                {
                    Name = "Left Shoulder Pod",
                    Kind = "turret",
                    Width = 4,
                    Height = 6,
                    Stock = RocketPodTurret,
                    Draws = false,
                    Adapt = c => AdaptShoulder(c, 0.85f),
                },
                new SlotDefinition("right_shoulder")
                {
                    Name = "Right Shoulder Pod",
                    Kind = "turret",
                    Width = 4,
                    Height = 6,
                    Stock = RocketPodTurret,
                    Draws = false,
                    Adapt = c => AdaptShoulder(c, 0.85f),
                },
                new SlotDefinition("power_core")
                {
                    Name = "Skeleton Power Core",
                    Kind = "stobe_core",
                    Width = 3,
                    Height = 3,
                    Stock = CoreStandard,
                    Draws = false,
                },
                new SlotDefinition("chassis_armor")
                {
                    Name = "Chassis Armor Plating",
                    Kind = "stobe_armor",
                    Width = 4,
                    Height = 4,
                    Stock = ArmorScrap,
                    Draws = false,
                },
            ],
            Weapons = [leftArmStation, rightArmStation, leftShoulderStation, rightShoulderStation],
            Templates =
            [
                new VehicleTemplate("siege") { Components = new Dictionary<string, ComponentDefinition> { ["left_arm"] = HowitzerTurret, ["right_arm"] = HowitzerTurret, ["left_shoulder"] = RocketPodTurret, ["right_shoulder"] = RocketPodTurret, ["power_core"] = CoreSiege, ["chassis_armor"] = ArmorHeavy } },
                new VehicleTemplate("aa") { Components = new Dictionary<string, ComponentDefinition> { ["left_arm"] = TwinFlakTurret, ["right_arm"] = TwinFlakTurret, ["left_shoulder"] = TwinFlakTurret, ["right_shoulder"] = TwinFlakTurret, ["power_core"] = CoreOverclock } },
                new VehicleTemplate("barrage") { Components = new Dictionary<string, ComponentDefinition> { ["left_arm"] = RocketPodTurret, ["right_arm"] = RocketPodTurret, ["left_shoulder"] = RocketPodTurret, ["right_shoulder"] = RocketPodTurret } },
            ],
        };
    }

    // ---------------------------------------------------------
    // Spider-Stobe ("pza-spider-stobe"): 4-Legged Quadruped IK Siege Walker
    // ---------------------------------------------------------

    static VehicleDefinition BuildSpiderDefinition()
    {
        const float S = 0.17f;
        const float PelvisY = -16f;
        var waist = new Vector3(0f, PelvisY + 14f, 0f);
        var neck = waist + BehemothRig.Neck * S;
        var shL = waist + BehemothRig.ShoulderL * S;
        var shR = waist + BehemothRig.ShoulderR * S;
        var seat = waist + new Vector3(0f, 16f, -6f);

        static ComponentDefinition AdaptPod(ComponentDefinition comp, float scaleMult, Vector3 at = default)
        {
            if (comp.Weapon is null) return comp;
            var scaledParts = comp.Weapon.Parts.Select(p => p with { Offset = at + new Vector3(0f, 2f, 0f), Scale = p.Scale * scaleMult }).ToArray();
            return comp with
            {
                Weapon = comp.Weapon with
                {
                    Carriage = null,
                    Parts = scaledParts,
                    Muzzle = at + new Vector3(0f, 2f, 11f * scaleMult),
                },
            };
        }

        var leftArm = new WeaponStationDefinition("spider_left_arm", shL, 0f)
        {
            Name = "Left Side Cannon",
            Operator = WeaponOperator.Driver,
            Carriage = new CarriageDefinition { Left = 1.25f, Right = 0.55f, Down = 0.80f, Up = 1.15f, TurnRate = 2.4f },
            Places = [new WeaponPlace(Vector3.Zero) { Slot = "left_arm" }],
        };
        var rightArm = new WeaponStationDefinition("spider_right_arm", shR, 0f)
        {
            Name = "Right Side Cannon",
            Operator = WeaponOperator.Driver,
            Carriage = new CarriageDefinition { Left = 0.55f, Right = 1.25f, Down = 0.80f, Up = 1.15f, TurnRate = 2.4f },
            Places = [new WeaponPlace(Vector3.Zero) { Slot = "right_arm" }],
        };
        var dorsalPod = new WeaponStationDefinition("spider_dorsal_pod", waist + new Vector3(0f, 22f, -4f), 0f)
        {
            Name = "Dorsal Turret Pod",
            Operator = WeaponOperator.Driver,
            Carriage = new CarriageDefinition { Left = MathF.PI, Right = MathF.PI, Down = 0.35f, Up = 1.25f, TurnRate = 2.5f },
            Places = [new WeaponPlace(Vector3.Zero) { Slot = "dorsal_pod" }],
        };

        float thighL = BehemothRig.ThighLen * S * 1.15f;
        float shinL = BehemothRig.ShinLen * S * 1.15f;
        float ankleH = BehemothRig.AnkleHeight * S;
        const float hipX = 24f, hipZ = 22f;

        var walker = new WalkerDefinition
        {
            Stand = 0.84f,
            StepHeight = 22f,
            Stomp = 0.65f,
            Flight = 0.0f,
            TurnRate = 1.45f,
            Acceleration = 70f,
            BackShare = 0.85f,
            FallTilt = 52f * MathF.PI / 180f,
            AnkleTilt = 38f * MathF.PI / 180f,
            KnockSpeed = 160f,
            Recovery = 1.1f,
            RiseSeconds = 2.5f,
            Legs =
            [
                // Diagonal gait: Group 0 = Front-Left + Rear-Right; Group 1 = Front-Right + Rear-Left
                new LegDefinition(new Vector3(+hipX, PelvisY, +hipZ)) { Thigh = thighL, Shin = shinL, Ankle = ankleH, Sole = new Vector2(14f, 20f), Group = 0, Knee = KneeBend.Forward, ThighMesh = "pza_stobe_vf_thigh_l.mesh", ShinMesh = "pza_stobe_vf_shin_l.mesh", FootMesh = "pza_stobe_vf_foot_l.mesh" },
                new LegDefinition(new Vector3(-hipX, PelvisY, -hipZ)) { Thigh = thighL, Shin = shinL, Ankle = ankleH, Sole = new Vector2(14f, 20f), Group = 0, Knee = KneeBend.Backward, ThighMesh = "pza_stobe_vf_thigh_r.mesh", ShinMesh = "pza_stobe_vf_shin_r.mesh", FootMesh = "pza_stobe_vf_foot_r.mesh" },
                new LegDefinition(new Vector3(-hipX, PelvisY, +hipZ)) { Thigh = thighL, Shin = shinL, Ankle = ankleH, Sole = new Vector2(14f, 20f), Group = 1, Knee = KneeBend.Forward, ThighMesh = "pza_stobe_vf_thigh_r.mesh", ShinMesh = "pza_stobe_vf_shin_r.mesh", FootMesh = "pza_stobe_vf_foot_r.mesh" },
                new LegDefinition(new Vector3(+hipX, PelvisY, -hipZ)) { Thigh = thighL, Shin = shinL, Ankle = ankleH, Sole = new Vector2(14f, 20f), Group = 1, Knee = KneeBend.Backward, ThighMesh = "pza_stobe_vf_thigh_l.mesh", ShinMesh = "pza_stobe_vf_shin_l.mesh", FootMesh = "pza_stobe_vf_foot_l.mesh" },
            ],
        }.Paced(125f);

        return new VehicleDefinition(SpiderId)
        {
            Name = "Spider-Stobe Siege Walker",
            Size = new Vector3(54f, 38f, 52f),
            Mass = 14500f,
            DesignLoad = 2400f,
            Power = VehiclePower.Engine(950000f),
            TopSpeed = 125f,
            Health = 3200f,
            Walker = walker,
            Impacts = new CharacterImpacts { MinSpeed = 20f, HeavyMass = 3200f, Blunt = 150f, Cut = 35f },
            Blast = ShellDefinition.Warhead with { Reach = 120f, Blunt = 280f, Cut = 160f, Damage = 220f, Impulse = 5200f },
            EngineSound = new EngineSoundDefinition(650f, 2500f) { Kind = EngineKind.DieselV12 },
            Parts =
            [
                new VehiclePart(BehemothRig.Pelvis) { Offset = new Vector3(0f, PelvisY, 0f), Scale = S * 1.25f },
                new VehiclePart(BehemothRig.Torso)  { Offset = waist, Scale = S },
                new VehiclePart(BehemothRig.Head)   { Offset = neck, Scale = S },
            ],
            Seats = [new SeatDefinition(seat) { Name = "Spider Pilot", Driver = true, Secured = true, Sheltered = false }],
            Slots =
            [
                new SlotDefinition("left_arm")      { Name = "Left Side Weapon",  Kind = "turret",      Width = 4, Height = 6, Stock = FieldGunTurret,  Draws = false, Adapt = c => ArmCannon(c, S, GunElbow * S, GunArm(true, S)) ?? AdaptPod(c, 0.85f, new Vector3(4f, -4f, 6f)) },
                new SlotDefinition("right_arm")     { Name = "Right Side Weapon", Kind = "turret",      Width = 4, Height = 6, Stock = HowitzerTurret,  Draws = false, Adapt = c => ArmCannon(c, S, GunElbow * S, GunArm(false, S)) ?? AdaptPod(c, 0.85f, new Vector3(-4f, -4f, 6f)) },
                new SlotDefinition("dorsal_pod")    { Name = "Dorsal Turret Pod", Kind = "turret",      Width = 4, Height = 6, Stock = RocketPodTurret, Draws = false, Adapt = c => AdaptPod(c, 0.90f) },
                new SlotDefinition("power_core")    { Name = "Skeleton Power Core", Kind = "stobe_core", Width = 3, Height = 3, Stock = CoreSiege,       Draws = false },
                new SlotDefinition("chassis_armor") { Name = "Chassis Armor Plating", Kind = "stobe_armor", Width = 4, Height = 4, Stock = ArmorHeavy,  Draws = false },
            ],
            Weapons = [leftArm, rightArm, dorsalPod],
            Templates =
            [
                new VehicleTemplate("artillery") { Components = new Dictionary<string, ComponentDefinition> { ["left_arm"] = HowitzerTurret, ["right_arm"] = HowitzerTurret, ["dorsal_pod"] = TwinFlakTurret } },
                new VehicleTemplate("skirmisher") { Components = new Dictionary<string, ComponentDefinition> { ["left_arm"] = TwinFlakTurret, ["right_arm"] = TwinFlakTurret, ["dorsal_pod"] = RocketPodTurret, ["power_core"] = CoreOverclock } },
            ],
        };
    }

    // ---------------------------------------------------------
    // Scrap Strider ("pza-scout-strider"): Compact Light Modular Skeleton Exo-Walker
    // ---------------------------------------------------------

    static VehicleDefinition BuildStriderDefinition()
    {
        const float S = 0.11f; // ~11.6 m light nimble scout/exo-walker that fits through city streets!
        const float PelvisY = -14f;
        var waist = new Vector3(0f, PelvisY + BehemothRig.Waist.Y * S, 0f);
        var neck = waist + BehemothRig.Neck * S;
        var shL = waist + BehemothRig.ShoulderL * S;
        var shR = waist + BehemothRig.ShoulderR * S;
        var seat = waist + new Vector3(0f, 10f, 3f);
        // rough: the accessory plate behind the neck, on the upper back. A first guess from the rig's numbers, not yet seen in game.
        var accessoryAt = neck + new Vector3(0f, 1.5f, -5f);

        static ComponentDefinition AdaptLight(ComponentDefinition comp, float side)
        {
            if (comp.Weapon is null) return comp;
            var scaledParts = comp.Weapon.Parts.Select(p => p with { Offset = new Vector3(2f * side, -2f, 6f), Scale = p.Scale * 0.58f }).ToArray();
            return comp with
            {
                Weapon = comp.Weapon with
                {
                    Carriage = null,
                    Parts = scaledParts,
                    Muzzle = new Vector3(2f * side, -2f, 12.5f),
                },
            };
        }

        var leftArm = new WeaponStationDefinition("strider_left_arm", shL, 0f)
        {
            Name = "Left Arm Hardpoint",
            Operator = WeaponOperator.Driver,
            Carriage = new CarriageDefinition { Left = 1.35f, Right = 0.55f, Down = 0.90f, Up = 1.25f, TurnRate = 3.4f },
            Places = [new WeaponPlace(Vector3.Zero) { Slot = "left_arm" }],
        };
        var rightArm = new WeaponStationDefinition("strider_right_arm", shR, 0f)
        {
            Name = "Right Arm Hardpoint",
            Operator = WeaponOperator.Driver,
            Carriage = new CarriageDefinition { Left = 0.55f, Right = 1.35f, Down = 0.90f, Up = 1.25f, TurnRate = 3.4f },
            Places = [new WeaponPlace(Vector3.Zero) { Slot = "right_arm" }],
        };

        var walker = new WalkerDefinition
        {
            Stand = 0.88f,
            StepHeight = 14f,
            Stomp = 0.45f,
            Flight = 0.12f,
            TurnRate = 2.1f,
            Acceleration = 90f,
            BackShare = 0.75f,
            AnkleTilt = ClimbAnkle(),
            KnockSpeed = 95f,
            Recovery = 1.0f,
            RiseSeconds = 2.2f,
            Legs =
            [
                new LegDefinition(new Vector3(BehemothRig.HipL.X * S, PelvisY, 0f)) { Thigh = BehemothRig.ThighLen * S, Shin = BehemothRig.ShinLen * S, Ankle = BehemothRig.AnkleHeight * S, Sole = new Vector2(10f, 16f), SoleAhead = 2f, Group = 0, Knee = KneeBend.Forward, ThighMesh = "pza_stobe_vf_thigh_l.mesh", ShinMesh = "pza_stobe_vf_shin_l.mesh", FootMesh = "pza_stobe_vf_foot_l.mesh" },
                new LegDefinition(new Vector3(BehemothRig.HipR.X * S, PelvisY, 0f)) { Thigh = BehemothRig.ThighLen * S, Shin = BehemothRig.ShinLen * S, Ankle = BehemothRig.AnkleHeight * S, Sole = new Vector2(10f, 16f), SoleAhead = 2f, Group = 1, Knee = KneeBend.Forward, ThighMesh = "pza_stobe_vf_thigh_r.mesh", ShinMesh = "pza_stobe_vf_shin_r.mesh", FootMesh = "pza_stobe_vf_foot_r.mesh" },
            ],
        }.Paced(165f);

        return new VehicleDefinition(StriderId)
        {
            Name = "Scrap Strider Exo-Walker",
            Size = new Vector3(24f, 30f, 20f),
            Mass = 4800f,
            DesignLoad = 900f,
            Power = VehiclePower.Engine(520000f),
            TopSpeed = 165f,
            Health = 1450f,
            Walker = walker,
            Impacts = new CharacterImpacts { MinSpeed = 25f, HeavyMass = 1200f, Blunt = 90f, Cut = 25f },
            Blast = ShellDefinition.Warhead with { Reach = 70f, Blunt = 180f, Cut = 100f, Damage = 140f, Impulse = 2600f },
            EngineSound = new EngineSoundDefinition(800f, 3200f) { Kind = EngineKind.Inline4 },
            Parts =
            [
                new VehiclePart(BehemothRig.Pelvis) { Offset = new Vector3(0f, PelvisY, 0f), Scale = S },
                new VehiclePart(BehemothRig.Torso)  { Offset = waist, Scale = S },
                new VehiclePart(BehemothRig.Head)   { Offset = neck, Scale = S },
                new VehiclePart(AccessoryPlateMesh) { Offset = accessoryAt },
            ],
            Seats = [new SeatDefinition(seat) { Name = "Strider Pilot", Driver = true, Secured = true, Sheltered = false }],
            Slots =
            [
                new SlotDefinition("left_arm")      { Name = "Left Arm Hardpoint",   Kind = "turret",      Width = 4, Height = 6, Stock = TwinFlakTurret,  Draws = false, Adapt = c => ArmCannon(c, S, GunElbow * S, GunArm(true, S)) ?? AdaptLight(c, +1f) },
                new SlotDefinition("right_arm")     { Name = "Right Arm Hardpoint",  Kind = "turret",      Width = 4, Height = 6, Stock = RocketPodTurret, Draws = false, Adapt = c => ArmCannon(c, S, GunElbow * S, GunArm(false, S)) ?? AdaptLight(c, -1f) },
                new SlotDefinition("power_core")    { Name = "Skeleton Power Core",  Kind = "stobe_core",  Width = 3, Height = 3, Stock = CoreOverclock,   Draws = false },
                new SlotDefinition("chassis_armor") { Name = "Chassis Armor Plating", Kind = "stobe_armor", Width = 4, Height = 4, Stock = ArmorScrap,     Draws = false },
                AccessorySlot("accessory_back", accessoryAt, RadarDish),
            ],
            Weapons = [leftArm, rightArm],
            Templates =
            [
                new VehicleTemplate("raider") { Components = new Dictionary<string, ComponentDefinition> { ["left_arm"] = TwinFlakTurret, ["right_arm"] = FieldGunTurret, ["power_core"] = CoreOverclock } },
                new VehicleTemplate("rocket_scout") { Components = new Dictionary<string, ComponentDefinition> { ["left_arm"] = RocketPodTurret, ["right_arm"] = RocketPodTurret, ["power_core"] = CoreOverclock } },
            ],
        };
    }

    // ---------------------------------------------------------
    // Custom IVehicleWeapon implementations (deterministic, saved & hashed)
    // ---------------------------------------------------------

    sealed class FoundryShellCannon(ShellDefinition shell, float range, float minRange, float reload) : IVehicleWeapon
    {
        const int Wait = 0, Numbers = 1;

        public static readonly ShellDefinition FieldShell = new("pza_stobe_field_shell")
        {
            Elevation = 0.22f,
            Gravity = 160f,
            Lifetime = 12f,
            FireSize = 1.15f,
            SoundSize = 1.2f,
            Parts = [new VehiclePart("pza_shell_field.mesh") { Scale = 1.8f }],
            Blast = ShellDefinition.Warhead with { Reach = 65f, Blunt = 240f, Cut = 140f, Damage = 140f, Impulse = 3200f },
        };

        public static readonly ShellDefinition HowitzerShell = new("pza_foundry_how_shell")
        {
            Elevation = 0.72f,
            Gravity = 150f,
            Lifetime = 16f,
            FireSize = 1.55f,
            SoundSize = 1.5f,
            Parts = [new VehiclePart("pza_shell_how.mesh") { Scale = 2.0f }],
            Blast = ShellDefinition.Warhead with { Reach = 95f, Blunt = 300f, Cut = 180f, Damage = 220f, Impulse = 4800f },
        };

        public static readonly WeaponDefinition FieldWeapon = new(new FoundryShellCannon(FieldShell, 1800f, 85f, 2.4f))
        {
            Memory = Numbers,
            Shells = [FieldShell],
            Sound = new ShotSoundDefinition { Calibre = 2.0f },
            Recoil = new RecoilDefinition { Kick = 0.14f, Shake = 0.25f, Push = 3.2f, Tip = 0.045f },
        };

        public static readonly WeaponDefinition HowitzerWeapon = new(new FoundryShellCannon(HowitzerShell, 2200f, 180f, 4.2f))
        {
            Memory = Numbers,
            Shells = [HowitzerShell],
            Sound = new ShotSoundDefinition { Calibre = 2.4f },
            Recoil = new RecoilDefinition { Kick = 0.18f, Shake = 0.2f, Push = 4.5f, Tip = 0.06f },
        };

        public WeaponFacts Facts(WeaponTick tick) =>
            new(range, 1e5f) { Ready = true, Tolerance = 6f, Elevation = shell.Elevation, MinRange = minRange };

        public void Work(WeaponTick tick)
        {
            var m = tick.Memory;
            m[Wait] = MathF.Max(0f, m[Wait] - tick.Seconds);
            if (m[Wait] > 0f || !tick.Bears) return;

            var point = tick.World.Characters.Previous[tick.Target].Position;
            var burst = tick.Station.Landing(shell, tick.Muzzle, point);
            float reach = shell.Blast.Reach;
            if (tick.Station.Crowd(point, burst, reach, reach, enough: 1).Friends > 0) return;
            if (!tick.Launch(shell, point)) return;

            m[Wait] = reload;
        }
    }

    sealed class FoundryRocketPod : IVehicleWeapon
    {
        const int Wait = 0, SalvoLeft = 1, Numbers = 2;
        const int Tubes = 6;
        const float Range = 1750f, MinRange = 110f, Ripple = 0.22f, Reload = 7.5f;

        public static readonly ShellDefinition Rocket = new("pza_foundry_pod_rocket")
        {
            Elevation = 0.42f,
            Gravity = 150f,
            Lifetime = 14f,
            FireSize = 0.9f,
            SoundSize = 0.9f,
            Parts = [new VehiclePart("pza_rocket.mesh") { Scale = 1.0f }],
            Blast = ShellDefinition.Warhead with { Reach = 50f, Blunt = 200f, Cut = 120f, Damage = 110f, Impulse = 2200f },
        };

        public static readonly WeaponDefinition Weapon = new(new FoundryRocketPod())
        {
            Memory = Numbers,
            Shells = [Rocket],
            Sound = new ShotSoundDefinition { Kind = ShotKind.Rocket, Calibre = 1.1f },
            Recoil = new RecoilDefinition { Kick = 0.04f, Shake = 0.35f, Push = 0.8f, Tip = 0.015f },
        };

        public WeaponFacts Facts(WeaponTick tick) =>
            new(Range, 1e5f) { Ready = true, Tolerance = 7f, Elevation = Rocket.Elevation, MinRange = MinRange };

        public void Work(WeaponTick tick)
        {
            var m = tick.Memory;
            m[Wait] = MathF.Max(0f, m[Wait] - tick.Seconds);
            if (m[Wait] > 0f || !tick.Bears) return;

            var point = tick.World.Characters.Previous[tick.Target].Position;
            var burst = tick.Station.Landing(Rocket, tick.Muzzle, point);
            float reach = Rocket.Blast.Reach;
            if (tick.Station.Crowd(point, burst, reach, reach, enough: 1).Friends > 0) return;

            int left = (int)m[SalvoLeft];
            if (left <= 0) left = Tubes;
            var scatter = new Vector3((tick.Roll(0) - 0.5f) * 32f, 0f, (tick.Roll(1) - 0.5f) * 32f);
            if (!tick.Launch(Rocket, point + scatter)) return;

            left--;
            m[SalvoLeft] = left;
            m[Wait] = left > 0 ? Ripple : Reload;
        }
    }
    } // end VfImpl
#endif
}
