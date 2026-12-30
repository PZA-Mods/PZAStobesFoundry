// Stobe's Foundry by PZA (Meitou). Author: PZA. Licence: GPLv3 or later.
// AirCombatApi: the old name of FoundryApi (renamed in 0.17.43, 2026-12-21, user: "this is no longer just aircombat but full fledged Stobe's
// Foundry"). Mods built before that find the door by this type name, so it stays and every member only forwards. Frozen at version 9, with
// one exception by the user's word (2026-12-28): version 10, BehemothCount and TryGetBehemoth, which NarkOS' maps look for here. Other new members go
// into FoundryApi alone. The fuzz harness checks that each member here has its twin there (api.old_name).
using System.Numerics;
using Meitou.Simulation;

namespace PZA.AirCombat.Meitou;

/// <summary>The old name of <see cref="FoundryApi"/>, kept for mods built before 0.17.43. New code uses FoundryApi.</summary>
public static class AirCombatApi
{
    public const int Version = 10;
    public static bool CarbineFireRay(CharacterId id, Vector3 eye, Vector3 forward, bool ads) => FoundryApi.CarbineFireRay(id, eye, forward, ads);
    public static bool CarbineFullAuto => FoundryApi.CarbineFullAuto;
    public static int AttachMount(string kind, int vehicleId, int seat, Vector3 localOffset, float localYaw) => FoundryApi.AttachMount(kind, vehicleId, seat, localOffset, localYaw);
    public static bool DetachMount(int mountId) => FoundryApi.DetachMount(mountId);
    public static bool Aiming => FoundryApi.Aiming;
    public static bool Manning(CharacterId id, out int mount) => FoundryApi.Manning(id, out mount);
    public static bool OnSpot(int mount) => FoundryApi.OnSpot(mount);
    public static bool MountPose(int mount, out Vector3 pivot, out float yaw, out float pitch) => FoundryApi.MountPose(mount, out pivot, out yaw, out pitch);
    public static bool MountLimits(int mount, out float yawMin, out float yawMax, out float pitchMin, out float pitchMax) => FoundryApi.MountLimits(mount, out yawMin, out yawMax, out pitchMin, out pitchMax);
    public static bool Aim(int mount, float yaw, float pitch) => FoundryApi.Aim(mount, yaw, pitch);
    public static bool Fire(int mount) => FoundryApi.Fire(mount);
    public static float Reload(int mount) => FoundryApi.Reload(mount);
    public static float HitChance(int mount) => FoundryApi.HitChance(mount);
    public static bool LeadPoint(int mount, out Vector3 point) => FoundryApi.LeadPoint(mount, out point);
    public static bool Leave(CharacterId id) => FoundryApi.Leave(id);
    public static bool CarbineWatch(CharacterId id, bool ads) => FoundryApi.CarbineWatch(id, ads);
    public static bool CarbineFire(CharacterId id, Vector3 aimPoint, bool ads) => FoundryApi.CarbineFire(id, aimPoint, ads);
    public static bool CarbineReload(CharacterId id) => FoundryApi.CarbineReload(id);
    public static bool CarbineAim(CharacterId id, Vector3 aimPoint, bool ads) => FoundryApi.CarbineAim(id, aimPoint, ads);
    public static bool CarbineState(CharacterId id, out int rounds, out int magazine, out float reload, out float cycle, out bool noAmmo) => FoundryApi.CarbineState(id, out rounds, out magazine, out reload, out cycle, out noAmmo);
    public static bool VestDetonate(CharacterId wearer) => FoundryApi.VestDetonate(wearer);
    public static bool VestWorn(CharacterId wearer) => FoundryApi.VestWorn(wearer);
    public static bool BehemothRiding(CharacterId id, out int behemothId) => FoundryApi.BehemothRiding(id, out behemothId);
    public static int BehemothWeaponCount => FoundryApi.BehemothWeaponCount;
    public static string BehemothWeaponName(int index) => FoundryApi.BehemothWeaponName(index);
    public static bool BehemothWeaponNeedsAim(int index) => FoundryApi.BehemothWeaponNeedsAim(index);
    public static bool BehemothFire(int behemothId, int weaponIndex, Vector3 aimPoint) => FoundryApi.BehemothFire(behemothId, weaponIndex, aimPoint);
    public static int BehemothCount => FoundryApi.BehemothCount;
    public static bool TryGetBehemoth(int index, out int id, out Vector3 pos, out float yaw, out float scale, out float gaitPhase, out float altitude, out bool laserActive, out Vector3 laserEnd, out byte team) =>
        FoundryApi.TryGetBehemoth(index, out id, out pos, out yaw, out scale, out gaitPhase, out altitude, out laserActive, out laserEnd, out team);
}
