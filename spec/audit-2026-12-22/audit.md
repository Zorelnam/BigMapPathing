# Big Map Pathing: full code audit

- **Audited:** `main` at commit `55ac482` (v1.0.46), 2026-12-22. All line numbers are for that commit.
- **Compared with:** 34 decompiled files of RimWorld 1.7.5041, plus the repo's own spec, tracker and changelog.
- **For:** the main Claude Code session that works on the mod. This is a review. It holds no patches; each finding ends with a direction and a way to verify it.
- **Nothing here was tested in the game.** Labels say what each claim rests on:
  - *Confirmed*: follows from the mod's code and the game's code, both read.
  - *Suspected*: the code points to it, but one fact is missing. The fact is named.
  - *Measured*: I ran it, on a 4-core Linux machine with .NET 8 (the game runs .NET 10 on other hardware). Use the size, not the digits.
  - *Reasoned*: no measurement behind the gain.

---

## 1. Summary

The mod is in good shape. The copied game methods still match the game, the caches are cleared where they should be, and most of what I suspected turned out fine when checked (section 6). I found **one bug the player could see** and it needs a quick look in the game, a handful of small confirmed bugs, and no large tick-time win that is certain.

**Do first**

1. **BUG-1, colonist bar picture.** Since v1.0.38 the render target is probably never put back to the screen. If so, everything the interface draws after the bar goes missing for one frame, 4 times a second on Balanced and 2 times on Maximum. The player's visual check was before that change. One log line settles it.
2. **BUG-2, the "sleep until something appears" trims wake for nothing.** Region rebuilds call the same `ListerThings.Add` that the wake-up hooks listen to. This is confirmed in the game's code and it weakens `refuelWake` and `billWake` most on busy, building colonies.
3. **BUG-3, idle Combat Extended turrets.** The 15-tick beat is only safe while CE asks for a target on every tick. If a CE update adds its own interval, most idle turrets would never find a target and nothing would report it. Check the installed CE, then add a safeguard.

**Best speed ideas**

1. **SPEED-1, loading time (measured).** The all-or-nothing patch groups re-read every patched method of every mod, 59 times over. In a stand-in test this cost 61 ms per group with 1,200 patched methods, so about 3.7 s of loading.
2. **SPEED-2, path data clean-up (measured).** On a 1000x1000 map the game wipes a table sized for the whole map after every path update: 0.23 ms each time, on the main thread. Whether it passes your 0.05 ms per tick bar depends on how many ticks have path requests. Your path stats file already holds that number.
3. **SPEED-3, whole-map cost grids (reasoned, possibly the largest).** Any changed cell throws away every cost grid, and each distinct kind of path request then recomputes the full map, one after the other. Needs measuring first, and seven more game files.

| Kind | Confirmed | Suspected or latent |
|---|---|---|
| Bugs | 7 (BUG-2, 4, 5, 6, 7, 8, 12) | 5 (BUG-1, 3, 9, 10, 11) |
| Speed ideas | 3 measured (SPEED-1, 2, 11) | 8 reasoned |
| Test gap | 1 (TEST-1) | |

---

## 2. Ranked list

### Bugs

| ID | What | Severity | Confidence | Settings |
|---|---|---|---|---|
| BUG-1 | Bar picture: render target not restored when it was the screen | High if real (visible flicker) | Strong suspicion | `barPictureMs` > 0: Balanced, Maximum |
| BUG-2 | Refuel and bill wake-ups fire on region rebuilds | Medium (lost speed, no wrong result) | Confirmed | `refuelWake` (Balanced, Maximum), `billWake` (Maximum) |
| BUG-3 | CE turret beat uses its own phase; breaks silently if CE changes its call | High if CE changes, none today if CE calls every tick | Latent, needs CE source | `ceTurretIdleBeat`: Balanced, Maximum, with CE |
| BUG-4 | Mod update watch: message, label, list and "previous" listing are wrong since it became report-only | Low (misleads the player and you) | Confirmed | always on |
| BUG-5 | `billWake` ignores packed-up ingredients | Low | Confirmed | `billWake` |
| BUG-6 | `billWake` ignores other maps while bills may use them | Low | Confirmed | `billWake` + `compatBillsAllMaps`, 2+ maps |
| BUG-7 | Nearby-cell search: a difference its own comment calls normal switches it off | Low | Confirmed contradiction | self-checks on |
| BUG-8 | Plant batching at 3, 5 or 6 turns always samples a plant at the same hours | Low (growth skew) | Confirmed by arithmetic, size needs `Plant.cs` | slider only, no preset |
| BUG-9 | Changed-section check decides "safe" once and never again | Low | Confirmed gap, no known mod triggers it | `fastSectionScan` |
| BUG-10 | A transpiler's error path can return half-edited code | Low, latent | Confirmed by reading | only after a game change |
| BUG-11 | Near-view list misses a move between a map's removal and the next drawn frame | Very low | Confirmed gap | 2+ maps |
| BUG-12 | Shared error key, stale comment | Trivial | Confirmed | none |

### Speed

