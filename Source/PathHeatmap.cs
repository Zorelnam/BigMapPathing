using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Verse;
using Verse.AI;

namespace BigMapPathing;

/// <summary>
/// v0.23 slow path heat maps. For every search the slow path log records (and at most one every
/// 2 seconds), a picture of the whole map is saved to the heatmaps folder:
///   orange = cells the search expanded, yellow = cells it reached but didn't expand,
///   white = the path found, green = start, magenta = goal,
///   black = impassable, blue = water, light grey = snow (darker = deeper), dark grey = ground.
/// One pixel covers 2x2 cells on a 1000x1000 map. The newest 60 pictures are kept.
/// </summary>
public static class PathHeatmap
{
    private sealed class Rec
    {
        public byte[] states = null!; public IntVec3[] path = null!; public IntVec3 start, dest;
        public int w, h; public double ms; public int expanded; public string who = "?"; public Map? map;
        public DateTime time;
    }

    private static readonly ConcurrentQueue<Rec> queue = new();
    private static long lastCapture;
    public static long Written;
    public static string Folder => Path.Combine(Path.GetDirectoryName(Stats.FilePath)!, "heatmaps");

    // Job thread, from SlowPathLog.Note (only for searches over the slow-path limit).
    public static void Capture(ref PathFinderJob job, double ms, int expanded, string who, Map? map)
    {
        if (!BigMapPathingMod.Settings.pathHeatmaps || queue.Count >= 3) return;
        long now = Stopwatch.GetTimestamp();
        long last = System.Threading.Interlocked.Read(ref lastCapture);
        if (last != 0 && now - last < 2 * Stopwatch.Frequency) return;
        System.Threading.Interlocked.Exchange(ref lastCapture, now);
        int cells = job.indices.NumGridCells;
        IntVec3 lastCell = job.indices.IndexToCell(cells - 1);
        var path = new IntVec3[job.path.Length];
        for (int i = 0; i < path.Length; i++) path[i] = job.path[i];
        queue.Enqueue(new Rec
        {
            states = FastSearch.CaptureStates(ref job, BigMapPathingMod.Settings.fastReset && !Rewrites.PathSearch && !Patches.SearchBroken),
            path = path, start = job.start, dest = job.destCell, w = lastCell.x + 1, h = lastCell.z + 1,
            ms = ms, expanded = expanded, who = who, map = map, time = DateTime.Now,
        });
    }

    // Main thread, from Stats.MaybeFlush.
    public static void Flush()
    {
        while (queue.TryDequeue(out var r))
        {
            try { Write(r); } catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] heat map: {e.Message}", 77140411); }
        }
    }

    private static void Write(Rec r)
    {
        int scale = Math.Max(1, (int)Math.Ceiling(Math.Max(r.w, r.h) / 512.0));
        int pw = (r.w + scale - 1) / scale, ph = (r.h + scale - 1) / scale;
        var px = new byte[pw * ph * 3];
        Map? map = r.map != null && r.map.Size.x == r.w && r.map.Size.z == r.h ? r.map : null;
        var best = new byte[pw * ph];      // 2 expanded, 1 reached
        var rank = new byte[pw * ph];      // ground: 4 impassable, 3 water, 2 snow, 1 ground
        for (int z = 0; z < r.h; z++)
        {
            for (int x = 0; x < r.w; x++)
            {
                int q = (z / scale) * pw + x / scale;
                byte st = r.states[z * r.w + x];
                if (st > best[q]) best[q] = st;
                if (best[q] == 0 && rank[q] < 4)
                {
                    var (gr, gc) = Ground(map, x, z);
                    if (gr > rank[q] || (gr == rank[q] && gr == 2 && gc.Item1 > px[q * 3]))
                    {
                        rank[q] = gr;
                        px[q * 3] = gc.Item1; px[q * 3 + 1] = gc.Item2; px[q * 3 + 2] = gc.Item3;
                    }
                }
            }
        }
        for (int q = 0; q < best.Length; q++)
        {
            if (best[q] == 2) { px[q * 3] = 0; px[q * 3 + 1] = 120; px[q * 3 + 2] = 255; }      // expanded: orange
            else if (best[q] == 1) { px[q * 3] = 40; px[q * 3 + 1] = 220; px[q * 3 + 2] = 255; } // reached: yellow
        }
        foreach (var c in r.path) Dot(px, pw, ph, c.x / scale, c.z / scale, 0, (255, 255, 255));
        Dot(px, pw, ph, r.start.x / scale, r.start.z / scale, 3, (0, 220, 0));
        Dot(px, pw, ph, r.dest.x / scale, r.dest.z / scale, 3, (255, 0, 255));

        Directory.CreateDirectory(Folder);
        string safe = new string(r.who.Split('[')[0].Trim().Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray());
        if (safe.Length > 20) safe = safe.Substring(0, 20);
        string file = Path.Combine(Folder, $"heat_{r.time:yyyyMMdd_HHmmss}_{(int)r.ms}ms_{r.expanded}cells_{safe}.bmp");
        WriteBmp(file, px, pw, ph);
        Written++;
        // Keep the newest 60.
        var old = new DirectoryInfo(Folder).GetFiles("heat_*.bmp").OrderByDescending(f => f.Name).Skip(60);
        foreach (var f in old) { try { f.Delete(); } catch { } }
    }

    private static (byte rank, (byte, byte, byte) bgr) Ground(Map? map, int x, int z)
    {
        if (map == null) return (1, (45, 45, 45));
        var c = new IntVec3(x, 0, z);
        try
        {
            if (!c.Walkable(map)) return (4, (0, 0, 0));
            TerrainDef t = c.GetTerrain(map);
            if (t.IsWater) return (3, (200, 110, 30));
            float snow = map.snowGrid.GetDepth(c);
            if (snow > 0.05f) { byte v = (byte)(95 + 90 * Math.Min(1f, snow)); return (2, (v, v, v)); }
        }
        catch { }
        return (1, (45, 45, 45));
    }

    private static void Dot(byte[] px, int pw, int ph, int cx, int cz, int r, (byte b, byte g, byte rr) c)
    {
        for (int z = cz - r; z <= cz + r; z++)
            for (int x = cx - r; x <= cx + r; x++)
            {
                if (x < 0 || z < 0 || x >= pw || z >= ph) continue;
                int p = (z * pw + x) * 3;
                px[p] = c.b; px[p + 1] = c.g; px[p + 2] = c.rr;
            }
    }

    // 24-bit BMP, rows bottom-up (z = 0 is the bottom of the map, like in the game).
    private static void WriteBmp(string file, byte[] px, int w, int h)
    {
        int row = (w * 3 + 3) & ~3;
        int size = 54 + row * h;
        using var fs = new FileStream(file, FileMode.Create, FileAccess.Write);
        using var bw = new BinaryWriter(fs);
        bw.Write((byte)'B'); bw.Write((byte)'M'); bw.Write(size); bw.Write(0); bw.Write(54);
        bw.Write(40); bw.Write(w); bw.Write(h); bw.Write((short)1); bw.Write((short)24); bw.Write(0); bw.Write(row * h);
        bw.Write(2835); bw.Write(2835); bw.Write(0); bw.Write(0);
        var pad = new byte[row - w * 3];
        for (int z = 0; z < h; z++)
        {
            bw.Write(px, z * w * 3, w * 3);
            bw.Write(pad);
        }
    }
}
