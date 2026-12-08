using System;
using System.Numerics;

namespace BigMapPathing;

/// <summary>
/// Game-independent core of the fast gas grid: a bitset indexed by a cell's position in the
/// map's fixed random cell order ("rank"). A bit may be set for a cell with no gas (harmless:
/// vanilla's per-cell work is a no-op there) but must never be clear for a cell with gas.
/// </summary>
public sealed class GasScan
{
    public readonly int Area;
    public readonly int[] Rank;    // cell index -> rank
    public readonly ulong[] Bits;  // rank -> "may have gas"

    public GasScan(int area, Func<int, int> cellIndexAtRank)
    {
        Area = area;
        Rank = new int[area];
        Bits = new ulong[(area + 63) >> 6];
        for (int r = 0; r < area; r++) Rank[cellIndexAtRank(r)] = r;
    }

    /// <summary>v0.82: with a rank table that is already built (shared between the gas grid and the ice tracker).</summary>
    public GasScan(int[] rank)
    {
        Area = rank.Length;
        Rank = rank;
        Bits = new ulong[(Area + 63) >> 6];
    }

    public void Mark(int cellIndex) { int r = Rank[cellIndex]; Bits[r >> 6] |= 1UL << (r & 63); }
    public void ClearRank(int r) { Bits[r >> 6] &= ~(1UL << (r & 63)); }

    public void Rebuild(uint[] density)
    {
        Array.Clear(Bits);
        for (int i = 0; i < density.Length && i < Area; i++)
            if (density[i] != 0) Mark(i);
    }

    /// <summary>
    /// Same visiting order as vanilla's
    /// <c>for (i &lt; num) { if (cycle &gt;= area) cycle = 0; Visit(cycle); cycle++; }</c>
    /// but only ranks whose bit is set are visited. The bitset is re-read after every visit, so
    /// gas that spreads to a later cell in the same window is still visited, exactly like vanilla.
    /// </summary>
    public void Sweep(ref int cycle, int num, Action<int> visitRank)
    {
        int c = cycle, remaining = num;
        while (remaining > 0)
        {
            if (c >= Area) c = 0;
            int take = Math.Min(remaining, Area - c);
            ScanRange(c, c + take, visitRank);
            c += take;
            remaining -= take;
        }
        cycle = c;
    }

    private void ScanRange(int lo, int hi, Action<int> visitRank)
    {
        int r = lo;
        while (r < hi)
        {
            int k = r >> 6;
            ulong w = Bits[k] & (~0UL << (r & 63));
            if (w == 0) { r = (k + 1) << 6; continue; }
            int p = (k << 6) + BitOperations.TrailingZeroCount(w);
            if (p >= hi) break;
            visitRank(p);
            r = p + 1;
        }
    }
}
