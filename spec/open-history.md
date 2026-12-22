# Old open items, up to v1.0.51 (history, nothing here is pending)

> Moved here on 2026-12-22 as it stood. What is still open was carried over to [open.md](open.md).

_Last updated: v1.0.39 (2026-12-21, mod update watch); before that v1.0.35 (presets include the bar picture, ADR-0073); before that v1.0.30. The 2026-12-19 audit was verified item by item and built in eight parts
(v1.0.23-v1.0.30, ADR-0062..0065); every verdict is in spec/audit-2026-12-19/TRACKER.md. Long write-up: claude.ai
project doc claude/audit-2026-12-19-verification.md. Earlier history below._

## Waiting for the player (2026-12-21, after v1.0.50)
- **v1.0.51 is in the game folder** (22 Dec 10:28, same bytes as the build; probably a git pull) and ran two test sessions, 10:35 and 10:48: 3 grids watched, 65 patches OK, no exceptions, no self-check trips, no watch warnings. **Still to do: one save in a quiet colony** (Compatibility tab, "Skipped so far" must go up; then load it), then the player publishes the prepared release v1.0.51.
- **Screenshot of the game's own "Frame profiler"** (dev mode, debug actions, General) at full speed: splits the ~10 ms/frame outside ticks into work and waiting (E6; asked 22 Dec, VERDICTS-speed-ideas.md).
- **After a big fight:** read `ReloadTurrets` in work_givers.csv (NEW-1); build only if scans often take several ms.
- **Next battle test:** also time JobGiver_TakeAndEquip.TryGiveJob (NEW-4); time AverageSharpArmor inside CE's ApplySuppression (CE-S2); build only if it is over half of the 21 us.
- **Comfortable temperature memo (SPEED-B):** the game already caches it within the tick; removing it with its 8 forget hooks was offered on 22 Dec.
- **v1.0.50 to see in play:** alert arrows steady (Balanced only), wild animals amble normally off-screen, no new errors.
- **Exosuit Framework gantry work searches** (22 Dec 10:35/10:48: 42% and 46% of work-search time again) grew to ~0.15 ms/tick (22 Dec, about half of all work searching, ~5% of a tick): offered to the player as the next speed item.
- **Look at the bar picture once** on a game without [LFS]/[LTO] bar mods (v1.0.48 fixed its flicker; it has never been seen working since v1.0.38).
- **On a 1000x1000 map only:** audit 2026-12-22 SPEED-2 (table wiped per path update, 0.23 ms) and SPEED-3 (whole-map cost grids): read `requests`, `gatherMsPerSec`, `gridJobs` before building.
- **Release v1.0.44 published by the player** (2026-12-21, tag v1.0.44 at 659cd19 on main; zip checked by SHA-256, identical to the prepared one). Its "Not tested in game" line is wrong: v1.0.44 itself had not run in game; corrected wording offered to the player.
- **Mod update watch acts again (v1.0.49).** One normal start that loads the colony is still wanted; no "Mod update watch" warning should appear.
- **v1.0.43 meditation trim**: off unless set (Colony tab) or Maximum speed pressed again. Optional check: a test day with it at 30 should show the "Meditate toil step <MakeNewToils>b__16_2" row drop to about 1/30.
- **v1.0.41 test day spoiled** by the mod update watch bug (fixed in v1.0.42): session 1 ran without four CE speed-ups, session 2 hung loading. Re-run it with v1.0.42.
- **Test day with v1.0.41** ("where the time goes" on your colony, both sessions): the new Meditate / Wait timers in
  the pawn profile (session 2, detailed timers on colonists) decide the next exact fix. Also: a normal play session on
  v1.0.40+ before preparing a new GitHub release (last published v1.0.17).

