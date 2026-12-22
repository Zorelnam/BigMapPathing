# Big Map Pathing: new places to look for speed

- **Reviewed:** `main` at commit `02f2eb4` (v1.0.51), 2026-12-22.
- **Compared with:** the unpacked game code for RimWorld 1.7.5041, and Combat Extended (CE) `v1.6.7.4.0`, commit `979aed6f0d`. CE line numbers are for that release. On branch `Development` (`6101cfe05`) the reload helper, the item tracker and the raiders' search differ only in a blank or unused line.
- **For:** the main Claude Code session. This is a review and holds no patches.
- **Question:** which costs in the game and in CE does the mod not cover yet?
- **Nothing was run in the game.** Labels:
  - *Confirmed*: follows from the code.
  - *Unmeasured*: the mechanism is confirmed, the size is not known.
  - *Model*: a number from a small stand-in program on another PC (.NET 10, desktop runtime, not Waylith). Repeat runs differed by up to a factor of three. Use these for order of size only.
  - *Guess*: my estimate, with no measurement behind it.

---

## 1. Summary

**Little is left that is clearly worth building.** For the end-game colony on 325x325, nothing below is proven to reach your bar of about 0.05 ms per tick. Three ideas are new and good enough to measure. Your existing profilers can judge all three in one play session.

1. **NEW-1: CE runs full path searches while colonists look for turrets to reload.** The result is compared with a limit that is practically never reached, so the search is almost always wasted. Expect short stutters after a fight. This is the best find.
2. **NEW-2: a room's quality and role are worked out from scratch after any item, filth or building in it changes.** The list of things in the room is rebuilt about 27 times for each update.
3. **NEW-3: every wall built or rock mined walks the whole outdoors several times.** This matters on 1000x1000. On 325x325 it is probably about a millisecond each time.

**The largest block is still the ~10 ms per frame that no timer explains.** Finding out what it is could be worth more than all the ideas here (section 5).

---

## 2. Ranked list

| ID | What | Where it applies | Label | Exact or trim | Weight |
|---|---|---|---|---|---|
| NEW-1 | Path searches during turret reload checks (CE) | After fights, any map size | Confirmed, unmeasured | Exact in part | Stutters; best candidate |
| NEW-2 | Room stats and role recomputed in full | Busy indoor rooms | Confirmed, unmeasured | Exact in part | Perhaps at your bar |
| NEW-3 | Outdoor region rebuilds | Building and mining, mostly 1000x1000 | Confirmed, size from a model | Exact | Medium on 1000x1000, low on 325x325 |
| NEW-4 | Raiders' ammo and weapon search tests distance last (CE) | Raids | Confirmed, unmeasured | Exact | Low, unless a raid shows otherwise |
| NEW-5 | CE's item lists are walked on every pick-up and drop | Many loose chunks, 1000x1000 | Confirmed, size from a model | Exact | Low |
| NEW-6 | World pawn clean-up does its first step in one tick | Old colonies | Suspected spike | Exact | Unknown |

---

## 3. Details

### NEW-1. CE finds a full path just to check a limit

- **CE:** `CombatExtended/Jobs/Utils/JobGiverUtils_Reload.cs`: `MaxPathCost` line 20, `FindBestAmmo` line 216, test at line 235, `GetPathCost` lines 244-255. Called from `CanReload` line 162 and again from `MakeReloadJob` line 48.
- **CE:** `CombatExtended/Jobs/WorkGiver_ReloadTurret.cs`, `HasJobOnThing` line 73, `JobOnThing` line 110.
- **Game:** `Verse/PathFinder.cs`, `FindPathNow` lines 559-599.
- **Mod today:** not covered. `CeFast` handles other ammo look-ups. `FindPathNow` isn't mentioned in any CE speed-up.

**What happens**

1. A colonist with hauling work looks for turrets to reload. For each turret that isn't full, and is closer than the best so far, CE searches for ammo.
2. For each ammo stack that is closer than the best so far, CE runs `FindPathNow`. That is a complete path search, on the main thread.
3. It uses only the total cost, and accepts the stack if the cost is at most 300,000.
4. When a turret is chosen, `MakeReloadJob` runs the same ammo search again.

**Why the search is almost always wasted**

- The ammo search is a "closest reachable" search, so the stack is already known to be reachable.
- "No path" gives a cost of -1, which also passes the test.
- The limit is 300,000. A normal route costs roughly 13 to 60 per cell, so it takes thousands of cells to reach that. The comment in CE says "2 ingame hours", which would be 5,000. The constant is 60 times larger, so this looks like a mistake in CE.

**Why each search is expensive**

