> Detail notes for area E of the Big Map Pathing v1.0.22 audit (eb97726), written by the area review.
> Main report: ../bmp-full-audit-2026-12-19.md. Items marked [re-checked] there were read again by the lead;
> the rest are as traced here. Game-code claims marked (check in IL) are unverified.

# Group E audit: drawing, interface, frame rate, GC and diagnostics (Big Map Pathing eb97726 = v1.0.22)

Scope: Source/DrawFast.cs, GroupBar.cs, UiTrims.cs, UiHooks.cs, ScreenTidy.cs, TextCache.cs, CameraFeatures.cs,
FrameCap.cs, SpeedReadout.cs, GcTuner.cs, GcEvents.cs, MemoryWatch.cs, Hitches.cs (every line read). I followed
calls into SpeedTrims.cs, Presets.cs, Mod.cs (Apply order, settings), Diagnostics.cs, Profiler.cs, Stats.cs,
Verify.cs, Guard.cs, GameReset.cs and spec/findings.md, ADR-0055.

Game code was not available. Everything said about RimWorld's own code is from memory of 1.4-1.6 and is marked
(check in IL).

The two things that matter most for the player's setup (steady FPS at 15/20/30, Maximum preset):
- **E1.** At 15 or 20 FPS, vanilla's limit of `2 x multiplier` ticks per frame caps TPS well below the speed's
  target. Speed 1 runs at half speed at 15 FPS.
- **E2, E3, E6.** The frame-rate controller over-corrects and can get stuck low. The "~4 ms outside the simulation"
  in the 16:50 run matches, almost exactly, the tick time that the controller did not hand out (arithmetic in E6).

---

## E1 - Steady FPS at 15/20 FPS: vanilla's per-frame tick cap (2 x multiplier) limits TPS far below target
- Severity: **bug-high**. Class: drawing / frame pacing. The feature claims "nothing in the simulation changes", but
  game speed does change.
- Location: FrameCap.cs (whole class; the transpiler at lines 44-59 changes only the 45 ms constant).
  SpeedTrims.cs line 15 states the cap: "Each frame it runs only as many ticks as real time has passed, at most 2x
  the multiplier."
- The problem. Vanilla TickManagerUpdate loops `while (realTimeToTickThrough > 0f && (float)num < tickRateMultiplier * 2f)`
  and then sets `realTimeToTickThrough = 0` if any is left, so time it didn't use is thrown away (check in IL; the
  mod's own SpeedTrims comment confirms the cap). At a fixed frame rate F, the most TPS possible is therefore
  `2 x multiplier x F`:

  | Speed | Target TPS | 15 FPS | 20 FPS | 30 FPS |
  |---|---|---|---|---|
  | 1 (1x) | 60 | **30** | **40** | 60 |
  | 2 (3x) | 180 | **90** | **120** | 180 |
  | 3, something happening (6x) | 360 | **180** | **240** | 360 |
  | 3, quiet (12x) | 720 | 360 | 480 | 720 |

  The player's colony runs 130-260 TPS at Speed 3. Whenever the game says something is happening (6x), 15 FPS
  hard-caps it at 180 TPS. The adaptive budget can't help, because the loop stops on the count, not on time. The
  "+20% at 15 FPS" estimate in ADR-0055 / CHANGELOG v1.0.14 doesn't account for this, and the ADR's "Nothing in the
  simulation changes; only the screen updates less often" is wrong at Speeds 1-2.
- The fix keeps the simulation exact. It only lets real time be consumed at the same rate vanilla allows at 60 FPS.
  The speed's target TPS still limits through realTimeToTickThrough.
- Suggested change:
  - In `FrameCap.Transpiler`, also replace the `ldc.r4 2.0` that multiplies `tickRateMultiplier` in the loop
    condition. Match it as an `ldc.r4 2` directly followed by `mul` and preceded by the load of the multiplier
    local. Replace it with `call FrameCap.TickCapFactor()`, which returns `On ? Math.Max(2f, 120f / Fps) : 2f`
    (8 at 15 FPS, 6 at 20, 4 at 30, 2 at 60).
  - Warn when it is not found exactly once, the same way as for the 45 ms constant.
  - Optional: count frames where `TicksThisFrame >= 2*mult` into speed.csv, so the cap shows when it binds.
- How to verify: at 15 FPS on Speed 1 with a light colony, speed.csv should show tps ~60 (today ~30) and
  ticksPerFrame ~4 (today exactly 2).
- Effort S. Risk low (only active while steady FPS is on).
- Confidence: medium-high. The loop shape is from 1.5 memory and the mod's own comment (check in IL).

## E2 - FrameCap controller: two-frame delay and mismatched signals (cuts twice for one overload)
- Severity: **bug-med**. Class: drawing / frame pacing. Refines known item 3.
- Location: FrameCap.cs, `Update_Postfix`, lines 105-120:
  `float dtMs = Time.unscaledDeltaTime * 1000f;` ... `bool usedAll = __instance.TicksThisFrame > 0 && tickMs >= BudgetMs - 0.5f;`
  `float late = dtMs - frameMs;` ...
  `if (late > 1.5f && late < 1000f) BudgetMs -= Math.Min(late * 0.5f, BudgetMs * 0.5f);`
