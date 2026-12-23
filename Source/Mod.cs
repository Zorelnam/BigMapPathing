using System.Linq;
using System.Collections.Generic;
using RimWorld;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace BigMapPathing;

public class BigMapPathingSettings : ModSettings
{
    /// <summary>v1.0.23: a shallow copy (for comparing presets without touching the real settings).</summary>
    public BigMapPathingSettings Copy() => (BigMapPathingSettings)MemberwiseClone();

    // v0.81: a fresh install starts exactly as the Vanilla-safe preset (field values below). The defaults given to
    // Scribe_Values in ExposeData are the OLD defaults on purpose: the game doesn't write a value equal to its default,
    // so an existing settings file without a key means "the old default" and must keep reading as that.
    // Exact optimizations
    public bool fastReset = true;
    public bool smallPathBuffers = true; // v0.99.11 exact (ADR-0043)
    public bool fastListRemove = true;
    public bool fastSpawnedRemove = true;
    public bool fastSpawnedSearch = true;
    public bool spawnedUnordered = true;
    public int slowPathMs = 0;
    public bool speedAwareHeuristic = true;
    public bool terrainAwareHeuristic = true;
    public bool longTripColonist = false;
    public bool fastGas = true;

    // Wildlife LOD
    public bool wildlifeLod = false;
    public int lodInterval = 4;
    public bool lodMoving = true;
    public int deepWildInterval = 15;

    // Map systems (v0.8)
    public bool fastWind = true; // v1.0.58 (ADR-0091): plant sway once per frame (was windInterval, a trim)
    public int groundWeatherFactor = 1;
    public bool freezeWaterOnly = true;
    public bool fewerFishShadows = true;

    // World size (v0.8)
    public int wildlifePct = 100;
    public int plantPct = 100;
    public bool thinExistingPlants = false;
    public bool plantEdgeFirst = true;
    public int thinPerTick = 4;
    public int corpseCleanupDays = 0;
    public bool aggressiveMothball = false;
    public bool earlyMothball = true;
    public bool worldTurns = true; // v1.0.60 (ADR-0096) factions, places on the world map and the dead take turns
    public bool prewarmPawnGraphics = true;
    public int superfastMultiplier = 6;
    public int ultrafastMultiplier = 15;
    public bool neverSlowDown = false;
    public bool deepOthers = false;
    public bool deepColonyAnimals = false;
    public bool fastReservations = true;
    public bool fastRegionMoves = true;
    public bool fastNearCellSearch = true;
    public bool hostileLod = false;
    public bool lodDowned = false;
    public bool adaptiveLod = false;
    public int autosaveRealMinutes = 10;
    public bool fastApparelPicks = true;
    public bool idleIdeoSkip = true;
    public bool skipEmptySaveGrids = true; // Combat Extended grids (muzzle flashes, danger)
    public bool compatExosuitGantry = true; // v1.0.52: Exosuit Framework gantry work searches
    public bool skipEmptySaveGridsVge = true; // v0.81: Vanilla Gravship Expanded grid, split from the above
    public bool gcTuneApplied = false; // v0.30: remembers that the GC tuning button was used
    public Dictionary<string, int>? compatModes = new(); // v0.87: Compatibility-tab patch modes (missing = Auto) // v0.83: its size per heap (16/32/64/128)
    public bool profileThings = false;
    public bool profileLookups = false; // v1.0.0 lookup counter (spec/plan-fast-lookups.md)
    public bool profileSpikes = false;
    public bool fastBeauty = true;
    public bool fastStorageCells = true;
    public bool fastMood = true;
    public bool fastWorkScans = true;
    public bool guiTextCache = true;
    public bool skipEdgeClippers = true;
    public bool fastPlantClusters = true; // v0.58; v0.59.2 faster scan + lower-order memo, on again
    public bool fastDistricts = true; // v0.59
    public bool ceDeferMapGen = true; // v0.60
    public bool fastOverlays = true; // v0.61
    public bool fastGroundVisits = true; // v0.62
    public bool fastLazyScans = true; // v0.63
    public bool cameraFeatures = true; // v1.0.0 master switch for every camera change (own tab)
    public int zoomOutMax = 80, zoomInMin = 3; // v0.64 camera; defaults 80 / 3 since v0.77.1 (vanilla 60 / 11)
    public bool pawnMarkers = false, markersReplacePawns = true, zoomHideLabels = false;
    public int markerZoom = 40, markerSize = 14, labelHideZoom = 45;
    public int labelShowZoom = 0; // v1.0.0 stack counts and bed owners up to this zoom (0 = vanilla: closest zoom only)
    public int sectionsPerFrame = 0; // v0.65
    public bool fastSectionScan = true, offscreenFacing = false; // v0.69
    public bool fastMapDraw = true; // v0.70
    public bool fastDrawOrder = true, keepMapPieces = true, keepCorpses; // v1.0.59 (ADR-0094); the map pieces in every preset since v1.0.63
    public bool selfChecks = true; // v0.71
    public bool fastThingCull = true, billPrecheck = true; // v0.72
    public bool watchUnknownHooks = true; // v0.78
    // v0.84: small exact checks, quest pick, turret and prisoner trims, Combat Extended stage 1
    public bool fastDeepDrill = true, fastRepairList = true, fastFireStart = true, fastQuestPick = true;
    public bool fastItemAccess = true; // v0.96.1
    public bool fastHaveBuilding = true; // v1.0.58 (ADR-0091)
    public bool fastDrugCheck = true; // v1.0.60
    public bool workScanFilter = true; // v0.99.0
    public bool fastHuntCheck = true; // v0.99.7
    public bool fastMerge = true; // v1.0.5 stack merging: partial-stack list first (exact)
    public bool fastMoodTotal = true; // v1.0.6 mood total: each thought worked out once (exact)
    public bool fastWealthPrices = true; // v1.0.20 wealth recount: base prices worked out once per recount (exact)
    public bool fastHeldPawns = true; // v1.0.13 pawns held in containers walked again only after a change (exact; replaces v1.0.10 fastGoodwillPawns)
    public bool compatCeLoadoutReuse = true; // v1.0.7 Compatibility (Combat Extended): loadout check once per job choice
    public bool compatSbcWorkScan = true; // v0.99.5 exact (Compatibility tab, Simple Baby Carry)
    public bool compatVmfHuntCheck = true; // v0.99.10 exact (Compatibility tab, Vehicle Map Framework)
    public bool compatVmfCamera = true; // v1.0.0 (Compatibility tab, Vehicle Map Framework): wider zoom alongside its camera patch
    public bool compatLfsBar = false; // v1.0.60 (ADR-0098)
    public bool compatDroneStations = true; // v1.0.60 (ADR-0097) trim on Auto
    public bool compatDaRocks = true; // v0.99.0 trim; v0.99.1 on by default with Auto (player's choice, ADR-0038)
    public bool fastConnectivity = true; // v0.88
    public bool fastStarvingScan = true, starvingScanMemo = false; public int starvingScanMemoTicks = 2500; // v0.89
    public bool starvingScanShareHerd = false; // v0.90
    public bool fastStarvingNearest = true, starvingScanShareFind = false; // v0.91
    public bool fastStarvingDiet = true; // v0.92
    public bool fastFuelSearch = true; // v0.92.1
    public bool fastReqApparel = true, fastPawnListGen = true; // v0.94
    public bool refuelWake = false; public int refuelWakeTicks = 2500; // v0.93
    public bool turretIdleScan = false, lodPrisoners = false, ceTurretIdleBeat = false, ceAmmoProjectile = true;
    public bool ceLightingStamp = true, ceRayCastSuppression = true; // v0.97 (ADR-0034)
    public int turretIdleTicks = 60;
    public bool compatDbhSewage = true; // v0.79 Compatibility: Dubs Bad Hygiene
    public bool compatBillsIgnoreRadius = false; // v0.94.5 Compatibility (True Levels): bill early give-up counts ingredients regardless of the search radius
    public bool compatBillsAllMaps = false; // v0.94.5 Compatibility (Vehicle Map Framework): bill early give-up counts ingredients on every map
    public bool profileWorkGivers = false; // v0.61
    public bool modCost = false; // v0.61
    public int workSkipKeyedTicks = 0; // v0.61
    public int workShareTicks = 0; // v1.0.60 (ADR-0097): colonists share "nothing there"
    public int bedCheckTicks = 1, moodTurns = 1; // v1.0.60 (ADR-0097)
    public int keepPeopleMs = 0; // v1.0.60 (ADR-0099): people drawn anew every N ms (0 = in every picture)
    public bool billFastFail = true, billWake = false; // v0.55
    public bool profileMapGen = false; // v0.54
    public bool skipFullSnow = true;
    public bool skipOffscreenFlecks = true;
    public int workSkipTicks = 0;

    // Profiling
    public bool writeStats = false;
    public bool writeSpeed = false; // v0.35: speed.csv on its own switch
    public bool profilePlants = false;
    public bool profilePawns = false;
    public bool profileUi = false;
    public bool profileStoryteller = false; // v0.83: storyteller.csv
    public int storytellerSpikeMs = 200;
    public int testDefenders = 20, testRaidPoints = 5000, testBattleSeconds = 300; // v0.95 automated battle test
    public bool profileMap = false;
    public bool profileStats = false;
    public bool profileDetail = false;
    public int detailTarget = 0; // v0.29: 0 colonists, 1 hostiles, 2 all other pawns; v1.0.34: 3 colony mechanoids
    public int settingsVersion = 6; // v1.0.23 (audit A1): a fresh install starts current; the Scribe default stays 0 so old files still migrate
    public bool profileWorld = false;
    public bool profileFrame = false;
    public bool profileCombat = false;
    public int hitchMs = 0;
    public bool pathHeatmaps = false;
    public bool profileEvents = false;
    public bool profileDiag = false;
    public int haulRecheckInterval = 1;
    public int meditateCheckTicks = 1; // v1.0.44 (ADR-0078) trim: meditation's stop check every N ticks

    // Off-screen nature in groups (v0.38, experimental, off by default)
    public bool herdLod = false;
    public bool wanderJump = false;
    public bool billStorageFirst = false, billListSearch = false; // v0.56 (storage first replaces v0.42 storage only)
    public int alertCheckMs = 0;
    public int barPictureMs = 0; // v1.0.34 (audit K6): colonist bar drawn into a picture every N ms (0 = off)
    public int gizmoRefreshMs = 0; // v1.0.58 (ADR-0093): command buttons collected at most this often (0 = every frame, vanilla)
    public int floatMenuRefreshMs = 0; // v1.0.18: right-click menu refresh limit (0 = vanilla, every 4th frame)
    public bool tidyOn = false, tidyRevealKey = true, tidyRevealZoomedIn = true;
    public bool tidyHideColonists, tidyHideColonyAnimals, tidyHidePrisoners, tidyHideHostiles, tidyHideVisitors;
    public bool tidyHideItemLabels, tidyHideBedLabels, tidyHidePowerIcons, tidyHideFuelIcons, tidyHideForbiddenIcons;
    public List<string> tidyHiddenCats = new();
    public List<string> disabledAlerts = new(); // v0.52: alert type names switched off
    public bool portraitLimit = false; public int portraitLimitSeconds = 1; // v0.53, v0.53.1
    public int herdRadius = 10;
    public int herdMaxSize = 9;
    public bool herdMixedSpecies = false;
    public bool lonerLod = false; // v0.49
    public bool steadyFps = false; public int steadyFpsTarget = 30; // v0.50
    public int steadyFpsLowest = 0; // v1.0.58 (ADR-0092): how far the steady frame rate may drop while drawing is heavy (0 = not at all)
    public int handsOffFps = 0, handsOffSeconds = 20; // v1.0.56 (ADR-0086) hands-off mode: pictures per second (0 = off), after this many seconds without input
    public bool fastViewRate = false; // v1.0.56 (ADR-0089) trim: things in view at the off-screen update rate at speed 3 and 4
    public bool optimizeDebugMods = true; // v1.0.56 (ADR-0085) exact
    public bool smoothCamera = false; // v0.51
    public bool speedReadout = false; // v0.49
    public int speedReadoutCorner = 0; // v0.49: 0 top-left, 1 top-right, 2 bottom-left, 3 bottom-right
    public float speedReadoutX = -1f, speedReadoutY = -1f; // v0.50.1: dragged position (-1 = corner)
    public int herdWakeRange = 30;
    public int plantBatch = 1;

    // Bug finder (v0.36)
    public bool watchGameUpdates = false;
    public bool verifyMode = false;
    public int verifyRate = 1024;
    public bool rateLog = false;

