# Audit of v1.0.62 (23 December 2026): verdicts

`audit.md` is the review as the player sent it. Each item was checked against our code, the 1.7.5041 decompile, the game's own definition files (from the player's PC), RimFactory's installed DLLs and the player's data before anything was changed. "Fixed" = v1.0.63, tested outside the game only. **All seven findings are right.**

| # | Verdict | What was done / why |
|---|---|---|
| 1 building is slower: "no frames to finish" is remembered while he makes one | **Right** | See below. Whatever changes at a building site now ends what is remembered about building sites, for everybody, and nothing else. In the test every building is finished on the same tick as without the memory |
| 2 one pawn's "no fuel" counts for everybody | **Right** | Mechanoids may refuel (nothing in the definitions forbids it, `canBeDoneByMechs` is on by default), so RimFactory's drones do too. On his save the large cultivator (161,41) has a range of its own and hauling switched on; the caretaker and the construction station have none, and no colonist had an allowed area. So it could happen on his colony, near the greenhouse. Now a building sleeps **per allowed area**: who may go everywhere and finds nothing puts it to sleep for all, who is kept to an area only for others with the same area (ADR-0027) |
| 3 orders the memory doesn't know | **Right, all six** | Not by hooking each setting (the game has dozens, mods add more): **a click that can change a setting is an order.** On a dialog, on a table of people, animals or mechs, on a tab or button of whatever is selected except free colonists; Enter in a dialog; a button by its key. Everything is forgotten in the frame after it, before the next tick. That also takes in what the review didn't name: a prisoner to be released, an animal's training, a mech's repairs. The longer memory (1,500) no longer holds for building sites, transport pods and portals. A click on the map, on a colonist's tabs and buttons, and the camera keys count as before (they end the sharing only) |
| 4 a drone station doesn't notice its own settings | **Right** | The same clicks while a station is selected bring back the mod's own longest wait, and so does anything placed, painted or aimed on the map (its own area is painted with a tool of that mod) |
| 5 `playspeed.py` joins two runs of the game | **Right**, seen with a made-up save (2,935 TPS) | A new run is recognised by the clock **or** the frame number falling; an older save loaded again goes its own way; what is far faster than everything else, has a very different frame rate or lasts over five minutes gets a "?", with the reason; short runs left out are counted and named. The published speeds come out the same. The 522 TPS stretch was checked against the log too (one run, 14:05-14:25) |
| 6 report lines count since the program started | **Right** | The headline says so and gives the ticks since the colony was loaded and since the test began, so the counts can be read as rates |
| 7 "silence now means that the gap is closed" | **Right** | open.md: a trip is proof, silence over many days only a good sign |
| Bills' and refuelling waits come on top of the work memory | Right, texts only | Their tooltips say it now. Not changed: letting every new stack of material wipe the memory would cost it whenever something is harvested, mined or butchered |
| Combat Extended: an empty turret can be noticed up to 600 ticks late | Right, text only | Named in the tooltip |
| Item 1 of open.md (gun attachments) | Right | They are chosen in a dialog, so since v1.0.63 they are an order |
| v1.0.62 fixes "all right" | Agreed | |

## Finding 1 in numbers
The game's `WorkGivers.xml` has the order the review took from the wiki: finish frames 80, bring to frames 70, bring to blueprints 60 (Construction), and once more 10 and 9 under Hauling. Nothing told the memory about a delivery.

`worktest` now plays it with the game's own work search, 60 made-up runs each. Ticks from placing to finished, in the middle and at most (v1.0.62's own DLL against the game without the memory):

| What is built | The game, and v1.0.63 | v1.0.62 Balanced | v1.0.62 Maximum |
|---|---|---|---|
| One wall, one builder, other work waiting | 1,022, 2,072 | 1,922, 3,249 | the same as Balanced |
| One wall, one builder, nothing else to do | 719, 962 | 1,163, 1,461 | the same |
| Three materials, one builder | 1,592, 2,615 | 1,718, 3,697 | 1,748, 4,462 |
| Three materials, three builders | 1,310, 2,066 | 1,623, 2,625 | 1,647, 3,160 |
| 24 walls, one builder | 15,327, 16,791 | 16,210, 17,373 | the same |
| 24 walls, three builders | 5,799, 6,400 | 6,206, 7,256 | the same |

So a single wall took almost twice as long, a building of several materials 8 to 26% longer and in the worst case 1.7 times, a row of walls 6 to 7%. The review's own model says the same with other assumptions (1.5 to 3 times, and 3 to 25%). With the fix every run ends on the same tick as without the memory.
My first version of this test said three times as long for a single wall on Maximum. That was the test: its list of frames didn't change when a frame appeared, as the game's does, so the longer memory went on. Corrected before anything was built on it.

**In the game** (v1.0.63, 23 Dec, 15:44): "yup, the builder fix works, just tested it" (player); the log of that short run has no error of ours.

**Who had it:** on this colony v1.0.62 only (before, drones and split stacks wiped the memory all the time). Without RimFactory's drones everybody with Balanced or Maximum speed since v1.0.25, so v1.0.44, v1.0.54, v1.0.59 and v1.0.62 as published.

**How the event is known:** the game takes a carrier off its list of people on the way (`EnrouteManager.ReleaseFor`) whenever material goes into something that waits for it, and `Blueprint.TryReplaceWithSolidThing` turns a blueprint into a frame (also one that costs nothing). Both only happen when somebody builds; no active mod calls them by itself.

**Other pairs** (a kind of work that comes earlier and gets its work from a later one), looked for in all 153 kinds of the game and its expansions: building is the only strong one, as the review says. Roofs over a finished room are painted areas, so orders since v1.0.62. What stays within the 600 ticks, as the tooltip says ("something dropped, new material"): hauling what was
mined or harvested, sowing a cell just harvested, filling a barrel just emptied (on Maximum up to 1,500, the longer memory), a bill whose material was just made, a carrier who drops his load on the way to a building site.

## What the fixes cost
- Looks at kinds of work per search, in the made-up colony of `worktest` with 20 people: 55 without any memory. Maximum speed: 8 while nobody changes anything, 10 with a change of settings every 4,000 ticks, 16 with one every 1,000. Balanced: 18, 19 and 22. With 5 people it makes no difference.
- Everything new runs on a click, on a delivery, or once per frame (a few key questions to the engine).

## Also seen
- The longer memory ("Longer memory while nothing changed", Maximum speed) brings next to nothing on top of the sharing, and nearly all kinds it applies to get their work from a change **inside** a thing, which the list doesn't show. The player agreed to remove it; done in v1.0.64 (ADR-0102). My first reason was wrong, though: these kinds are 12-16% of all search time in his data of 22 Dec, not 0.8-1.0% (that was without his mods' kinds).
- More than 30 one-line mistakes were put into the new code on purpose, one at a time. Three got past the tests at first: two needed another test, the third had no effect at all (a condition that was never needed, and is gone).
