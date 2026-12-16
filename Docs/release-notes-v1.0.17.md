# Big Map Pathing 1.0.17

This release brings everything since 1.0.2. Its focus is big end-game colonies on smaller maps. It was measured on a 325×325 colony with 14 colonists and about 164 mods. On that colony, the second test session ran at 247-249 TPS, where earlier builds ran at 136-162; random in-game events change each run, so take that as a guide. It requires Harmony; load it right after Harmony. Saves are untouched, as before.

## New speed-ups (exact: same results as the game, on by default)
- **Stack merging:** colonists only look at stacks that could actually merge, including items whose mods give them their own stacking rules. Each search went from 1.46 to about 0.14 ms.
- **Mood total:** a colonist's mood is added up with each thought worked out once, not once per group of thoughts. The result is the same to the last bit, about 4 times faster.
- **Pawns held in containers:** asking a map for all its pawns made the game walk every container on the map each time (about 3 ms on a big colony). Some mods ask for every colonist on a regular basis. Now the walk is repeated only after something actually goes into or out of a container. On the test colony this cost went from 0.28-0.43 to about 0.01 ms per tick. It also fixes a stutter of about 100 ms every 1000 ticks from a Kindred goodwill rule. Trade ships arriving or leaving count as a change too (found in the 1.0.17 review).

## Compatibility tab
- **Combat Extended: "Loadout check once per job choice"** (on automatically with CE). CE's "update my loadout" check costs about 1.8 ms and was scored about twice every time a colonist chose a job; it is now scored once per choice.

## Options
- **Steady frame rate:** you can now pick 15 or 20 FPS, next to 30 and 60. Drawing a frame takes a fixed amount of time, so fewer frames leave more time for ticks. The estimate is about +7% TPS at 20 FPS and about +20% at 15 FPS, against 30.
- **Portrait redraw limit:** now also covers the red flash when a pawn is hit. During a fight, flashing portraits are redrawn at most 4 times a second, plus once when the flash ends.
- **Grouped colonist bar:** the mood bar colors no longer recompute a stat every frame (up to one second late, only in color).

## Fixes
- **"Required clothes for new pawns: narrowed first"** could switch itself off during play. Clothing requirements whose tag check rolls a random number are now left to the game.
- **Memory when leaving a game:** parts of the old map were kept in memory until the next game used the same code. They are now cleared with the game's own clean-up (1.0.3).

## Tools for testing (dev mode)
- **Tests menu: "Choose the colony to copy as BMP-endgame"** and **"Where the time goes on your own colony"** run the usual profiler sessions on a copy of your own save. Your save and your autosaves are never touched.
- New profiler timers for goodwill rules, Combat Extended bullet hits, the wealth recount and container walks. The stat profiler now also counts repeated stat lookups.

## Measured and left out
Each of these was measured on the end-game colony and costs too little to be worth a change, or is real game work. The list with numbers is in spec/features.md.
- Same-tick stat reuse.
- Faster power-net sums.
- Faster faction relation lookups.
- Remembering the market value recipe scan.
- More corpse-hauling work.
- Combat Extended bullet collisions (the time is bullets hitting things).

## Not tested in game
Every piece checks itself against the game's own code now and then. The 1.0.13 and 1.0.14 changes were confirmed in the colony tests (thousands of self-checks passed). The 1.0.15-1.0.17 changes have not run in a test yet. 1.0.17 is a code review of everything since 1.0.3, done in three passes, with one fix (trade ships, above).
