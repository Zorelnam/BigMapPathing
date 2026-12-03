using System.Collections.Generic;
using RimWorld;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace BigMapPathing;

public class BigMapPathingSettings : ModSettings
{
    // Exact optimizations
    public bool fastReset = true;
    public bool fastListRemove = true;
    public bool fastSpawnedRemove = true;
    public bool fastSpawnedSearch = true;
    public bool spawnedUnordered = true;
    public int slowPathMs = 0;
    public bool speedAwareHeuristic = true;
    public bool terrainAwareHeuristic = true;
    public bool longTripColonist = true;
    public bool fastGas = true;

    // Wildlife LOD
    public bool wildlifeLod = true;
    public int lodInterval = 4;
    public bool lodMoving = true;
    public int deepWildInterval = 60;

    // Map systems (v0.8)
    public int windInterval = 10;
    public int groundWeatherFactor = 4;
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
    public bool prewarmPawnGraphics = true;
    public int superfastMultiplier = 6;
    public int ultrafastMultiplier = 15;
    public bool neverSlowDown = false;
    public bool deepOthers = false;
    public bool deepColonyAnimals = false;
    public bool fastReservations = true;
    public bool fastRegionMoves = true;
    public bool fastNearCellSearch = true;
    public bool hostileLod = true;
    public bool lodDowned = true;
    public bool adaptiveLod = true;
    public int autosaveRealMinutes = 10;
    public bool fastApparelPicks = true;
    public bool idleIdeoSkip = true;
    public bool skipEmptySaveGrids = true;
    public bool gcTuneApplied = false; // v0.30: remembers that the GC tuning button was used
    public bool gcRelaunch = false; // v0.33: restart once at launch with DOTNET_GCgen0size
    public bool profileThings = false;
    public bool profileSpikes = false;
    public bool fastBeauty = true;
    public bool fastStorageCells = true;
    public bool fastMood = true;
    public bool fastWorkScans = true;
    public bool guiTextCache = true;
    public bool skipEdgeClippers = true;
    public bool skipFullSnow = true;
    public bool skipOffscreenFlecks = true;
    public int workSkipTicks = 600;

    // Profiling
    public bool writeStats = false;
    public bool writeSpeed = false; // v0.35: speed.csv on its own switch
    public bool profilePlants = false;
    public bool profilePawns = false;
    public bool profileMap = false;
    public bool profileStats = false;
    public bool profileDetail = false;
    public int detailTarget = 0; // v0.29: 0 colonists, 1 hostiles, 2 all other pawns
    public int settingsVersion = 0;
    public bool profileWorld = false;
    public bool profileFrame = false;
    public bool profileCombat = false;
    public int hitchMs = 0;
    public bool pathHeatmaps = false;
    public bool profileEvents = false;
    public bool profileDiag = false;
    public int haulRecheckInterval = 4;

    // Off-screen nature in groups (v0.38, experimental, off by default)
    public bool herdLod = false;
    public bool wanderJump = false;
    public bool billsFromStorage = false;
    public int herdRadius = 10;
    public int herdWakeRange = 30;
    public int plantBatch = 1;

    // Bug finder (v0.36)
    public bool watchGameUpdates = true;
    public bool verifyMode = false;
    public int verifyRate = 1024;
    public bool rateLog = false;

    public override void ExposeData()
    {
        Scribe_Values.Look(ref fastReset, "fastReset", true);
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
        Scribe_Values.Look(ref gcTuneApplied, "gcTuneApplied", false);
        Scribe_Values.Look(ref gcRelaunch, "gcRelaunch", false);
        Scribe_Values.Look(ref profileThings, "profileThings", false);
        Scribe_Values.Look(ref profileSpikes, "profileSpikes", false);
        Scribe_Values.Look(ref fastBeauty, "fastBeauty", true);
        Scribe_Values.Look(ref fastStorageCells, "fastStorageCells", true);
        Scribe_Values.Look(ref fastMood, "fastMood", true);
        Scribe_Values.Look(ref fastWorkScans, "fastWorkScans", true);
        Scribe_Values.Look(ref guiTextCache, "guiTextCache", true);
        Scribe_Values.Look(ref skipEdgeClippers, "skipEdgeClippers", true);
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
        Scribe_Values.Look(ref wildlifeLod, "wildlifeLod", true);
        Scribe_Values.Look(ref lodInterval, "lodInterval", 4);
        Scribe_Values.Look(ref lodMoving, "lodMoving", true);
        Scribe_Values.Look(ref deepWildInterval, "deepWildInterval", 60);
        Scribe_Values.Look(ref windInterval, "windInterval", 10);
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
        Scribe_Values.Look(ref profileMap, "profileMap", false);
        Scribe_Values.Look(ref profileStats, "profileStats", false);
        Scribe_Values.Look(ref profileDetail, "profileDetail", false);
        Scribe_Values.Look(ref detailTarget, "detailTarget", 0);
        Scribe_Values.Look(ref settingsVersion, "settingsVersion", 0);
        Scribe_Values.Look(ref watchGameUpdates, "watchGameUpdates", true);
        Scribe_Values.Look(ref herdLod, "herdLod", false);
        Scribe_Values.Look(ref wanderJump, "wanderJump", false);
        Scribe_Values.Look(ref billsFromStorage, "billsFromStorage", false);
        Scribe_Values.Look(ref herdRadius, "herdRadius", 10);
        Scribe_Values.Look(ref herdWakeRange, "herdWakeRange", 30);
        Scribe_Values.Look(ref plantBatch, "plantBatch", 1);
        Scribe_Values.Look(ref verifyMode, "verifyMode", false);
        Scribe_Values.Look(ref verifyRate, "verifyRate", 1024);
        Scribe_Values.Look(ref rateLog, "rateLog", false);
    }
}

