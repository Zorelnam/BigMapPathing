# Audit of 2026-12-22 (v1.0.46): verdicts

Each item checked against our code, the 1.7.5041 decompile and, where needed, the engine (UnityStubs, RimWorld.dll), CE and the
player's logs. "Fixed" = v1.0.48 unless noted. None of it has run in the game yet.

| ID | Verdict | What was done / why |
|---|---|---|
| BUG-1 | **Right, real** | UnityStubs `RenderTexture.active` is null for the screen (the game itself sets null to go back). Fixed. The player never saw it: [LFS] Colonist Portrait makes the bar picture stand aside. Published v1.0.44 has it. |
| BUG-2 | Right | `RegionListersUpdater.RegisterInRegions` calls the same `Add`. Both hooks now act only on the map's own lister. |
| BUG-3 | Right as a risk, not active | CE's turret `Tick` asks every tick. An idle turret is now never held back more than 30 ticks, whatever rhythm CE uses. |
| BUG-4 | Right, all five points | List cleared per check and on accept, texts corrected, `_prev` kept as the last different listing. `TakeOut` stays: it comes back into use once the watch is proven (ADR-0077). |
| BUG-5, 6 | Right | Inner kind of packed-up things; other maps while "bills on all maps" is on. |
| BUG-7 | Right: the comment is right | The game's walk passes doors a pawn may only end at. When ours finds nothing the game's search runs, so the case can't happen. |
| BUG-8 | Right for 3, 5, 6 | Not offered any more (3 and 5 become 4, 6 becomes 7). 2 stays: 15 evenly spaced hours a day. |
| BUG-9 | Right, no known case | Same 10-second patch-count look as the other two checks. |
| BUG-10, 11, 12 | Right | Check first, change after; only the removed map's pointer; own error keys; comment; stray file removed. |
| SPEED-1 | Right | One Harmony id per patch group (ADR-0080). The log line "loaded ... in N ms" shows the time. Before: 5.3 s between our first log line and "loaded" on 21 Dec, not all of it this. |
| SPEED-2 | Right in the code, not built | 7 us per update at 325x325, where the player plays now. Open for 1000x1000. |
| SPEED-3 | Plausible, not built | Same reason; must be measured first. |
| SPEED-4 | Open, probably nothing | The six readings in the logs we have all say 0 area changes since loading, but those were short tests. |
| SPEED-5 | Doesn't apply | FightFires is the game's own `WorkGiver_FightFires` in the 21 Dec profile, not a mod's whole-map scan. |
| SPEED-6 | Not built | Only very long candidate lists gain; no measurement. |
| SPEED-7 | Not built | The audit itself puts it below the bar; it would be tidying (ADR-0051). |
| SPEED-8 | Right, pawn half built | `CellBeauty` skips pawns; `NoStorageBlockersIn` only minds them if not standable (a vehicle), so those still count. The whole-map expiry stays. |
| SPEED-9, 10, 11 | Not built | A few microseconds at best, or a mode nobody uses. |
| TEST-1 | Right | listtest now does 222,309 indexed removals (was 2,435) and fails if the index is hardly used. Still 0 mismatches. |

The audit read v1.0.46. It did not see the two bugs of v1.0.47 (anima tree under plant batching, fish shadows); it had no `Plant.cs`
and lists idle plant batching as fine.
