# Open items (update every release)

_Last updated: v0.94.0 (2026-12-08; release v0.93.4 prepared, v0.94.0 deployed after it). Rewritten 2026-12-08: the
per-run result history moved to the project docs (claude/stutters-2026-12-08.md, claude/stutters-2026-12-08-part7.md,
claude/freezes-2026-12-07.md, claude/gc-test-2026-12-08.md); this file keeps only what is open now._

## Where things stand (v0.93.2 run, 2026-12-08 19:09-19:19, winter, Stutter test, refuelWake on)
- Superfast 390 TPS on the test save (134 at 13:45 the same day). 23 hitches ≥150 ms in ~10 min.
- Path-cost upkeep: quiet since v0.88 (ConnectivityFast).
- Colonist work-search storm (refuel, 9 Camping Tent ModernTents taking wood or chemfuel): gone after the first ~20 s
  with FuelSearchFast (exact) + RefuelWake (trim).
- Starving wild animals' whole-map food search (vanilla LeaveIfStarving, forceScanWholeMap): 71-82 ms per search,
  ~16 stalls of 150-440 ms in 10 min (some inside Wildlife LOD light ticks). Diet check 16-18%, quick plant tests
  82-84%, ~25 food sources per search reach the walk check. What's left is going through ~260k food sources.
- Arrivals: TravelerGroup 1190 ms (outfits 986 ms for 5 pawns), TraderCaravan 964 ms (outfits 568 ms for 24): the
  game's own PawnApparelGenerator. v0.93.3 times each part of it.

## Tests the player was asked to run
0. **v0.94.0:** Stutter test with an arrival: storyteller.csv outfit rows vs 986 ms / 5 pawns; Overview lines "Required
   clothes narrowed first" and "all-characters list reused"; hitch rows right after loading: "code compiled on first use".
1. **Outfits (v0.93.3):** Stutter test until visitors / a trader / a raid / a quest group arrive → storyteller.csv
   "outfit: ..." rows name the slow part of PawnApparelGenerator.
2. **Freezes test once more:** confirm "no blocking gen-2 after load" with the cleanup-after-loading experiment (one
   run so far, 13:13-13:26), then the player decides that experiment's default and the restart option size.
3. **CE battle test:** fight a big raid (CEPP still installed) → profile_combat.csv, to decide CE stage 2.
4. **Trade request quest freeze (17.7 s, 15:18):** not measured yet; the storyteller profiler (in the Stutter test)
   times every quest step and world path when one arrives again.

## Decisions waiting on data or on the player
- Cleanup after loading (experiment, off) and the GC restart option size (default 128 MB; 16 MB measured best:
  ~15 ms small cleanups, 0.48% paused): the player's call after test 2.
- Comfortable-temperature memo: its self-check failed once (13:25, Kaleun); default stays on (it turns itself off
  per session) until the caller logged on the next failure is known.
- CE stage 2: which CEPP features to rebuild (`claude/ce-integration.md`); CEPP stays until parity + battle test.
- Quest points clamp (HRWO idea): only if storyteller data shows repeated failing test runs.

- WOWGAG's Performance Patch ideas (`claude/wowgag-ideas-2026-12-08, fasterraidloading-ideas-2026-12-08.md`): v0.94.0 built 1 (required clothes), 2
  (all-characters list) and the JIT time in the hitch log (player: yes). Investigated (same doc): snowfall
  pattern cache = exact, ~0.1-0.25 ms/tick while snowing (estimate) → proposed; snow-triggered Things-layer redraws →
  measure first; construction → vanilla already caches missing materials, no data → not built; empty comp ticks →
  measure first; the rest tiny.

- Faster raid loading (yqy.FastRaidLoading, source shipped, no license → ideas only), `claude/fasterraidloading-ideas-2026-12-08.md`:
  proposed A (profiler rows for spawn/name/relation parts of pawn generation), then B (died-thought removal only for
  pawns that are referenced, exact by index) depending on data. The player's call.

## Known open problems
- Starving animals' food search: 70-80 ms per search remains (see above). Ideas not built: a per-map list of
  edible-now plants kept up to date (not exact without many hooks); trims already exist (no-repeat, herd-mates).
- Arrival freezes in outfit generation (~200 ms per pawn on some groups): unmeasured inside until test 1.
- Breaking News (vel1de.breakingnews) game component 0.4-0.6 s now and then; not ours.
- PathFinderTick 186-216 ms stalls in the first ~20 s after loading with no slow search or upkeep (waiting on jobs).
- Saves take 4.5-5.2 s on the test save (875 MB allocated); quest warnings from removed mods (Isekai) in the log.
- Coventech power-armor work givers 10-17 ms per scan, never find a job.
- New maps ~89-97 s for 1000×1000 (plants 48 s, rock chunks 17 s).
- ~0.9 ms/tick untimed non-pawn ticking things.
- Consolidation: ~94 files, ~18.5k lines, ~177 settings. The player once paused new features for bloat (ADR-0017).

## Suggested removals (the player's call, from the second review)
PathHeatmap, RateLog, finished profilers (stat lookups, plants, detailed pawn timers), herds / wander jumps / resting
loners if Maximum speed isn't used, the stale Docs/roadmap.md (spec/ replaces it).

## Releases
- Published by the player: v0.36.2, v0.46.2, v0.46.6, v0.47.1, v0.48.0, v0.64.1 (and ModChecker v1.0).
- Prepared, not published: v0.64.2 (superseded), **v0.93.4** (BigMapPathing-v0.93.4.zip + release-notes-v0.93.4.md,
  everything since v0.64.1). The player publishes (tag v0.93.4).
