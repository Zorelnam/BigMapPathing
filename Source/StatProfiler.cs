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
/// v1.0.11 repeat counters (main thread, GetStatValue only): a lookup is a repeat when the same thing, stat and
/// post-process flag were already asked in the same tick (or, outside ticks, the same frame). Per stat: repeats,
/// their top-level time (what reuse could save), repeats whose value differed from the earlier answer (what would make
/// plain per-tick reuse wrong), and repeats inside one job choice or outside ticks (drawing and interface), where the
/// exact "read-only stretch" reuse would apply.
/// </summary>
public static class StatProfiler
{
    private sealed class Slot { public long Calls, Ticks, TopCalls, TopTicks, Repeats, RepeatTopTicks, Changed, InJob, InFrame; }
    private struct Seen { public float value; public int scope; } // v1.0.29 (audit F4): a struct, no allocation per first lookup
    [ThreadStatic] private static long endTs; // v1.0.29 (audit F4): the call's end, taken before the repeat bookkeeping
    private static readonly Dictionary<(Thing, StatDef, bool), Seen> seen = new(); // bugcheck: ok R1 emptied every tick and frame, and in Reset
    private static int seenStamp = int.MinValue, jobDepth, jobScope, tickDepth;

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
        foreach (var m in typeof(StatExtension).GetMethods().Where(x => x.Name == nameof(StatExtension.GetStatValue)))
        {
            var ps = m.GetParameters();
            if (ps.Length < 3 || !typeof(Thing).IsAssignableFrom(ps[0].ParameterType) || ps[1].ParameterType != typeof(StatDef) || ps[2].ParameterType != typeof(bool) || m.ReturnType != typeof(float)) continue;
            try { h.Patch(m, postfix: new HarmonyMethod(typeof(StatProfiler), nameof(Repeat_Postfix)) { priority = Priority.Last }); }
            catch (Exception e) { Log.Warning($"[BigMapPathing] StatProfiler: repeat counter off: {e.Message}"); }
        }
        var job = AccessTools.Method(typeof(Verse.AI.Pawn_JobTracker), "DetermineNextJob");
        if (job != null) h.Patch(job, prefix: new HarmonyMethod(typeof(StatProfiler), nameof(Job_Prefix)), finalizer: new HarmonyMethod(typeof(StatProfiler), nameof(Job_Finalizer)));
        var tick = AccessTools.Method(typeof(TickManager), nameof(TickManager.DoSingleTick));
        if (tick != null) h.Patch(tick, prefix: new HarmonyMethod(typeof(StatProfiler), nameof(Tick_Prefix)), finalizer: new HarmonyMethod(typeof(StatProfiler), nameof(Tick_Finalizer)));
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

    public static void Job_Prefix() { if (jobDepth++ == 0) jobScope++; }
    public static Exception? Job_Finalizer(Exception? __exception) { if (jobDepth > 0) jobDepth--; return __exception; }
    public static void Tick_Prefix() => tickDepth++;
    public static Exception? Tick_Finalizer(Exception? __exception) { if (tickDepth > 0) tickDepth--; return __exception; }

    // Harmony runs postfixes before finalizers: this call's start is on the prefix's stack, at depth - 1.
    [ThreadStatic] private static long[]? starts;
    public static void Repeat_Postfix(Thing __0, StatDef __1, bool __2, float __result)
    {
        if (!BigMapPathingMod.Settings.profileStats || __0 == null || __1 == null || !UnityData.IsInMainThread) return;
        long end = Stopwatch.GetTimestamp();
        endTs = end; // the finalizer that follows uses this, so the bookkeeping below isn't in the call's time
        int stamp = tickDepth > 0 ? Find.TickManager.TicksGame : -UnityEngine.Time.frameCount;
        if (stamp != seenStamp) { seen.Clear(); seenStamp = stamp; }
        int scope = jobDepth > 0 ? jobScope : 0;
        var key = (__0, __1, __2);
        ref Seen e = ref System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(seen, key, out bool existed);
        if (!existed) { e.value = __result; e.scope = scope; return; }
        var s = Get(__1);
        s.Repeats++;
        if (depth == 1 && starts != null) s.RepeatTopTicks += end - starts[0];
        if (BitConverter.SingleToInt32Bits(e.value) != BitConverter.SingleToInt32Bits(__result)) s.Changed++;
        if (scope != 0 && e.scope == scope) s.InJob++;
        if (tickDepth == 0) s.InFrame++;
        e.value = __result; e.scope = scope;
    }

    public static void Prefix(out long __state)
    {
        if (!BigMapPathingMod.Settings.profileStats) { __state = 0; return; }
        __state = Stopwatch.GetTimestamp();
        starts ??= new long[64];
        if (depth < 64) starts[depth] = __state;
        depth++;
    }

