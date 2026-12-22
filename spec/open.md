# Open items (update every release)

_Last updated: 2026-12-22, v1.0.57 (on GitHub main, not yet run in the game; v1.0.55 and v1.0.56 not either; v1.0.54 is the published release). Only what is still open
lives here; finished items go to CHANGELOG, findings.md or an ADR. Everything older, as it stood on 2026-12-22: [open-history.md](open-history.md)._

## Waiting for the player
1. **Play v1.0.57 (includes v1.0.55 and v1.0.56).** After pulling: press "Maximum speed" once (hands-off mode and the update rate trim are new and off in existing settings),
   Tools tab, "Memory": press the server collector button, restart. Then read in the log:
   - "Optimizer for mods published as Debug builds: on for N of M DLLs", with Combat Extended among the names, and "flags found at 0xD8". The Speed tab names the recognised mods.
   - "Engine check, first 120 s of play": "still compiled without the optimizer: none" is the proof. Also read there: do methods with Harmony patches reach OptimizedTier1
     or stop at Optimized (then they never get the profile-guided version, ~10-20% on big C# code); errors thrown and caught; stops by reason.
   - "GC: server True (heaps 8)" once the button was used; free memory in normal play.
   - v1.0.55: no "bill fail-fast counted too few" warning; Overview "things held in containers listed / reused" shows reuse; ms per failing bill (was ~3).
   - speed.csv: `notReady` near 0 at 30 FPS; TPS while the camera moves the same as when it rests (was about a third lower) and does moving it still feel smooth. (Written on test days, or with "speed.csv" on.)
   - Hands-off mode: TPS in the speed readout before and during it; does the game answer at once when the mouse moves?
   - speed.csv in the next raid: `afterTicksMs` (the main thread draws), `waitForPictureMs` (it waits for the graphics card or render thread) and `drawCalls` against a quiet minute. That tells what makes raids heavy to draw, and what to build next.
   - Nothing odd at speed 3-4 with things in view (ViewRate): needs, skills, health and mod components update every 15 ticks there now.
2. **Engine settings test** (tests menu, dev mode, about an hour, unattended): the only fair numbers for the optimizer switch, the server collector and ViewRate on the player's colony, the start time
   with each collector, and in its last session **what the other mods' own code costs** (mod_cost.csv; last measured on 7 Dec with other mods on the 1000x1000 map: about 1.2 ms per tick, the timers' own cost included; the largest was Dubs Bad Hygiene's
   map component, 0.17). The next speed-ups are most likely to be found in that list. Then also: RimDark's rank component 20 us per tick, Isekai's rare tick 20 us; still in the mod list, not measured since.
3. **"Pawns held in containers" self-check tripped once** (v1.0.53, 22 Dec 13:22:57, 5 → 6 held pawns, after 276 checks; asked by a RimFactory
   drone being made, seconds after Kindred deaths that failed half-way). First trip since v1.0.13. It switched itself off for the session, as
   designed. Cause not known, so nothing changed but the message: v1.0.54 names the pawn and its container. Fix when it shows up again.
4. The PC's memory speed, power plan and "memory integrity" (one read-only command, given to the player on 22 Dec): simulation speed depends on them.

## Ideas, not built (numbers in findings.md)
- **Interface drawn 10 times a second while the mouse rests** (experiment; estimate +5-7% TPS at 30 FPS): the engine hands the interface over as one list of triangles
  (ImGuiRenderFeature.CaptureFrame -> ImGuiDrawSnapshot). Keep the last list and use it again in the frames between; draw only the map labels live (own ImguiDispatch).
  Textures in a reused list must be kept alive each frame (ImGuiVulkanRenderer.TryGetTexRef) and a destroyed one must force a live frame. Can't be tested outside the game; a mistake
  shows as a wrong picture or a graphics crash.
- **Tell the authors** of the 16 mods to publish a Release build, and Ludeon that the runtime could ignore the mark for mods: helps everybody.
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
| v1.0.57 | On main, not tested in the game, no release prepared |
| v1.0.55, v1.0.56 | On main (part of v1.0.57), not tested in the game, no release |
| v1.0.54 | Published 2026-12-22 (tag at 34fc9ac; the zip on GitHub is identical to the prepared one). Replaces v1.0.51 and v1.0.53, never published |
| v1.0.44 | Published 2026-12-21 (tag at 659cd19). Its notes say it ran in the game; it had not (the test day was v1.0.42, the play session v1.0.43). A corrected text was given to the player |
| v1.0.17, v1.0.2, v1.0.1, v1.0.0 | Published 10-16 Dec |
