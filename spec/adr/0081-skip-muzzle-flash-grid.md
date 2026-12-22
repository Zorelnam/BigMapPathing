# ADR-0081: The muzzle-flash grid is really skipped, and old firing spots stay dark after a load

- **Status:** Accepted (player, 2026-12-22; v1.0.51). Amends the "loading gives the same result" part of ADR-0002.

## Context
"Skip empty mod grids" (v0.28) covers three grids, but the Combat Extended muzzle-flash one was never skipped: its record type is nested in `LightingTracker`, was looked up under a wrong name, and the block was left without a warning (review CE-1). Making it work changes one thing: CE never clears faded flashes and, on load, sets the date of every cell with a strength to "now", so all old firing spots light up for 500 ticks after each load.

## Decision
Take the type from the `muzzle_grid` field, and warn when it doesn't fit. The grid is left out when no flash is younger than 500 ticks; old firing spots then don't light up after a load. The player was told this and said yes. With a recent flash the whole grid is saved as CE does it.

## Consequences
About 0.08 s less per save at 325x325 (scaled from 793 ms at 1000x1000, not measured). `Tests/savetrimtest` runs the built mod's check against the installed CombatExtended.dll. The danger grid keeps its condition (CE-S3 not built).

## References
spec/audit-2026-12-22/ce-hooks.md, VERDICTS-ce.md; ADR-0002
