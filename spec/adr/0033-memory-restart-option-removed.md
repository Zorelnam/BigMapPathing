# ADR-0033: The memory restart option is removed

- **Status:** Accepted (v0.96.4, 2026-12-09, player: "if its not helpful lets get rid of it")
- **Supersedes:** the restart-option part of ADR-0009 (the runtimeconfig button stays as it was)

## Context
Since v0.33 the mod could restart the game once at launch with DOTNET_GCgen0size (v0.83 sizes 16-128 MB, v0.96.3
8/16 MB). Its case rested on a Dec 7 baseline of 4.4 % of the time paused without it — one 75 s sample.

## Evidence (test day 2026-12-09 18:04-18:27, same colony, Freezes test twice)
On (16 MB/heap) vs off: 263 vs 271 TPS, sim 2.85 vs 2.86 ms/tick, ~0.12 % vs ~0.11 % paused (44+13 vs 51+16
collections), longest small pause 81 vs 99 ms, one post-load blocking full collection either way (1.68 / 1.41 s).
Allocation was 14 MB/s (27 MB/s on Dec 7); server GC with 8 heaps collects rarely on its own.

## Decision
Removed: the settings (gcRelaunch, gcRelaunchMB), the relaunch at launch, the Freezes preset step, the test day's
comparison session. The test day still strips the two variables from restarts, in case a game started by an older
version is running.

## Consequences
One game start per launch instead of two when it was on. If allocation rates rise again (more mods, bigger colonies),
re-measure with gc_events.csv before bringing anything like it back (features.md "Rejected").

## Note 2026-12-22
Both sides of the 9 Dec comparison ran server GC, because RimWorld Loading Optimizer passes it to a game that restarts itself and the test day
restarts the game. The result says nothing about normal starts from Steam, which use workstation GC (spec/findings.md 2026-12-22). The removal stands; the
GC button (GcTuner) should offer server GC instead of its two gen0 keys, if the player wants it.
