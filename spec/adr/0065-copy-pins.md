# ADR-0065: Copied game methods are pinned to the build they were checked on (audit B2)

**Date:** 2026-12-21. **Status:** accepted.

## Context
Several exact speed-ups replace a game method with our own copy of it (ADR-0018 for the path search). The game update
watcher compared fingerprints only while the mod version stayed the same, so a game and mod update together, or a
first install on another build, ran the old copies on new game code without any warning (audit B2), and its
fingerprints changed with every game build anyway because they included the game's assembly version (audit G1).

## Decision
`CopyPins`: while the game is the build the copies were checked against (`CheckedBuild`, now 1.7.5041), the fingerprint
of each copied game method is written to the config folder. On any other build, each copy is installed only if its
game method's fingerprint equals the recorded one; otherwise that speed-up isn't installed and the game's own code
runs. After a game update the copies come back when they are re-checked against the decompiled new build and
`CheckedBuild` is moved (ADR-0058).

## Consequences
- The pins can't be made offline (the game runs on .NET 10), so they are recorded on the first launch of v1.0.30 on 1.7.5041.
- A first install directly on another build runs those parts of the game vanilla until the mod is updated.
