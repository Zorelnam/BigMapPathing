using System;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using Verse;

namespace BigMapPathing;

/// <summary>
/// Line-for-line copy of vanilla PathFinderJob.Execute (checked against 1.7.5041), except that the
/// calcGrid.Clear() over the whole map is replaced by a lazy reset: every node is
/// reset to default the first time this search touches it, tracked by a per-thread
/// generation stamp. A node that was never touched is never read, so the search sees
/// exactly the same values as vanilla and produces the same path.
/// </summary>
public static class FastSearch
{
    /// <summary>
    /// Speed-aware heuristic (v0.10, optional, on by default). Vanilla estimates the remaining
    /// distance as 13 ticks per cell for every pawn. A pawn whose steps cost more (slow animals,
    /// walking pace, carrying) then gets an estimate far below the real cost, and A* floods
    /// most of the map: wild animals leaving a 1000x1000 map expanded ~940k cells (200+ ms each).
    /// Here the estimate uses the pawn's own ticks per cell (never below 13). For colonists
    /// (strength 1) it stays a lower bound, so paths are still the cheapest; for animals and AI it
    /// keeps the same greediness vanilla gives a 13-tick pawn.
    /// </summary>
    public static volatile bool SpeedAware = true;

    /// <summary>
    /// Terrain-aware estimate (v0.17, on by default). Even with the pawn's own speed, the estimate
    /// only counts walking time; it ignores the extra cost of the ground. In winter almost every
    /// cell carries a snow cost, so each real step costs far more than the estimate and A* floods
    /// again: a trader caravan leaving a snowy 1000x1000 map expanded ~800k cells per search
    /// (~190 ms), and its 15 members re-searched every second or two.
    /// Here we sample the ground cost along the straight line from start to goal and add part of
    /// the average to the per-cell estimate. Only for AI and animals (strength above 1); colonists
    /// keep vanilla's estimate so their paths stay the cheapest.
    /// </summary>
    public static volatile bool TerrainAware = true;
    public const int TerrainMinDistance = 40;

    /// <summary>
    /// v0.20 long-trip estimate for colonists. Trips over 300 cells (hauling mods run to the
    /// map edge, mining trips) checked 100k-550k cells and took 25-110 ms. For those trips only,
    /// the estimate adds the 10th-percentile ground cost sampled along the straight line (so a few
    /// rough patches or a stretch of river don't inflate it, and a shoveled road still gets used)
    /// and leans 10% harder toward the goal. Simulated 500-cell haul: summer 73k -> 0.6k cells,
    /// winter snow 355k -> 0.5k cells, paths about 2-4% longer. Shorter trips stay exactly vanilla.
    /// </summary>
    public static volatile bool LongTripColonist = true;
    public const int LongTripCells = 300;
    public const float LongTripWeight = 1.1f;

    /// <summary>Average extra ground cost per cell along the straight line (impassable cells skipped).</summary>
    public static float TerrainExtra(ref PathFinderJob job) => TerrainExtra(ref job, out _);

    /// <summary>Extra per-cell estimate from the ground, and the weight to apply (1 = none).</summary>
    public static float TerrainExtra(ref PathFinderJob job, out float weight)
    {
        weight = 1f;
        IntVec3 a = job.start, b = job.destCell;
        int dx = b.x - a.x, dz = b.z - a.z;
        int dist = math.max(math.abs(dx), math.abs(dz));
        bool colonist = job.heuristicStrength <= 1.0001f;
        // Colonists keep vanilla's exact estimate on trips under 300 cells: the in-game self-test
        // showed a half-average correction on trips over 150 cells made their paths ~6% longer.
        if (colonist ? (!LongTripColonist || dist < LongTripCells) : (!TerrainAware || dist < TerrainMinDistance))
        {
            return 0f;
        }
        int n = math.min(64, dist);
        Span<int> samples = stackalloc int[64];
        long sum = 0;
        int count = 0;
        int cells = job.indices.NumGridCells;
        for (int i = 1; i <= n; i++)
        {
            int idx = job.indices.CellToIndex(new IntVec3(a.x + dx * i / n, 0, a.z + dz * i / n));
            if ((uint)idx >= (uint)cells) continue;
            int c = IndexCost(ref job, idx);
            if (c >= 10000) continue;
            c = math.min(c, 300);
            sum += c;
            samples[count++] = c;
        }
        if (colonist)
        {
            weight = LongTripWeight;
        }
        if (count * 4 < n)
        {
            return 0f;
        }
        if (!colonist)
        {
            return (float)sum / count;
        }
        // 10th percentile: insertion sort of at most 64 values.
        for (int i = 1; i < count; i++)
        {
            int v = samples[i], j = i - 1;
            while (j >= 0 && samples[j] > v) { samples[j + 1] = samples[j]; j--; }
            samples[j + 1] = v;
        }
        return samples[count / 10];
    }

