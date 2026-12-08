# Open items (update every release)

_Last updated: v0.93.4 (2026-12-08, fifth review; release v0.93.4 prepared: zip + notes in outputs, the player publishes)._

## Results so far (2026-12-08 sessions 1-2, details in claude/freezes-2026-12-07.md and gc-and-allocations.md)
- Storyteller deciding step cheap now (1-10 ms); no random quest happened → fast quest pick unproven in play.
- Storyteller freezes 0.4-1.44 s were inside running arrivals (trader, caravan, visitors) → v0.85 times inside them.
- 16 MB/heap: small cleanups ~15 ms, 0.48% paused; one 1.23 s full (gen 2) cleanup → v0.85 gc_events.csv says why.
- 32 MB/heap (~9 min, v0.84.1): same total pause (0.44%) but small cleanups 48 ms avg, up to ~100 ms (16 MB: 15 ms) →
  16 MB recommended; default change is the player's call. Full gen-2 cleanups ~1.25 s every 5-8 min at both sizes.
- Unexplained: 597 ms in GameComponentTick (some mod's game component) at 11:34:27.

- 16 MB with gc_events (12:25-12:51): the long freeze = ONE blocking compacting gen-2 ~3-5 min after loading
  (reason: small allocations; no GC.Collect callers); the next gen-2 was background (24 ms). Saves 4.4-4.9 s each.
  Recurring 0.4-0.6 s spike in GameComponentTick (unknown component). Two "low memory (induced)" gen-1s at 11+ GB.

## Results: v0.90.0 Stutter test (17:37-17:40, ~2.6 min, winter, memo + herd-mates on)
- Superfast 344 TPS (302 at 17:04). GC 278 ms paused in 155 s.
- 2-minute summary: 35 starving whole-map searches, avg 73 ms over ~339k food sources; 7.2M checked, 87% turned down
  early by the edible-now check (so it does cut the expensive checks); no-repeat skips 0, herd-mate shares 0:
  the searches mostly FOUND food (far away), and the trims only act on empty results.
- Animal stutters: 7 food + 3 light-tick in 2.6 min (17:04 run: 18 + 15 in 3.5 min). Not attributable to the trims
  (they never fired); likely fewer starving animals at that moment.
- NEW: Isekai Dungeons add-on game component DungeonTracker 587 ms (17:39:52); the player removed the mod. Save on quit 4.6 s.

## Results: v0.89.1 Stutter test (17:04-17:07, ~3.5 min, winter, starvingScanMemo on)
- Superfast 302 TPS (193 at 15:12, 134 at 13:45). GC 159 ms paused in 185 s. Path-cost upkeep quiet.
- Food search still 170-310 ms per starving animal (~22 + ~15 light-tick stalls). Exact pre-check: no visible gain.
  Per-animal no-repeat doesn't help herds (8 caribou in 6 s). v0.89.2 logs a 2-minute summary (checked vs turned
  down early). Player asked to use herds instead → v0.90.0 herd-mates share an empty search (trim sub-option).
- Traveler group 201 ms (2 pawns generated). WorldComponent_LocationGenerator 275 ms once. Moss plant tick 182 ms.