- The problem:
  - At the postfix of frame N, `Time.unscaledDeltaTime` is the length of frame N-1 (start of N-1 to start of N).
    Frame N-1's ticks used the budget written at the postfix of frame N-2.
  - The cut written at N only affects frame N+1. Frame N already ran its ticks with the old, too-high budget, so
    it is usually late as well, and the postfix at N+1 cuts again.
  - Result: one overload costs two cuts, each up to 50%. That is up to 75% after a single real overload, followed
    by +0.5 ms per frame recovery.
  - The signals are also mismatched: `usedAll` and `tickMs` describe frame N, while `late` describes frame N-1.
- Why it matters: it explains a budget that saws up and down (see E3 and E6). Every cut is time taken from ticks
  at a fixed frame length.
- The fix keeps results exact (only frame pacing changes).
- Suggested change:
  - Keep the previous frame's `tickMs` and budget, and judge frame N-1 with its own numbers.
  - On a late frame, set `BudgetMs = Math.Min(BudgetMs, prevTickMs - late * k)` instead of subtracting from the
    current value. A second late report for a frame that still ran on the old budget then can't cut again.
  - Grow only when frame N-1 was on time AND frame N-1's ticks used all of their time.
  - Cap a single cut, for example at 25% or at `late`, whichever is smaller.
- How to verify: log BudgetMs per frame (or its min/mean/max per 5 s) to speed.csv, before and after. The sawtooth
  amplitude should drop and mean sim ms per frame should rise at the same FPS.
- Effort S-M. Risk low.
- Confidence: high on the timing alignment (Unity's deltaTime semantics). Medium on how much it costs in practice.

## E3 - FrameCap dead band (0.5 to 1.5 ms late) plus limiter or vsync jitter: the budget may never recover
- Severity: **bug-med**. Class: drawing / frame pacing.
- Location: FrameCap.cs lines 118-119 (`late > 1.5f` cuts; growth only if `late <= 0.5f && usedAll`), and line 131
  (`if (!Waylith && QualitySettings.vSyncCount != 0) QualitySettings.vSyncCount = 0;`).
- The problem has two parts:
  1. With `Application.targetFrameRate`, Unity's limiter commonly wakes 0.5-1.5 ms late (sleep granularity, OS
     timer resolution). If typical on-time frames measure `late` between 0.5 and 1.5, the budget never grows again
     after a cut (E2). It stays at whatever lower value the last hitch, GC pause or autosave left. Ticks then get
     less than the frame could give, and the difference shows up as "time outside the simulation" (E6).
  2. On Waylith the code deliberately leaves vsync alone. If vsync is effectively on there (could not determine),
     frame times snap to multiples of the refresh period. At 60 Hz with a 30 FPS cap, a 34 ms frame becomes 50 ms,
     so `late` = 16.7 and the budget is cut by about 8 ms. An average FPS of ~27 (what the 15:54/16:50 numbers
     imply, see E6) is what a mix of 33.3 ms and 50 ms frames looks like.
- The fix keeps results exact.
- Suggested change:
  - Remove the dead band: grow when `late <= 1.5f` (or use a smoothed late, for example an EMA over 8 frames,
    against a 1 ms threshold).
  - Cut only when the smoothed late is above the threshold, or when two frames in a row are late.
  - Log once per session `QualitySettings.vSyncCount`, `Application.targetFrameRate` as read back, and
    `Screen.currentResolution.refreshRate`.
  - In speed.csv, add a histogram of `late` (on time / 0.5-1.5 / over 1.5 / over 8 ms counts) and mean BudgetMs.
- How to verify: the late histogram tells immediately whether frames mostly land in the dead band, or at one-vblank
  steps (vsync quantization).
- Effort S. Risk low.
- Confidence: medium. The mechanism is certain. Whether the player's frames sit in the band is unmeasured.

## E4 - Tick budget is compared in whole milliseconds and checked only after each (~4.4 ms) tick, so frames overshoot
- Severity: **perf-med**. Class: drawing / frame pacing.
- Location: FrameCap.cs lines 44-59. The transpiler replaces only the constant in vanilla's
  `(float)clock.ElapsedMilliseconds > 45.454544f` (check in IL).
- The problem:
  - `ElapsedMilliseconds` is truncated to an integer, so the effective budget is `floor(BudgetMs) + 1`. The +0.5 ms
    growth steps only matter when they cross an integer.
  - The check runs after a whole tick. On the player's colony one tick is 4.4-4.7 ms (findings, 2026-12-19), so
    frames overshoot the budget by about half a tick (~2.2 ms) on average and up to a full tick.
  - Those overshoots are exactly what makes frames "late" by more than 1.5 ms, which triggers E2's cuts. The
    controller is steering a quantity it can only move in ~4.5 ms steps.
