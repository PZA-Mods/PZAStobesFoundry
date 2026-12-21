// PZA's Air Combat for Meitou. Author: PZA. Licence: GPLv3 or later.
// 0.17.42: Meitou 0.33.0 (#2699) shipped EffectAnchor.AtFullResolution(), ModContext.AddTracer(), and ModContext.AddTerrainDecal()
// as public APIs, so the legacy ParticleRenderer.Prepare Harmony patch is retired completely.
namespace PZA.AirCombat.Meitou;

public static class Visuals
{
    /// <summary>What flies, set by AirFrame each frame from the snapshot.</summary>
    public static volatile Dot[] Dots = [];
}