| ID | What | Expected gain | Exact? | Basis |
|---|---|---|---|---|
| SPEED-1 | Patch groups re-read all patches 59 times | Seconds of loading, no TPS | Yes | Measured on a stand-in |
| SPEED-2 | `cellDeltaSet.Clear()` wipes about 4 MB per path update | 0.23 ms per update at 1000x1000, 0.007 ms at 325x325 | Yes | Measured |
| SPEED-3 | Whole-map cost grids recomputed after any change | Unknown, measure first | Can be | Reasoned |
| SPEED-4 | Area changes replayed since loading (your own lead, never closed) | Grows with the session | Yes | Your finding, no file |
| SPEED-5 | "Everything on the map" scans when one match exists | About 23 ms per search while a match exists | Can be | Your own timing |
| SPEED-6 | Bill list search checks every candidate before picking the nearest | Unknown | Trim already | Reasoned |
| SPEED-7 | Seven trims still hooked while off | Small | Yes | Reasoned |
| SPEED-8 | Pawns stepping through a cell expire its beauty and storage memo | Small, counters exist | Yes | Reasoned |
| SPEED-9 | Bench pre-check counts products before the cheap tests | Small | Yes | Reasoned |
| SPEED-10 | Ice tracker re-scans 1,024 cells every tick forever | Very small | Yes | Reasoned |
| SPEED-11 | Spawned-thing search: compare four at a time | 71 to 38 µs per removal, strict mode only | Yes | Measured |

---

## 3. Bugs in detail

### BUG-1. Colonist bar picture: the screen may never be put back as the drawing target

- **Where:** `Source/BarPicture.cs`, `Bar_Finalizer`, line 188. Also `Bar_Prefix` lines 147-148 and 155.
- **When:** every redraw of the picture, so every 250 ms on Balanced and 500 ms on Maximum, with the mouse away from the bar.
- **Confidence:** strong suspicion. One fact is missing: what `RenderTexture.active` returns on this engine while the interface is drawn.

**What happens**

1. On a redraw frame the prefix stores the current target in `prevActive` and makes the picture the active target.
2. The game's bar draws into the picture.
3. The finalizer puts the old target back **only if `prevActive != null`**.
4. In Unity a null active render texture means "the screen". That is the normal state in a built game during interface drawing. So in the normal case the condition is false and the picture stays the target.
5. The finalizer then draws the picture (line 190), into itself rather than onto the screen.
6. Everything drawn later in the same repaint also goes into the picture, until something else changes the target.

**What the player would see:** on each redraw frame the bar and everything drawn after it are missing for one frame, which reads as a flicker 2 to 4 times a second. The picture shown until the next redraw could also contain pieces of other windows.

**Evidence**

- `git log -S'prevActive != null'` gives one commit: `cf7539e`, v1.0.38. The version before it restored without a condition (`if (__state == 1) RenderTexture.active = prevActive;`).
- The catch path at line 155 still restores without a condition, so the two paths disagree.
- The player's visual check (ADR-0073) led to v1.0.35, three versions earlier. v1.0.36 to v1.0.38 are marked "Not tested in game".
- The v1.0.40 review checked the bar's bookkeeping order, not this line.
- I found no later note in `open.md`, `findings.md` or the changelog of anyone looking at the bar on v1.0.38 or newer.

**Why it might not be real:** the game runs on Waylith with its own Unity layer. If that returns a real object for the screen, the condition is true and all is well. A crash-free test day proves nothing here, since nothing throws.

**Direction:** restore whenever state is 1, null included, and clear the stored reference afterwards in every case. Do it before anything else in the finalizer that could throw.

**Verify:** log once whether `prevActive` is null at the first capture. Then look at the bar and an open window for ten seconds on Balanced with the mouse in the map's centre. A screen recording stepped frame by frame is the sure way.

**Risk to exact results:** none, this is interface only.

---

### BUG-2. Refuel and bill wake-ups fire when regions are rebuilt

- **Where:** `Source/RefuelWake.cs` line 60 (hook), 144-157 (`Seen`), 167-171. `Source/BillWake.cs` lines 44-45, 108-126, 128-132.
- **When:** `refuelWake` on (Balanced, Maximum) or `billWake` on (Maximum), with at least one sleeper.
- **Confidence:** confirmed from the game's code.

**What happens**

1. Both features hook `ListerThings.Add` to learn that a thing appeared on the map.
2. The game has two kinds of `ListerThings`: one per map and one per region.
3. `RegionListersUpdater.RegisterInRegions` (game file, lines 28-44) calls `Add` on each region's own lister. `RegisterAllAt` does that for every thing in a cell when regions are rebuilt.
4. Neither postfix looks at which lister was called. `Thing.MapHeld` gives the right map, so the thing passes as "just appeared".
5. Any region rebuild (a wall, a door, a mined rock) around existing fuel or ingredients wakes every sleeper that accepts that kind.

**Effect:** the results stay right, since waking early only costs a search. But the saving disappears on exactly the colonies that build a lot. It also hides itself: the "woken" counter looks healthy.

There is a second, smaller cost. The postfixes run for each region a thing touches, so one spawn is examined several times.

**Why the sleeper matters even though the fuel exists:** a building sleeps because its search found nothing *usable*. Fuel that is forbidden, reserved or out of reach is still in the regions, and each rebuild near it wakes the building for the same failed search.

