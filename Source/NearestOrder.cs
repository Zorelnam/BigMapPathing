using System;

namespace BigMapPathing;

/// <summary>
/// v0.91: visit candidates nearest first and return the first one that passes.
///
/// GenClosest.ClosestThing_Global walks its list in list order and checks every thing that is closer than the best
/// found so far, so the answer is the nearest thing that passes, with ties going to the earliest in the list. Here
/// the candidates are visited in exactly that order of preference (distance, then list position), so the first one
/// that passes is the same answer, and nothing farther than it is ever checked. Pure code (no game types) so the
/// offline test compiles this very file.
/// </summary>
public static class NearestOrder
{
    private const int Buckets = 1024;
    [ThreadStatic] private static long[]? keys;
    [ThreadStatic] private static int[]? counts;
    [ThreadStatic] private static int[]? order;
    [ThreadStatic] private static int[]? posBuf;

    /// <summary>d2[i] = squared distance of candidate i (i = list position order, ascending); returns the index of the
    /// first candidate in (distance, position) order for which pass(i) is true, or -1.</summary>
    public static int First(int[] d2, int m, Func<int, bool> pass)
    {
        if (m <= 0) return -1;
        int max = 0;
        for (int i = 0; i < m; i++) if (d2[i] > max) max = d2[i];
        // Squared distance grows with area, so equal-width buckets of it hold about equal numbers of things.
        int w = max / Buckets + 1;
        var c = counts ??= new int[Buckets + 1];
        Array.Clear(c);
        for (int i = 0; i < m; i++) c[d2[i] / w + 1]++;
        for (int b = 1; b <= Buckets; b++) c[b] += c[b - 1];
        var ord = order;
        if (ord == null || ord.Length < m) order = ord = new int[Math.Max(m, 1024) * 5 / 4];
        // counting sort by bucket (stable: list order kept inside each bucket)
        var pos = posBuf ??= new int[Buckets + 1]; // review 2026-12-08: reused instead of a 4 KB copy per search
        Array.Copy(c, pos, Buckets + 1);
        for (int i = 0; i < m; i++) ord[pos[d2[i] / w]++] = i;
        var k = keys;
        for (int b = 0; b < Buckets; b++)
        {
            int start = c[b], end = c[b + 1], n = end - start;
            if (n == 0) continue;
            if (k == null || k.Length < n) keys = k = new long[Math.Max(n, 256) * 2];
            for (int j = 0; j < n; j++) { int i = ord[start + j]; k[j] = ((long)d2[i] << 32) | (uint)i; }
            Array.Sort(k, 0, n);
            for (int j = 0; j < n; j++)
            {
                int i = (int)(k[j] & 0xFFFFFFFFL);
                if (pass(i)) return i;
            }
        }
        return -1;
    }
}
