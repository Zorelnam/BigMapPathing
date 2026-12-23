# Architecture Decision Records

One file per decision. Status values: Accepted, Superseded by NNNN, Rejected. New decisions take the next number.
Format: Context (why it came up), Decision, Consequences, References.

| # | Decision | Status |
|---|---|---|
| [0001](0001-exact-speed-ups-versus-trims-labelled-and.md) | Exact speed-ups versus trims, labelled and defaulted differently | Accepted (v0.1-v0.61, restated v0.81) |
| [0002](0002-nothing-changes-save-files-except-skipping-empty.md) | Nothing changes save files, except skipping empty mod grids | Accepted (player rule; exception v0.67.1) |
| [0003](0003-ideas-from-other-mods-never-their-code.md) | Ideas from other mods, never their code | Accepted (player rule) |
| [0004](0004-mod-specific-patches-only-on-the-compatibility.md) | Mod-specific patches only on the Compatibility tab; generic code recognises patterns | Accepted (v0.68, v0.77) |
| [0005](0005-profilers-and-logs-off-by-default-and.md) | Profilers and logs off by default and not installed while off | Accepted (v0.14.1-v0.14.2, v0.67) |
| [0006](0006-self-checks-each-speed-up-verifies-itself.md) | Self-checks: each speed-up verifies itself and only it turns off | Accepted (v0.71, v0.73) |
| [0007](0007-stand-aside-when-another-mod-rewrites-or.md) | Stand aside when another mod rewrites or patches the replaced code | Accepted (v0.74; per-feature checks v0.62+) |
| [0008](0008-watched-mode-for-hooks-we-can-t.md) | Watched mode for hooks we can't read | Accepted (v0.78) |
| [0009](0009-garbage-collector-the-restart-option-stays-the.md) | Garbage collector: the restart option stays; the config button stays with honest text | Superseded by 0033 (restart option) and 0087 (button) |
| [0010](0010-fresh-install-vanilla-safe-scribe-defaults-stay.md) | Fresh install = Vanilla-safe; Scribe defaults stay the old defaults | Accepted (v0.81) |
| [0011](0011-interface-options-hook-into-the-game-only.md) | Interface options hook into the game only while switched on | Accepted (v0.67 spread redraws, v0.81 all interface options) |
| [0012](0012-releases-backups-and-where-the-code-lives.md) | Releases, backups and where the code lives | Accepted |
| [0013](0013-same-odds-different-draw-counts-as-exact.md) | 'Same odds, different draw' counts as exact-tier | Accepted (v0.9, v0.26, v0.84) |
| [0014](0014-replace-the-ce-performance-patch-in-stages.md) | Replace the CE Performance Patch in stages, exact first | Accepted (2026-12-08, player's choice) |
| [0015](0015-ce-code-compiled-against-combatextended-dll-behind.md) | CE code compiled against CombatExtended.dll behind a gate; no hooks on inlinable getters | Accepted (v0.84) |
| [0016](0016-cached-on-off-decisions-are-re-evaluated.md) | Cached on/off decisions are re-evaluated, never latched by accident | Accepted (lesson of v0.79.3) |
| [0017](0017-bloat-control-removals-are-the-player-s.md) | Bloat control: removals are the player's call; consolidate before adding | Accepted (2026-12-07, v0.79.4 pause; resumed later) |
| [0018](0018-pathfinding-a-copy-of-the-game-s.md) | Pathfinding: a copy of the game's path search with a lazy reset; speed-aware estimate | Accepted (v0.1, v0.10) |
| [0019](0019-light-ticks-the-job-always-runs-tickinterval.md) | Light ticks: the job always runs, TickInterval is never touched | Accepted (v0.6, extended v0.19/0.22/0.84) |
| [0020](0020-error-discipline-and-bug-rules.md) | Error discipline and bug rules | Accepted (v0.36 bug finder onward) |
| [0021](0021-measurement-discipline-and-honest-claims.md) | Measurement discipline and honest claims | Accepted |
| [0022](0022-spec-and-adrs-are-the-project-s.md) | spec/ and ADRs are the project's memory | Accepted (2026-12-08, player's request) |
| [0023](0023-combat-profiler-kept-and-extended-for-ce.md) | Combat profiler kept and extended for CE battles | Accepted (v0.84) |
| [0024](0024-camera-zoom-defaults-3-80.md) | Camera zoom defaults 3 / 80 | Accepted (v0.77.1) |
| [0025](0025-patch-map-and-overlap-review-before-new-features.md) | Patch map and overlap review before new features | Accepted (2026-12-08, player's request) |
| [0026](0026-compatibility-patches-switch-themselves-from-the-mod-list.md) | Compatibility patches switch themselves on/off from the active mod list | Accepted (v0.87, 2026-12-08, player's request) |
| [0027](0027-refuel-throttle-like-bill-wake.md) | Refuelling waits until fuel appears (trim, like bills) | Accepted (v0.93, 2026-12-08, player's request; per allowed area since v1.0.63) |
| [0028](0028-stand-aside-covers-repeated-code-and-late-patchers.md) | Stand-aside checks cover code we repeat, and run again at game start | Accepted (v0.94.4, 2026-12-09) |
| [0029](0029-bill-early-give-up-corrections-on-the-compatibility-tab.md) | Bill early give-up corrections for other mods' bill searches go on the Compatibility tab | Accepted (v0.94.5, 2026-12-09, player's choice) |
| [0030](0030-automated-in-game-tests.md) | Automated in-game tests (Run buttons, fixed seed, armed battle) | Accepted (v0.95.0, 2026-12-09, player's request) |
| [0031](0031-test-day-unattended.md) | The test day runs unattended from the main menu (own colony, restarts itself) | Accepted (v0.96.0, 2026-12-09, player's request) |
| [0032](0032-no-memory-cleanup-after-loading.md) | No forced memory cleanup after loading (experiment removed) | Accepted (v0.96.2, 2026-12-09, player's decision) |
| [0033](0033-memory-restart-option-removed.md) | The memory restart option is removed (no measurable benefit) | Accepted (v0.96.4, 2026-12-09, player's decision) |
| [0034](0034-integrate-cepp-exact-ideas.md) | Build our own versions of the CE Performance Patch's exact ideas, so it can be removed | Accepted (v0.97.0, 2026-12-09, player's request) |
| [0035](0035-cepp-removed.md) | Remove the CE Performance Patch from the player's mod list | Accepted (2026-12-09, choice delegated by the player) |
| [0036](0036-work-scan-pawn-filter.md) | Work searches look only at pawns the job can be for (exact, on) | Accepted (v0.99.0, 2026-12-09, player's request) |
| [0037](0037-dark-ages-rocks-trim.md) | Dark Ages ore rocks off the tick list while quiet (Compatibility tab, trim, off) | Accepted (v0.99.0, 2026-12-09, player's request) |
| [0038](0038-dark-ages-rocks-on-auto.md) | The Dark Ages ore rocks trim is on by default, on Auto (exception to ADR-0001/0026) | Accepted (v0.99.1, 2026-12-09, player's decision) |
| [0039](0039-simple-baby-carry-work-scan.md) | Work search pawn filter alongside Simple Baby Carry (Compatibility tab, exact, Auto) | Accepted (v0.99.5, 2026-12-09) |
| [0040](0040-hunting-check-first-position.md) | The hunting job check stops at the first place to shoot from (exact, on) | Accepted (v0.99.7, 2026-12-09, player's request) |
| [0041](0041-threads-and-camera-mods.md) | Main-thread-only reservation answers; zoom range yields to camera mods | Accepted (v0.99.8, 2026-12-10) |
| [0042](0042-oom-recorder-and-vmf-hunting.md) | Out-of-memory recorder (always on); hunting check alongside Vehicle Map Framework (Compatibility tab, exact, Auto) | Accepted (v0.99.10, 2026-12-10) |
| [0043](0043-small-path-buffers.md) | Path search buffers sized to the path, not the map (exact, on) | Accepted (v0.99.11, 2026-12-10) |
| [0044](0044-next-round-results.md) | Next round results: map labels alongside a call swap; no world-pawn patch; Wildlife LOD stays; CE shooting positions left alone | Accepted (v0.99.13, 2026-12-10) |
| [0045](0045-release-1-0-0.md) | Release 1.0.0; the tests menu shows in dev mode only | Accepted (v1.0.0, 2026-12-10, player's choices) |
| [0046](0046-camera-tab-and-switch.md) | Camera options on their own tab, with one switch that unhooks all of them | Accepted (v1.0.0, 2026-12-10) |
| [0047](0047-no-fast-pawn-lookups.md) | Fast pawn lookups (hediff/gene/skill/need tables) not built: 0.0025 ms/tick measured | Accepted (2026-12-10) |
| [0048](0048-vmf-camera.md) | Wider zoom range alongside Vehicle Map Framework's camera patch (Compatibility tab, Auto) | Accepted (v1.0.0, 2026-12-10) |
| [0049](0049-no-breaking-news-compat.md) | No Compatibility patch for Breaking News' tribe eat/hunt job loop (their bug; player: the mod is in a good spot) | Accepted (2026-12-10) |
| [0050](0050-lean-code.md) | Keep the code lean: reuse shared parts, no copied boilerplate, profilers only for open questions (rule 6) | Accepted (2026-12-15) |
| [0051](0051-no-code-cleanup.md) | No clean-up of existing code for now (~10-15% smaller wasn't worth it; player) | Accepted (2026-12-15) |
| [0052](0052-endgame-colony-focus.md) | Focus on end-game colonies on smaller maps; tests on a frozen copy of the player's colony ("BMP-endgame") | Accepted (v1.0.4, 2026-12-15) |
| [0053](0053-stat-reuse-not-built.md) | Same-tick stat reuse measured on the end-game colony (repeats 0.058 ms/tick, none changed) and not built | Accepted (v1.0.13, 2026-12-16) |
| [0054](0054-held-pawns-cache.md) | Pawns held in containers walked again only after a change (generic; replaces v1.0.10's goodwill-only reuse) | Accepted (v1.0.13, 2026-12-16; what counts as a change made complete in v1.0.61, self-check strict since v1.0.62) |
| [0055](0055-steady-fps-15-20.md) | Steady frame rate also offers 15 and 20 FPS (player's request) | Accepted (v1.0.14, 2026-12-16) |
| [0056](0056-measured-and-dropped.md) | Ideas measured on the end-game colony and dropped: power nets, faction relations, resource counter, recipe scan memo, more corpse hauling, CE collision | Accepted (2026-12-16, player's request to record) |
| [0057](0057-remove-one-class-lists.md) | Remove the one-class work lists (corpse hauling; always stood aside on the player's mods, ~0.024 ms/tick) | Accepted (v1.0.15, 2026-12-16, player's decision) |
| [0058](0058-ask-for-decompile.md) | After a game update, ask the player to decompile it (faster than diffing in the session) | Accepted (2026-12-16, player's request) |
| [0059](0059-no-qol-features.md) | No QoL features (collapsible abilities, loop guards) in Big Map Pathing; Colony QoL Pack has them | Accepted (2026-12-19, player's decision) |
| [0060](0060-ideas-measured-2026-12-19.md) | Ideas of 2026-12-19 measured: wealth base-price memo built (reverses part of 0056), right-click limit kept as an off-by-default trim, the rest dropped | Accepted (v1.0.20, 2026-12-19) |
| [0061](0061-menu-limit-in-maximum.md) | Right-click menu limit (500 ms) is part of the Maximum speed preset; default stays off | Accepted (v1.0.21, 2026-12-19, player's request) |
| [0062](0062-audit-verify-then-fix.md) | The 2026-12-19 audit is verified item by item (tracker in spec/audit-2026-12-19/) before fixes are built | Accepted (2026-12-20, player's request) |
| [0063](0063-relabels-from-audit.md) | Labels corrected by the 2026-12-19 audit: options that were "exact" but are "same odds, different draw" (freezing check first) | Accepted (2026-12-20) |
| [0064](0064-beat-catch-up.md) | Long pawn intervals from our trims catch up the need (150) and hediff-giver (60) beats; other beat-gated work is documented as slower (audit D1) | Accepted (2026-12-21) |
| [0065](0065-copy-pins.md) | Copied game methods are installed on another game build only if their fingerprint matches the checked build (audit B2) | Accepted (2026-12-21) |
| [0066](0066-remove-colonist-bar-groups.md) | Colonist bar groups removed (interface option, ~0.5 ms/frame cost, player asked to trim) | Accepted (2026-12-21) |
| [0067](0067-central-error-guard.md) | Central error guard: a replacing prefix that throws turns its speed-up off once (rethrows where state may be half changed); bug checker R9 (audit K5) | Accepted (2026-12-21) |
| [0068](0068-trims-hooked-only-while-on.md) | Trims hooked in only while on: 12 trim groups get their own Harmony id and Sync (audit K13) | Accepted (2026-12-21) |
| [0069](0069-reservations-run-last.md) | Fast reservation checks run last (Priority.Last), so they work alongside prefixes that redirect `__instance`; stand aside only for transpilers or later prefixes (audit K4) | Accepted (2026-12-21) |
| [0070](0070-exact-beauty-and-storage-memos.md) | Beauty and full-storage memos exact: all 1.7 change paths hooked, things with variable beauty never cached, no age limit; self-checks turn them off (audit K8) | Accepted (2026-12-21) |
| [0071](0071-colonist-bar-picture.md) | Colonist bar drawn as a picture every N ms (experimental interface trim, off; needs the player's visual check) (audit K6) | Accepted (2026-12-21); its texture replaced by 0098 |
| [0072](0072-calm-ab-test.md) | Calm A/B speed test in one game: events and autosaves held, profilers off, fixed-tick ABBA blocks with warm-up and settle cut, cap flags (audit K2, G6) | Accepted (2026-12-21) |
| [0073](0073-presets-include-bar-picture.md) | Presets include the colonist bar picture (Balanced 250 ms, Maximum 500 ms) after the player's visual check; every other setting no preset sets is listed with its reason | Accepted (v1.0.35, 2026-12-21) |
| [0074](0074-bar-picture-skips-whole-bar.md) | Colonist bar picture skips the whole bar call on picture frames and redoes its bookkeeping; stands aside only for transpilers or portrait-replacing prefixes | Accepted (v1.0.38, 2026-12-21); its texture replaced by 0098 |
| [0075](0075-no-lfs-bar-picture.md) | No picture mode for LFS Colonist Portrait's bar (~0.5% TPS at most; needs its internals; would stutter its animations); player: cancel. The 0.5% was a wrong number of mine, really 3.5-4% (2026-12-23) | Superseded by 0098 (2026-12-23) |
| [0076](0076-no-k12.md) | Stand-asides not loosened (audit K12 dropped; small gains, player's call) | Accepted (2026-12-21) |
| [0077](0077-mod-update-watch.md) | Mod update watch: other mods' methods we hook are fingerprinted; a change takes that speed-up's hooks out until re-checked and accepted (audit K16) | Accepted (v1.0.39, 2026-12-21; fixed v1.0.42; cause found v1.0.45; report only v1.0.44-v1.0.48, acts again since v1.0.49) |
| [0078](0078-meditation-check-trim.md) | Meditation stop check every N ticks: trim, off by default, Maximum speed 30; no job-choice timers (work-giver profile already answers it) | Accepted (v1.0.43, 2026-12-21) |
| [0079](0079-camera-tab-stays.md) | Camera tab stays: no other mod replaces it at the same TPS cost; ADR-0059 still holds for new features | Accepted (2026-12-22) |
| [0080](0080-audit-2026-12-22.md) | Second audit: bugs fixed, one Harmony id per patch group, most speed ideas left (verdicts in spec/audit-2026-12-22) | Accepted (v1.0.48, 2026-12-22) |
| [0081](0081-skip-muzzle-flash-grid.md) | The muzzle-flash grid is really skipped; old firing spots stay dark after a load (amends 0002) | Accepted (v1.0.51, 2026-12-22) |
| [0082](0082-remove-comfy-temperature-memo.md) | The comfortable temperature memo and its 8 forget hooks are removed: the game caches the same answer within the tick | Accepted (v1.0.52, 2026-12-22) |
| [0083](0083-exosuit-gantries-first.md) | Exosuit Framework: the gantries are asked before the building search (Compatibility tab, exact, Auto) | Accepted (v1.0.52, 2026-12-22) |
| [0084](0084-no-roof-scan-filter.md) | Roof builders: no filter for finished roofs (~0.015 ms/tick, below the bar; player: leave it) | Rejected (2026-12-22) |
| [0085](0085-optimizer-for-debug-builds.md) | .NET's optimizer allowed for mods published as Debug builds: one bit in the runtime's record of the DLL, found by comparison (exact, on) | Accepted (v1.0.56, 2026-12-22, player's go) |
| [0086](0086-hands-off-mode.md) | Hands-off mode: a few pictures a second while nobody touches the game at speed 3 or 4 (off; Maximum speed 5 a second) | Accepted (v1.0.56, 2026-12-22, player's go) |
| [0087](0087-server-gc-button.md) | The memory button sets the server garbage collector (replaces the button part of 0009; 0033 stands) | Accepted (v1.0.56, 2026-12-22, player's go; third line for the cleaning threads in v1.0.61) |
| [0088](0088-steady-frame-rate-by-due-time.md) | Steady frame rate plans each frame by the time its picture is due (replaces the adapting controller) | Accepted (v1.0.56, 2026-12-22, player's go) |
| [0089](0089-view-rate-at-high-speed.md) | At speed 3 and 4, things in view use the game's off-screen update rate (trim; Balanced and Maximum speed) | Accepted (v1.0.56, 2026-12-22) |
| [0090](0090-engine-settings-test.md) | Engine settings test: one short game per setup for what is fixed at the start (optimizer switch, garbage collector), plus the cost of other mods' code (tests menu) | Accepted (v1.0.56, 2026-12-22) |
| [0091](0091-fixed-costs-22-dec.md) | Four fixed costs taken out: idle CE turrets decide on their beat, plant sway once per frame (replaces the wind trim), ice pass by map size, "does the colony have this building" remembered | Accepted (v1.0.58, 2026-12-22) |
| [0092](0092-frame-rate-may-drop.md) | The steady frame rate may drop (to 20 with Maximum speed) while drawing is heavy (option, off by default) | Accepted (v1.0.58, 2026-12-22) |
| [0093](0093-command-buttons-kept.md) | Command buttons are kept for 200 ms between clicks (trim, off; Maximum speed) | Accepted (v1.0.58, 2026-12-22) |
| [0094](0094-kept-drawing.md) | What doesn't change on the screen stays with the engine: draw calls ordered without sorting (exact, on), unchanged map pieces kept (exact, on in every preset since v1.0.63), corpses' drawing kept for a few seconds (trim, off; Maximum speed) | Accepted (v1.0.59, 2026-12-22; order places by need and waits in real time in v1.0.61) |
| [0095](0095-xray-recording.md) | A recording of everything ("X-ray") with .NET's own profiler: button, third session of the test day, reader in Tools/xrayread | Accepted (v1.0.60, 2026-12-23, player's yes) |
| [0096](0096-world-takes-turns.md) | The world outside the map takes turns: places at their own 15-tick update (exact), factions every 15 ticks, the list of the dead every 250, only living ideologies in the loop (on, every preset) | Accepted (v1.0.60, 2026-12-23, player's yes) |
| [0097](0097-same-answers-asked-less.md) | The longer an answer stays the same, the less often it is asked: work searches shared between colonists, sleepers' beds, moods, RimFactory's drone stations (trims; Maximum speed) and drugs to carry (exact, on) | Accepted (v1.0.60, 2026-12-23, player's yes; amended in v1.0.62: quick refusals, clicks, drones; what ends the memory: 0101) |
| [0098](0098-colonist-bar-as-triangles.md) | The colonist bar is kept as its triangles instead of a texture, also [LFS] Colonist Portrait's bar (supersedes 0075) | Accepted (v1.0.60, 2026-12-23, player's yes) |
| [0099](0099-people-drawn-in-turns.md) | People and animals are drawn anew ten times a second, their last drawing moved along in between (trim, off; Maximum speed) | Accepted (v1.0.60, 2026-12-23, player's yes) |
| [0100](0100-reports-say-what-the-speed-ups-did.md) | Every test summary says what the speed-ups did and what wiped their memory; check who fires an event by itself before a memory depends on it | Accepted (v1.0.62, 2026-12-23) |
| [0101](0101-what-ends-the-work-memory.md) | What ends the work memory: orders, any click that can change a setting, and material for a building site (that one only for building work) | Accepted (v1.0.63, 2026-12-23) |
| [0102](0102-longer-work-memory-removed.md) | "Longer memory while nothing changed" (v0.61, Maximum speed) is removed: the sharing of 0097 does the same job, and it held work back | Accepted (player, v1.0.64, 2026-12-23) |
