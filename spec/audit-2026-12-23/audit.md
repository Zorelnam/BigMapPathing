# Big Map Pathing: audit of v1.0.59

23 December 2026. Commit `de98fed` (v1.0.59), compared with `5c70b34` (v1.0.50), RimWorld 1.7.5041 and Combat Extended 979aed6f0d.
A review only: it holds no fixes and nothing in the repository was changed. Line numbers are for `de98fed`.

## Verdict

**The mod is in good shape. I found no crash, no save damage and no wrong simulation in the new features.** The fixes for the earlier reports are all right in the code. What is left is one memory setting that may cost speed, a few promises in the texts that don't hold, and small leftovers.

This verdict covers the code. The picture itself (flicker, layering) and the real gains still need the test day in `spec/open.md`.

How sure each finding is:
- **Measured:** I ran it here, outside the game.
- **Documented:** the maker's own documentation says so.
- **Read:** follows from the code, not seen happening.
- **Suspected:** fits the code, but I have no proof.

## What to do first

| # | Finding | Severity | How sure |
|---|---|---|---|
| 1 | The memory button ties its cleaning threads to the first few logical processors, not one per core | Medium (speed only) | Measured on Linux, documented by Microsoft; effect on Windows not measured |
| 2 | "Up to 5 seconds" for kept corpses is counted in frames: 8 s at 20 FPS, 33 s at 5 FPS | Low to medium | Read, plain arithmetic |
| 3 | The Maximum speed text leaves out four things it switches on | Low to medium | Read |
| 4 | Kept map pieces can run out of order places on a 1000x1000 map, so "exact" isn't guaranteed there | Low now, medium at 1000x1000 | Arithmetic sure, visible effect suspected |
| 5 | "Pawns held in containers": gaps that could explain the 5 to 6 self-check trip | Low | Gaps read, link to the trip suspected |
| 6 | The memory button looks for its setting's name, not its value | Low, not active today | Measured with the real function |
| 7 | The engine check keeps running in the main menu | Low | Read |
| 8 to 11 | Small notes | Very low | See below |

Suggested order: 1 before the engine settings test is run, because it changes what that test measures. 2 and 3 are small and are what the player reads. 4 before `keepMapPieces` goes on by default. 5 when that file is open anyway.

---

## Findings

### 1. The memory button ties cleaning threads to the first logical processors

**Where:** `Source/GcTuner.cs:28-29` (`Heaps`, "One cleaning thread per physical core as far as we can tell"), `Source/EngineLab.cs:33` (the "server garbage collector" setup), `spec/adr/0087-server-gc-button.md:10`.

**What happens:** the button writes `System.GC.Server: true` and `System.GC.HeapCount` = half the logical processors, 8 at most. When a heap count is set and nothing else is said, .NET ties the threads to the first N logical processors. Microsoft's page says: "the heap count setting affinitizes `n` GC heaps/threads to the first `n` processors".

**Why it matters:** on Windows, logical processors 0 and 1 are normally the two halves of one core. So on a processor with 8 cores and 16 threads, 8 cleaning threads would sit on about 4 cores, two to a core, while 4 cores stay idle during a cleanup. Those same first processors may also be running the game's main thread. The comment and the ADR say the opposite. On a processor without two threads per core, half the cores are used, which is also not what the comment says.

**Evidence:** a small test program on .NET 10.0.16 with 4 processors:

| Settings | Where the cleaning threads may run |
|---|---|
| Server on, heap count 2 | thread 1 only on processor 0, thread 2 only on processor 1 |
| Server on, no heap count | 4 heaps, processors 0 to 3 |
| Server on, heap count 2, `System.GC.NoAffinitize: true` | both threads on any of 0 to 3 |

**Not known:** how much it costs on the player's computer. I don't know its processor, and I couldn't run Windows.

**Direction:** decide on purpose where the threads may run (.NET has `NoAffinitize` and an affinity mask for that), then correct the comment, ADR-0087 and the button's text to match. The mask needs real knowledge of the processor's layout, so letting Windows place the threads is the simpler candidate. The result isn't certain to be faster, so measure it.

**How to verify:** give the engine settings test one more setup with the other placement, and compare TPS and pause times. If it is not faster, only the comment and the ADR need to change.

