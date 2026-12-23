# ADR-0099: People and animals are drawn anew ten times a second and moved along in between

- **Status:** Accepted (v1.0.60, 2026-12-23, player: "yes, build all five"). Trim `keepPeopleMs`, off by default; Maximum speed: 100 ms.

## Context
Drawing one person takes 33-52 us per frame, 118-129 in a fight, with everything mods add to it (test day 22 Dec). With 185-245 in view that was 10-12.5 of the 20-24 ms of a frame that aren't ticks. ADR-0094 keeps corpses' draw calls because a corpse lies still; a living pawn moves in nearly every frame, but its body looks
the same from one frame to the next, apart from its place.

## Decision
Source/KeptPeople.cs, a check at the top of `Pawn.DynamicDrawPhaseAt` (transpiler, so other mods' hooks there run in every frame and see that the method ran):
- The game (and every mod that adds to a pawn) draws it into a list of ours, every N frames (100 ms / the length of a frame: 3 at 30 FPS, 2 at 20, 1 in hands-off mode). The turns are spread by pawn number.
- In the frames between, all three drawing steps are skipped; at the pawn's turn in the order its last draw calls are handed over again, moved by as much as the pawn has moved since. So walking, layers and what lies above what stay as they are.
- Anew at once: turning, lying down or getting up, starting or stopping to aim, look marked as changed (clothes, wounds, small picture).
- Drawn in every frame as always: whoever is selected (aim circles, paths), being hit (red flash), roped, in an animation; vehicles and other classes that draw in their own way; anybody not on the map itself (carried, flying, in a container); everybody while the markers stand for them or somebody takes a picture of his own.
- What other mods draw before or after a pawn from a hook on the same method stays in every frame.
- Effects that move by "the time since the last picture" (Isekai's auras) keep their speed: a new drawing gets the time of the frames left out too.

## Consequences
- Arms, weapons, recoil, faces, fades and effects on a body move in steps of 100 ms.
- The game pushes one carried thing (the nociosphere) along by a fixed amount per drawing; it swings round more slowly. Left.
- Checked for per-frame counters: the game's drawing code and the drawing hooks of the active mods. Not Kindred's (his code isn't read); his effects on bodies may run in steps or more rarely.
- Tests/peopletest runs the hook on the game's own method and the engine's own list: a crowd of 90 that walks, turns, fights, is hit, selected, comes and goes for 4,000 frames: in every frame every pawn whole, in order, at its place, from its last drawing. It found three faults before the first use: an older drawing shown
  after deselecting, another look kept from a second place in the same frame, and a check that never said no.
- 1.6-2.1 us per pawn and frame, the test's own drawing included. Estimate: +30% TPS in a crowd like 22 Dec 17:22, 2-3% in a normal view. Not measured in the game yet. Seen in play on 23 Dec (v1.0.61, 90 minutes, raids among it): the player can't tell the difference.

## References
Source/KeptPeople.cs, Tests/peopletest, ADR-0094 (corpses), spec/findings.md (22 and 23 Dec)
