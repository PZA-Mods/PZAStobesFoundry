// Stobe's Foundry by PZA: the guns on the Leviathan carrier's flight deck (2026-12-27). Author: PZA. Licence: GPLv3 or later.
// User: "do the Blood Spider first, then the carrier guns", "the carrier should let us fire just about everything". The Foundry's own guns, standing at fixed places on the deck:
//   places    4 m inside the deck's edge, clear of the tower, the catapult's track and the landing lane for the widest craft (tests/fuzz flight.guns);
//   ids       fixed (FirstId and up), so a crew's gun job and a spot order in a save find the same gun again;
//   no shot   through her tower, her own deck or the shell and neck under it (Stops). Straight for flak, along the fall for a shell.
// Places in the ship's own axes, u: X left, Y ahead (Core\Deck.cs). No game types, no Random, no clock.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>A gun's place on a deck and the way it faces at rest (radians from the bow, + to the left).</summary>
public readonly record struct ShipGun(GunKind Kind, Vector2 Spot, float Turn);

public static class ShipGuns
{
    /// <summary>The first gun's id; far over any placed gun's.</summary>
    public const int FirstId = 1_000_000;
    /// <summary>How much room a gun takes round its place, u.</summary>
    public const float Room = 45f;
    /// <summary>0.46.2: the four muzzles of her flak in the barrels' own frame (trunnion at the origin, pitch 0), u, in the order they fire: two over-and-under pairs
    /// (measured on pza_ship_flak_barrels.mesh). Before, the shells left two points between the barrels, at the trunnion.</summary>
    public static readonly Vector3[] FlakMuzzles = [new(4.55f, -2.52f, 24.9f), new(-4.55f, -5.39f, 25.7f), new(-4.55f, -2.52f, 24.9f), new(4.55f, -5.39f, 25.7f)];

    /// <summary>Which barrel fires after this many shots.</summary>
    public static int Barrel(int fired) => (int)((uint)fired % (uint)FlakMuzzles.Length);

    /// <summary>That barrel's muzzle in the world, for her flak standing at <paramref name="at"/> laid at (yaw, pitch): as AirFrame.FlakPose draws the barrels.</summary>
    public static Vector3 FlakMuzzle(Vector3 at, float yaw, float pitch, int fired) =>
        at + Vector3.Transform(Vector3.Transform(FlakMuzzles[Barrel(fired)], Matrix4x4.CreateRotationX(-pitch)) + new Vector3(0, FlakRig.Trunnion, 0), Matrix4x4.CreateRotationY(yaw));
    /// <summary>How far a shot is followed, u: past her whole length.</summary>
    public const float Follow = 2800f;
    /// <summary>The deck's own thickness at its edge, u (under 0).</summary>
    const float Edge = -30f;
    const float Right = -MathF.PI / 2, Left = MathF.PI / 2;

    /// <summary>The Elder Leviathan's: flak on both sides, a howitzer and a rocket launcher ahead of the tower.</summary>
    public static readonly ShipGun[] Elder =
    [
        new(GunKind.Flak, new(-240f, 165f), Right), new(GunKind.Flak, new(-240f, -550f), Right), new(GunKind.Flak, new(270f, -510f), Left), new(GunKind.Flak, new(185f, -885f), Left),
        new(GunKind.Howitzer, new(-205f, 445f), Right), new(GunKind.Rocket, new(-235f, 305f), Right),
    ];

    /// <summary>0.46.0 (user: "add the missile silo hatch to the carrier next but smaller than the land one"): her missile hatch, on the starboard side ahead of the tower; its silo's fixed id
    /// (over every placed one's) and the room it takes round its place, u.</summary>
    public static readonly Vector2 Hatch = new(-240f, 30f);
    public const int SiloId = 2_000_000;
    public const float HatchRoom = 32f;

    /// <summary>What is under the deck, from the model's highest points (u under the deck, a little generous): neck and back, then the shell's slope outwards.</summary>
    static readonly HitBox[] s_under =
    [
        Under(280f, -30f, -1150f, 1080f), Under(340f, -44f, -850f, 650f), Under(400f, -50f, -550f, 350f), Under(460f, -84f, -700f, 350f), Under(540f, -160f, -700f, 350f), Under(180f, -120f, -1570f, -860f),
    ];

    static HitBox Under(float x, float top, float aft, float fore) => new(new(0, (top - 585f) / 2f, (aft + fore) / 2f), new(x, (top + 585f) / 2f, (fore - aft) / 2f), true);

    public static bool Is(int id) => id >= FirstId;
    public static bool IsSilo(int id) => id == SiloId;

    /// <summary>Whether she is in the way of a straight shot between two places.</summary>
    public static bool Stops(Deck ship, Vector3 from, Vector3 to)
    {
        if (!AirMath.Ok(from) || !AirMath.Ok(to)) return true;
        if (ship.Meets(from, to) >= 0f) return true;
        // the deck and its edge, down to where the neck and back begin: its outline is no box, so the way through that layer is walked
        float over = from.Y - ship.At.Y, end = to.Y - ship.At.Y;
        if (MathF.Min(over, end) < 0f && MathF.Max(over, end) > Edge)
        {
            float fall = end - over, a = 0f, b = 1f;
            if (MathF.Abs(fall) > 1e-3f)
            {
                float u = Math.Clamp(-over / fall, 0f, 1f), v = Math.Clamp((Edge - over) / fall, 0f, 1f);
                (a, b) = (MathF.Min(u, v), MathF.Max(u, v));
            }
            int n = Math.Clamp((int)((to - from).Length() * (b - a) / 8f) + 1, 1, 400);
            for (int i = 0; i <= n; i++)
            {
                var p = from + (to - from) * (a + (b - a) * i / n);
                if (ship.Shape.Holds(ship.Local(p.X, p.Z))) return true;
            }
        }
        return BoxHit.First(from, to, ship.At, Quaternion.CreateFromAxisAngle(Vector3.UnitY, (float)ship.Yaw), s_under) >= 0f;
    }

    /// <summary>Whether she is in the way of a shell launched at <paramref name="launch"/> (u/s), followed until it is past her.</summary>
    public static bool StopsFall(Deck ship, Vector3 from, Vector3 launch)
    {
        if (!AirMath.Ok(from) || !AirMath.Ok(launch)) return true;
        var at = from;
        for (float t = 0.2f; t < 30f; t += 0.2f)
        {
            var next = AirMath.ShellAt(from, launch, t);
            if (Stops(ship, at, next)) return true;
            at = next;
            if (at.Y < ship.At.Y - ship.Shape.Depth || new Vector2(at.X - from.X, at.Z - from.Z).Length() > Follow) break;
        }
        return false;
    }

    /// <summary>Whether someone at this place is on her deck.</summary>
    public static bool Aboard(Deck ship, Vector3 at) => MathF.Abs(at.Y - ship.At.Y) < 15f && ship.Shape.Holds(ship.Local(at.X, at.Z));
}
