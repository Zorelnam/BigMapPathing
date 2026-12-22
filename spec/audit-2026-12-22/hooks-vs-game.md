# Big Map Pathing: every hook compared with the game's code

- **Reviewed:** `main` at commit `5346a46` (v1.0.48), 2026-12-22. Mod line numbers are for that commit.
- **Compared with:** the whole decompiled game, RimWorld 1.7.5041 (9,256 files). Game line numbers are for that decompile, so search by method name if yours differ by a few lines.
- **For:** the main Claude Code session that works on the mod. This is a review. It holds no patches. Each finding ends with a direction and a way to verify it.
- **Nothing was built, measured or run in the game for this report.** Everything rests on reading both sides. Labels:
  - *Confirmed*: follows from the mod's code and the game's code, both read.
  - *Suspected*: the code points to it, but one fact is missing. The fact is named.
  - *Unmeasured*: the mechanism is confirmed, the size of the gain is not known.
- **Check each item before building it**, as you did last time.

---

## 1. Summary

Most hooks match the game (section 6). None of the exact speed-ups gave a wrong result in this comparison. The bugs below are all in **trims** (Balanced and Maximum), and most have the same cause: something the game counts or rounds *per call* is now called less often.

There are **5 confirmed behaviour bugs**, 1 small spacing flaw, and 1 exact speed-up that seems to repeat work the game already does.

**Do first**

1. **HOOK-1, wander jumps (Maximum).** Animals arrive about 1.6 to 4 times too early, because the wait leaves out the game's slow walking pace. It breaks what the option promises and makes animals look for new jobs more often, so it works against speed too.
2. **HOOK-2, plant batching (Balanced, Maximum).** Wild plants on polluted ground die about 2 to 8 times slower than they should. The game rounds damage up on every update, and batching removes the rounding.
3. **HOOK-3, light ticks (Balanced, Maximum).** Off-screen birds recover from flying 4 to 16 times slower, and a few mech timers slow down the same way. Settle which of these you care about.

**Best speed idea**

**SPEED-A, the path cost grids.** The full game code turned up two causes that were not in the last report:

- The game's list of area changes is never emptied. After the first area edit since loading, the cost grids are thrown away on *every* tick with a path request. Finishing one building is enough to trigger it, because the home area grows by itself.
- Every builder walking to a different site gets a private cost grid of the whole map.

The mechanism is certain. The gain is not, so read section 4 for what to measure first. It matters most on 1000x1000 maps.

---

## 2. Ranked list

| ID | What | Where it applies | Label | Weight |
|---|---|---|---|---|
| HOOK-1 | Wander jumps arrive too early | Maximum | Confirmed | Medium |
| HOOK-2 | Batched plants lose rounded-up damage | Balanced, Maximum | Confirmed | Medium |
| HOOK-3 | Light ticks slow down per-tick counters | Balanced, Maximum | Confirmed for birds; which mechs are hit is suspected | Medium to low |
| HOOK-4 | Scaled ground weather starts fewer fires than it should | Balanced, Maximum | Confirmed | Low |
| HOOK-5 | Hovering an alert: the arrows to its culprits flicker | Balanced | Confirmed | Low, visible |
| HOOK-6 | Batched plant updates are not spread out | Balanced, Maximum | Confirmed | Low, speed only |
| SPEED-A | Path cost grids: area list and one grid per builder | Always | Confirmed, unmeasured | Possibly the largest left |
| SPEED-B | Comfortable temperature memo repeats the game's own cache | Always | Confirmed, unmeasured | Small, removes 8 hooks |
| SPEED-C | Map sections redraw old layers a second time | While panning | Confirmed, unmeasured | Small |

---

## 3. Bugs in detail

### HOOK-1. Wander jumps arrive too early

- **Mod:** `Source/WanderJump.cs`, `StartPath_Prefix`, line 79. Factor at line 28, promise at lines 13-15.
- **Game:** `Verse.AI/Pawn_PathFollower.cs`, `CostToMoveIntoCell`, lines 746-809. `Verse.AI/JobGiver_Wander.cs`, line 14.
- **When:** `wanderJump` on (Maximum).

**What happens**

