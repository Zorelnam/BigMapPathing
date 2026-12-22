# Combat Extended hooks (v1.0.50): verdicts

Checked against the installed CombatExtended.dll (file dated 6 Dec 2026) and the player's logs.

| ID | Verdict | What was done / why |
|---|---|---|
| CE-1 | **Right, confirmed twice** | `MuzzleRecord` is a private struct nested in `LightingTracker`, so `TypeByName` finds nothing and the block is skipped silently. All 45 logs that have the line say "2 grids watched" with CE and Vanilla Gravship Expanded loaded (3 expected). **Not fixed yet: waits for the player (CE-2, rule 4).** Fix: take the type from the `muzzle_grid` field, and warn when CE is loaded but a type is missing. |
| CE-2 | **Right** | `MuzzleRecord.ExposeData` sets `createdAt` to now for every cell with a strength, on load. With the skip, old firing spots no longer glow for 500 ticks after a load. Touches what a load does: the player decides. |
| CE-S1 | Right, not worth it at 325x325 | About 0.1 s per load by the review's model. Measure first if the player goes back to 1000x1000. |
| CE-S2 | Right in the code, not built | `ApplySuppression` asks AverageSharpArmor (no cached value) per bullet, pawn and tick, before `CanReactToSuppression`. Needs a timer in the next battle test. |
| CE-S3 | Right, not built | `ExposeData` never assigns the loaded list. Dropping the condition gains ~25 ms at 325x325, only when saving during a fight, and would rest on a CE mistake. |
| CE-S4 | Agreed: leave | Below the bar. |
| BUG-3 | Closed | Matches our own reading of CE's `Tick`. |
