# Key findings (short; long versions in the claude.ai project docs)

## Long write-ups (claude.ai project "Rimworld modding project", newest first)
- **Now:** `claude/spec-index.md` (copy of rules, decisions, open items), `claude/audit-v1062-fixes-2026-12-23.md` (v1.0.63, v1.0.64), `claude/audit-v1061-fixes-2026-12-23.md` (v1.0.62), `claude/audit-v1059-fixes-2026-12-23.md` (v1.0.61), `claude/built-v1060-2026-12-23.md`, `claude/big-ideas-2026-12-23.md` (its numbers).
- **Test days on the player's colony:** `claude/endgame-run-2026-12-22-v1058.md`, `claude/endgame-run-2026-12-22-v1057.md`, `claude/endgame-run-2026-12-16-v1017.md`, `claude/endgame-run-2026-12-16-v1013.md`, `claude/endgame-run-2026-12-16.md`, `claude/endgame-run-2026-12-15.md`; before that on 1000x1000:
  `claude/testday-2026-12-09.md`, `claude/next-round-2026-12-10.md`, `claude/experiment-plan-2026-12-08.md`, `claude/findings-2026-12-07-v061-test.md`.
- **Ideas and their ranking:** `claude/big-ideas-2026-12-22.md` (v1.0.56, v1.0.57), `claude/perf-ideas-ranking-2026-12-15.md`, `claude/plan-fast-lookups.md` (not built), `claude/world-pawns-plan.md`.
- **Reviews and audits:** `claude/own-audit-2026-12-22.md` (v1.0.52-v1.0.55), `claude/reviews-and-fixes-2026-12-22.md` (v1.0.35-v1.0.51), `claude/audit-suggestions-built-2026-12-21.md`, `claude/audit-2026-12-19-verification.md`, `claude/review-2026-12-11-full.md`, `claude/review-2026-12-10-full.md`,
  `claude/review-2026-12-10.md`, `claude/review-2026-12-08.md` (and `-fourth`, `-fifth`, `-sixth`), `claude/second-review-2026-12-07.md`, `claude/final-review-2026-12-07.md`, `claude/code-review-2026-12-07.md`.
- **Memory:** `claude/gc-and-allocations.md` (the garbage collector from v0.30 to v1.0.61), `claude/gc-test-2026-12-08.md`, `claude/oom-2026-12-10.md`.
- **Freezes and stutters:** `claude/freezes-2026-12-07.md`, `claude/stutters-2026-12-08.md`, `claude/stutters-2026-12-08-part7.md`.
- **Single areas:** `claude/pathfinding-findings.md`, `claude/plant-profiling.md`, `claude/pawn-profiling.md`, `claude/mapgen-2026-12-06.md`, `claude/bills-2026-12-06.md`, `claude/ui-profile-2026-12-06.md`, `claude/ce-integration.md`.
- **Other mods:** `claude/mod-updates-2026-12-19.md`, `claude/new-perf-mods-2026-12-15.md`, `claude/seven-mods-2026-12-09.md`, `claude/levels-mods-2026-12-09.md`, `claude/rimturbo-ideas.md`, `claude/missilegirl-ideas.md`, `claude/hrwo-ideas.md`, `claude/wowgag-ideas-2026-12-08.md`,
  `claude/fasterraidloading-ideas-2026-12-08.md`, `claude/other-performance-mods.md`.
- History only: `claude/roadmap.md`, `claude/bigmappathing-v0.1.md`.

## The test setup
- 1000×1000 maps (glacier, rainforest), ~96-100 mods incl. Combat Extended (+ the CE Performance Patch), Dubs Bad
  Hygiene, Rimefeller, Vanilla Expanded, Odyssey. ~1000 wild animals, ~310k plants, ~1.4 M listed things.
- Profilers cost ~40% speed: judge gains with them off or with light presets ("Everything" inflates drawing).
- No-profiler baseline (glacier, superfast): ~700-830 TPS; allocations ~45-50 MB/s.

## Measured wins (before → after)
- Path search reset: 83 → 116 TPS (v0.1). Slow-animal searches 200+ ms → ~2 ms (speed-aware estimate).
- Plant deaths: 19 ms → 0.25 ms each (list removal + spawned search), die-off 4.6 → 0.75 ms/tick.
- Map generation 1000×1000: 110.7 s → ~89 s → ~97 s varies by map; district rebuild 35 s → 1.7 s; CE rock-chunk step 10 → 2 s.
- Map drawing 1.67 → ~0.4 ms per frame (near-view drawing); map labels 0.35 → 0.04 ms; pawn markers 0.002 ms vs Camera+ 1.1 ms.
- Bills: butchering 9-17 ms → 0.29 ms, cooking ~17 → 0.04-0.2 ms; modded firefighting scan 23 → 0.006 ms.
- Game conditions per cell 0.22 → 0.01 ms/tick; DBH map tick 0.07-0.15 → 0.019 ms.
- GC restart option (profilers on): gen0 65-80 → 0-1 per 5 s, pauses ~300 → ~5 ms per 5 s, 370 → 423 TPS.

## Costs that are small (don't optimise without new data)
- All stat lookups 0.16 ms/tick top-level; comfy temperature 0.028; colonist ticks ~16-18 µs each whatever the job.
- CE turrets idle ~0.06-0.09 ms/tick (with CEPP); vanilla matching methods of Performance Optimizer ≈ 0.08 ms/tick.
- Saves: disk 0.6 ms; Map.ExposeData ~3.2 s is the cost.

## 2026-12-08 test
- Storyteller deciding 1-10 ms; freezes 0.4/1.25/1.44 s were in running OrbitalTraderArrival, CaravanArrivalTributeCollector, VisitorGroup.
- GC at 16 MB/heap: ~0.6 small cleanups per 5 s at ~15 ms each (0.48% paused incl. one 1.23 s full gen-2 cleanup);
  32 MB: 0.24 per 5 s at 48 ms avg (max 97), 0.44% paused, gen-2 1.25 s too → 16 MB gives the shortest pauses.
  Heap climbs ~7.8 → 10-11 GB over 5-8 min, then a blocking-looking 1.25 s full cleanup.
  earlier: no relaunch 15.7 per 5 s at 14 ms (4.4%); 128 MB 0.4 per 5 s at 182 ms with 1.2-6.4 s freezes (some gen0!).

- gc_events (16 MB, 25 min): long freeze = one blocking compacting gen-2 ~3-5 min after a save loads (allocation-
  triggered, no mod calls GC.Collect); later gen-2s run in the background (~25 ms pause). Saves 4.4-4.9 s.

- **Cleanup after loading (v0.86 experiment), one run 2026-12-08:** the induced compacting gen-2 ran during loading
  (1.33 s); no blocking gen-2 in 11 min of play (one background gen-2, 35 ms pause). 0.11% paused.

## Open causes
- **Wild animals' food search 150-470 ms (JobGiver_GetFood, Stutter test 2026-12-08, snow):** wild animals search at
  most 30 regions and never fall back to the whole map (GenClosest: searchRegionsMax 30 → no global search), so the
  cost is somewhere else inside TryFindBestFoodSourceFor; v0.88 times its parts. (`claude/stutters-2026-12-08.md`)
  v0.88.0 test: the time is in GenClosest.ClosestThing_Global (whole map) under BestFoodSourceOnMap.
  **Cause found (v0.88.3 caller chains, 2026-12-08 15:37-15:43): vanilla.** Core ThinkTree "LeaveIfStarving" (wild
  animals, SubTrees_Misc.xml): ThinkNode_ConditionalStarving → CanReachMapEdge → JobGiver_GetFood with
  forceScanWholeMap=true ("one last chance to find some food") → GetMaxRegionsToScan -1 → global search over the
  FoodSource group (~390,000 things, mostly plants) with CanReach + food validator per thing: 160-470 ms each. If
  nothing, JobGiver_ExitMapRandom: the animal walks to the edge and re-thinks on the way, repeating the scan.
  Winter + 1000x1000 map = many starving animals and long walks. (My earlier "a mod hook" guess was wrong: I had
  missed this subtree.)
- **MapPreTick stalls = PathFinderMapData.GatherData** (Stutter test 2026-12-08: 74 stalls 0.17-0.45 s, avg 135 ms
  per real second). GatherData runs only on ticks with path requests (~2.5/s on this save), so changed cells pile up;
  ConnectivitySource.UpdateIncrementally clears a HashSet(160000) per changed cell: .NET HashSet.Clear wipes the
  whole bucket table, ~20 us per call (measured). Fixed v0.88 (ConnectivityFast). Other sources are linear and cheap.
  GatherData's sources run in Parallel.ForEach (worker threads), so main-thread timers under it read ~0.
  **Correction (v0.88.0 test):** with that fixed, 15k changed cells still took 157-465 ms → another cost too.
  Suspect: AreaSource.areaToDeltas lists are never emptied in 1.7 (IL checked: only Prune removes them), so every
  update replays every area change since loading. v0.88.1 measures per source.
- **Why snow makes path-cost updates big:** SnowGrid.CheckVisualOrPathCostChange → (snow category changed) →
  Pathing.RecalculatePerceivedPathCostAt → MapEvents.Notify_PathCostRecalculated → one changed cell. Every outdoor
  cell crosses each snow category once while snow builds (and again while it melts). Vanilla behaviour; our snow
  changes don't add changed cells (skipFullSnow skips cells that can't change; groundWeatherFactor 4 gives the same
  total snow in fewer, bigger steps, so a cell crosses the same categories or skips one). Weathering
  (jongsh.weathering, active) changes building hit points, which also adds changed cells (not measured).
- **Profiler inner timers record only under a running root** (Profiler.Inner_Prefix: activeScope != 0). Light ticks
  skip Pawn.Tick, so no root runs: [idea] timers are silent inside light ticks.
- **Starving whole-map searches mostly succeed** (v0.90.0 run): 35 searches in 2 min, avg 73 ms, 87% of food sources
  turned down by IngestibleNow before CanReach + food check; empty results (where the no-repeat/herd-mate trims act)
  didn't occur. One in-game hour = 2500 ticks ≈ 7 s at 344 TPS.
- **Isekai Dungeons add-on DungeonTracker** (game component): 587 ms once (2026-12-08 17:39:52).
- **Breaking News (vel1de.breakingnews) GameComponent_BreakingNews: 495 ms** once (15:41:25), 41-59 ms on other
  incidents: most likely the recurring unnamed 0.4-0.6 s GameComponentTick spike seen earlier.
- **Royal ascent quest (2026-12-08):** 478-553 ms, of which 4 new pawns 334-400 ms (outfits ~100 ms).
- **Quest stutter 17.7 s** (2026-12-08 15:18:31) in StorytellerTick, CPU-bound: a TradeRequest quest ("Supplies for
  Carsium"). Steps: GetNearbySettlement (WorldReachability per settlement), RandomOfferDuration →
  CaravanArrivalTimeEstimator → WorldPathing.FindPath (clears a planet-layer-sized calcGrid, A*), in test run and run;
  GetRequestedThing; GiveRewards. Which step is slow: unmeasured (v0.88.3 times each).
- **Light ticks are outside Pawn.Tick's timer** (Wildlife LOD prefix skips the original; profiler roots record
  nothing for a skipped original). v0.88 times light-tick steps while the hitch catcher is on.
- **Comfortable temperature range changes within a tick** without apparel/hediff/gene/trait/equipment/life-stage
  notifications (self-check 2026-12-08: -39~30 → 16~26, i.e. no clothes counted). Caller logged from v0.87.3.
- **Quest/raid freezes 2.8-4.6 s (Dec 2):** inside Storyteller.StorytellerTick but outside running the incident →
  the deciding step. Suspect: natural quest chooser test-running every quest (now v0.84 fast pick) or CanFireNow
  checks. storyteller.csv will tell. (`claude/freezes-2026-12-07.md`)
- **GC freezes:** with the restart option at 128 MB × 8 heaps, cleanups are rare but 1.2-6.4 s. Smaller sizes pending
  test. (`claude/gc-and-allocations.md`)
- Unexplained ~0.9 ms/tick of non-pawn ticking things (Dec 2 glacier), RockChunks GenSpawn.Spawn 365 µs × 27k at map gen.

## Game-code facts we rely on (RimWorld 1.7)
- Pawn.Tick runs every tick for every pawn; needs, mind state, guest/prison-break checks are in TickInterval.
- ChanceToStartFireIn returns 0 as soon as the cell holds a Fire (CE only changes the pawn category test).
- DeepDrillUtility.GetBaseResource: null without bedrock; rock terrain → its resource; else a seeded random rock of the tile.
- NaturalRandomQuestChooser: filter all root random quests by CanRun, then weighted pick; CanRun keeps a per-def last-tick cache.
- DangerWatcher.DangerRating recalculates at most every 101 ticks.
- Building_TurretGun.TryFindNewTarget always draws Rand.Value (mortar building pick).
- In 1.7 the cull job's "draw only shadow" result is never stored (shadow-only path dead in vanilla).
- Scribe_Values skips writing values equal to the default.
- Waylith runtime: see environment.md "Runtime facts".
- PathFinderMapData.GatherData: 13 sources (3 costs, areas, perceptual, connectivity, water, fences, buildings,
  factions, fog, persistent danger, darkness), Parallel.ForEach; incremental only from changed cells.
- PathFinder.PathFinderTick: ForceCompleteScheduledJobs → FinalizeRecyclePathJobData → ComputeWorkThisTick →
  GatherData → ScheduleGridJobs → ScheduleBatchedPathJobs; our Stats flush runs in its postfix (every 5 s real time).

- GenClosest.ClosestThingReachable (1.7): first a nearby-region search (RegionwiseBFSWorker, up to the giver's
  MaxRegionsToScanBeforeGlobalSearch) with the same check, then ClosestThing_Global with a wrapper that adds CanReach.
  So a work giver's HasJobOnThing runs in both passes. JobGiver_Work's check captures the scanner (display class).
- v0.91.0 run: colonist work search over an 11-thing list took 68-103 ms in the global pass alone (6-9 ms per
  check), 180-300 ms per work search; ReservationManager.CanReserve 60-102 ms inside. Work giver not yet named.
- A 1000x1000 save took 5.2 s (17:53:17, 875 MB allocated in that frame).
- RefuelWorkGiverUtility.FindBestFuel (1.7 IL): ClosestThingReachable(filter.BestThingRequest, ClosestTouch,
  Deadly, searchRegionsMax -1) with validator !IsForbidden && CanReserve && filter.Allows. A filter with 2+ haulable
  defs gives request HaulableEver → 30-region BFS over all haulables, then a global scan of every haulable with CanReach
  first. ThingFilter.Allows(Thing): inner-if-minified def not allowed (and !onlySpecialFilters) → false.
  Camping Tent (Aoba.Tent) ModernTent: CompRefuelable, WoodLog + Chemfuel → 9 tents caused the 2026-12-08 storm.
- Plant.IngestibleNow (1.7 IL): base Thing.IngestibleNow (FireUtility.IsBurning, def.IsIngestible) first; tree → true;
  else false if growth < harvestMinGrowth, growth < 0.1, LeaflessNow, or (Spawned and max(snow, sand depth) >
  def.hideAtSnowOrSandDepth). v0.93.1 run: only ~25 food sources per starving search reach the walk check.
