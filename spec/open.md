# Open items (update every release)

_Last updated: 2026-12-23, v1.0.64: release prepared (zip and notes sent to the player), he publishes. It is v1.0.63 (fixes from the audit of v1.0.62) without the longer work memory. v1.0.63 ran for 75 seconds on his colony without errors: "the builder fix works"; v1.0.64 itself hasn't run in the game yet. v1.0.62 is published (14:35, tag at 9394d54, the zip identical to the prepared one); he had played it for 17 minutes (quiet, no error of ours, "almost 600 TPS"), and v1.0.61 for 90 minutes the same morning: "everything looks the same as before". No test day yet for v1.0.59 to v1.0.64. Only what is still open lives here; finished items go to CHANGELOG, findings.md or an ADR. Everything older, as it stood on 2026-12-22: [open-history.md](open-history.md)._

## Waiting for the player
**First: pull v1.0.64, start the game once and load the colony, then publish it on GitHub.** Then check the tag, the zip and the notes, and note it here (releases table). It is worth it: with the published v1.0.62 a single wall takes almost twice as long on Balanced and Maximum speed (as with every version since v1.0.25 on colonies without RimFactory's drones). Until then a workaround for others: "Work search memory" on the Colony tab to 0.

1. **Test day on v1.0.64** ("Where the time goes on your own colony", three sessions now, ~34 min); "Maximum speed" is pressed already (23 Dec, 11:23), v1.0.63 and v1.0.64 have no new setting. First by eye, a few minutes: the work memory really works since v1.0.62, for the first time on this colony.
   Do colonists go at once for a roof order, a bill, a new gun attachment, something new a stockpile takes, a pod to load? Does a stove or tent near the greenhouse stay empty although fuel is lying around? Do dropped things and dirt stay longer than he likes? (then a smaller number for "Colonists share", Colony tab). How v1.0.58 to v1.0.60 look is settled (23 Dec). Should anything ever blink, lag behind, show twice or go missing:
   "People and animals", "Corpses", "Unchanged map pieces" and "Colonist bar" on the Drawing and UI tab can each be switched off at once. Then read:
   - test_*.txt, **first of all "What the speed-ups did"** (new in v1.0.62; counted since the game program was started, the headline has the ticks since v1.0.63): looks left out against looks for nothing (estimate: half and half; it counts looks, not time), what wiped the work memory how often (nobody clicks during a test, so nearly nothing should;
     more than one reset per 2,500 ticks means something else fires by itself. "Things allowed" high: look at RimFactory's ports first),
     the drone stations' longer waits (0 so far), people and bar shown again.
   - test_*.txt (new in v1.0.61): "Memory cleanups during the test" (how many, ms each; before: 70-117 ms) and "Bodies on the map" (what keeps them from the game's one small picture).
   - Player.log: "Unchanged map pieces stay with the engine: on, N kinds of map layer" (or why it is off); stand-asides of "The world takes turns"; "Colonist bar: not kept".
   - speed.csv: TPS at the same game ticks as 22 Dec 18:43 (quiet 392 TPS, 2.10 ms per tick; estimate for v1.0.60: 1.8-1.85); `keptPieces`, `drawCalls`, `afterTicksMs` (zoomed all the way out 27 ms before; estimate 11).
   - profile_frame.csv: `RenderPawnAt` calls per frame (should be about a third) and what `drawn: Human` costs now; the `engine:` rows, "kept pieces put in the list", "corpses shown again".
   - profile_ui.csv: ColonistBarOnGUI per frame (1.1-1.4 ms before; estimate 0.2-0.3).
   - profile_world.csv: WorldPawnsTick, FactionTick, WorldObjectsHolderTick, ideologies (0.20-0.23 ms together before; estimate 0.10-0.13).
   - work_givers.csv: looks and time per kind (estimate: half the search time); how much of what is left are the drones' own looks.
   - xray_*.nettrace.gz (session 3): does the recording work on Windows, how much slower is the game meanwhile; then `xrayread` for the three open questions: the rest of a mood update, a walked cell, other mods' patches.
2. **Engine settings test** (tests menu, dev mode, about an hour, unattended): the only fair numbers for the optimizer switch, the server collector and ViewRate on the player's colony, the start time
   with each collector, and in its last session **what the other mods' own code costs** (mod_cost.csv; last measured on 7 Dec with other mods on the 1000x1000 map: about 1.2 ms per tick, the timers' own cost included; the largest was Dubs Bad Hygiene's
   map component, 0.17). The next speed-ups are most likely to be found in that list. Then also: RimDark's rank component 20 us per tick, Isekai's rare tick 20 us; still in the mod list, not measured since.
3. **"Pawns held in containers" self-check tripped once** (v1.0.53, 22 Dec 13:22:57, 5 → 6 held pawns, after 276 checks; asked by a RimFactory
   drone being made, seconds after Kindred deaths that failed half-way). First trip since v1.0.13. It switched itself off for the session, as
   designed. Not seen in the test days of v1.0.57 and v1.0.58. v1.0.61 closes three gaps that give exactly such a difference (audit of 23 Dec, finding 5; a death that is stopped half-way fits best). Since v1.0.62 the check forgives nothing. A trip is proof; silence over many days is a good sign, not more: it compares only now and then, and a missed change that a counted one follows is never seen. If it shows up again: the message names the pawn and its container (v1.0.54).
4. **The memory button's third line** is active since 23 Dec, 14:05. First look: 129 ms per cleanup in the first 120 s, 125 before, so no shorter. "Memory cleanups during the test" of the test day decides; if it is the same there, say so in the tooltip and in ADR-0087.
5. The PC's memory speed, power plan and "memory integrity" (one read-only command, given to the player on 22 Dec): simulation speed depends on them.

## Offered on 2026-12-23
All five were built in v1.0.60 (ADR-0095 to 0099).

Small, on the shelf: the speed readout could time one tick in eight instead of every one (1-2% while it is shown, and the player always shows it); RimFactory's drones could use the work memory too (they look for work with the game's own search after every job; up to a third of the looks at hauling kinds; decide with the next work_givers.csv; a drone's "nothing" is only true inside its station's area, so it would need the per-area rule of ADR-0027); Dubs Bad Hygiene's question for clothes to wash (LoadWashing, 0.4 ms per look, 8-10% of all search time on 22 Dec; most of its looks should be gone since v1.0.62: only if the next work_givers.csv still has it near the top, ask the list of clothes first, exact, Compatibility tab); people drawn anew less often the further out the view is (0.1 s near, 0.25 s far; the review's idea of 23 Dec,
at most 0.08 ms per frame: about 6 living pawns in view when zoomed all the way out); RimFactory drones with light updates (0.1-0.17 ms per tick while 17-31 of them are out), a walking pawn's speed kept for 30 ticks (~1%), the tick list sorted by kind for the processor's caches (0-5%, a guess), portraits every 5 s instead of 2 (~0.6%).

