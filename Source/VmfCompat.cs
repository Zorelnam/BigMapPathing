using System.Collections.Generic;

namespace BigMapPathing;

/// <summary>
/// v0.99.10 Compatibility tab, Vehicle Map Framework (OELS.VehicleMapFramework): the hunting check speed-up (ADR-0039)
/// runs alongside its patch on the game's "best place to shoot from" search. Read from its 1.7 DLL (2026-12-10):
/// Patch_CastPositionFinder_TryFindCastPosition has one prefix and nothing else. When the shooter and the target are on
/// different maps of the same base map (one inside a vehicle), it answers with its own copy of the search
/// (CastPositionFinderOnVehicle: its own cell check and its own fields) and skips the game's; otherwise the game's
/// search runs unchanged. The speed-up only acts inside the game's cell check, which that copy never calls, so the
/// answers are the same with or without it. Only that class's prefixes are accepted; any other patch from the mod on
/// the search (or any patch on the hunting check itself) still makes the speed-up stand aside. Its self-check keeps
/// comparing with the full search including the mod's prefix.
/// </summary>
public static class VmfCompat
{
    public const string Owner = "OELS.VehicleMapFramework";
    public const string SearchPatch = "VehicleMapFramework.VMF_HarmonyPatches.Patch_CastPositionFinder_TryFindCastPosition";

    /// <summary>Called by HuntCheckFast.Apply before its stand-aside check.</summary>
    public static void Register()
    {
        if (!BigMapPathingMod.Settings.compatVmfHuntCheck) return;
        HuntCheckFast.ReviewedSearchPatches[Owner] = new HashSet<string> { SearchPatch };
    }
}
