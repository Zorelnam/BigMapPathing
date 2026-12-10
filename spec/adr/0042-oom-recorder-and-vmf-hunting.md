# ADR-0042: Out-of-memory recorder (always on); hunting check alongside Vehicle Map Framework

- **Status:** Accepted (v0.99.10, 2026-12-10)

## Context
1. The OutOfMemoryException in PathFinderTick ~0.7 s after a test unpauses a freshly loaded 1000×1000 map happened
   again on 2026-12-10 08:26 with v0.99.8, so the ReservationIndex worker-thread race (ADR-0041) was not its cause
   (or not the only one). Four runs out of ~6 "Freezes"-type runs; once the game died ("unknown hard error"). The logged
   stack ends at the pathfinder tick (always "+0x109", same Ref id), and no memory figures exist for those moments.
   Harmony (2.x in the player's game) rethrows with `rethrow` when a finalizer returns the same exception, so the
   short stack is how the game/Waylith reports it, not something our finalizers cut off.
2. The hunting check speed-up (ADR-0040) stood aside in the 08:26 run because Vehicle Map Framework has a bool
   prefix on CastPositionFinder.TryFindCastPosition. Read from its DLL: that prefix only replaces the search with its
   own copy (CastPositionFinderOnVehicle, own EvaluateCell and statics) when shooter and target are on different maps
   of the same base map; otherwise the game's search runs. Our speed-up acts only inside the game's EvaluateCell.

## Decision
1. MemoryWatch: a FirstChanceException handler records the first 5 OutOfMemoryExceptions of a session at the throw
   point (call stack of the throwing thread + process/GC/Windows commit numbers) to oom.txt and the log. Always on: the
   cost is one type test per thrown exception; it is a crash recorder, not a profiler (ADR-0001's "profilers off" is
   about timers that cost time). During tests, memory.csv every 10 s, and memory at start/end in the summary.
2. Compatibility tab entry compatVmfHuntCheck (exact, Auto, Needs OELS.VehicleMapFramework): VMF's prefixes on the
   position search from the reviewed class are not counted as foreign. Any other VMF patch there (postfix, transpiler,
   finalizer, a prefix from another class) or any patch on CanFindHuntingPosition / EvaluateCell /
   CastPositionPreference still makes it stand aside; the self-check still runs the full search with VMF's prefix.

## Consequences
- The next test that hits the OOM tells us where the allocation failed and whether the PC was out of commit
  (pagefile) or the process was huge. Bisecting by turning features off waits for that.
- Hunting work searches with VMF installed get the ADR-0040 speed-up (08:26 run: 88 ms average, 0.42 s max).
