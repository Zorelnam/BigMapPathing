using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using Verse;

namespace BigMapPathing;

public static class Stats
{
    /// <summary>v0.31: a CSV whose columns changed is moved aside (name_before-YYYYMMDD-HHMM.csv) so old and new rows don't mix.</summary>
    public static void RotateIfHeaderChanged(string path, string header)
    {
        try
        {
            if (!File.Exists(path)) return;
            string? first;
            using (var r = new StreamReader(path)) first = r.ReadLine();
            if (first == header) return;
            string aside = Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + "_before-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".csv");
            if (!File.Exists(aside)) File.Move(path, aside);
        }
        catch (Exception e) { Log.Warning($"[BigMapPathing] Could not move old {path} aside: {e.Message}"); }
    }

    private const double FlushSeconds = 5.0;

    // Window counters (reset on each flush).
    private static long searches, searchTicks, maxSearchTicks, failed, pathCells, expanded, fastSearches;
    private static long requests, gridJobs, mainTicks, gatherTicks;

    public static long LifetimeSearches, LifetimeFast;

    private static long lastFlushTimestamp;
    private static int lastGameTick = -1;
    private static bool headerWritten;
    private static bool warnedNoSearches;
    private static int noSearchWindows;

    private static string? filePath;
    public static string FilePath
    {
        get
        {
            if (filePath == null)
            {
                try { filePath = Path.Combine(GenFilePaths.SaveDataFolderPath, "BigMapPathing", "stats.csv"); }
                catch { filePath = "(unavailable)"; }
            }
            return filePath;
        }
    }

    public static void CreateDir()
    {
        string? dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
    }

    public static void AddSearch(long ticks, int pathLength, bool fast)
    {
        Interlocked.Increment(ref searches);
        Interlocked.Increment(ref LifetimeSearches);
        if (fast) { Interlocked.Increment(ref fastSearches); Interlocked.Increment(ref LifetimeFast); }
        Interlocked.Add(ref searchTicks, ticks);
        if (pathLength == 0) Interlocked.Increment(ref failed);
        else Interlocked.Add(ref pathCells, pathLength);
        long cur;
        while (ticks > (cur = Interlocked.Read(ref maxSearchTicks)) &&
               Interlocked.CompareExchange(ref maxSearchTicks, ticks, cur) != cur) { }
    }

    public static void AddExpanded(int n) => Interlocked.Add(ref expanded, n);
    public static void AddRequests(int n) => Interlocked.Add(ref requests, n);
    public static void AddGridJob() => Interlocked.Increment(ref gridJobs);
    public static void AddMainThread(long t) => Interlocked.Add(ref mainTicks, t);
    public static void AddGather(long t) => Interlocked.Add(ref gatherTicks, t);

    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    public static void ResetWindow() { lastFlushTimestamp = 0; lastGameTick = -1; }