**Direction:** act only when the instance is the map's own lister. The `use` field, or a reference comparison with `t.Map.listerThings`, tells them apart. The check should come before everything else in the postfix, because region registration is frequent.

**Verify:** count wakes with `Woken` over a test day before and after. For a direct test: one empty refuelable building, forbidden wood in a stockpile, then build and remove a wall next to the wood. The building should stay asleep.

**Risk to exact results:** none. These are trims, and the map lister still reports every real spawn.

---

### BUG-3. The CE turret beat has no protection against a change in Combat Extended

- **Where:** `Source/TurretIdle.cs` lines 57-63.
- **When:** `ceTurretIdleBeat` on (Balanced, Maximum) with Combat Extended.
- **Confidence:** latent. The current code is fine **if** CE calls `TryFindNewTarget` on every tick for an idle turret, as the file's comment says. I had no CE source to confirm it.

**What happens**

1. The prefix lets an idle CE turret search only when `(now + thingIDNumber) % 15 == 0`.
2. The game's own spacing, `IsHashIntervalTick`, uses a **hash** of the id, so its phase is different from this one.
3. If CE itself starts calling only every N ticks, both conditions must hold on the same tick. They depend on fixed offsets, so for a given turret they either line up regularly or never do.
4. With N = 15, about 14 of 15 turrets would never search again while idle. With N = 10, about 4 of 5 would not.
5. A turret that never searches never gets a target. It stays silent through a raid.

**Why nothing would catch it:** the mod update watch fingerprints `TryFindNewTarget`, which is the hooked method. It does not fingerprint the turret's `Tick`, where a new interval would be added. This trim has no self-check.

**Direction:** remember the tick of the last search that was let through per turret, and allow a search when 15 or more ticks have passed. That works whatever spacing CE uses. The dictionary for the other turret trim already exists.

**Verify now:** open CE's `Building_TurretGunCE.Tick` and look for `IsHashIntervalTick` around the call to `TryStartShootSomething` or `TryFindNewTarget`. If there is one, this is an active and serious bug.

Without the source, the counters show it too: with the beat on, `CeBeatSkips` should rise about 14 times as fast as idle searches are let through, and the combat profiler's `TryFindNewTarget` row should show roughly one call per idle CE turret per tick with the beat off.

**Risk:** none for results that are right today. It stays a trim.

---

### BUG-4. Mod update watch: what it says no longer matches what it does

- **Where:** `Source/CopyPins.cs`, class `ModPins`: lines 173, 181-197, 199-210, 212-222. `Source/Mod.cs` line 1040.
- **When:** any watched mod changes.
- **Confidence:** confirmed.

Since v1.0.44 the watch only reports. Five leftovers from the earlier design remain:

1. **The accept message is wrong.** `Accept()` (line 209) says "those speed-ups come back after a restart". Nothing was switched off.
2. **The label is wrong.** `Mod.cs` line 1040 still says "that speed-up stays off until it has been re-checked".
3. **Accepting doesn't clear the warning.** `Accept()` does not empty `Off`, so the tab goes on saying the code looks changed and the button stays.
4. **The list doubles.** `Check()` runs at every game load through `LateChecks.Run`, and line 173 appends to `Off` each time. Three loads give the same line three times.
5. **The evidence is overwritten.** `WriteDump` (line 212) also runs at every load and copies `_now` over `_prev`. After a second load in the same session both files hold the new code, so the comparison that the warning asks for is gone.

`TakeOut` (line 181) and `removed` (line 108) are unused now.

**Direction:** clear `Off` at the start of `Check()` and in `Accept()`. Correct the two texts. Rotate `_prev` only when the content differs from `_now`, or once per session. Point 5 matters most, because it destroys what you would need for the re-check.

**Verify:** edit one fingerprint in the pins file by hand, load a save twice, and look at the tab and the two listing files.

---

### BUG-5. Sleeping bills don't notice packed-up ingredients

- **Where:** `Source/BillWake.cs` line 113.
- **When:** `billWake` on, a bill whose missing ingredient can be a minified building or item.
- **Confidence:** confirmed.

`Seen` asks whether `wakeDefs` contains `t.def`. For a packed-up thing that is `MinifiedThing`, never the kind inside. v1.0.25 (audit C1-3) made both counts look inside packed-up things, and `RefuelWake` line 149 uses `GetInnerIfMinified()`. This one place was missed.

**Effect:** the bill waits for the 2,500-tick limit, where the game retries after 500 to 600 ticks. It is rare, since few recipes take such ingredients.

**Direction:** test the inner kind, as `RefuelWake` does.

---

### BUG-6. Sleeping bills only listen to their own map

- **Where:** `Source/BillWake.cs` line 118.
- **When:** `billWake` on, `compatBillsAllMaps` active (Vehicle Map Framework), two or more maps.
- **Confidence:** confirmed.

With `compatBillsAllMaps` a bill goes to sleep only when **no** map has the ingredient (`BillScan.Exists`, lines 381 and 407-411). But the wake-up skips every bill whose map is not the map of the new thing. An ingredient that appears on a vehicle's map leaves the bill asleep until the 2,500-tick limit.