    public override void ExposeData()
    {
        Scribe_Values.Look(ref fastReset, "fastReset", true);
        Scribe_Values.Look(ref smallPathBuffers, "smallPathBuffers", true);
        Scribe_Values.Look(ref fastListRemove, "fastListRemove", true);
        Scribe_Values.Look(ref fastSpawnedRemove, "fastSpawnedRemove", true);
        Scribe_Values.Look(ref fastSpawnedSearch, "fastSpawnedSearch", true);
        Scribe_Values.Look(ref spawnedUnordered, "spawnedUnordered", true);
        Scribe_Values.Look(ref slowPathMs, "slowPathMs", 0);
        Scribe_Values.Look(ref speedAwareHeuristic, "speedAwareHeuristic", true);
        Scribe_Values.Look(ref terrainAwareHeuristic, "terrainAwareHeuristic", true);
        Scribe_Values.Look(ref longTripColonist, "longTripColonist", true);
        Scribe_Values.Look(ref fastGas, "fastGas", true);
        Scribe_Values.Look(ref aggressiveMothball, "aggressiveMothball", false);
        Scribe_Values.Look(ref earlyMothball, "earlyMothball", true);
        Scribe_Values.Look(ref worldTurns, "worldTurns", true);
        Scribe_Values.Look(ref prewarmPawnGraphics, "prewarmPawnGraphics", true);
        Scribe_Values.Look(ref superfastMultiplier, "superfastMultiplier", 6);
        Scribe_Values.Look(ref ultrafastMultiplier, "ultrafastMultiplier", 15);
        Scribe_Values.Look(ref neverSlowDown, "neverSlowDown", false);
        Scribe_Values.Look(ref deepOthers, "deepOthers", false);
        Scribe_Values.Look(ref deepColonyAnimals, "deepColonyAnimals", false);
        Scribe_Values.Look(ref fastReservations, "fastReservations", true);
        Scribe_Values.Look(ref fastRegionMoves, "fastRegionMoves", true);
        Scribe_Values.Look(ref fastNearCellSearch, "fastNearCellSearch", true);
        Scribe_Values.Look(ref hostileLod, "hostileLod", true);
        Scribe_Values.Look(ref lodDowned, "lodDowned", true);
        Scribe_Values.Look(ref adaptiveLod, "adaptiveLod", true);
        Scribe_Values.Look(ref autosaveRealMinutes, "autosaveRealMinutes", 10);
        Scribe_Values.Look(ref fastApparelPicks, "fastApparelPicks", true);
        Scribe_Values.Look(ref idleIdeoSkip, "idleIdeoSkip", true);
        Scribe_Values.Look(ref skipEmptySaveGrids, "skipEmptySaveGrids", true);
        Scribe_Values.Look(ref compatExosuitGantry, "compatExosuitGantry", true);
        Scribe_Values.Look(ref skipEmptySaveGridsVge, "skipEmptySaveGridsVge", true);
        Scribe_Values.Look(ref gcTuneApplied, "gcTuneApplied", false);
        Scribe_Collections.Look(ref compatModes, "compatModes", LookMode.Value, LookMode.Value);
        if (Scribe.mode == LoadSaveMode.PostLoadInit) compatModes ??= new Dictionary<string, int>();
        Scribe_Values.Look(ref profileThings, "profileThings", false);
        Scribe_Values.Look(ref profileLookups, "profileLookups", false);
        Scribe_Values.Look(ref profileSpikes, "profileSpikes", false);
        Scribe_Values.Look(ref fastBeauty, "fastBeauty", true);
        Scribe_Values.Look(ref fastStorageCells, "fastStorageCells", true);
        Scribe_Values.Look(ref fastMood, "fastMood", true);
        Scribe_Values.Look(ref fastWorkScans, "fastWorkScans", true);
        Scribe_Values.Look(ref guiTextCache, "guiTextCache", true);
        Scribe_Values.Look(ref skipEdgeClippers, "skipEdgeClippers", true);
        Scribe_Values.Look(ref fastPlantClusters, "fastPlantClusters", true);
        Scribe_Values.Look(ref fastDistricts, "fastDistricts", true);
        Scribe_Values.Look(ref ceDeferMapGen, "ceDeferMapGen", true);
        Scribe_Values.Look(ref fastOverlays, "fastOverlays", true);
        Scribe_Values.Look(ref fastGroundVisits, "fastGroundVisits", true);
        Scribe_Values.Look(ref fastLazyScans, "fastLazyScans", true);
        Scribe_Values.Look(ref fastDeepDrill, "fastDeepDrill", true);
        Scribe_Values.Look(ref fastRepairList, "fastRepairList", true);
        Scribe_Values.Look(ref fastFireStart, "fastFireStart", true);
        Scribe_Values.Look(ref fastConnectivity, "fastConnectivity", true);
        Scribe_Values.Look(ref fastStarvingScan, "fastStarvingScan", true);
        Scribe_Values.Look(ref starvingScanMemo, "starvingScanMemo", false);
        Scribe_Values.Look(ref starvingScanMemoTicks, "starvingScanMemoTicks", 2500);
        Scribe_Values.Look(ref starvingScanShareHerd, "starvingScanShareHerd", false);
        Scribe_Values.Look(ref fastStarvingNearest, "fastStarvingNearest", true);
        Scribe_Values.Look(ref fastStarvingDiet, "fastStarvingDiet", true);
        Scribe_Values.Look(ref fastFuelSearch, "fastFuelSearch", true);
        Scribe_Values.Look(ref fastReqApparel, "fastReqApparel", true);
        Scribe_Values.Look(ref fastPawnListGen, "fastPawnListGen", true);
        Scribe_Values.Look(ref refuelWake, "refuelWake", false);
        Scribe_Values.Look(ref refuelWakeTicks, "refuelWakeTicks", 2500);
        Scribe_Values.Look(ref starvingScanShareFind, "starvingScanShareFind", false);
        Scribe_Values.Look(ref fastQuestPick, "fastQuestPick", true);
        Scribe_Values.Look(ref fastItemAccess, "fastItemAccess", true);
        Scribe_Values.Look(ref fastHaveBuilding, "fastHaveBuilding", true);
        Scribe_Values.Look(ref fastDrugCheck, "fastDrugCheck", true);
        Scribe_Values.Look(ref workScanFilter, "workScanFilter", true);
        Scribe_Values.Look(ref fastHuntCheck, "fastHuntCheck", true);
        Scribe_Values.Look(ref fastMerge, "fastMerge", true);
        Scribe_Values.Look(ref fastMoodTotal, "fastMoodTotal", true);
        Scribe_Values.Look(ref fastWealthPrices, "fastWealthPrices", true);
        Scribe_Values.Look(ref fastHeldPawns, "fastHeldPawns", true);
        Scribe_Values.Look(ref compatCeLoadoutReuse, "compatCeLoadoutReuse", true);
        Scribe_Values.Look(ref compatDaRocks, "compatDaRocks", true);
        Scribe_Values.Look(ref compatDroneStations, "compatDroneStations", true);
        Scribe_Values.Look(ref compatLfsBar, "compatLfsBar", false);
        Scribe_Values.Look(ref compatSbcWorkScan, "compatSbcWorkScan", true);
        Scribe_Values.Look(ref compatVmfHuntCheck, "compatVmfHuntCheck", true);
        Scribe_Values.Look(ref compatVmfCamera, "compatVmfCamera", true);
        Scribe_Values.Look(ref turretIdleScan, "turretIdleScan", false);
        Scribe_Values.Look(ref turretIdleTicks, "turretIdleTicks", 60);
        Scribe_Values.Look(ref lodPrisoners, "lodPrisoners", false);
        Scribe_Values.Look(ref ceTurretIdleBeat, "ceTurretIdleBeat", false);
        Scribe_Values.Look(ref ceAmmoProjectile, "ceAmmoProjectile", true);
        Scribe_Values.Look(ref ceLightingStamp, "ceLightingStamp", true);
        Scribe_Values.Look(ref ceRayCastSuppression, "ceRayCastSuppression", true);
        Scribe_Values.Look(ref cameraFeatures, "cameraFeatures", true);
        Scribe_Values.Look(ref zoomOutMax, "zoomOutMax", 80);
        Scribe_Values.Look(ref zoomInMin, "zoomInMin", 3);
        Scribe_Values.Look(ref pawnMarkers, "pawnMarkers", false);
        Scribe_Values.Look(ref markersReplacePawns, "markersReplacePawns", true);
        Scribe_Values.Look(ref zoomHideLabels, "zoomHideLabels", false);
        Scribe_Values.Look(ref markerZoom, "markerZoom", 40);
        Scribe_Values.Look(ref markerSize, "markerSize", 14);
        Scribe_Values.Look(ref labelHideZoom, "labelHideZoom", 45);
        Scribe_Values.Look(ref labelShowZoom, "labelShowZoom", 0);
        Scribe_Values.Look(ref sectionsPerFrame, "sectionsPerFrame", 0);
        Scribe_Values.Look(ref fastSectionScan, "fastSectionScan", true);
        Scribe_Values.Look(ref fastMapDraw, "fastMapDraw", true);
        Scribe_Values.Look(ref fastDrawOrder, "fastDrawOrder", true); Scribe_Values.Look(ref keepMapPieces, "keepMapPieces", false); Scribe_Values.Look(ref keepCorpses, "keepCorpses", false);
        Scribe_Values.Look(ref selfChecks, "selfChecks", true);
        Scribe_Values.Look(ref fastThingCull, "fastThingCull", true);
        Scribe_Values.Look(ref billPrecheck, "billPrecheck", true);
        Scribe_Values.Look(ref watchUnknownHooks, "watchUnknownHooks", true);
        Scribe_Values.Look(ref compatDbhSewage, "compatDbhSewage", true);
        Scribe_Values.Look(ref compatBillsIgnoreRadius, "compatBillsIgnoreRadius", false);
        Scribe_Values.Look(ref compatBillsAllMaps, "compatBillsAllMaps", false);
        Scribe_Values.Look(ref offscreenFacing, "offscreenFacing", false);
        Scribe_Values.Look(ref profileWorkGivers, "profileWorkGivers", false);
        Scribe_Values.Look(ref modCost, "modCost", false);
        Scribe_Values.Look(ref workSkipKeyedTicks, "workSkipKeyedTicks", 0);
        Scribe_Values.Look(ref workShareTicks, "workShareTicks", 0);
        Scribe_Values.Look(ref bedCheckTicks, "bedCheckTicks", 1);
        Scribe_Values.Look(ref moodTurns, "moodTurns", 1);
        Scribe_Values.Look(ref keepPeopleMs, "keepPeopleMs", 0);
        Scribe_Values.Look(ref billFastFail, "billFastFail", true);
        Scribe_Values.Look(ref billWake, "billWake", false);
        Scribe_Values.Look(ref profileMapGen, "profileMapGen", false);
        Scribe_Values.Look(ref skipFullSnow, "skipFullSnow", true);
        Scribe_Values.Look(ref skipOffscreenFlecks, "skipOffscreenFlecks", true);
        Scribe_Values.Look(ref workSkipTicks, "workSkipTicks", 600);
        Scribe_Values.Look(ref profileWorld, "profileWorld", false);
        Scribe_Values.Look(ref profileFrame, "profileFrame", false);
        Scribe_Values.Look(ref profileCombat, "profileCombat", false);
        Scribe_Values.Look(ref hitchMs, "hitchMs", 0);
        Scribe_Values.Look(ref pathHeatmaps, "pathHeatmaps", false);
        Scribe_Values.Look(ref profileEvents, "profileEvents", false);
        Scribe_Values.Look(ref profileDiag, "profileDiag", false);
        Scribe_Values.Look(ref haulRecheckInterval, "haulRecheckInterval", 4);
        Scribe_Values.Look(ref meditateCheckTicks, "meditateCheckTicks", 1);
        Scribe_Values.Look(ref wildlifeLod, "wildlifeLod", true);
        Scribe_Values.Look(ref lodInterval, "lodInterval", 4);
        Scribe_Values.Look(ref lodMoving, "lodMoving", true);
        Scribe_Values.Look(ref deepWildInterval, "deepWildInterval", 60);
        Scribe_Values.Look(ref fastWind, "fastWind", true);
        Scribe_Values.Look(ref groundWeatherFactor, "groundWeatherFactor", 4);
        Scribe_Values.Look(ref freezeWaterOnly, "freezeWaterOnly", true);
        Scribe_Values.Look(ref fewerFishShadows, "fewerFishShadows", true);
        Scribe_Values.Look(ref wildlifePct, "wildlifePct", 100);
        Scribe_Values.Look(ref plantPct, "plantPct", 100);
        Scribe_Values.Look(ref thinExistingPlants, "thinExistingPlants", false);
        Scribe_Values.Look(ref plantEdgeFirst, "plantEdgeFirst", true);
        Scribe_Values.Look(ref thinPerTick, "thinPerTick", 4);
        Scribe_Values.Look(ref corpseCleanupDays, "corpseCleanupDays", 0);
        Scribe_Values.Look(ref writeStats, "writeStats", false);
        Scribe_Values.Look(ref writeSpeed, "writeSpeed", false);
        Scribe_Values.Look(ref profilePlants, "profilePlants", false);
        Scribe_Values.Look(ref profilePawns, "profilePawns", false);
        Scribe_Values.Look(ref profileUi, "profileUi", false);
        Scribe_Values.Look(ref profileStoryteller, "profileStoryteller", false);
        Scribe_Values.Look(ref storytellerSpikeMs, "storytellerSpikeMs", 200);
        Scribe_Values.Look(ref testDefenders, "testDefenders", 20);
        Scribe_Values.Look(ref testRaidPoints, "testRaidPoints", 5000);
        Scribe_Values.Look(ref testBattleSeconds, "testBattleSeconds", 300);
        Scribe_Values.Look(ref profileMap, "profileMap", false);
        Scribe_Values.Look(ref profileStats, "profileStats", false);
        Scribe_Values.Look(ref profileDetail, "profileDetail", false);
        Scribe_Values.Look(ref detailTarget, "detailTarget", 0);
        Scribe_Values.Look(ref settingsVersion, "settingsVersion", 0);
        Scribe_Values.Look(ref watchGameUpdates, "watchGameUpdates", false);
        Scribe_Values.Look(ref herdLod, "herdLod", false);
        Scribe_Values.Look(ref wanderJump, "wanderJump", false);
        Scribe_Values.Look(ref billStorageFirst, "billStorageFirst", false);
        Scribe_Values.Look(ref billListSearch, "billListSearch", false);
        Scribe_Values.Look(ref alertCheckMs, "alertCheckMs", 0);
        Scribe_Values.Look(ref floatMenuRefreshMs, "floatMenuRefreshMs", 0);
        Scribe_Values.Look(ref gizmoRefreshMs, "gizmoRefreshMs", 0);
        Scribe_Values.Look(ref barPictureMs, "barPictureMs", 0);
        Scribe_Values.Look(ref tidyOn, "tidyOn", false);
        Scribe_Values.Look(ref tidyRevealKey, "tidyRevealKey", true);
        Scribe_Values.Look(ref tidyRevealZoomedIn, "tidyRevealZoomedIn", true);
        Scribe_Values.Look(ref tidyHideColonists, "tidyHideColonists", false);
        Scribe_Values.Look(ref tidyHideColonyAnimals, "tidyHideColonyAnimals", false);
        Scribe_Values.Look(ref tidyHidePrisoners, "tidyHidePrisoners", false);
        Scribe_Values.Look(ref tidyHideHostiles, "tidyHideHostiles", false);
        Scribe_Values.Look(ref tidyHideVisitors, "tidyHideVisitors", false);
        Scribe_Values.Look(ref tidyHideItemLabels, "tidyHideItemLabels", false);
        Scribe_Values.Look(ref tidyHideBedLabels, "tidyHideBedLabels", false);
        Scribe_Values.Look(ref tidyHidePowerIcons, "tidyHidePowerIcons", false);
        Scribe_Values.Look(ref tidyHideFuelIcons, "tidyHideFuelIcons", false);
        Scribe_Values.Look(ref tidyHideForbiddenIcons, "tidyHideForbiddenIcons", false);
        Scribe_Collections.Look(ref tidyHiddenCats, "tidyHiddenCats", LookMode.Value);
        tidyHiddenCats ??= new List<string>();
        Scribe_Values.Look(ref portraitLimit, "portraitLimit", false);
        Scribe_Values.Look(ref portraitLimitSeconds, "portraitLimitSeconds", 1);
        Scribe_Collections.Look(ref disabledAlerts, "disabledAlerts", LookMode.Value);
        disabledAlerts ??= new List<string>();
        Scribe_Values.Look(ref herdRadius, "herdRadius", 10);
        Scribe_Values.Look(ref herdMaxSize, "herdMaxSize", 9);
        Scribe_Values.Look(ref herdMixedSpecies, "herdMixedSpecies", false);
        Scribe_Values.Look(ref lonerLod, "lonerLod", false);
        Scribe_Values.Look(ref steadyFps, "steadyFps", false);
        Scribe_Values.Look(ref steadyFpsTarget, "steadyFpsTarget", 30);
        Scribe_Values.Look(ref steadyFpsLowest, "steadyFpsLowest", 0);
        Scribe_Values.Look(ref handsOffFps, "handsOffFps", 0);
        Scribe_Values.Look(ref handsOffSeconds, "handsOffSeconds", 20);
        Scribe_Values.Look(ref fastViewRate, "fastViewRate", false);
        Scribe_Values.Look(ref optimizeDebugMods, "optimizeDebugMods", true);
        Scribe_Values.Look(ref smoothCamera, "smoothCamera", false);
        Scribe_Values.Look(ref speedReadout, "speedReadout", false);
        Scribe_Values.Look(ref speedReadoutCorner, "speedReadoutCorner", 0);
        Scribe_Values.Look(ref speedReadoutX, "speedReadoutX", -1f);
        Scribe_Values.Look(ref speedReadoutY, "speedReadoutY", -1f);
        Scribe_Values.Look(ref herdWakeRange, "herdWakeRange", 30);
        Scribe_Values.Look(ref plantBatch, "plantBatch", 1);
        plantBatch = PlantBatch.Allowed(plantBatch);
        Scribe_Values.Look(ref verifyMode, "verifyMode", false);
        Scribe_Values.Look(ref verifyRate, "verifyRate", 1024);
        Scribe_Values.Look(ref rateLog, "rateLog", false);
    }
}

public class BigMapPathingMod : Mod
{
    public static BigMapPathingSettings Settings = null!;
    public const string ModVersion = "1.0.63";
    private static int tab; // v0.42.1: 0 exact, 1 simulation, 2 world, 3 tools
    private static string lastAction = "";

    public BigMapPathingMod(ModContentPack content) : base(content)
    {
        Settings = GetSettings<BigMapPathingSettings>();
        if (Settings.settingsVersion < 2)
        {
            // v0.14.2: profiling is for testing; switch all of it off once for existing installs.
            Settings.writeStats = Settings.profilePlants = Settings.profilePawns = Settings.profileMap = false;
            Settings.profileStats = Settings.profileWorld = Settings.profileFrame = Settings.profileDetail = false;
            Settings.slowPathMs = 0;
            Settings.settingsVersion = 2;
            WriteSettings();
        }
        if (Settings.settingsVersion < 3)
        {
            // v0.81: the one "skip empty mod grids" switch became one per mod; the new one starts as the old one was
            Settings.skipEmptySaveGridsVge = Settings.skipEmptySaveGrids;
            Settings.settingsVersion = 3;
            WriteSettings();
        }
        if (Settings.settingsVersion < 4)
        {
            // v0.87: Compatibility-tab patches became Auto/On/Off; one the player had switched off stays off
            CompatAuto.Migrate(Settings);
            Settings.settingsVersion = 4;
            WriteSettings();
        }
        if (Settings.settingsVersion < 6)
        {
            // v0.96.3 capped the memory restart size (option gone since v0.96.4); v1.0.23 undoes the wrong "Off" that
            // the v0.87 migration gave the two bill corrections on fresh installs (audit A1). One write for both.
            CompatAuto.MigrateBillCorrections(Settings);
            Settings.settingsVersion = 6;
            WriteSettings();
        }
        DebugBuilds.Apply(); // v1.0.56: first, before more of the other mods' code is compiled
        CompatAuto.Resolve(Settings); // v0.87: on/off from the active mod list, before anything is patched
        try { Log.Message("[BigMapPathing] Compatibility patches: " + CompatAuto.Summary()); } catch { }
        var harmony = new Harmony("gabri.bigmappathing");
        try { Patches.Apply(harmony); }
        catch (System.Exception e) { Log.Error($"[BigMapPathing] Patches failed: {e}"); }
        if (Settings.profilePlants) try { PlantProfiler.Apply(harmony); }
        catch (System.Exception e) { Log.Error($"[BigMapPathing] Plant profiler failed (fixes still active): {e}"); }
        if (Settings.profileMap) try { MapProfiler.Apply(harmony); }
        catch (System.Exception e) { Log.Error($"[BigMapPathing] Map profiler failed (fixes still active): {e}"); }
        if (Settings.profileStats) try { StatProfiler.Apply(harmony); }
        catch (System.Exception e) { Log.Error($"[BigMapPathing] Stat profiler failed (fixes still active): {e}"); }
        if (Settings.profilePawns) try { PawnProfiler.Apply(harmony); }
        catch (System.Exception e) { Log.Error($"[BigMapPathing] Pawn profiler failed (fixes still active): {e}"); }
        if (Settings.profileUi) try { UiProfiler.Apply(harmony); }
        catch (System.Exception e) { Log.Error($"[BigMapPathing] Interface profiler failed (fixes still active): {e}"); }
        if (Settings.profileFrame) try { MapProfiler.ApplyFrame(harmony); }
        catch (System.Exception e) { Log.Error($"[BigMapPathing] Frame profiler failed (fixes still active): {e}"); }
        if (Settings.profileSpikes) try { SpikeProfiler.Apply(harmony); }
        catch (System.Exception e) { Log.Error($"[BigMapPathing] Spike profiler failed (fixes still active): {e}"); }
        if (Settings.profileSpikes) try { SaveProfiler.Apply(harmony); }
        catch (System.Exception e) { Log.Error($"[BigMapPathing] Save breakdown failed (fixes still active): {e}"); }
        if (Settings.profileThings) try { ThingProfiler.Apply(harmony); }
        catch (System.Exception e) { Log.Error($"[BigMapPathing] Thing tick timer failed (fixes still active): {e}"); }
        if (Settings.profileLookups) try { LookupCounter.Apply(harmony); }
        catch (System.Exception e) { Log.Error($"[BigMapPathing] Lookup counter failed (fixes still active): {e}"); }
        if (Settings.profileMapGen) try { MapGenProfiler.Apply(harmony); }
        catch (System.Exception e) { Log.Error($"[BigMapPathing] Map generation timer failed (fixes still active): {e}"); }
        if (Settings.profileCombat) try { CombatProfiler.Apply(harmony); }
        catch (System.Exception e) { Log.Error($"[BigMapPathing] Combat profiler failed (fixes still active): {e}"); }
        try { FrameCap.Apply(harmony); }
        catch (System.Exception e) { Log.Error($"[BigMapPathing] Steady frame rate failed (other fixes still active): {e}"); }
        try { SpeedTrims.Apply(harmony); }
        catch (System.Exception e) { Log.Error($"[BigMapPathing] Game speed patches failed (other fixes still active): {e}"); }
        // v0.23 diagnostics: the hitch catcher is always installed (it does nothing while its limit is 0);
        // events and diagnostics only when switched on at startup.
        try { AutosaveRealTime.Apply(harmony); }
        catch (System.Exception e) { Log.Error($"[BigMapPathing] Real-time autosave failed (vanilla autosave still works): {e}"); }
        if (Settings.hitchMs > 0) try { TickPhases.Apply(harmony); }
        catch (System.Exception e) { Log.Error($"[BigMapPathing] Tick phase timers failed (fixes still active): {e}"); }
        try { Hitches.Apply(harmony); Diagnostics.InitMemory(); }
        catch (System.Exception e) { Log.Error($"[BigMapPathing] Hitch catcher failed (fixes still active): {e}"); }
        if (Settings.profileEvents) try { Events.Apply(harmony); }
        catch (System.Exception e) { Log.Error($"[BigMapPathing] Event timeline failed (fixes still active): {e}"); }
        if (Settings.profileDiag) try { Diagnostics.Apply(harmony); }
        catch (System.Exception e) { Log.Error($"[BigMapPathing] Diagnostics failed (fixes still active): {e}"); }
        try { WorldPawnTrims.Apply(harmony); }
        catch (System.Exception e) { Log.Error($"[BigMapPathing] World profiler / mothballing failed (other fixes still active): {e}"); }
        if (Settings.rateLog) try { RateLog.Apply(harmony); }
        catch (System.Exception e) { Log.Error($"[BigMapPathing] Rate log failed (fixes still active): {e}"); }
        Verify.Configure(Settings.verifyMode, Settings.verifyRate);
        LongEventHandler.ExecuteWhenFinished(() => GameWatch.Run(harmony, ModVersion)); // after loading: also sees the speed-ups that patch late
        FastSearch.SpeedAware = Settings.speedAwareHeuristic;
        FastSearch.TerrainAware = Settings.terrainAwareHeuristic;
        FastSearch.LongTripColonist = Settings.longTripColonist;
        NearCellFast.Enabled = Settings.fastNearCellSearch;
        SpeedReadout.Sync();
        TestDay.Install(harmony); // v0.96: main-menu "run all tests"; its other hooks only while a test day is under way
        // v0.61: after a game is loaded every mod has patched, so the optional per-mod and work giver timers go in then
        try { harmony.Patch(AccessTools.Method(typeof(Game), nameof(Game.FinalizeInit)), postfix: new HarmonyMethod(typeof(BigMapPathingMod), nameof(GameReady_Postfix))); }
        catch (System.Exception e) { Log.Warning($"[BigMapPathing] {e.Message}"); }
        // v1.0.23 (audit A6): a new game generates its first map before FinalizeInit; run the late checks before that
        try { harmony.Patch(AccessTools.Method(typeof(MapGenerator), nameof(MapGenerator.GenerateMap)), prefix: new HarmonyMethod(typeof(LateChecks), nameof(LateChecks.BeforeMapGen)) { priority = Priority.First }); }
        catch (System.Exception e) { Log.Warning($"[BigMapPathing] {e.Message}"); }
    }

    internal static int LoadedAt; // the game tick when this colony was loaded or made (test reports)
    public static void GameReady_Postfix() { LoadedAt = Find.TickManager?.TicksGame ?? 0; EngineCheck.Start(); LateChecks.Run(); ModCost.Sync(); WorkGiverProfiler.Sync(); BillProfiler.Sync(); StorytellerProfiler.Sync(); }

