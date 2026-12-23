# ADR-0100: Every report says what the speed-ups did, and what wiped their memory

- **Status:** Accepted (v1.0.62, 2026-12-23). Tooling, no cost.

## Context
Much of this mod remembers an answer until something changes. If that something happens all the time by itself, nothing is remembered, and nothing looks wrong: no error, no trip of a self-check, only no gain. That happened twice to the work search memory on the player's colony:
- until v1.0.25 every split stack counted as "allowed again";
- until v1.0.62 Project RimFactory's drones got their allowed area again once a second.

Our own test said 55% fewer looks, because the made-up colony has no drones. The numbers that would have shown it were only on the Tools tab, where nobody looks during a test.

## Decision
- The status lines of the Tools tab (`BigMapPathingMod.StatusLines`) go into every test summary (test_*.txt, "What the speed-ups did"): looks left out, buildings and bills asleep, drone stations' waits, world, people and colonist bar drawn again.
- The counts run since the game program was started and are never set back. The headline says so and gives the ticks since the colony was loaded and since the test began (v1.0.63), so they can be read as rates. They count looks, not time: a look that costs 2 ms counts as much as one of 37 us (`work_givers.csv` has the time).
- A memory that orders wipe counts them by kind (`WorkSkip.Counts`: designations, blueprints, bills, research, things allowed, zones, painted areas, colonists' areas, settings).
- Before hooking an event that resets something: who fires it by itself, in the game and in the active mods? Compare with the old value; look at whose it is.
- A test of a feature for another mod repeats what that mod really does around our hook (its calls in their order), not only the one method we hook.

## Consequences
- After a test day the first thing to read is whether the memories held.
- `starttest` makes all status lines once, so an error in one can't cost a summary.

## References
Source/Mod.cs (StatusLines), Source/TestRunner.cs (WriteSummary), Source/WorkSkip.cs, spec/audit-2026-12-23-v1061/VERDICTS.md
