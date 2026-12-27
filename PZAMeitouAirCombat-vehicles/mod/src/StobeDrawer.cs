// Stobe's Foundry by PZA (PZA's Air Combat for Meitou). Author: PZA. Licence: GPLv3 or later.
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>
/// 0.25.0: what one Stobe looks like between the ticks. The tick gives a pose 30 times a second; this glides between them, and when he goes from one
/// thing to another (a walk to a punch) it carries the old pose and its speed over into the new one in a third of a second instead of cutting.
/// Turns, pelvis and ankles are blended; the joints are worked out after, so arms stay in their sockets and planted feet stay where they are.
/// Drawing only: the tick never sees it.
/// </summary>
public sealed class StobeDrawer
{
    readonly StobePose _from = new(), _to = new(), _want = new(), _last = new(), _lead = new(), _shown = new();
    readonly (Vector3 Pos, Quaternion Rot)[] _parts = new (Vector3, Quaternion)[15];
    readonly Vector3[] _off = new Vector3[StobePose.Turns + 3], _push = new Vector3[StobePose.Turns + 3], _speed = new Vector3[StobePose.Turns + 3];
    BehemothView _view;
    bool _any;
    int _kind;
    float _since, _gap = 1f / 30f, _cut = 1f, _cutTime = 0.3f, _breath, _calm = 1f, _stand = 1f, _dt;

    public bool FistL { get; private set; }
    public bool FistR { get; private set; }

    /// <summary>What he is doing: a new number is a new clip, so the old pose must be carried over.</summary>
    static int Kind(in BehemothView b) => b.ActionKind + (b.ActionKind == 0 && b.TakeoffU > 0f ? 100 : 0) + (b.FlightBlend > 0.05f ? 1000 : 0) + (b.ActionKind == 0 ? b.Extra * 10000 : 0);

    static Quaternion Near(Quaternion a, Quaternion b) => Quaternion.Dot(a, b) < 0f ? -b : b;

    static Vector3 Log(Quaternion q)
    {
        if (q.W < 0f) q = -q;
        var v = new Vector3(q.X, q.Y, q.Z);
        float n = v.Length();
        return n < 1e-6f ? v * 2f : v * (2f * MathF.Atan2(n, q.W) / n);
    }

    static Quaternion Exp(Vector3 v)
    {
        float a = v.Length();
        return a < 1e-6f ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(v / a, a);
    }

    static Vector3 Cap(Vector3 v, float most) => v.LengthSquared() > most * most ? Vector3.Normalize(v) * most : v;

