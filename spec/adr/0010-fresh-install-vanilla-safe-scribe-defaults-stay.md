# ADR-0010: Fresh install = Vanilla-safe; Scribe defaults stay the old defaults

- **Status:** Accepted (v0.81)

## Context
RimWorld's Scribe_Values doesn't write a value equal to its default. If a default changes, existing settings files that never wrote the key would silently switch.

## Decision
Field initializers decide a fresh install (exactly the Vanilla-safe preset since v0.81). The default passed to Scribe_Values stays the old default forever, so missing keys read as before. Migrations use settingsVersion (e.g. <3 copied the old empty-grid value to the new VGE key). spec/settings.md shows both columns.

## Consequences
When adding a setting: initializer = Scribe default = the intended default. When changing a default: change only the initializer and document it.

## References
Source/Mod.cs comment at the fields; spec/settings.md
