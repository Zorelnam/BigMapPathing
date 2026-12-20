> Detail notes for area F of the Big Map Pathing v1.0.22 audit (eb97726), written by the area review.
> Main report: ../bmp-full-audit-2026-12-19.md. Items marked [re-checked] there were read again by the lead;
> the rest are as traced here. Game-code claims marked (check in IL) are unverified.

# Group F audit: profilers (Big Map Pathing v1.0.22, eb97726)

Scope: Profiler.cs, TickPhases.cs, PawnProfiler.cs (incl. IdeaProbes), MapProfiler.cs, MapGenProfiler.cs,
StorytellerProfiler.cs, ThingProfiler.cs, StatProfiler.cs, UiProfiler.cs, CombatProfiler.cs, SaveProfiler.cs,
BillProfiler.cs, WorkGiverProfiler.cs, PlantProfiler.cs, SpikeProfiler.cs. Every line read. Followed into Stubs.cs,
AllocBias.cs, Mod.cs (install gating, settings text), Presets.cs (profiler presets), Stats.cs (flush), Hitches.cs,
Diagnostics.cs (OnFlushSlot consumer), GameReset.cs, PlantBatch.cs, WildlifeLod.cs, WorldPawnTrims.Callees, DrawFast
layer timers, FastSpawnedRemove.

Harmony facts used below (high confidence, HarmonyLib 2.x): `Priority.First = 800`, `High = 600`, `Normal = 400`,
`Last = 0`; prefixes run highest priority first; in Harmony 2 every prefix runs even after one returned false (later
ones see `__runOriginal == false`); with finalizers present the generated method is
`try { prefixes; original; postfixes } catch/finally { finalizers }`, so postfixes run INSIDE the region a
finalizer-based timer measures; finalizers can read `__result`.

Headline on focus (1), cost while OFF: every profiler in this group is installed only when its setting is on at
startup (Mod.cs 443-475) or on demand with its own Harmony id (WorkGiverProfiler/BillProfiler/StorytellerProfiler
`Sync`, which `UnpatchAll` when switched off). ADR-0005 holds. No profiler prefix/postfix/finalizer from these files is
left in a hot path while the setting is off at startup. The OFF-cost issues found are: switched off in game, they
keep costing until restart (this is documented); MapGenProfiler keeps ~90 hot gameplay hooks for the whole session
while ON, and its settings text says the opposite (F8).

---

## F1. Per-frame scopes (frame, UI) are divided by game ticks; a pause makes a window blow up
- Severity: bug-med. Class: tooling.
- Files: Profiler.cs `Flush` 365-394; Stats.cs `MaybeFlush` 82-123, called only from Patches.cs 269
  (`PathFinder` tick postfix); MapProfiler.cs `ApplyFrame` 127-128 (root `Map.MapUpdate`); UiProfiler.cs 24, 26, 91, 121
  (roots `Root.OnGUI`, `UIRootOnGUI`, `UIRootUpdate`, `CameraDriver.Update`).
- Quote: `int ticks = gameTick - scope.lastGameTick; ... ms / ticks` (Profiler.cs 373, 394).
- What is wrong: windows are flushed from the path finder tick, which runs inside `MapPreTick` and so never runs while
  the game is paused. Frame and interface roots keep recording every frame while paused (drawing and OnGUI run
  while paused; check in IL for `Map.MapUpdate` while paused). After unpausing, the first flush (more than 5 s since
  the last one) divides every paused frame by the handful of ticks run since the last flush before the pause. A 60 s
  pause at 60 FPS with ~10 ms of drawing per frame puts ~36 s of time into one row "per tick". The same numbers go to
  `Profiler.OnFlushSlot` → Diagnostics mods.csv. Rows from the first window after loading another save also mix in
  main-menu and loading-screen frames (see F20).
- Why it matters: profile_frame.csv and profile_ui.csv are what the player uses to decide on drawing/UI options; one
  pause gives a giant spike row that can be misread as a real cost (or skew an average over a session).
- Fix (keeps results exact; profiler only): mark frame-type scopes (`Scope.PerFrame = true` for "frame" and "ui") and
  in `Root_Prefix` skip the outermost root when `Find.TickManager?.Paused == true` for such a scope (cheap, and it
  matches the stated meaning "what it takes away from TPS"). Better still, also count frames per window
  (`Time.frameCount` delta) and write `msPerFrame` next to `msPerTick`. Verify: pause 30 s with frame+UI on, unpause,
  compare the next row with rows before the pause.
- Effort S. Risk low. Confidence high (flush call site and division traced; paused drawing is game behaviour, check).

## F2. A root inside another scope's root is silently dropped; the shipped presets combine such scopes
- Severity: bug-med. Class: tooling.
- File: Profiler.cs `Root_Prefix` 305-308: `else if (activeScope != r.Scope.Id) { return; // a root of another scope running inside this one: not ours }`.
- What is wrong: only one scope can be active per thread. Any root of scope B that runs inside a root of scope A
  records nothing, and so do all of B's inner timers. Real overlaps:
  - pawns + world: world pawns tick inside `World.WorldTick` (world root, WorldPawnTrims.cs 61), so with the world
    profiler on, world pawns vanish from profile_pawns.csv category rows; with it off they are there. The same
    category row means different things in different presets.
  - pawns + combat: CombatProfiler roots `Verb_LaunchProjectileCE.TryCastShot/TryStartCastOn`,
    `CompSuppressable.CompTickInterval`, `CompTacticalManager.TryStartCastChecks`, `JobGiver_AIFightEnemy.TryGiveJob`,
    `Verb_LaunchProjectile.TryCastShot` (CombatProfiler.cs 67-81) all run inside `Pawn.Tick` / `Pawn.TickInterval`.
  - map + spikes: `PawnGenerator.GeneratePawn` called from the wild animal spawner inside `Map.MapPostTick`.
  CombatProfiler.cs 52-53 admits it ("use this profiler alone"), but presets "Low TPS" (Presets.cs 163: map, pawns,
  things, world, plants, work givers, combat) and "Everything" (167-169) switch these on together, and Low TPS is the
  preset of the "where the time goes" sessions.
