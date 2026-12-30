// Stobe's Foundry by PZA: Combined-Arms Skirmish Spawner (UC vs. Holy Nation).
// Author: PZA. Licence: GPLv3 or later.
// Spawns two opposing mechanized columns (United Cities vs. Holy Nation) facing each other ~130 m apart:
//   - Real UC & HN platoons via PopulationSystem.SpawnPlatoon (tagged "pza.skirmish")
//   - Armed MadBeep vehicles (Puma technicals, Hog assault half-tracks, MWP1 walkers) dynamically fitted with
//     Foundry drop-in turrets (Field Gun, Twin Flak, Rocket Pod) and crewed by the freshly realized NPCs
//   - Dismounted escort infantry + 1 Foundry artillery/flak gun per flank, manned by its platoon (a fallen gunner is replaced)
//   - Optional Heavy mode ("skirmish heavy"): adds StobeWalkers + opposing UC & HN Kaiju Behemoths on Auto AI!
// Guarded by HAS_VEHICLE_FRAMEWORK + NoInlining so PZAStobesFoundry still runs cleanly without VehicleFramework.
using System.Numerics;
using System.Runtime.CompilerServices;
using Meitou.Data.Fcs;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;
#if HAS_VEHICLE_FRAMEWORK
using VehicleFramework.Vehicles;
#endif

namespace PZA.AirCombat.Meitou;

/// <summary>Spawns or clears a live UC vs. Holy Nation combined-arms skirmish at <see cref="Center"/>.</summary>
public sealed record SkirmishCommand(string Verb, Vector3 Center = default, float Heading = 0f, bool Heavy = false) : SimCommand;

public sealed class Skirmish
{
    public const string ModTag = "pza.skirmish";
    const string UnitedCitiesId = "defaultEmpireFactionSID";
    const string HolyNationId = "1083-gamedata.base";
    const string EmpireArmy = "1127-gamedata.base";
    const string EmpirePatrol = "64864-rebirth.mod";
    const string HolyArmy = "55666-rebirth.mod";
    const string HolyPatrol = "1406-gamedata.base";

    const float FlankOffset = 1050f;   // 105 m from center per side (210 m battlefield for clean standoff/flank combat)
    const float GunOffset = 1180f;     // 118 m behind center for unmanned Foundry artillery
    const float BehemothOffset = 1220f;// 122 m behind center for Heavy mode Behemoths
    const float LaneSpacing = 220f;    // 22 m lateral spacing so vehicles never jam bumpers
    const float StandoffShort = 420f;  // Stop 42 m short of center so turrets fire cleanly without head-on collisions

    sealed class PendingSide
    {
        public required int PlatoonId;
        public required int SideIndex; // 0 = UC, 1 = HN
        public required Vector3 FlankPos;
        public required Vector3 Center;
        public required Vector3 Right;
        public required float Yaw;
        public required bool Heavy;
        public required long Since;   // 0.49.5: the tick he was sent for
        public int[]? DefenseMountIds;
        public int GunId;   // 0.49.4: the battle's gun of this side (0: none)
    }

    readonly List<PendingSide> _pending = [];
    readonly List<int> _spawnedVehicleIds = [];

    /// <summary>0.49.4: a gun of the battle and the platoon that keeps it manned; Due: when the next gunner gets there (-1: nobody is on the way).</summary>
    sealed class GunPost
    {
        public required int Mount, Platoon;
        public long Due = -1;
    }
    readonly List<GunPost> _posts = [];
    readonly BattleWatch _watch = new();
    const float RunSpeed = 70f;      // u/s: how long the next gunner needs to reach the gun
    const float BusyReach = 40f;     // an enemy this near: he is in a fight and stays in it
    const int PostEvery = 15, MostPosts = 32, MostVehicles = 256;
    const int SaveTag1 = 0x314D4B53, SaveTag = 0x324D4B53;  // "SKM1" (0.49.4), "SKM2" (+ the squads still on the way)
    const int MostPending = 32, MostDefense = 8;

    public int PendingCount => _pending.Count;
    public int VehicleCount => _spawnedVehicleIds.Count;

