# Feature catalogue

Every speed-up, trim and tool, by area. **Type:** E = exact (same results), E~ = exact odds / equally valid choice
made differently, T = trim (timing or detail changes), X = experimental, U = interface option, P = profiler/log.
**Default** = fresh install (Vanilla-safe). Setting keys: `spec/settings.md`. History: CHANGELOG.md. Measurements:
`spec/findings.md` and the project docs.

## Pathfinding (Speed tab)
Code: FastSearch, PathBuffers, NearCellFast, ConnectivityFast, StarvingFoodScan + NearestOrder, FuelSearchFast, SlowPathLog, PathHeatmap.
| Feature | Key | Type | Default | Since | Notes |
|---|---|---|---|---|---|
| Fast path search reset (lazy reset instead of full-map wipe) | fastReset | E | on | v0.1 | 83 → 116 TPS. FastSearch is a line-for-line copy of PathFinderJob.Execute (1.7.5021); stands aside if transpiled. v1.0.23: falls back to the game search for the session if it throws (A4); v1.0.24: checked equal to 1.7.5041, inner loop tightened (B3), sampled self-check against a reverse patch of the game's Execute (~1/4096 searches, B2) |
| Path search buffers sized to the path, not the map; spare pooled buffers beyond 64 freed (ADR-0043) | smallPathBuffers | E | on | v0.99.11 | Dec 10 09:22: ~600 searches after loading made 12 MB + 3 MB buffers each (~9 GB native, kept), PC out of commit. v1.0.24: frees only spares unused for the whole 250-tick window (B4) |
| Path-cost upkeep: connectivity without a table wipe per changed cell | fastConnectivity | E | on | v0.88 | ConnectivitySource.UpdateIncrementally emptied a 160k set per changed cell (~20 us); offline test 0 mismatches, ~80x faster; self-checks; stands aside if patched |
| Starving wild animals: edible-now check first in their whole-map food search | fastStarvingScan | E | on | v0.89 | vanilla LeaveIfStarving forceScanWholeMap; offline test 0 differences; self-checks; aside if IngestibleNow patched; v0.93.2: non-tree plants' growth/leafless/snow-sand tests before IsBurning |
| Starving wild animals: nearest food first in their whole-map food search | fastStarvingNearest | E | on | v0.91 | NearestOrder.First (bucketed counting sort + per-bucket sort by (d2, list index)); offline test 0 differences; self-checks; v0.94.4: stands aside (with the herd-mates' found-spot trim) when another mod patches ClosestThing_Global's body or its local Process step (True Levels: distance across levels) |
| Starving wild animals: diet check (does this species eat this kind of food?) before the walk check | fastStarvingDiet | E | on | v0.92 | game's own WillEat(ThingDef) + preferability range + IsNutritionGivingIngestible, cached per def per search; v0.92.1: per-thing WillEat(Thing) when other mods patch it; self-check |
| Refuel: fuel kind checked first in FindBestFuel's search (nearby + whole map) | fastFuelSearch | E | on | v0.92.1 | game's fuel check recognised by method; ThingFilter.Allows(def of inner) before forbidden/CanReserve/CanReach; same visit order; stands aside if Allows(Thing) or the check is patched; self-check |
| Starving wild animals: no repeat of an empty whole-map food search | starvingScanMemo, starvingScanMemoTicks | T | off (Balanced/Max on, 2500) | v0.89 | nearby 30-region search still runs |
| Starving wild animals: herd-mates share an empty whole-map food search | starvingScanShareHerd | T | off (Balanced/Max on) | v0.90 | needs herdLod; mates = same species in the same herd within 1 day, reachability-checked; HerdLod.MatesOf |
| Starving wild animals: herd-mates look near a mate's food find first | starvingScanShareFind | T | off (Balanced/Max on) | v0.91 | 30-cell radius around the found food; full search if nothing there |
| Speed-aware path estimate | speedAwareHeuristic | T | on (in every preset) | v0.10 | slow animals crossing the map: 200+ ms → ~100x faster; paths may differ. v1.0.24: strength-1 searches (colonists) use min(C, D/1.41421), a true lower bound (B6) |
| Terrain-aware estimate (snow, mud) | terrainAwareHeuristic | T | on (every preset) | v0.10+ | |
| Faster long colonist trips | longTripColonist | T | off (Balanced+) | | paths ~2-4% longer |
| Fast nearby-cell search | fastNearCellSearch | E~ | on | v0.18 | Rand state pushed/popped in its self-check (v0.80). v1.0.24 relabelled E~ (ADR-0063, audit B7): candidate regions in radial order, not the game's region walk order, and fewer failed tries, so the pick and later random draws differ (same odds); only uncapped searches (maxRegions 999999, the game's one caller) take the fast path |
| Slow path log / heat maps | slowPathMs, pathHeatmaps | P | off | v0.9, v0.23 | heat maps suggested for removal (second review) |

