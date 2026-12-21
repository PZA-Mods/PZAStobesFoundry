// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// Free aim (0.5, 2026-12-05): the ground point under the mouse pointer. Meitou's mod frame gives the camera and a projection of world
// points onto the screen (ModFrame.Project), not the reverse, so the point is found by solving Project(x, h, z) = pointer on the ground's
// plane at height h: Gauss-Newton with a finite-difference Jacobian, started at the camera's target. Pure (no game types; the fuzz checks it
// against a pinhole camera of random eye, target, lens and screen).
using System.Numerics;

namespace PZA.AirCombat.Meitou;

public static class GroundAim
{
    /// <summary>Steps of the solve and how near the pointer (pixels) counts as found: half a pixel (a tenth is past a float's reach out at
    /// 80,000 u with the camera close: its step there is 0.008 u, up to 0.6 px; fuzz aim.ground, 2026-12-05).</summary>
    public const int MaxSteps = 48;
    public const float Within = 0.5f;

    /// <summary>
    /// The point at height <paramref name="h"/> that <paramref name="project"/> puts under <paramref name="pointer"/> (screen pixels), or null
    /// when there is none in front of the camera (the pointer above the horizon), the inputs are not finite, or the solve does not settle.
    /// <paramref name="eye"/> and <paramref name="target"/> are the camera's; the search starts at the target and never goes past 40 times its
    /// distance from the eye.
    /// </summary>
    public static Vector3? Under(Func<Vector3, Vector2?> project, Vector3 eye, Vector3 target, Vector2 pointer, float h)
    {
        if (!AirMath.Ok(eye) || !AirMath.Ok(target) || !float.IsFinite(pointer.X) || !float.IsFinite(pointer.Y) || !float.IsFinite(h)) return null;
        float span = Vector3.Distance(eye, target);
        if (!(span > 1e-3f)) return null;
        float reach = 40 * span, d = 0.01f * span;
        var p = new Vector2(target.X, target.Z);
        var origin = p;
        for (int i = 0; i < MaxSteps; i++)
        {
            if (project(new Vector3(p.X, h, p.Y)) is not { } s || !float.IsFinite(s.X) || !float.IsFinite(s.Y)) return null;
            var f = s - pointer;
            if (f.Length() <= Within) return new Vector3(p.X, h, p.Y);
            if (project(new Vector3(p.X + d, h, p.Y)) is not { } sx || project(new Vector3(p.X, h, p.Y + d)) is not { } sz) return null;
            // J = [dS/dx dS/dz]; solve J step = -f
            var jx = (sx - s) / d;
            var jz = (sz - s) / d;
            float det = jx.X * jz.Y - jz.X * jx.Y;
            if (!(MathF.Abs(det) > 1e-12f)) return null;
            var step = new Vector2((-f.X * jz.Y + f.Y * jz.X) / det, (-jx.X * f.Y + jx.Y * f.X) / det);
            // never more than half the camera's distance a step (the projection bends near the horizon)
            float len = step.Length();
            if (!float.IsFinite(len)) return null;
            if (len > 0.5f * span) step *= 0.5f * span / len;
            p += step;
            if (Vector2.Distance(p, origin) > reach) return null;
        }
        return null;
    }
}
