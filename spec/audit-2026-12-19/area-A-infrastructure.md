> Detail notes for area A of the Big Map Pathing v1.0.22 audit (eb97726), written by the area review.
> Main report: ../bmp-full-audit-2026-12-19.md. Items marked [re-checked] there were read again by the lead;
> the rest are as traced here. Game-code claims marked (check in IL) are unverified.

# Group A audit: Mod.cs, Presets.cs, Guard.cs, Verify.cs, CompatAuto.cs, GameReset.cs, Stubs.cs, Events.cs, LateChecks.cs, Adaptive.cs, Rewrites.cs, Patches.cs

Commit eb97726 (v1.0.22). This was a review only: nothing was edited, built or run. Statements about RimWorld or Harmony behaviour that I could not check here are marked "(check in IL)" or "(check Harmony docs)".

Findings are listed by severity. The IDs are stable, so the lead can refer to them.

---

## A1. A fresh install forces the two bill-correction Compatibility entries to "Off (you set it)"
- **Severity:** bug-med. **Class:** exact / safety. **Confidence:** high (traced fully).
- **Where:**
  - `Mod.cs` `BigMapPathingSettings`, line 144: `public int settingsVersion = 0;`
  - Lines 120-121: `public bool compatBillsIgnoreRadius = false;` and `public bool compatBillsAllMaps = false;`
  - `BigMapPathingMod` constructor, lines 425-431: `if (Settings.settingsVersion < 4) { CompatAuto.Migrate(Settings); ... }`
  - `CompatAuto.cs` `Migrate`, lines 110-115: `foreach (var e in Entries) if (!e.Get(s)) s.compatModes[e.Id] = Off;`
- **What goes wrong:**
  - With no settings file, `GetSettings` builds a new object with `settingsVersion = 0`, so every migration (v2..v5) runs on a fresh install.
  - The v0.87 migration means "an option the player had switched off stays off". It loops over *today's* `Entries`, which includes entries added after v0.87.
  - Two of those entries default to `false`: `compatBillsIgnoreRadius` and `compatBillsAllMaps`, both added in v0.94.5. They get mode `Off`, so `Resolve` never turns them on, even with True Levels or Vehicle Map Framework loaded.
  - The tab then shows "off (you set it)".
  - `spec/features.md:147,149` and ADR-0029 say these are on with Auto when the mod is present. Without them, `billFastFail` can give up on a bill whose ingredients are in a vehicle map or outside the radius (`BillScan.cs:345,430`). That breaks the "exact" claim for those mod lists.
  - The same happens for anyone who upgraded straight from a settings file older than v4.
  - Side effect: a fresh install writes the settings file four times at startup (`WriteSettings()` at lines 416, 423, 430, 436).
- **Fix (keeps results exact):**
  1. Set the field initializer to the current version: `public int settingsVersion = 5;`. Keep the Scribe default at 0, so an old file without the key still reads 0. A fresh install then skips every migration.
  2. Limit `Migrate` to the entry ids that existed in v0.86. Use a hard-coded array, not `Entries`.
  3. Add a v6 migration that removes `Off` for `compatBillsIgnoreRadius` and `compatBillsAllMaps` once, and note it in the CHANGELOG. A user's own Off can't be told apart from a migrated one. Removing it is the safe direction, because these entries are corrections.
- **Verify:** delete the mod settings file, start with VMF active, and check the Compatibility tab. It should read "Auto: on". Today it reads "Off (forced)".
- **Effort / risk:** S, low.

## A2. `Rewrites` ignores other mods' *prefixes* on 11 of the methods it replaces
- **Severity:** bug-med. **Class:** safety. **Confidence:** medium (Harmony prefix semantics: check Harmony docs).
- **Where:**
  - `Rewrites.cs` `T()`, lines 61-69. Only `info.Transpilers` are counted.
  - It is used for `PathSearch, Position, Mood, Beauty, Gas, Ice, NearCell, SpawnedRemove, ListRemove, Overlays, Conditions` and the reservation methods (lines 74-91).
  - The newer `A()` (lines 45-59) counts prefixes too, but only `NearestList/RegionWalk/StartPath` use it.
  - Our replacing prefixes are installed from the mod constructor at default priority: `Patches.cs:27-30` (`PathFinderJob.Execute`), `61-63` (`ListerThings.RemoveSwap`), and `ColonyFast.Apply` (no priority set). Only `FastSpawnedRemove` (Low, line 70) and `NearCellFast` (Last) yield.
