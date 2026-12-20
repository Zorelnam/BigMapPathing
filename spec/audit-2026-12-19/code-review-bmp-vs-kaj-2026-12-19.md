# Code review: Big Map Pathing vs Kaj (KajCore + KajFixes 2.6), aimed at improving Big Map Pathing

Written 2026-12-19. Review only: nothing was changed, built or pushed.

## How this was done, and its limits

- **Big Map Pathing:** the GitHub source at main `eb97726` (v1.0.22, 114 files, ~24.6k lines), read alongside the
  decompile of the DLL you sent. Read closely:
  - the frameworks: Guard/SelfChecks, LateChecks, Rewrites, Verify, Patches, Stats;
  - path search: FastSearch;
  - map and colony speed-ups: ColonyFast, ReservationIndex, FastListRemove, FastSpawnedRemove, MergeFast,
    WealthPriceMemo, MoodTotalFast, HeldPawnsCache, PawnListReuse, WorkScanFilter, SmallFast (comfortable temperature);
  - trims: WorkSkip, WildlifeLod, RefuelWake/BillWake;
  - drawing and frame rate: NearThings, UiTrims, FrameCap, SpeedTrims.
  The rest was covered by scans, all of it ran over the whole source: Harmony patch bodies for allocations and LINQ;
  error handling; main-thread guards; your own bug checker (clean, 116 marked exceptions).
- **Kaj:** the full ILSpy decompile (KajCore 28.7k lines, KajFixes 47.6k lines). I read the infrastructure in depth:
  - the error guard;
  - live fix switching (FixSet);
  - memo epochs;
  - map-change counters;
  - the Bloodhound A/B profiler.
  I also read every fix that overlaps Big Map Pathing, or whose idea ranks high on your data.
- **Your data:** the six end-game colony write-ups, spec/findings.md, open.md, features.md, ADR-0053/0056/0060, the
  v1.0.22 run at the end of the modding chat. The raw CSVs are on your PC; I used their summaries.
- **Not verifiable here:** the game's own code. No RimWorld assemblies are in this workspace (your decompile is on
  D:). Every claim about vanilla behaviour below is marked **(check in IL)**, and should be confirmed before building.
- **Classes used below:** exact (same results as the game), trim (changes simulation detail), drawing (visual only),
  tooling (tests and logs), safety (error handling and compatibility).

## 1. Ranked improvements

Ranked by value on your measured colony, then by risk. Effort: S = an hour or two, M = a session, L = more.

