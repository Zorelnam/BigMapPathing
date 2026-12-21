# ADR-0066: Remove the colonist bar groups (the player's "trim")

**Date:** 2026-12-21. **Status:** accepted.

## Context
Colonist bar groups (v0.46, `GroupBar`, ~730 lines plus the Colonist bar tab and 12 settings) put colonists in named
groups beside the game's colonist bar. It was an interface option, not a speed-up, and predates ADR-0059 (no QoL
features). Measured on the end-game colony (2026-12-15/16): our grouped bar's drawing ~0.5 ms per frame (small
portraits ~0.3), while the game's own bar still cost ~0.9 ms per drawing pass. Since the audit fixes, drawing is what
limits TPS at the player's steady 30 FPS.

## Decision
The player: "lets go with 2 then, I want to trim". The feature, its settings, its tab, its profiler rows and its
GameReset entries are removed (rule 6, ADR-0059). Nothing was in saves: groups lived in
BigMapPathing/groups/*.txt, which are left on disk (harmless; the player can delete the folder). Old settings keys in the
config file are ignored by the game's loader.

## Consequences
- No hooks on ColonistBar from us any more (the next/previous-colonist postfix from audit E14 goes too).
- K6 (bar drawn as a picture) would now be about the game's own bar only.
