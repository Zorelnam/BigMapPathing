# Big Map Pathing: audit of v1.0.61

23 December 2026. Commit `988fcef` (v1.0.61 plus documentation), compared with `de98fed` (v1.0.59). RimWorld 1.7.5041, Combat Extended 979aed6f0d, Project RimFactory `ede0db6` (its newest source, maybe not the installed version).
A review only: it holds no fixes and nothing in the repository was changed. Line numbers are for `988fcef`.

## Verdict

**The mod is in good shape. I found no crash, no save damage and no wrong simulation in what is on for everybody.** All v1.0.61 fixes solve their finding, and your verdicts on them are fair.

What needs attention is one feature: the work search memory. Since v1.0.60 it can make colonists notice work later than the texts promise, and part of that also reaches the Balanced preset. Nobody stays idle for good: the longest wait is about 2,500 ticks (42 seconds at speed 1).

How sure each finding is:
- **Read:** follows from the code, checked against the game's or the other mod's code. Not seen in play.
- **Modelled:** I ran a small model of the rules, not the mod itself.
- **Suspected:** fits the code, no proof.

## What to do first

| # | Finding | Who gets it | Severity | How sure |
|---|---|---|---|---|
| 1 | Painting an area (roof, no roof, snow, pollution, home) doesn't reset the work memory, and since v1.0.60 that delays the first such order | Balanced, Maximum | Low to medium | Read; delay modelled |
| 2 | "He can't do it" is counted as "there is nothing on the map". Work only one colonist can do waits up to 2,500 ticks | Maximum | Low to medium | Read; delay modelled |
| 3 | A drone station keeps the long wait after the option is switched off | Maximum or Balanced with RimFactory | Low | Read |
| 4 | An X-ray recording goes on in the main menu and isn't marked as cut short | Who uses the tool | Low | Read |
| 5 | The "pawns in containers" self-check can forgive a real difference without a word | Everybody (a check, not a result) | Low | Read |
| 6 | A bar setting above 700 ms from an older version still counts | Old custom settings only | Low | Read |
| 7 | "The world outside the map (exact)" has two small exceptions | Everybody | Very low, text | Read |

Suggested order: 1 and 2 together, since they touch the same lines, and before the test day, because `work_givers.csv` will be read from it. The rest when the file is open anyway.

---

## Findings

### 1. Painting an area isn't an "order" for the work memory

**Where:** `Source/WorkSkip.cs:120` (`Area.Set` only gets `ClearKeyed_Postfix`), `:282` (that clears `keyed`, not `until` or `nothing`), `:202` and `:289` (kinds turned down before the search are now remembered).

**What happens:** the roof, no-roof, snow, pollution and home area tools change an `Area` and never call `DesignationManager.AddDesignation`. So they don't reset the memory. Zones, designations, blueprints and bills do.

**Why it is new:** the game turns these kinds down before the search while the area is empty (`WorkGiver_BuildRoof.ShouldSkip`: `BuildRoof.TrueCount == 0`; the same in `RemoveRoof`, `ClearSnowOrSand`, `ClearPollution`). Up to v1.0.59 such a refusal wasn't remembered, so the first roof order was seen at the next search. Now every colonist who looked in the last 600 ticks skips it.

The game's own automatic roof area for a new room goes the same way. So does other work that is refused while there is none: the first damaged building (`WorkGiver_Repair`), the first broken-down machine, the first thing to haul.

**How long:** a model of the rules, with colonists who look for work every 100 to 300 ticks and an order now and then. Ticks until somebody notices:

| Colonists | v1.0.59 | v1.0.60, Balanced | v1.0.60, Maximum |
|---|---|---|---|
| 20 | 6 in the middle, 65 at most | 25, 423 | 68, 541 |
| 4 | 32, 195 | 116, 638 | 146, 652 |

**Texts that don't hold:**
- `Source/Mod.cs:829`, sharing: "every order make all of them look again".
- `Source/Mod.cs:823`, memory: it lists designations, blueprints and bills, but not that painted areas are left out.
- The v1.0.60 changelog entry doesn't say that refusals are remembered now, or that this reaches Balanced. ADR-0097 does.

**Direction:** decide which area changes count as an order. The automatic home area changes often, which is probably why `Area.Set` only clears the short part. The roof, no-roof, snow and pollution areas change rarely, so they could be treated like zones. Or leave refusals out of the memory for the game's own cheap checks and remember only the dear ones: the case that started this was one Exosuit question at 2 ms.

**How to verify:** in `worktest`, a kind that refuses while its area is empty, then the area is painted without `Clear_Postfix`. In the game: Balanced, no roof area on the map, paint one and count the seconds until somebody goes.