## Map and world bookkeeping (Speed tab, exact)
Code: FastListRemove, FastSpawnedRemove, FastGas + GasScan, FastIce, FastMembership, GroundFast, ReservationIndex, ColonyFast (region moves).
| Feature | Key | Type | Default | Since | Notes |
|---|---|---|---|---|---|
| Fast thing-list removal (position index) | fastListRemove | E | on | v0.3 | |
| Fast spawned-things search | fastSpawnedSearch / fastSpawnedRemove | E | on | v0.4 | plant death 19 ms → 0.25 ms |
| Instant spawned-things removal (swap, unordered) | spawnedUnordered | E~ | on | v0.9 | internal list order differs → ties may pick another thing |
| Fast gas grid | fastGas | E | on | v0.10 | ~1 ms/tick saved whenever gas exists; offline test 0 mismatches |
| Freezing: only water and cells near ice | freezeWaterOnly | E~ | on | v0.11 | without Odyssey: just advances the cycle (v0.82). v1.0.23 (audit B1, B15): new ice/water join the candidate set at once (terrain-change postfix), one start-up pass instead of two; relabelled E~ (ADR-0063): 1.7 FreezeManager.DoIceMelting rolls Rand.Chance on every visited cell at 2 °C or warmer, so skipping cells changes later draws (same odds). Gas/ice whole-map checks now trip a Guard (A8). v1.0.58 (ADR-0091): the background pass covers any map in ~1000 ticks (was 1024 cells per tick, more than the game's own code on small maps) |
| Plant sway set once per frame (replaces the wind trim) | fastWind | E | on | v1.0.58 | ADR-0091: during WindManagerTick the game's plant material list is an empty one; MapUpdate sets the last value on the plant materials the map sections were built with (LayerSubMesh.FinalizeMesh), every 60th frame on all; switched on in a running game: always all |
| The world outside the map takes turns: factions, places on the world map, the list of the dead | worldTurns | E (places) / E~ (factions) | on | v1.0.60 | ADR-0096, WorldTurns.cs (the tooltip names the two exceptions since v1.0.62): a place is visited at the tick its own 15-tick update is due, a faction every 15 ticks with its counter moved by 15, the dead every 250; everything while the world map is open; aside per part when another mod hooks it |
| Fast district and room bookkeeping | fastDistricts | E | on | v0.59 | one rebuild 35 s → 1.7 s at map generation |
| Faster ground weather visits | fastGroundVisits | E | on | v0.62 | game conditions 0.22 → 0.01 ms/tick |
| Fast reservation checks | fastReservations | E | on | v0.12 | index updated incrementally (v0.75); v0.94.3: per check, stands aside while another mod has a prefix or transpiler on it (Vehicle Map Framework cross-map bug), re-checked every 10 s; v1.0.33 (ADR-0069): runs after other mods' prefixes, stands aside only for transpilers or prefixes sorted after ours |
| Fast region moves | fastRegionMoves | E~ | on | v0.12 | stands aside: CE rewrites the Position setter. v1.0.25 relabelled E~ (ADR-0063, audit C2-6): vanilla re-appends a moving pawn to each region list; searches break distance ties by list order (GenClosest `num < closest`) |

## Colony (exact) and colony work (trims)
Code: ColonyFast (mood, beauty, storage cells, GenClosest), LazyScan, HuntCheckFast, WorkScanFilter, ApparelFast, ReqApparelFast, PawnListReuse, BillScan, BillPrecheck, BillWake, SmallFast, QuestPickFast, ItemAccessFast, IdeoTrims, WorkSkip, RefuelWake, TurretIdle, WildlifeLod (prisoners).
| Feature | Key | Type | Default | Since | Notes |
|---|---|---|---|---|---|
| Fast mood thought update | fastMood | E | on | v0.12 | |
| Beauty cell cache | fastBeauty | E | on | v0.12 | v1.0.34 (ADR-0070, audit K8): exact; hooks for quality, stuff, under-terrain, gravship terrain, terrain reset, pollution, unsafe roof removal; things whose beauty isn't fixed by def/stuff/quality computed live; self-check turns it off on any difference; 500-tick limit only if a mod changed the Beauty stat. v1.0.26: cell tracking off while both caches are off; counter restarts before wrapping (C2-11) |
| Full storage cells skipped | fastStorageCells | E | on | v0.12. v1.0.34 (ADR-0070, audit K8): exact, no age limit; the game's other stack shrinks on the map (dissolution, tending medicine, horax offerings; counted after the change since v1.0.61) and terrain reset bump; buildings with their own item-limit code never remembered as full; self-check turns it off. v1.0.26: stands aside if another mod patches NoStorageBlockersIn or GetMaxItemsAllowedInCell (C2-4); roof/room changes no longer clear it (only beauty reads rooms, C2-3); absorbed stacks bump their cell |
| Map-wide work search: job check before path check | fastWorkScans | E | on | v0.12/v0.37 | restart needed |
| Faster all-things work scans | fastLazyScans | E | on | v0.63 | modded firefighting 23 → 0.006 ms. (v1.0.9-1.0.14 also cut one-class work lists such as corpse hauling; removed in v1.0.15, see Removed) |
| Hunting check stops at the first place to shoot from (ADR-0040) | fastHuntCheck | E | on | v0.99.7 | CE test base: 310 ms avg / 2.26 s max per hunter work search |
| Stack merging: partial-stack list first | fastMerge | E | on | v1.0.5 | WorkGiver_Merge.JobOnThing walks every thing in the storage; when ListerMergeables (every unforbidden partial stack in storage) has no other stack of the same def+stuff in that storage, the walk is skipped (same "no merge target" result); counted once per tick and on list change; self-check; aside if the merge check, CanStackWith or ListerMergeables is patched; v1.0.6: storages holding a partial stack of a mod class with its own CanStackWith (9 in the player's list) are left to the game instead of the whole speed-up standing aside. v1.0.8: those rules are classified from their IL by shape (never stacks / base rule first then more / same def first) and only unreadable shapes fall back. End-game run: HaulMerge 1.4 ms per scan, 99% found nothing. v1.0.9: also a postfix on WorkGiver_Merge.PotentialWorkThingsGlobal returns the list without stacks HasCandidate proves hopeless (once per tick, shared; game's list only; every 32nd search unfiltered so the walk self-check runs). v1.0.26: storage-group changes force a recount (C2-10); transpiler stands aside instead of throwing (C2-2) |
| Pawns held in containers: walked again only after a change | fastHeldPawns | E | on | v1.0.13 (v1.0.10 goodwill-only) | MapPawns.AllPawnsUnspawned (GetAllThingsRecursively over every ThingHolder-group thing, passing ships and map components, ~2.9 ms on the end-game colony) is handed back from the last walk per map until a change: ThingOwner.NotifyAdded/NotifyRemoved of a Pawn or IThingHolder, Thing.SpawnSetup/DeSpawn of an IThingHolder, Pawn_HealthTracker.Notify_Resurrected, PassingShipManager.AddShip/RemoveShip/RemoveAllShipsOfFaction (v1.0.17; global version counter, Interlocked). v1.0.61: counted before and after the change; who died or lives again is looked at directly (ADR-0054). The shared result list is restored from the snapshot if a caller changed it. Snapshot self-check; aside if the getter is patched. v1.0.10 measured: goodwill 0.104 -> 0.010 ms/tick; the walk itself 0.28-0.43 ms/tick (Isekai UpdateColonistCountCache per colonist per rare tick, Kindred NoBanner99 per faction). v1.0.26: comp holders (pods, shuttles) count as containers (C2-7); removed maps forgotten (C2-1). v1.0.62: in the middle of a change every question walks, and one difference found by the self-check switches it off |
| Mood total: each thought worked out once | fastMoodTotal | E | on | v1.0.6 | WOWGAG idea; ThoughtHandler.TotalMoodOffset collected all mood thoughts and evaluated every memory's MoodOffset once per group (+2); now once, same group sums in the same order and float operations (bit-identical while MoodOffset/GroupsWith are pure within the call; game code reads state only, no Rand); nested totals run the game's code; self-check compares bits; aside if the total or its helpers are patched. End-game run: ~1.35 ms per call (detail timers on) |
| Wealth recount: base prices worked out once | fastWealthPrices | E | on | v1.0.20 | Performance Overhaul idea; StatWorker_MarketValue.CalculatedBaseMarketValue kept per (def, stuff) only while WealthWatcher.ForceRecount runs (it reads definitions only), emptied when the recount ends; self-check compares bits; aside if another mod patches the base price. End-game run Dec 19: ~2,520 calls for ~230 pairs per recount, ~11 of ~22 ms (worst ~49 ms). Confirmed (16:38 run): 1,049 self-checks passed, ~91% reused, base price 11.3 -> 1.4 ms per recount, recount median 36.9 -> 17.0 / 9.9 ms |
| Work searches look only at pawns the job can be for (FeedPatient, Breastfeed, bottle feeding, TendOther*; ADR-0036) | workScanFilter | E | on | v0.99.0 | test base: these searches ~0.4 ms/tick, never found a job |
| Faster outfits for new pawns | fastApparelPicks | E~ | on | v0.26 | same chances. v1.0.26: game weight function, structural self-check, stand-aside, status (C2-5) |
| New pawns: required clothes narrowed first | fastReqApparel | E | on | v0.94 | WOWGAG idea; per-requirement pair list (TagsMatch+HandlesThing) in allApparelPairs order, rebuilt on list change; same Where output, same RNG; self-check; aside if patched; v1.0.5: requirements with alternate tag choices are left to the game (their tag test rolls Rand per pair; found by the self-check on the end-game colony) |
| New pawns: all-characters list reused during generation | fastPawnListGen | E | on | v0.94 | WOWGAG idea; PawnsFinder.AllMapsWorldAndTemporary_AliveOrDead cached inside GeneratePawn, dropped on world/map pawn add/remove and Pawn.Kill; self-check vs a fresh list |
| Bills: fail at once when ingredients don't exist | billFastFail | E | on | v0.55 | self-check every 50th. v1.0.55: things held in containers listed once per map and tick. v1.0.25 (audit C1-2..5, C1-19): float tolerance 0.001 (an exact supply could sum just under the need), minified ingredients counted, whole-stack recipes accept any stack, "nothing there" only with no usable thing in range at all |
| Workbench pre-check | billPrecheck | E | on | v0.72 | watched mode alongside Fortified, Mend, Goblins. v1.0.25: fixed-bench givers look only at their bench kinds (C1-8); no false trip from a right-click menu (C1-5); re-decides when watched mode/self-checks are switched on (C1-16) |
| Deep drill base-resource memo | fastDeepDrill | E | on | v0.84 | per world tile |
| Repair list skip | fastRepairList | E | on | v0.84. v1.0.26: damaged and already listed skips the list scan (C2-17) |
| Meditation stop check every N ticks | meditateCheckTicks | T | off (1); Maximum 30 | v1.0.43 | ADR-0078: the meditate toil's CanMeditateNow/SafeEnvironmentalConditions FailOn runs every N ticks per pawn; danger noticed up to N ticks late |
| "Does the colony have this building?" remembered | fastHaveBuilding | E | on | v1.0.58 | ADR-0091: ListerBuildings.ColonistsHaveBuilding(ThingDef) kept per map (v1.0.61) until the list's own change counter moves; self-checked; aside when another mod patches it |
| Drugs to carry: is there any in the policy? | fastDrugCheck | E | on | v1.0.60 (ADR-0097) | JobGiver_MoveDrugsToInventory.GetPriority is 0 at once when the policy has nothing to carry; self-checked; aside when another mod patches it |
| No fire start where a fire burns | fastFireStart | E | on | v0.84 | generic; covers CE incendiary fuel |
| Random quests: test-run only the picked quest | fastQuestPick | E~ | on | v0.84 | same odds, different draw (ADR-0013) |
| Quests: what the colony has, counted once | fastItemAccess | E | on | v0.96.1 | PlayerItemAccessibilityUtility.Accessible/PossiblyAccessible: per-rebuild def→count tables instead of a walk over every thing per item (test day: 15 s trade request); self-checked; stands aside |
| Idle ideologies tick rarely | idleIdeoSkip | T | on (every preset) | v0.27 | v1.0.60: the game's loop gets only the living ones (ADR-0096) |
| Work search memory | workSkipTicks | T | off (Balanced and Maximum 600) | v0.14 | firefighting, doctoring, patient care never skipped. v1.0.25 (audit C1): hooked in only while on; only real unforbids clear it (the game calls SetForbidden on every stack split); the job's own giver never remembered; clears on allowed-area and bill edits, per-pawn reset on map change; v1.0.60: kinds turned down before the search are remembered too, choosing a research project resets it. **v1.0.62:** only if saying no took 10 us or more; roof, snow, pollution and allowed areas count as orders; another area only for a colonist and only if it is another one (RimFactory's drones wiped everything once a second); what wiped it is counted. **v1.0.63 (ADR-0101):** material for a building site, or a blueprint becoming a frame, ends what is remembered about building sites (a builder forgot to finish what he had just supplied); any click that can change a setting is an order. v1.0.64: its longer version is gone, see Removed |
| Colonists share "nothing there" | workShareTicks | T | 0 (Maximum 2500) | v1.0.60 (ADR-0097) | the last three looks on the map within workSkipTicks found nothing: a colonist whose own look found nothing too lets that stand, up to this many ticks since his own look; not where he worked within a day; a found job or any order resets it, since v1.0.62 also any click or key press; never for emergencies, doctoring, childcare, prisoners. Without effect with drones on the map until v1.0.62 |
| Sleepers ask about their bed every N ticks | bedCheckTicks | T | 1 (Maximum 15) | v1.0.60 (ADR-0097) | Toils_Bed.BedNoLongerUsable; at once when awake, carried or the bed is gone; AskLess.cs |
| New moods looked for in turns | moodTurns | T | 1 (Maximum 3) | v1.0.60 (ADR-0097) | kinds of situational thoughts the pawn doesn't have, a third per update; all when the game asks for a fresh start; needs fastMood |
| Better-storage re-check interval | haulRecheckInterval | T | 1 = vanilla (Balanced 4) | v0.15 | |
| Bills wake up when ingredients appear | billWake | T | off (Max) | v0.55 | |
| Refuelling waits until fuel appears | refuelWake, refuelWakeTicks | T | off (Balanced/Max on, 2500) | v0.93 | per building after an empty fuel search; wakes on fuel spawn/absorb/unforbid, zones, a painted allowed area, selecting it, ordered refuel; ADR-0027. v1.0.25: only real unforbids wake; gone/expired sleepers pruned; Area.Set hook. **v1.0.63:** what somebody with an allowed area doesn't find holds only for that area (a drone station's range made buildings wait for everybody) |
| Bills look in storage first | billStorageFirst | T | off (Max) | v0.56 | |
| Bills search from a list | billListSearch | T | off (Max) | v0.56 | "none" is final since v0.76 |
| Idle turrets search less often while calm | turretIdleScan, turretIdleTicks | T | off (Balanced+) | v0.84 | any turret; danger rating None. v1.0.26: also needs no hostile target on the map (danger rating lags ~101 ticks, C2-14) |
| Idle prisoners: light updates | lodPrisoners | T | off (Balanced+) | v0.84 | uses the Wildlife LOD light tick |

