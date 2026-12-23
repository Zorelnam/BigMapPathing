# ADR-0094: What doesn't change on the screen stays with the engine

- **Status:** Accepted (v1.0.59, 2026-12-22). Three options: `fastDrawOrder` (exact, on), `keepMapPieces` (exact; on in every preset since v1.0.63, after the player had seen it work for 90 minutes; settings files from before keep what they have until a preset is pressed, ADR-0010), `keepCorpses` (trim, off; Maximum speed: on).

## Context
Test day of v1.0.58, map zoomed all the way out over the old battlefield: 27 ms of every frame are not ticks. 474 human corpses drawn fresh in about 24 pieces each (3.9 ms), ~5,000 map pieces handed over again (3.2 ms), and then the engine goes through all
18,900 draw calls on the main thread (12 ms): sorts and copies them (4.0), orders the see-through ones by height (1.1), makes a finished item of each (6.9). Almost nothing of it differs from the frame before. The engine can take finished items that stay
(`MeshDrawFrame.PersistentDraws`; the render thread merges them with the frame's own by one common sort key). The game never uses that list.

## Decision
Source/KeptDrawing.cs, two classes:
- **DrawOrder.** (1) Draw calls arrive in the order they were made, so they are sorted only when they aren't in order. (2) A see-through call's rank is its height itself (1/4096 steps, the engine's own precision; 0 to 14.6 fits the 65,536 ranks), not its place among all heights in view.
  Same order, no sorting, and a rank that doesn't depend on what else is in view, which kept items need. Only for cameras that look straight down from above.
- **KeptDrawing, map pieces.** The near-view walk (ADR of v0.70, DrawFast) compares every piece in view with what its item was made from (piece, mesh, material, layer, place, box; at the hand-over the mesh's buffers and the material's state) and makes a new item only when something differs.
  Layers with drawing code of their own still run it; only their call of the game's standard drawing is taken over. Equal draw calls are ordered by a number, the call's place in the frame: the numbers are spread out so that kept pieces have the places the game would have given them.
  Every map section gets as many numbers as it needs (v1.0.61). Before, all had the same share: 983 on 325x325, but only 112 on 1000x1000, and a fuller section lost its order there (seen in `drawtest` with 59x59 sections: every frame differed).
  A section that needs more takes a third on top. When all are given away, the sections give back what they don't use (one frame may be off); a map that then still has too many, more than ~92 pieces per section on average at 1000x1000, is drawn the game's way, with a message.
- **KeptDrawing, corpses.** The game (and every mod that adds to it) draws a corpse once into a list of ours; that is shown until the corpse moves, its graphics are marked as changed, the zoom changes by a tenth, or 0.3, then 1.2, then 5 seconds have passed. Two changes nobody announced: drawn
  as before for a minute. (Real time since v1.0.61. It was counted in frames, and those get long exactly when the map is zoomed out: "5 seconds" were 8 at 20 FPS and 33 in hands-off mode.)

Safety: nothing is kept until our code has been seen to run in the hand-over (otherwise kept pieces would never reach the screen); another mod's hook on one of the five methods switches it off; an error in the walk draws the whole map the usual way in the same frame; self-checks compare kept
items with fresh ones, pieces with the game's own call, and the ranks with the engine's. Extra cameras (puddle reflections) get copies, because an item remembers the graphics settings of the picture it is drawn in. A mod that takes its own picture in the middle of a frame gets the kept pieces too, and
nothing is kept for the next 20 seconds. Not used for the planet, a second map in the same picture, gravship cutscenes, instanced draws, or materials that read the picture made so far.

## Consequences
- Outside the game, same amount of work on the engine's real classes: 20 ms per frame become about 3. Expected in the game, zoomed all the way out: 27 -> about 11 ms per frame (**estimate**); little in a normal view (6.5 -> about 6).
- Tests/drawtest puts a changing map through the engine's real CaptureFrame both ways, 4,000 frames: the same things in the same order, second camera included. What a graphics card makes of it can't be tested outside the game: the player looks for flicker, wrong layering, missing pieces.
- A change of a corpse's look that a mod doesn't announce shows up to 5 seconds late.
- Cause unknown: why more and more corpses lose the game's small zoomed-out picture (one piece instead of ~24) as a session goes on. Not needed for this. The test report counts them by reason since v1.0.61.

- First run in the game (22 Dec 20:56, about two minutes): on, no error, "it works" (player). 23 Dec, 90 minutes on v1.0.61, 12 game days with nights, rain, raids and a gravship trip: "everything looks the same as before, I can't even tell the difference". The gain isn't measured yet.

## Rejected
- Joining 4x4 sections into bigger map pieces: more work (own meshes, more memory), and corpses, the larger half, would stay.
- `MeshDrawSubmission.SubmitPersistentSource`, the engine's own door for such items: it goes through every item once more and sorts them all in every frame.

## References
Source/KeptDrawing.cs, Source/DrawFast.cs (DrawMesh_Prefix), Tests/drawtest, spec/findings.md (22 Dec), ADR-0088/0092 (frame time and ticks)
