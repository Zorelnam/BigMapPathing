# ADR-0040: The hunting job check stops at the first place to shoot from (exact, on)

- **Status:** Accepted (v0.99.7, 2026-12-09, player: "YES PLEASE")

## Context
Test 2026-12-09 21:42 on the working base (hunters armed, Combat Extended): WorkGiver_HunterHunt scans 310 ms on
average, max 2,256 ms, 14 in 10 min. HasJobOnThing → CanFindHuntingPosition(hunter, animal) → CastPositionFinder.
TryFindCastPosition (maxRangeFromTarget = verb range × 0.95, no caster range), using only the bool.

## Why exact
1.7 IL: TryFindCastPosition sets bestSpot = Invalid, bestSpotPref = 0.001, evaluates the preferred cell and the
caster's cell, then the rect in two half-plane passes, and returns true iff bestSpot is valid (early returns all
need bestSpot valid). EvaluateCell accepts a cell (writes bestSpot) only after all its tests and only if
pref >= bestSpotPref; the first acceptable cell is always accepted (bestSpotPref still 0.001). So "true" ⇔ some
cell passes, and stopping after the first acceptance gives the same bool. Skipped work: CastPositionPreference,
CanHitTargetFrom, CanReserve, KnownDangerAt on later cells; no Rand in vanilla's or CE's line-of-sight path
(CE Verb_LaunchProjectileCE.CanHitTargetFrom/TryFindCEShootLineFromTo/CanHitFromCellIgnoringRange read); the two
Rand.Int calls are at the start (region marks) and still run. The statics left behind are reset by the next search;
CanFindHuntingPosition ignores dest.

## Decision
Prefix/postfix/finalizer on CanFindHuntingPosition set an "existence only" flag; a postfix on EvaluateCell notes the
first acceptance; a prefix skips EvaluateCell after it. Only inside CanFindHuntingPosition; the hunt's own position
search is untouched. Self-check: the full search, inside Rand.PushState/PopState, must give the same bool. Stands
aside if another mod patches CanFindHuntingPosition, TryFindCastPosition, EvaluateCell or CastPositionPreference.
