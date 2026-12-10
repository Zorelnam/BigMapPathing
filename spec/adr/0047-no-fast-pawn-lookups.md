# ADR-0047: Fast pawn lookups (hediff/gene/skill/need index tables) not built: measured too small

- **Status:** Accepted (2026-12-10, by the decision rule the player approved in spec/plan-fast-lookups.md)

## Context
RimTurbo v1.3.0 replaces the list walks in HediffSet / Pawn_GeneTracker / Pawn_SkillTracker / Pawn_NeedsTracker
lookups with Def-indexed tables. Plan step 1 (LookupCounter, v1.0.0) counted them in a "where the time goes" run
(2026-12-10 12:47-12:59, BMP-test-base, 88,057 ticks):

| Method | calls/tick | entries walked per call | avg / max list | est. ms/tick |
|---|---|---|---|---|
| HediffSet.HasHediff(def, visible) | 1,210 (979 animals) | 0.6 | 0.6 / 34 | 0.0008 |
| Pawn_GeneTracker.HasActiveGene | 464 (456 colonists) | 2.2 | 2.2 / 38 | 0.0011 |
| HediffSet.GetFirstHediffOfDef | 259 | 1.6 | 1.6 / 34 | 0.0005 |
| Pawn_NeedsTracker.TryGetNeed(def, out) | 9 | 10.0 | 10.2 / 13 | 0.0001 |
| others (GetGene, GetSkill, TryGetHediff, ...) | < 7 each | | | ~0 |

Walking one entry costs 1.10 ns on the player's PC (calibrated in game). Total: **0.0025 ms per tick**, 20× under the
0.05 ms/tick bar. Lists are short: most pawns (and most animals, which ask most) have 0-2 conditions and ~2 genes.
Even late-game lists 10× longer would stay under the bar. Off-main-thread calls: HasActiveGene 75/tick, HasHediff
36/tick (stat/path threads). Callers: PawnUtility.GetPosture, GenHostility.HostileTo, collision checks, Kindred map
components; HasActiveGene from Thought.MoodOffset and the Goblin mod.

## Decision
Don't build step 2. LookupCounter stays as a profiler (off by default, on in Low TPS) so the numbers can be rechecked
on a late-game save. Reopen only if a save shows ≥ 0.05 ms/tick.
