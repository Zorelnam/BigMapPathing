# Open items (update every release)

_Last updated: v0.87.2 (2026-12-08)._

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

## Tests the player was asked to run (v0.87.2: Tools tab → Ready-made tests)
1. "Freezes test" button (16 MB, cleanup after loading, diagnostics, storyteller, hitch catcher 200 ms); restart;
load the save and play ~10 min → gc_events.csv (is there still a blocking gen-2 after load?) and hitches.csv
(which component spikes). Then decide the experiment's default and the restart size default (16 MB).
2. "CE battle test" button; restart; fight a big raid (CEPP still installed) → profile_combat.csv.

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
