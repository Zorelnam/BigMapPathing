# Big Map Pathing: audit of v1.0.62

23 December 2026. Commit `9394d54` (v1.0.62), compared with `988fcef` (v1.0.61). RimWorld 1.7.5041, Project RimFactory `ede0db6` (its newest source, maybe not the installed version), Combat Extended `e1b98d5`.
A review only: it holds no fixes, and nothing in the repository was changed. **Nothing was run in the game.** Line numbers are for `9394d54`.

## Verdict

**All seven fixes from the last audit are right, and so is the larger fault you found yourself** (drones wiping the work memory once a second). I found no crash, no save damage and no new error in the changed code.

**But now that the memory lasts, an old weakness shows for the first time: it slows down building.** A builder looks for finished frames, finds none, brings the material, and then skips "finish frames" because he remembers that there was nothing. The wall he just supplied waits up to 600 ticks, on Maximum up to 1,500 when a building needs several materials. This isn't a mistake in v1.0.62. The drones hid it until now, on this colony at least.

How sure each finding is:
- **Read:** follows from the code, checked against the game's or the other mod's code. Not seen in play.
- **Modelled:** I ran a small model of the rules, not the mod itself.
- **Suspected:** fits the code, no proof.

To translate ticks: 600 ticks are 10 seconds at speed 1, and about 1.5 seconds at 400 TPS. In game time it is the same loss either way: about a quarter of an hour.

## What to do first

| # | Finding | Who gets it | Severity | How sure |
|---|---|---|---|---|
| 1 | A colonist's own delivery doesn't wake his memory of "no frames to finish" | Balanced, Maximum | Medium | Read; delay modelled |
| 2 | One pawn who may not go to the fuel puts a building to sleep for everybody, and drones no longer wake it | Balanced, Maximum, with a drone station that has a range, or restricted colonists | Low to medium | Read; whether your stations have a range: not known |
| 3 | Orders the memory doesn't know: storage settings, loading a transporter, a bill switched on again, another crop | Balanced, Maximum | Low | Read; delay modelled |
| 4 | A drone station's own settings don't end its long wait | Maximum or Balanced with RimFactory | Low | Read |
| 5 | `playspeed.py` can join two runs of the game and show a speed that never was | Whoever reads its numbers | Low (tool) | Shown with a made-up save |
| 6 | The new report lines count since the program started, not for the test | Whoever reads the test day | Low (tool) | Read |
| 7 | "Silence now means that the gap is closed" is too strong | Open item 3 | Very low, text | Read |

Suggested order: 1 before the test day, because it changes how much the memory saves and what `work_givers.csv` shows. 6 too, because the test day is read from those lines. 2 to 4 when the files are open anyway.

---

## Findings

### 1. "No frames to finish" is remembered while he makes one