- The fix keeps results exact (only the number of ticks in a frame changes).
- Suggested change:
  - Replace the comparison with a call, for example `FrameCap.ShouldStop(Stopwatch clock)`. It returns
    `clock.Elapsed.TotalMilliseconds + avgTickMs > Budget()` while steady FPS is on: don't start a tick that won't
    finish in time. `avgTickMs` is an EMA fed from SpeedTrims.Tick_Finalizer, which already measures every tick.
  - Keep vanilla's `> 45.45` behaviour when off.
  - Transpiler: match `callvirt Stopwatch.get_ElapsedMilliseconds; conv.r4; ldc.r4 45.45; ble/bgt` and replace the
    group.
  - The first tick of a frame always runs, because the check is after the tick, as in vanilla.
- How to verify: the standard deviation of frame time and the late histogram (E3) should shrink, and mean BudgetMs
  should settle higher.
- Effort M. Risk low-medium (transpiler shape).
- Confidence: high on truncation and overshoot. Medium on the size of the gain.

## E5 - FrameCap adapts (cuts) on frames that ran no ticks: paused, world map, heavy windows
- Severity: **bug-low** (TPS loss for a few seconds after every unpause or menu). Class: drawing / frame pacing.
- Location: FrameCap.cs lines 118-120. The cut branch has no `TicksThisFrame > 0` condition.
- The problem: while paused, or on frames where a heavy window or the world view makes the frame late, `late > 1.5`
  keeps cutting BudgetMs (down to the 1 ms floor). Growth needs `usedAll`, which needs ticks, so the budget can't
  grow back while paused. After unpausing it recovers at 0.5 ms per frame: 1 to 30 ms takes ~58 frames, about 4 s
  at 15 FPS, with low TPS meanwhile.
- If instead `TicksThisFrame` is not reset while paused (check in IL), `usedAll` could read a stale count. Vanilla's
  `clock` is not reset while paused, so `tickMs` grows huge and the budget would climb to the full frame during the
  pause, then get cut hard on unpause. Either way the fix is the same.
- The fix keeps results exact.
- Suggested change: `if (__instance.TicksThisFrame == 0 || __instance.Paused) return;` before adapting. Keep
  Enforce() and TrackCamera().
- How to verify: pause 10 s with a heavy UI open, unpause, and watch the speed readout's "ticks get X ms" line.
- Effort S. Risk none.
- Confidence: high.

## E6 - The unexplained ~4 ms/frame "outside the simulation" (16:50 run) fits the controller handing out less tick time; instrumentation to settle it
- Severity: **tooling** (analysis plus suggested measurement). Class: tooling.
- Location: SpeedTrims.cs line 103, `otherMsPerFrame = (wall*1000 - simMs) / frames`. FrameCap's budget is not
  logged anywhere.
- Evidence (findings.md, 2026-12-19, 15:54 vs 16:50, session 2): TPS 150 -> 130, sim 4.66 -> 4.40 ms/tick, other
  11.3 -> 15.6 ms/frame, drawing and interface flat or lower.
  - Sim per second: 150 x 4.66 = 699 ms, then 130 x 4.40 = 572 ms.
  - Implied FPS: (1000-699)/11.3 = 26.6 and (1000-572)/15.6 = 27.4, so the frame rate was the same, about 27, with
    frames of about 37 ms.
  - Sim per frame: 699/26.6 = 26.3 ms, then 572/27.4 = 20.9 ms. That is 5.4 ms less sim in a frame of the same
    length, and the frame's "other" went up by 4.3 ms.
  - So the extra "outside" time is the tick budget that FrameCap did not give out. TPS 130 is far below the 360
    target, so the loop was stopped by the budget, not by the target.
  - Two possibilities: (a) the budget sat lower because of E2, E3 or E5, with the difference spent waiting in the
    limiter or vsync; or (b) some real per-frame cost outside managed timers grew and the controller correctly gave
    ticks less. Candidates for (b) are render submit, GPU wait/present on Waylith, or GC pauses outside ticks.
  - Nothing in this group's code adds ~4 ms of work per frame: no per-frame allocation storms, no polling.
    MemoryWatch polls only during tests, and GcEvents parses events on its own thread.
- Suggested instrumentation (tooling only, no game change):
  1. Add `budgetMsMean`, `budgetMsMin` and `lateFramesPct` (late > 1.5) to speed.csv, gathered in
     FrameCap.Update_Postfix.
  2. Add a MonoBehaviour coroutine `yield return new WaitForEndOfFrame()` that stores a Stopwatch timestamp. At the
     next `Hitches.Frame_Prefix` (or FrameCap prefix), `afterRenderMs = now - endOfFrameTs` is limiter wait, vsync
     and present together, and `cpuFrameMs = endOfFrameTs - frameStart` is real work. Log both in speed.csv and
     show "waiting for the frame cap" in the speed readout.
  3. Log the vsync state and refresh rate (E3).
  With those, "other" splits into work and wait, and the 4 ms can be attributed. Effort M. Risk none (diagnostics).