    public override string SettingsCategory() => "Big Map Pathing";

    // ---------------- settings window (v0.42.1: four tabs, short labels, details in tooltips) ----------------
    private static readonly string[] TabNames = { "Overview", "Speed", "Colony", "Nature", "Drawing and UI", "Camera", "Compatibility", "Tools" }; // v1.0.32: the Colonist bar tab went with the groups (ADR-0066)
    private static readonly Vector2[] scrolls = new Vector2[9];
    private static readonly float[] heights = { 2000f, 2000f, 2000f, 2000f, 2000f, 2000f, 2000f, 2000f, 2000f };
    private static readonly Color Dim = new Color(0.65f, 0.65f, 0.65f);

    private static int IntSlider(Listing_Standard l, string label, int value, int min, int max, string? tip = null)
    {
        Rect r = l.Label(label);
        if (tip != null) TooltipHandler.TipRegion(r, tip);
        return (int)System.Math.Round(l.Slider(value, min, max));
    }

    private static void Section(Listing_Standard l, string title, string? note = null)
    {
        l.Gap(10f);
        GUI.color = new Color(1f, 0.85f, 0.5f);
        l.Label(title.ToUpperInvariant());
        GUI.color = Color.white;
        if (note != null) Note(l, note);
        l.GapLine(4f);
    }

    private static void Note(Listing_Standard l, string text)
    {
        Text.Font = GameFont.Tiny;
        GUI.color = Dim;
        l.Label(text);
        GUI.color = Color.white;
        Text.Font = GameFont.Small;
    }

    private static void Check(Listing_Standard l, string label, ref bool value, string? tip = null) => l.CheckboxLabeled(label, ref value, tip);

    public override void DoSettingsWindowContents(Rect inRect)
    {
        var s = Settings;
        Rect body = new Rect(inRect.x, inRect.y + 32f, inRect.width, inRect.height - 32f);
        var tabs = new List<TabRecord>();
        for (int i = 0; i < TabNames.Length; i++) { int k = i; tabs.Add(new TabRecord(TabNames[i], () => tab = k, tab == k)); }
        TabDrawer.DrawTabs(body, tabs);
        if (tab < 0 || tab >= TabNames.Length) tab = 0;
        Rect inner = body.ContractedBy(8f);
        Rect view = new Rect(0f, 0f, inner.width - 20f, heights[tab]);
        Widgets.BeginScrollView(inner, ref scrolls[tab], view);
        var l = new Listing_Standard { maxOneColumn = true }; // without this, rows past the view's height wrapped into an off-screen second column
        l.Begin(view);
        switch (tab)
        {
            case 0: DrawOverview(l, s); break;
            case 1: DrawSpeed(l, s); break;
            case 2: DrawColony(l, s); break;
            case 3: DrawNature(l, s); break;
            case 4: DrawDrawing(l, s); break;
            case 5: DrawCamera(l, s); break; // v1.0.0: the camera options have their own tab
            case 6: DrawCompatibility(l, s); break;
            default: DrawTools(l, s); break;
        }
        heights[tab] = l.CurHeight + 40f;
        UiHooks.Sync(); // v0.81: interface options hook in or out as they are switched
        WorkSkip.Sync(); // v1.0.23: the work search memory too (audit C1-11)
        BillScan.SyncUsable(); // v1.0.25: and the bill ingredient test hook (audit C1-12)
        l.End();
        Widgets.EndScrollView();
    }

    // ---------------- v0.61.1 tabs by topic; each section says whether it is exact or a trim ----------------
    private static string? balancedTip, maximumTip;

    private static void DrawOverview(Listing_Standard l, BigMapPathingSettings s)
    {

        Section(l, "Quick setup");
        Note(l, "Presets set the options on the Speed, Colony, Nature, Drawing and Compatibility tabs, the world pawn options and the frame-rate tools. Vanilla-safe: no trims. Balanced: adds the trims that are hard to notice. Maximum speed: adds the rest and a steady 30 FPS, with what is left of each frame going to TPS. Hold the mouse over a button for everything it changes. Game speed caps, autosave, world size, the camera options, labels and tidy screen, the alert list and tools are left alone. Current: " + Presets.Current(s));
        Rect row = l.GetRect(30f);
        float bw = (row.width - 20f) / 3f;
        if (Widgets.ButtonText(new Rect(row.x, row.y, bw, 30f), "Vanilla-safe")) Presets.Apply(s, 0);
        TooltipHandler.TipRegion(new Rect(row.x, row.y, bw, 30f), "No trims: nothing is simulated less. Almost everything here gives exactly vanilla's results; a few speed-ups make equally valid choices a little differently (path estimates that account for speed and terrain, which of several reachable cells is picked, the order of an internal thing list, world pawns put to sleep a little earlier, ideologies nobody on your maps follows updating every 2000 ticks, beauty cell values remembered for up to 500 ticks only when a mod makes beauty change on its own (otherwise exact), the freezing check skipping cells that can't change, which shifts later random numbers, a faction's goodwill drifting up to 14 ticks earlier or later every 50 days). Fewer fish shadows changes only the picture. Untick those for strict vanilla.");
        if (Widgets.ButtonText(new Rect(row.x + bw + 10f, row.y, bw, 30f), "Balanced")) Presets.Apply(s, 1);
        TooltipHandler.TipRegion(new Rect(row.x + bw + 10f, row.y, bw, 30f), balancedTip ??= "The exact speed-ups, plus the trims that are hard to notice: " + Presets.Changes(1));
        if (Widgets.ButtonText(new Rect(row.x + 2f * (bw + 10f), row.y, bw, 30f), "Maximum speed")) Presets.Apply(s, 2);
        TooltipHandler.TipRegion(new Rect(row.x + 2f * (bw + 10f), row.y, bw, 30f), maximumTip ??= "Everything in Balanced, and: " + Presets.Changes(2));
        l.Gap(6f);

        Note(l, "Section titles say what an option does to the game: (exact) = same results as vanilla, only faster; (trim) = small, mostly off-screen changes to how the game is simulated; (experimental) = bigger simplifications, off unless you pick them. Hover any option for details.");

        Section(l, "Status and self-checks");
        Check(l, "Self-checks: speed-ups test themselves while you play", ref s.selfChecks,
            "Now and then a speed-up that skips work also does the full game work and compares. On the first difference (usually another mod doing something unusual) only that speed-up turns itself off until you restart, and the reason is shown here and in the log. Checks are frequent at first and rare once a speed-up has proved itself, so they cost very little. With this off, speed-ups that can't be checked from the code alone stay off instead.");
        if (s.selfChecks)
            Check(l, "    Try speed-ups alongside other mods' unrecognised hooks (watched)", ref s.watchUnknownHooks,
                "Where another mod hooks into the same game code in a way this mod can't read, a speed-up that can be fully checked runs anyway instead of switching off. It starts with every use checked against the game (the game's answer is used meanwhile, so nothing is missed), then checks now and then; the first difference turns it off with the reason. Today: the workbench pre-check (and mod drawing layers for near-view map drawing). Takes effect after a restart.");
        Note(l, "    Other mods' rewrites: " + Rewrites.Status);
        foreach (var g in Guard.All)
            Note(l, "    " + g.Name + ": " + (g.StatusText?.Invoke() ?? "not installed"));
        Note(l, "    Error guard: " + ErrorGuards.Status);
        Note(l, "    Mod update watch: " + ModPins.Status);

        Section(l, "Speed readout");
        Check(l, "Show a speed readout on screen", ref s.speedReadout,
            "A small box with real TPS against the speed's target, ms per tick, FPS and where each real second goes (wild animals, colonists, plants, drawing, interface...). Its timers are only installed while it's shown, and cost a little themselves (1-2% of a tick with 1,000-1,600 things on the move)."); // measured 23 Dec with the game's own method, outside the game
        SpeedReadout.Sync();
        if (s.speedReadout)
        {
            string[] corners = { "top left", "top right", "bottom left", "bottom right" };
            Note(l, "Drag the box to move it; it stays where you leave it.");
            if (l.ButtonText("Snap to corner: " + corners[Mathf.Clamp(s.speedReadoutCorner, 0, 3)] + " (click for the next corner)"))
            {
                s.speedReadoutCorner = (s.speedReadoutCorner + 1) % 4;
                SpeedReadout.ResetPosition();
            }
        }

        Check(l, "Cost per mod (top 3 in the readout, all in mod_cost.csv)", ref s.modCost,
            "Times every other mod's Harmony patches and the tick and update code of each mod's own things, comps, health effects and components, and adds it up per mod (time spent inside another mod's code goes to that mod). Patches that rewrite the game's own code can't be timed separately. Switching it on or off takes a few seconds, and while on it slows the game (more with mods that patch very busy game code), so turn it off after measuring. " + ModCost.Status);
        ModCost.Sync();

    }

    private static void DrawSpeed(Listing_Standard l, BigMapPathingSettings s)
    {

        Section(l, "Game speed and frame rate");
        s.superfastMultiplier = IntSlider(l, $"Speed 3: {s.superfastMultiplier}x ({s.superfastMultiplier * 60} TPS target, vanilla 6x)", s.superfastMultiplier, 6, 30,
            "The game never ticks faster than the speed setting. Once your colony simulates faster than that, the spare time is spent drawing extra frames. Raise this to let it run faster. Check speed.csv: if simBusyPct is well below 100, you're held back by this cap. Doubles when nothing is happening.");
        s.ultrafastMultiplier = IntSlider(l, $"Speed 4 (dev): {s.ultrafastMultiplier}x ({s.ultrafastMultiplier * 60} TPS target, vanilla 15x)", s.ultrafastMultiplier, 15, 60);
        Check(l, "Steady frame rate, everything else goes to TPS", ref s.steadyFps,
            "Vanilla spends up to 45 ms per frame on ticks and then draws, so a busy colony runs at an uneven 15-20 FPS, and a quiet one draws as many frames as your monitor allows. With this on, the game holds the frame rate you pick below. Every picture has a time to appear, and ticks get all the time until then that drawing doesn't need; after a slow tick or a memory cleanup the next frame makes up for it. When drawing or the graphics card can't keep up, as in a big fight, the frame rate gives way and ticks keep their time. The speed's target TPS is still the upper limit (raise Speed 3 above if TPS sits at the target). The game's own limit of 2 x speed ticks per frame is raised to what 60 FPS would allow, so Speed 1 and 2 keep their speed at 15-30 FPS. Turns off vsync while on. Status: " + FrameCap.Status);
        if (s.steadyFps)
        {
            Rect r = l.GetRect(28f);
            float bw = (r.width - 30f) / 4f;
            int cur = s.steadyFpsTarget >= 60 ? 60 : s.steadyFpsTarget >= 30 ? 30 : s.steadyFpsTarget >= 20 ? 20 : 15;
            (int fps, string label)[] choices = { (15, "    15 FPS (most TPS)"), (20, "20 FPS"), (30, "30 FPS"), (60, "60 FPS (smoother)") };
            for (int i = 0; i < choices.Length; i++)
                if (Widgets.RadioButtonLabeled(new Rect(r.x + i * (bw + 10f), r.y, bw, 28f), choices[i].label, cur == choices[i].fps)) s.steadyFpsTarget = choices[i].fps;
            Note(l, "    Each frame's drawing time is taken from the time ticks could use, so a lower frame rate gives more TPS (on a big colony, ~+7% at 20 FPS and ~+20% at 15 FPS against 30). Only the screen updates less often; the game itself is the same.");
            s.steadyFpsLowest = IntSlider(l, s.steadyFpsLowest < 10 ? "    While drawing is heavy: same frame rate" : $"    While drawing is heavy: the frame rate may drop to {s.steadyFpsLowest} FPS", s.steadyFpsLowest, 0, 30,
                "With the map zoomed all the way out, or hundreds of pawns in view, drawing takes half of every frame at 30 FPS and the game runs at about half its speed. With this set, the frame rate steps down in those moments, at most to this number, until ticks have about 70% of the time again, and goes back up afterwards. You see it as a less smooth picture while zoomed far out or in a big fight at high speed. 20 is a good value. How much it gives depends on how long a frame takes to draw; since v1.0.59 and v1.0.60 made the map, corpses and people cheaper to draw, it has to step down less often. Only while the game can't keep up with the chosen speed.");
            if (s.steadyFpsLowest < 10) s.steadyFpsLowest = 0;
            Note(l, "    " + FrameCap.Status);
        }
        Check(l, "Smooth camera: ticks step back while the camera moves", ref s.smoothCamera,
            "Only without steady frame rate: while you pan or zoom the camera (and for a third of a second after), the 45 ms vanilla tick limit per frame drops to 8 ms so the movement stays smooth. The game runs at about half its speed while you move the camera and catches up as soon as it stops. Nothing in the simulation changes. With steady frame rate on this does nothing: its pictures are evenly spaced anyway, and ticks keep their full time.");
        s.handsOffFps = IntSlider(l, s.handsOffFps < 2 ? "Hands-off mode: off" : $"Hands-off mode: {s.handsOffFps} pictures a second after {s.handsOffSeconds} seconds without mouse or keyboard", s.handsOffFps, 0, 15,
            "Drawing a frame costs the same whether anyone looks at it or not, and at 30 FPS it takes a quarter to a third of every second. With this on, the game draws only a few pictures a second while it runs at speed 3 or 4 and you haven't touched the mouse or keyboard for a while, and the time goes to ticks. The first touch brings the normal frame rate back at once; so do a new letter, danger on the map and a pause. While the game runs in the background, what you do in other programs doesn't wake it. The game itself is simulated the same; only power and light connections after a building changes can come a moment later. 5 is a good value. Estimate: about 30% more TPS while it is on.");
        if (s.handsOffFps == 1) s.handsOffFps = 0;
        if (s.handsOffFps > 0) s.handsOffSeconds = IntSlider(l, $"    starts after {s.handsOffSeconds} seconds", s.handsOffSeconds, 5, 120);
        Check(l, "(trim) At speed 3 and 4, things in view update as rarely as things off-screen", ref s.fastViewRate,
            "Everything that lives or works gets a second, heavier update now and then (needs, health, skills, mood). Off-screen the game does it every 15 ticks; in view every 1 to 5 ticks, depending on the zoom, so it looks smooth at normal speed. At speed 3 and 4 you only see every 8th to 15th tick anyway, so with this on, things in view get the game's own off-screen rate there. Small effects such as smoke puffs can look a little less even. Speed 1 and 2 are unchanged, and so are shots in the air. While the game slows itself down for a raid or another threat, it steps aside; with \"Never slow down for events\" on, the game doesn't do that, so fights at speed 3 and 4 get the off-screen rate too.");
        Check(l, "Never slow down for events", ref s.neverSlowDown,
            "Vanilla drops the game to normal speed for a few seconds when a raid or other threat starts, and speed 3 runs at half its usual rate while anything is going on. With this on, the game keeps your chosen speed. The game's own \"pause on\" settings still apply.");
        s.autosaveRealMinutes = IntSlider(l, s.autosaveRealMinutes == 0 ? "Autosave: vanilla (every N game days)" : $"Autosave: every {s.autosaveRealMinutes} minutes of real play", s.autosaveRealMinutes, 0, 60,
            "Saving this map freezes the game for about 3 seconds. Vanilla autosaves every N game days, and at 450+ TPS a game day only takes about 2 real minutes, so the faster the game runs, the more often it freezes. With this set, the autosave comes every N minutes of unpaused play instead. 0 = vanilla. Permadeath games always use vanilla's rules.");


        Section(l, "Other mods' code (exact)");
        Check(l, "Let .NET optimize mods that were published as Debug builds", ref s.optimizeDebugMods,
            "Some mods are published as the version their author uses for testing (a \"Debug build\"). RimWorld 1.7 sees the mark in the file and runs all code of that mod without the optimizer. Combat Extended, Project RimFactory and others are published like this. With this on, such mods are recognised at every start, also ones you add later, and the optimizer is switched on for them. Mods published normally are left alone. Their files, your save and what their code does stay the same; in a test outside the game, Combat Extended's functions gave identical results and ran about 1.5 to 6 times faster. Checks itself before changing anything and does nothing on a version of the runtime it doesn't recognise. Restart after changing. Status: " + DebugBuilds.Status);
        if (s.optimizeDebugMods && DebugBuilds.Status != "off") Note(l, "    " + (DebugBuilds.Status.StartsWith("not used") ? "Status: " + DebugBuilds.Status : DebugBuilds.Found));


        Section(l, "Map and world bookkeeping (exact)");
        Check(l, "Fast path search reset", ref s.fastReset,
            "Vanilla clears a node array the size of the whole map before every path search. Only the cells a search touches are reset instead. Identical paths." + (Patches.SearchBroken ? " Status: OFF for this session, it failed once (see the log); the game's own search is used." : Rewrites.PathSearch ? " Status: standing aside, another mod changes the path search." : FastSearch.OriginalReady ? $" Compared with the game's own search about once in 4,096 searches: {FastSearch.SelfChecksPassed:N0} identical so far." : ""));
        Check(l, "Path search buffers sized to the path, not the map", ref s.smallPathBuffers,
            "Every path search the game runs in a tick gets its own buffer for the finished path, with room for one entry per map cell: 12 MB each on 1000x1000. Right after loading, hundreds of pawns ask for a path at once, and the game kept ~600 of these (about 9 GB) for the rest of the session; in the Dec 10 test this ran the PC out of memory. The buffer now starts with room for 1,024 cells and grows when a path is longer; spare buffers beyond 64 are freed every 250 ticks. Same paths. Restart after changing. Status: " + PathBuffers.Status);
        Check(l, "Fast thing removal (map thing lists)", ref s.fastListRemove,
            "Removing anything from the map searched lists of every thing one by one. Positions are indexed instead. Same result and order.");
        Check(l, "Fast spawned-things search", ref s.fastSpawnedSearch,
            "Removing a thing from the list of every spawned thing used a slow generic search. A direct reference scan is used instead. Same result and order.");
        Check(l, "Instant spawned-things removal", ref s.spawnedUnordered,
            "Removing anything from the map also removes it from the map's list of every spawned thing, shifting the rest of a ~300k list. With this on it swaps the last entry into the hole instead (like the game's other thing lists already do), found through a position index. Only the order of that internal list changes, but that order is what a search walks through, so when two things are equally good a different one may be picked than in vanilla (not bit-for-bit vanilla).");
        Check(l, "Fast district and room bookkeeping", ref s.fastDistricts,
            "The open outdoors of a big map is one area holding tens of thousands of regions. Every time a region joins or leaves it (rocks, walls, any rebuild), the game walked that whole list twice, slowly: 35 s in one rebuild while a 1000x1000 map was made, 260 us per rock chunk. Membership is now answered from a set kept beside the list, and removal finds the entry directly. Same lists, same order. Same result as vanilla.");
        Check(l, "Fast wild plant spawning checks", ref s.fastPlantClusters,
            "Checks made for every cell where a wild plant may spawn (about 20 s and 9 s of making a 1000x1000 map, and part of plant regrowth during play): (1) the distances to nearby plants that grow in clusters come from an index of those plants instead of a scan of ~1,300 cells; (2) \"enough lower-order plants nearby?\" is asked about 14 times per cell but only depends on the plant's order, so each answer is remembered for that cell; (3) the three checks that walk the regions around a cell (about 10 walks per cell) find those regions once per cell and replay each walk over them, in the game's own order. Same results as vanilla; paranoid mode compares all three with the game's own answers.");
        Check(l, "Fast gas grid", ref s.fastGas,
            "While any gas exists (one rotting corpse's stink is enough), vanilla visits ~47,000 cells per tick on a 1000x1000 map to spread and fade it (~1 ms per tick). Only cells that actually hold gas are visited instead, in the same order. Identical gas and random numbers.");
        Check(l, "Faster ground weather visits", ref s.fastGroundVisits,
            "Each tick the game visits hundreds of cells for snow, rain, decay and game-condition effects. On every visit it asked each active game condition to act on the cell and checked every thing in it for decay, plants included. Now the condition step is skipped while no active condition has a per-cell effect, and things that can never decay (plants, buildings...) skip the decay check. Same results. Steps aside if another mod patches those effects. Skipped: " + GroundFast.ConditionSkips.ToString("N0") + " condition calls, " + GroundFast.DeteriorateSkips.ToString("N0") + " decay checks.");
        Check(l, "Plant sway: set once per frame", ref s.fastWind,
            "On every tick the game hands the wind's sway to every plant picture of every plant mod, thousands of them, although only the last value before a frame is drawn. Now that happens once per frame, for the plants that are on your maps. The wind itself is worked out on every tick by the game, as always." + MapTrims.SwayStatus);
        Check(l, "Freezing: only visit water and cells near ice", ref s.freezeWaterOnly,
            "Odyssey's freezing/melting checks temperature and room for ~600 random cells per tick on a 1000x1000 map. Only water, freezable terrain, ice and cells within 3 of ice can ever change, so only those are visited (same order), from a candidate list refreshed in the background (a full pass every ~1,000 ticks; water and freezable ground are always on it; new ice and new water join it at once). Same odds of freezing and melting, but not the same random numbers: the game rolls a melt chance on every warm cell it visits, so skipping cells that can't change shifts later random draws (\"same odds, different draw\").");


        Section(l, "Pathfinding (trim: paths may differ slightly)");
        Check(l, "Speed-aware path estimate", ref s.speedAwareHeuristic,
            "Vanilla's path search guesses the remaining trip at 13 ticks per cell for every pawn. Slower pawns (most animals, walking pace, carrying) really need more, so the search floods most of a huge map: a wild animal leaving a 1000x1000 map took 200+ ms. Using the pawn's own speed for the guess makes those searches ~100x faster. Colonists still get the cheapest path; animals' paths are about as direct as vanilla gives fast pawns.");
        FastSearch.SpeedAware = s.speedAwareHeuristic;
        Check(l, "Terrain-aware path estimate (snow, mud)", ref s.terrainAwareHeuristic,
            "Snow, mud, marsh and rubble make every step cost more than the search expects, so long searches flood the whole map again: in winter a trader caravan leaving a 1000x1000 map took ~190 ms per member, every second or two. With this on, the search samples the ground along the straight line to the goal and allows for it. Only visitors, raiders and animals use it; colonists keep vanilla's estimate.");
        FastSearch.TerrainAware = s.terrainAwareHeuristic;
        Check(l, "Faster long colonist trips (paths ~2-4% longer)", ref s.longTripColonist,
            "Colonist trips over 300 cells could take 25-110 ms to plan, worst in snow. With this on, those trips only: the search allows for the ground cost (using the cheapest 10% of the ground along the way, so roads still get used) and leans 10% harder toward the goal. In testing, planning got 99% cheaper and paths about 2-4% longer. Trips under 300 cells stay exactly vanilla.");
        FastSearch.LongTripColonist = s.longTripColonist;
        Check(l, "Fast \"reachable cell near a spot\" search", ref s.fastNearCellSearch,
            "When the game wants a random reachable cell near a spot, vanilla walks every region of the map before picking one nearby. Shambler and other entity swarms do this every tick to pull stragglers back to the group (~1.5 ms per tick on a 1000x1000 map). With this on, only the regions around the spot are looked at, and the game's own reachability check confirms the pawn can get there. Same odds, different draw: the nearby regions are tried in another order, so which cell is picked (and the random numbers after it) differ from the game's.");
        NearCellFast.Enabled = s.fastNearCellSearch;

    }

