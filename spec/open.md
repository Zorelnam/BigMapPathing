# Open items (update every release)

_Last updated: 2026-12-23, v1.0.59 (published on GitHub 2026-12-22, checked: tag at de98fed, the zip is identical to the prepared one; played for a few minutes on 22 Dec 20:56-20:59, picture looks right, no errors; the last test day ran on v1.0.58). Only what is still open
lives here; finished items go to CHANGELOG, findings.md or an ADR. Everything older, as it stood on 2026-12-22: [open-history.md](open-history.md)._

## Waiting for the player
1. **Test day on v1.0.59.** The player looked at it for a few minutes and says it works (22 Dec 20:59; log: kept drawing on, 68 kinds of layer, no error); rain, night and long play are still unseen. By eye, zoomed in, far out, while panning, building, in rain and at night: does anything flicker, lie on top of the wrong thing or go missing (map, shadows, corpses)?
   Both can be switched off at once on the Drawing and UI tab. Then a test day with a few minutes zoomed all the way out. Read:
   - Player.log: "Unchanged map pieces stay with the engine: on, N kinds of map layer" (or why it is off).
   - speed.csv: `keptPieces` and `drawCalls`; `afterTicksMs` zoomed all the way out (27 ms before; estimate 11), FPS and TPS there.
   - profile_frame.csv: the `engine:` rows, "kept pieces put in the list" with "materials refreshed" and "made again" (many made again = their data changes for every frame), "corpses shown again" and "of a changing kind"; the new `draw calls it made` rows say what is left to draw.
   - If all is well: `keepMapPieces` becomes a normal exact speed-up (on by default, in every preset).
2. **Engine settings test** (tests menu, dev mode, about an hour, unattended): the only fair numbers for the optimizer switch, the server collector and ViewRate on the player's colony, the start time
   with each collector, and in its last session **what the other mods' own code costs** (mod_cost.csv; last measured on 7 Dec with other mods on the 1000x1000 map: about 1.2 ms per tick, the timers' own cost included; the largest was Dubs Bad Hygiene's
   map component, 0.17). The next speed-ups are most likely to be found in that list. Then also: RimDark's rank component 20 us per tick, Isekai's rare tick 20 us; still in the mod list, not measured since.
3. **"Pawns held in containers" self-check tripped once** (v1.0.53, 22 Dec 13:22:57, 5 → 6 held pawns, after 276 checks; asked by a RimFactory
   drone being made, seconds after Kindred deaths that failed half-way). First trip since v1.0.13. It switched itself off for the session, as
   designed. Cause not known, so nothing changed but the message: v1.0.54 names the pawn and its container. Not seen in the test days of v1.0.57 and v1.0.58. Fix when it shows up again.
4. The PC's memory speed, power plan and "memory integrity" (one read-only command, given to the player on 22 Dec): simulation speed depends on them.

## Offered to the player on 2026-12-23, waiting for his choice (numbers in findings.md, 2026-12-23)
1. **People drawn anew only in every third picture** (trim): in between their last draw calls are handed over again, moved along with them (MeshDrawSubmission.BeginCapture / Enqueue, as for corpses in ADR-0094). At once anew when they turn, change their look, or start or end aiming. Estimate: a crowd like 22 Dec 17:22 +30% TPS, normal view +2-3%.
2. **The longer an answer stays the same, the less often it is asked** (trim): work searches share "nothing there" between colonists (three in a row stand for all, for 600 ticks; every order resets it, as WorkSkip does); then beds of sleepers, moods that aren't there, RimFactory's drone stations. Estimate 8-10% of a quiet tick.
3. **The world outside the map takes turns** (as good as exact): factions every 15 ticks with their timer moved by 15, places without map and goods likewise, the walk over the dead every 250 ticks, ideologies skipped as a list. Estimate 4-5% of a quiet tick.
4. **[LFS]'s colonist bar as a picture**, or the game's bar with our picture: ADR-0075 was decided on a wrong number of mine. Estimate +3-4% TPS.
5. **A recording of everything** ("X-ray"): a button that lets .NET's own sampling profiler record a minute of play, read here afterwards. No TPS by itself; shows what no timer of ours covers (380 of the 885 us of a mood update, 136 us per cell a colonist walks, other mods' patches).

