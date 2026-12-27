// Stobe's Foundry by PZA (Meitou). Author: PZA. Licence: GPLv3 or later.
// 0.30.0: placing things from the panel's BUILD tab (Shift + B): pure rules, no game types (the fuzz checks them). The ring under the pointer is
// as big as the thing (its farthest corner from the middle, measured on the models); it faces away from the selected character (or from the
// camera) until a held click is dragged off the middle: then it faces where the pointer went.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

public enum PlaceKind : byte { Flak, Field, Howitzer, Rocket, Catapult, Trebuchet, Silo, Mine, Minefield, Bastion, TrainLoop, TunnelLoop }

public static class PlaceRule
{
    /// <summary>The mines' rows, their spacing and half their front (u).</summary>
    public const int FieldRows = 3;
    public const float FieldSpacing = 45f, FieldHalf = 110f;

    /// <summary>The ring's radius (u).</summary>
    public static float Radius(PlaceKind k) => k switch
    {
        PlaceKind.Flak => 26f, PlaceKind.Field or PlaceKind.Howitzer => 48f, PlaceKind.Rocket => 14f, PlaceKind.Catapult => 27f,
        PlaceKind.Trebuchet => 34f, PlaceKind.Silo => 58f, PlaceKind.Mine => 10f, PlaceKind.Minefield => 116f, PlaceKind.Bastion => 92f, _ => 460f,
    };

    /// <summary>
    /// How the ring lies on the ground: its slope along X and Z (rise per u, from its rim) and how far to lift it so no part of the rim is under the
    /// ground (at most LiftMost of its radius: over a cliff's edge it may dip in). 2026-12-24, first look in the game: a flat ring was half inside a hill.
    /// </summary>
    public static (float X, float Z, float Lift) Lie(Func<float, float, float> height, Vector3 at, float r)
    {
        float H(float x, float z) => height(at.X + x, at.Z + z) is var h && float.IsFinite(h) ? Math.Clamp(h, at.Y - 2f * r, at.Y + 2f * r) : at.Y;
        float sx = Math.Clamp((H(r, 0) - H(-r, 0)) / (2f * r), -SlopeMost, SlopeMost), sz = Math.Clamp((H(0, r) - H(0, -r)) / (2f * r), -SlopeMost, SlopeMost);
        float lift = 0f;
        for (int i = 0; i < 16; i++)
        {
            var (s, c) = MathF.SinCos(i * MathF.PI / 8f);
            lift = MathF.Max(lift, H(c * r, s * r) - (at.Y + sx * c * r + sz * s * r));
        }
        return (sx, sz, MathF.Min(lift, LiftMost * r));
    }

    public const float SlopeMost = 1.2f, LiftMost = 0.35f;

    /// <summary>Whether it has a front (the arrow shows, and dragging turns it).</summary>
    public static bool Turns(PlaceKind k) => k is not (PlaceKind.Mine or PlaceKind.TrainLoop or PlaceKind.TunnelLoop);

    public static bool IsGun(PlaceKind k) => k <= PlaceKind.Trebuchet;

    public static GunKind Gun(PlaceKind k) => k switch
    {
        PlaceKind.Field => GunKind.Field, PlaceKind.Howitzer => GunKind.Howitzer, PlaceKind.Rocket => GunKind.Rocket,
        PlaceKind.Catapult => GunKind.Catapult, PlaceKind.Trebuchet => GunKind.Trebuchet, _ => GunKind.Flak,
    };

    /// <summary>How far the pointer must be dragged off the middle before it turns the thing (u): a plain click, with a shaky hand, never does.</summary>
    public static float TurnFrom(PlaceKind k) => MathF.Max(12f, Radius(k) * 0.4f);

    /// <summary>The facing: <paramref name="rest"/> until the pointer, dragged from <paramref name="at"/>, is far enough off at <paramref name="to"/>.</summary>
    public static float Yaw(PlaceKind k, Vector3 at, Vector3? to, float rest)
    {
        if (!float.IsFinite(rest)) rest = 0f;
        if (!Turns(k) || to is not { } p) return rest;
        float dx = p.X - at.X, dz = p.Z - at.Z, from = TurnFrom(k);
        return float.IsFinite(dx) && float.IsFinite(dz) && dx * dx + dz * dz >= from * from ? MathF.Atan2(dx, dz) : rest;
    }

    /// <summary>A minefield's front line, left end then right end, so that the field's middle is at <paramref name="at"/> and its rows go away along
    /// <paramref name="yaw"/> (ChargeRules.Minefield lays them on the left of from -> to).</summary>
    public static (Vector3 From, Vector3 To) Field(Vector3 at, float yaw)
    {
        var (s, c) = MathF.SinCos(yaw);
        var near = at - new Vector3(s, 0, c) * ((FieldRows - 1) * ChargeRules.MineSpacing(FieldSpacing) * 0.75f * 0.5f);
        var right = new Vector3(c, 0, -s) * FieldHalf;
        return (near - right, near + right);
    }
}
