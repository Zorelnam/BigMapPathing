> Detail notes for area C2 of the Big Map Pathing v1.0.22 audit (eb97726), written by the area review.
> Main report: ../bmp-full-audit-2026-12-19.md. Items marked [re-checked] there were read again by the lead;
> the rest are as traced here. Game-code claims marked (check in IL) are unverified.

# Group C2 audit: ColonyFast, MoodTotalFast, MergeFast, ReqApparelFast, ApparelFast, QuestPickFast, WealthPriceMemo, PawnListReuse, PawnPrewarm, SmallFast, TurretIdle, HeldPawnsCache

Commit eb97726 (v1.0.22). Review only. Every claim about game code is marked "(check in IL)"; game IL was not available.
Line numbers are for the files at eb97726.

Ordered roughly by how much they matter.

---

## C2-1 HeldPawnsCache keeps every map that is closed during play in memory (strong dictionary keyed by MapPawns)
- Severity: bug-med (memory). Class: exact / safety.
- File: Source/WorldPawnTrims.cs, class HeldPawnsCache, line 306 (also 389).
  `private static readonly Dictionary<MapPawns, Entry> walked = new(); // ... GameReset empties it`
  `if (!walked.TryGetValue(__instance, out var e)) walked[__instance] = e = new Entry();`
- Problem: the key is held strongly, and the value's `snap` holds that map's held pawns. `MapPawns` holds a reference to
  its `Map` (`private Map map`, check in IL). Entries are only removed by GameReset (ClearAllMapsAndWorld, i.e. leaving
  the game). Each map closed during a session (quest sites, ambush and encounter maps, a settlement attacked and left,
  pocket maps, gravship departure maps) stays reachable for the rest of the session: all its grids, things and pawns.
  AllPawnsUnspawned is called for every map (mods call it per colonist, the goodwill rule calls it per faction), so any
  map that existed for a few ticks gets an entry. With ADR-0043's memory budget (24 GB of 32 on the test base), a few
  temporary maps per game year add up. ColonyFast and MergeFast already use ConditionalWeakTable for the same reason.
- Fix: `ConditionalWeakTable<MapPawns, Entry>` (GetOrCreateValue). Or remove the entry in a postfix on
  `Game.DeinitAndRemoveMap` / `MapDeiniter.Deinit` (check in IL for the 1.7 name). Results unchanged (exact).
- Verify: open and abandon a quest map, force a full GC, check with MemoryWatch / a heap snapshot that the map is gone
  (today it should stay). Effort S, risk very low.
- Confidence: high on the code (strong refs, no removal path); medium that MapPawns.map exists in 1.7 (check in IL),
  though the snapshot pawns alone already keep that map's pawn graphs alive.

## C2-2 Transpilers that throw break other mods' patches when Harmony re-applies them (MergeFast, ReqApparelFast, ApparelFast)
- Severity: bug-med (compatibility). Class: safety.
- Files / lines:
  - Source/MergeFast.cs, Transpiler, line 117: `... throw new Exception("the merge check looks different");`
  - Source/ReqApparelFast.cs, Transpiler, line 108: `if (n != 1) throw new Exception($"expected one read of the pair list, found {n}");`
  - Source/ApparelFast.cs, Transpiler, line 63: `if (last < 0) throw new Exception("pick call not found");`
- Problem: Harmony rebuilds the replacement method from the original IL and runs every transpiler again each time
  any mod adds a patch to the same method. If a later mod's transpiler (ordered before ours) changes the shape, our
  transpiler throws inside that other mod's `harmony.Patch(...)` call, so that mod's patch fails (logged against
  that mod) and the method can stay half patched. Throwing is fine at our own first Apply (it is caught by
  Patches.Try), but not at re-application. ColonyFast.ValidateThing_Transpiler (ColonyFast.cs 401-448) already does
  this right: catch, log, return the code unchanged.
- Fix: in all three, on a shape mismatch set `Aside = true; AsideWhy = "..."` (ApparelFast has no Aside flag, see
  C2-5), log once, and `return instructions` unchanged. Keep the throw only behind a "first application" flag if you
  want Patches.Try to report it. Results unchanged.
- Verify: a test mod that transpiles JobOnThing to remove the `NoMergeTarget` ldstr and patches after us. Today its
  Patch call throws; after the fix it succeeds and MergeFast says "off". Effort S, risk none.
