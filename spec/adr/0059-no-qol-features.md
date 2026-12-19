# ADR-0059: No QoL features from Colony QoL Pack in Big Map Pathing

Status: Accepted (2026-12-19, player's decision)

## Context
Reading the 2026-12-19 update of Colony QoL Pack (claude/mod-updates-2026-12-19.md), the player first asked for its
collapsible ability buttons and its anti-loop guards (repeating instant-failing jobs, drug-policy loops, tickDelta
reset after tick errors). I advised against it: they are not speed-ups, the loop guards change pawn behaviour and
mostly cover for other mods' bugs (ADR-0049 precedent), and rule 6 asks for lean code. Colony QoL Pack already does
both and only shares Pawn_JobTracker.StartJob with us (two additive patches).

## Decision
The player withdrew the request ("a bad idea on my side"). No ability-bar or loop-guard features in Big Map Pathing.

## Consequences
If the player wants them, Colony QoL Pack provides them alongside Big Map Pathing. Don't build these without a new
request. The float-menu refresh limit (same review) is different: it cuts per-frame work, so it is in scope.
