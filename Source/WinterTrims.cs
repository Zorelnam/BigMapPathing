using System;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.21 winter trims.
///
/// 1. Snowfall on full cells. SteadyEnvironmentEffects.AddFallenSnowAt samples a 5-octave Perlin
///    noise for every outdoor cell it visits while it snows, then calls SnowGrid.AddDepth, which
///    does nothing when the cell is already at full depth (>= 0.999) and the amount is positive.
///    The amount is always positive (noise mapped to [0.5, 1] times the snow rate), so on full
///    cells we skip the noise too. Same result, exactly.
///
/// 2. Off-screen particles. FleckManager.CreateFleck makes purely visual particles (breath puffs,
///    heat glow, dust, snow and terrain puffs, sparks). Most vanilla callers already check that the
///    spot is on screen; some don't. Particles are skipped when their map isn't the one being
///    viewed or the spot is more than 10 cells outside the camera view. Particles already alive
///    keep running, so panning the camera only ever misses new short-lived puffs off-screen.
/// </summary>
public static class WinterTrims
{
    public static long SnowSkips, FleckSkips;
    private static AccessTools.FieldRef<SteadyEnvironmentEffects, Map>? steadyMap;
    private static AccessTools.FieldRef<FleckManager, Map>? fleckMap;

    public static void Apply(Harmony h)
    {
        steadyMap = AccessTools.FieldRefAccess<SteadyEnvironmentEffects, Map>("map");
        snowNoise = AccessTools.FieldRefAccess<SteadyEnvironmentEffects, Verse.Noise.ModuleBase>("snowNoise");
        canHaveSnow = AccessTools.MethodDelegate<Func<SnowGrid, int, bool>>(AccessTools.Method(typeof(SnowGrid), "CanHaveSnow"));
        h.Patch(AccessTools.Method(typeof(SteadyEnvironmentEffects), "AddFallenSnowAt"),
            prefix: new HarmonyMethod(typeof(WinterTrims), nameof(FallenSnow_Prefix)));
    }

    public static void ApplyFlecks(Harmony h)
    {
        fleckMap = AccessTools.FieldRefAccess<FleckManager, Map>("parent");
        h.Patch(AccessTools.Method(typeof(FleckManager), nameof(FleckManager.CreateFleck)),
            prefix: new HarmonyMethod(typeof(WinterTrims), nameof(CreateFleck_Prefix)));
    }

    private static AccessTools.FieldRef<SteadyEnvironmentEffects, Verse.Noise.ModuleBase>? snowNoise;
    private static Func<SnowGrid, int, bool>? canHaveSnow;

    public static bool FallenSnow_Prefix(SteadyEnvironmentEffects __instance, IntVec3 c, float baseAmount, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!BigMapPathingMod.Settings.skipFullSnow || baseAmount <= 0f || steadyMap == null) return true;
        Map map = steadyMap(__instance);
        if (map?.snowGrid == null) return true;
        // v1.0.27 (audit D20 and more, 1.7 checked): skip only when the game's call would change nothing. Below 1.0 it
        // still tops the cell up to 1.0 (with a Rand draw in the mesh check); on a cell that can't hold snow it zeroes
        // it; and its first call makes the noise with a Rand draw. The old 0.999 test skipped all three.
        if (snowNoise!(__instance) != null && map.snowGrid.GetDepth(c) >= 1f && canHaveSnow!(map.snowGrid, map.cellIndices.CellToIndex(c)))
        {
            SnowSkips++;
            return false;
        }
        return true;
    }

    public static bool CreateFleck_Prefix(FleckManager __instance, FleckCreationData fleckData, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!BigMapPathingMod.Settings.skipOffscreenFlecks || fleckMap == null || !UnityData.IsInMainThread) return true;
        Map map = fleckMap(__instance);
        if (map == null) return true;
        if (map != Find.CurrentMap || WorldRendererUtility.WorldSelected)
        {
            FleckSkips++;
            return false;
        }
        IntVec3 c = fleckData.spawnPosition.ToIntVec3();
        if (!Find.CameraDriver.CurrentViewRect.ExpandedBy(10).Contains(c))
        {
            FleckSkips++;
            return false;
        }
        return true;
    }
}
