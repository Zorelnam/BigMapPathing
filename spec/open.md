# Open items (update every release)

_Last updated: v1.0.3 (2026-12-11: review of every file; old map kept in memory after leaving a game fixed (6 fields added to GameReset); bugcheck R8 widened). v1.0.2 published on GitHub by the player (2026-12-10 17:28 UTC). 2026-12-10: full code review, likely cause of the DoBill "yielded no actual job" error fixed (storage-first wait within the same tick), tidy Alt with hidden icons, OOM recorder re-entry; 1.0.0 was already published by the player from 739c8ac; later changes released as 1.0.1; check run passed (labels −0.9 ms/frame, no errors); fast lookups measured and not built (ADR-0047); camera tab + master switch (ADR-0046); fast-lookups plan (spec/plan-fast-lookups.md); release 1.0.0 prepared (ADR-0045), tests menu dev-mode only; next round analysed (ADR-0044), map labels alongside Field Tents; "next round" test (drawing, world pawns, Wildlife LOD A/B, CE battle); OOM fix confirmed in the 10:28 run; OOM cause found, small path buffers (ADR-0043); OOM recorder + memory.csv (ADR-0042), hunting check alongside VMF; code review (camera save clamp); OOM race fix (ADR-0041), camera stand-aside, hunting check vs VEF; hunting check first position (ADR-0040); work-giver totals correction, DA rocks confirmed, base site fix; SBC compat for the work filter (ADR-0039), DA rocks reasons; test base recreation/toilets/wells; test base benches/stockpile/walls fixed; test base hunters armed, rebuild-only test; Dark Ages rocks trim on Auto (ADR-0038); work search pawn filter (ADR-0036), Dark Ages rocks trim (ADR-0037); test colony with a working base (BMP-test-base); CEPP removed (ADR-0035); "where the time goes" test entry; CE-battles-only test entry; CE stage 2 started (ADR-0034: whole-map lighting wipe, suppression set; raider target-choice timers); memory restart option removed; restart option 8/16 MB; test day adds a Freezes session without it; cleanup-after-loading removed; trade-request freeze fix + test-day battle match; unattended test day; map generation call stack of a stuck step; map generation progress report; automated in-game tests (ADR-0030); VMF/VIF reservation fix, multi-level and seven-mod compatibility checks, bill compatibility corrections, game-start and 10 s stand-aside re-checks, final bug check; release v0.94.7 prepared). Rewritten 2026-12-08: the
per-run result history moved to the project docs (claude/stutters-2026-12-08.md, claude/stutters-2026-12-08-part7.md,
claude/freezes-2026-12-07.md, claude/gc-test-2026-12-08.md); this file keeps only what is open now._

## Waiting for the player (2026-12-15)
- **Lean clean-up of existing code** (ADR-0050, rule 6). Proposed steps; each needs the player's go and is a separate
  release. The first two change nothing in play.
  1. **Shared stand-aside helper:**
     - Replaces the copies in about 16 files: Aside/AsideWhy flags, the "other mods' owners" check, the log line.
     - One status format on the Overview tab.
     - About 200-300 lines.
  2. **Settings declared once:**
     - One table entry per setting (key, fresh value, old-file default, label, tip, tab) instead of a field, a Scribe
       line and a checkbox each.
     - Mod.cs 1,237 lines shrinks to roughly 700. Keys stay the same, so settings files are unaffected.
     - gen_settings.py reads the table.
  3. **Retire finished diagnostics:**
     - Candidates: GatherProbe (287 lines), PathHeatmap (153), AllocBias (96), RateLog (114), LookupCounter (224,
       ADR-0047 kept it for late-game rechecks), and the map-generation stack dump in MapGenProfiler.
     - About 500-900 lines.
     - The player picks which ones go.
  4. **Join small files that share state:**
     - Pawn generation (ApparelFast + ReqApparelFast + PawnListReuse).
     - CE (CeFast + CeLighting + CeSuppression + CEDefer behind CeCompat).
     - Bills (BillWake into BillScan).
     - Less repeated setup; same toggles.
- **Performance ideas:** the Docs "Big Map Pathing: performance ideas from other mods (Dec 2026)" and
  claude/perf-ideas-ranking-2026-12-15.md. Next to build per the player: still to choose (proposed: the "idle ticks"
  release first).

## Where things stand (v0.93.2 run, 2026-12-08 19:09-19:19, winter, Stutter test, refuelWake on)
- Superfast 390 TPS on the test save (134 at 13:45 the same day). 23 hitches ≥150 ms in ~10 min.
- Path-cost upkeep: quiet since v0.88 (ConnectivityFast).
- Colonist work-search storm (refuel, 9 Camping Tent ModernTents taking wood or chemfuel): gone after the first ~20 s
  with FuelSearchFast (exact) + RefuelWake (trim).
- Starving wild animals' whole-map food search (vanilla LeaveIfStarving, forceScanWholeMap): 71-82 ms per search,
  ~16 stalls of 150-440 ms in 10 min (some inside Wildlife LOD light ticks). Diet check 16-18%, quick plant tests
  82-84%, ~25 food sources per search reach the walk check. What's left is going through ~260k food sources.
- Arrivals: TravelerGroup 1190 ms (outfits 986 ms for 5 pawns), TraderCaravan 964 ms (outfits 568 ms for 24): the
  game's own PawnApparelGenerator. v0.93.3 times each part of it.