- Confidence: high on the arithmetic. The cause, (a) or (b), is undetermined.

## E7 - Hitch catcher logs every frame when steady FPS is on (paused at 30 FPS with a 30 ms limit; any time at 15/20 FPS)
- Severity: **bug-med** (tooling). Its CSV fills with false hitches, and it costs a LINQ capture per frame.
  Class: tooling.
- Location: Hitches.cs, `Frame_Prefix`, line 72:
  `if ((maxTick * f0 >= limit || frameMs - simTicks * f0 >= limit) && lines.Count < 2000)`
- The problem:
  - `frameMs` runs from one TickManagerUpdate prefix to the next, so it includes the frame limiter's wait. With
    steady FPS, a frame lasts at least 1000/FPS, and "outside sim" = frame minus sim.
  - Presets (Presets.cs lines 162-175): Low FPS has hitchMs 50; Stutters, Bug hunt and Everything have 30.
  - Paused at 30 FPS: 33 ms outside sim is over 30, so every frame is captured (30 lines/s).
  - At 20 FPS with 30 ms: every frame where sim < 20 ms. At 15 FPS with 50 ms: every frame where sim < 16.7 ms.
  - Each capture runs `Capture()`: a LINQ sort over every profiler slot (lines 91-96), GroupBy over SlowThings and
    several string.Formats. The queue caps at 2000 lines per 5 s flush, so the cap is never reached, and every frame
    pays the capture cost plus disk writes. The profiling it is meant for gets polluted.
- Suggested change: work out the limiter's share. Simplest: when FrameCap is on, a non-tick hitch must also be late:
  `frameMs - simMs >= limit && frameMs - FrameCap.FrameMs >= limit * 0.5` (or `>= limit`). Better: subtract the
  measured after-render wait from E6 (2). Also skip non-tick hitches while `Find.TickManager.Paused` with steady FPS.
- How to verify: the Stutters preset with steady 30 FPS, paused 10 s, gives 0 lines (today ~300).
- Effort S. Risk none.
- Confidence: high.

## E8 - Alert check limit can stop quest alerts from ever updating (phase lock with vanilla's `frameCount % 20`)
- Severity: **bug-med** (a trim, Balanced/Maximum presets: alertCheckMs = 250). Class: trim.
- Location: UiTrims.cs, `UiTrims.Alerts_Prefix`, lines 29-38:
  `if (lastAlertCheck >= 0f && now >= lastAlertCheck && now - lastAlertCheck < ms / 1000f) { AlertBatchesSkipped++; KeepActiveAlive(__instance); return false; }`
- The problem:
  - Vanilla AlertsReadoutUpdate also checks quest-part alerts (`QuestPartActivable.CachedAlert`), but only on
    frames where `Time.frameCount % 20 == 0` (check in IL; present in 1.3-1.5).
  - The trim lets the whole method run only once per 250 ms of real time. With steady FPS the frame time is
    constant, so the allowed frames are equally spaced in frame numbers:
    - 15 FPS: every 4th frame.
    - 20 FPS: every 5th frame.
    - 30 FPS: every 8th frame (266 ms).
  - Every 4th frame lands on a multiple of 20 only if the phase is 0 mod 4. For 3 of 4 phases it never does, and the
    same holds for 5 and 8. So quest alerts (shuttle leaving, guests departing, quest deadlines) can stay stale or
    never appear, for as long as the frame rate holds steady. That is exactly what FrameCap makes it do.
  - Without steady FPS, jitter breaks the lock but still delays these alerts by ~20x.
- The fix makes the trim match its own description ("the order and the batches are vanilla's").
- Suggested change: don't skip when `Time.frameCount % 20 == 0`, i.e. let vanilla run on those frames too (one extra
  batch every 20 frames). Or run vanilla's quest-alert loop from the prefix on such frames.
- How to verify: a quest with a timed shuttle, Balanced preset and steady 20 FPS. The alert should appear within a
  second.
- Effort S. Risk none.
- Confidence: medium. The mechanism is certain. The `% 20` quest block in 1.7 needs an IL check.

## E9 - TextCache prefixes allocate a closure on every Text.CalcSize / CalcHeight call
- Severity: **perf-low**. Class: exact.
- Location: TextCache.cs, `CalcSize_Prefix` lines 45-64. Line 56:
  `Vector2 vanilla = Verify.AsVanilla(() => Text.CalcSize(text));`
  Same in `CalcHeight_Prefix` lines 73-92, line 84: `Verify.AsVanilla(() => Text.CalcHeight(text, width))`.
- The problem: the lambdas capture parameters (`text`, `width`). The C# compiler creates the closure object at
  method entry, not inside the rarely taken `Verify.Sample()` branch. So every call through the prefix allocates
  about 24-32 bytes: hits, misses, and calls with the cache switched off (`guiTextCache` false still enters the
  method).
  - CalcSize runs for every map label (GenMapUI.DrawThingLabel / DrawPawnLabel), colonist bar names, tooltips and
    Listing labels (check in IL). That is hundreds to a few thousand calls per frame, so roughly 0.3-2 MB/s of
    garbage at 15-30 FPS.
  - Small next to the colony's 45-130 MB/s, but free to remove.
