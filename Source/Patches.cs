using System;
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;
using Verse;

namespace BigMapPathing;

public static class Patches
{
    public static string Status = "not applied";

    private static AccessTools.FieldRef<PathFinder, List<PathRequest>>? tmpCurrentWorkRef;

    public static void Apply(Harmony harmony)
    {
        var ok = new List<string>();
        var failed = new List<string>();
        var clock = Stopwatch.StartNew();

        // Every group has its own Harmony id (v1.0.48), so a group that fails can be taken back whole. v1.0.23 listed all our
        // patches before each of the ~60 groups instead, which made Harmony read every mod's patches again each time.
        int groups = 0;
        void Try(string label, Action<Harmony> patch)
        {
            var h = new Harmony(harmony.Id + ".g" + ++groups);
            try { patch(h); ok.Add(label); }
            catch (Exception e)
            {
                failed.Add(label);
                // v1.0.23 (audit A3): a group whose later patch fails must not stay half installed (e.g. snow scaled but
                // deterioration not, or the gas tick skipping cells with no write hook feeding it): the game's code runs
                // as before for this feature.
                try { h.UnpatchAll(h.Id); } catch (Exception u) { Log.Error($"[BigMapPathing] Couldn't take back all of {label}: {u.Message}"); }
                if (e is CopyPinException) Log.Warning($"[BigMapPathing] {label}: not installed on this game build ({e.Message}). It comes back once this mod is checked against the new build.");
                else Log.Error($"[BigMapPathing] Failed to patch {label} (its patches are taken back, so the game's code runs): {e}");
            }
        }

        SlowPathLog.Init();
        Try("PathFinderJob.Execute", harmony =>
        {
            CopyPins.Require("fast path search", AccessTools.Method(typeof(PathFinderJob), nameof(PathFinderJob.Execute))); // v1.0.30 (audit B2)
            harmony.Patch(
            AccessTools.Method(typeof(PathFinderJob), nameof(PathFinderJob.Execute)),
            prefix: new HarmonyMethod(typeof(Patches), nameof(Execute_Prefix)) { priority = Priority.Low },
            postfix: new HarmonyMethod(typeof(Patches), nameof(Execute_Postfix)));
        });
        // v1.0.23 (audit B2): the game's own search, for the sampled self-check (no check if this fails)
        try
        {
            harmony.CreateReversePatcher(AccessTools.Method(typeof(PathFinderJob), nameof(PathFinderJob.Execute)),
                new HarmonyMethod(typeof(FastSearch), nameof(FastSearch.OriginalExecute))).Patch();
            FastSearch.OriginalReady = true;
        }
        catch (Exception e) { Log.Warning("[BigMapPathing] Path search self-check unavailable: " + e.Message); }

        Try("PathFinder.PathFinderTick", harmony => harmony.Patch(
            AccessTools.Method(typeof(PathFinder), nameof(PathFinder.PathFinderTick)),
            prefix: new HarmonyMethod(typeof(Patches), nameof(Tick_Prefix)),
            postfix: new HarmonyMethod(typeof(Patches), nameof(Tick_Postfix))));

        Try("PathFinder.ScheduleBatchedPathJobs", harmony =>
        {
            tmpCurrentWorkRef = AccessTools.FieldRefAccess<PathFinder, List<PathRequest>>("tmpCurrentWork");
            harmony.Patch(AccessTools.Method(typeof(PathFinder), "ScheduleBatchedPathJobs"),
                prefix: new HarmonyMethod(typeof(Patches), nameof(Schedule_Prefix)));
        });

        Try("PathFinder.ScheduleGridJob", harmony => harmony.Patch(
            AccessTools.Method(typeof(PathFinder), "ScheduleGridJob"),
            prefix: new HarmonyMethod(typeof(Patches), nameof(GridJob_Prefix))));

        Try("PathFinderMapData.GatherData", harmony => harmony.Patch(
            AccessTools.Method(typeof(PathFinderMapData), nameof(PathFinderMapData.GatherData)),
            prefix: new HarmonyMethod(typeof(Patches), nameof(Gather_Prefix)),
            postfix: new HarmonyMethod(typeof(Patches), nameof(Gather_Postfix))));
        Try("ConnectivitySource.UpdateIncrementally (path-cost upkeep)", harmony =>
        {
            CopyPins.Require("path-cost upkeep", AccessTools.Method(typeof(ConnectivitySource), nameof(ConnectivitySource.UpdateIncrementally)));
            ConnectivityFast.Apply(harmony);
        });
        Try("Path-cost upkeep probe (hitch catcher)", harmony => GatherProbe.Apply(harmony));
        Try("FoodUtility.BestFoodSourceOnMap (starving animals' whole-map food search)", harmony => StarvingFoodScan.Apply(harmony));
        Try("RefuelWorkGiverUtility.FindBestFuel (refuel: fuel kind first)", harmony => FuelSearchFast.Apply(harmony));
        Try("RefuelWorkGiverUtility.CanRefuel (refuelling waits until fuel appears)", harmony => RefuelWake.Apply(harmony));
        Try("PawnApparelGenerator.GenerateSpecificRequiredApparel (required clothes narrowed first)", harmony => ReqApparelFast.Apply(harmony));
        Try("PawnsFinder all-characters list (reused during pawn generation)", harmony => PawnListReuse.Apply(harmony));
        Try("MemoryUtility.ClearAllMapsAndWorld (forget the game that was left)", harmony => GameReset.Apply(harmony));

        Try("ListerThings.RemoveSwap", harmony =>
        {
            CopyPins.Require("fast list removal", AccessTools.Method(typeof(ListerThings), "RemoveSwap"));
            harmony.Patch(
            AccessTools.Method(typeof(ListerThings), "RemoveSwap"),
            prefix: new HarmonyMethod(typeof(FastListRemove), nameof(FastListRemove.Prefix)) { priority = Priority.Low });
        });

        Try("ThingOwner<Thing>.Remove", harmony =>
        {
            CopyPins.Require("fast spawned-things removal", AccessTools.Method(typeof(ThingOwner<Thing>), "Remove", new[] { typeof(Thing) }));
            FastSpawnedRemove.Init();
            harmony.Patch(
                AccessTools.Method(typeof(ThingOwner<Thing>), "Remove", new[] { typeof(Thing) }),
                prefix: new HarmonyMethod(typeof(FastSpawnedRemove), nameof(FastSpawnedRemove.Prefix)) { priority = Priority.Low });
        });


        // ---- v0.8: map systems ----
        Try("Herd simulation (wake-up hooks)", harmony => HerdLod.Apply(harmony));
        Try("Pawn graphics warm-up", harmony => PawnPrewarm.Apply(harmony));
        Try("Off-screen wander jumps", harmony => WanderJump.Apply(harmony));
        Try("Bills from storage", harmony => BillScan.Apply(harmony));
        Try("Bill wake-up", harmony => BillWake.Apply(harmony));
        Try("Faster map labels", harmony =>
        {
            CopyPins.Require("faster map labels", AccessTools.Method(typeof(ThingOverlays), nameof(ThingOverlays.ThingOverlaysOnGUI)));
            OverlayFast.Apply(harmony);
        });
        Try("Fast plant region walks", harmony => PlantBfs.Apply(harmony));
        Try("Faster ground weather visits", harmony => GroundFast.Apply(harmony));
        Try("Faster all-things work scans", harmony => LazyScan.Apply(harmony));
        Try("Spread map redraws", harmony => SectionSpread.Apply(harmony));
        Try("Map drawing speed-ups", harmony => DrawFast.Apply(harmony));
        Try("Check only things near the view", harmony => NearThings.Apply(harmony));
        Try("Workbench pre-check", harmony => BillPrecheck.Apply(harmony));
        Try("Dubs Bad Hygiene: sewage cells", harmony => DbhCompat.Apply(harmony));
        Try("Exosuit Framework: gantry work searches", harmony => ExosuitCompat.Apply(harmony));
        Try("Small exact checks (drill, repair list, fire start)", harmony => SmallFast.Apply(harmony));
        Try("Faster random quest pick", harmony => QuestPickFast.Apply(harmony));
        Try("Item accessibility counted once", harmony => ItemAccessFast.Apply(harmony));
        Try("Work search pawn filter", harmony => WorkScanFilter.Apply(harmony));
        Try("Hunting check", harmony => HuntCheckFast.Apply(harmony));
        Try("Stack merging", harmony => MergeFast.Apply(harmony));
        Try("Mood total", harmony => MoodTotalFast.Apply(harmony));
        Try("Wealth base prices", harmony => WealthPriceMemo.Apply(harmony));
        Try("Pawns held in containers", harmony => HeldPawnsCache.Apply(harmony));
        Try("Out-of-memory recorder", _ => MemoryWatch.Start()); // v0.99.10
        Try("Small path buffers", harmony => PathBuffers.Apply(harmony)); // v0.99.11
        Try("Dark Ages rocks", harmony => DaRocks.Apply(harmony));
        Try("RimFactory drone stations", DroneStations.Apply); // v1.0.60 (ADR-0097)
        Try("Turret search trims", harmony => TurretIdle.Apply(harmony));
        Try("Combat Extended stage 1", harmony => CeCompat.Apply(harmony));
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(SelfChecks).TypeHandle);
        Rewrites.CheckWhenLoaded(); // after every mod has patched: replaced methods that another mod rewrites are left to the game
        Try("Fast plant cluster lookup", harmony => ClusterIndex.Apply(harmony));
        Try("Lower-order plant memo", harmony => LowerOrderMemo.Apply(harmony));
        Try("Combat Extended: faster new maps", harmony => CEDefer.Apply(harmony));
        Try("Fast district and room bookkeeping", harmony => FastMembership.Apply(harmony));
        Try("Interface options and trims (hooked in only while on)", _ => UiHooks.Register()); // v1.0.33 (audit K13): trims moved there
        Try("Plant batching", harmony => PlantBatch.Apply(harmony));
        Try("FreezeManager.DoCellSteadyEffects", harmony =>
        {
            MapTrims.InitFreeze();
            harmony.Patch(AccessTools.Method(typeof(FreezeManager), nameof(FreezeManager.DoCellSteadyEffects)),
                prefix: new HarmonyMethod(typeof(MapTrims), nameof(MapTrims.Freeze_Prefix)));
        });