    // Parameter name must match the original methods' StatDef parameter: "stat".
    public static Exception? Finalizer(StatDef stat, long __state, Exception? __exception)
    {
        long now = endTs != 0 ? endTs : Stopwatch.GetTimestamp();
        endTs = 0;
        if (__state != 0)
        {
            long t = now - __state;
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

    public static void ResetWindow() { lastGameTick = -1; Reset(); }

    public static void Flush(int gameTick)
    {
        if (lastGameTick < 0 || gameTick <= lastGameTick) { lastGameTick = gameTick; Reset(); return; }
        int ticks = gameTick - lastGameTick;
        lastGameTick = gameTick;
        if (!BigMapPathingMod.Settings.profileStats) { Reset(); return; }

        var inv = CultureInfo.InvariantCulture;
        string now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", inv);
        var rows = new List<(string name, long calls, long t, long topCalls, long topT, long rep, long repT, long chg, long inJob, long inFrame)>();
        var arr = slots;
        double totalTopMs = 0;
        for (int i = 0; i < arr.Length; i++)
        {
            var s = arr[i];
            if (s == null) continue;
            long c = Interlocked.Exchange(ref s.Calls, 0), t = Interlocked.Exchange(ref s.Ticks, 0);
            long tc = Interlocked.Exchange(ref s.TopCalls, 0), tt = Interlocked.Exchange(ref s.TopTicks, 0);
            long rp = Interlocked.Exchange(ref s.Repeats, 0), rpt = Interlocked.Exchange(ref s.RepeatTopTicks, 0), ch = Interlocked.Exchange(ref s.Changed, 0);
            long ij = Interlocked.Exchange(ref s.InJob, 0), inf = Interlocked.Exchange(ref s.InFrame, 0);
            if (c == 0) continue;
            var defs = DefDatabase<StatDef>.AllDefsListForReading; // v1.0.29 (audit F28): index is the list position
            string name = i < defs.Count && defs[i].index == i ? defs[i].defName : (defs.FirstOrDefault(d => d.index == i)?.defName ?? ("#" + i));
            rows.Add((name, c, t, tc, tt, rp, rpt, ch, ij, inf));
            totalTopMs += tt * 1000.0 / Stopwatch.Frequency;
        }
        var sb = new StringBuilder();
        double F(long t) => t * 1000.0 / Stopwatch.Frequency / ticks;
        sb.Append(string.Format(inv, "{0},{1},\"(all stats, top-level)\",{2:F1},,{3:F4},{3:F4},{4:F1},{5:F4},{6:F2},{7:F1},{8:F1}\n", now, ticks, rows.Sum(r => r.topCalls) / (double)ticks, totalTopMs / ticks,
            rows.Sum(r => r.rep) / (double)ticks, F(rows.Sum(r => r.repT)), rows.Sum(r => r.chg) / (double)ticks, rows.Sum(r => r.inJob) / (double)ticks, rows.Sum(r => r.inFrame) / (double)ticks));
        foreach (var r in rows.OrderByDescending(r => r.t).Take(60))
        {
            double ms = r.t * 1000.0 / Stopwatch.Frequency, tms = r.topT * 1000.0 / Stopwatch.Frequency;
            sb.Append(string.Format(inv, "{0},{1},\"{2}\",{3:F2},{4:F2},{5:F4},{6:F4},{7:F2},{8:F4},{9:F3},{10:F2},{11:F2}\n",
                now, ticks, r.name, r.calls / (double)ticks, ms * 1000.0 / r.calls, ms / ticks, tms / ticks,
                r.rep / (double)ticks, F(r.repT), r.chg / (double)ticks, r.inJob / (double)ticks, r.inFrame / (double)ticks));
        }
        try
        {
            Stats.CreateDir();
            if (!headerWritten)
            {
                headerWritten = true;
                // v1.0.11: an older file has fewer columns: keep it under another name
                if (File.Exists(FilePath) && !(File.ReadLines(FilePath).FirstOrDefault() ?? "").Contains("repeatsPerTick"))
                    File.Move(FilePath, Path.Combine(Path.GetDirectoryName(FilePath)!, $"profile_stats_old-{DateTime.Now:yyyyMMdd-HHmmss}.csv"));
                if (!File.Exists(FilePath)) File.AppendAllText(FilePath, "time,gameTicks,stat,callsPerTick,avgUs,msPerTick,topLevelMsPerTick,repeatsPerTick,repeatTopMsPerTick,changedRepeatsPerTick,repeatsInJobChoicePerTick,repeatsOutsideTicksPerTick\n");
                File.AppendAllText(FilePath, $"# session start {now}\n");
            }
            File.AppendAllText(FilePath, sb.ToString());
        }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Could not write profile_stats.csv: {e.Message}", 77140219); }
    }

    private static void Reset()
    {
        foreach (var s in slots) if (s != null) { s.Calls = 0; s.Ticks = 0; s.TopCalls = 0; s.TopTicks = 0; s.Repeats = s.RepeatTopTicks = s.Changed = s.InJob = s.InFrame = 0; }
        seen.Clear();
    }
}