- Exact: yes.
- Suggested change: move the verify code into a separate non-inlined static method, for example
  `static void VerifySize(string text, Vector2 fast)`, which builds the lambda. The prefix then captures nothing.
- How to verify: allocation profiler / Diagnostics alloc per frame with labels on screen.
- Effort S. Risk none.
- Confidence: high.

## E10 - GcTuner "Undo" can put back an old game version's runtimeconfig after a game update
- Severity: **bug-low** (safety: it writes into the game folder). Class: safety.
- Location: GcTuner.cs:
  - `Apply`, line 155: `if (!File.Exists(BackupPath)) File.Copy(p, BackupPath);`
  - `Revert`, lines 174-176: `if (b.Length > 0 && !b.Contains(Key) && !b.Contains(Key2)) File.Copy(BackupPath, p, true);`
- The problem, step by step:
  1. Apply on game version X takes backup B(X).
  2. A game update replaces RimWorld.runtimeconfig.json with version Y's file (findings 2026-12-16: the update did
     exactly that).
  3. The player presses Apply again. The backup exists, so it is not refreshed, and B(X) stays.
  4. Undo copies B(X) over version Y's file.
  If the update changed anything in that file (framework version, probing paths, Waylith options), the game may not
  start.
- Also: if `configProperties` is `{}`, Apply produces a trailing comma. JsonDocument.Parse fails, so it safely
  reports an error, but tuning can't be applied on such a file.
- Suggested change:
  - On Apply, when the current file contains neither key (a fresh original), overwrite the backup.
  - Or make Revert always remove the two inserted lines (the fallback path at lines 179-180) and keep the backup only
    for emergencies.
  - Insert without the trailing comma when the object is empty.
- How to verify: simulate by editing the file between Apply runs.
- Effort S. Risk low.
- Confidence: high.

## E11 - GcTuner.DrawSettings reads the runtimeconfig from disk 2-3 times per GUI event while the tab is open
- Severity: **perf-low**. Class: tooling.
- Location: GcTuner.cs `DrawSettings` lines 107-134:
  - `InFile()` at line 111 (File.ReadAllText).
  - `ActiveGen0()` at line 112 (GC.GetConfigurationVariables() builds a new dictionary).
  - `AnyInFile()` at line 119 (another read).
- The problem: the mod settings window draws on every OnGUI event (Layout, Repaint, mouse events), so that is
  several file reads plus dictionary builds per frame while the Tools tab is visible. It can make the settings
  window stutter on slow disks.
- Suggested change: cache the three results for about 1 s, or until Apply or Revert runs.
- Effort S. Risk none.
- Confidence: high.

## E12 - GcEvents keeps the runtime GC event stream on for the whole session once Diagnostics was on at startup
- Severity: **perf-low**. Class: tooling.
- Location: GcEvents.cs. `Start` (lines 40-52) creates the EventListener. `OnEventSourceCreated` (lines 54-58)
  enables keyword 0x1 at Informational. `OnEventWritten` line 64 only returns early:
  `if (!BigMapPathingMod.Settings.profileDiag) return;`
- The problem: turning Diagnostics off in the settings doesn't stop the stream. The runtime still emits every
  Informational GC event (GCStart/End, SuspendEE/RestartEE, HeapStats, GlobalHeapHistory, PerHeapHistory, MarkWithType
  and others; roughly 10-20 per GC, at 4-20 GCs/s). Each is decoded on the dispatcher thread and allocated as
  EventWrittenEventArgs with a boxed payload. It is mostly background-thread CPU plus a little garbage, not main
  thread time, so this is not the 4 ms.
- Suggested change: when profileDiag turns off, call `instance.DisableEvents(source)` (keep the source from
  OnEventSourceCreated) or `instance.Dispose(); instance = null;`. Re-enable when it turns on.
- Effort S. Risk low.
- Confidence: high on behaviour. The cost is small.

## E13 - PortraitThrottle.Flash_Postfix silently does nothing if the portrait cache isn't a Dictionary of Dictionaries
- Severity: **bug-low** (a red tint can stay on portraits after a fight). Class: trim / drawing.
- Location: UiTrims.cs, `PortraitThrottle.Flash_Postfix`, lines 209-221. Line 214:
  `if (cacheField.GetValue(null) is not System.Collections.IDictionary outer) return;`
- The problem: in 1.4/1.5, `PortraitsCache.cachedPortraits` was (from memory) a `List<CachedPortraitsWithParams>`
  whose elements hold a `Dictionary<Pawn, CachedPortrait>` (check in IL for 1.7). If 1.7 is the same:
  - The outer `is not IDictionary` test returns at once and `flashing` never fills.
  - The "one more redraw when the flash is over" (lines 197-205) never happens.
  - Flash redraws are throttled to 4 per second, so a portrait's last redraw can be up to 250 ms before the flash
    ends, and it keeps a red tint until something else dirties it.
  - Nothing is logged, so this would go unnoticed.
