# ADR-0057: Remove the one-class work lists

Status: Accepted (2026-12-16, v1.0.15; player: "go ahead and remove it if it does nothing for us")

## Context
v1.0.9 added "work lists: only things of the class the work accepts" to LazyScan. A work giver whose job check opens
with "not class C: no job" got its candidate list cut to class C, e.g. corpse hauling over the whole hauling list.
- v1.0.9 to v1.0.13: two bugs meant it never switched on (a MethodInfo comparison, then the patch target).
- v1.0.14: it was recognised, then stood aside, because bambaryla.bor.redux.settingswindow hooks the job check.
- Corpse hauling costs ~0.024 ms/tick on the end-game colony.

## Decision
Removed (~110 lines), under rule 6 (ADR-0050): it does nothing on the player's mod list and would save little if it ran.

## Consequences
LazyScan keeps only the all-things scans. The idea is listed under Removed in spec/features.md, so it isn't rebuilt
without a new reason.