public class BigMapPathingMod : Mod
{
    public static BigMapPathingSettings Settings = null!;
    public const string ModVersion = "0.42.0";
    private static Vector2 scroll, scroll2;
    private static float viewHeight = 3000f, viewHeight2 = 1500f;
    private static int tab; // v0.35: 0 optimizations, 1 profiling & logs
    private static string lastAction = "";

    public BigMapPathingMod(ModContentPack content) : base(content)
    {
        Settings = GetSettings<BigMapPathingSettings>();
        GcTuner.MaybeRelaunch(); // v0.33: may restart the game (only if the player turned it on)
        if (Settings.settingsVersion < 2)
        {
            // v0.14.2: profiling is for testing; switch all of it off once for existing installs.
            Settings.writeStats = Settings.profilePlants = Settings.profilePawns = Settings.profileMap = false;
            Settings.profileStats = Settings.profileWorld = Settings.profileFrame = Settings.profileDetail = false;
            Settings.slowPathMs = 0;
            Settings.settingsVersion = 2;
            WriteSettings();
        }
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
        if (Settings.profileFrame) try { MapProfiler.ApplyFrame(harmony); }
        catch (System.Exception e) { Log.Error($"[BigMapPathing] Frame profiler failed (fixes still active): {e}"); }
        if (Settings.profileSpikes) try { SpikeProfiler.Apply(harmony); }
        catch (System.Exception e) { Log.Error($"[BigMapPathing] Spike profiler failed (fixes still active): {e}"); }
        if (Settings.profileSpikes) try { SaveProfiler.Apply(harmony); }
        catch (System.Exception e) { Log.Error($"[BigMapPathing] Save breakdown failed (fixes still active): {e}"); }
        if (Settings.profileThings) try { ThingProfiler.Apply(harmony); }
        catch (System.Exception e) { Log.Error($"[BigMapPathing] Thing tick timer failed (fixes still active): {e}"); }
        if (Settings.profileCombat) try { CombatProfiler.Apply(harmony); }
        catch (System.Exception e) { Log.Error($"[BigMapPathing] Combat profiler failed (fixes still active): {e}"); }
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
        GameWatch.Run(harmony, ModVersion); // last: sees every patch made above
        FastSearch.SpeedAware = Settings.speedAwareHeuristic;
        FastSearch.TerrainAware = Settings.terrainAwareHeuristic;
        FastSearch.LongTripColonist = Settings.longTripColonist;
        NearCellFast.Enabled = Settings.fastNearCellSearch;
    }

    public override string SettingsCategory() => "Big Map Pathing";

    private static int IntSlider(Listing_Standard l, string label, int value, int min, int max, string? tip = null)
    {
        Rect r = l.Label(label);
        if (tip != null) TooltipHandler.TipRegion(r, tip);
        return (int)System.Math.Round(l.Slider(value, min, max));
    }

    private static void Header(Listing_Standard l, string text)
    {
        l.GapLine();
        Text.Font = GameFont.Medium;
        l.Label(text);
        Text.Font = GameFont.Small;
    }