1. The mod sets the wait to distance x `TicksPerMoveCardinal` x 1.25.
2. The game multiplies the cost of each cell by the job's walking pace. *Walk* is x2 with at least 50 ticks per cell. *Amble* is x3 with at least 60.
3. Wander jobs use *Walk* by default. No wander job giver in the game's code sets anything faster. A think tree in XML could, and XML is not in the archive.

| Animal's ticks per cell | Mod waits, per cell | Game's *Walk*, per cell | Too early by |
|---|---|---|---|
| 30 (slow) | 37.5 | 60 | 1.6 times |
| 20 | 25 | 50 | 2 times |
| 12 | 15 | 50 | 3.3 times |
| 10 (fast) | 12.5 | 50 | 4 times |

Ambling makes the gap larger. Costly terrain and snow add more on top, because the game adds them before it multiplies.

**Effects**

- Off-screen animals cover ground faster than they should.
- They finish the job early and ask for the next one sooner, so there are more job searches than the option is meant to cause.
- An interrupted trip puts the animal too far along its route, because `Along` uses the same clock.

**Direction:** take the job's pace into account, including the per-cell minimums. The minimums matter more than the multiplier for fast animals. The existing 1.25 can stay as the terrain estimate.

**Verify:** log distance and ticks for 50 real off-screen wander walks with the option off, then the planned waits with it on. Compare ticks per cell for one slow and one fast species.

---

### HOOK-2. Batched plants lose rounded-up damage

- **Mod:** `Source/PlantBatch.cs`, `TickLong_Prefix` lines 42-65, `Scaled_Postfix` lines 83-86.
- **Game:** `RimWorld/Plant.cs`, `TickLong`, line 848. Rates at lines 42, 66 and 68.
- **When:** `plantBatch` above 1 (Balanced 4, Maximum 8), wild plants only.

**What happens**

1. The game deals `CeilToInt(rate x 2000)` damage per slow update, so any rate above zero costs at least 1 hit point.
2. The batched update multiplies the rate by N *before* that rounding, and runs once instead of N times.
3. The pollution rate is tiny: 0.0000167 to 0.000167 per tick, or 0.03 to 0.33 hit points per update. The game rounds each one up to 1.

| Over the same time | Game | Batched |
|---|---|---|
| N = 4 (8,000 ticks), pollution | 4 HP | 1 to 2 HP |
| N = 8 (16,000 ticks), pollution | 8 HP | 1 to 3 HP |
| N = 8, cave plant in light | 8 to 16 HP | 2 to 16 HP |

So polluted wild plants live about 2 to 8 times longer than they should. Cave plants in dim light are hit the same way.

**Not affected:** old age, no sunlight and wrong terrain (0.005 per tick gives a whole 10 HP), and vacuum.

This contradicts the class comment, "so they end up where they would have been".

**Also in this method:** `CheckMakeLeafless` runs once per N updates too, so a plant can lose its leaves up to N - 1 updates late. That looks like an acceptable delay for a trim, but the comment doesn't mention it.

**Direction:** scale the rounded result, not the rate. The growth half of `Scaled_Postfix` is right as it is.

**Verify:** one polluted wild plant whose species suffers from pollution, batching off and then on. Compare hit points after one day. The game's value is 30 HP lost per day.

---

### HOOK-3. Light ticks slow down per-tick counters

- **Mod:** `Source/WildlifeLod.cs`, `Prefix`, lines 268-302.
- **Game:** `Verse/Pawn.cs`, `Tick`, line 1546 on, and the counters below.
- **When:** `wildlifeLod` on. A full tick runs once every 4 ticks, and up to once every 16 when the adaptive option stretches it.

The light tick leaves out some code that counts *calls*, not game time. Those counters run at 1/4 to 1/16 speed.

**Wild birds (confirmed).** `Pawn_FlightTracker.FlightTick`, line 143, takes 1 off the flight cooldown per call, and only while the bird is on the ground. That is exactly when it gets light ticks. An off-screen bird therefore needs 4 to 16 times longer before it can fly again. Nothing in the light tick calls `FlightTick`.

