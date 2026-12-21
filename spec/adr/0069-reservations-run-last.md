# ADR-0069: Fast reservation checks run after other mods' prefixes

Status: Accepted (2026-12-21). Audit K4, built at the player's request. Refines v0.94.3 (stand aside per method) and the
v1.0.23 A2 check (prefixes Harmony would skip behind ours).

## Context
Some mods (Vehicle Map Framework on the player's list) prefix ReservationManager checks and switch `ref __instance` to
the manager of the map the target is on, then let the game's code run. Our replacing prefix ran at the default priority
and was registered first, so it answered before their switch: v0.94.3 stood aside per method, and since the audit fix
(A2) the whole reservation index stood aside, losing its saving in the player's game.

## Decision
- Our nine reservation prefixes run at Priority.Last. Harmony hands every later prefix the instance a by-ref
  `__instance` was switched to (checked in 0Harmony 3: by-ref and by-value receivers read the same storage), so our
  answer is computed on the manager the game's code would have used. A prefix that answered and skipped the method
  means we are never called (`__runOriginal` false is also handled).
- We stand aside on a method only when another mod has a transpiler there (it changes the code we repeat) or a prefix
  that still sorts after ours (same Priority.Last, registered later).
- The code stays generic: no mod is named.

## Consequences
The reservation index works alongside such mods again. The self-checks and paranoid mode compare with the game's
answer as before.