    public override void DoSettingsWindowContents(Rect inRect)
    {
        var s = Settings;
        // v0.35: two tabs: the optimizations, and everything for measuring (profilers and logs).
        Rect body = new Rect(inRect.x, inRect.y + 32f, inRect.width, inRect.height - 32f);
        var tabs = new List<TabRecord>
        {
            new TabRecord("Optimizations", () => tab = 0, tab == 0),
            new TabRecord("Profiling & logs", () => tab = 1, tab == 1),
        };
        TabDrawer.DrawTabs(body, tabs);
        Rect inner = body.ContractedBy(6f);
        ref Vector2 sc = ref (tab == 0 ? ref scroll : ref scroll2);
        float vh = tab == 0 ? viewHeight : viewHeight2;
        Rect view = new Rect(0f, 0f, inner.width - 20f, vh);
        Widgets.BeginScrollView(inner, ref sc, view);
        var l = new Listing_Standard { maxOneColumn = true }; // without this, rows past the view's height wrapped into an off-screen second column
        l.Begin(view);

        if (tab == 0)
        {
        Header(l, "Exact optimizations (no gameplay change)");
        l.CheckboxLabeled("Fast path search reset", ref s.fastReset,
            "Vanilla clears a node array the size of the whole map before every path search. Only the cells a search touches are reset instead. Identical paths.");
        l.CheckboxLabeled("Fast thing removal (map thing lists)", ref s.fastListRemove,
            "Removing anything from the map searched lists of every thing one by one. Positions are indexed instead. Same result and order.");
        l.CheckboxLabeled("Fast spawned-things search", ref s.fastSpawnedSearch,
            "Removing a thing from the list of every spawned thing used a slow generic search. A direct reference scan is used instead. Same result and order.");
        l.CheckboxLabeled("Instant spawned-things removal (internal list order may change)", ref s.spawnedUnordered,
            "Removing anything from the map also removes it from the map's list of every spawned thing, shifting the rest of a ~300k list. With this on it swaps the last entry into the hole instead (like the game's other thing lists already do), found through a position index. Only the order of that internal list changes.");
        l.CheckboxLabeled("Fast gas grid", ref s.fastGas,
            "While any gas exists (one rotting corpse's stink is enough), vanilla visits ~47,000 cells per tick on a 1000x1000 map to spread and fade it (~1 ms per tick). Only cells that actually hold gas are visited instead, in the same order. Identical gas and random numbers.");
        l.CheckboxLabeled("Freezing: only visit water and cells near ice", ref s.freezeWaterOnly,
            "Odyssey's freezing/melting checks temperature and room for ~600 random cells per tick on a 1000x1000 map. Only water, freezable terrain, ice and cells within 3 of ice can ever change, so only those are visited (same order), from a candidate list refreshed every ~250 ticks.");

        Header(l, "Colony");
        l.CheckboxLabeled("Faster outfits for new pawns (raids, visitors, traders)", ref s.fastApparelPicks,
            "New pawns get their clothes one item at a time from every apparel x material combination. Vanilla re-checks every combination and rolls a random number for each one on every pick (~15 ms per pawn with big apparel mod lists). With this on, the checks are done once per outfit and each pick is a single roll. Every item keeps exactly the same chance.");
        l.CheckboxLabeled("Faster saves: skip empty mod grids", ref s.skipEmptySaveGrids,
            "Some mods keep map grids (vacuum-barrier roof colors, muzzle-flash light, danger) that write one value per map cell (1,000,000 here) on every save, about 1.8 s together. When a grid holds nothing (default colors, no flash in the last 500 ticks, no danger left), it isn't written; those mods rebuild the same empty grid when loading. Skipped so far: " + SaveTrims.Skipped + " (~" + (SaveTrims.SkippedMsEstimate / 1000.0).ToString("F1") + " s)");
        l.CheckboxLabeled("Idle ideologies tick rarely", ref s.idleIdeoSkip,
            "Every ideology ticks all its roles and rituals every tick, including the dozens that belong only to faraway factions. Ideologies held by your faction or by anyone on a map, in a caravan or travelling keep ticking every tick; the rest tick once every 2000 ticks. Skipped so far: " + IdeoTrims.Skipped.ToString("N0"));
        l.CheckboxLabeled("Fast reservation checks", ref s.fastReservations,
            "\"Is this reserved?\" is asked many times per tick and vanilla scans every reservation on the map each time. Unreserved targets (almost all of them) are answered from a set instead. Identical results.");
        l.CheckboxLabeled("Fast pawn steps between regions", ref s.fastRegionMoves,
            "Vanilla takes a pawn out of every region list and puts it back on every step, even when it stays in the same regions. Only real changes are applied. Same membership.");
        l.CheckboxLabeled("Beauty cell cache", ref s.fastBeauty,
            "Beauty re-adds the beauty of ~250 cells around a pawn each update. Each cell's value is remembered until something in it changes (things, stacks, terrain), roofs or rooms change, or 500 ticks pass.");
        l.CheckboxLabeled("Skip full storage cells when hauling", ref s.fastStorageCells,
            "Cells that can't take any item at all (full stacks at max items, or blocked) are remembered until something in them changes or 250 ticks pass, so hauling searches don't re-check them one by one.");
        l.CheckboxLabeled("Fast mood thought update", ref s.fastMood,
            "Situational mood thoughts were matched by rescanning the pawn's thought list for every possible thought. A set lookup is used instead. Identical result.");
        l.CheckboxLabeled("Map-wide work search: check the job before the path", ref s.fastWorkScans,
            "When a nearby search for work finds nothing, vanilla scans the whole map and checks whether each candidate is reachable before whether it's even a valid job. Valid-job is checked first, so only real candidates pay for the reachability check, and each candidate's job check runs once. Same result. Restart needed to switch the map-wide part on or off.");
        s.workSkipTicks = IntSlider(l, s.workSkipTicks == 0 ? "Work search memory: off" : $"Work search memory: skip work types a colonist just found nothing for, for {s.workSkipTicks} ticks (~{s.workSkipTicks / 2500f * 60f:F0} game minutes)", s.workSkipTicks, 0, 2500,
            "One colonist work search costs ~4 ms on a 1000x1000 map: about 50 kinds of work each search the map, and most find nothing. Kinds that just found nothing are skipped in that colonist's next searches for this long. Firefighting, doctoring and patient care are never skipped, and placing designations, blueprints or bills resets the memory so new orders are picked up at once. 0 = off.");
        s.haulRecheckInterval = IntSlider(l, s.haulRecheckInterval <= 1 ? "Stored items: re-check for better storage every tick (vanilla)" : $"Stored items: re-check for better storage every {s.haulRecheckInterval} ticks", s.haulRecheckInterval, 1, 15,
            "Every tick the game re-checks 4 stockpile cells and 4 storage buildings: for each item there, it searches all your storage for a better place (~0.11 ms per tick measured). This only matters when a better spot opens up for an item that's already stored; new, dropped, unforbidden or haul-designated items are still noticed immediately. 1 = vanilla.");
        l.CheckboxLabeled("Don't draw the map-edge shading when no edge is on screen", ref s.skipEdgeClippers,
            "The dark planes outside the map are drawn every frame (measured ~4.7 ms per frame). They're skipped while the camera can't see any map edge, so nothing on screen changes.");
        l.CheckboxLabeled("Skip snowfall math on cells already full of snow", ref s.skipFullSnow,
            "While it snows, the game works out a snowfall amount for every outdoor cell it visits, even when the cell already has full snow and can't take any more. Skipping those changes nothing.");
        l.CheckboxLabeled("Don't create particles off-screen", ref s.skipOffscreenFlecks,
            "Breath puffs, heat glow, dust, sparks and similar purely visual particles aren't created when they'd appear more than 10 cells outside your view or on a map you're not looking at.");
        l.CheckboxLabeled("UI: cache text measurement", ref s.guiTextCache,
            "Windows and labels measure the same text every frame. Sizes are remembered per font, size, wrapping, text and width. Nothing on screen changes; smoother UI, especially in big lists.");

        Header(l, "Game speed");
        s.autosaveRealMinutes = IntSlider(l, s.autosaveRealMinutes == 0 ? "Autosave: vanilla (every N game days, set in RimWorld's options)" : $"Autosave every {s.autosaveRealMinutes} minutes of real play time (instead of every N game days)", s.autosaveRealMinutes, 0, 60,
            "Saving this map freezes the game for about 3 seconds. Vanilla autosaves every N game days, and at 450+ TPS a game day only takes about 2 real minutes, so the faster the game runs, the more often it freezes. With this set, the autosave comes every N minutes of unpaused play instead. 0 = vanilla. Permadeath games always use vanilla's rules.");
        s.superfastMultiplier = IntSlider(l, $"Speed 3 (superfast): {s.superfastMultiplier}x = {s.superfastMultiplier * 60} TPS target, {s.superfastMultiplier * 120} when nothing is happening (vanilla 6x)", s.superfastMultiplier, 6, 30,
            "The game never ticks faster than the speed setting. Once your colony simulates faster than that, the spare time is spent drawing extra frames. Raise this to let it run faster. Check speed.csv: if simBusyPct is well below 100, you're held back by this cap.");
        s.ultrafastMultiplier = IntSlider(l, $"Speed 4 (dev ultrafast): {s.ultrafastMultiplier}x = {s.ultrafastMultiplier * 60} TPS target (vanilla 15x)", s.ultrafastMultiplier, 15, 60);
        l.CheckboxLabeled("Never slow down for events (raids, threats)", ref s.neverSlowDown,
            "Vanilla drops the game to normal speed for a few seconds when a raid or other threat starts, and speed 3 runs at half its usual rate while anything is going on. With this on, the game keeps your chosen speed. The game's own \"pause on\" settings (automatic pausing in the game options) still apply; set those to your liking too.");

        Header(l, "Pathfinding");
        l.CheckboxLabeled("Speed-aware path search estimate (fixes long-trip stutters)", ref s.speedAwareHeuristic,
            "Vanilla's path search guesses the remaining trip at 13 ticks per cell for every pawn. Slower pawns (most animals, walking pace, carrying) really need more, so the search floods most of a huge map: a wild animal leaving a 1000x1000 map took 200+ ms. Using the pawn's own speed for the guess makes those searches ~100x faster. Colonists still get the cheapest path; animals' paths are about as direct as vanilla gives fast pawns.");
        FastSearch.SpeedAware = s.speedAwareHeuristic;
        l.CheckboxLabeled("Terrain-aware path search estimate (fixes winter / snow stutters)", ref s.terrainAwareHeuristic,
            "Snow, mud, marsh and rubble make every step cost more than the search expects, so long searches flood the whole map again: in winter a trader caravan leaving a 1000x1000 map took ~190 ms per member, every second or two. With this on, the search samples the ground along the straight line to the goal and allows for it. Only visitors, raiders and animals use it; colonists keep vanilla's estimate, so their paths stay the cheapest.");
        FastSearch.TerrainAware = s.terrainAwareHeuristic;
        l.CheckboxLabeled("Faster long colonist trips (300+ cells, paths ~2-4% longer)", ref s.longTripColonist,
            "Colonist trips over 300 cells (hauling from the map edge, far mining) could take 25-110 ms to plan, worst in snow. With this on, those trips only: the search allows for the ground cost (using the cheapest 10% of the ground along the way, so roads still get used) and leans 10% harder toward the goal. In testing, planning got 99% cheaper and paths about 2-4% longer. Trips under 300 cells stay exactly vanilla.");
        FastSearch.LongTripColonist = s.longTripColonist;
        l.CheckboxLabeled("Fast \"reachable cell near a spot\" search (fixes shambler swarm lag)", ref s.fastNearCellSearch,
            "When the game wants a random reachable cell near a spot, vanilla walks every region of the map before picking one nearby. Shambler and other entity swarms do this every tick to pull stragglers back to the group, which cost ~1.5 ms per tick on a 1000x1000 map. With this on, only the regions around the spot are looked at, and the game's own reachability check confirms the pawn can get there.");
        NearCellFast.Enabled = s.fastNearCellSearch;

        Header(l, "Wildlife level of detail");
        l.CheckboxLabeled("Wildlife LOD (off-screen calm, healthy wild animals get light updates)", ref s.wildlifeLod,
            "Off-screen, calm, healthy wild animals get their full per-tick update once every N ticks. On the other ticks their job still runs exactly as vanilla; combat, health, effects, sounds and mod per-tick add-ons are skipped.");
        l.CheckboxLabeled("  Include walking animals (movement still updates every tick)", ref s.lodMoving);
        l.CheckboxLabeled("  Include far-away hostiles (shamblers, raiders, entities)", ref s.hostileLod,
            "Hostile pawns that are off-screen, more than 50 cells from all of your pawns and animals, not fighting, not targeting anyone and not bleeding get the same light updates. Walking stays exact. As soon as one picks a target, gets attacked, starts an attack, comes within 50 cells of your pawns or appears on screen, it gets full updates again.");
        l.CheckboxLabeled("  Include downed wild animals (e.g. collapsed from the cold)", ref s.lodDowned,
            "Wild animals lying downed off-screen get the same light updates. Their health still updates every tick, so freezing, healing and dying happen exactly as normal. Bleeding animals still get full updates.");
        l.CheckboxLabeled("  Stretch light updates while the game can't keep up (TPS-adaptive)", ref s.adaptiveLod,
            "Once a second the game's real TPS is compared with the speed you picked. If it's clearly behind (under 75%) while the simulation is using most of the time, light updates of far-away animals and hostiles happen less often, in up to 3 steps, and go back to normal once the game catches up. Never at normal speed. Current level: " + Adaptive.Level);
        s.lodInterval = IntSlider(l, $"  Full update every {s.lodInterval} ticks", s.lodInterval, 2, 10);
        s.deepWildInterval = IntSlider(l, $"  Off-screen wild animals: slow updates every {s.deepWildInterval} ticks (vanilla 15)", s.deepWildInterval, 15, 120,
            "Needs, mood, job expiry and danger checks of off-screen wild animals run every N ticks instead of 15. These updates are time-scaled, so hunger etc. progress at the same rate; they just react up to N ticks later. 15 = off.");
        l.CheckboxLabeled("  Also off-screen visitors, traders and other non-hostile factions' pawns", ref s.deepOthers,
            "Same slow updates for calm, off-screen pawns of factions that aren't hostile to you. Never prisoners, guests you host, or anyone hostile.");
        l.CheckboxLabeled("  Also off-screen colony animals", ref s.deepColonyAnimals,
            "Same slow updates for your own calm, off-screen animals. They may start a new job (e.g. hauling, eating) up to N ticks later.");

        Header(l, "Off-screen nature in groups (experimental, changes the simulation)");
        l.CheckboxLabeled("Bills take ingredients from storage only", ref s.billsFromStorage,
            "Crafting bills only use ingredients in stockpiles and storage buildings, and a bill whose ingredients aren't in storage fails at once instead of searching the whole map (25-130 ms stutters on big maps). Ingredients lying outside storage, such as stone chunks or corpses on a battlefield, are only used after they're hauled to storage. Surgery is not affected.");
        l.Label($"  Bill checks: {BillScan.Searches:N0}, failed early without a map search: {BillScan.QuickFails:N0}");
        l.CheckboxLabeled("Off-screen wander trips in one jump (experimental)", ref s.wanderJump,
            "An off-screen calm wild animal that goes wandering doesn't search a path or walk: it waits as long as the walk would take, then appears at its destination (always a place it could walk to). Its herd comes along. Anything that touches it on the way (the screen, selection, damage, hunting, designations) puts it at the matching point and it walks the rest normally.");
        l.CheckboxLabeled("Herd simulation: off-screen wild herds simulate one leader, the rest stand still", ref s.herdLod,
            "Off-screen, calm wild animals of the same kind standing close together form a herd (rebuilt every 250 ticks). The leader is simulated normally; the others stand still, make no job decisions and skip their per-tick work, while their hunger, rest, age and health keep advancing (every 600 ticks, time-scaled). A herd wakes up at once when it comes near the screen, gets selected, hurt, designated, targeted by anyone (hunters, predators, colonists), panics, gets hungry or tired, or its leader dies or leaves. Animals near colonists, tame animals, visitors, raiders or hunting predators never join a herd. Nothing is saved. Takes effect at once.");
        if (s.herdLod)
        {
            s.herdRadius = IntSlider(l, $"  Herd size: animals within {s.herdRadius} cells of the leader", s.herdRadius, 5, 20);
            s.herdWakeRange = IntSlider(l, $"  Keep herds {s.herdWakeRange} cells away from anything that isn't a calm wild animal", s.herdWakeRange, 15, 60);
        }
        s.plantBatch = IntSlider(l, s.plantBatch <= 1 ? "Wild plant batching: off" : $"Wild plant batching: wild plants update every {s.plantBatch} turns, with {s.plantBatch}x the growth", s.plantBatch, 1, 8,
            "Plants update once every 2000 ticks. Wild plants (not crops, not in growing zones or hydroponics) can instead update once every N turns with N times the growth, age and dying damage, so they end up in the same place and cost about 1/N. Wild plant growth then moves in bigger steps. Takes effect at once.");

        Header(l, "Map systems");
        s.windInterval = IntSlider(l, $"Wind: recalculate every {s.windInterval} ticks (1 = vanilla)", s.windInterval, 1, 30,
            "Wind speed barely changes tick to tick. The plant sway animation still advances every tick.");
        s.groundWeatherFactor = IntSlider(l, $"Ground weather detail: 1/{s.groundWeatherFactor} as many cells per tick, effects x{s.groundWeatherFactor} (1 = vanilla)", s.groundWeatherFactor, 1, 8,
            "Snow, sand, melting, terrain heat and outdoor item deterioration visit 600 cells per tick on a 1000x1000 map. Visiting 1/k as often with each visit k times stronger keeps the same average rates, in coarser steps. Filth washing and rare random fires happen slightly less often.");
        l.CheckboxLabeled("Fewer fish shadows (visual only)", ref s.fewerFishShadows);

        Header(l, "World size (changes the world)");
        s.wildlifePct = IntSlider(l, $"Wild animal population: {s.wildlifePct}% of vanilla", s.wildlifePct, 10, 100,
            "The wild animal target grows with map area (~750 animals on 1000x1000). Lower it to have fewer animals. Existing animals aren't removed unless you press the button below; the spawner just stops refilling.");
        if (Current.ProgramState == ProgramState.Playing && Find.CurrentMap != null)
        {
            if (l.ButtonText("Remove excess wild animals now (current map, off-screen, farthest from colony first)"))
            {
                int n = WorldTrims.RemoveExcessWildlife(Find.CurrentMap);
                lastAction = $"Removed {n} wild animals.";
            }
        }
        s.plantPct = IntSlider(l, $"Wild plant density: {s.plantPct}% of vanilla", s.plantPct, 10, 100,
            "Wild plants regrow to this fraction of vanilla density (~310k plants on 1000x1000). Crops and plants in growing zones or your home area are never touched.");
        l.CheckboxLabeled("  Keep plants in the middle, clear them from the edges inward", ref s.plantEdgeFirst,
            "Instead of thinning everywhere evenly, plants keep full vanilla density in a square around the map center and fade out toward the edges (empty outer band). The square is sized so the map as a whole has the percentage above. Applies to regrowth and to thinning.");
        l.CheckboxLabeled("  Gradually thin existing wild plants down to that density", ref s.thinExistingPlants,
            "Removes a few random off-screen wild plants per tick (outside home area and growing zones, not designated or reserved) until the map reaches the target. Stops by itself.");
        s.thinPerTick = IntSlider(l, $"  Thinning speed: {s.thinPerTick} plants per tick", s.thinPerTick, 1, 20);
        l.Label($"  Thinning: {WorldTrims.ThinStatus}. Removed so far: {WorldTrims.PlantsThinned:N0}" + (s.plantEdgeFirst ? $" (working {WorldTrims.ThinRing} cells in from the edge)" : ""));
        s.corpseCleanupDays = IntSlider(l, s.corpseCleanupDays == 0 ? "Old wild animal corpse cleanup: off" : $"Old wild animal corpse cleanup: after {s.corpseCleanupDays} days", s.corpseCleanupDays, 0, 30,
            "Wild animal corpses older than this, off-screen, outside your home area and not reserved or designated are removed. 0 = off.");
        l.Label($"  Corpses removed so far: {WorldTrims.CorpsesRemoved:N0}");
        l.CheckboxLabeled("Aggressive world pawn mothballing", ref s.aggressiveMothball,
            "Off-map pawns (traders, raiders, visitors who left, faction members) are normally simulated every tick as long as they have any healing injury or illness. With this on, those that don't matter right now are frozen (\"mothballed\") like healthy ones: their wounds stay as they are while off-map. Never applied to faction leaders, kidnapped or player-faction pawns, quest pawns, caravans, transport pods, borrowed, teleporting or pregnant pawns. Applies at the game's next mothball check (every 15000 ticks) or when you press the button.");
        l.CheckboxLabeled("Put idle world pawns to sleep right after big arrivals", ref s.earlyMothball,
            "The game checks which off-map pawns can be frozen (\"mothballed\") only every 15000 ticks. After a big event (a new map, a raid or caravan leaving) many idle pawns are simulated at full rate until then. With this on, the game's own check runs as soon as 10 or more new pawns are awake. Frozen pawns still age exactly as long as really passed.");
        l.CheckboxLabeled("Prepare pawn graphics in the background", ref s.prewarmPawnGraphics,
            "The game builds a pawn's graphics the first time it is drawn; with hundreds of animals or a big raid coming into view at once, that froze the game for seconds. With this on, pawns on the current map get their graphics built a few at a time (about 1 ms per frame) before they're seen.");
        l.Label($"  Early mothball passes: {WorldPawnTrims.EarlyPasses:N0}. Pawn graphics prepared ahead: {PawnPrewarm.Prepared:N0}");
        if (Current.ProgramState == ProgramState.Playing && s.aggressiveMothball)
        {
            if (l.ButtonText("Mothball eligible world pawns now"))
                lastAction = $"Mothballed {WorldPawnTrims.MothballNow()} world pawns.";
        }
        if (lastAction.Length > 0) l.Label(lastAction);

        Header(l, "Memory (garbage collector)");
        GcTuner.DrawRelaunch(l);
        GcTuner.DrawSettings(l);
        Header(l, "Self-test");
        if (Current.ProgramState == ProgramState.Playing && Find.CurrentMap != null)
        {
            if (l.ButtonText("Run self-test now (checks every optimization against vanilla on this map, writes selftest.txt)"))
                SelfTest.Run();
        }
        else l.Label("Load a save to run the self-test.");
        if (SelfTest.LastSummary.Length > 0) l.Label(SelfTest.LastSummary);

        Header(l, "Status");
        l.Label("Patches: " + Patches.Status);
        l.Label($"Wildlife LOD: {WildlifeLod.LightTicks:N0} light ticks (still), {WildlifeLod.LightTicksMoving:N0} (walking), {WildlifeLod.FullTicks:N0} full");
        l.Label($"Fast spawned-thing removals: {FastSpawnedRemove.FastRemovals:N0} ({FastSpawnedRemove.UnorderedRemovals:N0} instant). Fast list removals: {FastListRemove.FastHits:N0}, index rebuilds: {FastListRemove.Rebuilds:N0}");
        l.Label($"Herds: {HerdLod.LiveFollowers:N0} animals following a leader now ({HerdLod.OffTickList:N0} off the tick list), {HerdLod.HerdsFormed:N0} herds formed, {HerdLod.Releases:N0} woken, {HerdLod.FollowerTicks:N0} follower ticks. Wander jumps: {WanderJump.Jumps:N0} done, {WanderJump.Active:N0} on the way, {WanderJump.Interrupted:N0} interrupted, {WanderJump.FollowersMoved:N0} followers moved. Wild plants: {PlantBatch.Batched:N0} batched updates, {PlantBatch.Skipped:N0} skipped");
        l.Label($"Work searches: {WorkSkip.Skipped:N0} work types skipped, {WorkSkip.Remembered:N0} remembered, memory reset by player orders {WorkSkip.Clears:N0} times");
        l.Label($"Reservations answered without scanning: {ReservationIndex.FastAnswers:N0}. Region moves skipped: {ColonyFast.RegionMovesSkipped:N0}. Beauty cells cached/computed: {ColonyFast.BeautyHits:N0}/{ColonyFast.BeautyMisses:N0}. Full storage cells skipped: {ColonyFast.StoreHits:N0}. Work candidates rejected before path check: {ColonyFast.WorkPrechecksRejected:N0}. Text sizes cached/measured: {TextCache.Hits:N0}/{TextCache.Misses:N0}");
        l.Label($"Fast ice: {FastIce.Ticks:N0} ticks, {FastIce.Visits:N0} cells visited, {FastIce.WarmSkips:N0} skipped (too warm to freeze)");
        l.Label($"Fast gas grid: {(FastGas.Owner.Length > 0 ? "handled by " + FastGas.Owner + ", " : "")}{FastGas.Ticks:N0} ticks, {FastGas.Visits:N0} gas cells visited. Extra world pawns mothballed: {WorldPawnTrims.ExtraMothballed:N0}");
        l.Label($"Path searches since launch: {Stats.LifetimeSearches:N0} (fast: {Stats.LifetimeFast:N0})");
        }
        else
        {
        Header(l, "Profiling and logs");
        l.Label("Everything on this page is for measuring; none of it makes the game faster. Profilers that are unticked here are not installed at all after a restart, so they cost nothing.");
        if (l.ButtonText("Turn off all logging and profilers"))
        {
            s.writeStats = s.writeSpeed = s.profilePlants = s.profilePawns = s.profileMap = s.profileStats = s.profileWorld = false;
            s.profileFrame = s.profileCombat = s.pathHeatmaps = s.profileSpikes = s.profileThings = s.profileEvents = s.profileDiag = s.profileDetail = false;
            s.slowPathMs = 0; s.hitchMs = 0;
            s.verifyMode = false; s.rateLog = false; s.watchGameUpdates = false;
            Verify.Configure(false, s.verifyRate);
            Messages.Message("Big Map Pathing: all logging and profilers off. Restart the game to remove the profilers completely.", MessageTypeDefOf.NeutralEvent, false);
        }
        s.slowPathMs = IntSlider(l, s.slowPathMs == 0 ? "Slow path search log: off" : $"Log path searches slower than {s.slowPathMs} ms to slow_paths.csv", s.slowPathMs, 0, 100);
        l.Label($"  Slow searches logged: {SlowPathLog.Logged:N0}");
        l.CheckboxLabeled("Speed log (speed.csv every 5 seconds: TPS, FPS, how busy the simulation is)", ref s.writeSpeed,
            "Cheap: one line every 5 seconds. Shows real TPS, so it's the one to keep on when comparing speed with the profilers off.");
        l.CheckboxLabeled("Path search stats (stats.csv every 5 seconds)", ref s.writeStats);
        l.CheckboxLabeled("Profile plant ticks (profile_plants.csv)", ref s.profilePlants);
        l.CheckboxLabeled("Profile pawn ticks (profile_pawns.csv)", ref s.profilePawns);
        l.CheckboxLabeled("Profile map systems (profile_map.csv)", ref s.profileMap);
        l.CheckboxLabeled("Profile stat lookups (profile_stats.csv, small overhead)", ref s.profileStats);
        l.CheckboxLabeled("Profile world ticks + world pawn census (profile_world.csv, world_pawns.csv)", ref s.profileWorld);
        l.CheckboxLabeled("Profile per-frame map update incl. lighting (profile_frame.csv)", ref s.profileFrame);
        l.CheckboxLabeled("Profile turrets and combat (profile_combat.csv)", ref s.profileCombat);
        s.hitchMs = IntSlider(l, s.hitchMs == 0 ? "Hitch catcher: off" : $"Hitch catcher: log every single tick (or drawing/UI pause) slower than {s.hitchMs} ms to hitches.csv", s.hitchMs, 0, 250);
        l.Label("  Breaks each hitch down by the timers of the profilers that are on, every part of the game tick (profile_ticks.csv) and any single thing whose tick took 2 ms or more. Turning it on needs a restart. Hitches caught: " + Hitches.Caught.ToString("N0"));
        l.CheckboxLabeled("Slow path heat maps (pictures in the heatmaps folder; needs the slow path log above)", ref s.pathHeatmaps,
            "For slow searches (at most one every 2 seconds), saves a picture of the map: orange = cells the search explored, yellow = reached, white = path, green = start, magenta = goal, black = impassable, blue = water, grey = snow. Keeps the newest 60. Written: " + PathHeatmap.Written.ToString("N0"));
        l.CheckboxLabeled("Rare spike timers (profile_spikes.csv: new pawns and outfits, quests and item checks, incidents, map generation, saving; saves.csv: what each save spends its time on)", ref s.profileSpikes,
            "Times one-off heavy work that happens outside the normal map and pawn updates, so the hitch catcher can name it, and breaks every save down by map part, kind of thing and component. Restart required.");
        l.CheckboxLabeled("Thing tick timer (profile_things.csv: the cost of each kind of ticking thing)", ref s.profileThings,
            "Every 5 seconds: how long each kind of thing (by def: buildings, turrets, items, pawns, mod buildings...) spent ticking, with things held inside others counted separately. Times every ticking thing, so it slows the game a little. Restart required.");
        l.CheckboxLabeled("Event timeline (events.csv: letters, incidents, cold snaps, weather, raids and groups)", ref s.profileEvents);
        l.CheckboxLabeled("Diagnostics (diag.csv: memory, garbage collection, pawn census, map rebuilds; work_searches.csv; mods.csv)", ref s.profileDiag,
            "Every 5 seconds: memory allocated and garbage collections, pawn counts by kind and how many get light updates, region rebuilds, each colonist's job searches (and how many found nothing), and the cost of each mod summed from the profiler timers that are on.");
        l.CheckboxLabeled("Detailed profiling timers (restart required, slows the game while on)", ref s.profileDetail);
        if (s.profileDetail && l.ButtonText("Detailed timers measure: " + PawnProfiler.TargetName(s.detailTarget) + " (click to change; takes effect at once)"))
            s.detailTarget = (s.detailTarget + 1) % 3;

        Header(l, "Bug finder");
        l.CheckboxLabeled("Watch for game updates (warns when an update changes game code this mod relies on)", ref s.watchGameUpdates,
            "Keeps a fingerprint of every game method the mod patches (gamewatch.txt). After a game update it compares them and lists any that changed in the log and here. Costs nothing between updates. Takes effect at the next start.");
        l.Label("  " + GameWatch.Status);
        foreach (string c in GameWatch.Changed) l.Label("    changed: " + c);
        bool vBefore = s.verifyMode; int rBefore = s.verifyRate;
        l.CheckboxLabeled("Paranoid mode: double-check a sample of the mod's answers against vanilla (mismatches.csv)", ref s.verifyMode,
            "Takes 1 in N of the mod's fast answers (reservations, storage cells, beauty, region moves, text sizes, near-cell searches), asks vanilla the same question and logs any difference. Every few thousand ticks it also checks the gas and ice trackers against the whole map. Costs about 1/N of vanilla's price on top while on; nothing while off. Takes effect at once.");
        if (s.verifyMode)
        {
            int[] rates = { 64, 256, 1024, 4096 };
            int idx = System.Array.IndexOf(rates, s.verifyRate); if (idx < 0) idx = 2;
            idx = IntSlider(l, $"  Check 1 in {rates[idx]} answers" + (idx == 0 ? " (thorough, a bit slower)" : idx == 3 ? " (lightest)" : ""), idx, 0, 3);
            s.verifyRate = rates[idx];
        }
        if (s.verifyMode != vBefore || s.verifyRate != rBefore) Verify.Configure(s.verifyMode, s.verifyRate);
        l.Label("  " + Verify.Summary());
        foreach (string line in Verify.Lines()) l.Label("    " + line);
        l.CheckboxLabeled("Rate log: real outcomes per game day (rates.csv: snow, rain on filth, fires, fallout, shamblers, eggs, plants)", ref s.rateLog,
            "For checking that the options which work less often keep vanilla's rates: play a few game days with an option on and a few with it off and compare the per-day numbers. Restart required.");
        if (s.rateLog && !RateLog.Installed) l.Label("  Restart the game to start the rate log.");

        l.Label("Output folder: " + System.IO.Path.GetDirectoryName(Stats.FilePath));
        }

        if (tab == 0) viewHeight = l.CurHeight + 40f; else viewHeight2 = l.CurHeight + 40f;
        l.End();
        Widgets.EndScrollView();
    }
}
