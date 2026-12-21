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

        // v0.88.2: whole-map searches slower than 50 ms log who called them (once per caller chain). The wild-animal
        // food search spends ~185 ms in GenClosest.ClosestThing_Global, which the game's own food code never calls
        // for wild animals, and colonists' work searches ~260 ms; the caller chain names the code responsible.
        foreach (var m in typeof(GenClosest).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).Where(x => x.Name == "ClosestThing_Global" && !x.IsGenericMethodDefinition))
        {
            try
            {
                // v1.0.30 (audit G3): innermost, so other prefixes (other mods', ours) see the caller's own validator
                h.Patch(m, prefix: new HarmonyMethod(typeof(GatherProbe), nameof(Global_Prefix)) { priority = Priority.Last - 2 }, // below every Last prefix (-1 would mean "default" to Harmony)
                    finalizer: new HarmonyMethod(typeof(GatherProbe), nameof(Global_Finalizer)) { priority = Priority.Last });
            }
            catch (Exception e) { Log.Warning("[BigMapPathing] Whole-map search probe: " + e.Message); }
        }
    }

    private static readonly HashSet<string> seenChains = new();
    private static int slowGathersLogged;

    // v0.91.1: small whole-map searches (a work giver's list) time each check, so a slow one names the work giver,
    // what the list holds, and the slowest single check. Nested searches (a check that searches again) save and
    // restore these in __state, so the finalizer always puts back what was there.
    private static Predicate<Thing>? inner; // bugcheck: ok R8 set only during a search; the finalizer restores it (null at top level)
    private static readonly Predicate<Thing> timedValidator = TimedCheck;
    private static ThingDef? slowDef;
    private static long slowTicks;
    private static int checks;
    private const int TimeUpTo = 2000;

    public struct GState
    {
        public long T;
        public bool Wrapped;
        public Predicate<Thing>? PrevInner;
        public ThingDef? PrevSlowDef;
        public long PrevSlowTicks;
        public int PrevChecks;
    }

    private static bool TimedCheck(Thing t)
    {
        long t0 = Stopwatch.GetTimestamp();
        var v = inner!;
        try { return v(t); }
        finally
        {
            long dt = Stopwatch.GetTimestamp() - t0;
            checks++;
            if (dt > slowTicks) { slowTicks = dt; slowDef = t?.def; }
            inner = v; // a nested search restores it too; this keeps it right even if one did not
        }
    }

    public static void Global_Prefix(System.Collections.IEnumerable searchSet, ref Predicate<Thing> validator, out GState __state)
    {
        __state = default;
        if (!TickPhases.Collecting) return; // v1.0.30 (audit G3): nothing once the hitch catcher is set to 0
        int count = searchSet is System.Collections.ICollection c ? c.Count : searchSet is ICollection<Thing> ct ? ct.Count : int.MaxValue;
        if (validator != null && UnityData.IsInMainThread && count <= TimeUpTo)
        {
            __state.Wrapped = true;
            __state.PrevInner = inner; __state.PrevSlowDef = slowDef; __state.PrevSlowTicks = slowTicks; __state.PrevChecks = checks;
            inner = validator; slowDef = null; slowTicks = 0; checks = 0;
            validator = timedValidator;
        }
        __state.T = Stopwatch.GetTimestamp();
    }

    public static Exception? Global_Finalizer(System.Collections.IEnumerable searchSet, GState __state, Exception? __exception)
    {
        if (__state.T == 0) return __exception;
        long dt = Stopwatch.GetTimestamp() - __state.T;
        Predicate<Thing>? mine = inner;
        ThingDef? sDef = slowDef; long sTicks = slowTicks; int nChecks = checks;
        if (__state.Wrapped)
        {
            inner = __state.PrevInner; slowDef = __state.PrevSlowDef; slowTicks = __state.PrevSlowTicks; checks = __state.PrevChecks;
        }
        if (dt * 1000 < 50 * Stopwatch.Frequency || !UnityData.IsInMainThread || seenChains.Count >= 30) return __exception;
        try
        {
            string chain = Guard.Callers();
            string giver = __state.Wrapped ? GiverOf(mine) : "";
            if (seenChains.Add(giver + "|" + chain))
            {
                int n = searchSet is System.Collections.ICollection c ? c.Count : searchSet is ICollection<Thing> ct ? ct.Count : -1;
                string extra = "";
                if (__state.Wrapped)
                {
                    extra = $"; work giver: {(giver.Length > 0 ? giver : "(none found)")}; list holds: {Contents(searchSet)}; {nChecks} checks"
                        + (sDef != null ? $", slowest {sTicks * 1000.0 / Stopwatch.Frequency:F1} ms on a {sDef.defName}" : "");
                }
                Log.Message($"[BigMapPathing] Slow whole-map search: {dt * 1000.0 / Stopwatch.Frequency:F0} ms over {(n >= 0 ? n.ToString("N0") : "?")} things{extra}, called from: {chain}");
            }
        }
        catch { }
        return __exception;
    }

    /// <summary>The work giver (or job giver) whose check this is: looked up in the check's captured variables.</summary>
    internal static string GiverOf(Delegate? d)
    {
        // A work giver wins over the job giver that holds it (JobGiver_Work's check captures both).
        var seen = new HashSet<object>();
        bool workGiverPass = true;
        string? Walk(object? o, int depth)
        {
            if (o == null || depth > 4 || !seen.Add(o)) return null;
            if (o is WorkGiver wg) return $"{wg.GetType().Name} ({wg.def?.defName}) [{wg.GetType().Assembly.GetName().Name}]";
            if (o is ThinkNode tn) return workGiverPass ? null : $"{tn.GetType().Name} [{tn.GetType().Assembly.GetName().Name}]";
            if (o is Delegate del)
            {
                foreach (var x in del.GetInvocationList())
                {
                    var r = Walk(x.Target, depth + 1);
                    if (r != null) return r;
                    if (!workGiverPass && x.Target == null && x.Method.DeclaringType != null && depth == 0) return x.Method.DeclaringType.Name + "." + x.Method.Name;
                }
                return null;
            }
            var t = o.GetType();
            if (t.IsPrimitive || o is string || o is Thing || o is Map || o is Def) return null;
            foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (f.FieldType.IsValueType) continue;
                object? v; try { v = f.GetValue(o); } catch { continue; }
                var r = Walk(v, depth + 1);
                if (r != null) return r;
            }
            return null;
        }
        try
        {
            var r = Walk(d, 0);
            if (r != null) return r;
            seen.Clear(); workGiverPass = false;
            return Walk(d, 0) ?? "";
        }
        catch { return ""; }
    }

    private static string Contents(System.Collections.IEnumerable set)
    {
        var count = new Dictionary<string, int>();
        foreach (var o in set)
        {
            string k = (o as Thing)?.def?.defName ?? o?.GetType().Name ?? "null";
            count.TryGetValue(k, out int v); count[k] = v + 1;
        }
        return string.Join(", ", count.OrderByDescending(kv => kv.Value).Take(5).Select(kv => $"{kv.Value}x {kv.Key}"));
    }

    /// <summary>A slow path-cost update is also written to the log (first 20), since it may not make a hitch frame.</summary>
    public static void LogSlowGather(PathFinderMapData data, long ticks, int cells, int rects)
    {
        if (!On || slowGathersLogged >= 20 || ticks * 1000 < 50 * Stopwatch.Frequency) return;
        slowGathersLogged++;
        Log.Message($"[BigMapPathing] Slow path-cost update: {ticks * 1000.0 / Stopwatch.Frequency:F0} ms, {cells:N0} changed cells + {rects:N0} in changed rectangles{Describe(data)}");
    }

    public static void Prefix(object __instance, out long __state)
    {
        __state = TickPhases.Collecting ? Stopwatch.GetTimestamp() : 0; // v1.0.30 (audit G3)
    }

    public static Exception? Finalizer(object __instance, long __state, Exception? __exception)
    {
        if (__state == 0) return __exception;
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