| # | Improvement | Where | Class | Evidence and expected benefit | Effort | Risk |
|---|---|---|---|---|---|---|
| 1 | Fix the work search memory remembering the giver that produced the job as "found nothing" | WorkSkip.Issue_Postfix | trim (bug fix) | See 2.1. On Balanced/Maximum (your setting) a colonist can skip a work giver that just gave it a job for 600 ticks (1,500 with the keyed memory) | S | low |
| 2 | Calm, interleaved on/off measuring | TestRunner, profilers | tooling | Your runs differ by colony state: 262 → 177 → 145 TPS from visitors, mechs and fights. You already have to compare feature rows, not TPS. Kaj's Bloodhound pauses events and switches each improvement on and off in short shuffled windows on the same save. See 2.2 | M | none for play |
| 3 | Steady frame rate: don't halve the tick budget for one long tick; recover faster; log the budget | FrameCap.Update_Postfix, SpeedTrims.Flush | exact (TPS) | See 2.3. One late frame (a 17-48 ms wealth recount, a goodwill tick) can cut the tick budget by up to half, and it grows back 0.5 ms per frame. "otherMsPerFrame" includes the frame limiter's wait, so a low budget shows up as unexplained time outside the simulation. This may be part of the +4 ms/frame in the v1.0.22 run (hypothesis) | S | low |
| 4 | Reservation speed-up that works alongside Vehicle Map Framework | ReservationIndex | exact | See 2.4. In your game the fast checks stand aside on CanReserve, CanReserveStack, TryGetReserver, ReservedBy and FirstRespectedReserver, because VMF prefixes them (findings.md). Kaj speeds up the scan inside the game's own methods instead, so VMF's redirect still applies and there's no copy of CanReserve to maintain. Benefit unmeasured: reservation checks run in every work and haul search | M | low-med |
| 5 | Central error guard: an exception from one of our patches switches that feature off | new, using the patch-method → feature map | safety | See 2.5. Many replacing prefixes have no try/catch and no Guard (FastListRemove, FastSpawnedRemove, FastGas, FastIce, region moves, NearThings, beauty, storage cells). A throw there repeats on every call, costs time and fills the log. Kaj's guard blames the right fix from the stack and turns it off | M | low |
| 6 | Colonist bar drawn into a picture a few times a second, live while the mouse is over it | GroupBar / new drawing feature | drawing | You measured the bar at 0.66-0.9 ms per OnGUI pass, two passes per frame, plus 0.2-0.5 ms for our grouped bar's postfix. At your 30 FPS cap that time comes out of ticks. Estimate +1-1.5 ms per frame for ticks, about +5-8% TPS at 30 FPS. Kaj's colonistBarCache does this, but steps aside only for Colony Groups, so ours must include GroupBar | L | medium |
| 7 | Mech costs: feral-check reuse, mech work-search checks, door path-cache clear | new (see comparison file 5b) | exact / trim | 36 mechs: tick 0.42, interval 0.16, work searches 0.26 ms/tick. Needs timers first | S-M | low |
| 8 | Make the beauty and full-storage caches exact, then drop their age limits; fix the change counter overflow | ColonyFast (Cells, Beauty_Prefix, Store_*) | exact | See 2.6. Both now lag on purpose (≤500 / ≤250 ticks, "E~"). Kaj's list of change hooks closes the holes, so the caches could keep values until a real change: more hits, and no lag | S-M | low |
| 9 | Comfortable-temperature memo keyed by the pawn object, not thingIDNumber | SmallFast.Comfy_* | exact | The one failure (-39~30 remembered, 16~26 fresh) is a naked pawn's base range. A key that can't collide removes one possible cause for free; your R1 rule warns about id keys. See 2.7 | S | none |
| 10 | Validity-first global search runs the job check twice for every candidate that passes | ColonyFast.GlobalValidator_Prefix | exact | The prefix calls the validator, then returns true, so the original runs CanReach and the validator again **(check in IL)**. Reorder it like ValidateThing_Transpiler, or call CanReach from the closure's fields | S | low |
| 11 | Re-run the late "another mod patches this" checks, not just once per session | LateChecks.RunOnce | safety | Kaj switches fixes on and off while the game runs, and so do our own UiHooks. Anything patched after the first game start is never seen. Re-run at every game load; for replacing prefixes, also every few seconds, like ReservationIndex does | S | none |
| 12 | Stand aside only for patches that can change our answer; accept known-harmless shapes | LateChecks.Others callers (mood total, wealth prices, merge, held pawns, apparel) | safety / coverage | A foreign postfix on the outer method still runs on our result, so it needn't turn us off. Kaj's mood total recognises a known group-postfix shape and calls it itself. Today any postfix turns the feature off | S | low |
| 13 | Install trims' hooks only while they're on | Patches.Apply (Pawn.Tick wildlife prefix, wind, steady effects, PushHeat, snow/sand, ThinFilth, fire chance, gas, fish, plant spawner...) | safety / speed | Off trims still sit in the call path. Other performance mods' stand-aside logic sees them: Performance Overhaul and Kaj step back from methods we hook even when our feature is off. Use the UiHooks.Sync pattern with a Harmony id per feature, as Kaj does | M | low |
| 14 | One shared "what changed" counter service | BillWake, RefuelWake, WorkSkip, HeldPawnsCache, PawnListReuse, starving memo | lean code (rule 6) | Kaj has MapChange and Memo epochs for walkability, forbidding, power, items made, buildings built. One service replaces several sets of hooks, and fills RefuelWake's documented gap (doors, walls) | M | low |
| 15 | "Copy report" button for a feature that turned itself off | Overview tab | tooling | Kaj's Report.Copy puts the error, the stack and the mod list on the clipboard. Useful once v1.0.18+ is public | S | none |
| 16 | Watch target mods for updates, not just the game | GameWatch, CompatAuto | safety | Kaj puts a fix on trial when its target mod updates. Fingerprint the Combat Extended, DBH, VMF and VGE methods we patch, and put those entries on probation (every use checked) after an update | S-M | low |
| 17 | Cross-tick stat cache for a short list of stats (optional) | new, near StatProfiler | trim | ADR-0053 measured same-tick repeats (≤0.058 ms/tick), not reuse across ticks. Kaj caches a list of stats with a wait that doubles while spot checks agree, and recognises light/room/terrain-dependent stat parts. The ceiling from your data is all stats at 0.375 ms/tick; realistic perhaps ~0.1 | M | medium |
| 18 | Small clean-ups | see section 3 | various | Allocation, thread and edge-case items, each tiny | S | none |

## 2. Details for the top items

### 2.1 Work search memory: the producing giver can be remembered as empty (WorkSkip)

