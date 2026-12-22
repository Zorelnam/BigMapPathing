# Open items (update every release)

_Last updated: 2026-12-22, v1.0.55 (on GitHub main, not yet run in the game; v1.0.54 is the published release). Only what is still open lives here;
finished items go to CHANGELOG, findings.md or an ADR. Everything older, as it stood on 2026-12-22: [open-history.md](open-history.md)._

## Waiting for the player
1. **Play or test v1.0.55.** Look for: no "bill fail-fast counted too few" warning; Overview "things held in containers listed / reused" shows reuse; labels
   fine; ms per failing bill in bills.csv (was ~3) at the next test day.
2. **"Pawns held in containers" self-check tripped once** (v1.0.53, 22 Dec 13:22:57, 5 → 6 held pawns, after 276 checks; asked by a RimFactory
   drone being made, seconds after Kindred deaths that failed half-way). First trip since v1.0.13. It switched itself off for the session, as
   designed. Cause not known, so nothing changed but the message: v1.0.54 names the pawn and its container. Fix when it shows up again.

## Ideas offered 2026-12-22, waiting for the player's go (numbers in findings.md)
- **Optimizer for mods published as Debug builds** (16 active mods, Combat Extended and RimFactory among them): in our mod's constructor, before their
  code is compiled, set the "may optimize" bit (0x800) in each such module's flags. Find the place in memory by comparing all loaded DLLs with their marks
  and do nothing unless exactly one place fits; atomic write; one log line with the names; a switch. Methods compiled earlier stay slow. Proof in the game:
  WaylithClr.SelfProfiler lists each method's compile level. Test program: Tools/experiments/debugflag/FlagBench.cs. Guess: about 5%.
  For everybody: tell the mod authors (publish a Release build) and Ludeon (the runtime could ignore the mark for mods).
- **Hands-off mode:** no mouse or keyboard for a few seconds at speed 3 or 4: ~5 FPS; any input, threat or letter brings 30 back. End the tick loop early on
  input (GetLastInputInfo). Could also use the game's off-screen update rate meanwhile. Estimate +27-35% TPS.
- **Server GC in normal play:** GcTuner writes System.GC.Server and HeapCount. Then A/B: same save, both modes.
- **Steady frame rate controller** from busy time instead of deltaTime (no more dropped pictures).
- Self-running option tests overnight (on top of the calm A/B test). Exact parking of things that provably do nothing (~1,250 cheap calls,
  0.31 ms/tick on 16 Dec at most; about 5% realistic).

## Measure when the chance comes
- **Next battle test:** time AverageSharpArmor inside CE's ApplySuppression (CE-S2; build only if it is over half of the 21 us)
  and JobGiver_TakeAndEquip.TryGiveJob (NEW-4).
- **Dubs Bad Hygiene LoadWashing** (2.2 s per 10 min, 0 jobs found): check whether it searches like the Exosuit givers did (ADR-0083).
- **Exosuit shortcut: a gantry that does have work.** In the test days no gantry ever had a job, so "one has work: the game searches as before" is unseen in play.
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
| v1.0.55 | On main, not tested in the game, no release prepared |
| v1.0.54 | Published 2026-12-22 (tag at 34fc9ac; the zip on GitHub is identical to the prepared one). Replaces v1.0.51 and v1.0.53, never published |
| v1.0.44 | Published 2026-12-21 (tag at 659cd19). Its notes say it ran in the game; it had not (the test day was v1.0.42, the play session v1.0.43). A corrected text was given to the player |
| v1.0.17, v1.0.2, v1.0.1, v1.0.0 | Published 10-16 Dec |
