# Audit 2026-12-19: verification and fix tracker

Every item from the audit files in this folder, checked against the code at eb97726 and the game's own code
(Assembly-CSharp 1.7.5041 decompiled with ilspycmd into /home/claude/gamesrc; CE and Harmony likewise).
Started 2026-12-20 at the player's request: verify every claim, don't accept the review blindly, build what holds.

**Verdict:** ✅ confirmed · ⚠️ partly right (see note) · ❌ wrong (not a bug) · ❓ can't verify here
**Status:** fixed vX · skipped (reason) · deferred (needs data / player) · doc only · — (not yet looked at)

| ID | Item | Verdict | Status | Notes (what I checked) |
|---|---|---|---|---|
| A1 | A fresh install forces the two bill-correction Compatibility entries to "Off (you set it)" | ✅ | fixed v1.0.23 | Traced: ReadModSettings returns new T() without a file, settingsVersion=0 ran every migration, Migrate looped today's Entries; the two bill corrections default false so got Off. Fix: initializer 6 (Scribe default 0), Migrate limited to the 5 ids of v0.87, v6 migration removes Off on the two once. Player's own file: compatModes empty, unaffected. |
| A2 | `Rewrites` ignores other mods' *prefixes* on 11 of the methods it replaces | ✅ (mechanism differs) | fixed v1.0.23 | Checked the shipped 0Harmony (3.0): once a prefix returns false, every later prefix that returns bool or takes a ref/out/reference-type argument is not called at all (MethodCreator.AffectsOriginal), so a foreign replacing prefix sorted after ours silently never ran. Fix: our replacing prefixes (path search, list removal, region moves, beauty, full storage, mood, gas, ice, labels) now run at Priority.Low so ordinary prefixes come first (if one skips, Harmony skips ours too = vanilla behaviour); Rewrites.T also stands aside for any foreign prefix sorted after ours that Harmony would skip. |
| A3 | A patch group in `Patches.cs` can be half-installed and still read OK; FastGas's write hook can silently be missing | ✅ | fixed v1.0.23 | Try only logged; a group failing midway kept its earlier patches. Now Try diffs our (method, patch) pairs before/after and unpatches what a failed group added. Gas: write hooks first, exactly 2 int-index SetDirect overloads required (1.7 has 2), tick prefix last. |
| A4 | The core path-search replacement has no exception fallback | ✅ | fixed v1.0.23 | Execute_Prefix had no catch (runs in jobs). Vanilla Execute starts with calcGrid.Clear/frontier.Clear/path.Clear (checked 1.7.5041), so falling back after a half-run fast search is clean. Now: catch → SearchBroken for the session, return true (vanilla runs), error reported once from PathFinderTick (main thread), status on the checkbox; stats count a search as fast only if the fast path ran. |
| A5 | GameReset misses some static state, ignores map removal, and clears `[ThreadStatic]` fields only on its own thread | ✅ | fixed v1.0.23 | Confirmed the missing GameReset fields (WorkSkip.keyed/until, IdeoTrims.live, GroupBar.barRef) and no map-removal hook. Added them, plus UiProfiler.recalcSeen and SlowPathLog.slow; new postfix on Game.DeinitAndRemoveMap (the 1.7 method) calls a ForgetMap in 14 classes (only caches, never state such as animals off the tick list). ThreadStatic point is right (FieldInfo.SetValue clears one thread's slot); WorkSkip.searchingPawn gets a finalizer in C1-6, ApparelFast.pawn checked in C2. |
| A6 | Late stand-aside checks run after a new game's first map generation, and only once per session | ✅ | fixed v1.0.23 | 1.7 Game.InitNewGame calls MapGenerator.GenerateMap before FinalizeInit (checked); static-constructor patchers run at load (Root/PlayDataLoader), so they exist before the first map gen. Late checks now run in a GenerateMap prefix the first time and again at every FinalizeInit (they only turn things off). |
| A7 | Adaptive LOD almost never raises its level on a big map, and steady FPS actively lowers it | ✅ | → chunk E | Player's own numbers: 130-150 TPS × 4.4-4.66 ms = busy 0.57-0.70, so the raise test (busy > 0.80) never passed and the lower test (< 0.55) almost did: level stuck at 0. Fix needs the frame-budget signal, done with the FrameCap work in chunk E. |
| A8 | The gas and ice whole-map checks never turn anything off, and run only in paranoid mode | ✅ | fixed v1.0.23 | Verify.MapTick ran only with paranoid on, and gas/ice tracker names weren't in byCheck. Now: Gas and Ice guards, the scan also runs once a game day with self-checks, the fast paths fall back when tripped. Ice false trips avoided by B1's immediate marking. |
| A9 | `Guard.Due()` is called from parallel worker threads and isn't thread-safe | ✅ | fixed v1.0.23 | ConnectivityFast.Prefix (Parallel.ForEach worker) calls Guard.Due with plain read-modify-writes. Now Interlocked/Volatile; same 10/120/600 schedule. |
| A10 | "Turn off all logging and profilers" leaves Cost per mod hooked | ✅ | fixed v1.0.23 | Button set modCost=false without ModCost.Sync. Now also calls ModCost/WorkGiverProfiler/BillProfiler.Sync. |
| A11 | The preset tooltips understate what Balanced and Maximum turn on, and "Vanilla-safe: no trims" isn't true by the project | ⚠️ | fixed v1.0.23 (tooltips) | Partly wrong: ADR-0001 'Consequences' already records the player's acceptance of speed/terrain-aware estimates, idle ideologies and early mothballing in every preset. Right that the Balanced and Maximum tooltips left out much of what they turn on: both rewritten from Presets.Apply. Vanilla-safe tooltip now also names the ice draw shift (B1) and fish shadows (picture only). ceTurretIdleBeat text: see D chunk. |
| A12 | `Presets.Current` checks only part of what presets set, so it can show a preset name after the player changed things | ✅ | fixed v1.0.23 | Current compared ~35 of the ~75 fields Apply sets. Apply now = Values() + side effects; Current applies Values to a copy and compares every value-type/string setting, cached 30 frames. |
| A13 | `fastSpawnedRemove`, the master switch for the replacing `ThingOwner<Thing>.Remove` prefix, has no checkbox | ✅ | fixed v1.0.23 | With both shown boxes off, the prefix still ran its copy of Remove (with List.LastIndexOf). Now it lets the game's Remove run then (except while the plant profiler times its parts). No new checkbox (ADR-0051). |
| A14 | Verify's sampling costs more than needed on the hottest callers | ✅ | fixed v1.0.23 | Every fast answer paid ThreadStatic read + settings + IsInMainThread + xorshift. Now: a static depth counter guards the ThreadStatic read, then a countdown with random gaps (mean N); the thread test and generator run once per sample. Same average rate, own generator (no game RNG). |
| A15 | Path-search statistics run (and stay installed) even with every log off | ✅ | fixed v1.0.23 | Every search took 2 timestamps + 4-6 Interlocked adds on shared counters with all logs off. Now only while path stats, slow path log or heat maps are on (StatsWanted); the 'no searches' warning and the Tools counter say so. Other path hooks stay (PathBuffers/connectivity are functional; schedule counters are main-thread, per tick). |
| A16 | CompatAuto's mod detection and the tab's "(loaded)" labels use two different matching rules | ✅ | fixed v1.0.23 | Active() used a prefix match, the tab headers a substring (e.g. 'simplebabycarry'). Now one rule: exact id or the game's PackageIdNonUnique (no _steam/_copy). Checked the player's ModsConfig: all seven needed ids match exactly (vanillaexpanded.gravship2 no longer matches the gravship entry, but gravship itself is active), so nothing changes for them. |
| A17 | "Input-only prefix" checks treat any `void` prefix as harmless, but a void prefix with `ref bool __runOriginal` can skip | ❌ | skipped | In the shipped Harmony 3.0, __runOriginal can only be injected by value (ValidateBinding valueOnly:true), so a void prefix can never skip the method. The input-only rule in LateChecks is right. |
| A18 | Event timeline and Diagnostics apply only after a restart, but their checkboxes don't say so | ✅ | fixed v1.0.23 | Mod.cs installs both only if on at startup; their tooltips now say restart is needed. |
| A19 | Rewrites' status list drops entries whose flags stay on | ✅ | fixed v1.0.23 | Found was cleared each run while new flags used /= and old ones =; with A6's re-runs that could also switch a speed-up back on. Now every flag uses /= and reasons accumulate without duplicates. |
| A20 | LowerOrderMemo's static key has no map or spawner | ⚠️ | fixed v1.0.23 | Only a direct call from another mod on a second map right after a first map's cell could hit it (the game resets per cell via CalculatePlantsWhichCanGrowAt). Cheap fix anyway: the spawner is part of the reset test (in GameReset too). |
| A21 | `ProfilerPresets.Current` allocates a full settings object every frame the Tools tab is open | ✅ | fixed v1.0.23 | ProfilerPresets.Current made a new settings object every frame; one reused scratch object now. |
| B1 | FastIce: "near ice" uses stale ice positions; melting next to new ice is delayed (labelled exact) | ✅ (and worse) | fixed v1.0.23 | Staleness confirmed in code. 1.7 FreezeManager: DoIceMelting on ANY visited cell with temp>=2 rolls Rand.Chance before looking for ice; so skipping cells never was bit-exact (shifts the Rand stream), relabelled E~ (ADR-0063). Fix: postfix on TerrainGrid.DoTerrainChangedEffects marks new ice's block + cells within 3, and new water/freezable cells, at once (both current and next set). |
| B2 | FastSearch copy is not pinned to the game version in-game; GameWatch resets its baseline on every mod update | ✅ | fixed v1.0.24 (path search) / rest → chunk G | GameWatch only compares fingerprints when the mod version is unchanged (checked). Added: a Harmony reverse patch of the game's own PathFinderJob.Execute; about 1 search in 4096 per thread (self-checks on) runs the game's search and ours with the game's estimate and compares cost, length and every cell; a difference switches the fast search off (game's answer kept). Shipped fingerprints for the other copied methods: with GameWatch (G1/G2) in chunk G. |
| B3 | FastSearch hot loop: identical-result speed-ups | ✅ | fixed v1.0.24 | Checked the copy against 1.7.5041 PathFinderJob.Execute line by line (matches, only the estimate differs). (a) both Touch calls are no-ops (frontier/parent nodes were touched when queued/expanded) - removed; (b) node read once, written once, element gCost and reopen penalty hoisted; (c) neighbour/side indices from a per-search delta table (CellToIndex = z*sizeX+x, checked). (d) byte stamps skipped: 0.4 MB/thread on the player's 325x325 map. Verified in game by B2's sampled comparison with the game's own code. |
| B4 | PathBuffers: fixed "keep 64" trim may churn; double-dispose question | ✅ (churn) / ❌ (double free) | fixed v1.0.24 | 1.7 PathFinder.Dispose only disposes what is still in the pools or scheduled, so trimmed items are never freed twice (checked). The churn mechanism is real: every spare above 64 was freed each 250 ticks, even if it was in use every tick. Now the trim frees only spares unused for the whole window (minimum count seen after scheduling, every tick), beyond 64. |
| B5 | Execute_Prefix has no try/catch (worker threads) | ✅ | fixed v1.0.23 | Same as A4 (one fix). |
| B6 | The speed-aware estimate is not a strict lower bound for slow colonists | ✅ | fixed v1.0.24 | 1.7: moveTicksDiagonal = RoundToInt(unrounded*1.41421), separately rounded (checked Pawn.TicksPerMove / PathFinder.ParameterizePathJob), so C*1.41421 can exceed D. For strength 1 (colonists, and pawn-less requests) hScale = max(13, min(C, D*0.7071)): never overshoots a cardinal or diagonal step (pawn-less 18/18 now gets vanilla's 13). Others unchanged. |
| B7 | NearCellFast is labelled "E" but is at best "E~" | ✅ | fixed v1.0.24 (relabel) | Read 1.7 CellFinder.TryFindRandomReachableCellNearPosition: region order and failed-try draws differ as stated; the game's only caller is LordToil_EntitySwarm (radius 7, default maxRegions). Relabelled E~ in tooltip/features (ADR-0063), fast path now only when maxRegions >= 999999. |
| B8 | FastGas exactness relies on all density writes going through SetDirect; the check is paranoid-only | ⚠️ | fixed v1.0.23 (safety) | 1.7.5041 GasGrid: every non-zero write goes through SetDirect(int,..) (AddGas, Overflow, debug fill); direct writes only zero cells (Notify_ThingSpawned, ClearCellUnsafe, Debug_ClearAll) or load (new grid → rebuilt). So exact today; TryDissipate/TryDiffuse return before any Rand on empty cells. Safety added anyway: whole-map coverage check now runs with self-checks (once a game day) and trips a new Gas guard. |
| B9 | NearThings: lost moves while swapped; duplicate ShadowRect; order assumption | ⚠️ | fixed v1.0.24 | Lost moves while swapped: real (pending is only read in Prepare) - fixed. ShadowRect twice: real - once now. Order: wrong, 1.7 DynamicDrawManager.DeRegisterDrawable uses List.Remove (order kept), so insertion order = game order. Growing DrawSize without a move: left (rare; self-check covers). |
| B10 | Removed maps kept alive by statics (map removal mid-game is not a GameReset) | ✅ | fixed v1.0.23 | SectionSpread.waiting (sections hold .map), FastGas.lastGrid, MapTrims.lastTempMap, PlantBfs.nbMap/regs confirmed; all purged on map removal (see A5). |
| B11 | Transpilers put the moved labels on the wrong inserted instruction | ✅ (latent) | fixed v1.0.24 | Both transpilers put the original call's labels after our inserted pushes; a branch to the call would skip them (invalid IL). Labels/blocks now on the first inserted instruction. Today's game code has no label there, so no change in behaviour. |
| B12 | Self-checks that compare against our own transcription, not the game | ⚠️ (blind in principle, correct today) | no change | Checked all three against 1.7: Accessible/PossiblyAccessible count separately exactly as our table does (the audit's guess that PossiblyAccessible adds the accessible count is wrong); IsReserved/TryGetReserver/FirstRespectedReserver/IsReservedAndRespected/ReservedBy/OnlyReservationsForJobDef read only the reservations list (ReserversOf also the physical-interaction manager, which our prefix calls); ConnectivitySource.UpdateIncrementally recomputes only the 3x3 around each delta (rect deltas ignored), so comparing the cells we touched covers every write. B2's reverse-patch comparison is the general fix if these change. |
| B13 | ReservationIndex: per-query overhead | ✅ | fixed v1.0.24 | Last (manager, index) pair cached; cleared on map removal and game reset. |
| B14 | FastListRemove: absent-item semantics, stale entries, first-use hitch | ⚠️ | fixed v1.0.24 (stale entries) | Absent item: 1.7 RemoveSwap checks num >= 0 and does nothing, same as ours (audit's 'vanilla may throw' is wrong). Stale index after shrinking below 2048: real (kept removed things alive) - index dropped when the list passes 2047. First-use hitch: one-off, left as documented. Thing doesn't override Equals, so reference search = IndexOf. |
| B15 | FastIce.Ensure: two full-map passes on the first tick after load | ✅ | fixed v1.0.23 | Two full passes in Ensure confirmed; second pass replaced by marking cells within 3 of each ice block found by the first pass (same set as NearIce). |
| B16 | PlantBatch: per-call random events are not scaled | ⚠️ | fixed v1.0.24 (tooltip) | 1.7 Plant.TickLong has no chance-based event: CheckMakeLeafless is a state check (delayed by batching, not rarer); the only per-call random use is the falling-leaf mote (visual). Tooltip now says both. |
| B17 | Small items | ⚠️ (mixed) | fixed v1.0.24 (3 of 7) | LazyScan: subclasses inheriting a recognised method now count (nearest recognised base, stopping at a class that declares its own). MapTrims 2,500-tick 'any ice' memo: new ice sets it at once (terrain postfix). PathBuffers status: 'restart needed'. Checked fine: TerrainExtra's 1.1 weight without samples is the documented long-trip lean; GroundFast's deterioration skip (1.7 FinalDeteriorationRate returns 0 for !CanEverDeteriorate, no Rand roll). Stats contention: A15. ClusterIndex.Add O(bucket): small buckets, spawn-time only, left. |
| C1-1 | Clears and wakes fire on every `SetForbidden` call, including calls that change nothing. The work memory is wiped all th | ✅ | fixed v1.0.25 | 1.7: CompForbiddable.PostSplitOff calls piece.SetForbidden(forbiddenInt) on every split, and the Forbidden setter returns when nothing changes (checked). Both WorkSkip and RefuelWake now take a prefix that records whether the thing was forbidden and act only on a real forbidden->unforbidden change. |
| C1-2 | The bill fail-fast count drops float rounding errors that the game's chooser tolerates. Bills wrongly fail when the supp | ✅ | fixed v1.0.25 | Re-ran the float32 model myself: 3,367 of 20,000 exact-supply splits (40 units of 0.05 nutrition) sum below 2.0. 1.7 AllowMix subtracts with <= 0.0001, NoMix in whole units with < 0.001 (checked). Both counts (Exists and ListSearch) now accept base - 0.001 (only says 'maybe' more often). |
| C1-3 | The fail-fast and list search never see minified ingredients | ✅ | fixed v1.0.25 | Minified things are listed under MinifiedThing; both counts now also walk ThingsOfDef(MinifiedThing) (through the inner-kind test) when any allowed kind is minifiable. |
| C1-4 | The list search's "nothing usable" puts bills to sleep for reasons BillWake promises to leave to vanilla | ✅ | fixed v1.0.25 | 'No candidates' counted things that exist but are forbidden/reserved/out of the pawn's area. Now 'nothing there' (2,500-tick sleep) only when no thing of a usable kind is in range at all; otherwise vanilla's retry. |
| C1-5 | The workbench pre-check's self-check can trip on a right-click menu in the same (paused) tick | ✅ | fixed v1.0.25 | 1.7 StartOrResumeBillJob ignores nextTickToSearchForIngredients when FloatMenuMakerMap.makingFor == pawn (checked, line 194). The postfix now ignores forced calls and calls made while a menu is being built. |
| C1-6 | (refines known #1) WorkSkip "the producer is the last evaluated giver" | ✅ | fixed v1.0.25 | Confirmed in 1.7 TryIssueJobPackage: the job is made right after each giver's scan inside the loop, so the producer is the last evaluated except after a 'yielded no actual job' error. Now also skips the job's workGiverDef; finalizer clears the search state on an exception. |
| C1-7 | Static memory keeps old games and removed maps alive | ✅ | fixed v1.0.23/v1.0.25 | WorkSkip.keyed/until added to GameReset and the map-removal purge (v1.0.23). RefuelWake: sleepers of removed maps purged on map removal; RebuildDefs now also drops destroyed/despawned/moved/expired sleepers. BillWake: purged on map removal. BillScan.lastOutside: purged on map removal and every 256 ticks once over 256 entries (deleted bills). |
| C1-8 | The workbench pre-check scans the whole PotentialBillGiver group per DoBill giver per work search | ✅ | fixed v1.0.25 | 1.7: PotentialBillGiver = every def with recipes (animals and humanlikes have surgery), ThingIsUsableBillGiver accepts only fixedBillGiverDefs unless a billGiversAll* flag is set (checked). Pre-check now walks only the fixed kinds' lists for such givers, and tests PawnAllowedToStartAnew/skills before ShouldDoNow. Same yes/no. |
| C1-9 | FuelSearchFast resolves `Delegate.Method` on every `ClosestThingReachable` call in the game | ✅ | fixed v1.0.25 | Delegate.Method was read on every ClosestThingReachable; now a closure-type compare first. Found more: the lambdas captured locals of the prefix itself, so its closure object was allocated at method entry on every call in the game (the same pattern as E9); the work moved into Wrap/WrapGlobal, the prefixes allocate nothing on the common path. Finalizer kept (it restores state on exceptions). |
| C1-10 | WorkSkip.Protected uses a culture-sensitive `StartsWith` per giver per search | ✅ | fixed v1.0.25 | Protected now cached per WorkGiverDef.index (ordinal compare). |
| C1-11 | (refines known #13) What WorkSkip costs every work search while it is off | ✅ | fixed v1.0.25 | WorkSkip's 11 hooks (incl. PawnCanUseWorkGiver, ~50 calls per search) were always installed. Now its own Harmony id, installed/removed by Sync when workSkipTicks changes (startup, settings window, presets); failure switches it off. |
| C1-12 | BillScan hooks on the game's innermost bill loop | ✅ | fixed v1.0.25 (hook) / skipped (GamePaths) | IsUsableIngredient postfix now only installed while bills-from-storage-first or the work giver profiler is on (own Harmony id, synced from settings/presets). GamePaths string key: a few bill searches per tick, not worth changing (ADR-0051). |
| C1-13 | Gaps in WorkSkip's "nothing changed" memory and its clears | ✅ | fixed v1.0.25 | Added clears: allowed-area setter, bill config dialog (edits to existing bills); a pawn's memory is dropped when it changes map; DoBill and Refuel givers excluded from the 'nothing changed' memory (their lists don't change when ingredients/fuel appear). |
| C1-14 | Hunting check: the `stop` flag is not reset at the start of each position search | ❌ | no change | 1.7 CanFindHuntingPosition makes exactly one TryFindCastPosition call (checked); a found spot ends the existence question, and a pass that found none leaves stop false. The extra hook on TryFindCastPosition (combat AI) would cost more than it protects; the self-check covers a future change. |
| C1-15 | Area hooks may be bypassed by inlining | ⚠️ (plausible, unverifiable offline) | fixed v1.0.25 | Area's indexer setter is one call to Set, a typical inlining candidate. Both hooks moved to Area.Set (protected virtual: never inlined; Area_Home's override calls base). |
| C1-16 | The pre-check's "safe" decision is made once per session | ✅ | fixed v1.0.25 | If watched mode or self-checks were off at the first call with an unknown hook present, the pre-check stayed off all session. Now it decides again once both are on; the status says why it's off. |
| C1-17 | Work search pawn filter: small cost items (exact) | ✅ | fixed v1.0.25 | Breastfeeding and bottle feeding (both 'suckle' kind) now share one filtered list within the same work search (search serial + map); Tend's usual List<Pawn> (1.7 SpawnedPawnsWithAnyHediff) is walked by index, no boxed enumerator. |
| C1-18 | starvetest proves nothing about the real code | ✅ | → chunk G | Confirmed circular (mism is 0 by construction). Handled with the Tests/ runner work (G21). |
| C1-19 | The fail-fast ignores `ignoreIngredientCountTakeEntireStacks` | ✅ | fixed v1.0.25 | 1.7 NoMix: with recipe.ignoreIngredientCountTakeEntireStacks any allowed stack is taken (count test skipped). Both counts now treat any allowed stack as enough for such recipes. |
| C2-1 | HeldPawnsCache keeps every map that is closed during play in memory (strong dictionary keyed by MapPawns) | | — | |
| C2-2 | Transpilers that throw break other mods' patches when Harmony re-applies them (MergeFast, ReqApparelFast, ApparelFast) | | — | |
| C2-3 | Beauty and storage-cell caches: every roof change and every region rebuild wipes the whole map's cache, and neither cach | | — | |
| C2-4 | Full-storage cache: no stand-aside when another mod patches NoStorageBlockersIn (e.g. deep storage mods), and its self-c | | — | |
| C2-5 | ApparelFast: no self-check, no stand-aside, and it ignores the game's filter and weight function it is handed | | — | |
| C2-6 | Region move skip is labelled "same membership / exact", but it changes the order of the region lists, which game searche | | — | |
| C2-7 | HeldPawnsCache misses holders that are things with a holder comp (transport pods, shuttles, other CompTransporter / Comp | | — | |
| C2-8 | SmallFast comfortable-temperature memo: "forget" hooks that can't be found are skipped silently | | — | |
| C2-9 | SmallFast deep-drill and repair replacements: the self-checks compare only part of what the prefix replaces | | — | |
| C2-10 | MergeFast: a slot-group change within a tick that leaves the mergeable list unchanged makes the counts stale, so the sel | | — | |
| C2-11 | ColonyFast cell tracking runs, and allocates about 25 bytes per cell per map, even with both caches off; every call also | | — | |
| C2-12 | PawnPrewarm `failed` set holds destroyed pawns until the current map changes | | — | |
| C2-13 | ColonyFast.Mood_Prefix walks the game's list with foreach where vanilla uses an index loop (check in IL) | | — | |
| C2-14 | TurretIdle (trim): "raids raise the danger rating at once" is not quite true; the danger rating is recomputed about ever | | — | |
| C2-15 | ColonyFast GenClosest hook: one accessor for every matching closure type | | — | |
| C2-16 | ReqApparelFast transpiler assumes local 0 is the closure without checking | | — | |
| C2-17 | Smaller exact speed-ups found in passing | | — | |
| D1 | A big `delta` to `TickInterval` under-counts the parts of the game that run on fixed beats (deep wildlife, loner naps, h | | — | |
| D2 | A loner's catch-up can be postponed and pile up over several naps (5-tick re-nap is shorter than the pawn's interval bea | | — | |
| D3 | WanderJump tells jobs apart by object reference, but the game reuses Job objects from a pool (stale trip → teleport into | | — | |
| D4 | Followers moved by `MoveHerd`, or with their trip dropped in `TakeOff`, are left with a GotoWander job and a stopped pat | | — | |
| D5 | HeldPawnsCache (an exact speed-up, on by default) keeps every removed map alive until the game is exited | | — | |
| D6 | Plant thinning (even and edge-first) can permanently remove unique wild plants (anima tree, Gauranlen trees, other speci | | — | |
| D7 | SaveTrims (the only code allowed to change saves) checks the mod's save method by IL size only, then skips the whole met | | — | |
| D8 | CE code compiled against CombatExtended.dll: a member that disappears in a CE update is only found at JIT time, and the  | | — | |
| D9 | CeLighting assumes CE keys its caches by `TicksAbs`; if the clocks differ, CE wipes the whole array on every lookup and  | | — | |
| D10 | HerdLod: a follower whose faction changes (self-tame incident) stays frozen off the tick list for up to 250 ticks | | — | |
| D11 | HerdLod: followers whose Ingest job was ended in `TakeOff` have no job, fail `Eligible`, and churn on and off the tick l | | — | |
| D12 | Herd followers with no hediffs never get hediff givers (hypothermia, heatstroke, toxic exposure from the environment) | | — | |
| D13 | WildlifeLod.NearPlayer allocates a new list per map per tick while far-hostile LOD or prisoner LOD is on | | — | |
| D14 | Deep wildlife LOD works out `DeepEligible` twice per pawn per tick (`UpdateRateTicks` and `MaxTickIntervalRate`) | | — | |
| D15 | DaRocks re-checks every parked rock every 250 ticks through `FieldInfo.GetValue` (boxing and reflection) | | — | |
| D16 | `IdeoTrims.live` is not in GameReset; it keeps the previous game's Ideo objects | | — | |
| D17 | `earlyMothball` and `idleIdeoSkip` change the simulation but are on in every preset, Vanilla-safe included, with no ADR | ❌ | doc only | Not missing an ADR: ADR-0001 says these trims are on in every preset by the player's acceptance. features.md label 'T' is honest. Presets.cs comment 'exact speed-ups' above idleIdeoSkip/earlyMothball is misleading only. |
| D18 | `WanderJump.Heal` runs on every load even when wander jumps are off or never used | | — | |
| D19 | The light tick runs `TickRare` on the pawn's own 250-tick beat; if vanilla's `Pawn.Tick` runs it on the global `TicksGam | | — | |
| D20 | The full-snow skip can delay a lazy Perlin creation that draws Rand (bit-exactness of an "exact" item) | | — | |
| D21 | HeldPawnsCache's change detection checks `is IThingHolder`; things whose *comp* is the holder are not counted as contain | | — | |
| D22 | CeFast has no late stand-aside check; CeLighting, CeSuppression and CeLoadoutReuse do | | — | |
| D23 | CeSuppression's `Recognise` does not check the two bool arguments of `PawnsNearSegment` (hard-coded `false, true` in our | | — | |
| D24 | Aggressive mothball overrides *any* vanilla "don't mothball" reason that `Protection` doesn't list | | — | |
| D25 | CEDefer: CE's trackers stay empty for the whole of `GenerateMap`, including `map.FinalizeInit` and the post-generation s | | — | |
| D26 | Small items | | — | |
| E1 | - Steady FPS at 15/20 FPS: vanilla's per-frame tick cap (2 x multiplier) limits TPS far below target | | — | |
| E2 | - FrameCap controller: two-frame delay and mismatched signals (cuts twice for one overload) | | — | |
| E3 | - FrameCap dead band (0.5 to 1.5 ms late) plus limiter or vsync jitter: the budget may never recover | | — | |
| E4 | - Tick budget is compared in whole milliseconds and checked only after each (~4.4 ms) tick, so frames overshoot | | — | |
| E5 | - FrameCap adapts (cuts) on frames that ran no ticks: paused, world map, heavy windows | | — | |
| E6 | - The unexplained ~4 ms/frame "outside the simulation" (16:50 run) fits the controller handing out less tick time; instr | | — | |
| E7 | - Hitch catcher logs every frame when steady FPS is on (paused at 30 FPS with a 30 ms limit; any time at 15/20 FPS) | | — | |
| E8 | - Alert check limit can stop quest alerts from ever updating (phase lock with vanilla's `frameCount % 20`) | | — | |
| E9 | - TextCache prefixes allocate a closure on every Text.CalcSize / CalcHeight call | ✅ (and more) | fixed v1.0.25 | Confirmed in the compiled IL: CalcSize/CalcHeight_Prefix allocated their closure at IL_0000 on every call. Scanned every method of the DLL for the same pattern; the hot ones were worse than this: ReservationIndex.CanReserve_Prefix (every reservation check), ColonyFast.Store_Prefix (every storage-cell test), Beauty_Prefix, StarvingFoodScan.Global_Prefix and FuelSearchFast prefixes (every ClosestThing_Global / ClosestThingReachable in the game), AutosaveRealTime.Prefix (every tick). All moved the lambda into a separate method; re-scan shows no patch method allocating at entry except FastGas/FastIce ticks (one per tick), BillScan.Find_Postfix (per bill search) and a test menu. |
| E10 | - GcTuner "Undo" can put back an old game version's runtimeconfig after a game update | | — | |
| E11 | - GcTuner.DrawSettings reads the runtimeconfig from disk 2-3 times per GUI event while the tab is open | | — | |
| E12 | - GcEvents keeps the runtime GC event stream on for the whole session once Diagnostics was on at startup | | — | |
| E13 | - PortraitThrottle.Flash_Postfix silently does nothing if the portrait cache isn't a Dictionary of Dictionaries | | — | |
| E14 | - Colonist bar groups remove grouped colonists from the bar's entries: next/previous colonist and other users of the ent | | — | |
| E15 | - GroupBar per-frame costs (refines known item 6; context: grouped bar postfix 0.2-0.5 ms) | | — | |
| E16 | - Small GroupBar cleanups | | — | |
| E17 | - DrawFast.Update_Prefix: global layer block never clears `globalDirtyFlags` (verify against vanilla) | | — | |
| E18 | - DrawFast walks all ~4,000 sections twice per frame just to find the dirty ones | | — | |
| E19 | - SpeedReadout window polls `Input.GetMouseButton(0)`, which may not work on Waylith | | — | |
| E20 | - CameraFeatures.Update_Prefix runs on every OnGUI event as well as every Update | | — | |
| F1 | Per-frame scopes (frame, UI) are divided by game ticks; a pause makes a window blow up | | — | |
| F2 | A root inside another scope's root is silently dropped; the shipped presets combine such scopes | | — | |
| F3 | A root nested in a root of the same scope (carried pawn) is billed to the outer pawn's category and counted twice | | — | |
| F4 | StatProfiler: the repeat counter runs inside every timed stat lookup (and allocates there) | | — | |
| F5 | Timers include part of their own overhead, and parents include all of their children's overhead (not corrected) | | — | |
| F6 | Inner timers have no re-entrancy guard; overload chains and overrides calling base are double counted | | — | |
| F7 | Plant root at Priority.First runs before PlantBatch, so batched-away plant ticks are counted as real calls | | — | |
| F8 | Map generation timer: ~90 hot gameplay methods stay hooked for the whole session; the setting says "Costs nothing during | | — | |
| F9 | Map generation call timers: the 1-in-16 sampling saves the cheap part; a string-keyed dictionary update runs on every ca | | — | |
| F10 | Map generation timers mutate shared state from any thread | | — | |
| F11 | Profiler engine hot path: MethodBase-keyed dictionaries, ~7 Interlocked ops and a lock per timed call | | — | |
| F12 | ThingProfiler: two dictionary lookups per comp tick and a ThingDef-keyed dictionary per thing tick | | — | |
| F13 | PawnProfiler job timers: filter cost inside the root's time, a string built per call, job read at the end | | — | |
| F14 | Frame and UI profilers read other mods' patches in the mod constructor; patches applied later are never timed | | — | |
| F15 | Labels that promise more than the timer measures | | — | |
| F16 | Registering the same method twice in one scope silently replaces the first row | | — | |
| F17 | Cost per mod (mods.csv): other mods' patches are never counted; nested mod-tagged rows are counted twice | | — | |
| F18 | Work giver profiler: post-loop job creation billed to the wrong giver; avg per scan includes failed checks; file writes  | | — | |
| F19 | UiProfiler keeps the old game's alerts (and the map objects they list) alive across a load | | — | |
| F20 | Profiler windows are not reset when the game changes | | — | |
| F21 | StorytellerProfiler: allocations every tick and on every CanFireNow anywhere | | — | |
| F22 | SaveProfiler: per-thing string building inside the measured save | | — | |
| F23 | CSV files written with the current culture | | — | |
| F24 | Switched off in game, TickPhases and ThingProfiler keep doing their full work | | — | |
| F25 | Thing tick timers see only Thing.DoTick (check whether rare/long tickers go through it) | | — | |
| F26 | "Building_TurretGun.Tick (vanilla turrets)" also contains modded turrets that call base.Tick | | — | |
| F27 | Idea timers on hot methods are installed with the plain pawn profiler, and the code says that is cheap | | — | |
| F28 | Small cleanups and stale comments | | — | |
| G1 | GameWatch fingerprints contain assembly versions: a game update flags (or silently skips) most methods | | — | |
| G2 | GameWatch coverage = whatever was patched on the baseline launch; methods not patched this launch are dropped | | — | |
| G3 | GatherProbe swaps every main-thread ClosestThing_Global validator at Priority.First, and stays on after the hitch catche | | — | |
| G4 | Profilers switched off at runtime stay installed and keep doing their work until restart | | — | |
| G5 | TestRunner.nextSpeedCheck is never reset: a second test in the same launch never re-asserts the game speed | | — | |
| G6 | Test-day A/B measurement method (two-session comparison) | | — | |
| G7 | ModCost: a failed Enable is retried every settings-window frame | ✅ | fixed v1.0.23 | Sync retried Enable every settings frame after a failure (setting stayed true). Now the setting is switched off and Status says why. |
| G8 | "Turn off all logging and profilers" leaves Cost-per-mod installed | ✅ | fixed v1.0.23 | Same as A10. |
| G9 | Diagnostics counts re-entrant region-rebuild calls as rebuilds | | — | |
| G10 | SlowPathLog.slow keeps the left game's Map alive; bugcheck R8 misses it | | — | |
| G11 | SlowPathLog.NoteRequests builds strings for every path request while the log is on | | — | |
| G12 | Test day: a new Begin after an abandoned run overwrites the settings backup with test settings | | — | |
| G13 | Test day: "Stop the test" or loading another save advances the test day and restarts the game | | — | |
| G14 | Freezes test on the test base writes a real autosave into the player's Autosave-N rotation | | — | |
| G15 | Small TestRunner / TestBase defects | | — | |
| G16 | LookupCounter: cost model is a hot-cache best case; useless finalizer on hot lookups | | — | |
| G17 | bugcheck.py: what R1-R8 check, what they miss, and rules worth adding | | — | |
| G18 | RateLog rows don't record all settings that change the counted rates | | — | |
| G19 | gen_settings.py drops the second declaration on a line | | — | |
| G20 | gen_patchmap.py: tests/probes counted as features | | — | |
| G21 | Tests/: no runner; 4 of 7 tests don't exercise the mod's code | | — | |
| G22 | CSV/format consistency | | — | |
| G23 | ModCost minor issues | | — | |

## Earlier Kaj review items

| ID | Item | Verdict | Status | Notes |
|---|---|---|---|---|
| K1 | WorkSkip producing giver (see C1-6) | | — | |
| K2 | Calm interleaved A/B test mode | | — | |
| K3 | FrameCap budget (see E2-E6) | | — | |
| K4 | Reservation speed-up alongside VMF via transpiler | | — | |
| K5 | Central error guard | | — | |
| K6 | Colonist bar drawn as a picture | | — | |
| K7 | Mech costs: timers then fixes | | — | |
| K8 | Beauty/storage caches exact, counter overflow (see C2-3, C2-11) | | — | |
| K9 | Comfortable-temperature memo key by Pawn | | — | |
| K10 | GlobalValidator runs the job check twice | | — | |
| K11 | Late checks once per session (see A6) | | — | |
| K12 | Stand aside only for patches that can change our answer | | — | |
| K13 | Hook trims only while on | | — | |
| K14 | Shared 'what changed' counter service | | — | |
| K15 | Copy report button | | — | |
| K16 | Watch target mods for updates | | — | |
| K17 | Cross-tick stat cache (optional) | | — | |
| K18 | Small clean-ups | | — | |
