# ADR-0027: Refuelling waits until fuel appears (trim, like bills)

- **Status:** Accepted (v0.93, 2026-12-08, player's request)

## Context
The 2026-12-08 v0.92.0 test: 119 of 123 stutters were colonists' work searches spending 160-495 ms in the refuel
work giver: 9 tents (Camping Tent, wood or chemfuel) wanted fuel, none was usable, and every colonist's every work
search repeated the fuel search for each tent. v0.92.1 made each search cheaper (exact: fuel kind first). The player
asked for a limit on how often it can run, "the same thing we did for workbench bills" (bills wake up when
ingredients appear, ADR-free v0.55 trim).

## Decision
- New trim `refuelWake` (off by default; on in Balanced and Maximum, per ADR-0001) with `refuelWakeTicks` (default
  2500, 250-10000).
- A refuelable building whose fuel search (FindBestFuel / FindAllFuel) came back empty inside CanRefuel sleeps: for
  automatic (not forced) checks CanRefuel answers false at once.
- It wakes on: fuel its filter allows appearing on its map (ListerThings.Add, a stack growing), such fuel being
  unforbidden, any zone cell change or allowed-area change, the player selecting it, an ordered (forced) refuel,
  the wait running out, the setting being switched off, or a game change. Nothing is saved.
- Per building, not per colonist: a colonist with a different allowed area waits too (accepted for a trim).

## Consequences
Fuel that becomes usable without any of those events (a reservation ends, a door opens) is noticed when the wait is
up. Combined with FuelSearchFast (exact), an empty search is the same with or without it.

## References
Source/RefuelWake.cs, spec/overlaps.md, CHANGELOG v0.93.0