- Vehicle Interior Framework (workshop 3184281714, Enrico; needs Vehicle Framework) is the mod the 2026-12-09 report
  named. Its Workshop item is removed (Steam serves the old 2024 XML-only "Movable RV w/ Interior!", Chaotic.RVInterior,
  on Pocket Dimensions), so its current code wasn't read. The VMF analysis below is what the fix was checked against.
  Its page says it requires only Vehicle Framework, which itself touches no ReservationManager method (checked
  2026-12-09), so the reservation hooks behind the report must be in VIF's own code; the v0.94.3 stand-aside covers
  any such hook. Confirmation is up to the reporter (setting back on; the log names the hooking mods).
- Vehicle Map Framework (OELS.VehicleMapFramework, CC BY-NC-SA 4.0) prefixes ReservationManager.CanReserve /
  CanReserveStack (answers across maps and skips), TryGetReserver / ReservedBy / FirstRespectedReserver (switch
  `ref __instance` to the target map's manager and continue) and PhysicalInteractionReservationManager.IsReserved /
  IsReservedBy. The target map comes from the thing's MapHeld, else the pawn's TargetMap, else the job's global
  target or ritual map, so for cell targets it can't be told from the arguments. Any fast answer that skips the
  original overrules the switch → v0.94.3 stands aside per method while other mods prefix it.
- Game load order (1.7 PlayDataLoader.DoPlayLoad): mod constructors run in LoadAllActiveMods and their
  ExecuteWhenFinished actions are queued first; StaticConstructorOnStartupUtility.CallAll is queued later in the same
  load. So a check queued from our constructor runs BEFORE mods that patch from a [StaticConstructorOnStartup] class
  (As Above So Below II: HarmonyBoot). v0.94.4: re-checks run again at the first Game.FinalizeInit (LateChecks).
- True Levels (TrueLevels.Mod, 3827919030) and As Above So Below II (astryl.AsAboveSoBelow2, 3776015553): every level
  is a band of ONE map (not separate maps like Vehicle Map Framework). Neither touches ReservationManager. Pathing:
  both split cross-level trips (True Levels: CrossLevelPathing.TryFindPath from FindPathNow/PushRequest prefixes,
  one flat path per level; ASB2: PushRequest/FindPathNow prefixes reject cross-band requests, StartPath prefix
  reroutes), so each search the game runs stays on one level and our FastSearch copy is exact. True Levels
  transpiles RegionTraverser.BFSWorker.BreadthFirstTraverseWork and Reachability.CheckRegionBasedReachability (stair
  links), GenClosest.ClosestThing_Global's local Process and JobGiver_Work.TryIssueJobPackage's local ProcessCell
  (distance across levels), and replaces GasGrid.Tick on levelled maps (prefix returning false; our FastGas already
  stood aside for any bool prefix). True Levels changes map.info.Size around PathFinderMapData.GatherData only while
  a map is being made (MapGenPatches.Presenting); our per-cell caches size from map.cellIndices, unaffected.
  Long version: claude.ai project doc claude/levels-mods-2026-12-09.md.
- True Levels' bill radius: TheRadiusIsMeasuredFromAbove prefixes WorkGiver_DoBill.TryFindBestIngredientsHelper
  (thingValidator, billGiver, searchRadius) and wraps the validator: distance measured with the levels stacked
  (LevelLayout, the bench's level), plus a per-bill "use other floors" choice (BillsAcrossLevels, saved on the bill,
  default from the billsFromOtherFloors option); NoteTheBill (prefix/finalizer on TryFindBestBillIngredients) sets the
  bill being searched. Vehicle Map Framework makes vehicle interiors with MapGenerator.GenerateMap (so they are in
  Find.Maps) and removes them with Game.DeinitAndRemoveMap. → v0.94.5 compatibility corrections for BillScan.
- Seven mods checked 2026-12-09 (v0.94.6; long version claude/seven-mods-2026-12-09.md). Weathering and Mines
  (MinesAutomated) use no Harmony. Pick Up And Haul (dreadarm), Deep and Deeper and Vanilla Vehicles Expanded (+T3)
  hook nothing we hook (PUAH's BillStack.FirstShouldDoNow guard only makes the game find less; our bench pre-check
  uses AnyShouldDoNow and can only let the game search). Project RimFactory (1.7 loads the root Assemblies folder):
  SpawnedFoodSearchInnerScan transpiler works around ClosestThing_Global (our food search stays exact);
  ReservationManager.Reserve prefix (our index reads the reservation list itself); Thing.set_Position prefix/postfix
  only for items (category Item; ours only pawns). Vehicle Framework patches through SmashTools.HarmonyPatcher (no
  attributes): StartPath prefix (WanderJump stands aside since v0.94.4), GasGrid.GasCanMoveTo (FastGas calls the
  game's TryDiffuseGases, so it applies), Notify_BuildingRepaired (calls UpdateBuilding by reflection; our repair
  skip is exact). SmashTools.CameraController/CameraView.PatchOcclusionCulling add transpilers to
  DynamicDrawManager.DrawDynamicThings, MapDrawer.DrawMapMesh, CellRenderer and a MapDrawer.ViewRect patch **at run
  time, when an extra camera view opens** → NearThings and DrawFast re-check every 10 s (v0.94.6).
## Mods and what we learned from them
- Combat Extended (Dec 6 build) already includes CEPP's projectile collision rewrite; CE upstream is absorbing such fixes.
- CEPP ~35 toggles (`claude/ce-integration.md`); HRWO is 1.6-only and saves MapComponents; Missile Girl (RocketMan fork)
  ships game DLL copies and loads every DLL in its plugin folder; not active.
- CE load-order trap (2026-12-09, missing `CE_Backpack_<bodytype>` / `Broadwrap_Male` textures): CE 16.7.4 (979aed6f0d)
  transpiles DrawEquipmentAiming by rewriting `codes[Count-2]` (assumes it is Graphics.DrawMesh). RimDark 40k Framework
  (Core40k.dll, RenderWeaponAttachments) inserts `ldarg0-2, ldloc0-1, call DrawAttachments` before every `ret`. If RimDark
  loads first, CE rewrites the wrong call → InvalidProgramException → CE's PatchAll aborts → backpack layer and headwear
  path fixes never apply. Fix: load CE before RimDark Framework (RimDark has no rule against it); CE #4854 (hardened match)
  fixes it upstream. Not a BMP issue.
- "Not generating ores for asteroid step" (a mod's log line, not the game's) is printed once per ore lump in
  GenStep_RocksFromGrid's lump scatter: 25 on a 250×250 flat map, 400 on 1000×1000 (4 lumps per 10k cells). Noise.

Project docs index: pathfinding-findings, plant-profiling, pawn-profiling, gc-and-allocations, gc-test-2026-12-08, mapgen-2026-12-06,
bills-2026-12-06, ui-profile-2026-12-06, findings-2026-12-07-v061-test, freezes-2026-12-07, code-review /
final-review / second-review (2026-12-07), review-2026-12-08, other-performance-mods, rimturbo-ideas, hrwo-ideas, missilegirl-ideas,
ce-integration, world-pawns-plan, roadmap, bigmappathing-v0.1, stutters-2026-12-08 (+ part7), review-2026-12-08-fourth, review-2026-12-08-fifth, review-2026-12-08-sixth, review-2026-12-10, review-2026-12-10-full, review-2026-12-11-full, wowgag-ideas-2026-12-08, fasterraidloading-ideas-2026-12-08, experiment-plan-2026-12-08.
- Test day 2026-12-09 (v0.96.0, fresh 1000×1000 colony; long version claude/testday-2026-12-09.md): TradeRequest quest
  froze 15.3 s in QuestNode_TradeRequest_GetRequestedThing: PlayerItemAccessibilityUtility.PossiblyAccessible scans the
  per-frame list of every thing on the map (~1M+) once per candidate item def → O(defs × things), grows with map area.
  (Corrected in the second run: the Kindred rows billed the whole lazy pawn generation to its postfix; the cost is outfits.) CEPP halves CE per-call costs (projectile
  2.2×, raider job 1.8×, shot 1.9×); raider target picking stays 3.2 ms/call. Cleanup-after-load (1.5 s) doesn't stop a
  1.05 s full collection 20 s into play. Heap ~9.8 GB with "low memory" collections on the player's PC.
- Test day 2 (v0.96.3): memory restart option on vs off on the same colony: same TPS (263 vs 271), same pauses
  (~0.12 % vs ~0.11 %, 44+13 vs 51+16 collections), one post-load blocking full GC either way → no measurable benefit
  today. Trade request 15.3 s → 0.33 s. Matched CE battle: CEPP 0.29 vs 0.72 ms/tick (−60 %). Profiler caveat: a
  hook on an iterator method (GeneratePawns) times the whole enumeration.
- CE LightingTracker (CE 979aed6f0d): HighestCoverAt and GameGlowAt each `Array.Fill(cache, -1f)` over the whole map on
  the first call of every TicksAbs (2 × 4 MB on 1000×1000). Callers: ProjectileCE collision (1156, 1724), shot report
  and shoot line (Verb_LaunchProjectileCE 677, 1478), suppression cover rating, AI_Utility, Verb_ShootCE, CE's
  GetShootingTargetScore postfix. Only those two methods and the constructor touch the arrays/tick fields (checked at
  startup by CeLighting). v0.97.0 resets only the touched cells; offline test 4M lookups identical (ADR-0034).
- CE RayCastSuppression: `PawnsNearSegment(..., 3, false, true).Except(PawnsInRange(..., 3))` per bullet per tick: a new
  HashSet each call. Called from CheckForCollisionBetween (when ExactPosition.y ≤ 3) and the beam paths.
- CE battle tests only (v0.97.1, 2026-12-09 19:35 with CEPP / 19:43 CEPP off + ours; 29 vs 26 raiders, 35.5k vs 34.0k
  bullet ticks; whole-battle averages, earlier pair 18:44/18:52 recomputed the same way). Per call, CEPP / ours /
  neither (18:52): ProjectileCE.Tick 47 / 45 / 80 µs; CheckForCollisionBetween 42 / 40 / 74; TryCollideWith 26 / 22 /
  68; RayCastSuppression 16 / 21 / 21 µs (garbage 1.2 / 2.2 / 3.7 KB per call: set reuse cuts garbage, not time);
  HighestCoverAt 0.30 / 0.31 µs. Lighting wipe confirmed as the bullet cost; ours = CEPP there. All CE roots 0.222 vs
  0.245 ms/tick: the rest is CEPP's trims (TryStartCastOn 1.9k vs 10.4k calls, CurAmmoProjectile 0.65M vs 2.5M) plus
  cover search (186 vs 273 µs/call). Self-checks clean (lighting 68, suppression 118).
- Raiders' TryGiveJob (ours run): 66 calls, 3.2 ms each (0.013 ms/tick); target choice (UpdateEnemyTarget →
  BestAttackTarget) 1.6 ms per call; where to shoot from (TryFindShootingPosition → CastPositionFinder) 3.7 ms per
  search in 26 of them (20 ms per search in the CEPP run, 7 searches), ~1,260 EvaluateCell per search at 2.8 µs, of
  which CastPositionPreference 1.3 µs (CoverUtility.CalculateOverallBlockChance 0.9 µs); ~60% of EvaluateCell untimed.
- "Where the time goes" on BMP-test-base (v0.98.1, 2026-12-09 20:19-20:29, Low TPS profilers, so absolute TPS is
  lower than without them: 141 TPS, sim 4.2 ms/tick, sim busy 58 %, other 15 ms/frame at 28 FPS). Base built: 14 beds,
  stove, butcher table, no research bench, 16 pieces skipped, research picked a mod project (AYFatRendering).
  Colonists worked (ConstructFinishFrames 12.8k jobs, GrowerSow 7.6k, Mine 1.7k, harvest 1.4k, hauling).
  **Work searches 1.25 ms/tick, 0.94 of it in 40 work givers that never found a job** (no babies, patients or
  dependencies in this colony): DoctorFeedHumanlikes 0.91 ms/scan (0.147 ms/tick), Breastfeed 0.54 ms/scan (0.143),
  DeconstructForBlueprint 0.076, DoBillsCook 0.058 (no raw food), AdministerHemogen 0.050, StudyInteract 0.048,
  EBSG AdministerResource/Dependency 0.046 + 0.045, HandlingFeedPatientAnimals 0.039, TendOtherUrgent 0.036,
  BottleFeedBaby / PlayWithBaby / DBH washChild ~0.023-0.029 each. World pawns tick 0.37 ms/tick for ~28-31 awake world
  pawns (27 faction leaders kept awake by hediffs, 17 of them Kindred_SunShroud). Ticking things besides pawns
  0.51 ms/tick: DA_MineableSteelBeetle (Dark Ages: Beasts and Monsters) 539 rocks ticking every tick 0.16 ms/tick,
  doors 249/tick 0.058, IsekaiComponent.CompTickRare 290 µs per call 0.059. Map upkeep unchanged (0.86 ms/tick).
- After v0.99.2 on the same base (21:09-21:19 vs 20:19-20:29, Low TPS profilers): work search pawn filter ran for
  FeedPatient only (Breastfeed, BottleFeed and Tend* stood aside: Simple Baby Carry patches them). DoctorFeedHumanlikes
  0.912 → 0.112 ms per search (−88 %), HandlingFeedPatientAnimals 0.726 → 0.194; 38 self-checks passed. Work searches
  1.246 → 1.267 ms/tick overall (more searches: 15.5k vs 13.2k; Breastfeed 0.54 → 0.80 ms each, not filtered).
  TPS 142 → 146, sim 4.18 → 3.94 ms/tick. Dark Ages rocks: still 539 ticking per tick: the patch was on and recognised
  DA_MineableSteelBeetle but parked none (cause unknown; v0.99.5 counts the reasons). Simple Baby Carry's patches
  (1.7 DLL): Tend.HasJobOnThing postfix turns false→true only for a baby with ShouldBeTendedNowByPlayer; Breastfeed
  prefixes/postfix only set null/false; FeedBabyManually PTG postfix prepends carried babies; BottleFeedBaby.JobOnThing
  postfix may redirect the job (not reviewed further).
- **Correction (2026-12-09 21:55): work_givers.csv rows are cumulative per session** (searches, scans, msTotal keep
  growing); summing rows inflated totals ~25×. Correct (last row per session): work searches 0.045 ms/tick on the old
  base (20:19 and 21:09), 0.11 on the new base (21:42); work givers that never found a job 0.033-0.038 ms/tick, not
  0.94. Per-search figures (msTotal/scans) were right: feed patients 0.95 → 0.10 → 0.08 ms, breastfeed 0.56 → 0.83
  (aside) → 0.05 ms with the Simple Baby Carry entry. So ADR-0036 is exact and works but is worth ~0.01 ms/tick.
