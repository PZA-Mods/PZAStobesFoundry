// Stobe's Foundry by PZA: Living Robot Eyes for Stobe / Behemoths.
// Author: PZA. Licence: GPLv3 or later.
// Credit: Robotic optic breathing, ballistic saccade/gaze dynamics, and shutter-blink model adapted from
// TimeLight Living Eyes (v0.4.5, SkeletonOptics.glsl & LivingEyesMath.cs) by pizzy00 (GPL-3.0-or-later):
// https://github.com/pizzy00/timelight-living-eyes
using System.Numerics;

namespace PZA.AirCombat.Meitou;

/// <summary>
/// Per-Behemoth living robot eye controller (host frame only):
/// - Organic idle breathing luminance (adapted from TimeLight Living Eyes SkeletonOptics.glsl)
/// - Crisp robotic shutter blinks &amp; occasional double-blinks (pauses during combat overdrive / lasers)
/// - Ballistic saccades &amp; binocular gaze shift (subtly darts/scans while idle, locks onto targets/camera)
/// - Dynamic Iron Giant mood palette:
///     1.0 = Warm sentinel amber-gold (calm / idle / walking)
///     2.0 = Electric cyan-blue (flight thrusters / alert / palm rockets)
///     3.0 = Searing crimson-red (MIRV strike / nuclear laser / low HP battle overdrive)
/// </summary>
sealed class BehemothEyes
{
    sealed class State
    {
        public uint Rng;
        public float BlinkTimer = 3.2f;
        public float BlinkAge = -1f;
        public bool DoubleBlink;
        public float SaccadeTimer = 1.4f;
        public Vector2 Gaze, GazeTarget, GazeVel;
        public float VoiceFlare;
    }

    readonly Dictionary<int, State> _states = [];
    double _lastNow = double.NaN;

    public readonly record struct Output(Vector3 LocalOffsetL, Vector3 LocalOffsetR, float Intensity, float Mode, float RadiusScale);

    /// <summary>Triggers a brief voice-reactive optic flare (e.g. when Stobe roars / plays wow.wav).</summary>
    public void PulseVoice(int behemothId = 0)
    {
        foreach (var (id, st) in _states)
            if (behemothId == 0 || id == behemothId) st.VoiceFlare = 1.0f;
    }

    /// <summary>0.28.0: how much of his light is on (eyes and core): it stutters out as he powers down or dies, and stutters back as he wakes.</summary>
    public static float Power(in BehemothView b, double now)
    {
        float t = (float)(now % 1000.0), stutter = MathF.Sin(t * 31f + b.Id) + MathF.Sin(t * 53f) * 0.7f > 0f ? 1f : 0.15f;
        float u = b.ActionU;
        float Gone(float from, float to) => Math.Clamp((u - from) / (to - from), 0f, 1f);
        return b.ActionKind switch
        {
            Behemoths.PowerOff => 0f,
            Behemoths.PowerDown => b.ActionU < 0.18f ? stutter : (1f - Gone(0.18f, 0.72f)) * (0.55f + 0.25f * stutter),
            Behemoths.WakeUp => b.ActionU < 0.10f ? 0f : b.ActionU < 0.30f ? stutter * (0.3f + 0.7f * Gone(0.10f, 0.30f)) : 1f,
            Behemoths.Crash => 0.4f + 0.6f * stutter,
            Behemoths.Fall => b.ActionU < 0.66f ? 1f : (1f - 0.8f * Gone(0.66f, 0.95f)) * (0.4f + 0.6f * stutter),
            _ => 1f,
        };
    }

