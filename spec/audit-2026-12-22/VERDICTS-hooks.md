# Hooks compared with the game (v1.0.48): verdicts

Each item checked in our code and the 1.7.5041 decompile. "Fixed" = v1.0.50, not run in the game yet.

| ID | Verdict | What was done / why |
|---|---|---|
| HOOK-1 | **Right** | Wait uses the job's pace and per-cell minimums, straight and diagonal steps apart. |
| HOOK-2 | **Right** | N times the *rounded* damage (checked for all rates in Plant.cs at 2, 4, 7, 8 turns). |
| HOOK-3 | **Right** | Birds: `FlightTick` runs while the cooldown is above 0. Hostiles and prisoners: every comp and the stance tracker tick every tick, so other mods' comps are covered without a list. Wild animals keep comps on the 250-tick beat (documented trim). |
| HOOK-4 | **Right** | The two outer chances (0.7 and 0.03) are scaled instead; falls back to the old way if they aren't found exactly once. The fleck part stays (visual). |
| HOOK-5 | **Right** | Highlight and reset run on skipped frames too. |
| HOOK-6 | **Right** | Turn = tick/2000 + id + id/2000. Model, 310,000 plants, N = 8: peak 155 -> 20 updates per tick, mean 19.4 in both. |
| SPEED-A | Mechanism right, **not worth it at 325x325** | 22 Dec test day: all of `PathFinderTick` (waiting for grids and searches included) is 0.033 ms/tick, under the 0.05 bar. Open for 1000x1000; A1 comes first there, with Area.Invert/Clear handled. |
| SPEED-B | Right in the code | `StatWorker.temporaryStatCache` already answers the second question in a tick. Removal offered to the player. |
| SPEED-C | Right in the code, not built | `RegenerateDirtyLayers` leaves `Dirty` set. No measurement; take it if panning feels uneven. |