- New base (v0.99.5 build, 21:42-21:52): Dark Ages rocks 538 parked, DA_MineableSteelBeetle 0.162 → 0.0001 ms/tick,
  "everything else" ticking 0.50 → 0.37 ms/tick. **CE hunting: HunterHunt 14 scans, 310 ms each, max 2,256 ms**
  (WorkGiver_HunterHunt.CanFindHuntingPosition → CastPositionFinder.TryFindCastPosition with CE's verb: long CE range
  × CE line-of-sight per cell; the HasJobOnThing only needs whether a position exists). Base: one wall and one well
  not placed (bad cells) → v0.99.6 picks a site where every structure cell is buildable and clears plants first.
  One "WorkGiver_DoBill provided target TableButcher but yielded no actual job" error (watch: bill fail-fast/precheck?).
- **OutOfMemoryException in PathFinderTick at test start (2026-12-09 22:22 crash, 22:35 again, game survived):**
  RimWorld 1.7's PathFinderMapData.GatherData runs the path data sources in Parallel.For on worker threads;
  FactionSource.PathFindCost → ReservationManager.IsReservedAndRespected (→ FirstRespectedReserver). Our
  ReservationIndex prefix ran there and updated its index (dictionaries, mirror array) in place from several threads
  at once; at unpause the reservation list had changed, so several threads rebuilt it together. Likely cause of the
  corruption → OOM (not proven, but it's the code on that stack and a real race). v0.99.8: ReservationIndex answers
  on the main thread only. Rule: anything patched on methods reachable from GatherData must be thread-safe or
  main-thread-only (sources: Area, Building, Connectivity, Cost, Darkness, Faction, Fence, Fog, Perceptual,
  PersistentDanger, Water).
- Hunting check (v0.99.7) stood aside in the 22:35 run: Vanilla Expanded Framework prefixes TryFindCastPosition (a void
  prefix widening maxRangeFromTarget for melee-range weapons). v0.99.8 accepts void prefixes on the search (they only
  change the request). HunterHunt in that run (not filtered): 7 scans, 111 ms avg, max 440 ms.
- Camera (player, 2026-12-10): our wider zoom range wrote CameraMapConfig.sizeRange every frame from a range cached at
  first sight, and replaced CurrentZoom, so a camera mod's range and zoom steps (Simple Camera Setting: min/max zoom,
  silhouette distance, display distance / work bar) never applied. v0.99.8 stands aside when the range at first sight
  isn't the game's default, when someone else changes it after we wrote it, or when another mod hooks the camera.
- Code review 2026-12-10 (v0.97.0-v0.99.8): worker-thread entry points during play in 1.7 are
  PathFinderMapData.GatherData (Parallel.ForEach over path data sources) and FleckSystemBase.ForceDraw
  (GenThreading.SliceWorkNoAlloc); everything else found (DefDatabase, XML, save list, tile finder) is loading/UI.
  Only ReservationIndex sat on the GatherData path (fixed v0.99.8). Fixed: camera save clamp while standing aside.
- 2026-12-10 08:23-08:36 "where the time goes" (v0.99.8, base from 22:16): Superfast 138 TPS mean (3.9 ms/tick), same
  as 21:09-22:45 runs (146-153) within noise. Work searches 7.0 s total in 10 min (GrowerSow 1.56 s, HunterHunt 0.80 s
  in 9 scans, 88 ms avg, max 0.42 s; BottleFeedBaby 0.80 s). The OOM in PathFinderTick happened again 0.7 s after
  start, so the ReservationIndex race (ADR-0041) was not (or not the only) cause. Hunting check and the zoom range
  stood aside for Vehicle Map Framework; reservation checks stood aside on 5 methods for VMF; DA rocks 539 parked;
  work filter on for 6 types, 82 self-checks. No DoBill "no actual job" error this time.
- Harmony 2.x (player's build) emits `rethrow` when a finalizer returns the caught exception unchanged (MethodCreator.
  EmitFinalization), so our timer finalizers don't cut stacks short. The OOM's stack ending at PathFinderTick "+0x109"
  (same Ref id each time) is how the game/Waylith reports it.
- Vehicle Map Framework 1.7: Patch_CastPositionFinder_TryFindCastPosition = one bool prefix; when caster.Map !=
  target.MapHeld but same base map it runs CastPositionFinderOnVehicle.TryFindCastPosition (own EvaluateCell, own
  statics) and skips the game's; otherwise the game's search runs. → compatVmfHuntCheck (ADR-0042).
- RimWorld 1.7 PathFinder.ComputeWorkThisTick takes every due request (no cap); each scheduled path job takes a pooled
  PathUniqueState (providers ushort[cells], blocked [cells], excluded list) and PathJobOutput, created with the map's
  cell count when the pools are empty (first ticks after loading).
- 2026-12-10 09:22-09:32 "where the time goes" (v0.99.10): **OOM cause found.** oom.txt: game process 32.98 GB
  private (21 GB in RAM), managed heap 10.1 GB, PC commit 48.9 of 49.1 GB; thrown in Waylith NativeAllocationRuntime
  ← NativeList ctor ← PathFinder.PathJobOutput.Initialize ← GetOrCreatePathJobOutput ← ScheduleBatchedPathJobs
  (vanilla). memory.csv: process 23.8 GB at start → 32.9 GB at +10 s, flat after (heap flat): ~9 GB of pooled path
  buffers (12 MB path list + ~3 MB state per concurrent search, ~600 at once after loading). → ADR-0043.
  Same run: 136 TPS (same as before). Hunting check on alongside VMF (2 self-checks): HunterHunt 8 scans, 20 ms avg,
  max 94 ms, 160 ms total (before: 9 scans, 88 ms avg, max 418 ms, 796 ms total). Work searches 5.6 s total.
  The recorder counted the Harmony rethrow as a second error (fixed: one record per error).
- 2026-12-10 10:28-10:40 "where the time goes" (v0.99.11): **OOM fixed.** No out-of-memory error (oom.txt untouched).
  memory.csv: process 23.9 GB at start → 26.3 GB at +10 s (was 32.9) → 24.25 GB at +20 s (spare buffers freed) →
  23.6 GB at the end (was 32.7). PC commit 40.7-41.3 of 49.1 GB (was 48.7-49.0). ~9 GB less for the whole session.
  TPS 148.5 mean / 138.5 median (136-138 before), sim 4.13 ms/tick: the growing path lists cost nothing visible.
  HunterHunt 7 scans, 22 ms avg, max 86 ms (2 self-checks). "[VehicleMapFramework] Error while apply patching" in the
  log since 08:26: VMF's own prefix on Exosuit.Building_MaintenanceBay.DynamicDrawPhaseAt asks for a field cachePawn
  the Exosuit mod no longer has (not ours).
- 2026-12-10 11:03-11:38 "next round" (v0.99.12), details in ADR-0044 and claude/next-round-2026-12-10.md:
  drawing per frame: map 2.86 ms (things 1.01, map mesh 0.49, map components 0.43), interface 2.31 ms (map labels
  0.89 — OverlayFast stood aside for Field Tents' call swap — colonist bar 0.52, alerts 0.28); ~10 ms of the ~15 ms
  "other" per frame is outside our timers. World pawns: Kindred_SunShroud on 17 leaders counts down normally from
  ~90,000 ticks at game start (test artifact of a new game). Wildlife LOD A/B: wild ticks 0.76 → 0.21 ms/tick, TPS 126
  → 136.5 median (player has it on; Scribe default true). CE battle: TryFindShootingPosition 27× at 12.2 ms (CE line
  of sight 16k × 0.021 ms), 0.02 ms/tick average.
- RimTurbo v1.3.0 reviewed again 2026-12-10 (claude/rimturbo-ideas.md): nothing big left that is exact and
  compatible; only the O(1) hediff/gene/skill/need lookups are worth measuring (unmeasured; Kindred-heavy pawns).
  Fused pawn ticks, parallel pre-tick and the global stat cache stay rejected.
- 2026-12-10 12:47 "where the time goes" with the lookup counter: pawn lookups (hediff/gene/skill/need) cost an
  estimated 0.0025 ms/tick (1,210 HasHediff, 464 HasActiveGene, 259 GetFirstHediffOfDef calls/tick; 0.6-2.2 entries
  walked; 1.10 ns per entry) → not built (ADR-0047). Same day 11:54 check run of the map-labels fix (v0.99.13):
  159 TPS median vs 138.5 at 10:28, other ms/frame 13.8 vs 14.7 (≈ the 0.9 ms of labels); no errors from us.
  DoBill "yielded no actual job" (TableButcher) once again in the 12:47 run (3 of 7 runs on the new base).
- 2026-12-10 13:41 player: no stack counts at close zoom. Cause: CameraFeatures.StandAside (v0.99.8) restored
  moveSpeedScale but not sizeRange; Update_Prefix had already written the widened range (3-80) in the first frames
  before the game-start late check saw VMF's camera hook, so the game's CurrentZoom (our prefix off while aside) used
  min 3 → Closest only below 4. Stack counts and bed owners draw only at Closest. Fixed (PutBack). Also tidy screen's
  Left Alt reveal used Input.GetKey only; now Event.current.alt.
- 2026-12-10 full code review (v1.0.2; claude/review-2026-12-10-full.md). DoBill "yielded no actual job" (TableButcher,
  4 test logs): JobGiver_Work asks a scanner twice in one tick (GenClosest validator → HasJobOnThing → JobOnThing,
  then JobOnThing on the chosen thing; IL of 1.7 TryIssueJobPackage, the job is made right after that giver's scan,
  inside the loop). BillScan storage-first stored lastOutside[bill] = now on the first ask; the second ask saw
  now - last = 0 < 2000 → wait → no ingredients → null job, and vanilla then set nextTickToSearchForIngredients.
  Corpses are outside storage, hence the butcher table. Fixed: wait only when now > last. Also: status icons are drawn
  in Map.MapUpdate (OverlayDrawer.DrawAllOverlays), before OnGUI; GUI-only state (Event.current) must not be cached per
  frame from there. Callers of CameraDriver.CurrentZoom during the label pass: Thing/Building_Bed/CompAssignableToPawn/
  CompThingContainer.DrawGUIOverlay only. VGE MaintenanceAndDeterioration and CE DangerTracker/LightingTracker save
  methods hold only their grid (IL), so skipping them is safe.
- 2026-12-10 15:01 player report "Hughes/Gabriela started 10 jobs in one tick" (Ingest Corpse_Crow / Hunt GuineaPig,
  jobGiver BreakingNews.JobGiver_BNTribe): not ours (no BMP frame; our reservation fast path stands aside on CanReserve
  for VMF; hunting check only in WorkGiver_HunterHunt). Breaking News (vel1de.breakingnews, ships its source) gives its
  factionless tribe a Hunt job without job.ignoreDesignations: 1.7 JobDriver_Hunt fails at once without a Hunt
  designation (IL: FailOn b__13_0). Its eat job targets a corpse two members share, without a reservation check, and
  its 600-tick "don't repeat" memory keeps one key, so eat/hunt alternate forever. Same session: "Faction_71 referenced
  but not deep-saved" on autosave (AutosaveRealTime only starts the game's autosave; source unknown, not BN's tribe,
  which has no faction).
- 2026-12-11 review of every file (v1.0.3; claude/review-2026-12-11-full.md). Statics that held the old map after
  MemoryUtility.ClearAllMapsAndWorld: NearThings.current, FastGas.lastGrid/lastState, DrawFast.reachFor, GroupBar.boxes,
  PathHeatmap.queue, SectionSpread.waiting. bugcheck R8 now also covers GasGrid, MapDrawer, DynamicDrawManager, Section
  and this mod's own small classes that hold game objects. Re-compared with the 1.7 IL: Thing.set_Position (ColonyFast),
  SituationalThoughtHandler.UpdateAllMoodThoughts, GasGrid.Tick, CompDeepDrill.CanDrillNow + DeepDrillUtility.GetBaseResource,
  MapDrawer.MapMeshDrawerUpdate_First + DrawMapMesh (loop order x outer, z inner), SteadyEnvironmentEffects
  FinalDeteriorationRate (0 when !CanEverDeteriorate) and TryDoDeteriorate; WildPlantSpawner.EnoughLowerOrderPlantsNearby
  is only called from CalculatePlantsWhichCanGrowAt.
- 2026-12-15 new performance mods read (claude/new-perf-mods-2026-12-15.md), none switched on yet, nothing tested in
  play. Portable Performance (Local.PortablePerformance, needs PurePatcher): installs in its Mod constructor, stands aside
  per method when another Harmony owner exists (postfix-only tolerated); we load earlier, so overlaps resolve to us.
  PurePatcher body rewrites (HealthTick, GetStatValue, ComfortableTemperatureRange, DefDatabase.GetNamed/GetByShortHash,
  ListerBuildings queries, GenGrid.InBounds) are invisible to Harmony checks; none of them is a method we compare IL
  for. ComfortableTemperatureRange then runs our memo in front of theirs (both claim exact; same invalidation list).
  Its "inbounds" feature (on by default) is a Harmony prefix on GenGrid.InBounds when PurePatcher isn't used; its own
  note says the prefix may cost more than the method. Nana's Performance: NoStorageBlockersIn prefix (our prefix checks
  __runOriginal, our postfix records whichever result: fine); ThingOverlaysOnGUI transpiler only swaps
  Thing.DrawGUIOverlay for a static void(Thing) method, the case OverlayFast accepts. Colony QoL Pack sliced raids
  throw an abort exception out of PawnGenerator.GeneratePawn; PawnListReuse's finalizer passes it on and resets.