    private static void DrawColony(Listing_Standard l, BigMapPathingSettings s)
    {

        Section(l, "Colony (exact)");
        Check(l, "Workbench pre-check", ref s.billPrecheck,
            "Before a colonist searches all workbenches of one kind for a bill, check first whether any of them has a bill this colonist could start or resume now (not waiting for ingredients, colonist allowed, skill high enough). If none does, the search is skipped; it would have found nothing. Benches that need refuelling still go through the full search. Not used for right-click menus or forced orders. Same result as vanilla. If another mod hooks into the bench check in a way this mod can't read, it either stays off or (with \"watched\" on, Overview tab) runs with every skip checked against the game until it has proved itself. Status: " + BillPrecheck.Status());
        Check(l, "Bills: fail at once when the ingredients don't exist", ref s.billFastFail,
            "Before a crafting bill searches the map for ingredients (up to ~130 ms on a 1000x1000 map), every item the bill could ever use is added up from the game's own lists, ignoring forbidden, reserved and unreachable (so the count can only be too high). If even that isn't enough, the search would fail anyway, so the bill fails at once. Also counts items held inside colony buildings (mod storage, containers). Checks itself against the game's search every 50th time and switches itself off for the session if it ever counted too few. Surgery is not affected.");
        Check(l, "Fast reservation checks", ref s.fastReservations,
            "\"Is this reserved?\" is asked many times per tick and vanilla scans every reservation on the map each time. Unreserved targets (almost all of them) are answered from a set instead. Identical results. Where another mod hooks one of these checks (for example to answer across maps, like vehicles with their own interior map), that check is left to the game and that mod." + (ReservationIndex.AsideFor.Length > 0 ? " Standing aside now on: " + ReservationIndex.AsideFor : ""));
        Check(l, "Fast pawn steps between regions", ref s.fastRegionMoves,
            "Vanilla takes a pawn out of every region list and puts it back on every step, even when it stays in the same regions. Only real changes are applied. Same membership, but a pawn's place in a region's list can differ, so of two equally close pawns a search may find the other one first (same odds, different draw).");
        Check(l, "Fast mood thought update", ref s.fastMood,
            "Situational mood thoughts were matched by rescanning the pawn's thought list for every possible thought. A set lookup is used instead. Identical result.");
        Check(l, "Faster work scans that check every thing on the map", ref s.fastLazyScans,
            "Some kinds of work (from mods) look for their targets by checking every thing on the map (~1.4 million on 1000x1000) for one kind of object, such as a special fire. With none of those on the map, every colonist work search still walked the whole map to find nothing (23 ms each time, measured). Such kinds of work are recognised from their code at startup; while nothing of the kind they look for exists, they get an empty list straight away. Same result. Recognised: " + LazyScan.Recognised + ", walks skipped: " + LazyScan.Skipped.ToString("N0"));
        Check(l, "Map-wide work search: job check before path check", ref s.fastWorkScans,
            "When a nearby search for work finds nothing, vanilla scans the whole map and checks whether each candidate is reachable before whether it's even a valid job. Valid-job is checked first, so only real candidates pay for the reachability check, and each candidate's job check runs once. Same result. Restart needed to switch the map-wide part on or off.");
        Check(l, "Beauty cell cache", ref s.fastBeauty,
            "Beauty re-adds the beauty of ~250 cells around a pawn each update. Each cell's value is remembered until something that decides it changes: the things in it, their quality or material, stack sizes, terrain, pollution, roofs or rooms. Cells with things whose beauty can change in other ways (display shelves and other containers, linked furniture, multi-cell buildings, corpses) are always worked out fresh. Same result as the game." + (ColonyFast.BeautyInexact ? " Status: a mod changed the beauty stat (" + ColonyFast.BeautyInexactWhy + "), so remembered cells are also redone every 500 ticks and may lag until then." : ""));
        Check(l, "Skip full storage cells when hauling", ref s.fastStorageCells,
            "Cells that can't take any item at all (full stacks at max items, or blocked) are remembered until something in them changes (things, stack sizes), so hauling searches don't re-check them one by one. Stands aside if another mod changes the storage rule or a cell's item limit (deep storage mods)." + (ColonyFast.StoreAside ? " Status: standing aside, " + ColonyFast.StoreAsideWhy : ""));
        Check(l, "Faster outfits for new pawns", ref s.fastApparelPicks,
            "New pawns (raids, visitors, traders) get their clothes one item at a time from every apparel x material combination. Vanilla re-checks every combination and rolls a random number for each one on every pick (~15 ms per pawn with big apparel mod lists). With this on, the checks are done once per outfit and each pick is a single roll. Every item keeps exactly the same chance.");
        Check(l, "Deep drills: no random rock roll to see if a drill can work", ref s.fastDeepDrill,
            "\"Can this deep drill work now?\" is asked every tick while a colonist drills and in work searches. On soil the game answered part of it by rolling a random rock type of the world tile, just to see whether there is one. Whether there is one never changes for a tile, so it's remembered. Same answer. Status: " + SmallFast.DrillGuard.StatusText!() + $", {SmallFast.DrillShort:N0} checks");
        Check(l, "Repair list: skip undamaged buildings that aren't listed", ref s.fastRepairList,
            "Whenever a building's hit points change or it is built, the game updates the list of damaged buildings; for an undamaged one that meant searching the list to remove it, even when it wasn't there. Skipped when it isn't listed. Same list. Status: " + SmallFast.RepairGuard.StatusText!() + $", {SmallFast.RepairSkips:N0} skipped");
        Check(l, "Fire: don't try to start a fire where one already burns", ref s.fastFireStart,
            "Spreading fires, burning things and incendiary fuel keep trying to start fires in cells that already burn; the game checks how flammable everything in the cell is before seeing the fire and giving up. A cell with a fire in it is answered \"no\" at once. Same result. Status: " + SmallFast.FireGuard.StatusText!() + $", {SmallFast.FireSkips:N0} skipped");
        Check(l, "\"Does the colony have this building?\" remembered", ref s.fastHaveBuilding,
            "Mods ask this on every tick and the build menu many times per frame, and the game walked every building of the colony for each answer. The answer is kept until a building is added or removed. Same answer; checks itself now and then. Status: " + SmallFast.HaveGuard.StatusText!() + $", {SmallFast.HaveReused:N0} reused");
        Check(l, "Drugs to carry: look first whether the policy has any", ref s.fastDrugCheck,
            "Every colonist choosing a job asks for each drug in his drug policy whether he should put some in his pocket, and for each of them the game walks the whole policy again: 0.1 ms per question with many drug mods. When the policy has nothing to carry, the answer is no for all of them, so that is looked at first. Same answer; checks itself now and then. Status: " + SmallFast.DrugGuard.StatusText!() + $", {SmallFast.DrugSkips:N0} skipped");
        Check(l, "Path-cost upkeep: no table wipe per changed cell", ref s.fastConnectivity,
            "Before path searches run, the game updates its path data for every cell that changed since the last update. That only happens on ticks with path requests, so on a quiet big map thousands of changed cells pile up (snow is enough). For each one the connectivity part wiped a lookup table sized for 160,000 cells (~20 us each): 0.2-0.45 s stalls every few seconds in snow (Dec 8). Now each changed cell's block is recomputed with the game's own function and a cell already done in this update is skipped. Same path data. Status: " + ConnectivityFast.Guard.StatusText!() + $", {ConnectivityFast.Updates:N0} updates, {ConnectivityFast.Cells:N0} cells, {ConnectivityFast.Skipped:N0} repeats skipped");
        Check(l, "Starving wild animals' food search: edible-now check first", ref s.fastStarvingScan,
            "A starving wild animal gets one last whole-map food search before it leaves the map (the game's \"leave if starving\" behaviour). On a 1000x1000 map that checks ~390,000 food sources, mostly plants, each with a can-I-walk-there check: 0.16-0.47 s per animal in winter (Dec 8). In that search only, food that can't be eaten right now (under snow, leafless, too young) is turned down before the walk check; the game's own check turns it down anyway. Same choice. Status: " + StarvingFoodScan.Guard.StatusText!() + $", {StarvingFoodScan.Scans:N0} searches, {StarvingFoodScan.Rejected:N0} of {StarvingFoodScan.Prechecked:N0} food sources turned down early");
        Check(l, "Starving wild animals' food search: does this species eat it? first", ref s.fastStarvingDiet,
            "In the same whole-map search the game first checks whether the animal can walk to each food source (the expensive part) and only then whether its species eats that kind of food at all (a hare never eats trees). Here the species' diet is asked first, once per kind of food per search, using the game's own diet check; food it would never eat is turned down before the walk check. The game turns it down anyway, so it's the same choice. Status: " + StarvingFoodScan.DietGuard.StatusText!() + $", {StarvingFoodScan.DietRejected:N0} food sources turned down by diet");
        Check(l, "Starving wild animals' food search: nearest food first", ref s.fastStarvingNearest,
            "The game's whole-map search goes through the food list in no particular order and checks every food source closer than the best found so far. Here food sources are checked nearest first and the search stops at the first one that passes: the game's answer is the nearest passing one (ties to the earliest in its list), so it's the same pick, and nothing farther away is checked. Offline test: 3,000 random searches, 0 differences, about half the checks. Status: " + StarvingFoodScan.NearGuard.StatusText!() + $", {StarvingFoodScan.NearSearches:N0} searches");
        Check(l, "Refuel: check the kind of fuel first", ref s.fastFuelSearch,
            "When a colonist looks for work, every building that wants fuel looks for the nearest usable fuel. A building that takes more than one kind of fuel (wood or chemfuel, like some tents) searches everything haulable: nearby first, then every haulable thing on the map, each with a reservation or can-I-reach-it check before the fuel filter. With no usable fuel around, that happened for every such building every time a colonist looked for work (Dec 8: 9 tents, ~120 stutters of 0.16-0.5 s in 2 minutes). Now the kind of fuel is checked first; the game turns everything else down anyway and goes through the same things in the same order, so it's the same pick. Status: " + FuelSearchFast.Guard.StatusText!() + $", {FuelSearchFast.Searches:N0} searches, {FuelSearchFast.Rejected:N0} things turned down by kind");
        Check(l, "New pawns: required clothes narrowed first", ref s.fastReqApparel,
            "When a pawn is generated (visitors, traders, raiders, quest pawns), each item its kind must wear is picked from every apparel and material pair in the game, on every outfit attempt (Dec 8: outfits took ~200 ms per pawn in a traveler group). The first two tests of that pick depend only on the requirement and the apparel, so the list is narrowed to the pairs passing them once, in the same order; the game's pick then sees exactly the same candidates and draws the same random numbers. Same outfit. Status: " + ReqApparelFast.Guard.StatusText!() + $", {ReqApparelFast.Narrowed:N0} picks narrowed, {ReqApparelFast.Built:N0} lists built");
        Check(l, "New pawns: all-characters list reused", ref s.fastPawnListGen,
            "While a pawn is generated, the game rebuilds the list of every pawn (maps, world, caravans...) each time it looks at relations or names. It's now built once per generated pawn and rebuilt when a pawn joins or leaves the world or a map. Same pawns, same order. Status: " + PawnListReuse.Guard.StatusText!() + $", {PawnListReuse.Reused:N0} reused, {PawnListReuse.Builds:N0} built");
        Check(l, "Random quests: test-run only the quest that's picked", ref s.fastQuestPick,
            "To pick a random quest the game test-runs every possible quest first (each a dry run of the quest generator that can search the map), then picks one of those that could run. Now one is picked by the same weights first and only it is test-run; if it can't run, another is picked from the rest. Every quest keeps exactly the same chance, but a given save won't roll the same quest as in vanilla. Status: " + QuestPickFast.Status);
        Check(l, "Quests: what the colony has, counted once", ref s.fastItemAccess,
            "Quests that ask for or offer items (a trade request, for example) check, for every item in the game, how many of it the colony has or could get. The game answers each of those from one list of every thing on the map, walking the whole list for every item: on a 1000x1000 map that's around a million entries per item (test day Dec 9: a trade request froze the game for 15 seconds). The same list is now added up into a table once each time the game rebuilds it, and each question is a lookup. Same counts, same answers, same quest. Status: " + ItemAccessFast.Status);
        Check(l, "Hunting check stops at the first place to shoot from", ref s.fastHuntCheck,
            "To decide whether a hunter can hunt an animal, the game runs its full \"best place to shoot from\" search and only uses the yes/no. It looks at every cell within the gun's range of the animal and checks the line of sight from each; with Combat Extended (long ranges, expensive line of sight) a hunter's work search took 0.3 s on average and up to 2.3 s (test Dec 9). The answer is yes exactly when one cell passes all the tests, so the hunting check now stops at the first such cell: same cells in the same order up to there, same answer. The hunt itself still picks the best spot. Self-checked against the full search. Status: " + HuntCheckFast.Status);
        Check(l, "Stack merging: look in the list of partial stacks first", ref s.fastMerge,
            "To find a stack to merge a partial stack into, the game walks everything in that storage. The game also keeps a list of every partial stack in storage; when it has no other stack of the same item in the same storage, there is nothing to merge into and the walk is skipped. Same results. Checks itself now and then.");
        Check(l, "Mood total: each thought worked out once", ref s.fastMoodTotal,
            "To add up a pawn's mood, the game collects all its thoughts again for every group of thoughts and works out each memory's mood effect each time (with many thoughts, more than a millisecond per pawn). Now they are collected and worked out once, and the same sums are made in the same order: the same mood, to the last bit. Checks itself now and then.");
        Check(l, "Wealth recount: base prices worked out once", ref s.fastWealthPrices,
            "Every few thousand ticks the game adds up the colony's wealth, pricing every item. For crafted items it works out a base price from the recipe or building cost each time, so the same price is worked out again for every stack of the same item and material (end-game colony test Dec 19: about 2,500 times per recount for about 230 different items, half of a 22 ms recount, up to ~49 ms). That price depends only on the item's and materials' definitions, which can't change during a recount, so each is worked out once per recount and forgotten when it ends. Same wealth, to the last bit. Checks itself now and then.");
        Check(l, "Pawns held in containers: walked again only after a change", ref s.fastHeldPawns,
            "Asking a map for all its pawns includes the pawns held in containers (carried, in pods and caskets, in mod buildings), and the game finds them by walking every container on the map, every time: ~2.9 ms on a big end-game colony, asked by mods for every colonist on a regular basis (~0.28 ms per tick measured). That list only changes when a pawn or container goes into or out of a container, a container is built, placed or removed, or a pawn dies or comes back; until then the last walk's list is handed back. Same answers. Checks itself against a fresh walk now and then.");
        Check(l, "Work searches look only at pawns the job can be for", ref s.workScanFilter,
            "Feeding patients, breastfeeding and bottle-feeding babies, and tending list \"every hungry pawn\" or \"every pawn with a health condition\" on the map as candidates, so each colonist's work search asked all ~900 pawns of a 1000x1000 map how hungry they are and then turned down every wild animal one by one (test Dec 9 on a working base: these searches never found a job and cost about 0.4 ms per tick). For exactly these game work types the list now holds only pawns that pass the tests the game's job check applies first (a person or an animal as the job needs, not a baby, should be fed or tended by the colony, a baby that can suckle), in the game's order; the others would be turned down anyway, so it's the same job for the same pawn. Restart to switch off completely. Status: " + WorkScanFilter.Status);


        Section(l, "Colony work (trim: timing changes)");
        Check(l, "Idle ideologies tick rarely", ref s.idleIdeoSkip,
            "Every ideology ticks all its roles and rituals every tick, including the dozens that belong only to faraway factions. Ideologies held by your faction or by anyone on a map, in a caravan or travelling keep ticking every tick; the rest tick once every 2000 ticks. Skipped so far: " + IdeoTrims.Skipped.ToString("N0"));
        Check(l, "Idle turrets search less often while all is calm", ref s.turretIdleScan,
            "Your turrets look for a target every few ticks even when no enemy is anywhere (any turret, vanilla or Combat Extended). While the game's danger rating says there are no active enemies and no hostile target is on the map at all, a turret whose last search found nothing waits before searching again. A hostile arriving, a forced target or a found target ends the wait at once. Skipped searches also skip a random number the turret's search draws, so later random numbers differ (trim). Skipped searches: " + TurretIdle.IdleSkips.ToString("N0"));
        if (s.turretIdleScan)
            s.turretIdleTicks = IntSlider(l, $"    Wait between searches: {s.turretIdleTicks} ticks", s.turretIdleTicks, 15, 250, "Default 60 (1 second).");
        Check(l, "Starving wild animals: don't repeat an empty whole-map food search", ref s.starvingScanMemo,
            "A starving wild animal whose whole-map food search found nothing walks toward the map edge and searches the whole map again each time it rethinks on the way (0.16-0.47 s each in winter on 1000x1000). With this on, it skips the whole-map part for a while after an empty search; its nearby search (30 regions) still runs every time, and it keeps leaving as the game intends. Not exact: food appearing farther away meanwhile is noticed later. Whole-map searches skipped: " + StarvingFoodScan.MemoSkips.ToString("N0"));
        if (s.starvingScanMemo)
            s.starvingScanMemoTicks = IntSlider(l, $"   Wait after an empty search: {s.starvingScanMemoTicks} ticks ({s.starvingScanMemoTicks / 2500f:0.##} in-game hours)", s.starvingScanMemoTicks, 250, 15000,
                "How long a starving wild animal waits before searching the whole map for food again after finding nothing. 2500 ticks = 1 in-game hour.");
        if (s.starvingScanMemo)
            Check(l, "   Share it with herd-mates", ref s.starvingScanShareHerd,
                "Herd followers copy their leader's hunger, so a herd gets hungry, breaks up and starts starving all at once, and each animal then ran its own whole-map food search within seconds (a caribou herd: 8 in 6 s, 0.2 s each). With this on, animals that were in the same herd within the last day (same species) are herd-mates: when one finds nothing on the whole map, the mates that can walk to where it searched skip their own whole-map search for the same wait. Their nearby search still runs. Needs herds on (\"Herds\" option). Skipped thanks to a herd-mate: " + StarvingFoodScan.MateSkips.ToString("N0") + $", herd-mate groups remembered: {HerdLod.MateGroupsLive:N0} animals");
        if (s.starvingScanMemo && s.starvingScanShareHerd)
            Check(l, "      Also share where food was found", ref s.starvingScanShareFind,
                "When a starving herd-mate's whole-map search finds food (often far away in winter), the other mates first look for food within 30 cells of that spot, for the same wait; if nothing there passes, they do the full search. Not exact: a closer food source elsewhere can be missed. Found near a mate's spot: " + StarvingFoodScan.HintHits.ToString("N0") + $", not found there: {StarvingFoodScan.HintMisses:N0}");
        Check(l, "Idle prisoners: light updates", ref s.lodPrisoners,
            "Your prisoners that stand still off-screen, with none of your pawns within 12 cells, get the same light updates as calm wild animals (Nature tab, Wildlife LOD): their job, health, comps and walking still run every tick; the full update runs every few ticks (same interval as the wildlife option). Needs, mood and prison-break checks are never touched. A warden, visitor or the camera brings full updates back at once. Light updates so far: " + WildlifeLod.PrisonerLightTicks.ToString("N0"));
        s.workSkipTicks = IntSlider(l, s.workSkipTicks == 0 ? "Work search memory: off" : $"Work search memory: {s.workSkipTicks} ticks", s.workSkipTicks, 0, 2500,
            "One colonist work search costs ~4 ms on a 1000x1000 map: about 50 kinds of work each search the map, and most find nothing. Kinds that just found nothing are skipped in that colonist's next searches for this long. Firefighting, doctoring and patient care are never skipped. Your orders are picked up at once: designations, blueprints, bills, zones, painted areas (roof, snow, pollution, allowed areas), another area for a colonist, something allowed again, another research project, and what you set in tabs, tables and windows or with buttons (what a stockpile takes, which crop, what a pod shall load, an animal's training, a prisoner's release). A building site that gets material counts at once too. Other work that comes without an order (something dropped, dirty or damaged, an empty turret, new material) can be noticed this much later by a colonist who has just looked. 0 = off.");
        if (s.workSkipTicks > 0)
            s.workSkipKeyedTicks = IntSlider(l, s.workSkipKeyedTicks == 0 ? "    Longer memory while nothing changed: off" : $"    Longer memory while nothing changed: up to {s.workSkipKeyedTicks} ticks", s.workSkipKeyedTicks, 0, 5000,
                "For kinds of work whose candidates come straight from one of the game's lists of things (barrels, egg boxes, gene machines, plants to replant...), a kind that found nothing stays skipped while that list hasn't changed at all (nothing added or removed), up to this long. Orders and settings reset it. Changes to things already on the list (a barrel that is ready, a reservation released) are noticed when the time is up. Not used for building sites, bills, fuel, transport pods and portals. 0 = off. Skipped so far: " + WorkSkip.KeyedSkipped.ToString("N0"));
        if (s.workSkipTicks > 0)
            s.workShareTicks = IntSlider(l, s.workShareTicks <= s.workSkipTicks ? "    Colonists share \"nothing there\": off" : $"    Colonists share \"nothing there\": each looks for himself every {s.workShareTicks} ticks", s.workShareTicks, 0, 10000,
                "Many kinds of work find nothing for hours, for every colonist again and again: on your colony 24-29 of the 40 dearest kinds found nothing in a whole test and took 60-74% of all search time. With this on, a kind that found nothing for a colonist stays skipped as long as the last three different colonists who looked in the last " + s.workSkipTicks + " ticks found nothing either. Each colonist still looks for himself at least this often, and always as before for a kind of work he did within the last day (a bill or a build only he may or can do). A job found by anyone, every order and any click or key press end that, until three have looked in vain again. Firefighting, doctoring, childcare and prisoners are never shared. Work that comes without an order (something dropped, something dirty) can be noticed up to about " + s.workSkipTicks + " ticks later; if only one colonist can do it and he hasn't done that kind of work within a day, up to the number set here after his own last look. 0 = off. Skipped so far: " + WorkSkip.SharedSkipped.ToString("N0"));
        s.haulRecheckInterval = IntSlider(l, s.haulRecheckInterval <= 1 ? "Better-storage re-check: every tick (vanilla)" : $"Better-storage re-check: every {s.haulRecheckInterval} ticks", s.haulRecheckInterval, 1, 15,
            "Every tick the game re-checks 4 stockpile cells and 4 storage buildings: for each item there, it searches all your storage for a better place (~0.11 ms per tick measured). This only matters when a better spot opens up for an item that's already stored; new, dropped, unforbidden or haul-designated items are still noticed immediately. 1 = vanilla.");
        s.bedCheckTicks = IntSlider(l, s.bedCheckTicks <= 1 ? "Sleepers' \"can I still use this bed\" check: every tick (vanilla)" : $"Sleepers' \"can I still use this bed\" check: every {s.bedCheckTicks} ticks (trim)", s.bedCheckTicks, 1, 60,
            "Trim, changes timing slightly. Somebody asleep asks on every tick whether the bed can still be used (its owner, prisoner or medical, forbidden, on fire, vacuum): a third of what a sleeping colonist costs. With this above 1 the question comes every N ticks, so a sleeper leaves a bed you gave to someone else, or one that burns, up to N ticks later (60 ticks = 1 game second). A bed that is gone is noticed at once. 1 = vanilla. Checks skipped: " + BedCheck.Skipped.ToString("N0"));
        s.moodTurns = IntSlider(l, s.moodTurns <= 1 ? "New moods: every kind looked for in every update (vanilla)" : $"New moods: a kind the pawn doesn't have is looked for in every {s.moodTurns}{(s.moodTurns == 2 ? "nd" : s.moodTurns == 3 ? "rd" : "th")} update (trim)", s.moodTurns, 1, 5,
            "Trim, changes timing slightly. Every 150 ticks each colonist's mood is worked out by going through every kind of thought that depends on the situation (naked, in the dark, hungry, in pain... hundreds with many mods), most of which the colonist never has. With this above 1 only a part of those he doesn't have is looked at each time, in turns: a thought he has not had since the game was loaded can come up to " + (150 * (s.moodTurns - 1)).ToString("N0") + " ticks later. Thoughts he has or had are worked out in every update as before. 1 = vanilla. Needs \"Fast mood thought update\".");
        s.meditateCheckTicks = IntSlider(l, s.meditateCheckTicks <= 1 ? "Meditation stop check: every tick (vanilla)" : $"Meditation stop check: every {s.meditateCheckTicks} ticks (trim)", s.meditateCheckTicks, 1, 60,
            "Trim, changes timing slightly. Every tick each meditating colonist checks whether to stop: too tired or hungry, or the spot is no longer safe (toxic fallout, haze, dangerous temperature, vacuum). Working out the safe temperature range is about half the cost of meditating (~0.05 ms per meditator per tick measured on your colony). With this above 1 the check runs every N ticks, so a meditator may notice danger, hunger or tiredness up to N ticks later (60 ticks = 1 game second). Psyfocus, joy and learning are unchanged. 1 = vanilla. " + MeditateTrim.Status + ", checks skipped: " + MeditateTrim.Skipped.ToString("N0"));
        Check(l, "Bills wake up when ingredients appear", ref s.billWake,
            "A bill that failed because its ingredients don't exist would retry every ~10 seconds (500-600 ticks). With this on it sleeps instead and wakes the moment something it could use appears on its map (spawned, dropped, hauled, or a usable stack grows; a colonist who has just looked at that bench comes when his work search memory is over), while you have its bill window open, or after 2500 ticks at the latest. Bills that failed because ingredients were forbidden, reserved or unreachable keep the normal retry. Nothing is saved.");
        Check(l, "Refuelling waits until fuel appears", ref s.refuelWake,
            "Every time a colonist looks for work, every building that wants fuel searches for usable fuel, and with none around it searches again on the next work search of every colonist (Dec 8: 9 tents taking wood or chemfuel, ~120 stutters of 0.16-0.5 s in 2 minutes). With this on, a building whose fuel search found nothing is skipped by colonists' automatic work searches until fuel it takes appears on its map (spawned, dropped, hauled, or a stack of it grows), fuel it takes is unforbidden, a zone changes, an allowed area is painted, you select the building, or the wait below is up (a colonist who has just looked comes when his work search memory is over). When somebody who is kept to an allowed area finds none in there, like a drone of a station with a range, that only counts for others with the same area. Ordering a colonist to refuel it always works. Fuel that becomes usable in other ways (a reservation ends, a door opens) is noticed when the wait is up. Nothing is saved. Status: " + RefuelWake.Counts);
        if (s.refuelWake)
            s.refuelWakeTicks = IntSlider(l, $"    Longest wait: {s.refuelWakeTicks} ticks", s.refuelWakeTicks, 250, 10000,
                "How long a building that found no fuel waits at most before colonists look again, if nothing woke it sooner. 2500 ticks = 1 in-game hour (about 40 s at normal speed).");
        Check(l, "Bills look in storage first", ref s.billStorageFirst,
            "A bill first looks for ingredients only in storage (stockpiles, shelves and other storage). Only if storage can't cover it does it look at the rest of the map (chunks, corpses, items lying around), and that outside search runs at most once every 2000 ticks per bill. Replaces the old \"storage only\" option: loose items are still used, just not searched for constantly. Surgery is not affected.");
        Check(l, "Bills search from a list instead of walking the map", ref s.billListSearch,
            "The game looks for ingredients by walking the map region by region from the workbench, checking every item it passes. With this on, the candidates come straight from the game's per-kind lists, are checked with the game's own rules (usable, in range, not forbidden, reservable, reachable from the workbench) nearest first, and the game's own chooser picks from them. If that doesn't work out, the game's search runs as usual. Colonists may pick a slightly different (straight-line nearest) stack than vanilla would.");

    }