**Direction:** skip the map comparison while that option is active.

---

### BUG-7. Nearby-cell search: a difference described as normal turns it off

- **Where:** `Source/NearCellFast.cs` lines 61-65, `Source/Guard.cs` line 156.
- **Confidence:** confirmed contradiction. I can't say which side is right without `CellFinder.cs`.

The comment says the game "can succeed where the fast version doesn't", because its region walk passes doors a pawn may only end at. The code gives that case its own name, "near-cell search (vanilla found more)". `Guard.cs` then maps that name to the same switch as a real error, so the first expected difference turns the speed-up off for the session.

Either the comment is right, and then the feature is not "same odds" in that case and should not trip. Or the comment is out of date, and then it should go.

**Low stakes:** by your own audit (B7) the game's only caller is the entity swarm.

---

### BUG-8. Plant batching: some slider values always meet a plant at the same hours

- **Where:** `Source/PlantBatch.cs` line 47, `Source/Mod.cs` line 833 (slider 1 to 8).
- **When:** `plantBatch` set by hand to 2, 3, 5 or 6. Presets use 4 and 8 and are fine.
- **Confidence:** the timing is confirmed by arithmetic. The size of the effect needs `Plant.cs`.

A plant's slow update comes every 2,000 ticks, so 30 times a day. Batching runs it every N-th time. When N divides 30, the batched update falls on the same hours every day, forever:

| N | Different hours of the day a plant is ever updated at |
|---|---|
| 1 | 30 |
| 2 | 15 |
| 3 | 10 |
| 4 | 15, spread over 2 days |
| 5 | 6 |
| 6 | 5 |
| 7 | 30, spread over 7 days |
| 8 | 15, spread over 4 days |

Growth depends on light and on resting at night. With N = 6, a given plant is sampled at 5 fixed hours, and whether 2 or 3 of them are in daylight stays the same for its whole life. Over many plants it averages out. Per plant it is a lasting advantage or handicap, which the tooltip's "they end up in the same place" doesn't cover.

**Direction:** offer only 1, 4, 7 and 8, or shift each plant's phase by a different amount each day. The first is the leaner choice.

---

### BUG-9. The changed-section check is judged once and never again

- **Where:** `Source/DrawFast.cs`, `Safe()`, lines 77-101. Compare `DrawSafe()` at 271-326 and `NearThings.Safe()` at 117-152.

v0.94.6 found that some mods patch drawing code in the middle of a game, and made the other two checks look again every 10 seconds. `Safe()` still keeps its first answer for the session. If a mod later patches `MapMeshDrawerUpdate_First` or `Section.TryUpdate`, the fast check goes on skipping unchanged sections, and that mod's code is not called for them. The sampled self-check would notice only if the game's own call redraws something.

I know of no mod that does this. **Direction:** use the same cheap patch-count comparison as the other two.

---

### BUG-10. A failed rewrite can hand back changed code

- **Where:** `Source/ColonyFast.cs`, `ValidateThing_Transpiler`, lines 697-698 and 707-711.

Line 698 changes a branch target inside a loop that can still throw on a later instruction ("extra branch in the job part"). The catch then returns the same list, with the first change in it, while the log says "not applied". The label it now points to is never placed, so the method would fail to compile rather than misbehave. The group's own rollback would probably catch that.

It can't happen on 1.7.5041, where the shape matches. **Direction:** check everything first, change afterwards.

---

### BUG-11. Near-view list: a small window after a map is removed

- **Where:** `Source/NearThings.cs` line 64 and line 286.

`ForgetMap` clears `current` for **any** removed map. `Position_Postfix` does nothing while `current` is null. Until the next drawn frame, a thing other than a pawn that moves on another map is not queued for re-sorting, and keeps its old place until it moves again. If no map is drawn while the world view is open, the window can be long (I had no `Map.cs` to check). Projectiles move again on the next tick, so in practice nothing shows. At worst the self-check trips the feature.

**Direction:** clear `current` only if it belongs to the removed map, or don't gate on it.

---

### BUG-12. Trivial

- Error key `77140502` is used in three places: `GameReset.cs` lines 88 and 119, and `WorldTrims.cs` line 328. The first one to fire silences the other two. (`77140501` is used twice as well.)
- `WinterTrims.cs` lines 12-16 still describe the skip before v1.0.27 narrowed it to exactly full cells that can hold snow.
- `.freezes-add.md` in the repo root looks like a leftover working note from v0.84.1.

---

## 4. Speed ideas in detail

### SPEED-1. Loading: each patch group re-reads every patched method in the game

- **Where:** `Source/Patches.cs`, `Try` at lines 20-36 and `Ours` at lines 222-233.
- **When:** every start of the game, any preset.
- **Gain:** loading time only. No effect on TPS.

**Cause.** Since v1.0.23 (audit A3) a failed group is taken back whole. To know what a group added, `Try` calls `Ours(harmony)` before each of the 59 groups. `Ours` calls Harmony's `GetPatchedMethods()`, which reads the patch record of **every method patched by any mod**, and then reads ours a second time. Each read unpacks a stored record, which is slow.

**Measured** with the public Harmony 2.4.1 on .NET 8 and generated methods with one or two patches each:

