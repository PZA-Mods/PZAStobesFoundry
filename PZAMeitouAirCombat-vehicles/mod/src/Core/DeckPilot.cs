// Stobe's Foundry by PZA: a pilot who flies one circuit from a ship's deck by itself (2026-12-26). Author: PZA. Licence: GPLv3 or later.
// Off the catapult, round to the left, down the slanted lane into the wires. For our own test runs (a take-off and a landing in the log of a running game); it uses only what a
// player has: the aim, the throttle and the brake. No game types, no Random, no clock.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

public static class DeckPilot
{
    public enum Leg { None, Off, Out, Back, Line, Final, Done }

    /// <summary>In the ship's axes, u: the height over the deck on the way round, the slope down, where it ends on the lane (they come down some 20 u under it, short of there: wire 2 or 3).</summary>
    const float High = 1200f, Slope = 0.055f, Touch = 700f;

    /// <summary>What the pilot does now: the aim, the throttle, the brake; the leg moves on by itself.</summary>
    public static (Vector3 Aim, double Throttle, bool Brake) Fly(ref Leg leg, Deck deck, Vector3 at, Vector3 vel, double speed, bool flying, CraftSpec craft, float gear = 0)
    {
        var lane = deck.Shape.Lane;
        var me = deck.Local(at.X, at.Z);
        double stall = craft.Stall(), cruise = Math.Max(0.5 * craft.Top, 1.6 * stall);
        // the way round is as wide as the craft needs at this speed
        float wide = (float)(cruise * cruise / 7 * 10), aside = -2.5f * wide, lineup = MathF.Max(15000f, 3f * wide), near = 0.6f * wide;
        double Hold(double want) => Math.Clamp(0.45 + (want - speed) * 0.12, 0, 1);
        // towards a spot, never more than 30 degrees off the nose, and to a height over the deck
        Vector3 To(Vector2 spot, float up, float steep = 0.2f)
        {
            var to = deck.Place(spot) - at;
            double chi = Math.Atan2(to.X, to.Z), now = new Vector2(vel.X, vel.Z).Length() > 1f ? Math.Atan2(vel.X, vel.Z) : chi;
            chi = now + Math.Clamp(Flight.Wrap(chi - now), -0.52, 0.52);
            double rise = Math.Clamp((deck.At.Y + up - at.Y) / Math.Clamp(new Vector2(to.X, to.Z).Length(), 300f, 2500f), -steep, steep);
            return Vector3.Normalize(new((float)Math.Sin(chi), (float)rise, (float)Math.Cos(chi)));
        }
        var back = lane.From - lane.Way * lineup;
        var side = new Vector2(back.X + aside, back.Y);
        switch (leg)
        {
            case Leg.Off:
                if (flying && me.Y > 4000f) leg = Leg.Out;
                return (To(new(0, me.Y + 3000f), flying ? 600f : 100f), 1, false);
            case Leg.Out:
                if ((me - new Vector2(aside, 3000f)).Length() < near) leg = Leg.Back;
                return (To(new(aside, 3000f), High), Hold(cruise), false);
            case Leg.Back:
                if ((me - side).Length() < near || me.Y < side.Y) leg = Leg.Line;
                return (To(side, High), Hold(cruise), false);
            case Leg.Line:
            case Leg.Final:
            {
                float along = Vector2.Dot(me - lane.From, lane.Way), togo = Touch - along;
                if (!flying) { leg = Leg.Done; goto case Leg.Done; }
                float ahead = Math.Clamp(togo * 0.4f, 500f, 4000f), left = togo - ahead;
                if (leg == Leg.Line && togo < lineup * 0.7f) leg = Leg.Final;
                // down the slope: a point ahead on the line, as high as the slope is there
                // the wheels' height is held to the slope, not the aim alone: a slow craft hangs under its aim and met the stern (test game 2026-12-26 19:27)
                if (left < 0 || togo < 6000f)
                {
                    float off = MathF.Max(togo, 0) * Slope + deck.At.Y - (at.Y - gear), want = Math.Clamp(-Slope + off / 700f, -0.12f, 0.1f);
                    // the way it really goes lies under the nose: that much more nose
                    float rise = Math.Clamp(want + 2f * (want - vel.Y / MathF.Max(1f, vel.Length())), -0.2f, 0.3f);
                    var on = To(lane.From + lane.Way * MathF.Max(along + ahead, 1600f), 0, 0.03f);
                    return (Vector3.Normalize(on with { Y = rise }), Hold((togo > 2500f ? 1.25 : 1.2) * stall), togo < 300f);
                }
                return (To(lane.From + lane.Way * (along + ahead), left > 0 ? MathF.Min(High, left * Slope + 45f) : -40f, 0.12f), Hold((togo > 5000f ? 1.4 : 1.25) * stall), togo < 300f);
            }
            case Leg.Done: return (To(me + lane.Way * 1000f, 0), 0, true);
            default: return (default, 0, true);
        }
    }
}