**Far hostile pawns (`hostileLod`).** Their components tick only on full ticks and on the 250-tick beat. These count calls:

| Counter | Game line | Effect on a far, off-screen hostile |
|---|---|---|
| `CompMechPowerCell.powerTicksLeft` | 79 | Short-lived mechs live longer |
| `CompMechCarrier.cooldownTicksRemaining` | 269 | Carrier is slower to launch again |
| `CompTurretGun` warm-up and cooldown | 135, 146 | Slower recovery; small, since these pawns have no target |
| `StunHandler` EMP adaptation | 95 | Immunity to EMP lasts longer |
| `CompProjectileInterceptor`, exact tick test | 323 | An activated shield can miss its end |

The counters are confirmed. *Suspected* is which enemy types carry these components, because that is in the XML, which I don't have.

**A rhythm on top of a rhythm.** Some components act every m ticks, using their own hash of the pawn's id. The full tick uses `(tick + id) % n`. When m is a multiple of n, the two line up either always or never for a given pawn. Example: `CompProjectileInterceptor` line 314, the shield's recharge. An unlucky pawn gets its recharge only when the 250-tick beat happens to match.

**Fine as they are:** ability cooldowns, genes, mutant ticks, eggs, wool and milk.

**Direction:** two separate choices.
- Birds: call the flight tick in the light tick, or treat a bird on cooldown as not dormant. The call is cheap.
- Hostiles: keep pawns with such a component out of `hostileLod`, or tick just those components every time, as you already do for wool and milk. Deciding by component type once per pawn kind keeps it cheap. Other mods' components have the same problem and can't be listed by hand, so excluding unknown ones is the safer rule.

**Verify:** log `flightCooldownTicks` for one off-screen bird over 600 ticks. For mechs, spawn a short-lived one far away and off-screen and compare its life span with the option off and on.

---

### HOOK-4. Scaled ground weather starts fewer fires than it should

- **Mod:** `Source/MapTrims.cs`, `FireChance_Postfix`, lines 184-187.
- **Game:** `RimWorld/SteadyEnvironmentEffects.cs`, lines 151 and 187.
- **When:** `groundWeatherFactor` above 1 (Balanced and Maximum: 4).

**What happens**

1. Cells are visited k times less often, so every chance has to be k times higher.
2. The mod scales the *inner* chance, `ChanceToStartFireIn`, and caps it at 1.
3. The game rolls an outer chance first: 3% beside igniting terrain, up to 70% in very hot rooms. That one isn't scaled.
4. The inner chance is the flammability of the cell. At flammability 1.0 the cap removes all of the scaling.

With k = 4: flammability 1.0 gives 4 times fewer fires, 0.5 gives 2 times fewer, 0.25 or less is right.

**Cosmetic, same cause:** heat shimmer in hot rooms (line 155) and terrain puffs (line 171) appear k times less often.

**Direction:** repeat the whole roll k times, as you already do for filth and deterioration, or scale the outer chance. Scaling the inner one can't work for flammable things.

**Verify:** a very hot sealed room of wooden items, 20 repeats each with the factor at 1 and at 4. Compare the average time to the first fire.

---

### HOOK-5. Hovering an alert: the arrows to its culprits flicker

- **Mod:** `Source/UiTrims.cs`, `Alerts_Prefix` lines 29-41, `KeepActiveAlive` line 48 on.
- **Game:** `RimWorld/AlertsReadout.cs`, `AlertsReadoutUpdate`, lines 239-250.
- **When:** `alertCheckMs` above 0 (Balanced 250; Maximum is 0, so not affected).

The prefix skips the whole method, and `KeepActiveAlive` puts back only one of the two things the method does every frame. The other is highlighting the hovered alert's culprits: arrows on the map and a mark in the colonist bar. The game clears both every frame, so they show only on the frames where the method runs. That is once per 250 ms, plus every 20th frame.

A small extra: `mouseoverAlertIndex` isn't reset on skipped frames, so the highlight can show once more after the mouse has left.

This is the same kind of slip as the one fixed in v0.48.2.

**Direction:** redo the highlight block and the reset on skipped frames too. Both are cheap when nothing is hovered.

