# Big Map Pathing v1.0.22: full code audit for bugs and speed-ups

Written 2026-12-19 for the coding session that will fix or improve Big Map Pathing. Review only: nothing was changed,
built, committed or pushed.

- Code: GitHub Zorelnam/BigMapPathing at **eb97726** (v1.0.22). Every line number below is at that commit.
- The DLL the player sent is **byte-identical** to `1.7/Assemblies/BigMapPathing.dll` at eb97726 (same SHA-256), so
  the source is exactly what runs in the game.
- Detail notes for every item, by area, are in the folder `bmp-full-audit-2026-12-19/` next to this file
  (`area-A` ... `area-G`). Item IDs (A1, B3, C1-1, ...) are the same in both places.

## 0. How this was done, and its limits

- **Coverage:** all 114 files in `Source/` (~24.6k lines), `Tests/`, `Tools/` (bugcheck.py, generators, ModChecker)
  were read line by line, split into seven areas (A infrastructure, B pathing and map, C1 work searches, C2 colony
  speed-ups, D nature/world/compat, E drawing/frame rate, F profilers, G tools/tests/diagnostics). The lead then
  re-read the code for the most important items; those are marked **[re-checked]** below.
- **Context used:** spec/ (rules, ADRs 0001-0061, features, findings, open, patchmap, overlaps), CHANGELOG, the
  claude.ai project notes (colony runs 12-15 to 12-19), the earlier Kaj review
  (`code-review-bmp-vs-kaj-2026-12-19.md`, 18 items) and the Kaj comparison.
- **Tools run** (from a copy of the repo): `python3 Tools/bugcheck.py` → "no findings". `gen_patchmap.py` and
  `gen_settings.py` reproduce the committed spec files exactly.
- **Not available here: the game's own code** (Assembly-CSharp 1.7, CE, VGE, Harmony source). Every statement about
  what the game does is marked **(check in IL)** and must be confirmed against the decompile on D: before building.
  Some items depend entirely on such a check; their confidence says so.
- **Not measured:** no game, no profiler runs. Costs come from the player's runs in spec/findings.md where they exist;
  everything else is an estimate and says so.
- **Classes:** exact (same results as the game), trim (changes simulation detail, labelled, off by default),
  drawing (screen only), tooling (profilers, tests, logs), safety (error handling, compatibility, stand-aside).

## 1. Corrections to the earlier review (code-review-bmp-vs-kaj, 18 items)

| Earlier item | Verdict now | Why |
|---|---|---|
| #1 WorkSkip: producing giver remembered as "found nothing" | **Mostly not a bug. Downgrade to bug-low.** [re-checked] | spec/findings.md lines 307-310 record the 1.7 IL: `TryIssueJobPackage` makes the job right after each giver's scan, *inside the loop*, so the giver that produced the job **is** the last one evaluated, also when givers share `priorityInType`. Only the logged "yielded no actual job" error path breaks it. Keep the cheap hardening (C1-6): also skip `__result.Job?.workGiverDef`, add a finalizer that clears `searchingPawn`. |
| #3 FrameCap budget | **Confirmed and much extended** (E1-E7) | The controller reacts two frames late, has a dead band, cuts on paused frames and steers in ~4.5 ms steps. The "+4 ms outside the simulation" in the 16:50 run matches tick time the controller did not hand out (E6). |
| #5 replacing prefixes without try/catch | **Confirmed, and the most important one was missing** | `Patches.Execute_Prefix` (the path search itself, on worker threads) has no try/catch (A4/B5). Also transpilers that throw on Harmony re-application (C2-2) and CE prefixes that would throw on every call after a CE update (D8). |
| #8 beauty/storage caches, counter overflow | **Refined** | After the int counter wraps, the caches silently stop hitting (they don't give wrong answers except for a few hundred ticks around the wrap) (C2-11). The bigger, cheaper win is C2-3: every roof cell and every region rebuild wipes the whole map's cache although neither cached function reads rooms. |
| #11 LateChecks once per session | **Confirmed, plus** the first map of a new game is generated before the checks run (A6). |
| #13 trim hooks installed while off | **Confirmed**, with concrete costs: WorkSkip adds two calls per work giver per work search while off (C1-11); BillScan hooks `IsUsableIngredient` (~36k calls per search) (C1-12); ColonyFast cell tracking allocates ~25 MB per 1000x1000 map with both caches off (C2-11). |
| #18 small items | Confirmed; Stats.AddSearch contention also violates "logs not installed while off" (A15). |
| Others (#2, #4, #6, #7, #9, #10, #12, #14-#17) | Stand as written | Not repeated here; see that file. #10 (GlobalValidator double check) still needs its IL check. |

## 2. Ranked summary

Ranked by value for the player's actual setup (Maximum speed preset, steady frame rate at 30 FPS, the 325x325
end-game colony with ~164 mods incl. Vehicle Map Framework and Combat Extended), then by risk. Effort: S = an hour or
two, M = a session, L = more.