## Ideas, not built (numbers in findings.md)
- **What is left of zoomed-out drawing** (after v1.0.59): things drawn fresh that aren't corpses (3.9 ms per frame), the interface (2.5). Living pawns far out could be drawn as small pictures: Facial Animation Performance Patch has an option for that ("farZoomCache", off); a tip for the player, not ours.
- **Small pawn pictures** make the main thread wait for the graphics card, one by one (engine). A possible cause of hitches when many pawns change their look at once while zoomed out; not measured.
- **Meditation:** two stats worked out for every tick of it, 35 of its 67 us. A trim (keep them for 15 ticks) is ~1% of a tick with two people meditating.
- **RimFactory drone stations** make and destroy a pawn for every try without work; since v1.0.62 they try less often (v1.0.60's option for that did nothing). Worth telling the author: ask the station's own work list first.
- **More of the interface kept as triangles** (KeptUi, ADR-0098, could keep any piece of it): next largest are the command buttons (0.6-0.9 ms per frame with one colonist selected) and then the alerts and the resource list; the bar works in play (23 Dec). Needs the same care: live under the mouse, anew after clicks. The whole interface at once (asked twice, no answer)
  stays out: too many pieces that must stay live.
- **Tell the authors** of the 16 mods to publish a Release build, and Ludeon that the runtime could ignore the mark for mods: helps everybody.
- Self-running option tests overnight (on top of the calm A/B test). Exact parking of things that provably do nothing (~1,250 cheap calls,
  0.31 ms/tick on 16 Dec at most; about 5% realistic).

## Measure when the chance comes
- **Next battle test:** time AverageSharpArmor inside CE's ApplySuppression (CE-S2; build only if it is over half of the 21 us)
  and JobGiver_TakeAndEquip.TryGiveJob (NEW-4).
- **Exosuit shortcut: a gantry that does have work.** In the test days no gantry ever had a job, so "one has work: the game searches as before" is unseen in play.
- **After a big fight:** `ReloadTurrets` in work_givers.csv (NEW-1). Build only if scans often take several ms.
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
- Kindred's patch on pawn drawing (36 us per pawn drawn, 7 ms per frame with 200 in view): the player can tell the author. With v1.0.60 people are drawn a third as often, so it costs a third.
- Project RimFactory drones that can't reach their station: hundreds of "Vanilla Pathing Failed" warnings per session (station at
  276,0,155 on 22 Dec). The player can free the path or remove the station.