- `FindPathNow` first finishes the path jobs that are under way.
- It asks for the `PassDoors` kind of cost grid. Colonists normally use another kind, so the first call in a tick often builds a new whole-map cost grid and waits for it. This makes it worse together with SPEED-A.

**How it grows:** with map size, the number of turrets that aren't full, and the number of ammo stacks of the wanted type. My guess is 5 to 15 path searches per reload job. After a fight with 30 turrets, that repeats for each job.

**Measure first**

- `work_givers.csv`: the row for `ReloadTurrets` already has `msTotal` and `maxMsOneScan`. Older files on your PC may hold the answer. Look for a session just after a fight.
- Add a count and time for `FindPathNow` when the caller is `GetPathCost`.
- Worth building if one scan often takes more than a few milliseconds.

**Direction**

- **Exact:** the ammo found depends on the pawn and the ammo type, not on the turret. Within one work search, the answer for the same pawn, cell and ammo type can be reused for the next turret and for `MakeReloadJob`. That removes most of the searches.
- **Not strictly exact:** leave out the cost test. Results are the same unless a route costs more than 300,000. I can't prove that never happens on a 1000x1000 map with a very slow pawn. Label it honestly if you choose this.

**Risks**

- If CE corrects the constant to 5,000, the test starts to matter and leaving it out would be wrong. The mod update watch must cover this method.
- Two other CE callers use the same method: turrets with a gunner (`Building_TurretGunCE.cs` lines 946-950) and defenders (`JobGiver_DefenderReloadTurret.cs` line 43).
- ADR-0049 says not to patch other mods' bugs. The reuse is a speed-up. The constant itself is CE's to correct, and you could report it to them.
- Saves are not touched.

---

### NEW-2. Room stats and role are recomputed in full

- **Game:** `Verse/Room.cs`: `Notify_ContainedThingSpawnedOrDespawned` line 645, `UpdateRoomStatsAndRole` line 859, `ContainedAndAdjacentThings` line 481. Called from `Verse/Thing.cs` lines 882 and 984.
- **Mod today:** not covered. The beauty memo covers `AverageBeautyPerceptible`, not the room's own beauty stat.

**What happens**

1. Any item, filth, building or plant that appears in or leaves a room marks the room dirty. Pawns, motes and projectiles don't.
2. The next time anything asks for the room's role or one stat, the game computes **all** room stats and **all** role scores (rooms up to 60 regions).
3. Nearly every role worker and several stat workers ask for the list of things in the room. That list is rebuilt from scratch each time, through a hash set.
4. The cleanliness stat asks for a stat of every item, building, plant and filth. The playroom score asks for another stat of every thing. The wealth stat needs a market value for each building and plant.

**Who asks:** crafting reads the workbench speed at every work update (`Verse.AI/Toils_Recipe.cs` line 111), and that reads the room role or a room stat. Mood checks, eating, food poisoning, joy and meditation ask too. The cost is hidden inside the stat, mood and job rows of your profilers.

**How it grows:** with the number of things in the room, and with how often they change. A big workshop that is also a store room is the worst case.

| Things in the room | List rebuilt once | 27 times (model) |
|---|---|---|
| 100 | 3 µs | 0.08 ms |
| 300 | 8 µs | 0.23 ms |
| 1,000 | 28 µs | 0.76 ms |

The stat look-ups come on top of this. My guess is 0.5 to 3 ms for one update of a room with a few hundred things.

**There is an upper limit from your own data.** All stats together cost 0.375 ms per tick in the end-game colony (ADR-0053), and the look-ups in here are part of that. So this can't be a huge cost.

**Measure first**

- `profile_stats.csv`: look at the rows for `Cleanliness` and `BabyPlayGainFactor`. In the game's code hardly anything else asks for these, so their counts show how often rooms are updated. The file lists only the 60 most expensive stats, so a missing row means that part is cheap.
- Then count and time `UpdateRoomStatsAndRole`, with the number of things and the caller.
- Drop the idea if it is below 0.05 ms per tick.

**Direction**

- **Exact:** build the list of things once per `UpdateRoomStatsAndRole` and hand it to every worker in that one call. This holds as long as no worker adds or removes things.
- **Not strictly exact:** compute only the stat or role that was asked for. Some stats depend on things that don't mark the room dirty, such as damage. The value would then be newer than the game's.

**Risks:** other mods add role and stat workers. The shared list must be read-only, and it must be dropped on any spawn. This is different from the rejected same-tick stat reuse: it reuses a list inside one call, not a stat value.

---

### NEW-3. A region rebuild walks the whole outdoors several times