    public Output Step(BehemothView b, Vector3 headPos, Quaternion headRot, Vector3 lookPoint, double now)
    {
        float dt = double.IsNaN(_lastNow) ? 0.016f : (float)Math.Clamp(now - _lastNow, 0.001, 0.1);
        _lastNow = now;

        if (!_states.TryGetValue(b.Id, out var st))
            _states[b.Id] = st = new State { Rng = (uint)(b.Id * 2654435761u ^ 0x517cc1b7u) };

        bool lowHp = b.MaxHp > 0f && b.Hp < b.MaxHp * 0.35f;
        bool battleMode = b.Team != 0 || b.LaserActive || b.ActionKind is 4 or 5 || lowHp;
        bool alertMode = !battleMode && (b.Autonomous || b.ThrustersOn || b.ActionKind is 1 or 2 or 3 or 6 or 7);

        // 1. Robotic shutter blink (140 ms fast aperture close/open, pauses in battle overdrive)
        float open = 1f;
        if (battleMode)
        {
            st.BlinkAge = -1f;
        }
        else if (st.BlinkAge >= 0f)
        {
            st.BlinkAge += dt;
            const float dur = 0.15f;
            float u = st.BlinkAge / dur;
            if (u >= 1f)
            {
                if (st.DoubleBlink) { st.DoubleBlink = false; st.BlinkAge = 0f; }
                else { st.BlinkAge = -1f; st.BlinkTimer = 3.5f + Next01(ref st.Rng) * 5.2f; }
            }
            else
            {
                // Sharp shutter dip: closes fast, opens slightly slower
                float s = u < 0.42f ? (u / 0.42f) : (1f - (u - 0.42f) / 0.58f);
                open = 1f - 0.94f * (s * s);
            }
        }
        else
        {
            st.BlinkTimer -= dt;
            if (st.BlinkTimer <= 0f)
            {
                st.BlinkAge = 0f;
                st.DoubleBlink = Next01(ref st.Rng) < 0.22f;
            }
        }

        // 2. Ballistic saccade + target gaze (spring-damped optical lens shift within the socket)
        st.SaccadeTimer -= dt;
        if (battleMode && AirMath.Ok(b.LaserEnd))
        {
            st.GazeTarget = ProjectLocalGaze(headPos, headRot, b.LaserEnd);
        }
        else if (AirMath.Ok(lookPoint) && Vector3.DistanceSquared(headPos, lookPoint) < 600f * 600f)
        {
            st.GazeTarget = ProjectLocalGaze(headPos, headRot, lookPoint);
        }
        else if (st.SaccadeTimer <= 0f)
        {
            st.SaccadeTimer = 0.9f + Next01(ref st.Rng) * 2.6f;
            st.GazeTarget = new Vector2((Next01(ref st.Rng) * 2f - 1f) * 3.8f, (Next01(ref st.Rng) * 2f - 1f) * 2.2f);
        }

        // Critically damped ballistic saccade spring (omega ~ 22 rad/s)
        const float omega = 22f;
        var acc = (st.GazeTarget - st.Gaze) * (omega * omega) - st.GazeVel * (2f * omega);
        st.GazeVel += acc * dt;
        st.Gaze += st.GazeVel * dt;
        st.Gaze = new Vector2(Math.Clamp(st.Gaze.X, -2.8f, 2.8f), Math.Clamp(st.Gaze.Y, -2.0f, 2.0f));

        // 3. Organic breathing + voice flare luminance (tuned for both bright noon desert HDR and night!)
        if (st.VoiceFlare > 0f) st.VoiceFlare = MathF.Max(0f, st.VoiceFlare - dt * 0.85f);
        float breathe = 0.5f + 0.5f * MathF.Sin((float)now * (battleMode ? 8.5f : alertMode ? 4.2f : 1.85f) + b.Id * 2.1f);
        float basePower = battleMode
            ? (4.2f + 1.8f * breathe + (b.LaserActive ? 2.4f * b.LaserPower : 0f))
            : alertMode
                ? (3.1f + 0.9f * breathe)
                : (2.4f + 0.8f * breathe);
        float intensity = (basePower + st.VoiceFlare * 2.5f) * open;
        float mode = battleMode ? 3f : alertMode ? 2f : 1f;
        float radScale = (0.94f + 0.12f * breathe + 0.22f * st.VoiceFlare) * (0.40f + 0.60f * open);

        var off = new Vector3(st.Gaze.X, st.Gaze.Y, 1.8f);
        return new Output(off, off, intensity, mode, radScale);
    }

    public void Prune(BehemothView[] live)
    {
        if (_states.Count == 0) return;
        foreach (int id in _states.Keys.Where(k => !live.Any(b => b.Id == k)).ToArray())
            _states.Remove(id);
    }

    static Vector2 ProjectLocalGaze(Vector3 headPos, Quaternion headRot, Vector3 worldTarget)
    {
        var inv = Quaternion.Inverse(headRot);
        var local = Vector3.Transform(worldTarget - headPos, inv);
        if (local.Z < 5f) return Vector2.Zero;
        float gx = Math.Clamp(local.X / local.Z * 7.5f, -4.2f, 4.2f);
        float gy = Math.Clamp(local.Y / local.Z * 5.0f, -2.5f, 2.5f);
        return new Vector2(gx, gy);
    }

    static float Next01(ref uint x)
    {
        x ^= x << 13; x ^= x >> 17; x ^= x << 5;
        return (x & 0xFFFFFFu) / (float)0x1000000u;
    }
}
