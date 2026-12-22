# ADR-0091: Four fixed costs taken out: idle CE turrets, plant sway, ice pass, "does the colony have this building"

- **Status:** Accepted (v1.0.58, 2026-12-22). Found on the test day of v1.0.57; the player asked to look at the data and wants everything built that is worth it.

## Context
On the player's colony (325x325, Maximum speed) a quiet tick takes about 2.2 ms. Four things cost the same in every tick, whatever happens on the map:
1. **78 Combat Extended turrets**, 0.209 ms per tick. The search was already held to a 15-tick beat (`ceTurretIdleBeat`), but CE runs its whole decision on every tick: the loaded projectile looked up twice, roof, magazine, search, reset.
   0.128 ms of it is that decision for turrets with nothing to do.
2. **Plant sway.** `WindManagerTick` hands one number to every plant material there is on every tick (about 4,000 with the player's plant mods, estimated from the time). Our option "recalculate every N ticks" skipped that and pushed it once
   per frame instead, still to all of them: about 0.29 ms per frame, and it made the wind itself coarser for no gain (working it out costs next to nothing).
3. **Our own ice pass** (`FastIce`) looked at 1024 cells per tick for the candidate list, sized for 1000x1000. On 325x325 that is a full pass every 103 ticks: 0.018 ms per tick, more than the game's own code there.
4. **`ListerBuildings.ColonistsHaveBuilding(def)`** walks all colony buildings: 1.8 calls per tick of 15.6 us, from mods.

## Decision
1. `CeTurretStart` (part of `ceTurretIdleBeat`, trim): off the beat the whole decision is skipped, but only for a turret with no target, no forced or world target and no warm-up running, whose search would be answered
   "no target" anyway, and only for CE's own class: point defence and turrets of other mods with a search of their own decide on every tick. Then nothing the decision does can change anything, except that a manned turret somebody just unloaded asks for
   ammo up to 14 ticks later. Stands aside when another mod patches the method.
2. `fastWind` (exact, on by default) replaces `windInterval` (trim). The game works out wind and sway on every tick; while it does, its list of plant materials is an empty one. Once per frame the last value goes to the plant materials some map
   section was built with (`LayerSubMesh.FinalizeMesh` is the only place that makes a map mesh drawable), and on every 60th frame to all of them, for plants drawn another way (a tree being carried). Switched on in a running game: always all.
3. The pass covers the map in about 1000 ticks at any size.
4. `fastHaveBuilding` (exact, on by default, self-checked): the answer is kept until the list's own change counter moves.

## Consequences
Estimated 8% more TPS in quiet play together; **measured on v1.0.58: about 6%** (370 -> 392 TPS over the same game ticks; turrets 0.211 -> 0.111 ms per tick, wind 0.032 -> 0.002, building question 0.027 -> 0.002, ice pass 0.018 -> 0.005). Tests/patchtest runs all four hooks on the game's and CE's real code: same answers 200,000 times, same sway after 3,000 frames with 80 instead of 3,700 values
set per frame, and the right turrets skipped.

## References
Source/TurretIdle.cs, MapTrims.cs, FastIce.cs, SmallFast.cs; ADR-0068 (trims hooked only while on); spec/findings.md 2026-12-22 evening