## Earlier the same day (after v1.0.34)
_v1.0.33-v1.0.34 built the audit suggestions the player picked (F27, K5, K13, K4, K8, K7, K6, K2; ADR-0067..0072).
Nothing since v1.0.30 is tested in game._
- (partly done 2026-12-21 10:02-10:27: no errors, K4 confirmed, calm A/B +10.4% but noisy; see findings. Colonist bar picture: player saw no
  difference (passes). 12:20-12:45 profiled run: mechs not worth building (K7 closed); v1.0.38 lets the picture run
  alongside Simple Baby Carry and Kindred (ADR-0074); with LFS Colonist Portrait on it stays aside.)
- **One test run with v1.0.34** on the colony, then:
  1. Normal play for a few minutes: the Overview tab's "Error guard" line should say "none so far"; the log should
     show "Fast reservation checks: no other mod hooks them, all on" (or name only transpilers/late prefixes) now
     that they run after Vehicle Map Framework's (K4); self-check lines for "Beauty memo" and "Full storage cells
     memo" should pass (they are exact now and turn off on any difference, K8).
  2. Colonist bar as a picture (K6, Interface tab, off): set 250 ms and **look at the bar closely**: right way up?
     see-through edges, mood bars, selection brackets, hovering, dragging to reorder, right-click. If anything looks
     wrong, it gets removed (ADR-0071). The UI profiler's ColonistBarOnGUI row shows the saving.
  3. Calm A/B (K2, mod settings > Tools tab, under "Run a test now", with the colony loaded): "Calm A/B speed test" (~2-4 real minutes, nine
     game hours, no events). Result in calm_ab.txt and the log. Don't save the game afterwards.
  4. Mechanoids (K7): the pawn profiler's "Colony mechs: CompOverseerSubject.CompTick" row, and with detailed timers
     set to "colony mechanoids", what their work searches cost; the map profiler's door/pawn cost grid rows. Fixes
     are decided after that run.
- **Done 2026-12-21:** K16 built (v1.0.39, mod update watch, ADR-0077); K12 dropped (ADR-0076). After a mod update
  the log may name a speed-up that is off: re-check that mod's changed method, then the player presses "Accept the
  changed mod code". K14 (refactor, ADR-0051), K15 (convenience), K17 (stat
  values can change unhooked, ADR-0053) and F8 (profiler-only, risky during async generation) judged not worth it.