| Methods patched by all mods | One call | 59 groups |
|---|---|---|
| 300 | 17 ms | about 1.0 s |
| 600 | 41 ms | about 2.4 s |
| 1,200 | 61 ms | about 3.6 s |

The game ships a different Harmony build (3.0), so measure there. Two of your own notes point the same way: Harmony's unpatch costs about 0.5 s per call on the player's list. How many methods are already patched when this mod loads depends on its place in the load order.

**Direction:** the "before" list is needed only when a group fails. Options, leanest first:

1. Give each group its own Harmony id (`gabri.bigmappathing.<group>`), as the trims already have, and take the whole id back on failure. Every "is this ours?" check already uses `StartsWith`. Check the few places that compare with the plain id.
2. Keep one running list of what was patched, and look for the difference only in the catch.

**Verify:** one stopwatch around `Patches.Apply`, before and after. Then make one group throw on purpose and confirm that its patches are gone.

**Risk to exact results:** none.

---

### SPEED-2. Path data: a table the size of the map is wiped after every update

- **Where:** game code, `PathFinderMapData`: constructor lines 63-64, `GatherData` line 239 (`cellDeltaSet.Clear()`).
- **When:** each tick with a path request. Also each `FindPathNow` call on a tick that has not gathered yet.
- **I found no mention of it** in the spec, docs or changelog.

**Cause.** The constructor reserves room for every cell of the map in `cellDeltaSet`. Clearing a .NET `HashSet` wipes its whole bucket table however few items it holds. This is the same mechanism that v0.88 fixed in `ConnectivitySource`, in a different set.

**Measured** (median, same element size, table pushed out of cache between runs):

| Map | Clear, any number of changed cells | Remove 10 cells one by one | 1,000 cells | 15,000 cells |
|---|---|---|---|---|
| 250x250 | 4 µs | under 1 µs | 9 µs | 167 µs |
| 325x325 | 7 µs | under 1 µs | 9 µs | 154 µs |
| 1000x1000 | **0.23 ms** | under 1 µs | 10 µs | 398 µs |

**Is it worth building?** It passes the 0.05 ms per tick bar when at least about one tick in five has a path request. Your December 8 test measured about 2.5 updates per second on a quiet map, and at that rate it is worth only about 0.6 ms per real second. A colony with many pawns, animals or raiders asks far more often. The path stats file has `requests` and `gatherMsPerSec`: read them from a 1000x1000 run before deciding. On the 325x325 colony it isn't worth it.

**Direction:** when few cells changed, take them out of the set one by one; when many did (somewhere around 5,000 to 8,000 by the numbers above), clear as now. Mind the order: the game empties the **list** first (line 238), so the cells have to be used before that. The other route is to swap the set for a small one, but it grows and stays large after one big burst such as snowfall.

**Side benefit:** the reservation in the constructor holds roughly 36 MB per 1000x1000 map (24 MB for the set, 12 MB for the list, by element size).

**Verify:** compare `gatherMsPerSec`. For exactness, the set must be empty after each update; a debug check of `Count == 0` is enough.

**Risk to exact results:** none. The set only prevents double entries.

---

### SPEED-3. Whole-map cost grids: one changed cell throws all of them away

- **Where:** game code, `PathFinder`: `PathFinderTick` lines 293-297, `RecycleGridJobData` 357, `ScheduleGridJobs` 416, `ScheduleGridJob`. `PathFinderMapData.GatherData` line 212.
- **When:** any tick with path requests after anything changed.
- **Confidence:** the structure is confirmed from the code. The cost is unknown.

**What the game does**

1. Each distinct kind of request needs its own cost grid. The kind is travel mode, tuning, customizer, **allowed area** and avoid grid. So colonists with different allowed areas need different grids.
2. A grid covers every cell of the map: one million at 1000x1000.
3. If any cell changed since the last update, all grids are dropped.
4. "Changed" is generous. A reservation on a thing, a building losing hit points and a pawn starting to haul to a frame all mark cells, whether or not a cost changed.
5. The grids needed in a tick are computed **one after another** (each job waits for the previous one), and every path search waits for the last.
6. The next tick begins by waiting for all of it, on the main thread.

**Directions, from small to large**

1. *Skip needless drops:* find out whether any source value changed at the marked cells. If none did, keep the grids.
2. *Update in place:* recompute only the marked cells in the grids that exist, and keep them.
3. *Leave as is*, if measuring shows little.

**Measure first.** `Stats` already counts `gridJobs` (`Patches.cs` line 336). What's missing is the time the main thread waits in `ForceCompleteScheduledJobs`, and how many distinct kinds appear per tick. One timer row and one counter answer it.

**Risk to exact results:** real. A grid also depends on things outside the marked cells: the drafted flag, faction, lord grid, area edits, darkness. Option 2 must prove that each source reports every change. It would need the same sampled comparison as the fast search.

**Files needed:** see section 9.

---

### SPEED-4. Your own open lead: area changes replayed since loading

- **Where:** game code, `AreaSource.areaToDeltas`. Your notes: `findings.md` lines 53-55, changelog v0.88.1.

You found that this list is never emptied and that every path update replays every area change since loading. v0.88.1 added a readout, v0.88.2 saw no update slow enough to print it, and the matter was not picked up again. I found no verdict in `open.md` or the tracker.