- Suggested change: make the walk robust. Accept `IDictionary` or `IEnumerable` as the outer value; for each element,
  find the inner `IDictionary` by field type through reflection, once. `Log.WarningOnce` if no Pawn keys are found
  while `isAnimated` would be true for some selected pawn. Simpler alternative: in `Flash_Prefix`, when allowed,
  remember `PawnsFinder` colonists for which `isAnimated` is true (the colonist bar population is small).
- Effort S. Risk low.
- Confidence: low on the 1.7 field shape. High that a shape mismatch would be silent.

## E14 - Colonist bar groups remove grouped colonists from the bar's entries: next/previous colonist and other users of the entry list skip them
- Severity: **bug-low** (UI option, off by default). Class: drawing.
- Location: GroupBar.cs, `Recache_Postfix`, lines 157-158: `entries.Clear(); entries.AddRange(kept);`
- The problem: grouped colonists are drawn in the group boxes, but they are no longer in `cachedEntries`. Vanilla
  code that walks the bar's entries doesn't see them. Examples: `ColonistBar.GetColonistsInOrder()`, used by
  `ThingSelectionUtility.SelectNextColonist / SelectPreviousColonist` (the next/previous colonist keys), and
  `ColonistBar.Entries` users in other mods (check in IL). With groups on, those keys cycle only through ungrouped
  colonists.
- Suggested change: postfix `ColonistBar.GetColonistsInOrder` to append the box pawns in group order. Or document
  it on the option.
- Effort S. Risk low.
- Confidence: medium (the 1.7 caller list is unchecked).

## E15 - GroupBar per-frame costs (refines known item 6; context: grouped bar postfix 0.2-0.5 ms)
- Severity: **perf-low**. Class: drawing.
- Location: GroupBar.cs:
  - `OnGUI_Postfix` lines 405-457 (already Repaint-only, line 407).
  - `DrawMini` lines 459-486.
  - `DrawWeapon` lines 488-497.
  - `Title` line 230.
- Already measured: nearly all of DrawMini's 0.30 ms was PortraitsCache.RenderPortrait from damage flashes
  (findings 2026-12-16). v1.0.16's flash throttle addresses that, if E13 is not a problem.
- What is left per mini, per Repaint, ~17 minis:
  - `Widgets.BeginGroup` / `EndGroup` (GUI clip push and pop, native).
  - `Widgets.ThingIcon` for the weapon. Graphic and material lookups per call (check in IL).
  - `Find.Selector.IsSelected` (a linear scan of the selection).
  - Two `DrawBoxSolid` calls.
  - `Title(b)` allocates a new string every frame for collapsed groups (`$"{b.group.name} (+{b.pawns.Count - 1})"`).
- Suggested change:
  - Cache `Title` per box at Layout.
  - Draw the portrait with `GUI.DrawTextureWithTexCoords(r, tex, uvRect)` (clip by UVs) instead of BeginGroup/EndGroup.
  - Cache each mini's weapon texture, color and scale (`Widgets.GetIconFor` result) for ~0.5 s, keyed by the weapon
    Thing.
  - Expected saving: maybe 0.05-0.1 ms per frame. The big win (known item 6: render the whole bar to a RenderTexture
    and redraw it only on change) is a separate design.
- Exact: yes (UI only). Effort S-M. Risk low.
- Confidence: medium (unmeasured split).

## E16 - Small GroupBar cleanups
- Severity: **cleanup**. Class: drawing.
- Line 503-512, `MinorThreshold`: the cache lasts 60 *frames* (`f - c.frame < 60`). The comment at lines 500-502 says
  "read once a second", but at the player's 15 FPS it is 4 s. Use `Time.realtimeSinceStartup` and 1 s if the
  comment is the intent.
- Line 99: `collapsedRows.Clear();` repeats line 92.
- Line 133: `collapsedRows.Sum(c => c.hidden)` is always 0, because collapsedRows was just cleared. Dead term.
- Confidence: high.

## E17 - DrawFast.Update_Prefix: global layer block never clears `globalDirtyFlags` (verify against vanilla)
- Severity: **bug-low if vanilla clears it** (global layers would be regenerated every frame after the first
  change). Class: exact / drawing.
- Location: DrawFast.cs lines 121-131:
  `if (globalFlagsRef!(__instance) != 0uL) { ulong flags = ...; for (...) { layer.Dirty = layer.Dirty || (flags & layer.relevantChangeTypes) != 0; if (layer.Dirty) layer.Regenerate(); } }`
- The problem: the comment says "exactly as the game does it", but nothing in the mod resets `globalDirtyFlags`. If
  vanilla 1.7's MapMeshDrawerUpdate_First sets `globalDirtyFlags = 0` after this loop, the prefix leaves the flags
  set (check in IL). Every later frame would then mark and regenerate the matching global layers again, which is
  expensive and invisible. The GScan self-check only checks unchanged sections, not the global block, so it would
  not catch this.
