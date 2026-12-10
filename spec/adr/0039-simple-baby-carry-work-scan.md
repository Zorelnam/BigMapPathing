# ADR-0039: Work search pawn filter alongside Simple Baby Carry (Compatibility tab, exact, Auto)

- **Status:** Accepted (v0.99.5, 2026-12-09, follows the player's "fix the empty job checks")
- **Related:** ADR-0036, ADR-0026

## Context
The v0.99.2 test showed the filter standing aside for Breastfeed, BottleFeedBaby and all Tend* types because Simple
Baby Carry (b4ttl3m3ds.simplebabycarry) patches them; Breastfeed searches cost 0.54-0.80 ms each and never find a job
without babies.

## Decision
A CompatAuto entry (needs Simple Baby Carry) lists that mod's owner id as reviewed for Breastfeed and the Tend* types
(WorkScanFilter.ReviewedOwners, filled by SbcCompat; the filter's generic code never names the mod). Reviewed from its
IL: the Tend postfix accepts only a baby passing ShouldBeTendedNowByPlayer (the filter's own test); the Breastfeed
patches only set null/false. BottleFeedBaby stays aside (its postfix can redirect the job). The self-check compares
with the patched job check.
