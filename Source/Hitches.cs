using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using HarmonyLib;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.23 hitch catcher. Averages hide spikes, so this looks at every single frame. When a frame takes
/// longer than the limit, it writes what that one frame did to hitches.csv: game ticks run, the
/// slowest tick, garbage collections and memory allocated, and the most expensive timers of every
/// profiler that is switched on (only timers that ran in that frame). Off when the limit is 0.
/// </summary>
public static class Hitches
{
    private static long frameStart, maxTick, simTicks;
    private static int ticksInFrame;
    private static long[] prev = Array.Empty<long>();
    private static Profiler.Slot[] slots = Array.Empty<Profiler.Slot>();
    private static int version = -1;
    private static int gc0, gc1, gc2;
    private static long alloc;
    // v0.94: compile time on the main thread in the frame (code compiled on first use; post-load stalls may be this)
    private static long jitTicks, jitMethods;
    private static readonly ConcurrentQueue<string> lines = new();
    public static long Caught;

    public static string FilePath => Path.Combine(Path.GetDirectoryName(Stats.FilePath)!, "hitches.csv");

    public static void Apply(Harmony h)
    {
        h.Patch(AccessTools.Method(typeof(TickManager), nameof(TickManager.TickManagerUpdate)),
            prefix: new HarmonyMethod(typeof(Hitches), nameof(Frame_Prefix)) { priority = Priority.First });
    }

    // From SpeedTrims' DoSingleTick finalizer.
    public static void NoteTick(long ticks)
    {
        ticksInFrame++;
        simTicks += ticks;
        if (ticks > maxTick) maxTick = ticks;
    }

    public static void Frame_Prefix()
    {
        int limit = BigMapPathingMod.Settings.hitchMs;
        long now = Stopwatch.GetTimestamp();
        if (limit <= 0) { frameStart = 0; TickPhases.SlowThings.Clear(); return; }
        if (version != Profiler.AllVersion)
        {
            version = Profiler.AllVersion;
            var old = slots; var oldPrev = prev;
            slots = Profiler.AllSlots();
            prev = new long[slots.Length];
            for (int i = 0; i < slots.Length; i++)
            {
                int j = i < old.Length && ReferenceEquals(old[i], slots[i]) ? i : -1;
                prev[i] = j >= 0 ? oldPrev[j] : slots[i].Total;
            }
        }
        if (frameStart != 0)
        {
            double frameMs = (now - frameStart) * 1000.0 / Stopwatch.Frequency;
            // v0.25: at high speed a frame runs 20+ ticks and is long by design, so a hitch is a single slow
            // tick, or a slow frame outside the ticks (drawing, UI, saving, loading).
            double f0 = 1000.0 / Stopwatch.Frequency;
            // v1.0.27 (audit E7): with steady frame rate a frame always lasts 1000/FPS ms, the limiter's wait included;
            // a frame counts as slow outside the ticks only if it also came in late by half the limit
            double cap = FrameCap.TargetFrameMs;
            bool slowOutside = frameMs - simTicks * f0 >= limit && (cap <= 0 || frameMs - cap >= limit * 0.5);
            if ((maxTick * f0 >= limit || slowOutside) && lines.Count < 2000)
            {
                try { Capture(frameMs); } catch { }
            }
        }
        // New frame: reset the baselines.
        TickPhases.SlowThings.Clear();
        for (int i = 0; i < slots.Length; i++) prev[i] = slots[i].Total;
        gc0 = GC.CollectionCount(0); gc1 = GC.CollectionCount(1); gc2 = GC.CollectionCount(2);
        alloc = Diagnostics.AllocatedBytes();
        try { jitTicks = System.Runtime.JitInfo.GetCompilationTime(true).Ticks; jitMethods = System.Runtime.JitInfo.GetCompiledMethodCount(true); } catch { jitTicks = jitMethods = -1; }
        ticksInFrame = 0; maxTick = 0; simTicks = 0;
        frameStart = Stopwatch.GetTimestamp();
    }

    private static void Capture(double frameMs)
    {
        var inv = CultureInfo.InvariantCulture;
        double f = 1000.0 / Stopwatch.Frequency;
        var top = Enumerable.Range(0, slots.Length)
            .Select(i => (i, d: slots[i].Total - prev[i]))
            .Where(x => x.d > 0)
            .OrderByDescending(x => x.d)
            .Take(12)
            .Select(x => string.Format(inv, "{0}: {1}={2:F1}", slots[x.i].Owner?.Name ?? "?", slots[x.i].Name.Trim().Replace("\"", "'").Replace(";", ","), x.d * f));
        long a = Diagnostics.AllocatedBytes();
        string jit = "";
        try
        {
            if (jitTicks >= 0)
            {
                double jms = (System.Runtime.JitInfo.GetCompilationTime(true).Ticks - jitTicks) / 10000.0;
                long jn = System.Runtime.JitInfo.GetCompiledMethodCount(true) - jitMethods;
                if (jn > 0) jit = string.Format(inv, "; code compiled on first use (main thread): {0:F1} ms, {1} methods", jms, jn);
            }
        }
        catch { }
        lines.Enqueue(string.Format(inv, "{0:yyyy-MM-dd HH:mm:ss.fff},{1:F1},{2},{3:F1},{4:F1},{5},{6},{7},{8:F1},{9},\"{10}\"\n",
            DateTime.Now, frameMs, ticksInFrame, simTicks * f, maxTick * f,
            GC.CollectionCount(0) - gc0, GC.CollectionCount(1) - gc1, GC.CollectionCount(2) - gc2,
            alloc > 0 && a > 0 ? (a - alloc) / 1048576.0 : -1, Find.TickManager?.CurTimeSpeed.ToString() ?? "?",
            string.Join("; ", top)
                + (TickPhases.SlowThings.Count > 0 ? "; slow single things: " + string.Join(", ", TickPhases.SlowThings
                    .GroupBy(x => x.def).OrderByDescending(g => g.Sum(x => x.ms)).Take(8)
                    .Select(g => string.Format(inv, "{0} x{1}={2:F1}", g.Key, g.Count(), g.Sum(x => x.ms)))) : "")
                + jit));
        Caught++;
    }

    // Main thread, from Stats.MaybeFlush.
    public static void Flush()
    {
        if (lines.IsEmpty) return;
        var sb = new StringBuilder();
        while (lines.TryDequeue(out var l)) sb.Append(l);
        try
        {
            Stats.CreateDir();
            if (!File.Exists(FilePath))
                File.AppendAllText(FilePath, "time,frameMs,ticksInFrame,simMs,slowestTickMs,gcGen0,gcGen1,gcGen2,allocatedMB,speed,topTimers (profiler: timer=ms; only profilers that are on)\n");
            File.AppendAllText(FilePath, sb.ToString());
        }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] hitches.csv: {e.Message}", 77140410); }
    }
}
