# ADR-0020: Error discipline and bug rules

- **Status:** Accepted (v0.36 bug finder onward)

## Context
A crash in a speed-up breaks the player's game; several bug classes recurred (map/thing ids reused between saves, clock going backwards on load, allocations in hot patches, re-entrancy).

## Decision
Every replacing prefix checks __runOriginal and falls back to the game's code on exceptions. Tools/bugcheck.py enforces rules R1-R7 (ids keyed across saves, tick-age checks, __args, missing __runOriginal, __originalMethod, statics cleared on re-entry, string hashes); deliberate exceptions carry '// bugcheck: ok Rn reason'. Run it before every release.

## Consequences
Docs/bug-finder.md explains the rules.

## References
Tools/bugcheck.py
