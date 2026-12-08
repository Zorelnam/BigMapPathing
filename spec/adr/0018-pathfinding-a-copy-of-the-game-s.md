# ADR-0018: Pathfinding: a copy of the game's path search with a lazy reset; speed-aware estimate

- **Status:** Accepted (v0.1, v0.10)

## Context
The game wipes a full-map grid before every path search; slow animals' searches flood the whole map because the estimate assumes 13 ticks per cell.

## Decision
FastSearch is a line-for-line copy of PathFinderJob.Execute (1.7.5021) with only the grid wipe replaced by a lazy per-node reset (exact; offline equivalence test). The pawn's own speed/terrain is used in the estimate (trim, but on in every preset by the player's acceptance). The copy stands aside if another mod transpiles the original.

## Consequences
A game update that changes PathFinderJob.Execute needs the copy re-synced (game-update watcher flags it).

## References
Source/FastSearch.cs; claude/pathfinding-findings.md