Small, on the shelf: RimFactory drones with light updates (0.1-0.17 ms per tick while 17-31 of them are out), a walking pawn's speed kept for 30 ticks (~1%), the tick list sorted by kind for the processor's caches (0-5%, a guess), portraits every 5 s instead of 2 (~0.6%).

## Ideas, not built (numbers in findings.md)
- **What is left of zoomed-out drawing** (after v1.0.59): things drawn fresh that aren't corpses (3.9 ms per frame), the interface (2.5). Living pawns far out could be drawn as small pictures: Facial Animation Performance Patch has an option for that ("farZoomCache", off); a tip for the player, not ours.
- **Sleeping colonists** ask "can I still use this bed?" on every tick: 6.6 us of the 19 us per sleeper. Asked every 15 ticks (trim, like the meditation check): ~1.6% on average.
- **Small pawn pictures** make the main thread wait for the graphics card, one by one (engine). A possible cause of hitches when many pawns change their look at once while zoomed out; not measured.
- **Meditation:** two stats worked out for every tick of it, 35 of its 67 us. A trim (keep them for 15 ticks) is ~1% of a tick with two people meditating.
- **RimFactory drone stations** make and destroy a pawn for every try without work (0.075 ms per tick). Report to the author, or ask the station's own work list first.
- **Interface drawn 10 times a second while the mouse rests** (asked the player twice, no answer; ADR-0093 takes the biggest part of it, so better left; experiment; estimate +5-7% TPS at 30 FPS): the engine hands the interface over as one list of triangles
  (ImGuiRenderFeature.CaptureFrame -> ImGuiDrawSnapshot). Keep the last list and use it again in the frames between; draw only the map labels live (own ImguiDispatch).
  Textures in a reused list must be kept alive each frame (ImGuiVulkanRenderer.TryGetTexRef) and a destroyed one must force a live frame. Can't be tested outside the game; a mistake
  shows as a wrong picture or a graphics crash.
- **Tell the authors** of the 16 mods to publish a Release build, and Ludeon that the runtime could ignore the mark for mods: helps everybody.
- Self-running option tests overnight (on top of the calm A/B test). Exact parking of things that provably do nothing (~1,250 cheap calls,
  0.31 ms/tick on 16 Dec at most; about 5% realistic).

## Measure when the chance comes
- **Next battle test:** time AverageSharpArmor inside CE's ApplySuppression (CE-S2; build only if it is over half of the 21 us)
  and JobGiver_TakeAndEquip.TryGiveJob (NEW-4).
- **Exosuit shortcut: a gantry that does have work.** In the test days no gantry ever had a job, so "one has work: the game searches as before" is unseen in play.
- **After a big fight:** `ReloadTurrets` in work_givers.csv (NEW-1). Build only if scans often take several ms.
- **Colonist bar as a picture** without [LFS] Colonist Portrait or [LTO] Colony Groups: look at it once. v1.0.48 fixed its
  flicker; nobody has seen it working since v1.0.38. The published v1.0.44 still has the flicker.
- **See in play:** alert arrows steady (Balanced), animals amble normally off-screen, anima grass grows normally. From v1.0.58, no word from the player yet: idle turrets answer a raid as before, plants sway as before, command buttons feel the same, the steps to 20 FPS don't disturb.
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

## Next version
- About.xml, line 40, still says "wind and ground weather in coarser steps"; the wind part is gone since v1.0.58.

## Known problems, not ours or not worth it
- Kindred's patch on pawn drawing (36 us per pawn drawn, 7 ms per frame with 200 in view): the player can tell the author.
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
| v1.0.59 | Published 2026-12-22 (tag at de98fed; the zip on GitHub is identical to the prepared one), played ~2 minutes without errors |
| v1.0.58 | On main, ran in the test day of 22 Dec 18:43 (two sessions, no errors), no release |
| v1.0.55-v1.0.57 | On main, ran in the test day of 22 Dec 17:06 (two sessions, no errors), no release |
| v1.0.54 | Published 2026-12-22 (tag at 34fc9ac; the zip on GitHub is identical to the prepared one). Replaces v1.0.51 and v1.0.53, never published |
| v1.0.44 | Published 2026-12-21 (tag at 659cd19). Its notes say it ran in the game; it had not (the test day was v1.0.42, the play session v1.0.43). A corrected text was given to the player |
| v1.0.17, v1.0.2, v1.0.1, v1.0.0 | Published 10-16 Dec |