- **What goes wrong:**
  - In Harmony 2 all prefixes run, and later ones see `__runOriginal` (check Harmony docs). The mod's own `if (!__runOriginal) return false;` in every prefix assumes this.
  - Another mod's replacing (bool) prefix at the same priority 400 is usually registered *after* ours, because ours is patched in the mod constructor and theirs often in a `[StaticConstructorOnStartup]`. So ours runs first.
  - If their prefix respects `__runOriginal`, their change silently never runs. If it doesn't, both replacements run (for example, two removals from the same list).
  - `FastGas.StepAside` (`FastGas.cs:45-48`) and `ReservationIndex.CheckOthers` (`ReservationIndex.cs:64-66`) already treat foreign prefixes as a reason to stand aside, so the stand-aside rule (ADR-0007/0028) is applied unevenly.
- **Fix:**
  1. In `T()`, also count a foreign prefix that returns `bool`, or that takes a `ref bool __runOriginal` parameter, as "replaces the method".
  2. Give every replacing prefix `priority = Priority.Low` (or `Last`), so foreign prefixes run first and ours sees their skip.
  3. Use the same rule in `FastGas.StepAside`. Results stay exact: this only stands aside more often.
- **Verify:** a test mod with a bool prefix on `ListerThings.RemoveSwap`. Before the fix it never runs (or runs twice). After the fix the Overview shows "standing aside".
- **Effort / risk:** S, low (more standing aside).

## A3. A patch group in `Patches.cs` can be half-installed and still read OK; FastGas's write hook can silently be missing
- **Severity:** bug-med. **Class:** exact. **Confidence:** high (code path); the game's method names after an update are hypothetical.
- **Where:**
  - `Patches.cs` 177-189:
    ```
    harmony.Patch(...GasGrid.Tick, prefix: Tick_Prefix);
    foreach (var m in typeof(GasGrid).GetMethods(...)) { if (m.Name != nameof(GasGrid.SetDirect)) continue; ... harmony.Patch(m, postfix: SetDirect_Postfix); }
    ```
  - `Patches.cs` 88-104, the ground-weather group: six patches in one `Try`.
  - `Patches.cs` 20-24: `Try` only logs.
- **What goes wrong:**
  - **FastGas:** `Tick_Prefix` skips every cell its bitset doesn't mark, and the bitset is fed only by the `SetDirect` postfix. If a game update renames `SetDirect` or changes its first parameter type, the loop patches nothing, raises no exception, and Status says "all N patches OK". FastGas then misses newly added gas until the self-heal `Rebuild` every 600 ticks (`FastGas.cs:166-170`). That means different gas and a different random-number sequence from vanilla (the "identical gas and random numbers" claim fails).
  - **Ground weather:** if any later call in the group throws (for example `AccessTools.Method(..., "TryDoDeteriorate")` returns null and `harmony.Patch(null)` throws), the earlier prefixes (`Steady_Prefix`, Snow/Sand `AddDepth`, `PushHeat`) stay installed. The feature keeps running with only some of its k× compensations. Snow gets scaled, deterioration doesn't, so the rates change silently.
  - `WindManagerTick` + `MapUpdate` (80-87) have the same shape.
- **Fix:**
  - In the gas group, count the patched `SetDirect` overloads and `throw` if there are fewer than 1 (vanilla has 2: check in IL). Set `FastGas.HooksOk = true` only after the whole group succeeds, and make `Tick_Prefix` return true unless `HooksOk` is set.
  - For multi-patch groups in general: inside `Try`, collect the methods patched in that group and `harmony.Unpatch(m, HarmonyPatchType.All, harmony.Id)` them when the group fails. Alternatively, give each feature a "hooks complete" flag that its prefixes check.
- **Verify:** temporarily rename the target in a test build and check the group reports FAILED and the feature runs vanilla.
- **Effort / risk:** S-M, low.

## A4. The core path-search replacement has no exception fallback
- **Severity:** bug-low. **Class:** safety. **Confidence:** high.
- **Where:** `Patches.cs` `Execute_Prefix`, lines 241-254: `int expanded = FastSearch.Execute(ref __instance); ... return false;`. There is no try/catch, and it runs on job worker threads.
- **What goes wrong:**
  - Any exception inside `FastSearch.Execute` (for example a 1.7 hotfix changing `PathFinderJob` fields used through refs) fails every path search on every tick, with log spam.
  - Known item #5 lists other replacing prefixes without try/catch, but not this one, which is the most important.
  - A fallback is safe here. `FastSearch` uses per-thread generation stamps (`FastSearch.cs:109-110,157-168`), so an aborted search leaves nothing to repair, and vanilla clears the whole grid itself.
