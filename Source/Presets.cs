using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.49 one-click presets. They set the exact speed-ups, the simulation trims and world pawn mothballing.
/// Game speed, autosave, world size (wildlife/plant density), the interface tab and the tools are not touched.
/// </summary>
public static class Presets
{
    public static readonly string[] Names = { "Vanilla-safe", "Balanced", "Maximum speed" };

    public static void Apply(BigMapPathingSettings s, int level)
    {
        // Exact speed-ups: on in every preset (same results as vanilla).
        s.fastReset = s.fastListRemove = s.fastSpawnedRemove = s.fastSpawnedSearch = s.spawnedUnordered = true;
        s.fastGas = s.freezeWaterOnly = s.fastReservations = s.fastRegionMoves = s.fastMood = s.fastWorkScans = true;
        s.fastBeauty = s.fastStorageCells = s.fastApparelPicks = s.idleIdeoSkip = s.skipEmptySaveGrids = true;
        s.prewarmPawnGraphics = s.skipEdgeClippers = s.skipFullSnow = s.skipOffscreenFlecks = s.guiTextCache = s.fewerFishShadows = s.cullCache = s.fastDistricts = s.fastPlantClusters = s.ceDeferMapGen = s.fastOverlays = s.fastGroundVisits = s.fastLazyScans = true;
        s.speedAwareHeuristic = s.terrainAwareHeuristic = s.fastNearCellSearch = s.billFastFail = true;
        s.earlyMothball = true;

        bool bal = level >= 1, max = level >= 2;
        s.wildlifeLod = bal; s.lodInterval = 4; s.lodMoving = true; s.hostileLod = bal; s.lodDowned = bal; s.adaptiveLod = bal;
        s.deepWildInterval = bal ? 60 : 15;
        s.windInterval = bal ? 10 : 1;
        s.groundWeatherFactor = bal ? 4 : 1;
        s.workSkipTicks = bal ? 600 : 0;
        s.haulRecheckInterval = bal ? 4 : 1;
        s.longTripColonist = bal;
        s.alertCheckMs = bal ? 250 : 0;
        s.plantBatch = max ? 8 : bal ? 4 : 1;
        s.herdLod = s.herdMixedSpecies = s.lonerLod = s.wanderJump = max;
        s.billStorageFirst = s.billListSearch = s.billWake = s.deepOthers = s.deepColonyAnimals = s.aggressiveMothball = max;

        FastSearch.SpeedAware = s.speedAwareHeuristic;
        FastSearch.TerrainAware = s.terrainAwareHeuristic;
        FastSearch.LongTripColonist = s.longTripColonist;
        NearCellFast.Enabled = s.fastNearCellSearch;
        s.Write();
        Messages.Message($"Big Map Pathing: {Names[level]} preset applied. Some exact options take effect after a restart.", MessageTypeDefOf.NeutralEvent, false);
    }

    /// <summary>Which preset the settings match right now (by the options presets change), or "custom".</summary>
    public static string Current(BigMapPathingSettings s)
    {
        for (int level = 0; level < 3; level++)
        {
            bool bal = level >= 1, max = level >= 2;
            if (s.wildlifeLod == bal && s.alertCheckMs == (bal ? 250 : 0) && s.plantBatch == (max ? 8 : bal ? 4 : 1)
                && s.deepWildInterval == (bal ? 60 : 15) && s.windInterval == (bal ? 10 : 1) && s.groundWeatherFactor == (bal ? 4 : 1)
                && s.workSkipTicks == (bal ? 600 : 0) && s.haulRecheckInterval == (bal ? 4 : 1) && s.longTripColonist == bal
                && s.herdLod == max && s.billWake == max && s.lonerLod == max && s.wanderJump == max && s.billStorageFirst == max && s.billListSearch == max
                && s.deepOthers == max && s.deepColonyAnimals == max && s.aggressiveMothball == max)
                return Names[level];
        }
        return "custom";
    }
}
