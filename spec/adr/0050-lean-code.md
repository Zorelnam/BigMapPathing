# ADR-0050: Keep the code lean; future features as slim as possible

Status: Accepted (2026-12-15). Rule 6 in spec/rules.md. The clean-up of existing code proposed here was declined (ADR-0051).

## Context
At v1.0.3 the mod has 111 source files and 22,420 lines (spec/architecture.md, "Source files by area"):
- profilers and logs: 4,734 lines
- startup and settings: 1,811 lines (Mod.cs alone is 1,237)
- automated tests: 1,272 lines
- safety frameworks: 1,031 lines
- the speed-ups, trims and interface options themselves: about 13,500 lines

The player asked whether features could be merged and the code made smaller, and that future features be as slim as
possible.

Code that isn't hooked costs nothing while playing, so size is mainly a maintenance and review cost, not a TPS cost.
Several pieces are hand-copied:
- about 16 files carry their own stand-aside flags, "other mods' owners" check and log line;
- every setting is written three times (the field, its Scribe line with the old default, its checkbox);
- some profilers were built for one investigation that is now closed, such as GatherProbe (path-cost upkeep, closed
  v0.88) and the path heat maps (already listed for removal).

## Decision
Future features follow rule 6: reuse the shared parts, extend the existing file when hooking the same code, and add
profilers only for open questions. Removing them once the question is answered is offered to the player.

## Consequences
- **Merging toggles:** each exact speed-up keeps its own toggle (useful for "is it us?" bug hunts) unless the player
  decides otherwise.
- **Hot paths:** code such as FastSearch is not routed through shared helpers if that adds calls on the hot path.
- **Existing code:** the clean-up of existing code was proposed on 2026-12-15 and is the player's call:
  - a shared stand-aside helper;
  - settings declared once;
  - retiring finished diagnostics;
  - joining small files that share state.