- 2026-12-15 game-code facts read for the idea ranking (claude/perf-ideas-ranking-2026-12-15.md, Docs "Big Map
  Pathing: performance ideas from other mods"): ThingWithComps.Tick calls CompTick on every comp with no check;
  HealthTick copies the hediff list and, per entry, checks tmpRemovedHediffs (hediffs removed this tick, normally empty;
  corrected 2026-12-15: not a check against the live list, so not n²) before Tick/PostTick, then walks the list again
  for ShouldRemove; Hediff.Tick/PostTick are empty in the base class, HediffWithComps.PostTick loops its comps; Gene.Tick is empty and
  GeneTrackerTick calls Gene.Active + Tick per gene every tick; Pawn.Tick calls IsHiddenFromPlayer (hediff walk for
  HediffComp_Invisibility, non-player pawns) before Selector.IsSelected, and IsWorldPawn twice; PatherTick starts with
  WillCollideWithPawnAt(own cell); ThinkNode_PrioritySorter calls GetPriority inside its retry loop; StatWorker.GetValue
  has a same-tick temporaryStatCache that GetStatValue never uses (cacheStaleAfterTicks -1); Faction.RelationWith is a
  linear loop over relations; PowerNet.CurrentEnergyGainRate sums every power comp every tick; ResourceCounter recounts
  all stored things every 204 ticks.
- 2026-12-15 first end-game colony run (v1.0.4, copy of "Eastern Isuay" as BMP-endgame, 325×325, 14 colonists, 35
  pawns, 10 min Superfast; claude/endgame-run-2026-12-15.md):
  - Overall: 190 TPS, 3.4 ms sim/tick, 28 FPS, ~14 ms/frame outside the sim.
  - Colonists ~1.14 ms/tick: Tick 0.41 (~30 µs each vs 16-18 on the test base), TickInterval 0.58 (~0.28 ms per call;
    work search 0.15, mood 0.07), TickRare 0.15. Mechs and PRF drones 0.32. Other ticking things ~0.85 (mostly mods).
  - Map 0.44 (mod map components 0.25). World 0.31 (FactionManagerTick 0.13, world pawns 0.10).
  - Work search 0.17 ms/tick (HaulMerge 1.4 ms per scan, 99% empty; HaulCorpses 191 corpses never a job).
  - Lists up to 122 hediffs and 56 genes; lookups still ~0.01 ms/tick (ADR-0047 holds).
  - ReqApparelFast self-check tripped (cached 0 pairs, fresh 1, for a requirement with no RequiredTag/ApparelDef): its
    cache assumed apparel defs and requirements never change at runtime.
- 2026-12-15 checks before building the "idle ticks" release (1.7 IL):
  - ThingWithComps.Tick/TickInterval/TickRare/TickLong call the comp method on every comp, and the ThingComp base
    methods are empty. Skipping them saves one empty virtual call per comp (a few ns), about what a per-thing lookup
    costs, so it was not built.
  - WorkGiver_Merge.JobOnThing walks slotGroup.HeldThings. Every target it accepts is in ListerMergeables for a player
    pawn (ShouldBeMergeable: unforbidden for the player, in a slot group, stackCount != stackLimit; CanStackWith
    overrides Thing/ThingWithComps/MinifiedThing need the same def+stuff, Book never stacks). Built: MergeFast (v1.0.5).
  - ApparelRequirementTagsMatch's alternate tag choices roll Rand.Value against each choice's chance: the test is random,
    which explains ReqApparelFast's self-check trip.
- 2026-12-15 end-game colony, v1.0.5, two sessions (18:04 Low TPS; 18:16 + colonist detail, frame, UI;
  claude/endgame-run-2026-12-15.md):
  - Session 1 isn't the same game state as the first run (66 vs 35 pawns at the end; the start tick differs by 15),
    so compare per call, not totals. MergeFast stood aside: 9 mod classes override CanStackWith; fixed in v1.0.6.
  - Faction manager (session 1): GoodwillSituationManager.GoodwillManagerTick 0.105 ms/tick = RecalculateAll every 1000
    ticks over 78 factions, ~105 ms each time; Faction.FactionTick 78 calls/tick, 0.041 ms/tick.
  - Colonists (session 2, detail timers on, values inflated):
    - TickInterval 0.68 ms/tick; JobTrackerTickInterval 0.39; DetermineNextJob 0.37 (0.03/tick, ~12 ms each).
    - ThinkNode_PrioritySorter 0.32, of which CE JobGiver_UpdateLoadout.GetPriority 0.12 (0.07 calls/tick, ~1.8 ms
      each, ~2.3 per pick: the sorter re-scores); work search 0.17.
    - Need_Mood.NeedInterval 0.17; ThoughtHandler.TotalMoodOffset 0.108 (0.08/tick, ~1.35 ms each).
  - Colonists' Tick 0.52 ms/tick:
    - Big parts: JobTrackerTick/DriverTick 0.12, PatherTick 0.06, comps 0.044.
    - Small parts: HealthTick 0.023 (~1.6 µs each), verbs 0.018, equipment 0.015, abilities 0.014, genes 0.012,
      effecters 0.006. The "idle ticks" parts are small, as the IL suggested.
  - Drawing per frame: Map.MapUpdate ~4.7 ms (DrawDynamicThings 2.8, pawn rendering ~1.7 for ~76 pawns), interface
    ~3.6 ms (two OnGUI passes; colonist bar ~0.9 per pass ≈ 1.8 ms per frame, grouped bar on).
- 2026-12-15 end-game colony, v1.0.8, two sessions (19:02 Low TPS, 19:15 detail). Both started at tick 21515386, so the
  pause-on-load fix works. Pawns at the end: 32 and 43.
  - Session 1 vs run 1 (17:22): 206 vs 190 TPS; sim 3.30 vs 3.40 ms/tick; ~12.8 vs ~14 ms per frame outside the sim.
    Colonist TickInterval 0.41 vs 0.58 ms/tick.
  - Detail vs 18:16:
    - CE UpdateLoadout.GetPriority 0.016 vs 0.124 ms/tick; 8,227 of 10,345 scores reused, 96 self-checks passed.
    - TotalMoodOffset 0.025 vs 0.108 (~0.31 vs ~1.35 ms per call); 126 + 98 self-checks passed.
    - Priority sorter 0.15 vs 0.32.
  - MergeFast: 99.8% of storage walks skipped (1,242,506 of 1,245,124; 2,480 self-checks passed). The 9 mod rules were
    read as 5 never, 3 restrict, 1 same-def. But HaulMerge still costs ~1.25 ms per scan: the cost is the scan over
    ~390 mergeables (pre-checks, reachability), not the walk. Next: filter hopeless mergeables out of
    PotentialWorkThingsGlobal.
  - Goodwill: Kindred's GoodwillSituationWorker_KindredSide.GetNaturalGoodwillOffset is 0.10 of the 0.114 ms/tick
    (~2 ms per call, ~50 calls per 1000-tick recalculation, ~100 ms stutter). Its body calls Kindred allegiance helpers
    (game component lookups, side/patron/opposed checks); which one is slow is not timed yet.
  - Grouped colonist bar: ColonistBarOnGUI ~0.66 vs ~0.9 ms per call. Our postfix is 0.2 of it; the rest is the game's
    and other mods' code, plus portrait re-renders.
- 2026-12-15 (IL, 1.7): WorkGiver_HaulCorpses only overrides JobOnThing (`isinst Corpse` → null; animal-of-other-faction
  reserver → null; then WorkGiver_Haul.JobOnThing = PawnCanAutomaticallyHaulFast + HaulToStorageJob); its list and
  ShouldSkip are WorkGiver_Haul's (all of listerHaulables). WorkGiver_Merge.JobOnThing: full stack → null,
  PawnCanAutomaticallyHaul, group = GetSlotGroup().StorageGroup ?? group, CanReserve, then the held-things walk.
  In the v1.0.8 sessions TryFindBestBetterStorageFor ran only ~0.05 times per tick, so the corpse cost is not the
  storage search; HaulGeneral scans the same haulables list for 0.16 ms, HaulCorpses 1.02 ms.
- 2026-12-16 v1.0.9 colony run: HaulMerge 1.46 → 0.13-0.15 ms per scan (filter left out 927,583 of 928,135 listed
  stacks). Goodwill spike: GoodwillSituationWorker_KindredSide → KindredAllegiance.SideOffset → KindredNoBanner99.Offset
  ~2.24 ms per call; it calls KindredNpc.PlayerHasVampire → PlayerBestVampire → PawnsFinder.AllMapsCaravansAndTravelling
  Transporters_Alive_FreeColonists → PawnsFinder.AllMaps → MapPawns.AllPawns → AllPawnsUnspawned =
  ThingOwnerUtility.GetAllThingsRecursively over every container on the map (rebuilt on every call). Corpse hauling:
  1 ms per scan but ~0.024 scans/tick; WorkGiver_HaulCorpses.JobOnThing 0.007 calls/tick, 0.4 us. C# note:
  MethodInfo == compares ReflectedType too, so t.GetMethod(...) on a subclass never equals the base's MethodInfo.
- 2026-12-16 v1.0.12 colony run: goodwill (KindredSide) 0.104 → 0.010 ms/tick. Stats top-level 0.375 ms/tick, repeats
  0.058 ms/tick, 0 changed repeats (stat reuse not built). MapPawns.AllPawnsUnspawned 2.9 ms per call, 0.1 calls/tick
  (0.28-0.43 ms/tick); Isekai PassiveTreeTracker.UpdateColonistCountCache (from IsekaiComponent.CompTickRare) is ~3 ms
  per call. WealthWatcher.ForceRecount ~40 ms. Faction.RelationWith 8.5 calls/tick, 0.3 us. CE ProjectileCE.TryCollideWith
  ~132 us/call, its CE callees ~15 us. PRF drone station Tick has no body of its own (base class has it).
- Long write-ups of the end-game colony round: claude/endgame-run-2026-12-15.md (runs 1-3, v1.0.4-1.0.8),
  claude/endgame-run-2026-12-16.md (v1.0.9 and v1.0.12 runs: goodwill chain, stat repeats, container walk),
  claude/endgame-run-2026-12-16-v1013.md (v1.0.13 run: cache results, wealth recount, CE hits, interface per frame).
- 2026-12-16 v1.0.13 colony run: AllPawnsUnspawned 0.28-0.43 → ~0.01 ms/tick; Isekai comp → ~0.01; session 2 247 TPS
  (other 11.6 ms/frame, sim 3.02 ms/tick). Wealth recount 35-50 ms every ~25 s real (items ~26 ms, floors 0.2 ms;
  CalculableRecipe 3.8 us, not worth a memo). CE TryCollideWith has no other hooks; bullet hits (BulletCE.Impact →
  TakeDamage → injuries/deaths) run inside it. Interface: MapInterface 2.2 ms/frame (colonist bar 0.9 of it, our
  grouped bar postfix 0.5, MapUIOnGUI 0.46, ThingOverlays 0.35). Harmony fact: a MethodInfo read through a subclass
  (t.GetMethod on a type that only inherits it) can't be patched ("only implemented methods"): read it from
  DeclaringType.
- 2026-12-16 v1.0.14 colony run (11:22/11:34): TPS s1 233 (28 pawns, sim 2.72), s2 249 (sim 3.11). Corpse one-class
  list now recognised, but stands aside: bambaryla.bor.redux.settingswindow hooks the job check (corpse hauling is
  ~0.024 ms/tick anyway). Wealth recount: items ~27 ms of 37-53 ms; it is the valuing (Thing.MarketValue ~5-7 us per
  item, thousands of items), not the finding; no exact cheap fix (an item's value depends on HP, quality, stuff, comps
  and mod stat parts). CE: BulletCE.Impact is 0.067 of TryCollideWith's 0.070 ms/tick (bullet hits, closed). Drone
  warnings still 2058/839 per session: the test runs on the frozen BMP-endgame copy, so the player's in-game fix shows
  only after re-copying the colony.
- 2026-12-16 drawing (v1.0.14 run, session 2, per frame): grouped bar DrawMini 0.30 ms for ~17 small portraits; nearly
  all of it is PortraitsCache.RenderPortrait (~0.29 renders/frame, ~1 ms each). Renders come from
  PortraitsCache.SetAnimatedPortraitsDirty: IsAnimated = the pawn's DamageFlasher FlashingNowOrRecently (after a hit),
  redrawn every frame while flashing. Our bar already draws on Repaint only. MapGizmoUtility.MapUIOnGUI 0.39 ms/frame
  = GizmoGridDrawer.DrawGizmoGridFor, which already caches the selection's gizmos per frame (cacheFrame).
- 2026-12-16 review (v1.0.17, three passes over everything since v1.0.3): Map.GetChildHolders includes passing ships and
  IThingHolder map components besides ThingHolder-group things; a departing trade ship (PassingShipManager.RemoveShip)
  takes its contents without ThingOwner notifications, so HeldPawnsCache now counts ship add/remove as a change.
- 2026-12-16 v1.0.17 check run (14:03/14:15, new colony copy at tick 22005491, 15-16 colonists): no self-check trips
  (stack merging 530+506, mood total 224+190, containers 523+466, CE loadout 100+94, required clothes 21+1); no error
  from our code. TPS 262 (s1) and 200 (s2, 92 pawns spawned). "Williams started 10 jobs in one tick" x5 in a fight:
  a Kindred multi-hit strike (KindredEffects.Strike) applies many hits in one tick and each hit's clamor ends the
  target's job (HearClamor -> EndCurrentJob); no frame of ours. The PRF drone loop is back with a new station
  (CaretakerDroneStation2469141) at the same spot: the drone still goes for the rubble at (160,146).
- 2026-12-16 v1.0.17 published on GitHub (zip checked: 410,287 bytes). The player, back to normal play on his own
  colony: "it runs faster" (no numbers; the test sessions above are the measured figures).
- 2026-12-16 game update 1.7.5028 rev893 -> 1.7.5041 rev1065 (Assembly-CSharp 1.7.9833 -> 1.7.9846). Method-by-method IL
  diff (names resolved; copies kept in the session at ~/game-5028 and ~/game-5041, tool ~/game-5041/ildiff.py): 38 of
  ~91,700 methods changed, none hooked or copied by us. Changes: Steam Deck / Steam Frame controller glyphs (SteamDeck),
  UI scale safety (ResolutionUtility, Dialog_Options, PrefsData), hotkey tips on map/world controls (PlaySettings,
  TimeControls, Command.GizmoOnGUIInt), paint designator, mod XML files read in sorted order (DirectXmlLoader.SortFiles),
  texture atlas page caching, three alert texts (deathrest, mech charger, creepjoiner). BMP v1.0.17 loaded on it with
  "all 78 patches OK". The update also put back the stock RimWorld.runtimeconfig.json (the GC size setting has to be
  applied again if it was in use) and replaced steam_api64.dll.
- 2026-12-16 "pawns don't haul onto existing stacks" (player): not ours. Same with fastMerge and fastStorageCells off;
  no self-check trip in the 16:28/19:20 sessions. Cause: the stacks were on separate shelves. WorkGiver_Merge only looks
  for a target inside the thing's own storage group (slotGroup.StorageGroup ?? slotGroup), and haulers pick the
  closest free cell, not a matching stack. Linking the shelves into one storage group fixed it (player confirmed).
- 2026-12-19 five mod updates read (long version: claude/mod-updates-2026-12-19.md): WOWGAG (power batching = trim;
  Power Tab / Gore Perfected only), Performance Overhaul (10 new exact features; overlaps our FastGas, mood, MergeFast,
  wind trim), RimTurbo v1.3.1-1.4.1 (mostly threading), Colony QoL Pack (gameplay/UI only), Float Menu Performance
  Optimizer (UI, only while a menu is open). None active. Lead: Performance Overhaul memoizes
  StatWorker_MarketValue.CalculatedBaseMarketValue per (def, stuff) during WealthWatcher.ForceRecount; it calls
  CalculableRecipe (3.8 us) first, so ADR-0056's "0.01 ms/tick" may hide most of the 37-53 ms recount spike. Unmeasured.
- 2026-12-19 v1.0.19 colony run (15:42/15:54, new copy of the colony at 15:39): all self-checks passed, no error from
  our code. TPS 177 / 150 (Dec 16: 262 / 200); sim 4.18 / 4.66 ms per tick (3.08 / 3.65). Cause: colony mechanoids
  ticking 35.9 per tick (6.5 on Dec 16; their tick 0.056 -> 0.424 ms, interval 0.026 -> 0.162) and their work searches
  (TryIssueJobPackage 0.131 -> 0.264): the colony, not the mod. Idea timers (ms per tick): world objects 0.077-0.107
  (293 objects, timer cost included), DoBill.JobOnThing 0.050-0.055 (repeat after a found job 0.003), QuestManagerTick
  0.042-0.050, IsReservedByAnyQuest(Pawn) 0.034, style scan 0.009-0.012, ListerHaulablesTick 0.010,
  IsBorrowedByAnyFaction 0.001-0.005, alerts 0.01 with 0 same-frame repeats. Wealth recount ~22-23 ms every ~2,550
  ticks (worst window ~49 ms); base price inside it ~11 ms (49-52%), ~2,520 calls for ~230 (def, stuff) pairs.
  Right-click menu A/B (Benjy, 1 option): game's refresh 207 rebuilds in 15 s at 5.04 ms each = 69.5 ms per second;
  500 ms limit 30 rebuilds at 5.16 ms = 10.3 ms per second. Command buttons with one colonist selected ~0.5 ms per
  frame drawn (MapGizmoUtility.MapUIOnGUI). Decisions: ADR-0060.
- 2026-12-19 v1.0.22 confirmation run (16:38/16:50, same colony copy as 15:39): wealth base-price memo on, 532 + 517
  self-checks passed, 75,970 + 67,028 prices reused, 7,546 + 6,637 worked out (~91% reused). Base price inside recounts
  11.2-11.4 -> 1.4 ms per recount; recount per window (median) 36.9 / 34.3 -> 17.0 / 9.9 ms, p90 42-44 -> 27 / 23 ms,
  worst 47.6 / 49.4 -> 48.5 (one, session 1) / 29.6 ms. All other self-checks passed; no error from our code.
  TPS 145 / 130 (15:42 run: 177 / 150): session 1 had a visiting group (other humanlike 8.3 -> 16.7 ticking,
  other-faction animals 0.35 -> 5.5); session 2 sim per tick fell 4.66 -> 4.40 ms but frame time outside the
  simulation rose 11.3 -> 15.6 ms, with map drawing and interface about the same or lower (interface 1.25 -> 0.72 ms per
  frame now that the menu test deselects; MapGizmoUtility 0.51 -> 0.05 ms): not in any profiler, so not attributed.
  Right-click A/B (Benjy, 2 options): game 206 rebuilds at 1.46 ms = 20.1 ms per second; 500 ms limit 30 at 1.59 ms =
  3.2 ms per second (GetOptions cost varies with the situation: 5.0 ms each in the 15:54 run).

- 2026-12-21, 1.7 code facts checked during the audit (part 5-6): TickManagerUpdate stops after `tickRateMultiplier * 2`
  ticks per frame and after `clock.ElapsedMilliseconds > 45.45` (checked after each tick, whole ms); `ticksThisFrame` is
  reset before the Paused return. `IsHashIntervalTick(n, delta)` = `abs((id hash + TicksGame) % n) < delta`, so beats
  count at most once per TickInterval call (needs 150, hediff givers 60, ~100 other beat-gated places). Thing.DoTick runs
  TickInterval when `tickDelta >= interval` (catch-up the next tick, not on the beat). SnowGrid.AddDepth tops a
  0.999-1.0 cell up to 1.0 with a Rand draw; AddFallenSnowAt makes its noise lazily with Rand.Range. MapDrawer never
  clears `globalDirtyFlags`. AlertsReadoutUpdate checks quest alerts only on `frameCount % 20 == 0`. SimplePool (jobs) is
  a FIFO queue. Details in the claude.ai project doc audit-2026-12-19-verification.md.
- 2026-12-21, more 1.7 code facts (audit parts 7-8): TickList.Tick sends every list (normal, rare, long) through
  Thing.DoTick, which dispatches TickRare/TickLong itself. A carried pawn is ticked from the carrier's Thing.DoTick
  held-things loop, after the carrier's Tick/TickInterval returned (not nested in Pawn.Tick). WorldPawns.WorldPawnsTick
  calls DoTick (inside World.WorldTick). JobGiver_Work makes the job for the best target of a priority group after the
  group loop, via scannerWhoProvidedTarget, with no further PawnCanUseWorkGiver call. RegionAndRoomUpdater
  .TryRebuildDirtyRegionsAndRooms returns at once when `working` or disabled. CultureInfoUtility sets the main thread to
  InvariantCulture. Assembly-CSharp's version is 1.7.9846.31964 for 1.7.5041 (VersionControl: build = days since
  2000 - 4805, rev = seconds*2/60), so it changes every build. Rand.Seed's setter logs an error unless a state was pushed.
  Harmony 3 (shipped): priority -1 means "default 400"; once a prefix returns false, later prefixes that could change
  the call (bool return, ref/out or reference-type parameters) aren't called.
