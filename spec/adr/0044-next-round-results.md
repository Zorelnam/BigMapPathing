# ADR-0044: "Next round" results: map labels alongside a call swap; no world-pawn patch; Wildlife LOD stays; CE shooting positions left alone

- **Status:** Accepted (v0.99.13, 2026-12-10)

## Context
The 2026-12-10 11:03-11:38 "next round" (v0.99.12; player: "1 and 2, and 3 and 4 too") measured, on BMP-test-base:
1. Drawing (session 1, per frame at Superfast): map drawing 2.86 ms (things 1.01, map mesh 0.49, map components
   0.43), interface 2.31 ms (map labels/ThingOverlaysOnGUI 0.89, colonist bar 0.52 incl. portrait re-renders 0.22,
   alerts 0.28). "Other" per frame ~15-16 ms, so ~10 ms per frame is outside our timers (engine rendering).
   "Faster map labels" (OverlayFast, v0.61) stood aside: Field Tents transpiles ThingOverlaysOnGUI, but only to
   replace the per-thing `Thing.DrawGUIOverlay` call with its static `DrawVisibleOverlay(Thing)`.
2. World pawns 0.33 ms/tick: 17 of 29 awake are faction leaders with Kindred_SunShroud. The census (v0.99.12) shows
   it counting down normally: given at game start with ~90,000 ticks, age grows 1:1, "gone in" shrinks. The test base
   is a new game at tick ~125 and each session is ~80k ticks, so the tests never reach the expiry; in a long game it
   is gone after ~1.5 days and vanilla mothballs them. PsychicAmplifier (psylink, 7 leaders) keeps them awake for good:
   vanilla behaviour.
3. Wildlife LOD A/B (only change): wild animal ticks 0.76 → 0.21 ms/tick (calls/tick ~250 → ~70), sim 4.46 → 4.13
   ms/tick median, TPS 126 → 136.5 median. The player's setting is on (Scribe default true, ADR-0010); the 10:28 run
   already had it on.
4. CE battle (4.4 min, Normal speed): raiders' TryFindShootingPosition 27 times, 12.2 ms each (~2,450 cells; CE's
   CanHitFromCellIgnoringRange 16k calls × 0.021 ms = nearly all of it), 0.02 ms/tick on average. TryGiveJob 5.4 ms.

## Decision
1. OverlayFast runs alongside a rewrite that only swaps the per-thing label call for a static `void M(Thing)`:
   instruction-by-instruction comparison with the game's code (as NearThings, v0.77); the short list calls the other
   mod's method. Generic, no mod names. Any other difference still makes it stand aside. Exact.
2. No world-pawn patch for Kindred's shroud (it expires by itself; patching would change nothing in a long game).
   Noted: the test base always measures the first ~1.5 days of a new game.
3. Wildlife LOD stays as the player has it (on). Measured worth: ~0.33 ms/tick (−7 % sim), +8 % TPS.
4. Raider shooting-position search not patched now (best spot needs every cell; the cost is CE's line of sight;
   0.02 ms/tick average, 12 ms per decision). Revisit only if battles stutter for the player.

## Consequences
Expected from 1: ~0.8 ms less per frame (map labels), a few % TPS at Superfast with steady FPS. Measured in the next run.
The "next round" battle session now uses the player's own Wildlife LOD setting (it inherited session 2's "on").
