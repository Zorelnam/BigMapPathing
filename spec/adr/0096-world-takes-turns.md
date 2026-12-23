# ADR-0096: The world outside the map takes turns

- **Status:** Accepted (v1.0.60, 2026-12-23, player: "yes, build all five"). `worldTurns`: exact for places, as good as exact for factions; on by default, every preset. The ideology part belongs to the existing trim `idleIdeoSkip`.

## Context
Every tick the game visits every faction, place on the world map and dead person in the world's list. On the end-game colony (22 Dec): 79 factions 0.043-0.048 ms, 256 places (174 of them settlements) 0.047, 565 dead 0.09 together with the awake world pawns, 52 ideologies 0.016 although most of them are
skipped: about 0.2 ms, 10% of a quiet tick. Nearly all of them only count.

## Decision
Source/WorldTurns.cs. The game's loops stay; behind the field they walk stands a call of ours that hands them a shorter list:
- **Places:** `WorldObject.DoTick` counts to 15 and then calls the update. A place is handed over at the tick its own update is due, with its count set to what the game would have there: same tick, same number. Classes or parts with a method of their own for every tick, things that move, and places that hold things that live
  keep every tick; so does everything while the world map is open. Before a save every place gets the count the game would have written.
- **Factions:** each every 15 ticks; its one counter (goodwill drifts after 50 days) moves by 15 then. The player's faction, factions with kidnapped people or a predator after somebody keep every tick.
- **The dead:** the walk only logs errors; every 250 ticks.
- **Ideologies** (IdeoTrims): the loop gets only the living ones, instead of asking each of 52 whether to skip it.
Another mod that hooks the per-tick method of a faction, a place or an ideology switches that part off (looked at again at game start). CopyPins watches the methods whose "does nothing in between" was read.

## Consequences
- Goodwill drift can come up to 14 ticks later or earlier in 50 days; an animal put into a caravan-like place starts ticking up to 14 ticks later. The option's tooltip and Vanilla-safe's say so (v1.0.62).
- Tests/worldtest: 12 made-up worlds through the game's own loops both ways, 7 million updates at the same tick with the same count, saves equal.
- Estimate 4-5% of a quiet tick, not measured in the game yet.

## References
Source/WorldTurns.cs, Source/IdeoTrims.cs, Tests/worldtest, spec/findings.md (23 Dec)