**Where:** `Source/WorkSkip.cs:248-255` (every kind looked at before the job's own is remembered), `:266-269`, `:287-293` (skipped for 600 ticks), `:304-311` (longer memory). Nothing resets the memory when a frame appears or gets its material; `Blueprint.SpawnSetup` (`:117`) only covers the placing.

**What happens, step by step:**
1. You place a wall. That is an order, so everything is forgotten.
2. The builder looks in the game's order: finish frames (none), bring to frames (none), bring to blueprints (yes). The first two are now remembered as "nothing" for 600 ticks.
3. He brings the steel. The blueprint becomes a frame with everything in it. No order, no reset.
4. He looks again, usually well within 600 ticks. "Finish frames" is skipped. He goes hauling, or stands around, next to a frame that is ready.

Without the memory the game finishes it right away: `JobDriver_HaulToContainer` ends after the delivery, and the next search finds the frame.

**Several materials are worse.** "Bring to frames" was remembered in step 2 as well, so the second material waits too. And on Maximum the longer memory (`workSkipKeyedTicks`, 1,500) takes over after the 600: the list of frames hasn't changed, only what is inside them. The tooltip of that slider names this ("materials delivered to a frame"), the main one doesn't.

**Why nobody saw it:** up to v1.0.25 every split stack wiped the memory, and delivering splits stacks. After that the drones wiped it once a second. v1.0.62 is the first version in which it really lasts here. On a colony without drones it has been like this since v1.0.25.

**How long:** a model of the rules. Ticks from placing to finished:

| What is built | The game, and v1.0.61 with drones out | v1.0.62 Balanced | v1.0.62 Maximum |
|---|---|---|---|
| One wall, one builder, other work waiting | 776 in the middle, 1,110 at most | 1,702, 2,511 | 1,702, 2,511 |
| One wall, one builder, nothing else to do | 776, 1,110 | 1,195, 1,602 | 1,195, 1,602 |
| A bench of three materials, one builder, other work waiting | 1,302, 1,820 | 2,804, 4,455 | 3,722, 4,903 |
| A bench of three materials, three builders, other work waiting | 1,194, 1,740 | 2,014, 3,408 | 2,053, 4,165 |
| A row of 24 walls, one builder, other work waiting | 9,356, 10,526 | 9,608, 11,667 | 9,608, 11,667 |
| A row of 24 walls, three builders, other work waiting | 3,391, 4,582 | 4,254, 5,068 | 4,254, 5,068 |

So a single building takes one and a half to three times as long, and large projects lose 3 to 25%. The model assumes trips of 150 to 400 ticks, 200 to 500 ticks of building, and other jobs of 300 to 1,500.

**Not covered by a test:** in `worktest` every kind of work is independent. No job there creates work of another kind.

**A click doesn't help:** it ends the sharing only, not the colonist's own memory (`:189`).

**Not checked:** the order of the building kinds comes from the RimWorld wiki ("construct placed frames" before "deliver to frames" before "deliver to blueprints"), since I have the code but not the 1.7 definition files. If 1.7 had it the other way round, this finding would fall. Please check `priorityInType` in Core's `WorkGivers.xml` first.

**Direction:** the event is known exactly: a frame appears or gets its last material. It needs to end only the building kinds, not the whole memory. The other way is to leave the kinds out that one's own work feeds; with few or no frames that search is cheap anyway. Whichever it is, look for other pairs in the same way: a kind that comes earlier in the list and gets its work from a later one. Finishing frames is the only strong pair I found.

**How to verify:** in `worktest`, two kinds where the job of the second makes work for the first; the wait must not reach 600. In the game: Balanced or Maximum, one builder, one wall. He should build it as soon as he has brought the material.

### 2. One pawn's "I can't reach any fuel" counts for everybody

**Where:** `Source/RefuelWake.cs:98-108` (the building sleeps, for all), `:116-117` (any empty search counts, whoever made it), `:192-194` (new: drones no longer wake it).

**What happens:** the game's fuel search leaves out what is forbidden to **this** pawn, his allowed area included (`RefuelWorkGiverUtility.FindBestFuel`: `x.IsForbidden(pawn)`). A pawn who may reach the building but not the fuel finds nothing. The building then sleeps for up to 2,500 ticks for every colonist, also for those standing next to the wood.

ADR-0027 accepted this for colonists. Two things are different now:
- **RimFactory's drones do it too.** They look for work with the game's own search. A station with a range gives its drones an area just that large (in the source: mini helper 3 to 10 cells, drone column 2 to 5, large cultivator 5 to 15, all with hauling). The column's own description says that its drones refuel braziers. Fuel just outside the area is enough. They look after every job and at every try of the station, so the building can go back to sleep soon after it wakes.
- **The accidental wake-up is gone.** Up to v1.0.61 the same drones woke every building once a second. Now it takes new fuel, one of the listed changes, or the end of the wait.

**Who isn't affected:** stations without a range. Their drones have no area.

**Also:** another area for a colony mech no longer wakes sleeping buildings (`NewArea` asks for a colonist). The memory itself isn't used by mechs, but the buildings' sleep holds for them. The tooltip still says "a zone or allowed area changes" (`Source/Mod.cs:841`).

**Not checked:** the ranges of your three stations (I read the main mod's files; names like "Caretaker" may come from its Drones part), and whether 1.7's definitions let mechanoids refuel at all. If they don't, only restricted colonists are left.

**Direction:** let a building sleep for all only after a search by somebody without an area, or remember the empty search per area.

**How to verify:** a colonist with a small allowed area around an empty campfire, wood outside it, a second colonist without an area. The second one should refuel it at once.

### 3. Orders that the memory doesn't know

**Where:** `Source/WorkSkip.cs:109-142` (the list of hooks), `Source/Mod.cs:823` ("Your orders are picked up at once: ...").

The tooltip's list is correct as a list. But these are orders for a player as well, and none of them resets anything:

| What you do | Longest wait |
|---|---|
| Allow something in a stockpile or shelf, or raise its priority | 600 ticks |
| Switch a bill on again or raise its count in the bench's list (not in its own window, that one counts) | 600 |
| Choose another crop, or allow sowing again | 600 |
| Load a transport pod or shuttle, send things into a portal | Balanced 600, Maximum 1,500 |
| Gene assembler, subcore scanner, growth vat, holding platform: start or change something | Balanced 600, Maximum 1,500 |
| Delete an allowed area or invert it | Balanced 600, Maximum 1,500 for some kinds |

The 1,500 come from the longer memory: these kinds take their candidates from one of the game's lists, and the building was on that list before the order (`WorkGiver_LoadTransporters`, `WorkGiver_HaulToPortal`, `WorkGiver_CreateXenogerm` and others). The click that gives the order ends the sharing, but not this.

**How long:** the same model. With 4 colonists who look every 100 to 300 ticks, loading a transporter is noticed after 252 ticks in the middle and 951 at most on Maximum (118 and 502 on Balanced, 27 and 152 without memory). With 20 colonists it is 99 at most. So it is small, and worst for a small crew, like the one on a gravship trip.

**Direction:** `workSkipKeyedTicks` is safe for kinds whose work only appears together with a new thing. For buildings that get their work by a setting, it isn't. For storage, one hook where the game reports changed storage settings would do. Before that the question of ADR-0100: who changes them by itself?

**Also for `spec/open.md`, item 1:** it asks the player whether they go at once for "a new gun attachment". By the rules they don't always: a click ends the sharing, and a colonist who has just looked still waits up to 600 ticks.

**How to verify:** Maximum, four idle colonists, load a pod with items only, and time the first one who moves. The same after allowing a new item in a stockpile.

### 4. A drone station doesn't notice its own settings

**Where:** `Source/AskLess.cs:65-80`; `Order` is called only from `WorkSkip.cs:86` and `:152`.

**What happens:** this option works for the first time in v1.0.62, so its waits of up to 2,000 ticks are real now. Switch another kind of work on in the station's tab, give it another area or paint its own area larger, and nothing resets the wait: the area goes to drones, which no longer count, and RimFactory's own area (`DroneArea`) isn't one of the five kinds in `Area_Prefix` (`WorkSkip.cs:177`). The station's first look can come 33 seconds later at speed 1, instead of 9.5 with the mod alone.

The tooltip (`Source/Mod.cs:1144`) says "any order of yours (a designation, a blueprint, a bill, a zone)".

**Direction:** selecting a station could bring back the mod's own wait, as selecting a building does in `RefuelWake`.

**How to verify:** let a station wait to the end, switch on a kind of work that has something to do, count the seconds.

### 5. `playspeed.py` can join two runs of the game

**Where:** `Tools/playspeed.py:27-34`. A new run is recognised only by the clock falling back.

**What happens:** the clock starts at zero with every start of the program. If the first run was short, or the next start took longer than the last message of the run before, the clock doesn't fall. Then everything played after that last message is counted into the gap.

I tried it with a made-up save that ran at exactly 300 TPS all the time: 4 minutes with messages, 10 without, then a new start with its first message after 7 minutes. The tool says "1973 TPS over 92 s", and the fastest tenth and quarter say the same.

**Loading an older save** mixes things the other way: ticks that were played twice are sorted into each other and torn into small pieces, and pieces with fewer than five stretches are left out without a word.

**Your published numbers look safe:** 522 TPS over 27 s and 505 over 13 s are short stretches at 27 to 30 FPS inside one run, and they fit what you see on the screen. They are the best stretches, not the average, and the changelog says so.

**Direction:** the frame number is in every message too and starts again as well, so both together are a better sign. A stretch far above anything else, or of more than a few minutes, should be named as doubtful.

**How to verify:** a save like the one described, or two autosaves from both sides of a restart.

### 6. The new report lines count since the program started

**Where:** `Source/TestRunner.cs:440-442`, `Source/Mod.cs:1167-1188`. The counters in `WorkSkip`, `RefuelWake`, `DroneStations` and others are never set back. The memory cleanups in the same report are counted for the test only (`cleanups0`).

**What it means:** "What the speed-ups did" holds everything since the start of the game program: play before the test, and every session of the test together, whatever was switched on in each. `spec/open.md` wants to read "more than one reset per 2,500 ticks" from it, but the report gives no number of ticks for that.

**What is right:** the numbers themselves. Resets are counted by kind, and only when there was something to forget. "Looks left out" doesn't hold the drones' own looks, which never use the memory.

**One more limit:** it counts looks, not time. A look that costs 37 us and one that costs 2 ms count the same, so "half left out" isn't "half the time saved". `work_givers.csv` gives the time.

**Direction:** note the numbers at the start of the test and write the difference with its ticks, or say "since the game was started" in the headline.

### 7. The held-pawns check: silence isn't proof

**Where:** `spec/open.md`, item 3 ("silence now means that the gap is closed"); `Source/WorldPawnTrims.cs:456-478`.

The fix is right and better than what I suggested. But the check compares only now and then, and only if nothing was counted since the last walk. A missed change that is followed by any counted one before the next check is walked over and never seen. In a big colony, with drones coming and going, that is common. So a trip is proof, and silence over many days is a good sign, not more.

---

## The v1.0.62 fixes

| v1.0.61 finding | Fix | New problem? |
|---|---|---|
| 1 painted areas, refusals | Right. Only a cell that is really switched on counts, and not in the home area. The game's own roof area for a new room counts too, once | No |
| 2 one colonist's "no" | Right. The quick refusals are out, and a click covers what you order by hand | No |
| 3 drone station after switching off | Right, for both switches | Finding 4 is separate |
| 4 X-ray in the menu | Right. It stops when the game is left, also when another save is loaded, and the message does show in the main menu | No |
| 5 held-pawns check | Right. The count of changes under way can't get stuck, also after an error in another mod | Finding 7, only the text |
| 6 bar above 700 ms | Right | No |
| 7 "(exact)" | Right, both texts | No |

**Your verdicts are fair.** I agree with turning down the "draw less often when zoomed out" idea: with about 6 living pawns in view it isn't worth it.

**Was the last audit wrong anywhere? Yes, once, and you found it.** I wrote that drones "don't spoil the shared memory". I had looked at whether they use it, not at whether they reset it. That made my delay tables for v1.0.60 wrong for your colony: with drones out the delays were close to none.

**The 10 us limit** depends on the clock, so the same game can remember a refusal once and not the next time. It only decides whether a question is asked again, so nothing can go wrong. While the timers of a test run, a few quick refusals may slip over the limit.

## The work memory: who resets it now

**"Only a colonist" leaves out nobody who uses the memory.** It is used by the same pawns that count (`IsColonist`: free colonists, and slaves as long as they are under control). Mechs, drones and ghouls never use it. The only gap is the refuelling wait (finding 2).

**What can still reset it by itself.** All of these only act when something really changes, and none should come close to once a second:
- plants cut automatically around wind turbines, one order for each plant
- the hunter's kill, and things unloaded from a pack, if they were forbidden
- blueprints placed again after a raid; a building put on a zone
- a finished room, for its roof
- RimFactory's slaughterhouse (an order for each animal), and its pullers, hoppers and storage ports when they allow a forbidden item. **If "things allowed" is high in the report, look there first,** at ports set to forbid what they put down

**How long work without an order waits now,** from the updated model. Ticks in the middle, and at most:

| Colonists | v1.0.61 with drones out | v1.0.62 Balanced | v1.0.62 Maximum | Maximum, a click every 800 ticks |
|---|---|---|---|---|
| 20 | 8, 43 | 28, 165 | 100, 451 | 91, 550 |
| 4 | 32, 165 | 100, 551 | 138, 579 | 133, 516 |

That fits the "up to about 600 ticks" in the tooltip.

## Claims made to the player

| Claim | Verdict |
|---|---|
| "The work search memory now works in a colony with Project RimFactory's drones" | Holds by the code. The new report lines will show it |
| "I expect 3 to 5% more TPS" | An estimate, labelled as one. It fits its parts: about half of 0.19 ms out of 2.1 ms per tick |
| "Your orders are picked up at once: ..." | Holds for what it lists. Not for finding 3 |
| "Work that comes without an order (something dropped, dirty or damaged) can be noticed this much later" | Holds, but finishing a building belongs in that list (finding 1) |
| "Any click or key press ends the sharing" | Holds, in the frame of the click and the next one |
| Refuelling wait: "a zone or allowed area changes" | Only a colonist's now, and one pawn's area can hold back all (finding 2) |
| Drone stations: up to 2,000 ticks, reset by orders | Holds, except for the station's own settings (finding 4) |
| The bar's picture is never older than 0.7 s | Holds |
| "No error from this mod" in 17 minutes, 522 TPS over 27 s | Your log and save, which I haven't seen. 17 quiet minutes are too short to judge the work memory |

## With older features, saves and other mods

- **Saves:** nothing of this is saved. Going back to v1.0.61 is safe.
- **The bills' and the refuelling waits** come on top of the work memory: when new material wakes a bill, a colonist who has just looked at that bench still waits up to 600 ticks. Their tooltips say "the moment something appears". That is right for the bill and not always for the person.
- **Combat Extended:** rearming turrets isn't an order either. After a fight, somebody who has just looked may notice an empty turret up to 600 ticks late.

## New speed ideas

None this time. The one lead I would have named, letting RimFactory's drones use the memory, is already on your shelf. If you build it, finding 2 comes first, for the same reason: a drone's "nothing" is only true inside its area.

## What the player should look at in the game

1. **One wall, one builder:** does he build it right after bringing the material, or walk away first? Then the same with a bench that needs several materials (finding 1).
2. **Fires, stoves, tents and generators near a drone station:** does one stay empty although fuel is lying around? (finding 2)
3. **Load a pod or a shuttle** with items only, with a small crew, on Maximum (finding 3).
4. **Allow a new item in a stockpile:** up to 10 seconds of waiting at speed 1 is normal now.
5. **A drone station:** switch on a new kind of work after it has been idle for a while (finding 4).
6. **Tools tab, "Work searches":** the number of looks left out should grow quickly, and "all forgotten" slowly while you don't touch anything.

If building feels slow before there is a fix, set "Work search memory" on the Colony tab to 0. That switches off the sharing and the drone stations' longer waits too.

## What I couldn't check

- **Anything in play,** and every gain in TPS.
- **The game's 1.7 definition files:** the order of the building kinds (finding 1), and whether mechanoids may refuel (finding 2).
- **Your drone stations' ranges** and the installed RimFactory version.
- **The tests that need the game's DLLs.** I read the changed ones (`worktest`, and the small changes in the others) but couldn't run them or compile the mod. The DLL in the repository says 1.0.62.
- **Other mods in your list** that might set areas, zones or orders by themselves. I looked only at RimFactory and Combat Extended.
- **Kindred:** not opened, as your rules say.

## What I did

- Read every source change since v1.0.61, `WorkSkip.cs`, `RefuelWake.cs` and `XRay.cs` nearly whole, the new tool, ADR-0097 and 0100, your verdicts, and the matching game, RimFactory and Combat Extended code.
- Searched the whole game code for everything that fires one of the memory's hooks.
- Ran `bugcheck.py` and `doccheck.py` (no findings) and both list generators (same as in the repository), and `playspeed.py` on three made-up saves.
- Wrote a new model: `models-v1.0.62-2026-12-23/work-memory-v1062.py`, its output in `results.txt`. It follows the rules in `WorkSkip.cs`. Its ticks show the size of a delay, not exact values for a real colony.