### 2. A colonist's own "no" is counted as "nothing on the map"

**Where:** `Source/WorkSkip.cs:202` (only a missing capacity is excepted), `:211-219` (`Nothing` adds to the map's last three looks), `:240` (the shared skip).

**What happens:** `ShouldSkip` often says no because of the colonist, not the map:

| Kind of work | Why it says no |
|---|---|
| `WorkGiver_RepairMech` | he isn't a mechanitor |
| `WorkGiver_HunterHunt` | no hunting weapon, or a shield with a gun |
| `WorkGiver_GrowerHarvest` | he is in a group activity right now |
| Combat Extended `WorkGiver_ModifyWeapon` | he asked less than 300 ticks ago |
| Combat Extended `WorkGiver_ReloadTurret`, `WorkGiver_ReloadAutoLoader` | his current job is an order of yours, or a reload |

Three such answers within 600 ticks tell everybody else that there is nothing. A search that depends on the person does the same: Combat Extended's weapon attachments start with the colonist's **own** weapon (`WorkGiver_ModifyWeapon.cs:91`), which nobody else can see.

**Effect:** the one who can do it, and who found nothing earlier, is held back until 2,500 ticks after his own last look. With many colonists somebody always "finds nothing", so the 600-tick window never closes for him. ADR-0097 names this worst case. The player's text gives "up to about 600 ticks later" for new work, which is only true for work that anybody can do.

Example: you choose attachments for a colonist's gun. That isn't an order the memory knows. With several people allowed to do Smithing, he can wait up to 2,500 ticks.

**How long:** the same model, for work that only one colonist can do and that he hasn't done within a day:

| Colonists | Without sharing | With sharing |
|---|---|---|
| 20 | 346 in the middle, 879 at most | 1,180, 2,703 |
| 4 | 357, 845 | 434, 2,516 |

Your own `worktest` allows this for "own" work, so it is known. What is new here is that refusals make it common, and that the text doesn't say it.

**Not checked:** which work types the game's definition files give `RepairMech`. I had the code, not those files.

**Direction:** don't let refusals count towards the map's three looks, only towards the colonist's own memory. That keeps most of the gain, because the dear refusal is saved for each colonist anyway. For searches that depend on the person there is no sure sign in the code, so say the 2,500 in the text.

**How to verify:** in `worktest`, a kind that refuses for all but one colonist, and the wait of that one. In the game with Maximum speed: set an attachment for a colonist's own gun while everybody is idle, and time it.

### 3. A drone station keeps its long wait after switching off

**Where:** `Source/AskLess.cs:65-72` (`Make_Prefix`), `:75-80` (`Order`), called only from `Source/WorkSkip.cs:292`.

**What happens:** the wait of up to 2,000 ticks is written into the station's own field. RimFactory only raises that field while it is below 300 and only resets it when a job is found. Switch the option off, and the value stays until the next order or found job. Switch the work memory off (or press Vanilla-safe), and the order hook is gone too, so it stays until a drone finds work or the save is loaded again.

**What is fine:** the field isn't saved, so nothing of it reaches a save.

**Direction:** bring the mod's own longest wait back when either option goes off, as `WorldTurns.Off` does for its counts.

**How to verify:** in `worktest`'s drone part, switch the setting off at a wait of 1,940 and see that the next tries come every 570 ticks.

### 4. The X-ray goes on in the main menu

**Where:** `Source/XRay.cs:76-103` (`Frame` and `Step`, called only while a game runs, from `Source/FrameCap.cs:162`); `Source/GameReset.cs:98-103` calls `EngineCheck.GameLeft` but nothing for the X-ray.

**What happens:** this is finding 7 of the last audit once more, in the new tool. Leave the game during the minute and the recording runs on through the menu and the next loading. The text file next to it gives TPS and conditions from the game part only, and nothing says that the rest is menu and loading. The shares of time are then wrong. "X-ray done" and the button come back only in the next game.

**Also:** old recordings are deleted after eight, their small `.txt` files aren't (`:134`).

**Direction:** end it when the game is left, and write "cut short" into the text file. `StopNow` is already there for the size limit.

**How to verify:** record, leave for the menu after 20 seconds, look at the text file and at how long the recording is.

### 5. The "pawns in containers" check can forgive a real gap silently

**Where:** `Source/WorldPawnTrims.cs:451-454` and `:477-481`.

**What happens:** after a difference, the check waits for the next question. If any container change was counted by then, the difference is dropped without a trace. That is right for a change met half-way. But pawns, corpses and containers move often in a big colony, so a real gap can be dropped the same way each time, and nobody would learn of it.

**Why it matters:** open item 3 waits for exactly this check to speak up again. If it stays quiet, that no longer proves the gap is closed.

**Direction:** count the forgiven differences and keep the text of the last one in the status line.

**How to verify:** a test in which a pawn appears without a count and an unrelated change follows before the next question.

### 6. An old colonist bar setting above 700 ms still counts

**Where:** `Source/BarPicture.cs:162` reads the raw setting; the limit of 700 is only applied while the settings page is open (`Source/Mod.cs:990`). The slider went to 1,000 until v1.0.59.

**What happens:** the game gives a portrait that nobody asked for in one second to another pawn (`PortraitsCache.CachedPortrait.Expired`). At 1,000 ms the bar could show the wrong face for a moment. The presets use 250 and 500, so only a slider set by hand is affected. With [LFS]'s bar it can't happen: that one is held to 250.

**Direction:** apply the limit where the value is read.

**How to verify:** set 1000 in the settings file, start, and don't open the settings page.

### 7. "(exact)" on the world section

**Where:** `Source/Mod.cs:921-923`.

Places really are exact (see below). Two small things aren't, and only ADR-0096 says so:
- a faction's goodwill drift can come up to 14 ticks early or late in 50 days
- something living that is put into a place on the world map starts ticking up to 14 ticks later

Nobody will notice either. It is only that this is on for everybody and labelled exact. The features list already says "E~" for factions.

**Direction:** one half-sentence in the tooltip, or in the Vanilla-safe text next to the other small liberties.

---

## The v1.0.61 fixes

I compared each with the code and, where it applies, with the game's.

| v1.0.59 finding | Fix | New problem? |
|---|---|---|
| 1 cleaning threads | Right. Reads the values back, offers the third line and never adds it by itself. The engine test uses the same setting | No |
| 2 corpses, seconds | Right. 0.3, 1.2, then 5 s in real time; the other two waits as well | No |
| 3 preset texts | Right, and it can't go stale again: the text is made from the preset | No |
| 4 order places | Right. Each section gets what it needs, later sections move up, and a map that is still too full goes back to the game's drawing with a message | No |
| 5 pawns in containers | Right, all three gaps. Counted before and after, dead or alive looked at directly | Finding 5 |
| 6 memory button | Right. A line at the end of its section now comes out cleanly | No |
| 7 engine check | Right, and the next game gets a full look | No, but the X-ray has the same fault (finding 4) |
| 8 view rate | Right, one sentence | No |
| 9 one frame drawn twice | Left. I agree: it needs an error of ours and lasts one frame | - |
| 10 building question | Right, one answer per map and kind | No |
| 11 engine test start settings | Left. I agree: only the games the test starts itself | - |

**Your two extra finds are right too:** three hooks that counted a change too early (`ColonyFast.cs:54-58`), and code rewrites that stand aside instead of throwing.

**Was the last audit wrong anywhere?** Not in its findings. Its table of earlier fixes left out two rows:

| Item | Result |
|---|---|
| BUG-7 nearby-cell search | Fixed since v1.0.48. When the fast search finds nothing the game's own runs, so the difference can't occur, and the check for it is gone |
| BUG-12 error keys, comment, stray file | Fixed. Each key is used once, the `WinterTrims` comment matches the code, the file is gone |

## The five v1.0.60 features

### The world takes turns (on for everybody)
**Sound.** I followed a place through `WorldObject.DoTick`: same tick, same count, also when the count passes 15, when the list changes, when the clock jumps and in a save. In the game only `Site` and `ImportantPawnComp` do something every tick, and both keep it. Player maps and caravans are handled as the game does. The dead are really only checked for errors. Switching off gives the counts back.

### Drugs to carry (on for everybody)
**Exact.** Every way to a "yes" in `AllowedToTakeToInventory` needs a drug that is carried and not on a schedule. That is what is looked at first.

### People drawn anew ten times a second (Maximum)
**Sound by reading.**
- A step skipped early can't leave the drawing half prepared: the game prepares it again by itself (`PawnRenderer.RenderPawnAt:223`).
- Jitter when hit, leaning and walking are part of the place that is moved along.
- The aiming and cooldown circles are only drawn for selected pawns, and those are always live.
- The worker threads only read.
- At 5 pictures a second (hands-off) everybody is drawn anew each time.

What stays open is other mods' drawing code. Mods that draw from inside the pawn's own drawing now run a third as often, which is the point, but only your eyes can judge it.

### Colonist bar as triangles (Balanced, Maximum)
**Sound on our side:** the click areas and highlight list match `ColonistBarOnGUI`, clicks and other events always run the real code, and switching between the game's bar and [LFS]'s works in either order. The engine's side I couldn't read.

### Shared "nothing there", beds, moods, drones (Maximum)
- **Work:** findings 1 and 2. The reset between games and maps is complete, and fires, doctoring, childcare and prisoners are left alone as promised.
- **Beds:** right. It also works together with the light updates of idle prisoners, because their job still ticks every tick.
- **Moods:** right, "up to 300 ticks" is the true worst case.
- **Drones:** finding 3. RimFactory's drones aren't colonists for the game, so they don't spoil the shared memory.

### X-ray recorder
The requests match .NET's published format, and it does nothing while off. Whether the Windows pipe works is the open question, as you say yourself. Finding 4 is the only fault I found.

## Claims made to the player

| Claim | Verdict |
|---|---|
| World: "at the same tick and with the same result" for places | Holds |
| Turning, lying down, aiming, clothes and wounds show at once | Holds for all the game's own ways that I checked. Anything else is at most 0.1 s late |
| "A job found by anyone and every order make all of them look again" | Doesn't hold for painted areas (finding 1) |
| "Brand-new work ... up to about 600 ticks later" | Holds for work anybody can do, not for one person's work (finding 2) |
| Firefighting, doctoring, childcare, prisoners never shared | Holds |
| Corpses: up to 5 seconds | Holds now |
| The bar's old picture is never shown for more than 700 ms | Holds except in finding 6 |
| 390 to 450 TPS in quiet play | An estimate, labelled as one. It fits its own parts: 2.10 ms per tick down to about 1.83 gives 450 |
| +30% TPS with 200 in view | An estimate. By your own numbers it is rather careful |

## New speed ideas

One small lead, and no big one:

**Draw people less often when zoomed far out.** The interval is 100 ms at every zoom. Beyond the game's small-picture zoom (`ZoomRootSize > 18`) arms and faces can't be made out, so 250 ms would look the same while the place still moves smoothly. By your numbers (33 to 52 us per drawing, 30 FPS) that is about 1.3 to 2 ms per frame with 200 in view, and nothing in a normal view. Arithmetic only, not measured. Check `RenderPawnAt` per frame in `profile_frame.csv` first.

Beyond that, the X-ray is the right next source of ideas.

## What the player should look at in the game

1. **People, normal zoom, speed 1:** walk, turn, go through doors, carry something, lie down in bed. Nobody should blink, lag behind or show twice.
2. **A fight:** weapons, shields, auras and hit flashes. Steps of a tenth of a second are normal, jumps aren't.
3. **Faces and hair** from other mods: eyes and mouths should still move, only less smoothly.
4. **Vehicles and tents:** people on, in and next to them.
5. **Colonist bar:** hover, drag, draft, select, right-click. The faces must belong to the names.
6. **Roof order:** with Balanced or Maximum, paint a roof area where there was none. Up to 10 seconds of waiting at speed 1 is finding 1.
7. **Weapon attachments:** choose some for one colonist's gun. Up to 42 seconds of waiting at speed 1 is finding 2.
8. **Zoomed far out over the old battlefield,** also in rain and at night: flicker, missing or wrongly stacked pieces.

Each can be switched off at once: "People and animals", "Corpses" and "Colonist bar" on the Drawing and UI tab, sharing and work memory on the Colony tab.

## What I couldn't check

- **Inside the engine.** I don't have its code. The kept bar and the kept drawing rest on your own tests there.
- **The picture, and all gains in play.** Nothing here ran in the game.
- **Your tests that need the game's DLLs:** `worldtest`, `worktest`, `peopletest`, `bartest`, `drawtest`, `xraytest` and others. I read `worldtest` and `worktest` whole and most of `peopletest`; they test the right things. The gaps I saw are named in findings 1, 2, 3 and 5. I also didn't compile the mod.
- **[LFS] Colonist Portrait's code.** I read only your side.
- **Kindred:** not opened, as your rules say.

## What I did

- Read all source changes since v1.0.59, the new files whole, with the matching game, Combat Extended and RimFactory code, your verdicts and ADR-0095 to 0099.
- Ran `bugcheck.py` (no findings), `doccheck.py` (no findings), and both list generators (same as in the repository).
- Wrote the model behind the two tables above: `models-v1.0.61-2026-12-23/work-memory.py`. It follows the rules in `WorkSkip.cs` for one kind of work. Its ticks show the size of the delay, not exact values for a real colony.
