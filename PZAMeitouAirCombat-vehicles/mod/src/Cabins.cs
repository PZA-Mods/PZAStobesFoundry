// Stobe's Foundry by PZA: cockpits seen from the seat, as data any craft can be given (2026-12-26). Author: PZA. Licence: GPLv3 or later.
// User 2026-12-26: a first-person seat view for the SF51 first, the others later. The parts are PZA's (handoff assets\aircombat\planes-2026-12-25\kenshi\sf51_cockpit,
// figures from its cockpit.json), in the craft model's own axes (nose +Z, +Y up, left +X). A new cockpit: its own walls and frame; dials, needle, stick and lever can be shared.
using System.Numerics;
using PZA.MeitouUi;

namespace PZA.AirCombat.Meitou;

public enum DialOf : byte { Speed, Height, Throttle, Ammo, Hull }

/// <summary>One dial: what it shows, its face, where that lies, its needle's hub and length, and the value at its last mark (km/h, m, %).</summary>
public sealed record Dial(DialOf Shows, string Mesh, Vector3 Face, Vector3 Hub, float Radius, float Most);

/// <summary>A craft's inside: the hull mesh swapped for one that leaves the seat's view free, the walls and frame, the eye, the panel's lean (rad), the dials and the
/// stick's and the throttle lever's hinges.</summary>
public sealed record Cabin(string Hull, string OpenHull, string Mesh, Vector3 Eye, float Lean, Dial[] Dials, Vector3 Stick, Vector3 Lever)
{
    /// <summary>The seat's picture: how far below the aim it looks, so the whole board shows, and its height (rad): as in the user's cockpit photo (12 and 66 degrees).</summary>
    public const float Down = 12f * MathF.PI / 180, Lens = 66f * MathF.PI / 180;
    public const string NeedleMesh = "pza_cockpit_needle.mesh", StickMesh = "pza_cockpit_stick.mesh", LeverMesh = "pza_cockpit_throttle.mesh";
    /// <summary>A needle from the first to the last mark, and how far the stick and the lever go each way (rad).</summary>
    public const float From = 135f * MathF.PI / 180, To = -From, StickAway = 12f * MathF.PI / 180, LeverAway = 28f * MathF.PI / 180;
    /// <summary>Where the hands hold: up the stick from its hinge, up the lever from its own.</summary>
    const float StickGrip = 7.0f, LeverGrip = 2.1f;
    /// <summary>Where the walls' mesh lies in the craft model.</summary>
    public Vector3 Shift { get; init; }
    /// <summary>The map scope's middle, radius (u) and lean (rad); null: it has none. It hangs before the hull dial, whose reading then runs round its rim.</summary>
    public (Vector3 At, float Radius, float Lean)? Scope { get; init; }

    /// <summary>The same inside in another craft: every place moved by <paramref name="by"/>, with that craft's own hulls and eye.</summary>
    public Cabin In(string hull, string openHull, Vector3 by, Vector3 eye) => this with
    {
        Hull = hull, OpenHull = openHull, Eye = eye, Scope = null, Shift = Shift + by, Stick = Stick + by, Lever = Lever + by,
        Dials = [.. Dials.Select(d => d with { Face = d.Face + by, Hub = d.Hub + by })],
    };

    /// <summary>A panel piece's axes: x the pilot's right, y up the face, z out of it toward the pilot.</summary>
    Matrix4x4 Panel(Vector3 at)
    {
        float c = MathF.Cos(Lean), s = MathF.Sin(Lean);
        return new(-1, 0, 0, 0, 0, c, s, 0, 0, s, -c, 0, at.X, at.Y, at.Z, 1);
    }
    public Matrix4x4 FaceAt(Dial d) => Panel(d.Face);
    public Matrix4x4 NeedleAt(Dial d, float value) => Matrix4x4.CreateScale(d.Radius) * Matrix4x4.CreateRotationZ(SeatRule.Needle(value, d.Most, From, To)) * Panel(d.Hub);
    /// <summary>The stick, pushed ahead and to the right by -1 to 1.</summary>
    public Matrix4x4 StickAt(float ahead, float right) => Matrix4x4.CreateRotationX(Side(ahead) * StickAway) * Matrix4x4.CreateRotationZ(Side(right) * StickAway) * Matrix4x4.CreateTranslation(Stick);
    public Matrix4x4 LeverAt(float throttle) => Matrix4x4.CreateRotationX((2 * Side(throttle) - 1) * LeverAway) * Matrix4x4.CreateTranslation(Lever);
    public Vector3 StickHold(float ahead, float right) => Vector3.Transform(new Vector3(0, StickGrip, 0), StickAt(ahead, right));
    public Vector3 LeverHold(float throttle) => Vector3.Transform(new Vector3(0, LeverGrip, 0), LeverAt(throttle));
    static float Side(float v) => float.IsFinite(v) ? Math.Clamp(v, -1f, 1f) : 0f;