- Confidence: high (Harmony behaviour); how likely a conflicting mod is: low to medium.

## C2-3 Beauty and storage-cell caches: every roof change and every region rebuild wipes the whole map's cache, and neither cached function reads rooms
- Severity: perf-med. Class: exact.
- File: Source/ColonyFast.cs, Roof_Postfix line 213, Rooms_Prefix lines 215-219, BumpAll lines 194-199, Fresh 201-202.
  `public static void Roof_Postfix(RoofGrid __instance) => BumpAll(roofGridMap(__instance)); // rooms may become (un)roofed`
  `if (map?.regionDirtyer != null && map.regionDirtyer.AnyDirty) BumpAll(map);`
- Problem: `Fresh` needs `cs.global <= at`, so one BumpAll makes every cached cell on the map stale. BumpAll runs on
  every `RoofGrid.SetRoof` call (one per roof cell built, removed or collapsed) and every region rebuild (every wall,
  door or building built or destroyed, every mined rock cell). In an active end-game colony with construction and
  mining, the beauty cache lives only until the next such event, not the 500 ticks the label promises. That cuts the
  hit rate. Nothing measures it: BeautyHits/BeautyMisses exist, but findings.md has no number.
  What the cached functions read (check in IL):
  - `BeautyUtility.CellBeauty(c, map, counted)` reads the things in cell c (beauty stat, slot group and fillage), the
    terrain at c, and the roof at c only (outdoor filth / BeautyOutdoors). Rooms are used only by
    `FillBeautyRelevantCells`, which the prefix runs fresh on every call (line 238), never from the cache.
  - `NoStorageBlockersIn(c, map, thing)` and `BlockedForEverything` read only the things in cell c and
    `GetMaxItemsAllowedInCell(c)` (the buildings in c).
  So a roof change only needs `Bump(map, c)`, and a region or room rebuild needs nothing.
- Fix: `Roof_Postfix(RoofGrid __instance, IntVec3 c) => Bump(roofGridMap(__instance), c);` (SetRoof's first
  parameter, check its name in IL). Drop Rooms_Prefix, or keep it only behind a check that some cached input really
  reads rooms. Exact if the IL confirms the lists above.
- Verify: log BumpAll calls per 1000 ticks and the hit ratio before and after on the end-game save. Run paranoid mode
  for the beauty and storage checks (mismatches.csv must stay empty beyond the known lag). Effort S, risk low.
- Confidence: medium-high on the logic; the size of the gain is unmeasured.

## C2-4 Full-storage cache: no stand-aside when another mod patches NoStorageBlockersIn (e.g. deep storage mods), and its self-check can never turn it off
- Severity: bug-med (compatibility). Class: exact~ (lags) / safety.
- File: Source/ColonyFast.cs, Store_Prefix 295-313, Store_Postfix 315-324, BlockedForEverything 327-340; Guard.cs
  byCheck 93-103 (no "full storage cells" entry, so `Verify.Bad("full storage cells")` only reports).