- 2026-12-21 08:43-08:54, v1.0.30, colony copy session 1 (Low TPS profilers, steady 30 FPS, Superfast x40), vs
  2026-12-19 16:37 (v1.0.22, same test): sim ms/tick median 4.73 -> 3.36 (-29%) with more pawns (61 -> 78 spawned,
  15 -> 17 colonists); TPS mean 145 -> 155 (median 138 -> 143); FPS 28.5 -> 27.4; time outside the ticks per frame
  11.5 -> 16.5 ms, so at 30 FPS drawing now limits TPS. Adaptive LOD sat at level 3 all session (new A7 signal; it
  never rose before), so part of the per-tick drop is that trim, not exact speed-ups. Frame budget mean 22-29 ms,
  loop always ended on its budget; late frames ~7-10 per 5 s, all more than 8 ms late (hitches, not limiter jitter).
  Copy pins written (Config/BigMapPathing_copy_pins.txt). New stand-asides, both correct: reservation index (VMF's
  prefixes run after ours and would be skipped, audit A2) and CE ammo-to-projectile (three CE add-ons patch it, D22).
  One "Exception ticking Dawn" NRE inside Thing.DoTick (not seen in the Dec 19 logs; no frame of ours in the trace).
  Session 2 never ran: v1.0.29's PerFrame check called Find.TickManager at the main menu (no game) inside the UI
  profiler's Root.OnGUI root, every OnGUI threw, black screen. Fixed in v1.0.31.
- 2026-12-21 09:06-09:17, v1.0.31, colony copy session 2 (detail profilers): a raid was on (17 hostiles, 109 pawns,
  18 colonists; Dec 19's session 2 had 72 pawns, no hostiles), so not comparable: TPS mean 121 / median 86 (Dec 19:
  130 / 132), sim ms/tick median 4.33 (4.25). During the fight the time outside the ticks was ~20-30 ms per frame and
  the steady-FPS controller cut the tick budget to 8-17 ms to hold ~27 FPS; after it, TPS 185-238 with budgets ~28 ms.
  Menu A/B skipped (no free colonist). Black screen fix confirmed (the interface profiler ran). No errors of ours;
  "Exception ticking Dawn" did not repeat; new game/mod errors: a corpse draw NRE (FieldTents/Kindred render stack,
  55x) and a CE melee NRE, neither with our code beyond profiler timers. Test day finished; settings put back from
  the 2026-12-19 backups.
- 2026-12-21, 1.7 code facts for K4-K8 (v1.0.33-34): Harmony 3 passes a by-ref `__instance` as the receiver's address
  and a by-value one as a load of the same storage, so a later prefix sees an earlier prefix's switch. Beauty:
  CellBeauty reads the room's PsychologicallyOutdoors, Roofed(c), TerrainAt(c) (temp > foundation-without-under > top),
  pollution, and each thing's Beauty stat = def statBases, stuff factors/offsets (quality-scaled), comps'
  GetStatOffset/GetStatFactor(StatDef) (overridden in 1.7 by CompAffectedByFacilities and CompUniqueWeapon only),
  parts StatPart_Quality + StatPart_ContentsBeauty (IBeautyContainer: outfit stands, bookcases). Terrain changes that
  skip DoTerrainChangedEffects: SetUnderTerrain, RemoveGravshipTerrainUnsafe, ResetGrids; roof: RemoveRoofUnsafe.
  Stack shrinks on spawned things outside SplitOff/TryAbsorbStack: CompDissolution.TriggerDissolutionEvent,
  TendUtility.DoTend (medicine), PsychicRitualToil_InvokeHorax.ConsumeRequiredOffering. Building.MaxItemsInCell is
  virtual. Colony mechs: CompOverseerSubject.CompTick calls CanGoFeral (Spawned, Awake, IsColonyMechRequiringMechanitor)
  twice every tick per mech. PathFinder builds a PathGridDoorsBlockedJob per path request (every door, cost provider
  and pawn) on worker threads, with lists gathered once per tick (EnsureDoorsPawnsCached).
