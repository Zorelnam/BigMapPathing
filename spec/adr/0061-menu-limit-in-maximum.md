# ADR-0061: The right-click menu limit is part of the Maximum speed preset

Status: Accepted (2026-12-19, player's request)

## Context
The right-click menu refresh limit (v1.0.18) is an interface trim, off by default (ADR-0001). Measured on the
end-game colony (ADR-0060): 69.5 ms of every second with a menu open at the game's refresh, 10.3 ms with 500 ms.
The player asked to have it in the Maximum speed preset.

## Decision
Maximum speed sets floatMenuRefreshMs = 500; Vanilla-safe and Balanced keep 0. The default stays 0.

## Consequences
Settings that matched Maximum before v1.0.21 show "custom" until the limit is set or the preset pressed again.
