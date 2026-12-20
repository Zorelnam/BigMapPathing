> Detail notes for area B of the Big Map Pathing v1.0.22 audit (eb97726), written by the area review.
> Main report: ../bmp-full-audit-2026-12-19.md. Items marked [re-checked] there were read again by the lead;
> the rest are as traced here. Game-code claims marked (check in IL) are unverified.

# Group B audit: pathfinding core, map bookkeeping, plants, ice/gas, overlays (Big Map Pathing v1.0.22, eb97726)

Review only. Line numbers are at eb97726. Game behaviour I could not see is marked **(check in IL)**.
Confidence: high = traced fully in our code; medium = depends on one game-code assumption; low = speculative.

Summary of the most useful items (details below):

| ID | Sev | Class | One line |
|---|---|---|---|
| B1 | bug-med | exact | FastIce's "near ice" candidates and warm-skip use ice positions up to ~3 rebuild passes old (~2,900 ticks on 1000x1000), so melting next to new ice can come later than vanilla. Labelled exact. |
| B2 | bug-med | safety | FastSearch is a copy pinned to 1.7.5021. Nothing in-game compares it with the live game method, and GameWatch starts a new baseline whenever the mod version changes, so a game update to Execute can go unnoticed. |
| B3 | perf-med | exact | FastSearch inner loop: two Touch calls that always do nothing, up to 5 struct reads + 2 writes of the same CalcNode per neighbour, and 4 MB int stamps per thread. All can be cut with identical results. |
| B4 | perf-med | exact | PathBuffers trims to a fixed 64 every 250 ticks. When steady use is above 64 searches per tick, this frees ~3 MB states that the game recreates on the next tick (possible periodic micro-hitch). Also the double-dispose question at map removal (check in IL). |
| B5 | safety | exact | Execute_Prefix (worker threads) has no try/catch around FastSearch. One bad search would throw inside a job, every time. |
| B6 | bug-low | trim | The speed-aware estimate is not a strict lower bound for slow colonists (rounding of diagonal ticks), so "colonists still get the cheapest path" is not strictly true. A one-line fix makes it true. |
| B7 | cleanup | exact | NearCellFast is labelled E but is at best E~: different candidate order changes the Rand outcome and the number of draws, and reachability is defined differently. |
| B8 | bug-low | exact | FastGas exactness depends on every gas write going through SetDirect. The coverage check runs only in paranoid mode and turns nothing off. The 600-tick rebuild could check this for free. |
| B9 | bug-low | drawing | NearThings drops position changes made while the short list is swapped in. ShadowRect is computed twice per frame. Draw order is assumed to be insertion order (check in IL). |
| B10 | bug-low | safety | Map removal in the middle of a game (not leaving to the menu) keeps the removed map alive through SectionSpread.waiting, FastGas.lastGrid, MapTrims.lastTempMap and PlantBfs.nbMap. |
| B11 | bug-low | safety | Transpilers put the moved labels on the wrong inserted instruction (ClusterIndex.Transpiler:70, PlantBfs.Transpiler:80-82). This is latent: it breaks the IL only if the call carries a label. |
| B12 | tooling | safety | Several self-checks compare against our own copy of the game loop, not the game method (ItemAccessFast, ReservationIndex CheckIndex, ConnectivityFast compares only the cells we touched). |
| B13 | perf-low | exact | ReservationIndex: cache the last (manager, index) pair to skip a ConditionalWeakTable lookup on every reservation query (tens of thousands per tick). |
| B14 | cleanup/perf-low | exact | FastListRemove: when the thing is absent, we do nothing where vanilla may throw (check in IL). Stale index entries stay after the list drops below 2048. First use on a 1.4M-entry list is a one-off hitch. |
| B15 | perf-low | exact | FastIce.Ensure makes two full-map passes in one tick (2M cell checks) on the first tick after load, per map. |
| B16 | bug-low | trim | PlantBatch: per-call random events in Plant.TickLong (leaf drop etc.) are not scaled, so they happen 1/N as often (check in IL). |
| B17 | perf-low/cleanup | various | Small items: LazyScan misses inherited methods, TerrainExtra applies the 1.1 weight even when there are too few samples, PathBuffers status after toggling, Stats contention (refines known #18). |

---

## B1. FastIce: "near ice" uses stale ice positions; melting next to new ice is delayed (labelled exact)
- **Severity:** bug-med. **Class:** exact (freezeWaterOnly is labelled E in features.md:37 and in the Mod.cs tooltip).
- **Where:** `Source/FastIce.cs`, `FastIce.Rebuild` 190-218, `NearIce` 220-228, sweep lambda 128-135 (warm skip at 132), `ChunkPerTick = 1024` (26).
  - `cand = t.IsWater || t.canFreeze || NearIce(s, c, w, h);` (205): NearIce reads `s.iceBlocks`, which only changes when a full pass ends (`(s.iceBlocks, s.nextIceBlocks) = (s.nextIceBlocks, s.iceBlocks);`, 213).
  - `if (warm && tg.TempTerrainAt(c) == null && !NearIce(st, c, w, h) && c.GetTemperature(map) > -2f) { WarmSkips++; return; }` (132).
- **What is wrong:** By the mod's own description (MapTrims.cs:267-268: "Freezing needs water; melting needs ice within 2.9 cells. Dry land with no temp terrain nearby can never do either"), vanilla `FreezeManager.DoCellSteadyEffects(c)` on a dry cell within ~3 cells of ice can melt that ice. FastIce visits a dry cell only if its candidate bit is set, and that bit is built from `iceBlocks` of the previous completed pass.
  - Ice that forms at tick T is recorded in `nextIceBlocks` during pass k, or in pass k+1 if the cursor had already passed the cell.
  - It reaches `iceBlocks` at the end of that pass.
  - Dry neighbours get their bit during the next pass and are copied into `Bits` only at that pass's end.
  - Worst case: ~3 passes = 3 x 977 ticks ≈ 2,900 ticks on 1000x1000. Vanilla visits each cell every 1/0.0006 ≈ 1,667 ticks, so one or two vanilla visits to those dry cells are skipped.
  - The warm skip (132) uses the same stale NearIce, so a water cell next to newly formed ice, warm in itself, is also skipped.
  - Result: some ice melts later than in vanilla. When the skipped visit would have rolled Rand in vanilla, the Rand stream shifts as well (check in IL whether DoCellSteadyEffects draws Rand before or after its terrain and temperature tests).
- **Fix (exact):**
  - Postfix `TerrainGrid.SetTempTerrain` (or wherever 1.7 places ice; check in IL) to set `iceBlocks` and `nextIceBlocks` for the cell's block at once, and OR the candidate bits of the 7x7 cells around it into `scan.Bits` and `s.next` (ranks via `scan.Rank`).
  - Ice removal can stay lazy: an extra candidate costs only a visit.
  - Optionally do the same for terrain changes to water or freezable terrain (`TerrainGrid.SetTerrain` postfix), which today wait up to 2 passes.
- **Verify:** extend `FastIce.Coverage` with `permanentOnly:false` plus a "near ice" test using live TempTerrainAt in a 7x7 square, run it every N ticks in a cold-to-warm transition save, and count misses before and after the fix.
- **Effort:** S. **Risk:** low.
- **Confidence:** medium. The staleness is certain. That it matters depends on the melting rule, which the mod's own comment states (check in IL).

## B2. FastSearch copy is not pinned to the game version in-game; GameWatch resets its baseline on every mod update
- **Severity:** bug-med (latent). **Class:** safety.
- **Where:** `Source/FastSearch.cs` 11-15 ("Line-for-line copy of vanilla PathFinderJob.Execute (1.7.5021) ... produces the same path"). `Source/GameWatch.cs` 71-76 and 91: `bool sameMod = oldMod == modVersion; ... if (gameChanged && sameMod)` compares fingerprints; a new mod version records a fresh baseline instead.
- **What is wrong:** ADR-0018 relies on "the game-update watcher flags it". It only does so while the mod version stays the same. Two cases slip through:
  - The player updates the game and the mod at the same time, or the mod is updated after a game patch.
  - A first install on a game build other than 5021.

  In both cases the new Execute is silently replaced by the old copy. Rewrites.PathSearch only looks for other mods' transpilers. The same gap exists for every "copy of the game's method" speed-up in this group:
  - GasGrid.Tick (FastGas.Tick_Prefix)
  - TempTerrainManager.Tick (FastIce)
  - ThingOverlays.ThingOverlaysOnGUI (OverlayFast.Prefix 99-130)
  - ThingOwner<Thing>.Remove (FastSpawnedRemove 185-232)
  - ListerThings.RemoveSwap
  - ConnectivitySource.UpdateIncrementally
  - ReservationManager.CanReserve / CanReserveStack (ReservationIndex 238-283)
  - GameConditionManager.DoSteadyEffects
- **Fix:**
  1. Ship the expected fingerprints (the same `GameWatch.Fingerprint` text) of these originals inside the mod as constants. At startup, compare them with `PatchProcessor.GetOriginalInstructions`. On a mismatch, put that speed-up aside with "game code changed since this copy was made". This does not depend on gamewatch.txt.
  2. For FastSearch specifically, add a sampled in-game self-check:
     - Create a Harmony reverse patch of the original `PathFinderJob.Execute`.
     - On about 1 in 4096 searches where `hScale == 13f && weight == 1f` (no trim heuristics involved), run FastSearch, copy `path` and `result`, then run the reverse-patched original on the same job (it does its own calcGrid.Clear) and compare cost, path length and cells.
     - On a mismatch, set a volatile "FastSearch tripped" flag, reported and tripped from the main thread like ConnectivityFast.ReportTrip. Leave vanilla's output in the job, so the sampled search is vanilla.
- **Verify:** edit a constant fingerprint and confirm the stand-aside path. For the reverse-patch check, temporarily change one constant in FastSearch (e.g. 175 → 176) and confirm it trips.
- **Effort:** M. **Risk:** low.
- **Confidence:** high (logic traced in GameWatch).

## B3. FastSearch hot loop: identical-result speed-ups
- **Severity:** perf-med. **Class:** exact.
- **Where:** `Source/FastSearch.cs`.
  - (a) `Touch(ref job, st, gen, element);` at 198, right after `Dequeue`. Every element in the frontier was touched in this search before it was enqueued (start at 187, neighbour at 232), and `job.frontier.Clear()` runs at the start. So this Touch never resets anything; it only costs a random read in a 4 MB array per pop. The same holds for `Touch(ref job, st, gen, num);` at 306 in FinalizePath: every node on the parent chain was touched.
  - (b) For each neighbour, the same 20-byte `CalcNode` is read up to 5 times (233 `.status`, 253 `.status`, 261 `.gCost`, 274/279 `.hCost`, 284) and written twice (276, 289). `job.calcGrid[element].gCost` is re-read for every neighbour (252) although it doesn't change in the loop. `Mathf.CeilToInt((float)job.moveTicksCardinal * 0.8f)` (259) and `cellConnection.Diagonal()` (242/251) are recomputed per neighbour.
  - (c) The neighbour index is `job.indices.CellToIndex(intVec + offset)` (one multiply-add plus an IntVec3 build). An 8-entry `int delta[i] = dx + dz*sizeX` table computed once per search gives `num4 = element + delta[i]`. The same works for the diagonal side cells num6/num7 (`element + dx` and `element + dz*sizeX`).
  - (d) `[ThreadStatic] int[] stamps` (109) costs 4 bytes per cell: 4 MB per worker thread on 1000x1000, plus a cache miss on most touches. A `byte[]` stamp array cleared every 255 generations costs 1 MB per thread, and the amortised clear is ~4 KB per search. Alternatively a `ushort[]` cleared every 65,535 searches. This also cuts memory by 4x (or 2x) for 16-32 worker threads.
- **Why it matters:** this is the per-node cost of every path search. Expanded counts on 1000x1000 reach 100k-900k nodes (FastSearch.cs doc 20-27, findings.md:10).
- **Exactness:** all four keep identical values and order (same reads, same writes, same enqueue order). (b) moves away from a literal line-for-line copy. Keep the vanilla-shaped version in comments, or keep it as the reference in Tests/equivtest so re-syncing after a game update stays easy.
- **Fix:**
  - Delete the Touch at 198 and 306.
  - Load `var n = job.calcGrid[num4];` once after Touch and work on the local; write it back once before Enqueue.
  - Hoist `int gElem = job.calcGrid[element].gCost;` and `int reopenPenalty = Mathf.CeilToInt(job.moveTicksCardinal * 0.8f);` above the loop.
  - Build the delta table.
  - Optionally switch to byte stamps.
- **Verify:** Tests/equivtest (mismatch count must stay 0, add a timing column), then an in-game stats.csv avgSearchMs before and after.
- **Effort:** S-M. **Risk:** low with equivtest.
- **Confidence:** high for (a), (b), (c). Medium for the size of the gain: it depends on how cheap NativeArray indexers are on this runtime (Waylith stubs).

## B4. PathBuffers: fixed "keep 64" trim may churn; double-dispose question
- **Severity:** perf-med (churn), plus a bug check (dispose). **Class:** exact.
- **Where:** `Source/PathBuffers.cs` `KeepSpare = 64` (35), `AfterTick` 107-120 (window 112-113), `Trim` 124-136.
  - `int extra = c.Count - KeepSpare; for (...) { object item = dq.Invoke(queue, null)!; dispose.Invoke(item, null); Trimmed++; }`
- **What could be better:** every 250 ticks, all spare PathUniqueStates above 64 are disposed. ADR-0043 sizes each at ~3 MB on 1M cells (findings.md:269-271). In steady play, if a map regularly schedules more than 64 searches in one tick (raids, big colonies, many animals), the states freed now are recreated by `GetOrCreate...` within a tick or two: native allocation plus first-touch page faults (~768 pages per state). That gives a periodic burst every ~4 s at 1x, and the post-load spike that motivated the feature is only one case of it.
- **Fix (exact):** dispose only spares that were unused for the whole window. In AfterTick (already called every tick on the main thread after scheduling), track `minFree = min(minFree, c.Count)` per pool. At the 250-tick trim, dispose `max(0, minFree - KeepSpare)` and reset `minFree = int.MaxValue`. This still frees the ~1.8 GB post-load spike within a window, and steady-state working sets are never freed.
- **Bug check (check in IL):** `PathFinder.Dispose()` (map removal) must dispose only the items still in `pathUniqueStates` / `pathJobOutputs`. If it also keeps a separate "all created" list (or disposes per worker), the items we dequeued and disposed would be freed twice. With plain Unity native memory that is a double free, not an exception.
- **Verify:** add counters for created items (postfix or count on the GetOrCreate methods) next to `Trimmed`. If created ≈ Trimmed over a long session, churn is real. Check the Dispose IL as noted.
- **Effort:** S. **Risk:** low.
- **Confidence:** medium (churn depends on steady concurrency; I cannot see the counts); low for the double dispose.

## B5. Execute_Prefix has no try/catch (worker threads)
- **Severity:** safety (bug-low likelihood, high impact). **Class:** exact.
- **Where:** `Source/Patches.cs` `Execute_Prefix` 241-253: `int expanded = FastSearch.Execute(ref __instance); lastExpanded = expanded; Stats.AddExpanded(expanded); return false;`
- **What is wrong:** an exception in FastSearch (a game update changing CalcNode, the frontier type, or connectivity offsets; a bad index) is thrown inside a Unity job on a worker thread for every search. No Guard is involved, so it never turns itself off. Vanilla `Execute` starts with `calcGrid.Clear(); frontier.Clear(); path.Clear();` (the copy at FastSearch 170-173 shows the same), so falling back to vanilla after a partial FastSearch run is clean.
- **Fix:** `try { ... return false; } catch (Exception e) { fastBroken = true; pendingTrip ??= e.Message; return true; }`. Add `&& !fastBroken` to the gate at 245 and report from the main thread (Tick_Postfix), the way ConnectivityFast.ReportTrip does.
- **Effort:** S. **Risk:** none.
- **Confidence:** high.

## B6. The speed-aware estimate is not a strict lower bound for slow colonists
- **Severity:** bug-low (the claim is wrong; the effect is tiny). **Class:** trim.
- **Where:** `Source/FastSearch.cs` 176 `float hScale = SpeedAware ? math.max(13f, (float)job.moveTicksCardinal) : 13f;` and 275 `value.hCost = num12 * hScale * job.heuristicStrength;`. Doc 24-26: "For colonists (strength 1) it stays a lower bound, so paths are still the cheapest". Mod.cs tooltip: "Colonists still get the cheapest path".
- **What is wrong:**
  - The octile estimate is `hScale*(max + 0.41421*min)`. The true lowest cost of a step pattern is `C*max + (D-C)*min`, with C = moveTicksCardinal and D = moveTicksDiagonal.
  - Pawn.TicksPerMoveDiagonal is RoundToInt(unrounded cardinal x 1.41421), separately rounded and clamped (check in IL). So D - C can be up to ~0.5 below 0.41421*C, and the estimate overshoots by up to ~0.5 tick per diagonal step.
  - Example: C=20 gives D=round(28.28)=28, so 8 < 8.28.
  - Vanilla's fixed 13 has the same issue only for C=13 pawns. For slower colonists vanilla is admissible and ours is not, so paths can be up to ~0.5/D (≈2%) costlier on diagonal-heavy routes.
- **Fix:** `hScale = SpeedAware ? math.max(13f, math.min(job.moveTicksCardinal, job.moveTicksDiagonal * 0.70710678f)) : 13f;` for colonists (`heuristicStrength <= 1.0001f`). Keep the current value for animals and AI, where greed is intended.
- **Verify:** equivtest `heur` mode with `wd.diagonal = (int)Math.Round(card*1.41421)` already exists. Compare cost against a 13-scale run for card 20/26/37: with the fix the cost ratio must be exactly 1.000.
- **Effort:** S. **Risk:** none (slightly less greedy for slow colonists).
- **Confidence:** high on the math; medium on the rounding of D (check in IL).

## B7. NearCellFast is labelled "E" but is at best "E~"
- **Severity:** cleanup (label and docs), with a small behaviour note. **Class:** exact.
- **Where:** `Source/NearCellFast.cs` `Find` 70-107; features.md:24 "Fast nearby-cell search | E".
- **What differs from vanilla:**
  1. **Candidate order.** Candidates come in GenRadial order around the target (80-89). Vanilla collects regions in BFS order from root (check in IL). `candidates.RandomElementByWeight(x => x.CellCount)` (92) with the same Rand value then picks a different region. Vanilla's set also contains regions whose bounding box is near the target but which have no cell in the radius; they fail TryFindRandomCellInRegion, consuming Rand, and are removed. So the chosen cell and the number of Rand draws differ, and the global Rand stream diverges after every call. By Luce's choice axiom (weighted picks without replacement, rejecting failures) the probability of each successful region is the same, so it qualifies as "same odds, different draw" (ADR-0013), not E.
  2. **Reachability.** Fast uses `map.reachability.CanReach(root, r.AnyCell, OnCell, tp)` (87). Vanilla uses region-graph connectivity with `Allows(tp, isDestination: true)` on every region along the way. The code itself notes the difference (61-64) and trips the guard on one direction ("vanilla found more" → Verify.Bad → SelfChecks.NearCell.Trip). When both find a cell, a different candidate set goes unnoticed.
  3. `maxRegions < 2000` goes to vanilla (41), but a caller passing 2000-9999 on 1000x1000 (~7k+ regions) gets a capped BFS in vanilla and an uncapped answer from us.
- **Fix:** relabel E~ (features.md, tooltip). Optionally require `maxRegions >= 999999` (the default) or `>= map.regionGrid.AllRegions.Count` for the fast path.
- **Confidence:** medium (vanilla body check in IL; the Luce argument is exact math).

## B8. FastGas exactness relies on all density writes going through SetDirect; the check is paranoid-only
- **Severity:** bug-low (latent). **Class:** exact.
- **Where:**
  - `Source/FastGas.cs` `SetDirect_Postfix` 92-97 and the self-heal in Tick_Prefix 154-158: `if (map.IsHashIntervalTick(600)) { g.RecalculateEverHadGas(); scan.Rebuild(density); }`.
  - `Source/Verify.cs` `MapTick` 95-117: `if (!On) return;` (97), so the coverage check runs only in paranoid mode, and `Bad("gas tracker", ...)` maps to no Guard (not in SelfChecks.byCheck), so it never turns anything off.
- **What is wrong:** any gas written without SetDirect (GasGrid.AddGas, or Diffuse writing `gasDensity[i]` directly; check in IL) is invisible for up to 600 ticks. Vanilla would dissipate or diffuse it during that time, so the result is not exact. gastest models only writes through Set (Tests/gastest/Test.cs:8), so it cannot catch this.
- **Fix (free self-check):** the 600-tick `Rebuild` already scans the whole density array. Before `Array.Clear(Bits)`, count cells with `density[i] != 0` whose bit is clear. If the count is above 0, Trip a FastGas Guard (fall back to vanilla) and log which method last wrote. Do the same in FastIce (using `next` vs the live terrain at pass end).
- **Effort:** S. **Risk:** none.
- **Confidence:** medium (depends on 1.7's write paths; check in IL).

## B9. NearThings: lost moves while swapped; duplicate ShadowRect; order assumption
- **Severity:** bug-low / perf-low. **Class:** drawing.
- **Where:** `Source/NearThings.cs`.
  - `Position_Postfix` 283-291: `if (dm == null || !TryState(dm, out var st) || st.swapped) return;` (287). A non-pawn thing whose Position changes during DrawDynamicThings (a mod's draw code, a flyer) is never queued, so it stays in its old bucket until it moves again. Queuing into `st.pending` is safe while swapped: `pending` is only read in Prepare, not during the draw. Fix: drop `|| st.swapped` at 287.
  - 353-354: `CellRect pawnShadow = ShadowRect(map, view).ExpandedBy(PawnSlack); st.shadow = ShadowRect(map, view);` computes GenCelestial.GetLightSourceInfo twice per frame. Compute it once.
  - Order: `seq` is insertion order, and the short list is sorted by it (368). That equals the game's list order only if `DynamicDrawManager.DeRegisterDrawable` removes in order (List.Remove). If 1.7 swap-removes or uses an index map (check in IL), the short list is drawn in a different order than vanilla. That changes the draw order of overlapping sprites at the same altitude; the self-check (`Check`, 467-483) checks membership only.
  - Non-pawn `ext` is measured once at Place (189-195), and `st.ext` only grows. A thing whose DrawSize grows later without moving (graphic change) can be culled until the self-check trips. Rare.
- **Confidence:** high for the first two; low for order (check in IL).

## B10. Removed maps kept alive by statics (map removal mid-game is not a GameReset)
- **Severity:** bug-low (memory). **Class:** safety.
- **Where:**
  - `Source/SectionSpread.cs` 19, 56, 63. Entries leave `waiting` only when that Section is updated again, when there are more than 20000 entries, or when the Game changes. Sections of a removed map never update again, and the dictionary rarely nears 20000, so a deferred Section (which holds its map) keeps a whole removed map in memory until the player leaves to the menu. The option is off by default.
  - `Source/FastGas.cs` 23-24. `lastGrid/lastState` are replaced only by `Get()` on another grid, and Tick_Prefix returns at 120 (`!g.CalculateGasEffects`) before `Ensure`. If no remaining map has gas, the removed map's GasGrid, and through it the map, stays referenced.
  - `Source/MapTrims.cs` 241 `lastTempMap`: set only on the rare Freeze_Prefix path (FastIce.InSweep returns before it), so it can hold a removed map indefinitely.
  - `Source/PlantBfs.cs` 34 `nbMap` (plus `regs` with that map's regions).
- **Fix:** add a postfix on `Game.DeinitAndRemoveMap` (or `MapDeiniter.Deinit`) that runs the GameReset clearing for map-scoped statics, or drops entries whose map equals the removed one. For SectionSpread, also skip entries whose `Section.map` is not in `Find.Maps` when the frame changes.
- **Confidence:** high (traced). Impact depends on how often maps are removed (caravan sites, quest maps).

## B11. Transpilers put the moved labels on the wrong inserted instruction
- **Severity:** bug-low (latent: invalid IL only if the call carries a label). **Class:** safety.
- **Where:**
  - `Source/ClusterIndex.cs` 68-70: `yield return Ldarg_0; yield return Ldarg_1; yield return new CodeInstruction(OpCodes.Call, ...Scan).MoveLabelsFrom(ci);`
  - `Source/PlantBfs.cs` 80-82: inserts `load` and `build` before the call, but keeps `labels = code[i + 2].labels` on the call.
- **What is wrong:** a branch to the original call instruction arrives with the call's arguments already on the stack. After the change, that label sits after our inserted pushes, so the branch skips them: stack imbalance and an InvalidProgramException at patch time. Today's game code probably has no label there (args are pushed just before). A game update or another mod's transpiler adding a ternary in the last argument would trigger it.
- **Fix:** move the labels and blocks onto the first inserted instruction (`ldarg.0` in ClusterIndex; `load` in PlantBfs).
- **Effort:** S. **Confidence:** high.

## B12. Self-checks that compare against our own transcription, not the game
- **Severity:** tooling (safety). **Class:** safety.
- **Where and what:**
  - `Source/ItemAccessFast.cs` 223-229, 261-267. The Guard compares the table with `for (...) if (list[i].def == thing) slow += list[i].stackCount;`, our own reading of the game's loop. If 1.7's Accessible or PossiblyAccessible does anything else, the check cannot see it. Example: PossiblyAccessible might add the accessible count to the possibly-accessible count before comparing with `count` (check in IL; ours treats them separately, 242-259). Better: call the original through a reverse patch, or `Verify.AsVanilla(() => PlayerItemAccessibilityUtility.Accessible(...))` with the prefixes honouring `Verify.Vanilla`.
  - `Source/ReservationIndex.cs` `CheckIndex` 166-178 checks only the reservation list. If 1.7's IsReserved / TryGetReserver / FirstRespectedReserver also consult another source (e.g. physicalInteractionReservationManager, which ReserversOf does use, 219; check in IL), the fast "false" would be wrong without being noticed. CanReserve already uses `Verify.AsVanilla`; do the same for the other prefixes.
  - `Source/ConnectivityFast.cs` `Postfix` 136-142 compares only the cells we recomputed. If vanilla's UpdateIncrementally also updates cells outside the 3x3 blocks (e.g. from `cellRectDeltas`, if 1.7 passes them to the sources; check the method's parameters in IL), skipping it loses those updates and the check cannot see it. Also, `Guard.Due()` (107) runs on a Parallel.ForEach worker. `Guard.countdown/Checks` (Guard.cs:43-63) are plain fields; there is only one connectivity source per map, so the race is harmless today.
- **Confidence:** high that the checks are blind in this way; low that a real difference exists.

## B13. ReservationIndex: per-query overhead
- **Severity:** perf-low. **Class:** exact.
- **Where:** `Source/ReservationIndex.cs` `AnyFor` 108-116 (`indexes.TryGetValue(rm, ...)` on every query), `Skip` 152-163 (`UnityData.IsInMainThread`, `Environment.TickCount`, settings and Guard reads, then `Verify.Sample()` on every fast answer).
- **Idea:** keep `static ReservationManager lastRm; static Index lastIx;` and use them when `ReferenceEquals(rm, lastRm)`; most queries per tick are on the same map. Read `Environment.TickCount` at most once per tick (store the tick).
- **Correctness of the mirror (asked by the lead):** traced. `Update` (122-137) is correct for any edit. Matched old entries are exactly `list[0..j)`, so new multiset = matched + `list[j..]` = old − unmatched + `list[j..]`. Every list edit bumps `_version`, and a replaced list is caught by `ReferenceEquals` (113). Map changes and despawns are covered because the index only mirrors the game's own list. Remaining assumptions (check in IL): Reservation objects are never mutated in place (Target or Claimant), and no code edits the list through a span or CollectionsMarshal.
- **Confidence:** high.

## B14. FastListRemove: absent-item semantics, stale entries, first-use hitch
- **Severity:** cleanup / perf-low. **Class:** exact.
- **Where:** `Source/FastListRemove.cs`.
  - 61: `if (found < 0) return -1; // genuinely not in the list (vanilla: no-op)`. If 1.7's ListerThings.RemoveSwap is `int i = list.IndexOf(t); list[i] = list[list.Count-1]; ...` with no guard, vanilla throws (an error in the log, which reveals a bookkeeping bug). We silently do nothing. Tests/listtest/Test.cs:3 models vanilla with a guard. Check in IL; if vanilla throws, consider logging once.
  - 35-41: while `list.Count < 2048` removals use the scan and do not touch an existing index. Removed Things stay in `idx.pos` (memory retention) until a Rebuild. Fix: `indexes.Remove(list)` when a list with an index drops below the threshold.
  - The first lookup on a big list indexes the whole list lazily (53-54). On AllThings (~1.4M entries) that is a one-off ~50-100 ms per big list after load. The dictionaries total ~24 bytes/entry, i.e. ~100+ MB over the big lister lists on 1000x1000. Acceptable, but worth a line in findings.
- **Determinism and order (asked by the lead):** FastListRemove produces exactly vanilla's swap (`list[i] = list[last]; RemoveAt(last)`, 87-93), hence the same list order. Duplicates: Rebuild keeps the first occurrence (107) like IndexOf. Lazy tail indexing (53, 73) would keep the last occurrence, but lists never hold duplicates.
- **Confidence:** high (code); medium (vanilla throw).

## B15. FastIce.Ensure: two full-map passes on the first tick after load
- **Severity:** perf-low. **Class:** exact.
- **Where:** `Source/FastIce.cs` 183-185: `Rebuild(s, map, list.Count); Rebuild(s, map, list.Count);` = 2 x 1M cell evaluations (TempTerrainAt, GetTerrain, NearIce) in one tick per Odyssey map, a hitch at the first unpause.
- **Fix:** run the first pass at once. Then for the second pass use a quick "near ice" from the first pass's ice positions, or treat every cell of an ice block's neighbourhood as a candidate (over-inclusive is safe), and let the background rebuild refine it.
- **Confidence:** high (cost size not measured).

## B16. PlantBatch: per-call random events are not scaled
- **Severity:** bug-low. **Class:** trim (off by default).
- **Where:** `Source/PlantBatch.cs` 225-261. Only GrowthPerTick, CurrentDyingDamagePerTick, age and unlitTicks are scaled.
- **What is wrong:** any per-TickLong chance in Plant.TickLong (leaf-drop filth for `dropLeaves`, CheckMakeLeafless sampling, any MTB event; check in IL for 1.7) happens once per N x 2000 ticks instead of once per 2000. Worth one line in the tooltip.
- **Confidence:** low (needs the 1.7 body).

## B17. Small items
- **LazyScan.Postfix** (`Source/LazyScan.cs` 104-113) looks up `classOf[__instance.GetType()]`. A subclass that inherits a recognised PotentialWorkThingsGlobal is never skipped. This is safe, just a missed speed-up. Fix: walk `GetType().BaseType` until the declaring type of the patched method, or key by `__originalMethod.DeclaringType`. Also, the IL test (59-95) allows `ldfld` loads of a map (e.g. a cached map field), while the postfix uses `__0.Map`. A theoretical mismatch only.
- **TerrainExtra** (`Source/FastSearch.cs` 87-94) sets `weight = LongTripWeight` before the `count * 4 < n` early return. A colonist long trip with mostly impassable samples still gets the 10% greedier search with no ground estimate. Check that this is intended; if not, move the weight below the return.
- **PathBuffers.Status** (43-44) shows "not applied yet" when the option is turned on mid-session (Apply only runs at startup). It should say "restart needed".
- **Stats.AddSearch** (`Source/Stats.cs` 61-72), refining known #18: 5-6 Interlocked operations on adjacent static longs per search, from all worker threads, so the counters falsely share cache lines. Use `ThreadLocal<Counters>(trackAllValues: true)` summed in MaybeFlush, or a padded per-thread-index array. Also, the first window after loading another save computes TPS from the previous save's `lastGameTick` (97-100), and windows that include a pause underestimate TPS. Tooling only.
- **ClusterIndex.Add** (`Source/ClusterIndex.cs` 155): `if (!l.Contains(t)) l.Add(t);` is an O(bucket) scan on every cluster-plant Register, and ThingGrid.Register only runs on spawn for plants. Low cost, but removable during map generation (~530k spawn checks).
- **GroundFast.Deteriorate_Prefix** (208-214) assumes vanilla TryDoDeteriorate draws no Rand and has no side effect for `!CanEverDeteriorate` non-corpses (rate 0 → no roll). Check in IL for 1.7 (e.g. new pollution or terrain effects).
- **MapTrims.Freeze_Prefix + MapHasTempTerrain** (249-287): the "any temp terrain on the map" answer is cached for 2500 ticks (255). If ice appears on a map that had none, dry cells next to it are skipped for up to 2500 ticks. This only matters on the fallback path (FastIce standing aside), but freezeWaterOnly is labelled exact.

---

## Items that look suspicious but are fine (so the lead need not re-check)
- **FastSearch lazy reset with worker threads.** Stamps are per thread, and generation is bumped per search (163-168). A stamp equal to the current generation is only ever written by Touch in this search, which also resets that node in the grid this search uses. Which calcGrid a thread uses, or whether vanilla ran in between, does not matter: any node not stamped this generation is reset on first touch. A search never moves between threads. Gen wrap is handled (clear at int.MaxValue).
- **Buffer reuse across maps of different sizes / a second map.** `st.Length < cells` reallocates and resets generation (158-162). A larger array is reused for smaller maps, and indexes stay below cells. ConnectivityFast reallocates on any size change (`!= n`, 104). Map size never changes in place.
- **Integer overflow.** Cell index ≤ 1e6. gCost is int, and each step adds < 10,000 + move ticks (IndexCost ≥ 10000 is skipped, 237-241), so overflow would need ~1M steps averaging ~2,000 cost. Vanilla has the same limit. NearestOrder `((long)d2 << 32) | (uint)i` is fine. d2 ≤ 2e6 is exactly representable as float, so vanilla's float distance ties match our int ties.
- **CaptureStates** reads stamps of the same thread right after Execute (it is called from Execute_Postfix on the worker). Fine.
- **NearestOrder** is exact including ties (strict `<` in vanilla means first in (d2, index) order). The counting sort is stable. Bucket index ≤ 1024. Validators with side effects are the caller's concern (StarvingFoodScan, not in this group).
- **FastSpawnedRemove ordered path** is identical to vanilla (LastIndexOf semantics, RemoveAt). Harmony patching ThingOwner<Thing>.Remove also hits other T (shared generic code); this is correctly filtered by `GetType() != typeof(ThingOwner<Thing>)` (181).
- **spawnedUnordered (E~) and order dependence.** It changes only `map.spawnedThings` order. The swap is deterministic given the same list (multiplayer-safe). Save order comes from `listerThings.AllThings` in Map.ExposeData, I believe (check in IL); if so, save files are unaffected. listerThings already swap-removes in vanilla, and FastListRemove reproduces that exactly.
- **ClusterIndex order.** The per-kind distance list order differs from the scan, but the game sorts each list and takes its median before use. The kinds' first-seen order (the insertion order of `distanceSqToNearbyClusters`) is preserved via the minimum radial index (110-122). Out-of-bounds cells cannot hold plants.
- **PlantBfs replay:** entry test only on regions within `radius ≤ Build radius`, root processed unconditionally, rejected regions not closed (can be entered later via another link), `ShouldCountRegion`/maxRegions replicated. It depends on each method's entry predicate being exactly the "closest cell within radius" test (check in IL); the sampled walk check (177-186) covers that.
- **FastMembership:** semantics are identical to List.Contains/Add/Remove under reference equality. The set is resynchronised by `_version`, and the incremental updates are correct.
- **GasScan.Sweep** reproduces vanilla's cycle including the end value `== Area` before wrap, and re-reads the bit word after each visit (so gas spreading forward inside the window is visited).
- **OverlayFast:** indices are valid while `_version` is unchanged. Pawns (the only HasGUIOverlay things that move while spawned) are always included. A 120-frame refresh backs it up.
- **ReservationIndex threading:** main-thread only since v0.99.8. GatherData workers run the vanilla scan.
- **LowerOrderMemo** key lacks the map, but it is reset by the CalculatePlantsWhichCanGrowAt prefix before each cell's questions.
- **ItemAccessFast per-tick table rebuild** (279) correctly covers stackCount changes between frames while paused (list `_version` changes every frame rebuild).

## Could not determine (needs Assembly-CSharp IL)
- PathFinderJob.Execute 1.7 vs the copy: especially the heuristic expression's float operation order (`num12 * hScale * heuristicStrength` vs vanilla's literal), and whether 1.7 builds after 5021 changed Execute. equivtest only checks reset equivalence of two transcriptions, not the transcription itself (see B2).
- Whether PathFinder.Dispose could double-dispose trimmed pool items (B4). Whether 1.7 recycles pool items only on the main thread (assumed by Trim).
- ConnectivitySource.UpdateIncrementally: full parameter list (rect deltas?), always returns false? Does ComputeCellConnectivity read only the map, not `data`?
- GasGrid write paths (AddGas / Diffuse via SetDirect?), and whether TryDissipate/TryDiffuse return before any Rand when density is 0.
- FreezeManager.DoCellSteadyEffects: Rand use before the terrain test; exact melting rule (B1). The order of TempTerrainManager's removal loop and RemoveTempTerrain arguments (FastIce.BuildDrain uses all default parameters).
- DynamicDrawManager.DeRegisterDrawable order (B9). Whether 1.7 RegisterDrawable does more than add to the list (NearThings.Register_Prefix replaces it while swapped).
- PlayerItemAccessibilityUtility.Accessible/PossiblyAccessible bodies (B12). ListerThings.RemoveSwap null-index behaviour (B14). Plant.TickLong 1.7 per-call events (B16).

## Files fully read (line counts at eb97726)
Source/PathBuffers.cs 137, ConnectivityFast.cs 143, FastSearch.cs 318, NearThings.cs 484, NearCellFast.cs 110, NearestOrder.cs 57, ClusterIndex.cs 281, ReservationIndex.cs 284, FastListRemove.cs 126, FastSpawnedRemove.cs 108, FastMembership.cs 128, ItemAccessFast.cs 165, LazyScan.cs 114, GroundFast.cs 101, FastGas.cs 181, GasScan.cs 77, FastIce.cs 229, SectionSpread.cs 68, MapTrims.cs 295, OverlayFast.cs 133, PlantBfs.cs 187, PlantBatch.cs 75, Stats.cs 179 (3,980 total).
Tests: conntest/Test.cs 21, equivtest/Test.cs 191, gastest/Test.cs 33, listtest/Test.cs 38 + Stubs.cs 5, neartest/Test.cs 20, spawntest/T.cs 25.
Also read for context: Guard.cs, LateChecks.cs, Rewrites.cs, GameReset.cs, Verify.cs (1-140), Patches.cs (20-340), GameWatch.cs (1-80), SlowPathLog.Note, spec/features.md (1-80), findings.md (relevant parts), ADR-0018, ADR-0043.