- **Fix:**
  ```csharp
  try { ... } catch (Exception e) { if (!searchBroken) { searchBroken = true; Log.Error(...); } return true; }
  ```
  Use a `static volatile bool searchBroken` and check it together with `Rewrites.PathSearch`. The try block is free in .NET when nothing throws.
- **Effort / risk:** S, none.

## A5. GameReset misses some static state, ignores map removal, and clears `[ThreadStatic]` fields only on its own thread
- **Severity:** bug-low (memory). **Class:** safety. **Confidence:** high for the listed fields; medium for the thread.
- **Fields holding old-game objects that `GameReset.Fields` (`GameReset.cs:23-57`) doesn't list.** Each is cleared only at the next use in the new game, so the old map stays referenced during the main menu and while the next save loads. That is exactly the case the 2026-12-11 review targeted.
  - `WorkSkip.keyed` (`WorkSkip.cs:29`). The value holds `list = l`, a game `List<Thing>` (`WorkSkip.cs:96`), which keeps every thing of that list alive. Only `lastGame` is in GameReset (line 37). Add `(typeof(WorkSkip), "keyed")` and `"until"`.
  - `IdeoTrims.live` (`IdeoTrims.cs:22`, `HashSet<Ideo>`). Only `builtFor` is reset (line 30).
  - `GroupBar.barRef` (`GroupBar.cs:47`, set at 98). This is the old `ColonistBar`, whose cached entries reference pawns and maps (check in IL). It is only set while the groups option is hooked.
- **No map-removal hook.** Maps removed mid-game (caravan or quest maps abandoned) leave entries in:
  - `SectionSpread.waiting` (`SectionSpread.cs:19`). It holds `Section` → map, and is cleared only past 20000 entries or on a game change (line 56).
  - `BillScan.lastOutside` (`BillScan.cs:35/145`, grows per bill for the whole game).
  - `TurretIdle.lastEmpty` (ints, harmless).
  - Suggestion: add one postfix on `Game.DeinitAndRemoveMap` (or `MapDeiniter.Deinit`, check in IL) in GameReset that calls a small `MapRemoved(Map)` purge in those classes. `SectionSpread` can simply `waiting.Clear()`.
- **ThreadStatic fields.** GameReset lists `WorkSkip.searchingPawn` and `ApparelFast.pawn` (lines 33, 35), which are `[ThreadStatic]`. `FieldInfo.SetValue` clears only the calling thread's slot.
  - If `ClearAllMapsAndWorld` runs inside the asynchronous loading long-event (check in IL: `GameDataSaveLoader.LoadGame` / `SavedGameLoaderNow`), the main thread's slot keeps the old pawn. This ties in with known item #1 (no finalizer clears `searchingPawn`).
  - `FastSearch.stamps` (`int[cells]`, 4 MB per worker thread on 1000x1000) is never released. That is acceptable, but worth knowing.
- **Fix:** add the three fields; add the map-removal purge; for the ThreadStatic fields, clear them in the features' own finalizers (known #1), not in GameReset.
- **Effort / risk:** S, none.

## A6. Late stand-aside checks run after a new game's first map generation, and only once per session
- **Severity:** bug-low. **Class:** safety. **Confidence:** medium (load order: check in IL).
- **Where:**
  - `Mod.cs:496,500`: `LateChecks.RunOnce` is called from the `Game.FinalizeInit` postfix.
  - `LateChecks.cs:26-29`: `if (done) return; done = true;`.
  - `Rewrites.CheckWhenLoaded` (`Rewrites.cs:32-36`).
- **What goes wrong:**
  - Mods that patch from `[StaticConstructorOnStartup]` are only seen at `FinalizeInit`. For a *new* game, `Game.InitNewGame` generates the map *before* it calls `FinalizeInit` (check in IL).
  - So during the first map generation of the session, `Rewrites.RegionWalk/NearestList/ListRemove/...` and every late-registered check still hold their early values. The plant region-walk replay (PlantBfs/ClusterIndex), the district bookkeeping and the list removals don't stand aside for a True Levels or AASB-style late patcher during that map generation.
  - This refines known #11 (once per session).
- **Fix:** also run the checks the first time the main menu opens (a postfix on `UIRoot_Entry.Init` or `MainMenuDrawer.Init`). By then all startup classes have run. Also run them on every `FinalizeInit` instead of once: they cost milliseconds and only ever turn things off. Alternatively, run them in a `MapGenerator.GenerateMap` prefix the first time.
- **Effort / risk:** S, low.