- 2026-12-21 10:02-10:27 v1.0.34 run (player's colony, profilers off): no error or self-check trip from our code; the
  error guard stayed silent. K4 confirmed: the 09:17 log stood aside on 5 reservation methods for Vehicle Map Framework
  ("its prefix runs after ours"); now none. K8: a mod adds Beauty/BeautyOutdoors parts (StatPart_BeautyByAge,
  ByLeafless, ByBlooming, ByWeeds), so the beauty memo runs in its fallback (500-tick limit, tolerant check); storage
  memo exact. Calm A/B (K2): A (Vanilla-safe values) 215/201/191/198 TPS at ~16.5 FPS; B (player's settings)
  233/233/191/207 at ~28 FPS; medians 199.1 vs 219.7 (+10.4%). Drift between the halves (~15%) is larger than the
  A/B gap in the second half (~+2%) than in the first (~+12%): one run of 10-second blocks is noisy. A also has steady
  frame rate off (vanilla's 45 ms tick budget), so B gets ~70% more frames and still more TPS. One NRE in
  CellFinder.TryFindRandomCellNear from JobGiver_ExitMap (prefixes by DeepAndDeeper and Kindred; not ours).
- 2026-12-21 [LTO] Colony Groups (workshop 2345493945, DerekBickley.LTOColonyGroupsFinal; supportedVersions up to 1.6,
  no 1.7 folder): bool prefixes at default priority on ColonistBar.ColonistBarOnGUI, Highlight,
  MapColonistsOrCorpsesInScreenRect, CaravanMembersCaravansInScreenRect, ColonistOrCorpseAt, CaravanMemberCaravanAt and
  GetColonistsInOrder, all returning false (its own TacticalColonistBar and drawer draw everything); postfix on
  MarkColonistsDirty. Our BarPicture prefix (Priority.Last) is never called with it; nothing else of ours hooks those.
- 2026-12-21 [LFS] UI Rethemed - Colonist Portrait (workshop 3847790828, needs UIRethemed.Core, has a 1.7 build):
  Harmony prefix (priority 800) on ColonistBar.ColonistBarOnGUI draws its own bar (BarDrawer: reveal animation,
  hover-unfold cards, hover cards) then returns true; prefix (800) on ColonistBarColonistDrawer.DrawColonist returns
  false while its bar is on and a postfix draws its PortraitCard; postfix on GetColonistsInOrder (dedup plus tucked
  pawns). Our BarPicture would have double-drawn its cards; v1.0.37 stands aside for it (and any bar-drawing mod).
- 2026-12-21 12:20-12:45 v1.0.37 test day on a fresh copy of the colony (95 then 82 pawns, no raid; +[LFS] Colonist
  Portrait): session 1 TPS 210 (v1.0.30 this morning: 147), FPS 28 both; simulation 3.44 ms/tick (3.32 with 78 pawns);
  time outside the ticks 9.2 ms/frame (17.5). Most of the gain is outside the simulation, and the frame profile shows
  fewer pawns on screen per frame (about 9 vs 19 in the 09:06 session): the camera position saved in each copy differs,
  so the drawing gain can't be credited to the mod. Interface drawing 0.54 ms/frame (0.78); colonist bar 0.217
  ms/frame with LFS's bar (it replaces the portraits; our picture stood aside). **Corrected 2026-12-23: these two are per tick, not per
  frame; per frame the interface was 3.0 and the bar 1.38 ms.** No errors or self-check trips.
  K7: colony mechs 15 ticking, 0.22 ms/tick (Tick 0.137 + TickInterval 0.084); IsColonyMechRequiringMechanitor 380
  calls/tick, 0.009 ms/tick (mostly ForbidUtility); door/pawn cost grid per path search 0.004 ms/tick, its per-tick
  lists 0.001: nothing worth building. The overseer CompTick row was missing (short type name; v1.0.38 uses the full
  name). The picture stood aside for Simple Baby Carry at start (v1.0.37 rule too strict; ADR-0074).
- 2026-12-21 review of v1.0.31-v1.0.39 (player's request): one bug, fixed in v1.0.40: ModPins counted our own assembly as
  "another mod", so any release of ours would have looked like a mod update and taken out hooks of ours. Checked and
  fine: K5 wraps (stateful ones rethrow; ReserversOf fills a HashSet, so a retry adds nothing twice), trim group gates
  match their hooks' settings, K8 hook parameter names against 1.7.5041 (DoTend medicine, SetPolluted cell,
  SetUnderTerrain c, RemoveGravshipTerrainUnsafe cell, ConsumeRequiredOffering psychicRitual), vanilla beauty average
  order and float sums identical, BarPicture bookkeeping in vanilla's order (Entries before DrawLocs), CompatAuto never
  re-patches at run time (so hooks taken out by ModPins stay out), watched mode doesn't patch other mods' methods.
- 2026-12-21 12:35-12:45 colonist detail (18 colonists): by job, Meditate 0.305 ms/tick (Pawn.Tick), Wait_MaintainPosture
  0.221 (TickInterval), job choice 0.215, PatherTick 0.141, needs 0.136 (mood 0.110). 1.7 code: the Meditate toil's
  pre-tick action runs every tick: time assignment, MeditationTick (skill, comfort, joy, Notify_Meditated, psyfocus gain =
  two GetStatValue calls (MeditationFocusGain, MeditationFocusStrength of the focus thing) plus CompMeditationFocus.Used),
  and with a natural focus the anima-tree loop over every cell in FocusObjectSearchRadius; its FailOn checks
  CanMeditateNow and SafeEnvironmentalConditions every tick. JobDriver_Wait runs CheckForAutoAttack every 4 ticks
  (9 cells' things, hostility checks). v1.0.41 adds timers for these.

- 2026-12-21 (v1.0.41 test day): GameWatch.Fingerprint resolves member tokens (Module.ResolveMember); for other mods' code it gave different hashes at start-up and at game start although the DLLs were unchanged (CE dated 6 Dec), so the mod update watch flagged CE and VEF methods. Other mods' code is now fingerprinted without resolving members (ModPins.Shape). Harmony Unpatch costs ~0.5 s per call on this mod list; ~400 timer stubs taken out one by one froze loading for minutes.
- 2026-12-21 (v1.0.42 test day, session 2, 15:04-15:14, 18 colonists): loading normal, no mod-watch warnings.
  Meditation ~97 us per meditating pawn per tick (3.4 meditators when any; 0.33 ms/tick then, ~0.14 averaged):
  safety FailOn lambda 49 us (SafeEnvironmentalConditions 39 us, of which Region.DangerFor -> SafeTemperatureRange,
  ComfyTemperatureMin 15.5 us + Max 7.1 us, cached by the game for one tick only; CanMeditateNow 7 us);
  pre-tick action 44 us (MeditationTick 41: joy ~21, skill learning, psyfocus gain 6); anima loop not reached.
  Waiting: CheckForAutoAttack 0.003 ms/tick (not a cost). The "Wait_MaintainPosture" cost is job choice when the
  wait ends: 9.4 ms per search, 0.02/tick; job choice overall 5.7 ms per search (0.19 ms/tick), mostly not inside
  the timed job/work givers (ClosestThingReachable 0.125 ms/tick is the largest named part).
- 2026-12-21 (same run, work_givers.csv 15:04-15:14): 5,510 work searches, 15.8 s total, 2.9 ms per search, ~0.24 ms/tick (≈ the 0.19 ms/tick job choice row). Top: Exosuit MF_CarryPilotToGantry_Haul 3.8 s (1.7 ms per scan), BuildRoofs 1.35 s, DBH LoadWashing 1.0 s; Exosuit gantry givers together ~5.7 s (~0.09 ms/tick). Exosuit's PotentialWorkThingsGlobal walks every maintenance bay and asks PilotToFetch (auto-assist, capability checks). Not patched (ADR-0078).
- 2026-12-21 (normal play, v1.0.43): the v1.0.42 code-only fingerprint (opcodes, constants, strings; no member resolution) of 5 CE methods differed between the record made during the 15:04 test-day session and the 16:24 normal start. CE DLL unchanged (6 Dec). Cause unknown; candidates: a load-time assembly rewrite that differs between the test day's mod setup and normal play (Waylith or a prepatcher), or a different copy of the assembly. v1.0.44 dumps the listings with module mvid and assembly path.
- 2026-12-22 (cause of the mod-watch false alarms; replaces the guesses of 21 Dec): on 1.7 HarmonyMod.RuntimeIL.dll
  installs patches into the method body (MethodBodyUpdater: a "default" and a "current" body per method).
  MethodBase.GetMethodBody gives the patched code: all 13 recorded fingerprints checked (9 CE, Rimatomics, Rimefeller,
  GlitterNet, VEF) differ from the same fingerprint of the DLL on disk. The record was made in a test-day session;
  its combat timers sat on TryFindNewTarget, CurAmmoProjectile, HighestCoverAt and RayCastSuppression and its pawn
  timers on every ThinkNode.GetPriority (JobGiver_UpdateLoadout): exactly the five reported. v1.0.41's false alarms
  (start-up vs game start) fit too: patches were added in between. **Rule: to read a method's own code use
  PatchProcessor.GetOriginalInstructions, never GetMethodBody().GetILAsByteArray().** GetMethodBody() == null is fine.
- 2026-12-22 (outside review of v1.0.45, supplied by the player; source reading against 1.7.5041): one bug, confirmed:
  SteadyEnvironmentEffects.TryDoDeteriorate calls itself for each item a corpse wears, so MapTrims' k-fold repeat gave
  worn items 2k-1 rolls (fixed v1.0.46: the repeat flag stays set through the original's run). Worn items are not
  spawned, so StatPart_EnvironmentalEffects doesn't apply and they deteriorate under a roof too. Known and left: with
  k > 1 the terrain fleck and heat-glow rolls in DoCellSteadyEffects still run once per visit (visual only). The review
  found no mismatch between our copied methods and the game; it didn't cover performance or mod compatibility.
- 2026-12-22 (own review of v1.0.46: all code changed since v1.0.40, then the whole mod for two mistake classes):
  **Skipping by a fixed rhythm on top of the game's own rhythm loses events for good when the periods share a factor.**
  Found: PlantBatch skipped comps' CompTickLong (CompSpawnSubplant resets meditationTicksToday only in the update with
  DayTick < 2000: 30 updates a day against N = 4 or 8 -> half the trees never; model: grass progress 0.18-0.88x at 4,
  0.18-0.64x at 8, for 20,000 meditation ticks a day), fish shadows (every 4th tick against lake intervals of 450, 310,
  50...: half the lakes never). Checked and fine: meditation check (DriverTick runs every tick, also in light ticks), CE
  turret beat (CE asks every tick), wind, stored-item re-check, idle ideologies, Beats, herd follower beats.
  Repeats that call themselves: ground weather's snow, sand, filth, conditions, heat and fire are right.
  GetMethodBody: the remaining uses are null checks and SaveTrims' size limit (fails safe). Flags are cleared on errors.
- 2026-12-22 (engine, UnityStubs + RimWorld.dll): `RenderTexture.active` is null while the screen is the target. Setting it
  starts a draw list for that texture; setting null ends it. Always restore it, null included.
- 2026-12-22 (1.7.5041): `ListerThings.Add` runs for the map's lister and for every region's (`use` = Global or Region), and
  region rebuilds re-add things that were already there. Hooks that mean "a thing appeared" must check `use`.
- 2026-12-22 (v1.0.48 test day, 08:53-09:15, 325x325): no errors through our code, no self-check trips. Our patches install in
  770 / 725 / 661 ms; on v1.0.42 the same stretch of the log (Compatibility line to "loaded") took 5.3 s (audit SPEED-1).
  Meditation trim at 30 ticks: safety check 0.048 -> 0.001 ms/tick; a meditator's tick ~97 -> ~65 us.
  Simulation 3.24 / 3.05 ms/tick (21 Dec: 3.68), but fewer drones and another moment of the colony: not credited to us.
  Work searches 3.98 ms each (21 Dec 2.87), 0.32 ms/tick: +0.75 of the +1.1 ms is Exosuit's six gantry givers, 1.9 ms per
  search together, ~0.15 ms/tick. More colonists reached them (WG_RepairAtGantry in 11% of searches, was 6%).
  Rimfactory drones: 566 "Vanilla Pathing Failed - Drone Returning to Station" in 3 minutes of session 1; StartPath fails its
  reachability check, so no path search runs. In the logs since 15 Dec, in varying numbers.
- 2026-12-22 (hooks compared with the game): **anything the game counts or rounds per call goes wrong when it is called less
  often.** Rounded damage (CeilToInt per plant update), cooldowns counted per tick call (flight, comps, EMP), minimum costs
  per cell (Walk 50, Amble 60), chances capped at 1. When adding a trim that skips calls, look for all four.
- 2026-12-22 (v1.0.48 test day, 325x325): `PathFinderTick` 0.033 ms/tick with everything in it; `GatherData` 0.005.
- `AreaSource.areaToDeltas` is never emptied: after one area edit since loading every gather reports a change and all path cost
  grids are rebuilt (matters on big maps). `Area.Invert()` and `Area.Clear()` never tell the path data (game bug).
- 2026-12-22: `AccessTools.TypeByName` needs `Outer+Inner` for a nested type and returns null without a word otherwise. Take the
  type from a field where possible, and log when a mod is loaded but its type isn't found (SaveTrims' muzzle grid was dead
  since v0.28 this way).
- 2026-12-22: Waylith draws on its own render thread; the main thread waits only in the profiler zones "Throttle" and
  "WaitForRenderThreadDequeue". RimWorld 1.7 ships a frame profiler (debug actions, General, "Frame profiler") that shows them.
- 2026-12-22, from older profiles: turret reload scans 0.005 ms/tick (longest 2-19 ms), room cleanliness look-ups ~0.001,
  world pawn clean-up 3.0 ms worst tick: none worth a patch (spec/audit-2026-12-22/VERDICTS-speed-ideas.md).
- 2026-12-22 test day on v1.0.51 (325x325, 20 colonists): 118 five-second rows per session; median TPS 257.8 and 244.0, against
  197.6 and 228.0 on v1.0.48 the same morning; simulation 2.85/3.11 against 3.24/3.05 ms/tick; outside ticks 9.3/8.2 against
  11.3/11.7 ms/frame. Not credited to the changes: simulation time went down in one session and up in the other.
- 2026-12-22 (Exosuit gantry work givers, code + work_givers.csv 10:48 session): they return their own short list (maintenance bays) but
  also ask for `BuildingArtificial`. ClosestThingReachable then first walks up to 30 regions and tests every artificial building in
  them (all fail "is it a bay?"), and only then looks at the list. Six givers, 10,370 scans, 0 jobs found, 19.9 of 43.2 s of
  work-search time (~0.14 ms/tick with timers on). Exact shortcut: ask the bays themselves first; if none has work, skip the search
  (every HasJobOnThing read so far needs a Building_MaintenanceBay; WG_LoadWildcardAmmo is in Exosuit's CE DLL, not read yet).
  WG_RepairAtGantry costs more per scan (3.4 ms): probably an ammo search for a suit that needs reloading. DBH's LoadWashing (0 found, 2.2 s)
  may be the same pattern: check.
- 2026-12-22 12:05, the game's own frame profiler (v1.0.52, player's colony, 1,871 frames, about half at top speed and half at a lower one or
  paused): frame 25.8 ms = GameUpdate 19.6 (ticks and the per-frame updates) + CaptureFrame 6.1. CaptureFrame runs on the main thread after the
  game's update: it collects the map's draw calls (MapRenderFeature 1.6 in the frame shown) and draws the interface (ImGuiRenderFeature 2.2,
  this window included). Our timers don't cover most of it, so it is most of the "unexplained ~10 ms". Real work, not waiting. The
  profiler hides waiting unless "Ignore throttle" is off.
- 2026-12-22: the endgame test run does save once ("BMP-endgame-savetest", minute 5). I missed it at first and wrote that no save was made.
- 2026-12-22 v1.0.52 first play (11:59-12:06): Exosuit shortcut on for all 6 givers, no exceptions, no self-check trips, no watch warnings.
- 2026-12-22 12:25, second frame profiler reading (v1.0.52, normal play, no profilers of ours, top speed only, 292 frames): frame 35.8 ms (28
  FPS, target 30), 13.5 ticks per frame (~377 TPS; test runs with profilers showed 244-258). GameUpdate 29.2, CaptureFrame 6.5: interface 3.1
  (OnGUI 2.4), extra cameras 1.74, map draw calls 1.6. **No waiting:** the parts add up to the whole frame, and 292 x 35.8 ms is the ~10 s
  recorded. With the map's per-frame updates (~4 ms by our timers) that explains the "unexplained ~10 ms". E6 is answered.
- 2026-12-22 (RimWorld.dll `CameraCaptureFeature`): for each enabled camera with a target texture (water depth excluded) the engine makes a
  draw item from every map draw command again, sorts and draws them. Vanilla's gravship mask camera starts off; VGE's, VMF's and
  SmashTools' cameras are inactive or used on demand. So a mod keeps one on: not found yet.
- 2026-12-22 test day on v1.0.53 (12:36, 12:48; a newer copy of the colony than in the morning): Exosuit gantry givers 1.05 / 1.58 s instead of
  15.0 / 19.9 s; per work search 0.13 / 0.15 ms instead of 1.25 / 1.79; share of work-search time 7% instead of 42-46%. All work: 1.97 /
  2.08 ms per search instead of 3.01 / 3.87. About 0.09-0.13 ms/tick saved at the morning's search rate (3-4% of a tick). 13,842 searches skipped, 0 left
  to the game, 169 self-checks passed. What is left is WG_RepairAtGantry looking for ammo (~0.95 / 1.47 s).
- Same runs: a 6,400-point Sabbat raid (Kindred Gehenna) came ~3 minutes in both times and killed 9-12 of ~20 colonists, so whole-session TPS
  (298 / 262) can't be compared. First 135 s, before the raid: 310 / 261 TPS against 232 / 183 on v1.0.51 (another colony state; per-frame cost
  outside ticks 7 ms against 12-16, perhaps wet ground and the camera below). Not credited to us.
- **The extra camera is Realistic Rain's** (RR_ReflectionCapture, texture "RealisticRain_Things"): puddle reflections. On while the ground is wet, the
  camera size is under 34 and both "puddles" and "reflections" are on; it already redraws only every 65 ms (160 ms when zoomed out past
  22), more often while the view moves. About 1.7 ms per frame averaged. The player can switch reflections off in that mod; nothing for us to build.
- 2026-12-22 13:10-13:29, normal play on v1.0.53 (raid, 19 minutes): no error starts in our code. 220 x "Exception drawing Corpse_Human..." (three corpses):
  Facial Animation Performance Patch (astryl) reads `InAggroMentalState` of a corpse whose pawn has no mind state. Not ours (ADR-0049).
- 2026-12-22 13:32-14:33, normal play on v1.0.54: no self-check trips, no error from our code. Errors seen, none ours: world pawn clean-up
  stopped twice at a pawn without needs (GainedOrLostDirectRelation; likely left by a Kindred death that failed half-way, not proven); one raid
  that failed to start (IncidentWorker_RaidEnemy, index out of range); a thing ("Asnacan") whose tick casts CE's BulletCE to Projectile.
- 2026-12-22, own audit: a failing bill's cost is not its recipe but the walk through every container (~3 ms each, bills.csv 09:15), repeated for
  every bill in the same tick until v1.0.55. BuildRoofs' 4.7 ms per search is 7,684 build-roof cells that are all roofed already (read from the save).
  `Harmony.GetPatchInfo` costs 27-41 us and ~24 KB per call with 4 patches (.NET 10): never per frame.
- 2026-12-22, **normal play and test days run different garbage collectors.** Started from Steam the game uses workstation GC (1 heap, 8 MB gen0
  budget); log line "GC: server False" in both of today's play sessions, and 17 collections in 292 frames (~10 s) in the 12:25 frame profile.
  RimWorld Loading Optimizer (GcLatency.PassOnServerGc, read) sets DOTNET_gcServer=1 and DOTNET_GCHeapCount for a game that *restarts itself*,
  which is what the test day does: 44 of 47 saved test logs say "server True" (8 heaps, 200 MB). This is the "source unknown" of 2 Dec, and
  HeapCount 8 means the PC has at least 16 logical processors. The three "server False" tests were started by hand; two have speed.csv rows (21 Dec
  09:07 and 15:04) and are the slowest of the twelve (121 and 114 TPS against 155-258). The first had a raid, the second is unexplained: a lead,
  not proof. Expected gain in normal play: a couple of percent (pauses of 3-14 ms measured on 2 and 7 Dec). `System.GC.Server` and
  `System.GC.HeapCount` in a runtimeconfig.json work on a standard .NET 10; not tried on the game's build.
- 2026-12-22, **time that isn't ticks:** 26-58% of each second in twelve test sessions (speed.csv), 25-30% in normal play (frame profile 12:25). The
  cost per frame stays ~10-13 ms from 17 to 29 FPS, so fewer frames give more ticks. Model: 15 FPS +15-20% TPS, 5 FPS +27-35%.
- 2026-12-22, **steady frame rate drops a picture almost twice a second by itself.** Waylith schedules each frame one interval after the last
  (EngineApplication.NextPresentTime) and reports that as deltaTime, so small overruns are invisible until a whole interval is used up; then the
  frame is at least one interval late and our controller cuts the budget by a quarter. A simulation of both gives 8 late frames per 5 s
  (measured 7-12). A controller that works from the measured busy time gave 0, for about 4% fewer TPS at 30 FPS.
- 2026-12-22, GenTicks.GetCameraUpdateRate: things in view get TickInterval every 1-5 ticks (by zoom), out of view or with the world map open every 15.
- 2026-12-22, **mod DLLs published as Debug builds run without the optimizer on 1.7.** .NET obeys a mark in the DLL (DebuggableAttribute, value 0x107) and
  compiles every method of that DLL unoptimized, for good: no second, faster version later. Read in the player's coreclr.dll: Module::AreJITOptimizationsDisabled
  tests bit 0x800 at Module+0xD8; no setting overrides it. 16 active mods have such a DLL, of the 69 whose DLLs were checked: Combat Extended, Project
  RimFactory, Vanilla Expanded Framework (MVCF.dll only), Vanilla Vehicles Expanded, its Tier 3, Facial Animation Performance Patch, Guild Faction, Breaking
  News, Deep And Deeper, Dynamic Effects Forge, Character Editor, OgreStack, SimpleBabyCarry, Better Growth Moments, RT Fuse, Dark Ages: Beasts and
  Monsters (EmergingAnimals.dll). The game and our DLL are optimized.
  Test on a standard .NET 10 with the real CombatExtended.dll, types already loaded, bit set in memory (no file changed), against the DLL as shipped:
  shield/smoke hit 110.8 -> 34.4 ns, distance to segment 20.5 -> 8.0, line crossing 18.7 -> 7.0, closest distance 28.6 -> 4.7, bullet height 9.3 -> 5.6,
  bullet position 15.0 -> 2.6, landing point 50.8 -> 24.6; bullet path cells 9.1 us, no gain; every result identical to the last digit. Three repeats
  gave the same picture (landing point 1.3-2.1x, path cells 2-6% slower). Small maths functions, so the best case. Guess for the game: about 5% of a quiet tick (RimFactory's and CE's own things took 0.37 of ~2.7 ms per tick on 16 Dec,
  game code they call included), a little more in fights. Not tried on the game's runtime.
- 2026-12-22, other switches in the runtime, read and not tried: `WaylithClr.SatoriGC` (another garbage collector; the runtime's own error text says it can't
  move objects that get extra fields, which Vanilla Expanded Framework's MVCF.dll asks for) and `WaylithClr.FieldInjectionAllowStackAlloc` (off: objects of
  game and mod classes never go on the stack; small gain at best). RimWorld's methods are inlined normally; only dynamic methods can't take them in.
- 2026-12-22 (afternoon), **what ticks:** 1,356 things tick per tick on the player's colony; 394 of them are corpses (0.034 ms/tick in all). Components whose tick method is empty: about 1% of a tick.
- 2026-12-22, colonists' `TickInterval`: 3.17 calls per tick for 18 colonists, ~150 us each with timers on (0.475 ms/tick). At the off-screen rate it would be 18/15 = 1.2 calls. Part of the work
  grows with the interval (needs fall by delta), part is paid per call: hence the estimate of 3-5% for ViewRate (ADR-0089).
- 2026-12-22, one frame of normal play (35.8 ms): ticks ~25, map updates ~4, then the engine's CaptureFrame 6.5: interface 3.1, extra cameras 1.7, map draw calls 1.6 (one item made per draw command, on the main
  thread). Interface ~3.0 by our timers: colonist bar 1.39 (with [LFS]'s portraits), command buttons 0.59, map labels 0.47, global controls 0.18, resources 0.12.
- 2026-12-22, frame pacing model (Tests/pacetest has the real code): 30 FPS by due time 240 TPS and 30.0 real FPS against 246 TPS and 28.2 FPS with the old controller; 20 FPS 277 TPS, 15 FPS 296, vanilla's 45 ms
  loop 288 TPS at 17 FPS; hands-off mode 360-377 against 225-244.
- 2026-12-22, **settings of the runtime** (read in the player's coreclr.dll/clrjit.dll, environment variables, values in hexadecimal): DOTNET_TC_CallCountThreshold (1E), TieredPGO, TieredPGO_InstrumentOnlyHotCode,
  JitGuardedDevirtualizationMaxTypeChecks, JitExtDefaultPolicyMaxIL/MaxBB, JitInlineBudget, ReadPGOData/WritePGOData/PGODataPath (a profile kept between sessions), GCLargePages, GCgen0size, SatoriGC, FieldInjectionAllowStackAlloc.
  Only a few can live in RimWorld.runtimeconfig.json (System.GC.*); the rest need Steam's launch options. RimWorld's own DLLs and all mods are compiled while the game runs; only .NET's core library comes compiled.
- 2026-12-22, patched methods on 1.7 keep their place: HarmonyMod.RuntimeIL gives the runtime a new body for the same method (WaylithClr.MethodBodyUpdater), no jump to a separate copy. Whether they still get the
  second, profile-guided version isn't known; EngineCheck's log lines will show it.
- 2026-12-22, **large memory pages, measured in a stand-in** (Roslyn compiling this mod in a loop on Linux, .NET 10, 6 runs each way in turns, 60% of the process on 2 MB pages): median 1,637 against 1,750 ms, best runs 1,424 against
  1,480: 4-6% less time, with 10-20% noise between runs, in a virtual machine where address look-ups cost more than on a real PC. Compiler settings in the same stand-in (12, two passes): nothing outside the noise except
  profile-guided optimization itself (without it up to a quarter slower in the first pass, no difference in the second).
- 2026-12-22, a thrown and caught error costs about 2.5 us on .NET 10 with a short call stack: it takes ten per tick to matter.
- mod_cost.csv is from 7 Dec (1000x1000 map, other mods): 80 s in 62,448 ticks = ~1.2 ms per tick after loading, timers' own cost included (1.1 billion calls). Never measured on the end-game colony.
- 2026-12-22, **our own steady frame rate cost ticks when the camera moved and in raids** (speed.csv, read again with the camera in mind: sections drawn per frame in profile_frame.csv show when it moved). Camera moving: ticks got half of
  their time (17 of 33 ms) and the main thread waited; TPS 250 against ~350 just before and after (12:56:55, 12:58:25). Over whole sessions of 22 Dec with full ticks it would have been +8% (12:36), +14% (12:48), +11% (14:58), +4% (15:10); 0% in the ones where
  nobody touched the camera. Raids: late pictures had cut the tick time to 5-14 ms, then the moving camera froze that value and halved it: exactly one tick per frame (22 Dec 12:40, TPS = FPS = 24-26 for 20 s; 15 Dec 19:17, TPS = FPS = 30.0 for 65 s with 4-5 ms
  ticks). Drawing really is slower in raids too (frames of 38-44 ms); map and interface code were 6-11 ms of that at 12:52. Whether the rest is drawing or waiting for the graphics card is what the new columns of speed.csv are for. Fixed in v1.0.56 (ADR-0088).
- 2026-12-22 14:58-15:20, test day on v1.0.54 (the player ran it before v1.0.55 was pulled; found by reading the folder): no self-check tripped; 20 colonists, 108 hostiles at the end of session 2.
- 2026-12-22, map components: 249 of them tick every tick on the end-game colony, 0.28 ms/tick together with the timers' own cost; 179 are Kindred's (0.12), Realistic Rain's puddles 0.028. In the raid 1.03 ms/tick. Kindred's author asks that AI isn't
  used on the mod: measured from outside only, its code not read for this.
- 2026-12-22, of the 71 DLLs of active mods at hand only RimWorld Loading Optimizer can load DLLs by itself (Assembly.Load), and it comes before us in the load order. RimWorld 1.7 loads all mod DLLs and their types first, then runs
  `ModLoadingHooks.AfterAssembliesLoaded` (Prepatcher-style free patches; none in this list), then creates the mod classes in load order.
- 2026-12-22 17:06-17:30, **test day on v1.0.57 (same colony copy as at 14:58 on v1.0.54).** No error or warning from our code, no self-check tripped. Session 1: 246 -> 283 TPS, the best of the day (others 201-258); time that goes to ticks 66 -> 78%, FPS 28.2 -> 29.3,
  pictures over 8 ms late 7.2 -> 1.7 per 5 s. Session 2: 230 -> 194, but not the same view: from 17:24 on the map was zoomed all the way out and at 17:22 about 200 pawns were in view; its first 100 s are equal (296 / 289). While the camera moves ticks now get 74-83% of
  the time (was 45-66%); one tick per frame in raids is gone (never under 2.8).
- 2026-12-22, **what makes raids and zoomed-out play slow is the main thread drawing.** It waits 0-0.2 ms per frame for the graphics card or render thread, also in raids. Zoomed all the way out: 6,700 draw calls, 14.5 ms per frame outside ticks: map 6.4 (things drawn fresh each frame 3.2, map
  mesh 1.6), interface 2.6, the engine's own part about 5.5 (0.7 us per draw call). 200 pawns in view: 19-23 ms. Of that, one patch of Kindred on pawn drawing takes 36 us per pawn drawn, 7.3 ms per frame (timed from outside only, its code not read).
- 2026-12-22, **optimizer switch in the game:** 53 of 286 DLLs marked, flags at 0xD8, "still compiled without the optimizer: none". Those mods' own components run 21-35% faster than on v1.0.54, other mods' 3-5% (drift between runs). Of a whole tick that is
  2-3%, less than the 5% I guessed and inside the noise between two runs. Patched methods do reach the profile-guided version (OptimizedTier1). 4 errors thrown and caught in 2 minutes; 3-4 memory stops of 70-90 ms in the first 2 minutes.
- 2026-12-22, ViewRate (ADR-0089) in the game: colonists' updates 4.0 -> 1.33 per tick, 1.5-2% of a tick (I had estimated 3-5%).
- 2026-12-22, **a quiet tick on the player's colony (~2.2 ms with timers), costs that never rest:** 78 CE turrets 0.209 ms (0.128 the idle decision), sleeping colonists 0.145 (6.8 of them, 21 us each, twice an idle one), wanderers 0.103 (7.6 x 14 us), a meditating one 67 us (PsychicSensitivity 22 us and
  GlobalLearningFactor 13 us worked out for every tick of it), all stats together 0.288 (332 calls), RimFactory drone stations 0.075 (each try makes a pawn, looks for work and destroys it: 6-8 ms), wildlife light ticks 0.08, wind loop 0.032 plus 0.29 ms per frame, ColonistsHaveBuilding 0.028,
  Realistic Rain's puddles 0.028, conditions of the whole world 0.022, our ice pass 0.018. Four of these (turrets, wind, building question, ice) are fixed in v1.0.58 (ADR-0091): an estimated 8% together.
- 2026-12-22, command buttons: 1.8-2.5 ms per frame with one colonist selected, 9.6-13.6 ms and 2 MB of throwaway objects per frame with many (17:21:29-41).
- 2026-12-22, a failing repair bill still costs 2.7-3.1 ms per try (v1.0.55 only made the second and later ones of a tick cheap). Exosuit's WG_RepairAtGantry: 3.2 s per 10 min, its search for ammo while a damaged frame waits. Dubs Bad Hygiene's LoadWashing (2.4 s per 10 min) is its
  search for dirty clothes, not the pattern of ADR-0083: closed.
- 2026-12-22, **the built mod runs outside the game on the real DLLs** (game, engine, Combat Extended; .NET 10): Tests/starttest applies all 66 patch groups with the Maximum speed preset and 1,059 timers and fails on any warning; Tests/patchtest runs single hooks on the game's own code. Needs the
  game folder's Brutal.*, Microsoft.Extensions.*, Waylith.* DLLs and three fakes: the clock, Event.type and SetFloat. Defs, maps and pawns are bare objects without constructor.
- 2026-12-22, sorting the engine's draw list: 0.31 ms at 6,700 draw calls and 0.04 at 1,100 outside the game, and I wrote it isn't worth a patch. **Wrong:** in the game sorting and copying take 2.7 ms at 13,500 calls and 4.0 at 18,900 (test day of v1.0.58). Skipped since v1.0.59.
- 2026-12-22 18:43-19:05, **test day on v1.0.58** (two 10-minute sessions). No error or warning from our code, no self-check tripped, all 66 patches and all timers in. Quiet play, the same game ticks 8,000-20,000 of session 1: v1.0.54 332 TPS, v1.0.57 370, **v1.0.58 392 (+6%; I had estimated 8)**; 2.39 / 2.24 / 2.10 ms per tick;
  session 2 333 / 276 / 362. Per tick: CE turrets 0.211 -> 0.111 ms (their decision 0.132 -> 0.033), wind 0.032 -> 0.002, building question 0.027 -> 0.002, ice pass 0.018 -> 0.005. Whole sessions (229 and 212 TPS) can't be compared: the map was zoomed out much further than ever (181 map sections in view instead of 84).
- 2026-12-22, command buttons with `gizmoRefreshMs` 200: one selected 1.8-1.9 -> 0.8-0.9 ms per frame, many selected 9.6-13.6 -> 4.4-4.8 (one window 11.2). What is left is drawing them.
- 2026-12-22, frame rate steps (ADR-0092) work: 25 and 20 FPS zoomed out, back to 30, no hopping. Ticks get 63% of the time at 18 ms of drawing (about 45% at fixed 30 FPS), 44-45% at 27 ms.
- 2026-12-22, **zoomed all the way out over the old battlefield, 27 ms per frame aren't ticks:** the engine 14.6 (map 12.1: draw calls sorted and copied 4.0, see-through order 1.1, items 6.9; interface 2.5), the game's map update 12.4 (things drawn fresh 7.8, of which 474 human corpses 3.9; map mesh 3.2 for ~180 sections of ~40-60 layers). Ticks cost 3.1 ms there
  instead of 2.15 (**not because of the zoom, see 2026-12-23**: the zoom itself is ~0.25). Normal view: 6.5 ms (things 2.0, map mesh 0.3, engine's map part 1.1 at 1,055 calls, interface 2.5).
- 2026-12-22, **corpses lose the game's small zoomed-out picture over a session**, in steps at the same game ticks in both sessions (58-64,500: +3,000 draw calls; 79-82,000: +2,000; 92-95,000: +2,400): 4.7 -> 8.4 us per corpse, 13,300 -> 18,900 calls. In the end all ~475 are drawn in ~24 pieces. Checked against two saves and rejected or not proven: dried out, rot stage,
  time of death, time since hauled, swimming mod, mechanite swarm. Cause unknown; v1.0.59 doesn't need it (ADR-0094).
- 2026-12-22, quiet tick: colonists 0.80 ms, job choice 0.246, mood 0.113, sleeping colonists 19 us each (the bed check 6.6): asking it every 15 ticks would give ~1.6% on average.
- 2026-12-22, **how the engine draws a frame (Waylith):** ticks -> Map.MapUpdate -> FrameRenderer.CaptureFrame on the main thread (planet, map, extra cameras, effects, interface with the game's OnGUI) -> render thread. MapRenderFeature.CaptureFrame: sort and copy the calls (MeshDrawSubmission.CaptureSnapshot), rank see-through heights (TransparentDepthOrder), a FinalDrawItem of ~850 bytes
  per call (DrawItemFactory.TryMake), then MeshDrawFrame with `Draws` (back to a pool after the frame) and `PersistentDraws` (stay; never used by the game). The render thread merges both by `SortKey` (see-through, queue, height rank, then shader or place in the frame).
- Engine facts kept drawing relies on: every mesh upload makes new `GpuMeshBuffer`s (comparing `mesh.GpuResource.IndexBuffer` after the uploads tells whether an item is still good); setting a mesh's box changes nothing on the card but can change its sort height; one MaterialBinding per material and keyword set is refreshed in place by the frame's first call with it, so its queue and
  `PipelineSortId` must be compared too; an item remembers its pipeline per renderer (extra cameras need copies); `MeshDrawSubmission.BeginCapture` can't be nested; `Camera.Render` copies the frame's calls so far (`CopyPendingCommands`); the game's own pawn pictures use cameras with an empty mask.
- 2026-12-22, a synchronous wait worth knowing: drawing one of the game's small pawn pictures (CameraTextureBaker.RecordAndSubmit) waits for the graphics card every time.
- 2026-12-22, kept drawing outside the game on the engine's real classes (182 map sections, 475 corpses in 24 pieces, 1,500 other calls = 18,600): 19-22 ms per frame -> 3.1-3.4, no garbage; the walk 0.55, the list 1.1, the 1,500 fresh calls and the rest 1.3.
- 2026-12-22, **my mistake:** while looking for what touches corpses I searched the DLLs of all active mods for names of game methods, Kindred's among them. Its author allows no AI use of any kind, and our rule is to only time it from outside. Nothing found in it was used; leave its folder out of every search.
- 2026-12-23, **what makes ticks dearer on the test day's second evening** (both sessions, same game ticks compared): from ~hour 21 of day 2 a tick costs 3.0-3.5 ms instead of 2.0-2.5, zoomed in or out. RimFactory drones out working (17-31 of them, 11 us each per tick: 0.2-0.35 ms), a small
  fight (colonists +0.2-0.4, CE turrets +0.1), 440-670 pieces of black smoke (0.06 with CE's tracker). Zooming all the way out costs ~0.25 ms per tick by itself: every part gets 10-30% slower (the drawing in between empties the processor's caches), wild animals get full updates.
- 2026-12-23, **the colonist bar of [LFS] UI Rethemed - Colonist Portrait costs 1.08-1.38 ms per frame** in all seven test sessions since 21 Dec: half of the game's own interface (2.4-2.6), 3.5-4% of all time at 30 FPS. ADR-0075 was decided on 0.217, which was per tick. Portrait boxes 45-53 us each,
  0.2-0.38 ms per frame of it portraits drawn anew (one per frame and three, our limit of one per 2 s and pawn).
- 2026-12-23, interface: 3.2 of the 7.3 ms of a normal frame (the game's OnGUI 2.2, the engine around it ~1.0). Read the engine's side (ImGuiHost, ImGuiGuiBackend, TextLayout, ImGuiDrawSnapshot): nothing wasteful like the draw call sorting; letter widths are cached, the layout is cheap, the copy at the end ~0.05 ms.
- 2026-12-23, **people in view:** RenderPawnAt 33-52 us per pawn and frame, 118-129 us in the fights of 15 and 16 Dec (90 pawns, 11 ms per frame). The crowd of 22 Dec 17:22 (185-245 pawns): 10-12.5 ms of 20-24 per frame outside ticks, about half of it one patch of Kindred. Normal view (11-19 pawns): 0.6-0.9 ms
  plus 0.4-0.5 for PreDrawVisibleThings.
- 2026-12-23, **work searches:** 0.16-0.18 ms per tick in the test days, ~9 ms for an idle colonist's full search. Of the 40 dearest kinds of work 24 and 29 found nothing in the whole session and took 60% and 74% of the time. If three colonists in a row finding nothing stood for all for 600 ticks: 54-59% of the
  search time saved (counted from work_givers.csv), 0.09-0.11 ms per tick.
- 2026-12-23, **the world outside the map: 0.23-0.26 ms per tick, 10% of a quiet tick:** WorldPawnsTick 0.096 (six pawns awake, 323 asleep, and a walk over 567 dead ones that only looks for an error), FactionTick 0.046 (79 factions, each looks up its goodwill to count one timer), WorldObjectsHolderTick 0.047 (256 places,
  174 settlements; none had goods or a map), ideologies 0.016 (52, our skip already in), Breaking News' mechanite swarm 0.024.
- 2026-12-23, checked and fine: the engine's and game's DLLs all have the optimizer on (only ISharpZipLib is a Debug build), mods aren't loaded into an unloadable context, ProfilerBlock and Profiler.BeginSample are empty. Realistic Rain's puddles (0.028 ms per tick) are a 3.4 ms pass over the map every 120 ticks while the
  ground is wet: real work.
- 2026-12-23, **a program can record itself with .NET's own sampling profiler** (tried on .NET 10 on Linux: 40 lines, no start options; connect to the process' own diagnostics pipe, start Microsoft-DotNETCore-SampleProfiler, write the stream to a file; 11% slower while it runs; read here with TraceEvent, names and shares come out).
  The player's coreclr.dll has the profiler and the pipe, the game ships System.IO.Pipes.dll. Not tried in the game. It stops threads at safe points, so shares of single methods can be off by a third.
- 2026-12-23, what the 22 Dec sessions still said (read for v1.0.60): kinds of work **turned down before the search** took 4.3 and 5.6 s of the 21-22.5 s of work searches per session, 2.4 and 3.5 of it Exosuit's WG_RepairAtGantry (1.8-2.2 ms each); the drug-to-pocket question 113 us, 0.019 ms per tick, always no;
  RimFactory's drone stations 13-30 ms per try without work (three stations, 0.09 ms per tick).
- 2026-12-23, **[LFS] Colonist Portrait's bar:** `ColonistBar.ColonistBarOnGUI` 600 us per call, 598 of it that mod's own prefix (`BarDrawer.OnGUI`), which then lets the game's bar code run. Drawing a bar into a texture instead (our way until v1.0.59) makes the main thread wait for the graphics card at each redraw and pales half-transparent parts.
- 2026-12-23, **a skipping prefix is visible to others:** Harmony hands later postfixes `__runOriginal` = false. A mod that draws something "only when the bar ran" would blink next to a bar that is skipped in most pictures. Where we skip a drawing method now and then, the check goes into the method (a transpiler at its top), then everybody else's hooks see a normal run.
- 2026-12-23, **what drawing a pawn must not be asked less often for:** things that move by a time step per drawing. In the game only `PawnRenderUtility.CalculateCarriedDrawPos` (a pushed thing, the nociosphere; fixed step per call); in the active mods Isekai's auras (`Time.deltaTime`), which get the time of the frames left out (ADR-0099).
- 2026-12-23, **my mistake, again Kindred:** Tests/flagtest (v1.0.56/57) loaded every mod DLL at hand, his too, in my test runs on 22 and 23 Dec, and one search on 23 Dec would have walked through his folder (it was stopped before it ran). Nothing of it was looked at. The test leaves his folder out now; other tests name the DLLs they load.
- 2026-12-23, **where .NET's cleaning threads run** (.NET 10.0.16, 2 processors; the review measured the same with 4): server collector with a heap count: thread N may only run on logical processor N; with `System.GC.NoAffinitize` (runtimeconfig) or `DOTNET_GCNoAffinitize=1` on any. Without a heap count one thread per processor.
  On the player's PC (8 cores, 16 logical) his 8 threads were on 4 cores. **His cleanups in the first 120 s of play, for comparison with v1.0.61's third line:** 3 in 270 ms, 4 in 288, 3 in 263, 3 in 275 (v1.0.57-58), 5 in 584 (v1.0.59): 70-117 ms each, 0.2-0.5% of the time.
- 2026-12-23, **counting changes:** a memory that is good "until something changes" must count a change after it happened (or before and after). Counted only before, a question asked in between keeps the old answer under the new number, and nothing corrects it. Seen in HeldPawnsCache on the game's own getter; three more hooks of that kind in ColonyFast.
- 2026-12-23, **a memory that something wipes all the time looks fine:** no error, no trip, only no gain. Project RimFactory (`Building_DroneStation`) sets `playerSettings.AreaRestrictionInPawnCurrentMap` of every drone on the map again every 60 ticks and of each new one when it spawns, also of the ones it makes only to look for work.
  Our hook on that setter (WorkSkip, RefuelWake) took each for an order of the player. In the 18 test sessions of 21 and 22 Dec, with 2-37 drones out, 91-100% of all looks at seven hauling kinds that never found anything went through. Before hooking an event: who fires it by itself, does the value really change, and whose is it (ADR-0100).
- 2026-12-23, **RimFactory's drone** (`PRFDrone`): `fleshType` Mechanoid and `intelligence` ToolUser, so `IsColonyMech` is true and `IsColonist` false (its own patch makes it a colonist only while a mined rock drops its yield). It looks for work with the game's `JobGiver_Work`, emergencies first, and after every job.
- 2026-12-23, **kinds of work turned down before the search** (work_givers.csv, 22 Dec, `msChecksSaidNo`): about 30 kinds say no in 0.2-5 us (the game's counts of a list, or something about the colonist), 19-29% of all refusals and 0.17-0.28% of their time, about 1 us per job search; the others take 18-2,000 us. The cheapest kind that is really searched takes 37 us.
- 2026-12-23, **clicks and the shared memory** (Tests/worktest): looks saved with a click every 6000/3000/1600/800/400/200 ticks: 54/53/52/49/45/34%, without any 55%.
- 2026-12-23, **who is in view when zoomed all the way out:** about 6 living pawns in 78 windows of 22 Dec, 0.39 ms per frame before v1.0.60. The crowd of 17:22 (244 pawns, 51 us each) was at a normal zoom.
- 2026-12-23, **v1.0.61 on the player's PC** (Player.log, 11:21-12:51, Maximum speed; three gravship landings on new maps, two pocket maps, raids): all 67 patches, no error of ours, nothing switched itself off, "Unchanged map pieces stay with the engine" on for 68 kinds of layer; 5 cleanups in the first 120 s stopped the game for 627 ms (third line of the memory button not active yet, he pressed it at 11:23; it is in the file).
  The player: "everything looks the same as before, I can't even tell the difference but the game runs at peaks of 500 tps and 400 average" (on the readout, at top speed). That settles how v1.0.58 to v1.0.60 look: people, colonist bar, kept map pieces and corpses, plants, command buttons, over 12 game days with nights, rain, raids and a gravship trip.
- 2026-12-23, **v1.0.62 on the player's PC** (Player.log, 14:05-14:25, 17 minutes, Maximum speed, one map, no raid): all 67 patches, no error or warning with our code in it, nothing switched itself off. The player: "yeah it runs at almost 600 TPS now". From the save: 522 TPS over 27 s, 662 over 7 s of it, 2.7 game days in all.
  The memory button's third line was active for the first time (NoAffinitize=True): 4 cleanups in the first 120 s, 516 ms, so 129 ms each, against 125 on v1.0.61 (5 in 627 ms). No shorter there.
  Three pieces of his gravship's roof fell at 14:09: he was enlarging it (49 to 82 hull pieces), and a roof falls when the old wall under it goes. Nothing of ours touches roofs, supports or their search.
- 2026-12-23, **how fast normal play runs can be read from the saves** (`Tools/playspeed.py`): the game keeps its last messages in every save, each with the real time, the frame and the tick. Same colony, fastest stretches: 21 Dec (v1.0.43 or v1.0.44) 278 TPS over 32 s and 262 over 74 s; 22 Dec 13:32 (v1.0.54) 287 over 12 s and 223 over 132 s;
  **23 Dec (v1.0.61) 505 over 13 s, 481 over 19 s, 458 over 38 s, 431 over 71 s**, all at 27-30 FPS. The fastest tenth of all ticks: at least 250, 223 and 389 TPS. Not a controlled comparison: other things going on in the colony, other speeds chosen, and the game's own frame profiler showed ~377 for ten seconds on 22 Dec at 12:25 (v1.0.52). But the player's 400 and 500 fit.
  Slower speeds included: 151-228 ticks per second of running time (ticks between two of our 10-minute autosaves); with pauses 140.
- 2026-12-23, the same from a log: Isekai's "Quest spawned at tick N" has the clock and the tick in one line, and its level-ups write a log line and a letter in the same tick: 28,293 ticks in 58.5 s, 484 TPS, at 11:44. (In a save a letter's text stands after its tick. Paired with the next tick it first gave me 524 and 573.)
- 2026-12-23, **what the speed readout on the screen costs:** it times every `Thing.DoTick`, 950 per tick in quiet play and up to 1,630: 27-36 ns each on the game's own method with the real Harmony (outside the game), so 0.03-0.06 ms per tick, 1-2% (the tooltip says so since v1.0.63; before: 2-5%). The player always has it on, and the "Low TPS" timers of the test day switch it on too.
- 2026-12-23, **waits in frames:** anything promised in seconds must be counted in real time. The frame rate falls exactly when drawing is heavy, and hands-off mode draws 5 pictures a second.
- 2026-12-23, **one kind of work can make work for another** (audit of v1.0.62, ADR-0101). The game's order inside Construction: finish frames 80, bring to frames 70, bring to blueprints 60, and under Hauling once more 10 and 9. With v1.0.62 a builder remembered "nothing to finish" while he brought the material. `worktest` plays it with the game's own work search and v1.0.62's own DLL,
  60 runs each, ticks from placing to finished (in the middle, at most): a wall 1,022, 2,072 without the memory, 1,922, 3,249 with it (Balanced and Maximum); three materials 1,592, 2,615 and 1,748, 4,462 (Maximum); 24 walls 15,327, 16,791 and 16,210, 17,373. With v1.0.63 the same tick as without the memory, every time.
  Of the 153 kinds of the game and its expansions no other pair is that strong. The events: `EnrouteManager.ReleaseFor` (every time material goes into something that waits for it) and `Blueprint.TryReplaceWithSolidThing`; no active mod calls them by itself.
- 2026-12-23, **mechanoids refuel:** nothing in the definitions of Refuel and RearmTurrets forbids it (`canBeDoneByMechs` is on by default), and RimFactory's drones are mechanoids with hauling. A station with a range gives its drones an allowed area, and the game's fuel search leaves out what lies outside the searcher's area.
- 2026-12-23, **an interface click acts after the frame's ticks:** input is there from the start of the frame, windows and buttons handle it in OnGUI, after `TickManagerUpdate`. What a click changes can be picked up before the next frame's first tick, without a hook on every setting.
- 2026-12-23, **traps in our own tests:** the game's list of frames changes when a frame appears (not when material goes in); a test without that showed three times the delay instead of twice. And a stand-in for a small getter must be there before anything that asks for it is compiled: .NET copies the getter into its caller, and the stand-in is never called.
- 2026-12-23, **kinds of work fed straight from one of the game's lists** (checked by reflection over all kinds in his work_givers.csv): of 90 kinds seen on his colony 21. 12-16% of all search time in the afternoon sessions of 22 Dec, 10-13% in vain. By far the dearest: `DubsBadHygiene.WorkGiver_WashingLoad` (LoadWashing), 0.4 ms per look, 8-10% of all search time: for every washing machine it walks the whole map
  for clothes taken off a corpse. Then unloading it (1.5-2%), Deep and Deeper's "go down if there is work underground" (two kinds, 2.5-3%), entities for holding platforms (0.8%). Counting only the game's own kinds gives 0.8-1.0%; that was the wrong number told to the player first.
- 2026-12-23, **the longer work memory on top of the sharing** (ADR-0102, a copy of `worktest` with eight such kinds): looked at in 10.6% of all searches without it, 10.1% with it (20 colonists); 65 and 46% with 5. Rare work waited 529 ticks at most without it, 829 with it.
- 2026-12-23, **v1.0.63 on the player's PC** (Player.log, 15:44-15:45, 75 seconds on his colony, Maximum speed): all 67 patches in 1.03 s, no error or warning with our code in it, nothing switched itself off. The player: "yup, the builder fix works, just tested it".