    private static void DrawNature(Listing_Standard l, BigMapPathingSettings s)
    {

        Section(l, "Wildlife detail (trim)");
        Check(l, "Wildlife LOD: light updates for off-screen calm wild animals", ref s.wildlifeLod,
            "Off-screen, calm, healthy wild animals get their full per-tick update once every N ticks. On the other ticks their job still runs exactly as vanilla; combat, health, effects, sounds and mod per-tick add-ons are skipped.");
        if (s.wildlifeLod)
        {
            s.lodInterval = IntSlider(l, $"    Full update every {s.lodInterval} ticks", s.lodInterval, 2, 10);
            Check(l, "    Include walking animals", ref s.lodMoving, "Movement itself still updates every tick.");
            Check(l, "    Include far-away hostiles", ref s.hostileLod,
                "Hostile pawns (shamblers, raiders, entities) that are off-screen, more than 50 cells from all of your pawns and animals, not fighting, not targeting anyone and not bleeding get the same light updates. As soon as one picks a target, gets attacked, starts an attack, comes within 50 cells of your pawns or appears on screen, it gets full updates again.");
            Check(l, "    Include downed wild animals", ref s.lodDowned,
                "Wild animals lying downed off-screen get the same light updates. Their health still updates every tick, so freezing, healing and dying happen exactly as normal. Bleeding animals still get full updates.");
            Check(l, "    Stretch light updates while the game can't keep up", ref s.adaptiveLod,
                "Once a second the game's real TPS is compared with the speed you picked. If it's clearly behind (under 75%) while most frames run out of time for ticks, light updates of far-away animals and hostiles happen less often, in up to 3 steps, and go back to normal once the game catches up. Never at normal speed. Current level: " + Adaptive.Level + $" (last second: {Adaptive.LastBudgetShare:P0} of frames out of tick time)");
        }
        s.deepWildInterval = IntSlider(l, $"Slow updates of off-screen wild animals: every {s.deepWildInterval} ticks (vanilla 15)", s.deepWildInterval, 15, 120,
            "Needs, mood, job expiry and danger checks of off-screen wild animals run every N ticks instead of 15. Hunger, rest, age, cold and heat keep the vanilla rate (the game's fixed-beat parts are caught up); they just react up to N ticks later. Other fixed-beat parts (illness progress, gas exposure, some mood and health events) run less often above 60. 15 = off.");
        Check(l, "    Also off-screen visitors and traders", ref s.deepOthers,
            "Same slow updates for calm, off-screen pawns of factions that aren't hostile to you. Never prisoners, guests you host, or anyone hostile.");
        Check(l, "    Also off-screen colony animals", ref s.deepColonyAnimals,
            "Same slow updates for your own calm, off-screen animals. They may start a new job (e.g. hauling, eating) up to N ticks later.");


        Section(l, "Off-screen nature (experimental)");
        Check(l, "Herds: one leader simulated, the rest stand still", ref s.herdLod,
            "Off-screen, calm wild animals of the same kind standing close together form a herd (rebuilt every 250 ticks). The leader is simulated normally; the others stand still, make no job decisions and are taken off the tick list. They share the leader's hunger, rest and other needs (they eat and sleep when it does), age every 600 ticks, and only get health updates if they have an illness or condition (pregnancy...). They don't lay eggs or do other per-animal extras while following. A herd wakes up at once when it comes near the screen, gets selected, hurt, designated, targeted by anyone, panics, gets hungry or tired, or its leader dies or leaves. Animals near colonists, tame animals, visitors, raiders or hunting predators never join a herd. Nothing is saved.");
        if (s.herdLod)
        {
            s.herdRadius = IntSlider(l, $"    Herd radius: {s.herdRadius} cells", s.herdRadius, 5, 20);
            s.herdMaxSize = IntSlider(l, $"    Herd size: up to {s.herdMaxSize} animals (leader included)", s.herdMaxSize, 3, 40,
                "Bigger herds mean fewer simulated animals. Followers cost almost nothing: they share the leader's hunger and rest, age every 600 ticks and skip everything else.");
            Check(l, "    Mixed-species herds", ref s.herdMixedSpecies,
                "Normally only animals of the same species form a herd, so lone animals of a species never join one (on a varied map that's about half of them). With this on, calm wild animals of different species can share a herd if both are predators or both aren't, and neither is more than 3x the other's body size. Followers are off-screen and share the leader's needs, so this changes nothing you can see.");
            s.herdWakeRange = IntSlider(l, $"    Keep herds {s.herdWakeRange} cells from anything else", s.herdWakeRange, 15, 60,
                "Animals closer than this to anything that isn't a calm wild animal never join a herd.");
        }
        Check(l, "Wander trips in one jump", ref s.wanderJump,
            "An off-screen calm wild animal that goes wandering doesn't search a path or walk: it waits as long as the walk would take, then appears at its destination (always a place it could walk to). Its herd comes along. Anything that touches it on the way (the screen, selection, damage, hunting, designations) puts it at the matching point and it walks the rest normally. Trips over 40 cells walk as usual, and the whole thing stands aside while another mod changes how paths start (multi-level mods).");
        Check(l, "Resting loners pause", ref s.lonerLod,
            "An off-screen calm wild animal that is standing, waiting or lying down and isn't in a herd is taken off the tick list for 600 ticks at a time. When it comes back it catches up on hunger, rest, age, cold and heat for the whole time in one update (illness progress and other slower health events count less), then carries on (it may stand a few seconds longer than it would have). Anything that touches it wakes it at once, like a herd. Nothing is saved.");
        s.plantBatch = PlantBatch.Allowed(IntSlider(l, s.plantBatch <= 1 ? "Wild plant batching: off" : $"Wild plant batching: every {s.plantBatch} turns, {s.plantBatch}x growth", s.plantBatch, 1, 8,
            "Plants update once every 2000 ticks. Wild plants (not crops, not in growing zones or hydroponics) can instead update once every N turns with N times the growth, age and dying damage, so they end up in the same place and cost about 1/N. Falling-leaf motes (only a picture) appear 1/N as often, and going leafless in the cold or from pollution can come up to N turns later. Takes effect at once. (3, 5 and 6 are left out: they would always meet a plant at the same few hours of the day.)"));


        Section(l, "Weather (trim)");
        s.groundWeatherFactor = IntSlider(l, $"Ground weather: 1/{s.groundWeatherFactor} the cells, {s.groundWeatherFactor}x the effect (1 = vanilla)", s.groundWeatherFactor, 1, 8,
            "Snow, sand, melting, terrain heat and outdoor item deterioration visit 600 cells per tick on a 1000x1000 map. Visiting 1/k as often with each visit k times stronger keeps the same average rates, in coarser steps.");

        Section(l, "Wild animal population (world size)", "World size options change how much exists in the world. 100% = vanilla.");
        s.wildlifePct = IntSlider(l, $"Wild animal population: {s.wildlifePct}%", s.wildlifePct, 10, 100,
            "The wild animal target grows with map area (~750 animals on 1000x1000). Lower it to have fewer animals. Existing animals aren't removed unless you press the button below; the spawner just stops refilling.");
        if (Current.ProgramState == ProgramState.Playing && Find.CurrentMap != null && l.ButtonText("Remove excess wild animals now (off-screen, farthest first)"))
            lastAction = $"Removed {WorldTrims.RemoveExcessWildlife(Find.CurrentMap)} wild animals.";
        s.corpseCleanupDays = IntSlider(l, s.corpseCleanupDays == 0 ? "Old wild animal corpses: kept" : $"Old wild animal corpses: removed after {s.corpseCleanupDays} days", s.corpseCleanupDays, 0, 30,
            "Wild animal corpses older than this, off-screen, outside your home area and not reserved or designated are removed. 0 = off. Removed so far: " + WorldTrims.CorpsesRemoved.ToString("N0"));

        Section(l, "Wild plant density (world size)");
        s.plantPct = IntSlider(l, $"Wild plant density: {s.plantPct}%", s.plantPct, 10, 100,
            "Wild plants regrow to this fraction of vanilla density (~310k plants on 1000x1000). Crops and plants in growing zones or your home area are never touched.");
        Check(l, "    Keep plants in the middle, clear the edges first", ref s.plantEdgeFirst,
            "Instead of thinning everywhere evenly, plants keep full vanilla density in a square around the map center and fade out toward the edges. The square is sized so the map as a whole has the percentage above. Applies to regrowth and to thinning.");
        Check(l, "    Gradually thin existing plants to that density", ref s.thinExistingPlants,
            "Removes a few random off-screen wild plants per tick (outside home area and growing zones, not designated or reserved) until the map reaches the target. Stops by itself.");
        if (s.thinExistingPlants)
            s.thinPerTick = IntSlider(l, $"    Thinning speed: {s.thinPerTick} plants per tick", s.thinPerTick, 1, 20);
        Note(l, $"Thinning: {WorldTrims.ThinStatus}. Removed so far: {WorldTrims.PlantsThinned:N0}" + (s.plantEdgeFirst ? $" (working {WorldTrims.ThinRing} cells in from the edge)" : ""));

        Section(l, "The world outside the map (exact)");
        Check(l, "Factions, places on the world map and the dead take turns", ref s.worldTurns,
            "Every tick the game visits every faction, every place on the world map and everybody dead in the world, although nearly all of them have nothing to do: on a big end-game colony 79 factions, 256 places and 565 dead, about 8% of a quiet tick. With this on, a place is visited when its own update is due (every 15 ticks, at the same tick and with the same result as before), a faction every 15 ticks (its one counter, 50 days until its goodwill drifts, moves by 15), and the list of the dead, which is only checked for errors, every 250 ticks. Your own faction, factions holding people or with a predator after somebody, caravans, shuttles, quest sites and everything while the world map is open are visited every tick as before. Exact but for two things nobody will notice: a faction's goodwill can drift up to 14 ticks earlier or later in those 50 days, and something living that is put into a place on the world map gets its first update up to 14 ticks later. " + (s.worldTurns ? "Now: " + WorldTurns.Status + "." : ""));

        Section(l, "World pawns (trim)");
        Check(l, "Put idle world pawns to sleep right after big arrivals", ref s.earlyMothball,
            "The game checks which off-map pawns can be frozen (\"mothballed\") only every 15000 ticks. After a big event (a new map, a raid or caravan leaving) many idle pawns are simulated at full rate until then. With this on, the game's own check runs as soon as 10 or more new pawns are awake. Frozen pawns still age exactly as long as really passed.");
        Check(l, "Aggressive mothballing (injured off-map pawns too)", ref s.aggressiveMothball,
            "Off-map pawns (traders, raiders, visitors who left, faction members) are normally simulated every tick as long as they have any healing injury or illness. With this on, those that don't matter right now are frozen like healthy ones: their wounds stay as they are while off-map. Never applied to faction leaders, kidnapped or player-faction pawns, quest pawns, caravans, transport pods, borrowed, teleporting or pregnant pawns.");
        if (Current.ProgramState == ProgramState.Playing && s.aggressiveMothball && l.ButtonText("Mothball eligible world pawns now"))
            lastAction = $"Mothballed {WorldPawnTrims.MothballNow()} world pawns.";
        if (lastAction.Length > 0) Note(l, lastAction);
    }

