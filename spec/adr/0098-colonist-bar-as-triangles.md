# ADR-0098: The colonist bar is kept as its triangles, also [LFS]'s bar

- **Status:** Accepted (v1.0.60, 2026-12-23, player: "yes, build all five"). Supersedes [0075](0075-no-lfs-bar-picture.md); replaces the texture in 0071 and 0074 (their rules for when the bar is live stand). Trim: `barPictureMs` as before (Balanced 250, Maximum 500 ms), `compatLfsBar` on Auto.

## Context
ADR-0075 turned the picture mode for [LFS] Colonist Portrait's bar down because of a wrong number of ours: the bar costs 1.1-1.4 ms per frame, not 0.2. Drawing a bar into a texture has two faults on this engine: the main thread waits for the graphics card at every redraw, and half-transparent parts
come out paler, which a bar like [LFS]'s is full of.

## Decision
- **KeptUi (Source/KeptInterface.cs), for any piece of the interface.** The engine turns the whole interface into one list of triangles per picture and copies it for the render thread. While a piece is drawn we note where it starts and stops in that list and keep its share of the copy. In the pictures between, nothing is drawn; its
  triangles are put into the copy at the place where it would have been: same triangles, textures and order. Textures are asked for in every picture, as drawing does; one that is gone, or letters that moved to another sheet, mean a new drawing.
- **The game's bar:** a check at the top of the bar's code (transpiler) leaves it when the last drawing is shown, after redoing its bookkeeping (ADR-0074). A skipping prefix, as before, tells other mods' hooks that the bar didn't run; one of them draws a box only when it did, and would have blinked.
- **[LFS]'s bar** (`compatLfsBar`): that mod draws from a prefix and then lets the game's code run. Only its own drawing method (`BarDrawer.OnGUI`, 598 of the 600 us) is kept; the game's code and everybody's hooks run in every picture. At most 250 ms old (its warnings pulse); live while the mouse is over it, while a mouse button is
  down, while something in it moves, and 2 s after.
- Both: selecting, drafting, colonists coming and going, another map or screen size, and every time the game or a mod asks for a fresh list of colonists (the list's own change counter): drawn anew at once.
- Kept at most 700 ms, whatever the settings file says (v1.0.62; the slider went to 1000 until v1.0.59): a portrait nobody asks for in a second is given to somebody else by the game.

## Consequences
- Nothing of the other mod's code is copied; it draws its own bar, only less often. An update that renames the method switches this off, with a line in the log.
- Mood bars and icons show up to 250 ms late with [LFS]'s bar, 500 with the game's.
- Tests/bartest runs the engine's real interface code and the game's real bar code: 9,399 kept pieces in 6,000 pictures, the same triangles in the same order. Showing 2,000 rectangles costs 0.2 ms, checks included. Estimate +3-4% TPS with [LFS]'s bar, not measured in the game yet. Seen in play on 23 Dec (v1.0.61, 90 minutes): the player can't tell the difference.
- The same class could keep other pieces: the command buttons are the next largest (0.6-0.9 ms per frame with one colonist selected).

## References
Source/KeptInterface.cs, Source/BarPicture.cs, Tests/bartest, spec/findings.md (23 Dec)