    /// <summary>What a dial shows for a craft.</summary>
    public static float Reading(DialOf shows, PlaneView p, GunSet guns) => shows switch
    {
        DialOf.Speed => p.Speed * 3.6f, DialOf.Height => p.Above, DialOf.Throttle => p.Throttle * 100,
        DialOf.Ammo => p.Rearm > 0 ? 0 : 100f * p.Rounds / Math.Max(1, guns.Rounds * guns.Muzzles.Length), _ => p.HealthFull > 0 ? 100 * p.Health / p.HealthFull : 0,
    };

    public static readonly Cabin Sf51 = new("pza_bonedog_old_fuselage.mesh", "pza_bonedog_old_fuselage_seat.mesh", "pza_sf51_cockpit.mesh", new(0, 24.8f, -6.4f), 0.1587f,
    [
        new(DialOf.Speed, "pza_cockpit_dial_speed.mesh", new(1, 22.332f, 1.121f), new(1, 22.344f, 1.047f), 0.8f, 900),
        new(DialOf.Height, "pza_cockpit_dial_height.mesh", new(-1, 22.332f, 1.121f), new(-1, 22.344f, 1.047f), 0.8f, 3000),
        new(DialOf.Throttle, "pza_cockpit_dial_throttle.mesh", new(1.56f, 20.702f, 0.86f), new(1.56f, 20.714f, 0.786f), 0.6f, 100),
        new(DialOf.Ammo, "pza_cockpit_dial_ammo.mesh", new(-1.56f, 20.702f, 0.86f), new(-1.56f, 20.714f, 0.786f), 0.6f, 100),
        new(DialOf.Hull, "pza_cockpit_dial_hull.mesh", new(0, 20.802f, 0.876f), new(0, 20.814f, 0.802f), 0.6f, 100),
    ], new(0, 11.85f, -3), new(4.45f, 19.02f, -1.5f))
    { Scope = (new(0, 20.04f, 0.3f), 0.97f, 0.42f) };   // 2026-12-28, the user: "I don't think THAT plane would have it in the cockpit but... ok just for poc"

    /// <summary>The Blood Spider's: the SF51's inside behind her own window frame. The eye is 16 cm higher than in the model's notes: her big nose hides less of what is ahead.</summary>
    public static readonly Cabin Sf4 = Sf51.In("pza_blood_spider_fuselage.mesh", "pza_blood_spider_fuselage_seat.mesh", new(0, 2.8f, -8), new(0, 29.2f, -14.4f));
}

/// <summary>What is shown of a cabin from frame to frame: the needles and the stick follow, they do not jump. Host thread.</summary>
public sealed class CabinShow
{
    readonly float[] _shown = [.. Enumerable.Repeat(float.NaN, 5)];
    float _ahead, _right;
    public (float Ahead, float Right) Stick => (_ahead, _right);

    public void Step(PlaneView p, GunSet guns, Vector2 stick, float dt)
    {
        for (int i = 0; i < _shown.Length; i++) _shown[i] = SeatRule.Settle(_shown[i], Cabin.Reading((DialOf)i, p, guns), dt);
        (_ahead, _right) = (SeatRule.Settle(_ahead, stick.Y, dt), SeatRule.Settle(_right, stick.X, dt));
    }

    /// <summary>The cabin's pieces, in the craft model's axes.</summary>
    /// <param name="scope">The map scope hangs before the hull dial: that one is not drawn.</param>
    public IEnumerable<(string Mesh, Matrix4x4 At)> Pieces(Cabin c, float throttle, bool scope = false)
    {
        yield return (c.Mesh, Matrix4x4.CreateTranslation(c.Shift));
        foreach (var d in c.Dials)
        {
            // the list never changes (PlaneLook): what is not to be seen is drawn too small to see
            var size = Matrix4x4.CreateScale(scope && d.Shows == DialOf.Hull ? PlaneLook.Hidden : 1f);
            yield return (d.Mesh, size * c.FaceAt(d));
            yield return (Cabin.NeedleMesh, size * c.NeedleAt(d, _shown[(int)d.Shows]));
        }
        yield return (Cabin.StickMesh, c.StickAt(_ahead, _right));
        yield return (Cabin.LeverMesh, c.LeverAt(throttle));
    }
}
