> Detail notes for area D of the Big Map Pathing v1.0.22 audit (eb97726), written by the area review.
> Main report: ../bmp-full-audit-2026-12-19.md. Items marked [re-checked] there were read again by the lead;
> the rest are as traced here. Game-code claims marked (check in IL) are unverified.

# Group D audit: wildlife/herd/world/save trims, CE / DBH / SBC / VMF compat, SpeedTrims, AllocBias

Repo: /home/user/src/BigMapPathing at eb97726 (v1.0.22). Review only; nothing was built or changed.
RimWorld 1.7 / CE / VGE / DBH code was not available. Every claim about their code is marked **(check in IL)**,
and the confidence rating takes that into account.

Severity order: the most important findings come first.

---

## D1. A big `delta` to `TickInterval` under-counts the parts of the game that run on fixed beats (deep wildlife, loner naps, herd release)
- **Severity:** bug-med. **Class:** trim.
- **Where:**
  - `WorldTrims.UpdateRate_Postfix` / `MaxRate_Postfix`, WorldTrims.cs 323-339:
    `int deep = (int)(baseInterval * Adaptive.DeepFactor); if (deep > __result && DeepEligible(__instance)) __result = deep;`
  - `HerdLod.PutBack`, HerdLod.cs 112: `tickDeltaRef!(f) = Math.Max(0, pending); // its next normal tick does the interval update with the time it missed`
  - `HerdLod` loner naps: `LonerNap = 600` (HerdLod.cs 56).
  - The herd fallback forces followers to `FollowerInterval = 600` (WorldTrims.cs 325, 334).
- **What is wrong:** the settings text (Mod.cs 808: "These updates are time-scaled, so hunger etc. progress at the same rate")
  and the loner comment (HerdLod.cs 53-55: "one interval update catches up needs, age, health and job expiry") both
  assume that every `TickInterval(delta)` consumer scales with `delta`. In 1.6 (check in IL for 1.7), several of them
  run on a fixed beat that is gated by `pawn.IsHashIntervalTick(N, delta)`:
  - `Pawn_NeedsTracker.NeedsTrackerTickInterval` runs `NeedInterval()` (a fixed 150-tick step) when `IsHashIntervalTick(150, delta)` is true.
  - `Pawn_HealthTracker.HealthTickInterval` runs hediff givers (hypothermia, heatstroke, ...) on a 60-tick beat and injury healing on a 600-tick beat.

  `IsHashIntervalTick(N, delta)` can only answer once, so a `delta` larger than N counts one beat where vanilla would count delta/N.
  - **Deep wildlife:** the slider goes up to 120 (Mod.cs 807) and `DeepFactor` up to 2.5 (Adaptive.cs 25, Level ≤ 3 at line 51), so the interval reaches 300.
    - Above 150, needs fall at 150/delta of the vanilla rate (half the rate at 300).
    - Above 60, the 60-tick hediff givers run at 60/delta of the rate. The Balanced value of 60 × 2.5 = 150 already halves hypothermia growth.
    - With `deepColonyAnimals` on, this also applies to colony animals.
  - **Loners:** each wake gives one `TickInterval(≈605+)`. That is one `NeedInterval` instead of 4, so food falls at about 1/4 of the rate and rest is gained at about 1/4 of the rate (rest gain also runs in `NeedInterval`). The 60-tick givers run at about 1/10 of the rate. D2 makes this much worse.
  - **Herd PutBack:** `pending` ≤ 600 gives the same under-count for the last stretch. Followers copy the leader's needs, so this matters less there.
- **Exact?** These are trims, but the documented promise ("rates stay the same") is not kept.
- **Suggested change:**
  - (a) Clamp the deep interval to `min(deep, 60)`, or to 150 if the 60-tick health beat is accepted, and rewrite the settings text.
  - (b) For loners and herd catch-up, run the missed beats by hand before `PutBack`: count the 150-tick boundaries crossed,
    `k = floor((now+h)/150) - floor((last+h)/150)` with h = the pawn's hash offset, and call `NeedInterval()` on each need `k-1` extra times. Optionally do the same for the 60/600 health beats. Alternatively, shorten `LonerNap` so that `pending` ≤ 150.
  - (c) Document what is still left out.
- **How to verify:** read `NeedsTrackerTickInterval` and `HealthTickInterval` in the 1.7 decompile. Then test in game: one wild animal with deep LOD at 120 × factor 2.5 against one at vanilla, and log `needs.food.CurLevel` over 2 game hours.
- **Effort:** S (clamp) to M (manual beat catch-up). **Risk:** low.
- **Confidence:** medium. The mechanism is certain once the 150/60 hash gating is confirmed in the 1.7 IL.

## D2. A loner's catch-up can be postponed and pile up over several naps (5-tick re-nap is shorter than the pawn's interval beat); `tickInterval` delegate is never used
- **Severity:** bug-med. **Class:** trim.
- **Where:** HerdLod.cs 56 `LonerRecheck = 5`; 157-159; 250-261 (`Renap`); 102 `lastInterval[f] = now - tickDeltaRef!(f);`; 44 / 579
  (`tickInterval` is created but never called; it is only read in `CanTakeOff`, line 90).
