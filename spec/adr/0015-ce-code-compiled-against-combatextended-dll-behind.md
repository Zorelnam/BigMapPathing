# ADR-0015: CE code compiled against CombatExtended.dll behind a gate; no hooks on inlinable getters

- **Status:** Accepted (v0.84)

## Context
Reflection-only CE patches get verbose for real logic. A compile-time reference is fine if no CE type is touched without CE. Separately: tiny getters (field reads) can be inlined by the JIT into callers, so a Harmony patch on them isn't a reliable hook.

## Decision
build.sh references CombatExtended.dll; CE-typed code lives in CeFast and is reached only through CeCompat (Loaded check + NoInlining). Prefixes on CE code fall back to CE on any error. Features that need to intercept tiny getters (CEPP's lazy inventory) are not built unless an exact approach without them is found.

## Consequences
Re-stage CombatExtended.dll after CE updates; if a CE update breaks a member, the speed-up turns off with a log line.

## References
Source/CeCompat.cs, Source/CeFast.cs
