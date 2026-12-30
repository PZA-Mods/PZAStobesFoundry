// Stobe's Foundry by PZA: one craft's meshes for a frame (2026-12-26). Author: PZA. Licence: GPLv3 or later.
// User: "when the wheels go up that drawing makes plane disappear briefly". The game makes every mesh of a key anew when the key's list of meshes changes, and they are loaded again
// before they show. So a craft's list never changes while it is there: what is not to be seen (a folded leg, a bomb gone, the closed hull from the seat) is drawn too small to see.
using System.Numerics;
using Meitou.Modding;

namespace PZA.AirCombat.Meitou;

public static class PlaneLook
{
    /// <summary>The size of what is hidden.</summary>
    public const float Hidden = 0.0005f;

    public static Matrix4x4 Show(bool shown, Matrix4x4 at, Matrix4x4 craft) => shown ? at : Matrix4x4.CreateScale(Hidden) * craft;

    /// <summary><paramref name="whole"/>: the models' origin, <paramref name="body"/>: the craft's centre.</summary>
    public static List<ModMesh> Parts(Airframe frame, in PlaneView p, bool seated, float folded, float spin, Matrix4x4 whole, Matrix4x4 body, string missile, string bomb, (float Yaw, float Pitch) gun = default)
    {
        var parts = new List<ModMesh>(frame.Parts.Length + 12);
        void Add(string mesh, bool shown, Matrix4x4 at, Matrix4x4 craft) => parts.Add(new ModMesh(mesh, Show(shown, at, craft)));
        foreach (var mesh in frame.Folding.Length > 0 ? frame.Parts[..^1] : frame.Parts) Add(mesh, !(seated && mesh == frame.Cabin?.Hull), whole, body);
        if (frame.Cabin is { } cabin) Add(cabin.OpenHull, seated, whole, body);
        foreach (var leg in frame.Folding)
        {
            float t = leg.Share(folded);
            Add(leg.Mesh, t < 0.999f || leg.Angle == 0, leg.At(t) * whole, body);   // folded it lies inside the skin
        }
        foreach (var pod in frame.Pods) Add(pod.Mesh, true, Airframe.PodAt(pod.Joint, p.Pods) * whole, body);
        foreach (var place in frame.Spinners(spin)) Add(frame.Propeller!, true, place * body, body);
        if (frame.Heli is { } heli)
        {
            Add(heli.Rotor, true, heli.RotorAt(spin) * whole, body);
            Add(heli.TailRotor, true, heli.TailRotorAt(spin) * whole, body);
            Add(heli.Turret, true, heli.TurretPlace(gun.Yaw) * whole, body);
            Add(heli.Gun, true, heli.GunPlace(gun.Yaw, gun.Pitch) * whole, body);
            foreach (var at in heli.Pods) Add(heli.Pod, true, Matrix4x4.CreateTranslation(at) * whole, body);
        }
        // what still hangs under it
        if (frame.Rockets is { } rockets)
            for (int k = 0; k < rockets.Rails.Length; k++) Add(frame.Heli?.Rocket ?? missile, k >= rockets.Rails.Length - p.Rockets, Matrix4x4.CreateTranslation(rockets.Rails[k]) * body, body);
        if (frame.Bombs is { Hung: true } hung) Add(bomb, p.Bombs > 0, Matrix4x4.CreateScale(2f) * Matrix4x4.CreateTranslation(hung.Bay) * body, body);
        return parts;
    }
}