| Rank | ID | What | Class | Why it matters | Effort | Risk |
|---|---|---|---|---|---|---|
| 1 | E2-E6 | **Steady frame rate controller hands ticks less time than the frame allows** (two-frame lag cuts twice, 0.5-1.5 ms dead band never recovers, cuts on paused frames, whole-ms budget checked after ~4.5 ms ticks) | exact (TPS) | Likely the "+4 ms per frame outside the simulation" in the v1.0.22 run: same ~27 FPS, 5.4 ms less sim per frame. Log the budget first, then fix | S-M | low |
| 2 | E1 | **At 15 or 20 FPS the game's own "at most 2 x multiplier ticks per frame" cap halves Speed 1-2 and caps Speed 3 at 180/240 TPS** | exact (TPS) | ADR-0055's "+20% at 15 FPS" can't happen at 6x; Speed 1 runs at 30 TPS at 15 FPS. Not hit at 30 FPS | S | low |
| 3 | C1-1 | **Work search memory and refuel sleep are wiped on every `SetForbidden` call, even no-op ones** (the game likely calls it on every stack split) | trim | The Maximum preset's work-skip (600/1500 ticks) and refuel wake probably do little; a counter would show it | S | low |
| 4 | D1, D2 | **Resting loners and deep wildlife LOD under-count needs and health** (one 150-tick need beat per big delta; loner catch-up keeps being postponed and piles up) | trim | Maximum preset: resting animals barely lose food or gain rest; hypothermia grows slower. The settings text promises same rates | S-M | low |
| 5 | D3, D4 | **Wander jumps match jobs by object reference although the game pools Job objects; teleported herd followers are left with a stopped path** | trim | Maximum preset: animals can be teleported into the wrong job, or stand stuck after a herd wakes | S | very low |
| 6 | C2-1/D5, B10, A5, C1-7, F19, G10 | **Removed maps (quest sites, ambushes, pocket maps) stay in memory until you leave the game**: HeldPawnsCache (exact, on by default) plus 8 other statics | safety (memory) | One shared map-removal purge fixes all of them | S | none |
| 7 | A4/B5, C2-2, D8, A3 | **Error safety**: path search prefix has no try/catch; three transpilers throw when Harmony re-applies them (breaking the *other* mod's patch); CE prefixes compiled against CE throw on every call after a CE rename; patch groups can be half-installed and report OK | safety | A game, CE or mod update turns these into error floods or silent non-exactness | S | none |
| 8 | A1 | **A fresh install forces two Compatibility entries "Off (you set it)"** (bill corrections for True Levels and VMF) | exact | Every new user with VMF or True Levels gets wrong bill give-ups. Matters once v1.0.18+ is released | S | low |
| 9 | B3 | **Path search inner loop: identical-result speed-ups** (two Touch calls that can never reset anything, 5 reads + 2 writes of the same node per neighbour, an offset table, smaller stamps) | exact | Per-node cost of every path search; 100k-900k nodes per long search on big maps | S-M | low (equivtest) |
| 10 | C2-3 | **Beauty and full-storage caches are wiped for the whole map on every roof cell and every region rebuild**; neither function reads rooms (check in IL) | exact | Raises the cache hit rate in an active colony from "until the next wall" to the intended age | S | low |
| 11 | E8 | **Alert check limit can lock out of step with the game's every-20th-frame quest alert update** under a steady frame rate | trim | Balanced/Maximum + steady FPS: quest alerts (shuttles, guests leaving, deadlines) can stay stale indefinitely | S | none |
| 12 | D7 | **Save-grid skip (the only code allowed to change saves) checks the mod's save method by IL size only, then skips the whole method** | safety | A VGE or CE update that adds one Scribe line under the size limit would silently drop that data from saves | S-M | low |
| 13 | F1-F5, G4, G5, G6, G8/A10 | **Measurement correctness**: frame/UI rows divided by ticks (a pause makes a giant row), nested roots dropped in the shipped presets, carried pawns double counted, stat profiler times its own bookkeeping, timers include their own overhead, LookupCounter keeps running when "off", second test in a launch never restores speed, A/B by fixed real time and fixed order | tooling | Keep/drop decisions rest on these numbers | S-M each | none |
| 14 | C2-4, A2 | **Stand-aside holes**: full-storage cache never stands aside for deep-storage mods; Rewrites counts other mods' transpilers but not their replacing prefixes on 11 replaced methods | safety | Wrong storage answers with Deep Storage-style mods; double or skipped work with a foreign replacing prefix | S | low |
| 15 | C1-2, C1-3, C1-4, C1-5 | **Bill fail-fast gives up wrongly**: float sum without tolerance (5,713 of 20,000 simulated exact-supply splits wrongly "not enough"), minified ingredients never counted, "no candidates" counts forbidden/reserved as "nothing there", pre-check self-check trips on a right-click | exact | Exact claims broken; self-check then turns the speed-up off for the session | S | none |
| 16 | B1, B8, A8 | **FastIce near-ice data up to ~3 passes stale; FastGas exact only if all writes go through SetDirect; their whole-map checks run only in paranoid mode and turn nothing off** | exact | "Identical gas/ice and random numbers" claims; the 600-tick rebuild can check for free | S | none |
| 17 | D6 | **Plant thinning can permanently delete the anima tree, wild Gauranlen trees and special mod plants** | trim (off) | Loses content, not detail | S | none |
| 18 | small exact perf | C1-8 bill pre-check walks every bill giver (all pawns) per DoBill giver; C1-9 `Delegate.Method` on every ClosestThingReachable; C1-10 culture `StartsWith` per giver; E9 closure per Text.CalcSize; A14 Verify.Sample cost; A15 path stats Interlocked; B13 reservation lookup; C2-11 cell tracking while off; D13 list per map per tick; B4 path buffer churn; C2-17 repair list | exact | Each small; together noticeable on hot paths | S each | none |
| 19 | labels | B7 near-cell search and C2-6 region moves are "same odds, different draw" not exact; A11/D17 three trims on in Vanilla-safe with no ADR; B6 speed-aware estimate not a strict lower bound for slow colonists | docs/trim | Honesty of the exact label (ADR-0001/0013) | S | none |
| 20 | G1, G2, B2 | **Game update watcher**: generic type names carry assembly versions; coverage drops methods not patched on the baseline launch; copied game methods (path search, gas, ice, CanReserve...) are not compared with the live game after a mod update | safety | A game update could leave an old copy running unnoticed | M | low |
| - | carried over | Colonist bar as a picture (#6), mech timers (#7), calm A/B test mode (#2) from the earlier review | - | still the largest open frame-time and tick-time items | M-L | - |

## 3. Details for the top items

### 3.1 [rank 1] Steady frame rate controller (E2, E3, E4, E5) and logging (E6)

**File:** `Source/FrameCap.cs`, `FrameCap.Update_Postfix` lines 97-123, `Transpiler` 44-59. **[re-checked]**

The code (lines 104-120):
```
float dtMs = Time.unscaledDeltaTime * 1000f;
float tickMs = clock.Elapsed.TotalMilliseconds;
bool usedAll = TicksThisFrame > 0 && tickMs >= BudgetMs - 0.5f;
float late = dtMs - frameMs;
if (late > 1.5f && late < 1000f) BudgetMs -= Math.Min(late * 0.5f, BudgetMs * 0.5f);
else if (late <= 0.5f && usedAll) BudgetMs += 0.5f;
```

**What is wrong**
- **E2, two-frame lag.** In frame N's postfix, `unscaledDeltaTime` is frame N-1's length, but frame N's ticks already
  ran with the old budget, so frame N is usually late too and the postfix at N+1 cuts again: one overload costs two
  cuts of up to 50% each (up to 75%), then +0.5 ms per frame to recover. `usedAll`/`tickMs` describe frame N while
  `late` describes frame N-1.
- **E3, dead band.** A frame 0.5-1.5 ms late neither cuts nor grows. Unity's limiter commonly wakes ~0.5-1.5 ms late,
  so after any hitch (wealth recount 17-48 ms, goodwill tick, autosave) the budget can stay low. On Waylith vsync is
  left alone (line 131); if it is effectively on, frames snap to 16.7 ms steps and a 34 ms frame becomes 50 ms.
- **E4, coarse steering.** The transpiler replaces only the constant in vanilla's
  `(float)clock.ElapsedMilliseconds > 45.45f` (check in IL). `ElapsedMilliseconds` is a whole number, and the test
  runs after each tick (4.4-4.7 ms on the colony), so frames overshoot by about half a tick, which is exactly what
  makes them "late" by more than 1.5 ms.
- **E5, cuts while paused.** The cut branch has no `TicksThisFrame > 0` test; paused or heavy-window frames cut the
  budget to 1 ms, and growth needs ticks, so after unpausing it takes ~58 frames (~2-4 s) to recover.

**Evidence that this costs TPS today (E6, arithmetic on findings.md lines 477-497):** v1.0.22 session 2 vs v1.0.19
session 2: TPS 150 → 130, sim 4.66 → 4.40 ms/tick, "other" 11.3 → 15.6 ms/frame, drawing/interface flat.
Sim per second 699 → 572 ms; implied FPS (1000-sim)/other = 26.6 and 27.4, i.e. the same ~27 FPS; sim per frame
26.3 → 20.9 ms. Same frame length, 5.4 ms less tick time per frame, 4.3 ms more "other". TPS was far below the 360
target, so the budget, not the target, stopped the ticks. Either the budget sat lower (E2/E3/E5) and the difference
was limiter or vsync wait, or real untimed work (render submit, GPU wait) grew. Current logs can't tell which.

**Change**
1. **Log first** (tooling, no behaviour change): in speed.csv add mean and min `BudgetMs`, the share of frames with
   `late > 1.5`, a `late` histogram (≤0.5, 0.5-1.5, >1.5, >8 ms), the longest single tick per frame (SpeedTrims
   already times every tick), and a work/wait split of each frame: a `WaitForEndOfFrame` coroutine stamps the end of
   rendering; next frame start minus that stamp = limiter + vsync + present wait. Log `QualitySettings.vSyncCount`,
   the read-back `Application.targetFrameRate` and the refresh rate once per session.
2. **Then fix** (exact; only frame pacing changes):
   - Return before adapting when `TicksThisFrame == 0 || Paused` (E5).
   - Judge frame N-1 with its own tick time and budget (keep them from the last postfix); on a late frame set
     `BudgetMs = min(BudgetMs, prevTickMs - late * k)` instead of subtracting again; cap one cut at 25% (E2).
   - Grow when `late <= 1.5` (or use an 8-frame moving average of `late` against 1 ms), and grow multiplicatively
     (+5-10%) or return to the pre-cut budget after N on-time frames (E3, earlier review #3).
   - Replace the comparison with `FrameCap.ShouldStop(clock)`: stop when
     `clock.Elapsed.TotalMilliseconds + avgTickMs > Budget()` while on, i.e. don't start a tick that won't finish
     in time (E4). `avgTickMs` = moving average from SpeedTrims.Tick_Finalizer. Match
     `callvirt get_ElapsedMilliseconds; conv.r4; ldc.r4 45.45; ble/bgt` and warn unless found once.
   - Panning budget (lines 109-116) has the same pattern; fix both.
**Verify:** with step 1 logging, one normal "Where the time goes" run. After step 2, mean BudgetMs should rise, the
late histogram tighten, sim ms per frame rise at the same FPS. **Effort** S (log) + M (fix). **Risk** low.

### 3.2 [rank 2] The game's per-frame tick cap at 15/20 FPS (E1)

**Files:** `Source/FrameCap.cs` (transpiler 44-59 touches only the 45 ms constant); the cap is stated in
`Source/SpeedTrims.cs` line 15 ("at most 2x the multiplier"). **[re-checked our side]**

Vanilla `TickManagerUpdate` loops `while (realTimeToTickThrough > 0f && (float)num < tickRateMultiplier * 2f)` and
drops leftover time (check in IL; the mod's own comment says the same). At a fixed frame rate F the most TPS is
`2 x multiplier x F`:

| Speed | Target | 15 FPS | 20 FPS | 30 FPS |
|---|---|---|---|---|
| 1 (1x) | 60 | **30** | **40** | 60 |
| 2 (3x) | 180 | **90** | **120** | 180 |
| 3, something happening (6x) | 360 | **180** | **240** | 360 |
| 3, quiet (12x) | 720 | 360 | 480 | 720 |

The player runs 30 FPS (ADR-0055), where the cap equals the target, so today it bites only if they pick 15/20 or the
frame rate drops below 30 (at ~27 FPS: 324 TPS at 6x, still above their 130-150). Presets don't raise
`superfastMultiplier` (Presets.cs), which would also lift the cap.

**Change (exact):** in the same transpiler also replace the `ldc.r4 2` that multiplies the multiplier in the loop
condition with `call FrameCap.TickCapFactor()` returning `On ? max(2, 120 / Fps) : 2`. Warn unless found once.
Optionally count frames that hit the cap in speed.csv. Update ADR-0055 (its "nothing in the simulation changes" is
wrong at Speeds 1-2 at 15/20 FPS). **Verify:** 15 FPS, Speed 1, light colony: TPS ~60 (today ~30), ticksPerFrame ~4.
**Effort** S. **Risk** low (only while steady FPS is on).

### 3.3 [rank 3] Forbid hooks clear work memory and wake refuelers on no-op calls (C1-1)

**Files:** `Source/WorkSkip.cs` `Apply` line 49 (postfix `Clear_Postfix` on `ForbidUtility.SetForbidden`), `Clear_Postfix`
line 147 (`keyed.Clear(); until.Clear()`); `Source/RefuelWake.cs` line 54 and `Forbid_Postfix` lines 159-163.
**[re-checked our side]**

- Our postfix runs for every `SetForbidden(t, value)` call, whether or not the value changed, and wipes **all**
  memory for every pawn (also for `value == true`, which can only remove work).
- The game calls it far more often than for real changes (check in IL): `CompForbiddable.PostSplitOff` calls
  `piece.SetForbidden(forbiddenInt)` on every stack split (every partial haul, ingredient pickup, partial meal), and
  dead raiders' gear is forbidden one item at a time. The setter itself returns when nothing changes.
- So on Balanced/Maximum the 600-tick memory and the 1500-tick keyed memory are probably cleared several times a
  second, and RefuelWake wakes every sleeping building on the map at every wood/chemfuel split, partly bringing back
  the Dec 8 refuel storm (ADR-0027).

**Change:** prefix on `SetForbidden` records `wasForbidden` in `__state` (e.g. `t.GetComp<CompForbiddable>()?.Forbidden`
or a FieldRef to `forbiddenInt`); the postfix acts only when it went from forbidden to unforbidden and the thing is
spawned or in a map holder. Or patch `CompForbiddable.set_Forbidden` and compare `value` with `forbiddenInt` in the
prefix. **Verify:** the Tools tab already shows `WorkSkip.Clears` next to `Skipped`: compare the clear rate over 10
minutes before/after; add a counter for forbid-caused refuel wakes. **Effort** S. **Risk** low (only fewer clears;
the trims' own time limits still cap any delay).

### 3.4 [rank 4] Loner naps and deep wildlife LOD under-count fixed-beat updates (D1, D2)

**Files:** `Source/HerdLod.cs` `LonerNap = 600, LonerRecheck = 5` line 56, `TakeOff` 92-104, `PutBack` 106-114,
`Renap` 250-261, `UpdateFollowers` 183-200, unused delegate `tickInterval` lines 44/579; `Source/WorldTrims.cs`
`UpdateRate_Postfix`/`MaxRate_Postfix` 323-339; settings text Mod.cs 808. **[re-checked our side]**

- In 1.6/1.7 (check in IL), `Pawn_NeedsTracker.NeedsTrackerTickInterval(delta)` runs one fixed 150-tick
  `NeedInterval()` when `IsHashIntervalTick(150, delta)`; hediff givers (hypothermia, heatstroke) run on a 60-tick
  beat, healing on 600. A `delta` larger than the beat still counts **one** beat.
- **Loners:** each nap ends with one `TickInterval(~605)`: one need step instead of four, so food falls and rest is
  gained at ~1/4 of the rate, hediff givers at ~1/10. Worse (D2): `PutBack` stores the missed time in `tickDelta`,
  but `Renap` naps the pawn again 5 ticks later; unless its interval beat fell in those 5 ticks, `TakeOff` folds the
  whole pending time back (`lastInterval = now - tickDelta`). With deep LOD at 60 (Maximum) that can repeat up to 12
  naps (pending ~7,000 ticks) before one `TickInterval(7000)` runs, which again counts one need beat.
- **Deep wildlife:** the interval reaches 60 x DeepFactor (up to 2.5) = 150 on Balanced/Maximum, and up to 300 with
  the slider at 120. Above 60 hediff givers slow down; above 150 needs do.
- **Herd followers:** `HealthTickInterval(delta)` only for followers that already have hediffs (D12: healthy
  followers never get hypothermia), with the same big-delta issue.

**Change:** call the catch-up at once in `PutBack` with the existing `tickInterval` delegate and clear `tickDelta`;
run the missed 150-tick need beats by hand (`k = floor((now+h)/150) - floor((last+h)/150)`, h = the pawn's hash
offset; call `NeedInterval()` k-1 extra times), and the 60/600 health beats likewise, or shorten `LonerNap` to ≤150.
Clamp the deep interval to 60 (or 150 if slower hypothermia is accepted) and fix the settings text. Always call
`HealthTickInterval` for followers. **Verify:** log `pending` in `PutBack` (values far over 600 confirm D2); one deep-LOD
animal vs one vanilla, `needs.food.CurLevel` over 2 game hours. **Effort** S-M. **Risk** low.

### 3.5 [rank 5] Wander jump job identity and stuck followers (D3, D4)

**Files:** `Source/WanderJump.cs` `Trip.job` 32, checks at 109, 188, 211; `Place` 149-154 (`Notify_Teleported(endCurrentJob:
false)`), `MoveHerd` 157-174, `Heal` 227-245 (D18: runs on every load even with the feature off, line 97-98);
`Source/HerdLod.cs` 95.

- `JobMaker` hands out pooled Job objects, last in first out (check in IL); `EndCurrentJob` returns the old job and
  the next `TryFindAndStartJob` usually gets the same object back. `t.job != newJob` and `p.CurJob != t.job` then
  can't see the change: a stale trip survives into an unrelated job, `Arrive` teleports the animal and marks the new
  job's walk as arrived, or a Flee path is redirected to the old wander target.
- `Notify_Teleported` stops the path follower (check in IL). Followers moved by `MoveHerd`, or whose trip was removed
  in `HerdLod.TakeOff`, keep a GotoWander job with no path and wait for an arrival that never comes; GotoWander counts
  as calm, so they re-join herds and can stay frozen.

**Change:** store `job.loadID` (and def) in `Trip`, compare `p.CurJob?.loadID`. After `MoveHerd` places a follower and in
`PutBack`: if `CurJobDef == GotoWander && !pather.Moving && Position != target`, restart the path (as `Heal` does) or end
the job. Run `Heal` only while `wanderJump || herdLod`. **Effort** S. **Risk** very low.

### 3.6 [rank 6] Removed maps kept in memory: one map-removal purge

| Static | File:line | Holds |
|---|---|---|
| `HeldPawnsCache.walked` (exact, on) **[re-checked]** | WorldPawnTrims.cs 306, added 389 | `MapPawns` key (→ its Map) + snapshot pawns |
| `SectionSpread.waiting` | SectionSpread.cs 19, 56 | Sections → map |
| `FastGas.lastGrid/lastState` | FastGas.cs 23-24 | GasGrid → map |
| `MapTrims.lastTempMap` | MapTrims.cs 241 | map |
| `PlantBfs.nbMap`, `regs` | PlantBfs.cs 34 | map, regions |
| `RefuelWake.sleeping` (`Sleep.map`) | RefuelWake.cs 31-32, 92 | buildings and map (caravan camp tents) |
| `BillScan.lastOutside` | BillScan.cs 35, 145 | every bill ever searched |
| `PawnPrewarm.failed`, `lastMap` | PawnPrewarm.cs 24, 35 | destroyed pawns, map |
| `UiProfiler` alert set, `SlowPathLog.slow` | see F19, G10 | alerts/map across a load |

Also missing from `GameReset.Fields` (left-game objects kept until the next use): `WorkSkip.keyed`/`until`
(holds lister `List<Thing>`s), `IdeoTrims.live`, `GroupBar.barRef` (A5, C1-7, D16).

**Change:** add one postfix in GameReset on `Game.DeinitAndRemoveMap` (or `MapDeiniter.Deinit`; check the 1.7 name)
calling a small `MapRemoved(Map)` in each class (or just clearing them); make `walked` a
`ConditionalWeakTable<MapPawns, Entry>` like ColonyFast/MergeFast already do; add the missing fields to GameReset.
Note `[ThreadStatic]` fields in GameReset are cleared only on the calling thread (A5): clear `searchingPawn` in its own
finalizer instead. **Verify:** open and abandon a quest map, force a GC, check with a heap snapshot or MemoryWatch that
the Map is gone. **Effort** S. **Risk** none.

### 3.7 [rank 7] Error safety on replaced code

- **A4/B5, path search without try/catch.** `Source/Patches.cs` `Execute_Prefix` 241-254 calls `FastSearch.Execute` and
  returns false, on job worker threads. An exception (a 1.7 hotfix to `PathFinderJob` fields) would fail every path
  search with log spam. Falling back is clean because FastSearch uses per-thread generation stamps and vanilla clears
  the grid itself. Change: `try { ... return false; } catch (Exception e) { searchBroken = true; pendingTrip ??=
  e.Message; return true; }`, gate on `!searchBroken`, report from the main thread like `ConnectivityFast.ReportTrip`.
- **C2-2, transpilers that throw.** `MergeFast.cs` 117, `ReqApparelFast.cs` 108, `ApparelFast.cs` 63 throw on a shape
  mismatch. Harmony re-runs every transpiler whenever any mod patches the same method, so the throw lands inside the
  other mod's `Patch` call and makes *its* patch fail. Do what `ColonyFast.ValidateThing_Transpiler` (401-448) does:
  set Aside, log once, return the instructions unchanged. ApparelFast also needs an Aside flag (C2-5).
- **D8, CE prefixes compiled against CombatExtended.dll.** Members used inside a prefix are resolved at JIT time, at the
  first call. After a CE rename: `CeFast` `Cur_Prefix`/`Sel_Prefix` (57-66, 74-83) catch silently and retry on every
  call (every shot, aim check, tooltip); `CeSuppression.Prefix` (121-140) has `try/finally` without a catch, so the
  error goes into CE's bullet tick; `CeCompat.Apply` line 29 calls `CeFast.Apply(h)` outside its try, so one failure
  also disables the other three CE speed-ups. Change: `RuntimeHelpers.PrepareMethod` on every CE-typed patch method
  inside each `Apply`'s try (mismatches surface at startup and set Aside); runtime catches trip the Guard; add a catch
  to `CeSuppression.Prefix`; wrap `CeFast.Apply`. Also D22: `CeFast` has no `LateChecks.Add`.
- **A3, half-installed patch groups.** `Patches.cs` 177-189: if no `GasGrid.SetDirect` overload matches after an update,
  nothing throws, Status says OK, and FastGas misses new gas for up to 600 ticks (not exact). The ground-weather group
  (88-104) and wind (80-87) can end with only some of their compensating hooks. Change: count the `SetDirect` patches
  and throw if 0; set a per-feature "hooks complete" flag only after the whole group succeeds (prefixes run vanilla
  otherwise), or unpatch the group's methods on failure.
**Effort** S each. **Risk** none.

### 3.8 [rank 8] Fresh install turns two Compatibility entries off (A1) **[re-checked]**

`Source/Mod.cs` line 144 `public int settingsVersion = 0;`; constructor 409-436 runs every migration when the file is
new; `CompatAuto.Migrate` (CompatAuto.cs 110-115) marks every entry whose bool is false as Off. Two entries added
later default to false: `compatBillsIgnoreRadius` and `compatBillsAllMaps` (Mod.cs 120-121, CompatAuto.cs 54-57). So
on a fresh install they read "off (you set it)" and never switch on for True Levels or VMF, and the bill fail-fast can
give up on bills whose ingredients are outside the radius or on a vehicle map (BillScan.cs 345, 430). The player's own
install is unaffected (their v0.87 migration ran before these entries existed). Also: a fresh install writes the
settings file four times at startup.
**Change:** field initializer `settingsVersion = 5` (Scribe default stays 0 so old files still migrate); `Migrate` uses a
hard-coded list of the v0.86 entry ids; a one-time v6 migration removes Off for these two ids; CHANGELOG line.
**Verify:** delete the settings file, start with VMF: "Auto: on". **Effort** S. **Risk** low.

### 3.9 [rank 9] Path search inner loop (B3) **[re-checked]**

`Source/FastSearch.cs` `Execute` 154-298, `FinalizePath` 300-317. All identical results:
- Remove `Touch` at 198 (after `Dequeue`) and 306 (in `FinalizePath`): every frontier element and every parent was
  already touched in this search (start at 187, neighbours at 232; frontier cleared at 171). Each is a random read in
  a 4 MB array per pop.
- Load `var n = job.calcGrid[num4]` once after Touch (today read at 233, 253, 261, 274/279, 284 and written at 276, 289)
  and write it back once before `Enqueue`; hoist `job.calcGrid[element].gCost` (252) and
  `Mathf.CeilToInt(moveTicksCardinal * 0.8f)` (259) out of the neighbour loop.
- Per-search table of 8 index deltas (`dx + dz*sizeX`) instead of `CellToIndex(intVec + offset)` (231, 244-245).
- Optional: `byte[]`/`ushort[]` stamps cleared every 255/65,535 generations (1-2 MB instead of 4 MB per worker
  thread on 1000x1000).
Keep the vanilla-shaped version as the reference in `Tests/equivtest` so re-syncing after a game update stays easy.
**Verify:** equivtest mismatches 0 plus a timing column; stats.csv avgSearchMs in game. **Effort** S-M. **Risk** low.

### 3.10 [rank 10] Beauty/storage caches wiped too often (C2-3)

`Source/ColonyFast.cs` `Roof_Postfix` 213 (`BumpAll` on every `RoofGrid.SetRoof`), `Rooms_Prefix` 215-219 (`BumpAll` on
every region rebuild), `BumpAll` 194-199, `Fresh` 201-202. `BeautyUtility.CellBeauty` reads cell c's things, terrain
and roof; rooms only enter `FillBeautyRelevantCells`, which the prefix runs fresh every call (line 238);
`NoStorageBlockersIn` reads cell c's things and max items (check both in IL). **Change:** `Bump(map, c)` for the roof
cell, drop the room hook. While there: early-out of all cell-tracking hooks when both caches are off (C2-11, ~25 MB
per 1000x1000 map and a ConditionalWeakTable lookup per call today), a one-entry map cache in `For()`, pass `now` into
`Fresh`, and `long` counters (C2-11 / earlier #8). Add the missing beauty hooks from the earlier review #8 (fog,
pollution, quality, gravship terrain). **Verify:** count BumpAll per 1000 ticks and the hit ratio before/after; paranoid
mode for both checks. **Effort** S. **Risk** low.

### 3.11 [rank 11] Alert limit vs quest alerts under steady FPS (E8) **[re-checked our side]**

`Source/UiTrims.cs` `Alerts_Prefix` 29-38: the whole `AlertsReadoutUpdate` runs at most once per 250 ms (Balanced and
Maximum). Vanilla checks quest-part alerts only when `Time.frameCount % 20 == 0` (check in IL; present in 1.3-1.5).
With a steady frame rate, allowed frames are evenly spaced (every 4th at 15 FPS, 5th at 20, 8th at 30), so for 3 of 4
starting phases they never land on a multiple of 20: quest alerts can stay stale for as long as the frame rate holds.
Without steady FPS, jitter breaks the lock but delays them ~20x. **Change:** never skip when `Time.frameCount % 20 == 0`.
**Effort** S. **Risk** none.

### 3.12 [rank 12] Save-grid skip guarded by size only (D7)

`Source/SaveTrims.cs` `Small(m, 140/160/130)` at 41, 54, 67 with the byte-length test at 74-79; the prefixes return false
from the whole `ExposeData`/`Expose_MuzzleGrid` (124-125, 138-139, 153-154). One `Scribe_*` call is ~15-25 bytes of IL,
so an update adding a field can stay under the limit and that field would be silently dropped from every save with
an empty grid. **Change:** fingerprint the method exactly (opcode sequence plus names of called methods and loaded
fields) or require that the only Scribe call is the grid's; better, transpile to skip only the grid's Scribe call.
Stand aside on any mismatch. **Effort** S-M. **Risk** low.

### 3.13 [rank 13] Measurement correctness (the numbers decisions rest on)

| ID | Problem | Where | Fix |
|---|---|---|---|
| F1 | Frame and interface rows are divided by game ticks and flushed only from the path finder tick, so all paused frames land on a few ticks: one giant row after every pause, also in mods.csv | Profiler.cs `Flush` 365-394 (373, 394); Stats.cs 82-123 | Skip frame/UI roots while paused, and write ms per frame next to ms per tick |
| F2 | A root of another scope inside an active root records nothing; the Low TPS and Everything presets combine such scopes (world pawns vanish from pawn rows with the world profiler on; CE combat roots inside pawn ticks dropped) | Profiler.cs `Root_Prefix` 305-308 | Per-scope depth state; until then count and write "dropped N roots" |
| F3 | A carried pawn's tick runs inside the carrier's: counted twice and under the carrier's category | Profiler.cs 294-309, `Root_Finalizer` 320 | Exclusive accounting like ThingProfiler, or don't time nested same-scope roots |
| F4 | Stat profiler's repeat counter (dictionary lookup + `new Seen`) runs inside every timed GetStatValue; ADR-0053 used these totals | StatProfiler.cs 62, 103-118, finalizer 130-149 | Take the end timestamp first; struct values |
| F5 | Finalizers do their dictionary lookups before reading the end time; children's overhead never subtracted (Profiler.cs:28 comment says it is) | Profiler.cs 349-351, 217-218; MapGenProfiler.cs 134-136 | Read the timestamp first (free); calibrate nested-pair cost like AllocBias |
| F7 | Plant root (priority 800) runs before PlantBatch (600): skipped plant ticks count as calls, so at batch 8 avgUs reads ~1/8 | PlantBatch.cs 30 | Order the root after PlantBatch or count only real ticks |
| F8 | Map generation timer keeps ~90 hot gameplay methods hooked for the session; its text says "costs nothing during normal play" | MapGenProfiler | Unpatch after map generation |
| G4/G8/A10 | LookupCounter keeps walking every hediff/gene/skill list (~1,900 calls/tick) when switched off, and its Status says "off"; "Turn off all logging and profilers" (Mod.cs 1187-1196) never calls `ModCost.Sync()` | LookupCounter.cs 88-125, 53 | Settings check at the top of each hot hook, or unpatch by Harmony id; call `ModCost.Sync()` and `SpeedReadout.Sync()` from the button |
| G5 | `TestRunner.nextSpeedCheck` (line 40) isn't reset in `Start` (72-130): a second manual test in one launch never restores the speed (the battle repeat A/B) | TestRunner.cs | `nextSpeedCheck = 0f; stepNow = "";` in Start |
| G6 | Test-day A/B: sessions run 600 real seconds, not a fixed number of ticks; fixed order (off then on); no shared Rand seed; Low TPS profilers (with LookupCounter) on during a TPS comparison (against ADR-0021); no warm-up cut; speed-cap windows not flagged | TestDay.cs 297-311, TestRunner.cs 103-104 | Fixed ticks, alternating order, `Rand.Seed` set in FinalizeInit during a test day (check in IL), light preset for the TPS pair. Fits with the earlier review's calm A/B (#2) |
| E7 | Hitch catcher counts the frame limiter's wait as "outside the simulation": with steady FPS it captures (with a LINQ sort) almost every frame | Hitches.cs `Frame_Prefix` 72, presets 162-175 | Subtract the limiter's share (E6's after-render wait), skip non-tick hitches while paused |
| F11/F12 | Profiler engine: MethodBase-keyed dictionaries, ~7 Interlocked adds and a lock per timed call; inflates parents | Profiler.cs, ThingProfiler.cs | Arrays indexed by the stub's method id and `def.index` |

Lower: F6 (no re-entrancy guard), F9/F10 (map-gen string-keyed updates, no thread guard), F13-F28, G7, G9, G11-G16,
G18-G23 in the area notes. bugcheck.py: G17 (docs say R1-R7, there are 8; "ok R3" misused for empty catches 13 times;
proposed new rules with hit counts).

### 3.14 [rank 14] Stand-aside holes (C2-4, A2, A17)

- **C2-4:** `ColonyFast.Store_Prefix` 295-313 answers "full" from our own copy of the vanilla rule
  (`BlockedForEverything` 327-340) with no `LateChecks`/`Rewrites` stand-aside for `StoreUtility.NoStorageBlockersIn`,
  and its Verify check isn't in `SelfChecks.byCheck` (Guard.cs 93-103), so it never turns off. With a deep-storage
  mod (several stacks per cell), cells can be reported full for up to 250 ticks, or two prefixes fight over
  `__result`. Add a LateChecks stand-aside when any foreign patch is on that method (or on
  `GetMaxItemsAllowedInCell`).
- **A2 [re-checked]:** `Rewrites.T()` (Rewrites.cs 61-69) counts only foreign *transpilers* for PathSearch, Position,
  Mood, Beauty, Gas, Ice, NearCell, SpawnedRemove, ListRemove, Overlays, Conditions and the reservation methods; the
  newer `A()` (45-59) also counts prefixes but is used for three methods only. Our replacing prefixes are at default
  priority and usually registered first (mod constructor), so a foreign replacing prefix either never runs (if it
  respects `__runOriginal`) or runs as well. Count foreign bool prefixes and `ref __runOriginal` prefixes (A17) as
  replacing, and give our replacing prefixes `Priority.Low`. Check Harmony's prefix semantics first.

### 3.15 [rank 15] Bill fail-fast (exact, on by default) gives up wrongly (C1-2 to C1-5, C1-19)

- **C1-2 [re-checked]:** `BillScan.cs` `Exists` local `Count` 352-366 (and `ListSearch` `Add` 480-484) adds
  `stackCount * valuePerUnit` in floats and requires `v >= need` exactly. The game counts whole units and subtracts
  with a tolerance (`<= 0.0001f` / `< 0.001f`, check in IL). A float32 model of 40 raw food in random stacks against a
  2.0-nutrition bill said "not enough" in 5,713 of 20,000 splits the game accepts (303 of 20,000 at 1.0 nutrition).
  The bill then sleeps (500-600 ticks, 2,500 with billWake) until the 1-in-50 self-check trips the feature off for the
  session. Fix: `need - 0.001f` in both places.
- **C1-3:** minified ingredients are listed under `MinifiedThing`, never under the inner def, so the non-storage pass
  (383-390, 442-448) never sees them. Also loop `ThingsOfDef(MinifiedThing)` through `Kind(t)` when any allowed def is
  minifiable.
- **C1-4:** list search's "no candidates" (153, 462) includes forbidden, reserved and out-of-area items, so the bill
  sleeps 2,500 ticks although BillWake promises (BillWake.cs 13-15) to leave those to vanilla. Use "no thing of an
  allowed kind at all".
- **C1-5:** `BillPrecheck` self-check (154-170) trips when a right-click menu in the same (paused) tick runs a forced
  `JobOnThing` that ignores the bill cooldown. Return when `forced` or `FloatMenuMakerMap.makingFor != null`.
- **C1-19 (low confidence):** `ignoreIngredientCountTakeEntireStacks` recipes: skip the fail-fast for them.

### 3.16 [rank 16] Gas and ice exactness checks (B1, B8, A8)

- **B1:** `FastIce.cs` `Rebuild` 190-218 marks dry cells as candidates from `iceBlocks` of the previous completed pass
  (`NearIce` 220-228; warm skip at 132 uses the same data), so new ice reaches its dry neighbours' candidate bits
  ~3 passes later (~2,900 ticks on 1000x1000) while vanilla visits each cell every ~1,667 ticks: some ice melts later
  than vanilla. Fix: postfix where 1.7 places ice (`TerrainGrid.SetTempTerrain`, check in IL) that sets the block
  bits and ORs the 7x7 candidate bits at once.
- **B8/A8:** FastGas is exact only if every density write goes through `SetDirect`; the coverage checks in
  `Verify.MapTick` 95-119 run only in paranoid mode and map to no Guard. The 600-tick `Rebuild` (FastGas.cs 154-158)
  already scans the density array: count non-zero cells whose bit is clear and trip a FastGas Guard. Same for FastIce
  at pass end.

### 3.17 [rank 17] Plant thinning deletes unique plants (D6) **[re-checked]**

`Source/WorldTrims.cs` `IsWildPlant` 142-148 checks only `sown`, growing zone and home area; even thinning (186-190) and
edge-first (231-236) `Destroy(Vanish)` with chance `1 - pct`. The anima tree and wild Gauranlen trees aren't sown and
don't regrow. Only thin defs the biome regrows (`map.Biome.CommonalityOfPlant(def) > 0`) and skip defs with comps or a
non-Plant thing class. Also D26a: `RemoveExcessWildlife` (45-48) should skip animals in a Lord or with quest tags.

## 4. Everything else, by area

Short form. Full evidence, quotes, IL checks and verification steps are in the area notes.

### A. Infrastructure (Mod.cs, Presets, Guard, Verify, CompatAuto, GameReset, LateChecks, Rewrites, Patches, Adaptive)
| ID | Sev | Item | Where |
|---|---|---|---|
| A5 | bug-low | GameReset gaps and no map-removal hook; ThreadStatic fields cleared on one thread only (see 3.6) | GameReset.cs 23-57 |
| A6 | bug-low | Late checks run after a new game's first map generation, and once per session; also run at main menu and every FinalizeInit | Mod.cs 496, 500; LateChecks.cs 26-29 |
| A7 | perf-med (trim) | Adaptive LOD almost never raises its level (`busy > 0.80` unreachable with a 45 ms tick cap plus 10-30 ms frame time), and steady FPS keeps resetting it via `busy < 0.55`. Use "frames whose tick loop stopped on the budget" instead | Adaptive.cs 42, 51-52 |
| A9 | bug-low | `Guard.Due()` called from Parallel.ForEach workers (ConnectivityFast 107); use Interlocked or a thread-local countdown | Guard.cs 56-64 |
| A11 | cleanup | Preset tooltips understate what Balanced/Maximum turn on; Vanilla-safe turns on options labelled trims (speedAware/terrainAware heuristics, idleIdeoSkip, earlyMothball, fewerFishShadows); `ceTurretIdleBeat` text says "never switched on automatically" but Balanced sets it. Needs an ADR or a change | Mod.cs 574-582, Presets.cs 21-52 |
| A12 | cleanup | `Presets.Current` compares only part of what presets set; one table for Apply, Current and tooltips | Presets.cs 65-82 |
| A13 | cleanup | `fastSpawnedRemove` (replacing prefix) has no checkbox | Mod.cs 19, 653-656 |
| A14 | perf-low | `Verify.Sample()` costs a ThreadStatic read, settings deref, `IsInMainThread`, xorshift per fast answer; use a depth counter and a countdown | Verify.cs 24, 45-50 |
| A15 | perf-low | Path-search stats (2 timestamps, 4-6 Interlocked on shared statics) run on every search with all logs off; thread-local counters or gate on the logs | Patches.cs 241-261, Stats.cs 61-67 |
| A16 | cleanup | CompatAuto mod detection (prefix match) and the tab's "(loaded)" label (substring) disagree | CompatAuto.cs 71-79, Mod.cs 1064-1065 |
| A18 | cleanup | Event timeline and Diagnostics need a restart but don't say so | Mod.cs 479-482, 1199-1201 |
| A19 | cleanup | Rewrites status list drops entries whose flags stay on after the late re-run | Rewrites.cs 73, 96-103 |
| A20 | bug-low | `LowerOrderMemo` key has no spawner/map | ClusterIndex.cs 226, 248 |
| A21 | cleanup | `ProfilerPresets.Current` builds a settings object every frame on the Tools tab | Presets.cs 142-153 |

### B. Pathing and map bookkeeping
| ID | Sev | Item | Where |
|---|---|---|---|
| B2 | safety | Copied game methods (FastSearch pinned to 1.7.5021, gas, ice, overlays, spawned remove, RemoveSwap, connectivity, CanReserve, conditions) aren't compared with the live game once the mod version changes (GameWatch resets its baseline). Ship expected fingerprints as constants; sampled reverse-patch comparison for the path search | FastSearch.cs 11-15; GameWatch.cs 71-76, 91 |
| B4 | perf-med | PathBuffers trims to 64 spares every 250 ticks even when steady use is higher (frees ~3 MB states recreated a tick later). Free only spares unused for the whole window. Check in IL that PathFinder.Dispose can't double-free trimmed items | PathBuffers.cs 35, 107-136 |
| B6 | bug-low (trim) | Speed-aware estimate overshoots up to ~0.5 tick per diagonal for slow colonists (diagonal ticks rounded separately); use `min(C, D*0.7071)` for colonists | FastSearch.cs 176, 275 |
| B7 | cleanup | Near-cell search is "same odds, different draw" (candidate order, Rand draws, reachability, `maxRegions` 2000-9999), not exact; relabel E~ or restrict the fast path | NearCellFast.cs 41, 70-107 |
| B9 | bug-low | NearThings drops moves made while swapped (remove `|| st.swapped`), computes ShadowRect twice per frame; draw-order assumption (check in IL) | NearThings.cs 283-291, 353-354 |
| B11 | bug-low (latent) | Transpilers put moved labels on the call after inserted pushes (invalid IL if the call ever carries a label) | ClusterIndex.cs 68-70; PlantBfs.cs 80-82 |
| B12 | tooling | Self-checks compare with our own copy of the loop, not the game (ItemAccessFast, ReservationIndex.CheckIndex, ConnectivityFast) | ItemAccessFast.cs 223-267; ReservationIndex.cs 166-178; ConnectivityFast.cs 136-142 |
| B13 | perf-low | Cache last (ReservationManager, Index) to skip a ConditionalWeakTable lookup per query; read the tick once | ReservationIndex.cs 108-116, 152-163 |
| B14 | cleanup | FastListRemove: absent item silently ignored where vanilla may throw; stale index entries below 2048; first-use hitch on 1.4M lists | FastListRemove.cs 35-61 |
| B15 | perf-low | FastIce.Ensure runs two full-map passes on the first tick after load | FastIce.cs 183-185 |
| B16 | bug-low (trim) | PlantBatch doesn't scale per-TickLong random events (leaf drop etc.) | PlantBatch.cs 225-261 |
| B17 | small | LazyScan misses inherited methods; TerrainExtra sets the long-trip weight before its early return; PathBuffers status after toggling; ClusterIndex.Add O(bucket); GroundFast deterioration and MapTrims 2,500-tick "any temp terrain" cache (check in IL) | see notes |

### C1. Work searches
| ID | Sev | Item | Where |
|---|---|---|---|
| C1-6 | bug-low | WorkSkip hardening (see section 1) | WorkSkip.cs 78-99 |
| C1-7 | bug-low | WorkSkip.keyed / RefuelWake.sleeping / BillWake / BillScan.lastOutside retention (see 3.6) | as listed |
| C1-8 | perf-low/med | Bill pre-check walks the whole PotentialBillGiver group (every pawn with surgery recipes) per DoBill giver per search; loop over `fixedBillGiverDefs` and test cheap conditions before `ShouldDoNow` | BillPrecheck.cs 191-199 |
| C1-9 | perf-low | FuelSearchFast reads `validator.Method` on every ClosestThingReachable; test the closure type first | FuelSearchFast.cs 98 |
| C1-10 | perf-low | `WorkSkip.Protected` culture `StartsWith` ~100x per search; cache per def index | WorkSkip.cs 68 |
| C1-11 | perf-low | WorkSkip hooks (two calls per giver per search, ThreadStatic reads) installed while off; install on demand or make `searchingPawn` a plain static | WorkSkip.cs 22-23, 101-145; Patches.cs 208 |
| C1-12 | perf-low | `Usable_Postfix` on `IsUsableIngredient` (~36k/search) needed only for storage-first or the profiler; `GamePaths` string-keyed per search | BillScan.cs 56, 70-75, 176 |
| C1-13 | bug-low (trim) | Keyed memory also covers DoBill and Refuel (lists don't change when ingredients/fuel appear elsewhere); missing clears: allowed area, bill edits, pawn changing map | WorkSkip.cs 112-138 |
| C1-14 | robustness | Hunting check `stop` flag not reset per TryFindCastPosition | HuntCheckFast.cs 108-113, 147-150 |
| C1-15 | low confidence | `Area.set_Item` may be inlined; verify the hook fires with a counter | WorkSkip.cs 52; RefuelWake.cs 58 |
| C1-16 | bug-low | Pre-check "safe" decided once per session | BillPrecheck.cs 61, 83-84 |
| C1-17 | perf-low | Breastfeed and bottle feeding rebuild the same filtered list; enumerator boxing | WorkScanFilter.cs 168-174, 195 |
| C1-18 | cleanup | starvetest is circular and tests no real code | Tests/starvetest |

### C2. Colony speed-ups
| ID | Sev | Item | Where |
|---|---|---|---|
| C2-5 | bug-low/med | ApparelFast: no Guard, no stand-aside, no status; ignores the game's filter and weight delegate. Weight with `weightSelector`, add a structural self-check | ApparelFast.cs 37-117 |
| C2-6 | cleanup | Region move skip changes region list order used for distance ties: label E~ (ADR-0013) | ColonyFast.cs 101-144; Mod.cs 695-696 |
| C2-7/D21 | bug-low | HeldPawnsCache misses holders whose *comp* holds things (pods, shuttles); test `def.ThisOrAnyCompIsThingHolder()` | WorldPawnTrims.cs 360-361 |
| C2-8 | bug-low | Comfortable-temperature memo's invalidation hooks skipped silently when not found; stand aside instead | SmallFast.cs 89-100 |
| C2-9 | bug-low | Deep drill and repair self-checks compare only part of what the prefix replaces | SmallFast.cs 169-189, 218-233 |
| C2-10 | bug-low | MergeFast: storage-group change within a tick leaves counts stale (false self-check trip); add a group epoch | MergeFast.cs 134-178 |
| C2-12 | perf-low | PawnPrewarm `failed` keeps destroyed pawns | PawnPrewarm.cs 24-59 |
| C2-13 | bug-low | ColonyFast.Mood_Prefix uses foreach where the game uses an index loop; no catch | ColonyFast.cs 364 |
| C2-14 | cleanup (trim) | TurretIdle "at once" is ~101 ticks (danger rating cache); removes a Rand draw | TurretIdle.cs 64 |
| C2-15/C2-16 | robustness | GenClosest accessor assumes one closure type; ReqApparelFast assumes local 0 | ColonyFast.cs 68-80; ReqApparelFast.cs 93-110 |
| C2-17 | perf-low (exact) | Repair list: "damaged and already listed → skip" arm; HeldPawnsCache Interlocked; ReqApparelFast cache per list reference | SmallFast.cs 225 etc. |
| spec | tooling | patchmap.md line 330 lists a ColonyFast transpiler on NoStorageBlockersIn that doesn't exist | spec/patchmap.md |

### D. Nature, world, saves, compatibility
| ID | Sev | Item | Where |
|---|---|---|---|
| D9 | safety | CeLighting assumes CE keys its caches by TicksAbs; if not, CE wipes 4 MB on every lookup and nothing notices. Check CE's clock in `Recognise` | CeLighting.cs 110-132, 161, 190 |
| D10 | bug-low | Self-tamed herd follower stays frozen up to 250 ticks (loop doesn't check Faction/Downed/MentalState) | HerdLod.cs 164-179 |
| D11 | bug-low | Followers whose Ingest job was ended churn on/off the tick list every rebuild | HerdLod.cs 97-100, 441-452 |
| D12 | bug-low | Healthy herd followers never get hediff givers (hypothermia) | HerdLod.cs 194 |
| D13 | perf-low | WildlifeLod.NearPlayer allocates a new list per map per tick | WildlifeLod.cs 44-56 |
| D14 | perf-low | `DeepEligible` worked out twice per pawn per tick | WorldTrims.cs 323-339 |
| D15 | perf-low | DaRocks boxed reflection reads per parked rock every 250 ticks | DaRocks.cs 130-135, 165 |
| D17 | policy | earlyMothball and idleIdeoSkip change the simulation but are on in Vanilla-safe with no ADR (same as A11) | Presets.cs 21, 24 |
| D18 | bug-low | `WanderJump.Heal` runs on every load even with the feature off | WanderJump.cs 97-98 |
| D19 | bug-low (check in IL) | Light tick runs TickRare on the pawn's own beat; if vanilla uses `TicksGame % 250`, 0 or 2 per window | WildlifeLod.cs 280, 291 |
| D20 | bug-low | Full-snow skip may delay a lazy Perlin creation that draws Rand (check in IL) | WinterTrims.cs 43-55 |
| D22-D25 | safety/low | CeFast no late check; CeSuppression doesn't verify its two bool args; aggressive mothball overrides any non-listed vanilla reason; CEDefer leaves CE trackers empty during generation (check CE) | see notes |
| D26 | small | RemoveExcessWildlife and quest animals; mothballedAt cleared at 5000; DaRocks unpark on Aside; per-rebuild allocations | see notes |

### E. Drawing, interface, frame rate, GC
| ID | Sev | Item | Where |
|---|---|---|---|
| E9 | perf-low | TextCache verify lambdas capture parameters, so every CalcSize/CalcHeight allocates a closure (even with the cache off); move verify into a separate method | TextCache.cs 45-92 |
| E10 | bug-low (safety) | GcTuner backup never refreshed after a game update; Undo can restore an old version's runtimeconfig; trailing comma with empty `configProperties` | GcTuner.cs 155, 174-180 |
| E11 | perf-low | GC tab reads the runtimeconfig 2-3 times per GUI event | GcTuner.cs 107-134 |
| E12 | perf-low | GC event listener keeps running after Diagnostics is switched off | GcEvents.cs 40-64 |
| E13 | bug-low | Portrait flash fix silently does nothing if 1.7's portrait cache isn't a dictionary of dictionaries (check in IL) | UiTrims.cs 209-221 |
| E14 | bug-low | Grouped colonists drop out of the bar's list, so next/previous colonist keys skip them | GroupBar.cs 157-158 |
| E15/E16 | perf-low/cleanup | Grouped bar per-frame work (Title string per frame, BeginGroup/EndGroup per mini); MinorThreshold cache is 60 frames not 1 s; dead code | GroupBar.cs 99, 133, 230, 405-512 |
| E17 | bug-low (low confidence) | DrawFast never clears `globalDirtyFlags`: compare with vanilla's MapMeshDrawerUpdate_First | DrawFast.cs 121-131 |
| E18 | perf-low | DrawFast walks all ~4,000 sections twice per frame to find dirty ones; dirty bitset | DrawFast.cs 137-165 |
| E19 | bug-low | SpeedReadout polls `Input.GetMouseButton(0)` (may not work on Waylith); use the GUI event | SpeedReadout.cs 211 |
| E20 | perf-low | Camera prefix also runs on every OnGUI event | CameraFeatures.cs 50-51, 131-158 |

### F/G. Profilers, tests, tools (beyond 3.13)
F6, F9-F28 and G1-G3, G7, G9-G23 are in the area notes. Worth doing early: **G3** (GatherProbe swaps every
main-thread ClosestThing_Global validator at Priority.First and keeps doing so after the hitch catcher is set to 0;
use Priority.Last plus a `TickPhases.Collecting` check), **G12-G14** (test-day settings backup overwritten after an
abandoned run; "Stop the test" restarts the game; the Freezes test writes a real autosave into the player's rotation),
**G19/G20** (gen_settings drops second declarations on a line; gen_patchmap counts tests/probes as features).

## 5. Performance: where the measured time is, and what this audit adds

From the player's runs (findings.md 477-497, 2026-12-19): sim 4.4-4.7 ms/tick; mechanoids 0.42 ms tick + 0.16 interval
+ work searches 0.26 ms/tick with ~36 mechs; wealth recount now 10-17 ms per window; frame time outside the
simulation 11.3 → 15.6 ms with drawing flat; colonist bar 0.66-0.9 ms per OnGUI pass.

- **Frame time:** rank 1 (FrameCap) is the most direct lever on TPS at a fixed frame rate: every millisecond the
  controller fails to hand out is a millisecond of ticks lost. Log it before anything else.
- **Tick time:** nothing in the mod's code explains the mech cost; it needs the mech timers from the earlier review
  (#7). The work-search side (0.26 ms/tick) is where C1-1 (memory actually working) and C1-8/C1-9/C1-11/C1-12 (per-search
  overhead) apply.
- **Path search:** B3 is the only pure-CPU exact speed-up in a hot inner loop found; size unmeasured.
- **Memory/GC:** 3.6 (removed maps), C2-11 (25 MB per big map with caches off), E9 (closure per text measurement),
  D13 (list per map per tick), F4/F21/F22 (profiler allocations while on).

## 6. Suggested batches for the coding session

1. **v1.0.23, bug fixes, all small:** A1, A4/B5, C2-2, D8 (+D22), A3, 3.6 map purge + GameReset fields, C1-2..C1-5,
   C1-6 hardening, E5, E8, D3/D4/D18, D6, D10, G5, G8/A10, G4 settings checks. bugcheck clean.
2. **Measurement first:** E6 logging (budget, late histogram, work/wait split, vsync), F1/F4/F5(a) quick fixes, a
   forbid-clear counter for C1-1, `pending` logging for D2. One normal colony run.
3. **Then behaviour fixes informed by step 2:** FrameCap E2-E4 (+E1 if 15/20 FPS is wanted), C1-1, D1/D2/D12.
4. **Exact speed-ups:** B3 (with equivtest), C2-3 + C2-11, C1-8..C1-12, E9, A14, A15, B13, B4, D13-D15.
5. **Safety and labels:** D7, C2-4, A2/A17, B1/B8/A8, B2/G1/G2, C2-5, B7/C2-6/A11/D17 relabel with ADRs.
6. **Carried over:** calm A/B (#2, folds in G6), colonist bar picture (#6), mech timers (#7).

## 7. Rules for the coding session (from the repo)

- Read CLAUDE.md, spec/README.md and spec/rules.md first. Before hooking a method, run `python3 Tools/gen_patchmap.py`
  and check spec/patchmap.md and spec/overlaps.md (ADR-0025).
- **Ideas from other mods, never their code (ADR-0003).** Several items here came from the Kaj comparison: this report
  describes behaviour only.
- **Every decision, reversal or "no" from the player gets an ADR** (next number after 0061) and a line in
  spec/adr/README.md. Relabelling (B7, C2-6) and the Vanilla-safe trims question (A11/D17) need ADRs and the player's
  say.
- **Check every "(check in IL)" claim** against the decompile on D: (ADR-0058: after a game update ask the player to
  decompile).
- Exact features stay exact and self-checked (ADR-0006); new hooks stand aside when another mod patches the same code
  (ADR-0007/0028); trims labelled and off by default (ADR-0001); nothing touches saves except the two documented grid
  skips (ADR-0002); profilers/logs off and not installed while off (ADR-0005); keep code lean and reuse shared parts
  (ADR-0050).
- Every release: CHANGELOG entry, spec/open.md, features.md, `python3 Tools/bugcheck.py` clean, re-run
  `gen_settings.py` and `gen_patchmap.py` (explain new ⚠ rows in overlaps.md). Releases and tag pushes are the
  player's; prepare the zip and notes.

## 8. What could not be reached or verified

- **The game's code** (Assembly-CSharp 1.7, Harmony, CE, VGE, DBH, VMF): every behaviour claim marked (check in IL).
  The ones that decide whether an item is real: vanilla tick loop cap and stopwatch test (E1, E4); `CompForbiddable.PostSplitOff`
  and the Forbidden setter (C1-1); need/health beat gating with big deltas (D1/D2/D12); JobMaker pooling and
  Notify_Teleported stopping the pather (D3/D4); AlertsReadoutUpdate's `% 20` quest block (E8); what CellBeauty and
  NoStorageBlockersIn read (C2-3); bill ingredient tolerances (C1-2); where 1.7 places ice and gas writes (B1/B8);
  MapPawns holding its Map (C2-1, though snapshot pawns alone keep pawn graphs alive); Harmony prefix semantics (A2,
  A17); Assembly-CSharp version in generic type names (G1); `PortraitsCache` field shape (E13); globalDirtyFlags (E17).
- **Waylith's frame limiter and vsync behaviour** (E3/E6): only the logging in 3.1 can settle it.
- **No measurements were taken.** All costs other than those quoted from findings.md are estimates.
- **The player's raw CSVs** are on the PC; the run summaries in findings.md and the claude.ai notes were used.
- **Not re-checked by the lead:** items not marked [re-checked] were read and traced in the area review but not read
  a second time; each area note gives its confidence. The area notes also list "looked suspicious, concluded fine"
  items so they needn't be re-checked (e.g. FastSearch lazy reset across threads and map sizes is correct;
  ReservationIndex mirror is correct for any list edit; MoodTotalFast and WealthPriceMemo bit-exactness hold;
  FastListRemove keeps vanilla's order; all 202 settings are saved with matching keys; a fresh install matches
  Vanilla-safe for all 71 preset fields; every bool prefix checks `__runOriginal`).
