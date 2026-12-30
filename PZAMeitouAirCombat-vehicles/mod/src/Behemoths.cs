// Stobe's Foundry by PZA: Behemoth ("Iron Giant") simulation, companion AI, kneel, stomp/sweep, multi-box HitBox, and 15-part breakup.
// Author: PZA. Licence: GPLv3 or later.
// Simulation side (serial SlowWorld tick, deterministic, hashed). Renders in AirFrame from BehemothView / BehemothDebrisView snapshots.
using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Carriers;

namespace PZA.AirCombat.Meitou;

/// <summary>Console / API command for Behemoths: spawn, spawn_rival, duel, auto, faction, walk, follow, mount, dismount, drive, fly, land, kneel, stand, stomp, sweep, slam, fire, strike, stop, detonate, clear.</summary>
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
    byte Team = 0, bool Autonomous = false, int Faction = -1, float SlamGround = 0f, float SlamHitY = 0f,
    bool PalmLow = false, float ReelPitch = 0f, float ReelRoll = 0f,
    float AimPitch = 0f, float AimYaw = 0f, bool PunchHigh = false, float FootTurnL = 0f, float FootTurnR = 0f, byte Lost = 0,
    byte Extra = 0, float ExtraU = 0f, float ExtraW = 0f, float HeadPitch = 0f, float Slope = 0f);   // 0.28.0: what lies over his stance (a BehemothMoves.Move; 0 none), how far in, how much

/// <summary>One detached tumbling Behemoth part after detonation (machinima breakup debris).</summary>
public readonly record struct BehemothDebrisView(int Id, string Mesh, Vector3 Pos, Quaternion Rot, float Scale, bool Guns = false);   // Guns: his arm guns were on (0.27.2)

