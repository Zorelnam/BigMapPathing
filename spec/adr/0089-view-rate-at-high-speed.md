# ADR-0089: At speed 3 and 4, things in view use the game's off-screen update rate (trim)

- **Status:** Accepted (built with the player's "think about even more", 2026-12-22; v1.0.56). Off by default, on in Balanced and Maximum speed.

## Context
`Thing.TickInterval` (needs, health, skills, mood, components) runs every 15 ticks for things out of view and every 1-5 ticks for things in view, by zoom (GenTicks.GetCameraUpdateRate). In
play on 22 Dec colonists alone made 3.2 of these calls per tick (18 colonists), 0.475 ms/tick with timers on, about a third of it paid per call. The game also works out "in view?" for every
ticking thing on every tick. At speed 3 and 4 the picture shows every 8th to 15th tick, so the finer steps can't be seen.

## Decision
A prefix on GetCameraUpdateRate answers 15 while the speed is 3 or 4 and the game isn't slowed. It is a rate every thing must cope with, because the game uses it whenever the camera looks elsewhere. Classes with a rate of
their own (projectiles, jumping pawns, fire, some mods') don't ask this method and keep it. Hooked only while on (ADR-0068).

## Consequences
Estimate 3-5% of a tick, not measured. Small effects made in TickInterval can look less even at high speed. Speed 1 and 2 unchanged.

## References
Source/SpeedTrims.cs (ViewRate); spec/findings.md 2026-12-22
