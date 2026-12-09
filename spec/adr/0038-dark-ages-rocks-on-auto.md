# ADR-0038: The Dark Ages ore rocks trim is on by default, on Auto

- **Status:** Accepted (v0.99.1, 2026-12-09, player: "Put the dark ages steel rocks patch on by default and add the auto
  mod patcher to it so it automatically comes on when it detects the mod")
- **Amends:** ADR-0037 (was off by default, presets only); an explicit exception to ADR-0001 (trims off by default)
  and ADR-0026 (only exact patches on Auto), for this patch only.

## Decision
compatDaRocks defaults to true and has a CompatAuto entry (needs Van.Beasts, no conflicts): on when Dark Ages: Beasts and
Monsters is active, off otherwise; the player can still force On/Off on the Compatibility tab. Removed from the presets
(CompatAuto owns it). The tooltip says it's a trim and what differs (an emerging beetle can start a tick later).

## Consequences
Other trims stay off by default. A request like this for another trim gets its own ADR.