## A7. Adaptive LOD almost never raises its level on a big map, and steady FPS actively lowers it
- **Severity:** perf-med (a trim that doesn't take effect). **Class:** trim. **Confidence:** medium (needs `speed.csv` data).
- **Where:** `Adaptive.cs` lines 42 and 51-52:
  ```
  double busy = simTicks / (double)Stopwatch.Frequency / wall;
  if (tps < 0.75 * target && busy > 0.80) Set(Math.Min(3, Level + 1));
  else if (tps >= 0.95 * target || busy < 0.55) Set(Math.Max(0, Level - 1));
  ```
- **What goes wrong:**
  - `busy` is the share of wall time spent inside `DoSingleTick`. Vanilla stops ticking after about 45 ms per frame (check in IL), and the player measured 10-30 ms per frame outside the simulation (`spec/rules.md` mod-list note). That gives at most 0.6-0.8 busy even when TPS is far below target, so the raise condition (`> 0.80`) is rarely met.
  - With `steadyFps` on (Maximum preset, which also turns on `adaptiveLod`), the tick share is limited on purpose. At 30 FPS with 15 ms of drawing, busy is about 0.55. That hits the *lower* branch and resets the level every second while the game is behind.
- **Fix:** replace `busy` with "fraction of frames whose tick loop stopped on its time budget, not on the speed target". That is `TicksThisFrame` below the target count; FrameCap already knows its budget. Alternatively, use busy relative to the budget FrameCap allowed.
- **Verify:** log `Adaptive.Level` and `busy` in `diag.csv` on the 1000x1000 test while TPS is below 75% of target.
- **Effort / risk:** S, low (trim only).

## A8. The gas and ice whole-map checks never turn anything off, and run only in paranoid mode
- **Severity:** bug-low. **Class:** safety. **Confidence:** high.
- **Where:**
  - `Verify.cs` `MapTick`, lines 95-119: `if (!On) return;` then `Bad("gas tracker", ...)` / `Bad("ice tracker", ...)`.
  - `Guard.cs` `SelfChecks.byCheck`, lines 93-103, has no "gas tracker" or "ice tracker" keys.
- **What goes wrong:** with the default self-checks (paranoid off), FastGas and FastIce are never compared with the map. In paranoid mode a mismatch is only logged; the feature keeps running. Both claim to be exact (identical random numbers). This refines known #5.
- **Fix:**
  - Add a `Guard` each for FastGas and FastIce, mapped from those check names.
  - Run the coverage scan under `selfChecks` too, rarely (for example `(ticks + uid*7) % 60000 == 0`): one pass over the density array, a few ms per in-game day.
  - Have `Tick_Prefix` return true once the guard trips.
- **Effort / risk:** S, none.

## A9. `Guard.Due()` is called from parallel worker threads and isn't thread-safe
- **Severity:** bug-low. **Class:** safety. **Confidence:** high.
- **Where:**
  - `Guard.cs` 56-64: `if (Probation > 0) { Probation--; ...}` and `if (--countdown > 0) return false; Checks++;`.
  - Called from `ConnectivityFast.Prefix` (`ConnectivityFast.cs:94` "Runs on a worker thread (Parallel.ForEach ...)", line 107 `bool check = Guard.Due();`).
- **What goes wrong:** the read-modify-writes race. Checks get lost or doubled; nothing corrupts, because the trip is deferred to the main thread through `mismatch`. With `Probation` (watched mode) the "every use checked" promise can be broken. No other guard is called off the main thread today, but nothing stops a future one.
- **Fix:** use `Interlocked.Decrement(ref countdown)` (and the same for `Probation`), or document "main thread only" and give ConnectivityFast a thread-local countdown. Cost is negligible.
- **Effort / risk:** S, none.

## A10. "Turn off all logging and profilers" leaves Cost per mod hooked
- **Severity:** bug-low. **Class:** tooling. **Confidence:** high.
- **Where:**
  - `Mod.cs` 1187-1196 sets `s.modCost = false` but never calls `ModCost.Sync()`.
  - `ModCost.Sync()` is only called from `DrawOverview` (line 614) and `GameReady_Postfix` (line 500).
- **What goes wrong:** ModCost's timers (on every other mod's patches and per-mod ticks) keep running and slowing the game until the player happens to open the Overview tab or loads a game. Meanwhile the message says "all logging and profilers off".
- **Fix:** add `ModCost.Sync(); SpeedReadout.Sync();` to the button. Optionally call `ModCost.Sync()` once per frame in `DoSettingsWindowContents` the way `UiHooks.Sync()` is.
- **Effort / risk:** S, none.

