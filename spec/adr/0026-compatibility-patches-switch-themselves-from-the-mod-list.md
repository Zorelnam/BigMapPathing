# ADR-0026: Compatibility patches switch themselves on/off from the active mod list

- **Status:** Accepted (v0.87, 2026-12-08, player's request)

## Context
Compatibility-tab patches were plain on/off settings (default on). They already did nothing without their mod
(each checks the mod's code before patching), but the settings didn't show that, presets forced them on, and a patch
could overlap with another mod doing the same job (CE Performance Patch vs our CE ammo lookup) until a stand-aside
check caught it at run time.

## Decision
- Each exact Compatibility-tab patch has a mode: **Auto** (default), **On** (forced) or **Off** (forced), stored in
  `compatModes` (missing key = Auto). `CompatAuto.Entries` lists each patch with the packageId(s) it needs and the
  mods that already do the same job (conflicts).
- Auto = on when a needed mod is active and no conflicting mod is active; off otherwise. `CompatAuto.Resolve` writes
  the result into the patch's usual setting in the mod constructor (before patching) and whenever a mode changes.
  A startup log line lists every decision and why.
- Presets no longer touch Compatibility-tab patches. Migration (settingsVersion 4): a patch the player had switched
  off becomes forced Off; everything else Auto.
- **Trims for specific mods are not automatic** (CE idle turret beat): trims stay off unless the player or a preset
  turns them on (ADR-0001). The runtime stand-aside checks (ADR-0007) stay as a second safety net.
- New Compatibility-tab patches must be added to `CompatAuto.Entries` with their packageId and any known conflicts.

## Consequences
Removing CEPP switches our CE ammo lookup on automatically after a restart (when Auto). Mod-name checks stay
confined to the Compatibility tab code (ADR-0004).

## References
Source/CompatAuto.cs, Source/Mod.cs (DrawCompatibility, migration)