    private static void DrawDrawing(Listing_Standard l, BigMapPathingSettings s)
    {

        Section(l, "Drawing (exact)");
        Check(l, "Prepare pawn graphics in the background", ref s.prewarmPawnGraphics,
            "The game builds a pawn's graphics the first time it is drawn; with hundreds of animals or a big raid coming into view at once, that froze the game for seconds. With this on, pawns on the current map get their graphics built a few at a time (about 1 ms per frame) before they're seen.");
        Check(l, "Check only things near the view", ref s.fastThingCull,
            "Every frame the game checks every live-drawn thing on the map (items, machines, pawns, projectiles...) to see whether it's on screen: the largest frame cost left on a big map. Things are kept sorted by map area, so only the ones near the view (plus all pawns and anything that always draws) are checked, in the game's order, by the game's own code. Same picture. Off by itself if another mod rewrites this drawing; the self-check compares with the full check now and then. Status: " + NearThings.Status());
        Check(l, "Draw only the map near the view", ref s.fastMapDraw,
            "Every frame the game walks every part of the map (about 4,000 on 1000x1000) to draw it: parts in view draw everything, and every other part asks its shadow layers whether their shadows reach into view, about 8,000 questions per frame (~1.2 ms). Now only the parts near the view and its shadows are walked, in the same order; the rest could not draw anything anyway. Same picture. Stays off by itself if a mod adds its own off-screen drawing layer or hooks into this. " + (DrawFast.DrawNotSafeReason.Length > 0 ? "Currently off: " + DrawFast.DrawNotSafeReason + ". " : "") + "Map parts not visited: " + DrawFast.SectionsNotVisited.ToString("N0"));
        Check(l, "Draw calls put in order without sorting", ref s.fastDrawOrder,
            "After the game's part of every frame, the engine goes through everything that is drawn: it sorts it, works out which see-through thing lies above which, and makes a record of each. On the player's colony zoomed all the way out (22 Dec) that was 18,900 pieces and 12 ms per frame, 5 of them sorting. The pieces already arrive in the right order, so now they are only sorted when they aren't, and see-through things are ranked by their height itself. Same picture; the self-check compares with the engine's own order. Status: " + DrawOrder.G.StatusText!());
        Check(l, "Unchanged map pieces stay with the engine", ref s.keepMapPieces,
            "The game hands every piece of the map in view to the engine again for every frame, although almost none of them changed. The engine can keep finished pieces; the game doesn't use that. With this on, each piece is compared with what it was made from (its shape, material and place), and only changed ones are handed over again. Same picture and order. Needs \"Draw only the map near the view\" and \"Draw calls put in order without sorting\". Stays off by itself if another mod changes how the map is drawn. If the map flickers or something is missing, switch it off here (works at once). Status: " + KeptDrawing.G.StatusText!() + (KeptDrawing.Shown > 0 ? $"; pieces kept in the last frame: {KeptDrawing.Shown:N0}" : ""));
        Check(l, "Faster changed-map check", ref s.fastSectionScan,
            "Every frame the game asks every part of the map (about 4,000 on 1000x1000) whether it changed, twice, through a method call each. Parts that haven't changed are now skipped without the call, which is all the call would do for them. Same result. Stays off by itself if another mod's code on that call could act on unchanged parts. " + (DrawFast.NotSafeReason.Length > 0 ? "Currently off: " + DrawFast.NotSafeReason + ". " : "") + "Calls skipped: " + DrawFast.SectionCallsSkipped.ToString("N0"));
        Check(l, "Faster map labels", ref s.fastOverlays,
            "Every frame the game walks every labelled thing on the whole map (items with stack counts, pawns...) to find the few inside the view. With this on it only looks at pawns and at the things within 12 cells of the view, found again whenever that list changes, the view moves past that margin, or every 120 frames. The same labels are drawn in the same order.");
        Check(l, "Skip map-edge shading when no edge is on screen", ref s.skipEdgeClippers,
            "The dark planes outside the map are drawn every frame (measured ~4.7 ms per frame). They're skipped while the camera can't see any map edge, so nothing on screen changes.");
        Check(l, "Skip snowfall math on cells already full of snow", ref s.skipFullSnow,
            "While it snows, the game works out a snowfall amount for every outdoor cell it visits, even when the cell already has full snow and can't take any more. Skipping those changes nothing.");
        Check(l, "Don't create particles off-screen", ref s.skipOffscreenFlecks,
            "Breath puffs, heat glow, dust, sparks and similar purely visual particles aren't created when they'd appear more than 10 cells outside your view or on a map you're not looking at.");
        Check(l, "Cache UI text measurement", ref s.guiTextCache,
            "Windows and labels measure the same text every frame. Sizes are remembered per font, size, wrapping, text and width. Nothing on screen changes; smoother UI, especially in big lists.");
        Check(l, "Fewer fish shadows (visual only: about a quarter as many)", ref s.fewerFishShadows);

        Section(l, "People and animals (trim)");
        s.keepPeopleMs = IntSlider(l, s.keepPeopleMs == 0 ? "People and animals: drawn anew in every frame (vanilla)" : $"People and animals: drawn anew every {s.keepPeopleMs} ms", s.keepPeopleMs, 0, 250,
            "The game draws everybody in view from scratch for every frame, with everything other mods add to them. On the player's colony (22 Dec) that was 0.03-0.05 ms for each of them, 0.12 in a fight, and half of the time that isn't ticks with 200 in view. With this on, each person and animal is drawn anew only this often (at 30 FPS and 100 ms: in every third frame); in the frames between, the last drawing is shown again at the place where they are now. Walking stays as smooth as before; arms, weapons, faces and effects on a body move in 10 steps a second. Turning, lying down, aiming, new clothes and wounds show at once. Whoever is selected, being hit, on a rope or in an animation is drawn anew in every frame, and so are vehicles. 0 = vanilla; the Maximum speed preset sets 100 ms." + (s.keepPeopleMs > 0 ? " Status: " + KeptPeople.Status + "." : ""));
        if (s.keepPeopleMs is > 0 and < 40) s.keepPeopleMs = 40;

        Section(l, "Corpses (trim)");
        Check(l, "Corpses' drawing kept for a few seconds (new)", ref s.keepCorpses,
            "The game draws every corpse in view from scratch for every frame. On the player's old battlefield (22 Dec) that was 474 bodies in about 25 pieces each: a third of all drawing with the map zoomed all the way out. With this on, a corpse is drawn once by the game (with everything other mods add to it), and that is shown again until the corpse moves, the game marks its look as changed, or up to 5 seconds have passed. A change that a mod makes without telling the game can show that much later. Corpses that look different every time are drawn as before. Needs \"Draw only the map near the view\" and \"Draw calls put in order without sorting\". Status: " + KeptDrawing.GCorpses.StatusText!() + (KeptDrawing.ShownCorpses > 0 ? $"; in the last frame {KeptDrawing.ShownCorpses:N0} corpses shown again, {KeptDrawing.LiveCorpses:N0} of a changing kind drawn as before" : ""));

        Section(l, "Alert checks (trim)");
        s.alertCheckMs = IntSlider(l, s.alertCheckMs == 0 ? "Alert checks: every frame (vanilla)" : $"Alert checks: at most every {s.alertCheckMs} ms", s.alertCheckMs, 0, 1000,
            "Vanilla re-checks 1/24 of all alerts (\"Need warm clothes\", \"Colonist idle\"...) every frame, and some modded alerts scan every animal or item on the map. With a limit, the next batch waits until this much real time has passed, so each alert is refreshed a little less often (at 250 ms, every ~6 seconds instead of every ~1.4 s at Superfast). Alerts on screen stay visible in between. 0 = vanilla.");



        Section(l, "Right-click menu (trim)");
        s.floatMenuRefreshMs = IntSlider(l, s.floatMenuRefreshMs == 0 ? "Open right-click menu: options rebuilt every 4th frame (vanilla)" : $"Open right-click menu: options rebuilt at most every {s.floatMenuRefreshMs} ms", s.floatMenuRefreshMs, 0, 1000,
            "While a right-click menu is open, the game rebuilds every option the selected pawns could have every 4th frame (with many mods, every option provider and menu patch runs each time) just to grey out options that stopped being possible. With a limit, it rebuilds at most this often. An option can look clickable a little longer after it stopped being possible; clicking it is still checked by the game first, so nothing invalid happens. 0 = vanilla; the Maximum speed preset sets 500 ms. Idea from Float Menu Performance Optimizer (our own code). Measured on an end-game colony with ~164 mods: the game rebuilt the menu 207 times in 15 s at 5 ms each (70 ms of every second); with 500 ms, 30 times (10 ms per second).");
        Note(l, "Right-click menu: " + FloatMenuLimit.Status());

        Section(l, "Command buttons (trim)");
        s.gizmoRefreshMs = IntSlider(l, s.gizmoRefreshMs == 0 ? "Command buttons: collected for every frame (vanilla)" : $"Command buttons: collected at most every {s.gizmoRefreshMs} ms", s.gizmoRefreshMs, 0, 500,
            "While something is selected, the game collects all its command buttons again for every frame: orders, weapons, abilities and what every mod adds. On the player's colony (22 Dec) one selected colonist cost about 2 ms per frame and all twenty 10 to 13 ms, a third of the frame. With this on, the buttons are kept this long. A click or a key press always gets freshly collected buttons, and so does every frame while the mouse is on a button. The rest of the time a button can look up to this old: it can turn grey, or appear, that much later. 0 = vanilla; the Maximum speed preset sets 200 ms." + ButtonRefresh.Status);

        Section(l, "Colonist bar (trim, experimental)");
        s.barPictureMs = IntSlider(l, s.barPictureMs == 0 ? "Colonist bar drawn every frame (vanilla)" : $"Colonist bar drawn every {s.barPictureMs} ms, shown again in between", s.barPictureMs, 0, 700,
            "The game draws every colonist's portrait, mood bar, icons and name in the bar at the top for every frame (about 0.35 ms on a big colony; bars of other mods more). With this on, the bar is drawn this often and shown again exactly as it was in between. Clicks, dragging and tooltips work as usual: the bar is drawn in every frame while the mouse is over it, and at once when the selection, drafting, the map, the screen size or the colonists change. Other changes (mood bars, icons) can show up to this late. Balanced draws it every 250 ms, Maximum every 500 ms.");
        if (s.barPictureMs > 0) s.barPictureMs = Mathf.Clamp(s.barPictureMs, 100, 700); // the game reuses a portrait that nobody asked for in a second
        if (s.barPictureMs > 0 && BarPicture.Aside.Length > 0) Note(l, "Colonist bar: not active, another mod draws the colonist bar its own way (" + BarPicture.Aside + "). Nothing of its bar is changed.");
        else if (s.barPictureMs > 0 && BarPicture.Replaced) Note(l, "Colonist bar: not active, another mod draws the colonist bar instead of the game (nothing to speed up there; it does no harm).");
        else if (s.barPictureMs > 0) Note(l, "Colonist bar: " + BarPicture.Status);

        Section(l, "Portraits (trim)");
        Check(l, "Limit how often each colonist's portrait is redrawn", ref s.portraitLimit,
            "Every change to a pawn's health conditions, clothes, posture or graphics makes the game redraw its portrait (~1 ms each), and many mods change conditions constantly: in testing portraits were redrawn ~14 times a second, ~40% of all interface time. With this on, each pawn's portrait is redrawn at most once per second; changes in between are kept and shown when the second is up, so the newest look always appears, at most a second late. Also (v1.0.16): while a pawn flashes red after being hit, the game redraws its portrait every frame; with this on, at most 4 times a second, plus once when the flash is over.");
        if (s.portraitLimit)
            s.portraitLimitSeconds = IntSlider(l, $"    At most once every {s.portraitLimitSeconds} s per pawn", s.portraitLimitSeconds, 1, 10,
                "Longer = fewer redraws; a change (new clothes, an injury) can take up to this long to show on the portrait.");
        Note(l, $"Portraits: {PortraitThrottle.Passed:N0} redraws allowed, {PortraitThrottle.Held:N0} held back. Most redraw requests (interface profiler on): {PortraitThrottle.Top()}");

        Section(l, "Off-screen pawns (trim)");
        Check(l, "Off-screen pawns don't turn to face where they're going", ref s.offscreenFacing,
            "After each tick the game works out which way every pawn on the map faces (about 900 wild animals on a 1000x1000 map), even off screen, where nobody sees it. With this on, pawns more than 10 cells outside the view skip it, and face the right way again as soon as they come near the view. Only the facing is skipped; other mods that read a far-off pawn's facing would see the last one. Skipped: " + DrawFast.FacingSkipped.ToString("N0"));

        Section(l, "Map redraws (trim)");
        s.sectionsPerFrame = IntSlider(l, s.sectionsPerFrame == 0 ? "Spread map redraws over frames: off" : $"Spread map redraws over frames: at most {s.sectionsPerFrame} changed map sections per frame", s.sectionsPerFrame, 0, 20,
            "Every frame the game rebuilds every changed part of the map that's on screen. Zoomed out on a big map that's about 14 parts per frame (mostly growing plants), around 5 ms. With a limit, the rest wait for the next frames (never more than 10 frames), so a plant's new growth stage may show a fraction of a second later. 0 = off (vanilla). Waited so far: " + SectionSpread.Deferred.ToString("N0"));
        SectionSpread.Sync();
        DrawTidy(l, s);
        DrawAlerts(l, s);
    }

    // v0.64 camera
    private static void DrawCamera(Listing_Standard l, BigMapPathingSettings s)
    {
        Section(l, "Camera");
        Check(l, "Big Map Pathing camera changes", ref s.cameraFeatures,
            "One switch for everything on this tab: the wider zoom range, pawn markers and hiding labels when zoomed out. Off: none of it is hooked into the game (the camera is exactly the game's own, or another camera mod's), and the settings below are kept for when you switch it back on. Takes effect at once.");
        if (!s.cameraFeatures)
        {
            Note(l, "Off: the camera, its zoom range, labels and pawn drawing are the game's own (or another camera mod's).");
            return;
        }
        Note(l, "Zoom levels: 11 = vanilla closest, 60 = vanilla furthest. Saves always store a vanilla zoom.");
        if (s.tidyOn && (s.tidyHideItemLabels || s.tidyHideColonists || s.tidyHideColonyAnimals || s.tidyHideBedLabels))
            Note(l, "Missing labels or stack counts? \"Tidy the screen\" on the Drawing and UI tab hides them (they show under the mouse" + (s.tidyRevealKey ? ", while holding Left Alt" : "") + (s.tidyRevealZoomedIn ? " and when zoomed all the way in" : "") + "). The camera switch doesn't change that.");
        if (CameraFeatures.ZoomAsideBy.Length > 0)
            l.Label("    Zoom range " + CameraFeatures.ZoomStatus + ". The two sliders below do nothing while that mod sets the zoom; use its settings.");
        s.zoomOutMax = IntSlider(l, s.zoomOutMax <= 60 ? "Zoom out up to: 60 (vanilla)" : $"Zoom out up to: {s.zoomOutMax}", s.zoomOutMax, 60, 250,
            "Lets the camera zoom further out, to see more of a big map at once. Seeing more of the map also means drawing more of it, so frames get slower the further out you are.");
        s.zoomInMin = IntSlider(l, s.zoomInMin >= 11 ? "Zoom in down to: 11 (vanilla)" : $"Zoom in down to: {s.zoomInMin}", s.zoomInMin, 3, 11);
        bool ztm = Prefs.ZoomToMouse;
        Check(l, "Zoom toward the mouse (the game's own option)", ref ztm, "The spot under the mouse stays where it is while you zoom. Same switch as in the game's options.");
        if (ztm != Prefs.ZoomToMouse) { Prefs.ZoomToMouse = ztm; Prefs.Save(); }
        Check(l, "Pawn markers when zoomed out", ref s.pawnMarkers,
            "Past the zoom level below, every pawn on screen gets a coloured dot that stays the same size on screen: blue colonists, green colony animals, purple-blue colony mechs, orange prisoners and slaves, red hostiles, yellow wild animals, grey others; faded when downed. Only pawns inside the view are looked at, and fogged or invisible pawns get no dot. Markers drawn: " + CameraFeatures.MarkersDrawn.ToString("N0"));
        if (s.pawnMarkers)
        {
            s.markerZoom = IntSlider(l, $"    Show markers from zoom level {s.markerZoom}", s.markerZoom, 15, 250);
            s.markerSize = IntSlider(l, $"    Marker size: {s.markerSize} px", s.markerSize, 6, 40);
            Check(l, "    Draw markers instead of the pawns themselves", ref s.markersReplacePawns,
                "While the markers show, the pawns themselves (bodies, clothes, weapons) aren't drawn. Most of the time spent drawing a zoomed-out view of a big map goes to pawns, so this is where the saving is.");
        }
        s.labelShowZoom = IntSlider(l, s.labelShowZoom <= 12 ? "Stack counts and bed owners: closest zoom only (vanilla)" : $"Stack counts and bed owners: shown up to zoom level {s.labelShowZoom}", s.labelShowZoom <= 12 ? 12 : s.labelShowZoom, 12, 60,
            "The game draws stack counts, item quality and bed owner names only at its closest zoom step (zoom below 12), so they vanish as soon as you zoom out a little. With this, they're drawn up to the zoom level you pick. Only the labels are affected: everything else that depends on the zoom (sounds, detail, other mods) still sees the game's own zoom step. Labels far out get crowded, so moderate values (20-30) work best.");
        if (s.labelShowZoom <= 12) s.labelShowZoom = 0;
        Check(l, "Hide map labels when zoomed out", ref s.zoomHideLabels, "Names, stack counts and other map labels are skipped past the zoom level below (they're unreadable that far out anyway).");
        if (s.zoomHideLabels)
            s.labelHideZoom = IntSlider(l, $"    Hide labels from zoom level {s.labelHideZoom}", s.labelHideZoom, 15, 250);
    }

