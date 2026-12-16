# ADR-0056: Ideas measured on the end-game colony and dropped

Status: Accepted (2026-12-16; player: "add a note to the rejected ideas saying why")

## Context
The ideas doc (Docs "Big Map Pathing: performance ideas from other mods", project doc claude/perf-ideas-ranking-2026-12-15.md)
listed several ideas as "measure first". The end-game colony runs of 2026-12-15/16 measured them.

## Decision
These ideas are not built, because each costs too little to be worth a hook or is real game work:

| Idea | Measured | Why dropped |
|---|---|---|
| Power nets: skip the output sum when nothing changed | 0.022-0.025 ms/tick | ~0.5% of the tick; solar/wind change constantly; exactness needs the same addition order |
| Faction relations looked up directly | 0.002 ms/tick (8.5 calls/tick, 0.3 us) | too small |
| Resource counter "nothing changed" skip | ~2.5 us/tick average | too small, and not exact |
| Market value recipe scan per item type | ~0.01 ms/tick (3.8 us per call) | too small; the wealth recount's cost is elsewhere |
| More corpse-hauling work | ~0.024 ms/tick | too small after the one-class list |
| CE bullet collision speed-up | ~130 us per call during fights | no other hooks; the time is bullet hits (damage, deaths), real work |

## Consequences
spec/features.md lists them under "Rejected or deferred ideas" with these numbers. They come back only if a new save
measures much higher (the profilers that measured them stay).