    /// <summary>v1.0.23 (audit B2/B3): the game's own PathFinderJob.Execute (a Harmony reverse patch: the original
    /// code, none of the patches), for the sampled self-check below.</summary>
    public static void OriginalExecute(ref PathFinderJob instance) => throw new NotImplementedException("reverse patch not applied");
    public static bool OriginalReady;
    [ThreadStatic] private static int checkCountdown;
    public static long SelfChecksPassed;

    /// <summary>About 1 search in 4096 (per worker thread) while self-checks are on: run the game's own search, then
    /// ours with the game's estimate, and compare cost, length and every cell. A difference means the copy no longer
    /// matches the game (a game update, or a mistake): the caller switches the fast search off. The job then holds the
    /// answer of the options actually chosen (ours again when a path-estimate trim is on). Returns null when equal.</summary>
    public static string? CheckedSearch(ref PathFinderJob job, out int expanded)
    {
        OriginalExecute(ref job);
        int cost = job.result.Value.pathCost, len = job.path.Length;
        var cellsGame = new IntVec3[len];
        for (int i = 0; i < len; i++) cellsGame[i] = job.path[i];
        expanded = Execute(ref job, pure: true);
        string? diff = null;
        if (job.result.Value.pathCost != cost || job.path.Length != len) diff = $"game cost {cost} / {len} cells, ours {job.result.Value.pathCost} / {job.path.Length} cells";
        else for (int i = 0; i < len; i++) if (job.path[i] != cellsGame[i]) { diff = $"cell {i}: game {cellsGame[i]}, ours {job.path[i]}"; break; }
        if (diff != null) return $"path {job.start} -> {job.destCell}: {diff}";
        System.Threading.Interlocked.Increment(ref SelfChecksPassed);
        if (SpeedAware || TerrainAware || LongTripColonist) expanded = Execute(ref job); // the answer with the chosen estimate
        return null;
    }

    public static bool CheckDue()
    {
        if (!OriginalReady || BigMapPathingMod.Settings?.selfChecks != true) return false;
        if (--checkCountdown > 0) return false;
        checkCountdown = 4096;
        return true;
    }

    [ThreadStatic] private static int[]? stamps;
    [ThreadStatic] private static int generation;