**What the code does**
- **Issue_Postfix:** it assumes "JobGiver_Work returns from inside the loop as soon as a giver yields a job, so that
  giver is the last one evaluated". Every giver in `evaluated` except the last is then remembered as having found
  nothing.
- **What the game does (check in IL):** JobGiver_Work.TryIssueJobPackage keeps the best target across all givers with
  the same `priorityInType`. It only stops when the next giver has a different priorityInType, or the list ends, and
  then builds the job from `scannerWhoProvidedTarget`.
- **The bug:** when several givers share a priority (hauling, doctoring, cleaning, crafting benches...), the giver that
  produced the job is often not the last one evaluated. It gets remembered as "found nothing" and skipped in that
  pawn's next searches for `workSkipTicks` (600 on Balanced/Maximum), or for `workSkipKeyedTicks` (1,500 on
  Maximum) while its list is unchanged. Givers that found a farther target are also remembered as empty.

**Kaj's version (Optimization_WorkTypeBackoff, after-search hook)**
- It reads `job.workGiverDef`; the game sets it on the job it returns.
- It excludes that giver, and every giver with the same priorityInType, from the backoff.
- It does nothing while the pawn has prioritized work (`mindState.priorityWork.IsPrioritized`).
- It tracks nesting depth and resets in a finalizer. Ours has no finalizer, so an exception mid-search leaves
  `searchingPawn` set (minor).
- It uses an epoch so that any change resets every backoff, and the wait doubles on repeated empty searches.

**Fix**
- **In Issue_Postfix:** remember a giver as empty only if it isn't `__result.Job?.workGiverDef` and doesn't share that
  def's priorityInType.
- **In Active():** skip while `pawn.mindState.priorityWork.IsPrioritized`.
- **Hooks:** add a finalizer that clears `searchingPawn`.

This is a gameplay correctness fix for a trim you run.

### 2.2 Measuring: calm, interleaved A/B (Bloodhound's method)

**The problem in your data:** two-session runs drift. Visitors arrived (other humanlike pawns 8.3 → 16.7 ticking),
there were fights, the mech count changed (6.5 → 36) and RG_ArcticDrak alone cost 1.28 ms/tick. ADR-0060 dropped
"idle settlements" partly because the timers' own cost on 293 calls couldn't be separated.

**What Kaj does (HoundAb, HoundCalm, HoundNoise, HoundGate)**
- **Calm mode:** it pauses incidents, game conditions, weather changes, quests and danger slowdowns for the test
  (IncidentWorker.TryExecute, Storyteller.TryFire, GameConditionManager.RegisterCondition, LetterStack, TimeSlower).
- **Switching:** every improvement gets a quick on/off switch, a flag where possible and unpatch/repatch otherwise.
- **Windows:** fixed-length windows run in shuffled order, two passes, and each window logs its alignment with the
  250- and 2,000-tick rhythms (TickRare/TickLong).
- **Cleaning the numbers:**
  - warm-up;
  - waiting for the game speed to settle;
  - a noise check;
  - spike frames kept out of means and listed separately;
  - timer cost measured per call (an empty loop, best of 3) and subtracted.

**For Big Map Pathing**
- Almost every exact feature already reads its setting on each call, so A/B needs no unpatching: flip the setting
  between windows (AB BA AB...) inside one session on one save.
- A "calm" option in the test menu (prefixes on incident execution and condition registration, active only during the
  test) removes most drift.
- This answers "is it worth it?" questions without leaving temporary idea timers in the code (rule 6).

### 2.3 Steady frame rate: the tick budget falls fast and recovers slowly (FrameCap)

**How the budget adapts now (Update_Postfix)**
- **When a frame is late:** if a frame was more than 1.5 ms late, BudgetMs drops by half the lateness, capped at half
  the budget in one step.
- **When frames are on time:** BudgetMs grows by only 0.5 ms per on-time frame where ticks used all their time.
- **Spikes:** one long tick makes a frame late however small the budget was, for example a wealth recount (median 10-17
  ms, worst ~48 ms after v1.0.20), the 1,000-tick goodwill recalculation or a raid spawn. The next frames then get up to
  half the tick time, and need 20-30 frames to grow back.

**Why it can look like unexplained time**
- speed.csv's `otherMsPerFrame` = (wall time − simulation time) / frames.
- That includes the frame limiter's wait (Application.targetFrameRate).
- A depressed budget therefore shows up as "time outside the simulation" with no profiler explaining it.
- That matches the v1.0.22 session 2: sim per tick down (4.66 → 4.40 ms), frame time outside sim up (11.3 → 15.6 ms),
  drawing and interface flat.

