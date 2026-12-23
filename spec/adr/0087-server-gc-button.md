# ADR-0087: The memory button sets the server garbage collector

- **Status:** Accepted (player: "Yes, build everything", 2026-12-22; v1.0.56; third line since v1.0.61). Replaces the config-button part of ADR-0009. ADR-0033 stands (no restart at launch).

## Context
Started from Steam the game runs .NET's workstation collector (one core, 8 MB steps): 17 cleanups in 10 s of normal play. The test days ran the server collector (8 heaps, 200 MB)
because RimWorld Loading Optimizer passes it to a restarted game. The button's old keys (System.GC.Gen0Size, Gen0MaxBudget) hardly work on this runtime.

## Decision
The button (Tools tab, Memory) writes `System.GC.Server: true`, `System.GC.HeapCount: min(8, half the logical processors)` and (v1.0.61) `System.GC.NoAffinitize: true` into
RimWorld.runtimeconfig.json, after a confirmation, with a copy of the file next to it. Undo takes our lines out and gives the original text back. Both take the old keys out. Not offered below 16 GB of memory.
Never automatic (ADR-0009).

**Why the third line (audit of 23 Dec):** with a heap count and nothing else, .NET ties cleaning thread N to logical processor N. On Windows those come in pairs per core, so the player's
eight threads sat on the first four of his eight cores, two on each, while the other four had nothing to do. Our comment said "one per physical core". A mask of the right processors would need the PC's layout; letting
Windows place the threads doesn't. A file with the two lines of v1.0.56-1.0.60 is recognised, and the page offers to add the third (never by itself). The button reads the settings' values, not only their names.

## Consequences
Counts from the next start; a game update or Steam's file check undoes it (the page says so). 1-2 GB more memory. Expected a couple of percent and fewer small hiccups: an estimate
until the engine settings test (ADR-0090) has run. What the third line gives isn't measured in a test day (first look on 23 Dec, v1.0.62: 129 ms per cleanup in the first 120 s, 125 without it): his cleanups stop the game for 70-117 ms each, one every 25-40 s, so it can only make small hiccups shorter (well under 1% TPS).
Every test report says how many cleanups there were and how long each took (v1.0.61). The keys were checked in the player's coreclr.dll and on a standard .NET 10.

## References
Source/GcTuner.cs; Tests/gcedittest; ADR-0009, ADR-0033, ADR-0090