    /// <summary>
    /// v0.23 heat maps: per-cell state of the search that just ran on this thread
    /// (0 = not reached, 1 = in the open list, 2 = expanded). Called right after Execute.
    /// </summary>
    public static byte[] CaptureStates(ref PathFinderJob job, bool usedFastReset)
    {
        int cells = job.indices.NumGridCells;
        var res = new byte[cells];
        int[]? st = stamps;
        int gen = generation;
        bool stamped = usedFastReset && st != null && st.Length >= cells;
        for (int i = 0; i < cells; i++)
        {
            if (stamped && st![i] != gen) continue;
            var s = job.calcGrid[i].status;
            if (s == PathFinderJob.CalcNode.Status.Closed) res[i] = 2;
            else if (s == PathFinderJob.CalcNode.Status.Open) res[i] = 1;
        }
        return res;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Touch(ref PathFinderJob job, int[] st, int gen, int index)
    {
        if (st[index] != gen)
        {
            st[index] = gen;
            job.calcGrid[index] = default;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int IndexCost(ref PathFinderJob job, int index)
    {
        if (job.providerCost[index] == ushort.MaxValue)
        {
            return 10000;
        }
        return math.max(job.grid[index], job.providerCost[index]) + (job.blocked[index] ? 175 : 0);
    }

    /// <summary>Runs the search. Returns the number of nodes expanded. <paramref name="pure"/> (v1.0.23 self-check):
    /// vanilla's estimate (13 per cell, no speed/terrain/long-trip trims), so the result must equal the game's.</summary>
    public static int Execute(ref PathFinderJob job, bool pure = false)
    {
        int cells = job.indices.NumGridCells;
        int[]? st = stamps;
        if (st == null || st.Length < cells)
        {
            st = stamps = new int[cells];
            generation = 0;
        }
        int gen = ++generation;
        if (gen == int.MaxValue)
        {
            Array.Clear(st);
            generation = gen = 1;
        }

        // vanilla: calcGrid.Clear();  <- removed, replaced by Touch()
        job.frontier.Clear();
        job.path.Clear();
        job.result.Value = default;
        int num = job.indices.CellToIndex(job.destCell);
        bool flag = job.destRect.Area == 1;
        float hScale = 13f;
        if (!pure && SpeedAware)
        {
            // v1.0.23 (audit B6): for colonists (strength 1) keep the estimate a true lower bound. The game rounds the
            // diagonal ticks separately (RoundToInt(unrounded x 1.41421)), so C x 1.41421 can exceed D by up to ~0.5;
            // min(C, D / 1.41421) never overshoots a cardinal or a diagonal step. Others keep the greedier C.
            hScale = job.heuristicStrength <= 1.0001f
                ? math.max(13f, math.min((float)job.moveTicksCardinal, (float)job.moveTicksDiagonal * 0.70710678f))
                : math.max(13f, (float)job.moveTicksCardinal);
        }
        if (!pure && (TerrainAware || LongTripColonist))
        {
            float extra = TerrainExtra(ref job, out float weight);
            hScale = (hScale + math.min(extra, hScale * 4f)) * weight;
        }
        int num2 = 0;
        // v1.0.23 (audit B3): loop-invariant values read once per search, and neighbour indices from a delta table
        // (CellToIndex(c + offset) == index(c) + dz * sizeX + dx). Same values, same order, same writes as before.
        int sizeX = job.indices.SizeX;
        int reopenPenalty = Mathf.CeilToInt((float)job.moveTicksCardinal * 0.8f);
        Span<int> delta = stackalloc int[8];
        for (int k = 0; k < 8; k++) { IntVec3 o = CellConnectionExtensions.OffsetFromBitIndex[k]; delta[k] = o.z * sizeX + o.x; }

        // InitalizeSearch
        {
            int s = job.indices.CellToIndex(job.start);
            Touch(ref job, st, gen, s);
            PathFinderJob.CalcNode v = job.calcGrid[s];
            v.parentIndex = s;
            v.status = PathFinderJob.CalcNode.Status.Open;
            job.calcGrid[s] = v;
            job.frontier.Enqueue(s, 0f);
        }

        while (job.frontier.Count > 0)
        {
            job.frontier.Dequeue(out var element, out var priority);
            // v1.0.23 (audit B3): no Touch here: every node in the frontier was touched in this search before it was
            // queued (start above, neighbours below), and the frontier is cleared at the start.
            PathFinderJob.CalcNode cur = job.calcGrid[element];
            if (!Mathf.Approximately(priority, cur.fCost) || cur.status == PathFinderJob.CalcNode.Status.Closed)
            {
                continue;
            }
            IntVec3 intVec = job.indices.IndexToCell(element);
            if (flag)
            {
                if (element == num)
                {
                    FinalizePath(ref job, element);
                    break;
                }
            }
            else if (job.destRect.Contains(intVec) && !job.excludedRectIndices.Contains(element))
            {
                FinalizePath(ref job, element);
                break;
            }
            if (num2 >= cells)
            {
                break;
            }
            int gElem = cur.gCost; // the element's node isn't written inside the neighbour loop (a neighbour is never itself)
            CellConnection connections = job.connectivity[element];
            int num3 = connections.BitLoopEndIndex();
            for (int i = 0; i < num3; i++)
            {
                CellConnection cellConnection = CellConnectionExtensions.FlagFromBitIndex[i];
                if (!connections.HasBit(cellConnection))
                {
                    continue;
                }
                int num4 = element + delta[i];
                Touch(ref job, st, gen, num4);
                PathFinderJob.CalcNode n = job.calcGrid[num4]; // read once; written back once below
                if (n.status == PathFinderJob.CalcNode.Status.Closed)
                {
                    continue;
                }
                int num5 = IndexCost(ref job, num4);
                if (num5 >= 10000)
                {
                    continue;
                }
                bool diagonal = cellConnection.Diagonal();
                if (diagonal)
                {
                    IntVec3 off = CellConnectionExtensions.OffsetFromBitIndex[i];
                    int num6 = element + off.x;          // (intVec2.x, intVec.z)
                    int num7 = element + off.z * sizeX;  // (intVec.x, intVec2.z)
                    if (IndexCost(ref job, num6) >= 10000 || IndexCost(ref job, num7) >= 10000 || job.buildings.IsSet(num6) || (!job.traverseParams.canBashFences && job.fences.IsSet(num6)) || job.buildings.IsSet(num7) || (!job.traverseParams.canBashFences && job.fences.IsSet(num7)))
                    {
                        continue;
                    }
                }
                num5 = ((!diagonal) ? (num5 + job.moveTicksCardinal) : (num5 + job.moveTicksDiagonal));
                int num8 = num5 + gElem;
                PathFinderJob.CalcNode.Status status = n.status;
                if (status != PathFinderJob.CalcNode.Status.None)
                {
                    int num9 = 0;
                    if (status == PathFinderJob.CalcNode.Status.Closed)
                    {
                        num9 = reopenPenalty;
                    }
                    if (n.gCost <= num8 + num9)
                    {
                        continue;
                    }
                }
                if (status == PathFinderJob.CalcNode.Status.None)
                {
                    IntVec3 intVec2 = intVec + CellConnectionExtensions.OffsetFromBitIndex[i];
                    IntVec3 intVec3 = job.destCell - intVec2;
                    if (intVec3.x != 0 || intVec3.z != 0)
                    {
                        int num10 = math.abs(intVec3.x);
                        int num11 = math.abs(intVec3.z);
                        float num12 = 1f * (float)(num10 + num11) + -0.58579004f * (float)math.min(num10, num11);
                        n.hCost = num12 * hScale * job.heuristicStrength;
                    }
                }
                float num13 = (float)num8 + n.hCost;
                if (num13 < 0f)
                {
                    num13 = 0f;
                }
                n.gCost = num8;
                n.fCost = num13;
                n.parentIndex = element;
                n.status = PathFinderJob.CalcNode.Status.Open;
                job.calcGrid[num4] = n;
                job.frontier.Enqueue(num4, num13);
            }
            num2++;
            cur = job.calcGrid[element];
            cur.status = PathFinderJob.CalcNode.Status.Closed;
            job.calcGrid[element] = cur;
        }
        return num2;
    }

    private static void FinalizePath(ref PathFinderJob job, int finalIndex)
    {
        int num = finalIndex;
        while (true)
        {
            job.path.Add(job.indices.IndexToCell(num)); // v1.0.23 (B3): no Touch, every node on the parent chain was expanded in this search
            int parentIndex = job.calcGrid[num].parentIndex;
            if (num == parentIndex)
            {
                break;
            }
            num = parentIndex;
        }
        PathFinderJob.ResultData value = default;
        value.pathCost = job.calcGrid[finalIndex].gCost;
        job.result.Value = value;
    }
}