- Fix: keep per-scope state instead of one `activeScope`: `[ThreadStatic] int[] depthByScope`, `string?[] catByScope`,
  `bool[] supByScope`, plus a small active-scope stack; a root records whenever its own scope's depth was 0 (or >0, see
  F3). Inner timers then look up the innermost active scope that registered the method (array by id, see F11). Until
  then: make Presets warn, or have `Finish`/Flush write a "# dropped: N roots of scope X inside scope Y" counter
  (increment at line 307) so the data says it is incomplete.
- Effort M. Risk low (profiler only). Confidence high for the mechanism; the world-pawn case depends on
  `WorldPawns.WorldPawnsTick` calling `Pawn.Tick` (check in IL).

## F3. A root nested in a root of the same scope (carried pawn) is billed to the outer pawn's category and counted twice
- Severity: bug-med. Class: tooling.
- File: Profiler.cs `Root_Prefix` 294-309 (category/filter set only when `activeScope == 0`), `Root_Finalizer` 320:
  `var slot = r.Get(activeCategory ?? "");`.
- What is wrong: a carried pawn (baby, downed colonist, prisoner being carried) is ticked through the carrier's
  container (`Pawn_CarryTracker` ticking its ThingOwner; check in IL; ThingProfiler's own header 16-18 confirms nested
  DoTick happens). The inner `Pawn.Tick` (and `TickInterval`) is a root of the same scope: `rootDepth++`, it is timed,
  and recorded with the CARRIER's `activeCategory` while its time is also inside the carrier's own root time. A
  colonist carrying a downed raider adds the raider's tick to "colonist" twice (once inside the colonist's time, once
  as its own call in the colonist row). Inner timers inside it use the carrier's `innerSuppressed`. The "by job" rows
  (PawnProfiler `Job_Prefix`) also nest and double count. With Biotech babies carried often, the colonist row and its
  callsPerTick are inflated.
- Fix: exclusive accounting like ThingProfiler. On a nested same-scope root, save the outer category/suppression in
  the state (add `string? PrevCat; bool PrevSup;` to `St`), compute the inner pawn's own category, and on finish
  record the inner time to its own category and add it to a `[ThreadStatic] long[] childRootTicks` slot that the
  outer root subtracts. Or minimally: do not time nested same-scope roots (they stay included in the carrier).
- Effort S-M. Risk low. Confidence medium-high (mechanism traced; carry ticking is game behaviour, check in IL).

## F4. StatProfiler: the repeat counter runs inside every timed stat lookup (and allocates there)
- Severity: bug-med. Class: tooling.
- File: StatProfiler.cs `Apply` 62 (postfix `Repeat_Postfix`, priority Last), `Repeat_Postfix` 103-118,
  `Finalizer` 130-149 (end timestamp at 134).
- Quote: `if (!seen.TryGetValue(key, out var e)) { seen[key] = new Seen { value = __result, scope = scope }; return; }` (110).
- What is wrong: postfixes run before finalizers, inside the measured region, so every `GetStatValue` call's time
  (inclusive and top-level) includes the repeat bookkeeping: `UnityData.IsInMainThread`, `Find.TickManager` or
  `Time.frameCount`, a `Dictionary<(Thing, StatDef, bool), Seen>` lookup (hashing a Thing and a StatDef, and Def
  hashing may hash `defName`; check in IL), and for every first lookup per tick a `new Seen` allocation plus
  occasional dictionary growth. Nested stat lookups add this overhead to their parents too. For cheap cached stats
  (~0.1-0.3 µs) this can be a large share of `avgUs`; the profiler's stated purpose is "decide which stats are worth
  caching" (and ADR-0053 used its totals: 0.375 ms/tick top-level, findings line 207).
- Fix (exact): move the repeat logic into `Finalizer` after `long t = Stopwatch.GetTimestamp() - __state;`
  (finalizers can take `Thing __0, bool __2, float __result`; only for the bool overload, which needs a separate
  finalizer method per overload shape), or have `Repeat_Postfix` first store `Stopwatch.GetTimestamp()` in a
  `[ThreadStatic] long endTs` that `Finalizer` uses. Make the value a struct: `Dictionary<key, (float v, int scope)>`
  with `CollectionsMarshal.GetValueRefOrAddDefault` (no allocation). Verify: compare avgUs of e.g. MoveSpeed with the
  postfix on vs. moved.
- Effort S. Risk low. Confidence high.

## F5. Timers include part of their own overhead, and parents include all of their children's overhead (not corrected)
- Severity: bug-med. Class: tooling.
- Files/lines:
  - Profiler.cs `Inner_Finalizer` 349-351: `if (__state.T != 0 && activeScope != 0 && inner.TryGetValue((__originalMethod, activeScope), out var slot)) { Record(slot, Stopwatch.GetTimestamp() - __state.T);` — the tuple-key dictionary lookup (MethodBase hash/equality) is inside the measured time of every inner call.
  - Profiler.cs `Always_Finalizer` 217-218: `alwaysBusy.Remove(id); if (always.TryGetValue(id, out var slot)) Record(slot, Stopwatch.GetTimestamp() - __state);` — HashSet remove + dictionary lookup inside the time (findings 481 "world objects 0.077-0.107 (293 objects, timer cost included)").
  - MapGenProfiler.cs `CallFin` 134-136: `byStep.TryGetValue(key, ...)` (string-keyed) before `Stopwatch.GetTimestamp()`, then multiplied by 16 for sampled calls.
  - StorytellerProfiler.cs `EndKey` 291-293 (nesting dictionary ops before the timestamp; negligible at ms scale).
  - TickPhases.cs `Phase_Finalizer` 109-111 (negligible: few calls).
  - Profiler.cs 28: `NestThing, NestTimer; // ... (their overhead is subtracted)` — only allocation is corrected
    (Flush 389-390 → `AllocBias.CorrectTimer`); the time column is raw. Each nested timed call adds its Harmony glue,
    prefix work before its start stamp, and finalizer work after its end stamp (dictionary lookup, ~7 Interlocked
    adds, see F11) to every enclosing timer: roots, TickPhases phases and ThingProfiler self time.
