> Detail notes for area C1 of the Big Map Pathing v1.0.22 audit (eb97726), written by the area review.
> Main report: ../bmp-full-audit-2026-12-19.md. Items marked [re-checked] there were read again by the lead;
> the rest are as traced here. Game-code claims marked (check in IL) are unverified.

# Group C1 audit: colony work searches (eb97726 / v1.0.22)

Scope: Source/WorkSkip.cs, WorkScanFilter.cs, BillScan.cs, BillPrecheck.cs, BillWake.cs, RefuelWake.cs,
FuelSearchFast.cs, HuntCheckFast.cs, StarvingFoodScan.cs, Tests/starvetest/Test.cs. Every line read. Helpers followed:
Guard.cs, LateChecks.cs, NearestOrder.cs, GameReset.cs, FastListRemove.cs, Patches.cs, Mod.cs settings, spec/findings.md,
spec/overlaps.md, ADR-0010/0013/0027/0051/0058.

Game code was not available. Every claim about RimWorld's own code is marked **(check in IL)**.

---

## C1-1 Clears and wakes fire on every `SetForbidden` call, including calls that change nothing. The work memory is wiped all the time
- Severity: **perf-med** (the trim mostly does nothing). Class: trim.
- WorkSkip.cs, `Apply` line 49: `h.Patch(AccessTools.Method(typeof(ForbidUtility), nameof(ForbidUtility.SetForbidden), ...), postfix: clear);`
  Line 147: `public static void Clear_Postfix() { keyed.Clear(); if (until.Count > 0) { until.Clear(); Clears++; } }`
- RefuelWake.cs line 54 (same hook), lines 159-163:
  `public static void Forbid_Postfix(Thing __0, bool __1) { if (__1 || sleeping.Count == 0) return; ... Seen(__0); }`
