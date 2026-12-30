// Stobe's Foundry by PZA. Author: PZA. Licence: GPLv3 or later.
using System.Numerics;
using Meitou.Modding;

namespace PZA.AirCombat.Meitou;

static class GroundDust
{
    /// <summary>0.49.4: the ground's own dust effect at a point, else the plain one. Meitou's GroundEffect throws where there is no picture or
    /// no sound (a server, a headless run): every footstep and blast then broke the frame, and VehicleFramework switched our blast hook off.</summary>
    public static string At(ModContext context, Vector3 at)
    {
        try { return context.GroundEffect(at) ?? "Dustkick01"; }
        catch (NullReferenceException e)
        {
            Log.Exception("ground_dust", e);
            return "Dustkick01";
        }
    }
}
