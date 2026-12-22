# ADR-0002: Nothing changes save files, except skipping empty mod grids

- **Status:** Accepted (player rule; exception v0.67.1); amended by 0081

## Context
Saves of the 1000x1000 map take 2.4-4.8 s; three mod map components (CE muzzle flash + danger, later VGE vacuum roof) write 1,000,000 values each per save even when empty. Mods that write into saves are dangerous to remove mid-game.

## Decision
The mod keeps no data of its own in saves and never changes what is read. The single exception, at the player's call: grids that hold nothing are left out (the mod rebuilds the same empty grid on load). It was turned off by default once (v0.67.0), and the player put it back on by default in every preset (v0.67.1). Since v0.81 it is one option per mod on the Compatibility tab.

## Consequences
Rejects ideas that save state (HRWO MapComponents, Missile Girl's corpse tracker, CEPP stuck-projectile cleaner). New caches must be rebuilt from the game state, never saved.

## References
CHANGELOG v0.28, v0.67.0, v0.67.1, v0.81; spec/rules.md
