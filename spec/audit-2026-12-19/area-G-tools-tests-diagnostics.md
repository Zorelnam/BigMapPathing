> Detail notes for area G of the Big Map Pathing v1.0.22 audit (eb97726), written by the area review.
> Main report: ../bmp-full-audit-2026-12-19.md. Items marked [re-checked] there were read again by the lead;
> the rest are as traced here. Game-code claims marked (check in IL) are unverified.

# Group G audit: logs, probes, in-game tests, tools (Big Map Pathing at eb97726 = v1.0.22)

Scope: Source/ModCost.cs, LookupCounter.cs, RateLog.cs, PathHeatmap.cs, SlowPathLog.cs, GatherProbe.cs, Diagnostics.cs,
GameWatch.cs, TestBase.cs, TestRunner.cs, TestDay.cs; Tools/bugcheck.py (+ gen_patchmap.py, gen_settings.py, dis.py,
members.py, params.py, listtypes.py, ModChecker/Program.cs); Tests/.
Game code is not available here: every claim about RimWorld's own behaviour is marked "(check in IL)".

## bugcheck.py run (from a copy)

```
cp -r /home/user/src/BigMapPathing /tmp/bmpcopy && cd /tmp/bmpcopy && python3 -I Tools/bugcheck.py
bugcheck: no findings        (exit code 0)
```
`gen_patchmap.py` and `gen_settings.py` were also re-run in the copy: their output is byte-identical to the committed
spec/patchmap.md and spec/settings.md (so the spec files are current), but both have generator defects (G19, G20).

## Summary table

| ID | Title | Severity | Class |
|---|---|---|---|
| G1 | GameWatch fingerprints contain assembly versions, so a game update flags (or silently skips) most methods | bug-med | tooling |
| G2 | GameWatch only covers what happened to be patched on the baseline launch, and drops the rest from the file | bug-low | tooling |
| G3 | GatherProbe replaces every main-thread ClosestThing_Global validator (Priority.First) and stays on after the hitch catcher is set to 0 | bug-med / perf-med | safety / tooling |
| G4 | Profilers switched off at runtime stay installed and keep working (LookupCounter walks every lookup list) | perf-med | tooling |
| G5 | TestRunner.nextSpeedCheck is never reset: a second test in the same launch never re-asserts the game speed | bug-med | tooling |
| G6 | Test-day A/B method: fixed real time not fixed ticks, fixed order, no Rand seed, heavy profilers on, no warm-up cut | bug-med (method) | tooling |
| G7 | ModCost: a failed Enable is retried every settings-window frame (seconds each, Log.Error each time) | bug-low | tooling |
| G8 | "Turn off all logging and profilers" turns modCost off but leaves Cost-per-mod installed | bug-low | tooling |
| G9 | Diagnostics counts re-entrant TryRebuildDirtyRegionsAndRooms calls as rebuilds (and their dirty cells again) | bug-low | tooling |
| G10 | SlowPathLog.slow keeps the old Map alive after leaving a game; R8 misses it (holder of a holder) | bug-low | safety |
| G11 | SlowPathLog.NoteRequests builds strings for every path request while the log is on | perf-low | tooling |
| G12 | Test day: a new Begin after an abandoned run overwrites the settings backup with test settings | bug-low | safety |
| G13 | Test day: "Stop the test" / loading another save advances the test day and restarts the game | bug-low | safety |
| G14 | Freezes test (test base) writes a real autosave into the player's Autosave-N rotation | bug-low | safety |
| G15 | Small TestRunner/TestBase defects (anchor not bounds-checked, ammoGiven static, Start error path) | bug-low | tooling |
| G16 | LookupCounter: cost model is a hot-cache best case; useless finalizer wraps hot lookups in try/catch | perf-low | tooling |
| G17 | bugcheck.py: rule drift and false negatives; proposed new rules with prototype counts | cleanup | tooling |
| G18 | RateLog rows don't record all settings that change the counted rates | cleanup | tooling |
| G19 | gen_settings.py drops the second declaration on a line (4 settings shown as "?") | bug-low | tooling |
| G20 | gen_patchmap.py: tests/probes treated as features (false ⚠ rows); GatherProbe's validator wrap not mapped | cleanup | tooling |
| G21 | Tests/: no runner, 4 of 7 tests don't exercise the mod's code, listtest benchmark line is wrong | cleanup | tooling |
| G22 | CSV/format consistency (gameTicks meaning differs, comment lines, unescaped quotes, culture) | cleanup | tooling |
| G23 | ModCost minor: shared patch method gets one label, ModFor O(mods x assemblies), possible inlining blind spot | perf-low | tooling |

---

## G1. GameWatch fingerprints contain assembly versions: a game update flags (or silently skips) most methods
- Severity bug-med, class tooling. Confidence medium (the Type.FullName behaviour is certain; that Assembly-CSharp's
  assembly version changes with every game build is very likely, check by comparing `typeof(Thing).Assembly.GetName().Version`
  across two game builds).
- File Source/GameWatch.cs, `GameWatch.Fingerprint` line 180 and `GameWatch.Describe` line 114:
  ```csharp
  s = mi == null ? "?" : mi is Type t ? t.FullName ?? t.Name : $"{mi.DeclaringType?.FullName}::{mi.Name}";   // 180
  return $"{m.DeclaringType?.FullName}::{m.Name}({ps})";                                                    // 114
  ```
