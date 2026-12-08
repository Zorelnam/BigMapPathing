# ADR-0006: Self-checks: each speed-up verifies itself and only it turns off

- **Status:** Accepted (v0.71, v0.73)

## Context
Exact speed-ups depend on assumptions about the game and other mods. A wrong assumption must not silently change the game for the rest of a playthrough.

## Decision
Speed-ups that skip work sometimes also do the full game work and compare (Guard.Due: every 10th, then 120th, then 600th call). On the first difference only that speed-up turns off for the session, with the reason in the log and on the Overview tab. Paranoid mode (Verify) checks much more often for bug hunts; its comparisons also run as self-checks at ~1/4096. Caches that lag on purpose only report. Self-checks must not disturb the game (e.g. Rand state pushed/popped, v0.80).

## Consequences
Every new skip/shortcut gets a Guard or a Verify comparison and a status line.

## References
Source/Guard.cs, Source/Verify.cs; CHANGELOG v0.71, v0.73, v0.80
