# Open items (update every release)

_Last updated: 2026-12-22, v1.0.53 (on GitHub main, not yet released). Only what is still open lives here;
finished items go to CHANGELOG, findings.md or an ADR. Everything older, as it stood on 2026-12-22: [open-history.md](open-history.md)._

## Waiting for the player
1. **One test day on v1.0.53** (own colony, both sessions). Check: log line "Exosuit gantry shortcut: on for ..." with 6 givers; its
   self-check line; work_givers.csv scans and ms of the six gantry givers (22 Dec 10:48: 10,370 scans, 19.9 s) and total
   work-search time (43.2 s in 11,149 searches).
2. ~~Save check~~ **Done 22 Dec:** "Eastern Isuay 2" was saved on v1.0.52 (12:06) without the gun-flash grid and loaded again (12:24)
   without errors; the player saw nothing wrong.
3. **Then release v1.0.53** (replaces the prepared v1.0.51). Zip and notes to be prepared after 1.
   Last published: v1.0.44.
4. **Which camera costs 1.7 ms per frame?** Read "Cameras" in the test report (v1.0.53): any that is on, draws into a texture and is
   not WaterDepth is drawn by CameraCaptureFeature, which rebuilds every map draw command for each such camera. Find the mod, then
   decide (pause it while its picture isn't shown?). Up to ~5% of a frame. Remove the listing once answered (rule 6).
5. **Beyond the Border (HICON.BeyondTheBorder) switches its scenery off because of us.** It gives up when any unknown mod patches
   `MapEdgeClipDrawer.DrawClippers`; our "Skip map-edge shading when no edge is on screen" does (exact, on by default, also in the published
   v1.0.44). In every log since 21 Dec. Proposed: our hook stands aside when another mod patches that method (LateChecks, before the
   first frame; ADR-0007). Our option skips 4 draw calls, and that mod skips them too when no edge is in view. Asked 22 Dec.

## Measure when the chance comes
- **Next battle test:** time AverageSharpArmor inside CE's ApplySuppression (CE-S2; build only if it is over half of the 21 us)
  and JobGiver_TakeAndEquip.TryGiveJob (NEW-4).
- **Dubs Bad Hygiene LoadWashing** (2.2 s per 10 min, 0 jobs found): check whether it searches like the Exosuit givers did (ADR-0083).
- **After a big fight:** `ReloadTurrets` in work_givers.csv (NEW-1). Build only if scans often take several ms.
- **Colonist bar as a picture** without [LFS] Colonist Portrait or [LTO] Colony Groups: look at it once. v1.0.48 fixed its
  flicker; nobody has seen it working since v1.0.38. The published v1.0.44 still has the flicker.
- **See in play:** alert arrows steady (Balanced), animals amble normally off-screen, anima grass grows normally.
- **Panning feels uneven?** Then measure map sections being redrawn twice (22 Dec audit, SPEED-C).
- **Mining a lot?** Turn on Diagnostics and read regionRebuildMsPerTick in diag.csv (NEW-3).

## Only if the player goes back to 1000x1000
- 22 Dec audit SPEED-2 (table wiped per path update, 0.23 ms) and SPEED-3/A (whole-map cost grids; Area.Invert/Clear don't tell the
  path data): read `requests`, `gatherMsPerSec`, `gridJobs` first.
- CE-S1: CE's sorted lists while loading a save (seconds, by the review's estimate). Time one load first.

## After an update of something else
- **Game update (ADR-0058, ADR-0065):** ask the player to decompile, re-check every copied method, move
  CopyPins.CheckedBuild. Until then those speed-ups stay off on the new build, by design.
- **Mod update watch reports a change (ADR-0077):** re-check that mod's method, then the player presses "Accept the changed mod
  code" (Compatibility tab) and restarts.
- **CE update:** stage the new CombatExtended.dll, rebuild, run Tools/run_tests.sh (savetrimtest). CE's flash grid and danger grid
  checks refuse to patch, with a warning, when CE's save methods change.

## Known problems, not ours or not worth it
- Project RimFactory drones that can't reach their station: hundreds of "Vanilla Pathing Failed" warnings per session (station at
  276,0,155 on 22 Dec). The player can free the path or remove the station.
- Breaking News game component: 0.4-0.6 s now and then (ADR-0049).
- Wealth recount spike: down from ~37 to 10-17 ms (v1.0.20); the rest is item valuation.
- Pawn outfit generation when groups arrive (~200 ms per pawn on some groups, 1000x1000 tests).
- Saves of the 1000x1000 test map take 4.5-5.2 s; new 1000x1000 maps ~90 s.
- Reasoned and left (19 Dec tracker): F5, F11, F18, E15, E18, K12 (ADR-0076), K14, K15, K17, K18, G15, F8.

## Suggested removals (the player's call)
PathHeatmap, RateLog, finished profilers (stat look-ups, plants), herds / wander jumps / resting loners if Maximum speed isn't used.

## Releases
| Version | State |
|---|---|
| v1.0.51 | Prepared 2026-12-22, not published; v1.0.53 replaces it |
| v1.0.44 | Published 2026-12-21 (tag at 659cd19). Its notes say it ran in the game; it had not (the test day was v1.0.42, the play session v1.0.43). A corrected text was given to the player |
| v1.0.17, v1.0.2, v1.0.1, v1.0.0 | Published 10-16 Dec |
