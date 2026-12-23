# Audit of v1.0.59 (23 December 2026): verdicts

`audit.md` is the review as the player sent it. Each item was checked against our code (by then v1.0.60), the 1.7.5041 decompile, the engine and a .NET 10 at hand before
anything was changed. "Fixed" = v1.0.61, tested outside the game only. **All eleven findings are right; none of them was a crash, damaged a save or simulated anything wrongly.**

| # | Verdict | What was done / why |
|---|---|---|
| 1 cleaning threads | **Right, measured again** | .NET 10.0.16 with 2 processors: heap count 2 puts one thread on processor 0 and one on 1; with `System.GC.NoAffinitize` true both may run on either. The player's log says `HeapCount=8, NoAffinitize=False` on 8 cores with 16 logical processors: eight threads on the first four cores. The button writes the third line now; for a file with the two old lines it offers to add it (never by itself, ADR-0009). Comment, ADR-0087 and texts corrected. No extra setup in the engine settings test: a session has only a few cleanups. Instead every test report now says how many cleanups there were and how long each stopped the game |
| 2 "5 seconds" were frames | **Right** | 167 frames, so 8 s at 20 FPS and 33 s in hands-off mode. All of the corpse waits are in real time now (0.3, 1.2, then 5 s at most). Looked for the same mistake elsewhere: none |
| 3 preset text | **Right** (after v1.0.60 nine settings were missing, not four) | The tooltips of Balanced and Maximum speed are now put together from the preset's own values, so they name every setting a preset changes; `starttest` fails if one has no words |
| 4 order places on big maps | **Right, and seen** | On a made-up map of 59x59 sections with up to 177 pieces in one, 500 of 500 frames came out in another order than the game's. Each section now gets as many places as it needs. This was in the way of switching `keepMapPieces` on for everybody. Not on the player's 325x325 map (983 places per section) |
| 5 pawns in containers | **Right: all three gaps give wrong lists** in a test on the game's own getter | Changes are counted before and after, also when they fail half-way. Whether somebody died or lives again is looked at directly for everybody on the list and for the dead outside a body (deaths in progress). The self-check waits for one more question before it switches the option off, because it can meet a change half-way too. Whether this was the 5 to 6 trip of 22 Dec stays unproven; the third gap fits best |
| 6 name instead of value | **Right, not active** | The button reads the value. A line of ours at the end of its section comes out cleanly (it was refused before). A `false` shipped by the game is lost on undo: that is .NET's own default, harmless |
| 7 engine check in the menu | **Right** | It ends when the game is left, says "cut short", and the next game gets a full look. New test: `looktest` |
| 8 view rate with "Never slow down" | **Right, harmless** | One sentence in the tooltip |
| 9 one frame drawn twice after an error | Right, harmless, left | It needs an error of ours in the middle of drawing the map, and then lasts one frame. Taking back what the frame already has would be more code in the most delicate place |
| 10 building question, several maps | **Right** | One answer per map and building kind |
| 11 engine test clears start settings | Right, left | Only for the games the test itself starts, and the settings file (which the button uses) isn't touched. A normal start brings everything back |
| "A quarter more TPS at 20 FPS" | **Outdated, right** | Removed from the tooltip: since v1.0.59 and v1.0.60 a zoomed-out frame costs much less |
| Lead: why corpses lose the small picture | Good idea | The test report now counts the bodies by the part of the game's own condition that says no (`PawnRenderer.GetPreRenderResults`: animation, dried out, carries something...) |

## Found while fixing (same kinds of mistake elsewhere)
- Three hooks of the "full storage cells" memory also counted a change before it happened (tending with medicine from a stack, dissolving stacks, ritual offerings). Counted afterwards now. Nothing in the game asks in between, so it never showed.
- Two methods that rewrite game code (last night's `WorldTurns.After`, the right-click menu limit) threw an error when the code looks different. Harmony runs them again whenever any mod patches the same method, so such an error would have taken *that* mod's patch down (rule of audit C2-2, 19 Dec). They stand aside now; new bug checker rule R10, and `starttest` runs all 20 such methods on code they don't know.