    /// <summary>Scrambles Holy Nation perimeter anti-Behemoth batteries + mechanized QRF defenders when a city is assaulted.</summary>
    public void DeployCityDefenders(
        World world,
        PopulationData data,
        PopulationSystem? population,
        Mounts mounts,
        Vector3 townPos,
        Vector3 approachDir,
        float townRadius,
        Action<string> note)
    {
        var right = new Vector3(approachDir.Z, 0f, -approachDir.X);
        float outYaw = MathF.Atan2(approachDir.X, approachDir.Z);

        // Place 3 Holy Nation anti-Behemoth perimeter guns right outside the city gate (Field + Rocket engage ground Behemoths!)
        float defDist = townRadius + 140f;
        var gunLeft   = GroundAt(world, townPos + approachDir * defDist - right * 240f);
        var gunRight  = GroundAt(world, townPos + approachDir * defDist + right * 240f);
        var gunCenter = GroundAt(world, townPos + approachDir * (defDist - 60f));
        var mountIds = new List<int>(3);
        mounts.Command(world, new MountCommand("place", 0, gunLeft,   outYaw) { Kind = GunKind.Field,  Tick = world.Tick }, note);
        mountIds.Add(mounts.LastPlacedId);
        mounts.Command(world, new MountCommand("place", 0, gunRight,  outYaw) { Kind = GunKind.Field,  Tick = world.Tick }, note);
        mountIds.Add(mounts.LastPlacedId);
        mounts.Command(world, new MountCommand("place", 0, gunCenter, outYaw) { Kind = GunKind.Rocket, Tick = world.Tick }, note);
        mountIds.Add(mounts.LastPlacedId);

        // Also scramble a Holy Nation mechanized Quick-Reaction Force right beside the batteries (3 Paladins man the guns, rest mount defense trucks!)
        population ??= world.SystemOf<PopulationSystem>();
        if (population is null || data.Sites.Count == 0) return;
        int hnFaction = data.Relations.IndexOf(HolyNationId);
        if (hnFaction < 0) return;
        string hnTpl = PickTemplate(data, HolyArmy, HolyPatrol);
        if (hnTpl.Length == 0) return;

        var qrfSpawn = GroundAt(world, townPos + approachDir * (defDist + 60f));
        var intercept = GroundAt(world, townPos + approachDir * (townRadius + 950f));
        int qrfId = SpawnSidePlatoon(world, population, hnFaction, hnTpl, qrfSpawn, new Vector2(intercept.X, intercept.Z));
        if (qrfId >= 0)
        {
            _pending.Add(new PendingSide
            {
                PlatoonId = qrfId,
                SideIndex = 1,
                FlankPos = qrfSpawn,
                Center = intercept,
                Right = right,
                Yaw = outYaw,
                Heavy = false,
                Since = world.Tick,
                DefenseMountIds = [.. mountIds],
            });
            note($"city defense: Holy Nation deployed 3 anti-Behemoth batteries + mechanized QRF (#{qrfId})!");
        }
    }