    // v0.52: switch off single alerts
    private static string alertFilter = "";
    private static bool alertListOpen;
    private static void DrawAlerts(Listing_Standard l, BigMapPathingSettings s)
    {
        Section(l, "Alerts");
        Note(l, $"Switch off single alerts (the warnings on the right). A switched-off alert is never checked or shown. {s.disabledAlerts.Count} off. To find the expensive ones, turn on the interface profiler: profile_ui.csv times every alert.");
        if (l.ButtonText(alertListOpen ? "Hide the alert list" : "Show the alert list")) alertListOpen = !alertListOpen;
        if (!alertListOpen) return;
        alertFilter = l.TextEntryLabeled("Filter: ", alertFilter);
        foreach (var e in AlertToggle.AllAlerts())
        {
            if (alertFilter.Length > 0 && e.label.IndexOf(alertFilter, System.StringComparison.OrdinalIgnoreCase) < 0 && e.mod.IndexOf(alertFilter, System.StringComparison.OrdinalIgnoreCase) < 0) continue;
            bool on = !s.disabledAlerts.Contains(e.key);
            bool was = on;
            l.CheckboxLabeled($"{e.label}  ({e.mod})", ref on, e.key);
            if (on != was) AlertToggle.Set(e.key, on);
        }
        if (s.disabledAlerts.Count > 0 && l.ButtonText("Turn all alerts back on")) AlertToggle.EnableAll();
    }

    private static void DrawTidy(Listing_Standard l, BigMapPathingSettings s)
    {
        Section(l, "Map labels and icons", "Hide clutter on the map. Hidden things come back under the mouse, and optionally while zoomed all the way in or while holding Left Alt. Hiding also skips their drawing work.");
        Check(l, "Tidy the screen", ref s.tidyOn);
        if (!s.tidyOn) return;
        Check(l, "    Show everything while holding Left Alt", ref s.tidyRevealKey);
        Check(l, "    Show everything when zoomed all the way in", ref s.tidyRevealZoomedIn);
        Note(l, "Hide names of:");
        Check(l, "    Colonists", ref s.tidyHideColonists);
        Check(l, "    Colony animals", ref s.tidyHideColonyAnimals);
        Check(l, "    Prisoners and slaves", ref s.tidyHidePrisoners);
        Check(l, "    Hostiles", ref s.tidyHideHostiles);
        Check(l, "    Visitors, traders and other neutral pawns", ref s.tidyHideVisitors);
        Note(l, "Hide on things:");
        Check(l, "    Item labels (stack counts, quality)", ref s.tidyHideItemLabels);
        Check(l, "    Bed owner labels", ref s.tidyHideBedLabels);
        Check(l, "    \"No power\" and \"power off\" icons", ref s.tidyHidePowerIcons);
        Check(l, "    \"Out of fuel\" icons", ref s.tidyHideFuelIcons);
        Check(l, "    Forbidden marks (red X)", ref s.tidyHideForbiddenIcons);

        Section(l, "Resource list (left side)", "Tick a category to hide it from the resource list. Works in both the categorized and the simple list.");
        foreach (var (cat, depth) in ScreenTidy.ReadoutCategories())
        {
            bool hidden = s.tidyHiddenCats.Contains(cat.defName);
            bool before = hidden;
            l.CheckboxLabeled(new string(' ', 4 * depth) + "Hide " + cat.LabelCap, ref hidden);
            if (hidden != before)
            {
                if (hidden) s.tidyHiddenCats.Add(cat.defName); else s.tidyHiddenCats.Remove(cat.defName);
                ScreenTidy.CatsVersion++;
            }
        }
    }

    // ---------------- v0.68 compatibility: patches made for specific other mods ----------------
    // v1.0.23 (audit A16): the same rule as the Auto decisions, so "(loaded)" and "Auto: on/off" agree
    private static bool Loaded(string packageId) => CompatAuto.Active(packageId);

    private static void DrawCompatibility(Listing_Standard l, BigMapPathingSettings s)
    {
        Note(l, "Speed-ups made for specific other mods. Since v0.87 each one is on Auto: it switches itself on when the mod it's made for is active (and no other mod already does the same job) and off when it isn't. You can force any of them On or Off with its button. Each also steps aside if that mod's code doesn't look the way it was checked against. Everything else in Big Map Pathing works with any mods.");
        Note(l, "Detected now: " + string.Join(", ", new[] { ("ceteam.combatextended", "Combat Extended"), ("wowgag.ceperformancepatch", "CE Performance Patch"), ("dubwise.dubsbadhygiene", "Dubs Bad Hygiene"), ("vanillaexpanded.gravship", "Vanilla Gravship Expanded"), ("Van.Beasts", "Dark Ages: Beasts and Monsters") }
            .Select(m => m.Item2 + (CompatAuto.Active(m.Item1) ? " (active)" : " (not active)"))));

        // v1.0.39 (audit K16, ADR-0077)
        Note(l, "Mod update watch: " + ModPins.Status + ". When a mod changes code that a speed-up relies on, that speed-up stays off until the new code has been re-checked.");
        if (ModPins.Off.Count > 0 && l.ButtonText("Accept the changed mod code (only after Claude has re-checked it)")) ModPins.Accept();

        Section(l, "Combat Extended" + (Loaded("CETeam.CombatExtended") ? "  (loaded)" : "  (not loaded)"));
        CompatAuto.Row(l, s, "ceDeferMapGen", "Only with Combat Extended. CE keeps lists of tracked things sorted by position and adds each new thing by swapping it back one place at a time: ~10 s for the ~135,000 rocks and chunks of a new 1000x1000 map. While a map is being made, CE gets the things all at once at the end, in the order that gives exactly the same lists." + (CEDefer.Active ? "" : " (Combat Extended not loaded.)"));

        CompatAuto.Row(l, s, "skipEmptySaveGrids", "Combat Extended keeps two map grids (muzzle-flash light and danger) that write one value per map cell on every save, about 1 s together on a 1000x1000 map. When a grid holds nothing (no flash in the last 500 ticks, no danger left), it isn't written; Combat Extended rebuilds an empty grid when loading. One difference: Combat Extended lights up all old firing spots for about 8 seconds after a load; with the grid skipped they stay dark. This is the one option that changes what goes into a save file (only by leaving out empty data). Skipped so far: " + SaveTrims.Skipped + " grids (~" + (SaveTrims.SkippedMsEstimate / 1000.0).ToString("F1") + " s, both mods)");
        CompatAuto.Row(l, s, "ceAmmoProjectile", "Only with Combat Extended. \"Which projectile does the loaded ammo fire?\" is asked for every shot, aim check and tooltip; CE answers with a search that makes a small throwaway object each time. The same search is done with a plain loop. Same answer. Stands aside while another mod (e.g. the CE Performance Patch) patches it. Status: " + (CeCompat.Loaded ? CeCompat.AmmoStatus() : "Combat Extended not loaded"));
        CompatAuto.Row(l, s, "ceLightingStamp", "Only with Combat Extended. CE remembers the cover height and light it looked up for each map cell during the current tick, and the first lookup of every new tick wipes that memory for the whole map (two arrays of 1,000,000 cells, about 8 MB written per tick in a fight). Here only the cells looked up since the last wipe are put back, which leaves the arrays exactly as CE's wipe would; CE's own lookup code then runs unchanged. Same answers. Stands aside while another mod (e.g. the CE Performance Patch) patches it. Status: " + (CeCompat.Loaded ? CeCompat.LightingStatus() : "Combat Extended not loaded"));
        CompatAuto.Row(l, s, "compatCeLoadoutReuse", "Only with Combat Extended. When a colonist chooses a job, the game scores every option, tries the best one, and when it gives no job scores all the remaining ones again. CE's \"update my loadout\" option is expensive to score (it looks for loadout items across the map: ~1.8 ms on your colony) and was scored about twice per choice. Now its score is reused within the same choice. That is exact as long as nothing CE's score reads changes while the same choice is being made (only options that gave no job run in between). Checks itself now and then and turns itself off on any difference.");
        CompatAuto.Row(l, s, "ceRayCastSuppression", "Only with Combat Extended. For every flying bullet, every tick, CE finds the pawns near the bit of path it just flew (minus those near where it started) and suppresses them, building a new set object each time to do the \"minus\". Here one set is reused. Same pawns, same order, CE's own suppression code. Stands aside while another mod (e.g. the CE Performance Patch) patches it. Status: " + (CeCompat.Loaded ? CeCompat.SuppressionStatus() : "Combat Extended not loaded"));
        Check(l, "Idle CE turrets decide on a 15-tick beat (trim)", ref s.ceTurretIdleBeat,
            (CeCompat.Loaded ? "" : "(Combat Extended isn't loaded, so this does nothing.) ") + "Only with Combat Extended; a trim (the Balanced and Maximum presets turn it on; Vanilla-safe leaves it off). CE turrets with no target decide on every tick whether to start shooting, and search for a target each time (vanilla turrets: every 15 ticks). With this on, a CE turret without a target or forced target does that every 15 ticks. Turrets with a target still decide every tick, so their rate of fire is unchanged; an idle CE turret may react up to 15 ticks (0.25 s) later. Turrets with a search of their own, like CE's point defence, keep deciding every tick. Skipped: " + TurretIdle.CeDecisionSkips.ToString("N0") + " decisions, " + TurretIdle.CeBeatSkips.ToString("N0") + " searches.");

        Section(l, "Simple Baby Carry" + (Loaded("b4ttl3m3ds.simplebabycarry") ? "  (loaded)" : "  (not loaded)"));
        CompatAuto.Row(l, s, "compatSbcWorkScan", "Only with Simple Baby Carry. That mod patches the game's breastfeeding and tending job checks, so \"Work searches look only at pawns the job can be for\" stood aside for them (test Dec 9: breastfeeding searches 0.5-0.8 ms each, never finding a job without babies). Its patches were read: on those two jobs they only turn a candidate down, or accept a baby the colony should tend (the test the filter keeps), so the filter can run with them. Bottle feeding still stands aside (its patch can redirect that job). The filter's self-check still compares with the job check including that mod's patches. Restart after changing. Status: " + WorkScanFilter.Status);

        Section(l, "Dark Ages: Beasts and Monsters" + (Loaded("Van.Beasts") ? "  (loaded)" : "  (not loaded)"));
        CompatAuto.Row(l, s, "compatDaRocks", "Only with Dark Ages: Beasts and Monsters. A trim the player chose to have on automatically (ADR-0038). The mod's \"compacted steel\" ore rocks may hide an ironcasket beetle, so every one of them ticks every tick (test Dec 9: 539 rocks, about 0.16 ms per tick). While the beetle isn't emerging and the rock is healthy (or the beetle chance already failed), that tick does nothing, and the rock's health check also runs the moment it's damaged or mined. Such rocks are taken off the tick list and put back as soon as they're damaged into emerging, their health drops below the mod's threshold (checked every 250 ticks), or this is switched off. The difference: an emerging beetle can start a tick later. Nothing is saved. Status: " + DaRocks.Status);

        Section(l, "[LFS] UI Rethemed - Colonist Portrait" + (Loaded("LazyFridayStudio.UIRethemed.ColonistPortrait") ? "  (loaded)" : "  (not loaded)"));
        CompatAuto.Row(l, s, "compatLfsBar", "Only with [LFS] UI Rethemed - Colonist Portrait, which draws its own colonist bar in every picture: 1.1-1.4 ms with 20 colonists, half of the game's own interface (tests Dec 21-22). With this on, \"Colonist bar\" (Drawing and UI tab, sets how often) works for its bar too: it is drawn at most every 250 ms, because its warnings pulse, and shown again as it was in between. It is drawn in every picture while the mouse is over it, while a mouse button is down, while something in it moves, and for two seconds after; selecting, drafting and colonists coming or going show at once. " + (s.compatLfsBar && s.barPictureMs > 0 ? "Now: " + BarPicture.Status + "." : ""));

        Section(l, "Project RimFactory - Drones" + (Loaded("spdskatr.projectrimfactory.drones") ? "  (loaded)" : "  (not loaded)"));
        CompatAuto.Row(l, s, "compatDroneStations", "Only with Project RimFactory's drones. A drone station looks for work by making a whole drone, letting it search and destroying it again when there was nothing: 13-30 ms per try (test Dec 22: three stations, 0.09 ms per tick, and a small stutter each time). The station waits longer after every failed try, up to 570 ticks. With this on the wait goes on growing, up to 2000 ticks (33 seconds at normal speed). When a drone finds work the shortest wait comes back, and any order of yours (a designation, a blueprint, a bill, a zone, something you place or paint on the map) and the station's own settings bring back the mod's own waits. A trim: a station that found nothing for a long time can notice new work without an order, like something dropped, later than before. Needs the work search memory (Colony tab). " + DroneStations.Status + $", longer waits so far: {DroneStations.Longer:N0}.");

        Section(l, "Dubs Bad Hygiene" + (Loaded("dubwise.dubsbadhygiene") ? "  (loaded)" : "  (not loaded)"));
        CompatAuto.Row(l, s, "compatDbhSewage", "Dubs Bad Hygiene visits ~600 map cells per tick (on 1000x1000) and, for each, makes a small helper object before checking whether the cell has any sewage; with none, it just sets the cell to 0. That's several MB of garbage per second at high speed, which makes the game's memory cleanups (the long freezes) come sooner. The same check now runs first without the object. Same result. Status: " + DbhCompat.Status + $", {DbhCompat.Skipped:N0} empty cells handled");


        Section(l, "Exosuit Framework" + (Loaded("Aoba.Exosuit.Framework") ? "  (loaded)" : "  (not loaded)"));
        CompatAuto.Row(l, s, "compatExosuitGantry", "Only with Exosuit Framework. When a colonist looks for work, that mod asks up to six questions about its gantries (carry a pilot, repair, reload, modules...). For each one the game first tests every wall, door and lamp around the colonist (\"is it a gantry?\") before it looks at the gantries: 1.4-3.4 ms per question, 46% of all work-search time in a test on Dec 22, without finding a job once. With this on, the gantries are asked first, and the search is skipped when none of them has work for the colonist. Same jobs. With a gantry on another map (for example inside a vehicle) the game always searches. Checks itself against the game's search now and then. Skipped so far: " + ExosuitCompat.Skipped.ToString("N0") + ", left to the game: " + ExosuitCompat.Searched.ToString("N0"));

        Section(l, "True Levels" + (Loaded("TrueLevels.Mod") ? "  (loaded)" : "  (not loaded)"));
        CompatAuto.Row(l, s, "compatBillsIgnoreRadius", "True Levels measures a bill's ingredient search radius its own way (as if the levels were stacked, with a per-bill choice to use other floors). Our \"bills: fail at once when ingredients don't exist\" counts ingredients within the radius in a straight line, so it could give up on a bill True Levels would find ingredients for. With this on, that count leaves the radius out (ingredients anywhere on the map count), and the Maximum preset's \"bills search from a list\" leaves radius-limited bills to the game. Counting more can only make the early give-up happen less often; bills set to unlimited radius aren't affected.");

        Section(l, "Vehicle Map Framework" + (Loaded("OELS.VehicleMapFramework") ? "  (loaded)" : "  (not loaded)"));
        CompatAuto.Row(l, s, "compatBillsAllMaps", "Vehicle Map Framework lets colonists use ingredients on another map (a vehicle's interior and the map outside it). Our \"bills: fail at once when ingredients don't exist\" counted only the workbench's map, so it could give up on a bill whose ingredients are in a vehicle. With this on, it counts ingredients on every map, and the Maximum preset's \"bills search from a list\" leaves bills to the game while there is more than one map. Counting more can only make the early give-up happen less often.");
        CompatAuto.Row(l, s, "compatVmfCamera", "Only with Vehicle Map Framework. That mod changes the camera's update (so the camera can pan beyond a vehicle's small map), so the wider zoom range on the Camera tab stood aside. Its change was read: it only changes how far the camera may pan on a vehicle's map and never touches the zoom range, zoom size or zoom steps, which is all the wider zoom changes. Any other camera patch from it, or from another camera mod (Simple Camera Setting, Camera+...), still makes the wider zoom stand aside. Restart after changing. Zoom range: " + CameraFeatures.ZoomStatus);
        CompatAuto.Row(l, s, "compatVmfHuntCheck", "Only with Vehicle Map Framework. That mod patches the game's \"best place to shoot from\" search, so \"Hunting check stops at the first place to shoot from\" stood aside (test Dec 10: hunters' work searches 88 ms on average, up to 0.4 s). Its patch was read: when the hunter and the animal are on different maps (one inside a vehicle) it answers with its own copy of the search and skips the game's; otherwise the game's search runs unchanged. The speed-up only works inside the game's search, which that copy never uses, so the answers are the same. Any other patch from that mod on the search still makes the speed-up stand aside, and its self-check still compares with the full search. Restart after changing. Status: " + HuntCheckFast.Status);

        Section(l, "Vanilla Gravship Expanded" + (Loaded("vanillaexpanded.gravship") ? "  (loaded)" : "  (not loaded)"));
        CompatAuto.Row(l, s, "skipEmptySaveGridsVge", "Vanilla Gravship Expanded keeps a vacuum-barrier roof color for every map cell (1,000,000 here) and writes all of them on every save, about 0.8 s. While every cell still has the default color, the grid isn't written; the mod rebuilds the same default grid when loading. This changes what goes into a save file (only by leaving out default data).");
    }