## Nature (trims unless noted)
Code: WildlifeLod, Adaptive, HerdLod, WanderJump, PlantBatch, MapTrims, WinterTrims, WorldTrims, WorldPawnTrims, ClusterIndex + PlantBfs.
| Feature | Key | Default | Since | Notes |
|---|---|---|---|---|
| Wildlife LOD (light ticks for off-screen calm wild animals) | wildlifeLod, lodInterval, lodMoving | off (Balanced+) | v0.6 | job tracker always ticks; TickInterval never touched v1.0.50: flight cooldowns, hostiles' and prisoners' comps and stance timers count at normal speed |
| + far hostiles / downed animals / adaptive stretch | hostileLod, lodDowned, adaptiveLod | off (Balanced+) | v0.19/v0.22/v0.24 |. v1.0.28: adaptive raises when most frames run out of tick time (A7) |
| Deep wildlife (slow updates off-screen) | deepWildInterval, deepOthers, deepColonyAnimals | 15 (Balanced 60) | v0.8/v0.11. v1.0.27: needs and hediff givers catch up their missed beats (ADR-0064); answer worked out once per pawn per tick |
| Herds (followers off the tick list) | herdLod, herdMixedSpecies, herdRadius... | off (Max) | v0.38-v0.47 | riskiest code; removal candidate if Max unused. v1.0.27: followers always get the health update and missed giver beats; null-job followers stay in the herd; teleported followers get their path back; faction/downed/mental-state checks (D4, D10-D12) |
| Resting loners | lonerLod | off (Max) | | v1.0.27: needs and hediff givers catch up their missed beats (ADR-0064) |
| Wander jumps (X) | wanderJump | off (Max) | v0.41 | v0.94.4: trips over 40 cells walk; stands aside while another mod has a prefix/transpiler on Pawn_PathFollower.StartPath (As Above So Below II) v1.0.50: a jump takes as long as the real walk (job pace, minimum cost per cell) |
| Plant batching | plantBatch | 1 = off (Balanced 4, Max 8) | v0.38 | v1.0.47: comps keep their 2000-tick beat (anima tree daily reset, self-healing) v1.0.50: damage rounded as in the game; turns spread evenly (peak ~155 -> ~20 updates in a tick, calculated). v1.0.48: only 1, 2, 4, 7, 8 turns |
| Ground weather in coarser steps | groundWeatherFactor | 1 (Balanced 4) | v0.8 | v1.0.58: its wind half (windInterval) is gone, see plant sway above. v1.0.46: clothes on corpses roll the right number of times. v1.0.50: fire chances from hot rooms and burning ground as in the game |
| Winter: skip full snow, off-screen flecks, fish shadows | skipFullSnow, skipOffscreenFlecks, fewerFishShadows | on | v0.8/v0.16/v0.21. v1.0.27: skips only when the game would change nothing (exactly full, noise made, cell can hold snow) v1.0.47: fish shadows: every lake gets its quarter |
| World size: wildlife %, plants %, thinning, edge-first, corpse cleanup | wildlifePct, plantPct, ... | 100% / off | v0.8 | changes the world, not the save format. v1.0.27: thinning only takes plants the biome regrows (or cave plants); wildlife removal skips Lord/quest animals |
| World pawns: early mothball (on), aggressive mothball | earlyMothball, aggressiveMothball | on / off (Max) | v0.10. v1.0.27: overrides only the hediff blocker |
| Fast wild plant spawning checks (map generation) | fastPlantClusters | E, on | v0.58-v0.64 | ClusterIndex + PlantBfs; v0.94.4: PlantBfs's replayed region walk stands aside when another mod patches RegionTraverser (True Levels' stair links) |

