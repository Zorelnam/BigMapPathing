# ADR-0087: The memory button sets the server garbage collector

- **Status:** Accepted (player: "Yes, build everything", 2026-12-22; v1.0.56). Replaces the config-button part of ADR-0009. ADR-0033 stands (no restart at launch).

## Context
Started from Steam the game runs .NET's workstation collector (one core, 8 MB steps): 17 cleanups in 10 s of normal play. The test days ran the server collector (8 heaps, 200 MB)
because RimWorld Loading Optimizer passes it to a restarted game. The button's old keys (System.GC.Gen0Size, Gen0MaxBudget) hardly work on this runtime.

## Decision
The button (Tools tab, Memory) writes `System.GC.Server: true` and `System.GC.HeapCount: min(8, half the logical processors)` into RimWorld.runtimeconfig.json, after a
confirmation, with a copy of the file next to it. Undo takes our lines out and gives the original text back. Both take the old keys out. Not offered below 16 GB of memory.
Never automatic (ADR-0009).

## Consequences
Counts from the next start; a game update or Steam's file check undoes it (the page says so). 1-2 GB more memory. Expected a couple of percent and fewer small hiccups: an estimate
until the engine settings test (ADR-0090) has run. The keys were checked in the player's coreclr.dll and on a standard .NET 10.

## References
Source/GcTuner.cs; Tests/gcedittest; ADR-0009, ADR-0033, ADR-0090
