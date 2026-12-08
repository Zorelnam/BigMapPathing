# Open items (update every release)

_Last updated: v0.84.1 (2026-12-08)._

## Tests the player was asked to run (v0.84.0)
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