## A11. The preset tooltips understate what Balanced and Maximum turn on, and "Vanilla-safe: no trims" isn't true by the project's own labels
- **Severity:** cleanup (docs and rules). **Class:** trim. **Confidence:** high.
- **Where:**
  - `Mod.cs` 574, 578, 580, 582 (preset texts).
  - `Presets.cs` 23, 21, 29-52.
  - `spec/features.md:22,23,68` mark `speedAwareHeuristic`, `terrainAwareHeuristic` and `idleIdeoSkip` as **T** (trim), "on (every preset)".
  - `spec/rules.md` rule 1: "trims are labelled and off by default".
- **Details:**
  - **Vanilla-safe** turns on three options labelled as trims in the UI section titles ("Pathfinding (trim: paths may differ slightly)" at line 669; "Colony work (trim: timing changes)" at line 749). It also turns on `fastNearCellSearch` (in the pathfinding trim section) and `fewerFishShadows` (a visual trim).
    - The tooltip at 578 does disclose most of this. Still, it contradicts rule 1 and ADR-0001, and there is no ADR for the exception (the Dark Ages rocks exception has ADR-0038).
    - The lead should either write an ADR or move these out of the presets' "exact" block.
  - **Balanced** (line 580 tooltip) also turns on, without saying so: `hostileLod`, `lodDowned`, `adaptiveLod`, `deepWildInterval` 60, `haulRecheckInterval` 4, `portraitLimit`, `smoothCamera`, `sectionsPerFrame` 8, `turretIdleScan`, `lodPrisoners`, `ceTurretIdleBeat`, `starvingScanMemo`, `starvingScanShareHerd`, `starvingScanShareFind`, `refuelWake`.
    - `ceTurretIdleBeat`'s own tooltip (line 1082) says "a trim, so it's never switched on automatically", yet Balanced turns it on.
    - `starvingScanShareFind` is described as "Not exact: a closer food source elsewhere can be missed" (line 766).
  - **Maximum** (line 582) also sets `floatMenuRefreshMs` 500, `offscreenFacing`, `workSkipKeyedTicks` 1500 and `portraitLimitSeconds` 2. It also sets `sectionsPerFrame` 4, which is stricter than Balanced's 8. The Overview note at 574 does mention steady 30 FPS.
- **Fix:** generate the tooltip text from the same table `Presets.Apply` uses (see A12), or at least list these options. Decide the rule-1 question with the player and write an ADR.
- **Effort / risk:** S, none.