- Why it matters: with detail timers on, hot children (`ForbidUtility.IsForbidden`, `ReservationManager.CanReserve`,
  every `ThinkNode.GetPriority`, `ThoughtWorker.CurrentStateInternal`, `Reachability.CanReach`) run 10^4-10^5 times
  per tick; at ~0.1-0.2 µs per pair the parents and the category roots gain ms per tick. findings 380 already says
  "detail timers on, values inflated" without a size.
- Fix: (a) read the end timestamp first in every finalizer (`long now = Stopwatch.GetTimestamp();` as the first line),
  exact and free. (b) Calibrate a time cost per nested pair the same way AllocBias does for bytes (time 2,000 calls of
  an empty patched method vs. unpatched, in `AllocBias.EnsureMeasured`) and subtract `NestThing*ThingT + NestTimer*TimerT`
  from `t` in Flush, clamped at 0; or at least write the nested-call count per row so the reader can judge. (c) Fix
  the comment.
- Effort S (a), M (b). Risk low. Confidence high (ordering read directly).

## F6. Inner timers have no re-entrancy guard; overload chains and overrides calling base are double counted
- Severity: bug-low (measurement). Class: tooling.
- Files: Profiler.cs `Inner_Prefix` 334-344 / `Inner_Finalizer` 346-356 (contrast `AddAlways` 209 which has
  `alwaysBusy`); `AddAll` 154-169 (one inclusive slot per overload); PawnProfiler.cs `Overrides` 215-226.
- What is wrong: a timed method that calls itself records both calls (time counted twice, calls twice). `AddAll`
  times each overload; overloads that forward to another overload (`Reachability.CanReach(..., TraverseMode, Danger)`
  → `CanReach(..., TraverseParms)`, likely `ForbidUtility.IsForbidden` variants; check in IL) appear as separate rows
  that overlap. `Overrides(...)` times a subclass override and its base implementation at the same depth; an override
  that calls `base.TryGiveJob/HasJobOnThing/NeedInterval/CurrentStateInternal/GetPriority` makes two sibling rows
  where one contains the other. Also GenClosest `ClosestThingReachable` and `ClosestThing_Global_Reachable` are both
  depth 2 (PawnProfiler 236-237) though the first calls the second (check in IL).
- Fix (exact): pass `id` to `Inner_Prefix` (rename first param `int id`; Stubs forwards it) and keep
  `[ThreadStatic] static int[] busy` indexed by id; only the outermost call of a method records (flag in `St`). For
  override chains, record the depth as "inside another timed method of the same name" or document that rows of the
  same name overlap.
- Effort S. Risk low. Confidence high (mechanism); medium for which game methods actually chain.

## F7. Plant root at Priority.First runs before PlantBatch, so batched-away plant ticks are counted as real calls
- Severity: bug-low. Class: tooling.
- Files: Profiler.cs 113 (`priority = Priority.First` = 800) and 292 (`if (!__runOriginal) return; // skipped by an
  earlier prefix (e.g. wildlife LOD)`); PlantProfiler.cs 23 (root `Plant.TickLong`); PlantBatch.cs 30
  (`priority = Priority.High` = 600).
- What is wrong: the `__runOriginal` check only sees prefixes with priority > 800. WildlifeLod uses 1000 on purpose
  (WildlifeLod.cs 222, Patches.cs 76); PlantBatch uses 600, so Root_Prefix runs first, sees true, and times the call
  PlantBatch then skips. With `plantBatch` 8 (Maximum preset) callsPerTick of "Plant.TickLong (total)" is ~8x the
  real updates and avgUs ~1/8. msPerTick stays roughly right (it then also contains the PlantBatch check).
  Any other mod's skipping prefix at default priority is likewise invisible.
- Fix: give PlantBatch's prefix priority 1000 like WildlifeLod (it already respects `__runOriginal`; check overlaps.md
  for other Plant.TickLong prefixes), or have the root also take a postfix that reads `__runOriginal` (supported in
  postfixes in recent Harmony 2.x; check the shipped Harmony version) and discard the call if false.
- Effort S. Risk low. Confidence high.

## F8. Map generation timer: ~90 hot gameplay methods stay hooked for the whole session; the setting says "Costs nothing during normal play"
- Severity: perf-med (while on). Class: tooling.
- Files: MapGenProfiler.cs `Apply` 51-102 (prefix+finalizer on, among others, `GridsUtility.GetDistrict`,
  `RegionTraverser.BreadthFirstTraverse`, `Reachability.CanReach`, `ReachabilityUtility.CanReach`,
  `GenSpawn.Spawn`, `ThingGrid.Register/Deregister`, `ListerThings.Add/Remove`, `Thing.Destroy/DeSpawn/SpawnSetup`,
  `Pathing.RecalculatePerceivedPathCostAt`, `District.get_TouchesMapEdge`, `RegionDirtyer.*`, `CellFinder.*`);
  `LogOwners`/`TimeMethod` 186-235 add at the first generated map every `ThingComp.PostSpawnSetup` override and every
  other mod's hook on the spawn methods, never removed. Mod.cs 1237: "Costs nothing during normal play. Needs a restart."
- What is wrong: `CallPre` returns early when `mapDepth == 0`, but the Harmony wrapper, call and finalizer remain on
  each call; small methods like `GetDistrict`/`TouchesMapEdge` lose inlining. The "Everything" preset (Presets.cs 168)
  turns this on together with the tick profilers, so their numbers include it.
