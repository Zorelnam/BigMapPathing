# ADR-0005: Profilers and logs off by default and not installed while off

- **Status:** Accepted (v0.14.1-v0.14.2, v0.67)

## Context
Timers cost speed (all profilers together ~40%) and garbage (__originalMethod ~96 B per call). Hooks left installed while off still cost a call.

## Decision
Every profiler and log is off by default and is only patched in when switched on (most need a restart; on-demand ones use Sync with their own Harmony id). Profiler presets switch everything off first, then on for one problem. Timers pass an int id (Stubs) instead of __originalMethod.

## Consequences
Measurements must say which profilers were on. Bug rule R5 enforces the id rule.

## References
CHANGELOG v0.14.1, v0.14.2, v0.35, v0.66, v0.67
