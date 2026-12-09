# Overlaps between our own features (hand-reviewed)

`spec/patchmap.md` (generated) lists every hooked method. This file explains each place where **two or more of our
own features** hook the same method or closely linked code, and why that's safe. Add an entry whenever
gen_patchmap.py shows a new ⚠, or when a new feature works on the same data as an existing one even through a
different method. Reviewed 2026-12-08 (v0.84.1).

## Same method, several features
| Method | Features | Why it's safe / what to watch |
|---|---|---|
| `GenClosest.ClosestThing_Global` | StarvingFoodScan (prefix, food lists only, may replace the search), FuelSearchFast (prefix, Priority.Last, wraps the check only when the list is the current fuel search's own whole-map list), GatherProbe (hitch catcher: times small lists' checks), PawnProfiler (timer) | Disjoint lists: the food search's list is the map's food sources, the fuel search's is ThingsMatching(fuel filter's request) recorded by FuelSearchFast's ClosestThingReachable prefix (reference-equal). A fuel search never runs inside the food search's check or the reverse. Each wrapper only adds rejections the game's own check makes; FuelSearchFast checks `__runOriginal`. |
| `ListerThings.Add`, `Thing.TryAbsorbStack` | BillWake (postfix), RefuelWake (postfix), ColonyFast (postfix, TryAbsorbStack) | All postfixes only read the thing and wake their own sleepers (bills / refuelable buildings); each returns at once when nothing sleeps. No shared state. |
| `ForbidUtility.SetForbidden`, `Zone.AddCell`, `Zone.RemoveCell`, `Area.set_Item` | WorkSkip (postfix, forget work memory), RefuelWake (postfix, wake buildings; Area_Allowed only) | Both only forget/wake; waking more often only costs a search. |
| `Selector.Select` | HerdLod (postfix), RefuelWake (postfix, a selected sleeping building wakes) | Independent; RefuelWake returns at once when nothing sleeps. |
| `RefuelWorkGiverUtility.CanRefuel` / `FindBestFuel` and the fuel search's `ClosestThingReachable` / `ClosestThing_Global` | RefuelWake (trim: skip a sleeping building's check; postfix notes an empty fuel search), FuelSearchFast (exact: fuel kind first inside the search) | RefuelWake decides whether the search runs at all; FuelSearchFast makes a search that runs cheaper. An empty result is the same either way (FuelSearchFast is exact), so RefuelWake puts the same buildings to sleep. |
| `ReservationManager` checks (IsReserved, TryGetReserver, FirstRespectedReserver, IsReservedAndRespected, ReservedBy, OnlyReservationsForJobDef, ReserversOf, CanReserve, CanReserveStack) | ReservationIndex (prefix, skips the original with the fast answer) | v0.94.3: per method, stands aside while another mod has a prefix or transpiler there (a prefix may redirect `ref __instance` to another map's manager, which a skip would overrule; Vehicle Map Framework bug report). Re-checked every 10 s. |
| `GameConditionManager.DoSteadyEffects` | GroundFast (prefix, skip when no condition has a per-cell effect), MapTrims (prefix, runs the call k times for coarser ground weather and skips the outer one), RateLog (postfix, counts) | Both prefixes check `__runOriginal`; skipping all k repeats is right when no condition acts. Rewrites.Conditions makes GroundFast stand aside if another mod transpiles it. RateLog counts only calls that ran (v0.36.2). |
| `SteadyEnvironmentEffects.TryDoDeteriorate` | GroundFast (prefix, skip never-deteriorating things), MapTrims (prefix, scaled deterioration) | Same pattern as above; things that can't deteriorate get rate 0 either way. |
| `WildPlantSpawner.CheckSpawnWildPlantAt` | PlantBfs (prefix, region-walk replay), WorldTrims (prefix, plant density / thinning), RateLog (postfix) | WorldTrims may skip a spawn; PlantBfs only speeds up the checks; both check `__runOriginal`. |
| `ThingOverlays.ThingOverlaysOnGUI` | CameraFeatures (prefix, hides labels when zoomed out; only hooked while on), OverlayFast (prefix, near-view replacement) | CameraFeatures runs first (Priority.First) and returns false when hiding; OverlayFast respects `__runOriginal`. Rewrites.Overlays covers other mods' transpilers. |
| `DynamicDrawManager.DrawDynamicThings` | NearThings (prefix, short list of things near the view), CameraFeatures (pawn markers; only while on) | NearThings ignores hooks whose owner starts with `gabri.bigmappathing`; markers draw on top and don't change the list. |
| `Thing.set_Position` | ColonyFast (prefix, region-move skip), NearThings (postfix, bucket update) | Independent. The region-move skip stands aside with Combat Extended (CE transpiles this setter). |
| `Thing.TryAbsorbStack` | ColonyFast (postfix, cell change tracking for beauty/storage caches), BillWake (postfix, wake bills when a usable stack grows) | Independent postfixes. |
| `DesignationManager.AddDesignation` | WorkSkip (postfix, clear work-search memory), HerdLod (postfix, wake herd followers) | Independent postfixes. |
| `Map.MapUpdate` | MapTrims (postfix, plant sway once per frame), PawnPrewarm (postfix, graphics warm-up) | Independent. |
| `TickManager.TickManagerUpdate` | FrameCap (transpiler + postfix, steady frame rate), SpeedTrims (postfix, top speeds), Hitches (prefix, profiler) | Designed together (v0.11 top speeds, v0.23 hitch catcher, v0.50 steady frame rate, v0.51 smooth camera). FrameCap's transpiler replaces the 45 ms frame limit and warns if it finds it 0 or 2+ times. |
| `Game.FinalizeInit` | BigMapPathingMod.GameReady_Postfix (installs on-demand profilers: cost per mod, work givers, bills, storyteller), GcTuner.FinalizeInit_Postfix (v0.86 experiment: full cleanup after loading) | Independent postfixes. The cleanup is queued with ExecuteWhenFinished, so it runs after both, at the end of loading. |
| `Pawn.Tick` | WildlifeLod prefix only, which also serves HerdLod followers and (v0.84) idle prisoners | One prefix, one decision per pawn: herd follower first, then wild animal, far hostile, idle prisoner. Profiler roots on Pawn.Tick run after it (priority 1000). |

## Linked code through different methods
| Area | Features | Note |
|---|---|---|
| Fire start | SmallFast fire-start skip (`TryStartFireIn`), MapTrims `FireChance_Postfix` (`ChanceToStartFireIn`, scales chance > 0 for coarser ground weather) | At a burning cell the chance is 0, and 0 stays 0 after scaling, so the skip stays exact. The self-check calls ChanceToStartFireIn, which runs MapTrims' postfix: harmless. |
| Turret searches | TurretIdle (vanilla + CE `TryFindNewTarget`), CE Performance Patch (scan cooldown, target hold, idle interval) | Both can throttle CE turrets while CEPP is installed; the effects stack (more delay, no wrong targets). Decide when CEPP is removed (ADR-0014). |
| Quest pick | QuestPickFast (prefix at Priority.First-1), StorytellerProfiler (timer at Priority.First) | The timer must start before our pick; keep that order. |
| CE ammo projectile | CeFast, CE Performance Patch (AmmoCache) | CeFast stands aside while CEPP patches the same getter. |
| Bill searches | BillFastFail, BillScan (storage first, list search), BillWake, BillPrecheck, BillProfiler | Designed as one system (v0.55-v0.79). Lesson ADR-0016: check cached on/off decisions every call. |
| Work searches | WorkSkip (memory), LazyScan (empty all-things scans), fastWorkScans transpiler, WorkGiverProfiler | Memory skips whole givers; LazyScan only short-circuits empty scans: compatible. |
| Pawn light ticks | WildlifeLod, HerdLod, WanderJump, Adaptive, deep wildlife (WorldTrims postfixes on the `Pawn.UpdateRateTicks` / `Thing.MaxTickIntervalRate` getters) | Light ticks skip parts of Tick; deep wildlife slows TickInterval rates. Herd followers are off the tick list entirely. Note ADR-0015: postfixes on tiny getters can be bypassed if the JIT inlines them; the deep wildlife counters show whether it takes effect. |
| Map drawing | DrawFast (near-view sections, changed-section check), SectionSpread (redraw spreading), NearThings, CameraFeatures | SectionSpread hooks Section.TryUpdate only while on; DrawFast's self-check covers skipped sections. |
| GC | GcTuner restart option, GcTuner config button | Both act on the garbage collector's young-generation size by different routes; restart option wins when both are set (env var at process start). |
| Code we repeat instead of calling (v0.94.4) | StarvingFoodScan nearest-first (repeats ClosestThing_Global's distance order), PlantBfs (repeats RegionTraverser's walk), WanderJump (skips StartPath) vs other mods' changes there | A mod changing the repeated code would be skipped silently. Rewrites.NearestList / RegionWalk / StartPath (any other mod's prefix or transpiler there, including on the compiler-made local functions) make each stand aside. Found with True Levels and As Above So Below II. |
| Stand-aside checks and load order (v0.94.4) | Rewrites, StarvingFoodScan, FuelSearchFast, ReqApparelFast, PawnListReuse, ConnectivityFast, SmallFast, GroundFast, QuestPickFast | Their checks run when loading finishes, before mods that patch from [StaticConstructorOnStartup] classes; LateChecks runs them again at the first Game.FinalizeInit. They only ever turn speed-ups off. ReservationIndex re-checks every 10 s; FastGas, NearThings and DrawFast check at first use. |

## Before adding a feature
1. `python3 Tools/gen_patchmap.py` and search spec/patchmap.md for the methods you plan to hook *and* the methods
   they call or that feed the same data.
2. If something of ours is there, read it and add a row here explaining the combination (or don't build it).
3. Check spec/features.md "Rejected" and the ADRs.