- **Still open from the audit (player decision):** K12 loosen stand-asides for outer-method postfixes (needs the
  log's stand-aside lines first); K14 shared change counters; K15 copy-report button; K16 fingerprint CE/DBH/VMF/VGE
  methods (reuse CopyPins); K17 cross-tick stat cache (measure first); F8 map generation timers only during
  generation.
- **Known not done (reasoned in the tracker):** E6 work/wait split (needs a coroutine on Waylith), F5 per-pair time
  calibration, F11 lock/Interlocked removal, F18 exact job-creation billing, E15 portrait/weapon caches, E18 dirty
  section set, K18 Sweep closures, G15 cosmetic test-base items.
- **After a game update (ADR-0058, ADR-0065):** ask the player to decompile, re-check every copied method, then move
  CopyPins.CheckedBuild to the new build (until then those speed-ups stay off on the new build, by design).

## Earlier (2026-12-19)
_Last updated: v1.0.20 (2026-12-19; v1.0.17 published). End-game colony focus (ADR-0052); v1.0.4-1.0.17 measured and built
from six colony runs: required clothes fix, stack merging (walk skip, mod stacking rules, work list filter), mood total,
CE loadout reuse, colony bar threshold, pawns-in-containers cache (ADR-0054; trade ships counted since v1.0.17), stat
reuse not built (ADR-0053), 15/20 FPS steady choices (ADR-0055), measured-and-dropped list (ADR-0056), one-class work
lists removed (ADR-0057), damage-flash portrait redraw limit (v1.0.16). Long write-ups: claude/endgame-run-2026-12-15.md,
claude/endgame-run-2026-12-16.md, claude/endgame-run-2026-12-16-v1013.md. Older history in earlier project docs._


- **v1.0.20 confirmed (2026-12-19 16:38/16:50 run, findings):** wealth memo self-checks 532 + 517 passed, recount
  median 36.9 -> 17.0 / 9.9 ms. Next: offer removal of the v1.0.18 idea timers (rule 6); ask about the mechanoids.
- (done) **v1.0.20:** the player runs "Where the time goes on your own colony" once more to confirm the wealth base-price
  memo: the status line "Wealth recount: base prices worked out once" (self-checks, prices reused) and the
  [idea v1.0.18] rows (ForceRecount ms per recount should drop by ~10 ms). Then offer to remove the v1.0.18 idea timers
  (rule 6). Colony mechanoids: 36 ticking per tick now (6.5 on Dec 16); ask the player whether that's expected.
- (done, ADR-0060) **v1.0.18 (measurements):** the player runs "Where the time goes on your own colony" (two sessions, ~26 min). Read:
  profile_pawns.csv [idea v1.0.18] rows (wealth recount base prices inside recounts and distinct pairs; world objects;
  quest reservation checks; quest manager tick; style scan; haulables cell checks; DoBill JobOnThing repeats),
  profile_ui.csv (Alert.Recalculate repeats in one frame; FloatMenuMap/GetOptions), and the test results line
  "right-click menu A/B". Build what passes the bar (≥ 0.05 ms/tick, or most of the wealth spike); everything exact,
  self-checked, on by default. Plan: claude/mod-updates-2026-12-19.md.

- **Now (after v1.0.17):** nothing pending. v1.0.17 published; check run clean; the player reports the game "runs
  faster" in normal play. Next work: the player's call. Known leftovers: the PRF caretaker drone in the colony copy
  still fails to path home from (160,146) to a rebuilt station at (264,169) (~2,000-2,500 warnings a session; the
  player can remove the rubble or the station); the wealth recount (35-53 ms every ~25 s, item valuation, no exact fix).
- (done) **Next:** the player runs "Where the time goes on your own colony" with v1.0.14 (one-class list check, BulletCE.Impact
  and Thing.MarketValue timers). Candidates after it: the wealth recount items step, our grouped bar's DrawMini
  (0.26 ms/frame), MapGizmoUtility.MapUIOnGUI (0.46 ms/frame). A PRF drone fails to path home 600-1400 times per
  session (player can fix it in game).
- **v1.0.14 run done (11:22/11:34):** corpse list stands aside (another mod hooks the job check), wealth recount cost is
  item valuation (no exact cheap fix), CE collision = bullet hits (closed). Player deleted the drone station in the
  live game; the test copy still has it (re-copy to see it). One-class list code removed in v1.0.15 (ADR-0057). Next:
  drawing: v1.0.16 throttles damage-flash portrait redraws (DrawMini's cost was RenderPortrait while flashing);
  MapUIOnGUI not built (game caches per frame; only while selected). Next: the player's call.

### History of this round (2026-12-15/16)
- **End-game colony test (v1.0.4, ADR-0052):** first run done 2026-12-15 17:22 (findings.md). New order is in the
  Docs ideas doc ("End-game colony results and the new order"):
  1. Fix ReqApparelFast (self-check trip).
  2. Idle ticks release.
  3. Job choice scoring and the mood dedups.
  4. Stack merging and corpse hauling.
  5. Measure the faction manager tick and drawing (frame/UI profilers).
  v1.0.5 built:
  1. ReqApparelFast fixed (random alternate-tag requirements left to the game).
  4. Stack merging (MergeFast).
  5. Timers: faction manager parts, job choice scoring, mood total, colonist detail and frame/UI in session 2 of the
     end-game test.
  Session 2 (2026-12-15 18:16): the idle-tick parts are small (not built). Built in v1.0.6:
  - MergeFast now runs alongside mod stacking rules.
  - Mood total dedup.
  - Goodwill worker timers.
  Open, waiting for the player:
  - The goodwill recalculation spike (~105 ms every 1000 ticks): the next run names the worker.
  - Job choice: built in v1.0.7 as a Compatibility-tab entry (CE loadout check once per job choice; player's request).
  - Colonist bar: v1.0.7 reads the mood-color threshold once a second; timers on the bar's parts show what is left.
- **Performance ideas:** the Docs "Big Map Pathing: performance ideas from other mods (Dec 2026)" and
  claude/perf-ideas-ranking-2026-12-15.md. Next to build per the player: still to choose (proposed: the "idle ticks"
  release first).

## Older state (1000×1000 test base, 2026-12-08/09)
Moved out of this file (it keeps only what is open): the v0.93.2 stutter-test state, the closed "low TPS was the
Vanilla Expanded mods" item and the gravship-arrival freeze notes are in findings.md and the project docs
(claude/stutters-2026-12-08-part7.md, claude/testday-2026-12-09.md, claude/experiment-plan-2026-12-08.md).

## Decisions waiting on data or on the player
- **Fast pawn lookups: closed** (0.0025 ms/tick measured, ADR-0047).
- **Next round done (ADR-0044).** Open from it: measure "Faster map labels" now running alongside Field Tents
  (expected ~0.8 ms/frame less; summary line "faster map labels"). World pawns, Wildlife LOD, CE shooting positions:
  decided (no change). Next drawing candidates: DrawDynamicThings 1.0 ms/frame, colonist bar 0.52, map components'
  per-frame updates 0.43 (by mod), alerts 0.28.
- **OOM at test start: fixed and confirmed (10:28 run, v0.99.11).** Peak +2.4 GB for ~10 s instead of +9 GB kept;
  23.6 GB at the end instead of 32.7; no OOM; TPS unchanged. Closed.
- **Hunting check vs VMF: works (09:22 run).** 2 self-checks; HunterHunt 88 → 20 ms avg, max 418 → 94 ms.
- **v1.0.2: likely cause fixed.** 2026-12-10 evening, 1h47 on 1.0.2 (19:24-21:12): no DoBill error. Confirm once more in the next test run, then close.
- **(v1.0.2 note)** The DoBill error came with billStorageFirst on (player's
  settings): the outside-search wait hit the second ask of the same tick (JobOnThing after HasJobOnThing). If the error
  still shows after 1.0.2, go back to the candidates below.
- **(was) Watch:** "WorkGiver_DoBill provided target TableButcher but yielded no actual job" once in 2 of 4 runs on the new
  test base (21:51, 22:45; not in 08:26): HasJobOnThing said yes, JobOnThing no, for the butcher table. Candidates: billFastFail /
  billPrecheck (ours, exact, self-checked), or the other JobOnThing hooks (Fortified, Mend, Goblins, VMF). If it
  repeats, run one test with billFastFail and billPrecheck off.
- **21:55 results (findings.md):** work-giver totals were overstated ~25× (cumulative CSV); DA rocks confirmed. **Next
  candidate: CE hunting freezes** (HunterHunt 310 ms per search, max 2.26 s): CanFindHuntingPosition only needs a yes/no,
  but runs the full best-position search with CE's line of sight. Built in v0.99.7 (ADR-0040, player: yes); waiting for a "where the time goes" run (rebuild the base first for the v0.99.6 site fix). Also watch the one
  "WorkGiver_DoBill ... yielded no actual job" error.
- (older) **v0.99.0 built (ADR-0036, ADR-0037): waiting for the player:** (Dark Ages rocks trim is on Auto since v0.99.1)
  then (on the OLD base, for the before/after; then "Rebuild the test base only" for guns, bench, game research) "where the time goes" again (same BMP-test-base save) and compare with 20:19: work_givers.csv for
  DoctorFeedHumanlikes / BreastfeedBaby / BottleFeedBaby / Tend* ms per scan, profile_things.csv for DA_MineableSteelBeetle,
  self-check lines. Next candidates from the same table: EBSG / DBH / Hemogen givers, StudyInteract, DoBillsCook with no
  ingredients, DeconstructForBlueprint; world pawns kept awake by Kindred_SunShroud (0.37 ms/tick).
- **Result 20:29 (findings.md):** work searches that never find a job are the largest single target (0.94 ms/tick
  of 1.25 in a working colony); next: recognise the "scan every pawn on the map" work givers and answer the empty
  ones without walking ~900 pawns (exact). Also: test base research bench placement and a vanilla research project.
- (older) **Next (2026-12-09 19:56, player: "whats next?"):** one click on "where the time goes" (v0.97.2; from v0.98.0 it first builds BMP-test-base, the colony with a working base, ~5 min more). Tick now ~2.8 ms
  (Arrivals/Freezes sessions 18:17-18:40): pawns ~1.1 ms, MapPostTick 0.82 (map components 0.37, steady environment
  cell visits 0.24 = 150 cells/tick at 1.5 µs, wild plant spawner 0.10), WorldTick 0.34, TickList Long 0.16, other
  ticking things ~0.5. World and things have no breakdown with the 164-mod list yet. Then pick the largest exact target.
- Comfortable-temperature memo: its self-check failed once (13:25, Kaleun); default stays on (it turns itself off
  per session) until the caller logged on the next failure is known.
- CE stage 2 (ADR-0034, player: remove CEPP, keep its good parts): v0.97.0 built the lighting wipe and the suppression
  set. Measured 2026-12-09 19:35/19:43 (findings.md): bullets at parity with CEPP, remaining gap 0.222 vs 0.245 ms/tick
  is CEPP's trims + cover search. Decided (ADR-0035): CEPP removed. Next CE item only the raiders' shooting-position
  spikes (time EvaluateCell's inside first). Earlier note: (BattleFirst = with CEPP, ours off; BattleRepeat = CEPP off,
  ours on). Compare CE combat ms/tick with 0.287 (CEPP) and 0.716 (neither), and read the new target-choice rows
  (TryFindShootingPosition / CastPositionFinder / lighting lookups) to decide what to build next for raiders' 3-4 ms
  spikes. Next CEPP ideas by measured cost: projectile collision (sort key per compare, candidate lists), suppression
  shield/threshold caches, cover search list reuse, projectile def-extension lookup. CEPP stays until parity.
- Quest points clamp (HRWO idea): only if storyteller data shows repeated failing test runs.

- WOWGAG's Performance Patch ideas (`claude/wowgag-ideas-2026-12-08, fasterraidloading-ideas-2026-12-08, experiment-plan-2026-12-08.md`): v0.94.0 built 1 (required clothes), 2
  (all-characters list) and the JIT time in the hitch log (player: yes). Investigated (same doc): snowfall
  pattern cache = exact, ~0.1-0.25 ms/tick while snowing (estimate) → proposed; snow-triggered Things-layer redraws →
  measure first; construction → vanilla already caches missing materials, no data → not built; empty comp ticks →
  measure first; the rest tiny.

- Faster raid loading (yqy.FastRaidLoading, source shipped, no license → ideas only), `claude/fasterraidloading-ideas-2026-12-08, experiment-plan-2026-12-08.md`:
  proposed A (profiler rows for spawn/name/relation parts of pawn generation), then B (died-thought removal only for
  pawns that are referenced, exact by index) depending on data. The player's call.

- Bug report 2026-12-09 (cross-map jobs in vehicle interiors, fast reservation checks): the report named **Vehicle
  Interior Framework** (workshop 3184281714, Enrico, on Vehicle Framework), not Vehicle Map Framework. The Workshop
  item is removed; the local copy is the old 2024 XML-only "Movable RV w/ Interior!" (Pocket Dimensions, not
  installed), so VIF's current code was NOT checked. Fixed generically in v0.94.3 (stand aside per hooked check):
  our fast answer can only differ from the game's when another mod hooks those checks, which is exactly what now
  stands aside. VIF requires only Vehicle Framework, which touches no reservation method, so the hook is in VIF's
  own code. **Out of our hands (player, 2026-12-09):** the reporter can confirm with the setting back on; the log line
  "Fast reservation checks stand aside on ... (hooked by ...)" names the mods. Nothing more to do unless they report back. Other places VMF hooks that our
  speed-ups touch (name match of VMF's 743 patch classes against our patch map): bill fail-fast counted ingredients on
  the bench's map only — fixed in v0.94.5 (Compatibility tab: count every map, ADR-0029). WorkSkip (trim) may delay cross-map work up to
  its memory. FuelSearchFast is exact across maps (wraps only the game's own fuel check; its global wrap needs the
  same list). The rest are profiler timers.

- Multi-level mods checked 2026-12-09 (True Levels, As Above So Below II; ADR-0028, v0.94.4): no reservation hooks,
  pathing exact. Fixed: nearest-first food order and the plant-walk replay stand aside for True Levels' changes;
  wander jumps for ASB2's; all one-time stand-aside checks run again at game start. Not tested in game with either
  mod. Bill fail-fast with True Levels (radius measured
  its own way): fixed in v0.94.5 by a Compatibility-tab correction (ADR-0029), not by reversing v0.79.3.
- Seven active mods checked 2026-12-09 (v0.94.6, claude/seven-mods-2026-12-09.md): Vehicle Framework, VVE, Deep
  and Deeper, Mines, Project RimFactory, Pick Up And Haul, Weathering. One fix (drawing re-checks for SmashTools'
  mid-game camera patches); everything else exact or untouched. Not tested in game. Higher-risk mod not checked:
  RimExodus – Seamless World (subscribed, not in the Dec 8 mod list).
  Cosmetic, not changed: Wildlife LOD treats animals on the level shown through open air as off-screen (both mods
  clip the view to the viewed level).

## Known open problems
- Starving animals' food search: 70-80 ms per search remains (see above). Ideas not built: a per-map list of
  edible-now plants kept up to date (not exact without many hooks); trims already exist (no-repeat, herd-mates).
- Arrival freezes in outfit generation (~200 ms per pawn on some groups): unmeasured inside until test 1.
- Breaking News (vel1de.breakingnews) game component 0.4-0.6 s now and then; not ours.
- PathFinderTick 186-216 ms stalls in the first ~20 s after loading with no slow search or upkeep (waiting on jobs).
- Saves take 4.5-5.2 s on the test save (875 MB allocated); quest warnings from removed mods (Isekai) in the log.
- Coventech power-armor work givers 10-17 ms per scan, never find a job.
- New maps ~89-97 s for 1000×1000 (plants 48 s, rock chunks 17 s).
- ~0.9 ms/tick untimed non-pawn ticking things.
- Size: 113 files, ~23.4k lines, 199 settings (v1.0.17). The player once paused new features for bloat (ADR-0017);
  rule 6 (ADR-0050) keeps new code lean; a clean-up was declined (ADR-0051).

## Suggested removals (the player's call, from the second review)
PathHeatmap, RateLog, finished profilers (stat lookups, plants, detailed pawn timers), herds / wander jumps / resting
loners if Maximum speed isn't used, the stale Docs/roadmap.md (spec/ replaces it).

## Releases
- **Latest published: v1.0.17** (before it v1.0.2, 2026-12-10 17:28 UTC). **v1.0.17 published 2026-12-16** (v1.0.16 prepared first, replaced after the review; check run 14:03/14:15 clean) (player: "shall we
  make a new release"): BigMapPathing-v1.0.17.zip + Docs/release-notes-v1.0.17.md (everything since 1.0.2). Published
  by the player 17:42 UTC (tag v1.0.17 at 3106368, zip 410,287 bytes attached, notes match). v1.0.3-v1.0.16 were never
  released separately; 1.0.17's notes cover them.
- **v1.0.0 published by the player** (GitHub release, tag at 739c8ac, before the Camera tab and the label fixes).
- **v1.0.1 prepared (2026-12-10 14:02, player: "make a release pls"):** main at 78dbd77 pushed; the tag push was
  refused (HTTP 403, tag pushes are blocked from sessions; not routed around). The player creates the GitHub release
  (tag v1.0.1 on main, notes release-notes-v1.0.1.md, asset BigMapPathing-v1.0.1.zip). Camera tab, label distance,
  VMF camera compat, stack-count and Left Alt fixes: confirmed in game.