- Fix: patch the per-call timers in `Map_Prefix` (outermost) and `UnpatchAll("gabri.bigmappathing.mapgen-calls")` in
  `Map_Finalizer`, or at least correct the settings text and drop `profileMapGen` from "Everything". Patching takes
  time, so do it before `mapStart` is set (as LogOwners already is).
- Effort S-M. Risk low. Confidence high.

## F9. Map generation call timers: the 1-in-16 sampling saves the cheap part; a string-keyed dictionary update runs on every call
- Severity: perf-med (tooling accuracy). Class: tooling.
- File: MapGenProfiler.cs `CallPre` 116-125, `CallFin` 127-141, `byStep` 112.
- Quote: `if (__state != 0) { var key = (id, topStep); byStep.TryGetValue(key, out var v); ... byStep[key] = (v.calls + 1, v.ticks + dt); }`
- What is wrong: unsampled calls set `__state = -1`, which is `!= 0`, so every call does two lookups in a
  `Dictionary<(int, string), ...>` (the string `topStep` is hashed twice per call), far costlier than the
  `Stopwatch.GetTimestamp()` that sampling skips (comment 107-108 says sampling is there so functions called millions
  of times don't drown the run). The lookup also sits inside the timed span for sampled calls (F5) and is then x16.
- Fix (exact): keep a step index (`int topStepIdx`, set in `Push` when `stack.Count == 0`, names in a `List<string>`),
  and per `Agg` a `long[] calls, ticks` grown by step index; `CallFin` does two array adds. Read the timestamp first.
- Effort S. Risk low. Confidence high.

## F10. Map generation timers mutate shared state from any thread
- Severity: bug-low (potential crash during map generation). Class: tooling/safety.
- File: MapGenProfiler.cs `CallPre` 119-124 (`a.depth++`, `++a.seen`), `CallFin` 129-138 (`a.depth--`, `byStep[...] =`),
  `Step_Prefix` 354-359 / `Pop` 161-175 (List/Stack). `genThread` is captured (255) but used only for stack capture (120).
- What is wrong: new-game map generation runs in a long event that is probably asynchronous (worker thread; check in
  IL), and 1.7 uses `Parallel.ForEach` in path-data upkeep (findings 52). If any of the ~90 timed methods
  (`GetDistrict`, `RegionTraverser.BreadthFirstTraverse`, `RoofGrid.SetRoof`...) runs on a worker while `mapDepth > 0`,
  concurrent writes to the `byStep` Dictionary can corrupt it or throw inside a finalizer, which replaces the original
  exception path and can abort map generation.
- Fix: in `CallPre`, `if (mapDepth == 0 || Environment.CurrentManagedThreadId != genThread) return;` (and the same
  guard in `Step_Prefix`/`Named` prefixes and `Pop`). One int compare.
- Effort S. Risk low. Confidence medium (the missing guard is certain; whether a timed method runs in parallel during
  generation is unverified).

## F11. Profiler engine hot path: MethodBase-keyed dictionaries, ~7 Interlocked ops and a lock per timed call
- Severity: perf-med (profiling sessions; distorts enclosing timers, F5). Class: tooling.
- File: Profiler.cs 86-87 (`Dictionary<MethodBase, RootInfo> roots`, `Dictionary<(MethodBase, int), Slot> inner`),
  `Root_Prefix` 290-293, `Root_Finalizer` 317-323 (`r.Get(...)` = `lock (ByCategory)` + string-keyed lookup per root
  call, 70-81), `Inner_Finalizer` 348-353, `Record`/`RecordAlloc`/`RecordNest` 260-278 (3 + 1 + up to 3 Interlocked).
- What could be faster: the id is already passed by Stubs. Use arrays: `RootInfo?[] rootById`, `Slot?[][] innerByScope`
  (`[scopeId][id]`); resolve the inner slot in the prefix and carry it in `St` (add `Slot? S`), so the finalizer does no
  lookup. Inner/Always/Job timers only record on the main thread, so they can use plain `+=` on the slot (Flush and
  Hitches also run on the main thread); keep Interlocked only for roots that may run off-thread (async map gen spikes
  root). For category roots, map the category to a small int (Category returns fixed strings) and keep `Slot[]` per
  root. Per pawn tick this removes a lock + string hash per root call, which today lands in ThingProfiler's pawn self
  time and the TickPhases list time. Results stay exact.
- Effort M. Risk low. Confidence high (op count); medium on the size (~40 ns of locked adds per timed call on a modern
  x64, so ms per tick at 10^5 timed calls).

## F12. ThingProfiler: two dictionary lookups per comp tick and a ThingDef-keyed dictionary per thing tick
- Severity: perf-med (while on). Class: tooling.
- File: ThingProfiler.cs 28-30, `CompFin` 51-53 (`compKey` by MethodBase, then `compAcc` by string), `Fin` 130.
- What could be faster: comp timers fire for every comp tick of every ticking thing; their after-stamp work lands in
  the owning thing's self time (and the TickPhases list time). Use `Acc?[] compAccById` indexed by the Stubs id
  (CompFin already gets `id`) and `Acc?[] accByDef` indexed by `ThingDef.index` (sized from
  `DefDatabase<ThingDef>.DefCount`, grown on demand). If `Def.GetHashCode` hashes `defName` (check in IL) the current
  per-thing lookup hashes a string every tick. Flush iterates the arrays. Exact.
- Also cleanup: 183 `OrderByDescending(x => x.Value.ticks + x.Value.alloc * 0)` and 190-192 re-sort the whole
  `compAcc` inside the loop (`compAcc.OrderByDescending(...).Take(25).Any(...)` per row): compute the top-25 key set once.
- Effort S. Risk low. Confidence high.

## F13. PawnProfiler job timers: filter cost inside the root's time, a string built per call, job read at the end
- Severity: bug-low. Class: tooling.
- File: PawnProfiler.cs 139-142 (`Job_Prefix` priority `First - 2` runs after `Root_Prefix` at First, i.e. after the
  root's start stamp), `Job_Prefix` 255-263, `JobRecord` 268-281.
- What is wrong:
  - `Job_Prefix` calls `Measured(__instance)` for every pawn's `Tick` and `TickInterval`; for target 1 that is
    `p.HostileTo(Faction.OfPlayer)` (faction relation walk, 78 factions on the end-game colony). That cost is inside
    every pawn's root time; the root already evaluated the same filter (`InnerFilter`, 52/303) before its stamp.
    Reuse it: expose `Profiler.InnerSuppressed` and read it in `Job_Prefix`.
  - `JobRecord` builds `what + "|" + job + "|" + detailTarget` on every measured call (274): an allocation per colonist
    per Tick/TickInterval, after the job timer's stamps but inside the root's alloc window (finalizer priority `Last+2`
    runs before the root's `Last`). AllocBias doesn't know about it, so colonist `allocKBPerTick` is inflated (tens of
    bytes per call). Use `Dictionary<(JobDef?, bool, int), Slot>`.
  - The job is read after the tick (273), so the job search that picked a new job is billed to the new job, not to
    "searching"/the previous job. Capture `CurJobDef` in the prefix (extra field in the state) and decide which to use
    (or label rows "ended the tick doing X").
- Effort S. Risk low. Confidence high.

## F14. Frame and UI profilers read other mods' patches in the mod constructor; patches applied later are never timed
- Severity: bug-low. Class: tooling.
- Files: MapProfiler.cs `ApplyFrame` 164-178 and 196-206; UiProfiler.cs `OtherMods` 145-158 (called 25, 86-89, 119).
  Both run from Mod.cs 451/453 (constructor).
- What is wrong: `Harmony.GetPatchInfo` at that point sees only mods whose constructors already ran; mods later in the
  load order and `[StaticConstructorOnStartup]` patchers are missed, so "[patch by ...]" rows (e.g. colonist-bar
  replacers, render patches) are absent and their time is unattributed. `Profiler.AddPatchesOf` (230) already defers
  to `LongEventHandler.ExecuteWhenFinished` for exactly this reason (comment 224-225).
- Fix: replace both blocks with `Profiler.AddPatchesOf(h, s, depth, method, what)`. Same for StorytellerProfiler's
  `hooked` loop 185-195 when it is enabled at GameReady (fine) vs. on the settings screen (also fine: late). Only the
  two constructor-time places need the change.
- Effort S. Risk low. Confidence high.

## F15. Labels that promise more than the timer measures
- Severity: bug-low. Class: tooling.
- MapProfiler.cs 60-61: `"ListerBuildings." + lb + " (anywhere)"` via `AddAll` → inner timers record only inside the
  map scope's roots (MapPreTick/MapPostTick), not "anywhere" (alerts, work givers and UI call these too). Use
  `Profiler.AddAlways` (it exists for exactly this) or drop "(anywhere)".
- PawnProfiler.cs 78-86: `WealthWatcher.ForceRecount` and its parts (`CalculateWealthItems/Floors`,
  `GetEquipmentApparelAndInventoryWealth`, `StatWorker_MarketValue.*`, `Thing.get_MarketValue`) are inner timers, so they
  only record when a recount happens inside a pawn tick; v1.0.18 added the "Always" parent (89) but the children
  stay pawn-root-only, so children don't add up to the Always parent. `Thing.MarketValue (one item valued)` at depth 3
  under the recount also counts every MarketValue call made in pawn ticks outside recounts. Make the children
  AddAlways too, or gate them on the IdeaProbes `recountDepth > 0`.
- PawnProfiler.cs 74 comment "who asks how often" for `MapPawns.AllPawnsUnspawned`: inner, so only callers inside pawn
  ticks.
- Effort S. Risk none. Confidence high.

## F16. Registering the same method twice in one scope silently replaces the first row
- Severity: bug-low. Class: tooling.
- Files: Profiler.cs `Add` 130 (`inner[(m, scope.Id)] = slot;`); PawnProfiler.cs 114 (`[idea] JobGiver_GetFood.TryGiveJob
  (food search)`, depth 1) and 228 (`Overrides(typeof(ThinkNode_JobGiver), 3, "TryGiveJob")`, which includes
  `JobGiver_GetFood.TryGiveJob`).
- What is wrong: with detail timers on, the depth-3 slot overwrites the depth-1 one; the `[idea]` row never records
  and is dropped from the CSV (calls == 0), leaving its depth-2 children (118-120) without their parent.
  `AddPatchesOf` 239 has the opposite problem: it skips a patch method already patched by ANY scope, so the second
  scope gets no row.
- Fix: in `Add`, if `inner` already has the key, keep the first slot and log once; in `AddPatchesOf`, skip only when
  `inner.ContainsKey((p.PatchMethod, scope.Id))`.
- Effort S. Risk none. Confidence high.

## F17. Cost per mod (mods.csv): other mods' patches are never counted; nested mod-tagged rows are counted twice
- Severity: bug-low. Class: tooling.
- Files: label producers Profiler.cs 240 (`$"[patch on {what} by {p.owner}] {Type}.{Method}"`), UiProfiler.cs 154,
  MapProfiler.cs 174/203; consumer Diagnostics.cs 104-108 (takes the text between the LAST `[` and `]` as the
  assembly name; comment 108 "Mod-tagged timers sit under untagged vanilla parents, so adding them up doesn't double
  count"). Nested tagged rows: PawnProfiler.cs 102-110 and CombatProfiler.cs 92 via `WorldPawnTrims.Callees`
  (depth 2 and 3 rows all tagged `[asm]`, under a parent tagged with the same assembly at 108).
- What is wrong: for patch rows the last bracket is "[patch on X by owner]", not an assembly, so the lookup fails and
  the cost of every other mod's Harmony patch (the main thing cost-per-mod is for) is left out. Callee rows are
  nested inside each other and inside a tagged parent, so the mod's cost is summed 2-3 times.
- Fix: append ` [{p.PatchMethod.DeclaringType.Assembly.GetName().Name}]` to patch labels; tag only the outermost row
  of a Callees tree (or pass the parent's depth to Diagnostics and count only rows whose ancestors are untagged).
- Effort S. Risk none. Confidence high for the parsing; medium for how often Callees trees are active (Isekai/CE).

## F18. Work giver profiler: post-loop job creation billed to the wrong giver; avg per scan includes failed checks; file writes inside a pawn tick
- Severity: bug-low. Class: tooling.
- File: WorkGiverProfiler.cs `Close` 73-81, `CanUse_Prefix/Postfix` 105-119, `Issue_Finalizer` 88-103, `Write` 121-141.
- What is wrong:
  - Time between one `PawnCanUseWorkGiver` and the next is billed to the giver checked last. In
    `JobGiver_Work.TryIssueJobPackage` the givers of one `priorityInType` group are all scanned first and the winning
    giver's `JobOnThing/JobOnCell` for the best target runs after the group loop (check in IL), with no further
    `PawnCanUseWorkGiver` call, so that call (for DoBill it includes the ingredient search) is billed to the last giver
    checked in the group, which may not be the producer. Same root cause as known item 1 (WorkSkip), here in the
    measurement.
  - 134: `avgMsPerScan = a.ticks * f / a.scans` but `a.ticks` also gets the time of checks that returned false
    (`Close` at 118 adds `dt` without `scans++`). Keep `checkTicks` and `scanTicks` apart.
  - `Write` (every 10 s, 99) runs inside the pawn's tick: `File.ReadLines` (124) + StreamWriter + LINQ, billed to that
    pawn's Pawn.Tick root, the `[idea] JobGiver_Work.TryIssueJobPackage` timer, ThingProfiler and the hitch catcher.
    BillProfiler.cs 80-81 does the same inside `WorkGiver_DoBill.JobOnThing`. Move both writes to `Stats.MaybeFlush`.
  - Neither aggregate is reset when the profiler is switched off/on or a game is left (BillProfiler.cs 20 says "since
    the profiler was switched on").
- Effort S. Risk low. Confidence medium (game loop structure, check in IL), high for the other three.

## F19. UiProfiler keeps the old game's alerts (and the map objects they list) alive across a load
- Severity: bug-low (memory, only with the interface profiler on). Class: tooling.
- File: UiProfiler.cs 126 `private static readonly HashSet<Alert> recalcSeen` (cleared only on a new frame inside
  `Recalc_Prefix` 134); GameReset.cs 23-57 doesn't list it.
- What is wrong: after leaving a game the set still holds last frame's Alert objects; alerts keep culprit lists
  (pawns/things → map), so the old map can stay reachable while the next save loads, the exact situation the
  2026-12-11 GameReset entries fixed (GameReset.cs 53-56).
- Fix: add `(typeof(UiProfiler), "recalcSeen")` to `GameReset.Fields`. Exact.
- Effort S. Risk none. Confidence medium (alert fields holding things: check in IL).

## F20. Profiler windows are not reset when the game changes
- Severity: bug-low. Class: tooling.
- Files: Profiler.cs `Flush` 367-372 (`scope.lastGameTick`), ThingProfiler.cs 143 (`lastTick`), StatProfiler.cs 153
  (`lastGameTick`); Stats.cs 82-100 (`lastFlushTimestamp`, `lastGameTick`); GameReset.cs has none of them.
- What is wrong: loading a save whose `TicksGame` is higher than the last flushed tick gives a first window of
  `newTick - oldTick` ticks (possibly millions) containing the old game's tail plus loading-time work: diluted rows;
  frame/UI scopes also get menu and loading frames (F1). A lower tick is handled (reset).
- Fix: in `GameReset.Postfix` (or `Game.FinalizeInit`) call a new `Profiler.ResetAll()` that sets every
  `lastGameTick = -1` and clears slots, and the same for ThingProfiler/StatProfiler/Stats.
- Effort S. Risk none. Confidence high.

## F21. StorytellerProfiler: allocations every tick and on every CanFireNow anywhere
- Severity: perf-low. Class: tooling.
- File: StorytellerProfiler.cs `QuestManager_Prefix` 263 → `OpenOutside` 243-250: every `QuestManagerTick` (every
  tick) opens a window: `firedThisTick.Add("outside the storyteller: " + label)` allocates a string each tick (248),
  `EndKey` → `Add(tickAggs, ...)` allocates a new `Agg` each tick (tickAggs is cleared every tick), plus string-keyed
  dictionary work in `Begin`/`EndKey`/`totals`. `Check_Prefix` 315 builds `"check " + defName` before `Begin` checks
  `inTick`, i.e. on every `IncidentWorker.CanFireNow` call anywhere (UI, dev, quests); `Run_Prefix` 318-321 and
  `QuestTest_Prefix` 323 likewise.
- Fix: precompute the label constant; check `inTick != 0 && UnityData.IsInMainThread` before building keys; cache
  keys per def (`Dictionary<Def, string>`); reuse `Agg` objects (clear values instead of entries). Exact.
- Also (measurement, low): `Part_Prefix` 330-334 times each `MoveNext` of a part's iterator, so a part's "xcalls" is the
  number of MoveNext steps (yielded incidents + 1), and `explainedByPartsMs` (347) sums all "part ..." keys, double
  counting a part whose iterator enumerates its base class's iterator (different key). Label calls as steps.
- Effort S. Risk none. Confidence high.

## F22. SaveProfiler: per-thing string building inside the measured save
- Severity: perf-low. Class: tooling.
- File: SaveProfiler.cs `Deep<T>` 151-156: per saved thing, `th.def.category.ToString().ToLowerInvariant()` and two
  interpolated keys (`$"things: {kind} (all)"`, `$"  thing: {defName}"`) plus two string-keyed lookups. With ~10^5
  non-compressible things on a 1000x1000 map that is several hundred thousand allocations during the save; it sits
  outside each thing's `dt` but inside "map (total)" and "(whole save)", inflating the save time being measured
  (estimate a few % of 2.7-3.8 s) and adding GC pressure at save time.
- Fix: cache `(string kindKey, string defKey)` per ThingDef in a `Dictionary<ThingDef, ...>` (or array by def.index).
  Exact; nothing in the save output changes (the transpiler only wraps the same Scribe calls).
- Effort S. Risk none. Confidence high.

## F23. CSV files written with the current culture
- Severity: bug-low (cleanup). Class: tooling.
- Files: StorytellerProfiler.cs 350 (`$"{DateTime.Now:yyyy-MM-dd HH:mm:ss},...,{ms:F1},{parts:F1},..."`), 366;
  WorkGiverProfiler.cs 130, 134; BillProfiler.cs 114, 116. Profiler/Thing/Stat/MapGen/Save use `InvariantCulture`.
- What is wrong: if the thread culture uses a decimal comma, numbers split CSV columns; `:` in a custom date format is
  the culture's time separator. RimWorld may force invariant culture on the main thread (check in IL); if so this is
  only a consistency issue.
- Fix: `string.Format(CultureInfo.InvariantCulture, ...)` / `FormattableString.Invariant($"...")`.
- Effort S. Risk none. Confidence medium.

## F24. Switched off in game, TickPhases and ThingProfiler keep doing their full work
- Severity: perf-low. Class: tooling.
- Files: TickPhases.cs 82-84 (`Start`/`Thing_Finalizer` on every `Thing.DoTick`, no `Collecting` check), 142-148
  (component finalizers), 94-104 (list finalizer); ThingProfiler.cs `Pre`/`Fin` 102-138 and `CompPre`/`CompFin` 35-58
  (no setting check; `Flush` is skipped while off, Stats.cs 130, so `acc` just keeps accumulating).
- What is wrong: the hooks stay until restart (documented), but unlike `Profiler` roots (`Enabled()` check) these do
  the full timing/dictionary work every thing tick. Cheap static-bool checks (`if (!TickPhases.Collecting)` /
  `if (!Settings.profileThings) { __state = -1; return; }`) cut the cost to the Harmony call itself.
- Effort S. Risk none. Confidence high.

## F25. Thing tick timers see only Thing.DoTick (check whether rare/long tickers go through it)
- Severity: bug-low (possibly bug-med). Class: tooling.
- Files: ThingProfiler.cs 73 (`Thing.DoTick` only), header 15 "the call the tick lists make for each ticking thing";
  TickPhases.cs 82 (slow-thing catcher); the comp timers 82 include `CompTickRare`/`CompTickLong`.
- What is wrong if `TickList.Tick` calls `TickRare()`/`TickLong()` directly for Rare/Long lists (as in 1.5/1.6 to my
  memory; check in IL for 1.7): plants (TickLong, the biggest population on big maps) and every rare ticker are
  missing from "(all ticking things)", "(everything else)" and the slow single-thing catcher, while their comp rows
  still appear with no thing line above them. Compare `(all ticking things)` msPerTick with the sum of TickPhases'
  `TickList.Tick [Rare]/[Long]` rows to see.
- Fix: if confirmed, also patch `Thing.TickRare` and `Thing.TickLong` (declared on Thing, virtual: patch the base and
  the overrides, or patch the call sites in `TickList.Tick` with a transpiler wrapper), with the same Pre/Fin.
- Effort S-M. Risk low. Confidence low-medium (game code not available).

## F26. "Building_TurretGun.Tick (vanilla turrets)" also contains modded turrets that call base.Tick
- Severity: bug-low. Class: tooling.
- File: CombatProfiler.cs 23 and 27-32.
- What is wrong: a modded subclass of `Building_TurretGun` with its own `Tick` gets its own root (31); if it calls
  `base.Tick()`, the vanilla root records too (nested same-scope root), so the "vanilla" row includes modded turrets
  and the two rows overlap.
- Fix: label the base row "Building_TurretGun.Tick (incl. subclasses calling base)", or apply F3's exclusive accounting.
- Effort S. Risk none. Confidence medium.

## F27. Idea timers on hot methods are installed with the plain pawn profiler, and the code says that is cheap
- Severity: perf-low. Class: tooling.
- File: PawnProfiler.cs 63-128 are installed before 130-134 `// roots only: cheap enough to leave on`; they include
  inner timers on `ReservationManager.CanReserve/IsReservedByAnyoneOf/FirstRespectedReserver`, `GenClosest.*`,
  `Need_Beauty.CurrentInstantBeauty`, `Thing.get_MarketValue`, plus `AddAlways` timers (HashSet add/remove per call) on
  `QuestManager.IsReservedByAnyQuest`, `QuestUtility.IsBorrowedByAnyFaction`, `WorkGiver_DoBill.JobOnThing` (also
  IdeaProbes prefix+postfix), `WorldObject.DoTick`. "Low TPS" (Presets.cs 163) has pawns on, so TPS of those sessions
  carries this. open.md 12/15 already plans to offer removing the v1.0.18 idea timers (rule 6); the v0.11/v1.0.11
  ones (65-86) are older and answered too.
- Fix: offer removal (rule 6); fix the comment; or gate the idea timers behind their own switch.
- Effort S. Risk none. Confidence high.

## F28. Small cleanups and stale comments
- Severity: cleanup. Class: tooling.
- Profiler.cs 343 `else CntIdle++; // v0.34.1: Harmony still passes __originalMethod to the finalizer (~96 B)`: stale
  since Stubs (v0.35); the idle pass allocates nothing now, so the idle correction subtracts ~0 B.
- Profiler.cs 28 comment (see F5).
- StatProfiler.cs 172: `DefDatabase<StatDef>.AllDefsListForReading.FirstOrDefault(d => d.index == i)` per row (closure
  + O(n)); `index` is the list position (check), so `[i]` with a bounds check.
- MapProfiler.cs 89-96: `UpdateIncrementally` timers on path-data sources never record (sources run in
  `Parallel.ForEach` on workers and inner timers are main-thread only; findings 52). They only cost a call; remove
  or note in the label.
- Stubs.Pair creates one dynamic type per timed method (thousands with detail timers): startup time only.
- FastSpawnedRemove.cs 68-78 (PlantProfiler rows): in unordered mode the whole removal including `notifyRemoved` is
  recorded as "search (LastIndexOf)"; label it.

---

## Items that look suspicious but are fine (no need to re-check)
- Harmony `__state` sharing: every prefix/finalizer pair in these files is either declared in one class (ThingProfiler
  Pre/Fin, StatProfiler, IdeaProbes, TickPhases StartA/List_Finalizer and Start/Thing_Finalizer, Storyteller
  `Time`, SaveProfiler, MapGen) or built by `Stubs.Pair` into one generated class (the v0.38.2 fix). No pair crosses classes.
- Root skip detection works for Wildlife LOD: its prefix has priority 1000 > First (Patches.cs 76), so `Root_Prefix`
  sees `__runOriginal == false`. Only PlantBatch (F7) is below.
- Exceptions: every timer that opens state closes it in a finalizer (Profiler, TickPhases, ThingProfiler restores
  `depth`, StatProfiler `depth--`, MapGen `Pop`/`a.depth--`, Storyteller `End` + `CloseOutside`, DrawFast). Postfix-only
  hooks (IdeaProbes.Bill_Postfix, WorkGiver CanUse_Postfix, Bill Usable_Postfix, Stat Repeat_Postfix) open no state;
  WorkGiver's dangling `cur` after an exception is closed by `Issue_Finalizer`.
- Units: all Stopwatch math checked (`t*1000/Frequency` ms; avgUs `ms*1000/calls`; ThingProfiler `f*1000` µs;
  storyteller/mapgen/save ms; TickPhases 2 ms threshold). No ms/ticks mix-ups apart from the denominators in F1/F18.
- Nest counters: `nm = CntTimer - st.NM - 1` correctly removes the timer's own increment (Root, Inner, StartA, Job).
  ThingProfiler self/child arithmetic (116-136) is correct for nested DoTick.
- MapGen sampling scale factor reads `a.seen` in the finalizer, equal to the prefix's `n` because recursive calls
  return before `++a.seen` (single thread; see F10). Recursion is guarded per function.
- StatProfiler threading: `depth`/`starts` are ThreadStatic and totals use Interlocked; `Repeat_Postfix` is main-thread
  only; `depth == 1` in the postfix is the top-level call because the finalizer decrements later.
- StorytellerProfiler key nesting (same key inside itself counted once) and outside windows are balanced.
- SaveProfiler respects rule 4: the transpiler swaps Scribe calls for wrappers that call the same method with the same
  arguments, while loading too (`On` is false). `PartFin` uses `__originalMethod` (bugcheck R5 exception), only during
  save/load.
- `TickPhases.IsSlow` would return true for everything if TickPhases were never applied (`slowThingTicks` 0), but its
  only callers check `Collecting` first (WildlifeLod 282, Patches 300/319).
- `AllocBias.EnsureMeasured` patches/unpatches calibration methods once, inside the first flush (one-time spike in
  the MapPreTick phase); harmless.
- `AddAlways` re-entrancy via `alwaysBusy` is correct; a method added twice records once.
- Hitches' per-frame loop over `Profiler.AllSlots()` is O(slots) (thousands with detail timers): microseconds.

## Could not determine (game code not available)
- Whether 1.7 `TickList.Tick` sends Rare/Long tickers through `Thing.DoTick` (F25).
- Whether new-game map generation runs on a worker thread in 1.7 and whether any MapGen-timed method runs in a
  `Parallel` loop during it (F10).
- `Def.GetHashCode` implementation (F4, F12 cost size).
- Exact structure of `JobGiver_Work.TryIssueJobPackage` (post-loop job creation; F18).
- Whether RimWorld forces `CultureInfo.InvariantCulture` on the main thread (F23).
- Whether `Pawn_CarryTracker` / `WorldPawns.WorldPawnsTick` call `Pawn.Tick` (F2, F3), whether `Map.MapUpdate` runs
  while paused (F1), and whether the shipped Harmony supports `__runOriginal` in postfixes (F7 alternative fix).

## Files fully read (line counts)
Profiler.cs 427, TickPhases.cs 161, PawnProfiler.cs 367, MapProfiler.cs 209, MapGenProfiler.cs 403,
StorytellerProfiler.cs 371, ThingProfiler.cs 204, StatProfiler.cs 209, UiProfiler.cs 159, CombatProfiler.cs 123,
SaveProfiler.cs 197, BillProfiler.cs 118, WorkGiverProfiler.cs 142, PlantProfiler.cs 56, SpikeProfiler.cs 54
(total 3,200). Also read: Stubs.cs, AllocBias.cs, parts of Mod.cs, Presets.cs, Stats.cs, Hitches.cs, Diagnostics.cs,
GameReset.cs, PlantBatch.cs, WildlifeLod.cs, WorldPawnTrims.cs, DrawFast.cs, FastSpawnedRemove.cs, spec/rules.md,
ADR-0005, spec/findings.md (profiler parts), spec/open.md.