public sealed partial class Behemoths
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
    public const float ArmFieldAt = 0.34f, ArmFlakAt = 0.28f, ArmFlakGap = 0.14f;   // seconds into the clip: the shots
    public const float RoarDuration = 2.40f;
    public const float LandDuration = 1.95f;
    /// <summary>0.17.46: the sword flourish (action 10). Pure show: it deals no damage and any order, threat or hit ends it at once.</summary>
    public const byte Flourish = 10;
    /// <summary>0.20.0: the ground slam (action 11): he leaps and drives the cleaver into the ground (BehemothSlam). Hits and orders do not stop it.</summary>
    public const byte Slam = 11;
    /// <summary>The slam's wave: its blast radius and damage, how many radii the knock-down wave runs, and its effect kind.</summary>
    public static float SlamRadius(float scale) => 260f * scale + 60f;
    public const float SlamDamage = 120f, SlamReach = 2.8f;
    public const byte SlamFx = 26;
    /// <summary>0.21.0: the lightning palm (action 12): seven hand signs, a charge, a dash at the target and the palm driven into it (BehemothPalm).</summary>
    public const byte Palm = 12;
    /// <summary>0.28.0: shot out of the sky: he falls, spinning, onto his front (BehemothMoves.Crash), skids and bursts.</summary>
    public const byte Crash = 14;
    /// <summary>0.28.0: down on the ground: beside a fire (down, there, up again) or switched off (down, off, waking).</summary>
    public const byte SitDown = 15, Sitting = 16, SitUp = 17, PowerDown = 18, PowerOff = 19, WakeUp = 20;
    public static bool Resting(byte action) => action is >= SitDown and <= WakeUp;
    static BehemothMoves.Move RestMove(byte action) => action switch
    {
        SitDown => BehemothMoves.Move.SitDown, Sitting => BehemothMoves.Move.Sitting, SitUp => BehemothMoves.Move.SitUp,
        WakeUp => BehemothMoves.Move.WakeUp, Crash => BehemothMoves.Move.Crash, _ => BehemothMoves.Move.PowerDown,
    };
    /// <summary>When he meets the ground in SitDown and PowerDown (s on the move's clock).</summary>
    const float SatAt = 1.86f, DroppedAt = 0.45f + 1.86f * 0.9f;

    /// <summary>0.27.0: his death: down on a knee, a try to stand, over onto his chest, and there he bursts (BehemothMoves.Fall). Seconds on the move's clock.</summary>
    public const byte Fall = 13;
    public const float FallDuration = 3.0f, FallKneeAt = 0.74f, FallLandAt = 2.78f, FallBurstAt = 2.90f;
    /// <summary>The palm hits one thing hard: a small blast, a short wave. Its effect kinds: the blow, a hand sign, the lightning's chirp.</summary>
    public static float PalmRadius(float scale) => 110f * scale + 30f;
    public const float PalmDamage = 320f, PalmReach = 1.3f;
    public const byte PalmFx = 27, SignFx = 28, ChirpFx = 29;
    /// <summary>How far he dashes with no target, and at most; how fast he turns after a target while he signs (rad/s).</summary>
    public const float PalmRun = 1500f, PalmRunMax = 2600f, PalmTurn = 1.6f;
    /// <summary>These moves carry his whole body, feet and rider by their own clip; hits and orders do not stop them.</summary>
    public static bool FullClip(byte action) => action is Slam or Palm;
    public const int PalmSalvoCount = 3;
    /// <summary>0.22.0: the size of the Stobe whose palm rocket is being fired (set just before the call, read by the host's fireRocket).</summary>
    public float RocketScale = 0.22f;
    /// <summary>0.24.0: the white phosphorus shells Stobes fired this tick (from his palm, at a spot): the host launches them and empties it.</summary>
    public readonly List<(Vector3 From, Vector3 At)> WpShots = [];
    /// <summary>0.22.0: a palm rocket by its Stobe's size: the 23 m one fires the launcher's rocket (6 m blast, 100 damage); a bigger one's
    /// blast and damage grow with his height (27 m and 455 at 106 m), with a bigger burst to match. Same name, so it flies and is drawn as a rocket.</summary>
    public static GunSpec RocketFor(float scale)
    {
        float k = Math.Clamp(scale / 0.22f, 1f, 5f);
        if (k < 1.5f) return GunSpec.Rocket;
        byte burst = k >= 3.5f ? (byte)9 : (byte)6;
        return GunSpec.Rocket with { Shell = GunSpec.Rocket.Shell with { BlastRadius = 60f * k, Damage = 100f * k, BurstFx = burst, GroundFx = burst } };
    }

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
        public byte Lost;   // 0.23.0: how much of the left arm has broken off (BehemothPace.ArmLost)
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
        public bool WpShot;   // 0.24.0: the palm fires one white phosphorus shell, not its rockets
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
        // 0.22.0: a hard hit: how hard (0..1), how long ago, and which way it threw him (not saved, as his moves are not)
        public float ReelPower, ReelAge = 60f;
        public Vector3 ReelDir;
        // 0.28.0: which way he flinches, the steady fire he is under and his forearms' answer to it, the piece of his arm just lost; what he does with nothing to do
        public byte HitMove, IdleMove;
        public float Heat, ShieldFor, ShieldW, ShieldAge, StumpAge = 99f, CalmAge, IdleAge, IdleWait = 5f, HeadPitch, Slope;
        public int IdleCount;
        public Vector3 WatchAt, SitFace, CrashVel;
        public bool Watching, GoSit, AutoSat, RiseSoon;
        public float DropSpeed, Skid, SkidDust;
        // who he owes a blow (another Stobe that hit him hard), when he may owe the next one, and whether the blow he is giving is one he owed
        public int Grudge, AnswerAt;
        public float GrudgeWait;
        public bool Answering;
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
        public float AiSlamCooldown;
        // the slam: the ground (world Y) he stands on, and that under his two landing spots and the blade's
        public float SlamHome, SlamLandL, SlamLandR, SlamHitY;
        public Vector3 SlamFromL, SlamFromR;
        // the lightning palm: who it is meant for (a Behemoth, a character, or only a spot), its line and length once he dashes, and the low strike
        public int PalmRival;
        public CharacterId PalmMark;
        public bool PalmAimed, PalmLow, PalmLocked;
        public Vector3 PalmSpot;
        public float PalmDash, PalmRan;
        public float AiPalmCooldown;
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
        public bool Resting, Guns;
    }

    readonly List<Behemoth> _list = [];
    /// <summary>0.27.0: those already dead, on their way to the ground: nobody aims at them, orders them, hits them or saves them.</summary>
    readonly List<Behemoth> _dying = [];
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
    /// <summary>0.49.4: the faction whose people and vehicles the step now landing spares (null: nobody): a Behemoth on his own does not trample his side.</summary>
    int? _sparedFaction;
    public bool Spares(int? faction) => _sparedFaction is { } f && faction == f;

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

    /// <summary>Stops a running flourish; the renderer's smoother carries him back to his stance.</summary>
    static void EndFlourish(Behemoth b, string why)
    {
        if (b.ActionKind != Flourish) return;
        b.ActionKind = 0;
        b.ActionAge = 0f;
        Counters.Add("behemoth.flourish_stopped." + why);
    }

    static bool OnGround(Behemoth b) => !b.Flying && b.Altitude <= 5f && b.TakeoffAge < 0f;

    static Vector3 Local(Behemoth b, Vector3 p) => LeftOf(b.Yaw) * (p.X * b.Scale) + ForwardOf(b.Yaw) * (p.Z * b.Scale);

    /// <summary>Where the slam's blade enters the ground.</summary>
    public static Vector3 SlamHit(BehemothView b) =>
        new Vector3(b.Pos.X, b.SlamHitY, b.Pos.Z) + (LeftOf(b.Yaw) * BehemothSlam.Hit.X + ForwardOf(b.Yaw) * BehemothSlam.Hit.Z) * b.Scale;

    void StartSlam(World world, Behemoth b)
    {
        b.Kneeling = false;
        b.Speed = 0f;
        b.ActionKind = Slam;
        b.ActionAge = 0f;
        b.ActionFiredCount = 0;
        Span<Quaternion> q = stackalloc Quaternion[BehemothSlam.Parts];
        var (_, landL, landR) = BehemothSlam.Sample(BehemothSlam.LandU, q);
        float Ground(Vector3 local) { var p = b.Pos + Local(b, local); return Math.Clamp(GroundAt(world, p.X, p.Z, b.Pos.Y), b.Pos.Y - 180f * b.Scale, b.Pos.Y + 180f * b.Scale); }
        b.SlamHome = b.Pos.Y;
        b.SlamLandL = Ground(landL);
        b.SlamLandR = Ground(landR);
        b.SlamHitY = Ground(BehemothSlam.Hit);
        b.SlamFromL = b.Left.Planted;
        b.SlamFromR = b.Right.Planted;
        Counters.Add("behemoth.slam");
    }

    /// <summary>The slam moves his feet from the leap on: from where they stood, by the clip, onto the ground they come down on, and home again.</summary>
    static void SlamFeet(World world, Behemoth b)
    {
        float u = b.ActionAge / BehemothSlam.Duration;
        if (u < BehemothSlam.LeapU) { b.SlamFromL = b.Left.Planted; b.SlamFromR = b.Right.Planted; return; }
        Span<Quaternion> q = stackalloc Quaternion[BehemothSlam.Parts];
        var (_, landL, landR) = BehemothSlam.Sample(BehemothSlam.LandU, q);
        var (_, homeL, homeR) = BehemothSlam.Sample(BehemothSlam.LeapU, q);
        var (_, atL, atR) = BehemothSlam.Sample(u, q);
        float left = 1f - Math.Clamp((u - BehemothSlam.LeapU) / (0.6f * (BehemothSlam.LandU - BehemothSlam.LeapU)), 0f, 1f);
        left = left * left * (3f - 2f * left);
        void Put(FootState f, Vector3 at, Vector3 home, Vector3 land, float landY, Vector3 from)
        {
            Vector3 World(Vector3 p)
            {
                float t = Math.Clamp(HorizontalDist(p, home) / MathF.Max(1f, HorizontalDist(land, home)), 0f, 1f);
                float ownY = StandingAnkle(world, b.Pos, b.Yaw, b.Scale, ReferenceEquals(f, b.Left)).Y - BehemothRig.AnkleHeight * b.Scale;
                return b.Pos with { Y = ownY + (landY - ownY) * t + p.Y * b.Scale } + Local(b, p);
            }
            f.Planted = World(at) + (from - World(home)) * left;
            f.PlantedYaw = b.Yaw;
            f.Swinging = false;
        }
        Put(b.Left, atL, homeL, landL, b.SlamLandL, b.SlamFromL);
        Put(b.Right, atR, homeR, landR, b.SlamLandR, b.SlamFromR);
    }

    /// <summary>The lightning palm at a spot (what stands there is followed: a Behemoth first, then a person), or straight ahead.</summary>
    void StartPalm(World world, Behemoth b, Vector3? at)
    {
        b.Kneeling = false;
        b.HasGoal = false;
        b.PilotDrive = false;
        b.DriveForward = b.DriveTurn = 0f;
        b.Speed = 0f;
        b.ActionKind = Palm;
        b.ActionAge = 0f;
        b.ActionFiredCount = 0;
        b.PalmRival = 0;
        b.PalmMark = CharacterId.None;
        b.PalmLow = b.PalmLocked = false;
        b.PalmDash = b.PalmRan = 0f;
        b.PalmAimed = at is not null;
        if (at is { } spot)
        {
            b.PalmSpot = spot;
            float best = float.PositiveInfinity;
            foreach (var other in _list)
            {
                float d = HorizontalDist(other.Pos, spot);
                if (other.Id == b.Id || other.Altitude > 60f * other.Scale || d > 320f * other.Scale + 60f || d >= best) continue;
                (best, b.PalmRival) = (d, other.Id);
            }
            if (b.PalmRival == 0)
            {
                best = 90f;
                var table = world.Characters;
                for (int s = 0; s < table.HighWater; s++)
                {
                    if (!table.Next[s].Alive || table.Cold(s) is not { Medical.Dead: false } || table.IdOf(s) == b.Rider || !AirMath.Ok(table.Next[s].Position)) continue;
                    float d = HorizontalDist(table.Next[s].Position, spot);
                    if (d < best) (best, b.PalmMark) = (d, table.IdOf(s));
                }
            }
        }
        Counters.Add("behemoth.palm");
    }

    /// <summary>Where the palm's target is now; one that is gone leaves the spot it was last at.</summary>
    Vector3 PalmTarget(World world, Behemoth b)
    {
        if (b.PalmRival != 0 && _list.Find(x => x.Id == b.PalmRival) is { } rival) b.PalmSpot = rival.Pos;
        else if (!b.PalmMark.IsNone && world.Characters.TryResolveNext(b.PalmMark, out int slot) && AirMath.Ok(world.Characters.Next[slot].Position))
            b.PalmSpot = world.Characters.Next[slot].Position;
        return b.PalmSpot;
    }

    /// <summary>How far to run so the palm lands on a target <paramref name="dist"/> away: never backwards, never past the longest run.</summary>
    public static float PalmDashLength(float dist, bool low, float scale) =>
        float.IsFinite(dist) ? Math.Clamp(dist - (low ? BehemothPalm.Low.Z : BehemothPalm.High.Z) * scale, 0f, PalmRunMax * scale) : 0f;

    /// <summary>One tick of the lightning palm: he turns after the target while he signs, locks his line, runs it and strikes.</summary>
    void StepPalm(World world, Behemoth b, float dt, float ratio, Action<Vector3, byte> fx, Action<Vector3, float, float, string, byte> blast,
        Action<Vector3, float, float, string>? crush, Action<Vector3, float, float, bool>? stumble)
    {
        float u = b.ActionAge / BehemothPalm.Duration;
        // events in their order: seven signs, the charge, the dash's chirp, the blow
        while (b.ActionFiredCount < BehemothPalm.Signs + 3)
        {
            int n = b.ActionFiredCount;
            float due = n < BehemothPalm.Signs ? BehemothPalm.SignU + n * BehemothPalm.SignGap
                      : n == BehemothPalm.Signs ? BehemothPalm.ChargeU : n == BehemothPalm.Signs + 1 ? BehemothPalm.DashU : BehemothPalm.StrikeU;
            if (u < due) break;
            b.ActionFiredCount++;
            if (n < BehemothPalm.Signs + 2)
            {
                fx(PalmPlace(ToView(b)), n < BehemothPalm.Signs ? SignFx : ChirpFx);
                Counters.Add(n < BehemothPalm.Signs ? "behemoth.palm_sign" : "behemoth.palm_chirp");
                continue;
            }
            var hitAt = PalmPlace(ToView(b));
            _immuneBehemothId = b.Id;
            _exemptRider = b.Rider;
            try
            {
                blast(hitAt, PalmRadius(b.Scale), PalmDamage * MathF.Max(1f, ratio), $"behemoth {b.Id} lightning palm", PalmFx);
                crush?.Invoke(hitAt, 160f * b.Scale + 50f, 2000f * MathF.Max(1f, ratio), $"behemoth {b.Id} lightning palm");
            }
            finally { _immuneBehemothId = 0; _exemptRider = CharacterId.None; }
            Counters.Add(b.PalmLow ? "behemoth.palm_hit_low" : "behemoth.palm_hit");
        }

        if (!b.PalmLocked && b.PalmAimed)
        {
            var to = PalmTarget(world, b) - b.Pos;
            if (to.X * to.X + to.Z * to.Z > 1f)
            {
                float err = BehemothMath.WrapAngle(MathF.Atan2(to.X, to.Z) - b.Yaw), step = PalmTurn / MathF.Sqrt(MathF.Max(1f, ratio)) * dt;
                b.Yaw = BehemothMath.WrapAngle(b.Yaw + Math.Clamp(err, -step, step));
            }
        }
        if (!b.PalmLocked && u >= BehemothPalm.DashU)
        {
            b.PalmLocked = true;
            b.PalmLow = b.PalmAimed && b.PalmRival == 0;
            b.PalmDash = b.PalmAimed ? PalmDashLength(HorizontalDist(PalmTarget(world, b), b.Pos), b.PalmLow, b.Scale) : PalmRun * b.Scale;
            b.PalmRan = 0f;
            b.CrushCooldown = 0f;
        }
        if (!b.PalmLocked) return;
        float ran = BehemothPalm.Travel(u);
        if (ran <= b.PalmRan) return;
        b.Pos += ForwardOf(b.Yaw) * (b.PalmDash * (ran - b.PalmRan));
        b.PalmRan = ran;
        if (b.CrushCooldown <= 0f && b.PalmDash > 60f * b.Scale)
        {
            b.CrushCooldown = 0.12f;      // he goes through what stands in his way, and people beside his line are thrown aside
            _exemptRider = b.Rider;
            try
            {
                crush?.Invoke(b.Pos + ForwardOf(b.Yaw) * (120f * b.Scale), 95f * b.Scale + 55f, 750f * MathF.Max(1f, ratio), $"behemoth {b.Id} dash");
                stumble?.Invoke(b.Pos, 200f * b.Scale + 50f, 0.8f, true);
            }
            finally { _exemptRider = CharacterId.None; }
        }
    }

    /// <summary>The middle of his right palm in the world.</summary>
    public static Vector3 PalmPlace(BehemothView b)
    {
        var hand = BuildParts(b)[8];
        return hand.Pos + Vector3.Transform(BehemothPalm.PalmAt * b.Scale, hand.Rot);
    }

    /// <summary>From the charge on the palm's clip moves his feet, over the ground under each; until then he stands and steps round as he turns.</summary>
    const float PalmFeetU = 3f / BehemothPalm.Duration;
    static void PalmFeet(World world, Behemoth b)
    {
        float u = b.ActionAge / BehemothPalm.Duration;
        if (u < PalmFeetU) { b.SlamFromL = b.Left.Planted; b.SlamFromR = b.Right.Planted; return; }
        var (_, atL, atR) = BehemothPalm.Sample(u, b.PalmLow, []);
        float left = 1f - Math.Clamp((u - PalmFeetU) / 0.045f, 0f, 1f);
        left = left * left * (3f - 2f * left);
        void Put(FootState f, Vector3 at, Vector3 from)
        {
            var p = b.Pos + Local(b, at);
            p.Y = Math.Clamp(GroundAt(world, p.X, p.Z, b.Pos.Y), b.Pos.Y - 120f * b.Scale, b.Pos.Y + 120f * b.Scale) + at.Y * b.Scale;
            f.Planted = Vector3.Lerp(p, from, left);
            f.PlantedYaw = b.Yaw;
            f.Swinging = false;
        }
        Put(b.Left, atL, b.SlamFromL);
        Put(b.Right, atR, b.SlamFromR);
    }

    /// <summary>Is a slam worth it: a crowd of enemies where the blade comes down and none of his own among them.</summary>
    static bool SlamPays(World world, Behemoth b, Func<int, int, bool>? isEnemy)
    {
        var at = b.Pos + Local(b, BehemothSlam.Hit);
        float near = SlamRadius(b.Scale) * 1.6f;
        var table = world.Characters;
        int mine = b.Faction >= 0 ? b.Faction : world.Player.Faction, foes = 0;
        for (int s = 0; s < table.HighWater; s++)
        {
            if (!table.Next[s].Alive || table.Cold(s) is not { Medical: { Dead: false } medical } cold) continue;
            var id = table.IdOf(s);
            if (id == b.Rider || !AirMath.Ok(table.Next[s].Position) || HorizontalDist(table.Next[s].Position, at) > near) continue;
            if (b.Faction == -2) { if (!medical.Incapacitated) foes++; continue; }
            if (isEnemy is not null && cold.Faction != mine && isEnemy(mine, cold.Faction)) { if (!medical.Incapacitated) foes++; }
            else if (cold.Faction == mine || cold.Faction == world.Player.Faction) return false;
        }
        return foes >= 3;
    }

    Behemoth? Find(int id) => id > 0 ? _list.Find(x => x.Id == id) : _list.FindLast(x => !Roams(x));   // an order without a number is never for the roaming one

    public void Command(World world, BehemothCommand c, Action<string> note, Action<Vector3, byte> fx,
        Action<Vector3, float, float, string, byte> blast, Action<Vector3, Vector3, float>? onCityAssault = null)
    {
        if (c.Ask == "roam") { RoamCommand(world, c, note); return; }
        if (c.Ask is not ("flourish" or "spawn" or "wow" or "armguns" or "boost") && Find(c.Id) is { ActionKind: Flourish } showing
            && (c.Ask != "drive" || MathF.Abs(c.Forward) > 0.01f || MathF.Abs(c.Turn) > 0.01f))
            EndFlourish(showing, "order");
        if (c.Ask is "mount" or "dismount" or "fly" or "kneel" && Find(c.Id) is { } moving && FullClip(moving.ActionKind)) { note($"behemoth {moving.Id} busy"); return; }
        if (Find(c.Id) is { } down && Resting(down.ActionKind)
            && c.Ask is "mount" or "dismount" or "fly" or "kneel" or "stand" or "stomp" or "sweep" or "slam" or "palm" or "wow" or "flourish" or "fire" or "wp" or "strike" or "laser" or "field" or "flak"
            && Find(c.Id) is { } sat && Resting(sat.ActionKind))
        {
            sat.RiseSoon = true;
            note($"behemoth {sat.Id} is down: he gets up first");
            return;
        }
        switch (c.Ask)
        {
            case "sit":
            case "power":
            {
                var b = Find(c.Id);
                if (b is null) { note($"behemoth {c.Ask}: none spawned"); return; }
                if (Resting(b.ActionKind) && (c.Ask == "sit" || b.ActionKind is not (SitDown or Sitting))) { b.RiseSoon = true; note($"behemoth {b.Id} gets up"); return; }
                if (b.ActionKind != 0 && !Resting(b.ActionKind)) { note($"behemoth {b.Id} busy"); return; }
                if (!OnGround(b) || b.Kneeling || b.KneelBlend > 0.03f || b.PendingDismount || !b.PendingRider.IsNone) { note($"behemoth {b.Id} {c.Ask}: he has to stand on the ground first"); return; }
                b.HasGoal = b.PilotDrive = b.Autonomous = b.AutoSat = b.RiseSoon = b.GoSit = false;
                b.FollowTarget = CharacterId.None;
                if (c.Ask == "sit")
                {
                    var fire = FireNear(world, b.Pos, 2500f * b.Scale + 600f);
                    b.SitFace = fire ?? b.Pos + ForwardOf(b.Yaw) * 100f;
                    b.GoSit = true;
                    b.ReelAge = MathF.Max(b.ReelAge, 3f);
                    note($"behemoth {b.Id} sits down" + (fire is null ? "" : " by the fire"));
                    return;
                }
                b.ActionAge = b.ActionKind == 0 ? 0f : DroppedAt;   // from beside the fire he only sinks
                b.ActionFiredCount = b.ActionKind == 0 ? 0 : 1;
                b.ActionKind = PowerDown;
                b.Speed = 0f;
                Counters.Add("behemoth.power_down");
                note($"behemoth {b.Id} powers down");
                return;
            }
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
            case "wp":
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
                    // 0.22.0: rockets aimed at the spot another Stobe stands on go for his chest, not his feet
                    if (c.Ask == "fire" && _list.Find(o => o.Id != b.Id && HorizontalDist(o.Pos, aim) < 260f * o.Scale + 40f) is { } foe)
                        aim = foe.Pos + new Vector3(0f, 620f * foe.Scale, 0f);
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
                    if (b.Lost >= 2) { note($"behemoth {b.Id} field gun: it went with his left forearm"); return; }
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
                if (c.Ask == "wp" && !hasTarget) { note("behemoth wp: needs <x_m> <z_m>"); return; }
                b.WpShot = c.Ask == "wp";
                if (b.WpShot)
                {
                    b.ActionKind = 3;
                    Counters.Add("behemoth.wp");
                    note($"behemoth {b.Id} raising his palm to fire white phosphorus at {AirSystem.V(b.FireAim)}");
                    return;
                }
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
                    else { note("behemoth duel: there is no Behemoth of yours here to duel. Spawn one first: air behemoth spawn <x> <z>"); return; }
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
                foreach (var b in _list) if (c.Id == 0 || b.Id == c.Id) { b.GoSit = false; b.HasGoal = false; b.FollowTarget = CharacterId.None; b.PilotDrive = false; b.Autonomous = false; b.AiLeaping = false; b.HasAiLookAt = false; }
                note("behemoth stopped");
                return;
            }
            case "flourish":
            {
                var b = Find(c.Id);
                if (b is null) { note("behemoth flourish: none spawned"); return; }
                if (b.ActionKind != 0) { note($"behemoth {b.Id} busy"); return; }
                if (b.Flying || b.Altitude > 5f || b.Kneeling || b.KneelBlend > 0.05f || b.Speed > 5f || b.HasGoal || b.PilotDrive)
                {
                    note($"behemoth {b.Id} flourish: he has to stand still on the ground first");
                    return;
                }
                b.ActionKind = Flourish;
                b.ActionAge = 0f;
                b.ActionFiredCount = 0;
                Counters.Add("behemoth.flourish");
                note($"behemoth {b.Id} sword flourish");
                return;
            }
            case "slam":
            {
                var b = Find(c.Id);
                if (b is null) { note("behemoth slam: none spawned"); return; }
                if (b.ActionKind != 0) { note($"behemoth {b.Id} busy"); return; }
                if (!OnGround(b) || b.PendingDismount || !b.PendingRider.IsNone) { note($"behemoth {b.Id} slam: he has to stand on the ground first"); return; }
                StartSlam(world, b);
                note($"behemoth {b.Id} ground slam!");
                return;
            }
            case "palm":
            {
                var b = Find(c.Id);
                if (b is null) { note("behemoth palm: none spawned"); return; }
                if (b.ActionKind != 0) { note($"behemoth {b.Id} busy"); return; }
                if (!OnGround(b) || b.PendingDismount || !b.PendingRider.IsNone) { note($"behemoth {b.Id} palm: he has to stand on the ground first"); return; }
                if (b.Lost >= 1) { note($"behemoth {b.Id} palm: he cannot make the signs without his left hand"); return; }
                Vector3? at = AirMath.Ok(new Vector3(c.At.X, 0f, c.At.Z)) && (c.At.X != 0f || c.At.Z != 0f) ? new Vector3(c.At.X, b.Pos.Y, c.At.Z) : null;
                StartPalm(world, b, at);
                note($"behemoth {b.Id} lightning palm" + (b.PalmRival != 0 ? $" at behemoth {b.PalmRival}" : !b.PalmMark.IsNone ? " at a person" : at is { } to ? $" at {AirSystem.V(to)}" : ""));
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
                int n = _list.Count + _dying.Count, d = _debris.Count;
                _list.Clear();
                _dying.Clear();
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
        if (Resting(b.ActionKind))
        {
            var sat = BuildParts(b)[1];   // 0.28.0: he sits, the rider with him
            return sat.Pos + Vector3.Transform((BehemothRig.ShoulderSeatL + new Vector3(0f, 12f, 0f)) * s, sat.Rot);
        }
        if (FullClip(b.ActionKind) && ClipWeight(b) is > 0f and var w)
        {
            // 0.20.0: the rider goes with his shoulder through the leap
            var torso = BuildParts(b)[1];
            var on = torso.Pos + Vector3.Transform((BehemothRig.ShoulderSeatL + new Vector3(0f, 12f, 0f)) * s, torso.Rot);
            return Vector3.Lerp(ComputeSeatPos(b with { ActionKind = 0 }), on, w);
        }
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
        var torsoRot = Quaternion.Normalize(pelvisRot * Quaternion.CreateFromAxisAngle(Vector3.UnitX, leanPitch) * Quaternion.CreateFromYawPitchRoll(0f, b.ReelPitch * 0.45f, b.ReelRoll * 0.35f));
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
        if (!_list.Remove(b) && !_dying.Remove(b)) return;
        if (!b.Rider.IsNone) Dismount(world, b, note, eject: true);
        var view = ToView(b);
        var parts = BuildParts(view);
        var blastCenter = b.ActionKind == Fall ? Vector3.Lerp(parts[0].Pos, parts[2].Pos, 0.4f)   // where he lies
            : b.Pos + new Vector3(0f, BehemothRig.PelvisHeight * b.Scale * 0.9f, 0f);
        float power = 140f + 160f * b.Scale;

        for (int i = 0; i < parts.Length; i++)
        {
            if (_debris.Count >= MaxDebris) _debris.RemoveAt(0);
            if (BehemothPace.Gone(b.Lost, i)) continue;   // already on the ground somewhere
            var (mesh, worldPos, worldRot, box) = parts[i];
            var (vel, spin) = BehemothMath.DebrisImpulse(worldPos, blastCenter, power, i);
            float radius = MathF.Max(4f, MathF.Min(box.Size.X, MathF.Min(box.Size.Y, box.Size.Z)) * 0.45f * b.Scale);
            _debris.Add(new Debris
            {
                Guns = b.ArmGuns,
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
        {
            // 0.19.0: his cleaver flies off too, from his hand or from his back
            if (_debris.Count >= MaxDebris) _debris.RemoveAt(0);
            bool inHand = AirFrame.SwordOut(b.ActionKind, view.ActionU);
            var (at, turn) = AirFrame.SwordPlace(parts[1].Pos, parts[1].Rot, parts[8].Pos, parts[8].Rot, b.Scale, inHand ? 1f : 0f);
            var (vel, spin) = BehemothMath.DebrisImpulse(at, blastCenter, power, parts.Length);
            _debris.Add(new Debris { Id = ++_nextDebrisId, Mesh = AirFrame.SwordMesh, Pos = at, Vel = vel, Spin = spin, Rot = turn, Scale = b.Scale, Radius = MathF.Max(4f, 36f * b.Scale) });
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
        if (FullClip(b.ActionKind)) origin = SlamPelvis(b, origin, stackalloc Quaternion[BehemothSlam.Parts]);
        else if (Resting(b.ActionKind)) origin = BuildParts(b)[0].Pos;
        var rot = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, b.Yaw) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, b.PitchTilt));
        var torsoBox = new HitBox((BehemothRig.Waist + BehemothRig.BoxTorso.Center) * s, BehemothRig.BoxTorso.Size * (0.5f * s), true);
        var headBox = new HitBox((BehemothRig.Waist + BehemothRig.Neck + BehemothRig.BoxHead.Center) * s, BehemothRig.BoxHead.Size * (0.5f * s), true);
        var legLBox = new HitBox(new Vector3(BehemothRig.HipL.X * s, -BehemothRig.PelvisHeight * 0.5f * s, 0f),
            new Vector3(65f * s, BehemothRig.PelvisHeight * 0.5f * s, 75f * s), true);
        var legRBox = new HitBox(new Vector3(BehemothRig.HipR.X * s, -BehemothRig.PelvisHeight * 0.5f * s, 0f),
            new Vector3(65f * s, BehemothRig.PelvisHeight * 0.5f * s, 75f * s), true);
        return (origin, rot, [torsoBox, headBox, legLBox, legRBox]);
    }

    internal static float ClipWeight(BehemothView b) => b.ActionKind == Slam ? BehemothSlam.Weight(b.ActionU) : b.ActionKind == Palm ? BehemothPalm.Weight(b.ActionU) : 0f;

    /// <summary>His pelvis in the slam and the palm: its height is the clip's over the ground, whatever his knees and dips were doing.</summary>
    internal static Vector3 SlamPelvis(BehemothView b, Vector3 standing, Span<Quaternion> turns)
    {
        var shift = b.ActionKind == Palm ? BehemothPalm.Sample(b.ActionU, b.PalmLow, turns).Pelvis : BehemothSlam.Sample(b.ActionU, turns).Pelvis;
        var at = new Vector3(b.Pos.X, b.SlamGround + (BehemothRig.PelvisHeight + shift.Y) * b.Scale, b.Pos.Z) + (LeftOf(b.Yaw) * shift.X + ForwardOf(b.Yaw) * shift.Z) * b.Scale;
        return Vector3.Lerp(standing, at, ClipWeight(b));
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
    /// <summary>How many stand and their health in all (the hit cue: whether the player's own shell told).</summary>
    public (int Count, float Health) Standing()
    {
        int n = 0;
        float health = 0f;
        foreach (var b in _list) if (b.Hp > 0f) (n, health) = (n + 1, health + b.Hp);
        return (n, health);
    }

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
            EndFlourish(b, "hit");
            Hurt(b, at, dmg);
            Shed(b, at, note, fx);
            fx(at, 23);   // metallic armor impact sparks (no carbine gunshot)
            Counters.Add("behemoth.hit");
            note($"{what}: behemoth {b.Id} took {dmg:0} damage (hp {b.Hp:0}/{b.MaxHp:0})");
            if (b.Hp <= 0f)
                Die(world, b, note, fx, blast);
        }
    }

    /// <summary>0.27.0 (user 2026-12-23: "Death collapse"): his health is gone. On his feet he goes down first and bursts where he lands; in the air, or in a
    /// move that carries his whole body, he bursts at once (0.28.0: high in the air he crashes first). Either way he is out of the fight from this moment.</summary>
    void Die(World world, Behemoth b, Action<string> note, Action<Vector3, byte> fx, Action<Vector3, float, float, string, byte> blast)
    {
        if (Roams(b)) _roamDead = true;
        if (b.Altitude > 60f * b.Scale + 40f && !FullClip(b.ActionKind))
        {
            if (!_list.Remove(b)) return;
            if (!b.Rider.IsNone) Dismount(world, b, note, eject: true);
            StartCrash(b);
            _dying.Add(b);
            Counters.Add("behemoth.crash");
            note($"behemoth {b.Id} is shot down");
            return;
        }
        if (!OnGround(b) || b.Altitude > 2f || b.FlightBlend > 0.05f || b.TakeoffAge >= TakeoffIgnite || FullClip(b.ActionKind)) { Detonate(world, b, note, fx, blast); return; }
        if (!_list.Remove(b)) return;
        if (!b.Rider.IsNone) Dismount(world, b, note, eject: true);
        b.ActionAge = Resting(b.ActionKind) ? FallKneeAt - 0.02f : 0f;   // from the ground he gets no further than his knee
        b.ActionKind = Fall;
        b.ActionFiredCount = 0;
        b.Speed = b.Altitude = b.FlightBlend = 0f;
        b.TakeoffAge = -1f;
        b.Flying = b.Kneeling = b.HasGoal = b.PilotDrive = b.Autonomous = false;
        b.HeadYaw = 0f;
        PlantBoth(world, b);
        _dying.Add(b);
        Counters.Add("behemoth.fall");
        note($"behemoth {b.Id} falls");
    }

    /// <summary>One tick of every fall: his knee and his chest come down with their weight, then he bursts.</summary>
    void StepDying(World world, float dt, Action<string> note, Action<Vector3, byte> fx, Action<Vector3, float, float, string, byte> blast,
        Action<Vector3, float, float, bool>? stumble)
    {
        for (int i = _dying.Count - 1; i >= 0; i--)
        {
            var b = _dying[i];
            if (b.ActionKind == Crash)
            {
                b.ReelAge = MathF.Min(60f, b.ReelAge + dt);
                StepCrash(world, b, dt, fx, stumble);
                continue;
            }
            float was = b.ActionAge;
            b.ActionAge = BehemothPace.Step(Fall, was, dt, b.Scale);
            if (b.Skid > 0f)
            {
                // on his front, still sliding
                b.ActionAge = MathF.Min(b.ActionAge, FallDuration);
                b.Pos += b.CrashVel * (b.Skid * dt);
                b.Pos.Y = GroundAt(world, b.Pos.X, b.Pos.Z, b.Pos.Y);
                PlantBoth(world, b);
                b.Skid *= MathF.Exp(-1.9f * dt);
                b.Skid = b.Skid < 60f * b.Scale + 6f ? 0f : b.Skid;
                if ((b.SkidDust -= dt) <= 0f)
                {
                    b.SkidDust = 0.2f;
                    fx(b.Pos + ForwardOf(b.Yaw) * (420f * b.Scale), BehemothPace.StepFx(b.Scale));
                }
            }
            b.SinceImpact += dt;
            b.ReelAge = MathF.Min(60f, b.ReelAge + dt);
            b.KneelBlend = MathF.Max(0f, b.KneelBlend - 2.5f * dt);
            // he comes to lie along the ground in front of him, up or down a slope
            var ahead = b.Pos + ForwardOf(b.Yaw) * (650f * b.Scale);
            float rise = (GroundAt(world, ahead.X, ahead.Z, b.Pos.Y) - b.Pos.Y) / (650f * b.Scale), over = Math.Clamp((b.ActionAge - 2.2f) / (FallLandAt - 2.2f), 0f, 1f);
            b.PitchTilt = -Math.Clamp(MathF.Atan(rise), -0.35f, 0.35f) * over * over;
            b.Slope = Math.Clamp(rise, -0.4f, 0.4f) * over * over;
            foreach (var (at, part, reach) in new[] { (FallKneeAt, 13, 220f), (FallLandAt, 1, 420f) })
            {
                if (was >= at || b.ActionAge < at) continue;
                var spot = BuildParts(ToView(b))[part].Pos;
                spot.Y = GroundAt(world, spot.X, spot.Z, b.Pos.Y);
                fx(spot, BehemothPace.StepFx(b.Scale));
                if (part == 1) fx(spot, 2);
                stumble?.Invoke(spot, reach * b.Scale + 60f, part == 1 ? 1f : 0.6f, part == 1);
            }
            if (b.ActionAge >= FallBurstAt && b.Skid <= 0f) Detonate(world, b, note, fx, blast);
        }
    }

    /// <summary>Where his feet hang in the air.</summary>
    static void AirFeet(Behemoth b)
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

    /// <summary>0.28.0: how dazed his walk is by the state he is in (0: whole, 1: he drags his right leg).</summary>
    public static float Limp(float hp, float maxHp) => maxHp > 0f && float.IsFinite(hp) ? Math.Clamp((0.38f - hp / maxHp) / 0.16f, 0f, 1f) : 0f;

    /// <summary>What lies over his stance now: a flinch before the look at his stump, that before his guard, that before his idle habits.</summary>
    static (byte Move, float U, float W) Over(Behemoth b)
    {
        if (b.ActionKind != 0 || b.FlightBlend > 0.05f || b.TakeoffAge >= 0f) return default;
        float pace = BehemothPace.Heavy(b.Scale) * 0.8f;
        float U(byte move, float age) => age / (pace * BehemothMoves.Length((BehemothMoves.Move)move));
        if (b.HitMove != 0 && U(b.HitMove, b.ReelAge) < 1f) return (b.HitMove, U(b.HitMove, b.ReelAge), 0.5f + 0.5f * Math.Clamp(b.ReelPower, 0f, 1f));
        const byte stump = (byte)BehemothMoves.Move.Stump, shield = (byte)BehemothMoves.Move.Shield;
        if (b.StumpAge >= 0f && U(stump, b.StumpAge) < 1f) return (stump, U(stump, b.StumpAge), 1f);
        if (b.ShieldW > 0f) return (shield, U(shield, b.ShieldAge) % 1f, b.ShieldW * b.ShieldW * (3f - 2f * b.ShieldW));
        return b.IdleMove != 0 && U(b.IdleMove, b.IdleAge) is < 1f and var u ? (b.IdleMove, u, 1f) : default;
    }

    /// <summary>The nearest fire to sit at (a building whose name says so).</summary>
    static Vector3? FireNear(World world, Vector3 at, float reach)
    {
        Vector3? best = null;
        float near = reach * reach;
        foreach (var site in world.Buildings.All)
        {
            if (site.Destroyed || site.Carried is not null || !(IsFire(site.Name) || IsFire(site.Record)) || !AirMath.Ok(site.Position)) continue;
            float d = Vector3.DistanceSquared(site.Position, at);
            if (d < near) (near, best) = (d, site.Position);
        }
        return best;
    }

    public static bool IsFire(string? name) => name is not null && (name.Contains("campfire", StringComparison.OrdinalIgnoreCase) || name.Contains("camp fire", StringComparison.OrdinalIgnoreCase)
        || name.Contains("firepit", StringComparison.OrdinalIgnoreCase) || name.Contains("fire pit", StringComparison.OrdinalIgnoreCase) || name.Contains("bonfire", StringComparison.OrdinalIgnoreCase));

    static bool Night(double hours) => hours % 24.0 is var h && (h >= 20.0 || h < 5.0);

    /// <summary>0.28.0: everything he does of his own: flinch, guard, a look at the arm he lost, his idle habits, the people he watches, sitting down at a fire at night.</summary>
    void StepLife(World world, Behemoth b, float dt, ref Vector3? lookAt)
    {
        b.Heat = MathF.Max(0f, b.Heat - 0.9f * dt);
        if (b.Heat > 4f) b.ShieldFor = 2.2f;
        b.ShieldFor = MathF.Max(0f, b.ShieldFor - dt);
        bool guard = b.ShieldFor > 0f && b.ActionKind == 0 && OnGround(b) && b.KneelBlend < 0.3f;
        if (guard && b.ShieldW <= 0f) { b.ShieldAge = 0f; Counters.Add("behemoth.shield"); }
        b.ShieldW = Math.Clamp(b.ShieldW + (guard ? 3.2f : -1.6f) * dt, 0f, 1f);
        b.ShieldAge += dt;
        if (b.StumpAge < 60f && (b.StumpAge < 0f || b.ActionKind == 0)) b.StumpAge += dt;

        bool rest = Resting(b.ActionKind), wanted = b.HasGoal || b.PilotDrive || b.Autonomous || b.Flying || b.Kneeling || !b.FollowTarget.IsNone || !b.PendingRider.IsNone || b.PendingDismount;
        if (rest && (wanted || b.AutoSat && b.ActionKind == Sitting && world.GameHours % 24.0 is > 7.0 and < 19.0)) b.RiseSoon = true;
        if (b.RiseSoon && b.ActionKind is Sitting or PowerOff && b.RiseSoon)
        {
            b.ActionKind = b.ActionKind == Sitting ? SitUp : WakeUp;
            b.ActionAge = 0f;
            Counters.Add(b.ActionKind == SitUp ? "behemoth.sit_up" : "behemoth.wake_up");
        }
        if (!rest) b.RiseSoon = false;
        if (b.GoSit && (wanted || !OnGround(b) || b.ReelAge < 3f)) b.GoSit = false;
        if (b.GoSit && b.ActionKind == 0 && b.KneelBlend < 0.03f && b.Speed < 2f && !b.Left.Swinging && !b.Right.Swinging
            && MathF.Abs(BehemothMath.WrapAngle(MathF.Atan2(b.SitFace.X - b.Pos.X, b.SitFace.Z - b.Pos.Z) - b.Yaw)) < 0.08f)
        {
            b.GoSit = false;
            b.ActionKind = SitDown;
            b.ActionAge = 0f;
            b.ActionFiredCount = 0;
            Counters.Add("behemoth.sit_down");
        }

        // how the ground runs where he will lie or sit
        if (rest)
        {
            var back = b.Pos - ForwardOf(b.Yaw) * (180f * b.Scale);
            b.Slope = Math.Clamp((b.Pos.Y - GroundAt(world, back.X, back.Z, b.Pos.Y)) / (180f * b.Scale), -0.4f, 0.4f);
        }
        else b.Slope = 0f;

        bool calm = b.ActionKind == 0 && OnGround(b) && b.KneelBlend < 0.05f && !b.Kneeling && b.Speed < 3f && !b.HasGoal && !b.PilotDrive && b.ReelAge > 6f && b.ShieldW <= 0f
            && !b.GoSit && b.PendingRider.IsNone && !b.PendingDismount && !(b.Autonomous && b.HasAiLookAt);
        // he watches whoever walks by
        if (!calm && b.ActionKind != Sitting) b.Watching = false;
        else if ((world.Tick + b.Id * 7) % 15 == 0)
        {
            b.Watching = false;
            float near = 600f * b.Scale + 160f;
            near *= near;
            var table = world.Characters;
            for (int s = 0; s < table.HighWater; s++)
            {
                if (!table.Next[s].Alive) continue;
                var at = table.Next[s].Position;
                float d = Vector3.DistanceSquared(at, b.Pos);
                if (!(d < near) || !b.Rider.IsNone && b.Rider.Slot == s) continue;
                if (MathF.Abs(BehemothMath.WrapAngle(MathF.Atan2(at.X - b.Pos.X, at.Z - b.Pos.Z) - b.Yaw)) > 1.5f) continue;
                (near, b.WatchAt, b.Watching) = (d, at, true);
            }
        }
        float down = 0f;
        if (b.Watching && lookAt is null)
        {
            lookAt = b.WatchAt;
            float flat = HorizontalDist(b.WatchAt, b.Pos);
            down = Math.Clamp(MathF.Atan2(700f * b.Scale + b.Pos.Y - b.WatchAt.Y, MathF.Max(flat, 1f)), -0.2f, 0.6f) * (b.ActionKind == Sitting ? 0.3f : 1f);
        }
        b.HeadPitch += (down - b.HeadPitch) * MathF.Min(1f, 2.5f * dt);

        if (!calm)
        {
            b.CalmAge = 0f;
            b.IdleMove = 0;
            b.IdleWait = 3.5f;
            return;
        }
        b.CalmAge += dt;
        if (b.IdleMove != 0)
        {
            b.IdleAge += dt;
            if (b.IdleAge >= BehemothPace.Heavy(b.Scale) * 0.8f * BehemothMoves.Length((BehemothMoves.Move)b.IdleMove)) b.IdleMove = 0;
        }
        else if ((b.IdleWait -= dt) <= 0f)
        {
            uint n = (uint)(b.Id * 2654435761u) ^ (uint)(++b.IdleCount * 0x9E3779B9u);
            n ^= n >> 15; n *= 0x85EBCA6Bu; n ^= n >> 13;
            // never the same twice running; with someone on his shoulder he keeps his back straight
            b.IdleMove = (byte)(!b.Rider.IsNone ? BehemothMoves.Move.IdleLook : BehemothMoves.Move.IdleLook + (int)((b.IdleCount * 3 + (n & 1) * 2) % 4));
            b.IdleAge = 0f;
            b.IdleWait = 2.5f + n % 50 * 0.1f;
            Counters.Add("behemoth.idle");
        }
        if (b.CalmAge > 45f && b.IdleMove == 0 && b.Rider.IsNone && b.Team == 0 && b.FollowTarget.IsNone && world.Tick % 30 == 0 && Night(world.GameHours)
            && FireNear(world, b.Pos, 900f * b.Scale + 250f) is { } fire && HorizontalDist(fire, b.Pos) > 400f * b.Scale + 15f)
        {
            b.GoSit = b.AutoSat = true;
            b.SitFace = fire;
        }
    }

    /// <summary>0.28.0: hit in the air: his jets fail and he comes down.</summary>
    void StartCrash(Behemoth b)
    {
        b.ActionKind = Crash;
        b.ActionAge = 0f;
        b.TakeoffAge = -1f;
        b.CrashVel = ForwardOf(b.Yaw) * MathF.Min(MathF.Abs(b.Speed), 700f) + b.ReelDir * (b.ReelAge < 0.5f ? 260f * b.Scale : 0f);
        b.DropSpeed = b.Skid = b.SkidDust = 0f;
        b.Flying = b.Boost = b.Kneeling = b.HasGoal = b.PilotDrive = b.Autonomous = false;
        b.HeadYaw = b.AscentPose = b.DescentPose = 0f;
    }

    /// <summary>One tick of the way down; true when he has hit the ground.</summary>
    bool StepCrash(World world, Behemoth b, float dt, Action<Vector3, byte> fx, Action<Vector3, float, float, bool>? stumble)
    {
        float slow = BehemothPace.Heavy(b.Scale) / BehemothPace.Base, end = BehemothMoves.Length(BehemothMoves.Move.Crash);
        b.ActionAge += dt / slow;
        if (b.ActionAge >= end) b.ActionAge = 1.8f;                       // he rolls on until there is ground
        b.PitchTilt *= MathF.Max(0f, 1f - 4f * dt);
        b.FlightPhase += dt;
        b.Yaw = BehemothMath.WrapAngle(b.Yaw + ((b.Id & 1) == 0 ? 1.7f : -1.7f) / slow * Math.Clamp(b.ActionAge / 0.8f, 0f, 1f) * dt);
        float height = b.Pos.Y + b.Altitude;
        b.Pos.X += b.CrashVel.X * dt;
        b.Pos.Z += b.CrashVel.Z * dt;
        b.Pos.Y = GroundAt(world, b.Pos.X, b.Pos.Z, b.Pos.Y);
        b.DropSpeed = MathF.Min(b.DropSpeed + 2f * BehemothPace.Gravity * dt, 1400f);
        b.Altitude = MathF.Max(0f, height - b.DropSpeed * dt - b.Pos.Y);
        b.FlightBlend = Math.Clamp(b.Altitude / 35f, 0f, 1f);
        if ((b.SkidDust -= dt) <= 0f)
        {
            b.SkidDust = 0.16f;
            fx(b.Pos + new Vector3(0f, b.Altitude + 500f * b.Scale, 0f), 23);
        }
        AirFeet(b);
        if (b.Altitude > 0f) return false;
        b.ActionKind = Fall;
        b.ActionAge = FallLandAt;
        b.Skid = MathF.Min(b.CrashVel.Length() * 0.7f + 220f * b.Scale, 420f);
        b.CrashVel = b.CrashVel.LengthSquared() > 1f ? Vector3.Normalize(b.CrashVel) : ForwardOf(b.Yaw);
        b.SkidDust = 0f;
        b.SinceImpact = 0f;
        PlantBoth(world, b);
        var spot = b.Pos + ForwardOf(b.Yaw) * (480f * b.Scale);
        spot.Y = GroundAt(world, spot.X, spot.Z, b.Pos.Y);
        fx(spot, BehemothPace.StepFx(b.Scale));
        fx(spot, 2);
        stumble?.Invoke(spot, 520f * b.Scale + 90f, 1f, true);
        Counters.Add("behemoth.crash_landed");
        return true;
    }

    static void PlantBoth(World world, Behemoth b)
    {
        foreach (var f in new[] { b.Left, b.Right })
        {
            f.Planted = StandingAnkle(world, b.Pos, b.Yaw, b.Scale, ReferenceEquals(f, b.Left));
            f.PlantedYaw = b.Yaw;
            f.Swinging = false;
        }
    }

    /// <summary>0.22.0: a big hit throws his body away from where it came, shoves him back a step, and the hardest put him on a knee.</summary>
    /// <summary>0.23.0 (user 2026-12-23: "Stobe should modularly start to lose parts... left particularly since he right hand holds the sword"):
    /// as his health falls past three marks his left hand, forearm and upper arm break off, each a tumbling piece thrown away from the blow.</summary>
    void Shed(Behemoth b, Vector3 from, Action<string> note, Action<Vector3, byte> fx)
    {
        byte want = BehemothPace.ArmLost(b.Hp, b.MaxHp);
        if (b.Hp <= 0f || want <= b.Lost) return;
        var parts = BuildParts(ToView(b));
        while (b.Lost < want)
        {
            b.Lost++;
            int i = 6 - b.Lost;   // 5 hand, 4 forearm, 3 upper arm
            var (mesh, at, rot, box) = parts[i];
            if (_debris.Count >= MaxDebris) _debris.RemoveAt(0);
            var (vel, spin) = BehemothMath.DebrisImpulse(at, from, 50f + 70f * b.Scale, i);
            _debris.Add(new Debris { Guns = b.ArmGuns, Id = ++_nextDebrisId, Mesh = mesh, Pos = at, Vel = vel, Spin = spin, Rot = rot, Scale = b.Scale,
                Radius = MathF.Max(4f, MathF.Min(box.Size.X, MathF.Min(box.Size.Y, box.Size.Z)) * 0.45f * b.Scale) });
            fx(at, 23);
            fx(at, 13);
            Counters.Add("behemoth.shed");
            b.StumpAge = -1.2f;   // 0.28.0: once the blow is over he looks at it
            note($"behemoth {b.Id} loses his left {(b.Lost == 1 ? "hand" : b.Lost == 2 ? "forearm" : "arm")} (hp {b.Hp:0}/{b.MaxHp:0})");
        }
    }

    void Hurt(Behemoth b, Vector3 from, float damage)
    {
        float power = BehemothPace.Reel(damage, b.MaxHp);
        b.Heat = MathF.Min(9f, b.Heat + 1f + MathF.Min(2f, damage / MathF.Max(1f, b.MaxHp) * 20f));
        b.RiseSoon |= Resting(b.ActionKind);
        if (power <= 0f || power < b.ReelPower * BehemothPace.Reeling(b.ReelAge, b.Scale)) return;
        var away = new Vector3(b.Pos.X - from.X, 0f, b.Pos.Z - from.Z);
        b.ReelDir = away.LengthSquared() > 1f && AirMath.Ok(away) ? Vector3.Normalize(away) : -ForwardOf(b.Yaw);
        b.ReelPower = power;
        b.ReelAge = 0f;
        float ahead = Vector3.Dot(b.ReelDir, ForwardOf(b.Yaw)), aside = Vector3.Dot(b.ReelDir, LeftOf(b.Yaw));
        b.HitMove = (byte)(MathF.Abs(ahead) >= MathF.Abs(aside) ? ahead < 0f ? BehemothMoves.Move.HitBack : BehemothMoves.Move.HitFront
            : aside > 0f ? BehemothMoves.Move.HitLeft : BehemothMoves.Move.HitRight);
        if (_immuneBehemothId != 0 && b.GrudgeWait <= 0f && !b.Autonomous && _list.Find(x => x.Id == _immuneBehemothId) is { Answering: false }) b.Grudge = _immuneBehemothId;
        Counters.Add(power >= 0.9f ? "behemoth.reel_knee" : "behemoth.reel");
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
        EndFlourish(bh, "hit");
        Hurt(bh, a, damage);
        Shed(bh, a, note, fx);
        fx(hit.At, 23);
        Counters.Add("behemoth.hit_direct");
        note($"{what}: direct hit on behemoth {bh.Id} for {damage:0} damage (hp {bh.Hp:0}/{bh.MaxHp:0})");
        if (bh.Hp <= 0f)
            Die(world, bh, note, fx, blast);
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
            b.ReelAge = MathF.Min(60f, b.ReelAge + dt);
            bool downed = b.ReelPower >= 0.9f && b.ReelAge < BehemothPace.KneeTime(b.Scale) && b.ActionKind == 0;
            float targetKneel = (b.Kneeling || downed) && b.Altitude < 2f ? 1f : 0f;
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
            if (b.Autonomous && !Resting(b.ActionKind) && !b.PilotDrive && b.PendingRider.IsNone && !b.PendingDismount)
                StepAutonomy(world, b, dt, fx, isEnemy);
            if (b.HasAiLookAt && lookAt is null)
                lookAt = b.AiLookAt;
            StepLife(world, b, dt, ref lookAt);

            // Stomp / Sweep / Palm-Fire / Long-Range Ballistic Strike action progression
            if (b.ActionKind != 0)
            {
                b.ActionAge = BehemothPace.Step(b.ActionKind, b.ActionAge, dt, b.Scale);   // 0.22.0: the bigger he is, the slower
                if (b.ActionKind is SitDown or PowerDown && b.ActionFiredCount == 0 && b.ActionAge >= (b.ActionKind == SitDown ? SatAt : DroppedAt))
                {
                    b.ActionFiredCount = 1;
                    var seat = b.Pos - ForwardOf(b.Yaw) * (180f * b.Scale);
                    seat.Y = GroundAt(world, seat.X, seat.Z, b.Pos.Y);
                    fx(seat, BehemothPace.StepFx(b.Scale));
                }
                float dur = Resting(b.ActionKind) ? BehemothMoves.Length(RestMove(b.ActionKind)) : b.ActionKind == 1 ? StompDuration : b.ActionKind == 2 ? SweepDuration : b.ActionKind == 3 ? PalmFireDuration
                          : b.ActionKind == 4 ? StrikeDuration : b.ActionKind == 5 ? LaserDuration
                          : b.ActionKind == 6 ? ArmFieldDuration : b.ActionKind == 7 ? ArmFlakDuration
                          : b.ActionKind == 8 ? RoarDuration : b.ActionKind == Flourish ? BehemothFlourish.Duration : b.ActionKind == Slam ? BehemothSlam.Duration : b.ActionKind == Palm ? BehemothPalm.Duration : LandDuration;
                if (b.ActionKind == Palm) StepPalm(world, b, dt, ratio, fx, blast, crush, stumble);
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
                    fx(footAt, BehemothPace.StepFx(b.Scale));
                    Counters.Add("behemoth.stomp");
                }
                else if (b.ActionKind == Slam && b.ActionFiredCount == 0 && b.ActionAge >= BehemothSlam.LandU * BehemothSlam.Duration)
                {
                    b.ActionFiredCount = 1;
                    var hitAt = SlamHit(ToView(b));
                    _immuneBehemothId = b.Id;
                    _exemptRider = b.Rider;
                    try
                    {
                        blast(hitAt, SlamRadius(b.Scale), SlamDamage * MathF.Max(1f, ratio) * (b.Lost >= 1 ? 0.75f : 1f), $"behemoth {b.Id} ground slam", SlamFx);   // one hand on the hilt: a quarter weaker
                        crush?.Invoke(hitAt, 240f * b.Scale + 60f, 900f * MathF.Max(1f, ratio), $"behemoth {b.Id} ground slam");
                    }
                    finally { _immuneBehemothId = 0; _exemptRider = CharacterId.None; }
                    b.SinceImpact = 0f;
                    fx(new Vector3(b.Pos.X, b.SlamHitY, b.Pos.Z), BehemothPace.StepFx(b.Scale));   // both feet
                    fx(hitAt, BehemothPace.StepFx(b.Scale));                                       // and the blade
                    Counters.Add("behemoth.slam_hit");
                }
                else if (b.ActionKind == Slam && b.ActionFiredCount == 1 && b.ActionAge >= BehemothSlam.StepU * BehemothSlam.Duration)
                {
                    b.ActionFiredCount = 2;      // he steps back into his stance: his weight comes down again
                    b.SinceImpact = 0f;
                    var foot = b.Right.Planted;
                    fx(foot with { Y = foot.Y - BehemothRig.AnkleHeight * b.Scale }, BehemothPace.StepFx(b.Scale));
                    Counters.Add("behemoth.slam_step");
                }
                else if (b.ActionKind == 2 && b.ActionFiredCount == 0 && b.ActionAge >= 0.72f)
                {
                    b.ActionFiredCount = 1;
                    var sweepAt = b.Pos + ForwardOf(b.Yaw) * (135f * b.Scale + 25f) + new Vector3(0f, 35f * b.Scale, 0f);
                    if (b.Answering) sweepAt = b.Pos + (ForwardOf(b.Yaw) * 400f + new Vector3(0f, 620f, 0f)) * b.Scale;   // at another Stobe's chest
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
                else if (b.ActionKind == 3 && b.WpShot && b.ActionFiredCount == 0 && b.ActionAge >= 0.45f)
                {
                    b.ActionFiredCount = PalmSalvoCount;   // one shell, no rockets after it
                    b.WpShot = false;
                    var palm = BuildParts(ToView(b))[8].Pos;
                    if (b.HasFireAim) WpShots.Add((palm, b.FireAim));
                }
                else if (b.ActionKind == 3 && !b.WpShot && b.ActionFiredCount < PalmSalvoCount && b.ActionAge >= 0.35f + b.ActionFiredCount * 0.22f)
                {
                    // Iron Man Palm Rocket! When airborne, rains downward from the sky onto targets below!
                    var parts = BuildParts(ToView(b));
                    var palmPos = parts[8].Pos;   // index 8 = HandR
                    RoamLay(b, palmPos, GunSpec.Rocket.Shell.Speed);
                    var aimDir = b.HasFireAim ? Vector3.Normalize(b.FireAim - palmPos)
                               : b.Altitude > 25f ? Vector3.Normalize(ForwardOf(b.Yaw) * 0.65f + new Vector3(0f, -0.76f, 0f))
                               : Vector3.Normalize(ForwardOf(b.Yaw) + new Vector3(0f, 0.08f, 0f));
                    // Slight salvo spread across the 3 rockets
                    float spreadYaw = (b.ActionFiredCount - 1) * 0.06f;
                    var launchDir = Vector3.Transform(aimDir, Quaternion.CreateFromAxisAngle(Vector3.UnitY, spreadYaw));
                    int shooter = !b.Rider.IsNone && world.Characters.TryResolveNext(b.Rider, out int rs) ? rs : -1;
                    RocketScale = b.Scale;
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
                else if (b.ActionKind == 6 && b.ActionFiredCount == 0 && b.ActionAge >= ArmFieldAt && fireField is not null)
                {
                    // Left-arm kitbashed Field Gun: live high-velocity artillery shell straight from the cannon on his forearm
                    var parts = BuildParts(ToView(b));
                    var (muzzle, along) = StobeCannon.Muzzle(parts[4].Pos, parts[4].Rot, parts[5].Pos, true, b.Scale);
                    if (b.HasFireAim && Vector3.Dot(b.FireAim - muzzle, along) < 60f * b.Scale) muzzle = parts[5].Pos;   // too near for the long barrel: from the wrist
                    float spd = GunSpec.Field.Shell.Speed;
                    RoamLay(b, muzzle, spd);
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
                else if (b.ActionKind == 7 && b.ActionFiredCount < ArmFlakBurstCount && b.ActionAge >= ArmFlakAt + b.ActionFiredCount * ArmFlakGap && fireFlak is not null)
                {
                    // Right-arm kitbashed Flak Gun: rapid 5-round AA burst from the cannon on his other forearm
                    var parts = BuildParts(ToView(b));
                    var (muzzle, along) = StobeCannon.Muzzle(parts[7].Pos, parts[7].Rot, parts[8].Pos, false, b.Scale);
                    if (b.HasFireAim && Vector3.Dot(b.FireAim - muzzle, along) < 60f * b.Scale) muzzle = parts[8].Pos;   // too near for the long barrel: from the wrist
                    float spd = ShellSpec.Flak.Speed;
                    RoamLay(b, muzzle, spd);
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
                    b.ActionKind = b.ActionKind switch { SitDown or Sitting => Sitting, PowerDown or PowerOff => PowerOff, _ => (byte)0 };
                    b.ActionAge = 0f;
                    b.ActionFiredCount = 0;
                }
            }

            // Fast jet flight cruise (5.2x walk speed) and Supersonic Afterburner Turbo (11x walk speed)!
            float flightMult = b.Boost ? 10.0f : 4.2f;
            float maxSpeed = BehemothMath.BaseWalkSpeed * (1f - 0.28f * Limp(b.Hp, b.MaxHp) * (1f - b.FlightBlend)) * MathF.Sqrt(ratio) * (1f + (flightMult * 1.5f + 0.5f) * b.FlightBlend);
            float targetYaw = b.Yaw, targetSpeed = 0f;
            bool reeling = b.ReelPower * BehemothPace.Reeling(b.ReelAge, b.Scale) > 0.25f;
            if (b.ActionKind == 0 && OnGround(b))
                b.Pos += b.ReelDir * (150f * b.Scale * b.ReelPower * BehemothPace.Shove(b.ReelAge, b.Scale) * dt);

            // hit hard with no orders of his own, he turns to whoever did it, and gives another Stobe one blow back
            bool idle = b.ActionKind == 0 && OnGround(b) && !b.Autonomous && !b.HasGoal && !b.PilotDrive && b.Rider.IsNone && !b.Kneeling && b.FollowTarget.IsNone;
            b.GrudgeWait = MathF.Max(0f, b.GrudgeWait - dt);
            if (b.ActionKind == 0) b.Answering = false;
            if (reeling) { }                 // he only keeps his feet
            else if (b.GoSit) targetYaw = MathF.Atan2(b.SitFace.X - b.Pos.X, b.SitFace.Z - b.Pos.Z);
            else if (idle && b.ReelPower > 0f && b.ReelAge < 25f)
            {
                var foe = b.Grudge != 0 ? _list.Find(x => x.Id == b.Grudge) : null;
                targetYaw = foe is null ? MathF.Atan2(-b.ReelDir.X, -b.ReelDir.Z) : MathF.Atan2(foe.Pos.X - b.Pos.X, foe.Pos.Z - b.Pos.Z);
                if (foe is not null && b.KneelBlend < 0.05f && MathF.Abs(BehemothMath.WrapAngle(targetYaw - b.Yaw)) < 0.2f && foe.ActionKind == 0)
                {
                    b.Grudge = 0;
                    b.GrudgeWait = 20f;
                    if (HorizontalDist(foe.Pos, b.Pos) < 420f * (b.Scale + foe.Scale))
                    {
                        b.ActionKind = 2;
                        b.ActionAge = 0f;
                        b.ActionFiredCount = 0;
                        b.Answering = true;
                        b.AnswerAt = foe.Id;
                        Counters.Add("behemoth.answer");
                        note($"behemoth {b.Id} strikes back at behemoth {foe.Id}");
                    }
                }
            }
            else if (idle) b.Grudge = 0;
            if (b.Answering && b.ActionKind == 2 && b.ActionAge < 0.72f && b.AnswerAt != 0 && _list.Find(x => x.Id == b.AnswerAt) is { } close)
            {
                // he steps in as he swings
                float left = (0.72f - b.ActionAge) * BehemothPace.Heavy(b.Scale), gap = HorizontalDist(close.Pos, b.Pos) - 285f * (b.Scale + close.Scale);
                if (gap > 0f) b.Pos += ForwardOf(b.Yaw) * MathF.Min(gap, gap / MathF.Max(left, dt) * dt);
            }
            if (reeling || idle) { }
            else if (b.PilotDrive && b.KneelBlend < 0.1f && b.ActionKind == 0)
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
            float swingDuration = BehemothPace.Swing(b.Scale);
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
                AirFeet(b);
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

                if (!b.Left.Swinging && !b.Right.Swinging && (b.ActionKind == 0 || b.Answering || b.ActionKind == Palm && b.ActionAge < PalmFeetU * BehemothPalm.Duration - 0.3f))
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
                if (b.ActionKind == Slam) SlamFeet(world, b);
                else if (b.ActionKind == Palm) PalmFeet(world, b);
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

        StepDying(world, dt, note, fx, blast, stumble);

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
            _sparedFaction = b.Autonomous && b.Faction >= 0 ? b.Faction : null;
            try
            {
                blast(footAt, 48f * b.Scale + 24f, 40f * MathF.Max(1f, ratio), $"behemoth {b.Id} footstep", 2);
                stumble?.Invoke(footAt, 180f * b.Scale + 85f, 0.55f, false);
            }
            finally { _immuneBehemothId = 0; _exemptRider = CharacterId.None; _sparedFaction = null; }
            fx(footAt, BehemothPace.StepFx(b.Scale));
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
        if (b.AiSlamCooldown > 0f) b.AiSlamCooldown = MathF.Max(0f, b.AiSlamCooldown - dt);
        if (b.AiPalmCooldown > 0f) b.AiPalmCooldown = MathF.Max(0f, b.AiPalmCooldown - dt);
        if (b.AiRoarCooldown > 0f) b.AiRoarCooldown = MathF.Max(0f, b.AiRoarCooldown - dt);
        if (b.AiStrafeTimer > 0f) b.AiStrafeTimer -= dt;
        if (b.AiStrafeTimer <= 0f)
        {
            b.AiStrafeTimer = 3.5f + NextAi01(ref b.AiRng) * 3.5f;
            b.AiStrafeSign = NextAi01(ref b.AiRng) < 0.5f ? -1f : 1f;
        }

        if (RoamOrders(b)) return;   // 2026-12-28: he leaves, or waits outside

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
            if (RoamMarches(b)) return;
            // Coordinated 2-Stobe City Assault: march on target town, split buildings between Alpha & Bravo, screen defenders!
            var tdata = world.SystemOf<global::Meitou.Simulation.Aggro.AggroSystem>()?.Towns;
            var site = tdata is not null ? FindAssaultSite(tdata, b.AssaultTown, b.Pos) : null;
            if (site is null && RoamMarches(b, noTown: true)) return;
            if (site is null && Roams(b) && RoamTarget(world, out bool up) is { } spot) (targetPos, aimPos, hasTarget, targetIsAir) = (spot, spot, true, up);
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

                if (Roams(b) && RoamTarget(world, out bool flies) is { } seen)
                {
                    (targetPos, aimPos, hasTarget, targetIsAir) = (seen, seen, true, flies);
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
                        if (Roams(b)) { _roamBroke = true; b.HasGoal = false; return; }   // he turns away himself (StepRoam)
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

        EndFlourish(b, "threat");   // he has something to fight: no showing off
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
        float palmReach = b.AiPalmCooldown <= 0f && OnGround(b) && !targetIsAir && !targetIsBuilding ? 0.95f * PalmRunMax * b.Scale : 0f;
        if (b.AiAttackCooldown <= 0f && yawErr < 0.85f && !BehemothMath.AttackReaches(dist, palmReach)) Counters.Add("behemoth.ai_too_far");
        else if (b.AiAttackCooldown <= 0f && yawErr < 0.85f && RoamReady(b))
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
                // 0.20.0: the ground slam, for a crowd at his feet or now and then for a rival
                if (b.AiSlamCooldown <= 0f && OnGround(b) && (targetIsBehemoth ? NextAi01(ref b.AiRng) < 0.35f : SlamPays(world, b, isEnemy)))
                {
                    b.AiSlamCooldown = 16f + NextAi01(ref b.AiRng) * 8f;
                    b.AiAttackCooldown = BehemothPace.Length(Slam, BehemothSlam.Duration, b.Scale) + 0.6f;
                    StartSlam(world, b);
                    Counters.Add("behemoth.ai_slam");
                    return;
                }
                // Close-quarters kaiju brawl: alternate colossal Sweep and Stomp!
                bool doSweep = NextAi01(ref b.AiRng) < 0.55f;
                b.ActionKind = doSweep ? (byte)2 : (byte)1;
                b.AiAttackCooldown = (doSweep ? SweepDuration : StompDuration) * BehemothPace.Heavy(b.Scale) + 0.55f + NextAi01(ref b.AiRng) * 0.65f;
                Counters.Add(doSweep ? "behemoth.ai_sweep" : "behemoth.ai_stomp");
                return;
            }

            // 0.21.0: the lightning palm, now and then at what stands a dash away
            if (b.AiPalmCooldown <= 0f && OnGround(b) && !targetIsAir && !targetIsBuilding && dist > 900f * b.Scale && dist < 0.95f * PalmRunMax * b.Scale && NextAi01(ref b.AiRng) < 0.4f)
            {
                b.AiPalmCooldown = 22f + NextAi01(ref b.AiRng) * 12f;
                b.AiAttackCooldown = BehemothPace.Length(Palm, BehemothPalm.Duration, b.Scale) + 0.6f;
                StartPalm(world, b, targetPos);
                Counters.Add("behemoth.ai_palm");
                return;
            }

            if (dist <= BehemothMath.ShotReach)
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
                if (b.ArmGuns && b.Lost < 2 && roll < 0.36f)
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
                b.WpShot = false;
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

    static Vector3 FootNow(Behemoth b, FootState f)
    {
        return !f.Swinging ? f.Planted : BehemothMath.StepArc(f.SwingFrom, f.SwingTo, f.SwingU,
            (BehemothRig.ThighLen + BehemothRig.ShinLen) * b.Scale * 0.20f * (ReferenceEquals(f, b.Right) ? 1f - 0.7f * Limp(b.Hp, b.MaxHp) : 1f));
    }

    static BehemothView ToView(Behemoth b)
    {
        float dipDepth = 22f * b.Scale;
        float dip = BehemothMath.PelvisDip(b.SinceImpact, dipDepth, BehemothPace.Settle(b.Scale));
        float armSwing = MathF.Sin(b.GaitPhase) * Math.Clamp(b.Speed / 40f, 0f, 1f) * 0.35f;
        float actionU = b.ActionKind == 1 ? Math.Clamp(b.ActionAge / StompDuration, 0f, 1f)
                      : b.ActionKind == 2 ? Math.Clamp(b.ActionAge / SweepDuration, 0f, 1f)
                      : b.ActionKind == 3 ? Math.Clamp(b.ActionAge / PalmFireDuration, 0f, 1f)
                      : b.ActionKind == 4 ? Math.Clamp(b.ActionAge / StrikeDuration, 0f, 1f)
                      : b.ActionKind == 5 ? Math.Clamp(b.ActionAge / LaserDuration, 0f, 1f)
                      : b.ActionKind == 6 ? Math.Clamp(b.ActionAge / ArmFieldDuration, 0f, 1f)
                      : b.ActionKind == 7 ? Math.Clamp(b.ActionAge / ArmFlakDuration, 0f, 1f)
                      : b.ActionKind == 8 ? Math.Clamp(b.ActionAge / RoarDuration, 0f, 1f)
                      : b.ActionKind == 9 ? Math.Clamp(b.ActionAge / LandDuration, 0f, 1f)
                      : b.ActionKind == Flourish ? Math.Clamp(b.ActionAge / BehemothFlourish.Duration, 0f, 1f)
                      : b.ActionKind == Slam ? Math.Clamp(b.ActionAge / BehemothSlam.Duration, 0f, 1f)
                      : b.ActionKind == PowerOff ? 1f
                      : b.ActionKind == Crash || Resting(b.ActionKind) ? Math.Clamp(b.ActionAge / BehemothMoves.Length(RestMove(b.ActionKind)), 0f, 1f)
                      : b.ActionKind == Fall ? Math.Clamp(b.ActionAge / FallDuration, 0f, 1f)
                      : b.ActionKind == Palm ? Math.Clamp(b.ActionAge / BehemothPalm.Duration, 0f, 1f) : 0f;
        bool laserOn = b.ActionKind == 5 && b.ActionAge >= LaserCharge && b.ActionAge <= LaserStop;
        float laserChargeU = b.ActionKind == 5 && b.ActionAge < LaserCharge ? Math.Clamp(b.ActionAge / LaserCharge, 0f, 1f) : 0f;
        float laserPow = !laserOn ? 0f
            : Math.Clamp((b.ActionAge - LaserCharge) / 0.14f, 0f, 1f) * Math.Clamp((LaserStop - b.ActionAge) / 0.24f, 0f, 1f);
        float takeoffU = b.TakeoffAge >= 0f ? Math.Clamp(b.TakeoffAge / TakeoffDuration, 0f, 1f) : 0f;
        float takeoffBlend = b.TakeoffAge < 0f ? 0f
            : Math.Clamp(takeoffU / 0.10f, 0f, 1f) * Math.Clamp((1f - takeoffU) / 0.22f, 0f, 1f);
        bool thrusters = b.ActionKind == Crash ? b.ActionAge < 0.7f && (int)(b.ActionAge * 14f) % 2 == 0 : b.Flying && (b.TakeoffAge < 0f || b.TakeoffAge >= TakeoffIgnite * 0.45f) || b.Altitude > 3f
            || b.ActionKind == Slam && actionU >= BehemothSlam.LeapU && actionU < BehemothSlam.LandU - 0.05f   // his jets carry the leap
            || b.ActionKind == Palm && actionU >= BehemothPalm.DashU && actionU < BehemothPalm.StrikeU;   // and the dash
        float slamGround = b.ActionKind == Slam ? b.SlamHome + (b.SlamHitY - b.SlamHome) * BehemothSlam.Landed(actionU) : b.Pos.Y;
        var (aimPitch, aimYaw) = AimNow(b);
        var (extra, extraU, extraW) = Over(b);
        return new BehemothView(b.Id, b.Pos, b.Yaw, b.Scale, b.CylinderHead, b.Speed, b.GaitPhase, dip, armSwing,
            b.HeadYaw, b.KneelBlend, b.ActionKind, actionU,
            FootNow(b, b.Left), FootNow(b, b.Right), b.Hp, b.MaxHp, !b.Rider.IsNone,
            b.Altitude, b.FlightBlend, b.PitchTilt, thrusters, b.FlightPhase, b.AscentPose, b.DescentPose,
            laserOn, b.LaserNow, laserPow, laserChargeU, b.Boost, takeoffU, takeoffBlend, b.ArmGuns, b.Rider,
            b.Team, b.Autonomous, b.Faction, slamGround, b.SlamHitY, b.PalmLow,
            Vector3.Dot(b.ReelDir, ForwardOf(b.Yaw)) * b.ReelPower * BehemothPace.Reeling(b.ReelAge, b.Scale),
            -Vector3.Dot(b.ReelDir, LeftOf(b.Yaw)) * b.ReelPower * BehemothPace.Reeling(b.ReelAge, b.Scale),
            aimPitch, aimYaw, b.Answering, BehemothMath.WrapAngle(b.Left.PlantedYaw - b.Yaw), BehemothMath.WrapAngle(b.Right.PlantedYaw - b.Yaw), b.Lost,
            extra, extraU, extraW, b.HeadPitch, b.Slope);
    }

    /// <summary>0.25.0: how far down (+) and left (+) of straight ahead the thing he shoots at is, from his shoulders. Without a target: level, or the slope the shots take from the air.</summary>
    static (float Pitch, float Yaw) AimNow(Behemoth b)
    {
        if (b.ActionKind is not (3 or 5 or 6 or 7)) return default;
        if (!b.HasFireAim) return (b.Altitude > 25f ? 0.84f : -0.06f, 0f);
        var d = b.FireAim - (b.Pos + new Vector3(0f, b.Altitude + 850f * b.Scale, 0f));
        float flat = MathF.Sqrt(d.X * d.X + d.Z * d.Z);
        float yaw = flat > 60f * b.Scale ? Math.Clamp(BehemothMath.WrapAngle(MathF.Atan2(d.X, d.Z) - b.Yaw), -0.7f, 0.7f) : 0f;
        return (Math.Clamp(MathF.Atan2(-d.Y, MathF.Max(flat, 1f)), -1.1f, 1.15f), yaw);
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

    /// <summary>Everything to draw: the living, then the falling (Hp 0).</summary>
    public BehemothView[] Views() => _list.Count + _dying.Count == 0 ? [] : [.. _list.Select(ToView), .. _dying.Select(ToView)];

    public BehemothDebrisView[] DebrisViews() => _debris.Count == 0 ? [] :
        [.. _debris.Select(d => new BehemothDebrisView(d.Id, d.Mesh, d.Pos, d.Rot, d.Scale, d.Guns))];

    public void Hash(ref StateHasher h)
    {
        HashRoam(ref h);
        h.Add(_list.Count);
        foreach (var b in _list) { h.Add(b.Id); h.Add(b.Pos); h.Add(b.Yaw); h.Add(b.Speed); h.Add(b.Hp); h.Add(b.Lost); h.Add(b.KneelBlend); h.Add(b.Altitude); h.Add(b.Flying); h.Add(b.ActionKind); h.Add(b.Team); h.Add(b.Autonomous); h.Add(b.Faction); }
        h.Add(_dying.Count);
        foreach (var b in _dying) { h.Add(b.Id); h.Add(b.Pos); h.Add(b.ActionAge); }
        h.Add(_debris.Count);
        foreach (var d in _debris) { h.Add(d.Id); h.Add(d.Pos); }
    }

    public void Write(BinaryWriter w)
    {
        w.Write(3);   // 2 (0.23.0): + how much of the left arm is gone; 3 (0.28.0): + whether he sits (1, 3 of his own) or is switched off (2)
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
            w.Write(b.Lost);
            w.Write((byte)(b.ActionKind is SitDown or Sitting ? b.AutoSat ? 3 : 1 : b.ActionKind is PowerDown or PowerOff ? 2 : 0));
        }
    }

    /// <summary>Reads what Write wrote; EOF (an older save) is no Behemoths; bad entries are dropped, never thrown.</summary>
    public string? Read(BinaryReader r)
    {
        _list.Clear();
        _dying.Clear();
        _debris.Clear();
        _lastBarkTick.Clear();
        _nextId = 0;
        try
        {
            if (r.BaseStream.CanSeek && r.BaseStream.Position >= r.BaseStream.Length) return null;
            int ver = r.ReadInt32();
            if (ver is not (1 or 2 or 3)) return $"unknown version {ver}";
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
                byte lost = ver >= 2 ? Math.Min(r.ReadByte(), (byte)3) : (byte)0;
                byte rest = ver >= 3 ? r.ReadByte() : (byte)0;
                if (id <= 0 || !AirMath.Ok(pos)) continue;
                float sc = BehemothMath.ClampScale(scale);
                float safeMax = float.IsFinite(maxHp) && maxHp > 1f ? maxHp : BaseHp * (sc / BehemothRig.ScaleIronGiant);
                float safeHp = float.IsFinite(hp) ? Math.Clamp(hp, 1f, safeMax) : safeMax;
                float safeYaw = float.IsFinite(yaw) ? BehemothMath.WrapAngle(yaw) : 0f;
                float safeAlt = float.IsFinite(alt) ? Math.Clamp(alt, 0f, 8000f) : 0f;
                float safeTAlt = float.IsFinite(targetAlt) ? Math.Clamp(targetAlt, 0f, 8000f) : 0f;
                var b = new Behemoth
                {
                    Id = id, Pos = pos, Yaw = safeYaw, Scale = sc, Hp = safeHp, MaxHp = safeMax, Lost = lost,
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
                if (rest is >= 1 and <= 3 && !flying && safeAlt <= 0f)
                {
                    b.ActionKind = rest == 2 ? PowerOff : Sitting;
                    b.AutoSat = rest == 3;
                    b.Kneeling = false;
                    b.KneelBlend = 0f;
                }
                b.SeatPos = ComputeSeatPos(ToView(b));
                _list.Add(b);
            }
            _nextId = Math.Max(next, _list.Count == 0 ? 0 : _list.Max(x => x.Id));
            return null;
        }
        catch (EndOfStreamException) { return null; }
        catch (Exception e) { return e.GetType().Name; }
    }

    static readonly (string Mesh, PartBox Box)[] s_partMeshes =
    [
        (BehemothRig.Pelvis, BehemothRig.BoxPelvis), (BehemothRig.Torso, BehemothRig.BoxTorso), (BehemothRig.Head, BehemothRig.BoxHead),
        (BehemothRig.UpperArmL, BehemothRig.BoxUpperArmL), (BehemothRig.ForearmL, BehemothRig.BoxForearmL), (BehemothRig.HandL, BehemothRig.BoxHandL),
        (BehemothRig.UpperArmR, BehemothRig.BoxUpperArmR), (BehemothRig.ForearmR, BehemothRig.BoxForearmR), (BehemothRig.HandR, BehemothRig.BoxHandR),
        (BehemothRig.ThighL, BehemothRig.BoxThighL), (BehemothRig.ShinL, BehemothRig.BoxShinL), (BehemothRig.FootL, BehemothRig.BoxFootL),
        (BehemothRig.ThighR, BehemothRig.BoxThighR), (BehemothRig.ShinR, BehemothRig.BoxShinR), (BehemothRig.FootR, BehemothRig.BoxFootR),
    ];

    /// <summary>Builds world-space (Mesh, PivotPos, WorldRot, LocalBox) for all 15 rigid parts of a live Behemoth. 0.23.0: the pose is StobePose's.</summary>
    public static (string Mesh, Vector3 Pos, Quaternion Rot, PartBox Box)[] BuildParts(BehemothView b)
    {
        var pose = new StobePose();
        pose.Set(b);
        Span<(Vector3 Pos, Quaternion Rot)> at = stackalloc (Vector3, Quaternion)[15];
        pose.Joints(b.Scale, StobePose.Stands(b), at);
        var parts = new (string Mesh, Vector3 Pos, Quaternion Rot, PartBox Box)[15];
        for (int i = 0; i < parts.Length; i++) parts[i] = (s_partMeshes[i].Mesh, at[i].Pos, at[i].Rot, s_partMeshes[i].Box);
        if (b.CylinderHead) parts[2] = (BehemothRig.HeadCyl, at[2].Pos, at[2].Rot, BehemothRig.BoxHeadCyl);
        return parts;
    }
}
