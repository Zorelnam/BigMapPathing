# ADR-0004: Mod-specific patches only on the Compatibility tab; generic code recognises patterns

- **Status:** Accepted (v0.68, v0.77)

## Context
Some wins exist only inside specific mods (CE map generation, DBH sewage, empty grids). Mod-name checks in general code break when mods change or are renamed and make the mod's behaviour depend on the mod list in hidden ways.

## Decision
Code for one mod lives behind a Compatibility-tab option under that mod's name, shown with whether the mod is loaded, and checks the mod's code shape before patching (e.g. DbhCompat installs only if the method start matches). All other code works with any mod list: other mods' hooks are recognised by what their code does (IL reading), never by name (v0.77: Field Tents, Simple Baby Carry, VRE Androids, Realistic Rivers accepted by pattern).

## Consequences
Mod names may appear in logs and status text, not in decisions. Compatibility patches are on by default when exact.

## References
CHANGELOG v0.68.0, v0.70.2, v0.76, v0.77; spec/rules.md