    public static void MaybeFlush()
    {
        long now = Stopwatch.GetTimestamp();
        if (lastFlushTimestamp == 0)
        {
            lastFlushTimestamp = now;
            lastGameTick = Find.TickManager.TicksGame;
            return;
        }
        double seconds = (now - lastFlushTimestamp) / (double)Stopwatch.Frequency;
        if (seconds < FlushSeconds)
        {
            return;
        }

        int gameTick = Find.TickManager.TicksGame;
        double tps = (gameTick - lastGameTick) / seconds;
        lastFlushTimestamp = now;
        lastGameTick = gameTick;

        long s = Interlocked.Exchange(ref searches, 0);
        long st = Interlocked.Exchange(ref searchTicks, 0);
        long mx = Interlocked.Exchange(ref maxSearchTicks, 0);
        long f = Interlocked.Exchange(ref failed, 0);
        long pc = Interlocked.Exchange(ref pathCells, 0);
        long ex = Interlocked.Exchange(ref expanded, 0);
        long fs = Interlocked.Exchange(ref fastSearches, 0);
        long rq = Interlocked.Exchange(ref requests, 0);
        long gj = Interlocked.Exchange(ref gridJobs, 0);
        long mt = Interlocked.Exchange(ref mainTicks, 0);
        long gt = Interlocked.Exchange(ref gatherTicks, 0);

        // v0.87.3: a request scheduled in the last tick before a flush finishes in the next window, so one quiet window
        // with a request or two and no finished search is normal at low request rates. Warn only after 3 in a row.
        if (!Patches.StatsWanted) noSearchWindows = 0; // v1.0.23: searches are only counted while stats are wanted
        else if (rq > 0 && s == 0) noSearchWindows++; else if (s > 0) noSearchWindows = 0;
        if (noSearchWindows >= 3 && !warnedNoSearches)
        {
            warnedNoSearches = true;
            Log.Warning("[BigMapPathing] Path requests were scheduled but no searches went through the patched PathFinderJob.Execute. The patch may not be taking effect on this build.");
        }

        Profiler.FlushAll(gameTick);
        StatProfiler.Flush(gameTick);
        try { SlowPathLog.Flush(); } catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] slow path log: {e.Message}", 77140402); }
        try { PathHeatmap.Flush(); } catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] heat maps: {e.Message}", 77140414); }
        try { Hitches.Flush(); } catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] hitches: {e.Message}", 77140415); }
        try { Events.Flush(); } catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] events: {e.Message}", 77140416); }
        if (BigMapPathingMod.Settings.profileLookups) try { LookupCounter.Flush(gameTick); } catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] lookup counter: {e.Message}", 77140440); }
        if (BigMapPathingMod.Settings.profileThings) try { ThingProfiler.Flush(gameTick); } catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] thing timer: {e.Message}", 77140422); }
        if (BigMapPathingMod.Settings.profileDiag) try { Diagnostics.Flush(); } catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] diagnostics: {e.Message}", 77140417); }
        else GcEvents.SyncStream(); // v1.0.28 (audit E12)
        if (WorkGiverProfiler.Active) { WorkGiverProfiler.Flush(); BillProfiler.Flush(); } // v1.0.29 (audit F18): files written here, not in a pawn tick
        try { SpeedTrims.Flush(tps); } catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] speed: {e.Message}", 77140406); }
        try { WorldPawnTrims.MaybeCensus(gameTick); } catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] world census: {e.Message}", 77140404); }
        try { Verify.Flush(); } catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] mismatches: {e.Message}", 77140432); }
        try { RateLog.MaybeWrite(gameTick); } catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] rates: {e.Message}", 77140433); }

        if (!BigMapPathingMod.Settings.writeStats)
        {
            return;
        }

        try
        {
            var inv = CultureInfo.InvariantCulture;
            Map? map = Find.CurrentMap;
            string mapSize = map != null ? $"{map.Size.x}x{map.Size.z}" : "-";
            string mode = BigMapPathingMod.Settings.fastReset ? (fs == s ? "fast" : "mixed") : "vanilla";
            long found = s - f;
            string line = string.Format(inv,
                "{0:yyyy-MM-dd HH:mm:ss},{1},{2},{3},{4:F1},{5},{6},{7},{8:F3},{9:F2},{10},{11:F1},{12},{13:F1},{14:F2},{15:F1},{16}\n",
                DateTime.Now, mode, mapSize, Find.Maps.Count, tps, gameTick,
                rq, s,
                s > 0 ? Ms(st) / s : 0,            // avg ms per search
                Ms(mx),                              // max ms single search
                f,                                   // failed searches
                found > 0 ? pc / (double)found : 0, // avg path length
                fs > 0 ? ex / fs : 0,                // avg nodes expanded (fast mode only)
                Ms(st) / seconds,                    // worker ms per real second (all threads)
                Ms(mt) / seconds,                    // main-thread ms per second in PathFinderTick (includes waiting)
                Ms(gt) / seconds,                    // ms per second in GatherData
                gj);                                 // full-map cost-grid jobs scheduled

            CreateDir();
            if (!headerWritten)
            {
                headerWritten = true;
                bool exists = File.Exists(FilePath);
                string header = (exists ? "" : "time,mode,map,maps,tps,gameTick,requests,searches,avgSearchMs,maxSearchMs,failed,avgPathLen,avgExpanded,searchMsPerSec,mainThreadMsPerSec,gatherMsPerSec,gridJobs\n")
                    + $"# session start {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n";
                File.AppendAllText(FilePath, header);
            }
            File.AppendAllText(FilePath, line);
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"[BigMapPathing] Could not write stats: {e.Message}", 77140213);
        }
    }
}
