// Stobe's Foundry by PZA: Behemoth ("Iron Giant") simulation, companion AI, kneel, stomp/sweep, multi-box HitBox, and 15-part breakup.
// Author: PZA. Licence: GPLv3 or later.
// Simulation side (serial SlowWorld tick, deterministic, hashed). Renders in AirFrame from BehemothView / BehemothDebrisView snapshots.
using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Carriers;

namespace PZA.AirCombat.Meitou;

/// <summary>Console / API command for Behemoths: spawn, spawn_rival, duel, auto, faction, walk, follow, mount, dismount, drive, fly, land, kneel, stand, stomp, sweep, fire, strike, stop, detonate, clear.</summary>
public sealed record BehemothCommand(string Ask, int Id = 0, Vector3 At = default, float Scale = BehemothRig.ScaleIronGiant,
    bool CylinderHead = false, float Yaw = 0f, CharacterId Target = default, float Forward = 0f, float Turn = 0f, string? Town = null,
    float Altitude = 2200f, byte Team = 0, bool Autonomous = false, int Faction = -1) : SimCommand;

/// <summary>One live Behemoth as AirFrame sees it (world-space pelvis, yaw, scale, gait, kneel, flight, action pose, and solved leg targets).</summary>
public readonly record struct BehemothView(
    int Id, Vector3 Pos, float Yaw, float Scale, bool CylinderHead,
    float Speed, float GaitPhase, float Dip, float ArmSwing, float HeadYaw,
    float KneelBlend, byte ActionKind, float ActionU,
    Vector3 AnkleL, Vector3 AnkleR, float Hp, float MaxHp, bool HasRider,
    float Altitude = 0f, float FlightBlend = 0f, float PitchTilt = 0f, bool ThrustersOn = false, float FlightPhase = 0f,
    float AscentPose = 0f, float DescentPose = 0f,
    bool LaserActive = false, Vector3 LaserEnd = default, float LaserPower = 0f, float LaserChargeU = 0f, bool Boost = false,
    float TakeoffU = 0f, float TakeoffBlend = 0f, bool ArmGuns = true, CharacterId Rider = default,
    byte Team = 0, bool Autonomous = false, int Faction = -1);

/// <summary>One detached tumbling Behemoth part after detonation (machinima breakup debris).</summary>
public readonly record struct BehemothDebrisView(int Id, string Mesh, Vector3 Pos, Quaternion Rot, float Scale);

public sealed class Behemoths
{
    public const int MaxBehemoths = 6;
    public const int MaxDebris = 96;
    public const float DebrisLifeSeconds = 45f;
    public const float BaseHp = 1200f;          // HP at Iron Giant scale (0.22x); scales linearly with size (~2700 Titan, ~5400 Canon)
    public const float StompDuration = 1.4f;
    public const float SweepDuration = 1.3f;
    public const float PalmFireDuration = 1.25f;
    public const float StrikeDuration = 1.6f;
    public const float LaserDuration = 3.65f;
    public const float LaserCharge = 0.75f;
    public const float LaserStop = 3.25f;
    public const float TakeoffDuration = 1.65f;
    public const float TakeoffIgnite = 0.55f;
    public const float ArmFieldDuration = 1.15f;
    public const float ArmFlakDuration = 1.35f;
    public const int ArmFlakBurstCount = 5;
    public const float RoarDuration = 2.40f;
    public const float LandDuration = 1.95f;
    public const int PalmSalvoCount = 3;

    sealed class FootState
    {
        public Vector3 Planted, SwingFrom, SwingTo;
        public float PlantedYaw;
        public bool Swinging;
        public float SwingU;
    }

    sealed class Behemoth
    {
        public int Id;
        public Vector3 Pos;         // ground point under pelvis
        public float Yaw, Speed, Scale;
        public float Hp, MaxHp;
        public bool CylinderHead;
        public bool HasGoal;
        public Vector3 Goal;
        public CharacterId FollowTarget = CharacterId.None;
        public CharacterId Rider = CharacterId.None;
        public Vector3 SeatPos;
        public bool PilotDrive;
        public float DriveForward, DriveTurn;
        public bool Kneeling;
        public float KneelBlend;    // 0 = standing, 1 = kneeling
        public byte ActionKind;     // 0 = none, 1 = stomp, 2 = sweep, 3 = palm fire
        public float ActionAge;
        public int ActionFiredCount;
        public Vector3 FireAim;
        public bool HasFireAim;
        public Vector3 LaserNow;
        public CharacterId PendingRider = CharacterId.None;
        public bool PendingDismount;
        public float MountPause;
        public bool Flying;
        public bool Boost;
        public bool ArmGuns = true;
        public float TargetAlt;
        public float Altitude;
        public float FlightBlend;
        public float PitchTilt;
        public float FlightPhase;
        public float AscentPose;
        public float DescentPose;
        public float TakeoffAge = -1f;
        public float CrushCooldown;
        public float WashCooldown;
        public float GaitPhase;
        public float SinceImpact = 10f;
        public float HeadYaw;
        public int NextSwingFoot;   // 0 = left, 1 = right
        public FootState Left = new(), Right = new();
        // Autonomy & Kaiju Duel AI state
        public byte Team;           // 0 = Allied Stobe, 1 = Rival / Rogue Behemoth
        public int Faction = -1;    // real Kenshi faction id (>= 0), or -2 = Rogue Behemoth (hostile to all)
        public bool Autonomous;
        public bool FireAimHigh;    // true when aiming at a tall Behemoth torso / air target
        public uint AiRng;
        public float AiAttackCooldown;
        public float AiLaserCooldown;
        public float AiLeapCooldown;
        public float AiRoarCooldown;
        public float AiStrafeSign = 1f;
        public float AiStrafeTimer;
        public bool AiLeaping;
        public Vector3 AiLeapTarget;
        public Vector3 AiLookAt;
        public bool HasAiLookAt;
        // Coordinated City Assault AI state
        public string AssaultTown = "";
        public byte AssaultRole;          // 1 = Alpha (Siege Lead), 2 = Bravo (Flanker/Screen)
        public string AssaultBuildingKey = "";
        public bool AssaultGateRoared;
    }

    sealed class Debris
    {
        public int Id;
        public string Mesh = "";
        public Vector3 Pos, Vel, Spin;
        public Quaternion Rot = Quaternion.Identity;
        public float Scale, Radius, Age;
        public bool Resting;
    }

    readonly List<Behemoth> _list = [];
    readonly List<Debris> _debris = [];
    readonly Dictionary<int, long> _lastBarkTick = [];   // per-slot cooldown so NPC panic barks roll naturally without spam
    int _nextId, _nextDebrisId;

    static readonly string[] HolyNationPanic =
    [
        "Skeleton!! A giant agent of Narko!!",
        "By Okran's light—what unholy abomination is that?!",
        "A metal demon! Sound the alarm! Purge it!!",
        "Narko's iron devil walks the earth! Okran save us!!",
        "The ancient Skeletons have returned! Run!!",
        "Heresy! A towering Skeleton! Call the High Inquisitor!!",
        "Okran preserve us... it's a Behemoth!",
        "Darkened metal! Filthy Skeleton fiend—stay back!!",
    ];

    static readonly string[] WastelandPanic =
    [
        "Is that... a Behemoth?! I thought they were all dead in Obedience!",
        "By the First Empire... RUN!!",
        "What in the wasteland is THAT thing?!",
        "A walking mountain of iron! Get out of its way!!",
    ];
    bool _detonating;
    int _immuneBehemothId;
    CharacterId _exemptRider = CharacterId.None;

    /// <summary>True while a Behemoth is firing its own stomp/sweep so its shoulder rider is never knocked off or hurt.</summary>
    public bool IsExemptRider(CharacterId id) => !_exemptRider.IsNone && _exemptRider == id;

    static float GroundAt(World world, float x, float z, float hintY)
    {
        float gy = world.Walkability.GroundHeight(x, z, float.IsFinite(hintY) ? hintY + 300f : 100000f);
        return float.IsFinite(gy) ? gy : (float.IsFinite(hintY) ? hintY : 0f);
    }

    static Vector3 ForwardOf(float yaw) => new(MathF.Sin(yaw), 0f, MathF.Cos(yaw));
    static Vector3 LeftOf(float yaw) => new(MathF.Cos(yaw), 0f, -MathF.Sin(yaw));

    static Vector3 StandingAnkle(World world, Vector3 pos, float yaw, float scale, bool left)
    {
        var hip = left ? BehemothRig.HipL : BehemothRig.HipR;
        var fwd = ForwardOf(yaw);
        var lft = LeftOf(yaw);
        float wx = pos.X + (lft.X * hip.X + fwd.X * hip.Z) * scale;
        float wz = pos.Z + (lft.Z * hip.X + fwd.Z * hip.Z) * scale;
        float gy = GroundAt(world, wx, wz, pos.Y);
        return new(wx, gy + BehemothRig.AnkleHeight * scale, wz);
    }

    Behemoth? Find(int id) => id > 0 ? _list.Find(x => x.Id == id) : (_list.Count > 0 ? _list[^1] : null);