- Suggested change: compare with the IL. If vanilla clears the flags, add `globalFlagsRef(__instance) = 0uL;` after
  the loop. Either way, add the global block to the Guard check: on a Due frame, compare the flags against an
  expected value.
- Effort S. Risk none.
- Confidence: low. I couldn't read the 1.7 method. It may well be that the flags are cleared elsewhere.

## E18 - DrawFast walks all ~4,000 sections twice per frame just to find the dirty ones
- Severity: **perf-low**. Class: exact / drawing.
- Location: DrawFast.cs, `Update_Prefix`, lines 137-153 (first pass) and 154-165 (second pass when nothing visible
  was updated, which is the common case).
- What could be faster: 2 x 4,000 Section objects are dereferenced per frame only to read `dirtyFlags`. That is
  probably 30-80 µs on a 1000x1000 map.
  - A postfix on `MapDrawer.MapMeshDirty(IntVec3, ulong...)` (where flags are set; check in IL) could put the section
    into a per-map dirty set, making both passes O(dirty).
  - The order must stay vanilla's (x outer, z inner, first dirty section in the second pass): sort the set, or keep a
    bitset over section indices and scan it.
  - Keep the full walk on Guard.Due frames.
- Exact: yes, if the order is kept. Effort M. Risk medium (missed dirtiers; the Guard full walk covers that).
- Confidence: medium. Low value; listed for completeness.

## E19 - SpeedReadout window polls `Input.GetMouseButton(0)`, which may not work on Waylith
- Severity: **bug-low**. Class: tooling.
- Location: SpeedReadout.cs, `ReadoutWindow.DoWindowContents`, line 211:
  `if ((windowRect.position - saved).sqrMagnitude > 0.25f && !Input.GetMouseButton(0))`
- The problem: ScreenTidy (lines 62-76) records that polled key state may not work on this engine and wraps
  `Input.GetKey` in try/catch. Here there is no guard:
  - If the call throws, the window's contents fail on every frame after a drag. The labels after it are not drawn.
  - If it always returns false, `st.Write()` (settings written to disk) runs on every frame while dragging.
- Suggested change: use the GUI event instead, for example `Event.current.rawType == EventType.MouseUp`, or save in
  `Window.PostClose` or `Notify_ResolutionChanged`; or wrap the call in try/catch and fall back to the event.