## Closed 2026-12-09 15:26: low TPS was the player's new Vanilla Expanded mods (removed; see rules.md)
speed.csv at Superfast: 2026-12-08 other 10-15 ms/frame, sim busy 60-76%, 300-390 TPS; 2026-12-09 (all maps, from
13:44 on) other ~30 ms/frame, sim busy ~22%, 5 ticks/frame, 100-160 TPS, while sim cost per tick is fine (0.6-1.9 ms).
steadyFps is on (30 FPS target), so the sim only gets what drawing/interface leave. Changed since yesterday: 49 mods
added (incl. Beyond the Border [captures ~334k plants/rocks beyond the edge to draw], Ocean Overhaul x4 + Reefkin
[sea textures], Vehicle Map Framework, VE Plants/Flowers/Animals...). Asked: frame + interface profilers on (map
generation timer and storyteller profiler off), 2 min Superfast; or A/B Beyond the Border off watching "other ms".
**Reopened 14:31 (v0.95.1 caught it): gravship arrival at an asteroid tile freezes.** GravshipUtility.ArriveNewMap →
GetOrGenerateMap (synchronous, main thread). 200 ore-lump lines, then GenStep_MutatorPostTerrain (tile mutator workers'
GeneratePostTerrain) for 4+ min: first 30 s spawned ~55k things (4M walkability notices, 1M path-cost updates); then a
steady loop every 30 s: SetRegionDirty ~11k, RegionLinkDatabase.LinkFrom ~4.2k, District.TouchesMapEdge ~2.4k,
TryGenerateRegionFrom ~1.4k, District.AddRegion ~1.4k; sampled inside TryRebuildDirtyRegionsAndRooms > CreateOrUpdateRooms
> NotifyAffectedDistrictsAndRoomsAndUpdateTemperatureVacuum each time. Reading: ~47 small top-level rebuilds per second,
each one dirtying cells, making 1 region and re-notifying a huge room (vacuum broadcast to its things, cell counts):
cost per rebuild grows with map size, so per-cell changes × room size. Which mutator/mod drives it: unknown → v0.95.2
writes the generating thread's call stack after 60 s. Callers of the updater in staged mod DLLs: VGE 1/2, VEF, Fortified
(Map.regionAndRoomUpdater refs), Vehicles (own region maker), ASB2/TrueLevels/others not active. BMP's hooks there:
ColonyFast.Rooms_Prefix (cache bump only), FastMembership (District/Room lists). Not ruled out until the stack is seen.
14:45 (v0.95.2 loaded): gravship arrival at another tile generated fine in 87 s (MutatorPostTerrain 0.4 s). So the
freeze depends on the destination tile's mutators. Game mutators whose GeneratePostTerrain spawns or destroys things:
Caves family (CaveLakes, IceCaves [+ RemoveBulkCollapsingRoofs], LavaCaves: Thing.Destroy), Crevasse (Spawn + SetRoof),
IceDunes, Iceberg (Spawn), River and Headwater (Thing.Destroy on rock under the river + RemoveBulkCollapsingRoofs + SetRoof). Asked the player for the frozen tile's features; the 13:50 new-game freeze (silent right
after rocks, i.e. Terrain/MutatorPostTerrain) may be the same cause.
Earlier note: **"stuck on Generating map" (13:50) was thought not BMP** Player: the scenario/start setup was wrong (a planet
start offered where a space start was intended, VGE gravship start flow); with that sorted the game runs fine. The
14:15 retry generated 1000×1000 in 100 s (normal). The v0.95.1 progress report stays in the map generation timer.
**v0.95.0: the sessions are automated** (Tools tab → Run a test now; ADR-0030). Test day 2026-12-09: session 1 (Freezes) run
by hand before the runner existed; sessions 2-4 with the Run buttons (see the experiment plan doc).
**All pending tests are combined in one plan: project doc `claude/experiment-plan-2026-12-08.md`** (4 sessions:
Freezes test; Stutter test with dev-triggered traveler group / trader caravan / raid / TradeRequest quest; CE battle
with CEPP; the same battle without CEPP). v0.94.1 "timers A" built (spawn died-thought cleanup, game-over check,
names, relations, generation attempts; arrivals outside the storyteller get a row; Stutter test rows from 50 ms).
Covers: v0.94.0 (outfits, all-characters list, JIT rows), the Freezes test second run, the CE battle test (stage 2),
the trade-request quest freeze, food search / refuel monitoring.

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
- Consolidation: ~94 files, ~18.5k lines, ~177 settings. The player once paused new features for bloat (ADR-0017).

## Suggested removals (the player's call, from the second review)
PathHeatmap, RateLog, finished profilers (stat lookups, plants, detailed pawn timers), herds / wander jumps / resting
loners if Maximum speed isn't used, the stale Docs/roadmap.md (spec/ replaces it).

## Releases
- **v1.0.0 published by the player** (GitHub release, tag at 739c8ac, before the Camera tab and the label fixes).
- **v1.0.1 prepared (2026-12-10 14:02, player: "make a release pls"):** main at 78dbd77 pushed; the tag push was
  refused (HTTP 403, tag pushes are blocked from sessions; not routed around). The player creates the GitHub release
  (tag v1.0.1 on main, notes release-notes-v1.0.1.md, asset BigMapPathing-v1.0.1.zip). Camera tab, label distance,
  VMF camera compat, stack-count and Left Alt fixes: confirmed in game.