**Suggestions**
1. **Log first** (cheap): the average BudgetMs, the share of frames judged late, and frames whose ticks stopped at the
   budget versus at the speed limit. Write them to speed.csv, so the next run confirms or rules this out.
2. **Ignore one long tick:** measure the longest single tick of the frame (SpeedTrims already times every tick), and
   subtract its overrun before judging the frame late.
3. **Recover faster:** grow multiplicatively (for example +10% per on-time frame), or remember the budget before the
   cut and return to it after N on-time frames.

### 2.4 Reservations alongside Vehicle Map Framework (ReservationIndex)

**How it works now**
- CanReserve and CanReserveStack are answered by a copy of the game's code (CanReserveFast) with the scans removed.
- The other checks answer "not reserved" directly.
- Both overrule a prefix that redirects `ref __instance` to another map's manager.
- Hence v0.94.3's stand-aside per method, which in your mod list (VMF) turns off exactly the checks used most.

**How Kaj does it (Optimization_ReservationCheck)**
- It transpiles the game's own methods: each place that reads `reservations.Count` to loop goes through a helper.
- The helper returns 0 when the target isn't in a set of reserved targets.
- The game's code, and any prefix that switched the manager, run as usual; the scan just ends at once.

**Adopting it would:**
- keep the speed-up on alongside VMF;
- delete CanReserveFast, which would otherwise need re-checking after game updates;
- keep the answers exact (the same loop runs whenever the target is reserved).

**Keep from ours:**
- the incremental index (mirror walk);
- main-thread-only updates (ADR-0041). Off the main thread, the helper should return the real count (no index read),
  as now.

### 2.5 Central error guard

**How Kaj does it**
- It adds one finalizer (priority 0) to every method its fixes patch.
- On an exception it finds the original method in the stack (Harmony.GetOriginalMethodFromStackframe).
- It blames the fix whose patch method is in the stack, or, if the error came from inside a transpiled body, the only
  fix that transpiled it.
- It switches that fix off after the current frame.
- It writes a report entry.

**Cost:** a finalizer runs on every call, so it isn't free on hot methods.

**For Big Map Pathing**
- **Cheaper variant:** wrap the bodies of our replacing prefixes in a shared `Safe(featureId, ...)` helper. Or add the
  finalizer only to methods where our patch replaces the original and has no catch of its own.
- **On a throw:** trip that feature's Guard (create Guards for the features that lack one) and log once.
- **Today:** an exception in e.g. FastListRemove.RemoveSwap or ColonyFast.Position_Prefix propagates into the game
  every time it happens.

### 2.6 Beauty and storage caches: exact instead of lagging (ColonyFast)

**Holes in the beauty cache**
- **What it hooks now:** cell things (RegisterInCell/DeregisterInCell), stack splits and merges, terrain changes
  (DoTerrainChangedEffects), SetRoof (everything) and room rebuilds (everything).
- **What Kaj also hooks** (Optimization_RoomBeautyPerCell):
  - CompQuality.SetQuality;
  - FogGrid.Unfog, UnfogWorker, Refog and ClearAllFog;
  - PollutionGrid.SetPolluted;
  - TerrainGrid.RemoveGravshipTerrainUnsafe and ResetGrids;
  - RoofGrid.RemoveRoofUnsafe;
  - Thing.GetBeauty for classes whose beauty can change by itself (always computed fresh).
- **The result today:** fog, pollution, quality and gravship terrain changes are seen only when the 500-tick age runs
  out.