- Effort S. Risk none.
- Confidence: low-medium (Waylith's Input support is unknown).

## E20 - CameraFeatures.Update_Prefix runs on every OnGUI event as well as every Update
- Severity: **perf-low**. Class: drawing.
- Location: CameraFeatures.cs lines 50-51 patch both `CameraDriver.Update` and `CameraDriverOnGUI` with
  `Update_Prefix` (lines 131-158).
- The problem: each call does 3 dictionary lookups, a FloatRange compare, two field writes and the pan-speed maths.
  CameraDriverOnGUI runs once per GUI event (several per frame). That is cheap (microseconds) but redundant.
- Suggested change: in the OnGUI pass, return right after the stand-aside check unless
  `Event.current.type == EventType.ScrollWheel` (zoom input is what needs the widened range), or cache "range already
  written for this cfg this frame".
- Exact: yes. Effort S. Risk low (keep the stand-aside detection in Update).
- Confidence: medium.

---

## Could not determine
- **Vanilla 1.7 MapMeshDrawerUpdate_First.** Does the first loop cover all sections or only visible ones? Is the
  second loop's call identical, `TryUpdate(view)`? Does anything clear `globalDirtyFlags` (E17)? DrawFast's
  Update_Prefix calls `s.TryUpdate(view)` in both loops with the same argument. If vanilla's second loop uses a
  different argument or method, the "exact" claim breaks for dirty off-screen sections. The GScan self-check
  (lines 141-149) only verifies unchanged sections, so it would not detect that. Findings line 330 says the loop
  order was checked; please also confirm the argument.
- **Waylith:** whether `QualitySettings.vSyncCount` is effectively on, whether `Application.targetFrameRate` is
  honoured, and how its limiter waits (E3, E6).
- **TickManager.TicksThisFrame:** reset while paused or not (E5); and whether vanilla PostTickVisuals runs anything
  when `TicksThisFrame == 0`. DrawFast.Visuals_Prefix line 420 returns false (skips the original) in that case.
- **PortraitsCache.cachedPortraits:** its type in 1.7 (E13).
- **The alert quest block:** whether `Time.frameCount % 20` still exists in 1.7 AlertsReadoutUpdate (E8).
- **CameraDriver.config:** whether a new `CameraMapConfig_Normal` instance is created per map switch. If so,
  `vanillaRange`, `vanillaMoveScale` and `lastWritten` in CameraFeatures grow by one entry per switch. These are not
  in GameReset. A tiny leak only.
- **Pawn markers:** whether `DynamicDrawManager.PreDrawVisibleThings` (parallel pre-draw) runs inside
  `DrawDynamicThings` (after `Draw_Prefix` sets `MarkersNow`) or before it. If before, crossing the marker zoom skips
  the pre-draw phase for one frame but not the draw phase (or the reverse): a one-frame stale pawn pose. Cosmetic.

## Looks suspicious, concluded fine
- **FrameCap.Transpiler** keeps labels (`MoveLabelsFrom`) and warns when the constant isn't found exactly once.
  `Patched` is recomputed whenever Harmony re-runs the transpilers. Fine.
- **FrameCap.Restore()** runs every frame while off, but returns at once unless a saved value exists. The menu
  postfix restores the player's settings. `BudgetMs` resets to half a frame per session. Fine.
- **Budget()** is called once per tick inside the loop: two static reads and a settings read. Negligible.
- **Hitches.Frame_Prefix with hitchMs = 0:** one GetTimestamp plus `SlowThings.Clear()` per frame. Negligible. With it
  on, the per-frame slot loop (`prev[i] = slots[i].Total`) is O(slots) pointer reads, ~10-20 µs with the Everything
  preset. Acceptable for a profiler.
- **MemoryWatch.OnFirstChance:** a single type test on every first-chance exception, re-entry guard, records each
  exception once (ConditionalWeakTable). Its file I/O only runs on OOM. `TestFrame` only during tests. No per-frame
  cost.
- **GcEvents.Collect_Prefix** captures a StackTrace before the `callersSeen` check, but only while profileDiag is on,
  and GC.Collect is itself far more expensive. Fine.
- **TextCache Key** includes style reference, font, size and wrap. CalcSize does not depend on anchor. Width is part
  of the CalcHeight key. Font swaps change the font reference or size. Verify samples compare with vanilla. Exact.
  Clearing the whole cache at 40,000 entries is fine.
- **GroupBar draws on Repaint only** (line 407). The prefix does real work only on mouse events; Layout events just
  return after cheap checks. The Layout() maths runs only after a recache or a settings change.
  `MinorThreshold`'s cache is emptied by GameReset and capped at 512.
- **GroupBar.Recache_Postfix** runs CalculateDrawLocs a second time after vanilla's, but only on bar recaches (rare).
  The renumbered `group` values stay consistent with vanilla's Reorder, which filters cachedEntries by group.
- **ScreenTidy** prefixes are on DrawGUIOverlay methods, which are only called in the Repaint label pass.
  `ReadoutSimple_Prefix` reproduces vanilla's DoReadoutSimple loop (rows, scroll culling, lastDrawnHeight).
  `Refresh()` is cached per frame.
- **UiTrims.KeepActiveAlive** reproduces vanilla's per-frame `AlertActiveUpdate` loop, including the error handling.
  It runs it even in vanilla's early-return cases (TicksGame < 600, storyteller disables alerts), but activeAlerts is
  empty then.
- **FloatMenuLimit** transpiler: replaces `frameCount; ldc.i4.4; rem` with `ldarg.0; call Remainder; nop`, labels
  stay, and it stands aside if foreign patches exist. The ConditionalWeakTable lambda captures nothing.
- **PortraitThrottle.SetDirty_Prefix / Update_Postfix:** real-time based, newest look released, `ForgetOldGame` clears
  per game, everything listed in GameReset.
- **DrawFast.DrawMesh_Prefix** index maths with negative minX: integer division truncates toward 0, and `Math.Max(0, ...)`
  clamps. The reach recompute every 120 frames plus `NoteUpdated` keeps the margin conservative. `CheckSkipped`
  self-check covers the rest.
- **CameraFeatures** saves only vanilla zoom (Expose / RememberedCameraPos prefix with finalizer restore). The stand-
  aside check puts back only the range we wrote. Materials are made once per colour (about 14). The circle texture
  is made once on the main thread.
- **SpeedReadout** timers are installed only while it is on. The `ms` local function captures through a struct, so
  no allocation. Window bookkeeping is one `IsOpen` scan per GUI event.
- **UiHooks.Sync** loops 9 options, and Harmony work happens only on change. Failures are not retried every frame.
- **GcTuner.Apply** validates the result with JsonDocument before writing, and makes a backup once.

## Files fully read (line counts at eb97726)
DrawFast.cs 465, GroupBar.cs 709, UiTrims.cs 363, UiHooks.cs 78, ScreenTidy.cs 205, TextCache.cs 104,
CameraFeatures.cs 323, FrameCap.cs 147, SpeedReadout.cs 228, GcTuner.cs 210, GcEvents.cs 131, MemoryWatch.cs 136,
Hitches.cs 136 (total 3,235). Also read in part: SpeedTrims.cs (all), Presets.cs 60-180, Mod.cs 440-500,
Diagnostics.cs 25-60 and 100-160, Profiler.cs 23-43, Stats.cs 82-95, Verify.cs 24-50, Guard.cs 56-62,
GameReset.cs (grep), spec/findings.md (frame and interface entries), ADR-0055.