**Verify:** Balanced, hover an alert that names colonists or buildings on screen, and watch the arrows. This takes a few seconds and is the easiest item here to confirm by eye.

---

### HOOK-6. Batched plant updates are not spread out

- **Mod:** `Source/PlantBatch.cs`, line 51. Comment at line 12.
- **When:** `plantBatch` 2, 4 or 8.

The game puts a plant in one of 2,000 buckets by `id % 2000`. The mod picks its turn with `(tick / 2000 + id) % N`. Since 2,000 is divisible by 2, 4 and 8, every plant in a bucket has the same turn. So a bucket does all of its work in one tick, then nothing for N - 1 rounds.

The average cost still drops to about 1/N. The *peak* per tick stays as high as without batching. The comment says the turns are "spread evenly (by thing id)".

With N = 7 the turns are spread, because 7 doesn't divide 2,000.

**Direction:** choose the turn from the part of the id that the bucket doesn't use, such as `id / 2000`, or from a hash of the id.

**Verify:** count full plant updates per tick over 16,000 ticks and compare the highest value with the average.

---

## 4. Speed ideas

### SPEED-A. Path cost grids (follows SPEED-3 and SPEED-4 of the last report)

- **Game:** `Verse/PathFinder.cs`, `PathFinderTick` lines 282-300, `ScheduleGridJobs` 416, `ForceCompleteScheduledJobs` 448. `Verse/PathFinderMapData.cs`, `GatherData` line 194. `Verse/AreaSource.cs`. `Verse/PathGridJob.cs`. `Verse/TraverseParms.cs` lines 50-52.

**How it works.** Path searches read a cost grid that covers the whole map. Requests of the same kind share one. If `GatherData` reports any change, all grids are dropped and rebuilt, one after another. The next tick waits for them on the main thread.

#### A1. The area list that is never emptied (closes SPEED-4)

`AreaSource.UpdateIncrementally` (lines 56-87) goes through every stored area change, applies it and reports "changed". It never clears the list. Your note in `findings.md` line 54 had this right.

What follows from the full code:

- After **one** area edit since loading, `GatherData` reports a change on every call for the rest of the session. All grids are dropped every time.
- The list also grows and is replayed on each call.
- It needs no painting. `AutoHomeAreaMaker` extends the home area when a building or zone is made. `AutoBuildRoofAreaSetter` (line 120) marks cells for roofing.
- Home and roof areas aren't used for paths at all. Only a pawn's allowed area is.

`VERDICTS.md` calls this "probably nothing" because six readings showed 0 area changes. Those were short tests with no building. The readout also prints only when an update takes 20 ms or more. So it never showed the case that matters, which is one single change left in the list.

**Honest limit:** cell changes force a rebuild on many ticks anyway. Reservations alone do it, and pawns reserve things just when they ask for a path. Fixing only A1 may gain little. But no other improvement to the grids can work until A1 is dealt with.

**Exactness:** emptying the list after it is applied gives the same data, with one catch. `Area.Invert()` and `Area.Clear()` never tell the path data that anything changed (`Verse/Area.cs` lines 155-165). That is a game bug: after inverting an allowed area, paths keep the old one. The endless replay repairs part of it by accident, for cells that were edited before. If the list is emptied, those two methods need handling as well.

#### A2. One whole-map grid per building site

`TraverseParms.For` puts the target's rectangle into the request, and the rectangle is part of what decides "same kind". It is set while a pawn finishes a frame, and while it hauls to a blueprint. So ten builders at ten sites need ten grids.

Such a grid differs from the shared one only *inside that rectangle*, where the cost of blocked blueprints and frames is left out (`PathGridJob.cs` lines 167-170).

**Direction:** build the shared grid once, copy it and correct the few cells in the rectangle.

`costBlueprintFrame` also counts towards "same kind", but the job never reads it. Requests that differ only in that value could share a grid.

#### A3. Update changed cells in place

`PathGridJob` works out each cell from values at that cell only, so recomputing just the changed cells is possible in principle.

**The main risk:** some inputs change with no cell reported.

- The contents of the avoid grid.
- The lord's walk grid, the drafted flag and the pawn's faction. These three aren't part of "same kind" either, so today the first request in a tick decides for the rest. Keeping grids longer makes such mix-ups last longer.