    public string Handle(
        World world,
        PopulationData data,
        PopulationSystem? population,
        object? vehicleSystem,
        Mounts mounts,
        Behemoths behemoths,
        SkirmishCommand cmd,
        Action<string> note,
        Action<Vector3, byte> fx,
        Action<Vector3, float, float, string, byte> blast)
    {
        string verb = (cmd.Verb ?? "start").Trim().ToLowerInvariant();
        if (verb == "clear")
            return Clear(world, population, vehicleSystem);

        string Fail(string msg)
        {
            note(msg);
            Log.Line(msg);
            world.Post(msg);
            return msg;
        }

        population ??= world.SystemOf<PopulationSystem>();
        if (population is null)
            return Fail("skirmish: PopulationSystem not available in this world");

        if (data.Sites.Count == 0)
            return Fail("skirmish: no town sites available for platoon spawning");

        int ucFaction = data.Relations.IndexOf(UnitedCitiesId);
        int hnFaction = data.Relations.IndexOf(HolyNationId);
        if (ucFaction < 0 || hnFaction < 0)
            return Fail($"skirmish: missing faction (UC={ucFaction}, HN={hnFaction})");

        string ucTemplate = PickTemplate(data, EmpireArmy, EmpirePatrol);
        string hnTemplate = PickTemplate(data, HolyArmy, HolyPatrol);
        if (ucTemplate.Length == 0 || hnTemplate.Length == 0)
            return Fail("skirmish: UC or HN squad templates not found in FCS data");

        float heading = float.IsFinite(cmd.Heading) ? cmd.Heading : 0f;
        var dir = new Vector3(MathF.Sin(heading), 0f, MathF.Cos(heading));
        var right = new Vector3(dir.Z, 0f, -dir.X);
        var center = cmd.Center;
        if (!float.IsFinite(center.X) || !float.IsFinite(center.Z))
            center = Vector3.Zero;

        var ucFlank = GroundAt(world, center - dir * FlankOffset);
        var hnFlank = GroundAt(world, center + dir * FlankOffset);
        var centerGround = GroundAt(world, center);
        var goal2 = new Vector2(centerGround.X, centerGround.Z);

        int ucId = SpawnSidePlatoon(world, population, ucFaction, ucTemplate, ucFlank, goal2);
        int hnId = SpawnSidePlatoon(world, population, hnFaction, hnTemplate, hnFlank, goal2);
        if (ucId < 0 && hnId < 0)
            return Fail("skirmish: PopulationSystem refused to spawn both platoons (try open ground)");

        // One Foundry gun behind each flank, where it sees most of the field; its platoon mans it (0.49.4; before, nobody was told to)
        var ucGunAt = GunSpot(world, center, -dir, right);
        var hnGunAt = GunSpot(world, center, dir, -right);
        mounts.Command(world, new MountCommand("place", 0, ucGunAt, heading) { Kind = GunKind.Field, Tick = world.Tick }, note);
        int ucGun = mounts.LastPlacedId;
        mounts.Command(world, new MountCommand("place", 0, hnGunAt, heading + MathF.PI) { Kind = GunKind.Flak, Tick = world.Tick }, note);
        int hnGun = mounts.LastPlacedId;
        if (hnGun == ucGun) hnGun = 0;   // refused (too many guns)

        // Heavy mode: also drop opposing UC Stobe vs. HN Crimson Rival Behemoths on Auto AI!
        if (cmd.Heavy)
        {
            var ucBhAt = GroundAt(world, center - dir * BehemothOffset - right * 160f);
            var hnBhAt = GroundAt(world, center + dir * BehemothOffset + right * 160f);
            behemoths.Command(world, new BehemothCommand("spawn", 0, ucBhAt, BehemothRig.ScaleIronGiant, Yaw: heading, Team: 0, Autonomous: true, Faction: ucFaction) { Tick = world.Tick }, note, fx, blast);
            behemoths.Command(world, new BehemothCommand("spawn", 0, hnBhAt, BehemothRig.ScaleIronGiant, Yaw: heading + MathF.PI, Team: 1, Autonomous: true, Faction: hnFaction) { Tick = world.Tick }, note, fx, blast);
        }

        if (ucId >= 0)
        {
            _pending.Add(new PendingSide
            {
                PlatoonId = ucId,
                SideIndex = 0,
                FlankPos = ucFlank,
                Center = centerGround,
                Right = right,
                Yaw = heading,
                Heavy = cmd.Heavy,
                Since = world.Tick,
                GunId = ucGun,
            });
        }
        if (hnId >= 0)
        {
            _pending.Add(new PendingSide
            {
                PlatoonId = hnId,
                SideIndex = 1,
                FlankPos = hnFlank,
                Center = centerGround,
                Right = right,
                Yaw = heading + MathF.PI,
                Heavy = cmd.Heavy,
                Since = world.Tick,
                GunId = hnGun,
            });
        }

        string mode = cmd.Heavy ? "HEAVY (vehicles + artillery + rival Behemoths)" : "mechanized (vehicles + artillery)";
        string msg = $"skirmish: UC (#{ucId}) vs HN (#{hnId}) {mode} deploying around ({centerGround.X / 10f:0}, {centerGround.Z / 10f:0})";
        note(msg);
        Log.Line(msg);
        world.Post($"UC vs HN Skirmish deploying! ({mode})");
        return msg;
    }