## Drawing and interface
Code: DrawFast, KeptDrawing, NearThings, OverlayFast, PawnPrewarm, MapTrims (edge shading), TextCache, SectionSpread, UiTrims, CameraFeatures, ScreenTidy, BarPicture (GroupBar removed v1.0.32).
| Feature | Key | Type | Default | Since |
|---|---|---|---|---|
| Draw only the map near the view | fastMapDraw | E | on | v0.70; v0.94.6: other-mod check re-run every 10 s (SmashTools rewrites DrawMapMesh mid-game) |
| Draw calls put in order without sorting | fastDrawOrder | E | on | v1.0.59 (ADR-0094): the engine's work after each frame. Calls are sorted only when they aren't in order; see-through things ranked by height instead of by sorting all heights. The two rows below need it |
| Unchanged map pieces stay with the engine | keepMapPieces | E | on (every preset since v1.0.63) | v1.0.59 (ADR-0094): finished draw items kept between frames, handed over as one ready list; needs fastMapDraw and fastDrawOrder; aside when another mod hooks MapDrawLayer.DrawLayer, Section.DrawSection or the engine's hand-over |
| Corpses' drawing kept for a few seconds | keepCorpses | T | off (Maximum on) | v1.0.59 (ADR-0094): drawn once by the game and all mods, shown again until moved, marked as changed, zoomed, or 0.3/1.2/5 seconds old (real time since v1.0.61); changing ones drawn as before |
| People and animals drawn anew every N ms, moved along in between | keepPeopleMs | T | 0 (Maximum 100) | v1.0.60 (ADR-0099): KeptPeople.cs; anew at once when turning, lying down, aiming or changing looks; always when selected, hit, roped or animated; vehicles, carried and flying pawns left to the game |
| Faster changed-map (section) check | fastSectionScan | E | on | v0.69 |
| Check only things near the view | fastThingCull | E | on | v0.72; v0.94.6: other-mod check re-run every 10 s (SmashTools rewrites DrawDynamicThings mid-game) |
| Faster map labels (v0.99.13: runs alongside a rewrite that only swaps the per-thing label call, e.g. Field Tents; ADR-0044) | fastOverlays | E | on | v0.61 |
| Pawn graphics warm-up | prewarmPawnGraphics | E | on | v0.40 |
| Map edge shading skipped while no edge on screen | skipEdgeClippers | E | on | v0.16. v1.0.54: stands aside when another mod patches DrawClippers (Beyond the Border) |
| Interface text size cache | guiTextCache | E | on | v0.12 |
| Spread map redraws over frames | sectionsPerFrame | T | 0 (Balanced 8, Max 4) | v0.65 |
| Off-screen pawns don't turn to face | offscreenFacing | T | off (Max) | v0.69 |
| Alert check limit, switched-off alerts | alertCheckMs | U/T | 0 (Balanced 250) | v0.45/v0.52. v1.0.28: frames with frameCount % 20 == 0 always run (quest alerts, E8) |
| Right-click menu refresh limit (open menu rebuilds its options at most every N ms instead of every 4th frame; clicks still checked by the game; Float Menu Performance Optimizer idea, our code) | floatMenuRefreshMs | U/T | 0 (Maximum 500) | v1.0.18 (preset v1.0.21) |
| Command buttons collected at most every N ms (always new for a click, a key, the mouse on a button, another selection) | gizmoRefreshMs | U/T | 0 (Maximum 200) | v1.0.58 (ADR-0093): the game's own once-per-frame list kept for the next frames; ButtonRefresh.cs |
| Portrait redraw limit | portraitLimit | U/T | off (Balanced 1 s, Max 2 s) | v0.53; v1.0.16: damage-flash redraws (PortraitsCache.SetAnimatedPortraitsDirty) at most 4 per second, plus one when the flash ends |
| Colonist bar drawn every N ms, shown again in between | barPictureMs | U/T | off (Balanced 250 ms, Max 500 ms; v1.0.35, ADR-0073) | v1.0.60 (ADR-0098): kept as the triangles it was made of (KeptInterface.cs) instead of a texture; a check at the top of the bar's code, its bookkeeping redone (ADR-0074); live under the mouse, while dragging or highlighting; anew at once on selection, drafting, map, screen or colonist changes; at most 700 ms (since v1.0.62 whatever the settings file says); aside for transpilers or portrait-replacing prefixes (LTO Colony Groups replaces the bar). Before: a texture (v1.0.34, ADR-0071) |
| Camera (own tab since v1.0.0, master switch `cameraFeatures` unhooks everything live, ADR-0046; kept by the player, ADR-0079): zoom range, zoom to mouse, pawn markers, hide labels when zoomed out (v1.0.0), stack counts and bed owners up to a chosen zoom (v1.0.1) | cameraFeatures, zoomInMin, zoomOutMax, pawnMarkers, zoomHideLabels, labelShowZoom | U | on; 3/80, rest off | v0.64; v0.99.8 zoom range stands aside for camera mods (ADR-0041) |
| Tidy screen, resource list hiding | tidy* | U | off | v0.48 |

