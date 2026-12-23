# ADR-0020: Error discipline and bug rules

- **Status:** Accepted (v0.36 bug finder onward)

## Context
A crash in a speed-up breaks the player's game; several bug classes recurred (map/thing ids reused between saves, clock going backwards on load, allocations in hot patches, re-entrancy).

## Decision
Every replacing prefix checks __runOriginal and falls back to the game's code on exceptions. Tools/bugcheck.py enforces rules R1-R10 (ids keyed across saves, tick-age checks, __args, missing __runOriginal, __originalMethod, statics cleared on re-entry, string hashes; R8 since v0.89.1: static game-object references must be listed in GameReset.Fields, which empties them when the game is left; R9 since v1.0.33: a prefix that replaces the game's answer contains its own errors, ADR-0067; R10 since v1.0.61: methods that rewrite code never throw, they stand aside); deliberate exceptions carry '// bugcheck: ok Rn reason'. Run it before every release.

## Consequences
Docs/bug-finder.md explains the rules.

## References
Tools/bugcheck.py