## Results: v0.88.3 Stutter test (15:36-15:43, ~7 min, snow)
- Food search stalls = vanilla "LeaveIfStarving" subtree (forceScanWholeMap for starving wild animals), ~60 stalls
  of 160-470 ms + ~20 light-tick job-tracker stalls of the same size. Options for the player: exact pre-check vs
  a trim (don't repeat the whole-map scan for an animal that just found nothing). Player: build both → v0.89.0.
- Breaking News game component 495 ms once (likely the old unnamed GameComponentTick spike).
- PathFinderTick 186-216 ms x4 at 15:37:00-01 (16 s after load) with no slow search (slow_paths empty at 50 ms)
  and no slow path-cost update: waiting on jobs; unexplained, early-session only.
- CE bullet ticks ~190 ms x3 (Bullet_303British_FMJ). Royal ascent quest 478-553 ms (pawn generation).
- No trade request this run → its 17.7 s still unmeasured. Path-cost upkeep fine (area backlog 0).

## Results: v0.88.1 Stutter test (15:12-15:18, ~6 min, snow)
- Path-cost upkeep: no stalls; ~1.5 ms/s steady (was 135-147), bursts 55-80 ms/s in the first minutes; Superfast
  193 TPS (134 in the 13:45 run). Fix vs. less snow change not separable yet.
- QUEST: StorytellerTick 17.7 s at 15:18:31 (CPU, 58 MB, no GC). Storyteller profiler was off → v0.88.2 adds it to
  the Stutter test. Quest = trade request "Supplies for Carsium" (player); v0.88.3 times every quest step + world paths.
- Food search ~185 ms in ClosestThing_Global (not vanilla for wild animals; hooks listed: VEF prefix on
  JobGiver_GetFood.TryGiveJob, goblin prefix on TryFindBestFoodSourceFor and postfix on BestFoodSourceOnMap — the
  postfix returns at once for non-tool-users). Colonist work search ~260 ms in ClosestThing_Global. Light-tick job
  tracker 185-390 ms (timers inside light ticks don't record). v0.88.2 logs the caller chain of slow global searches.
- 15:18:43: 4.5 s frame, 0 ticks, 831 MB allocated: most likely the save on quitting.

## Results: v0.88.0 Stutter test (14:54-14:55, ~1 min, snow; Weathering removed by the player)
- Path-cost upkeep still slow: 14,954 changed cells 157 ms; 15,138 cells 465 ms → connectivity wipe not the (only)
  cost. v0.88.1 times each path data source + area-change backlog (vanilla never empties AreaSource.areaToDeltas).
- Food search: GenClosest.ClosestThing_Global 150-250 ms inside BestFoodSourceOnMap for wild squirrel/hare/raccoon;
  vanilla never searches globally for wild animals (30 regions) → another mod's hook suspected; v0.88.1 logs hooks.
- Light tick: one Hare job tracker 197 ms (not the food search).

## Results: Stutter test (v0.87.3, 2026-12-08 13:44-13:49, snow; details in claude/stutters-2026-12-08.md)
- 173 hitches ≥150 ms: 74 path-cost upkeep (GatherData 0.17-0.45 s; avg 135 ms per real second!), 50 wild-animal
  food searches (JobGiver_GetFood 0.15-0.47 s), 44 wild animals slow outside every timer (light ticks), 4 other.
- Path searches themselves fine (max 18 ms; ~12 requests per 5 s). No self-check failed.
- v0.88.0: fixed the upkeep (exact, ConnectivityFast); food search and light ticks instrumented.

## Results: Freezes test (v0.87.2, 2026-12-08 13:13-13:26, details in claude/stutters-2026-12-08.md)
- Cleanup after loading: one induced compacting gen-2 during loading (1.33 s, heap 7.1 GB); NO blocking gen-2 in
  11 min of play (gen-2 at 13:26 was background, 35 ms pause); 0.11% paused; gen-1 pauses 11-72 ms. One run only.
- GameComponentTick 0.4-0.6 s spike did not recur (only Breaking News 51 ms once).
- Quest: one GiveQuest_Random 412 ms (quest generation 338 ms, trade stock 282 ms in 3 calls, a new pawn 138 ms);
  "random quest pick" 39 ms (first one seen in play).
- NEW: 32 single wild animals took 200-330 ms in their own tick (no allocation, none on Dec 7). Unknown part.
- NEW: 13:26:07-31 MapPreTick 0.2-1.5 s every ~2 s (PathFinderTick waits for path searches, or GatherData). Player
  quit at 13:26:44. The "no searches went through" warning at 13:26:07 was probably a false alarm (fixed in v0.87.3).
- Comfortable temperature memo self-check failed (Kaleun -39~30 remembered vs 16~26): something changed the range
  within a tick without the hooks it listens to. v0.87.3 logs the caller on the next failure. Default stays on
  (the self-check turns it off per session) until the caller is known; the player may prefer it off.

## Tests the player was asked to run (v0.87.3: Tools tab → Ready-made tests)
1. "Freezes test" button (16 MB, cleanup after loading, diagnostics, storyteller, hitch catcher 200 ms); restart;
load the save and play ~10 min → gc_events.csv (is there still a blocking gen-2 after load?) and hitches.csv
(which component spikes). Then decide the experiment's default and the restart size default (16 MB).
2. "CE battle test" button; restart; fight a big raid (CEPP still installed) → profile_combat.csv.
   v0.93.1 run 18:48-18:58 (~10 min, refuelWake on): 42 hitches in 10 min (v0.92.0: 123 in 2 min). Work-search
   stutters only in the first ~20 s after loading (before tents went to sleep). Food: 12-36 searches / 2 min, 81-102
   ms avg; diet check turns down 14-15%, edible-now 85-86%, only ~25 per search left for the walk check, so the cost
   is now the scan itself (~230-300k food sources: IngestibleNow = IsBurning cell scan first, then growth / leafless /
   snow). ~20 food + ~6 light-tick food stalls. Trader caravan 964 ms (24 pawns, outfits 568 ms); Breaking News 478 ms;
   326 TPS. Built in v0.93.2 (player: go ahead): exact reorder of Plant.IngestibleNow's cheap conditions before
   IsBurning. Result (19:09-19:19, ~10 min): 390 TPS (326); 23 hitches (42); food avg 71-82 ms (81-102), every
   not-edible rejection came from the quick plant tests (IsBurning never needed); ~16 food / light-tick stalls of
   150-440 ms. New lead: pawn generation outfits, TravelerGroup 1190 ms (outfit 986 ms for 5 pawns, ~200 ms each),
   TraderCaravan 964 ms (outfit 568 ms / 24). Built v0.93.3 (player: yes): every PawnApparelGenerator part timed
   in the storyteller profiler. Next run: an arrival (visitors / trader / raid) → storyteller.csv "outfit: ..." rows.
3h. (v0.93.0) Tick "Refuelling waits until fuel appears" (or Balanced); Stutter test 5+ min: settings tooltip
   counters (waiting now / put to wait / skipped / woken / by the wait); colonist work-search hitches vs 3g.
3g. (v0.92.1) Stutter test 5+ min: colonist work-search stutters gone? (v0.92.0: 119 in 2 min, refuel over 9
   ModernTent wood/chemfuel tents); Overview "Refuel: fuel kind checked first" self-checks; food summary "turned
   down by diet" now non-zero (diet check asks the patched WillEat per thing).
3f. (v0.92.0) Stutter test, 5+ min: the 2-min summary splits "turned down by diet / not edible now / left for the
   walk check" and avg ms per search (109 at v0.91.0); the diet self-check line on the Overview; plus 3e.
3e. (v0.91.1) Stutter test again; when colonists stutter (work search), read the log line "Slow whole-map search: …
   work giver: …; list holds: …; slowest … ms on a …" → which work giver's check is slow, then read its code.
   v0.91.0 result: food searches 109 ms avg (nearest-first in 27/34, trims never fired); colonist work-search storm
   (~85 hitches, 180-490 ms, whole-map search over 11 things, region searches + CanReserve inside); 292 TPS.
   v0.91.1 run 18:09-18:10 (~1.5 min, too short): no work storm yet (it began ~2.5 min in before); 11 food-search
   hitches of 215-395 ms; Rimefeller map component 175 ms once; 347 TPS. Built in v0.92.0 (player: yes): exact
   "species never eats this" check (WillEat(def), cached per def per search) before CanReach in the starving
   search; the game's GlobalValidator runs CanReach first, then the food check (WillEat is its 3rd condition).
3d. (v0.91.0) Stutter test in winter with "Also share where food was found" ticked: 2-minute summaries
   (avg ms per search vs 73 ms; nearest-first searches; found near a mate's spot) and animal hitches.
3c. (v0.90.0) Stutter test in winter with "Share it with herd-mates" ticked (herds on): count the 2-minute log
   summaries (searches, skipped thanks to a herd-mate) and the food-search hitches vs the 17:04 run.
3b. (v0.89.0) Stutter test in winter: the food-search stalls should shrink (exact) or mostly vanish (trim, if
   Balanced is applied or the option ticked); log "Slow whole-map search" lines and the Speed-tab counters.
3a. (v0.88.2) "Stutter test" (now with the storyteller profiler) again in snow, 10+ min (the area backlog may grow with play time); read the
   startup log line "Food search / path upkeep, other mods' hooks". Was: (v0.88.0) "Stutter test" again in snow → is GatherData gone from hitches.csv (and gatherMsPerSec in stats.csv
   down from ~135)? Which part of the food search is slow? What is slow in light ticks?
3. (v0.87.3) "Stutter test" button; restart; load the save and play until the animal stutters / map stalls return →
   hitches.csv names the pawn part (e.g. a job giver) and the map step; slow_paths.csv and stats.csv for paths.
   Note: it turns off the Freezes-test profilers but leaves the memory options as they are.
1b. Freezes test once more to confirm "no blocking gen-2 after load" (one run so far), then the player decides
   the default of the cleanup-after-loading experiment and the restart size (16 MB).

## Older test plans (v0.85.0)
Restart so v0.85.1 loads, then a 16 MB run of ~10 min (long enough for a full cleanup); optionally an 8 MB run (added in v0.85.1 at the player's question: is the vanilla-like size better?), both with
Diagnostics, Speed log, hitch catcher 200 ms and the Storyteller profiler on → gc_events.csv, storyteller.csv.

## Earlier test plan (v0.84.0)
Restart the game fully between sessions. Claude reads the files from the device afterwards.
1. **Quest freezes:** Storyteller profiler on (Tools tab); play until a quest or raid arrives → storyteller.csv,
   storyteller_totals.csv. Also look at the Overview self-check lines of the v0.84 items.
2. **GC sizes:** restart option at 16 MB, ~10 min; then 32 MB, ~10 min; optional run with it off. Diagnostics,
   Speed log, hitch catcher 200 ms → diag.csv, speed.csv, hitches.csv.
3. **CE battle:** only the "turrets and combat" profiler, CEPP still installed, a large raid → profile_combat.csv.

## Decisions waiting on data
- Quest points clamp (HRWO): only if storyteller data shows repeated failing test runs.
- CE stage 2: which CEPP features to rebuild (`claude/ce-integration.md`); CEPP stays until parity + battle test.
- GC restart option size default (128 now) after test 2.

## Suggested removals (the player's call, from the second review)
PathHeatmap, RateLog, finished profilers (combat? — now reused for CE, stat lookups, plants, detailed pawn timers),
herds/wander jumps/resting loners if Maximum speed isn't used, the stale Docs/roadmap.md (now pointing to spec/).

## Known open problems
- Coventech power-armor work givers 10-17 ms per scan, never find a job.
- New maps ~89-97 s for 1000×1000 (plants 48 s, rock chunks 17 s).
- ~0.9 ms/tick untimed non-pawn ticking things.
- Consolidation: ~85 files, ~17k lines, ~165 settings. The player once paused new features for bloat (ADR-0017).

## Releases
- Published by the player: v0.36.2, v0.46.2, v0.46.6, v0.47.1, v0.48.0 (+ v0.64.x if published).
- Prepared earlier: BigMapPathing-v0.64.2.zip, ModChecker-v1.0.zip. Nothing prepared since; ask before preparing.