## Game speed and frame rate (Speed tab)
Code: SpeedTrims, FrameCap, AutosaveRealTime, SpeedReadout.
Adjustable top speeds (`superfastMultiplier` 6, `ultrafastMultiplier` 15 = vanilla), never slow down for events,
steady frame rate (`steadyFps`, 15/20/30/60 since v1.0.14, off; Max on at 30; v1.0.56, ADR-0088: ticks end by the time the picture is due, no adapting controller; v1.0.28: per-frame tick limit raised to the 60 FPS one, exact-time check with one average tick of headroom, re-tuned controller, budget columns in speed.csv: audit E1-E6), smooth camera (off; Balanced+), autosave by real time
(`autosaveRealMinutes`), speed readout (off).
- **Hands-off mode** (v1.0.56, ADR-0086, U, `handsOffFps` 0 = off, `handsOffSeconds` 20; Maximum speed 5): few pictures a second while nobody touches mouse or keyboard at speed 3
  or 4; any input, a letter, danger or a pause ends it. In FrameCap.cs. Estimate +27-35% TPS while on.
- **Frame rate may drop while drawing is heavy** (v1.0.58, ADR-0092, U, `steadyFpsLowest` 0 = off; Maximum speed 20): steady frame rate steps down (by 5, at most once a second) until ticks have 70% of the time, and
  back up. Map zoomed far out or hundreds of pawns in view. FrameCap.Step. Estimate +26% / +48% TPS in those moments.
- **Things in view at the off-screen update rate at speed 3 and 4** (v1.0.56, ADR-0089, T, `fastViewRate`, off; Balanced and Maximum on): GenTicks.GetCameraUpdateRate answers 15. In
  SpeedTrims.cs (ViewRate). Estimate 3-5% of a tick.
- **Optimizer for mods published as Debug builds** (v1.0.56, ADR-0085, E, `optimizeDebugMods`, on; restart): DebugBuilds.cs. Recognises them by the mark, no list; also DLLs loaded later (v1.0.57). Estimate about 5% on the player's mod list. The Speed tab names them,
  proof in the log after two minutes of play (EngineCheck.cs).

## Memory
Code: GcTuner, MemoryWatch, PathBuffers (see Pathfinding), GameReset.
- Garbage collector button (GcTuner, Tools tab): since v1.0.56 it sets .NET's server collector in RimWorld.runtimeconfig.json (ADR-0087; before, two gen0 keys the runtime mostly ignores), since v1.0.61 with a third line that lets Windows place the cleaning threads; offers to add it to the two lines of before. The
  restart-at-launch option was removed in v0.96.4 (ADR-0033).
- Out-of-memory recorder (MemoryWatch, v0.99.10, ADR-0042, always on, no setting): first 5 OutOfMemoryExceptions per
  session recorded at the throw point (stack + process/GC/Windows commit numbers) to oom.txt and the log; during
  automated tests memory.csv every 10 s and memory at start/end in the summary.