    public void Step(World world, object? vehicleSystem, AirSystem air, Mounts mounts, Action<string>? note = null)
    {
        StepPosts(world, air, mounts, note ?? (_ => { }));
        if ((_posts.Count > 0 || _spawnedVehicleIds.Count > 0) && world.Tick % BattleWatch.Every == 0)
        {
            _watch.Guns(world, air, mounts, _posts.Select(p => p.Mount));
            _watch.Vehicles(world, air, vehicleSystem, _spawnedVehicleIds);
        }
        if (_pending.Count == 0) return;

        for (int i = _pending.Count - 1; i >= 0; i--)
        {
            var p = _pending[i];
            var platoon = world.Platoons.Find(p.PlatoonId);
            string who = $"{(p.SideIndex == 0 ? "UC" : "HN")} platoon #{p.PlatoonId}";
            if (platoon is null)
            {
                Log.Line($"battle: {who} is gone from the world before it appeared: no vehicles and no gunner for this side");
                Counters.Add("skirmish.squad_gone");
                _pending.RemoveAt(i);
                continue;
            }
            long waited = world.Tick - p.Since;
            switch (SquadWait.At(waited))
            {
                case SquadWaitStep.GiveUp:
                    Log.Line($"battle: gave up on {who} after {waited * world.TickSeconds:0} s ({WhyLate(platoon)}): no vehicles and no gunner for this side");
                    (note ?? (_ => { }))($"skirmish: {who} never appeared; clear the battle and start it again");
                    Counters.Add("skirmish.squad_gave_up");
                    _pending.RemoveAt(i);
                    continue;
                case SquadWaitStep.Say:
                    Log.Line($"battle: still waiting for {who}, {waited * world.TickSeconds:0} s ({WhyLate(platoon)})");
                    Counters.Add("skirmish.squad_late");
                    break;
            }

            if (platoon.State != PlatoonState.Loaded || platoon.SquadId < 0)
                continue;

            var squad = world.Squads.Find(platoon.SquadId);
            if (squad is null) continue;

            // Ensure dismounted infantry immediately attack enemies on sight.
            squad.DebugAggro = true;

            var crew = CollectSquadMembers(world, squad);
            if (crew.Count == 0) continue;

            // If this platoon is a City Defense QRF, immediately seat Paladins onto the perimeter anti-Behemoth batteries!
            int manned = 0;
            if (p.DefenseMountIds is { Length: > 0 } mids)
            {
                int take = Math.Min(mids.Length, crew.Count);
                for (int m = 0; m < take; m++)
                {
                    mounts.Command(world, new MountCommand("man", mids[m], Gunner: crew[0]) { Tick = world.Tick }, note ?? (_ => { }));
                    crew.RemoveAt(0);
                    manned++;
                }
            }

            if (p.GunId > 0 && mounts.GunnerOf(p.GunId) is not null)
            {
                for (int c = crew.Count - 1; c >= 0 && mounts.GunnerOf(p.GunId) is { IsNone: true }; c--)   // from the back: the leader keeps leading
                {
                    if (!Free(world, air, crew[c])) continue;
                    mounts.Command(world, new MountCommand("man", p.GunId, Gunner: crew[c]) { Tick = world.Tick }, note ?? (_ => { }));
                    crew.RemoveAt(c);
                    manned++;
                }
                if (_posts.Count < MostPosts) _posts.Add(new GunPost { Mount = p.GunId, Platoon = p.PlatoonId });
            }

            int spawned = TryMountColumn(world, vehicleSystem, p, crew);
            string sideName = p.SideIndex == 0 ? "UC" : "HN";
            Log.Line($"skirmish: {sideName} platoon #{p.PlatoonId} realized -> {manned} gunners manned + {spawned} armed vehicles rolling in");
            _pending.RemoveAt(i);
        }
    }

