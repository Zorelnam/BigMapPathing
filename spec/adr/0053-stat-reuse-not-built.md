# ADR-0053: Same-tick stat reuse measured, not built

Status: Accepted (2026-12-16, v1.0.13)

## Context
The ideas doc listed "same-tick stat reuse" (WOWGAG, Portable Performance) as possibly the biggest gain, unmeasured. A
plain per-tick cache is a trim, because a stat can change mid-tick (position, carried weight, hediff stage, mod stat
parts). The player asked for a solution. The proposal had two parts:
- an exact version that reuses stats only inside read-only stretches (job choice, drawing and interface);
- an optional per-tick trim with invalidation hooks and per-stat quarantine.

The player OK'd measuring first (v1.0.12: repeat counters in the stat profiler).

## Measurement (end-game colony, 2026-12-16 09:47, session 2)
- All stats: 0.375 ms/tick top-level.
- Repeats (same thing, stat and post-process flag in one tick or frame): 58.5/tick. They cost 0.058 ms/tick at most.
- Repeats that returned a different value: 0.00/tick.
- Repeats inside one job choice: 4/tick. Repeats outside ticks: 7.4/tick.

## Decision
Not built, in either version. The most any reuse could save is ~1.5% of the tick, and it would add hooks on the
busiest method in the game. The repeat counters stay in the stat profiler, so another colony can be checked.

## Consequences
spec/features.md lists it under Rejected with the numbers. Revisit only if the counters show much more on another save.