    public void Command(World world, BehemothCommand c, Action<string> note, Action<Vector3, byte> fx,
        Action<Vector3, float, float, string, byte> blast, Action<Vector3, Vector3, float>? onCityAssault = null)
    {
        switch (c.Ask)
        {
            case "mount":
            {
                var b = Find(c.Id);
                if (b is null) { note("behemoth mount: none spawned"); return; }
                var who = c.Target.IsNone ? FirstPlayer(world) : c.Target;
                if (who.IsNone || !world.Characters.TryResolveNext(who, out int rslot)
                    || world.Characters.Cold(rslot) is not { Medical: { Dead: false, Incapacitated: false } })
                {
                    note("behemoth mount: character gone or down");
                    return;
                }
                if (!b.Rider.IsNone && b.Rider != who) Dismount(world, b, note);
                b.PendingRider = who;
                b.PendingDismount = false;
                b.MountPause = 0f;
                b.FollowTarget = CharacterId.None;
                b.HasGoal = false;
                b.PilotDrive = false;
                b.Kneeling = true;   // kneel down first so the rider boards at low height, then stand back up!
                note($"behemoth {b.Id} kneeling to mount c:{who.Slot}.{who.Generation}");
                return;
            }
            case "dismount":
            {
                var b = Find(c.Id);
                if (b is null || b.Rider.IsNone) { note("behemoth dismount: no rider"); return; }
                b.PendingRider = CharacterId.None;
                b.PendingDismount = true;
                b.MountPause = 0f;
                b.PilotDrive = false;
                b.HasGoal = false;
                b.Flying = false;
                b.TargetAlt = 0f;
                b.Kneeling = true;   // land (if airborne) and kneel down to set the rider gently on the ground, then stand back up!
                note($"behemoth {b.Id} {(b.Altitude > 5f ? "landing & " : "")}kneeling to dismount c:{b.Rider.Slot}.{b.Rider.Generation}");
                return;
            }
            case "fly":
            {
                var b = Find(c.Id);
                if (b is null) { note("behemoth fly: none spawned"); return; }
                float alt = float.IsFinite(c.Altitude) && c.Altitude > 0f ? Math.Clamp(c.Altitude, 80f, 8000f) : 2200f;
                b.Flying = true;
                b.TargetAlt = alt;
                b.Kneeling = false;
                b.PendingRider = CharacterId.None;
                b.PendingDismount = false;
                if (b.Altitude < 15f) b.TakeoffAge = 0f;
                else fx(b.Pos, 2);
                Counters.Add("behemoth.fly");
                note($"behemoth {b.Id} crouching & igniting foot thrusters -> {alt / 10f:0} m altitude!");
                return;
            }
            case "boost":
            {
                var b = Find(c.Id);
                if (b is null) { note("behemoth boost: none spawned"); return; }
                b.Boost = !b.Boost;
                note($"behemoth {b.Id} flight afterburner {(b.Boost ? "ON (supersonic)" : "off (cruise)")}");
                Counters.Add(b.Boost ? "behemoth.boost_on" : "behemoth.boost_off");
                return;
            }
            case "armguns":
            {
                var b = Find(c.Id);
                if (b is null) { note("behemoth armguns: none spawned"); return; }
                b.ArmGuns = !b.ArmGuns;
                note($"behemoth {b.Id} forearm Field Gun & Flak Gun {(b.ArmGuns ? "ATTACHED" : "detached")}");
                Counters.Add(b.ArmGuns ? "behemoth.armguns_on" : "behemoth.armguns_off");
                return;
            }
            case "land":
            {
                var b = Find(c.Id);
                if (b is null) { note("behemoth land: none spawned"); return; }
                b.Flying = false;
                b.TargetAlt = 0f;
                Counters.Add("behemoth.land");
                note($"behemoth {b.Id} descending to land");
                return;
            }
            case "drive":
            {
                var b = Find(c.Id);
                if (b is null) { note("behemoth drive: none spawned"); return; }
                if (b.ActionKind != 0) return;   // stay halted during stomp / sweep / fire / strike
                b.PilotDrive = MathF.Abs(c.Forward) > 0.01f || MathF.Abs(c.Turn) > 0.01f;
                b.DriveForward = float.IsFinite(c.Forward) ? Math.Clamp(c.Forward, -1f, 1f) : 0f;
                b.DriveTurn = float.IsFinite(c.Turn) ? Math.Clamp(c.Turn, -1f, 1f) : 0f;
                if (b.PilotDrive) { b.HasGoal = false; b.FollowTarget = CharacterId.None; b.Kneeling = false; }
                return;
            }
            case "fire":
            case "strike":
            case "laser":
            case "field":
            case "flak":
            {
                var b = Find(c.Id);
                if (b is null) { note($"behemoth {c.Ask}: none spawned"); return; }
                if (c.Ask is "field" or "flak" && !b.ArmGuns) { note($"behemoth {b.Id} {c.Ask}: arm guns detached"); return; }
                if (b.ActionKind != 0) { note($"behemoth {b.Id} busy"); return; }
                b.Kneeling = false;
                b.HasGoal = false;
                b.PilotDrive = false;
                b.DriveForward = 0f;
                b.DriveTurn = 0f;
                b.Speed = 0f;
                b.ActionAge = 0f;
                b.ActionFiredCount = 0;
                bool hasTarget = false;
                if (!string.IsNullOrWhiteSpace(c.Town))
                {
                    if (FindTown(world, c.Town) is { } tpos)
                    {
                        var aim = tpos;
                        aim.Y = GroundAt(world, aim.X, aim.Z, b.Pos.Y) + 15f;
                        b.FireAim = aim;
                        b.HasFireAim = true;
                        hasTarget = true;
                        b.Yaw = MathF.Atan2(aim.X - b.Pos.X, aim.Z - b.Pos.Z);
                    }
                    else
                    {
                        note($"behemoth {c.Ask}: unknown town '{c.Town}'");
                        return;
                    }
                }
                else if (AirMath.Ok(new Vector3(c.At.X, 0f, c.At.Z)) && (c.At.X != 0f || c.At.Z != 0f))
                {
                    var aim = c.At;
                    aim.Y = GroundAt(world, aim.X, aim.Z, b.Pos.Y) + 15f;
                    b.FireAim = aim;
                    b.HasFireAim = true;
                    hasTarget = true;
                    b.Yaw = MathF.Atan2(aim.X - b.Pos.X, aim.Z - b.Pos.Z);
                }
                else
                {
                    b.HasFireAim = false;
                }
                b.FireAimHigh = false;
                if (c.Ask == "laser")
                {
                    if (!hasTarget)
                    {
                        float fwdDist = b.Altitude > 25f ? 1400f : 1800f;
                        var p = b.Pos + ForwardOf(b.Yaw) * fwdDist;
                        p.Y = GroundAt(world, p.X, p.Z, b.Pos.Y) + 10f;
                        b.FireAim = p;
                        b.HasFireAim = true;
                    }
                    b.LaserNow = b.FireAim;
                    b.ActionKind = 5;
                    fx(b.Pos + new Vector3(0f, 120f * b.Scale, 0f), 25);   // anime plasma charge-up whine!
                    Counters.Add("behemoth.laser");
                    note($"behemoth {b.Id} charging nuclear chest & eye lasers on {AirSystem.V(b.FireAim)}!");
                    return;
                }
                if (c.Ask == "field")
                {
                    b.ActionKind = 6;
                    Counters.Add("behemoth.arm_field");
                    note($"behemoth {b.Id} aiming left-arm Field Gun{(hasTarget ? " on " + AirSystem.V(b.FireAim) : "")}!");
                    return;
                }
                if (c.Ask == "flak")
                {
                    b.ActionKind = 7;
                    Counters.Add("behemoth.arm_flak");
                    note($"behemoth {b.Id} aiming right-arm Flak Gun ({ArmFlakBurstCount}-round burst){(hasTarget ? " on " + AirSystem.V(b.FireAim) : "")}!");
                    return;
                }
                float range = hasTarget ? Ballistic.Range(b.Pos, b.FireAim) : 0f;
                bool ballistic = c.Ask == "strike" || (hasTarget && range >= Ballistic.MinRange);
                if (ballistic && !hasTarget) { note("behemoth strike: needs <x_m> <z_m>"); return; }
                b.ActionKind = ballistic ? (byte)4 : (byte)3;
                note(ballistic
                    ? $"behemoth {b.Id} locking long-range ballistic strike on {AirSystem.V(b.FireAim)} ({range / 10:0} m)!"
                    : $"behemoth {b.Id} raising palm to fire {PalmSalvoCount} rockets!");
                return;
            }
            case "spawn":
            {
                SpawnOne(world, c.At, c.Scale, c.CylinderHead, c.Yaw, c.Team, c.Autonomous, c.Faction, note, fx);
                return;
            }
            case "spawn_rival":
            {
                var ally = _list.Find(x => x.Team == 0) ?? (_list.Count > 0 ? _list[0] : null);
                float sc = ally is not null ? ally.Scale : BehemothMath.ClampScale(c.Scale);
                Vector3 at;
                float yaw;
                if (ally is not null)
                {
                    float offset = MathF.Max(320f, 1500f * sc);
                    var fwd = ForwardOf(ally.Yaw);
                    at = ally.Pos + fwd * offset;
                    yaw = BehemothMath.WrapAngle(ally.Yaw + MathF.PI);
                    ally.Autonomous = true;
                    ally.Kneeling = false;
                    ally.PilotDrive = false;
                }
                else
                {
                    at = c.At;
                    yaw = float.IsFinite(c.Yaw) ? BehemothMath.WrapAngle(c.Yaw) : 0f;
                }
                var rival = SpawnOne(world, at, sc, c.CylinderHead, yaw, team: 1, autonomous: true, c.Faction, note, fx);
                if (rival is not null)
                {
                    Counters.Add("behemoth.spawn_rival");
                    note($"behemoth {rival.Id} (RIVAL) entered the arena — autonomous kaiju duel engaged!");
                }
                return;
            }
            case "duel":
            {
                float sc = BehemothMath.ClampScale(c.Scale);
                var ally = _list.Find(x => x.Team == 0);
                var rival = _list.Find(x => x.Team != 0);
                float halfSep = MathF.Max(180f, 850f * sc);
                var center = c.At;
                if (!AirMath.Ok(new Vector3(center.X, 0f, center.Z)))
                {
                    if (ally is not null) center = ally.Pos + ForwardOf(ally.Yaw) * halfSep;
                    else { note("behemoth duel: bad coordinates"); return; }
                }
                if (ally is null)
                {
                    var pA = center - new Vector3(halfSep, 0f, 0f);
                    ally = SpawnOne(world, pA, sc, c.CylinderHead, MathF.PI * 0.5f, team: 0, autonomous: true, -1, note, fx);
                }
                else
                {
                    ally.Autonomous = true;
                    ally.Kneeling = false;
                    ally.PilotDrive = false;
                }
                if (rival is null)
                {
                    var pB = ally is not null
                        ? ally.Pos + ForwardOf(ally.Yaw) * (halfSep * 2f)
                        : center + new Vector3(halfSep, 0f, 0f);
                    float yawB = ally is not null ? BehemothMath.WrapAngle(ally.Yaw + MathF.PI) : -MathF.PI * 0.5f;
                    rival = SpawnOne(world, pB, ally?.Scale ?? sc, c.CylinderHead, yawB, team: 1, autonomous: true, -2, note, fx);
                }
                else
                {
                    rival.Autonomous = true;
                    rival.Kneeling = false;
                    rival.PilotDrive = false;
                }
                if (ally is not null && rival is not null)
                {
                    Counters.Add("behemoth.duel_started");
                    note($"KAIJU DUEL: behemoth {ally.Id} (Stobe) vs behemoth {rival.Id} (Rival)!");
                }
                return;
            }
            case "assault":
            {
                var aggro = world.SystemOf<global::Meitou.Simulation.Aggro.AggroSystem>();
                var tdata = aggro?.Towns;
                if (tdata is null) { note("behemoth assault: town data unavailable"); return; }
                var site = FindAssaultSite(tdata, c.Town, c.At);
                if (site is null)
                {
                    note(string.IsNullOrWhiteSpace(c.Town)
                        ? "behemoth assault: no Holy Nation city found"
                        : $"behemoth assault: unknown town '{c.Town}'");
                    return;
                }
                float sc = BehemothMath.ClampScale(c.Scale);
                var townPos = site.Position;
                // Approach from camera direction (or SW if camera is already inside town)
                var fromDir = new Vector3(c.At.X - townPos.X, 0f, c.At.Z - townPos.Z);
                if (!AirMath.Ok(fromDir) || fromDir.LengthSquared() < 100f * 100f)
                    fromDir = new Vector3(-0.707f, 0f, 0.707f);
                else
                    fromDir = Vector3.Normalize(fromDir);
                var right = new Vector3(fromDir.Z, 0f, -fromDir.X);
                float approachYaw = MathF.Atan2(-fromDir.X, -fromDir.Z);

                // Compute true outer radius of the city so Alpha & Bravo deploy cleanly OUTSIDE the city walls!
                float townRadius = 900f;
                foreach (var tb in site.Buildings)
                {
                    float bdx = tb.Position.X - townPos.X, bdz = tb.Position.Z - townPos.Z;
                    float bd = MathF.Sqrt(bdx * bdx + bdz * bdz);
                    if (bd > townRadius) townRadius = bd;
                }
                townRadius = Math.Clamp(townRadius, 900f, 3200f);

                var allies = _list.Where(x => x.Team == 0).Take(2).ToList();
                float standDist = townRadius + 1400f;   // 140 m PAST the outermost building/wall so Alpha & Bravo visibly march in!
                float abreast = 340f;
                if (allies.Count < 1)
                {
                    var pA = townPos + fromDir * standDist - right * abreast;
                    if (SpawnOne(world, pA, sc, c.CylinderHead, approachYaw, team: 0, autonomous: true, -1, note, fx) is { } a)
                        allies.Add(a);
                }
                if (allies.Count < 2)
                {
                    var pB = townPos + fromDir * standDist + right * abreast;
                    if (SpawnOne(world, pB, allies[0].Scale, c.CylinderHead, approachYaw, team: 0, autonomous: true, -1, note, fx) is { } br)
                        allies.Add(br);
                }
                for (int i = 0; i < allies.Count; i++)
                {
                    var st = allies[i];
                    st.Autonomous = true;
                    st.Kneeling = false;
                    st.PilotDrive = false;
                    st.FollowTarget = CharacterId.None;
                    st.AssaultTown = site.Town.Name;
                    st.AssaultRole = (byte)(i + 1); // 1 = Alpha, 2 = Bravo
                    st.AssaultBuildingKey = "";
                    st.AssaultGateRoared = false;
                }
                int intact = CountIntactBuildings(world, tdata, site);
                onCityAssault?.Invoke(townPos, fromDir, townRadius);
                Counters.Add("behemoth.city_assault");
                string msg = $"STO-B CITY ASSAULT: {allies.Count}x Stobe (Alpha & Bravo) marching on {site.Town.Name} ({intact} intact structures)!";
                note(msg);
                world.Post(msg);
                return;
            }
            case "faction":
            {
                var b = Find(c.Id);
                if (b is null) { note("behemoth faction: none spawned"); return; }
                int fac = c.Faction;
                if (fac == -1 && !c.Target.IsNone && world.Characters.TryResolveNext(c.Target, out int fslot) && world.Characters.Cold(fslot) is { } fc)
                    fac = fc.Faction;
                if (fac == -1) fac = world.Player.Faction;
                b.Faction = fac;
                b.Team = fac == world.Player.Faction ? (byte)0 : (byte)1;
                Counters.Add("behemoth.faction_set");
                note($"behemoth {b.Id} assigned to faction {(fac == -2 ? "ROGUE" : fac.ToString())}");
                return;
            }
            case "auto":
            {
                var b = Find(c.Id);
                if (b is null) { note("behemoth auto: none spawned"); return; }
                b.Autonomous = !b.Autonomous;
                if (b.Autonomous)
                {
                    b.PilotDrive = false;
                    b.Kneeling = false;
                }
                else
                {
                    b.HasGoal = false;
                    b.AiLeaping = false;
                    b.HasAiLookAt = false;
                }
                Counters.Add(b.Autonomous ? "behemoth.auto_on" : "behemoth.auto_off");
                note($"behemoth {b.Id} autonomy {(b.Autonomous ? "ON (autonomous combat)" : "OFF")}");
                return;
            }
            case "walk":
            {
                var b = Find(c.Id);
                if (b is null) { note("behemoth walk: none spawned"); return; }
                var g = c.At;
                if (!AirMath.Ok(new Vector3(g.X, 0f, g.Z))) { note("behemoth walk: bad target"); return; }
                g.Y = GroundAt(world, g.X, g.Z, b.Pos.Y);
                b.FollowTarget = CharacterId.None;
                b.Kneeling = false;
                b.Goal = g;
                b.HasGoal = true;
                note($"behemoth {b.Id} walking to {AirSystem.V(g)}");
                return;
            }
            case "follow":
            {
                var b = Find(c.Id);
                if (b is null) { note("behemoth follow: none spawned"); return; }
                var target = c.Target.IsNone ? FirstPlayer(world) : c.Target;
                if (target.IsNone) { note("behemoth follow: no target character"); return; }
                b.FollowTarget = target;
                b.HasGoal = false;
                b.PilotDrive = false;
                b.Kneeling = false;
                note($"behemoth {b.Id} following c:{target.Slot}.{target.Generation}");
                return;
            }
            case "kneel":
            {
                var b = Find(c.Id);
                if (b is null) { note("behemoth kneel: none spawned"); return; }
                b.Kneeling = true;
                b.HasGoal = false;
                b.FollowTarget = CharacterId.None;
                note($"behemoth {b.Id} kneeling");
                return;
            }
            case "stand":
            {
                var b = Find(c.Id);
                if (b is null) { note("behemoth stand: none spawned"); return; }
                b.Kneeling = false;
                note($"behemoth {b.Id} standing up");
                return;
            }
            case "stomp":
            {
                var b = Find(c.Id);
                if (b is null) { note("behemoth stomp: none spawned"); return; }
                if (b.ActionKind != 0) { note($"behemoth {b.Id} busy"); return; }
                b.Kneeling = false;
                b.ActionKind = 1;
                b.ActionAge = 0f;
                b.ActionFiredCount = 0;
                note($"behemoth {b.Id} stomping!");
                return;
            }
            case "sweep":
            {
                var b = Find(c.Id);
                if (b is null) { note("behemoth sweep: none spawned"); return; }
                if (b.ActionKind != 0) { note($"behemoth {b.Id} busy"); return; }
                b.Kneeling = false;
                b.ActionKind = 2;
                b.ActionAge = 0f;
                b.ActionFiredCount = 0;
                note($"behemoth {b.Id} arm sweep!");
                return;
            }
            case "stop":
            {
                foreach (var b in _list) if (c.Id == 0 || b.Id == c.Id) { b.HasGoal = false; b.FollowTarget = CharacterId.None; b.PilotDrive = false; b.Autonomous = false; b.AiLeaping = false; b.HasAiLookAt = false; }
                note("behemoth stopped");
                return;
            }
            case "wow":
            {
                var b = Find(c.Id);
                if (b is null) { note("behemoth wow: none spawned"); return; }
                if (b.ActionKind == 0)
                {
                    b.ActionKind = 8;
                    b.ActionAge = 0f;
                    b.ActionFiredCount = 0;
                }
                fx(b.Pos + new Vector3(0f, b.Altitude + 95f * b.Scale, 0f), 19);
                Counters.Add("behemoth.wow");
                note($"behemoth {b.Id} wow");
                return;
            }
            case "detonate":
            {
                var b = Find(c.Id);
                if (b is null) { note("behemoth detonate: none spawned"); return; }
                Detonate(world, b, note, fx, blast);
                return;
            }
            case "clear":
            {
                foreach (var b in _list) if (!b.Rider.IsNone) Dismount(world, b, note);
                int n = _list.Count, d = _debris.Count;
                _list.Clear();
                _debris.Clear();
                note($"behemoth cleared ({n} giants, {d} debris)");
                return;
            }
        }
    }

    Behemoth? SpawnOne(World world, Vector3 at, float scale, bool cylinderHead, float yaw, byte team, bool autonomous, int faction,
        Action<string> note, Action<Vector3, byte> fx)
    {
        if (_list.Count >= MaxBehemoths) { note("behemoth refused: too many active"); return null; }
        float sc = BehemothMath.ClampScale(scale);
        if (!AirMath.Ok(new Vector3(at.X, 0f, at.Z))) { note("behemoth refused: bad coordinates"); return null; }
        at.Y = GroundAt(world, at.X, at.Z, at.Y);
        float y = float.IsFinite(yaw) ? BehemothMath.WrapAngle(yaw) : 0f;
        float maxHp = BaseHp * (sc / BehemothRig.ScaleIronGiant);
        int id = ++_nextId;
        int resolvedFaction = faction != -1 ? faction : (team == 0 ? world.Player.Faction : -2);
        var b = new Behemoth
        {
            Id = id, Pos = at, Yaw = y, Scale = sc, CylinderHead = cylinderHead, Hp = maxHp, MaxHp = maxHp,
            Team = team, Faction = resolvedFaction, Autonomous = autonomous,
            AiRng = (uint)(id * 2654435761u ^ 0x9E3779B9u),
            AiStrafeSign = (id & 1) == 0 ? 1f : -1f,
            AiLaserCooldown = 4.5f + (id % 3) * 1.5f,
            AiLeapCooldown = 9.0f + (id % 2) * 3.0f,
        };
        b.Left.Planted = StandingAnkle(world, at, y, sc, true);
        b.Right.Planted = StandingAnkle(world, at, y, sc, false);
        b.Left.PlantedYaw = b.Right.PlantedYaw = y;
        _list.Add(b);
        Counters.Add("behemoth.spawned");
        fx(at, 2);   // stone dust thud (not warhead fx 1!)
        note($"behemoth {b.Id}{(team != 0 ? " [RIVAL]" : "")} spawned at {AirSystem.V(at)} (scale {sc:0.00}x, ~{BehemothRig.StandingHeight * sc / 10f:0.0} m, hp {maxHp:0})");
        return b;
    }

