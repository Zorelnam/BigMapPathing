# ADR-0021: Measurement discipline and honest claims

- **Status:** Accepted

## Context
Profilers distort timings; Claude once claimed a feature did nothing without testing it.

## Decision
Judge speed with profilers off or a light preset; for clean data use one profiler scope at a time (roots of another scope block inner timers). Say which settings were on. Never state that something is useless or harmless without a test; say 'unmeasured' instead. Proposed tests come with exact steps for the player.

## Consequences
Reflected in spec/rules.md.

## References
claude/gc-and-allocations.md; ADR-0009
