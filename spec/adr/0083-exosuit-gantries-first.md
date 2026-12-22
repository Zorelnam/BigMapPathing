# ADR-0083: Exosuit Framework: ask the gantries first (Compatibility tab, exact, Auto)

- **Status:** Accepted (player, 2026-12-22; v1.0.52).

## Context
Six Exosuit work givers return a short list of gantries (`Building_MaintenanceBay`) but also ask for `BuildingArtificial`. `ClosestThingReachable` then first tests every artificial building in up to 30 regions. Measured 22 Dec (10:48 session): 10,370 searches, 0 jobs, 19.9 of 43.2 s of work-search time, ~0.14 ms/tick with timers on.

## Decision
A postfix on `JobGiver_Work.PawnCanUseWorkGiver` asks every gantry on the map with the game's own test (not forbidden, `HasJobOnThing`). None has work: the giver is skipped. One has: the game searches as always, so which gantry wins never changes.
- All gantries by def are asked, not the mod's list: the region walk also meets gantries of other factions.
- A gantry on any other map: the game always searches (Vehicle Map Framework searches across maps).
- `WorkGiver_RepairAtGantry` keeps the job it just made in a field; it is put back after our question when the game will search.
- Installed per giver only if `HasJobOnThing` still opens with "is it a gantry? no: return false", the request, priority and reach settings match, and there is no NonScanJob. Self-check: now and then the game's full search runs too and must find nothing.

## Consequences
Expected 3-4% of a tick on the player's colony (estimate). The repair giver keeps the cost of its own ammo search when a suit needs reloading. Only the read givers are included; Dubs Bad Hygiene's LoadWashing (2.2 s, 0 found) may be the same pattern, not read. `Tests/exosuittest` checks the startup test against the installed DLLs.

## References
spec/findings.md 2026-12-22; ADR-0026, ADR-0006