It is worth closing, because the cost grows with play time and with area painting. Short test sessions are the wrong place to see it.

**Direction:** print the backlog number (`GatherProbe.Describe` already works it out) once at the end of a long play session. If it is in the tens of thousands, it deserves a fix. If it is a few hundred, write that down and close it.

---

### SPEED-5. "Every thing on the map of class X" scans, when one X exists

- **Where:** `Source/LazyScan.cs`, `Postfix`, lines 124-133.
- **When:** `fastLazyScans` on (default) and a mod with such a scan.

The speed-up answers at once when no thing of the class exists. As soon as **one** exists, the game's full walk over about 1.4 million things runs again for each search: 23 ms by your own timing for the modded firefighting job. So the saving stops at the moment a fire starts, when every firefighter searches at once.

**Direction:** build the result from the per-kind lists that the check already visits, when they hold few things. Order matters for ties, since the search keeps the first of equal distances. Sorting the few matches by their place in `AllThings` keeps it exact. With more than a handful, let the game walk.

**Relation to ADR-0057:** v1.0.9 to v1.0.14 had a cut-down list for corpse hauling. It was removed because it always stood aside there and that job costs about 0.024 ms per tick. This is a different target with a known 23 ms cost, but the same kind of mechanism. **First check** whether the firefighting mod is still on the player's list.

**Verify:** start a fire on a test map and read that job's row in `work_givers.csv`.

---

### SPEED-6. Bill list search checks everything before it picks the nearest

- **Where:** `Source/BillScan.cs`, `ListSearch`, lines 486-530.
- **When:** `billListSearch` (Maximum).

Every thing of every allowed kind gets the full test: usable for the bill, in range, not forbidden, reservable. Then all survivors are sorted by distance. After that the search usually stops at the first few. A stone-cutting or butchering bill on a big map can have thousands of candidates.

**Direction:** collect with the distance alone, order by distance, and run the full test while walking nearest first. The count that decides "nothing there at all" (`kindHits`) is only needed when no candidate passes, so it can be worked out then. `NearestOrder` already does this kind of walk and is tested offline.

**Measure first:** `bills.csv` shows the time per search. The mod's own notes put cooking at 0.04 to 0.2 ms, so only bills with very long lists would gain.

---

### SPEED-7. Trims that stay hooked while switched off

ADR-0068 moved twelve trim groups to "hooked only while on". These did not move:

| Trim | Hooks left in | Where |
|---|---|---|
| Plant batching | `Plant.TickLong` prefix and finalizer, `GrowthPerTick` and `CurrentDyingDamagePerTick` postfixes | `PlantBatch.cs` 29-35 |
| Herds | 7, among them `JobTrackerTickInterval`, `StartJob` and `TakeDamage` | `HerdLod.cs` 586-598 |
| Wander jumps | `Pawn_PathFollower.StartPath` | `WanderJump.cs` 49 |
| Idle turrets | `TryFindNewTarget`, game and CE | `TurretIdle.cs` 37-40 |
| Refuel wake | 11, among them `ListerThings.Add` | `RefuelWake.cs` 56-68 |
| Bill wake | 4, among them `ListerThings.Add` | `BillWake.cs` 41-50 |
| Starving-scan sharing | part of `StarvingFoodScan`, which is an exact speed-up | leave |

Plant batching is the one most worth moving. With 310,000 plants about 155 of them update per tick, and each pays for four idle hooks. That is a few microseconds per tick, below the bar, so do it for tidiness or not at all. Note that wander jumps share the herd hooks (`HerdLod.cs` 632-639), so those two need one common group.

---

### SPEED-8. A pawn's step expires the cell's beauty and storage memo

- **Where:** `Source/ColonyFast.cs` line 291, `GridCell_Postfix`.

The hook on the thing grid marks a cell as changed for anything that enters or leaves it, pawns included. A walking pawn marks two cells per step. Pawns don't count for beauty (your own `Cacheable` skips that category) and don't block storage. So memos are lost where they are used most: around the colonists who look at them.

**Direction:** return early for pawns. **Before that**, confirm in `StoreUtility.NoStorageBlockersIn` and `BeautyUtility.CellBeauty` that no pawn is read. I worked from your notes there, not from the files.

**Measure first:** the hit and miss counters exist (`BeautyHits`, `BeautyMisses`). If the hit rate is already above about 90%, drop this.

**A related limit:** any region rebuild or roof change expires the beauty of **every** cell on the map (`BumpAll`, line 256). On a colony that is always building, that could matter more than pawns. The same counters tell.

---

### SPEED-9. Bench pre-check: the costly question comes first

- **Where:** `Source/BillPrecheck.cs`, `AnyIn`, lines 226-238.

`AnyShouldDoNow` runs before the cheap tests. For "do until you have X" bills it can count products over the map. Then `ShouldDoNow` is asked again for each bill. v1.0.25 (C1-8) already moved the cheap tests ahead **inside** the loop, but not ahead of this line.

**Direction:** look for a bill this colonist could do first, and ask the costly question only for that one. Two early answers depend on the old order (no fuel, and a bill that can never be completed). Both only mean "let the game search", so they can stay behind the costly test.

