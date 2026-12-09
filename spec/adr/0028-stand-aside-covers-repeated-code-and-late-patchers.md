# ADR-0028: Stand-aside checks cover code we repeat, and run again at game start

- **Status:** Accepted (v0.94.4, 2026-12-09, player's request to check True Levels and As Above So Below II)

## Context
After the Vehicle Map Framework report (v0.94.3), the player asked to check two multi-level mods. Both put every
level on one map. Neither touches reservations, but:
- True Levels rewrites code that two of our exact speed-ups repeat instead of calling: the distance step inside
  GenClosest.ClosestThing_Global (a compiler-made local function, so our checks on ClosestThing_Global itself never
  saw it) and the game's region walk (RegionTraverser). Our nearest-first food search and our replayed plant-spawn
  walks would have skipped True Levels' change without a word (self-checks would only catch it after a mismatch).
- As Above So Below II patches from a [StaticConstructorOnStartup] class. The game runs those after the
  ExecuteWhenFinished actions queued by mod constructors, so every one-time "does another mod change this?" check
  we queue from our constructor runs before it has patched.
- WanderJump (trim) skips Pawn_PathFollower.StartPath, where As Above So Below II reroutes trips between levels.

## Decision
- The standing rule "stand aside when another mod changes the same code" also covers code we **repeat** rather
  than call, and the compiler-made helpers (local functions, lambdas) of a method: Rewrites.NearestList (any other
  mod's prefix or transpiler on ClosestThing_Global's helpers, or a transpiler on it), Rewrites.RegionWalk (on any
  RegionTraverser method or its nested walker), Rewrites.StartPath (on StartPath).
- Every one-time stand-aside check that can safely run twice is registered in LateChecks and runs again at the first
  Game.FinalizeInit of the session. A late check only turns a speed-up off, never on, and only logs when something
  changed. Checks that decide at patch time (SmallFast, GroundFast, QuestPickFast) get a late check that flips the
  flag their hooks already read.
- WanderJump also leaves trips over 40 cells to the game (a wander trip is short; a far one isn't a straight walk).

## Consequences
With True Levels the starving-animal nearest-first order and the plant-spawn walk replay are off (the game's own
code, with True Levels' change, runs); everything else is unchanged. With As Above So Below II, wander jumps are off.
A mod that patches only after the first game has started is still missed by the load-time checks (ReservationIndex
re-checks every 10 s; FastGas, NearThings, DrawFast decide at first use).

## Amendment (v0.94.6)
Vehicle Framework's SmashTools library adds drawing transpilers mid-game (when an extra camera view opens), after
even the game-start re-check. NearThings and DrawFast now re-run their other-mod checks every 10 s while on (only
turning off), like ReservationIndex.

## References
Source/LateChecks.cs, Source/Rewrites.cs, spec/findings.md (load order, levels mods), spec/overlaps.md,
claude.ai project doc claude/levels-mods-2026-12-09.md, CHANGELOG v0.94.4