    // ---------------- tools (status, memory, profiling, bug finder) ----------------
    /// <summary>What the speed-ups did so far: on the Tools tab and in every test summary (v1.0.62).</summary>
    internal static IEnumerable<string> StatusLines()
    {
        yield return "Patches: " + Patches.Status;
        yield return $"Check only things near the view: {NearThings.ThingsLeftOut:N0} thing checks skipped. Map labels: {OverlayFast.LastChecked:N0} of {OverlayFast.LastTotal:N0} labelled things looked at last frame. Map generation timer: {(Settings.profileMapGen ? MapGenProfiler.StepsTimed + " steps timed" : "off")}";
        yield return $"Resting loners: {HerdLod.LonersNow:N0} paused now, {HerdLod.LonerNaps:N0} pauses so far";
        yield return $"Wildlife LOD: {WildlifeLod.LightTicks:N0} light ticks (still), {WildlifeLod.LightTicksMoving:N0} (walking), {WildlifeLod.FullTicks:N0} full";
        yield return $"Herds: {HerdLod.LiveFollowers:N0} following now ({HerdLod.OffTickList:N0} off the tick list), {HerdLod.HerdsFormed:N0} formed, {HerdLod.Releases:N0} woken";
        yield return $"Wander jumps: {WanderJump.Jumps:N0} done, {WanderJump.Active:N0} on the way, {WanderJump.Interrupted:N0} interrupted, {WanderJump.FollowersMoved:N0} followers moved";
        yield return $"Wild plants: {PlantBatch.Batched:N0} batched updates, {PlantBatch.Skipped:N0} skipped";
        yield return $"Alert batches skipped: {UiTrims.AlertBatchesSkipped:N0}";
        yield return $"Bills: things held in containers listed {BillScan.HeldWalks:N0} times, reused {BillScan.HeldReused:N0} times in the same tick; storage first {BillScan.Searches:N0} ({BillScan.QuickFails:N0} not in storage, {BillScan.OutsideSearches:N0} outside searches, {BillScan.OutsideWaits:N0} waits); list search {BillScan.ListHits:N0} found, {BillScan.ListNone:N0} answered \"nothing usable\" without the game's full search ({BillScan.ListNoneChecks:N0} checked against it{(BillScan.ListNoneBroken.Length > 0 ? ", OFF: " + BillScan.ListNoneBroken : "")}); game\'s full search used: {BillScan.GamePathSummary()}; fail-fast {BillScan.MapChecks:N0} checks, {BillScan.MapQuickFails:N0} failed without a map search, self-checks {BillScan.SelfChecks:N0}{(BillScan.FailFastBroken.Length > 0 ? " (OFF this session: " + BillScan.FailFastBroken + ")" : "")}{(BillScan.StepAsideReason.Length > 0 ? " [" + BillScan.StepAsideReason + "]" : "")}; {BillWake.Counts}";
        yield return "Work searches: " + WorkSkip.Counts;
        yield return "Refuelling waits for fuel: " + RefuelWake.Counts;
        yield return $"Drone stations: {DroneStations.Status}, longer waits {DroneStations.Longer:N0} times. Bed checks left out: {BedCheck.Skipped:N0}";
        yield return "World outside the map: " + WorldTurns.Status;
        yield return $"People drawn anew less often: {KeptPeople.Status}. Colonist bar: {BarPicture.Status}";
        yield return $"Reservations answered fast: {ReservationIndex.FastAnswers:N0}. Region moves skipped: {ColonyFast.RegionMovesSkipped:N0}. Beauty cached/computed: {ColonyFast.BeautyHits:N0}/{ColonyFast.BeautyMisses:N0}. Full storage cells skipped: {ColonyFast.StoreHits:N0}. Work candidates rejected early: {ColonyFast.WorkPrechecksRejected:N0}. Text cached/measured: {TextCache.Hits:N0}/{TextCache.Misses:N0}";
        yield return $"Spawned-thing removals: {FastSpawnedRemove.FastRemovals:N0} ({FastSpawnedRemove.UnorderedRemovals:N0} instant). List removals: {FastListRemove.FastHits:N0}, index rebuilds: {FastListRemove.Rebuilds:N0}";
        yield return $"Ice: {FastIce.Ticks:N0} ticks, {FastIce.Visits:N0} cells, {FastIce.WarmSkips:N0} skipped. Gas: {(FastGas.Owner.Length > 0 ? "handled by " + FastGas.Owner + ", " : "")}{FastGas.Ticks:N0} ticks, {FastGas.Visits:N0} cells";
        yield return $"World pawns: {WorldPawnTrims.ExtraMothballed:N0} extra mothballed, {WorldPawnTrims.EarlyPasses:N0} early passes. Pawn graphics prepared ahead: {PawnPrewarm.Prepared:N0}";
        yield return $"Path searches since launch: {Stats.LifetimeSearches:N0} (fast: {Stats.LifetimeFast:N0}; counted only while path stats, the slow path log or heat maps are on)";
    }

    private static void DrawTools(Listing_Standard l, BigMapPathingSettings s)
    {
        Section(l, "Status");
        foreach (var line in StatusLines()) Note(l, line);

        Section(l, "Memory");
        GcTuner.DrawSettings(l);

        Section(l, "Profiling and logs", "For measuring only; none of this makes the game faster. Unticked profilers aren't installed after a restart.");
        // v0.66 profiler presets: one row of buttons, each switches everything off first, then on for one kind of problem
        Note(l, "Profiler presets (separate from the speed presets): Current: " + ProfilerPresets.Current(s));
        {
            Rect row = l.GetRect(28f);
            const int general = 8; // v0.87.2: the rest are ready-made tests, on their own row
            float w = row.width / general;
            for (int i = 0; i < general; i++)
            {
                Rect b = new Rect(row.x + i * w, row.y, w - 4f, row.height);
                if (Widgets.ButtonText(b, ProfilerPresets.Names[i])) ProfilerPresets.Apply(s, i);
                TooltipHandler.TipRegion(b, ProfilerPresets.Tips[i]);
            }
            l.Gap(4f);
            Rect row2 = l.GetRect(28f);
            Widgets.Label(row2.LeftPart(0.2f), "Ready-made tests:");
            int tests = ProfilerPresets.Names.Length - general;
            float w2 = row2.width * 0.8f / System.Math.Max(1, tests);
            for (int i = 0; i < tests; i++)
            {
                Rect b = new Rect(row2.x + row2.width * 0.2f + i * w2, row2.y, w2 - 4f, row2.height);
                if (Widgets.ButtonText(b, ProfilerPresets.Names[general + i])) ProfilerPresets.Apply(s, general + i);
                TooltipHandler.TipRegion(b, ProfilerPresets.Tips[general + i]);
            }
            l.Gap(4f);
            // v0.95 automated tests: the ready-made test above picks the profilers (restart); this row plays the test
            Rect row3 = l.GetRect(28f);
            Widgets.Label(row3.LeftPart(0.2f), "Run a test now:");
            if (Current.ProgramState != ProgramState.Playing)
                Widgets.Label(row3.RightPart(0.8f), "(load a save first)");
            else if (TestRunner.Running)
            {
                if (Widgets.ButtonText(new Rect(row3.x + row3.width * 0.2f, row3.y, row3.width * 0.8f - 4f, row3.height), "Stop the test")) TestRunner.Stop("stopped by you");
            }
            else
            {
                var kinds = new[] { TestRunner.Kind.Arrivals, TestRunner.Kind.BattleFirst, TestRunner.Kind.BattleRepeat, TestRunner.Kind.Freezes };
                string[] tips =
                {
                    "Needs the \"Stutter test\" profilers (press it above, restart, load). 10 minutes at Superfast: a traveler group at 2:00, a trader caravan at 3:30, a raid at 5:00 and a trade request quest at 6:30, each from a fixed random seed. Every step is written with its time to tests.csv. At the end the game pauses and the summary and a copy of the game log are written.",
                    "Needs the \"CE battle test\" profilers. Saves the game as \"BMP-battle\" first, then spawns the armed colonists (drafted, around your first colonist) and a raid of the chosen points a short walk away, from a fixed random seed, and runs at normal speed for the chosen time. Autosaves are held meanwhile.",
                    "The same battle again: load \"BMP-battle\" first (e.g. with another mod list), then press this. Same seed, so the same pawns spawn in the same places. Doesn't save.",
                    "Needs the \"Freezes test\" profilers. 10 minutes at Superfast with one autosave at 5:00.",
                };
                float bw = row3.width * 0.8f / kinds.Length;
                for (int i = 0; i < kinds.Length; i++)
                {
                    Rect b = new Rect(row3.x + row3.width * 0.2f + i * bw, row3.y, bw - 4f, row3.height);
                    if (Widgets.ButtonText(b, TestRunner.Title(kinds[i]))) TestRunner.Start(kinds[i]);
                    TooltipHandler.TipRegion(b, tips[i] + "\n\nThe test changes the running game: don't save afterwards.");
                }
            }
            l.Gap(4f);
            Note(l, "    Automated test: " + TestRunner.Status);
            // v1.0.34 (audit K2, ADR-0072): calm A/B inside one game
            if (Current.ProgramState == ProgramState.Playing && !TestRunner.Running)
            {
                if (CalmAB.Running ? l.ButtonText("    Stop the calm A/B test") : l.ButtonText("    Calm A/B speed test: Vanilla-safe values vs your settings (~9 game hours)"))
                {
                    if (CalmAB.Running) CalmAB.Stop(); else CalmAB.Start();
                }
                if (CalmAB.Status.Length > 0) Note(l, "        " + CalmAB.Status);
            }
            s.testDefenders = IntSlider(l, $"        Battle test: {s.testDefenders} armed colonists", s.testDefenders, 5, 60, "How many armed, drafted colonists the battle test spawns. Default 20.");
            s.testRaidPoints = IntSlider(l, $"        Battle test: raid of {s.testRaidPoints} points", s.testRaidPoints, 500, 20000, "Raid strength. Default 5,000.") / 100 * 100;
            s.testBattleSeconds = IntSlider(l, $"        Battle test: {s.testBattleSeconds} s of fighting", s.testBattleSeconds, 60, 900, "Real seconds at normal speed after the spawn. Default 300.");
        }
        // v1.0.60 (ADR-0095)
        if (l.ButtonText(XRay.Busy ? "X-ray: " + XRay.Status : "Record a minute of play (X-ray)") && !XRay.Busy) XRay.Arm("play", 60);
        Note(l, "    X-ray: records everything the game, the engine and every mod do for a minute, with .NET's own profiler. Nothing has to be switched on before and no restart is needed: press it, close this window and play on; it starts when the game runs. Best in a moment that feels slow, like a raid. The game runs slower while it records; leaving the game ends it. Send the xray_ files to Claude." + (XRay.Status.Length > 0 && !XRay.Busy ? " Last one: " + XRay.Status : ""));
        if (l.ButtonText("Turn off all logging and profilers"))
        {
            s.writeStats = s.writeSpeed = s.profilePlants = s.profilePawns = s.profileMap = s.profileStats = s.profileWorld = false;
            s.profileWorkGivers = s.modCost = s.profileFrame = s.profileUi = s.profileMapGen = s.profileCombat = s.pathHeatmaps = s.profileSpikes = s.profileThings = s.profileEvents = s.profileDiag = s.profileDetail = false;
            s.profileStoryteller = false; StorytellerProfiler.Sync(); s.profileLookups = false;
            s.slowPathMs = 0; s.hitchMs = 0;
            s.verifyMode = false; s.rateLog = false; s.watchGameUpdates = false;
            Verify.Configure(false, s.verifyRate);
            ModCost.Sync(); WorkGiverProfiler.Sync(); BillProfiler.Sync(); // v1.0.23 (audit A10/G8): unhook the on-demand ones now
            Messages.Message("Big Map Pathing: all logging and profilers off. Restart the game to remove the profilers completely.", MessageTypeDefOf.NeutralEvent, false);
        }
        Check(l, "Speed log (speed.csv)", ref s.writeSpeed,
            "One line every 5 seconds: real TPS, FPS, how busy the simulation is. Cheap; keep it on when comparing speed.");
        Check(l, "Diagnostics (diag.csv, herds.csv, work_searches.csv, mods.csv)", ref s.profileDiag,
            "Every 5 seconds: memory allocated and garbage collections, pawn counts by kind and how many get light updates, herds and plant batching, region rebuilds, each colonist's job searches, and the cost of each mod summed from the profiler timers that are on. Installed at startup: restart after switching it on (or off, to remove its hooks).");
        Check(l, "Event timeline (events.csv)", ref s.profileEvents, "Letters, incidents, cold snaps, weather, raids and groups. Installed at startup: restart after switching it on (or off, to remove its hooks).");
        s.hitchMs = IntSlider(l, s.hitchMs == 0 ? "Hitch catcher: off" : $"Hitch catcher: log ticks or frames slower than {s.hitchMs} ms (hitches.csv)", s.hitchMs, 0, 250,
            "Breaks each hitch down by the timers of the profilers that are on, every part of the game tick (profile_ticks.csv) and any single thing whose tick took 2 ms or more. Turning it on needs a restart. Caught: " + Hitches.Caught.ToString("N0"));
        s.slowPathMs = IntSlider(l, s.slowPathMs == 0 ? "Slow path log: off" : $"Slow path log: searches over {s.slowPathMs} ms (slow_paths.csv)", s.slowPathMs, 0, 100,
            "Logged so far: " + SlowPathLog.Logged.ToString("N0"));
        if (s.slowPathMs > 0)
            Check(l, "    Heat map pictures of slow searches", ref s.pathHeatmaps,
                "For slow searches (at most one every 2 seconds), saves a picture of the map: orange = cells the search explored, yellow = reached, white = path, green = start, magenta = goal, black = impassable, blue = water, grey = snow. Keeps the newest 60. Written: " + PathHeatmap.Written.ToString("N0"));
        Check(l, "Path search stats (stats.csv)", ref s.writeStats);

        Note(l, "Profilers (restart required; they slow the game while on):");
        Check(l, "    Thing ticks (profile_things.csv)", ref s.profileThings, "How long each kind of thing spent ticking, every 5 seconds.");
        Check(l, "    Pawn ticks (profile_pawns.csv)", ref s.profilePawns);
        Check(l, "    Pawn lookups (profile_lookups.csv)", ref s.profileLookups, "Counts how often the game and mods ask a pawn \"do you have this condition / gene / skill / need\" and how many list entries each question walks, to see whether faster lookups would be worth building. Status: " + LookupCounter.Status);
        Check(l, "    Detailed pawn timers (per method, per work type)", ref s.profileDetail, "Needs pawn ticks on.");
        if (s.profileDetail && l.ButtonText("    Detailed timers measure: " + PawnProfiler.TargetName(s.detailTarget) + " (click to change)"))
            s.detailTarget = (s.detailTarget + 1) % 4; // v1.0.34: + colony mechanoids
        Check(l, "    Map systems (profile_map.csv)", ref s.profileMap);
        Check(l, "    Per-frame drawing incl. lighting (profile_frame.csv)", ref s.profileFrame);
        Check(l, "    Interface (profile_ui.csv)", ref s.profileUi,
            "Times everything the interface draws and updates each frame: colonist bar (and mods replacing it), alerts, buttons, open windows and the inspect pane, labels and overlays on the map, readouts, letters, the camera, and every other mod's patch on them.");
        Check(l, "    World ticks + world pawn census (profile_world.csv, world_pawns.csv)", ref s.profileWorld);
        Check(l, "    Plant ticks (profile_plants.csv)", ref s.profilePlants);
        Check(l, "    Stat lookups (profile_stats.csv)", ref s.profileStats);
        Check(l, "    Turrets and combat (profile_combat.csv)", ref s.profileCombat);
        Check(l, "    Work givers: each kind of work's search cost (work_givers.csv, bills.csv)", ref s.profileWorkGivers,
            "For every colonist work search: how long each kind of work took to check and scan, how often it found a job and the slowest single scan. Works without a restart. Searches timed: " + WorkGiverProfiler.Searches.ToString("N0"));
        WorkGiverProfiler.Sync(); BillProfiler.Sync();
        Check(l, "    Storyteller: what slows down the arrival of quests and raids (storyteller.csv, storyteller_totals.csv)", ref s.profileStoryteller,
            "Times the storyteller's deciding step: each storyteller part, each incident's 'can it happen now' check, each quest test run, the random quest pick, threat points and the incident itself. "
            + "Every storyteller update slower than the limit below writes one row with its biggest parts; storyteller_totals.csv sums the whole session. Works without a restart. "
            + $"Slow updates caught: {StorytellerProfiler.SlowTicks:N0} of {StorytellerProfiler.StorytellerTicks:N0}, slowest {StorytellerProfiler.SlowestMs:F0} ms");
        if (s.profileStoryteller)
            s.storytellerSpikeMs = IntSlider(l, $"        Log storyteller updates slower than {s.storytellerSpikeMs} ms", s.storytellerSpikeMs, 10, 1000, "Default 200 ms.");
        StorytellerProfiler.Sync();
        Check(l, "    Map generation, each step (mapgen.csv)", ref s.profileMapGen,
            "Times every step of creating a new map (terrain, rocks, rivers, plants, animals, ruins, mod steps...) plus building map components and the final setup, and writes one block per new map to mapgen.csv. During normal play its ~90 hooks stay in place and cost a little on every call of those methods (map, region and spawn functions), so switch it off when not testing map generation. Needs a restart.");
        Check(l, "    Rare spikes and saves (profile_spikes.csv, saves.csv)", ref s.profileSpikes,
            "Times one-off heavy work outside the normal updates (new pawns and outfits, quests, incidents, map generation, saving) so the hitch catcher can name it, and breaks every save down by part.");

        Section(l, "Bug finder");
        Check(l, "Watch for game updates", ref s.watchGameUpdates,
            "Keeps a fingerprint of every game method the mod patches (gamewatch.txt). After a game update it compares them and lists any that changed in the log and here. Costs nothing between updates. Takes effect at the next start.");
        Note(l, GameWatch.Status);
        foreach (string c in GameWatch.Changed) Note(l, "    changed: " + c);
        Note(l, "Copied game methods: " + CopyPins.Status + (CopyPins.Aside.Count == 0 ? "" : $"; {CopyPins.Aside.Count} not installed")); // v1.0.30 (audit B2)
        foreach (string c in CopyPins.Aside) Note(l, "    " + c);
        bool vBefore = s.verifyMode; int rBefore = s.verifyRate;
        Check(l, "Paranoid mode: double-check a sample of answers against vanilla", ref s.verifyMode,
            "Takes 1 in N of the mod's fast answers, asks vanilla the same question and logs any difference (mismatches.csv). Every few thousand ticks it also checks the gas and ice trackers against the whole map. Costs about 1/N of vanilla's price on top while on; nothing while off. Takes effect at once.");
        if (s.verifyMode)
        {
            int[] rates = { 64, 256, 1024, 4096 };
            int idx = System.Array.IndexOf(rates, s.verifyRate); if (idx < 0) idx = 2;
            idx = IntSlider(l, $"    Check 1 in {rates[idx]} answers" + (idx == 0 ? " (thorough)" : idx == 3 ? " (lightest)" : ""), idx, 0, 3);
            s.verifyRate = rates[idx];
        }
        if (s.verifyMode != vBefore || s.verifyRate != rBefore) Verify.Configure(s.verifyMode, s.verifyRate);
        Note(l, Verify.Summary());
        foreach (string line in Verify.Lines()) Note(l, "    " + line);
        Check(l, "Rate log (rates.csv)", ref s.rateLog,
            "Real outcomes per game day (snow, rain on filth, fires, fallout, shamblers, eggs, plants), to check that options which work less often keep vanilla's rates. Restart required.");
        if (s.rateLog && !RateLog.Installed) Note(l, "Restart the game to start the rate log.");

        l.Gap(8f);
        Note(l, "Output folder: " + System.IO.Path.GetDirectoryName(Stats.FilePath));
    }
}
