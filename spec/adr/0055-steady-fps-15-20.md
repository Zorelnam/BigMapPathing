# ADR-0055: Steady frame rate also offers 15 and 20 FPS

Status: Accepted (2026-12-16, v1.0.14; player's request)

## Context
The player runs "Steady frame rate" at 30 FPS. On the end-game colony, drawing took ~12-16 ms of each ~33 ms frame, so
ticks got only what was left. A lower frame rate leaves more of each second for ticks.

## Decision
The steady frame rate choices are now 15, 20, 30 and 60 FPS (`steadyFpsTarget`). Presets keep 30. Nothing in the
simulation changes; only the screen updates less often. The estimate from the colony's numbers is about +7% TPS at
20 FPS and about +20% at 15 FPS, against 30.

## Consequences
At 15 FPS the tick budget per frame can go above vanilla's 45 ms limit (up to the frame length). The adaptive budget
and the smooth camera work the same way.
