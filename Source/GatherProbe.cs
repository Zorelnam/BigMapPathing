using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace BigMapPathing;

/// <summary>
/// v0.88.1 diagnostics (installed only while the hitch catcher is on at startup).
/// 1. Path-cost upkeep: times every path data source's update (they run in parallel on worker threads) so a slow
///    upkeep in the hitch log names the source that took the time, plus the area-change backlog (the game's area
///    source keeps every area change since loading and replays all of them on every update).
/// 2. Food search: logs once which mods patch the methods of the food search, and times their hooks.
/// </summary>
public static class GatherProbe
{
    private static readonly Dictionary<Type, int> index = new();
    private static string[] names = Array.Empty<string>();
    private static long[] acc = Array.Empty<long>();
    public static bool On;

    public static void Apply(Harmony h)
    {
        if (BigMapPathingMod.Settings.hitchMs <= 0) return;
        var types = AccessTools.AllTypes().Where(t => typeof(IPathFinderDataSource).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface && !t.ContainsGenericParameters).ToList();
        var nm = new List<string>();
        foreach (var t in types)
        {
            int i = nm.Count;
            bool any = false;
            foreach (var mn in new[] { "UpdateIncrementally", "ComputeAll" })
            {
                var m = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly).FirstOrDefault(x => x.Name == mn && !x.IsAbstract);
                if (m == null) continue;
                try
                {
                    h.Patch(m, prefix: new HarmonyMethod(typeof(GatherProbe), nameof(Prefix)) { priority = Priority.First },
                        finalizer: new HarmonyMethod(typeof(GatherProbe), nameof(Finalizer)) { priority = Priority.Last });
                    any = true;
                }
                catch (Exception e) { Log.Warning($"[BigMapPathing] Path-cost upkeep probe: could not time {t.Name}.{mn}: {e.Message}"); }
            }
            if (!any) continue;
            index[t] = i;
            nm.Add(t.Assembly == typeof(Map).Assembly ? t.Name : $"{t.Name} [{t.Assembly.GetName().Name}]");
        }
        names = nm.ToArray();
        acc = new long[names.Length];
        On = true;
        Log.Message($"[BigMapPathing] Path-cost upkeep probe: timing {names.Length} path data sources (hitch catcher on).");

        LongEventHandler.ExecuteWhenFinished(LogFoodPatches);
    }

    public static void Prefix(object __instance, out long __state)
    {
        __state = Stopwatch.GetTimestamp();
    }

    public static Exception? Finalizer(object __instance, long __state, Exception? __exception)
    {
        long dt = Stopwatch.GetTimestamp() - __state;
        if (index.TryGetValue(__instance.GetType(), out int i)) Interlocked.Add(ref acc[i], dt);
        return __exception;
    }

    public static void Reset()
    {
        if (On) Array.Clear(acc);
    }

    private static AccessTools.FieldRef<PathFinderMapData, AreaSource>? areasRef;
    private static AccessTools.FieldRef<AreaSource, Dictionary<Area, List<IntVec3>>>? areaDeltasRef;

    /// <summary>The slowest sources of the update that just ran, and the area-change backlog.</summary>
    public static string Describe(PathFinderMapData data)
    {
        if (!On) return "";
        var parts = Enumerable.Range(0, acc.Length).Where(i => acc[i] > 0).OrderByDescending(i => acc[i]).Take(4)
            .Select(i => $"{names[i]} {acc[i] * 1000.0 / Stopwatch.Frequency:F1} ms");
        string s = "; sources: " + string.Join(", ", parts);
        try
        {
            areasRef ??= AccessTools.FieldRefAccess<PathFinderMapData, AreaSource>("areas");
            areaDeltasRef ??= AccessTools.FieldRefAccess<AreaSource, Dictionary<Area, List<IntVec3>>>("areaToDeltas");
            var d = areaDeltasRef(areasRef(data));
            long total = 0;
            string biggest = ""; int big = 0;
            foreach (var kv in d)
            {
                total += kv.Value.Count;
                if (kv.Value.Count > big) { big = kv.Value.Count; biggest = kv.Key?.Label ?? "?"; }
            }
            s += $"; area changes kept since loading: {total:N0}" + (big > 0 ? $" (most: {biggest} {big:N0})" : "");
        }
        catch (Exception e) { s += "; area backlog: " + e.Message; }
        return s;
    }

    private static void LogFoodPatches()
    {
        try
        {
            var targets = new (Type t, string m)[]
            {
                (typeof(JobGiver_GetFood), "TryGiveJob"), (typeof(FoodUtility), "TryFindBestFoodSourceFor"),
                (typeof(FoodUtility), "BestFoodSourceOnMap"), (typeof(FoodUtility), "GetMaxRegionsToScan"),
                (typeof(FoodUtility), "BestPawnToHuntForPredator"), (typeof(GenClosest), "ClosestThingReachable"),
                (typeof(GenClosest), "ClosestThing_Global"), (typeof(GenClosest), "RegionwiseBFSWorker"),
                (typeof(PathFinderMapData), "GatherData"),
            };
            var lines = new List<string>();
            foreach (var (t, mn) in targets)
                foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly).Where(x => x.Name == mn))
                {
                    var info = Harmony.GetPatchInfo(m);
                    if (info == null) continue;
                    string Own(IEnumerable<Patch> ps) => string.Join(", ", ps.Where(p => !p.owner.StartsWith("gabri.bigmappathing")).Select(p => p.owner + " " + p.PatchMethod.DeclaringType?.Name + "." + p.PatchMethod.Name));
                    string pre = Own(info.Prefixes), post = Own(info.Postfixes), tr = Own(info.Transpilers), fin = Own(info.Finalizers);
                    if (pre.Length + post.Length + tr.Length + fin.Length == 0) continue;
                    lines.Add($"{t.Name}.{mn}: " + string.Join("; ", new[] { ("before", pre), ("after", post), ("rewrites", tr), ("finalizers", fin) }.Where(x => x.Item2.Length > 0).Select(x => x.Item1 + ": " + x.Item2)));
                }
            Log.Message("[BigMapPathing] Food search / path upkeep, other mods' hooks: " + (lines.Count == 0 ? "none" : string.Join(" | ", lines)));
        }
        catch (Exception e) { Log.Warning("[BigMapPathing] Food search hook list failed: " + e.Message); }
    }
}