- **What is wrong:**
  1. When a nap ends, `PutBack` stores the missed time in `tickDelta`. The game then calls `TickInterval(tickDelta)` only on the pawn's own interval beat, which is every `UpdateRateTicks` = 15 ticks off-screen, or 60-300 with deep LOD.
  2. `Renap` naps the pawn again 5 ticks later. If the beat did not fall inside those 5 ticks, `TakeOff` folds the whole `tickDelta` back in (`lastInterval = now - tickDelta`), so the pending time carries into the next nap.
  3. Each cycle is 605 ticks, and 605 mod 15 = 5, so it can take up to 3 cycles before a window catches the beat (pending ≈ 1800).
  4. With deep LOD at 60 (Balanced/Max), 605 mod 60 = 5, so it can take up to 12 cycles (pending ≈ 7000 ticks). That single `TickInterval(7000)` then gives one `NeedInterval` (D1).

  Net effect: in the Max preset (lonerLod and deep 60 together), resting animals barely gain rest or lose food, so they keep re-napping and sleep far longer than vanilla. Age and records stay exact because they scale with delta.
- **Suggested change:**
  - Run the catch-up right away in `PutBack`, with the existing delegate (`tickInterval(f, pending); tickDeltaRef(f) = 0;`), together with the beat fix from D1.
  - Or make `LonerRecheck` ≥ the pawn's current `UpdateRateTicks` + 1, and only re-nap when `tickDeltaRef(f)` is small.
  - Either way, remove the unused delegate or use it.
- **How to verify:** debug-log `pending` in `PutBack` for loners with deep LOD on. Values far above 600 confirm the problem.
- **Effort:** S. **Risk:** low.
- **Confidence:** medium-high. This is traced in our own code. It assumes the game drives `TickInterval` from `tickDelta` on the `UpdateRateTicks` beat, which the code's own comments say (check in IL).

## D3. WanderJump tells jobs apart by object reference, but the game reuses Job objects from a pool (stale trip → teleport into a different job)
- **Severity:** bug-med. **Class:** trim (WanderJump, X / Max).
- **Where:** WanderJump.cs 32 (`Trip.job`), 109 `p.CurJob != t.job`, 188 `p.CurJob != t.job`, 211 `if (trips.TryGetValue(p, out var t) && t.job != newJob)`.
- **What is wrong:** `JobMaker` hands out pooled `Job` objects from a last-in-first-out pool (check in IL). `EndCurrentJob(..., canReturnToPool: true)` returns the old job to the pool, and the `TryFindAndStartJob` that follows usually pops that same object for the pawn's next job.

  When a waiting trip's GotoWander ends that way, these checks all see the same reference: `StartJob_Postfix → JobChanged` (`t.job != newJob` is false), `MapTick` (`p.CurJob != t.job` is false) and `Interrupt`. So the trip survives into an unrelated job. Then:
  - `Arrive` teleports the animal and calls `Notify_PatherArrived()` on the new job's driver (for example an Ingest goto toil counted as arrived 20 cells away).
  - `Touch → Interrupt → Walk` redirects a fresh Flee path to the old wander destination. This path is real: damage → `EndCurrentJob` → new Flee job (same object) → our TakeDamage postfix → `Interrupt`.

  `StartPath_Prefix` only clears a trip when the new job is itself GotoWander (line 65-66).
- **Suggested change:** store `job.loadID` (unique per `MakeJob`) and the def in `Trip`, and compare `p.CurJob?.loadID == t.jobId` at lines 109, 188 and 211.
- **How to verify:** read the 1.7 IL of `JobMaker.MakeJob` / `ReturnToPool` and `Pawn_JobTracker.EndCurrentJob`. In game, with Verify on, the "wander jump" check should never fail; also log `p.CurJobDef` at Arrive.
- **Effort:** S. **Risk:** very low.
- **Confidence:** medium (depends on the pool behaviour in 1.7).

## D4. Followers moved by `MoveHerd`, or with their trip dropped in `TakeOff`, are left with a GotoWander job and a stopped path follower: stuck after release
- **Severity:** bug-med. **Class:** trim (Herds and WanderJump).
- **Where:**
  - WanderJump.cs 149-154 `Place`: `p.Position = c; p.Notify_Teleported(endCurrentJob: false, resetTweenedPos: true);`
  - WanderJump.cs 157-174 `MoveHerd`: it calls `Place(f, c)` on followers and nothing else.
  - HerdLod.cs 95 `if (WanderJump.Any) WanderJump.Remove(f);`
  - HerdLod.cs 441-447: `CalmJob` lets GotoWander animals join herds.
- **What is wrong:** `Notify_Teleported` calls `pather.Notify_Teleported_Int()` → `StopDead()` (check in IL).
  - A follower that was walking a GotoWander (frozen mid-walk with `moving = true`) is teleported by the leader's jump and loses its path. Its job is not ended, and its Goto toil waits for `PatherArrival`, which never comes.
  - A follower that was waiting on its own jump trip when it joined a herd has the trip removed (HerdLod.cs 95). It is left in the same state.

  After the herd wakes, nothing restarts the path. `Heal()` only runs once per load (WanderJump.cs 98). Unless a constant think node overrides the job, the animal stands still. It also re-qualifies for herds (GotoWander is a calm job), so it can stay frozen indefinitely. The existence of `Heal()` suggests this state was seen after loads.
