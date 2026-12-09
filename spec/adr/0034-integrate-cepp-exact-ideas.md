# ADR-0034: Build our own versions of the CE Performance Patch's exact ideas, so it can be removed

- **Status:** Accepted (v0.97.0, 2026-12-09, player: "I want to get rid of the CE patch together but I want you to
  integrate its good aspects into your mod")
- **Related:** ADR-0014 (keep CEPP installed until our version is measured), ADR-0026 (Compatibility tab switches itself),
  ADR-0001 (exact on, trims off), rules.md (ideas from other mods, never their code)

## Context
Test day 2 (2026-12-09) ran the same CE battle with and without the CE Performance Patch (wowgag.ceperformancepatch):
CE combat 0.287 ms/tick with it, 0.716 without. Per call without vs with: ProjectileCE.Tick 155 vs 55 µs,
CheckForCollisionBetween 147 vs 47, TryCollideWith 216 vs 49, RayCastSuppression 25 vs 8, AddSuppression 84 vs 38,
cover search 544 vs 167. The player wants CEPP gone and its good parts in this mod.

CE's LightingTracker wipes two whole-map float arrays (cover height, ground light; 1,000,000 cells each on
1000×1000) on the first lookup of every tick: ~8 MB written per combat tick. The projectile collision checks
(ProjectileCE lines 1156, 1724) call HighestCoverAt, so the first bullet of each tick pays the wipe; that fits the
~100 µs per-call difference above.

## Decision
1. Take CEPP's exact ideas one at a time, our own code, on the Compatibility tab (CompatAuto: needs CE, conflicts
   with CEPP so they switch off while it's active), each self-checked and standing aside if another mod patches the
   same CE code or CE's code no longer looks the way it was checked against.
2. v0.97.0, first two:
   - **Cover and light lookups without the whole-map wipe** (CeLighting): the cells filled since the last wipe are
     written down, a new tick puts back only those; every other cell is already -1, so the array is exactly what CE's
     wipe leaves, and CE's own lookup then runs unchanged. Before taking over (and after any time we were off or a
     call came from another thread) CE's full wipe is done once. Offline test: 4,000,000 random lookups with ticks,
     on/off switches and re-primes, identical answers to CE's code; a deliberately broken version fails within 202.
   - **Suppression along a bullet's path without a new set each time** (CeSuppression): CE's
     `PawnsNearSegment(...).Except(PawnsInRange(...))` builds a new HashSet per bullet per tick; ours reuses one set,
     fills it from CE's own PawnsInRange, walks CE's own PawnsNearSegment in order and suppresses each pawn the set
     didn't have (what Except does). Only when CE's method makes exactly the calls we replicate with one radius.
3. Trims from CEPP (LOS cache, scan cooldown, target hold, cover reuse, fragment scale, ...) are not copied now;
   if ever, as trims, off by default.
4. CEPP stays installed until the test day shows our set matches it (ADR-0014). The test day already compares:
   BattleFirst runs with CEPP (ours off), BattleRepeat without CEPP (ours on).

## Not pursued
Outfit generation for arriving pawns: already done in v0.26 and v0.94 (player: touching it again "might not be useful").

## Consequences
Raider target choice (JobGiver_AIFightEnemy.TryGiveJob, 3-4 ms per call but ~0.003 calls/tick, so ~0.01 ms/tick on
average: a spike, not a steady cost) gets timers for its parts (UpdateEnemyTarget, TryFindShootingPosition,
CastPositionFinder.TryFindCastPosition/EvaluateCell/CastPositionPreference, CoverUtility.CalculateOverallBlockChance,
GetShootingTargetScore and CE's hooks on it, the two lighting lookups) before anything there is changed.
