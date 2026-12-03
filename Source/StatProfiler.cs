using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// Stat lookup profile → profile_stats.csv. Times StatExtension.GetStatValue /
/// GetStatValueForPawn per StatDef: calls, inclusive time, and "top-level" time
/// (calls not nested inside another stat lookup, so they can be summed without
/// double counting). Used to decide which stats are worth caching.
/// </summary>
public static class StatProfiler
{
    private sealed class Slot { public long Calls, Ticks, TopCalls, TopTicks; }

    private static Slot?[] slots = new Slot?[512];
    private static readonly object growLock = new();
    [ThreadStatic] private static int depth;

    public static string Status = "not applied";
    private static int lastGameTick = -1;
    private static bool headerWritten;

    public static string FilePath => Path.Combine(Path.GetDirectoryName(Stats.FilePath)!, "profile_stats.csv");

    public static void Apply(Harmony h)
    {
        int ok = 0;
        var pre = new HarmonyMethod(typeof(StatProfiler), nameof(Prefix)) { priority = Priority.First };
        var fin = new HarmonyMethod(typeof(StatProfiler), nameof(Finalizer)) { priority = Priority.Last };
        foreach (var name in new[] { nameof(StatExtension.GetStatValue), nameof(StatExtension.GetStatValueForPawn) })
        {
            foreach (var m in typeof(StatExtension).GetMethods().Where(x => x.Name == name))
            {
                var ps = m.GetParameters();
                if (ps.Length < 2 || !typeof(Thing).IsAssignableFrom(ps[0].ParameterType) || ps[1].ParameterType != typeof(StatDef)) continue;
                try { h.Patch(m, prefix: pre, finalizer: fin); ok++; }
                catch (Exception e) { Log.Warning($"[BigMapPathing] StatProfiler: could not patch {name}: {e.Message}"); }
            }
        }
        Status = ok > 0 ? $"{ok} stat entry points timed" : "FAILED (no entry points)";
        Log.Message($"[BigMapPathing] StatProfiler: {Status}. Output: {FilePath}");
    }

    private static Slot Get(StatDef stat)
    {
        int i = stat.index;
        var arr = slots;
        if (i >= arr.Length)
        {
            lock (growLock)
            {
                if (i >= slots.Length) Array.Resize(ref slots, Math.Max(i + 1, slots.Length * 2));
                arr = slots;
            }
        }
        var s = arr[i];
        if (s == null)
        {
            lock (growLock)
            {
                s = slots[i] ??= new Slot();
            }
        }
        return s;
    }

    public static void Prefix(out long __state)
    {
        if (!BigMapPathingMod.Settings.profileStats) { __state = 0; return; }
        depth++;
        __state = Stopwatch.GetTimestamp();
    }

    // Parameter name must match the original methods' StatDef parameter: "stat".
    public static Exception? Finalizer(StatDef stat, long __state, Exception? __exception)
    {
        if (__state != 0)
        {
            long t = Stopwatch.GetTimestamp() - __state;
            depth--;
            if (stat != null)
            {
                var s = Get(stat);
                Interlocked.Increment(ref s.Calls);
                Interlocked.Add(ref s.Ticks, t);
                if (depth == 0)
                {
                    Interlocked.Increment(ref s.TopCalls);
                    Interlocked.Add(ref s.TopTicks, t);
                }
            }
        }
        return __exception;
    }

    public static void Flush(int gameTick)
    {
        if (lastGameTick < 0 || gameTick <= lastGameTick) { lastGameTick = gameTick; Reset(); return; }
        int ticks = gameTick - lastGameTick;
        lastGameTick = gameTick;
        if (!BigMapPathingMod.Settings.profileStats) { Reset(); return; }

        var inv = CultureInfo.InvariantCulture;
        string now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", inv);
        var rows = new List<(string name, long calls, long t, long topCalls, long topT)>();
        var arr = slots;
        double totalTopMs = 0;
        for (int i = 0; i < arr.Length; i++)
        {
            var s = arr[i];
            if (s == null) continue;
            long c = Interlocked.Exchange(ref s.Calls, 0), t = Interlocked.Exchange(ref s.Ticks, 0);
            long tc = Interlocked.Exchange(ref s.TopCalls, 0), tt = Interlocked.Exchange(ref s.TopTicks, 0);
            if (c == 0) continue;
            string name = i < DefDatabase<StatDef>.AllDefsListForReading.Count ? DefDatabase<StatDef>.AllDefsListForReading.FirstOrDefault(d => d.index == i)?.defName ?? ("#" + i) : ("#" + i);
            rows.Add((name, c, t, tc, tt));
            totalTopMs += tt * 1000.0 / Stopwatch.Frequency;
        }
        var sb = new StringBuilder();
        sb.Append(string.Format(inv, "{0},{1},\"(all stats, top-level)\",{2:F1},,{3:F4},{3:F4}\n", now, ticks, rows.Sum(r => r.topCalls) / (double)ticks, totalTopMs / ticks));
        foreach (var r in rows.OrderByDescending(r => r.t).Take(60))
        {
            double ms = r.t * 1000.0 / Stopwatch.Frequency, tms = r.topT * 1000.0 / Stopwatch.Frequency;
            sb.Append(string.Format(inv, "{0},{1},\"{2}\",{3:F2},{4:F2},{5:F4},{6:F4}\n",
                now, ticks, r.name, r.calls / (double)ticks, ms * 1000.0 / r.calls, ms / ticks, tms / ticks));
        }
        try
        {
            Stats.CreateDir();
            if (!headerWritten)
            {
                headerWritten = true;
                if (!File.Exists(FilePath)) File.AppendAllText(FilePath, "time,gameTicks,stat,callsPerTick,avgUs,msPerTick,topLevelMsPerTick\n");
                File.AppendAllText(FilePath, $"# session start {now}\n");
            }
            File.AppendAllText(FilePath, sb.ToString());
        }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Could not write profile_stats.csv: {e.Message}", 77140219); }
    }

    private static void Reset()
    {
        foreach (var s in slots) if (s != null) { s.Calls = 0; s.Ticks = 0; s.TopCalls = 0; s.TopTicks = 0; }
    }
}