- What is wrong: `Type.FullName` of a constructed generic type embeds the assembly-qualified names of its type
  arguments, e.g. `System.Collections.Generic.List`1[[Verse.Thing, Assembly-CSharp, Version=1.6.9xxx.yyyy, Culture=neutral, PublicKeyToken=null]]`.
  Almost every patched game method references `List<Thing>`, `Dictionary<..., Pawn>`, `HashSet<IntVec3>` etc. If
  Assembly-CSharp's version changes per build (RimWorld derives its build/rev numbers from it, check in IL:
  `VersionControl`), then after any game update:
  1. methods whose IL references such a generic type get a different hash → reported as "changed" although the
     code is the same (the doc comment at lines 15-18 promises the opposite);
  2. methods declared on a generic game type (e.g. `ThingOwner<Thing>.Remove`, patched by FastSpawnedRemove) get a
     different *key* from `Describe`, so `oldHashes.TryGetValue(kv.Key, ...)` at line 79 never finds them and they are
     silently never compared.
- Why it matters: the watcher is the only automatic "the game changed code under an exact speed-up" alarm. Crying
  wolf on every update teaches the player to ignore it; the silent half hides real changes. Off by default
  (`watchGameUpdates = false`), so impact is limited to when it's on.
- Fix (exact, no game effect): write type names without assembly info. `Type.ToString()` gives
  `System.Collections.Generic.List`1[Verse.Thing]` (no assembly), or a small recursive formatter
  `Namespace.Name[Arg1,Arg2]`. Use it in both places (and for `ParameterType` in Describe/ResolveMember, which
  currently uses `.Name` and so already collides on overloads differing only by generic argument, e.g. `List`1`).
  Bump the file format (e.g. a `format\t2` line) so old files are re-baselined instead of compared.
- Verify: run Fingerprint for one patched method that touches `List<Thing>`, print the normalized text, check no
  `Version=` appears; diff fingerprints across two game builds (or fake it by loading the same DLL twice under two
  versions in a small test).
- Effort S, risk low.

## G2. GameWatch coverage = whatever was patched on the baseline launch; methods not patched this launch are dropped
- Severity bug-low, class tooling, confidence high.
- File Source/GameWatch.cs, `Run` lines 63-69 and 83-89:
  ```csharp
  foreach (MethodBase m in Harmony.GetAllPatchedMethods().Where(x => Harmony.GetPatchInfo(x)?.Owners.Any(o => o.StartsWith("gabri.bigmappathing")) == true))
  ...
  foreach (var kv in hashes.OrderBy(...)) sb.Append(kv.Value).Append('\t').Append(kv.Key).Append('\n');
  File.WriteAllText(FilePath, sb.ToString());
  ```
- What is wrong: the set of patched methods depends on the settings at that launch (profilers, trims and many
  options are installed only when on at startup; runtime-installed patches such as the TestRunner hooks, ModCost,
  WorkGiver/Bill/Storyteller profilers via `GameReady_Postfix` come after `ExecuteWhenFinished`). The baseline is
  taken only when the game or mod version changes, from that launch's set. A feature switched on later is never
  fingerprinted, and when the file is rewritten (line 89) any method not patched on *this* launch loses its old hash.
- Fix: fingerprint a stable list of target methods instead of "what is patched now" (gen_patchmap already knows
  most targets; or have every Apply register its target MethodBase in a static list even when the feature is off,
  without patching). Minimum fix: when rewriting, keep old entries for methods not seen this launch.
- Effort S-M, risk low.

## G3. GatherProbe swaps every main-thread ClosestThing_Global validator at Priority.First, and stays on after the hitch catcher is turned off
- Severity bug-med (behaviour of other patches while diagnosing) / perf-med (cost while measuring), class
  safety/tooling, confidence high on the code, medium on real-world impact.
- File Source/GatherProbe.cs: Apply line 30 (`if (BigMapPathingMod.Settings.hitchMs <= 0) return;`, startup only),
  patch lines 63-71 (`prefix: ... nameof(Global_Prefix)) { priority = Priority.First }`), Global_Prefix lines 111-122:
  ```csharp
  if (validator != null && UnityData.IsInMainThread && searchSet is System.Collections.ICollection c && c.Count <= TimeUpTo)
  { ... inner = validator; ... validator = timedValidator; }
  ```
- What is wrong:
  1. The prefix runs first, so every later prefix on `GenClosest.ClosestThing_Global` (other mods', and our own
     FuelSearchFast.Global_Prefix / StarvingFoodScan.Global_Prefix, both Priority.Last) sees the *same* static
     delegate `timedValidator` instead of the caller's closure. Our two features don't test validator identity there
     (checked: FuelSearchFast.cs:133-145, StarvingFoodScan.cs:196-226), so our results are unchanged. But any mod
     that recognises a search by `validator.Method`/`validator.Target` (exactly what our own FuelSearchFast does on
     ClosestThingReachable, FuelSearchFast.cs:98-100) or caches by validator would stop recognising it or, worse,
     conflate all searches into one key, only while the hitch catcher is on. Diagnostic sessions then measure a
     different game than normal play.
  2. It is not gated at runtime: `TickPhases.Collecting` (TickPhases.cs:140, `Scope != null && hitchMs > 0`) is
     checked only in Gather_Prefix, not here. Set the hitch catcher back to 0 without restarting and every
     main-thread whole-map search over ≤2,000 things still pays two `Stopwatch.GetTimestamp()` calls + try/finally
     per candidate check (TimedCheck, lines 97-109) and a delegate hop. The path-data-source timers (lines 37-48,
     prefix + finalizer on every IPathFinderDataSource.UpdateIncrementally/ComputeAll) also stay.
  3. Minor: `searchSet is System.Collections.ICollection` is false for `HashSet<Thing>` and LINQ sequences (HashSet<T>
     implements only the generic ICollection<T>), so those are never wrapped and print "?" things.
- Fix: register the prefix at `Priority.Last` (innermost: others see the original validator; we wrap whatever they
  pass on). Add `if (!TickPhases.Collecting) { __state = default; __state.T = ...; return; }` at the top of
  Global_Prefix and skip work in the data-source Finalizer likewise. Use `searchSet is ICollection<Thing> ct ? ct.Count`
  as a second test. Results stay exact (the wrapper returns `v(t)`).
- Also add GatherProbe (and LookupCounter, GcEvents) to gen_patchmap's profiler list or KNOWN table so ADR-0025
  overlap reviews see that ClosestThing_Global has a validator wrapper (today it is only in the "run-time" list,
  spec/patchmap.md:533).
- Verify: with hitch catcher on, log `validator.Method` inside FuelSearchFast.Global_Prefix: it must be the game's
  closure, not TimedCheck. With hitch catcher set to 0 at runtime, a counter in TimedCheck must stay at 0.
- Effort S, risk low.

## G4. Profilers switched off at runtime stay installed and keep doing their work until restart
- Severity perf-med (LookupCounter), perf-low (the others), class tooling, confidence high.
- Project rule 5 / ADR-0005: "off by default and not installed while off". The startup-only profilers honour it at
  startup, but turning one off at runtime only stops its *file writing*:
  - **LookupCounter** (Source/LookupCounter.cs lines 88-125): `Pre` has no settings check; it casts, reads
    `pawn.IsColonist`/`RaceProps`, and walks the whole hediff/gene/skill/need list on every `HasHediff`,
    `HasActiveGene`, `GetFirstHediffOfDef`... call (~1,900 calls/tick measured, ADR-0047), plus the Harmony
    prefix+finalizer frame. Stats.cs:129 only gates the Flush. Worse, `Status` (line 53) says **"off"** while it is
    still installed and counting, so the player can't tell. It is also on in the Low TPS preset (Presets.cs:164),
    i.e. in every "where the time goes" test session, where it inflates the very pawn timers being measured.
  - **Diagnostics** (lines 114-136): the region-rebuild and work-search prefix/finalizer stay; `GcEvents` keeps the
    EventListener subscribed to runtime GC events (handler returns early, but the runtime still emits them);
    `Profiler.OnFlushSlot` stays assigned.
  - **RateLog** (lines 30-48): counters keep running; MaybeWrite resets (cheap).
  - **GatherProbe**: see G3.
- Fix: one line per hot hook: `if (!BigMapPathingMod.Settings.profileLookups) return;` at the top of
  LookupCounter.Pre (before the cast), same pattern for Diagnostics hooks; make LookupCounter.Status report
  "installed until restart (off)" when `rows.Count > 0 && !profileLookups`. Better (rule 5 literally): unpatch on
  switch-off with a dedicated Harmony id like ModCost does (`harmony.UnpatchAll(Id)`), which is cheap for 10-20
  methods.
- Effort S, risk low. Results unaffected (profilers only).

## G5. TestRunner.nextSpeedCheck is never reset: a second test in the same launch never re-asserts the game speed
- Severity bug-med for manual tests (none for the test day, which restarts the game per step), class tooling,
  confidence high.
- File Source/TestRunner.cs: field line 40 `private static float nextSpeedCheck;`, used lines 188-195:
  ```csharp
  if (t >= nextSpeedCheck && !LongEventHandler.AnyEventNowOrWaiting)
  {
      nextSpeedCheck = t + 1f;
      ...
      if (Find.TickManager.CurTimeSpeed != want && !Find.WindowStack.WindowsForcePause) Find.TickManager.CurTimeSpeed = want;
  ```
  `Start` (lines 72-130) resets `startReal`, `steps`, `holdAutosave`, `waitingForSave` but not `nextSpeedCheck`.
- What is wrong: `t` is time since the *current* test started, `nextSpeedCheck` keeps the previous test's last value
  (≈ its `endAfter` + 1, e.g. ~601 s for Freezes/Arrivals, ~316 s for a battle). For the whole next test the speed is
  set once by Start/Battle and never restored. Any pause (letters under the player's auto-pause setting, check in
  IL: `Prefs.AutomaticPauseMode`; a dialog; the player pressing space) leaves the game paused for the rest of the run.
  The tooltip workflow for the manual battle repeat ("load BMP-battle first, then press this", Mod.cs:1170) without a
  restart hits exactly this: the first battle has speed enforcement, the repeat doesn't, so the A/B is confounded.
- Fix: `nextSpeedCheck = 0f;` in Start (and `stepNow = ""`, which also carries the previous test's last step into the
  banner). Exact, no game effect.
- Effort S, risk none.

## G6. Test-day A/B measurement method (two-session comparison)
- Severity bug-med (methodology; can produce wrong conclusions), class tooling, confidence high on the code facts,
  medium on the size of the effects. Refines known item 2 ("no calm A/B test mode").
- How A/B is done today (traced): each session is a fresh process (TestDay.Restart, lines 374-400), loads the same
  save (BMP-test-base or BMP-endgame), pauses in `FinalizeInit_Postfix` (lines 503-507), waits `StartDelaySeconds = 8`
  real seconds (line 43, check at 532), then `TestRunner.Start(Freezes)` runs **600 real seconds** at Superfast
  (TestRunner.cs:103-104, `endAfter = 600f`). In the "next round" the only planned difference between session 1 and
  2 is `S.wildlifeLod = roundPass == 1` (TestDay.cs:311), always off first, on second, with the Low TPS preset plus
  frame and UI profilers (lines 297, 310). The right-click-menu A/B (MenuTest, lines 550-593) runs 15 s game refresh
  then 15 s with the 500 ms limit, also fixed order.
- Problems:
  1. **Denominator / horizon: fixed real time, not fixed ticks.** The faster session simulates more game ticks in its
     600 s, so it reaches game states (raids, days, growth, more pawns) the slower one never sees. Per-tick averages
     then compare different stretches of game. Better: end each session after a fixed number of game ticks from the
     loaded tick (e.g. `TicksGame >= startTick + N`, with a real-time safety cap) and report TPS = N / real seconds.
     Both sessions then cover exactly the same simulated span.
  2. **No common random seed.** Global `Rand` is seeded per launch (check in IL: `Rand` static init), so the two
     sessions diverge from the first tick independently of the option being tested. Setting a fixed seed in
     `FinalizeInit_Postfix` while a test day is active (`Rand.Seed = 20261210;`, check in IL that the setter exists)
     makes sessions identical until the tested option first changes a draw, which removes most of the noise. It does
     not touch saves.
  3. **Fixed order.** Session 2 always runs after ~13 minutes of full load (thermal/boost state, OS file cache, the
     Windows page file after a 9 GB heap). Alternate the order between runs (e.g. by a counter in testday.txt or the
     date's parity) or run ABBA, and record which went first in testday_results.txt.
  4. **Profilers on during a speed A/B.** The round's TPS comparison (findings.md: Wildlife LOD "TPS 126 → 136.5
     median") was taken with the Low TPS preset (which includes LookupCounter, see G4/G16) plus frame and interface
     profilers. ADR-0021 says "judge speed with profilers off or a light preset". Profiler overhead is proportional to
     calls, so it is not constant between A and B. A calm A/B pair (preset 0 or 1: speed log only) plus a separate
     profiled session for the breakdown would follow ADR-0021.
  5. **No warm-up cut.** Profilers run from load; the test's first windows include JIT tier-up, first-use caches
     (our own memos, region/path grids) and the window sweep closing dialogs. tests.csv marks "start" but nothing is
     reset. Add a "measure from" mark (e.g. at 60 s) and reset the profiler accumulators / speed medians there, or
     state in the summary which windows to drop.
  6. **Speed caps.** At Superfast vanilla runs 6x (12x when quiet) and drops to Normal while enemies are in view (the
     comment at TestRunner.cs:191-192 says so). Windows at a cap measure the cap, not the mod. The summary should flag
     the share of time at Normal speed and windows whose TPS was within ~5% of the cap (check in IL: TickManager
     TickRateMultiplier; SpeedTrims raises the Superfast cap only when the player configured it).
  7. MenuTest divides by the constant `Half` (line 587) instead of the measured phase length; phase switches happen on
     the first frame after the boundary, so "ms per second" is slightly off. Use the measured real time per phase.
- Settings restore logic (traced): settings and ModsConfig.xml are copied at Begin (lines 235-236) and copied back
  only at `Prepare(Done)` (line 325) or `Cancel` (line 356), always in a process that then restarts, so the in-memory
  test settings are not written over the restored file (Restart → Environment.Exit right after). Quitting the game
  mid-step keeps testday.txt, so the next launch shows the countdown and continues (attempt counter increments; a step
  that fails twice is skipped, line 439). Settings are therefore not left changed by a crash or a quit, provided the
  player starts the game again. See G12/G13 for the holes.
- Effort M, risk low (tests only).

## G7. ModCost: a failed Enable is retried every settings-window frame
- Severity bug-low, class tooling, confidence high.
- File Source/ModCost.cs `Sync` lines 43-50 and Source/Mod.cs:614 (`ModCost.Sync();` inside the Speed tab drawing):
  ```csharp
  try { if (want) Enable(); else Disable(); }
  catch (Exception e) { Log.Error($"[BigMapPathing] Cost per mod failed: {e}"); Disable(); }
  ```
- What is wrong: after a failure `harmony` is null again but `Settings.modCost` stays true, so the next settings frame
  calls Enable again: thousands of Patch calls (documented "a few seconds") and a Log.Error per frame while the
  Speed tab is open. Per-method failures are swallowed (line 82), so this needs a failure outside the loop
  (`Harmony.GetAllPatchedMethods`, the UIRoot_Play postfix at line 125), but when it happens the game is unusable.
- Fix: on failure set `BigMapPathingMod.Settings.modCost = false` (or a `failedThisSession` flag checked in Sync) and
  put the reason in `Status`.
- Effort S, risk none.

## G8. "Turn off all logging and profilers" leaves Cost-per-mod installed
- Severity bug-low, class tooling (cost when off), confidence high.
- File Source/Mod.cs lines 1187-1196: the button sets `s.modCost = false` but never calls `ModCost.Sync()` (it calls
  `StorytellerProfiler.Sync()` and `Verify.Configure`). ModCost stays patched on thousands of methods until the Speed
  tab is drawn (Mod.cs:614) or a game is loaded (GameReady_Postfix, Mod.cs:500). The Presets "Off" path does call it
  (Presets.cs:122).
- Fix: add `ModCost.Sync();` (and `WorkGiverProfiler.Sync(); BillProfiler.Sync(); SpeedReadout.Sync();`) to the button.
- Effort S, risk none.

## G9. Diagnostics counts re-entrant region-rebuild calls as rebuilds
- Severity bug-low, class tooling, confidence medium (depends on the game's re-entry guard, check in IL).
- File Source/Diagnostics.cs `Rebuild_Prefix` lines 56-67, `Rebuild_Finalizer` lines 69-73:
  ```csharp
  if (map?.regionDirtyer == null || !map.regionDirtyer.AnyDirty) return;
  rebuildCells += map.regionDirtyer.DirtyCells.Count;
  __state = Stopwatch.GetTimestamp();
  ...
  if (__state != 0) { rebuilds++; rebuildTicks += Stopwatch.GetTimestamp() - __state; }
  ```
- What is wrong: vanilla `TryRebuildDirtyRegionsAndRooms` returns at once when `working` is set (re-entry during a
  rebuild, e.g. via `RegionGrid.GetValidRegionAt` from room/temperature updates) and clears the dirty set only at the
  end (check in IL). A nested call during a rebuild sees `AnyDirty` true, adds the same dirty cells again and counts
  one more "rebuild". diag.csv `regionRebuilds` and `dirtyCellsRebuilt` are then inflated. Also a first call with
  `!initialized` (full rebuild) is not timed if nothing is dirty yet.
- Fix: read the `working` field with a FieldRef and skip when true, or keep a `[ThreadStatic] int depth` and count
  only the outermost call.
- Effort S, risk none.

## G10. SlowPathLog.slow keeps the left game's Map alive; bugcheck R8 misses it
- Severity bug-low (memory, only if slow searches were queued in the last ≤5 s before leaving), class safety,
  confidence high.
- File Source/SlowPathLog.cs line 39 `private static readonly ConcurrentQueue<Rec> slow = new();`; `Rec.info` (line 35)
  → `Info.map` (line 30). It is flushed only by Stats.MaybeFlush (PathFinderTick postfix), which doesn't run in the
  main menu. GameReset.Fields lists `(typeof(SlowPathLog), "requests")` (GameReset.cs:52) but not `slow`.
- Why R8 missed it: the holder detection (bugcheck.py lines 118-125) is one level deep: `Info` is recognised (it
  has a `Map` field), but `Rec` only holds an `Info`, and the multi-line-class branch only looks for base types, not
  holders.
- Fix: add `(typeof(SlowPathLog), "slow")` to GameReset.Fields (ConcurrentQueue has a public `Clear()`, so the
  reflective branch at GameReset.cs:89 empties it). In bugcheck, iterate the holder search to a fixed point (a class
  holding a holder is a holder).
- Effort S, risk none.

## G11. SlowPathLog.NoteRequests builds strings for every path request while the log is on
- Severity perf-low (only with the slow path log on: presets Hitches, Everything, Stutter test), class tooling,
  confidence high.
- File Source/SlowPathLog.cs lines 52-72: per request, a new `Info`, an interpolated string with `p.LabelShort`,
  `kindDef.defName`, `Faction.Name`, `TraverseParms.mode.ToString()` (enum ToString allocates), and a
  ConcurrentDictionary write, on the main thread inside `PathFinder.ScheduleBatchedPathJobs`. Only a handful of
  requests per session are ever slow. Line 55 clears the whole table at 20,000 entries, so a slow search right after
  the clear is logged as "unknown".
- Fix: store the `Pawn` reference, `Map` and the `TraverseMode` value in Info (struct or pooled), build the text in
  Flush on the main thread only for records that were slow. Replace the 20,000-entry wipe with removal on lookup
  (`TryRemove` in Note) or a two-generation swap.
- Effort S, risk none.

## G12. Test day: a new Begin after an abandoned run overwrites the settings backup with test settings
- Severity bug-low, class safety, confidence high.
- File Source/TestDay.cs `Begin` lines 235-236 (`File.Copy(SettingsFile(), SettingsBackup, true);` and the ModsConfig
  copy) and `ReadState` catch line 273 (`step = -1; return false;` with no restore).
- What is wrong: if testday.txt is deleted or unreadable (corrupt, edited, an exception parsing it), the test day
  silently ends with the test settings (and possibly CE Performance Patch switched off in ModsConfig.xml) still in
  place, and the menu offers a new test day. Starting one then backs up the *test* settings as "the player's", so the
  "put back exactly as they are now" promise restores test settings. Also `File.Copy(SettingsFile(), ...)` throws
  on a fresh install that never wrote its settings file, so Begin fails.
- Fix: at Begin, if the backup files exist and no state file does, ask (or restore them first); in ReadState's catch,
  restore from the backups if present and say so in the log. Skip the settings copy when the file doesn't exist and
  record "no settings file" so Done deletes instead of restoring.
- Effort S, risk low.

## G13. Test day: "Stop the test" or loading another save advances the test day and restarts the game
- Severity bug-low (surprising, possible loss of a few minutes of play), class safety, confidence high.
- File Source/TestRunner.cs `Stop` line 145 (`if (TestDay.Active) { TestDay.TestFinished(k, why, summary); return; }`),
  `OnGUI_Postfix` line 172 (stops when `Current.Game` changes), Source/TestDay.cs `TestFinished` lines 644-650
  (`Prepare(step + 1); restartPending = true;`) and `PlayOnGUI_Postfix` line 515 (restarts as soon as no long event).
- What is wrong: during a test day the only cancel is the 10 s countdown. The settings-window "Stop the test" button
  (Mod.cs:1161) moves on to the next step and restarts the game. If the player loads their own save mid-step to get
  out, TestRunner stops "because the game was left", the test day prepares the next step and `Restart` kills the
  process while the player is in their own colony (no save prompt). Leaving to the main menu instead stalls silently
  (EntryOnGUI has `actedThisLaunch` already set) until the next launch.
- Fix: when a test-day test is stopped by the player (`why == "stopped by you"`) or because the game was left, offer
  "cancel the test day (restore settings)" vs "skip to the next step" instead of restarting; never call Restart while
  `Current.Game` is not the game the test loaded.
- Effort S, risk low.

## G14. Freezes test on the test base writes a real autosave into the player's Autosave-N rotation
- Severity bug-low, class safety, confidence high (check in IL: Autosaver.DoAutosave picks the oldest Autosave-N file).
- File Source/TestRunner.cs line 112: `else Add(300f, "autosave", () => LongEventHandler.QueueLongEvent(() => Find.Autosaver.DoAutosave(), ...));`
  and lines 94-101 (Arrivals: autosaves not held for 10 min at Superfast, so vanilla's day-based autosave or our
  AutosaveRealTime may also fire).
- What is wrong: ADR-0052 protected the player's Autosave-N files only for the end-game colony copy (`holdAutosave = true`
  and an ordinary save under a test name, line 109-110). The test-base Freezes run still calls `DoAutosave`, which
  overwrites the oldest of the player's real autosaves with the test colony. Autosave files are shared by all
  colonies.
- Fix: use the same pattern as the end-game path for every test: `holdAutosave = true` and time an ordinary
  `GameDataSaveLoader.SaveGame("BMP-savetest")`. (Ordering checked: TestRunner's Autosave_Prefix is Priority.First and
  AutosaveRealTime.Prefix respects `__runOriginal`, so holding works.)
- Effort S, risk none.

## G15. Small TestRunner / TestBase defects
- Severity bug-low, class tooling, confidence high.
- TestRunner.cs:250 and 263: in the battle repeat, `anchor` read from battle_setup.txt is not bounds-checked (only
  `center` is, line 276); a setup file from another map (manual flow) passes an out-of-bounds root to
  `CellFinder.RandomClosewalkCellNear` (check in IL whether it throws). Add `a0.InBounds(m)`.
- TestRunner.cs:72-130: `Start` has no try/catch after `running = k` (line 83); an exception in
  `MemoryWatch.TestStarted` or a step setup leaves `Running` true with half-built steps. Wrap and call Stop on error.
- TestRunner.cs:353: summary file name has minute resolution; two tests in the same minute overwrite.
- TestBase.cs:291 `private static bool ammoGiven;` is never reset, so after one Combat Extended build any later build
  in the same process reports "and ammunition" (line 285). Reset it at the start of `Build`.
- TestBase.cs:41-51 `Spawn` destroys plants and chunks under the footprint before `Free(r)` is checked, so a piece
  that is then skipped still clears the cells (cosmetic; the base is fixed per seed anyway).
- TestBase.cs:342-366 `FindSite` checks up to 61x61 sites x (1,936 + ~400) cells (~9 M `Buildable` calls) when no
  site is good; one-off during the build step, but an early `continue` once `structBad > bestStructBad` would cut it.

## G16. LookupCounter: cost model is a hot-cache best case; useless finalizer on hot lookups
- Severity perf-low / tooling, confidence medium.
- File Source/LookupCounter.cs:
  - `Calibrate` lines 150-164 times a tight loop over a 40-element list of freshly allocated Hediffs, 50,000 times:
    data hot in L1, perfect branch prediction, and possibly measured partly in tier-0 JIT code. The estimate
    `walked * nsPerEntry` (line 188) ignores the per-call cost (call, `hediffSet`/`genes` field loads, list header,
    cache misses on each Hediff object), which dominates when lists average 0.6-2.2 entries (ADR-0047 table). The
    ADR-0047 decision is probably still right (an index table would pay the call and miss costs too, so only the walk
    part could be saved), but "20x under the bar" overstates the margin; say "walk part only" in the CSV header or
    measure a cold-cache variant (walk real pawns' lists).
  - `Fin` line 86 (`=> __exception`) does nothing, but registering a finalizer (line 79) makes Harmony wrap each
    lookup (~1,900 calls/tick) in a try/catch frame. It exists only because `Stubs.Pair` builds pairs. Patch the
    prefix stub alone (a `Stubs.Single`/use `Pair` and pass only `p`), which also lowers the profiler's distortion of
    the Low TPS sessions.
  - `(r.totalCalls + r.calls) % 4096 == 1` (line 122) samples a stack trace with `new StackTrace(3, false)`: fine.
- Effort S, risk none.

## G17. bugcheck.py: what R1-R8 check, what they miss, and rules worth adding
- Severity cleanup, class tooling, confidence high (prototypes run in /tmp on the copy).
- What the rules check (lines 17-37, 91-162): R1 thing/map id used as a key (three regexes); R2 signed
  `now/TicksGame - x < y` without `(uint)`; R3 `object[] __args`; R4 bool prefix (named *_Prefix/Prefix) without
  `__runOriginal`; R5 `__originalMethod`; R6 static readonly collection `.Clear()` in the first 12 lines of a prefix
  with no "depth" text in the body; R7 `.GetHashCode()`; R8 static fields of game types (or one-level holder
  classes) not in GameReset.Fields.
- Drift and doc errors:
  - The docstring and CLAUDE.md say "rules R1-R7"; R8 exists.
  - **R3 is used as "empty catch" in 13 suppressions** that have nothing to do with `__args`: LookupCounter.cs:124, 146;
    MapGenProfiler.cs:286, 289, 348, 351; TestDay.cs:97, 281, 342, 506, 597, 599; WorldPawnTrims.cs:241. They
    suppress nothing (no rule flags empty catches) and mislead readers. Either add a real rule (R9 below) and move
    these to it, or remove the comments.
- False negatives found:
  - R1 only matches `TryGetValue|ContainsKey|Remove(` and indexer *assignment*. Missed: `.Add(`, `.Contains(`,
    `TryAdd`, indexer reads, composite keys. Examples: StarvingFoodScan.cs:184 `fromMate.Add(m.thingIDNumber);`
    (unflagged, unsuppressed; benign because the set is cleared on game change), WorkSkip.cs:34
    `((long)p.thingIDNumber << 20) | g.def.index` (key builder). The declaration regex covers only `Dictionary<int|long,`,
    not `HashSet<int>`.
  - R8 holder detection is one level (see G10: SlowPathLog.slow).
  - R4/R6 identify prefixes by name only; prefixes registered under other names exist (`Pre`, `PartPre`, `SavePre`,
    `Start`, `StartA`, `Reset`) though none currently returns bool. Parsing `prefix: new HarmonyMethod(typeof(X), nameof(Y))`
    would make it name-independent.
  - Comment stripping `line.split("//")[0]` would cut code after a `"://"` string literal (none in Source today).
- Proposed new rules (prototype counts on eb97726; prototypes in /tmp/gscripts, not committed):
  1. **R9 replacing prefix without exception containment**: a bool prefix that assigns `__result` and returns false
     with no `try` in its body. 22 hits: CameraFeatures.cs:167, CeFast.cs:177, ClusterIndex.cs:243, ColonyFast.cs:230,
     295, 387, ConnectivityFast.cs:95, FastSpawnedRemove.cs:51, PawnListReuse.cs:96, RefuelWake.cs:64,
     ReservationIndex.cs:180, 186, 192, 198, 204, 210, 224, 266, SectionSpread.cs:46, SmallFast.cs:244, WorkSkip.cs:101,
     WorldTrims.cs:112. (A broader "returns false, no try, no Guard" version gives 57 hits, too noisy.) This overlaps
     known item 5 but adds several not on that list (CeFast, ClusterIndex, ConnectivityFast, PawnListReuse,
     RefuelWake, SectionSpread, SmallFast.Comfy, WorkSkip.CanUse, WorldTrims.CheckSpawn, CameraFeatures). Each needs a
     review, not necessarily a try: an exception in our replacement propagates like a vanilla one would, the risk is
     an exception vanilla wouldn't throw, repeating every tick.
  2. **R10 LINQ / lambdas in patch bodies** (`.Where/.Select/.Any/.OrderBy/.ToList/.First/.Count/.Sum(` not preceded
     by `Math`): 11 hits, all on rare paths (GroupBar.cs:133-153 collapse branch, BillScan.cs:201 report,
     CeSuppression.cs:130 self-check, GcEvents.cs:103-104, TestDay.cs:93, 529). Worth having with `// bugcheck: ok R10`
     so new hot-path LINQ gets caught.
  3. **R11 id-keyed static cache must be cleared on game change**: every `static readonly (Concurrent)Dictionary/HashSet<int|long,...>`
     must be in GameReset.Fields or have a `.Clear()` on a line that checks the game/TickManager. Currently clean
     (all thing-id caches pass: SmallFast.comfy, StarvingFoodScan.emptyAt/fromMate/foundNear, TurretIdle.lastEmpty,
     WorkSkip.until/keyed, GroupBar.thresholds), so it is a guard for new code.
  4. **R12 `__state` across classes**: a `.Patch(` call whose prefix and postfix/finalizer come from different
     classes while both use `__state` (the v0.38.2 bug, Stubs.cs:36-38). 0 hits today; cheap to add.
  5. **R13 Log.Error/Warning/Message (not Once) inside a patch body**: 11 hits, mostly report paths (BillScan.cs:206,
     GatherProbe.cs:147 (capped by seenChains), MapGenProfiler, NearThings.cs:238/263 mirror vanilla's own warning,
     OverlayFast.cs:128, PawnPrewarm.cs:60, TestDay). Flags per-tick log spam risks.
- Effort S-M, risk none.

## G18. RateLog rows don't record all settings that change the counted rates
- Severity cleanup, class tooling, confidence high.
- File Source/RateLog.cs header line 28 and format lines 92-95 record `groundWeatherFactor, wildlifeLod, lodInterval`
  only. Rates it counts are also changed by `plantPct`/`thinExistingPlants` (wild plants, plants thinned),
  `plantBatch`, `skipFullSnow` (WinterTrims), `herdLod` (eggs/animal behaviour), `fastGroundVisits` (exact, but
  useful to confirm). A row that spans a settings change mixes both. Add those columns and reset the window when any
  of them changes (compare a settings tuple in MaybeWrite). RotateIfHeaderChanged already handles the new header.
- Also: `RateLog` stays installed after runtime off (G4) and is on the player's "suggested removals" list
  (spec/open.md:162).

## G19. gen_settings.py drops the second declaration on a line
- Severity bug-low, class tooling, confidence high (verified in the generated file).
- File Tools/gen_settings.py lines 13-19: `^\s*public (bool|int|float|string)\s+([^;]+);(.*)$` takes only up to the
  first `;`, so `public bool steadyFps = false; public int steadyFpsTarget = 30;` loses the second field. spec/settings.md
  shows type "?" and fresh-install "?" for `starvingScanMemoTicks`, `refuelWakeTicks`, `portraitLimitSeconds`,
  `steadyFpsTarget` (Mod.cs lines 109, 115, 169, 174). ADR-0010 relies on this table to keep fresh-install vs Scribe
  defaults straight.
- Fix: split each line on `;` first (outside parentheses), then parse every `public <type> ...` part.
- Effort S.

## G20. gen_patchmap.py: tests/probes counted as features
- Severity cleanup, class tooling, confidence high.
- File Tools/gen_patchmap.py lines 17-20 (`PROFILER_FILES`) lacks TestDay, TestRunner, GatherProbe, LookupCounter,
  GcEvents, TestBase. Result: false ⚠ "two speed-up features share a method" rows in spec/patchmap.md for
  `Autosaver.AutosaverTick` (AutosaveRealTime + TestRunner), `Game.FinalizeInit` (BigMapPathingMod + TestDay),
  `UIRoot_Entry.UIRootOnGUI`, `UIRoot_Play.UIRootOnGUI` (lines 22, 96, 376, 377 of patchmap.md), which dilute the
  "22 shared" count that overlaps.md must explain. GatherProbe's ClosestThing_Global validator wrapper and
  LookupCounter's lookup hooks appear only in the "resolved at run time" list (patchmap.md:532-535). Add a KNOWN
  entry for GatherProbe (`GenClosest.ClosestThing_Global`, prefix, profiler) and LookupCounter (the 11 lookup methods).

## G21. Tests/: no runner; 4 of 7 tests don't exercise the mod's code
- Severity cleanup, class tooling, confidence high.
- There is no project file, script or build.sh entry for Tests/ (grep finds none), so they can't be re-run
  reproducibly. gastest (GasScan), listtest (FastListRemove) and neartest (NearestOrder) link real mod code;
  **equivtest, conntest, spawntest and starvetest test transcriptions written inside the test**, so a regression in
  FastSearch.cs, ConnectivityFast.cs, FastSpawnedRemove.cs or StarvingFoodScan.cs would not be caught.
  equivtest also runs both modes through one body (Test.cs:56-104) with .NET's PriorityQueue, so it proves only that
  lazy reset equals Array.Clear for that transcription.
- Tests/listtest/Test.cs:33 `FastListRemove.RemoveSwap(L2, L2[0]); L.Remove(L2.Count>0?null!:null!);` removes one
  element from L2 only (the second call removes `null` from L, a no-op), so the timed lists differ by one element;
  harmless for timing, but the line is meaningless. Replace with a warm-up on a throwaway list.
- Suggest: Tools/run_tests.sh compiling each test with csc against the specific Source files (plus the small stubs, as
  listtest does), returning non-zero on mismatch, and running it in the release checklist next to bugcheck.

## G22. CSV/format consistency
- Severity cleanup, class tooling, confidence high on the code, low on culture (check in IL that RimWorld forces
  en-US culture at startup, `CultureInfoUtility.EnsureEnglish`).
- Column `gameTicks` means "ticks in this window" in profile_lookups.csv (LookupCounter.cs:180/190) and diag.csv /
  herds.csv / work_searches.csv / mods.csv (Diagnostics.cs:210-246), but the absolute game tick in mod_cost.csv
  (ModCost.cs:209-216). Rename the window one to `windowTicks`.
- LookupCounter writes `# session start ...` lines into the CSV body (line 181); naive CSV readers fail on them unless
  `comment='#'` is set. Use a separate column or file.
- ModCost.Write (lines 216, 218) quotes mod names and labels without escaping `"`; apply `.Replace("\"", "'")` as the
  other writers do.
- ModCost.Write and TestRunner.Mark use interpolation with the current culture (e.g. `{x:0.0}`, `{Elapsed:F1}`);
  others use InvariantCulture. Consistent `CultureInfo.InvariantCulture` removes the dependency.
- All header/field counts were checked and match (diag 24/24, herds 11/11, work 9/9, mods 5/5, rates 17/17,
  lookups 15/15, slow_paths 16/16, tests 6/6, mod_cost 8/8).

## G23. ModCost minor issues
- Severity perf-low / cleanup, class tooling, confidence medium-low.
- ModCost.cs:76-77: a patch method used on several targets is timed once and labelled with the first target only.
- ModCost.cs:52-59 `ModFor` scans every mod's assembly list per patch (O(patches x mods x assemblies)) during the
  few-second Enable; a `Dictionary<Assembly,int>` cache makes it O(1).
- Possible blind spot (low confidence, check): Harmony calls patch methods from its generated replacement method; if
  the JIT inlines a small patch method into that replacement, a detour of the patch method (ModCost patching it)
  does not affect the inlined copy, so the cheapest patches may be under-counted.
- Cost when off: verified none (`Frame_Postfix` and all stubs are removed by `UnpatchAll(Id)`), except G7/G8.

---

## Files fully read (line counts)
Source/ModCost.cs 222, LookupCounter.cs 224, RateLog.cs 114, PathHeatmap.cs 153, SlowPathLog.cs 135, GatherProbe.cs 287,
Diagnostics.cs 263, GameWatch.cs 195, TestBase.cs 368, TestRunner.cs 399, TestDay.cs 651; Tools/bugcheck.py 188,
gen_patchmap.py 158, gen_settings.py 47, dis.py 51, members.py 8, params.py 10, listtypes.py 13,
ModChecker/Program.cs 437, ModChecker.csproj 13; Tests/conntest/Test.cs 21, equivtest/Test.cs 191, gastest/Test.cs 33,
listtest/Test.cs 38, listtest/Stubs.cs 5, neartest/Test.cs 20, spawntest/T.cs 25, starvetest/Test.cs 17.
Also read for context: Stubs.cs, GameReset.cs, GcEvents.cs, AutosaveRealTime.cs, Patches.cs (path hooks), parts of
Mod.cs, Presets.cs, Stats.cs, FuelSearchFast.cs, StarvingFoodScan.cs, Rewrites.cs, SpeedTrims.cs, spec/rules.md,
ADR-0021, ADR-0047.

## Could not determine
- Whether Assembly-CSharp's assembly version changes per game build (G1 hinges on it; Type.FullName behaviour is certain).
- RimWorld 1.7 details: `TryRebuildDirtyRegionsAndRooms` re-entry guard (G9), `Rand.Seed` setter (G6), auto-pause on
  letters (G5), whether CellFinder throws on an out-of-bounds root (G15), whether RimWorld forces en-US culture (G22),
  whether 1.7's ClosestThing_Global or path data source updates run validators off the main thread.
- Whether any other mod in the player's list keys behaviour on the ClosestThing_Global validator's identity (G3 impact).
- The Tools/dis.py, members.py, params.py, listtypes.py scripts need the `dnfile`/`dncil` Python packages, which were
  not run here (they are small, read-only IL viewers; no defects worth reporting beyond having no usage docstring).

## Looked suspicious, concluded fine (no need to re-check)
- TestRunner's autosave hold vs AutosaveRealTime: TestRunner.Autosave_Prefix is Priority.First and returns false;
  AutosaveRealTime.Prefix starts with `if (!__runOriginal) return false;`, so held autosaves really are held.
- ModCost Pre/Fin depth bookkeeping: the 255-depth guard sets `__state = 0` and Fin skips on 0, finalizers always run,
  so depth stays balanced through exceptions; `[ThreadStatic]` stack + Interlocked totals are thread-safe.
- ModCost exactness: it only times; no Rand, no result changes. Excludes our own owners/assembly.
- GatherProbe's wrapper returns `v(t)` unchanged and restores `inner`/counters through nested searches (state saved in
  __state, restored in the finalizer and in TimedCheck's finally): results are exact; the issue is only identity (G3).
- RateLog: snow re-entry depth counter is correct; `__runOriginal` in postfixes is supported by Harmony 2.2+.
- PathHeatmap: BGR byte order gives the documented colours; BMP row padding and size fields are right; one capture per
  2 s with a racy but benign double-capture window; queue (ConcurrentQueue) is emptied by GameReset's reflective
  Clear; cell index `z * w + x` matches CellIndices.
- SlowPathLog.Note/PathHeatmap.Capture cost when off: one settings read per search; NoteRequests returns at once
  when `slowPathMs <= 0` (default 0).
- Diagnostics `work` keyed by thingIDNumber (suppressed R1): holds names/counters only, emptied every flush.
- Diagnostics guest test `p.IsPrisonerOfColony || p.guest != null && ...` has the intended precedence.
- TestRunner Rand use: every seeded block is PushState/PopState in try/finally; Battle restores speed in finally.
- TestDay settings/mod-list restore happens in a process that exits right after, so the in-memory test settings can't
  overwrite the restored file; quitting mid-step keeps the state file and resumes with a countdown.
- TestDay FinalizeInit pause + 8 s delay: no ticks run between load and test start (repeat battle starts from the saved tick).
- gen_patchmap.py and gen_settings.py outputs are current (re-run in a copy: no diff), apart from G19/G20 defects.
- bugcheck R11-style check (id-keyed static caches cleared on game change): all current thing-id caches pass.
- ModChecker: resource size read (`CorHeader.ResourcesDirectory RVA + offset`), generic TypeSpec decoding and the
  Steam library discovery are correct; it is unrelated to game performance (a few cosmetic issues only, e.g. the
  `found.Contains(p, ...)` check compares an unnormalised path to normalised ones, line 158).
