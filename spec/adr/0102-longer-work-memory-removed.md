# ADR-0102: "Longer memory while nothing changed" is removed

- **Status:** Accepted (player, 2026-12-23: "yes, if it does nothing go ahead"; v1.0.64)

## Context
Since v0.61 a kind of work whose candidates come straight from one of the game's lists (washing machines, barrels, cave entrances) stayed skipped for up to 1,500 ticks while that list didn't change (`workSkipKeyedTicks`, Maximum speed). Two things have changed since:
- Colonists share "nothing there" for up to 2,500 ticks (v1.0.60, ADR-0097). That covers the same kinds and all others.
- The memory really lasts since v1.0.62, and it showed what this part can't see: work that comes from a change inside a thing (a barrel is ready) or somewhere else (clothes for the washing machine). The audit of v1.0.62 found it for transport pods and portals.

## Measured before removing it
- **What these kinds cost without any memory:** 12-16% of all search time in the test days of 22 Dec (afternoon), 10-13% in vain. More than half of it is one question of Dubs Bad Hygiene, "are there clothes off a corpse for the washing machine" (0.4 ms per look, 8-10% of all search time). **The "0.8-1.0%" first told to the player was wrong:** it counted the game's own kinds only, not those of his mods.
- **What it still saved on top of the sharing** (a copy of `worktest` with eight such kinds without work, v1.0.63's code): with 20 colonists they were looked at in 10.6% of all searches without it and in 10.1% with it; with 30: 9.4 and 9.3; with 12: 15.3 and 13.7; with 5: 65 and 46. So on a colony like the player's half a percent to one percent of what these kinds would cost without any memory: at most 0.0003 ms of a 2.1 ms tick.
- **What it cost:** rare work of these kinds waited 829 ticks at most with it, 529 without (an order every 20,000 ticks), or 1,169 and 495 (every 4,000).
- Without the sharing it would halve the looks at these kinds (32 to 15%). No preset has it without the sharing.

## Decision
Removed: the option, its slider, its place in the Maximum speed preset, and its code (about 45 lines). A settings file from before still has the line; nothing reads it, and the next save of the settings drops it.

## Consequences
- With Maximum speed, somebody who has just looked notices such work after about 600 ticks at the latest, like any other kind (ADR-0097), before up to 1,500.
- With five colonists these kinds are looked at more often than before. Five people search a quarter as often as twenty, so it stays far below what can be measured.
- Not to be built again without a new reason: the list of features has it under "Removed".

## References
Source/WorkSkip.cs, spec/findings.md (23 Dec), ADR-0097, ADR-0101
