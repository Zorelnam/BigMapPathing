# ADR-0023: Combat profiler kept and extended for CE battles

- **Status:** Accepted (v0.84)

## Context
The second review suggested removing the combat profiler as a finished investigation. The CE replacement needs battle data.

## Decision
Keep it; v0.84 adds CE battle roots (projectiles, impacts, shooting, inventory recounts, suppression, cover search, raider target picks, fire, fragments, explosions).

## Consequences
Run it alone for clean data.

## References
Source/CombatProfiler.cs; ADR-0014