- **Game:** `Verse/RegionAndRoomUpdater.cs`: `CombineNewAndReusedDistrictsIntoContiguousRooms` line 205, `FindCurrentRoomNeighborWithMostRegions` line 364, `FloodAndSetRooms` line 282, `NotifyAffectedDistricts...` line 305. `Verse/District.cs`: `Neighbors` line 122, `Notify_RoomShapeOrContainedBedsChanged` line 235. `RimWorld/FacilitiesUtility.cs` line 19.
- **Triggered by:** anything impassable, a door or a fence that appears or goes (`Verse/Thing.cs` lines 863 and 985), or a cell that becomes walkable or stops being so (`Verse.AI/PathGrid.cs` line 102). So every mined rock and every finished wall.
- **Mod today:** `fastDistricts` (v0.59) speeds up adding and removing regions. It doesn't touch the walks below.

**What happens after a change that touches the outdoors**

1. The game lists the neighbours of the outdoor district by going through **every region** in it.
2. It does the same walk a second time to find the room to attach to, and a third time when rooms merge.
3. It then goes through all outdoor regions again to tell beds, workbenches and facilities that sight lines may have changed. Every one it reaches drops its links and works them out again.
4. Step 3 can stop early, but only once all of them on the map were reached. It looks 9 regions deep from outdoor regions, so a base with inner rooms probably never gets there.

| Regions outdoors | About the size of | One rebuild (model) | Garbage |
|---|---|---|---|
| 1,000 | 325x325 | 1.2 ms | 0.1 MB |
| 10,000 | 1000x1000, low end | 9-17 ms | 1.1 MB |
| 29,000 | 1000x1000, high end | 29-59 ms | 3.2 MB |

The model leaves out the relinking in step 3, so the real cost is higher when many beds and benches are near the outdoors.

**Measure first**

- `diag.csv` already has `regionRebuilds`, `regionRebuildMsPerTick` and `dirtyCellsRebuilt`. Compare ten minutes of mining or building with a quiet stretch.
- If the time per rebuild is high, time `District.Neighbors` and `NotifyFacilitiesAboutChangedLOSBlockers` separately.
- On 325x325 I expect this to stay under your bar. Build it only if you go back to large maps, or if a big mining job shows up in the file.

**Direction**

- Do one neighbour walk per rebuild instead of two or three.
- The game assumes that links never reach more than 10 cells (`MaxDistToLinkToFacilityEver`), so a changed cell can only affect facilities near it. Only those need new links. A modded facility could reach further, so read the real distances.

**Risks:** the order of a workbench's links can change the last digits of a stat sum and which facility wins a tie. Splitting and merging districts are the hard cases. Other mods may patch these methods. Stand aside when they do.

---

### NEW-4. Raiders test distance late

- **CE:** `CombatExtended/Jobs/JobGiver_TakeAndEquip.cs`: weapon search lines 357-371, ammo search lines 394-404 and 444-455, random gate line 200.
- **Mod today:** not covered.