    /// <summary>What the game says of a squad that has not appeared.</summary>
    static string WhyLate(Platoon p) =>
        $"at {p.Position.X / 10:0}, {p.Position.Y / 10:0}: " + (
            p.State == PlatoonState.Loaded ? "loaded, but nobody of it is there"
            : p.State == PlatoonState.Activating ? "the game is making its people"
            : p.AwaitsLeave ? "the game could not make its people and tries again only when the area has been left"
            : p.DwellLeft < 2 ? "its area is ready, it is about to appear"
            : "its area is not loaded yet: the walking map is not ready, or no player is near");

    public string Clear(World world, PopulationSystem? population, object? vehicleSystem)
    {
        _pending.Clear();
        _posts.Clear();
        _watch.Clear();
        int removedVehicles = TryRemoveVehicles(world, vehicleSystem, _spawnedVehicleIds);
        _spawnedVehicleIds.Clear();

        int despawned = 0;
        if (population is not null)
        {
            var tagged = world.Platoons.All
                .Where(p => string.Equals(p.ModTag, ModTag, StringComparison.Ordinal))
                .Select(p => p.Id)
                .ToArray();
            foreach (int pid in tagged)
            {
                try
                {
                    if (population.DespawnPlatoon(world, pid)) despawned++;
                }
                catch { }
            }
        }

        string msg = $"skirmish: cleared {removedVehicles} vehicles and {despawned} platoons";
        Log.Line(msg);
        return msg;
    }

    public void Hash(ref StateHasher hasher)
    {
        hasher.Add(_pending.Count);
        for (int i = 0; i < _pending.Count; i++)
        {
            hasher.Add(_pending[i].PlatoonId);
            hasher.Add(_pending[i].SideIndex);
            hasher.Add(_pending[i].Since);
        }
        hasher.Add(_spawnedVehicleIds.Count);
        hasher.Add(_posts.Count);
        foreach (var p in _posts) { hasher.Add(p.Mount); hasher.Add(p.Platoon); hasher.Add(p.Due); }
    }

    public void Write(BinaryWriter w)
    {
        w.Write(SaveTag);
        w.Write(_posts.Count);
        foreach (var p in _posts) { w.Write(p.Mount); w.Write(p.Platoon); w.Write(p.Due); }
        int n = Math.Min(_spawnedVehicleIds.Count, MostVehicles);
        w.Write(n);
        for (int i = 0; i < n; i++) w.Write(_spawnedVehicleIds[i]);
        n = Math.Min(_pending.Count, MostPending);
        w.Write(n);
        for (int i = 0; i < n; i++)
        {
            var p = _pending[i];
            w.Write(p.PlatoonId); w.Write(p.SideIndex); w.Write(p.GunId); w.Write(p.Heavy); w.Write(p.Since); w.Write(p.Yaw);
            foreach (var v in (Vector3[])[p.FlankPos, p.Center, p.Right]) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
            var mids = p.DefenseMountIds ?? [];
            int m = Math.Min(mids.Length, MostDefense);
            w.Write(m);
            for (int k = 0; k < m; k++) w.Write(mids[k]);
        }
    }

    /// <summary>What went wrong, or null (a save without this section reads as no battle).</summary>
    public string? Read(BinaryReader r)
    {
        _posts.Clear();
        _spawnedVehicleIds.Clear();
        _pending.Clear();
        try
        {
            if (r.BaseStream.CanSeek && r.BaseStream.Position >= r.BaseStream.Length) return null;
            int tag = r.ReadInt32();
            if (tag != SaveTag && tag != SaveTag1) return "unknown section";
            int n = r.ReadInt32();
            if (n is < 0 or > MostPosts) return $"bad count {n}";
            for (int i = 0; i < n; i++) _posts.Add(new GunPost { Mount = r.ReadInt32(), Platoon = r.ReadInt32(), Due = r.ReadInt64() });
            n = r.ReadInt32();
            if (n is < 0 or > MostVehicles) return $"bad count {n}";
            for (int i = 0; i < n; i++) _spawnedVehicleIds.Add(r.ReadInt32());
            if (tag == SaveTag1) return null;
            n = r.ReadInt32();
            if (n is < 0 or > MostPending) return $"bad count {n}";
            for (int i = 0; i < n; i++)
            {
                int platoon = r.ReadInt32(), side = r.ReadInt32(), gun = r.ReadInt32();
                bool heavy = r.ReadBoolean();
                long since = r.ReadInt64();
                float yaw = r.ReadSingle();
                Vector3 V() => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                Vector3 flank = V(), center = V(), right = V();
                int m = r.ReadInt32();
                if (m is < 0 or > MostDefense) return $"bad count {m}";
                int[] mids = new int[m];
                for (int k = 0; k < m; k++) mids[k] = r.ReadInt32();
                if (!float.IsFinite(yaw) || !AirMath.Ok(flank) || !AirMath.Ok(center) || !AirMath.Ok(right)) return "bad place";
                _pending.Add(new PendingSide
                {
                    PlatoonId = platoon, SideIndex = side, GunId = gun, Heavy = heavy, Since = since, Yaw = yaw,
                    FlankPos = flank, Center = center, Right = right, DefenseMountIds = m > 0 ? mids : null,
                });
            }
            return null;
        }
        catch (EndOfStreamException) { return "cut short"; }
    }

