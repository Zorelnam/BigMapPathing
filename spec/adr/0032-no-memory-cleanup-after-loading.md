# ADR-0032: No forced memory cleanup after loading

- **Status:** Accepted (v0.96.2, 2026-12-09, player's decision: "if it does nothing just go ahead and get rid of it")
- **Amends:** ADR-0009 (memory options)

## Context
v0.86 added an experiment (`gcCleanAfterLoad`, off by default, switched on by the Freezes test preset): one full,
compacting garbage collection right when a save finishes loading, hoping to move the blocking full collection that came
a few minutes into play (~1.2-1.3 s) into the loading screen.

## Evidence (test day 2026-12-09, gc_events.csv, fresh 1000×1000 colony, ~9.6 GB heap)
- The forced cleanup took 1,545 ms during loading (plus a 1,364 ms blocking full collection just before it).
- A blocking full collection of 1,051 ms still happened 20 s into play.

## Decision
Removed: the setting, the FinalizeInit postfix and the Freezes preset step. The GC restart option (ADR-0009) stays.

## Consequences
Loading is ~1.5 s shorter when it was on. The in-play full collection is unchanged (it happened either way). Don't
rebuild without a new reason (features.md "Rejected").