**Expected:** small. The game's own search asks the same question again for each bench.

---

### SPEED-10. Ice tracker's endless re-scan

- **Where:** `Source/FastIce.cs` line 143.

With Odyssey, 1,024 cells are re-read every tick, all game long, on every map. Since v1.0.23 new ice and water are added the moment they appear, so this pass now only **removes** cells whose ice has melted. A slower pass (every 10th tick), or one that runs only after ice was removed, gives the same visits, or a few harmless extra ones.

**Expected:** a few microseconds per tick. Take it only if you're in the file anyway. More visits mean more random draws, which is already accepted for this feature (ADR-0063).

---

### SPEED-11. Strict mode: compare several entries at once

- **Where:** `Source/FastSpawnedRemove.cs`, `LastIndexOfRef`, lines 40-48.
- **When:** only with `spawnedUnordered` off. The default is on and doesn't use this.

On a 300,000-entry list the current loop took 71 µs per search, and a four-at-a-time version 38 µs, with no differences in 1,000 searches. Moving the rest of the list down after the removal costs extra in both cases. The default mode avoids all of it, so this helps only players who choose strict order. Low priority.

---

## 5. Tests

### TEST-1. The list-removal test hardly touches the code it is meant to test

- **Where:** `Tests/listtest/Test.cs`, `Source/FastListRemove.cs` (`MinIndexedCount` = 2048).
- **Confirmed by running it:** `ops=600000 mismatches=0 rebuilds=268 fastHits=2435 smallScans=296677`.

The interesting part of this speed-up is the position index, which is used only above 2,048 entries. One operation in a hundred empties the list, so every list becomes tiny within the first hundred or so steps and rarely grows back. About 99% of the removals in the test take the plain small-list route.

There were no mismatches in the 2,435 indexed removals either, so this is a gap in proof, not a sign of a bug.

**Direction:** make the clearing far rarer, or clear only in some trials, and have the test fail when `fastHits` stays under a set share.

### What I ran

| Check | Result |
|---|---|
| `Tools/run_tests.sh` (listtest, gastest, neartest) | all pass |
| fingertest | skipped: needs .NET 10 and the game's Harmony |
| conntest | 0 mismatches |
| spawntest | 0 mismatches |
| equivtest | 6,000 searches, 0 mismatches. It tests a copy of the code inside the test, as your script notes |
| `Tools/bugcheck.py` | no findings |
| Build of the mod | not run: the game's files aren't here |

---

## 6. Checked and found right

These I tried to break and could not. They need no action, and the list is here so nobody spends time on them again.

**Paths and map**
- Fast search against `PathFinderJob.Execute` 1.7.5041, including the stamps and the reopening tolerance.
- Path buffers: trimming, the 250-tick window and disposal.
- Connectivity update, position index with outside edits, unordered removal with its fallback.
- Gas sweep, ice marking, plant region walk, cluster index, lower-order memo, district bookkeeping.
- Reservation index and running last behind other mods. Region-move skip.
- v1.0.46's fix for worn clothes on corpses.

**Colony**
- Beauty and storage memos, mood update, mood total.
- Map-wide search order, hunting check, fuel search, work memory, work scan filter.
- Merge counts, drill, repair and fire-start checks, comfortable temperature.
- Starving-animal scan and nearest-first order. Outfit picks and required clothes. Pawn list reuse.
- Quest pick: dropping a failed pick and picking again by weight keeps every quest's odds.
- Wealth base prices, held pawns. Item access tables follow the game's list and are rebuilt when it changes.

**Nature and world**
- Light ticks, herd and loner order, beat catch-up, wander jump limits.
- Thinning, corpse clean-up, both mothballing options, idle ideologies.

**Drawing and interface**
- Label pass, section spreading, text sizes, alert and portrait limits, menu limit, steady frame rate.
- The bar picture's bookkeeping matches `ColonistBarOnGUI` line by line. Group-frame clicks are left out correctly, since they do nothing on a repaint.

**Other mods and safety**
- CE deferral, suppression, lighting and loadout reuse. DBH, Dark Ages rocks, Simple Baby Carry, Vehicle Map Framework.
- Save trims, real-time autosave, Auto/On/Off choices, presets, game reset, guards.
- Profilers, test runner and test day. I found no bug in the restore of settings and mod list.

---

## 7. Ideas considered and dropped

| Idea | Why not |
|---|---|
| Door and pawn cost grid, built per path search | Your K7 measured 0.004 ms per tick and closed it. I agree for 325x325. Its arrays grow with the map, so on 1000x1000 it could be around ten times that. Glance at the existing row there, nothing more. |
| Refuel wake-up for filters made only of special filters | `ThingFilter` allows for it, but fuel filters in practice list kinds. The wait limit covers the rest. |
| Forget only one pawn's comfortable temperature instead of all | All of it costs 0.028 ms per tick by your timing. Below the bar. |
| Merge filter: drop stacks with no large enough partner | Stack sizes change without the list's version moving. It could hide a valid merge. |
| Stat reuse, power nets, faction relations, alerts, quest skips, pawn lookup tables | All measured and dropped in `features.md`. I have no new evidence against those verdicts. |
| Joining small files, shared stand-aside helper | ADR-0051. |
| Replacing the thing-grid bump with finer tracking per feature | More hooks for a gain nobody has measured. SPEED-8 first. |