**What happens** (only with CE's automatic ammo pick-up on): a raider who is low on ammo goes through every item on the map that can always be hauled. For ammo it asks "can I reserve it" and "can I reach it" first, and only then whether it is within 35 cells. When your stores are walled off, a "can I reach it" question can flood the map. The search for an unarmed raider's weapon is milder: it works out market value, reservation and whether the raider can equip it before the 25-cell test, but asks about reach after it.

**How it grows:** raiders without enough ammo, times items on the map. The random gate lets about one in ten checks through, which is about one search per raider every 300 ticks. My guess is about 0.01 ms per tick in an ordinary raid, and more when the base is closed.

**Direction:** exact. Test the distance first. The other tests change nothing, so the order doesn't affect the result.

**Measure first:** add one timer for `JobGiver_TakeAndEquip.TryGiveJob` to the combat profiler for the next battle test. Do this together with CE-S2 from the last report.

---

### NEW-5. CE's item lists during play

- **CE:** `Utilities/Tracking/ThingsTrackingModel.cs`: `Register` line 95, `RemoveClean` line 391.
- **Mod today:** `CEDefer` covers new maps, and CE-S1 covers loading. Play isn't covered.

**What happens:** CE keeps a sorted list for each item type, and for all weapons, apparel, medicine and ammo. Picking up or dropping an item updates every entry after it, one at a time, with a dictionary write each.

| Items of that type | Pick up and drop (model) |
|---|---|
| 500 | 0.02 ms |
| 2,000 | 0.03-0.07 ms |
| 10,000 | 0.2-0.5 ms |

**Verdict:** only chunks reach large numbers. With about 27,000 chunks of several stone types, hauling one costs roughly 0.1 to 0.3 ms, a few times per second at most. That is under your bar. If you build CE-S1, consider fixing removal in the same place. Don't build it alone.

---

### NEW-6. World pawn clean-up

- **Game:** `RimWorld.Planet/WorldPawnGC.cs`: `WorldPawnGCTick` line 28, `GetCriticalPawnReason` line 180, `CancelGCPass` line 67.
- **Mod today:** only a timer (`WorldPawnTrims.cs` line 64).

**What happens:** every 15,000 ticks the game checks which world pawns it can forget. The first step asks for a reason to keep every world pawn, alive or dead, in a single tick. It looks through the play log, battle logs, tales, factions and quests. Colony age makes several of these longer. The last step, which drops the forgotten pawns, also runs in a single tick.

**Measure first:** look at the **maximum** of the existing timer, not the average. Leave it alone unless it shows up in the hitch log.

---

## 4. Checked and not worth it

| Area | Why not |
|---|---|
| Saving: item IDs are built twice (`Verse/Map.cs` ~654-660), and dev mode adds a check for duplicate IDs | Model: about 10 ms in all for 32,000 things, and 0.1-0.2 s for 310,000. Your 1000x1000 save takes 4.5-5.2 s. Playing without dev mode saves the second half of that for free. |
| Saving: a faster file writer | Model: writing 310,000 plants as XML takes about 0.35 s of your 3.2 s. The rest is spread over the game's save code. High risk for little gain. |
| Drop raids: choosing a landing spot goes through every cell (`DropCellFinder.cs` 373) | Guess: a few tens of ms on 1000x1000, once per raid. |
| The avoid grid is rebuilt in full after a wall or turret changes (`Verse.AI/AvoidGrid.cs`) | Only when a pawn that uses it asks for a path. Small. |
| CE writes log text that is never shown (`CELogger`, about 20 places in reload code) | Model: 0.15 µs each. |
| CE's black smoke starts a parallel loop every tick, even with no smoke | Model: 0.2 µs. |
| CE reads the carry limit twice for each move-speed value | Guess: 0.02-0.03 ms per tick. A memo would be the kind of stat reuse you rejected. |
| CE: suppression, parry, taunt, weather, strength and danger trackers, gear clean-up | Small per tick, or active only in fights and covered by CE-S2. |
| Roof building searches, sowing, best-apparel search | 0.011, 0.018 and about 0.004 ms per tick. The first two are from your own data. |
| Tales, filth, flecks, effects, lords, temperature, story watcher, game-over check, animal pens | No meaningful cost found. |
| The two whole-map drawing layers whose dirty flag is never cleared | Nothing triggers them, so they aren't redrawn. |

I also checked every idea against your rejected list. Nothing here brings one back.

---

## 5. The unexplained 10 ms per frame

Your notes show about 28 FPS, and 9 to 17 ms per frame outside ticks. About 10 ms of that is in no timer. That is roughly 28% of real time, far more than any idea above.

It could be drawing by Unity, the extra full-screen cameras (`Verse/SubcameraDriver.cs`), the interface's layout pass, or simply waiting for the frame limit. If it is waiting, there is nothing to win.

Your tracker's item E6 already describes how to split work from waiting. `open.md` lists it as not done, because it needs a coroutine on Waylith. I would try that before any more drawing work. Cheap checks in the meantime:

1. Compare the number with steady FPS off and on.
2. Compare it with the camera zoomed in on an empty corner, and zoomed out over the base.
3. Compare it paused and running.

If it stays the same in all three, it is probably waiting or fixed overhead.

---

## 6. Suggested order

One play session can settle most of this: a raid, then reloading, then some mining. Turn on Diagnostics, the work giver profiler, the stat profiler and the hitch log.

1. Read `ReloadTurrets` (total and maximum per scan). High: build NEW-1, the exact part.
2. Read `Cleanliness` and `BabyPlayGainFactor` in the stat profile. High: add the counter for NEW-2, then decide.
3. Read `regionRebuildMsPerTick` in `diag.csv`. High, or back on 1000x1000: look at NEW-3.
4. Read the maximum of `WorldPawnGCTick`.
5. Do the split from section 5.

If the first three come out low, I would stop looking for new speed-ups in this colony. The remaining ideas are then SPEED-A and CE-S1 for large maps, and CE-S2 for battles.

---

## 7. Coverage

- **Game:** I searched all 9,256 files for per-tick, per-frame and interface methods, whole-map loops and whole-list scans. I read the hits that looked costly and the code around them. Hits in rare content were not followed.
- **CE:** I listed every tick method and Harmony patch in the main project. I read the item trackers, reload, ammo, loadout, turret, smoke, fire and inventory code. I didn't read CE's compatibility projects for other mods, or its unused squad AI.
- **Your other mods** were not looked at.
- **Map loading** was only skimmed. All map sections are drawn at once on load. Whether that is worth changing is unmeasured.
- **Models** were a grid of linked regions, a sorted item list, a list of room contents, and plants written as XML. They have no other mods, no Harmony and no game objects.
