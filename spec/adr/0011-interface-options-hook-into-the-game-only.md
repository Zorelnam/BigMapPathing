# ADR-0011: Interface options hook into the game only while switched on

- **Status:** Accepted (v0.67 spread redraws, v0.81 all interface options)

## Context
Interface options sit on calls made thousands of times per frame; an installed-but-off hook still costs a call.

## Decision
UiHooks.Sync installs/removes each interface option's hooks (ids gabri.bigmappathing.ui.*) when the setting changes, from Register, the settings window and presets. A failing option isn't retried.

## Consequences
New interface options follow the same Sync pattern.

## References
Source/UiHooks.cs; CHANGELOG v0.81