Any comparison must be against the grid the game would have built at that moment, not against the pawn's ideal grid.

#### A4. Reports that change nothing

These mark cells as changed, whether or not a cost changed:

- Every reservation made, and every one released one at a time, on any thing. Only blueprints and frames matter to the costs. (The bulk release at the end of a job reports nothing, so the game can keep an old blueprint cost for a while. A comparison check will meet that.)
- A pawn starting or stopping a haul to a building site.
- A building losing or regaining hit points. This matters only to requests that may break through buildings.
- A recalculated path cost that comes out the same.

**Direction:** for each marked cell, compare the source values before and after. If none differ, keep the grids. This needs A1 first.

#### Measure first

The path stats file already has most of it (`Stats.cs`, line 173):

1. `gridJobs` divided by `requests`. Near 1 means the sharing hardly ever works.
2. `mainThreadMsPerSec` minus `gatherMsPerSec`. This is mostly the wait for grids and searches. The last report said a timer for that wait was missing; this difference is close enough.
3. New: how many ticks have only area changes as the reason for dropping the grids, and how many distinct kinds occur per tick.

Take these during a normal session *with building work*. If item 2 is well under 0.05 ms per tick at your map size, close it for 325x325 and keep it for large maps.

**Possible link (suspected):** the open item about `PathFinderTick` stalls of 186 to 216 ms in the first 20 seconds after loading fits many different grids in one queue. The missing fact is the number of distinct kinds in those ticks.

---

### SPEED-B. The comfortable temperature memo repeats the game's own cache

- **Mod:** `Source/SmallFast.cs`, lines 80-108 and 254-298. On by default.
- **Game:** `Verse/GenTemperature.cs` line 61. `RimWorld/StatWorker.cs`, `GetValue`, lines 35-68.

`ComfortableTemperatureRange` already asks for both stats with "a value from this tick is fine". `StatWorker` then answers from its own table. So the memo replaces two table lookups with one of its own, plus a prefix and a postfix.

For that it keeps 8 more hooks, including one on `HediffSet.DirtyCache`, which runs often. Those hooks don't add accuracy either. When the memo forgets a value within a tick, the game's table still holds the old one and returns it.

**This probably also explains the open item** in `open.md` ("its self-check failed once, 13:25, Kaleun") and `findings.md` line 77. Any code that asks for the same stat *without* accepting a cached value makes the game recompute and overwrite its entry. The game's answer then changes within the tick, while the memo keeps the first one. In the game itself, the gear tab and the warm clothes alert ask that way. Who did it in that session is *suspected*, since only the log can say.

**Direction:** time the method with the memo on and off. If the difference is noise, removing the memo with its 8 hooks saves a little and closes the open item. That is the player's call under ADR-0051. The reason would be a speed-up that doesn't speed up, not tidying.

---

### SPEED-C. Map sections redraw old layers a second time

- **Game:** `Verse/Section.cs`, `RegenerateDirtyLayers` lines 149-183, `TryUpdate` lines 185-236.

When a section comes into view, the game rebuilds the layers that went stale off-screen. It doesn't mark them as fresh afterwards (`TryUpdate` does). The next change of *any* kind in that section rebuilds all of them again.

The cost is at most one extra rebuild of those layers per section after panning, and only where something changes soon after. I have no timing for it.

**Direction:** mark the layer as fresh after its rebuild. The result on screen is the same. Check it against `SectionSpread`, which hooks `TryUpdate`.

**Verify:** count layer rebuilds per section for ten seconds after a long pan, with and without it.

---

### Too small to build

- The game never draws the shadow of a pawn that is off-screen: `DynamicDrawManager.CullJob` works it out and never stores it. So the extra margin for pawn shadows in `NearThings` isn't needed.
- `SectionSpread` counts sections whose drawing bounds touch the view, not only their cells, so its per-frame limit can fill up slightly early.

---

## 5. Corrections to the last report