    /// <summary>0.49.4: a gun whose gunner is gone gets the nearest free one of its platoon, after the time the run takes.</summary>
    void StepPosts(World world, AirSystem air, Mounts mounts, Action<string> note)
    {
        if (_posts.Count == 0 || world.Tick % PostEvery != 0) return;
        for (int i = _posts.Count - 1; i >= 0; i--)
        {
            var post = _posts[i];
            if (mounts.GunnerOf(post.Mount) is not { } gunner) { _posts.RemoveAt(i); continue; }   // the gun is gone
            if (!gunner.IsNone) { post.Due = -1; continue; }
            var next = NextGunner(world, air, post, mounts.PlaceOf(post.Mount), out float away);
            if (next.IsNone) { post.Due = -1; continue; }
            if (post.Due < 0)
            {
                post.Due = world.Tick + (long)(MathF.Max(3f, away / RunSpeed) / world.TickSeconds);
                Log.Line($"battle: gun {post.Mount} lost its gunner; c:{next.Slot}.{next.Generation} is {away / 10:0} m away");
                continue;
            }
            if (world.Tick < post.Due) continue;
            post.Due = -1;
            mounts.Command(world, new MountCommand("man", post.Mount, Gunner: next) { Tick = world.Tick }, note);
            Counters.Add("skirmish.gunner_replaced");
        }
    }

    static CharacterId NextGunner(World world, AirSystem air, GunPost post, Vector3 at, out float away)
    {
        away = float.MaxValue;
        var best = CharacterId.None;
        if (world.Platoons.Find(post.Platoon) is not { State: PlatoonState.Loaded, SquadId: >= 0 } platoon || world.Squads.Find(platoon.SquadId) is not { } squad) return best;
        foreach (var id in CollectSquadMembers(world, squad))
        {
            if (!Free(world, air, id) || !world.Characters.TryResolveNext(id, out int s)) continue;
            float d = Vector3.Distance(world.Characters.Next[s].Position, at);
            if (d < away) (best, away) = (id, d);
        }
        return best;
    }

    /// <summary>Able, on foot, held by nothing, and with no enemy at arm's length.</summary>
    static bool Free(World world, AirSystem air, CharacterId id)
    {
        var table = world.Characters;
        if (!table.TryResolveNext(id, out int slot) || table.Cold(slot) is not { Medical: { Dead: false, Incapacitated: false }, Riding: null, ModHold: null } cold) return false;
        return !Mounts.EnemyInMelee(world, table.Next[slot].Position, cold.Faction, air, BusyReach);
    }

    /// <summary>0.49.4: of a few places behind a flank (<paramref name="back"/>: away from the middle), the one from which most of the field is in sight.</summary>
    static Vector3 GunSpot(World world, Vector3 center, Vector3 back, Vector3 side)
    {
        var walk = world.Walkability;
        Vector3[] field = [center, center + back * 500f, center - back * 300f, center + side * 250f, center - side * 250f];
        for (int i = 0; i < field.Length; i++) field[i] = GroundAt(world, field[i]) + new Vector3(0f, AirSystem.Chest, 0f);
        var best = GroundAt(world, center + back * GunOffset + side * 140f);
        int most = -1;
        foreach (float depth in (float[])[GunOffset, GunOffset + 90f])
            foreach (float across in (float[])[140f, 320f, 440f])
            {
                var at = GroundAt(world, center + back * depth + side * across);
                int seen = field.Count(p => FlakGround.Clear(at + new Vector3(0f, Mounts.Muzzle, 0f), p, walk.GroundHeight));
                if (seen > most) (best, most) = (at, seen);
            }
        Log.Line($"battle: gun placed where it sees {most} of {field.Length} points of the field");
        return best;
    }

