# Plan: fast "does this pawn have X" lookups (hediffs, genes, skills, needs)

Status: **step 1 built (LookupCounter, v1.0.0, profileLookups; on in the Low TPS preset), waiting for a "where the time goes" run** (2026-12-10, player: "Yes, lets count"). Idea seen in RimTurbo v1.3.0 (FastModdedLookupsPatches).
We take the idea only, not its code (ADR-0003).

## The question
Colonists and other humans cost ~1.0 ms per tick on the test base (42 humans). Each time the game or a mod asks one of
these, it walks the pawn's whole list, comparing each entry's def:
- `HediffSet`: `HasHediff` (3 overloads), `GetFirstHediffOfDef`, `TryGetHediff` (2), `GetHediffCount`;
- `Pawn_GeneTracker`: `HasActiveGene`, `GetGene`, `HasGene`, `HasXenogene`, `HasEndogene`;
- `Pawn_SkillTracker.GetSkill`;
- `Pawn_NeedsTracker.TryGetNeed` (4 overloads).

Kindred's vampires and werewolves carry many conditions and genes, and many mods ask these questions in stat parts,
thoughts and every-tick comps. **How much of the 1 ms this is, nobody knows yet.** So: measure first, build only if
it's worth it.

## Step 1: count (one test run, no change in play)
A counter added to the existing pawn profiler, off by default. It is on in the Low TPS preset, so "where the time goes"
picks it up. For each method above, per 5-second window, it writes `profile_lookups.csv` with:
- **Calls per tick**, split by who is asked about: colonists, other humans, animals, others.
- **Entries walked per call**: the position of the match, or the whole list when the def isn't there (a miss costs
  the most). This is the real work the game does.
- **List length**: average and largest.
- **Who calls it**: the top 10 calling methods (and their mod), from a stack sample on every 4,096th call.
- **Estimated cost** = entries walked × ~2 ns, compared with the tick time. One offline microbenchmark (a
  `List<Hediff>` def-compare loop on this runtime) gives the ns per entry, so the estimate isn't a guess.

These methods are short. A timer on each call would cost more than the call itself, so we count instead of timing.
The counter is a few increments per call.

**Inlining check:** the JIT may inline small game methods into their callers, and an inlined call never reaches a
Harmony hook (ADR-0015). If a method shows 0 calls when it clearly must run (`GetSkill` during work), we note it.
Inlined calls can't be sped up by a hook either.

**Decision rule:** build step 2 only if the estimated total is at least **0.05 ms per tick** (5 % of the humans'
cost), or if single calls walk 30+ entries often enough to show up in the stutter log. Otherwise we write the numbers
into findings.md and stop. The rule is the player's to change.

## Step 2 (only if step 1 says so): the lookup tables (exact)
- **Per pawn list, a small index:** def → position(s) in the list, in list order.
  - Lists of 8 or fewer entries keep the game's own loop; small lists are faster to walk than to look up.
  - Index built lazily on the main thread, the first time a long list is asked.
- **Always current:** the index remembers the list's change counter (`List._version`, the same check our map-labels
  speed-up uses). Any add, remove or reorder of the list, by the game or by any mod, makes the next question rebuild
  it. Nothing has to be "notified".
- **Live checks stay live:**
  - `mustBeVisible` (hediffs) and "is active" (genes) can change without the list changing (stage, overrides). The
    index only says *where* the candidates are; each candidate is checked live, in list order, exactly like the game's
    loop.
  - `GetFirstHediffOfDef` returns the same first match. Duplicate defs keep their order.
- **Threads:**
  - Lookups may run off the main thread: stat calculations and path-data threads (ADR-0041).
  - The index is immutable once built; a new one replaces it.
  - Off the main thread, a stale or missing index falls back to the game's loop; it is never rebuilt there.
- **Other mods:** stands aside per method while another mod patches it (LateChecks.Others, re-checked at game start).
- **Self-check (Guard):** now and then the game's loop runs too and must give the same answer. On the first
  difference only this speed-up turns off.
- **Saves:** nothing saved. The index lives in a weak table next to the pawn and is cleared when a game is left
  (GameReset).
- **Overlaps to explain in overlaps.md:**
  - SmallFast already hooks `HediffSet.DirtyCache` and `Pawn_GeneTracker.Notify_GenesChanged`.
  - PawnProfiler times `HediffSet.DirtyCache`.
  - Neither touches these lookup methods.
- **Setting:** `fastPawnLookups` (exact, on), Speed tab. Feature row in features.md and an ADR.

## Step 3: measure the gain
The same "where the time goes" run with step 2 on. Compare the humans' Pawn.Tick/TickInterval ms/tick, the entries
walked (should drop to ~1 per call), self-checks and TPS.

## Cost
- Step 1: about an hour of work, then one 13-minute test run.
- Step 2: a day's work and one test run.
- If step 1 shows little, we stop there and lose only the run.