- Problem: Store_Postfix stores "blocked for every item" from our own copy of the vanilla rule (`BlockedForEverything`,
  vanilla max items per cell) whenever the final result is false. Store_Prefix then answers `false` without running
  anything. A mod that prefixes or transpiles `StoreUtility.NoStorageBlockersIn` to allow several stacks per cell
  (LWM's Deep Storage is the usual one; check its current patch list) can get a cell flagged as full for everything
  by the vanilla rule. Then:
  - if our prefix runs before theirs and they respect `__runOriginal`, items aren't stored there until the next bump in
    that cell or 250 ticks;
  - if they don't respect it, the two prefixes fight over `__result`.
  There is no LateChecks or Rewrites stand-aside for this method (the Beauty, Mood and Position replacements at least
  have Rewrites.T). The Verify comparison would see the mismatch but never trips a Guard (by design for "lagging"
  caches), so it stays on all session.
  Related invalidation hole: `Thing.TryAbsorbStack` lowers `other.stackCount` directly. The StackChange_Postfix
  (line 206) bumps only `__instance`'s cell, so a spawned `other` in another cell that goes from full to partial is
  not bumped (rare: `other` is usually unspawned, check in IL).
- Fix: add `LateChecks.Add("full storage cells", ...)`, and at ExecuteWhenFinished stand aside (a static Aside flag
  read in Store_Prefix/Store_Postfix) when `LateChecks.Others(NoStorageBlockersIn)` lists any foreign patch.
  Optionally also when `GetMaxItemsAllowedInCell` is patched, since BlockedForEverything reasons with it. Add the
  check to byCheck with a guard that trips only on "remembered as full but the item fits now", which is a hard error
  rather than lag once every input is hooked. Results then match the game with such mods.
- Verify: with Deep Storage loaded, the Overview should show "off: another mod patches it". Without it, nothing
  changes. Effort S, risk low.
- Confidence: medium (depends on the deep storage mod's current patch shape, check in its DLL).

## C2-5 ApparelFast: no self-check, no stand-aside, and it ignores the game's filter and weight function it is handed
- Severity: bug-low/med (safety). Class: exact~ (same odds, ADR-0013).
- File: Source/ApparelFast.cs, Apply 37-44, Pick 72-117 (weights built at 85-87).
  `float w = canUseStuff(pawn, p) ? p.Commonality : 0f;` (the `source` and `weightSelector` arguments are used only
  in the fallback at line 76)
- Problem: `Pick` swaps in its own idea of the candidates (`usableApparel` filtered by CanUseStuff) and weight
  (`ThingStuffPair.Commonality`). It throws away the `source` enumerable (the game's Where predicate) and the
  `weightSelector` lambda the game passes. If 1.7's predicate or weight lambda holds anything more (check in IL), or
  another mod transpiles those lambdas or the method (apparel or race mods), the odds change silently. ApparelFast is
  the only feature in this group with no Guard, no Aside, no LateChecks and no Overview status line. The transpiler
  is installed even when the setting is off.
- Fix (keeps the same-odds behaviour):
  1. Build the weights with the delegate the game passes: `float w = canUseStuff(pawn, p) ? weightSelector(p) : 0f;`
     (same cost; follows any change to the weight lambda).
  2. Add a Guard. When `Due()`, enumerate `source` once and compare the (pair, weightSelector(pair) > 0) list in
     order with the positive-weight entries of `pairs/weights`. That compares structure, not draws, so it fits
     ADR-0013. Trip on a difference.
  3. Stand aside (LateChecks.Others) when another mod patches GenerateWorkingPossibleApparelSetFor, its compiler
     helpers (`LateChecks.HelpersOf`), or CanUseStuff.
  4. Don't throw in the transpiler (C2-2).
- Verify: self-checks on, generate 50 raiders with a big apparel mod list: 0 trips. Effort M, risk low.
- Confidence: high that the checks are missing; medium-low that 1.7's predicate or weight differ today.

## C2-6 Region move skip is labelled "same membership / exact", but it changes the order of the region lists, which game searches use to break ties
- Severity: bug-low (labelling / exactness). Class: exact (claimed).
- File: Source/ColonyFast.cs, Position_Prefix 106-144 (doc comment 101-105 states it); Mod.cs 695-696 tooltip
  "Same membership."; spec/features.md line 40 class "E".
- Problem: vanilla removes the pawn from every old region list and appends it to every new one, so a moving pawn
  always goes to the end of each region's ListerThings group lists. The skip leaves it where it was. Region listers are
  read in order by `GenClosest.RegionwiseBFSWorker` (closest by strict `<` on integer squared distance, so the first
  in list order wins ties, which are common on a grid) and by other region walks over ThingRequestGroup.Pawn or
  Everything (check in IL for the 1.7 callers; RCellFinder and JobGiver code using ClosestThingReachable with the Pawn
  group). So which pawn is picked at equal distance can differ from vanilla, and the simulation diverges. Distribution
  and validity are the same, so this is ADR-0013 "equally valid choice, different draw", which per ADR-0001/0013 must
  say so in the tooltip and be marked E~ in features.md, like unordered spawned removal.
- Fix: relabel (tooltip: "... same membership; a pawn's place in a region's list can differ, so equally close pawns
  may be found in a different order"; features.md E~). Exact order can't be kept without doing vanilla's
  Remove+Add, which is the whole cost.
- Verify: n/a (labelling). Effort S.
- Confidence: high that the order differs (the comment says so); medium that it is observable often.

## C2-7 HeldPawnsCache misses holders that are things with a holder comp (transport pods, shuttles, other CompTransporter / CompThingContainer buildings)
- Severity: bug-low. Class: exact.
- File: Source/WorldPawnTrims.cs lines 360-361.
  `public static void Item_Prefix(Thing item) { if (item is Pawn || item is IThingHolder) Changed(); }`
  `public static void Holder_Prefix(Thing __instance) { if (__instance is IThingHolder) Changed(); }`
- Problem: the game's walk (`ThingOwnerUtility.GetAllThingsRecursively` from the map) also goes into comps that are
  IThingHolder (`AppendThingHoldersFromThings` adds holder comps of ThingWithComps; the ThingHolder request group
  includes defs whose comps hold things, check in IL). A transport pod or shuttle building (thingClass Building, holder
  is CompTransporter) that spawns or despawns with pawns already inside raises no version change. Content changes do
  (ThingOwner.NotifyAdded/Removed), so the hole is only "holder enters or leaves the map with pawns already in it".
  Examples: a shuttle placed by a quest, or gravship moves, unless a pawn spawn or despawn bumps the version in the
  same window (it usually does). Effects: a stale answer until the next change, or a self-check trip that turns the
  feature off for the session.
- Fix: test the def instead of the class, e.g.
  `if (__instance.def.ThingHolder /* or ThingRequestGroup.ThingHolder.Includes(__instance.def) */) Changed();`
  (check in IL which flag the lister uses), and the same for `item.def` in Item_Prefix. Still cheap: a field read per
  spawn or despawn. Exact.
- Verify: load pawns into a shuttle, have a quest shuttle land / leave, compare against a forced walk (self-checks
  on, Probation = 100). Effort S, risk low.
- Confidence: medium.

## C2-8 SmallFast comfortable-temperature memo: "forget" hooks that can't be found are skipped silently
- Severity: bug-low (robustness). Class: exact.
- File: Source/SmallFast.cs lines 89-100.
  `AccessTools.Method(typeof(Pawn_GeneTracker), "Notify_GenesChanged"), ... AccessTools.Method(typeof(Pawn_AgeTracker), "RecalculateLifeStageIndex"), ... if (m != null) h.Patch(m, prefix: forget);`
- Problem: if any of the eight invalidation methods is missing or renamed (two are private names), the memo keeps
  running without that invalidation and nothing is logged. It is a within-tick memo, so the error window is the rest
  of the tick, but the "exact" claim rests on these hooks. HeldPawnsCache (WorldPawnTrims.cs 327) and PawnListReuse
  (PawnListReuse.cs 57-58) stand aside when a hook is missing; this doesn't.
- Fix: collect the missing names; if any, `ComfyAside = true` with the names in the status / log. Exact.
- Effort S, risk none. Confidence: high.

## C2-9 SmallFast deep-drill and repair replacements: the self-checks compare only part of what the prefix replaces
- Severity: bug-low (safety). Class: exact.
- File: Source/SmallFast.cs, CanDrill_Prefix 169-189 (check at 179-183), Repair_Prefix 218-233 (check at 228).
- Problem: CanDrill_Prefix rebuilds the whole `CompDeepDrill.CanDrillNow` body (power check, base resource, valuables)
  and returns false. The Guard only compares `GetBaseResource != null` with the memo. If the 1.7 body has any other
  condition (check in IL), the Guard never sees it. Rewrites/LateChecks catch other mods' patches, not a game change.
  Similarly Repair_Prefix skips the whole `UpdateBuilding` for undamaged, unlisted buildings; the check only confirms
  "not in list". Also `HasBaseResource` uses `BaseTerrainAt` (line 155): if vanilla GetBaseResource reads `TerrainAt`
  (floor on top) there is an edge difference that the partial check would catch, but only by turning off.
- Fix: in the Due() branch, set an `inCheck` flag, call `__instance.CanDrillNow()` (re-enters, sees inCheck, runs
  vanilla) and compare the whole bool. Same for repair: run vanilla and compare list and set before and after.
  Exact.
- Effort S. Confidence: medium (the prefix probably matches 1.7 today; the gap is in what the check covers).

## C2-10 MergeFast: a slot-group change within a tick that leaves the mergeable list unchanged makes the counts stale, so the self-check can trip falsely
- Severity: bug-low. Class: exact.
- File: Source/MergeFast.cs, CountsFor 141-167 (rebuild key: tick, `_version`, list ref at 147), GroupOf 134-138,
  HasCandidate 170-178, Postfix 301-308.
- Problem: counts are keyed by `GroupOf(x)` = `x.GetSlotGroup().StorageGroup ?? slotGroup`. A thing's group can change
  without ListerMergeables mutating: zone grown or merged into another zone, shelves linked into a storage group
  (1.5+), storage group unlinked. `Notify_SlotGroupChanged` calls `Check(t)`, but a thing that stays mergeable is
  already listed, so `_version` doesn't change (check in IL). For the rest of that tick, HasCandidate looks under the
  new group key and finds 0, so the walk is skipped. If that call was a self-check (pendingCheck), Postfix sees the
  game find a target and trips the feature off for the session over a one-tick race. Same tick only, so gameplay
  impact is nil; the false trip is the cost.
- Fix: add a static `groupEpoch` bumped by postfixes on `ListerMergeables.Notify_SlotGroupChanged` and on
  StorageGroup membership changes (check in IL for the 1.7 names: `StorageGroup.InitFrom`, `Building_Storage`
  link/unlink), and include it in the rebuild test at line 147. Or skip the trip when `GroupOf(target) != GroupOf(t)`
  as counted. Exact.
- Effort S. Confidence: medium.

## C2-11 ColonyFast cell tracking runs, and allocates about 25 bytes per cell per map, even with both caches off; every call also pays a ConditionalWeakTable lookup
- Severity: perf-low (memory + per-call). Class: exact.
- File: Source/ColonyFast.cs, Apply 32-45 (patched unconditionally), For 178-185, Bump 187-192, Store_Prefix 299,
  Fresh 202.
- Problems:
  1. GridCell_Postfix runs on every ThingGrid Register/DeregisterInCell (two per pawn step, one per cell of every
     spawn or despawn) and `For(map)` allocates 7 arrays (int x6 + byte: ~25 B/cell, ~25 MB on 1000x1000, per map).
     This happens even when `fastBeauty` and `fastStorageCells` are both off (Vanilla-safe preset).
  2. `For(map)` is a ConditionalWeakTable lookup on every bump and every NoStorageBlockersIn call (thousands per
     hauling search).
  3. `Fresh` reads `Find.TickManager.TicksGame` per cell (about 250 times per beauty call) though `now` is already in
     hand (line 236).
  4. The tick arrays (beautyTick, storeTick: 8 MB per 1M cells) exist only for the age limit.
- Fix:
  1. Early-out in GridCell_Postfix/StackChange/Terrain/Roof/Rooms when `!(S.fastBeauty || S.fastStorageCells)`.
     Better: install those hooks only while either is on (UiHooks-style register/unregister, known #13 pattern).
  2. A one-entry cache `static Map? lastMap; static Cells? lastCells` in For().
  3. Pass `now` into Fresh.
  4. Optional: drop the two tick arrays and enforce the age limit by bumping `global` every 250 ticks (expiry is then
     at most, not exactly, the age; never staler than today).
  All exact (same answers; the cache only gets stricter).
- Verify: allocation profile with both settings off; micro-timing of NoStorageBlockersIn. Effort S, risk low.
- Confidence: high (code); the gain is small but sits on hot paths.
- Note on known #8 (counter overflow): after `counter` wraps, `global` (large positive) is greater than every new
  `at` (negative), so `Fresh` is false for the rest of the session: the caches silently die (perf). Wrong answers
  only appear for entries written just before the wrap, for at most maxAge ticks. Using `long` or resetting the
  arrays on wrap fixes both. At ~180 bumps/tick (900 moving pawns) the wrap comes after ~12M ticks (~200 game days)
  without a reload.

## C2-12 PawnPrewarm `failed` set holds destroyed pawns until the current map changes
- Severity: perf-low (memory). Class: drawing.
- File: Source/PawnPrewarm.cs line 24 (`failed` HashSet<Pawn>), cleared only at line 36 on a map switch; added at
  55 and 59.
- Problem: every pawn whose render tree is still unresolved after `EnsureGraphicsInitialized` (line 55, "nothing to
  build for this kind of pawn") or that threw is kept for good. Wildlife churn on a 1000x1000 map over a long
  single-map session keeps those Pawn graphs reachable after they're destroyed or leave. `lastMap` also keeps a
  removed map alive when no map is current (line 35 returns before updating it).
- Fix: when the cursor wraps (`cursor >= n`), `failed.RemoveWhere(p => p.Destroyed || !p.Spawned || p.Map != __instance)`
  (allocation-free with a cached predicate), or keep `thingIDNumber`s instead of Pawn refs. Effort S, risk none.
- Confidence: medium (depends on how many pawns end unresolved, check in IL what EnsureGraphicsInitialized does for
  animals that are never drawn).

## C2-13 ColonyFast.Mood_Prefix walks the game's list with foreach where vanilla uses an index loop (check in IL)
- Severity: bug-low. Class: exact. (Refines known #5, the missing try/catch and Guard.)
- File: Source/ColonyFast.cs line 364: `foreach (Thought_Situational th in cached) th.RecalculateState();`
- Problem: if any `RecalculateState` → ThoughtWorker.CurrentState path ends in
  `SituationalThoughtHandler.Notify_SituationalThoughtsDirty` (which clears `cachedThoughts`, check in IL) or anything
  else that changes that list, the foreach throws InvalidOperationException. The game's for-loop would just stop.
  Mood_Prefix has no catch, so the exception goes to the game's caller every 100 ticks for that pawn. A mod
  ThoughtWorker that adds a hediff is enough.
- Fix: `for (int i = 0; i < cached.Count; i++) cached[i].RecalculateState();` (matches vanilla). Add try/catch →
  `return true` plus a Guard (known #5). Exact.
- Effort S. Confidence: medium-low that it happens; high that the loop differs from a for-loop.

## C2-14 TurretIdle (trim): "raids raise the danger rating at once" is not quite true; the danger rating is recomputed about every 101 ticks
- Severity: bug-low (labelling of a trim). Class: trim.
- File: Source/TurretIdle.cs line 64 (`map.dangerWatcher.DangerRating == StoryDanger.None`); Mod.cs 752-753 tooltip;
  doc comment 13-16.
- Problem: `DangerWatcher.DangerRating` caches its value and recomputes only when `TicksGame > lastUpdateTick + 101`
  (check in IL). It also counts only targets for which `AffectsStoryDanger` is true. So after hostiles become active,
  an idle player turret can keep skipping for up to ~101 ticks plus the wait setting (up to 250), and a hostile that
  doesn't affect story danger never ends the wait. Also, skipped calls remove vanilla's `Rand.Value < 0.5f` draw at the
  start of `Building_TurretGun.TryFindNewTarget` (check in IL), so the random stream shifts. That is acceptable for a
  trim, but worth one line in the tooltip.
- Fix: tooltip "within about 2 seconds of the danger rating changing" instead of "at once". Optionally also stop
  skipping when `map.attackTargetsCache.TargetsHostileToColony.Count > 0` (cheap, no 101-tick cache).
- Effort S. Confidence: medium.

## C2-15 ColonyFast GenClosest hook: one accessor for every matching closure type
- Severity: cleanup (robustness). Class: exact.
- File: Source/ColonyFast.cs lines 68-80. `gvGet = Expression.Lambda<...>(Expression.Field(Expression.Convert(p, nested), gv), p).Compile();`
  is reassigned for each matching method, and the prefix is applied to all of them.
- Problem: if a game update has two `ClosestThingReachable>g__GlobalValidator` local functions in different
  display-class types (two overloads), gvGet casts to the last type, and the prefix for the other throws
  InvalidCastException on every map-wide search. GlobalValidator_Prefix has no try/catch, so every such search would
  fail. Fine in 1.7 today (exactly one, by the `n < 2` check); this is a trap for the next update.
- Fix: `Dictionary<Type, Func<object, Predicate<Thing>?>>` keyed by `__instance.GetType()`, or throw at Apply if more
  than one GlobalValidator is found. Add try/catch → `return true`. Effort S.
- Confidence: high (code); impact only on a future game change.

## C2-16 ReqApparelFast transpiler assumes local 0 is the closure without checking
- Severity: cleanup (robustness). Class: exact.
- File: Source/ReqApparelFast.cs lines 93-110 (`new CodeInstruction(OpCodes.Ldloc_0)` at 102).
- Problem: the replacement passes `ldloc.0` to `Narrow(object)` and reads `att`/`i` through FieldRefAccess. If a
  compiler or game change moves the display class to another local, Narrow gets a different object. Harmony's
  FieldRefAccess with a base type casts, so this would throw → Guard.Trip("error") rather than corrupt memory: safe,
  but the feature silently dies.
- Fix: in the transpiler, use the `MethodBase original` argument (`original.GetMethodBody().LocalVariables`) or find
  `newobj dc::.ctor; stloc.N` and emit `ldloc N`. If it isn't found, return the code unchanged and set Aside (C2-2).
- Effort S. Confidence: high (code).

## C2-17 Smaller exact speed-ups found in passing
- perf-low, exact. SmallFast.Repair: the damaged branch of vanilla `UpdateBuilding` still does `list.Contains(b)`
  (O(n), check in IL) on every hit-point change of an already damaged building. During raids that is every hit on
  every damaged wall. A prefix arm "damaged and already in set → return false" (or `if (!set.Contains(b)) list.Add(b)`)
  is exact while list and set agree, which the existing Guard already checks. File: SmallFast.cs 225
  (`if (b.HitPoints < b.MaxHitPoints) return true;`).
- perf-low, exact. HeldPawnsCache.Changed (WorldPawnTrims.cs 359) uses `Interlocked.Increment` on every thing
  spawn/despawn and every holder or pawn add/remove. Everything else in the class is main-thread only (Applies), so
  a plain `version++` does the job unless these hooks can run on worker threads (map generation runs async: an
  ordinary increment there races only with itself). Negligible gain; listed so nobody re-checks it.
  (SequenceEqual at 375/390 is known #18.)
- perf-low, speculative. ReqApparelFast cache (lines 125-128) is wiped whenever `allApparelPairs` is a different list
  object. If a race mod swaps that static list per pawn (check Humanoid Alien Races' current patches), every pawn
  rebuilds the narrowed lists and the gain is gone. A small cache keyed by list reference (2-4 entries) would keep
  it. Exact.

---

## Files fully read (line counts at eb97726)
- Source/ColonyFast.cs 449
- Source/MoodTotalFast.cs 148
- Source/MergeFast.cs 309
- Source/ReqApparelFast.cs 156
- Source/ApparelFast.cs 136
- Source/QuestPickFast.cs 129
- Source/WealthPriceMemo.cs 105
- Source/PawnListReuse.cs 122
- Source/PawnPrewarm.cs 66
- Source/SmallFast.cs 277
- Source/TurretIdle.cs 88
- Source/WorldPawnTrims.cs lines 285-401 (HeldPawnsCache, the whole class)
- Supporting, read in full or in the relevant parts: Guard.cs (134, full), GameReset.cs (95, full), Verify.cs 1-150,
  Rewrites.cs 1-140, LateChecks.cs 1-80, Patches.cs 1-240, Mod.cs settings lines 49-118 and tooltips 690-760,
  spec/adr/0001 and 0013, spec/features.md rows for these features, spec/environment.md runtime facts.

## Could not determine (need the 1.7 IL)
- Whether `CellBeauty` reads anything besides cell c's things, terrain and roof (pollution, temporary terrain such as
  ice from `TerrainGrid.SetTempTerrain`/`RemoveTempTerrain`, and whether those call `DoTerrainChangedEffects`). If not
  hooked, the beauty cache lags up to 500 ticks there. That is within the label, but it decides whether C2-3's narrower
  bump is complete.
- Whether vanilla `SituationalThoughtHandler.UpdateAllMoodThoughts` in 1.7 already uses a HashSet (then fastMood buys
  nothing) and its exact loop shape (C2-13).
- WorkGiver_Merge.JobOnThing 1.7: whether the walked group is `StorageGroup ?? slotGroup` (MergeFast keys counts that
  way; if the game walks the raw slot group, lookups for linked shelves miss and the Guard would trip), and whether the
  target forbidden test is `IsForbidden(pawn.Faction)` or `IsForbidden(pawn)` (with the latter, a player pawn that
  doesn't care about forbidden, e.g. drafted or forced, could use a forbidden partial stack that ListerMergeables
  doesn't list).
- Whether `PawnsFinder.Temporary` in 1.7 includes pawns currently in `PawnGenerator` generation (PawnListReuse would
  then miss nested-generation entries; its self-check would catch it). Also, PawnListReuse drops the cache in a
  Pawn.Kill postfix, so getter calls made inside Kill during generation see the old alive/dead order; a prefix on
  `Pawn_HealthTracker.SetDead` would close that.
- Whether the 1.7 `Thing.Position` setter does anything besides what Position_Prefix replays (e.g. a map event or
  notification added in 1.6/1.7). Rewrites only looks for other mods' transpilers, not game changes.
- spec/patchmap.md line 330 lists "ColonyFast (transpiler)" on `StoreUtility.NoStorageBlockersIn`. The code has no
  such transpiler (the only ColonyFast transpiler is on GenClosest's ValidateThing), so gen_patchmap probably
  attributes by surrounding `tryPatch` block. A tooling inaccuracy, not checked further.

## Looked suspicious, concluded fine (so the lead needn't re-check)
- MoodTotalFast exactness: the same membership (memories with MoodOffset != 0 evaluated once, then the active
  situational thoughts), the same distinct-group loop, the same per-group order and float operations
  (`sum/n*tot`, then `total +=`). The runtime is CoreCLR x64 (spec/environment.md), where float32 arithmetic isn't
  widened, so the missing intermediate local doesn't change bits. Nested totals run vanilla via `depth`, so vanilla's
  static temp lists can't be clobbered. NaN as a "not computed" marker can't change the result. Exceptions restore
  `depth` and fall back to vanilla.
- WealthPriceMemo: depth balanced by prefix + finalizer, also when another prefix skips ForceRecount. The self-check
  recomputes with `inCheck` so nested prices are fresh too and not stored. Cleared at the end of every recount. Keyed
  by defs only.
- QuestPickFast: weighted rejection sampling among independent CanRun outcomes gives the same distribution as "pick
  by weight among those that can run". incPop coin flip and fallback order match. Zero or NaN weights are dropped,
  which vanilla can never pick either. A different draw is accepted by ADR-0013.
- ReqApparelFast: the AlternateTagChoices exclusion (the random tag test) is correct. `Where` + `TryRandomElementByWeight`
  over the narrowed list sees the same elements in the same order, so the Rand draws are the same.
- PawnListReuse: returns a private copy (stable if a caller iterates while generation continues). Cache dropped at
  outermost generation end and on world/map pawn add/remove and Kill. Main thread only. Self-check compares by
  reference and order.
- MergeFast proof direction: a target must CanStackWith(t) (same def, and same stuff for Base/Restricts), have
  stackCount < limit, be unforbidden and sit in t's storage, so it must be in ListerMergeables under the same key.
  "Never" classes are correctly excluded as targets (the receiver of CanStackWith is the target). Unknown rules send
  the storage to the game. The filtered PotentialWorkThingsGlobal list keeps order and drops only things whose
  JobOnThing returns null, so ClosestThing_Global_Reachable picks the same thing.
- ColonyFast ValidateThing transpiler: branch rewiring is correct (A's brtrue to C, B's exits to A's new start
  label, labels moved). It refuses any extra branch or exception block, and catches and returns unchanged on failure.
- ColonyFast beauty `countedThings`: only cells with 1x1 non-corpse things are cached, and those things can't be met
  in another cell, so skipping their dedup entry changes nothing. Multi-cell things make every one of their cells
  live, so dedup matches vanilla. The sum order is the same, so the result is bit-identical except for staleness.
- ColonyFast storage memo logic: `BlockedForEverything` is a strict over-approximation of "vanilla false for every
  item" (an "any partial stack" test replaces "a partial stack that stacks with this item"). The postfix runs after a
  prefix skip without corrupting the entry.
- SmallFast fire start: vanilla ChanceToStartFireIn returns 0 as soon as a Fire is found in the cell, so TryStartFireIn
  returns false. Same answer, and no Rand involved. Deep drill memo: vanilla GetBaseResource pushes and pops Rand
  state, so skipping it doesn't shift the random stream.
- TurretIdle `lastEmpty` (int keys, cleared on TickManager change) and SmallFast `comfy` (cleared each tick and on
  every Forget): no object references, bounded. comfy keying by thingIDNumber is known #9.
- GameReset covers every static object reference in these files (ApparelFast.pawn, PawnPrewarm.failed/lastMap,
  MergeFast.pendingCheck, HeldPawnsCache.walked, ReqApparelFast cache/cacheFor, PawnListReuse.cached,
  SmallFast memoWorld/comfyTm/comfy/tileHasRock, TurretIdle.tmSeen, the ColonyFast lists). The gap is during a game,
  not at game exit (C2-1, C2-12).