    static string PickTemplate(PopulationData data, string primary, string fallback)
    {
        if (data.Db.Find(primary) is { Type: FcsRecordType.SquadTemplate }) return primary;
        if (data.Db.Find(fallback) is { Type: FcsRecordType.SquadTemplate }) return fallback;
        return "";
    }

    static int SpawnSidePlatoon(World world, PopulationSystem population, int faction, string template, Vector3 at, Vector2 goal)
    {
        int id = population.SpawnPlatoon(
            world,
            faction,
            template,
            homeSite: 0,
            around: new Vector2(at.X, at.Z),
            minRadius: 0f,
            maxRadius: 120f,
            money: 0L,
            maxMembers: 12);
        if (id < 0) return -1;
        if (world.Platoons.Find(id) is { } platoon)
        {
            platoon.ModTag = ModTag;
            PopulationSystem.HoldPlatoon(world, id, true);
            PopulationSystem.SendPlatoon(world, id, goal);
        }
        return id;
    }

    static Vector3 GroundAt(World world, Vector3 p)
    {
        float g = world.Walkability.GroundHeight(p.X, p.Z, 100000f);
        float y = float.IsFinite(g) ? g : (float.IsFinite(p.Y) ? p.Y : 0f);
        return new Vector3(p.X, y, p.Z);
    }

    static List<CharacterId> CollectSquadMembers(World world, Squad squad)
    {
        var list = new List<CharacterId>(squad.Members.Count);
        var chars = world.Characters;
        foreach (var id in squad.Members)
        {
            if (!chars.TryResolveNext(id, out int slot) || !chars.Next[slot].Alive) continue;
            var cold = chars.Cold(slot);
            if (cold is null) continue;
            list.Add(id);
        }
        return list;
    }

    int TryMountColumn(World world, object? vehicleSystem, PendingSide side, List<CharacterId> crew)
    {
#if HAS_VEHICLE_FRAMEWORK
        if (!StobeWalker.Available) return 0;
        return MountColumnImpl(world, vehicleSystem, side, crew);
#else
        return 0;
#endif
    }

