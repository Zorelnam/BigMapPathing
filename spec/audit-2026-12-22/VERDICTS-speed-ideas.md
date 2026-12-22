# New speed ideas (v1.0.51): verdicts

Checked against the game code, the installed CombatExtended.dll and the profiles already on file. Bar: 0.05 ms/tick. Nothing built.

| ID | Mechanism | Measured | Verdict |
|---|---|---|---|
| NEW-1 turret reload path search | Right: `GetPathCost` runs `FindPathNow` per ammo stack and compares with 300,000; `MakeReloadJob` searches again | work_givers.csv, 8 sessions 21-22 Dec: 1.3-1.9% of work-search time; 22 Dec 09:03-09:15: 598 ms in ~128,600 ticks = 0.005 ms/tick. Longest scan per session 2-19 ms. 21 Dec: 55 reload jobs in 10 min, 187 ms for all scans together | Not now. Look again at `ReloadTurrets` after a big fight (few reload jobs in these sessions: 0-55) |
| NEW-2 room stats recomputed | Right (`UpdateRoomStatsAndRole`, list rebuilt per worker) | profile_stats.csv 16-21 Dec: Cleanliness asked 1-3.5 times/tick on average (12.5 at most), 0.0005-0.0016 ms/tick. With the review's 28 ns per thing x 27 lists that is ~0.003 ms/tick for the lists | Drop. (The file keeps only the 60 costliest stats, so averages are of the windows where it made the list: too high if anything) |
| NEW-3 outdoor region rebuilds | Right in the code (not re-modelled) | diag.csv 8 Dec: 18,000+ rebuilds, about 0.02 ms each, at most 0.09 ms/tick in one 5 s window. Values are rounded to 0.001 ms/tick, so per-rebuild time is rough. The model said 1.2-59 ms | Drop unless diag.csv shows more during mining |
| NEW-4 raiders' ammo search | Right for the ammo search (reserve and reach before the 35-cell test); the weapon searches test distance before reach | None | One timer in the next battle test, with CE-S2 |
| NEW-5 CE lists in play | Right (`Register`, `RemoveClean`) | None | Agreed: not alone |
| NEW-6 world pawn clean-up | Right | profile_world.csv, 4,374 rows 2-16 Dec: worst single tick 3.0 ms | Drop |
| Section 5: ~10 ms per frame | See below | See below | Best next measurement |

## The unexplained ~10 ms per frame
- 21 Dec 10h calm A/B: 11.4 ms/frame outside ticks with steady FPS off (16 FPS, vanilla 45 ms), 11.1 ms with it on. Few rows (7 and 16) and A also had our other speed-ups off, but it suggests work, not our limiter waiting.
- The engine (Waylith.dll `EngineApplication`) draws on a render thread. The main thread only waits in the zones "Throttle" and "WaitForRenderThreadDequeue"; "CaptureFrame" is the hand-over of the frame.
- **The game has its own profiler that shows these zones: dev mode, debug actions, General, "Frame profiler".** So tracker item E6 (work/wait split) needs no code from us: a screenshot answers it.
