using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.27 per-kind thing tick timer (profile_things.csv). Times every Thing.DoTick (the call the tick
/// lists make for each ticking thing) and adds the time to the thing's def. Time spent ticking things
/// held inside another thing (pawn inventories, shelves, transporters...) is taken out of the holder
/// and given to the held thing, so each line is that kind's own cost.
///
/// Why: on the glacier map the tick lists cost 1.67 ms per tick, but the pawn timers explain only about
/// 0.8 ms of it; this finds the rest (buildings, turrets, projectiles, mod buildings, items...).
/// Every ticking thing is timed, so it slows the game a little while on. Off by default; restart needed.
/// </summary>
public static class ThingProfiler
{
    private sealed class Acc { public long ticks; public long calls; public long max; public long alloc; public long nT, nM, childPairs; }

    private static readonly Dictionary<ThingDef, Acc> acc = new();
    private static readonly Dictionary<System.Reflection.MethodBase, string> compKey = new();
    private static readonly Dictionary<string, Acc> compAcc = new();
    // v1.0.29 (audit F12): the per-call records go to arrays (by stub id, by ThingDef.index); Flush builds the dictionaries
    private static string?[] compKeyById = new string?[64];
    private static Acc?[] compAccById = new Acc?[64];
    private static Acc?[] accByDef = new Acc?[256];

    public struct CSt { public long T, A, NT, NM, NI; }
    public static long LastSelfAlloc, LastCompAlloc; // v0.34: read by AllocBias calibration

    public static void CompPre(out CSt __state)
    {
        __state = default;
        if (!UnityData.IsInMainThread || !BigMapPathingMod.Settings.profileThings) return; // v1.0.29 (audit F24): nothing while switched off
        __state.NT = Profiler.CntThing; __state.NM = Profiler.CntTimer; __state.NI = Profiler.CntIdle; Profiler.CntTimer++;
        __state.A = GC.GetAllocatedBytesForCurrentThread();
        __state.T = Stopwatch.GetTimestamp();
    }

    public static Exception? CompFin(int id, CSt __state, Exception? __exception)
    {
        if (__state.T == 0) return __exception;
        long dt = Stopwatch.GetTimestamp() - __state.T;
        long da = GC.GetAllocatedBytesForCurrentThread() - __state.A;
        LastCompAlloc = da;
        if ((uint)id < (uint)compKeyById.Length && compKeyById[id] != null)
        {
            if (id >= compAccById.Length) Array.Resize(ref compAccById, compKeyById.Length);
            var a = compAccById[id] ??= new Acc();
            a.ticks += dt; a.calls++; a.alloc += da; if (dt > a.max) a.max = dt;
            a.nT += Profiler.CntThing - __state.NT; a.nM += (Profiler.CntTimer - __state.NM - 1) + (Profiler.CntIdle - __state.NI);
        }
        return __exception;
    }
    private const int MaxDepth = 64;
    private static readonly long[] start = new long[MaxDepth];
    private static readonly long[] child = new long[MaxDepth];
    private static readonly long[] aStart = new long[MaxDepth];
    private static readonly long[] aChild = new long[MaxDepth];
    // v0.34: timed calls inside each open DoTick (to subtract the timers' own allocation)
    private static readonly long[] cI = new long[MaxDepth], subI = new long[MaxDepth];
    private static readonly long[] cT = new long[MaxDepth], cM = new long[MaxDepth], subT = new long[MaxDepth], subM = new long[MaxDepth], kids = new long[MaxDepth];
    private static int depth;
    private static int lastTick = -1;
    private static bool header;

    public static void Apply(Harmony h)
    {
        h.Patch(AccessTools.Method(typeof(Thing), nameof(Thing.DoTick)),
            prefix: new HarmonyMethod(typeof(ThingProfiler), nameof(Pre)) { priority = Priority.First - 1 },
            finalizer: new HarmonyMethod(typeof(ThingProfiler), nameof(Fin)) { priority = Priority.Last + 1 });
        // v0.32: every comp's tick methods, by comp type (inclusive time and allocation; already part of their
        // thing's line). Finds e.g. why 282 doors allocate ~100 bytes each per tick.
        int comps = 0;
        foreach (var t in GenTypes.AllTypes)
        {
            if (!typeof(ThingComp).IsAssignableFrom(t) || t.IsAbstract || t.IsGenericTypeDefinition) continue;
            foreach (var name in new[] { "CompTick", "CompTickInterval", "CompTickRare", "CompTickLong" })
            {
                var m = t.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly).FirstOrDefault(x => x.Name == name);
                if (m == null || m.IsAbstract || m.GetMethodBody() == null) continue;
                try { compKey[m] = t.Name + "." + name + (t.Assembly == typeof(Thing).Assembly ? "" : " [" + t.Assembly.GetName().Name + "]"); int cid = Stubs.IdOf(m); if (cid >= compKeyById.Length) Array.Resize(ref compKeyById, Math.Max(cid + 1, compKeyById.Length * 2)); compKeyById[cid] = compKey[m]; var (pre, fin) = Stubs.Pair(AccessTools.Method(typeof(ThingProfiler), nameof(CompPre)), AccessTools.Method(typeof(ThingProfiler), nameof(CompFin)), Stubs.IdOf(m)); h.Patch(m, prefix: new HarmonyMethod(pre) { priority = Priority.First }, finalizer: new HarmonyMethod(fin) { priority = Priority.Last }); comps++; }
                catch (Exception e) { Log.Warning($"[BigMapPathing] thing timer: {t.Name}.{name}: {e.Message}"); }
            }
        }
        // Other mods' patches on the door / building tick paths (doors allocate every tick).
        foreach (var m in new System.Reflection.MethodBase?[] { AccessTools.Method(typeof(Building_Door), "Tick"), AccessTools.Method(typeof(Building), "Tick"), AccessTools.Method(typeof(ThingWithComps), "Tick"), AccessTools.Method(typeof(Thing), "Tick"), AccessTools.PropertyGetter(typeof(Building_Door), "FreePassage"), AccessTools.PropertyGetter(typeof(Building_Door), "WillCloseSoon") })
        {
            if (m == null) continue;
            var info = Harmony.GetPatchInfo(m);
            if (info == null) continue;
            var owners = info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers).Select(p => p.owner + ":" + p.PatchMethod.DeclaringType?.Name + "." + p.PatchMethod.Name);
            Log.Message($"[BigMapPathing] thing timer: patches on {m.DeclaringType?.Name}.{m.Name}: {string.Join(", ", owners)}");
        }
        Log.Message($"[BigMapPathing] Thing tick timer on (profile_things.csv, {comps} comp tick methods timed)");
    }

    public static void Pre(out int __state)
    {
        int d = depth;
        if (d >= MaxDepth || !UnityData.IsInMainThread || !BigMapPathingMod.Settings.profileThings) { __state = -1; return; } // v1.0.29 (audit F24)
        __state = d;
        child[d] = 0;
        aChild[d] = 0;
        cT[d] = Profiler.CntThing; cM[d] = Profiler.CntTimer; cI[d] = Profiler.CntIdle; subT[d] = subM[d] = kids[d] = subI[d] = 0;
        Profiler.CntThing++;
        depth = d + 1;
        aStart[d] = GC.GetAllocatedBytesForCurrentThread();
        start[d] = Stopwatch.GetTimestamp();
    }

    public static Exception? Fin(Thing __instance, int __state, Exception? __exception)
    {
        if (__state < 0) return __exception;
        long total = Stopwatch.GetTimestamp() - start[__state];
        long aTotal = GC.GetAllocatedBytesForCurrentThread() - aStart[__state];
        depth = __state;
        long nT = Profiler.CntThing - cT[__state] - 1, nM = Profiler.CntTimer - cM[__state], nI = Profiler.CntIdle - cI[__state];
        if (__state > 0) { child[__state - 1] += total; aChild[__state - 1] += aTotal; subT[__state - 1] += 1 + nT; subM[__state - 1] += nM; subI[__state - 1] += nI; kids[__state - 1]++; }
        long self = total - child[__state];
        long aSelf = aTotal - aChild[__state];
        LastSelfAlloc = aSelf;
        ThingDef? def = __instance?.def;
        if (def != null)
        {
            int ix = def.index;
            if (ix >= accByDef.Length) Array.Resize(ref accByDef, Math.Max(ix + 1, accByDef.Length * 2));
            var a = ix >= 0 ? accByDef[ix] ??= new Acc() : new Acc();
            if (ix >= 0 && a.calls == 0 && !acc.ContainsKey(def)) acc[def] = a;
            a.ticks += self;
            a.calls++;
            a.alloc += aSelf;
            a.nT += nT - subT[__state]; a.nM += (nM - subM[__state]) + (nI - subI[__state]); a.childPairs += kids[__state];
            if (self > a.max) a.max = self;
        }
        return __exception;
    }

    // Main thread, from Stats.MaybeFlush (~every 5 s).
    private static void Gather()
    {
        compAcc.Clear();
        for (int i = 0; i < compAccById.Length; i++)
        {
            var c = compAccById[i]; var k = i < compKeyById.Length ? compKeyById[i] : null;
            if (c == null || k == null) continue;
            if (compAcc.TryGetValue(k, out var e)) { e.ticks += c.ticks; e.calls += c.calls; e.alloc += c.alloc; e.nT += c.nT; e.nM += c.nM; if (c.max > e.max) e.max = c.max; }
            else compAcc[k] = c;
        }
    }

    public static void ResetWindow() { lastTick = -1; ClearAll(); }

    private static void ClearAll() { acc.Clear(); compAcc.Clear(); Array.Clear(compAccById, 0, compAccById.Length); Array.Clear(accByDef, 0, accByDef.Length); }

    public static void Flush(int gameTick)
    {
        if (lastTick < 0 || gameTick <= lastTick) { lastTick = gameTick; ClearAll(); return; }
        int ticks = gameTick - lastTick;
        lastTick = gameTick;
        if (acc.Count == 0) { ClearAll(); return; }
        Gather();
        AllocBias.EnsureMeasured();
        foreach (var a0 in acc.Values) a0.alloc = AllocBias.CorrectThing(a0.alloc, a0.calls, a0.nT, a0.nM, a0.childPairs);
        foreach (var c0 in compAcc.Values) c0.alloc = AllocBias.CorrectTimer(c0.alloc, c0.calls, c0.nT, c0.nM);
        var inv = CultureInfo.InvariantCulture;
        double f = 1000.0 / Stopwatch.Frequency;
        string time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", inv);
        var sb = new StringBuilder();
        string path = Path.Combine(Path.GetDirectoryName(Stats.FilePath)!, "profile_things.csv");
        const string head = "time,gameTicks,def,kind,class,mod,callsPerTick,avgUs,maxUs,msPerTick,allocKBPerTick";
        if (!header) { header = true; Stats.RotateIfHeaderChanged(path, head); if (!File.Exists(path)) sb.Append(head + "\n"); }

        long allTicks = 0, allCalls = 0, pawnTicks = 0, otherTicks = 0, allAlloc = 0, pawnAlloc = 0;
        foreach (var kv in acc)
        {
            allTicks += kv.Value.ticks; allCalls += kv.Value.calls; allAlloc += kv.Value.alloc;
            if (kv.Key.category == ThingCategory.Pawn) pawnAlloc += kv.Value.alloc;
            if (kv.Key.category == ThingCategory.Pawn) pawnTicks += kv.Value.ticks; else otherTicks += kv.Value.ticks;
        }
        double kb = 1024.0 * ticks;
        sb.Append(string.Format(inv, "{0},{1},\"(all ticking things)\",,,,{2:F1},{3:F2},,{4:F4},{5:F2}\n", time, ticks, allCalls / (double)ticks, allTicks * f * 1000 / Math.Max(1, allCalls), allTicks * f / ticks, allAlloc / kb));
        sb.Append(string.Format(inv, "{0},{1},\"(all pawns)\",Pawn,,,,,,{2:F4},{3:F2}\n", time, ticks, pawnTicks * f / ticks, pawnAlloc / kb));
        sb.Append(string.Format(inv, "{0},{1},\"(everything else)\",,,,,,,{2:F4},{3:F2}\n", time, ticks, otherTicks * f / ticks, (allAlloc - pawnAlloc) / kb));
        int n = 0;
        long restTicks = 0, restCalls = 0, restAlloc = 0;
        foreach (var kv in acc.OrderByDescending(x => x.Value.ticks))
        {
            var a = kv.Value;
            if (++n > 40) { restTicks += a.ticks; restCalls += a.calls; restAlloc += a.alloc; continue; }
            ThingDef d = kv.Key;
            string mod = d.modContentPack?.Name ?? "?";
            sb.Append(string.Format(inv, "{0},{1},\"{2}\",{3},{4},\"{5}\",{6:F2},{7:F2},{8:F0},{9:F4},{10:F2}\n",
                time, ticks, d.defName, d.category, d.thingClass?.Name ?? "?", mod.Replace("\"", "'"),
                a.calls / (double)ticks, a.ticks * f * 1000 / Math.Max(1, a.calls), a.max * f * 1000, a.ticks * f / ticks, a.alloc / kb));
        }
        // v0.32: top comp tick methods (inclusive; already counted in their thing's line above).
        int cn = 0;
        foreach (var kv in compAcc.OrderByDescending(x => x.Value.ticks + x.Value.alloc * 0))
        {
            if (++cn > 25) break;
            var a = kv.Value;
            sb.Append(string.Format(inv, "{0},{1},\"comp: {2}\",Comp,,,{3:F2},{4:F2},{5:F0},{6:F4},{7:F2}\n",
                time, ticks, kv.Key.Replace("\"", "'"), a.calls / (double)ticks, a.ticks * f * 1000 / Math.Max(1, a.calls), a.max * f * 1000, a.ticks * f / ticks, a.alloc / kb));
        }
        var topByTime = new HashSet<string>(compAcc.OrderByDescending(x => x.Value.ticks).Take(25).Select(x => x.Key)); // v1.0.29 (audit F12): once
        foreach (var kv in compAcc.Where(x => x.Value.alloc > 0).OrderByDescending(x => x.Value.alloc).Take(25))
        {
            if (topByTime.Contains(kv.Key)) continue;
            var a = kv.Value;
            sb.Append(string.Format(inv, "{0},{1},\"comp: {2}\",Comp,,,{3:F2},{4:F2},{5:F0},{6:F4},{7:F2}\n",
                time, ticks, kv.Key.Replace("\"", "'"), a.calls / (double)ticks, a.ticks * f * 1000 / Math.Max(1, a.calls), a.max * f * 1000, a.ticks * f / ticks, a.alloc / kb));
        }
        if (restCalls > 0)
            sb.Append(string.Format(inv, "{0},{1},\"(other kinds)\",,,,{2:F2},{3:F2},,{4:F4},{5:F2}\n", time, ticks, restCalls / (double)ticks, restTicks * f * 1000 / restCalls, restTicks * f / ticks, restAlloc / kb));
        ClearAll();
        try { Stats.CreateDir(); File.AppendAllText(path, sb.ToString()); }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] thing timer: {e.Message}", 77140420); }
    }
}