- **Suggested change:** when a pawn is put back (`HerdLod.PutBack`), and in `MoveHerd` after placing a follower that is on the tick list: if `CurJobDef == GotoWander && !pather.Moving && Position != CurJob.targetA.Cell`, either call `pather.StartPath(target, OnCell)` (as `Heal` does, with WanderJump's `bypass`) or `EndCurrentJob(InterruptForced)`.
- **How to verify:** Max preset, an off-screen herd of grazers. Force a release (select the leader) after a jump and watch whether followers resume moving. Also check in the IL whether `JobDriver`/`Toils_Goto` has any stuck fail-safe for `PatherArrival` toils.
- **Effort:** S. **Risk:** low.
- **Confidence:** medium (`StopDead` in `Notify_Teleported` and the missing fail-safe both need checking in IL).

## D5. HeldPawnsCache (an exact speed-up, on by default) keeps every removed map alive until the game is exited
- **Severity:** bug-med (memory). **Class:** exact.
- **Where:** WorldPawnTrims.cs 306 `private static readonly Dictionary<MapPawns, Entry> walked = new(); // ... GameReset empties it`; entries are added at 389.
- **What is wrong:** `MapPawns` holds a reference to its `Map` (check in IL; the `map` field). Nothing removes an entry when a map is removed. Each `Entry.snap` also holds pawns.
  - Every temporary map (caravan ambush, quest site, Anomaly pocket map, Odyssey gravship moves) that ever called `AllPawnsUnspawned` stays reachable, with all its grids, until `ClearAllMapsAndWorld`.
  - Long sessions grow memory. The player already chases memory and GC freezes (MemoryWatch, ADR-0032/0033).
- **Suggested change:** use `ConditionalWeakTable<MapPawns, Entry>` (already used for `CeLighting.states` and `WorldTrims.thin`), or prune entries whose map is not in `Find.Maps` on each `Changed()` burst or each `Walks % 256`.
- **How to verify:** count `walked` entries in the status after visiting and abandoning 3 temporary maps; a heap snapshot should show the old `Map` objects gone.
- **Effort:** S. **Risk:** none.
- **Confidence:** high.

## D6. Plant thinning (even and edge-first) can permanently remove unique wild plants (anima tree, Gauranlen trees, other special plants from mods)
- **Severity:** bug-med. **Class:** trim (off by default).
- **Where:** WorldTrims.cs 142-148 `IsWildPlant` (only checks `sown`, growing zone, home area); 186-190 (even thinning, `plant.Destroy(DestroyMode.Vanish)` with chance `1 - pct`); 231-236 (edge-first).
- **What is wrong:** naturally spawned special plants are not sown (check in IL / defs): the anima tree (`CompPsylinkable`, map-gen spawn) and wild Gauranlen trees (`CompTreeConnection`).
  - At 50% plants, each even-thinning pass gives such a tree a 50% chance to vanish. Over a few passes the loss is near certain.
  - The wild plant spawner does not regrow them.
  - These are not "simulation detail" (rule 1); this is lost gameplay content. Mod plants with comps (quest or special plants) are exposed the same way.
- **Suggested change:** only thin defs that the biome regrows (`map.Biome.AllWildPlants.Contains(def)` / `CommonalityOfPlant(def) > 0`), and skip any plant whose def has comps or a non-`Plant` thing class. Apply the same filter in `ThinEdgeFirst`.
- **How to verify:** a new map with an anima tree outside the home area, thinning at 30%; check the tree survives several passes.
- **Effort:** S. **Risk:** none.
- **Confidence:** medium-high.

## D7. SaveTrims (the only code allowed to change saves) checks the mod's save method by IL size only, then skips the whole method
- **Severity:** bug-low/med (safety: future data loss). **Class:** safety.
- **Where:** SaveTrims.cs 41 `Small(m, 140)`, 54 `Small(m, 160)`, 67 `Small(m, 130)`, 74-79 (byte-length test only); the prefixes `return false` from the whole `ExposeData` / `Expose_MuzzleGrid` (124-125, 138-139, 153-154).
- **What is wrong:** findings.md (2026-12-10) confirmed that these methods held only their grid at that time. At runtime, the only check is "body ≤ N bytes".
  - A VGE or CE update could add one more `Scribe_*` call to `MaintenanceAndDeterioration_MapComponent.ExposeData` (a component whose name suggests it holds more than a roof color) or to `DangerTracker.ExposeData`, and still stay under the limit. One Scribe call is about 15-25 bytes of IL.
  - The prefix would then silently drop that new data from every save in which the grid is empty: real save corruption, in the one place rule 4 allows save changes.
- **Suggested change:** fingerprint the method exactly. Compare a hash of `GetILAsByteArray()` with the known body (tokens differ between builds, so hash the opcode sequence plus the names of called methods and loaded fields), or require that the only `Scribe*` call in it is the one that writes the grid field. Better still: transpile to skip only that `Scribe` call instead of the whole method. Log and stand aside on any mismatch.
- **How to verify:** feed a modified copy of the method (extra `Scribe_Values` line) to the check in a unit test; it must reject it.
- **Effort:** S-M. **Risk:** low.
- **Confidence:** high (that the check is weak); the risk is a future one.

## D8. CE code compiled against CombatExtended.dll: a member that disappears in a CE update is only found at JIT time, and the fallback differs per class (exception on every call, or an exception into CE's bullet tick)
- **Severity:** bug-med (on a CE update). **Class:** safety.
- **Where:**
  - CeCompat.cs 29 `CeFast.Apply(h);` is not in its own try (lines 30-32 are). If it throws, CeLighting, CeLoadoutReuse and CeSuppression are never applied.
  - CeFast.cs 57-66 / 74-83: `catch { return true; }`, silent, with no `Guard.Trip`.
  - CeSuppression.cs 121-140: `try { ... } finally { ... }` with no catch.
  - ADR-0015 says "if a CE update breaks a member, the speed-up turns off with a log line".
- **What is wrong:** Harmony resolves the parameter *types* when patching, but fields and methods used *inside* a prefix are resolved when it is JIT-compiled at its first call.
  - If CE renames `AmmoLink.projectile`, `AmmoSetDef.ammoTypes`, `CompAmmoUser.CurrentAmmo` and so on, every call to `Cur_Prefix` / `Sel_Prefix` throws `MissingFieldException`/`MissingMethodException`, which is caught and retried on every call. `CurAmmoProjectile` runs for every shot, aim check and tooltip, so that is thousands of exceptions a second.
  - If `PawnsNearSegment`'s parameters change (`Recognise` checks only its name and declaring type, CeSuppression.cs 88-91), the `CeSuppression.Prefix` JIT fails inside `RayCastSuppression` on every bullet tick and propagates into CE: broken projectiles and error spam.
  - CeLighting is fine: it catches the error and trips its Guard.
- **Suggested change:**
  - In each `Apply`, inside the existing try, call `System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(...)` on every CE-typed patch method and helper (`Cur_Prefix`, `Sel_Prefix`, `Find`, `Check_Postfix`, `CeSuppression.Prefix`, `CeLighting.Before`, `CeLoadoutReuse.Prefix/Postfix`), so that member mismatches surface at startup and set `Aside`.
  - Make runtime catches trip the guard (`AmmoGuard.Trip("error: ...")`) instead of retrying forever.
  - Add `catch (Exception e) { Guard.Trip(...); return true; }` to `CeSuppression.Prefix`.
  - Wrap `CeFast.Apply` like the others.
- **How to verify:** build against a CE DLL with `AmmoLink.projectile` renamed (or use a fake stub assembly) and check that the speed-up stands aside with one log line.
- **Effort:** S. **Risk:** none.
- **Confidence:** high for the mechanism; how likely it is depends on CE's update habits.

## D9. CeLighting assumes CE keys its caches by `TicksAbs`; if the clocks differ, CE wipes the whole array on every lookup and nothing notices
- **Severity:** perf-high if triggered (bug-low likelihood). **Class:** safety / exact.
- **Where:** CeLighting.cs 161 `int now = Find.TickManager.TicksAbs;`, 190 `last = now;`; `Recognise` 110-132 checks the fields, `Array.Fill` and `-1` but not the clock.
- **What is wrong:** suppose CE compares `lastCoverTick` / `lastGlowTick` with `TicksGame` (or `GenTicks.TicksGame`), today or after an update (check in CE IL).
  1. Our prefix sets `last = TicksAbs`.
  2. CE sees `last != TicksGame`, does its full 4 MB wipe and writes `TicksGame`.
  3. On the next lookup we see `now != last` again, so CE wipes again: a full wipe per lookup instead of one per tick.
  
  The answers stay correct and the Guard (which only checks the array is all -1) keeps passing. `WipesAvoided` keeps counting, so the status says "working".
- **Suggested change:** in `Recognise`, require that each lookup's IL reads the same clock getter that `Before` uses (`get_TicksAbs`). Add a cheap runtime check too: a postfix (or the next `Before`) checks that `coverTick(tracker) == now` after CE's call, and trips if not.
- **How to verify:** read CE's `HighestCoverAt` / `GameGlowAt` IL; count `Array.Fill` calls per tick in a fight with CombatProfiler.
- **Effort:** S. **Risk:** none.
- **Confidence:** low that it happens today (it was presumably tested); high that nothing detects it.

## D10. HerdLod: a follower whose faction changes (self-tame incident) stays frozen off the tick list for up to 250 ticks
- **Severity:** bug-low. **Class:** trim.
- **Where:** HerdLod.cs 164-179 `HerdShouldWake`. The follower loop (171-177) checks `Destroyed/Spawned/Map/Dead`/distance but not `f.Faction`, `f.Downed` or `f.InMentalState`. `ShouldWake` (512) and `LonerShouldWake` (226) do check them.
- **What is wrong:** `Pawn.SetFaction` has no hook (check in IL). The "animal self-tames" incident picks any spawned wild animal, so a follower can become a colony animal that is not ticked until the next `Rebuild` re-sorts it as "busy".
- **Suggested change:** add `|| f.Faction != null || f.Downed || f.InMentalState` in the loop at line 174. Optionally add a postfix on `Pawn.SetFaction` → `Touch`.
- **Effort:** S. **Risk:** none.
- **Confidence:** high.

## D11. HerdLod: followers whose Ingest job was ended in `TakeOff` have no job, fail `Eligible`, and churn on and off the tick list every 250 ticks
- **Severity:** bug-low (perf churn and odd behaviour). **Class:** trim.
- **Where:** HerdLod.cs 97-100 (`EndCurrentJob(..., startNewJob: false)`), 441-447 `CalmJob` (a null job is not calm), 452, 116-124 `SyncTickList`.
- **What is wrong:**
  1. A grazing follower loses its job when taken off the list.
  2. At the next `Rebuild` it is not a candidate (`CurJobDef == null`), so `SyncTickList` puts it back.
  3. It picks a new job, often Ingest again.
  4. The next rebuild takes it off again and ends that job again.
  
  Each cycle re-registers its tickability and redoes the catch-up, and the animal never actually eats.
- **Suggested change:** treat `CurJob == null` as calm for pawns already in `off`, or give it a `Wait_MaintainPosture` job instead of none.
- **Effort:** S. **Risk:** low.
- **Confidence:** medium-high.

## D12. Herd followers with no hediffs never get hediff givers (hypothermia, heatstroke, toxic exposure from the environment)
- **Severity:** bug-low. **Class:** trim.
- **Where:** HerdLod.cs 194 `if (f.health.hediffSet.hediffs.Count != 0) f.health.HealthTickInterval(delta);`
- **What is wrong:** hediff givers run inside `HealthTickInterval` (check in IL), so a healthy follower in a cold snap never starts hypothermia while its leader does. That is the main winter effect on wild animals, and the WildlifeLod comments (179-181) point out it matters.
- **Suggested change:** call `HealthTickInterval(delta)` always, with the beat handling from D1, or document this.
- **Effort:** S. **Risk:** low.
- **Confidence:** medium.

## D13. WildlifeLod.NearPlayer allocates a new list per map per tick while far-hostile LOD or prisoner LOD is on
- **Severity:** perf-low (GC). **Class:** trim.
- **Where:** WildlifeLod.cs 44-56: `foreach (var l in playerPos.Values) l.Clear(); playerPos.Clear(); ... list = new System.Collections.Generic.List<IntVec3>();`
- **What is wrong:** the old lists are cleared and then thrown away, and a new list (plus backing arrays as it grows) is made the first time each map is used in each tick. That is about 360 lists a second at 6x, roughly 0.5 MB/s for a 50-pawn colony.
- **Suggested change:** keep the dictionary and reuse each map's list, with a per-map "filled at tick" stamp, e.g. `Dictionary<Map,(int tick, List<IntVec3>)>`.
- **Effort:** S. **Risk:** none. Exact.
- **Confidence:** high.

## D14. Deep wildlife LOD works out `DeepEligible` twice per pawn per tick (`UpdateRateTicks` and `MaxTickIntervalRate`)
- **Severity:** perf-low. **Class:** trim.
- **Where:** WorldTrims.cs 323-339. Both postfixes call `DeepEligible(p)`, which does `IsOnScreen` and, for other factions, `HostileTo`.
- **Suggested change:** cache the last answer per pawn and tick (`lastPawn`, `lastTick`, `lastResult`) in `UpdateRate_Postfix` and reuse it in `MaxRate_Postfix`, after checking how 1.7 calls the two getters (check in IL).
- **Effort:** S. **Risk:** none.
- **Confidence:** medium.

## D15. DaRocks re-checks every parked rock every 250 ticks through `FieldInfo.GetValue` (boxing and reflection)
- **Severity:** perf-low. **Class:** trim (compat).
- **Where:** DaRocks.cs 130-135 (`(int)fEmerging!.GetValue(comp)`, ...), called for each parked rock at line 165.
- **What is wrong:** 539 rocks × 4 boxed reflection reads per 250 ticks is about 2,000 allocations per check.
- **Suggested change:** build `AccessTools.FieldRefAccess`-style delegates once, the way `SaveTrims.BuildAnyRecent` does with Expressions, because the type is only known at runtime.
- **Effort:** S. **Risk:** none.
- **Confidence:** high.

## D16. `IdeoTrims.live` is not in GameReset; it keeps the previous game's Ideo objects
- **Severity:** bug-low (memory). **Class:** trim.
- **Where:** IdeoTrims.cs 22 `private static readonly HashSet<Ideo> live = new();`; GameReset.cs lists only `(typeof(IdeoTrims), "builtFor")`.
- **What is wrong:** after leaving a game, `live` still references its Ideos (precepts, role holders, which are pawns) until the next rebuild. With `idleIdeoSkip` off, that is forever.
- **Suggested change:** add `(typeof(IdeoTrims), "live")` to `GameReset.Fields`.
- **Effort:** S. **Risk:** none.
- **Confidence:** high.

## D17. `earlyMothball` and `idleIdeoSkip` change the simulation but are on in every preset, Vanilla-safe included, with no ADR
- **Severity:** cleanup (policy). **Class:** trim.
- **Where:** Presets.cs 21 (`idleIdeoSkip = true` under the comment "Exact speed-ups: on in every preset (same results as vanilla)"), 24 `s.earlyMothball = true;`; Mod.cs 48, 63; features.md labels `idleIdeoSkip` "T" and lists early mothball under "Nature (trims unless noted)". rules.md says trims are off by default; the only listed exception is Dark Ages rocks.
- **What is wrong:**
  - Early mothballing stops full ticks of awake world pawns before the game's own 15,000-tick check. That removes their Rand draws and any interval work (hediffs that allow mothballing, mind state), so the whole game's RNG stream changes. Aging is kept exact through the `TickMothballed` prefix.
  - Skipped `IdeoTick`s change when precept or ritual work runs; precepts that check `TicksGame % N` with N not dividing 2000 shift a lot, and any Rand inside shifts the RNG (check in IL).
- **Suggested change:** either record an ADR that they count as exact-enough (in the sense of ADR-0013), or switch them off in Vanilla-safe. Make the comment in Presets.cs and the "E/T" label in features.md agree.
- **Effort:** S. **Risk:** none.
- **Confidence:** high (that it is inconsistent).

## D18. `WanderJump.Heal` runs on every load even when wander jumps are off or never used
- **Severity:** bug-low. **Class:** trim leak into "off".
- **Where:** WanderJump.cs 97-98 `if (!healed) { healed = true; Heal(map); }` comes *before* the setting check at line 100; Heal is at 227-245.
- **What is wrong:** with the feature off, it still walks every wild animal on every map and calls `pather.StartPath` on any animal that has GotoWander, is not moving, and whose target ≠ its position. Usually there are none, but it is a change to vanilla behaviour while the feature is "off", and it runs on every load (WorldTrims installs the MapPostTick postfix unconditionally).
- **Suggested change:** run Heal only if wander jumps or herds were on in the session that wrote the save (not knowable), or at least only while `S.wanderJump || S.herdLod`. Most of the benefit is kept, and vanilla-safe installs never touch paths.
- **Effort:** S. **Risk:** none.
- **Confidence:** high.

## D19. The light tick runs `TickRare` on the pawn's own 250-tick beat; if vanilla's `Pawn.Tick` runs it on the global `TicksGame % 250`, a pawn can get 0 or 2 per window
- **Severity:** bug-low. **Class:** trim.
- **Where:** WildlifeLod.cs 280 `bool beat = p.IsHashIntervalTick(250);`, 291 `if (beat) p.TickRare();`. Full ticks (268-272) run vanilla `Pawn.Tick` with its own condition.
- **What is wrong:** in 1.4/1.5 `Pawn.Tick` used `Find.TickManager.TicksGame % 250 == 0` (check in IL for 1.7; the class comment says "on its exact tick"). If 1.7 still does, a pawn whose global-250 tick falls on a full tick and whose own beat falls on a light tick gets `TickRare` twice in that window; the reverse case gets none.
- **Suggested change:** use exactly the condition vanilla uses (read the 1.7 IL). If vanilla is global, use `TicksGame % 250 == 0` in the light tick.
- **Effort:** S. **Risk:** none.
- **Confidence:** low-medium.

## D20. The full-snow skip can delay a lazy Perlin creation that draws Rand (bit-exactness of an "exact" item)
- **Severity:** bug-low. **Class:** exact (`skipFullSnow`, on).
- **Where:** WinterTrims.cs 43-55.
- **What is wrong:** in 1.5, `AddFallenSnowAt` creates `snowNoise` the first time it is called, using `Rand.Range` for the seed, and that noise is not saved (check in IL). After loading a winter save, the first cells visited are full, so the skip delays the creation and the Rand draw to a later point, which shifts the RNG stream. The results themselves are unchanged. It is "same odds" at most (ADR-0013).
- **Suggested change:** check the 1.7 IL. If the lazy creation is there, call the original once per map (or create the noise up front) before skipping starts, or document it under ADR-0013.
- **Effort:** S. **Risk:** none.
- **Confidence:** low-medium.

## D21. HeldPawnsCache's change detection checks `is IThingHolder`; things whose *comp* is the holder are not counted as containers
- **Severity:** bug-low. **Class:** exact (Guard catches it eventually).
- **Where:** WorldPawnTrims.cs 360-361 `Item_Prefix(Thing item) { if (item is Pawn || item is IThingHolder) Changed(); }`, `Holder_Prefix(Thing __instance) { if (__instance is IThingHolder) Changed(); }`.
- **What is wrong:** the game's walk visits `ThingRequestGroup.ThingHolder`, which includes defs where *any comp* is an `IThingHolder` (`ThisOrAnyCompIsThingHolder`; check in IL): transporters, shuttles (`CompTransporter`), `CompThingContainer` things, and mod buildings.
  - Spawning or despawning such a thing while it holds pawns is not counted as a change. Today a skyfaller (`IThingHolder`) usually also despawns in the same chain, which saves it.
  - A mod that spawns a comp-holder that already holds pawns gives stale answers until the next self-check.
- **Suggested change:** in `Holder_Prefix` and `Item_Prefix`, also test `t.def.ThisOrAnyCompIsThingHolder()` (or cache per `def.index`).
- **Effort:** S. **Risk:** none.
- **Confidence:** medium.

## D22. CeFast has no late stand-aside check; CeLighting, CeSuppression and CeLoadoutReuse do
- **Severity:** bug-low. **Class:** safety.
- **Where:** CeFast.cs 34-41 (owners checked once, in `ExecuteWhenFinished`); there is no `LateChecks.Add` for it.
- **What is wrong:** ADR-0028 says stand-aside also covers late patchers. A mod that patches `CurAmmoProjectile` after loading, while our First-priority prefix answers and skips the original, is not noticed.
- **Suggested change:** add `LateChecks.Add("CE ammo to projectile", ...)` that sets `AmmoAside`.
- **Effort:** S. **Risk:** none.
- **Confidence:** high.

## D23. CeSuppression's `Recognise` does not check the two bool arguments of `PawnsNearSegment` (hard-coded `false, true` in our copy)
- **Severity:** bug-low. **Class:** safety.
- **Where:** CeSuppression.cs 86-101 (only the call names and the radius/strength floats are checked); 128, 130, 136 (`PawnsNearSegment(muzzle, destination, map, radius, false, true)`).
- **What is wrong:** if CE changes those flags, our copy still uses the old ones. The self-check at 130 calls CE's lookup *with our flags*, so it cannot notice.
- **Suggested change:** in `Recognise`, also require `ldc.i4.0` / `ldc.i4.1` immediately before the `PawnsNearSegment` call. Also check `PawnsNearSegment`'s parameter list (overlaps with D8).
- **Effort:** S. **Risk:** none.
- **Confidence:** high.

## D24. Aggressive mothball overrides *any* vanilla "don't mothball" reason that `Protection` doesn't list
- **Severity:** bug-low. **Class:** trim (off by default).
- **Where:** WorldPawnTrims.cs 123-133 (`if (__result || ...) return; ... if (Protection(p) != null) return; __result = true;`).
- **What is wrong:** the intent is to override only the hediff blocker (`DefPreventingMothball`). If 1.7 or a mod adds other reasons to `ShouldMothball` (check in IL for 1.7), they are overridden silently.
- **Suggested change:** only override when `preventing(wp, p) != null` (the delegate is already built at line 47) and `Protection(p) == null`.
- **Effort:** S. **Risk:** none.
- **Confidence:** medium.

## D25. CEDefer: CE's trackers stay empty for the whole of `GenerateMap`, including `map.FinalizeInit` and the post-generation steps
- **Severity:** bug-low (uncertain). **Class:** exact (`ceDeferMapGen`, on).
- **Where:** CEDefer.cs 36-38 (prefix and finalizer on `MapGenerator.GenerateMap`), 50-57.
- **What is wrong:** the docstring argues that the final lists come out identical, which looks right (stable sort by x of the last spawn order; despawned things are skipped). But any CE code, or another mod's GenStep, that queries CE's thing trackers *during* generation (spawn-near-things, turret ammo, CE's own map components in `FinalizeInit`) now sees empty trackers (check in CE). The CE things are also registered after `FinalizeInit` rather than before.
- **Suggested change:** confirm in CE's code that nothing reads these trackers during generation, and add that to the docstring. If something does, end the deferral at the start of `Map.FinalizeInit` instead of at the end of `GenerateMap`.
- **Effort:** S (reading). **Risk:** low.
- **Confidence:** low.

## D26. Small items
- **D26a** WorldTrims.cs 45-48 `RemoveExcessWildlife` does not skip animals in a Lord or tied to a quest (`p.GetLord() != null`, `p.questTags`). A herd-migration or quest animal can be vanished. It is only run from a button. bug-low.
- **D26b** WorldPawnTrims.cs 163 / 141: `mothballedAt` entries for pawns that were mothballed early and then discarded stay until there are more than 5000 entries or the game resets. When the list is cleared at 5000, the affected pawns get the full 15000-tick age on the game's next check. bug-low.
- **D26c** DaRocks.cs 154 `if (Aside) return;`: if `Aside` ever became true after rocks were parked, they would never be unparked. Today `LateChecks.RunOnce` runs before the first tick of the session's first game, so this cannot happen. Unpark everything on that transition anyway. cleanup.
- **D26d** HerdLod.cs 79 and 279: a new `List<Pawn>` is made per rebuild/disable, and `candidates.RemoveAll` allocates a closure (lines 295-304). This runs once per 250 ticks per map. perf-low.

---

## Files fully read (every line)
| File | Lines |
|---|---|
| Source/HerdLod.cs | 636 |
| Source/WildlifeLod.cs | 320 |
| Source/WanderJump.cs | 257 |
| Source/WorldTrims.cs | 340 |
| Source/WorldPawnTrims.cs (incl. HeldPawnsCache) | 401 |
| Source/SpeedTrims.cs | 115 |
| Source/WinterTrims.cs | 76 |
| Source/IdeoTrims.cs | 57 |
| Source/SaveTrims.cs | 160 |
| Source/AutosaveRealTime.cs | 64 |
| Source/DaRocks.cs | 182 |
| Source/CeCompat.cs | 47 |
| Source/CeFast.cs (incl. CeLoadoutReuse) | 205 |
| Source/CEDefer.cs | 83 |
| Source/CeLighting.cs | 203 |
| Source/CeSuppression.cs | 142 |
| Source/DbhCompat.cs | 84 |
| Source/SbcCompat.cs | 33 |
| Source/VmfCompat.cs | 41 |
| Source/AllocBias.cs | 96 |

Also consulted: GameReset.cs, Patches.cs 55-200, Mod.cs (settings, Scribe defaults, apply order), Presets.cs 18-30,
LateChecks.cs, Guard.cs 79-103, WorkScanFilter.cs 40-135, ThingProfiler.cs 120-170, Profiler.cs 365-385, Adaptive.cs,
spec/rules.md, features.md, findings.md (save grid note), ADR-0002/0010/0015/0019.

## Could not determine (needs the 1.7 / mod decompile)
- Whether `NeedsTrackerTickInterval` uses `IsHashIntervalTick(150, delta)`, and which beats `HealthTickInterval` uses (D1/D2/D12).
- Whether `Pawn.Tick` runs `TickRare` on `% 250` or on the pawn's own beat (D19); whether `MindStateTick`, `AbilitiesTick`,
  `MutantTrackerTick` or `GeneTrackerTick` (skipped on light ticks, which far hostiles get too) count down anything per tick. If they do, ability cooldowns and mutant timers of far raiders and shamblers run at 1/n speed.
- `JobMaker` pool behaviour and `Job.loadID` (D3); whether the Goto toil has a fail-safe for a stopped path follower (D4).
- The clock CE uses for `lastCoverTick` / `lastGlowTick`, `MuzzleRecord.createdAt` and `dangerArray` (D9). For SaveTrims a clock mismatch fails safe (the grid is saved).
- VGE `MaintenanceAndDeterioration_MapComponent.ExposeData` content today (findings.md says grid only).
- `AllPawnsUnspawned`'s holder set in 1.7 (D21).

## Looks suspicious but is fine (no need to re-check)
- **SpeedTrims:** the multiplier postfix logic (6→12 with neverSlowDown, then ×2 scaling) is consistent. The prefix at First and the finalizer at Last always pair up, so `simTicks` includes other mods' patches on `DoSingleTick` (intended). The speed.csv columns compute correctly; known item 3 (otherMsPerFrame includes the limiter wait) still applies.
- **CeSuppression:** reproduces `Except` exactly: the second sequence is fully read first, duplicates in the first are filtered through the same set, and order is kept. The only deviation is NaN `airborneSuppressionFactor` (`!(x > 0)` vs `x <= 0`), which does not matter in practice.
- **CeFast.Find:** matches CE's LINQ, including a null `projectile` on the first matching link falling back to `Verbs[0]`. No verbs, or a null result, defers to CE.
- **CeLoadoutReuse:** when another mod's earlier prefix throws, ours does not run and the finalizer sees `__state = false`, so the stack stays balanced. Keys include pawn, node and pick, so nested sorters never share scores.
- **DbhCompat:** NaN sewage falls through to the original, which does the same thing. The IL shape check is tight (no calls or stores before the branch, and a ≤8-instruction tail ending in `stelem.r4`).
- **SaveTrims:** a wrong clock for CE's `createdAt` / `dangerArray` can only make a grid look "not empty" (saved as before), never the other way round. Unity's approximate `Color !=` (1e-5) cannot matter for constant default colors.
- **HerdLod.DeSpawn_Prefix:** puts the pawn back while it is still spawned; the despawn then deregisters it. Correct.
- **WorldPawnTrims.TickMothballed_Prefix:** also intercepts HerdLod's direct `f.TickMothballed(delta)` (HerdLod.cs 192), but followers are never in `mothballedAt`, so this has no effect.
- **CEDefer.Flush:** dedupes using the last spawn index, skips despawned and destroyed things, and sorts by (x, index), which is what CE's repeated insertion produces.
- **AllocBias:** calibration runs from `Flush` outside any timer. A `CalibThing` with a null def is skipped by `ThingProfiler.Fin`. Only its own Harmony id is unpatched.
- **AutosaveRealTime:** counts only gaps under 1 s between ticks (pauses, menus and the save itself are excluded); permadeath keeps vanilla behaviour; it starts the game's own `DoAutosave`.
- **GameReset** covers HerdLod (all collections), WanderJump.trips, WildlifeLod.viewMap/playerPos, DaRocks.parked and WorldPawnTrims.mothballedAt. The gaps are D5 (only per map, within a game) and D16.
- **Scribe default 60 for `deepWildInterval`** (Mod.cs 316) while the initializer is 15: deliberate under ADR-0010 (the old default stays as the Scribe default).
- **SbcCompat / VmfCompat:** only add reviewed owners or patch classes; the settings say "Restart after changing", and the self-checks still compare against the patched game code.