- Breaking News game component: 0.4-0.6 s now and then (ADR-0049).
- **MUGB Goblin's crossbow doesn't fire with Combat Extended** (Player.log 23 Dec 12:38), and by the code neither do its repeating crossbow, warbow and sling: nobody made a CE version. Their bolts, arrows and stones build on the game's `BaseProjectileNeolithic`, which CE turns into its own kind, while the weapon still
  fires the game's way: an error instead of a shot. Its guns build on `BaseBullet`, which CE leaves alone; they fire by the game's old rules. For that mod's author or a CE patch.
- [LFS] UI Rethemed keeps discarded raiders in its raid history: 39 warnings per save after a shambler raid (23 Dec). Harmless.
- Wealth recount spike: down from ~37 to 10-17 ms (v1.0.20); the rest is item valuation.
- Pawn outfit generation when groups arrive (~200 ms per pawn on some groups, 1000x1000 tests).
- Saves of the 1000x1000 test map take 4.5-5.2 s; new 1000x1000 maps ~90 s.
- Reasoned and left (19 Dec tracker): F5, F11, F18, E15, E18, K12 (ADR-0076), K14, K15, K17, K18, G15, F8.

## Suggested removals (the player's call)
PathHeatmap, RateLog, finished profilers (stat look-ups, plants), herds / wander jumps / resting loners if Maximum speed isn't used.

## Releases
| Version | State |
|---|---|
| v1.0.64 | On main (2026-12-23): the longer work memory removed (ADR-0102), otherwise v1.0.63. Release prepared, everything since v1.0.62; not started in the game yet |
| v1.0.63 | On main (2026-12-23), no release: fixes from the audit of v1.0.62 (building, refuelling per area, settings as orders). Played for 75 seconds on 23 Dec, no error of ours, the building fix seen to work |
| v1.0.62 | Published 2026-12-23, 14:35 (tag at 9394d54; the zip on GitHub is identical to the prepared one, the text word for word). Fixes from the audit of v1.0.61 and the work memory that drones wiped. Played 17 minutes before that without errors, 522 TPS over 27 s (read from the save). **Known fault: single buildings are finished late (fixed since v1.0.63)** |
| v1.0.61 | On main (2026-12-23): fixes from the audit of v1.0.59. Played 90 minutes on 23 Dec with Maximum speed: no error of ours, looks as before, best stretches 430-505 TPS (read from the save); no test day, no release |
| v1.0.60 | On main (2026-12-23), no release; ran as part of v1.0.61 |
| v1.0.59 | Published 2026-12-22 (tag at de98fed; the zip on GitHub is identical to the prepared one), played ~2 minutes without errors |
| v1.0.58 | On main, ran in the test day of 22 Dec 18:43 (two sessions, no errors), no release |
| v1.0.55-v1.0.57 | On main, ran in the test day of 22 Dec 17:06 (two sessions, no errors), no release |
| v1.0.54 | Published 2026-12-22 (tag at 34fc9ac; the zip on GitHub is identical to the prepared one). Replaces v1.0.51 and v1.0.53, never published |
| v1.0.44 | Published 2026-12-21 (tag at 659cd19). Its notes say it ran in the game; it had not (the test day was v1.0.42, the play session v1.0.43). A corrected text was given to the player |
| v1.0.17, v1.0.2, v1.0.1, v1.0.0 | Published 10-16 Dec |