Sources: [Garbage collector config settings](https://learn.microsoft.com/en-us/dotnet/core/runtime-config/garbage-collector), [Middle Ground between Server and Workstation GC](https://devblogs.microsoft.com/dotnet/middle-ground-between-server-and-workstation-gc/)

### 2. Kept corpses: "up to 5 seconds" is really a number of frames

**Where:** `Source/KeptDrawing.cs:1013-1014` (wait 10, 40, then 160 frames, plus up to 7), `:1001` (1,800 frames), `:907` (600 frames). The promise: `Source/Mod.cs:935` and the v1.0.59 changelog entry. ADR-0094 says it right ("~170 frames late").

**What happens:** the longest wait is 167 frames.

| Frame rate | Longest a change nobody announced can stay hidden |
|---|---|
| 60 | 2.8 s |
| 30 | 5.6 s |
| 20 (Maximum speed's floor while drawing is heavy) | 8.4 s |
| 5 (hands-off mode) | 33 s |

The frame rate drops exactly when the map is zoomed far out, which is what this option was made for. The pause of 1,800 frames for corpses that keep changing also stretches: 1 minute at 30 FPS, 6 minutes at 5. That one only costs speed.

**What it doesn't affect:** moving, rotting and everything else the game announces shows at once. This is only about the picture.

**Direction:** either measure the wait in real time, or change the tooltip and changelog wording to match frames.

**How to verify:** at 20 FPS, make a change to a corpse's look that the game isn't told about, and time how long the old look stays.

### 3. The Maximum speed text leaves out what it switches on

**Where:** the button's tooltip in `Source/Mod.cs` (`DrawOverview`, the third `TipRegion`), against `Source/Presets.cs:75-86`.

**Missing from the text:**
- the frame rate may drop to 20 FPS while drawing is heavy (`steadyFpsLowest`)
- command buttons are kept for 0.2 seconds (`gizmoRefreshMs`), a trim
- corpses' drawing is kept for a few seconds (`keepCorpses`), a trim
- unchanged map pieces stay with the engine (`keepMapPieces`), exact, but off by default because its picture hasn't been fully looked at

The tooltip says "steady 30 FPS", so a player who sees 20 may take it for a fault. `keepMapPieces` is the one most worth naming, because a player who sees a flicker needs to know what to switch off.

**Direction:** text only. A check that lists every setting a preset changes and compares it with the text would stop this from coming back.

**How to verify:** read the tooltip next to `Presets.Apply(s, 2)`.

### 4. Kept map pieces can run out of order places on very big maps

**Where:** `Source/KeptDrawing.cs:254` (`MapRoom = 393216`), `:432` (`perSection`), `:469-470`, `:539` (`Math.Min(next++, lastPlace)`).

**What happens:** every piece gets a number that keeps the game's drawing order when two pieces are otherwise equal. The numbers are shared out over all sections of the map:

| Map | Sections | Places per section |
|---|---|---|
| 325x325 (the player's now) | 400 | 983 |
| 1000x1000 (the mod's target) | 3,481 | 112 |

A layer takes one place for every piece it has ever had, because the game never removes a piece from a layer. The player's log names 68 kinds of layer, so 112 places can fill up in a crowded section. After that, all further pieces of that section share the last number, and the game's order between them is lost.

**Why nothing notices:** the self-check treats equal numbers as fine, and `Tests/drawtest` uses a 5x4 section map, which gets 4,096 places per section.

**Not known:** whether it is ever visible. Most pieces differ in height or material, and then the number isn't used.

**Direction:** first find out if it happens: count the pieces that land on the last place and show the count in the status line. Then either notice a full section and draw it the usual way, or share the places out by need.

**How to verify:** run `Tests/drawtest` with 59x59 sections and a few sections with more than 112 pieces, and compare the order with the game's.

### 5. "Pawns held in containers": gaps around the 5 to 6 trip

**Where:** `Source/WorldPawnTrims.cs:339-355` (hooks), `:419-456` (use and refresh). Open item 3 in `spec/open.md`, and `spec/audit-2026-12-22-own/TRACKER.md:26`.

The tracker says the hooks running before the change is fine, because "the version is read again at the next question". That misses a question asked *between* the hook and the change: it stores the old list under the new version, and nothing corrects it until something else changes. The next self-check would then report exactly this kind of difference: one pawn more, no change seen.

Gaps I found by reading:
- **Something that holds pawns is spawned or despawned.** The hook runs before `Thing.SpawnSetup`, but the thing only joins the map's lists part-way through.
- **A container that reacts to new contents.** `ThingOwner<T>.NotifyAdded` first tells its owner (`Notify_ItemAdded`), and only then calls the method that is hooked. A question asked in that reaction gets the old list although the pawn is already inside. In the game itself only the bookcase and the outfit stand react this way, so for pawns it would have to be another mod.
- **A dead pawn that becomes alive without a resurrection.** The game's list leaves out dead pawns. `Pawn_HealthTracker.Reset` and the methods that set a pawn as downed or up again also change that state, and none of them is hooked. The game itself doesn't seem to use them on a dead pawn in a container, but a mod that interrupts a death could. The trip came seconds after deaths that failed half-way, so this fits best.

None of these is proven to be the cause. The self-check did its job and switched the option off.

**Direction:** make the version go up after the change as well as before it, and treat a change from dead to alive as a change whatever caused it. Correct the tracker line.

**How to verify:** the message added in v1.0.54 names the pawn and its container at the next trip. If that pawn was dead shortly before, the third gap is the likely cause.

### 6. The memory button checks for the setting's name, not its value

**Where:** `Source/GcTuner.cs:55` (`HasKey`), `:58-62` (`InFile`), `:135-151` (`Edit`).

**What happens:** if the game's file ever ships with `"System.GC.Server": false`, the button believes the server collector is on. With the real `Edit` function I got:
- the line is the last in its section: set and undo are both refused (safe, nothing is written)
- the line is not the last: undo deletes the game's own line, and set followed by undo doesn't give the original file back

The backup copy is made but never used by undo.

**Today this isn't active,** as far as I can tell: your own `gcedittest` uses the game's real file and its notes say set and undo work on it. I don't have that file.

**Direction:** read the value, not only the name, and undo to what was there before.

**How to verify:** add the two cases above to `Tests/gcedittest`.

### 7. The engine check keeps running in the main menu

**Where:** `Source/EngineCheck.cs:53-66` (start), `:68-98` (step and stop). Its step is only called while a game runs, from `Source/FrameCap.cs:161`.

**What happens:** leave for the main menu within the first two minutes, and the engine's recording of compiled methods stays on with nobody emptying the list. The handler for caught errors stays on too. It ends in the first frame of the next game, with a report labelled "first 120 s of play" that covers menu and loading time. `GameReset` doesn't stop it.

**Effect:** a misleading report and a little memory. It happens at most once per start.

**Direction:** end it when the game is left, and say in the report that it was cut short.

**How to verify:** load a save, leave for the menu after 30 seconds, wait 3 minutes, load again and read the report.

### Small notes

8. **"Things in view update as rarely" together with "Never slow down for events"** (`Source/SpeedTrims.cs:65` and `:136`). The first steps aside while the game forces normal speed. The second switches that forcing off, so with both on, fights in view run at the off-screen rate too. That rate is the game's own, so nothing breaks, but the tooltip doesn't say it. *Read.*
9. **Possible flicker for one frame** if kept drawing fails or is switched off in the middle of drawing the map (`Source/KeptDrawing.cs:460`). Sections already drawn could be drawn a second time in that frame. *Suspected, harmless.*
10. **"Does the colony have this building" with several maps** (`Source/SmallFast.cs:230` onwards). One answer is remembered per building kind. If two maps are asked in turn, they push each other out. The answers stay right, only the gain is lost. *Read.*
11. **Engine settings test and the player's own start settings** (`Source/EngineLab.cs:31-36`). It clears `DOTNET_gcServer` and `DOTNET_GCHeapCount` for the last restart. If the player or another mod had set those, they are missing until the next normal start. *Read.*

---

## Earlier reports: are the fixes right?

Yes. I compared each fix with the game's or Combat Extended's code, and **none of them brought a new problem**. These are checked by reading, not in play.

| Item | Result |
|---|---|
| BUG-1 colonist bar picture | Right |
| BUG-2 regions added again | Right |
| BUG-3 30-tick limit | Right |
| BUG-4 accept and clear changed mod code | Right |
| BUG-5, BUG-6 packed-up things, other maps | Right |
| BUG-8, BUG-9 allowed areas, safety asked again | Right |
| BUG-10 the check runs before anything is replaced | Right |
| BUG-11 removed maps are forgotten | Right, also for the new kept drawing |
| HOOK-1 wander pace | Right: matches the game's slow paces |
| HOOK-2 plant damage in batches | Right |
| HOOK-3 birds, far enemies' timers | Right |
| HOOK-4 fire chances | Right: both numbers it replaces occur exactly once |
| HOOK-5 alert arrows | Right |
| HOOK-6 work spread over ticks | Right |
| CE-1 gun-flash grid in saves | Right: the type is now found, with a warning if it isn't |
| CE-2 | Right |

## Claims made to the player

| Claim | Verdict |
|---|---|
| Optimizer for Debug builds: exact, no file changed, undone by a restart | Holds. With 8 marked and about 170 normal DLLs it found exactly one place. 60,000 random tries gave no wrong one |
| Command buttons: a click always gets new ones | Holds, also for Combat Extended's reload and shoot buttons |
| Wind once per frame: exact | Holds |
| Idle turrets decide on the 15-tick beat | Holds. Forced, world and warming-up targets are left out |
| Kept map pieces: exact | Holds at 325x325 by reading. Not guaranteed at 1000x1000 (finding 4) |
| Kept corpses: up to 5 seconds | Doesn't hold below about 33 FPS (finding 2) |
| Memory button: one cleaning thread per core (comment, ADR) | Doesn't hold (finding 1) |
| Memory button: a couple of percent more TPS | An honest estimate, not measured. Measure it after finding 1 |
| About a quarter more TPS zoomed far out at 20 FPS | Probably out of date. It was worked out before kept drawing made zoomed-out frames cheaper |
| Kept drawing: 27 to about 11 ms per frame | Labelled as an estimate, not measured in the game |
| v1.0.58 about 6% faster | Your own measurement (370 to 392 TPS). I didn't repeat it |

## Changes that reach outside the mod

- **The game's settings file:** a copy is made first, the result is read back before writing, and undo works on today's file by your own test. See findings 1 and 6.
- **Other mods' DLLs:** nothing is written to disk. Only the mark in memory changes, and a restart undoes it.
- **Engine recording:** on for two minutes, then off. See finding 7.
- **Frame rate and vsync:** put back in the menu and when the option is switched off.

## New speed ideas

**I have no new big one.** What I thought of was already on your lists or below your 0.05 ms per tick bar. Two small leads:

1. **Why corpses lose the small zoomed-out picture.** `findings.md` lists causes you ruled out. The game's own test (`Verse/PawnRenderer.cs:347`) also refuses the small picture for a body that has a running animation, still carries something, or is being carried. I didn't see those three among the ruled-out ones. One line of log for a few affected corpses, saying which part of that test fails, would settle it. With `keepCorpses` on the gain is small. It matters more for players who leave that trim off.
2. **Placement of the cleaning threads** (finding 1), once measured.

The best next source of ideas is still the last part of your engine settings test, which shows what the other mods' own code costs.

## Checked and found fine

- **Kept drawing:** which layers it takes over, sections in the game's order, forgetting removed maps and left games, standing aside for other mods, and every place where the game marks a pawn's look as changed.
- **Hands-off mode and steady frame rate:** with pause, focus, tests and the main menu.
- **Combat Extended idle turrets:** a turret without a crew that needs ammo also waits for the beat, at most 30 ticks.
- **Also:** ice check, shared list for bills, map labels, work scans with other mods' additions, wind, saves, options switched off in the middle of a game, settings changed from older versions.

**Tests I ran, all passed:**
- `bugcheck.py`: no findings
- settings list and patch map: same as the ones in the repository
- `gastest`: identical
- `neartest`: 3,000 searches, 0 differences
- `listtest`: 600,000 operations, 0 differences

## What I couldn't check

- **Inside the engine.** I don't have its code, so what kept drawing relies on there (sorting, height steps, items that stay) rests on your own tests.
- **The picture:** flicker, layering, rain, night, long play.
- **Gains in the game,** and the player's processor.
- **The other tests.** Those that need the game's DLLs, Harmony or the installed mods didn't run here: among them `drawtest`, `patchtest`, `starttest`, `pacetest`, `flagtest`, `gcedittest`, `savetrimtest`, `exosuittest` and `fingertest`. I also didn't compile the mod.
- **Exosuit Framework's code.** I read only your side of it.
- **Kindred:** not opened, as your rules say.

## What I read

The changes in all 35 source files touched since v1.0.50 (the new ones whole), ten decision notes (ADR-0085 to 0094), the open list, the rules, the findings, all earlier verdicts, and the matching game and Combat Extended code.
