# ADR-0043: Path search buffers sized to the path, not the map (exact, on)

- **Status:** Accepted (v0.99.11, 2026-12-10); confirmed in game 2026-12-10 10:28 (see Consequences)

## Context
The out-of-memory recorder (ADR-0042) caught the test-start OOM on 2026-12-10 09:22:08:
- game process 23.8 GB at the test's start → 32.9 GB 10 s later, managed heap unchanged (~10 GB): ~9 GB native;
- PC commit 48.9 of 49.1 GB (32 GB RAM + page file), free RAM 1.9 GB;
- failing allocation: NativeAllocationRuntime.Allocate ← NativeList`1..ctor ← PathFinder.PathJobOutput.Initialize ←
  GetOrCreatePathJobOutput ← ScheduleBatchedPathJobs ← PathFinderTick (vanilla 1.7 code, no mod hook involved).
RimWorld 1.7: ComputeWorkThisTick takes every due request (no cap); each scheduled search takes a PathUniqueState
(providers + blocked arrays, one entry per cell, ~3 MB on 1M cells) and a PathJobOutput (path NativeList with
capacity = cell count, 12 MB) from pools that only grow. After loading ~600 searches start in one tick: ~9 GB, kept
for the session. The process stayed at ~32.9 GB for the whole 10-minute test.
The path list is only filled with Add (PathFinderJob.FinalizePath, our FastSearch) and read through Length/items
(EmitPath → PawnPath.Initialize, FinalizeRecyclePathJobData, FindPathNow); its capacity is never read. NativeList in
Waylith's UnityStubs keeps Buffer/Length/Capacity in a shared header, so the job's copy and the pooled output see the
same list when it grows; the native allocator takes a lock (safe from search threads).

## Decision
`smallPathBuffers` (exact, on): a transpiler on PathJobOutput.Initialize starts the path list at min(cells, 1024).
Spare PathUniqueStates and PathJobOutputs beyond 64 per pool are disposed every 250 ticks per map, on the main thread
after the tick's searches were scheduled (pool holds only unused ones; the game makes new ones when empty). Stands
aside if another mod patches Initialize before us or the IL isn't the checked shape. No mod names (generic).

## Consequences
Expected: the post-load jump falls from ~9 GB to ~1.8 GB (states only), and that 1.8 GB is freed again within ~250
ticks. Not done (not exact): capping how many searches start per tick. The test measures it (memory.csv).

Measured 2026-12-10 10:28: +2.4 GB at +10 s, back to +0.4 GB at +20 s, 23.6 GB at the end (32.7 GB before); no OOM; TPS unchanged.
