# ADR-0001: Exact speed-ups versus trims, labelled and defaulted differently

- **Status:** Accepted (v0.1-v0.61, restated v0.81)

## Context
Some speed-ups give the same results as the game (only faster); others change timing or detail (light ticks, coarser weather, work memory). The player wants maximum TPS but must be able to trust the default game.

## Decision
Every option is classified and its section title says so: **exact** (same results), **trim** (timing/detail changes), **experimental**, interface option, profiler. Exact speed-ups are on by default; trims, experiments and interface options are off by default and come with the Balanced / Maximum speed presets. Options that make an equally valid choice differently (unordered spawned list, outfit picks, quest pick) are labelled as such in their tooltip (ADR-0013).

## Consequences
New features must state their class in the tooltip and in spec/features.md. A trim never goes on by default without the player saying so. Some trims are on in every preset by the player's acceptance (speed/terrain-aware path estimate, idle ideologies, early mothballing).

## References
CHANGELOG v0.42.1, v0.61.1, v0.80 (honest labels), v0.81