1. **BUG-2, refuel wake-ups.** I wrote "Risk to exact results: none". That was too strong. Before v1.0.48, region rebuilds woke the sleepers by accident, and mining a wall was one of those cases. Now a sleeping building doesn't notice fuel that becomes *reachable* that way until its wait ends (2,500 ticks by default). `RefuelWake.cs` lines 24-25 state this limit, so the code is honest and my report wasn't. The fix is still right. `billWake` isn't affected in the same way, because a bill sleeps only when no ingredient exists at all, reachable or not.
2. **SPEED-3, "what's missing is the time the main thread waits".** `mainThreadMsPerSec` already includes that wait (`Stats.cs`, line 164).
3. **SPEED-4, "if it is a few hundred, write that down and close it".** Wrong test. One single entry is enough to cause the effect, so the size of the list isn't what matters most.
4. **BUG-7, nearby-cell search.** Your verdict is right. The only place in the game that calls `CellFinder.TryFindRandomReachableCellNearPosition` is `LordToil_EntitySwarm` (line 71, radius 7), so falling back to the game's search is safe and costs nothing noticeable.

---

## 6. Checked against the game's code and found right

"Right" means that the copy or skip matches the game's method, and no lost side effect turned up beyond what the mod documents.

- **Ground and weather:** gas spread and scan, ice, water freezing, winter trims, ground visits, wind, snow, sand, deterioration, filth and condition repeats, fish shadows, haulables re-check, edge clippers.
- **Plants and world:** plant cluster index, lower-order memo, plant spread search, plant age and unlit time under batching, deep wildlife rate, world pawns, ideology trims, quest pick, wealth prices.
- **Pawns:** herds and loners (apart from HOOK-1), held pawns, mood total, colony caches, starving food search, nearest order, meditation check, apparel and required apparel, list reuse.
- **Work and bills:** work skip, work scan filter, lazy scan, hunting check, fuel search, refuel wake (apart from its documented limits), bill wake, bill scan, bench pre-check, merging, item access, deep drill, repair list, fire start.
- **Paths and lists:** the fast search (compared line by line with `PathFinderJob.Execute`), connectivity, path buffers, nearby cells, reservation index, fast membership and list removal.
- **Drawing and interface:** section check, near-view drawing, off-screen facing, section spreading, overlays, colonist bar picture (including the v1.0.48 fix), camera zoom, text cache, frame cap, portraits, right-click menu, switched-off alerts, graphics preloading, autosave timing.

**Small differences I would leave alone**

- Wind speed is 0 for up to N ticks after loading.
- The dates of pawns stored early are lost when saving and loading.
- When a stack absorbs only part of another, the bill wake-up isn't triggered by that step. The rest is placed on the map and triggers it.
- The bill list search can find an item whose only route leaves the search radius, which the game's own walk would not. It is a trim, so this is a choice.

**Idea checked and dropped:** the anima tree loop in meditation. It covers about 49 cells, and your notes already say it isn't reached.

---

## 7. Suggested order of work

1. HOOK-5: the quickest to confirm by eye, and small.
2. HOOK-1: one formula, helps both behaviour and speed.
3. HOOK-2 and HOOK-6 together: same file, same test.
4. HOOK-3, birds first. Then decide with the player how far hostile pawns should go.
5. HOOK-4.
6. SPEED-A: only the readings, in a session with building work. Decide after that.
7. SPEED-B: one timing run, then the player's call.
8. SPEED-C: if panning still feels uneven.

---

## 8. Coverage

- **Compared method by method:** every hook that skips, replaces, copies or changes a game method, including the ones behind HOOK-1 to HOOK-6 and the list in section 6.
- **Read lightly:** game reset, code pins, update watch, automatic compatibility, hook switching, rewrite detection and late checks. I read what they do, not every branch.
- **Not compared this time:** profilers and timers, test classes, the settings window (`Mod.cs`).
- **Can't be checked from this archive, because it is other mods' code:** the Combat Extended parts (lighting, suppression, deferral, turret beat, loadouts), the three save trims for other mods' grids, Dubs Bad Hygiene, Vehicle Map Framework, Simple Baby Carry and Dark Ages. HOOK-3 may also apply to components from other mods.
- **Not in the archive:** the game's XML. It decides which creatures carry which components, and which wander pace each think tree sets.