**Holes in the storage cache:** stacks that shrink in place, without SplitOff or TryAbsorbStack (Kaj's list):
- CompDissolution.TriggerDissolutionEvent;
- TendUtility.DoTend (medicine used where it lies);
- LordToil_Siege.Init;
- PsychicRitualToil_InvokeHorax.ConsumeRequiredOffering.

A cell can read "full" for up to 250 ticks after room appears.

**Counter overflow**
- **The risk:** `Cells.counter` is an int bumped on every cell change (every pawn step bumps twice). In a long session
  on a 1000×1000 map with hundreds of moving animals, it can pass 2³¹ (roughly 10-20 hours at high TPS, estimate).
- **What happens after the wrap:** stamps go negative, so `stamp <= at` can call a changed cell fresh.
- **Bound:** today the age limit bounds the damage, but it matters once the limit is removed.
- **Fix:** use long, or clear the arrays on wrap.

With these closed, both caches can keep values until a real change: more hits, and "E~" becomes "E".

### 2.7 Comfortable-temperature memo key (SmallFast)

**The failure**
- The self-check failed once: remembered -39~30, game 16~26.
- 16~26 is the base range with no clothes counted.
- **Two candidate causes:**
  - a different Pawn object carrying the same thingIDNumber in the same tick (a mod's pawn copy or a temporary pawn);
  - clothes removed without Notify_ApparelChanged **(check in IL)**.

**Fix:** keying the per-tick dictionary by the Pawn object (reference comparer) removes the first cause, costs nothing,
and follows your own R1 rule. If it fails again, the logged caller will separate the two.

## 3. Smaller findings in Big Map Pathing

- **HeldPawnsCache.Get_Prefix/Get_Postfix:** `SequenceEqual` on every reuse allocates an enumerator. A Count check plus
  a for loop does the same with no allocation (~0.1 calls/tick, so tiny).
- **Stats.AddSearch:** ~8 Interlocked operations per path search on shared counters from several worker threads.
  Thread-local sums flushed every 5 s would avoid contention (tiny).
- **FastGas/FastIce Tick_Prefix:** a lambda passed to `Sweep` each tick may allocate a closure per tick per map (tiny).
- **PawnListReuse:** drops its list on world/map pawn registration and deaths. Pawns moving into caravans,
  transporters or holders are caught only by the self-check. Reusing HeldPawnsCache's change version (rule 6)
  would cover them.
- **WorkSkip:** keyed by `thingIDNumber << 20 | def.index` (fine). No finalizer: see 2.1.
- **spawnedUnordered (E~):** changes map.spawnedThings order. Worth one IL check whether anything saves or iterates in
  that order where ties matter (labelled already; low).
- **FastSearch:** reviewed line by line against its own claim. The lazy reset is correct per thread (a node is reset
  the first time a search touches it, whichever thread wrote it before). The speed-aware and terrain-aware estimates
  are trims you accepted (ADR-0001/0018).

## 4. What Big Map Pathing already does better than Kaj (keep it)

- **Self-checks against the game's own code** for every exact feature, with bit comparison (mood total, wealth). Kaj
  only spot-checks a few caches and relies on its error guard.
- **Stand-aside discipline:** Kaj patches over other mods. Its mood update prefix ignores `__runOriginal`, so with
  another mod's prefix running first the update runs twice.
- **Exactness claims that hold:**
  - Kaj's apparel tag cache stores one roll of a random test (ApparelRequirementTagsMatch rolls Rand.Value; your Dec 15
    self-check found this), so it isn't exact. Your v1.0.5 fix leaves those to the game.
  - Kaj's failed-search memory answers "none" to every caller of ClosestThing_Global for a while: gameplay-changing,
    and on by default.
- **Defaults:** trims are off until a preset turns them on. Kaj has idle-animal tick skipping, a minimum pawn interval
  rate, slower ideology and world-object ticks and more world-pawn mothballing on by default, and most aren't flagged
  as gameplay changes.
- **No network calls.** Kaj reads a pause flag from its author's server (only with Error Reporter installed).
- **Things Kaj doesn't have:**
  - the lazy-reset path search;
  - connectivity upkeep;
  - IL reading of mod stacking rules (MergeFast);
  - the held-pawns container cache (Kindred and Isekai 0.28-0.43 → 0.01 ms/tick);
  - the goodwill fix;
  - CE loadout reuse;
  - drawing near the view.

## 5. Kaj review notes (for reference)

**Architecture**
- **Fix objects:** each fix has a key, a switch, a gameplay flag, a target mod and install/reset actions. It is
  installed with its own Harmony id, so it can be unpatched while the game runs.
- **Master switch:** a "disable all" button.
- **Error guard:** see 2.5.
- **Fix trials:** after a target mod updates, a fix goes on trial and comes back on if its error returns.
- **Bloodhound:** see 2.2.
- **Job veto check:** it warns when a mod blocks JobOnThing but not HasJobOnThing.
- **Patch replacement:** for four mods, Kaj removes that mod's Harmony patch and puts its own faster version in.

**Risks noticed in Kaj's code**
- **Mood update** (Optimization_MoodThoughtUpdate.UpdatePrefix): it doesn't check `__runOriginal`, so it does double
  work when another prefix already did the update.
- **Apparel tag cache:** not exact (see section 4).
- **Simulation trims on by default and not flagged as gameplay:**
  - idleSkip (idle animals' full tick every Nth tick);
  - pawnRate (minimum interval rate);
  - tick.ideoThrottle;
  - worldTick;
  - tick.mothballWide.
- **Error guard cost:** its finalizer stays on every patched method for the whole session, a small cost on every
  call.
- **Patch replacement** depends on the exact patch methods of the target mods.

**Overlap with Big Map Pathing:** see the comparison file, section 4.

## 6. Suggested order if you build any of this

1. **WorkSkip fix (#1):** small, and it fixes behaviour you run today.
2. **Frame budget logging (#3, step 1):** then one normal "Where the time goes" run to confirm or rule out the budget
   theory.
3. **Calm A/B test mode (#2):** after this, every other candidate here can be measured cleanly on your colony.
4. **Mech timers (#7), then the reservation transpiler (#4) and the error guard (#5):** measured with #2.
5. **The rest:** by measured value. Colonist bar picture (#6) is the largest frame-time item, but also the most work.

## 7. Brief for the coding session

This section is written for another Claude session to work from directly. Line numbers are for
Zorelnam/BigMapPathing main at `eb97726` (v1.0.22).

**Ground rules:** follow the repo's CLAUDE.md and spec/rules.md.
- **Ideas from Kaj only, never its code (ADR-0003):** this report describes behaviour, not code.
- **Check every game-code claim marked (check in IL)** against the decompile on D: before building.
- **Bookkeeping:** add an ADR for each decision, run bugcheck, update features.md and CHANGELOG.

### Item 1. WorkSkip: the producing giver remembered as empty (bug, trim)

**Files and lines:** `Source/WorkSkip.cs`
- `Active` at line 61;
- `Issue_Prefix` at line 71;
- `Issue_Postfix` at line 78, where line 85 has `int n = __result.Job != null ? ev.Count - 1 : ev.Count;`.

**Check in IL first:** `JobGiver_Work.TryIssueJobPackage`.
1. Within one `priorityInType`, the loop keeps evaluating scanners after the first target, and keeps the best target in
   `scannerWhoProvidedTarget`. It breaks only when priorityInType changes with a target in hand.
2. The returned job gets `job.workGiverDef` set to that giver's def.
3. NonScanJob returns at once.

**Change**
- **In Issue_Postfix:** replace the "all but the last" rule. When `__result.Job?.workGiverDef` is set, skip remembering
  any evaluated giver whose `def == workGiverDef` or whose `def.priorityInType == workGiverDef.priorityInType`. With no
  job, keep remembering all of them, as now.
- **In Active():** return false while `pawn.mindState?.priorityWork?.IsPrioritized == true`.
- **Finalizer:** add one to the TryIssueJobPackage patch that clears `searchingPawn` and `evaluated`, so an exception
  can't leave them set. WorkScanFilter.Work_Finalizer is the existing pattern.

**Verify:** on the test colony with Maximum, count how often a remembered giver equals the next job's workGiverDef
(should be 0 after the fix). Watch the hauling and cleaning work types.

### Item 2. Calm, interleaved A/B in the tests (tooling)

**Files:** `Source/TestRunner.cs` (class at line 30), `Source/TestDay.cs` and the tests menu.

**Change**
- **New test, "A/B on your own colony":**
  - Pick the features to compare.
  - Each one's setting flag is flipped between fixed windows (for example 2,500 ticks) in a shuffled AB/BA order,
    two passes, in one session on one save.
  - Record ms per tick per window from the existing SpeedTrims tick timer.
- **"Calm" switch:** while the test runs, block new incidents and game conditions with prefixes installed only for the
  test and removed after:
  - IncidentWorker.TryExecute, or Storyteller's firing;
  - GameConditionManager.RegisterCondition;
  - TimeSlower.SignalForceNormalSpeed.
- **Clean the numbers:** a warm-up window first, frames with a tick over N ms kept out of the means and listed
  separately, and each window's position relative to the 250- and 2,000-tick rhythms noted.
- **Timer calibration:** measure the profiler's cost per call once (an empty loop, best of 3) and subtract it from
  inner timers. That would settle cases like "world objects 0.077-0.107 including timer cost".

**Verify:** run the same A/B twice. The per-feature difference should agree within the noise the test reports.

### Item 3. Steady frame rate budget (exact)

**Files and lines:** `Source/FrameCap.cs`
- `Update_Postfix` at line 97: line 118 cuts the budget by up to half when late; line 119 adds 0.5 ms.
- The pan budget has the same pattern at line 113.
- `Source/SpeedTrims.cs` writes speed.csv: header at line 109, `otherMsPerFrame` includes the frame limiter's wait.

**Step 1, logging only:** add columns to speed.csv:
- the average BudgetMs;
- the share of frames judged late;
- the longest single tick per frame (SpeedTrims.Tick_Finalizer already times every tick);
- the share of frames where ticks stopped at the budget, against the speed's tick limit.

Ask for one normal run, and compare a low average budget with the high `otherMsPerFrame` windows.

**Step 2, only if step 1 shows it:**
- Before judging a frame late, subtract the overrun of the longest single tick in it beyond the budget.
- Recover multiplicatively (for example +10% per on-time frame where ticks used all their time), or go back to the
  pre-cut budget after N on-time frames.

### Item 4. Reservations alongside Vehicle Map Framework (exact)

**Files and lines:** `Source/ReservationIndex.cs`
- `CheckOthers` at line 58, `Apply` at line 81, `Skip` at line 152;
- `CanReserveFast`, a copy of the game's CanReserve, at line 238, used at line 227.

**Check in IL first:**
- In each of IsReserved, TryGetReserver, FirstRespectedReserver, IsReservedAndRespected, ReservedBy,
  OnlyReservationsForJobDef, ReserversOf, CanReserve, CanReserveStack and IsAlreadyReserved, find where the method
  loops over `this.reservations` (reads `List<Reservation>.Count`).
- Find which argument holds the target.

**Change**
- Replace the skipping prefixes with a transpiler on those methods. It routes the loop's `reservations.Count` read
  through a helper: `ReservedCount(list, this, target)`.
- The helper returns 0 when the index says the target isn't reserved. It returns `list.Count` otherwise, and always off
  the main thread (keep ADR-0041's main-thread-only index).
- The game's code then runs unchanged, including any prefix that switched `__instance` to another map's manager.
- **Stand aside only for other transpilers** on those methods; prefixes no longer matter.
- **Delete CanReserveFast** and the per-method prefix stand-aside.
- **Keep:** the incremental index (`Update` with the mirror) and the paranoid-mode comparison.

**Verify:**
- With VMF active, the status line should show the speed-up on for all methods.
- Run the reservation self-check and the paranoid comparison.
- Do a vehicle interior work test (pawns inside a vehicle's map working outside).

### Item 5. Central error guard (safety)

**Files:** a new shared helper, probably beside `Source/Guard.cs`.
- **Features with no Guard and no catch** in their replacing prefixes:
  - FastListRemove.Prefix;
  - FastSpawnedRemove.Prefix;
  - FastGas.Tick_Prefix;
  - FastIce.Tick_Prefix;
  - ColonyFast.Position_Prefix, Beauty_Prefix, Store_Prefix and Mood_Prefix;
  - NearThings.

**Change**
- Give each of those features a Guard.
- Add one finalizer per patched game method where our patch skips the original. On an exception it walks the stack,
  maps our patch method's declaring type to its Guard, and Trips it (logged once).
- The exception still goes to the game for that one call; the feature is off from the next call.
- Cost: a finalizer is a call on every invocation, so add it only to methods with replacing prefixes, not to every
  hooked method.

**Verify:** a dev-mode test that throws from one feature's prefix once should show only that feature turned off on the
Overview tab, with one log line.

### Item 6. Colonist bar as a picture (drawing)

**Files:** `Source/GroupBar.cs` (ColonistBarOnGUI prefix/postfix), plus a new drawing feature.

**Idea (Kaj's colonistBarCache, described):**
- Render the whole bar (portraits, mood and health bars, weapon icons, our groups) into a RenderTexture five times a
  second.
- Re-render at once when the selection, highlight or layout changes.
- Draw that picture in between.
- While the mouse is over the bar, or a colonist is dragged, draw it live as now, so clicks, hovers and tooltips are
  unchanged.

**Measure:** ColonistBarOnGUI ms per frame before and after with the UI profiler. Today it's 0.66-0.9 ms per pass and
two passes, plus 0.2-0.5 ms for our grouped bar.

**Default:** off until measured. Visual lag up to 0.2 s (an interface option, per your defaults).

### Item 7. Mech costs (measure first)

**Timers to add, via the existing idea-timer pattern:**
- the mech feral check (the comp tick's `CanGoFeral` path);
- mech work searches broken down per work giver;
- `ReachabilityCache.ClearForHostile` on door open and close.

**Data:** 36 mechs; tick 0.42, interval 0.16, work searches 0.26 ms/tick.

**Then:**
- an exact reuse of "can't go feral" that resets on overseer or control changes;
- a door clear that checks each pawn's hostility once per door instead of once per cache entry.

### Item 8. Beauty and storage caches exact; counter overflow (exact)

**Files and lines:** `Source/ColonyFast.cs`
- change tracking set up at line 32;
- `Cells.counter` is an int at line 166, bumped at line 191;
- `BeautyMaxAge = 500` at line 223;
- `StoreMaxAge = 250` at line 290.

**Change**
- **Beauty:** add `BumpAll`/`Bump` hooks for:
  - CompQuality.SetQuality;
  - FogGrid.Unfog, UnfogWorker, Refog and ClearAllFog;
  - PollutionGrid.SetPolluted;
  - TerrainGrid.RemoveGravshipTerrainUnsafe and ResetGrids;
  - RoofGrid.RemoveRoofUnsafe.

  Treat cells holding things whose class overrides GetBeauty, or whose beauty stat has non-standard stat parts, as
  uncacheable (check in IL which apply).
- **Storage:** add Bump hooks for in-place stack changes:
  - CompDissolution.TriggerDissolutionEvent;
  - TendUtility.DoTend;
  - LordToil_Siege.Init;
  - PsychicRitualToil_InvokeHorax.ConsumeRequiredOffering.

  Grep the game for other `stackCount -=` writes outside SplitOff.
- **Counter:** make `counter`, `global` and the `*At` arrays long, or clear every array when the counter nears
  int.MaxValue.
- **Once a run shows no beauty or storage self-check reports:** raise or remove the age limits, and change features.md
  from "E~" to "E".

### Item 9. Comfortable temperature memo key (exact)

**Files and lines:** `Source/SmallFast.cs`, dictionary at line 236, used at lines 252 and 275.

**Change:** `Dictionary<Pawn, FloatRange>` with `ReferenceEqualityComparer.Instance`, still cleared per tick. Drop the
R1 marks.

**Verify:** the existing self-check. If it trips again, the logged caller now points at a missing apparel
notification, not an id clash.

### Item 10. Global validator runs the job check twice (exact)

**Files and lines:** `Source/ColonyFast.cs`, `GlobalValidator_Prefix` at line 387.

**Check in IL first:** the shape of `GenClosest.ClosestThingReachable`'s local function `GlobalValidator`.

**Change:** reorder it with a transpiler, like `ValidateThing_Transpiler`, so the job check runs once. Or, in the
prefix, read the closure's map, root, peMode and traverseParams fields (compiled getters, as for `validator`), call
CanReach yourself, and return false.

### Item 11. Late checks only once per session (safety)

**Files and lines:** `Source/LateChecks.cs`, `done` at line 21, `RunOnce` at line 26.

**Change:** run the checks at every Game.FinalizeInit (each load), not once per session. For features whose prefix
replaces the original, also re-check on a slow timer, like ReservationIndex's 10-second check. They only ever turn
things off.

### Item 12. Stand aside only for patches that can change our answer (coverage)

**Callers of `LateChecks.Others`:** MoodTotalFast, WealthPriceMemo, MergeFast, HeldPawnsCache, ReqApparelFast,
PawnListReuse.

**Change**
- On the outer method, count only skipping prefixes (non-void return), transpilers and finalizers. `OthersBeyondInputPrefixes`
  already exists, so ignore postfixes there too: they run on our result.
- On inner methods our fast path no longer calls (e.g. MoodOffsetOfGroup), any patch still counts.
- Optionally recognise known harmless shapes, as MergeFast does for stacking rules.

### Item 13. Hook trims only while on (safety and speed)

**Files and lines:** `Source/Patches.cs`
- Pawn.Tick wildlife prefix (priority 1000) at line 73;
- wind at line 80;
- ground weather at line 88, followed by fires, filth, conditions, gas, fish, plant spawner, UpdateRateTicks and
  MaxTickIntervalRate.

**Change:** move each trim to its own Harmony id with Sync(on) / Sync(off) on setting change, following the UiHooks
pattern. Exact speed-ups can stay always installed.

**Why:** Vanilla-safe users pay nothing for off trims, and other performance mods' "someone else patches this" checks
stop seeing our dormant hooks.

### Items 14-18 (smaller)

- **14. Shared "what changed" counters:** one static service (items appeared, buildings, walls and doors, forbid,
  zones and areas, pawn containers). BillWake, RefuelWake, WorkSkip, HeldPawnsCache, PawnListReuse and the starving
  memo would read it instead of hooking separately.
- **15. "Copy report" button per Guard on the Overview tab:** reason, stack, mod list and BMP version to the clipboard.
- **16. GameWatch:** also fingerprint the patched methods of Combat Extended, DBH, VMF and VGE. After a change, put
  that CompatAuto entry on probation (every use self-checked).
- **17. Optional trim, cross-tick stat cache for a short list of stats:** measure the cross-tick upper bound first (all
  stats 0.375 ms/tick top-level today).
- **18. Clean-ups:**
  - `Source/WorldPawnTrims.cs` lines 375 and 390: replace `SequenceEqual` with a Count check plus a for loop.
  - `Source/Stats.cs` line 61 `AddSearch`: thread-local sums instead of Interlocked per search.
  - FastGas/FastIce: avoid a per-tick closure in `Sweep`.
