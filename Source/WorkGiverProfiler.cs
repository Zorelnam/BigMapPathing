using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace BigMapPathing;

/// <summary>
/// v0.61 work giver profiler (work_givers.csv). A colonist's work search (JobGiver_Work.TryIssueJobPackage) walks
/// its work givers in order; for each one the game first asks PawnCanUseWorkGiver, then runs that giver's scan.
/// The time from one giver's check to the next giver's check is that giver's cost (its check plus its scan).
/// The giver that produced the job is read from the job at the end. Only installed while the option is on.
/// v1.0.29 (audit F18, 1.7 checked): the game makes the job for the best target after the group loop, with no further
/// giver check, so that job creation is billed to the giver checked last in its priority group. avgMsPerScan now counts
/// only the givers that scanned (checks that said no have their own column); the file is written from the ~5 s flush,
/// not inside a pawn's tick; totals restart when the profiler is switched on.
/// </summary>
public static class WorkGiverProfiler
{
    private const string Id = "gabri.bigmappathing.workgivers";
    private static Harmony? harmony;
    public static bool Active => harmony != null;

    private sealed class Agg { public string name = "", type = "", cls = "", mod = "", file = ""; public bool logged; public long checks, scans, found, ticks, max, checkTicks; }
    private static readonly Dictionary<WorkGiverDef, Agg> aggs = new();
    private static WorkGiver? cur;
    private static bool curScans;
    private static long curStart;
    private static int depth;
    private static float lastWrite;
    public static long Searches;

    public static void Sync()
    {
        bool want = BigMapPathingMod.Settings.profileWorkGivers;
        if (want == Active) return;
        try
        {
            if (want)
            {
                harmony = new Harmony(Id);
                harmony.Patch(AccessTools.Method(typeof(JobGiver_Work), nameof(JobGiver_Work.TryIssueJobPackage)),
                    prefix: new HarmonyMethod(typeof(WorkGiverProfiler), nameof(Issue_Prefix)) { priority = Priority.First },
                    finalizer: new HarmonyMethod(typeof(WorkGiverProfiler), nameof(Issue_Finalizer)) { priority = Priority.Last });
                harmony.Patch(AccessTools.Method(typeof(JobGiver_Work), "PawnCanUseWorkGiver"),
                    prefix: new HarmonyMethod(typeof(WorkGiverProfiler), nameof(CanUse_Prefix)) { priority = Priority.First },
                    postfix: new HarmonyMethod(typeof(WorkGiverProfiler), nameof(CanUse_Postfix)) { priority = Priority.Last });
                depth = 0; cur = null; aggs.Clear(); Searches = 0; // v1.0.29 (audit F18): "since switched on" 
            }
            else { harmony?.UnpatchAll(Id); harmony = null; }
        }
        catch (Exception e) { Log.Error($"[BigMapPathing] Work giver profiler failed: {e}"); try { harmony?.UnpatchAll(Id); } catch { } harmony = null; }
    }

    private static Agg For(WorkGiverDef d)
    {
        if (!aggs.TryGetValue(d, out var a))
        {
            aggs[d] = a = new Agg { name = d.defName, type = d.workType?.defName ?? "" };
            var t = d.giverClass;
            if (t != null)
            {
                a.cls = t.FullName ?? t.Name;
                a.mod = d.modContentPack?.Name ?? "";
                try { a.file = t.Assembly.Location; } catch { }
            }
        }
        return a;
    }

    private static void Close(long now)
    {
        if (cur == null) return;
        long dt = now - curStart;
        var a = For(cur.def);
        if (curScans) { a.ticks += dt; a.scans++; if (dt > a.max) a.max = dt; }
        else a.checkTicks += dt;
        cur = null;
    }

    public static void Issue_Prefix()
    {
        if (depth++ == 0) cur = null;
    }

    public static Exception? Issue_Finalizer(ThinkResult __result, Exception? __exception)
    {
        if (--depth > 0) return __exception;
        depth = 0;
        try
        {
            Close(Stopwatch.GetTimestamp());
            Searches++;
            var d = __result.Job?.workGiverDef;
            if (d != null) For(d).found++;
            dirty = true;
        }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Work giver profiler: {e}", 0x5A7E01); }
        return __exception;
    }

    public static void CanUse_Prefix(WorkGiver giver)
    {
        if (depth == 0) return;
        long now = Stopwatch.GetTimestamp();
        Close(now);
        cur = giver; curScans = false; curStart = now;
        For(giver.def).checks++;
    }

    public static void CanUse_Postfix(WorkGiver giver, bool __result)
    {
        if (depth == 0 || !ReferenceEquals(cur, giver)) return;
        if (__result) curScans = true;
        else Close(Stopwatch.GetTimestamp());
    }

    private static bool dirty;

    /// <summary>From Stats.MaybeFlush (main thread, ~5 s), outside any pawn's tick.</summary>
    public static void Flush()
    {
        if (!Active || !dirty) return;
        float now = Time.realtimeSinceStartup;
        if (now - lastWrite < 10f && now >= lastWrite) return; // bugcheck: ok R2 real-time clock, a backwards jump is handled
        lastWrite = now; dirty = false;
        try { Write(); } catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Work giver profiler: {e.Message}", 0x5A7E02); }
    }

    private static void Write()
    {
        string path = Path.Combine(Path.GetDirectoryName(Stats.FilePath)!, "work_givers.csv");
        if (File.Exists(path) && File.ReadLines(path).FirstOrDefault()?.Contains("msChecksSaidNo") != true)
            File.Move(path, Path.Combine(Path.GetDirectoryName(path)!, $"work_givers_old-{DateTime.Now:yyyyMMdd-HHmmss}.csv"));
        bool fresh = !File.Exists(path);
        double f = 1000.0 / Stopwatch.Frequency;
        using var w = new StreamWriter(path, append: true);
        if (fresh) w.WriteLine("time,searches,workGiver,workType,checks,scans,foundJob,pctScansFoundNothing,msTotal,avgMsPerScan,maxMsOneScan,class,defFromMod,assemblyFile,msChecksSaidNo");
        string t = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        foreach (var a in aggs.Values.OrderByDescending(x => x.ticks + x.checkTicks).Take(40))
        {
            double pct = a.scans == 0 ? 0 : 100.0 * Math.Max(0, a.scans - a.found) / a.scans;
            w.WriteLine(FormattableString.Invariant($"{t},{Searches},\"{a.name}\",\"{a.type}\",{a.checks},{a.scans},{a.found},{pct:0},{(a.ticks + a.checkTicks) * f:0.0},{(a.scans == 0 ? 0 : a.ticks * f / a.scans):0.000},{a.max * f:0.00},\"{a.cls}\",\"{a.mod}\",\"{a.file}\",{a.checkTicks * f:0.00}"));
            if (!a.logged && a.scans >= 5 && a.ticks * f / a.scans >= 5.0)
            {
                a.logged = true;
                Log.Message($"[BigMapPathing] Work giver profiler: {a.name} ({a.cls}, from {a.mod}, {a.file}) takes {a.ticks * f / a.scans:0.0} ms per scan, found a job in {a.found} of {a.scans} scans.");
            }
        }
    }
}