        // ---- v0.8: world size + new ideas ----
        Try("Map.MapPostTick (plant thinning, corpse cleanup)", harmony => harmony.Patch(AccessTools.Method(typeof(Map), nameof(Map.MapPostTick)),
            postfix: new HarmonyMethod(typeof(WorldTrims), nameof(WorldTrims.MapPostTick_Postfix))));

        // ---- v0.10 ----
        Try("GasGrid (fast gas)", harmony =>
        {
            CopyPins.Require("fast gas", AccessTools.Method(typeof(GasGrid), nameof(GasGrid.Tick)));
            FastGas.Init();
            // v1.0.23 (audit A3): the write hooks first, and both of the game's int-index overloads must be there;
            // the tick replacement skips every cell those hooks didn't mark, so it is installed only after them.
            int writes = 0;
            foreach (var m in typeof(GasGrid).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly))
            {
                if (m.Name != nameof(GasGrid.SetDirect)) continue;
                var ps = m.GetParameters();
                if (ps.Length == 0 || ps[0].ParameterType != typeof(int)) continue;
                harmony.Patch(m, postfix: new HarmonyMethod(typeof(FastGas), nameof(FastGas.SetDirect_Postfix)));
                writes++;
            }
            if (writes != 2) throw new Exception($"expected the game's 2 GasGrid.SetDirect(int, ...) methods, found {writes}");
            harmony.Patch(AccessTools.Method(typeof(GasGrid), nameof(GasGrid.Tick)),
                prefix: new HarmonyMethod(typeof(FastGas), nameof(FastGas.Tick_Prefix)) { priority = Priority.Low });
        });

        Try("TempTerrainManager.Tick (fast ice)", harmony =>
        {
            CopyPins.Require("fast ice", AccessTools.Method(typeof(RimWorld.TempTerrainManager), nameof(RimWorld.TempTerrainManager.Tick)));
            FastIce.Init();
            // v1.0.23 (audit B1): terrain changes reach the candidate set at once; installed before the tick replacement
            harmony.Patch(AccessTools.Method(typeof(TerrainGrid), "DoTerrainChangedEffects"),
                postfix: new HarmonyMethod(typeof(FastIce), nameof(FastIce.TerrainChanged_Postfix)));
            harmony.Patch(AccessTools.Method(typeof(RimWorld.TempTerrainManager), nameof(RimWorld.TempTerrainManager.Tick)),
                prefix: new HarmonyMethod(typeof(FastIce), nameof(FastIce.Tick_Prefix)) { priority = Priority.Low });
        });

        // ---- v0.12: colony + UI ----
        Try("ReservationManager (fast reservation checks)", harmony =>
        {
            CopyPins.Require("fast reservation checks", AccessTools.Method(typeof(Verse.AI.ReservationManager), nameof(Verse.AI.ReservationManager.CanReserve)),
                AccessTools.Method(typeof(Verse.AI.ReservationManager), nameof(Verse.AI.ReservationManager.CanReserveStack)));
            ReservationIndex.Apply(harmony);
        });
        ColonyFast.Apply(Try);
        Try("Text.CalcSize/CalcHeight (UI text cache)", harmony => TextCache.Apply(harmony));
        Try("JobGiver_Work (work search memory, hooked in only while on)", harmony => WorkSkip.Sync());

        Try("CellFinder.TryFindRandomReachableCellNearPosition (swarm stragglers)", harmony => NearCellFast.Apply(harmony));
        Try("PawnApparelGenerator (faster outfit picks)", harmony => ApparelFast.Apply(harmony));
        Try("Mod grids on save (skip empty)", harmony => SaveTrims.Apply(harmony));

        Status = failed.Count == 0 ? $"all {ok.Count} patches OK" : $"{ok.Count} OK, FAILED: {string.Join(", ", failed)}";
        // v0.29: show the garbage collector's settings once (to check RimWorld.runtimeconfig.json GC changes took effect).
        try
        {
            var cfg = GC.GetConfigurationVariables();
            var parts = new List<string>();
            foreach (var kv in cfg) parts.Add(kv.Key + "=" + Convert.ToString(kv.Value, System.Globalization.CultureInfo.InvariantCulture));
            parts.Sort(StringComparer.Ordinal);
            Log.Message($"[BigMapPathing] GC: server {System.Runtime.GCSettings.IsServerGC}, latency {System.Runtime.GCSettings.LatencyMode}; " + string.Join(", ", parts));
        }
        catch (Exception e) { Log.Message($"[BigMapPathing] GC settings unavailable: {e.Message}"); }
        try { Log.Message("[BigMapPathing] " + GcTuner.StartupStatus()); } catch { }
        Log.Message($"[BigMapPathing] v{BigMapPathingMod.ModVersion} loaded. {Status}, in {clock.ElapsedMilliseconds} ms. Fast reset: {BigMapPathingMod.Settings.fastReset}. Fast list removal: {BigMapPathingMod.Settings.fastListRemove}. Fast spawned search: {BigMapPathingMod.Settings.fastSpawnedSearch}. Wildlife LOD: {BigMapPathingMod.Settings.wildlifeLod} (every {BigMapPathingMod.Settings.lodInterval}). Stats: {Stats.FilePath}");
    }

    // Runs on job worker threads.
    [System.ThreadStatic] private static int lastExpanded;

    /// <summary>v1.0.23 (audit A15): path search counters and timing only while something reads them (path stats,
    /// slow path log or heat maps); otherwise every search on every worker thread paid two timestamps and 4-6
    /// interlocked adds on shared counters.</summary>
    public static bool StatsWanted
    {
        get { var s = BigMapPathingMod.Settings; return s.writeStats || s.slowPathMs > 0 || s.pathHeatmaps; }
    }

    public static bool Execute_Prefix(ref PathFinderJob __instance, out long __state, bool __runOriginal)
    {
        __state = StatsWanted ? Stopwatch.GetTimestamp() : 0;
        lastExpanded = -1;
        if (!__runOriginal) return false; // another mod already replaced this call
        if (!BigMapPathingMod.Settings.fastReset || Rewrites.PathSearch || SearchBroken)
        {
            return true; // run vanilla, still timed by the postfix
        }
        try
        {
            int expanded;
            if (FastSearch.CheckDue())
            {
                string? diff = FastSearch.CheckedSearch(ref __instance, out expanded);
                if (diff != null)
                {
                    // the game's answer is what the job must hold: run it once more (the check overwrote it)
                    SearchBroken = true;
                    pendingSearchError ??= "self-check: our copy differs from the game's search (" + diff + ")";
                    lastExpanded = -1;
                    return true;
                }
            }
            else expanded = FastSearch.Execute(ref __instance);
            lastExpanded = expanded;
            if (__state != 0) Stats.AddExpanded(expanded);
            return false;
        }
        catch (Exception e)
        {
            // v1.0.23 (audit A4/B5): a failure here (e.g. a game hotfix changed the job's data) would otherwise fail
            // every path search on every tick. Fall back to the game's search for the rest of the session; the game
            // clears the whole grid itself, so a half-run fast search leaves nothing to repair. Reported from the
            // main thread (this runs on job worker threads).
            SearchBroken = true;
            pendingSearchError ??= e.GetType().Name + ": " + e.Message;
            lastExpanded = -1;
            return true;
        }
    }

    /// <summary>v1.0.23: the fast path search threw once and is off for this session (the game's search runs).</summary>
    public static volatile bool SearchBroken;
    private static volatile string? pendingSearchError;

    private static void ReportSearchError()
    {
        var e = pendingSearchError;
        if (e == null) return;
        pendingSearchError = null;
        Log.Error("[BigMapPathing] Fast path search failed and is off for this session; the game's own search is used. Error: " + e);
    }

    public static void Execute_Postfix(ref PathFinderJob __instance, long __state)
    {
        if (__state == 0) return;
        long elapsed = Stopwatch.GetTimestamp() - __state;
        Stats.AddSearch(elapsed, __instance.path.Length, lastExpanded >= 0);
        SlowPathLog.Note(ref __instance, elapsed * 1000.0 / Stopwatch.Frequency, lastExpanded);
    }

    // Main thread.
    public static void Tick_Prefix(out long __state) => __state = Stopwatch.GetTimestamp();

    public static void Tick_Postfix(PathFinder __instance, long __state)
    {
        Stats.AddMainThread(Stopwatch.GetTimestamp() - __state);
        Stats.MaybeFlush();
        PathBuffers.AfterTick(__instance); // v0.99.11
        if (SearchBroken) ReportSearchError();
    }

    private static AccessTools.FieldRef<PathFinder, Map>? pathFinderMapRef;

    public static void Schedule_Prefix(PathFinder __instance)
    {
        if (tmpCurrentWorkRef != null)
        {
            var work = tmpCurrentWorkRef(__instance);
            Stats.AddRequests(work.Count);
            try
            {
                pathFinderMapRef ??= AccessTools.FieldRefAccess<PathFinder, Map>("map");
                SlowPathLog.NoteRequests(work, pathFinderMapRef(__instance));
            }
            catch { }
        }
    }

    public static void GridJob_Prefix() => Stats.AddGridJob();

    // v0.88: how many changed cells each path-cost update had to process (named in the hitch log when it was slow)
    private static AccessTools.FieldRef<PathFinderMapData, List<IntVec3>>? gatherCellsRef;
    private static AccessTools.FieldRef<PathFinderMapData, List<CellRect>>? gatherRectsRef;
    private static int gatherCells, gatherRects;

    public static void Gather_Prefix(PathFinderMapData __instance, out long __state)
    {
        __state = Stopwatch.GetTimestamp();
        if (!TickPhases.Collecting) return;
        GatherProbe.Reset();
        try
        {
            gatherCellsRef ??= AccessTools.FieldRefAccess<PathFinderMapData, List<IntVec3>>("cellDeltas");
            gatherRectsRef ??= AccessTools.FieldRefAccess<PathFinderMapData, List<CellRect>>("cellRectDeltas");
            gatherCells = gatherCellsRef(__instance).Count;
            var rects = gatherRectsRef(__instance);
            gatherRects = 0;
            foreach (var r in rects) gatherRects += r.Area;
        }
        catch { gatherCells = gatherRects = -1; }
    }

    public static void Gather_Postfix(PathFinderMapData __instance, long __state)
    {
        long dt = Stopwatch.GetTimestamp() - __state;
        Stats.AddGather(dt);
        ConnectivityFast.ReportTrip();
        if (TickPhases.Collecting && dt * 1000 / Stopwatch.Frequency >= 20)
        {
            TickPhases.NoteSlow($"path-cost upkeep: {gatherCells:N0} changed cells + {gatherRects:N0} in changed rectangles{GatherProbe.Describe(__instance)}", dt);
            GatherProbe.LogSlowGather(__instance, dt, gatherCells, gatherRects);
        }
    }
}