    internal static Vector3? FindTown(World world, string name)
    {
        if (world.SystemOf<global::Meitou.Simulation.Aggro.AggroSystem>()?.Towns is not { } data) return null;
        // Exact match first, then substring match (case-insensitive)
        foreach (var site in data.Sites)
            if (site.Town.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                return site.Position;
        foreach (var site in data.Sites)
            if (site.Town.Name.Contains(name, StringComparison.OrdinalIgnoreCase))
                return site.Position;
        return null;
    }

    static global::Meitou.Simulation.Population.TownSite? FindAssaultSite(
        global::Meitou.Simulation.Population.PopulationData data, string? requested, Vector3 nearPos)
    {
        if (!string.IsNullOrWhiteSpace(requested))
        {
            foreach (var s in data.Sites)
                if (s.Town.Name.Equals(requested, StringComparison.OrdinalIgnoreCase)) return s;
            foreach (var s in data.Sites)
                if (s.Town.Name.Contains(requested, StringComparison.OrdinalIgnoreCase)) return s;
            return null;
        }
        // Default: nearest major Holy Nation city to the camera
        string[] hnCities = ["Bad Teeth", "Stack", "Blister Hill", "Okran's Fist", "Okran's Shield", "Rebirth"];
        global::Meitou.Simulation.Population.TownSite? best = null;
        float bestD2 = float.MaxValue;
        bool hasNear = AirMath.Ok(new Vector3(nearPos.X, 0f, nearPos.Z));
        foreach (var s in data.Sites)
        {
            bool isHn = hnCities.Any(n => s.Town.Name.Contains(n, StringComparison.OrdinalIgnoreCase));
            if (!isHn) continue;
            float d2 = hasNear
                ? (s.Position.X - nearPos.X) * (s.Position.X - nearPos.X) + (s.Position.Z - nearPos.Z) * (s.Position.Z - nearPos.Z)
                : 0f;
            if (d2 < bestD2) { bestD2 = d2; best = s; }
        }
        return best ?? data.Sites.FirstOrDefault();
    }

    static int CountIntactBuildings(
        World world,
        global::Meitou.Simulation.Population.PopulationData data,
        global::Meitou.Simulation.Population.TownSite site)
    {
        int count = 0;
        foreach (var tb in site.Buildings)
        {
            if (world.Fixtures.IsDestroyed(tb)) continue;
            if (data.Db.Find(tb.BuildingId) is not { } rec) continue;
            if (!global::Meitou.Data.World.ResidentRuins.CanBeDestroyed(data.Db, rec)) continue;
            count++;
        }
        return count;
    }

    global::Meitou.Data.World.TownBuilding? PickAssaultBuilding(
        World world,
        global::Meitou.Simulation.Population.PopulationData data,
        global::Meitou.Simulation.Population.TownSite site,
        Behemoth b)
    {
        // Avoid duplicating our sibling Stobe's current building target when other buildings remain
        string siblingKey = "";
        foreach (var other in _list)
        {
            if (other.Id != b.Id && other.Team == b.Team && !string.IsNullOrEmpty(other.AssaultBuildingKey))
            {
                siblingKey = other.AssaultBuildingKey;
                break;
            }
        }

        // Keep current building target if still intact
        if (!string.IsNullOrEmpty(b.AssaultBuildingKey))
        {
            foreach (var tb in site.Buildings)
            {
                if (tb.Key == b.AssaultBuildingKey && !world.Fixtures.IsDestroyed(tb))
                    return tb;
            }
            b.AssaultBuildingKey = "";
        }

        global::Meitou.Data.World.TownBuilding? best = null;
        float bestScore = float.MaxValue;
        global::Meitou.Data.World.TownBuilding? fallback = null;

        foreach (var tb in site.Buildings)
        {
            if (world.Fixtures.IsDestroyed(tb)) continue;
            if (data.Db.Find(tb.BuildingId) is not { } rec) continue;
            if (!global::Meitou.Data.World.ResidentRuins.CanBeDestroyed(data.Db, rec)) continue;

            if (tb.Key == siblingKey) { fallback = tb; continue; }

            float dx = tb.Position.X - b.Pos.X, dz = tb.Position.Z - b.Pos.Z;
            float d = MathF.Sqrt(dx * dx + dz * dz);
            // Alpha (1) biases slightly toward city center/HQ; Bravo (2) sweeps nearest outer flank structures
            float cDx = tb.Position.X - site.Position.X, cDz = tb.Position.Z - site.Position.Z;
            float fromCenter = MathF.Sqrt(cDx * cDx + cDz * cDz);
            float score = b.AssaultRole == 1 ? (d * 0.65f + fromCenter * 0.45f) : d;
            if (score < bestScore) { bestScore = score; best = tb; }
        }
        return best ?? fallback;
    }

    static CharacterId FirstPlayer(World world)
    {
        int count = world.Characters.Next.Length;
        for (int s = 0; s < count; s++)
        {
            var cid = world.Characters.IdOf(s);
            if (!cid.IsNone && world.Characters.Cold(s)?.Faction == world.Player.Faction)
                return cid;
        }
        return CharacterId.None;
    }

    static Vector3 ComputeSeatPos(BehemothView b)
    {
        float s = b.Scale;
        var yawQ = Quaternion.CreateFromAxisAngle(Vector3.UnitY, b.Yaw);
        float kneelDrop = BehemothRig.PelvisHeight * 0.42f * s * Math.Clamp(b.KneelBlend, 0f, 1f);
        float groundPelvisY = MathF.Min(b.Pos.Y, MathF.Min(b.AnkleL.Y, b.AnkleR.Y) - BehemothRig.AnkleHeight * s + 15f * s)
            + BehemothRig.PelvisHeight * s - b.Dip - kneelDrop;
        float hoverBob = b.FlightBlend * MathF.Sin(b.FlightPhase * 2.1f) * 14f * s;
        float airPelvisY = b.Pos.Y + b.Altitude + hoverBob + BehemothRig.PelvisHeight * s;
        float pelvisY = groundPelvisY + (airPelvisY - groundPelvisY) * Math.Clamp(b.FlightBlend, 0f, 1f);
        var pelvisPos = new Vector3(b.Pos.X, pelvisY, b.Pos.Z);
        float hoverRoll = b.FlightBlend * MathF.Sin(b.FlightPhase * 1.3f) * 0.055f;
        var pelvisRot = Quaternion.Normalize(yawQ * Quaternion.CreateFromYawPitchRoll(0f, b.PitchTilt, hoverRoll));
        float hoverBreathe = b.FlightBlend * MathF.Sin(b.FlightPhase * 1.7f) * 0.045f;
        float leanPitch = Math.Clamp(b.Speed / 120f, 0f, 1f) * 0.08f * (1f - b.FlightBlend) + b.KneelBlend * 0.22f + hoverBreathe;
        var torsoPos = pelvisPos + Vector3.Transform(BehemothRig.Waist * s, pelvisRot);
        var torsoRot = Quaternion.Normalize(pelvisRot * Quaternion.CreateFromAxisAngle(Vector3.UnitX, leanPitch));
        return torsoPos + Vector3.Transform((BehemothRig.ShoulderSeatL + new Vector3(0f, 12f, 0f)) * s, torsoRot);
    }

    void Dismount(World world, Behemoth b, Action<string> note, bool eject = false)
    {
        var who = b.Rider;
        if (who.IsNone) return;
        b.Rider = CharacterId.None;
        b.PilotDrive = false;
        if (world.Characters.TryResolveNext(who, out int slot) && world.Characters.Cold(slot) is { } cold)
        {
            cold.ModHold = null;
            if (eject)
            {
                var lft = LeftOf(b.Yaw);
                cold.Launch = Vector3.Normalize(lft + Vector3.UnitY * 0.8f) * 140f;
            }
            else
            {
                var side = b.Pos + LeftOf(b.Yaw) * (75f * b.Scale + 20f);
                side.Y = GroundAt(world, side.X, side.Z, b.Pos.Y);
                world.Characters.Next[slot].Position = side;
                world.Characters.Next[slot].Velocity = Vector3.Zero;
                if (cold.CentreOfMovement is not null) cold.CentreOfMovement = side;
                if (cold.HoldPoint is not null) cold.HoldPoint = side;
            }
        }
        Counters.Add(eject ? "behemoth.ejected" : "behemoth.dismounted");
        note($"behemoth {b.Id} {(eject ? "ejected" : "dismounted")} c:{who.Slot}.{who.Generation}");
    }

    /// <summary>Act: pins every mounted rider cleanly onto their Behemoth's left shoulder.</summary>
    public void Write(World world, Partition partition)
    {
        var table = world.Characters;
        foreach (var b in _list)
        {
            if (b.Rider.IsNone) continue;
            if (!table.TryResolveNext(b.Rider, out int slot) || slot < partition.Start || slot >= partition.End) continue;
            ref var m = ref table.Next[slot];
            m.Position = b.SeatPos;
            m.Velocity = Vector3.Zero;
            m.Yaw = b.Yaw;
        }
    }

    void Detonate(World world, Behemoth b, Action<string> note, Action<Vector3, byte> fx,
        Action<Vector3, float, float, string, byte> blast)
    {
        if (!_list.Remove(b)) return;
        if (!b.Rider.IsNone) Dismount(world, b, note, eject: true);
        var view = ToView(b);
        var parts = BuildParts(view);
        var blastCenter = b.Pos + new Vector3(0f, BehemothRig.PelvisHeight * b.Scale * 0.9f, 0f);
        float power = 140f + 160f * b.Scale;

        for (int i = 0; i < parts.Length; i++)
        {
            if (_debris.Count >= MaxDebris) _debris.RemoveAt(0);
            var (mesh, worldPos, worldRot, box) = parts[i];
            var (vel, spin) = BehemothMath.DebrisImpulse(worldPos, blastCenter, power, i);
            float radius = MathF.Max(4f, MathF.Min(box.Size.X, MathF.Min(box.Size.Y, box.Size.Z)) * 0.45f * b.Scale);
            _debris.Add(new Debris
            {
                Id = ++_nextDebrisId,
                Mesh = mesh,
                Pos = worldPos,
                Vel = vel,
                Spin = spin,
                Rot = worldRot,
                Scale = b.Scale,
                Radius = radius
            });
        }

        Counters.Add("behemoth.detonated");
        _detonating = true;
        try
        {
            blast(blastCenter, Math.Clamp(220f * (0.5f + b.Scale), 140f, 520f), 260f, $"behemoth {b.Id} detonation", 3);
            fx(blastCenter + new Vector3(0, 40f * b.Scale, 0), 3);
        }
        finally { _detonating = false; }
        note($"behemoth {b.Id} detonated into {parts.Length} flying parts at {AirSystem.V(blastCenter)}");
    }

    /// <summary>Multi-box hull for a live Behemoth (Pelvis origin + yaw): Torso, Head, Left Leg, Right Leg.
    /// Used by AirSystem for direct projectile hits (BoxHit.First) and blast falloff (BoxHit.Nearest).</summary>
    public static (Vector3 Origin, Quaternion Rot, HitBox[] Boxes) HitVolume(BehemothView b)
    {
        float s = b.Scale;
        float kneelDrop = BehemothRig.PelvisHeight * 0.42f * s * Math.Clamp(b.KneelBlend, 0f, 1f);
        var origin = new Vector3(b.Pos.X, b.Pos.Y + b.Altitude + BehemothRig.PelvisHeight * s - b.Dip - kneelDrop, b.Pos.Z);
        var rot = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, b.Yaw) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, b.PitchTilt));
        var torsoBox = new HitBox((BehemothRig.Waist + BehemothRig.BoxTorso.Center) * s, BehemothRig.BoxTorso.Size * (0.5f * s), true);
        var headBox = new HitBox((BehemothRig.Waist + BehemothRig.Neck + BehemothRig.BoxHead.Center) * s, BehemothRig.BoxHead.Size * (0.5f * s), true);
        var legLBox = new HitBox(new Vector3(BehemothRig.HipL.X * s, -BehemothRig.PelvisHeight * 0.5f * s, 0f),
            new Vector3(65f * s, BehemothRig.PelvisHeight * 0.5f * s, 75f * s), true);
        var legRBox = new HitBox(new Vector3(BehemothRig.HipR.X * s, -BehemothRig.PelvisHeight * 0.5f * s, 0f),
            new Vector3(65f * s, BehemothRig.PelvisHeight * 0.5f * s, 75f * s), true);
        return (origin, rot, [torsoBox, headBox, legLBox, legRBox]);
    }

    /// <summary>Tests a projectile segment [a, b] against all live Behemoths' HitBox[] hulls.</summary>
    public (Vector3 At, float U, float Miss, int Id)? HitRay(Vector3 a, Vector3 b, float fuse)
    {
        if (_list.Count == 0 || !AirMath.Ok(a) || !AirMath.Ok(b)) return null;
        float len = Vector3.Distance(a, b);
        (Vector3 At, float U, float Miss, int Id)? best = null;
        foreach (var bh in _list)
        {
            var (origin, rot, boxes) = HitVolume(ToView(bh));
            if (Vector3.Distance(origin, a) > len + BehemothRig.StandingHeight * bh.Scale + fuse) continue;
            float u = BoxHit.First(a, b, origin, rot, boxes);
            if (u >= 0f && (best is null || u < best.Value.U))
                best = (a + (b - a) * u, u, 0f, bh.Id);
        }
        return best;
    }

    /// <summary>Applies Foundry blast damage to every live Behemoth within blast radius; triggers 15-part Detonate when HP hits 0.</summary>
    public void ApplyBlast(World world, Vector3 at, float radius, float damage, string what, Action<string> note,
        Action<Vector3, byte> fx, Action<Vector3, float, float, string, byte> blast)
    {
        if (_detonating || _list.Count == 0 || damage <= 0f || radius <= 0f) return;
        for (int i = _list.Count - 1; i >= 0; i--)
        {
            var b = _list[i];
            if (b.Id == _immuneBehemothId) continue;
            var (origin, rot, boxes) = HitVolume(ToView(b));
            float d = BoxHit.Nearest(at, origin, rot, boxes);
            float share = AirMath.Falloff(d, radius);
            if (share <= 0f) continue;
            float dmg = damage * share;
            b.Hp = MathF.Max(0f, b.Hp - dmg);
            fx(at, 23);   // metallic armor impact sparks (no carbine gunshot)
            Counters.Add("behemoth.hit");
            note($"{what}: behemoth {b.Id} took {dmg:0} damage (hp {b.Hp:0}/{b.MaxHp:0})");
            if (b.Hp <= 0f)
                Detonate(world, b, note, fx, blast);
        }
    }

    /// <summary>Tests a direct bullet/gun ray [a, b] (e.g. Scrap Carbine) against all live Behemoths; sparks, deals damage, and detonates at 0 HP.</summary>
    public bool ApplyRayHit(World world, Vector3 a, Vector3 b, float damage, string what, Action<string> note,
        Action<Vector3, byte> fx, Action<Vector3, float, float, string, byte> blast)
    {
        if (_detonating || _list.Count == 0 || damage <= 0f) return false;
        if (HitRay(a, b, 0f) is not { } hit) return false;
        var bh = _list.Find(x => x.Id == hit.Id);
        if (bh is null) return false;
        bh.Hp = MathF.Max(0f, bh.Hp - damage);
        fx(hit.At, 23);
        Counters.Add("behemoth.hit_direct");
        note($"{what}: direct hit on behemoth {bh.Id} for {damage:0} damage (hp {bh.Hp:0}/{bh.MaxHp:0})");
        if (bh.Hp <= 0f)
            Detonate(world, bh, note, fx, blast);
        return true;
    }

    public void Step(World world, float dt, Action<string> note, Action<Vector3, byte> fx,
        Action<Vector3, float, float, string, byte> blast,
        Action<Vector3, Vector3, int> fireRocket,
        Action<Vector3, Vector3, string> launchBallistic,
        Action<Vector3, float, float, string>? crush = null,
        Action<Vector3, float, float, bool>? stumble = null,
        Action<Vector3, Vector3, int>? fireField = null,
        Action<Vector3, Vector3, int>? fireFlak = null,
        Func<int, int, bool>? isEnemy = null)
    {
        if (dt <= 0f) return;

        var floors = new List<CarrierFloor>();
        // Snapshot list so a mid-step detonation of a rival Behemoth never invalidates iteration
        var active = _list.Count > 0 ? _list.ToArray() : [];
        foreach (var b in active)
        {
            if (!_list.Contains(b)) continue;
            float ratio = b.Scale / BehemothRig.ScaleIronGiant;
            // Drop rider only if dead/incapacitated; seat position & CarrierFloor update AFTER movement below (zero lag)
            if (!b.Rider.IsNone)
            {
                if (!world.Characters.TryResolveNext(b.Rider, out int rslot)
                    || world.Characters.Cold(rslot) is not { Medical: { Dead: false, Incapacitated: false } })
                {
                    Dismount(world, b, note, eject: true);
                }
            }

            // Baked MotionLab takeoff sequence: 0.55 s athletic crouch charge -> explosive arched jet-boot liftoff!
            if (b.TakeoffAge >= 0f)
            {
                if (!b.Flying) b.TakeoffAge = -1f;
                else
                {
                    b.TakeoffAge += dt;
                    if (b.TakeoffAge >= TakeoffDuration) b.TakeoffAge = -1f;
                }
            }
            bool takeoffCrouching = b.TakeoffAge >= 0f && b.TakeoffAge < TakeoffIgnite;

            // Foot-jet flight altitude & touchdown physics (fast rocket ascent!)
            float wantAlt = b.Flying && !takeoffCrouching ? b.TargetAlt : 0f;
            bool wasAir = b.Altitude > 2f;
            bool ascending = b.Flying && b.Altitude < wantAlt - 20f;
            bool descending = b.Altitude > wantAlt + 15f;
            if (b.Altitude < wantAlt) b.Altitude = MathF.Min(wantAlt, b.Altitude + (b.Boost ? 1500f : 1050f) * dt);
            else if (b.Altitude > wantAlt) b.Altitude = MathF.Max(wantAlt, b.Altitude - (b.Boost ? 850f : 620f) * dt);
            bool nowAir = b.Altitude > 2f;
            if (!wasAir && nowAir)
            {
                // Thruster liftoff shockwave: ActiveRagdoll stumbles & scatters crowds around Stobe's foot-jets!
                fx(b.Pos, 2);
                _exemptRider = b.Rider;
                try { stumble?.Invoke(b.Pos, 280f * b.Scale + 120f, 0.95f, true); }
                finally { _exemptRider = CharacterId.None; }
                Counters.Add("behemoth.liftoff_wash");
            }
            else if (wasAir && !nowAir)
            {
                // Heavy touchdown slam: ActiveRagdoll knockdown & stumble wave + snap planted foot yaw cleanly!
                b.SinceImpact = 0f;
                b.Left.Planted = StandingAnkle(world, b.Pos, b.Yaw, b.Scale, true);
                b.Right.Planted = StandingAnkle(world, b.Pos, b.Yaw, b.Scale, false);
                b.Left.PlantedYaw = b.Right.PlantedYaw = b.Yaw;
                fx(b.Pos, 2);
                _exemptRider = b.Rider;
                try { stumble?.Invoke(b.Pos, 300f * b.Scale + 130f, 1.0f, true); }
                finally { _exemptRider = CharacterId.None; }
                Counters.Add("behemoth.touchdown_slam");
            }
            if (b.WashCooldown > 0f) b.WashCooldown = MathF.Max(0f, b.WashCooldown - dt);
            if (nowAir && b.Altitude < 180f && b.WashCooldown <= 0f)
            {
                // Low-altitude hover thruster downdraft stumbles bystanders underneath
                b.WashCooldown = 0.65f;
                _exemptRider = b.Rider;
                try { stumble?.Invoke(b.Pos, 200f * b.Scale + 90f, 0.45f, false); }
                finally { _exemptRider = CharacterId.None; }
            }
            b.FlightBlend = Math.Clamp(b.Altitude / 35f, 0f, 1f);
            if (b.FlightBlend > 0.02f) b.FlightPhase += dt;
            // Superman / Iron Giant right-arm-up ascension & high-speed cruise pose, and both-arms-up landing descent pose!
            float wantAscent = (ascending || (b.FlightBlend > 0.5f && b.Speed > 75f && !descending)) && b.ActionKind == 0 ? 1f : 0f;
            float wantDescent = descending && b.ActionKind == 0 ? 1f : 0f;
            b.AscentPose += (wantAscent - b.AscentPose) * MathF.Min(1f, (wantAscent > b.AscentPose ? 4.5f : 2.6f) * dt);
            b.DescentPose += (wantDescent - b.DescentPose) * MathF.Min(1f, (wantDescent > b.DescentPose ? 4.0f : 3.2f) * dt);
            if (wasAir && !b.Flying && b.Altitude <= 0.5f)
            {
                b.Altitude = 0f;
                b.FlightBlend = 0f;
                b.PitchTilt = 0f;
                b.Left.Planted = StandingAnkle(world, b.Pos, b.Yaw, b.Scale, true);
                b.Right.Planted = StandingAnkle(world, b.Pos, b.Yaw, b.Scale, false);
                b.Left.PlantedYaw = b.Right.PlantedYaw = b.Yaw;
                b.Left.Swinging = b.Right.Swinging = false;
                b.SinceImpact = 0f;
                if (b.ActionKind == 0 && !b.Kneeling)
                {
                    b.ActionKind = 9;
                    b.ActionAge = 0f;
                    b.ActionFiredCount = 0;
                }
                fx(b.Pos, 2);
                crush?.Invoke(b.Pos, 75f * b.Scale + 30f, 320f * MathF.Max(1f, ratio), $"behemoth {b.Id} landing");
                Counters.Add("behemoth.landed");
            }

            // Smooth kneel blend (only on the ground)
            float targetKneel = b.Kneeling && b.Altitude < 2f ? 1f : 0f;
            float kneelStep = 0.7f * dt;
            b.KneelBlend = b.KneelBlend < targetKneel ? MathF.Min(targetKneel, b.KneelBlend + kneelStep) : MathF.Max(targetKneel, b.KneelBlend - kneelStep);

            // Kneel-to-mount / kneel-to-dismount choreography
            if (b.MountPause > 0f)
            {
                b.MountPause = MathF.Max(0f, b.MountPause - dt);
                if (b.MountPause <= 0f && b.PendingRider.IsNone && !b.PendingDismount)
                    b.Kneeling = false;   // stand back up smoothly with (or after releasing) the rider
            }
            if (!b.PendingRider.IsNone && b.KneelBlend >= 0.95f)
            {
                var who = b.PendingRider;
                b.PendingRider = CharacterId.None;
                if (world.Characters.TryResolveNext(who, out int rslot)
                    && world.Characters.Cold(rslot) is { Medical: { Dead: false, Incapacitated: false } } cold)
                {
                    b.Rider = who;
                    b.SeatPos = ComputeSeatPos(ToView(b));
                    global::Meitou.Simulation.Ai.TaskStart.Stand(world.Characters, rslot);
                    cold.ModHold = new CharacterHold(CarrierId.Of("pza.behemoth", b.Id));
                    Counters.Add("behemoth.mounted");
                    note($"behemoth {b.Id} mounted by c:{who.Slot}.{who.Generation} on left shoulder — rising!");
                }
                b.MountPause = 0.35f;
            }
            else if (b.PendingDismount && b.KneelBlend >= 0.95f)
            {
                b.PendingDismount = false;
                Dismount(world, b, note);
                b.MountPause = 0.25f;
            }

            // Companion follow target update
            Vector3? lookAt = null;
            if (!b.FollowTarget.IsNone)
            {
                if (world.Characters.TryResolveNext(b.FollowTarget, out int fslot))
                {
                    var fpos = world.Characters.Next[fslot].Position;
                    if (AirMath.Ok(fpos))
                    {
                        lookAt = fpos;
                        float dx = fpos.X - b.Pos.X, dz = fpos.Z - b.Pos.Z;
                        float dist = MathF.Sqrt(dx * dx + dz * dz);
                        float keepBack = 160f * b.Scale + 45f;
                        if (dist > keepBack * 1.35f)
                        {
                            // Walk toward a spot keepBack units short of the companion
                            float k = (dist - keepBack) / dist;
                            b.Goal = new Vector3(b.Pos.X + dx * k, fpos.Y, b.Pos.Z + dz * k);
                            b.HasGoal = true;
                        }
                        else if (dist < keepBack * 1.05f)
                        {
                            b.HasGoal = false;
                        }
                    }
                }
                else
                {
                    b.FollowTarget = CharacterId.None;
                }
            }

            // Autonomous Combat & Kaiju Duel AI (runs whenever Autonomous is ON and player is not actively driving)
            if (b.Autonomous && !b.PilotDrive && b.PendingRider.IsNone && !b.PendingDismount)
                StepAutonomy(world, b, dt, fx, isEnemy);
            if (b.HasAiLookAt && lookAt is null)
                lookAt = b.AiLookAt;

            // Stomp / Sweep / Palm-Fire / Long-Range Ballistic Strike action progression
            if (b.ActionKind != 0)
            {
                b.ActionAge += dt;
                float dur = b.ActionKind == 1 ? StompDuration : b.ActionKind == 2 ? SweepDuration : b.ActionKind == 3 ? PalmFireDuration
                          : b.ActionKind == 4 ? StrikeDuration : b.ActionKind == 5 ? LaserDuration
                          : b.ActionKind == 6 ? ArmFieldDuration : b.ActionKind == 7 ? ArmFlakDuration
                          : b.ActionKind == 8 ? RoarDuration : LandDuration;
                if (b.ActionKind == 1 && b.ActionFiredCount == 0 && b.ActionAge >= 0.85f)
                {
                    b.ActionFiredCount = 1;
                    var footAt = new Vector3(b.Right.Planted.X, b.Right.Planted.Y - BehemothRig.AnkleHeight * b.Scale, b.Right.Planted.Z);
                    b.SinceImpact = 0f;
                    _immuneBehemothId = b.Id;
                    _exemptRider = b.Rider;
                    try
                    {
                        blast(footAt, 160f * b.Scale + 75f, 95f * MathF.Max(1f, ratio), $"behemoth {b.Id} stomp", 2);
                        crush?.Invoke(footAt, 180f * b.Scale + 80f, 800f * MathF.Max(1f, ratio), $"behemoth {b.Id} stomp");
                    }
                    finally { _immuneBehemothId = 0; _exemptRider = CharacterId.None; }
                    Counters.Add("behemoth.stomp");
                }
                else if (b.ActionKind == 2 && b.ActionFiredCount == 0 && b.ActionAge >= 0.72f)
                {
                    b.ActionFiredCount = 1;
                    var sweepAt = b.Pos + ForwardOf(b.Yaw) * (135f * b.Scale + 25f) + new Vector3(0f, 35f * b.Scale, 0f);
                    _immuneBehemothId = b.Id;
                    _exemptRider = b.Rider;
                    try
                    {
                        blast(sweepAt, 160f * b.Scale + 50f, 85f * MathF.Max(1f, ratio), $"behemoth {b.Id} sweep", 2);
                        crush?.Invoke(sweepAt, 160f * b.Scale + 60f, 460f * MathF.Max(1f, ratio), $"behemoth {b.Id} sweep");
                    }
                    finally { _immuneBehemothId = 0; _exemptRider = CharacterId.None; }
                    Counters.Add("behemoth.sweep");
                }
                else if (b.ActionKind == 3 && b.ActionFiredCount < PalmSalvoCount && b.ActionAge >= 0.35f + b.ActionFiredCount * 0.22f)
                {
                    // Iron Man Palm Rocket! When airborne, rains downward from the sky onto targets below!
                    var parts = BuildParts(ToView(b));
                    var palmPos = parts[8].Pos;   // index 8 = HandR
                    var aimDir = b.HasFireAim ? Vector3.Normalize(b.FireAim - palmPos)
                               : b.Altitude > 25f ? Vector3.Normalize(ForwardOf(b.Yaw) * 0.65f + new Vector3(0f, -0.76f, 0f))
                               : Vector3.Normalize(ForwardOf(b.Yaw) + new Vector3(0f, 0.08f, 0f));
                    // Slight salvo spread across the 3 rockets
                    float spreadYaw = (b.ActionFiredCount - 1) * 0.06f;
                    var launchDir = Vector3.Transform(aimDir, Quaternion.CreateFromAxisAngle(Vector3.UnitY, spreadYaw));
                    int shooter = !b.Rider.IsNone && world.Characters.TryResolveNext(b.Rider, out int rs) ? rs : -1;
                    fireRocket(palmPos + launchDir * (30f * b.Scale), launchDir * GunSpec.Rocket.Shell.Speed, shooter);
                    b.ActionFiredCount++;
                    Counters.Add("behemoth.palm_rocket");
                }
                else if (b.ActionKind == 4 && b.ActionFiredCount == 0 && b.ActionAge >= 0.55f)
                {
                    // Long-Range MIRV Ballistic Strike straight from skyward-raised right Obedience palm!
                    var parts = BuildParts(ToView(b));
                    var palmPos = parts[8].Pos + new Vector3(0f, 35f * b.Scale, 0f);
                    launchBallistic(palmPos, b.FireAim, $"behemoth {b.Id}");
                    b.ActionFiredCount = 1;
                }
                else if (b.ActionKind == 5 && b.ActionAge >= LaserCharge && b.ActionAge <= LaserStop)
                {
                    // Iron Giant / Nuclear Chest + Twin Eye Laser Sweep! Sweeps a +/- 95 u scorched arc across target!
                    float u = Math.Clamp((b.ActionAge - LaserCharge) / (LaserStop - LaserCharge), 0f, 1f);
                    float sweep = (u - 0.5f) * 2f;   // -1 .. +1
                    var lft = LeftOf(b.Yaw);
                    var pt = b.FireAim + lft * (sweep * (b.FireAimHigh ? 65f : 140f) * MathF.Max(0.7f, b.Scale / BehemothRig.ScaleIronGiant));
                    float gPt = GroundAt(world, pt.X, pt.Z, b.FireAim.Y) + 4f;
                    pt.Y = b.FireAimHigh ? MathF.Max(gPt, b.FireAim.Y) : gPt;
                    b.LaserNow = pt;
                    if (b.ActionAge >= LaserCharge + b.ActionFiredCount * 0.22f)
                    {
                        if (b.ActionFiredCount == 0) fx(b.Pos + new Vector3(0f, 120f * b.Scale, 0f), 22);   // beam eruption sonic crack!
                        b.ActionFiredCount++;
                        _immuneBehemothId = b.Id;
                        _exemptRider = b.Rider;
                        try
                        {
                            blast(pt, 68f, 95f, $"behemoth {b.Id} laser", 20);
                            crush?.Invoke(pt, 75f, 170f, $"behemoth {b.Id} laser");
                        }
                        finally { _immuneBehemothId = 0; _exemptRider = CharacterId.None; }
                        Counters.Add("behemoth.laser_tick");
                    }
                }
                else if (b.ActionKind == 6 && b.ActionFiredCount == 0 && b.ActionAge >= 0.34f && fireField is not null)
                {
                    // Left-arm kitbashed Field Gun: live high-velocity artillery shell straight from the forearm barrel!
                    var parts = BuildParts(ToView(b));
                    var outL = Vector3.Normalize(Vector3.Transform(new Vector3(0.892f, 0.45f, 0f), parts[4].Rot));
                    var muzzle = parts[5].Pos + outL * (34f * b.Scale);
                    float spd = GunSpec.Field.Shell.Speed;
                    Vector3 aimDir;
                    if (b.HasFireAim)
                    {
                        var delta = b.FireAim - muzzle;
                        float dist = delta.Length();
                        float tFlight = dist / MathF.Max(100f, spd);
                        var comp = b.FireAim + new Vector3(0f, -0.5f * AirMath.Gravity.Y * tFlight * tFlight, 0f);
                        aimDir = Vector3.Normalize(comp - muzzle);
                    }
                    else
                    {
                        aimDir = b.Altitude > 25f
                            ? Vector3.Normalize(ForwardOf(b.Yaw) * 0.68f + new Vector3(0f, -0.73f, 0f))
                            : Vector3.Normalize(ForwardOf(b.Yaw) + new Vector3(0f, 0.05f, 0f));
                    }
                    int shooter = !b.Rider.IsNone && world.Characters.TryResolveNext(b.Rider, out int rs) ? rs : -1;
                    fireField(muzzle + aimDir * (35f * b.Scale), aimDir * spd, shooter);
                    b.ActionFiredCount = 1;
                    Counters.Add("behemoth.arm_field_shot");
                }
                else if (b.ActionKind == 7 && b.ActionFiredCount < ArmFlakBurstCount && b.ActionAge >= 0.28f + b.ActionFiredCount * 0.14f && fireFlak is not null)
                {
                    // Right-arm kitbashed Flak Gun: rapid 5-round AA burst straight from the twin forearm barrels!
                    var parts = BuildParts(ToView(b));
                    var outR = Vector3.Normalize(Vector3.Transform(new Vector3(-0.892f, 0.45f, 0f), parts[7].Rot));
                    var muzzle = parts[8].Pos + outR * (56f * b.Scale);
                    float spd = ShellSpec.Flak.Speed;
                    Vector3 aimDir;
                    if (b.HasFireAim)
                    {
                        var delta = b.FireAim - muzzle;
                        float tFlight = delta.Length() / MathF.Max(100f, spd);
                        var comp = b.FireAim + new Vector3(0f, -0.5f * AirMath.Gravity.Y * tFlight * tFlight, 0f);
                        aimDir = Vector3.Normalize(comp - muzzle);
                    }
                    else
                    {
                        aimDir = b.Altitude > 25f
                            ? Vector3.Normalize(ForwardOf(b.Yaw) * 0.65f + new Vector3(0f, -0.76f, 0f))
                            : Vector3.Normalize(ForwardOf(b.Yaw) + new Vector3(0f, 0.06f, 0f));
                    }
                    float spreadYaw = ((b.ActionFiredCount % 3) - 1) * 0.025f;
                    var launchDir = Vector3.Transform(aimDir, Quaternion.CreateFromAxisAngle(Vector3.UnitY, spreadYaw));
                    int shooter = !b.Rider.IsNone && world.Characters.TryResolveNext(b.Rider, out int rs) ? rs : -1;
                    fireFlak(muzzle + launchDir * (35f * b.Scale), launchDir, shooter);
                    b.ActionFiredCount++;
                    Counters.Add("behemoth.arm_flak_shot");
                }
                if (b.ActionAge >= dur)
                {
                    b.ActionKind = 0;
                    b.ActionAge = 0f;
                    b.ActionFiredCount = 0;
                }
            }

            // Fast jet flight cruise (5.2x walk speed) and Supersonic Afterburner Turbo (11x walk speed)!
            float flightMult = b.Boost ? 10.0f : 4.2f;
            float maxSpeed = BehemothMath.BaseWalkSpeed * MathF.Sqrt(ratio) * (1f + flightMult * b.FlightBlend);
            float targetYaw = b.Yaw, targetSpeed = 0f;

            if (b.PilotDrive && b.KneelBlend < 0.1f && b.ActionKind == 0)
            {
                targetYaw = BehemothMath.WrapAngle(b.Yaw + b.DriveTurn * 0.6f);
                targetSpeed = MathF.Max(0f, b.DriveForward) * maxSpeed;
            }
            else if (b.HasGoal && b.KneelBlend < 0.1f && b.ActionKind == 0)
            {
                float dx = b.Goal.X - b.Pos.X, dz = b.Goal.Z - b.Pos.Z;
                float dist = MathF.Sqrt(dx * dx + dz * dz);
                float stopDist = 35f * b.Scale + 10f;
                if (dist <= stopDist)
                {
                    b.HasGoal = false;
                }
                else
                {
                    targetYaw = MathF.Atan2(dx, dz);
                    float turnErr = MathF.Abs(BehemothMath.WrapAngle(targetYaw - b.Yaw));
                    float turnSlow = Math.Clamp(1f - turnErr / 1.4f, 0.15f, 1f);
                    float approach = Math.Clamp(dist / (120f * b.Scale + 20f), 0.25f, 1f);
                    targetSpeed = maxSpeed * turnSlow * approach;
                }
            }

            var fwd = ForwardOf(b.Yaw);
            if (b.ActionKind != 0)
            {
                // Halt cleanly during stomp / sweep / palm fire / ballistic strike (never slide while firing)
                b.Speed = 0f;
            }
            else
            {
                (b.Yaw, float groundSpd) = BehemothMath.SteerStep(b.Yaw, b.Speed, targetYaw, targetSpeed, b.Scale, dt);
                // In flight, jet thrusters accelerate & brake much faster than walking legs!
                b.Speed = b.FlightBlend > 0.25f
                    ? b.Speed + (targetSpeed - b.Speed) * MathF.Min(1f, (b.Boost ? 4.8f : 3.2f) * dt)
                    : groundSpd;
                fwd = ForwardOf(b.Yaw);
                b.Pos.X += fwd.X * b.Speed * dt;
                b.Pos.Z += fwd.Z * b.Speed * dt;
            }
            // Soft kaiju body separation so two dueling Behemoths clash face-to-face instead of clipping through each other
            if (b.Altitude < 25f && _list.Count > 1)
            {
                foreach (var other in _list)
                {
                    if (other.Id == b.Id || other.Altitude >= 25f) continue;
                    float dx = b.Pos.X - other.Pos.X, dz = b.Pos.Z - other.Pos.Z;
                    float d2 = dx * dx + dz * dz;
                    float minSep = 280f * (b.Scale + other.Scale);
                    if (d2 < minSep * minSep)
                    {
                        float d = MathF.Sqrt(MathF.Max(0.01f, d2));
                        float nx = d > 0.1f ? dx / d : MathF.Sin(b.Id);
                        float nz = d > 0.1f ? dz / d : MathF.Cos(b.Id);
                        float push = MathF.Min((minSep - d) * 0.5f, 95f * dt);
                        b.Pos.X += nx * push;
                        b.Pos.Z += nz * push;
                    }
                }
            }
            b.Pos.Y = GroundAt(world, b.Pos.X, b.Pos.Z, b.Pos.Y);

            // Forward Superman flight pitch tilt (deeper horizontal dive under Turbo!)
            float wantPitch = b.FlightBlend * ((b.Boost ? 0.24f : 0.10f) + (b.Boost ? 0.52f : 0.34f) * Math.Clamp(b.Speed / MathF.Max(10f, maxSpeed), 0f, 1f));
            b.PitchTilt += (wantPitch - b.PitchTilt) * MathF.Min(1f, 4f * dt);

            // Smash buildings & walls when walking into them on the ground!
            if (b.CrushCooldown > 0f) b.CrushCooldown = MathF.Max(0f, b.CrushCooldown - dt);
            if (b.Altitude < 15f && b.Speed > 4f && b.CrushCooldown <= 0f)
            {
                b.CrushCooldown = 0.25f;
                var crushAt = b.Pos + fwd * (45f * b.Scale);
                crush?.Invoke(crushAt, 95f * b.Scale + 55f, 750f * MathF.Max(1f, ratio), $"behemoth {b.Id} stride");
            }

            // Advance bipedal stride (or trail legs cleanly under hips during flight)
            float legLen = (BehemothRig.ThighLen + BehemothRig.ShinLen) * b.Scale;
            float strideLen = legLen * 0.58f;
            float stepHeight = legLen * 0.20f;
            float swingDuration = Math.Clamp(0.45f * MathF.Sqrt(ratio), 0.35f, 1.15f);
            b.SinceImpact += dt;

            if (lookAt is { } lp)
            {
                float wantHead = Math.Clamp(BehemothMath.WrapAngle(MathF.Atan2(lp.X - b.Pos.X, lp.Z - b.Pos.Z) - b.Yaw), -0.9f, 0.9f);
                b.HeadYaw += (wantHead - b.HeadYaw) * MathF.Min(1f, 3f * dt);
            }
            else if (b.Speed > 1f && b.FlightBlend < 0.2f)
            {
                b.GaitPhase += (b.Speed / MathF.Max(10f, strideLen)) * MathF.PI * dt;
                b.HeadYaw = MathF.Sin(b.GaitPhase * 0.5f) * 0.08f;
            }
            else
            {
                b.HeadYaw *= MathF.Max(0f, 1f - 3f * dt);
            }

            if (b.Speed > 1f && lookAt is not null && b.FlightBlend < 0.2f)
                b.GaitPhase += (b.Speed / MathF.Max(10f, strideLen)) * MathF.PI * dt;

            if (b.FlightBlend > 0.05f)
            {
                // Airborne hover pose: heroic asymmetric knee bend (Iron Giant hover hang — left knee bent slightly higher, right leg trailing)
                float bob = MathF.Sin(b.FlightPhase * 2.1f) * 14f * b.Scale;
                float legSway = MathF.Sin(b.FlightPhase * 1.6f) * 10f * b.Scale;
                var legBase = b.Pos + new Vector3(0f, b.Altitude + bob + BehemothRig.PelvisHeight * b.Scale, 0f);
                var tiltQ = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, b.Yaw) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, b.PitchTilt));
                float fullLeg = BehemothRig.ThighLen + BehemothRig.ShinLen;
                b.Left.Planted = legBase + Vector3.Transform(new Vector3(BehemothRig.HipL.X * 1.05f, -fullLeg * 0.80f + legSway * 0.4f, 24f) * b.Scale, tiltQ);
                b.Right.Planted = legBase + Vector3.Transform(new Vector3(BehemothRig.HipR.X * 1.05f, -fullLeg * 0.93f - legSway * 0.4f, -26f) * b.Scale, tiltQ);
                b.Left.Swinging = b.Right.Swinging = false;
            }
            else
            {
                // Check if a foot needs to lift and step (both walking forward AND natural pivot-stepping when turning in place!)
                var idealL = StandingAnkle(world, b.Pos, b.Yaw, b.Scale, true);
                var idealR = StandingAnkle(world, b.Pos, b.Yaw, b.Scale, false);
                float distL = HorizontalDist(b.Left.Planted, idealL);
                float distR = HorizontalDist(b.Right.Planted, idealR);
                float yawErrL = MathF.Abs(BehemothMath.WrapAngle(b.Yaw - b.Left.PlantedYaw));
                float yawErrR = MathF.Abs(BehemothMath.WrapAngle(b.Yaw - b.Right.PlantedYaw));
                bool pivoting = b.Speed < 10f;
                float triggerDist = pivoting
                    ? MathF.Max(14f * b.Scale, MathF.Abs(BehemothRig.HipL.X) * b.Scale * 0.48f)
                    : strideLen * 0.52f;
                float stepDur = pivoting ? swingDuration * 0.68f : swingDuration;
                float stepLift = pivoting ? stepHeight * 0.65f : stepHeight;

                if (!b.Left.Swinging && !b.Right.Swinging && b.ActionKind == 0)
                {
                    bool needL = distL > triggerDist || yawErrL > 0.38f;
                    bool needR = distR > triggerDist || yawErrR > 0.38f;
                    if (needL || needR)
                    {
                        bool pickLeft = (needL && !needR) || (needL && needR && (b.NextSwingFoot == 0 || distL > distR * 1.15f));
                        var foot = pickLeft ? b.Left : b.Right;
                        var ideal = pickLeft ? idealL : idealR;
                        var lead = pivoting ? Vector3.Zero : fwd * MathF.Min(b.Speed * swingDuration * 0.65f, strideLen * 0.55f);
                        float tx = ideal.X + lead.X, tz = ideal.Z + lead.Z;
                        float ty = GroundAt(world, tx, tz, b.Pos.Y) + BehemothRig.AnkleHeight * b.Scale;
                        foot.SwingFrom = foot.Planted;
                        foot.SwingTo = new(tx, ty, tz);
                        foot.PlantedYaw = b.Yaw;
                        foot.Swinging = true;
                        foot.SwingU = 0f;
                        b.NextSwingFoot = pickLeft ? 1 : 0;
                    }
                }

                StepFoot(b, b.Left, stepDur, stepLift, dt, fx, blast, ratio, stumble);
                StepFoot(b, b.Right, stepDur, stepLift, dt, fx, blast, ratio, stumble);
            }

            // Update shoulder seat & CarrierFloor AFTER movement so the rider stays locked with zero 1-tick lag
            if (!b.Rider.IsNone && world.Characters.TryResolveNext(b.Rider, out int rslot2) && world.Characters.Cold(rslot2) is { } rcold2)
            {
                var cid = CarrierId.Of("pza.behemoth", b.Id);
                if (rcold2.ModHold is null) rcold2.ModHold = new CharacterHold(cid);
                b.SeatPos = ComputeSeatPos(ToView(b));
                var below = new Vector3(b.SeatPos.X, b.Pos.Y, b.SeatPos.Z);
                if (rcold2.CentreOfMovement is not null) rcold2.CentreOfMovement = below;
                if (rcold2.HoldPoint is not null) rcold2.HoldPoint = below;
                floors.Add(new CarrierFloor(cid, b.SeatPos, Quaternion.CreateFromAxisAngle(Vector3.UnitY, b.Yaw),
                    b.SeatPos.Y, [new FloorArea(new Vector2(-12f), new Vector2(12f))]));
            }
        }
        world.CarrierSpaces.SetFloors(CarrierId.Of("pza.behemoth", 1).Owner, [.. floors]);

        // Every ~2 s, nearby Holy Nation NPCs freak out at Stobe like a giant Skeleton / agent of Narko (and wastelanders react in awe/terror!)
        if (_list.Count > 0 && world.Tick % 60 == 0)
            ReactNpcPanic(world);

        // Step tumbling breakup debris
        for (int i = _debris.Count - 1; i >= 0; i--)
        {
            var d = _debris[i];
            d.Age += dt;
            if (d.Age >= DebrisLifeSeconds) { _debris.RemoveAt(i); continue; }
            if (d.Resting) continue;

            float gy = GroundAt(world, d.Pos.X, d.Pos.Z, d.Pos.Y);
            var st = BehemothMath.StepDebris(d.Pos, d.Vel, gy, d.Radius, dt);
            d.Pos = st.Pos;
            d.Vel = st.Vel;
            d.Resting = st.Resting;

            float spinSpeed = d.Spin.Length();
            if (spinSpeed > 1e-3f)
            {
                var dq = Quaternion.CreateFromAxisAngle(d.Spin / spinSpeed, spinSpeed * dt);
                d.Rot = Quaternion.Normalize(dq * d.Rot);
            }
            if (st.Bounced)
            {
                d.Spin *= 0.65f;
                fx(new Vector3(d.Pos.X, gy, d.Pos.Z), 2);
            }
        }
    }

    void StepFoot(Behemoth b, FootState f, float duration, float stepHeight, float dt, Action<Vector3, byte> fx,
        Action<Vector3, float, float, string, byte> blast, float ratio, Action<Vector3, float, float, bool>? stumble)
    {
        if (!f.Swinging) return;
        f.SwingU += dt / duration;
        if (f.SwingU >= 1f)
        {
            f.SwingU = 0f;
            f.Swinging = false;
            f.Planted = f.SwingTo;
            f.PlantedYaw = b.Yaw;
            b.SinceImpact = 0f;
            var footAt = new Vector3(f.Planted.X, f.Planted.Y - BehemothRig.AnkleHeight * b.Scale, f.Planted.Z);
            // Footfall crush shockwave + wide ActiveRagdoll ground-tremor stumble for nearby bystanders (rider immune!)
            _immuneBehemothId = b.Id;
            _exemptRider = b.Rider;
            try
            {
                blast(footAt, 48f * b.Scale + 24f, 40f * MathF.Max(1f, ratio), $"behemoth {b.Id} footstep", 2);
                stumble?.Invoke(footAt, 180f * b.Scale + 85f, 0.55f, false);
            }
            finally { _immuneBehemothId = 0; _exemptRider = CharacterId.None; }
            Counters.Add("behemoth.step");
        }
    }

    static float NextAi01(ref uint x)
    {
        if (x == 0) x = 0x6D2B79F5u;
        x ^= x << 13; x ^= x >> 17; x ^= x << 5;
        return (x & 0xFFFFFFu) / (float)0x1000000u;
    }

    void StepAutonomy(World world, Behemoth b, float dt, Action<Vector3, byte> fx, Func<int, int, bool>? isEnemy)
    {
        if (b.AiAttackCooldown > 0f) b.AiAttackCooldown = MathF.Max(0f, b.AiAttackCooldown - dt);
        if (b.AiLaserCooldown > 0f) b.AiLaserCooldown = MathF.Max(0f, b.AiLaserCooldown - dt);
        if (b.AiLeapCooldown > 0f) b.AiLeapCooldown = MathF.Max(0f, b.AiLeapCooldown - dt);
        if (b.AiRoarCooldown > 0f) b.AiRoarCooldown = MathF.Max(0f, b.AiRoarCooldown - dt);
        if (b.AiStrafeTimer > 0f) b.AiStrafeTimer -= dt;
        if (b.AiStrafeTimer <= 0f)
        {
            b.AiStrafeTimer = 3.5f + NextAi01(ref b.AiRng) * 3.5f;
            b.AiStrafeSign = NextAi01(ref b.AiRng) < 0.5f ? -1f : 1f;
        }

        // 1. Acquire target: hostile Behemoth first (Kaiju Duel / Faction Clash!), else nearest hostile character
        Behemoth? rival = null;
        float bestRivalD2 = 8000f * 8000f;
        foreach (var other in _list)
        {
            if (other.Id == b.Id) continue;
            bool hostileBehemoth = b.Faction == -2 || other.Faction == -2
                ? (b.Team != other.Team || b.Faction != other.Faction)
                : (b.Faction != other.Faction && (b.Team != other.Team || (isEnemy is not null && isEnemy(b.Faction, other.Faction))));
            if (!hostileBehemoth) continue;
            float dx = other.Pos.X - b.Pos.X, dz = other.Pos.Z - b.Pos.Z;
            float d2 = dx * dx + dz * dz;
            if (d2 < bestRivalD2) { bestRivalD2 = d2; rival = other; }
        }

        Vector3 targetPos = default;
        Vector3 aimPos = default;
        bool hasTarget = false;
        bool targetIsBehemoth = false;
        bool targetIsBuilding = false;
        bool targetIsAir = false;

        if (rival is not null)
        {
            hasTarget = true;
            targetIsBehemoth = true;
            targetIsAir = rival.Altitude > 25f;
            targetPos = rival.Pos;
            aimPos = rival.Pos + new Vector3(0f, rival.Altitude + BehemothRig.PelvisHeight * 1.25f * rival.Scale, 0f);
        }
        else if (!string.IsNullOrEmpty(b.AssaultTown))
        {
            // Coordinated 2-Stobe City Assault: march on target town, split buildings between Alpha & Bravo, screen defenders!
            var tdata = world.SystemOf<global::Meitou.Simulation.Aggro.AggroSystem>()?.Towns;
            var site = tdata is not null ? FindAssaultSite(tdata, b.AssaultTown, b.Pos) : null;
            if (site is not null && tdata is not null)
            {
                float cdx = site.Position.X - b.Pos.X, cdz = site.Position.Z - b.Pos.Z;
                float cdist = MathF.Sqrt(cdx * cdx + cdz * cdz);

                // Synchronized opening roar at the city gates!
                if (!b.AssaultGateRoared && cdist < 1050f && b.Altitude < 10f && b.ActionKind == 0)
                {
                    b.AssaultGateRoared = true;
                    b.Yaw = MathF.Atan2(cdx, cdz);
                    b.HasGoal = false;
                    b.ActionKind = 8;
                    b.ActionAge = 0f;
                    b.ActionFiredCount = 0;
                    b.AiAttackCooldown = 2.6f;
                    fx(b.Pos + new Vector3(0f, b.Altitude + 95f * b.Scale, 0f), 19);
                    Counters.Add("behemoth.assault_roar");
                    return;
                }

                // Bravo (flanker) prioritizes nearby hostile Paladins/turret gunners within 52 m to screen Alpha
                if (b.AssaultRole == 2 && isEnemy is not null)
                {
                    float bestD2 = 520f * 520f;
                    var table = world.Characters;
                    int myFaction = b.Faction >= 0 ? b.Faction : world.Player.Faction;
                    for (int s = 0; s < table.HighWater; s++)
                    {
                        if (!table.Next[s].Alive) continue;
                        var cold = table.Cold(s);
                        if (cold is null || cold.Medical is not { Dead: false, Incapacitated: false }) continue;
                        if (cold.Faction == myFaction || !isEnemy(myFaction, cold.Faction)) continue;
                        var p = table.Next[s].Position;
                        if (!AirMath.Ok(p)) continue;
                        float dx = p.X - b.Pos.X, dz = p.Z - b.Pos.Z;
                        float d2 = dx * dx + dz * dz;
                        if (d2 < bestD2)
                        {
                            bestD2 = d2;
                            targetPos = p;
                            aimPos = p + new Vector3(0f, 12f, 0f);
                            hasTarget = true;
                        }
                    }
                }

                // Primary siege objective: demolish every intact destructible building in the city!
                if (!hasTarget)
                {
                    var tb = PickAssaultBuilding(world, tdata, site, b);
                    if (tb is not null)
                    {
                        b.AssaultBuildingKey = tb.Key;
                        targetPos = tb.Position;
                        aimPos = tb.Position + new Vector3(0f, 22f, 0f);
                        hasTarget = true;
                        targetIsBuilding = true;
                    }
                    else if (cdist > 650f)
                    {
                        // Still marching toward the town
                        var toTown = new Vector3(cdx / MathF.Max(1f, cdist), 0f, cdz / MathF.Max(1f, cdist));
                        var flank = new Vector3(-toTown.Z, 0f, toTown.X) * (b.AssaultRole == 1 ? -180f : 180f);
                        b.Goal = site.Position + flank;
                        b.HasGoal = true;
                        return;
                    }
                    else
                    {
                        // City leveled! Victory roar!
                        string fallen = b.AssaultTown;
                        b.AssaultTown = "";
                        b.AssaultBuildingKey = "";
                        b.AssaultRole = 0;
                        b.HasGoal = false;
                        b.ActionKind = 8;
                        b.ActionAge = 0f;
                        b.ActionFiredCount = 0;
                        fx(b.Pos + new Vector3(0f, b.Altitude + 95f * b.Scale, 0f), 19);
                        world.Post($"STO-B ASSAULT COMPLETE: {fallen} has fallen!");
                        Counters.Add("behemoth.city_fallen");
                        return;
                    }
                }
            }
        }
        else if (isEnemy is not null || b.Faction == -2)
        {
            float scanMax = !b.FollowTarget.IsNone ? 1200f : 1800f;
            float bestD2 = scanMax * scanMax;
            var table = world.Characters;
            int myFaction = b.Faction >= 0 ? b.Faction : world.Player.Faction;
            for (int s = 0; s < table.HighWater; s++)
            {
                if (!table.Next[s].Alive) continue;
                var cold = table.Cold(s);
                if (cold is null || cold.Medical is not { Dead: false, Incapacitated: false }) continue;
                if (b.Faction != -2)
                {
                    if (cold.Faction == myFaction || isEnemy is null || !isEnemy(myFaction, cold.Faction)) continue;
                }
                else
                {
                    // Rogue Behemoth (-2) hunts any non-animal humanoid, preferring player faction
                    if (global::Meitou.Simulation.Factions.SquadRegistry.IsAnimal(cold)) continue;
                }
                var p = table.Next[s].Position;
                if (!AirMath.Ok(p)) continue;
                float dx = p.X - b.Pos.X, dz = p.Z - b.Pos.Z;
                float d2 = dx * dx + dz * dz;
                float score = b.Faction == -2 && cold.Faction == world.Player.Faction ? d2 * 0.65f : d2;
                if (score < bestD2)
                {
                    bestD2 = score;
                    targetPos = p;
                    aimPos = p + new Vector3(0f, 12f, 0f);
                    hasTarget = true;
                }
            }
        }

        if (!hasTarget)
        {
            b.HasAiLookAt = false;
            if (b.AiLeaping)
            {
                b.AiLeaping = false;
                b.Flying = false;
                b.TargetAlt = 0f;
                b.Boost = false;
            }
            return;
        }

        b.AiLookAt = aimPos;
        b.HasAiLookAt = true;

        float tdx = targetPos.X - b.Pos.X, tdz = targetPos.Z - b.Pos.Z;
        float dist = MathF.Sqrt(tdx * tdx + tdz * tdz);
        float yawToTarget = MathF.Atan2(tdx, tdz);
        float yawErr = MathF.Abs(BehemothMath.WrapAngle(yawToTarget - b.Yaw));

        // 2. Active jet-pack leap-slam flight toward target
        if (b.AiLeaping)
        {
            b.AiLeapTarget = targetPos;
            b.Goal = targetPos;
            b.HasGoal = true;
            float dropDist = 135f * b.Scale + 75f;
            if (dist <= dropDist && b.Altitude > 35f && b.TakeoffAge < 0f)
            {
                // Cut thrusters overhead -> superhero 3-point slam landing!
                b.AiLeaping = false;
                b.Flying = false;
                b.TargetAlt = 0f;
                b.Boost = false;
                b.HasGoal = false;
            }
            else if (b.Altitude < 2f && !b.Flying)
            {
                b.AiLeaping = false;
                b.Boost = false;
            }
            return;
        }

        // If airborne without a leap (e.g. from earlier flight), descend when close enough
        if (b.Flying && b.Altitude > 15f && !targetIsAir && dist < 380f)
        {
            b.Flying = false;
            b.TargetAlt = 0f;
            b.Boost = false;
        }

        // Wait for current action animation to finish before queuing the next move
        if (b.ActionKind != 0) return;

        float meleeReach = (targetIsBehemoth ? 195f : 160f) * b.Scale + 65f;
        float idealGunDist = targetIsBehemoth ? (340f * b.Scale + 220f) : (260f * b.Scale + 140f);

        // 3. Opening Kaiju Roar when squaring off against a rival Behemoth!
        if (targetIsBehemoth && b.AiRoarCooldown <= 0f && dist < 1050f && b.Altitude < 10f)
        {
            b.AiRoarCooldown = 28f + NextAi01(ref b.AiRng) * 14f;
            b.AiAttackCooldown = 2.6f;
            b.Yaw = yawToTarget;
            b.HasGoal = false;
            b.ActionKind = 8;
            b.ActionAge = 0f;
            b.ActionFiredCount = 0;
            fx(b.Pos + new Vector3(0f, b.Altitude + 95f * b.Scale, 0f), 19);
            Counters.Add("behemoth.ai_roar");
            return;
        }

        // 4. Jet-pack leap slam to close distance dramatically against a rival Behemoth or city target!
        if ((targetIsBehemoth || (targetIsBuilding && b.AssaultRole == 2)) && b.AiLeapCooldown <= 0f && b.Altitude < 5f && dist is >= 320f and <= 1600f)
        {
            b.AiLeapCooldown = 19f + NextAi01(ref b.AiRng) * 9f;
            b.AiAttackCooldown = 3.2f;
            b.AiLeaping = true;
            b.AiLeapTarget = targetPos;
            b.Flying = true;
            b.TargetAlt = 260f + NextAi01(ref b.AiRng) * 120f;
            b.Boost = dist > 750f;
            b.Kneeling = false;
            b.TakeoffAge = 0f;
            b.Goal = targetPos;
            b.HasGoal = true;
            Counters.Add("behemoth.ai_leap");
            return;
        }

        // 5. Attack selection when attack cooldown is ready and roughly facing target
        if (b.AiAttackCooldown <= 0f && yawErr < 0.85f)
        {
            b.Yaw = yawToTarget;
            b.Kneeling = false;
            b.HasGoal = false;
            b.Speed = 0f;
            b.ActionAge = 0f;
            b.ActionFiredCount = 0;
            b.FireAim = aimPos;
            b.HasFireAim = true;
            b.FireAimHigh = targetIsBehemoth || targetIsAir;

            if (dist <= meleeReach && b.Altitude < 15f && !targetIsAir)
            {
                // Close-quarters kaiju brawl: alternate colossal Sweep and Stomp!
                bool doSweep = NextAi01(ref b.AiRng) < 0.55f;
                b.ActionKind = doSweep ? (byte)2 : (byte)1;
                b.AiAttackCooldown = (doSweep ? SweepDuration : StompDuration) + 0.55f + NextAi01(ref b.AiRng) * 0.65f;
                Counters.Add(doSweep ? "behemoth.ai_sweep" : "behemoth.ai_stomp");
                return;
            }

            if (dist <= 1550f)
            {
                // Mid/long-range arsenal: Nuclear Laser (on cooldown), Field Gun, Flak Burst, Palm Rockets!
                float laserChance = targetIsBuilding ? 0.58f : 0.42f;
                if (b.AiLaserCooldown <= 0f && dist is >= 140f and <= 1150f && NextAi01(ref b.AiRng) < laserChance)
                {
                    b.LaserNow = aimPos;
                    b.ActionKind = 5;
                    b.AiLaserCooldown = 14f + NextAi01(ref b.AiRng) * 7f;
                    b.AiAttackCooldown = LaserDuration + 1.1f;
                    fx(b.Pos + new Vector3(0f, 120f * b.Scale, 0f), 25);
                    Counters.Add("behemoth.ai_laser");
                    return;
                }

                float roll = NextAi01(ref b.AiRng);
                if (b.ArmGuns && roll < 0.36f)
                {
                    b.ActionKind = 6;   // Left-arm Field Gun artillery shell
                    b.AiAttackCooldown = ArmFieldDuration + 0.85f + NextAi01(ref b.AiRng) * 0.75f;
                    Counters.Add("behemoth.ai_field");
                    return;
                }
                if (b.ArmGuns && roll < 0.68f)
                {
                    b.ActionKind = 7;   // Right-arm Flak 5-round burst
                    b.AiAttackCooldown = ArmFlakDuration + 0.90f + NextAi01(ref b.AiRng) * 0.75f;
                    Counters.Add("behemoth.ai_flak");
                    return;
                }
                b.ActionKind = 3;       // Palm Rocket 3-round salvo
                b.AiAttackCooldown = PalmFireDuration + 1.15f + NextAi01(ref b.AiRng) * 0.85f;
                Counters.Add("behemoth.ai_rockets");
                return;
            }
        }

        // 6. Tactical movement between attacks: close in or circle-strafe around rival!
        if (dist > idealGunDist * 1.15f)
        {
            b.Goal = targetPos;
            b.HasGoal = true;
        }
        else if (targetIsBehemoth && dist > meleeReach * 0.85f)
        {
            // Circle-strafe laterally while slowly closing in for a cinematic kaiju standoff
            var toTarget = new Vector3(tdx / MathF.Max(1f, dist), 0f, tdz / MathF.Max(1f, dist));
            var tangent = new Vector3(-toTarget.Z * b.AiStrafeSign, 0f, toTarget.X * b.AiStrafeSign);
            float radialBias = dist > meleeReach * 1.4f ? 0.35f : -0.10f;
            var moveDir = Vector3.Normalize(tangent * 0.85f + toTarget * radialBias);
            b.Goal = b.Pos + moveDir * 160f;
            b.HasGoal = true;
        }
        else if (!targetIsBehemoth && dist > meleeReach * 0.85f)
        {
            b.Goal = targetPos;
            b.HasGoal = true;
        }
        else
        {
            // Already in melee range: face target cleanly while waiting for next swing
            b.HasGoal = false;
            (b.Yaw, _) = BehemothMath.SteerStep(b.Yaw, 0f, yawToTarget, 0f, b.Scale, dt);
        }
    }

    void ReactNpcPanic(World world)
    {
        var table = world.Characters;
        int playerFaction = world.Player.Faction;
        int barked = 0;
        const int maxPerPulse = 2;
        const long cooldownTicks = 540;   // 18 game seconds per NPC

        for (int s = 0; s < table.HighWater && barked < maxPerPulse; s++)
        {
            if (!table.Next[s].Alive) continue;
            var cold = table.Cold(s);
            if (cold is null || cold.Medical is not { Dead: false, Incapacitated: false } || cold.Faction == playerFaction) continue;
            if (global::Meitou.Simulation.Factions.SquadRegistry.IsAnimal(cold)) continue;
            if (_lastBarkTick.TryGetValue(s, out long prev) && world.Tick - prev < cooldownTicks) continue;

            var pos = table.Next[s].Position;
            if (!AirMath.Ok(pos)) continue;

            bool nearBehemoth = false;
            foreach (var b in _list)
            {
                float reach = 1400f * b.Scale + 350f;   // ~66 m for iron, ~105 m for titan, ~175 m for canon
                float dx = pos.X - b.Pos.X, dz = pos.Z - b.Pos.Z;
                if (dx * dx + dz * dz <= reach * reach) { nearBehemoth = true; break; }
            }
            if (!nearBehemoth) continue;

            string cname = cold.Name ?? "";
            bool holy = cname.Contains("Holy", StringComparison.OrdinalIgnoreCase)
                     || cname.Contains("Paladin", StringComparison.OrdinalIgnoreCase)
                     || cname.Contains("Inquisitor", StringComparison.OrdinalIgnoreCase)
                     || cname.Contains("Okran", StringComparison.OrdinalIgnoreCase)
                     || cname.Contains("Sentinel", StringComparison.OrdinalIgnoreCase)
                     || cname.Contains("Phoenix", StringComparison.OrdinalIgnoreCase);
            if (!holy && world.SystemOf<global::Meitou.Simulation.Aggro.AggroSystem>()?.Towns is { } tdata)
            {
                foreach (var site in tdata.Sites)
                {
                    if (Vector3.DistanceSquared(site.Position, pos) < 2500f * 2500f
                        && (site.Town.Name.Contains("Stack", StringComparison.OrdinalIgnoreCase)
                            || site.Town.Name.Contains("Blister", StringComparison.OrdinalIgnoreCase)
                            || site.Town.Name.Contains("Bad Teeth", StringComparison.OrdinalIgnoreCase)
                            || site.Town.Name.Contains("Okran", StringComparison.OrdinalIgnoreCase)
                            || site.Town.Name.Contains("Holy", StringComparison.OrdinalIgnoreCase)
                            || site.Town.Name.Contains("Rebirth", StringComparison.OrdinalIgnoreCase)))
                    {
                        holy = true;
                        break;
                    }
                }
            }

            // Deterministic pick; Holy Nation reacts eagerly, other factions react more selectively
            uint hash = (uint)(s * 2654435761u ^ (uint)world.Tick * 2246822519u);
            if (!holy && (hash % 4) != 0) continue;

            var pool = holy ? HolyNationPanic : WastelandPanic;
            string line = pool[hash % (uint)pool.Length];
            var cid = table.IdOf(s);
            if (cid.IsNone) continue;
            world.Bark(cid, line);
            _lastBarkTick[s] = world.Tick;
            barked++;
            Counters.Add(holy ? "behemoth.holy_panic" : "behemoth.npc_panic");
        }
    }

    static float HorizontalDist(Vector3 a, Vector3 b) => new Vector2(a.X - b.X, a.Z - b.Z).Length();

    static Vector3 FootNow(Behemoth b, FootState f, bool isRight)
    {
        var p = !f.Swinging ? f.Planted : BehemothMath.StepArc(f.SwingFrom, f.SwingTo, f.SwingU, (BehemothRig.ThighLen + BehemothRig.ShinLen) * b.Scale * 0.20f);
        // Raise right foot dramatically during Stomp!
        if (isRight && b.ActionKind == 1)
        {
            float u = Math.Clamp(b.ActionAge / StompDuration, 0f, 1f);
            float lift = u < 0.55f ? MathF.Sin((u / 0.55f) * MathF.PI * 0.5f)
                       : u < 0.62f ? 1f - (u - 0.55f) / 0.07f
                       : 0f;
            p.Y += lift * 180f * b.Scale;
        }
        return p;
    }

    static BehemothView ToView(Behemoth b)
    {
        float dipDepth = 22f * b.Scale;
        float dip = BehemothMath.PelvisDip(b.SinceImpact, dipDepth, 7.5f);
        float armSwing = MathF.Sin(b.GaitPhase) * Math.Clamp(b.Speed / 40f, 0f, 1f) * 0.35f;
        float actionU = b.ActionKind == 1 ? Math.Clamp(b.ActionAge / StompDuration, 0f, 1f)
                      : b.ActionKind == 2 ? Math.Clamp(b.ActionAge / SweepDuration, 0f, 1f)
                      : b.ActionKind == 3 ? Math.Clamp(b.ActionAge / PalmFireDuration, 0f, 1f)
                      : b.ActionKind == 4 ? Math.Clamp(b.ActionAge / StrikeDuration, 0f, 1f)
                      : b.ActionKind == 5 ? Math.Clamp(b.ActionAge / LaserDuration, 0f, 1f)
                      : b.ActionKind == 6 ? Math.Clamp(b.ActionAge / ArmFieldDuration, 0f, 1f)
                      : b.ActionKind == 7 ? Math.Clamp(b.ActionAge / ArmFlakDuration, 0f, 1f)
                      : b.ActionKind == 8 ? Math.Clamp(b.ActionAge / RoarDuration, 0f, 1f)
                      : b.ActionKind == 9 ? Math.Clamp(b.ActionAge / LandDuration, 0f, 1f) : 0f;
        bool laserOn = b.ActionKind == 5 && b.ActionAge >= LaserCharge && b.ActionAge <= LaserStop;
        float laserChargeU = b.ActionKind == 5 && b.ActionAge < LaserCharge ? Math.Clamp(b.ActionAge / LaserCharge, 0f, 1f) : 0f;
        float laserPow = !laserOn ? 0f
            : Math.Clamp((b.ActionAge - LaserCharge) / 0.14f, 0f, 1f) * Math.Clamp((LaserStop - b.ActionAge) / 0.24f, 0f, 1f);
        float takeoffU = b.TakeoffAge >= 0f ? Math.Clamp(b.TakeoffAge / TakeoffDuration, 0f, 1f) : 0f;
        float takeoffBlend = b.TakeoffAge < 0f ? 0f
            : Math.Clamp(takeoffU / 0.10f, 0f, 1f) * Math.Clamp((1f - takeoffU) / 0.22f, 0f, 1f);
        bool thrusters = b.Flying && (b.TakeoffAge < 0f || b.TakeoffAge >= TakeoffIgnite * 0.45f) || b.Altitude > 3f;
        return new BehemothView(b.Id, b.Pos, b.Yaw, b.Scale, b.CylinderHead, b.Speed, b.GaitPhase, dip, armSwing,
            b.HeadYaw, b.KneelBlend, b.ActionKind, actionU,
            FootNow(b, b.Left, false), FootNow(b, b.Right, true), b.Hp, b.MaxHp, !b.Rider.IsNone,
            b.Altitude, b.FlightBlend, b.PitchTilt, thrusters, b.FlightPhase, b.AscentPose, b.DescentPose,
            laserOn, b.LaserNow, laserPow, laserChargeU, b.Boost, takeoffU, takeoffBlend, b.ArmGuns, b.Rider,
            b.Team, b.Autonomous, b.Faction);
    }

    public bool TryAim(int id, out Vector3 aim)
    {
        foreach (var b in _list)
        {
            if (b.Id != id) continue;
            aim = b.Pos + new Vector3(0f, b.Altitude + BehemothRig.PelvisHeight * 1.25f * b.Scale, 0f);
            return AirMath.Ok(aim);
        }
        aim = default;
        return false;
    }

    public IEnumerable<(int Id, Vector3 Aim, int Faction, bool Airborne, bool Assaulting)> Targets()
    {
        foreach (var b in _list)
        {
            var aim = b.Pos + new Vector3(0f, b.Altitude + BehemothRig.PelvisHeight * 1.25f * b.Scale, 0f);
            if (AirMath.Ok(aim))
                yield return (b.Id, aim, b.Faction, b.Altitude > 25f, !string.IsNullOrEmpty(b.AssaultTown));
        }
    }

    public BehemothView[] Views() => _list.Count == 0 ? [] : [.. _list.Select(ToView)];

    public BehemothDebrisView[] DebrisViews() => _debris.Count == 0 ? [] :
        [.. _debris.Select(d => new BehemothDebrisView(d.Id, d.Mesh, d.Pos, d.Rot, d.Scale))];

    public void Hash(ref StateHasher h)
    {
        h.Add(_list.Count);
        foreach (var b in _list) { h.Add(b.Id); h.Add(b.Pos); h.Add(b.Yaw); h.Add(b.Speed); h.Add(b.Hp); h.Add(b.KneelBlend); h.Add(b.Altitude); h.Add(b.Flying); h.Add(b.Team); h.Add(b.Autonomous); h.Add(b.Faction); }
        h.Add(_debris.Count);
        foreach (var d in _debris) { h.Add(d.Id); h.Add(d.Pos); }
    }

    public void Write(BinaryWriter w)
    {
        w.Write(1);
        w.Write(_nextId);
        w.Write(_list.Count);
        foreach (var b in _list)
        {
            w.Write(b.Id);
            w.Write(b.Pos.X); w.Write(b.Pos.Y); w.Write(b.Pos.Z);
            w.Write(b.Yaw);
            w.Write(b.Scale);
            w.Write(b.Hp);
            w.Write(b.MaxHp);
            w.Write(b.CylinderHead);
            w.Write(b.ArmGuns);
            w.Write(b.Team);
            w.Write(b.Faction);
            w.Write(b.Autonomous);
            w.Write(b.Kneeling);
            w.Write(b.KneelBlend);
            w.Write(b.Flying);
            w.Write(b.Boost);
            w.Write(b.TargetAlt);
            w.Write(b.Altitude);
            w.Write(b.HasGoal);
            w.Write(b.Goal.X); w.Write(b.Goal.Y); w.Write(b.Goal.Z);
            w.Write(b.FollowTarget.IsNone ? -1 : b.FollowTarget.Slot);
            w.Write(b.FollowTarget.IsNone ? 0 : b.FollowTarget.Generation);
            w.Write(b.Rider.IsNone ? -1 : b.Rider.Slot);
            w.Write(b.Rider.IsNone ? 0 : b.Rider.Generation);
        }
    }

    /// <summary>Reads what Write wrote; EOF (an older save) is no Behemoths; bad entries are dropped, never thrown.</summary>
    public string? Read(BinaryReader r)
    {
        _list.Clear();
        _debris.Clear();
        _lastBarkTick.Clear();
        _nextId = 0;
        try
        {
            if (r.BaseStream.CanSeek && r.BaseStream.Position >= r.BaseStream.Length) return null;
            int ver = r.ReadInt32();
            if (ver != 1) return $"unknown version {ver}";
            int next = r.ReadInt32(), n = r.ReadInt32();
            if (n < 0 || n > MaxBehemoths) return $"bad count {n}";
            for (int i = 0; i < n; i++)
            {
                int id = r.ReadInt32();
                var pos = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                float yaw = r.ReadSingle(), scale = r.ReadSingle(), hp = r.ReadSingle(), maxHp = r.ReadSingle();
                bool cyl = r.ReadBoolean(), armGuns = r.ReadBoolean();
                byte team = r.ReadByte();
                int faction = r.ReadInt32();
                bool auto = r.ReadBoolean(), kneeling = r.ReadBoolean();
                float kneelBlend = r.ReadSingle();
                bool flying = r.ReadBoolean(), boost = r.ReadBoolean();
                float targetAlt = r.ReadSingle(), alt = r.ReadSingle();
                bool hasGoal = r.ReadBoolean();
                var goal = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                int fSlot = r.ReadInt32(), fGen = r.ReadInt32();
                int rSlot = r.ReadInt32(), rGen = r.ReadInt32();
                if (id <= 0 || !AirMath.Ok(pos)) continue;
                float sc = BehemothMath.ClampScale(scale);
                float safeMax = float.IsFinite(maxHp) && maxHp > 1f ? maxHp : BaseHp * (sc / BehemothRig.ScaleIronGiant);
                float safeHp = float.IsFinite(hp) ? Math.Clamp(hp, 1f, safeMax) : safeMax;
                float safeYaw = float.IsFinite(yaw) ? BehemothMath.WrapAngle(yaw) : 0f;
                float safeAlt = float.IsFinite(alt) ? Math.Clamp(alt, 0f, 8000f) : 0f;
                float safeTAlt = float.IsFinite(targetAlt) ? Math.Clamp(targetAlt, 0f, 8000f) : 0f;
                var b = new Behemoth
                {
                    Id = id, Pos = pos, Yaw = safeYaw, Scale = sc, Hp = safeHp, MaxHp = safeMax,
                    CylinderHead = cyl, ArmGuns = armGuns, Team = team, Faction = faction, Autonomous = auto,
                    Kneeling = kneeling, KneelBlend = float.IsFinite(kneelBlend) ? Math.Clamp(kneelBlend, 0f, 1f) : 0f,
                    Flying = flying, Boost = boost, TargetAlt = safeTAlt, Altitude = safeAlt,
                    FlightBlend = Math.Clamp(safeAlt / 35f, 0f, 1f),
                    HasGoal = hasGoal && AirMath.Ok(goal), Goal = AirMath.Ok(goal) ? goal : default,
                    FollowTarget = fSlot >= 0 ? new CharacterId(fSlot, fGen) : CharacterId.None,
                    Rider = rSlot >= 0 ? new CharacterId(rSlot, rGen) : CharacterId.None,
                    AiRng = (uint)(id * 2654435761u ^ 0x9E3779B9u),
                    AiStrafeSign = (id & 1) == 0 ? 1f : -1f,
                    AiLaserCooldown = 4.5f + (id % 3) * 1.5f,
                    AiLeapCooldown = 9.0f + (id % 2) * 3.0f,
                };
                var fwd = ForwardOf(safeYaw);
                var lft = LeftOf(safeYaw);
                b.Left.Planted = new Vector3(pos.X + (lft.X * BehemothRig.HipL.X + fwd.X * BehemothRig.HipL.Z) * sc, pos.Y + BehemothRig.AnkleHeight * sc, pos.Z + (lft.Z * BehemothRig.HipL.X + fwd.Z * BehemothRig.HipL.Z) * sc);
                b.Right.Planted = new Vector3(pos.X + (lft.X * BehemothRig.HipR.X + fwd.X * BehemothRig.HipR.Z) * sc, pos.Y + BehemothRig.AnkleHeight * sc, pos.Z + (lft.Z * BehemothRig.HipR.X + fwd.Z * BehemothRig.HipR.Z) * sc);
                b.Left.PlantedYaw = b.Right.PlantedYaw = safeYaw;
                b.SeatPos = ComputeSeatPos(ToView(b));
                _list.Add(b);
            }
            _nextId = Math.Max(next, _list.Count == 0 ? 0 : _list.Max(x => x.Id));
            return null;
        }
        catch (EndOfStreamException) { return null; }
        catch (Exception e) { return e.GetType().Name; }
    }

    /// <summary>Builds world-space (Mesh, PivotPos, WorldRot, LocalBox) for all 15 rigid parts of a live Behemoth.</summary>
    public static (string Mesh, Vector3 Pos, Quaternion Rot, PartBox Box)[] BuildParts(BehemothView b)
    {
        float s = b.Scale;
        var yawQ = Quaternion.CreateFromAxisAngle(Vector3.UnitY, b.Yaw);
        var invYawQ = Quaternion.Conjugate(yawQ);
        var fwd = Vector3.Transform(Vector3.UnitZ, yawQ);

        // Sample baked MotionLab poses (Takeoff, LaserHover, Landing, Stomp, Sweep, Roar, Walk, AimFire)
        static float Ease(float t)
        {
            float c = Math.Clamp(t, 0f, 1f);
            return c * c * (3f - 2f * c);
        }
        static BehemothClips.PoseFrame Mirror(BehemothClips.PoseFrame p) => new(
            p.Crouch, p.TorsoPitch, -p.TorsoYaw, -p.TorsoRoll, p.HeadPitch,
            p.ArmRPitch, -p.ArmRRoll, p.ForearmR, p.ArmLPitch, -p.ArmLRoll, p.ForearmL,
            p.TuckR, p.TuckL);

        float tkW = b.ActionKind == 0 ? Math.Clamp(b.TakeoffBlend, 0f, 1f) : 0f;
        var tkPose = tkW > 0.005f ? BehemothClips.SampleTakeoff(b.TakeoffU) : default;
        float lhEnv = b.ActionKind == 5
            ? Math.Clamp(b.ActionU / 0.14f, 0f, 1f) * Math.Clamp((1f - b.ActionU) / 0.16f, 0f, 1f)
            : 0f;
        float lhW = lhEnv * (0.55f + 0.45f * Math.Clamp(b.FlightBlend, 0f, 1f));
        var lhPose = lhW > 0.005f ? BehemothClips.SampleLaserHover(b.ActionU) : default;

        // Baked MotionLab action clips (Stomp=1, Sweep=2, AimFire=3/4/6/7, Roar=8, Landing=9)
        float actW = 0f;
        BehemothClips.PoseFrame actPose = default;
        if (b.ActionKind is 1 or 2 or 3 or 4 or 6 or 7 or 8 or 9)
        {
            float u = b.ActionU;
            float env = Ease(u / 0.12f) * Ease((1f - u) / 0.16f);
            actW = env;
            actPose = b.ActionKind switch
            {
                1 => BehemothClips.SampleStomp(u),
                2 => BehemothClips.SampleSweep(u),
                6 => Mirror(BehemothClips.SampleAimFire(u)),
                8 => BehemothClips.SampleRoar(u),
                9 => BehemothClips.SampleLanding(u),
                _ => BehemothClips.SampleAimFire(u),
            };
        }

        float fbClamp = Math.Clamp(b.FlightBlend, 0f, 1f);
        float groundMask = 1f - fbClamp;
        float gaitWeight = Math.Clamp(b.Speed / 40f, 0f, 1f) * groundMask * (1f - Math.Clamp(b.KneelBlend, 0f, 1f));
        float walkW = b.ActionKind == 0 && tkW < 0.05f ? gaitWeight * 0.85f : 0f;
        float gaitU = ((b.GaitPhase / MathF.Tau) % 1f + 1f) % 1f;
        var walkPose = walkW > 0.01f ? BehemothClips.SampleWalk(gaitU) : default;

        // Pelvis world position: ground + PelvisHeight - dip - kneelDrop - clipCrouch, smoothly blended to Altitude + hover bob when flying
        float kneelDrop = BehemothRig.PelvisHeight * 0.42f * s * Math.Clamp(b.KneelBlend, 0f, 1f);
        float clipCrouch = tkPose.Crouch * tkW + actPose.Crouch * actW;
        float takeoffDrop = BehemothRig.PelvisHeight * 0.72f * s * Math.Clamp(clipCrouch, 0f, 0.50f);
        float groundPelvisY = MathF.Min(b.Pos.Y, MathF.Min(b.AnkleL.Y, b.AnkleR.Y) - BehemothRig.AnkleHeight * s + 15f * s)
            + BehemothRig.PelvisHeight * s - b.Dip - MathF.Max(kneelDrop, takeoffDrop);
        float hoverBob = b.FlightBlend * MathF.Sin(b.FlightPhase * 2.1f) * 14f * s;
        float airPelvisY = b.Pos.Y + b.Altitude + hoverBob + BehemothRig.PelvisHeight * s;
        float pelvisY = groundPelvisY + (airPelvisY - groundPelvisY) * fbClamp;
        var pelvisPos = new Vector3(b.Pos.X, pelvisY, b.Pos.Z);
        // Hip-pivot: pelvis yaw & hip-drop synced to bipedal gait + stance-foot tracking when pivoting in place!
        float gaitSin = MathF.Sin(b.GaitPhase);
        float hipYaw = gaitSin * 0.14f * gaitWeight;
        float hipRoll = gaitSin * 0.065f * gaitWeight;
        float pivotDelta = 0f;
        var footSpan = b.AnkleL - b.AnkleR;
        if (groundMask > 0.05f && footSpan.X * footSpan.X + footSpan.Z * footSpan.Z > 1f)
        {
            float stanceYaw = MathF.Atan2(-footSpan.Z, footSpan.X);
            pivotDelta = Math.Clamp(BehemothMath.WrapAngle(stanceYaw - b.Yaw), -0.35f, 0.35f) * groundMask;
        }
        float pelvisYaw = hipYaw + pivotDelta * 0.55f;
        float hoverRoll = b.FlightBlend * MathF.Sin(b.FlightPhase * 1.3f) * 0.055f;
        var pelvisRot = Quaternion.Normalize(yawQ * Quaternion.CreateFromYawPitchRoll(pelvisYaw, b.PitchTilt, hoverRoll + hipRoll));

        // Torso on Waist with walking lean, kneel bow, organic hover breathe, hip counter-twist, and aim twist!
        float hoverBreathe = b.FlightBlend * MathF.Sin(b.FlightPhase * 1.7f) * 0.045f;
        float leanPitch = Math.Clamp(b.Speed / 120f, 0f, 1f) * 0.08f * groundMask + b.KneelBlend * 0.22f + hoverBreathe;
        float sweepYaw = -hipYaw * 0.85f - pivotDelta * 0.45f, sweepArmPitch = 0f, sweepArmRoll = 0f, leftArmPitch = 0f, leftArmRoll = 0f, headPitch = 0f, fireRecoil = 0f;
        float aimForeL = 0f, aimForeR = 0f;
        if (b.ActionKind is 3 or 4 or 7)
        {
            // Extra elevation for skyward MIRV (4) and rapid Flak recoil pulse (7) layered over baked AimFire clip
            float u = b.ActionU;
            float raise = u < 0.24f ? Ease(u / 0.24f) : u < 0.78f ? 1f : 1f - Ease((u - 0.78f) / 0.22f);
            bool airAim = b.FlightBlend > 0.25f;
            fireRecoil = b.ActionKind == 7 && u is >= 0.22f and <= 0.76f
                ? MathF.Pow(MathF.Abs(MathF.Sin((u - 0.22f) * 29f)), 0.7f) * 0.14f : 0f;
            float extraPitch = b.ActionKind == 4 ? -0.68f : (airAim ? 0.55f : 0f);
            sweepArmPitch = (extraPitch - fireRecoil) * raise;
            aimForeR = -fireRecoil * 1.2f * raise;
            if (b.ActionKind == 4) { leanPitch -= 0.10f * raise; headPitch -= 0.24f * raise; }
            else if (airAim) { leanPitch += 0.14f * raise; headPitch += 0.26f * raise; }
        }
        else if (b.ActionKind == 6)
        {
            // Air-aim pitch adjustment for left-arm Field Gun layered over mirrored baked AimFire clip
            float u = b.ActionU;
            float raise = u < 0.26f ? Ease(u / 0.26f) : u < 0.76f ? 1f : 1f - Ease((u - 0.76f) / 0.24f);
            if (b.FlightBlend > 0.25f)
            {
                leftArmPitch = 0.55f * raise;
                leanPitch += 0.14f * raise;
                headPitch += 0.26f * raise;
            }
        }
        float torsoRoll = tkPose.TorsoRoll * tkW + lhPose.TorsoRoll * lhW + actPose.TorsoRoll * actW + walkPose.TorsoRoll * walkW;
        leanPitch += tkPose.TorsoPitch * tkW + lhPose.TorsoPitch * lhW + actPose.TorsoPitch * actW + walkPose.TorsoPitch * walkW;
        sweepYaw += tkPose.TorsoYaw * tkW + lhPose.TorsoYaw * lhW + actPose.TorsoYaw * actW + walkPose.TorsoYaw * walkW;
        var torsoPos = pelvisPos + Vector3.Transform(BehemothRig.Waist * s, pelvisRot);
        var torsoRot = Quaternion.Normalize(pelvisRot * Quaternion.CreateFromYawPitchRoll(sweepYaw, leanPitch, torsoRoll));

        // Head on Neck (looks skyward on Superman ascent, down toward landing zone on descent, or follows baked MotionLab clips!)
        float ap = Math.Clamp(b.AscentPose, 0f, 1f) * (1f - tkW * 0.85f);
        float dp = Math.Clamp(b.DescentPose, 0f, 1f);
        headPitch += dp * 0.28f - ap * 0.28f + tkPose.HeadPitch * tkW + lhPose.HeadPitch * lhW + actPose.HeadPitch * actW + walkPose.HeadPitch * walkW;
        var headPos = torsoPos + Vector3.Transform(BehemothRig.Neck * s, torsoRot);
        var headRot = Quaternion.Normalize(torsoRot * Quaternion.CreateFromYawPitchRoll(b.HeadYaw, headPitch, 0f));
        string headMesh = b.CylinderHead ? BehemothRig.HeadCyl : BehemothRig.Head;
        var headBox = b.CylinderHead ? BehemothRig.BoxHeadCyl : BehemothRig.BoxHead;

        // Arms: organic hover-stabilizer pose in flight, Superman right-arm-up on ascent, and BOTH arms raised up on descent!
        float fb = Math.Clamp(b.FlightBlend, 0f, 1f);
        float lAimMask = b.ActionKind == 6 ? 0f : 1f;
        float rAimMask = b.ActionKind is 3 or 4 or 7 ? 0f : 1f;
        float freeL = Math.Clamp(1f - dp, 0f, 1f) * lAimMask;
        float freeR = Math.Clamp(1f - ap - dp, 0f, 1f) * rAimMask;

        float hoverArmL = fb * freeL * (0.18f + MathF.Sin(b.FlightPhase * 1.9f) * 0.08f) + ap * 0.28f;
        float hoverRollL = fb * freeL * (-0.24f - MathF.Sin(b.FlightPhase * 1.4f) * 0.05f) * (1f - ap * 0.45f);
        float descentArmL = dp * -2.35f;   // both arms raised high in the air as he descends to land!
        float descentRollL = dp * -0.42f;

        float supermanArmR = ap * rAimMask * -2.85f;   // iconic Superman / Iron Giant right arm stretched out ahead & skyward!
        float supermanRollR = ap * rAimMask * -0.18f;
        float descentArmR = dp * rAimMask * -2.35f;
        float descentRollR = dp * rAimMask * 0.42f;
        float hoverArmR = fb * freeR * (0.18f + MathF.Sin(b.FlightPhase * 1.9f + 0.8f) * 0.08f);
        float hoverRollR = fb * freeR * (0.24f + MathF.Sin(b.FlightPhase * 1.4f + 0.8f) * 0.05f);

        float clipW = Math.Clamp(tkW + lhW + actW + walkW, 0f, 1f);
        float procMask = 1f - clipW;
        float clipArmLP = tkPose.ArmLPitch * tkW + lhPose.ArmLPitch * lhW + actPose.ArmLPitch * actW + walkPose.ArmLPitch * walkW;
        float clipArmLR = tkPose.ArmLRoll * tkW + lhPose.ArmLRoll * lhW + actPose.ArmLRoll * actW + walkPose.ArmLRoll * walkW;
        float clipArmRP = tkPose.ArmRPitch * tkW + lhPose.ArmRPitch * lhW + actPose.ArmRPitch * actW + walkPose.ArmRPitch * walkW;
        float clipArmRR = tkPose.ArmRRoll * tkW + lhPose.ArmRRoll * lhW + actPose.ArmRRoll * actW + walkPose.ArmRRoll * walkW;
        float clipForeL = tkPose.ForearmL * tkW + lhPose.ForearmL * lhW + actPose.ForearmL * actW + walkPose.ForearmL * walkW;
        float clipForeR = tkPose.ForearmR * tkW + lhPose.ForearmR * lhW + actPose.ForearmR * actW + walkPose.ForearmR * walkW;

        var shL = torsoPos + Vector3.Transform(BehemothRig.ShoulderL * s, torsoRot);
        var shR = torsoPos + Vector3.Transform(BehemothRig.ShoulderR * s, torsoRot);
        // Fluid natural arm sway: baked MotionLab walk/action clips + subtle breathing idle sway
        float speedNorm = Math.Clamp(b.Speed / 40f, 0f, 1f);
        float idleBreathL = (1f - fb) * (1f - speedNorm * 0.7f) * MathF.Sin(b.FlightPhase * 1.15f) * 0.045f;
        float idleBreathR = (1f - fb) * (1f - speedNorm * 0.7f) * MathF.Sin(b.FlightPhase * 1.15f + 0.5f) * 0.045f;
        float walkRollL = (1f - fb) * speedNorm * (0.06f + 0.045f * MathF.Cos(b.GaitPhase));
        float walkRollR = -(1f - fb) * speedNorm * (0.06f - 0.045f * MathF.Cos(b.GaitPhase));
        float armLPitch = ((-b.ArmSwing * (1f - fb) + idleBreathL) * lAimMask + hoverArmL + descentArmL * lAimMask) * procMask + clipArmLP + leftArmPitch;
        float armLRoll  = ((walkRollL + hoverRollL + descentRollL) * lAimMask) * procMask + clipArmLR + leftArmRoll;
        float armRPitch = ((b.ArmSwing * (1f - fb) + idleBreathR) * rAimMask + hoverArmR + supermanArmR + descentArmR) * procMask + clipArmRP + sweepArmPitch;
        float armRRoll  = ((walkRollR + hoverRollR + supermanRollR + descentRollR) * rAimMask) * procMask + clipArmRR + sweepArmRoll;
        var uArmLRot = Quaternion.Normalize(torsoRot * Quaternion.CreateFromYawPitchRoll(0f, armLPitch, armLRoll));
        var uArmRRot = Quaternion.Normalize(torsoRot * Quaternion.CreateFromYawPitchRoll(0f, armRPitch, armRRoll));

        var elbowLOff = new Vector3(0.50f, -0.866f, 0f) * (BehemothRig.UpperArmLen * s);
        var elbowROff = new Vector3(-0.50f, -0.866f, 0f) * (BehemothRig.UpperArmLen * s);
        var elL = shL + Vector3.Transform(elbowLOff, uArmLRot);
        var elR = shR + Vector3.Transform(elbowROff, uArmRRot);

        // Phase-lagged forearm bend so elbows whip smoothly behind the upper arm's stride momentum
        float lagSwingL = MathF.Sin(b.GaitPhase - 0.55f) * speedNorm * 0.35f;
        float lagSwingR = -MathF.Sin(b.GaitPhase - 0.55f) * speedNorm * 0.35f;
        float procFBendL = ((-0.18f - MathF.Max(0f, -lagSwingL) * 0.85f * (1f - fb) - fb * 0.36f - ap * 0.22f) * (1f - dp) - dp * 0.38f) * lAimMask;
        float procFBendR = ((-0.18f - MathF.Max(0f, -lagSwingR) * 0.85f * (1f - fb) - fb * 0.36f) * (1f - ap) * (1f - dp) - dp * 0.38f) * rAimMask;
        float fBendL = procFBendL * procMask + clipForeL + aimForeL;
        float fBendR = procFBendR * procMask + clipForeR + aimForeR;
        var fArmLRot = Quaternion.Normalize(uArmLRot * Quaternion.CreateFromAxisAngle(Vector3.UnitX, fBendL));
        var fArmRRot = Quaternion.Normalize(uArmRRot * Quaternion.CreateFromAxisAngle(Vector3.UnitX, fBendR));

        var wristLOff = new Vector3(0.45f, -0.892f, 0.05f) * (BehemothRig.ForearmLen * s);
        var wristROff = new Vector3(-0.45f, -0.892f, 0.05f) * (BehemothRig.ForearmLen * s);
        var wrL = elL + Vector3.Transform(wristLOff, fArmLRot);
        var wrR = elR + Vector3.Transform(wristROff, fArmRRot);

        // 2-bone analytical leg IK for Left and Right legs (with airborne knee tuck from baked MotionLab clips!)
        var hipL = pelvisPos + Vector3.Transform(BehemothRig.HipL * s, pelvisRot);
        var hipR = pelvisPos + Vector3.Transform(BehemothRig.HipR * s, pelvisRot);
        float tLen = BehemothRig.ThighLen * s, sLen = BehemothRig.ShinLen * s;
        float legSpan = tLen + sLen;
        float stompLiftL = b.ActionKind == 1 ? actPose.TuckL * actW : 0f;
        float stompLiftR = b.ActionKind == 1 ? actPose.TuckR * actW : 0f;
        float airTuckL = (tkPose.TuckL * tkW + lhPose.TuckL * lhW) * fb + stompLiftL;
        float airTuckR = (tkPose.TuckR * tkW + lhPose.TuckR * lhW) * fb + stompLiftR;
        var ankleL = b.AnkleL + new Vector3(0f, airTuckL * legSpan * 0.45f, 0f) - fwd * (airTuckL * legSpan * 0.22f);
        var ankleR = b.AnkleR + new Vector3(0f, airTuckR * legSpan * 0.45f, 0f) - fwd * (airTuckR * legSpan * 0.22f);
        var ikL = BehemothMath.SolveLegIk(hipL, ankleL, fwd, tLen, sLen);
        var ikR = BehemothMath.SolveLegIk(hipR, ankleR, fwd, tLen, sLen);

        static Quaternion AimDown(Quaternion yawBase, Quaternion invYaw, Vector3 from, Vector3 to)
        {
            var d = to - from;
            if (d.LengthSquared() < 1e-6f) return yawBase;
            var localDir = Vector3.Transform(Vector3.Normalize(d), invYaw);
            return Quaternion.Normalize(yawBase * AirFrame.FromTo(-Vector3.UnitY, localDir));
        }

        var thighLRot = AimDown(yawQ, invYawQ, hipL, ikL.Knee);
        var shinLRot = AimDown(yawQ, invYawQ, ikL.Knee, ikL.Foot);
        var thighRRot = AimDown(yawQ, invYawQ, hipR, ikR.Knee);
        var shinRRot = AimDown(yawQ, invYawQ, ikR.Knee, ikR.Foot);

        return
        [
            (BehemothRig.Pelvis,    pelvisPos, pelvisRot, BehemothRig.BoxPelvis),
            (BehemothRig.Torso,     torsoPos,  torsoRot,  BehemothRig.BoxTorso),
            (headMesh,              headPos,   headRot,   headBox),
            (BehemothRig.UpperArmL, shL,       uArmLRot,  BehemothRig.BoxUpperArmL),
            (BehemothRig.ForearmL,  elL,       fArmLRot,  BehemothRig.BoxForearmL),
            (BehemothRig.HandL,     wrL,       fArmLRot,  BehemothRig.BoxHandL),
            (BehemothRig.UpperArmR, shR,       uArmRRot,  BehemothRig.BoxUpperArmR),
            (BehemothRig.ForearmR,  elR,       fArmRRot,  BehemothRig.BoxForearmR),
            (BehemothRig.HandR,     wrR,       fArmRRot,  BehemothRig.BoxHandR),
            (BehemothRig.ThighL,    hipL,      thighLRot, BehemothRig.BoxThighL),
            (BehemothRig.ShinL,     ikL.Knee,  shinLRot,  BehemothRig.BoxShinL),
            (BehemothRig.FootL,     ikL.Foot,  yawQ,      BehemothRig.BoxFootL),
            (BehemothRig.ThighR,    hipR,      thighRRot, BehemothRig.BoxThighR),
            (BehemothRig.ShinR,     ikR.Knee,  shinRRot,  BehemothRig.BoxShinR),
            (BehemothRig.FootR,     ikR.Foot,  yawQ,      BehemothRig.BoxFootR),
        ];
    }
}