    /// <summary>One frame: the view of the newest tick and the time since the last frame. Gives all 15 parts, in BuildParts' order.</summary>
    public (Vector3 Pos, Quaternion Rot)[] Step(in BehemothView view, float dt, bool alive = true)
    {
        dt = float.IsFinite(dt) ? Math.Clamp(dt, 0.001f, 0.08f) : 1f / 60f;
        _dt = dt;
        float s = view.Scale;
        int kind = Kind(view);
        bool fresh = !_any || !view.Equals(_view);
        if (fresh)
        {
            _from.CopyFrom(_want);
            _to.Set(view);
            bool full = Behemoths.FullClip(view.ActionKind);
            float far = 220f + (full ? 900f * s : 0f);
            if (!_any || view.Id != _view.Id || view.Scale != _view.Scale || !(Vector3.DistanceSquared(_want.At[0], _to.At[0]) <= far * far))
            {
                _from.CopyFrom(_to); _want.CopyFrom(_to); _last.CopyFrom(_to); _lead.CopyFrom(_to); _shown.CopyFrom(_to);
                Array.Clear(_speed);
                _cut = 1f;
                _gap = 1f / 30f;
            }
            else if (kind != _kind || view.ActionU < _view.ActionU - 0.02f || view.ExtraU < _view.ExtraU - 0.02f)   // a new move, or the same one over again
            {
                // carry over: how far the old pose is from the new one, and how fast it was moving
                for (int i = 0; i < StobePose.Turns; i++)
                {
                    _off[i] = Log(_last.Turn[i] * Quaternion.Conjugate(Near(_last.Turn[i], _to.Turn[i])));
                    _push[i] = Cap(_speed[i], 5f);
                }
                for (int i = 0; i < 3; i++)
                {
                    _off[StobePose.Turns + i] = _last.At[i] - _to.At[i];
                    _push[StobePose.Turns + i] = Cap(_speed[StobePose.Turns + i], 900f * s);
                }
                _cut = 0f;
                _cutTime = kind % 10000 / 1000 != _kind % 10000 / 1000 || view.Extra >= (byte)BehemothMoves.Move.IdleLook ? 0.45f : (BehemothMoves.Move)view.Extra is >= BehemothMoves.Move.HitBack and <= BehemothMoves.Move.HitRight ? 0.18f : view.ActionKind is 3 or 6 or 7 ? 0.22f : view.ActionKind == 9 ? 0.26f : 0.34f;
                _from.CopyFrom(_to);
            }
            if (_any && _since > 0f) _gap += (Math.Clamp(_since, 0.004f, 0.06f) - _gap) * 0.2f;
            _since = 0f;
            _kind = kind;
            _view = view;
            _any = true;
            (FistL, FistR) = StobePose.Fists(view);
        }
        _since += dt;
        float t = Math.Clamp(_since / MathF.Max(_gap, dt), 0f, 1f);
        _cut = MathF.Min(1f, _cut + dt / _cutTime);
        float keep = 1f - _cut * _cut * _cut * (_cut * (_cut * 6f - 15f) + 10f), carry = _cut * _cutTime * (1f - _cut) * (1f - _cut) * (1f - _cut);
        for (int i = 0; i < StobePose.Turns; i++)
        {
            _want.Turn[i] = Quaternion.Normalize(Quaternion.Slerp(_from.Turn[i], _to.Turn[i], t));
            var q = _cut < 1f ? Quaternion.Normalize(Exp(_off[i] * keep + _push[i] * carry) * _want.Turn[i]) : _want.Turn[i];
            _speed[i] = Log(q * Quaternion.Conjugate(Near(q, _last.Turn[i]))) / dt;
            _last.Turn[i] = q;
        }
        for (int i = 0; i < 3; i++)
        {
            int k = StobePose.Turns + i;
            _want.At[i] = Vector3.Lerp(_from.At[i], _to.At[i], t);
            var p = _cut < 1f ? _want.At[i] + _off[k] * keep + _push[k] * carry : _want.At[i];
            _speed[k] = (p - _last.At[i]) / dt;
            _last.At[i] = p;
        }
        // two equal lags: they round off what is left of the ticks
        float a = 1f - MathF.Exp(-(Behemoths.FullClip(view.ActionKind) ? 70f : 52f) * dt);
        for (int i = 0; i < StobePose.Turns; i++)
        {
            _lead.Turn[i] = Quaternion.Slerp(_lead.Turn[i], _last.Turn[i], a);
            _shown.Turn[i] = Quaternion.Slerp(_shown.Turn[i], _lead.Turn[i], a);
        }
        for (int i = 0; i < 3; i++)
        {
            _lead.At[i] = Vector3.Lerp(_lead.At[i], _last.At[i], a);
            _shown.At[i] = Vector3.Lerp(_shown.At[i], _lead.At[i], a);
        }
        Breathe(view, alive ? dt : 0f);
        return _parts;
    }

    /// <summary>He is never quite still: a slow breath through chest, head and arms while he stands, and his weight goes from foot to foot.</summary>
    void Breathe(in BehemothView view, float dt)
    {
        float want = view.ActionKind is 0 or Behemoths.Sitting && view.FlightBlend < 0.05f && view.Speed < 1f ? 1f : 0f;
        _calm += (want - _calm) * (1f - MathF.Exp(-2.5f * dt));
        _breath = (_breath + dt) % 1000f;
        float s = view.Scale, slow = 1f / MathF.Sqrt(Math.Clamp(s / BehemothRig.ScaleIronGiant, 0.5f, 5f)), b = _breath * slow;
        float chest = MathF.Sin(b * 1.35f) * _calm, sway = MathF.Sin(b * 0.47f) * _calm;
        var q = _shown.Turn;
        Span<Quaternion> old = stackalloc Quaternion[StobePose.Turns];
        q.CopyTo(old);
        var at = _shown.At[0];
        var left = Vector3.Transform(Vector3.UnitX, Quaternion.CreateFromAxisAngle(Vector3.UnitY, view.Yaw));
        if (_calm > 0.001f)
        {
            _shown.At[0] = at + left * (sway * 9f * s) + new Vector3(0f, chest * 1.6f * s, 0f);
            Turn(q, 0, 0f, 0f, sway * 0.010f);
            Turn(q, 1, sway * 0.018f, -chest * 0.014f, -sway * 0.014f);
            Turn(q, 2, sway * 0.05f, chest * 0.010f, 0f);
            float lag = MathF.Sin(b * 1.35f - 0.6f) * _calm;
            for (int k = 0; k < 2; k++)
            {
                float side = k == 0 ? 1f : -1f;
                Turn(q, 3 + k * 3, 0f, -lag * 0.018f, side * (0.012f * lag));
                Turn(q, 4 + k * 3, 0f, -lag * 0.034f, side * (0.012f * lag));
                Turn(q, 5 + k * 3, 0f, -lag * 0.045f, side * (0.012f * lag));
            }
        }
        _stand += (StobePose.Stands(view) - _stand) * (1f - MathF.Exp(-16f * _dt));
        _shown.Joints(s, _stand, _parts);
        old.CopyTo(q);
        _shown.At[0] = at;

        static void Turn(Quaternion[] q, int i, float yaw, float pitch, float roll) => q[i] = Quaternion.Normalize(q[i] * Quaternion.CreateFromYawPitchRoll(yaw, pitch, roll));
    }
}
