# Own full audit, 2026-12-22 (code of v1.0.54, fixes in v1.0.55)

Every source file read (120), suspicions checked against the 1.7.5041 decompile, the installed mods' DLLs and the player's logs and CSVs
before being called a bug. The build, bugcheck and the stand-alone tests pass; **none of the v1.0.55 changes has run in the game yet**.

## Fixed in v1.0.55
| ID | What | Size |
|---|---|---|
| OWN-1 | `OverlayFast.RewriteOk` read Harmony's patch list on every GUI event while another mod rewrites the label drawing (Field Tents does in the player's list). Now at most every 10 s. | 27-41 us and ~24 KB garbage per call (measured outside the game), several calls per frame |
| OWN-2 | `BillScan.Exists`: every failing bill walked every container of the colony again, also bills asked in the same tick. The list of held things is now made once per map and tick, and again when anything goes into a container or the number of colony buildings changes. Exact. | 22 Dec bills.csv: ~3 ms per failing bill whatever the recipe, up to ~20-29 ms; most rows of that table are these. Saving not measured |
| OWN-3 | `LazyScan` postfix now runs first, so things another mod adds in its own postfix are kept. | Not seen in play |
| OWN-4 | Texts: the preset note and class comment said the colonist bar is left alone (it is set since v1.0.35); the ground weather tooltip said filth and fires happen less often (kept since v0.35.4 / v1.0.50). | Text |

## Looked at, not built
- **BuildRoofs** (484 searches, 0 jobs, 4.7 ms each, 2.3 s per test session, ~0.015 ms/tick). Read from the save "Eastern Isuay 2": the
  build-roof area has 7,684 cells and **all of them are roofed**, so the time is the game asking about finished roofs one by one. Handing
  out only unroofed cells would remove nearly all of it. Below the 0.05 ms/tick bar, and mods patch `HasJobOnCell`: Field Tents (prefix, only says
  no) and Vanilla Gravship Expanded (postfix, only touches a yes) would be fine; True Levels (not in the player's list) can say yes
  for a roofed cell, so it would have to stand aside there. Player: leave it (ADR-0084).
- **WG_RepairAtGantry** (~2.2 ms per search, ~0.01 ms/tick): the repair giver's own ammo search. Below the bar.
- **Rest of the tick** (test day v1.0.53): map tick 0.45 ms, mostly other mods' map components; ours 0.004 ms.

## Suspected, checked, fine
- `MoodTotalFast` prefix without a catch: errors come through as in the game's own code.
- BillWake / RefuelWake wake only when a stack is absorbed whole: a partial absorb leaves the rest as a new thing, which wakes them.
- ~~HeldPawnsCache hooks run before the change: the version is read again at the next question.~~ **Wrong** (audit of 23 Dec, finding 5): a question asked between the hook and the change kept the old list under the new number. Fixed in v1.0.61. Whether it caused the single 5 to 6 trip isn't proven.

## Files read
- Adaptive.cs
- AllocBias.cs
- ApparelFast.cs
- AutosaveRealTime.cs
- BarPicture.cs
- Beats.cs
- BillPrecheck.cs
- BillProfiler.cs
- BillScan.cs (changed)
- BillWake.cs
- CEDefer.cs
- CalmAB.cs
- CameraFeatures.cs
- CeCompat.cs
- CeFast.cs
- CeLighting.cs
- CeSuppression.cs
- ClusterIndex.cs
- ColonyFast.cs
- CombatProfiler.cs
- CompatAuto.cs
- ConnectivityFast.cs
- CopyPins.cs
- DaRocks.cs
- DbhCompat.cs
- Diagnostics.cs
- DrawFast.cs
- Events.cs
- ExosuitCompat.cs
- FastGas.cs
- FastIce.cs
- FastListRemove.cs
- FastMembership.cs
- FastSearch.cs
- FastSpawnedRemove.cs
- Fingerprint.cs
- FrameCap.cs
- FuelSearchFast.cs
- GameReset.cs (changed)
- GameWatch.cs
- GasScan.cs
- GatherProbe.cs
- GcEvents.cs
- GcTuner.cs
- GroundFast.cs
- Guard.cs
- HerdLod.cs
- Hitches.cs
- HuntCheckFast.cs
- IdeoTrims.cs
- ItemAccessFast.cs
- LateChecks.cs
- LazyScan.cs (changed)
- LookupCounter.cs
- MapGenProfiler.cs
- MapProfiler.cs
- MapTrims.cs
- MeditateTrim.cs
- MemoryWatch.cs
- MergeFast.cs
- Mod.cs (changed)
- ModCost.cs
- MoodTotalFast.cs
- NearCellFast.cs
- NearThings.cs
- NearestOrder.cs
- OverlayFast.cs (changed)
- Patches.cs
- PathBuffers.cs
- PathHeatmap.cs
- PawnListReuse.cs
- PawnPrewarm.cs
- PawnProfiler.cs
- PlantBatch.cs
- PlantBfs.cs
- PlantProfiler.cs
- Presets.cs (changed)
- Profiler.cs
- QuestPickFast.cs
- RateLog.cs
- RefuelWake.cs
- ReqApparelFast.cs
- ReservationIndex.cs
- Rewrites.cs
- SaveProfiler.cs
- SaveTrims.cs
- SbcCompat.cs
- ScreenTidy.cs
- SectionSpread.cs
- SlowPathLog.cs
- SmallFast.cs
- SpeedReadout.cs
- SpeedTrims.cs
- SpikeProfiler.cs
- StarvingFoodScan.cs
- StatProfiler.cs
- Stats.cs
- StorytellerProfiler.cs
- Stubs.cs
- TestBase.cs
- TestDay.cs
- TestRunner.cs
- TextCache.cs
- ThingProfiler.cs
- TickPhases.cs
- TurretIdle.cs
- UiHooks.cs
- UiProfiler.cs
- UiTrims.cs
- Verify.cs
- VmfCompat.cs
- WanderJump.cs
- WealthPriceMemo.cs
- WildlifeLod.cs
- WinterTrims.cs
- WorkGiverProfiler.cs
- WorkScanFilter.cs
- WorkSkip.cs
- WorldPawnTrims.cs (changed)
- WorldTrims.cs
