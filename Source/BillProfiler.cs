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
/// v0.67 bill and workbench profiler (bills.csv, on with the work giver profiler). For every workbench kind:
///  - "bench": each time a colonist checks a workbench for a bill to do (WorkGiver_DoBill.JobOnThing), with how
///    often it gave a job;
///  - "ingredients": each ingredient search (TryFindBestBillIngredients), per recipe at that workbench kind, with
///    how often it found ingredients and how many things the game looked at.
/// Times are totals since the profiler was switched on; the file gets a fresh block every 10 seconds, most
/// expensive first. Installed only while the work giver profiler is on.
/// </summary>
public static class BillProfiler
{
    private const string Id = "gabri.bigmappathing.bills";
    private static Harmony? harmony;
    public static bool Active => harmony != null;

    private sealed class Agg { public string kind = "", bench = "", recipe = ""; public long calls, found, ticks, max, checkedThings; }
    private static readonly Dictionary<(string, string, string), Agg> aggs = new(); // bugcheck: ok R1 one entry per bench kind and recipe
    private static int benchDepth, searchDepth;
    private static long benchStart, searchStart;
    private static int checkedNow;
    private static float lastWrite;

    public static void Sync()
    {
        bool want = BigMapPathingMod.Settings.profileWorkGivers;
        if (want == Active) return;
        try
        {
            if (want)
            {
                harmony = new Harmony(Id);
                var t = typeof(WorkGiver_DoBill);
                harmony.Patch(AccessTools.Method(t, nameof(WorkGiver_DoBill.JobOnThing)),
                    prefix: new HarmonyMethod(typeof(BillProfiler), nameof(Bench_Prefix)) { priority = Priority.First },
                    finalizer: new HarmonyMethod(typeof(BillProfiler), nameof(Bench_Finalizer)) { priority = Priority.Last });
                harmony.Patch(AccessTools.Method(t, "TryFindBestBillIngredients"),
                    prefix: new HarmonyMethod(typeof(BillProfiler), nameof(Search_Prefix)) { priority = Priority.First },
                    finalizer: new HarmonyMethod(typeof(BillProfiler), nameof(Search_Finalizer)) { priority = Priority.Last });
                harmony.Patch(AccessTools.Method(t, "IsUsableIngredient"),
                    postfix: new HarmonyMethod(typeof(BillProfiler), nameof(Usable_Postfix)));
                benchDepth = searchDepth = 0; aggs.Clear(); // v1.0.29 (audit F18): "since switched on"
            }
            else { harmony?.UnpatchAll(Id); harmony = null; }
        }
        catch (Exception e) { Log.Error($"[BigMapPathing] Bill profiler failed: {e}"); try { harmony?.UnpatchAll(Id); } catch { } harmony = null; }
    }

    private static Agg For(string kind, string bench, string recipe)
    {
        var key = (kind, bench, recipe);
        if (!aggs.TryGetValue(key, out var a)) aggs[key] = a = new Agg { kind = kind, bench = bench, recipe = recipe };
        return a;
    }

    public static void Bench_Prefix() { if (benchDepth++ == 0) benchStart = Stopwatch.GetTimestamp(); }

    public static Exception? Bench_Finalizer(Thing thing, Job __result, Exception? __exception)
    {
        if (--benchDepth > 0) return __exception;
        benchDepth = 0;
        try
        {
            long dt = Stopwatch.GetTimestamp() - benchStart;
            var a = For("bench", thing?.def?.defName ?? "?", "");
            a.calls++; a.ticks += dt; if (dt > a.max) a.max = dt;
            if (__result != null) a.found++;
            dirty = true;
        }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Bill profiler: {e.Message}", 0x5A7E20); }
        return __exception;
    }

    public static void Search_Prefix() { if (searchDepth++ == 0) { searchStart = Stopwatch.GetTimestamp(); checkedNow = 0; } }

    public static Exception? Search_Finalizer(Bill bill, Thing billGiver, bool __result, Exception? __exception)
    {
        if (--searchDepth > 0) return __exception;
        searchDepth = 0;
        try
        {
            long dt = Stopwatch.GetTimestamp() - searchStart;
            var a = For("ingredients", billGiver?.def?.defName ?? "?", bill?.recipe?.defName ?? "?");
            a.calls++; a.ticks += dt; if (dt > a.max) a.max = dt;
            a.checkedThings += checkedNow;
            if (__result) a.found++;
        }
        catch { }
        return __exception;
    }

    public static void Usable_Postfix() { if (searchDepth > 0) checkedNow++; }

    private static bool dirty;

    /// <summary>v1.0.29 (audit F18): written from Stats.MaybeFlush (~5 s), not inside a pawn's bill check.</summary>
    public static void Flush()
    {
        if (!dirty) return;
        float now = Time.realtimeSinceStartup;
        if (now - lastWrite < 10f && now >= lastWrite) return; // bugcheck: ok R2 real-time clock, a smaller value is handled
        lastWrite = now; dirty = false;
        try { Write(); } catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Bill profiler: {e.Message}", 0x5A7E21); }
    }

    private static void Write()
    {
        string path = Path.Combine(Path.GetDirectoryName(Stats.FilePath)!, "bills.csv");
        bool fresh = !File.Exists(path);
        double f = 1000.0 / Stopwatch.Frequency;
        using var w = new StreamWriter(path, append: true);
        if (fresh) w.WriteLine("time,kind,workbench,recipe,calls,found,pctFound,msTotal,avgMs,maxMs,avgThingsChecked");
        string t = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        foreach (var a in aggs.Values.OrderByDescending(x => x.ticks).Take(60))
            w.WriteLine(FormattableString.Invariant($"{t},{a.kind},\"{a.bench}\",\"{a.recipe}\",{a.calls},{a.found},{(a.calls == 0 ? 0 : 100.0 * a.found / a.calls):0},{a.ticks * f:0.0},{(a.calls == 0 ? 0 : a.ticks * f / a.calls):0.000},{a.max * f:0.00},{(a.calls == 0 ? 0 : (double)a.checkedThings / a.calls):0.0}"));
    }
}
