# ADR-0084: Roof builders keep asking about finished roofs (no filter built)

- **Status:** Rejected idea (player, 2026-12-22: "if its small I think its better to leave it").

## Context
BuildRoofs was the costliest work type of the 22 Dec test day: 484 searches, 0 jobs, 4.7 ms each. The save shows 7,684 build-roof cells, all already roofed; the game asks about each one.

## Decision
Not built. Handing out only unroofed cells would save about 0.015 ms/tick, below the 0.05 bar.

## Consequences
Look again only if BuildRoofs passes the bar. Then it must stand aside for True Levels, whose patch can say yes for a roofed cell; Field Tents and Vanilla Gravship Expanded were read and are fine.

## References
spec/audit-2026-12-22-own/TRACKER.md
