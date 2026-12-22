# Open items (update every release)

_Last updated: 2026-12-22, v1.0.51 (in the game folder, on GitHub main, not yet released). Only what is still open lives here;
finished items go to CHANGELOG, findings.md or an ADR. Everything older, as it stood on 2026-12-22: [open-history.md](open-history.md)._

## Waiting for the player
1. **Save check, then publish v1.0.51.** One save in a quiet colony; "Skipped so far" on the Compatibility tab must go up; load
   the save. Then the player publishes the prepared zip and notes (tag v1.0.51 on main). Test runs so far: 22 Dec 10:35 and
   10:48, clean, but no save was made in them. Last published: v1.0.44.
2. **Screenshot of the game's own "Frame profiler"** (dev mode, debug actions, General) after ~10 s at top speed. Look for
   Throttle and WaitForRenderThreadDequeue (waiting) against GameUpdate and CaptureFrame (work). It should explain the 8-12 ms
   per frame outside ticks (audit E6; spec/audit-2026-12-22/VERDICTS-speed-ideas.md).
3. **Comfortable temperature memo: remove it?** The game already keeps its own answer within a tick, so ours most likely saves
   nothing and has 8 forget hooks. Offered 22 Dec, not answered. Needs an ADR.
4. **Exosuit Framework gantry work searches: look into them?** Its six work givers take 40-47% of all work-search time (~0.15
   ms/tick with timers on, ~5% of a tick). Largest known target left. Offered 22 Dec, not answered. Would be a Compatibility-tab patch.

## Measure when the chance comes
- **Next battle test:** time AverageSharpArmor inside CE's ApplySuppression (CE-S2; build only if it is over half of the 21 us)
  and JobGiver_TakeAndEquip.TryGiveJob (NEW-4).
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
| v1.0.51 | Prepared 2026-12-22: BigMapPathing-v1.0.51.zip and release-notes-v1.0.51.md sent to the player; waits for the save check |
| v1.0.44 | Published 2026-12-21 (tag at 659cd19). Its notes say it ran in the game; it had not (the test day was v1.0.42, the play session v1.0.43). A corrected text was given to the player |
| v1.0.17, v1.0.2, v1.0.1, v1.0.0 | Published 10-16 Dec |