- What is wrong:
  - `ForbidUtility.SetForbidden(t, value)` only sets `CompForbiddable.Forbidden`. That setter returns early when the
    value doesn't change **(check in IL)**.
  - The game calls `SetForbidden` far more often than for real forbid/unforbid changes. Two examples:
    - `CompForbiddable.PostSplitOff(piece)` calls `piece.SetForbidden(forbiddenInt)` every time a stack is split
      **(check in IL)**. That happens on every partial-stack haul, every ingredient pickup and every partial meal.
    - Raid gear and the gear of dead non-colonists is forbidden with `SetForbidden(true)`.
  - Every such call wipes **all** WorkSkip memory, for every pawn: both `until` and `keyed`.
  - `SetForbidden(..., true)` can only remove work, yet it also clears the memory.
  - In an active colony this probably wipes the memory several times a second, so `workSkipTicks` (Balanced preset)
    rarely gets to skip anything.
  - RefuelWake: every split of a wood or chemfuel stack being carried (unspawned, `MapHeld` = the carrier's map) wakes
    every sleeping building on that map that takes it. Each one then repeats its fuel search on the next work search.
    That partly brings back the 2026-12-08 storm the trim was built against (ADR-0027).
- Fix (keeps both trims' intent):
  - Prefix on `ForbidUtility.SetForbidden` with a `__state` that records whether the thing was spawned and forbidden
    before the call, for example `t is ThingWithComps twc && twc.GetComp<CompForbiddable>() is {} c && c.Forbidden`.
  - In the postfix, act only if it was forbidden before and the new `value` is false, and the thing is
    `Spawned || ParentHolder is Map`.
  - Alternatively, patch `CompForbiddable.set_Forbidden` and compare `value` with the private `forbiddenInt` field in
    the prefix.
- Verify: the Tools tab already shows `WorkSkip.Clears` next to `Skipped`. Run 10 minutes on a working base and compare
  the clear rate before and after the change. Add a counter for RefuelWake wakes caused by forbid changes.
- Effort S. Risk low: only clears and wakes less often, and the trims' own wait limits still cap any delay.
- Confidence: medium. The hook and its effect are traced. The two game call sites, `PostSplitOff` and the no-op setter,
  need an IL check.

## C1-2 The bill fail-fast count drops float rounding errors that the game's chooser tolerates. Bills wrongly fail when the supply exactly meets the need
- Severity: **bug-low**. Class: exact (the fail-fast is "exact" and on by default).
- BillScan.cs, `Exists`, local function `Count`, lines 361-366:
  `float need = ing.GetBaseCount(); if (have[ing] >= need || ...) continue; ... float v = have[ing] + t.stackCount * getter.ValuePerUnitOf(t.def); have[ing] = v; if (v >= need) satisfied++;`
  The same pattern is in `ListSearch`'s local function `Add`, lines 480-484.
- What is wrong:
  - The count adds `stackCount * valuePerUnit` in single-precision floats, stack by stack, and requires `v >= need`
    exactly.
  - The game's chooser works in whole units:
    - `CountRequiredOfFor = CeilToInt(base / vpu)`
    - it subtracts per stack with a tolerance: `num <= 0.0001f` in AllowMix, `num < 0.001f` in NoMix **(check in IL)**.
  - With nutrition (vpu 0.05f) and a supply that exactly covers the recipe, split over several stacks, the float sum
    lands just below `need`. The game accepts that supply.
  - Simulated in float32 for a bulk meal (2.0 nutrition, exactly 40 raw food units, random stacks of 1-8):
    `Exists` says "not enough" in **5,713 of 20,000** splits where the modelled vanilla AllowMix accepts.
  - For 1.0 nutrition with 20 units: 303 of 20,000. Example split (2,3,2,3,3,3,4) gives `h=0.99999994 < 1.0`.
  - Result: `Fail(... nothingThere: true)`, so vanilla sets `nextTickToSearchForIngredients` (500-600 ticks) and, with
    `billWake` on, the bill sleeps 2,500 ticks.
  - Only the 1-in-50 self-check (line 116) would notice. When it does, it switches fail-fast off for the whole
    session, which is correct but costly.
  - In `ListSearch` the same shortfall means `satisfied` never reaches `ings.Count`, `inSet` is never asked, the search
    returns `None`, and `NoneIsFinal` accepts that 49 times out of 50. This is a trim path (billListSearch off by
    default), but it breaks the "None is final" claim.
- Fix:
  - Compare with a tolerance: `if (v >= need - 0.001f) satisfied++;`, and use the same in `have[ing] >= need - 0.001f`.
  - Alternatively, accumulate in `double`, or count in whole units with `CeilToInt(need / vpu)` per def.
  - This only makes the check say "maybe" more often, so it stays exact.
- Verify: offline test with the snippet above (numpy float32), plus an in-game bill with exactly 40 raw food in 7
  stacks.
- Effort S. Risk none.
- Confidence: high for the arithmetic. Medium for the vanilla tolerances (check in IL).

## C1-3 The fail-fast and list search never see minified ingredients
- Severity: **bug-low** (exact). Mostly affects mod recipes that take furniture or minifiable buildings.
- BillScan.cs, `Exists` lines 383-390 and `ListSearch` lines 442-448:
  `foreach (ThingDef d in ings[i].filter.AllowedThingDefs) { ... var list = m.listerThings.ThingsOfDef(d); ...`
  Line 333: `private static bool Kind(Thing t) => allowedKinds.Contains(t.GetInnerIfMinified().def);`
- What is wrong:
  - `ThingFilter.Allows(Thing)` judges a MinifiedThing by its inner def (findings.md, 1.7 IL). The game's region
    search finds minified items because the region lister's `HaulableEver` group includes them **(check in IL)**.
  - The lister files a minified item under `ThingDefOf.MinifiedThing`, never under the inner def. So the whole-map pass
    in `Exists` never visits it.
  - The storage pass (`HeldThings` + `Kind`), haul sources and building holders do use `Kind`, but the fail-fast
    (`storageOnly: false`) doesn't run the storage pass. A minified ingredient lying in a stockpile or on the ground is
    invisible to it.
  - Every such bill fails without the search until the 50th fail, which is the self-check. In
    `ListSearch`/`NoneIsFinal` the same gap gives a wrong "nothing usable".
- Fix: when any def in `allowedKinds` is `Minifiable`, also loop over `m.listerThings.ThingsOfDef(ThingDefOf.MinifiedThing)`
  through `Kind(t)` and `seen.Add`, in both `Exists` (non-storage pass) and `ListSearch`. Exact: it only widens the count.
- Effort S. Risk none.
- Confidence: medium. The lister indexing is standard. Whether any loaded mod has such a recipe is unknown.

## C1-4 The list search's "nothing usable" puts bills to sleep for reasons BillWake promises to leave to vanilla
- Severity: **bug-low**. Class: trim + trim (billListSearch and billWake, both off by default).
- BillScan.cs line 153: `return Fail(bill, chosen, ref __result, nothingThere: lastNoCandidates);`
  Line 462: `if (cands.Count == 0 && extra.Count == 0) { cands.Clear(); lastNoCandidates = true; return None; }`
- What is wrong:
  - `cands` only keeps things that pass `Valid` (lines 439-440): not forbidden for **this pawn** (which includes the
    pawn's allowed area), reservable, and in radius.
  - So "no candidates" also means "all ingredients forbidden, reserved, or outside this pawn's area".
  - `Fail(nothingThere: true)` calls `BillWake.NoteNothingThere`, and the bill sleeps 2,500 ticks, for every pawn.
  - BillWake.cs lines 13-15 say: "Bills that failed for other reasons (ingredients forbidden, reserved, unreachable) keep
    vanilla's retry."
  - Unforbidding an ingredient or a reservation ending does not wake the bill (BillWake hooks only `ListerThings.Add`,
    `TryAbsorbStack` and the dialog).
- Fix: set `lastNoCandidates` only when no thing of an allowed kind exists at all, ignoring forbidden, reservation and
  area. Simplest: count the kind and radius hits separately and use `kindHits == 0`, or call `Exists(..., storageOnly: false)`.
- Effort S. Risk none.
- Confidence: high.

## C1-5 The workbench pre-check's self-check can trip on a right-click menu in the same (paused) tick
- Severity: **bug-low** (an exact speed-up turns itself off for the session for no reason). Class: safety.
- BillPrecheck.cs lines 154-158: `if (G.Due()) { checkPawn = pawn; checkGiver = __instance; checkTick = Find.TickManager.TicksGame; return; }`
  Lines 164-169:
  `public static void JobOnThing_Postfix(WorkGiver_DoBill __instance, Pawn pawn, Job __result) { if (__result == null || checkPawn == null || pawn != checkPawn || __instance != checkGiver) return; if (Find.TickManager.TicksGame != checkTick) {...} G.Trip(...)`
- What is wrong:
  - `checkPawn` stays set until a later tick, and `TicksGame` doesn't advance while paused.
  - The float menu (right-click on a bench with that pawn selected) calls `JobOnThing(pawn, bench, forced: true)`.
    Vanilla's bill loop ignores `nextTickToSearchForIngredients` when `FloatMenuMakerMap.makingFor == pawn`
    **(check in IL)**.
  - That cooldown is exactly the most common reason the pre-check said "no bill for this pawn" (line 207).
  - The menu gets a job, and the postfix calls `G.Trip("… although no bench had a bill for them")`.
  - The postfix checks neither `forced` nor `makingFor`. Same risk for any forced `JobOnThing` call later in that tick.
- Fix:
  - In `JobOnThing_Postfix`, add a `bool forced` parameter and return when `forced || FloatMenuMakerMap.makingFor != null`.
  - Better: clear `checkPawn` when the work search that set it ends. A `JobGiver_Work.TryIssueJobPackage` postfix or
    finalizer already exists in WorkSkip/WorkScanFilter, or clear it at the next `ShouldSkip_Postfix` entry.
- Effort S. Risk none.
- Confidence: medium. The mechanism is traced. The float menu ignoring the cooldown needs an IL check.

## C1-6 (refines known #1) WorkSkip "the producer is the last evaluated giver"
- Severity: **bug-low**. Class: trim.
- WorkSkip.cs line 85: `int n = __result.Job != null ? ev.Count - 1 : ev.Count;`
- The project's own 1.7 IL note (findings.md, 2026-12-10 full review) says the job is made right after that giver's scan,
  **inside the loop**. So in vanilla the producer *is* the last evaluated giver, even when several givers share
  `priorityInType`. Known #1 as worded ("wrong when several givers share priorityInType") is not supported.
- The only vanilla exception is the logged error path:
  - giver A provides a target but `JobOnThing` returns null;
  - the loop goes on to giver B with the same `priorityInType`;
  - `bestTargetOfLastPriority` still holds A's target, so the job can come from A while B is last **(check in IL)**.
  - Mods that rewrite `TryIssueJobPackage` could break the assumption too.
- "No finalizer clears searchingPawn": low impact. `PawnCanUseWorkGiver` is private and only called from inside
  `TryIssueJobPackage` and `GiverTryGiveJobPrioritized` **(check in IL)**, and the next `Issue_Prefix` resets both
  `searchingPawn` and `evaluated`. A nested `TryIssueJobPackage` (another pawn's, from a mod) only loses the outer
  search's memory, which is harmless.
- Fix (robust and cheap): in the postfix, skip remembering any `g` with `g.def == __result.Job?.workGiverDef`, in
  addition to the last one. Vanilla sets `job3.workGiverDef = scannerWhoProvidedTarget.def` for scanner jobs
  **(check in IL)**. Add a finalizer that sets `searchingPawn = null`.
- Effort S. Confidence: medium.

## C1-7 Static memory keeps old games and removed maps alive
- Severity: **bug-low** (memory). Class: safety.
- WorkSkip.cs line 29: `private static readonly Dictionary<long, Keyed> keyed` holds `List<Thing>` references to the
  map's lister lists (line 96, `list = l`).
  - Not in `GameReset.Fields`: GameReset.cs lines 35/37 list only `searchingPawn` and `lastGame`.
  - It is cleared only by the next game's first work search (line 73).
  - So the old 1000x1000 map's lister lists, and through them every Thing, stay alive while the next save loads. That is
    the case the 2026-12-11 review fixed elsewhere.
- RefuelWake.cs lines 31-32, 92: `sleeping[t] = new Sleep { map = t.Map, ... }`.
  - Entries are only removed by `Wake` or `WakeAll`.
  - Nothing prunes destroyed, despawned or minified buildings, or buildings on removed maps. `RebuildDefs`
    (lines 115-121) rebuilds the def set but never prunes.
  - A caravan camp map with tents (the exact Camping Tent case) is kept alive through `Sleep.map` until some zone or
    area change calls `WakeAll`.
  - `SleepingNow` overcounts, and the dead sleepers' fuel defs stay in `wakeDefs`.
- BillWake.cs line 21: `Dictionary<Bill, Map> sleeping` is pruned only in `RebuildDefs`, which runs only on a `Seen`
  call after something set `defsDirty`. Smaller, because bills time out at 2,500 ticks.
- BillScan.cs line 35: `Dictionary<Bill, int> lastOutside` (storage-first trim) grows with every bill ever searched,
  deleted ones included, and keeps `Bill → billStack → giver → map` until a game change (line 108).
- Fixes:
  - Add `(typeof(WorkSkip), "keyed")` and `(typeof(WorkSkip), "until")` to GameReset.
  - In `RefuelWake.RebuildDefs`, drop entries with `t.Destroyed || !t.Spawned || t.Map != sl.map || !Asleep(sl)`, and
    set `defsDirty = true` on map removal, or just check `sl.map.Index < 0`.
  - In BillScan, prune `lastOutside` of `b.deleted || b.Map == null` when `Count > 256`.
- Effort S. Risk none. Confidence: high.

## C1-8 The workbench pre-check scans the whole PotentialBillGiver group per DoBill giver per work search
- Severity: **perf-low/med**. Class: exact.
- BillPrecheck.cs lines 191-199:
  `var givers = pawn.Map.listerThings.ThingsInGroup(ThingRequestGroup.PotentialBillGiver); for (...) { if (!(t is IBillGiver bg) || !usable!(wg, t)) continue; ...`
- What is wrong:
  - `PotentialBillGiver` is every def with recipes. That includes every humanlike and, as far as I know, every animal
    (surgery recipes) **(check in IL / defs)**, so on a 1000x1000 map it is ~900 pawns plus the benches.
  - The postfix runs only when vanilla's `ShouldSkip` already said "some bench has a bill". It then walks the whole
    group again, and in the common "nothing for this pawn" case it walks all of it, calling the `ThingIsUsableBillGiver`
    delegate (a `List.Contains` on `fixedBillGiverDefs` plus pawn tests) for each.
  - This happens for each of ~15-25 DoBill givers per work search.
- Fix (exact, the same existence check):
  - If `wg.def` has no `billGiversAll*` flags and `fixedBillGiverDefs != null`, loop over
    `ThingsOfDef(d)` for each distinct `d in fixedBillGiverDefs`. Only those things can pass `ThingIsUsableBillGiver`
    **(check in IL)**. Fall back to the group loop otherwise.
  - Inside the bill loop, check `PawnAllowedToStartAnew` and `FirstSkillRequirementPawnDoesntSatisfy` before
    `bill.ShouldDoNow()`. `ShouldDoNow` on a "do until X" bill runs `RecipeWorkerCounter.CountProducts`, which can walk
    the product's things and the colonists' gear **(check in IL)**.
  - The job decision is the same, because both calls are pure for the decision. The only side effect is
    `Bill_Production.paused`, which every later `ShouldDoNow` recomputes.
- Verify: WorkGiverProfiler per-scan ms for DoBills* before and after on the test base. findings.md: DoBillsCook
  0.058 ms/scan with no raw food.
- Effort S. Risk low. Confidence: medium (group membership of animals: check in defs).

## C1-9 FuelSearchFast resolves `Delegate.Method` on every `ClosestThingReachable` call in the game
- Severity: **perf-low**. Class: exact.
- FuelSearchFast.cs line 98:
  `if (!S.fastFuelSearch || Aside || !Guard.Active || validator == null || validator.Method != fuelCheck || !UnityData.IsInMainThread) return;`
- What is wrong:
  - `ClosestThingReachable` is called by every scanner's scan, food searches, hauling and more.
  - Each call passes a freshly made closure, so `Delegate.Method` has nothing cached. On Mono it does a reflection
    handle-to-MethodInfo lookup (a runtime hash lookup, roughly 0.1-0.3 µs) each time.
  - The patch also adds a finalizer (exception frame) and a 3-field `__state` struct to this hot method.
- Fix:
  - Store the display class type found in `Apply` (`holder`) and test
    `validator.Target?.GetType() == holder && validator.Method == fuelCheck`. The type test is about 1 ns and almost
    always false.
  - Optionally drop the finalizer and restore in a postfix plus a `try/finally` inside the wrapped validator. The
    finalizer only matters when the search throws.
- Effort S. Risk none. Confidence: high (cost size is an estimate).

## C1-10 WorkSkip.Protected uses a culture-sensitive `StartsWith` per giver per search
- Severity: **perf-low**. Class: trim.
- WorkSkip.cs line 68: `return wt == WorkTypeDefOf.Firefighter || wt == WorkTypeDefOf.Doctor || (wt != null && wt.defName.StartsWith("Patient"));`
- What is wrong:
  - It is called in `CanUse_Prefix` (line 104, for every giver while the trim is on) and in `Issue_Postfix` (line 91,
    for every evaluated giver): about 100 calls per work search.
  - `string.StartsWith(string)` without a `StringComparison` uses the current culture. On Mono/ICU that is far slower
    than an ordinal compare.
- Fix: cache `bool[] protectedByIndex` per `WorkGiverDef.index`, built once (defs don't change), or at least use
  `StringComparison.Ordinal`. Exact.
- Effort S. Confidence: high.

## C1-11 (refines known #13) What WorkSkip costs every work search while it is off
- Severity: **perf-low**. Class: trim.
- WorkSkip.cs lines 22-23: `[ThreadStatic] evaluated`, `[ThreadStatic] searchingPawn`. Lines 101-104 and 142-145.
  `Apply` (Patches.cs line 208) always installs the following, whatever `workSkipTicks` is:
  - prefix and postfix on `TryIssueJobPackage`;
  - prefix and postfix on `PawnCanUseWorkGiver`, which runs for **every giver** (~50 per search);
  - postfixes on `SetForbidden`, `Zone.AddCell/RemoveCell`, `Area.set_Item`, `AddDesignation`,
    `Blueprint.SpawnSetup` and `AddBill`.
- When off, each giver still costs two extra calls and 2-3 `[ThreadStatic]` reads (a TLS lookup on Mono). Each
  forbid, zone cell or area cell still costs a `keyed.Clear()` call.
- Fix:
  - Install the `PawnCanUseWorkGiver` and clear hooks only when `workSkipTicks > 0`, and install them when the slider
    is turned on.
  - Or make `searchingPawn` a plain static: JobGiver_Work runs on the main thread. The ThreadStatic buys nothing,
    because `until`/`keyed` aren't thread-safe anyway.
- Effort S-M. Confidence: high.

## C1-12 BillScan hooks on the game's innermost bill loop
- Severity: **perf-low**. Class: exact.
- BillScan.cs line 56: `h.Patch(AccessTools.Method(t, "IsUsableIngredient"), postfix: ... Usable_Postfix)`. Lines 70-75.
- `IsUsableIngredient` runs once per haulable thing the game's region search visits. findings.md cites ~36,000 per
  search on 1000x1000.
- The postfix is needed only while `restrict` (storage-first trim, off by default) or `slowWatch` (profiler) is set.
  Its overhead is an extra call per item, about 0.1-0.2 ms per full search: around 1 % of a 17 ms search, which is
  small but permanent.
- Line 176: `GamePaths[path] = GamePaths.TryGetValue(path, ...)` hashes a ~40-character string twice on every bill search
  that goes to the game. Use an enum index into a `long[]`.
- Fix: install `Usable_Postfix` only when `billStorageFirst` or `profileWorkGivers` is on, patching when the setting
  changes. Index `GamePaths` by enum.
- Effort S. Confidence: high (the cost per call is an estimate).

## C1-13 Gaps in WorkSkip's "nothing changed" memory and its clears
- Severity: **bug-low**. Class: trim (within the trim's stated tolerance, but worth documenting or fixing).
- WorkSkip.cs lines 124-138 (`SourceList`), 112-119, 41-52.
- Gaps:
  - The keyed memory (Maximum preset, 1500 ticks) applies to any scanner that has no `PotentialWorkThingsGlobal`
    override and doesn't scan cells. Examples **(check in IL)**:
    - `WorkGiver_Refuel`: fuel levels drop, but the list doesn't change.
    - `WorkGiver_DoBill` (PotentialBillGiver): ingredients appear, but the list of bill givers doesn't change.
    - Repair, depending on the version.
  - The memory survives until the list itself changes. The settings text (Mod.cs line 773) mentions only "changes to
    things already on the list". Ingredients or fuel appearing *elsewhere* is not mentioned.
  - Missing clears, which leave a delay of up to 600 + 1500 ticks:
    - an allowed-area change for a pawn (`Pawn_PlayerSettings.AreaRestrictionInPawnCurrentMap` setter; RefuelWake
      already hooks it);
    - edits to existing bills: unsuspend, unpause, repeat count, ingredient filter, pawn restriction, skill range;
    - a pawn changing map: `until` keys have no map, as open.md line 132 already notes.
- Fix:
  - Add the area-restriction setter postfix and a `Dialog_BillConfig` / `Bill` change hook (BillWake already patches
    `Dialog_BillConfig.DoWindowContents`) to `Clear_Postfix`.
  - Exclude `WorkGiver_DoBill` and `WorkGiver_Refuel` from `listFed`, or document them in the setting text.
- Effort S. Confidence: medium.

## C1-14 Hunting check: the `stop` flag is not reset at the start of each position search
- Severity: **cleanup/robustness**. Class: exact.
- HuntCheckFast.cs lines 108-113 (set once per `CanFindHuntingPosition`) and lines 147-150:
  `if (existenceOnly && !stop && !fullRun && bestSpot!().IsValid) stop = true;`
- Exactness relies on `CanFindHuntingPosition` making exactly one `TryFindCastPosition` call **(check in IL)**.
- If it makes two (for example a fallback with another verb or range, in this or a future version), `stop` is still
  true from the first call. Every `EvaluateCell` of the second call is then skipped, it returns false, and the combined
  answer could change.
- The self-check would trip and turn the speed-up off, so the result is safe but the speed-up is lost.
- Fix: add a prefix on `CastPositionFinder.TryFindCastPosition` that sets `stop = false` while `existenceOnly` (the
  method is already watched).
- Effort S. Confidence: medium.

## C1-15 Area hooks may be bypassed by inlining
- Severity: **bug-low**. Class: trim. **Low confidence.**
- WorkSkip.cs line 52 and RefuelWake.cs line 58 patch `Area.set_Item(IntVec3, bool)`. That setter is a few IL bytes
  (`set => Set(c, value)`) **(check in IL)**, a typical candidate for JIT inlining into the designator's
  `DesignateSingleCell`.
- Harmony's detour doesn't reach inlined call sites. If that happens, `ClearKeyed_Postfix` and `AreaSet_Postfix`
  never fire, and only the trims' wait limits remain.
- Fix: verify with a counter (cheap). If the counter stays at zero, hook the private `Area.Set` or
  `Designator_AreaAllowed*.DesignateSingleCell` instead.
- Effort S. Confidence: low.

## C1-16 The pre-check's "safe" decision is made once per session
- Severity: **bug-low** (a setting that needs a restart). Class: safety.
- BillPrecheck.cs line 61: `if (safe >= 0) return safe == 1;`, lines 83-84.
- If `watchUnknownHooks` or `selfChecks` is off at the first call while another mod hooks `JobOnThing` or
  `StartOrResumeBillJob`, `safe` stays 0 for the session. Turning watching on later has no effect, and the status text
  reads "off: another mod…" without saying a restart is needed.
- Fix: store the "risky owners" list once and evaluate the watch condition on each call (line 151 already does this for
  the `watched` case). Or say "restart to apply" in the status text.
- Effort S. Confidence: high.

## C1-17 Work search pawn filter: small cost items (exact)
- Severity: **perf-low**.
- WorkScanFilter.cs:
  - Lines 168-174: Breastfeed and bottle feeding each rebuild the same Suckle-filtered list from all ~900 pawns in the
    same work search. The list depends only on the candidates, not on the worker or the def, for `Kind.Suckle`.
    A per-(map, tick, Kind) cache of the filtered list, shared by both types, halves that work. Keep the per-type
    `ListFor` copy if the identity of the returned list matters.
  - Line 195: `foreach (var t in __result)` boxes the `List<Pawn>` enumerator through `IEnumerable<Thing>`. That is
    one allocation per Tend search, and the same in `Check`.
- Small: after the C1-1..C1-8 items. Effort S. Confidence: high.

## C1-18 starvetest proves nothing about the real code
- Severity: **cleanup**. Class: tooling.
- Tests/starvetest/Test.cs lines 8-13 model the food check as a lambda where "rejects ⇒ fails the food check" holds by
  construction, so `mism` is 0 by definition.
- It doesn't compile `StarvingFoodScan.Rejects` or test the order of the real game's checks.
- `saved`/`total` (lines 4, 14) are computed and never printed.
- Fix: either drop it or turn it into a test of the actual `NearestOrder.First` against a brute-force
  `ClosestThing_Global` model with float distances and ties (Tests/neartest may already do this). Print `saved`.
- Effort S. Confidence: high.

## C1-19 The fail-fast ignores `ignoreIngredientCountTakeEntireStacks`
- Severity: **bug-low**. Class: exact. **Low confidence.**
- BillScan.cs `Exists` lines 358-367 require the summed value to reach `GetBaseCount()`.
- Vanilla NoMix accepts any available stack when `bill.recipe.ignoreIngredientCountTakeEntireStacks` is set
  (`ignoreIngredientCountTakeEntireStacks || num <= count`) **(check in IL)**.
- For such recipes with a base count above 1 (mods), a partial supply that vanilla accepts is failed fast.
- Fix: `if (bill.recipe.ignoreIngredientCountTakeEntireStacks) treat any allowed thing as satisfying`, or skip the
  fail-fast for those recipes.
- Effort S.

---

## Answers to the focus questions

**Same job/target as vanilla?**
- WorkScanFilter, FuelSearchFast, HuntCheckFast, StarvingFoodScan (edible-now / diet / nearest-first) and BillPrecheck:
  I found no divergence in the logic, given the stated game behaviour.
  - Ordering, ties (strict `<`, earliest in list; `NearestOrder` sorts by (d², index)), forced work and right-click
    menus are respected: forced → bail; `makingFor` → bail; the filter runs only inside JobGiver_Work.
  - Mechanoids, slaves and other factions go through the same game methods, so they get the same answers.
  - Prioritized work runs through the emergency JobGiver_Work. WorkSkip excludes emergency. The pre-check's non-forced
    logic matches vanilla's own non-forced prioritized path **(check in IL)**.
- The exact exceptions are the BillScan fail-fast items C1-2, C1-3 and C1-19, and the self-check false trip C1-5.

**Memo keys that collide or go stale:**
- Keys don't collide: WorkSkip `id<<20 | def.index` with `def.index` < 2^20; the others are keyed by object or id.
- They go stale in C1-1 (cleared far too often, the opposite problem), C1-4, C1-7 and C1-13.
- StarvingFoodScan's diet cache key includes pawn, tick and preference range: fine.

**Wake throttles that can delay work forever:**
- None can.
  - BillWake writes the game's own `nextTickToSearchForIngredients` (≤ now+2500).
  - RefuelWake checks `Asleep` with a hard `until`, and forced orders and selection wake.
  - BillScan storage-first waits ≤ 2000 ticks, with the same-tick double ask fixed (`now > last`).
  - WorkSkip is capped by `workSkipTicks` and `workSkipKeyedTicks`, and the `t - now <= workSkipTicks` guard handles a
    lowered setting.
- Longest compound trim delay: WorkSkip 600 + 1500 ticks.

**Overhead per work scan:** C1-8, C1-9, C1-10, C1-11, C1-12. Others are negligible:
- WorkScanFilter's counter prefix and finalizer;
- HuntCheckFast's prefix and postfix on `EvaluateCell`: 2 static reads per cell;
- StarvingFoodScan's prefix and finalizer on `BestFoodSourceOnMap` and `ClosestThing_Global`: an early-out on
  `ctx == null` / `!forceScanWholeMap`;
- RefuelWake's `CanRefuel` prefix and finalizer.

---

## Looked suspicious, concluded fine (so the lead needn't re-check)
- **Shared lists:** WorkScanFilter returns a static per-type `List<Thing>` as `PotentialWorkThingsGlobal`. Vanilla
  `MapPawns.SpawnedHungryPawns` / `SpawnedPawnsWithAnyHediff` also return shared, reused result lists
  **(check in IL)**, so the risk of a call re-entering itself is the same. The order and identity checks in `Check()`
  are correct.
- **Order of tests:** `MayHaveJob(...) && IsHungry(p)` is swapped relative to vanilla's `IsHungry` first. Both are pure,
  so the list is equal. The region phase of `ClosestThingReachable` doesn't use the custom list at all, so a filtered
  list can't change it.
- **Counter balance:** WorkScanFilter's `inWorkSearch` stays balanced even when a later prefix skips the original,
  because Harmony finalizers always run.
- **Skipped original:** WorkSkip's `CanUse_Postfix` still runs after `CanUse_Prefix` skips the original, with
  `__result == false`, so the giver is not added to `evaluated`. Correct.
- **Version counter:** WorkSkip's `listVersion` still changes under FastListRemove (`list[i] = …; RemoveAt(last)` both
  bump `_version`). `EmptyList` sharing is harmless: the first thing of a def creates a new list reference.
- **Scribe default:** `workSkipTicks` is 0 in the initializer but 600 in Scribe (Mod.cs lines 129/304). This is
  intentional under ADR-0010 (only missing keys read 600).
- **Fuel filter early test:** FuelSearchFast's `Global_Prefix` acts only on the exact list reference of the current
  fuel search, and clears `cur` after one use. StarvingFoodScan's prefix on the same method acts only while `ctx` is
  set. The two contexts never overlap. The kind test is a strict subset of `ThingFilter.Allows(Thing)` (findings.md
  1.7 IL), so the results are identical.
- **Hunting check answer:** HuntCheckFast's early stop gives the same yes/no. `bestSpot` is reset by the game at the
  start of each search, and `Rand` is pushed and popped around the self-check.
- **Starving search shortcuts:** the quick plant tests mirror `Plant.IngestibleNow` (findings.md 1.7 IL). Corpses,
  dispensers and types that override `IngestibleNow` are left to the game. `NearestFirst` uses the same
  Spawned / haulable-inventory / distance tests. float→int d² is exact up to 2^24, and identical rounding keeps ties
  equal beyond that.
- **Rand:** BillPrecheck's skipped searches would have drawn no `Rand`. `ReCheckFailedBillTicksRange.RandomInRange` is
  reached only past the pre-check's own tests **(check in IL)**. FuelSearchFast and WorkScanFilter add or remove no
  `Rand` calls.
- **Parameter names:** RefuelWake's positional names (`__1`/`__2`) match `CanRefuel(Pawn, Thing, bool)`,
  `FindBestFuel(Pawn, Thing)`, `SetForbidden(Thing, bool, bool)` and `Selector.Select(object, ...)`.
- **Overflow:** none in the tick arithmetic. Every comparison handles a negative age, using a `uint` cast or an
  explicit check.

## Could not determine (game code not available)
- Whether `CompForbiddable.PostSplitOff` calls `SetForbidden`, and whether the `Forbidden` setter returns early on no
  change. This decides how strong C1-1 is.
- The exact NoMix/AllowMix tolerance constants (C1-2), and whether `ignoreIngredientCountTakeEntireStacks` recipes exist
  in the player's mod list (C1-19).
- The 1.7 `StartOrResumeBillJob` check order, especially `Bill_Autonomous` / mech gestators relative to the
  `nextTickToSearchForIngredients` test, which BillPrecheck mirrors. Its self-check covers this.
- `WorkGiver_FeedPatient.HasJobOnThing` in 1.7: `IsAnimal` versus `RaceProps.Animal` / `IsNonMutantAnimal` for
  `feedAnimalsOnly`. If vanilla accepts mutant animals and `Pawn.IsAnimal` excludes them, the filter would leave one out.
  The self-check would trip.
- Whether animals are in `ThingRequestGroup.PotentialBillGiver` (that is, whether they have surgery recipes), which sets
  the size of C1-8.
- Whether the JIT inlines `Area.set_Item` (C1-15).

## Files fully read (line counts)
| File | Lines |
|---|---|
| Source/WorkSkip.cs | 149 |
| Source/WorkScanFilter.cs | 236 |
| Source/BillScan.cs | 538 |
| Source/BillPrecheck.cs | 215 |
| Source/BillWake.cs | 140 |
| Source/RefuelWake.cs | 172 |
| Source/FuelSearchFast.cs | 152 |
| Source/HuntCheckFast.cs | 151 |
| Source/StarvingFoodScan.cs | 451 |
| Tests/starvetest/Test.cs | 17 |

Helpers read in part: Guard.cs, LateChecks.cs, NearestOrder.cs (full), GameReset.cs (field list), FastListRemove.cs
(removal), Patches.cs (Apply order), Mod.cs (settings and Scribe lines).