## Compatibility tab (specific mods)
Code: CompatAuto (the Auto list), CEDefer, CeFast, CeLighting, CeSuppression, TurretIdle (CE beat), SaveTrims, SbcCompat, VmfCompat (+ HuntCheckFast, CameraFeatures), DaRocks, DbhCompat, ExosuitCompat, BillScan (bill corrections).
Since v0.87 the exact patches here are **Auto / On / Off** (`compatModes`, ADR-0026): Auto = on when the mod is
active and no conflicting mod is; "Default" below means the Auto result when the mod is active.
| Mod | Feature | Key | Type | Default | Since |
|---|---|---|---|---|---|
| Combat Extended | Faster new maps (deferred sorted-list inserts) | ceDeferMapGen | E | on | v0.60 |
| Combat Extended | Skip empty muzzle-flash (works since v1.0.51, ADR-0081) and danger grids in saves | skipEmptySaveGrids | save exception | on | v0.28. v1.0.27: each save method checked against its known calls and key |
| Combat Extended | Ammo to projectile without garbage | ceAmmoProjectile | E | on (Auto: off while CE Performance Patch is active) | v0.84 |
| Combat Extended | Cover and light lookups without the whole-map wipe (ADR-0034) | ceLightingStamp | E | on (Auto: off while CE Performance Patch is active) | v0.97.0 |
| Combat Extended | Suppression along a bullet's path without a new set each time (ADR-0034) | ceRayCastSuppression | E | on (Auto: off while CE Performance Patch is active) | v0.97.0 |
| Combat Extended | Idle CE turrets on a 15-tick beat | ceTurretIdleBeat | T | off (Balanced+) | v0.84; v1.0.47: the game's own 15-tick beat; v1.0.48: never held back more than 30 ticks. v1.0.58 (ADR-0091): off the beat CE's whole decision (TryStartShootSomething) is skipped, for its own turret class only |
| Exosuit Framework | Work searches ask the gantries first (ADR-0083) | compatExosuitGantry | E | on (Auto) | v1.0.52 |
| [LFS] UI Rethemed - Colonist Portrait | Its colonist bar kept like the game's (ADR-0098; how often: barPictureMs, at most 250 ms) | compatLfsBar | T | on (Auto) | v1.0.60 |
| Project RimFactory - Drones | Stations that find no work wait longer and longer, up to 2,000 ticks instead of 570 (ADR-0097); did nothing until v1.0.62 (the station's own new drone counted as an order). Orders, its own settings and anything placed on the map bring the mod's waits back (v1.0.63) | compatDroneStations | T | on (Auto) | v1.0.60 |
| Simple Baby Carry | Work search pawn filter alongside its breastfeeding and tending patches (ADR-0039) | compatSbcWorkScan | E | on (Auto) | v0.99.5 |
| Vehicle Map Framework | Hunting check (ADR-0040) alongside its shooting-position prefix (ADR-0042) | compatVmfHuntCheck | E | on (Auto) | v0.99.10 |
| Vehicle Map Framework | Wider zoom range alongside its camera pan-limit transpiler (ADR-0048) | compatVmfCamera | E | on (Auto) | v1.0.0 |
| Dark Ages: Beasts and Monsters | Ore rocks that may hide a beetle off the tick list while quiet (ADR-0037) | compatDaRocks | T | on (Auto, player's choice, ADR-0038) | v0.99.0 |
| Dubs Bad Hygiene | Sewage: no throwaway objects for empty cells | compatDbhSewage | E | on | v0.79 |
| Vanilla Gravship Expanded | Skip default vacuum-barrier roof grid in saves | skipEmptySaveGridsVge | save exception | on | v0.81 |
| True Levels | Bills: early give-up counts ingredients regardless of the search radius; list search (trim) leaves radius-limited bills to the game | compatBillsIgnoreRadius | correction (keeps billFastFail exact) | on | v0.94.5 |
| Combat Extended | Loadout check once per job choice (player's request) | compatCeLoadoutReuse | E (assumes CE's score can't change within one choice; self-checked) | on (Auto) | v1.0.7 |
| Vehicle Map Framework | Bills: early give-up counts ingredients on every map; list search (trim) leaves bills to the game while there are 2+ maps | compatBillsAllMaps | correction (keeps billFastFail exact) | on | v0.94.5 |

## Safety and tools (Overview/Tools tabs)
Code: Guard, Verify, Rewrites, LateChecks, GameWatch, GameReset, Presets; profilers in spec/architecture.md (Profilers and logs); tests TestBase, TestRunner, TestDay.
Self-checks (`selfChecks`, on), watched mode (`watchUnknownHooks`, on), paranoid mode (`verifyMode`, off),
game-update watcher (`watchGameUpdates`, off), bug finder, profiler presets, cost per mod (slows the game while on).
Mod update watch (v1.0.39, always on, ADR-0077): other mods' methods we hook are fingerprinted; a changed one takes that speed-up's hooks out until accepted on the Compatibility tab. v1.0.42: fingerprints the code without resolving member names, checks once at game start, ignores timers, takes hooks out in one pass; record file BigMapPathing_mod_pins2.txt. v1.0.44: report only (false CE reports), writes listings to BigMapPathing_mod_pins_now/_prev.txt. v1.0.49: switches off again on a real change. v1.0.45: reads the original code through Harmony (it read the patched code before); record file BigMapPathing_mod_pins3.txt.
Trims hooked in only while on (v1.0.33, ADR-0068): twelve trim groups are installed and taken out as their settings change.
Calm A/B speed test (v1.0.34, ADR-0072, mod settings > Tools tab, under "Run a test now", with a save loaded): Vanilla-safe values vs your settings in fixed-tick ABBA blocks with events held; calm_ab.txt.
Error guard (v1.0.33, always on, no setting, ADR-0067): a speed-up whose replacing prefix throws turns itself off for the
session with one warning; the game's code runs instead (bug checker R9).
Game reset (v0.89.1, always on, no setting): right after the game's own clean-up when a game is left
(MemoryUtility.ClearAllMapsAndWorld), our static references to the old game/maps/things are emptied (GameReset.Fields, rule R8).
Profiler presets: Off, Quick look, Low FPS, Low TPS, New maps, Stutters, Bug hunt, Everything, plus "Ready-made
tests" (v0.87.2): Freezes test (also sets the memory options under test), CE battle test (combat profiler alone), Stutter test (v0.87.3: hitch catcher 150 ms + map and pawn timers + slow paths 50 ms + path stats).
End-game colony test (v1.0.4, ADR-0052, tests menu; v1.0.5: two sessions, the second with colonist detail timers, frame and interface profilers; v1.0.12: + stat profiler): "Choose the colony to copy as BMP-endgame" copies one of the player's saves (never changed); "Where the time goes on your own colony" runs the 10-minute Low TPS session from that copy with autosaves held (save timing from one save as "BMP-endgame-savetest"). v1.0.41: detailed timers inside meditation and waiting in position. v1.0.58: rows for things drawn fresh each frame by kind, the engine's own part of a frame, command buttons, a sleeping colonist's tick, conditions of the whole world.
Automated tests (v0.95, Tools tab, TestRunner; nothing hooked until one starts): after the ready-made profiler preset +
Engine settings test (v1.0.56, ADR-0090, tests menu; EngineLab.cs): the colony copy played for 25,000 ticks in a fresh game per setup (optimizer switch, server collector, ViewRate), three rounds, plus one session that times other mods' code; 13 sessions, ~1 hour; engine_lab.csv, mod_cost.csv + summary in testday_results.txt.
X-ray (v1.0.60, ADR-0095; Tools tab "Record a minute of play", XRay.cs): .NET's sampling profiler records everything for a minute into xray_*.nettrace.gz; third session of the test day on the colony copy, or a test of its own (~8 min); read with Tools/xrayread. Leaving the game ends it, "cut short" (v1.0.62).
What the speed-ups did (v1.0.62, ADR-0100): the status lines of the Tools tab, in every test summary too (looks left out, what wiped the work memory, buildings and bills asleep, people and bar shown again).
Tests menu "Next round" (v0.99.12): where the time goes + frame/interface profilers (Wildlife LOD off), the same with Wildlife LOD on, one CE battle; settings restored.
Test day (v0.96; main menu "Big Map Pathing: run all tests", TestDay, ADR-0031): unattended chain with restarts: builds "BMP-test-colony" (fixed world seed, plain temperate-forest tile, 1000×1000, 15 colonists), then the Freezes, Arrivals, Battle and Battle-without-CEPP tests; restores settings and ModsConfig.xml at the end; 10 s countdown with Cancel on every launch; results in testday_results.txt. v0.97.1: second entry "CE battle tests only" (the two battles; builds the colony first if its save is missing). v0.97.2: third entry "where the time goes" (one 10-min Superfast session with the Low TPS profilers). v0.98.0: the colony is "BMP-test-base", built with a small working base and pending jobs (TestBase). v0.98.1: one main-menu entry "Big Map Pathing: tests" opening a menu with the choices. v0.99.2: hunters armed (rifle + CE ammo); "Rebuild the test base only".
restart, one "Run" button plays the test on real time: Arrivals (10 min Superfast: traveler group 2:00, trader caravan
3:30, raid 5:00, trade request quest 6:30), Battle first run (saves "BMP-battle", spawns testDefenders armed drafted
colonists + a testRaidPoints raid 35-50 cells away, fixed seed, testBattleSeconds at Normal, autosaves held), Battle
repeat (same from a loaded BMP-battle, no save), Freezes (10 min Superfast, autosave at 5:00). Writes tests.csv
(timed steps), test_<kind>_<time>.txt (self-checks, stand-asides, Compatibility tab, active mods) and a copy of the
game log next to Player.log; pauses and says "done" at the end. Settings: testDefenders 20, testRaidPoints 5000,
testBattleSeconds 300.
Profilers (all off): stats, speed, plants, pawns (+ detail), pawn lookups (v1.0.0, LookupCounter, profile_lookups.csv), map, stats lookups (v1.0.12: + repeat counters per stat: repeats in the same tick/frame, their time, changed values, inside job choice / outside ticks), world, things, spikes/saves,
frame, interface, map generation (v0.95.1: a progress line every 30 s while a map generates, also mapgen_progress.txt), work givers + bills, combat (+ CE battle timers v0.84), storyteller (v0.83),
hitch catcher (hitchMs; with it at startup GatherProbe also times path-cost upkeep and region rebuilds), tick phases, events, diagnostics (hitch catcher names slow game/map/world components since v0.86; + gc_events.csv since v0.85: reason/kind/pause of every bigger GC, GC.Collect callers), rate log. The storyteller profiler times inside arrivals since v0.85 (pawn generation, spawning, other mods' hooks).

## Settings that belong to the features above (sub-options)
- Game speed: `neverSlowDown` (never slow down for events), `steadyFpsTarget` (15/20/30/60), `steadyFpsLowest`, `smoothCamera` (8 ms of ticks per frame while the camera moves; since v1.0.56 only without steady frame rate, ADR-0088).
- Memory: `gcTuneApplied` (config button state).
- World size: `thinExistingPlants`, `plantEdgeFirst`, `thinPerTick`, `corpseCleanupDays`.
- Herds: `herdMaxSize`, `herdWakeRange` (and `herdRadius`, `herdMixedSpecies`).
- Camera: `markersReplacePawns`, `markerZoom`, `markerSize`, `labelHideZoom`.
- Portraits: `portraitLimitSeconds`.
- Tidy screen: `tidyOn`, `tidyRevealKey`, `tidyRevealZoomedIn`, `tidyHideColonists`, `tidyHideColonyAnimals`,
  `tidyHidePrisoners`, `tidyHideHostiles`, `tidyHideVisitors`, `tidyHideItemLabels`, `tidyHideBedLabels`,
  `tidyHidePowerIcons`, `tidyHideFuelIcons`, `tidyHideForbiddenIcons`, `tidyHiddenCats` (resource list).
- Alerts: `disabledAlerts` (single alerts switched off).
- Speed readout: `speedReadout`, `speedReadoutCorner`, `speedReadoutX`, `speedReadoutY`.
- Profilers and logs (all off): `writeStats`, `writeSpeed`, `profilePlants`, `profilePawns` (+ `profileDetail`,
  `detailTarget`), `profileMap`, `profileStats`, `profileWorld`, `profileThings`, `profileSpikes`, `profileFrame`,
  `profileUi`, `profileMapGen`, `profileWorkGivers` (also bills.csv), `profileCombat`, `profileEvents`, `profileDiag`,
  `profileStoryteller` + `storytellerSpikeMs`, `modCost`, `rateLog`, `verifyRate` (paranoid mode sample rate).
- Internal: `settingsVersion` (migrations, ADR-0010).

## What each feature hooks
Generated: `spec/patchmap.md` (by method and by feature). Our own features that share a method or data, and why
that's fine: `spec/overlaps.md`.

## Removed
- v1.0.64: "Longer memory while nothing changed" (`workSkipKeyedTicks`, v0.61, Maximum speed 1,500): on top of what colonists share it saved at most 0.0003 ms per tick, and it held work back for up to 1,200 ticks that is now seen after about 500. ADR-0102.
- v1.0.58: "Recalculate the wind every N ticks" (`windInterval`): working out the wind costs next to nothing; the time went into handing the sway to every plant material, which is exact now (ADR-0091).
- v1.0.52: Comfortable temperature memo (`comfyTempMemo`, v0.84): the game's own stat cache answers the same question within a tick; ours only added 9 hooked methods. ADR-0082.
- v1.0.32: Colonist bar groups (groupedBar and the bar* sizes, the Colonist bar tab): an interface option, not a speed-up; it cost ~0.5 ms per frame on top of the game's bar (Dec 15-16 runs). ADR-0066.
- **One-class work lists (v1.0.9-v1.0.14, LazyScan):** corpse hauling's list cut to corpses. Removed in v1.0.15 (player, ADR-0057): on the player's mod list it always stood aside (bambaryla.bor.redux.settingswindow hooks the job check) and corpse hauling costs ~0.024 ms/tick.
| What | When | Why |
|---|---|---|
| "Faster what's on screen check" (on-screen record reuse) | v0.81 | did nothing while "check only things near the view" runs, still cost a call per thing |
| Self-test button | v0.81 | self-checks and paranoid mode cover it |
| "Bills take ingredients from storage only" | v0.56 | replaced by "look in storage first" |
| "Fast plant cluster lookup" (separate) | v0.59.2 | merged into "fast wild plant spawning checks" |

## Rejected or deferred ideas (don't rebuild without a new reason)
- **Splitting the simulation over several cores** (2026-12-22, player: out of scope, too complex and too much work; rules.md).
- **Skipping components whose tick does nothing** (2026-12-22, ours): 1,356 things tick per tick, but the empty calls add up to about 1% of a tick; below the bar.
- **Compiler settings, Satori collector, objects on the stack, large memory pages** (2026-12-22, ours): see ADR-0090. Large pages gave ~5% in a stand-in, but lock the whole heap in memory and end the game when it outgrows its fixed size.
- **Main thread or worker priorities, fewer workers** (2026-12-22, ours): the engine's workers get one or two short path jobs per tick (PathFinderTick 0.033 ms/tick with everything in it); nothing to win.
- **Roof builders: hand out only unroofed cells** (2026-12-22, player: small, leave it; ADR-0084): ~0.015 ms/tick.
- **Loosening stand-asides (audit K12)** (2026-12-21, player: too complicated for a small gain; ADR-0076).
- **Picture mode for [LFS] UI Rethemed - Colonist Portrait's bar** (2026-12-21, player: cancel; ADR-0075): **built after all in v1.0.60** (ADR-0098): the reason was a wrong number (1.1-1.4 ms per frame, not 0.22), and what is kept are its triangles, so its insides aren't needed.
- **Same-tick stat reuse (WG/PP idea; exact read-only-stretch version and per-tick trim):** measured on the end-game colony 2026-12-16 with the v1.0.12 repeat counters: all stats 0.375 ms/tick top-level, repeats 58/tick costing 0.058 ms/tick at most, 0.00 repeats per tick with a different value, 4/tick inside job choice and 7/tick outside ticks. At most ~1.5% of the tick: not built. The counters stay in the stat profiler to recheck.
- **Measured on the end-game colony and dropped (2026-12-16, ADR-0056):** each one costs too little to be worth a hook,
  or is real game work.
  - *Power nets: skip re-adding every building's output when nothing changed* (our idea from the game code):
    powerNetManager.PowerNetsTick is 0.022-0.025 ms/tick (~0.5% of the tick). Solar and wind outputs change
    constantly, and an exact skip would need the same addition order, so the risk outweighs the gain.
  - *Faction relations looked up directly* (PP idea; 78 factions in the player's game): Faction.RelationWith is
    8.5 calls/tick at 0.3 us, 0.002 ms/tick.
  - *Resource counter "nothing changed" skip* (our idea; not exact anyway): ResourceCounterTick averages ~2.5 us per
    tick (~0.5 ms every 204 ticks).
  - *Market value recipe scan remembered per item type* (PP/WG idea): StatWorker_MarketValue.CalculableRecipe is
    3.8 us per call, 2.5 calls/tick (~0.01 ms/tick). The wealth recount's cost is elsewhere (items, being split).
    **Re-measured 2026-12-19 (ADR-0060):** judged by its per-tick average, but the calls come in bursts inside the
    recount: the base price (which calls it) was half of each recount. Built in v1.0.20 as "base prices worked out once
    per recount".
- **Measured on the end-game colony and dropped (2026-12-19, ADR-0060), ideas from the 2026-12-19 mod updates:**
  - *Alerts recalculated once per tick* (RimTurbo): 0 repeats in a frame; all alerts 0.01 ms.
  - *Crafting job asked twice (HasJobOnThing then JobOnThing)* (RimTurbo): the repeat costs 0.003 ms/tick of
    WorkGiver_DoBill.JobOnThing's 0.05.
  - *Room style scan memo* (Performance Overhaul): 0.009-0.012 ms/tick (~0.5 ms every ~50 ticks).
  - *Shelf cells re-checked once per tick* (Performance Overhaul): ListerHaulables 0.010 ms/tick in all.
  - *Quest borrowed-by-faction check*: 0.001-0.005 ms/tick.
  - *Quest reservation check, quest-part filter* (Performance Overhaul): QuestManager.IsReservedByAnyQuest(Pawn)
    0.034 ms/tick (12.5 calls/tick, 2.7 us each). Exact but under the bar; revisit if quests pile up.
  - *Quests skipped until due* (RimTurbo): QuestManagerTick 0.042-0.050 ms/tick, nearly all active quests' parts
    (real work); the historical-quest part that could be skipped is a cleanup check per quest.
  - *Idle settlements* (Performance Overhaul): 293 world objects, WorldObjectsHolderTick 0.077-0.107 ms/tick including
    the timers' own cost on 293 calls; a trader-stock walk and comp ticks per object. Under the bar once the timer
    cost is taken out; revisit with an untimed A/B if the world grows.
  - *Corpse hauling beyond the one-class list*: ~1 ms per search, but only ~0.024 searches per tick (~0.024 ms/tick);
    the corpse job check itself is 0.4 us.
  - *CE bullet collision check*: ~130 us per call, but no other mod hooks it and its time is bullets hitting things
    (BulletCE.Impact: damage, injuries, deaths), which is real game work.
- **Map command-button grid (MapGizmoUtility.MapUIOnGUI, 2026-12-16):** 0.39 ms/frame on the end-game colony, but only
  while something is selected, and the game already reuses the selection's buttons within a frame (GizmoGridDrawer
  cacheFrame); what's left is drawing the buttons. Not built.
- **Fast pawn lookups (hediff/gene/skill/need index tables, RimTurbo idea):** measured 0.0025 ms/tick on the test base; lists are 0-2 entries for most pawns (ADR-0047). The counter (profileLookups) stays to recheck late-game saves.
- **Map command-button grid, measured again 2026-12-19:** with one colonist selected for the whole session (the menu
  A/B left it selected), MapGizmoUtility.MapUIOnGUI was ~0.5 ms per frame drawn. Collapsible ability buttons (Colony QoL
  Pack) would save part of that, only while a pawn is selected: stays with that mod (ADR-0059).
| Idea | Source | Decision | Why |
|---|---|---|---|
| Clean-up of existing code (shared stand-aside helper, settings declared once, retire finished diagnostics, join small files) | ours, player's question | declined (ADR-0051) | ~10-15% fewer lines; most code is feature logic the player uses |
| Breaking News tribe hunt jobs marked to ignore hunt designations (stops its eat/hunt job loop) | ours, from a player log | rejected (ADR-0049) | their bug, harmless; player: the mod is in a good spot, leave it |
| Memory restart option (`gcRelaunch`, restart at launch with DOTNET_GCgen0size, v0.33-v0.96.3) | ours | removed (v0.96.4, ADR-0033) | same colony on vs off: 263 vs 271 TPS, ~0.12 % vs ~0.11 % paused |
| Forced full memory cleanup when loading ends (`gcCleanAfterLoad`, v0.86) | ours | removed (v0.96.2, ADR-0032) | test day 2026-12-09: +1.5 s loading, and the 1.05 s full collection 20 s into play still happened |
| Exact skip for fully grown plants | HRWO | rejected (v0.84) | the checks are most of a grown plant's update; the timing version (plant batching) exists |
| Quest points clamp when ≤ 0 | HRWO | deferred | changes quests; only if storyteller.csv shows test runs failing repeatedly |
| Dev cleanup tools | HRWO | rejected | touch saves |
| Adaptive stat cache, beauty sample shrink | Missile Girl | rejected | not exact; all stats only 0.16 ms/tick |
| Lord damage-signal skip | Missile Girl | rejected | changes raid AI |
| Corpse remover | Missile Girl | rejected | deletes things, saves a MapComponent |
| XML load cache | Missile Girl | rejected | load time, not TPS; RimWorld Loading Optimizer is active |
| CE lazy inventory | CEPP | rejected for now (ADR-0015) | getters inlinable; incremental sums not bit-identical |
| CEPP clear stuck projectiles, skip miss log | CEPP | rejected | change save / combat log content |
| YaOpt-style bed/idle colonist throttles | YaOpt | rejected | per-pawn tick ~16-18 µs whatever the job |
| Ideo tick optimisation | other mod | done our way (idleIdeoSkip) | |
| Save compression mods | other mods | not needed | disk isn't the cost; serialization is |
| Coventech power-armor work givers (10-17 ms per scan) | finding | open | never find a job; mod-specific |

See also `claude/other-performance-mods.md`, `claude/hrwo-ideas.md`, `claude/missilegirl-ideas.md`,
`claude/rimturbo-ideas.md`, `claude/ce-integration.md`.


## Safety: copied game methods (v1.0.30, audit B2)
CopyPins: the speed-ups that replace a game method with our copy are installed on another game build only if the method's fingerprint matches the one recorded on the checked build (1.7.5041). Status on the Tools tab next to the game update watcher.
