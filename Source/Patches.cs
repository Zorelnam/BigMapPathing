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

        void Try(string label, Action patch)
        {
            var before = Ours(harmony);
            try { patch(); ok.Add(label); }
            catch (Exception e)
            {
                failed.Add(label);
                // v1.0.23 (audit A3): a group whose later patch fails must not stay half installed (e.g. snow scaled but
                // deterioration not, or the gas tick skipping cells with no write hook feeding it). Take back every
                // patch this group added, so the game's code runs as before for this feature.
                int undone = 0;
                foreach (var (m, fix) in Ours(harmony))
                    if (!before.Contains((m, fix))) { try { harmony.Unpatch(m, fix); undone++; } catch { } }
                if (e is CopyPinException) Log.Warning($"[BigMapPathing] {label}: not installed on this game build ({e.Message}). It comes back once this mod is checked against the new build.");
                else Log.Error($"[BigMapPathing] Failed to patch {label} ({undone} of its patches taken back, so the game's code runs): {e}");
            }
        }

        SlowPathLog.Init();
        Try("PathFinderJob.Execute", () =>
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

        Try("PathFinder.PathFinderTick", () => harmony.Patch(
            AccessTools.Method(typeof(PathFinder), nameof(PathFinder.PathFinderTick)),
            prefix: new HarmonyMethod(typeof(Patches), nameof(Tick_Prefix)),
            postfix: new HarmonyMethod(typeof(Patches), nameof(Tick_Postfix))));

        Try("PathFinder.ScheduleBatchedPathJobs", () =>
        {
            tmpCurrentWorkRef = AccessTools.FieldRefAccess<PathFinder, List<PathRequest>>("tmpCurrentWork");
            harmony.Patch(AccessTools.Method(typeof(PathFinder), "ScheduleBatchedPathJobs"),
                prefix: new HarmonyMethod(typeof(Patches), nameof(Schedule_Prefix)));
        });

        Try("PathFinder.ScheduleGridJob", () => harmony.Patch(
            AccessTools.Method(typeof(PathFinder), "ScheduleGridJob"),
            prefix: new HarmonyMethod(typeof(Patches), nameof(GridJob_Prefix))));

        Try("PathFinderMapData.GatherData", () => harmony.Patch(
            AccessTools.Method(typeof(PathFinderMapData), nameof(PathFinderMapData.GatherData)),
            prefix: new HarmonyMethod(typeof(Patches), nameof(Gather_Prefix)),
            postfix: new HarmonyMethod(typeof(Patches), nameof(Gather_Postfix))));
        Try("ConnectivitySource.UpdateIncrementally (path-cost upkeep)", () =>
        {
            CopyPins.Require("path-cost upkeep", AccessTools.Method(typeof(ConnectivitySource), nameof(ConnectivitySource.UpdateIncrementally)));
            ConnectivityFast.Apply(harmony);
        });
        Try("Path-cost upkeep probe (hitch catcher)", () => GatherProbe.Apply(harmony));
        Try("FoodUtility.BestFoodSourceOnMap (starving animals' whole-map food search)", () => StarvingFoodScan.Apply(harmony));
        Try("RefuelWorkGiverUtility.FindBestFuel (refuel: fuel kind first)", () => FuelSearchFast.Apply(harmony));
        Try("RefuelWorkGiverUtility.CanRefuel (refuelling waits until fuel appears)", () => RefuelWake.Apply(harmony));
        Try("PawnApparelGenerator.GenerateSpecificRequiredApparel (required clothes narrowed first)", () => ReqApparelFast.Apply(harmony));
        Try("PawnsFinder all-characters list (reused during pawn generation)", () => PawnListReuse.Apply(harmony));
        Try("MemoryUtility.ClearAllMapsAndWorld (forget the game that was left)", () => GameReset.Apply(harmony));

        Try("ListerThings.RemoveSwap", () =>
        {
            CopyPins.Require("fast list removal", AccessTools.Method(typeof(ListerThings), "RemoveSwap"));
            harmony.Patch(
            AccessTools.Method(typeof(ListerThings), "RemoveSwap"),
            prefix: new HarmonyMethod(typeof(FastListRemove), nameof(FastListRemove.Prefix)) { priority = Priority.Low });
        });

        Try("ThingOwner<Thing>.Remove", () =>
        {
            CopyPins.Require("fast spawned-things removal", AccessTools.Method(typeof(ThingOwner<Thing>), "Remove", new[] { typeof(Thing) }));
            FastSpawnedRemove.Init();
            harmony.Patch(
                AccessTools.Method(typeof(ThingOwner<Thing>), "Remove", new[] { typeof(Thing) }),
                prefix: new HarmonyMethod(typeof(FastSpawnedRemove), nameof(FastSpawnedRemove.Prefix)) { priority = Priority.Low });
        });

        Try("Pawn.Tick (wildlife LOD)", () =>
        {
            harmony.Patch(AccessTools.Method(typeof(Pawn), "Tick"),
                prefix: new HarmonyMethod(typeof(WildlifeLod), nameof(WildlifeLod.Prefix)) { priority = 1000 });
        });

        // ---- v0.8: map systems ----
        Try("WindManager.WindManagerTick", () =>
        {
            MapTrims.InitWind();
            harmony.Patch(AccessTools.Method(typeof(WindManager), nameof(WindManager.WindManagerTick)),
                prefix: new HarmonyMethod(typeof(MapTrims), nameof(MapTrims.Wind_Prefix)));
            harmony.Patch(AccessTools.Method(typeof(Map), nameof(Map.MapUpdate)),
                postfix: new HarmonyMethod(typeof(MapTrims), nameof(MapTrims.MapUpdate_Postfix)));
        });
        Try("SteadyEnvironmentEffects (ground weather)", () =>
        {
            MapTrims.InitGround();
            harmony.Patch(AccessTools.Method(typeof(RimWorld.SteadyEnvironmentEffects), nameof(RimWorld.SteadyEnvironmentEffects.SteadyEnvironmentEffectsTick)),
                prefix: new HarmonyMethod(typeof(MapTrims), nameof(MapTrims.Steady_Prefix)),
                finalizer: new HarmonyMethod(typeof(MapTrims), nameof(MapTrims.Steady_Finalizer)));
            var snowM = AccessTools.Method(typeof(SnowGrid), nameof(SnowGrid.AddDepth));
            var sandM = AccessTools.Method(typeof(SandGrid), nameof(SandGrid.AddDepth));
            harmony.Patch(snowM, prefix: new HarmonyMethod(typeof(MapTrims), nameof(MapTrims.SnowAddDepth_Prefix)));
            harmony.Patch(sandM, prefix: new HarmonyMethod(typeof(MapTrims), nameof(MapTrims.SandAddDepth_Prefix)));
            MapTrims.snowAdd = AccessTools.MethodDelegate<System.Action<SnowGrid, IntVec3, float>>(snowM);
            MapTrims.sandAdd = AccessTools.MethodDelegate<System.Action<SandGrid, IntVec3, float>>(sandM);
            harmony.Patch(AccessTools.Method(typeof(GenTemperature), nameof(GenTemperature.PushHeat), new[] { typeof(IntVec3), typeof(Map), typeof(float) }),
                prefix: new HarmonyMethod(typeof(MapTrims), nameof(MapTrims.PushHeat_Prefix)));
            harmony.Patch(AccessTools.Method(typeof(RimWorld.SteadyEnvironmentEffects), "TryDoDeteriorate"),
                prefix: new HarmonyMethod(typeof(MapTrims), nameof(MapTrims.Deteriorate_Prefix)));
        });
        Try("Ground weather: fires, rain on filth, game conditions, deadlife dust", () =>
        {
            harmony.Patch(AccessTools.Method(typeof(RimWorld.FireUtility), nameof(RimWorld.FireUtility.ChanceToStartFireIn)),
                postfix: new HarmonyMethod(typeof(MapTrims), nameof(MapTrims.FireChance_Postfix)));
            CopyPins.Require("ground weather", AccessTools.Method(typeof(RimWorld.GameConditionManager), nameof(RimWorld.GameConditionManager.DoSteadyEffects)));
            harmony.Patch(AccessTools.Method(typeof(RimWorld.GameConditionManager), nameof(RimWorld.GameConditionManager.DoSteadyEffects)),
                prefix: new HarmonyMethod(typeof(MapTrims), nameof(MapTrims.Conditions_Prefix)));
            harmony.Patch(AccessTools.Method(typeof(RimWorld.Filth), nameof(RimWorld.Filth.ThinFilth)),
                prefix: new HarmonyMethod(typeof(MapTrims), nameof(MapTrims.ThinFilth_Prefix)));
            harmony.Patch(AccessTools.Method(typeof(GasUtility), nameof(GasUtility.DoSteadyEffects)),
                prefix: new HarmonyMethod(typeof(MapTrims), nameof(MapTrims.Gas_Prefix)));
        });
        Try("Herd simulation (wake-up hooks)", () => HerdLod.Apply(harmony));
        Try("Pawn graphics warm-up", () => PawnPrewarm.Apply(harmony));
        Try("Off-screen wander jumps", () => WanderJump.Apply(harmony));
        Try("Bills from storage", () => BillScan.Apply(harmony));
        Try("Bill wake-up", () => BillWake.Apply(harmony));
        Try("Faster map labels", () =>
        {
            CopyPins.Require("faster map labels", AccessTools.Method(typeof(ThingOverlays), nameof(ThingOverlays.ThingOverlaysOnGUI)));
            OverlayFast.Apply(harmony);
        });
        Try("Fast plant region walks", () => PlantBfs.Apply(harmony));
        Try("Faster ground weather visits", () => GroundFast.Apply(harmony));
        Try("Faster all-things work scans", () => LazyScan.Apply(harmony));
        Try("Spread map redraws", () => SectionSpread.Apply(harmony));
        Try("Map drawing speed-ups", () => DrawFast.Apply(harmony));
        Try("Check only things near the view", () => NearThings.Apply(harmony));
        Try("Workbench pre-check", () => BillPrecheck.Apply(harmony));
        Try("Dubs Bad Hygiene: sewage cells", () => DbhCompat.Apply(harmony));
        Try("Small exact checks (drill, repair list, temperature, fire start)", () => SmallFast.Apply(harmony));
        Try("Faster random quest pick", () => QuestPickFast.Apply(harmony));
        Try("Item accessibility counted once", () => ItemAccessFast.Apply(harmony));
        Try("Work search pawn filter", () => WorkScanFilter.Apply(harmony));
        Try("Hunting check", () => HuntCheckFast.Apply(harmony));
        Try("Stack merging", () => MergeFast.Apply(harmony));
        Try("Mood total", () => MoodTotalFast.Apply(harmony));
        Try("Wealth base prices", () => WealthPriceMemo.Apply(harmony));
        Try("Pawns held in containers", () => HeldPawnsCache.Apply(harmony));
        Try("Out-of-memory recorder", MemoryWatch.Start); // v0.99.10
        Try("Small path buffers", () => PathBuffers.Apply(harmony)); // v0.99.11
        Try("Dark Ages rocks", () => DaRocks.Apply(harmony));
        Try("Turret search trims", () => TurretIdle.Apply(harmony));
        Try("Combat Extended stage 1", () => CeCompat.Apply(harmony));
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(SelfChecks).TypeHandle);
        Rewrites.CheckWhenLoaded(); // after every mod has patched: replaced methods that another mod rewrites are left to the game
        Try("Fast plant cluster lookup", () => ClusterIndex.Apply(harmony));
        Try("Lower-order plant memo", () => LowerOrderMemo.Apply(harmony));
        Try("Combat Extended: faster new maps", () => CEDefer.Apply(harmony));
        Try("Fast district and room bookkeeping", () => FastMembership.Apply(harmony));
        Try("Interface options (hooked in only while on)", UiHooks.Register);
        Try("Plant batching", () => PlantBatch.Apply(harmony));
        Try("FreezeManager.DoCellSteadyEffects", () =>
        {
            MapTrims.InitFreeze();
            harmony.Patch(AccessTools.Method(typeof(FreezeManager), nameof(FreezeManager.DoCellSteadyEffects)),
                prefix: new HarmonyMethod(typeof(MapTrims), nameof(MapTrims.Freeze_Prefix)));
        });
        Try("FishShadowComponent", () => harmony.Patch(AccessTools.Method(typeof(FishShadowComponent), nameof(FishShadowComponent.MapComponentTick)),
            prefix: new HarmonyMethod(typeof(MapTrims), nameof(MapTrims.Fish_Prefix))));

        // ---- v0.8: world size + new ideas ----
        Try("WildAnimalSpawner.DesiredTotalAnimalWeight", () => harmony.Patch(AccessTools.PropertyGetter(typeof(RimWorld.WildAnimalSpawner), "DesiredTotalAnimalWeight"),
            postfix: new HarmonyMethod(typeof(WorldTrims), nameof(WorldTrims.DesiredAnimalWeight_Postfix))));
        Try("WildPlantSpawner.CurrentPlantDensityFactor", () => harmony.Patch(AccessTools.PropertyGetter(typeof(RimWorld.WildPlantSpawner), nameof(RimWorld.WildPlantSpawner.CurrentPlantDensityFactor)),
            postfix: new HarmonyMethod(typeof(WorldTrims), nameof(WorldTrims.PlantDensity_Postfix))));
        Try("Map.MapPostTick (plant thinning, corpse cleanup)", () => harmony.Patch(AccessTools.Method(typeof(Map), nameof(Map.MapPostTick)),
            postfix: new HarmonyMethod(typeof(WorldTrims), nameof(WorldTrims.MapPostTick_Postfix))));
        Try("Deep wildlife LOD (update rate)", () =>
        {
            harmony.Patch(AccessTools.PropertyGetter(typeof(Pawn), nameof(Pawn.UpdateRateTicks)),
                postfix: new HarmonyMethod(typeof(WorldTrims), nameof(WorldTrims.UpdateRate_Postfix)));
            harmony.Patch(AccessTools.PropertyGetter(typeof(Thing), "MaxTickIntervalRate"),
                postfix: new HarmonyMethod(typeof(WorldTrims), nameof(WorldTrims.MaxRate_Postfix)));
            harmony.Patch(AccessTools.Method(typeof(Pawn), "TickInterval", new[] { typeof(int) }), // v1.0.27: audit D1
                postfix: new HarmonyMethod(typeof(Beats), nameof(Beats.TickInterval_Postfix)));
        });

        // ---- v0.10 ----
        Try("GasGrid (fast gas)", () =>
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

        Try("WildPlantSpawner.CheckSpawnWildPlantAt (edge-first plants)", () =>
        {
            WorldTrims.plantSpawnerMapRef = AccessTools.FieldRefAccess<RimWorld.WildPlantSpawner, Map>("map");
            harmony.Patch(AccessTools.Method(typeof(RimWorld.WildPlantSpawner), "CheckSpawnWildPlantAt"),
                prefix: new HarmonyMethod(typeof(WorldTrims), nameof(WorldTrims.CheckSpawn_Prefix)));
        });
        Try("TempTerrainManager.Tick (fast ice)", () =>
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
        Try("ReservationManager (fast reservation checks)", () =>
        {
            CopyPins.Require("fast reservation checks", AccessTools.Method(typeof(Verse.AI.ReservationManager), nameof(Verse.AI.ReservationManager.CanReserve)),
                AccessTools.Method(typeof(Verse.AI.ReservationManager), nameof(Verse.AI.ReservationManager.CanReserveStack)));
            ReservationIndex.Apply(harmony);
        });
        ColonyFast.Apply(harmony, Try);
        Try("Text.CalcSize/CalcHeight (UI text cache)", () => TextCache.Apply(harmony));
        Try("JobGiver_Work (work search memory, hooked in only while on)", () => WorkSkip.Sync());
        Try("MapEdgeClipDrawer.DrawClippers (edge shading off-screen)", () =>
            harmony.Patch(AccessTools.Method(typeof(MapEdgeClipDrawer), nameof(MapEdgeClipDrawer.DrawClippers)),
                prefix: new HarmonyMethod(typeof(MapTrims), nameof(MapTrims.Clippers_Prefix))));
        Try("ListerHaulables.ListerHaulablesTick (stored item re-check)", () =>
            harmony.Patch(AccessTools.Method(typeof(RimWorld.ListerHaulables), nameof(RimWorld.ListerHaulables.ListerHaulablesTick)),
                prefix: new HarmonyMethod(typeof(MapTrims), nameof(MapTrims.Haulables_Prefix))));

        Try("CellFinder.TryFindRandomReachableCellNearPosition (swarm stragglers)", () => NearCellFast.Apply(harmony));
        Try("PawnApparelGenerator (faster outfit picks)", () => ApparelFast.Apply(harmony));
        Try("Ideo.IdeoTick (idle ideologies)", () => IdeoTrims.Apply(harmony));
        Try("Mod grids on save (skip empty)", () => SaveTrims.Apply(harmony));
        Try("SteadyEnvironmentEffects.AddFallenSnowAt (full snow)", () => WinterTrims.Apply(harmony));
        Try("FleckManager.CreateFleck (off-screen particles)", () => WinterTrims.ApplyFlecks(harmony));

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
        Log.Message($"[BigMapPathing] v{BigMapPathingMod.ModVersion} loaded. {Status}. Fast reset: {BigMapPathingMod.Settings.fastReset}. Fast list removal: {BigMapPathingMod.Settings.fastListRemove}. Fast spawned search: {BigMapPathingMod.Settings.fastSpawnedSearch}. Wildlife LOD: {BigMapPathingMod.Settings.wildlifeLod} (every {BigMapPathingMod.Settings.lodInterval}). Stats: {Stats.FilePath}");
    }

    /// <summary>Every (game method, our patch method) pair this Harmony id has installed right now.</summary>
    private static HashSet<(System.Reflection.MethodBase, System.Reflection.MethodInfo)> Ours(Harmony h)
    {
        var set = new HashSet<(System.Reflection.MethodBase, System.Reflection.MethodInfo)>();
        foreach (var m in h.GetPatchedMethods())
        {
            var info = Harmony.GetPatchInfo(m);
            if (info == null) continue;
            foreach (var list in new[] { info.Prefixes, info.Postfixes, info.Transpilers, info.Finalizers })
                foreach (var p in list) if (p.owner == h.Id) set.Add((m, p.PatchMethod));
        }
        return set;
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