## A12. `Presets.Current` checks only part of what presets set, so it can show a preset name after the player changed things
- **Severity:** cleanup. **Class:** tooling. **Confidence:** high.
- **Where:** `Presets.cs` 65-82.
- **Details:**
  - It doesn't compare `hostileLod`, `lodDowned`, `adaptiveLod`, `lodInterval`, `lodMoving`, `herdMixedSpecies`, `portraitLimitSeconds`, `steadyFpsTarget`, `starvingScanMemoTicks` or `refuelWakeTicks`.
  - Of the roughly 45 exact options it compares only 5 (`fastOverlays .. fastDistricts`).
  - Unticking `speedAwareHeuristic` or `idleIdeoSkip` (the tooltip's "untick those for strict vanilla") still shows "Vanilla-safe".
- **Fix:** keep one data table `(Func<s,object> get, Action<s,object> set, object[3] values)` that drives both `Apply` and `Current`, and the tooltips (A11). This also removes the duplicated logic.
- **Effort / risk:** S-M, none.

## A13. `fastSpawnedRemove`, the master switch for the replacing `ThingOwner<Thing>.Remove` prefix, has no checkbox
- **Severity:** cleanup. **Class:** exact. **Confidence:** high.
- **Where:**
  - `Mod.cs:19` (field) and 653-656 (only `fastSpawnedSearch` and `spawnedUnordered` are shown).
  - `FastSpawnedRemove.cs:54`: `if (!BigMapPathingMod.Settings.fastSpawnedRemove || ...) return true;`.
  - `Presets.cs:19` always sets it to true.
- **What goes wrong:** with both visible boxes unticked (strict vanilla), the replacing prefix still runs its own copy of `Remove`. It gives the same result, but it is not the game's code, and another mod's change to `Remove` is caught only by `Rewrites` (transpilers only, see A2).
- **Fix:** show the checkbox, or treat the prefix as off when both sub-options are off.
- **Effort / risk:** S.

## A14. Verify's sampling costs more than needed on the hottest callers
- **Severity:** perf-low. **Class:** safety. **Confidence:** medium (unmeasured).
- **Where:**
  - `Verify.cs` 45-50:
    ```
    if (Vanilla || (!On && BigMapPathingMod.Settings?.selfChecks != true) || !UnityData.IsInMainThread) return false;
    uint x = state; x ^= ...;
    ```
  - `Verify.cs:24` `[ThreadStatic] public static bool Vanilla;`.
  - Callers on hot paths:
    - `ReservationIndex.Skip` (`ReservationIndex.cs:158` already tests `UnityData.IsInMainThread` and `Verify.Vanilla`, then `:161` `Verify.Sample()` tests both again), once per reservation question.
    - `TextCache.CalcSize_Prefix` (`TextCache.cs:49-53`), once per text measurement.
    - `ColonyFast` storage and beauty (`ColonyFast.cs:233,298,304,317`).
- **Detail:** with self-checks on (the default), every fast answer pays the cost of:
  - a ThreadStatic read;
  - a settings dereference;
  - `Thread.CurrentThread.ManagedThreadId` (inside `IsInMainThread`: check in IL);
  - a 3-shift xorshift.

  That is about 5-10 ns per answer. The doc comment says "one static bool read per fast answer", which isn't accurate.
- **Fix (exact):**
  1. Add `public static int VanillaDepth;`, incremented and decremented with Interlocked in `AsVanilla`. Callers test `Verify.VanillaDepth != 0 && Verify.Vanilla`, so the common case is one plain static load.
  2. Add `SampleMain()` for callers that already checked the main thread, using a countdown: `if (--sampleCountdown > 0) return false; sampleCountdown = nextFromXorshift();`. Most calls become one decrement and a branch. The xorshift still varies the gap.
  3. Cache `selfChecks || On` in a static bool that `Configure` and the settings window update.
- **Effort / risk:** S, none.

## A15. Path-search statistics run (and stay installed) even with every log off
- **Severity:** perf-low. **Class:** tooling. **Confidence:** high (code); the cost estimate is unmeasured.
- **Where:**
  - `Patches.cs` 241-261. For each search: 2× `Stopwatch.GetTimestamp`, `Stats.AddExpanded`, and `Stats.AddSearch`, which does 4-6 `Interlocked` ops on adjacent statics (`Stats.cs:61-67`), plus `SlowPathLog.Note`.
  - `Patches.cs` 32-51: Tick, Schedule, GridJob and Gather hooks are installed unconditionally.
- **Detail:**
  - All worker threads hammer the same cache line, which bounces between cores. This refines known #18 (Interlocked in `Stats.AddSearch`).
  - Rule 5 / ADR-0005 says logs are not installed while off.
  - `PathBuffers.AfterTick` (line 270) and `ConnectivityFast.ReportTrip` (line 318) are functional, so those two hooks must stay.
- **Fix:** keep per-thread counters (`[ThreadStatic] long`) and fold them in `MaybeFlush`. Alternatively, gate `AddSearch/AddExpanded` on `writeStats || speedReadout || hitchMs > 0`; the Tools tab's "Path searches since launch" can read 0 while that's off. Install `ScheduleBatchedPathJobs` / `ScheduleGridJob` / `Gather` timing only when one of those is on.
- **Effort / risk:** S, none.

## A16. CompatAuto's mod detection and the tab's "(loaded)" labels use two different matching rules
- **Severity:** cleanup. **Class:** tooling. **Confidence:** high.
- **Where:**
  - `CompatAuto.cs` 71-79: `string.Equals(m.PackageIdPlayerFacing, packageId) || (m.PackageId ?? "").StartsWith(packageId)`. A prefix match, so `"Van.Beasts"` would also match `van.beastsaddon`, and `"OELS.VehicleMapFramework"` a `...frameworkpatch`.
  - `Mod.cs` 1064-1065 `Loaded()`: a substring `IndexOf` on a different spelling (`"simplebabycarry"` vs `"b4ttl3m3ds.simplebabycarry"`).
- **What goes wrong:** the header can say "(loaded)" while Auto says "isn't loaded", or the other way round.
- **Fix:** make `Active` match the exact id plus the known `_steam` / `_copy` suffixes, and have the headers call `CompatAuto.Active` with the entry's `Needs`.
- **Effort / risk:** S.

## A17. "Input-only prefix" checks treat any `void` prefix as harmless, but a void prefix with `ref bool __runOriginal` can skip the method
- **Severity:** cleanup / bug-low. **Class:** safety. **Confidence:** low (check Harmony docs: Harmony 2.2+ lets prefixes assign `__runOriginal` by ref).
- **Where:**
  - `LateChecks.cs` 51-52: `p.PatchMethod.ReturnType != typeof(void)`. Used by HuntCheckFast.
  - `FastGas.cs` 47-48 (only `ReturnType == typeof(bool)` counts).
  - `BillPrecheck.harmless` already treats any by-ref parameter as risky.
- **Fix:** also count a prefix with a by-ref parameter named `__runOriginal` (or any by-ref except `__state`, like BillPrecheck).
- **Effort / risk:** S.

## A18. Event timeline and Diagnostics apply only after a restart, but their checkboxes don't say so
- **Severity:** cleanup. **Class:** tooling. **Confidence:** high.
- **Where:**
  - `Mod.cs` 479-482 installs them only if they were on at startup.
  - The checkboxes at 1199-1201 have no "restart" note.
  - `rateLog` (1259-1261) shows a "restart" note, and so do the profilers below line 1211.
- **Fix:** add the same note (or the `!Installed` hint `rateLog` uses).
- **Effort / risk:** S.

## A19. Rewrites' status list drops entries whose flags stay on
- **Severity:** cleanup. **Class:** tooling. **Confidence:** high.
- **Where:** `Rewrites.cs` 73 (`Found.Clear()`) and 96-103 (`NearestList |= ...`, `RegionWalk |= ...`, `StartPath |= ...`).
- **What goes wrong:** on the second (late) run, a flag that was set by the first run but isn't found again stays true, yet `Found` no longer lists it. The Overview then says "no other mod rewrites..." while that speed-up is standing aside.
  - Also, the older flags use `=`, so in theory a speed-up could come back on mid-session (for example `ListRemove` with a stale index) if a foreign transpiler disappeared between the two runs.
- **Fix:** keep a `HashSet<string>` of reasons that is never cleared, or use `|=` everywhere.
- **Effort / risk:** S.

## A20. LowerOrderMemo's static key has no map or spawner
- **Severity:** bug-low. **Class:** exact. **Confidence:** low.
- **Where:**
  - `ClusterIndex.cs` 226: `private struct Key { public IntVec3 c; public float density, radius, order; }`.
  - Line 248: `if (__0 != cell) { memo.Clear(); cell = __0; }`.
  - Reset only by the prefix on `CalculatePlantsWhichCanGrowAt` (236).
- **What goes wrong:** if any code (another mod) calls `EnoughLowerOrderPlantsNearby` directly on map B for the same cell right after map A's calculation, it gets map A's answer.
- **Fix:** add `WildPlantSpawner __instance` to the key, or compare it by reference. It's one more field and costs nothing.
- **Effort / risk:** S.

## A21. `ProfilerPresets.Current` allocates a full settings object every frame the Tools tab is open
- **Severity:** cleanup. **Class:** tooling. **Confidence:** high.
- **Where:** `Presets.cs` 142-153: `var t = new BigMapPathingSettings();` with a `Dictionary` and 3 lists. It is called from `Mod.cs:1131` on every repaint.
- **Fix:** keep one cached instance, or compare against the 11 known value tuples directly.
- **Effort / risk:** S.

---

## Notes on the focus questions

**Do settings defaults match the presets?**
- All 202 settings fields are in `ExposeData` with matching keys (checked by script).
- The Scribe default differs from the field initializer for `longTripColonist, wildlifeLod, deepWildInterval, windInterval, groundWeatherFactor, hostileLod, lodDowned, adaptiveLod, workSkipTicks, haulRecheckInterval`. This is intentional (ADR-0010) and round-trip-safe, because the same default is used for write and read.
- For all 71 options `Presets.Apply` touches, the fresh-install field values equal the Vanilla-safe values (checked by script).
- The only preset problems are A11 and A12.

**How features switch on and off at runtime.**
- Almost every feature hook is installed unconditionally at startup (`Patches.Apply`, `Mod.cs:467-486`), and each prefix reads its setting live.
- Hooked in and out on demand:
  - interface options (`UiHooks`);
  - spread map redraws (`SectionSpread`);
  - cost per mod (`ModCost`), speed readout (`SpeedReadout`);
  - work giver, bill and storyteller profilers (`WorkGiverProfiler`, `BillProfiler`, `StorytellerProfiler`).
- Every `Sync()` returns early when nothing changed, so calling it on each settings-window frame is cheap.
- Cached copies:
  - `FastSearch.SpeedAware/TerrainAware/LongTripColonist` and `NearCellFast.Enabled` are written at startup (`Mod.cs:489-492`), on every frame the Speed tab draws (672-681), and by `Presets.Apply` (56-59). They are consistent.
  - `Verify.On/Mask` are updated by `Configure` from the Tools tab and the profiler presets.
- Known #13 (trim hooks installed even while off) stands.

**Guard hot-path cost.** `Due()` costs a settings null-check, `Tripped.Length` and a decrement (about 2 ns). The real per-answer cost is in `Verify.Sample` (A14).

---

## Files fully read
| File | Lines |
|---|---|
| Source/Mod.cs | 1266 (very long tooltip lines read in two passes: the first 420 characters, then the last 200 of every line over 420; the tails hold only string text and status calls) |
| Source/Presets.cs | 178 |
| Source/Guard.cs | 134 |
| Source/Verify.cs | 152 |
| Source/CompatAuto.cs | 138 |
| Source/GameReset.cs | 95 |
| Source/Stubs.cs | 79 |
| Source/Events.cs | 96 |
| Source/LateChecks.cs | 70 |
| Source/Adaptive.cs | 63 |
| Source/Rewrites.cs | 113 |
| Source/Patches.cs | 325 |

Read in part to follow calls:
- FastGas.cs (whole);
- CEDefer.cs, SectionSpread.cs and ClusterIndex.cs (LowerOrderMemo);
- parts of HerdLod, BillWake, WorkSkip, FastSpawnedRemove, ConnectivityFast, ReservationIndex, TextCache, ItemAccessFast, SlowPathLog, Stats, FastSearch, UiHooks, the `Sync()` methods, Hitches, WorldTrims, BillPrecheck, BillScan and GroupBar.

I scanned every `static` field in Source/ that holds a game object for GameReset coverage (results in A5 and in the "fine" list below).

## Could not determine
- Whether Harmony 2 runs every prefix after one returns false, and whether a void prefix can skip through `ref __runOriginal` (A2, A17; check Harmony docs). The mod's own `__runOriginal` checks assume the first.
- Whether `MemoryUtility.ClearAllMapsAndWorld` runs on the main thread when a save is loaded from inside a game (A5).
- Whether `Game.InitNewGame` generates the map before `FinalizeInit`, and when `[StaticConstructorOnStartup]` classes run relative to `ExecuteWhenFinished` callbacks queued from mod constructors (A6; check in IL).
- Real `busy` values for Adaptive (A7): no measurement in spec/findings.md.
- Whether `CameraMapConfig` objects are per game, which would make `CameraFeatures.vanillaRange` and `lastWritten` grow by one entry per load.

## Looked suspicious but fine (no need to re-check)
- **ExposeData defaults differ from field initializers:** intentional (ADR-0010) and round-trip-safe; fresh install equals Vanilla-safe (verified by script).
- **GameReset nulling reassignable fields:** all 45 such entries are nullable reference types, every class handles null as "new game", and readonly collections are emptied.
- **Every `bool` prefix in Source/ reads `__runOriginal`** (counted per file).
- **Own patches counted as foreign:** every Harmony id the mod creates starts with `gabri.bigmappathing` (`.ui.*`, `.spread`, `.modcost`, `.readout`, profilers, tests), so LateChecks and Rewrites never count our own dynamic patches as foreign.
- **`Stubs.Forward` IL:** `ldarg_0..3` then `ldarg_s`, by-ref and out parameters, and the dropped `int id`. Correct; it is only built at startup and from UI (main thread). The stub assembly name `BigMapPathing.TimerStubs` isn't filtered in `Guard.Callers` (cosmetic only).
- **Verify determinism:** Verify uses its own xorshift, not `Rand`.
- **`Guard.Due` schedule:** `countdown` starts at 0, so the first call is checked, and the 10/120/600 schedule matches the comment.
- **`SelfChecks.Bad` with self-checks off:** it only reports, which is the documented behaviour. The beauty and storage caches are report-only on purpose.
- **Turn-off paths:** with `herdLod` or `lonerLod` off, napping loners are in `off` and `ReleaseAll` wakes them (`HerdLod.cs:78-80,545-553`). With `billWake` off, sleeping bills are woken (`BillWake.cs:104`).
- **`CEDefer` exceptions:** its finalizer flushes `held` even when map generation throws.
- **`Hitches` always installed:** it costs one settings read and two `GC.CollectionCount` calls per frame. Negligible, though strictly against rule 5.
- **`WorldTrims.UpdateRate/MaxRate` postfixes:** they leave early on `deepWildInterval <= 15`.
- **`FastSearch` stamps:** they are per-thread with a generation counter, so they are safe across maps and sizes.
- **`LateChecks.Add` registered after `RunOnce`** (CameraFeatures, the first time it is switched on mid-session): CameraFeatures decides at `Apply` time, when every mod has already patched, so missing the late run is harmless.
- **Events and Adaptive** have no other issues: their queues are capped, and `Adaptive.Level` resets to 0 when paused or at normal speed.
