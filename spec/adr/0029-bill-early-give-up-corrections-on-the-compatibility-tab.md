# ADR-0029: Bill early give-up corrections for other mods' bill searches go on the Compatibility tab

- **Status:** Accepted (v0.94.5, 2026-12-09, player's choice)

## Context
"Bills: fail at once when ingredients don't exist" (billFastFail, exact) counts the ingredients that exist before the
game's search: on the workbench's map only, and within the bill's radius in a straight line. Two mods change what the
game's search can use: Vehicle Map Framework (ingredients on another map: a vehicle's interior or the map outside)
and True Levels (the radius measured with the levels stacked, and a per-bill choice to use other floors). Our count
could then be too low and give up on a bill the game would do, until the self-check (every 50th give-up) turns the
speed-up off for the session. The general alternative, standing aside whenever another mod hooks the ingredient
search, would reverse the v0.79.3 decision (bill speed-ups stay on alongside Fortified, Mend, Goblins). The player
chose a compatibility patch instead.

## Decision
- Two Compatibility-tab entries (Auto per ADR-0026): `compatBillsIgnoreRadius` (needs TrueLevels.Mod) leaves the
  radius out of the fail-fast count; `compatBillsAllMaps` (needs OELS.VehicleMapFramework) counts every map in
  Find.Maps. Both only widen the count, so the early give-up happens less often and never wrongly.
- The list-search trim (Maximum) can't widen the same way (it picks candidates for the game), so under the same
  entries it leaves the bill to the game: radius-limited bills (True Levels), or while there are 2+ maps (VMF).
- The storage-first trim's count is unchanged (a low count there only sends the search outside, as the game would).
- The v0.79.3 decision stands for other mods.

## Consequences
With either mod active, bills keep the early give-up when ingredients truly don't exist anywhere. With VMF and several
maps, the count includes maps unrelated to the bench (fewer early give-ups; still exact). As Above So Below II
doesn't hook the bill search, so it needs neither.

## References
Source/BillScan.cs (Exists, ListSearch), Source/CompatAuto.cs, spec/findings.md, ADR-0026, ADR-0016, CHANGELOG v0.94.5
