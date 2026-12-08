# ADR-0003: Ideas from other mods, never their code

- **Status:** Accepted (player rule)

## Context
Many performance mods exist (RocketMan/Missile Girl, Performance Optimizer, RimTurbo, HRWO, YaOpt, CEPP...). Copying code raises licensing and quality problems and hides how things work.

## Decision
Other mods may be decompiled or read to learn what they do; our implementation is written from scratch against the game's code. The target of a patch (e.g. Combat Extended's source) may be read to patch it correctly. Every borrowed idea names its source in the file's summary comment.

## Consequences
Idea reviews are written to the project docs (other-performance-mods, rimturbo-ideas, hrwo-ideas, missilegirl-ideas, ce-integration).

## References
spec/rules.md