    static int TryRemoveVehicles(World world, object? vehicleSystem, List<int> ids)
    {
#if HAS_VEHICLE_FRAMEWORK
        if (ids.Count == 0 || !StobeWalker.Available) return 0;
        return RemoveVehiclesImpl(world, vehicleSystem, ids);
#else
        return 0;
#endif
    }

#if HAS_VEHICLE_FRAMEWORK
    [MethodImpl(MethodImplOptions.NoInlining)]
    int MountColumnImpl(World world, object? vehicleSystemObj, PendingSide side, List<CharacterId> crew)
    {
        var vs = vehicleSystemObj as VehicleSystem ?? world.SystemOf<VehicleSystem>();
        if (vs is null) return 0;

        // 3-vehicle mechanized column per side (wide staggered formation):
        //   UC: Puma (Field Gun) + Hog (Rockets) + MWP1 (native assault arms) / StobeWalker (siege)
        //   HN: Puma (Flak)      + Hog (Field)   + MWP1 (native assault arms) / StobeWalker (barrage)
        (string PreferredId, string TemplateName, string? FoundryTurret, int CrewWanted)[] plan = side.SideIndex == 0
            ? [
                ("madbeep-puma", "attack", "pza-turret-field", 2),
                ("madbeep-hog", "attack", "pza-turret-rockets", 2),
                (side.Heavy ? StobeWalker.VehicleId : "madbeep-mwp1", side.Heavy ? "siege" : "assault", null, 1),
            ]
            : [
                ("madbeep-puma", "attack", "pza-turret-flak", 2),
                ("madbeep-hog", "attack", "pza-turret-field", 2),
                (side.Heavy ? StobeWalker.VehicleId : "madbeep-mwp1", side.Heavy ? "barrage" : "assault", null, 1),
            ];

        int crewCursor = 0;
        int spawned = 0;
        // Keep at least 3 troops on foot to escort and man the Foundry artillery gun!
        int maxMounted = Math.Max(0, crew.Count - 3);

        for (int lane = 0; lane < plan.Length && crewCursor < maxMounted; lane++)
        {
            var spec = plan[lane];
            if (!ResolveVehicle(vs, spec.PreferredId, spec.TemplateName, spec.FoundryTurret, out string defId, out var components))
                continue;

            float lateral = (lane - 1) * LaneSpacing;
            var pos = GroundAt(world, side.FlankPos + side.Right * lateral);
            var vid = vs.Spawn(world, defId, pos, side.Yaw, components);
            if (vid.IsNone) continue;

            int seated = 0;
            int want = Math.Min(spec.CrewWanted, maxMounted - crewCursor);
            for (int s = 0; s < want && crewCursor < maxMounted; s++)
            {
                if (vs.Seat(world, vid, crew[crewCursor]))
                    seated++;
                crewCursor++;
            }

            if (seated == 0)
            {
                vs.Remove(world, vid);
                continue;
            }

            var fwd = new Vector3(MathF.Sin(side.Yaw), 0f, MathF.Cos(side.Yaw));
            var goal = GroundAt(world, side.Center - fwd * StandoffShort + side.Right * lateral);
            vs.DriveTo(vid, goal);
            _spawnedVehicleIds.Add(vid.Value);
            spawned++;
        }

        return spawned;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool ResolveVehicle(
        VehicleSystem vs,
        string preferredId,
        string templateName,
        string? foundryTurret,
        out string defId,
        out Dictionary<string, string>? components)
    {
        defId = preferredId;
        components = null;

        if (!vs.Definitions.TryGetValue(defId, out var def))
        {
            // Fallback to StobeWalker if MadBeep isn't installed
            if (!vs.Definitions.TryGetValue(StobeWalker.VehicleId, out def))
                return false;
            defId = StobeWalker.VehicleId;
        }

        // Start from the named template (e.g. "attack" / "assault" / "siege") or Stocked fit
        VehicleTemplate? tpl = null;
        if (def.Templates is { Count: > 0 })
        {
            foreach (var t in def.Templates)
            {
                if (string.Equals(t.Name, templateName, StringComparison.OrdinalIgnoreCase))
                {
                    tpl = t;
                    break;
                }
            }
        }

        var fit = new Dictionary<string, string>(StringComparer.Ordinal);
        if (tpl is not null)
        {
            foreach (var (slot, comp) in tpl.Components)
                fit[slot] = comp.Id;
        }
        else
        {
            foreach (var (slot, comp) in def.Stocked.Installed)
                fit[slot] = comp.Id;
        }

        // Upgrade open-bed truck turret slots to our self-contained Foundry turret when requested
        // (MWP1 keeps its native scaled arm guns so arm geometry stays clean!)
        if (!string.IsNullOrEmpty(foundryTurret) && vs.Components.ContainsKey(foundryTurret))
        {
            var turretSlots = new List<string>();
            foreach (var (slot, compId) in fit)
            {
                if (vs.Components.TryGetValue(compId, out var existing)
                    && string.Equals(existing.Kind, "turret", StringComparison.OrdinalIgnoreCase))
                {
                    turretSlots.Add(slot);
                }
            }
            foreach (var slot in turretSlots)
                fit[slot] = foundryTurret;
        }

        components = fit;
        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int RemoveVehiclesImpl(World world, object? vehicleSystemObj, List<int> ids)
    {
        var vs = vehicleSystemObj as VehicleSystem ?? world.SystemOf<VehicleSystem>();
        if (vs is null) return 0;
        int removed = 0;
        foreach (int raw in ids)
        {
            vs.Remove(world, new VehicleId(raw));
            removed++;
        }
        return removed;
    }
#endif
}