**Where I differ from an earlier verdict**
- ADR-0073 rests on a visual check made before v1.0.38. I would treat the bar picture as unchecked until BUG-1 is settled.
- ADR-0068 lists its twelve groups as the ones worth moving. Plant batching was not on the list and is not named among the ones left out on purpose.

---

## 8. Suggested order of work

1. **BUG-1:** one log line, one look at the screen.
2. **BUG-3:** read CE's turret tick. Ten minutes, and it rules out a serious failure.
3. **BUG-2:** small change, and it makes two trims do what they promise.
4. **BUG-4, 5, 6:** small, in files you'd already have open.
5. **SPEED-1:** loading time on every start.
6. **Measure in the next test day,** all from existing files except one timer:
   - `requests`, `gatherMsPerSec` and `gridJobs` on a 1000x1000 map (SPEED-2, SPEED-3)
   - time spent in `ForceCompleteScheduledJobs` (SPEED-3, new timer)
   - the area backlog after a long session (SPEED-4)
   - beauty hit rate (SPEED-8)
7. Build SPEED-2 or SPEED-3 only if those numbers pass the bar.
8. **TEST-1** when next touching `FastListRemove`.

---

## 9. Open questions and files

**Questions**
1. What does `RenderTexture.active` return while the interface is drawn on Waylith? (BUG-1)
2. Does CE's `Building_TurretGunCE.Tick` call for a new target on every tick? (BUG-3)
3. Is the modded firefighting job still on the player's mod list? (SPEED-5)

**Game files that would let the next review go further.** The main session can read them itself if it has the full decompile.

| Files | For |
|---|---|
| `PathGridJob.cs`, `CostSource.cs`, `PerceptualSource.cs`, `BuildingSource.cs`, `FactionSource.cs`, `PersistentDangerSource.cs`, `AreaSource.cs` | SPEED-3, SPEED-4 |
| `Plant.cs` | the size of BUG-8 |
| `CellFinder.cs` | BUG-7 |
| `BeautyUtility.cs`, `StoreUtility.cs` | SPEED-8 |

---

## 10. Coverage

**Source: all 119 files read whole.** Together with Tests and Tools that is 128 C# files and 26,396 lines.

- **Paths and map:** Patches, FastSearch, PathBuffers, ConnectivityFast, FastListRemove, FastSpawnedRemove, NearCellFast, ReservationIndex, FastMembership, GroundFast, FastGas, GasScan, FastIce, PlantBfs, PlantBatch, ClusterIndex, StarvingFoodScan, NearestOrder
- **Colony:** ColonyFast, WorkSkip, WorkScanFilter, LazyScan, HuntCheckFast, FuelSearchFast, RefuelWake, BillWake, BillScan, BillPrecheck, MergeFast, SmallFast, ApparelFast, ReqApparelFast, PawnListReuse, MoodTotalFast, QuestPickFast, WealthPriceMemo, ItemAccessFast, MeditateTrim
- **Nature and world:** MapTrims, WinterTrims, Beats, Adaptive, WildlifeLod, HerdLod, WanderJump, WorldTrims, WorldPawnTrims, IdeoTrims
- **Drawing and interface:** DrawFast, NearThings, OverlayFast, SectionSpread, TextCache, UiTrims, UiHooks, BarPicture, CameraFeatures, ScreenTidy, FrameCap, PawnPrewarm, SpeedTrims, SpeedReadout
- **Other mods:** CeCompat, CEDefer, CeSuppression, CeLighting, CeFast, SbcCompat, VmfCompat, DbhCompat, DaRocks, CompatAuto, TurretIdle
- **Safety, saves, memory:** Guard, Verify, Rewrites, LateChecks, CopyPins, Fingerprint, GameWatch, GameReset, SaveTrims, AutosaveRealTime, MemoryWatch, GcTuner, GcEvents, Presets, Mod
- **Profilers and tests:** Profiler, Stubs, Stats, Events, RateLog, Hitches, TickPhases, Diagnostics, GatherProbe, SlowPathLog, PathHeatmap, AllocBias, LookupCounter, ModCost, CalmAB, and the Plant, Spike, Bill, WorkGiver, Ui, Combat, Save, Stat, Map, Pawn, Thing, Storyteller and MapGen profilers, TestBase, TestRunner, TestDay

**Also read:** all of Tests; all of Tools except `ModChecker/Program.cs`, where I read a bit over half (it is a separate program and never runs in the game); `build.sh`, `LoadFolders.xml`; the start of `About.xml`.

**Spec:** rules, architecture, tracker, open items and features in full; findings and overlaps in large part; about a dozen of the 79 ADRs, chosen by topic. The nine long audit files from December 19 were searched, not read through. If a finding here repeats something in them, their verdict should win unless the evidence above is newer.

**Limits**
- Hooks into Combat Extended and other mods were judged against this repo's own notes, because those mods' code was not available.
- Many of the patched game methods are in files I did not have. For those I relied on the spec's notes.
