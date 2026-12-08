using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using RimWorld;
using RimWorld.QuestGen;
using UnityEngine;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.83 storyteller profiler (storyteller.csv, storyteller_totals.csv). Finds out where the multi-second freezes
/// when a quest or raid arrives go (Dec 2 data: Storyteller.StorytellerTick took 2.8-4.6 s while running the
/// incident itself took 0-150 ms, so the time is in deciding what to send).
///
/// Inside every storyteller tick it times, per def or per class:
///   part   - each storyteller part's (StorytellerComp) incident making, per class (contains the checks below)
///   check  - IncidentWorker.CanFireNow per incident (for quest incidents this includes a quest test run)
///   quest test run - QuestScriptDef.CanRun per quest (a dry run of the quest generator)
///   random quest pick - NaturalRandomQuestChooser.ChooseNaturalRandomQuest (test-runs every random quest)
///   threat points / default parms, colony wealth recount, quest generation, run (TryExecute) per incident
/// The parts overlap (a "part" contains its "checks", a "check" can contain a "quest test run"). Each storyteller
/// tick slower than the threshold writes one row with its biggest entries; the totals file sums everything.
/// Only installed while the option is on; works without a restart.
/// </summary>
public static class StorytellerProfiler
{
    private const string Id = "gabri.bigmappathing.storyteller";
    private static Harmony? harmony;
    public static bool Active => harmony != null;

    private sealed class Agg { public long calls, ticks, max; }
    private static readonly Dictionary<string, Agg> tickAggs = new();   // this storyteller tick
    private static readonly Dictionary<string, Agg> totals = new();     // whole session
    private static readonly Dictionary<string, int> nesting = new();    // same key inside itself counts once
    private static readonly Dictionary<Type, string> partNames = new();
    private static readonly List<string> firedThisTick = new();
    private static long tickStart;
    private static int inTick;
    private static float lastTotalsWrite;
    private static bool totalsDirty;
    public static long SlowTicks, StorytellerTicks;
    public static float SlowestMs;
    private static bool headerDone;

    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    private static string Dir => Path.Combine(GenFilePaths.SaveDataFolderPath, "BigMapPathing");

    public static void Sync()
    {
        bool want = S.profileStoryteller;
        if (want == Active) return;
        try
        {
            if (want)
            {
                harmony = new Harmony(Id);
                var t = typeof(StorytellerProfiler);
                harmony.Patch(AccessTools.Method(typeof(Storyteller), nameof(Storyteller.StorytellerTick)),
                    prefix: new HarmonyMethod(t, nameof(Tick_Prefix)) { priority = Priority.First },
                    finalizer: new HarmonyMethod(t, nameof(Tick_Finalizer)) { priority = Priority.Last });
                void Time(MethodBase? m, string pre, string fin)
                {
                    if (m == null) return;
                    try { harmony!.Patch(m, prefix: new HarmonyMethod(t, pre) { priority = Priority.First }, finalizer: new HarmonyMethod(t, fin) { priority = Priority.Last }); }
                    catch (Exception e) { Log.Warning($"[BigMapPathing] Storyteller profiler: couldn't time {m.DeclaringType?.Name}.{m.Name}: {e.Message}"); }
                }
                Time(AccessTools.Method(typeof(IncidentWorker), nameof(IncidentWorker.CanFireNow)), nameof(Check_Prefix), nameof(End));
                Time(AccessTools.Method(typeof(IncidentWorker), nameof(IncidentWorker.TryExecute)), nameof(Run_Prefix), nameof(End));
                foreach (var m in AccessTools.GetDeclaredMethods(typeof(QuestScriptDef)).Where(m => m.Name == nameof(QuestScriptDef.CanRun)))
                    Time(m, nameof(QuestTest_Prefix), nameof(End));
                Time(AccessTools.Method(typeof(NaturalRandomQuestChooser), nameof(NaturalRandomQuestChooser.ChooseNaturalRandomQuest)), nameof(QuestPick_Prefix), nameof(End));
                foreach (var m in AccessTools.GetDeclaredMethods(typeof(QuestUtility)).Where(m => m.Name == nameof(QuestUtility.GenerateQuestAndMakeAvailable)))
                    Time(m, nameof(QuestGen_Prefix), nameof(End));
                Time(AccessTools.Method(typeof(StorytellerUtility), nameof(StorytellerUtility.DefaultThreatPointsNow)), nameof(Points_Prefix), nameof(End));
                Time(AccessTools.Method(typeof(StorytellerUtility), nameof(StorytellerUtility.DefaultParmsNow)), nameof(Parms_Prefix), nameof(End));
                Time(AccessTools.Method(typeof(WealthWatcher), nameof(WealthWatcher.ForceRecount)), nameof(Wealth_Prefix), nameof(End));
                Time(AccessTools.Method(typeof(IncidentQueue), nameof(IncidentQueue.IncidentQueueTick)), nameof(Queue_Prefix), nameof(End));
                // each storyteller part's incident making is a lazy list: the work happens in its MoveNext
                foreach (var type in GenTypes.AllSubclassesNonAbstract(typeof(StorytellerComp)).Concat(new[] { typeof(StorytellerComp) }).Distinct())
                {
                    var m = AccessTools.DeclaredMethod(type, nameof(StorytellerComp.MakeIntervalIncidents));
                    if (m == null || m.IsAbstract) continue;
                    var next = AccessTools.EnumeratorMoveNext(m);
                    if (next == null) continue;
                    partNames[next.DeclaringType!] = "part " + type.Name + " [" + Owner(type) + "]";
                    Time(next, nameof(Part_Prefix), nameof(End));
                }
                tickAggs.Clear(); nesting.Clear(); inTick = 0;
                Log.Message($"[BigMapPathing] Storyteller profiler on: {partNames.Count} storyteller parts timed; slow ticks go to storyteller.csv");
            }
            else { harmony?.UnpatchAll(Id); harmony = null; inTick = 0; WriteTotals(); }
        }
        catch (Exception e) { Log.Error($"[BigMapPathing] Storyteller profiler failed: {e}"); try { harmony?.UnpatchAll(Id); } catch { } harmony = null; }
    }

    private static string Owner(Type t)
    {
        var a = t.Assembly;
        if (a == typeof(Pawn).Assembly) return "RimWorld";
        foreach (var mod in LoadedModManager.RunningModsListForReading)
            if (mod.assemblies.loadedAssemblies.Contains(a)) return mod.Name;
        return a.GetName().Name ?? "?";
    }

    // ---- the storyteller tick ----
    public static void Tick_Prefix()
    {
        if (!UnityData.IsInMainThread) return;
        if (inTick++ == 0) { tickStart = Stopwatch.GetTimestamp(); tickAggs.Clear(); nesting.Clear(); firedThisTick.Clear(); } // bugcheck: ok R6 depth counter: only the outermost call clears
    }

    public static Exception? Tick_Finalizer(Exception? __exception)
    {
        if (!UnityData.IsInMainThread || inTick == 0) return __exception;
        if (--inTick > 0) return __exception;
        try
        {
            StorytellerTicks++;
            float ms = (float)((Stopwatch.GetTimestamp() - tickStart) * 1000.0 / Stopwatch.Frequency);
            if (ms > SlowestMs) SlowestMs = ms;
            if (ms >= Math.Max(10, S.storytellerSpikeMs)) { SlowTicks++; WriteSlow(ms); }
            if (Time.realtimeSinceStartup - lastTotalsWrite > 60f && totalsDirty) WriteTotals();
        }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Storyteller profiler: {e.Message}", 0x57A11E); }
        return __exception;
    }

    // ---- timed calls: the prefix picks the key, End records it ----
    public struct State { public long t; public string? key; }

    private static void Begin(ref State st, string key)
    {
        st.key = null;
        if (inTick == 0 || !UnityData.IsInMainThread) return;
        nesting.TryGetValue(key, out int n);
        nesting[key] = n + 1;
        if (n > 0) { st.key = "\u0001" + key; return; } // nested in itself: only undo the nesting count
        st.key = key;
        st.t = Stopwatch.GetTimestamp();
    }

    public static Exception? End(Exception? __exception, State __state)
    {
        var key = __state.key;
        if (key == null) return __exception;
        try
        {
            bool nested = key[0] == '\u0001';
            if (nested) key = key.Substring(1);
            if (nesting.TryGetValue(key, out int n)) { if (n <= 1) nesting.Remove(key); else nesting[key] = n - 1; }
            if (nested) return __exception;
            long d = Stopwatch.GetTimestamp() - __state.t;
            Add(tickAggs, key, d);
            Add(totals, key, d);
            totalsDirty = true;
        }
        catch { }
        return __exception;
    }

    private static void Add(Dictionary<string, Agg> map, string key, long d)
    {
        if (!map.TryGetValue(key, out var a)) map[key] = a = new Agg();
        a.calls++; a.ticks += d; if (d > a.max) a.max = d;
    }

    public static void Check_Prefix(IncidentWorker __instance, ref State __state) => Begin(ref __state, "check " + (__instance.def?.defName ?? "?"));
    public static void Run_Prefix(IncidentWorker __instance, ref State __state)
    {
        string name = __instance.def?.defName ?? "?";
        if (inTick > 0 && UnityData.IsInMainThread && firedThisTick.Count < 20) firedThisTick.Add(name);
        Begin(ref __state, "run " + name);
    }
    public static void QuestTest_Prefix(QuestScriptDef __instance, ref State __state) => Begin(ref __state, "quest test run " + __instance.defName);
    public static void QuestPick_Prefix(ref State __state) => Begin(ref __state, "random quest pick (test-runs every random quest)");
    public static void QuestGen_Prefix(ref State __state) => Begin(ref __state, "quest generation");
    public static void Points_Prefix(ref State __state) => Begin(ref __state, "threat points");
    public static void Parms_Prefix(ref State __state) => Begin(ref __state, "default incident parms");
    public static void Wealth_Prefix(ref State __state) => Begin(ref __state, "colony wealth recount");
    public static void Queue_Prefix(ref State __state) => Begin(ref __state, "queued incidents");
    public static void Part_Prefix(object __instance, ref State __state)
    {
        if (inTick == 0) { __state.key = null; return; }
        Begin(ref __state, partNames.TryGetValue(__instance.GetType(), out var n) ? n : "part " + __instance.GetType().DeclaringType?.Name);
    }

    // ---- files ----
    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    private static void WriteSlow(float ms)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var p = Path.Combine(Dir, "storyteller.csv");
            var sb = new StringBuilder();
            if (!headerDone) { headerDone = true; if (!File.Exists(p)) sb.Append("time,gameTick,storytellerTickMs,explainedByPartsMs,incidentsRun,biggest (key=ms xcalls; parts contain checks, checks can contain quest test runs)\n"); }
            double parts = tickAggs.Where(kv => kv.Key.StartsWith("part ") || kv.Key == "queued incidents").Sum(kv => Ms(kv.Value.ticks));
            var top = tickAggs.OrderByDescending(kv => kv.Value.ticks).Take(25)
                .Select(kv => $"{kv.Key}={Ms(kv.Value.ticks):F1} x{kv.Value.calls}");
            sb.Append($"{DateTime.Now:yyyy-MM-dd HH:mm:ss},{Find.TickManager?.TicksGame ?? 0},{ms:F1},{parts:F1},\"{string.Join(" ", firedThisTick)}\",\"{string.Join("; ", top).Replace("\"", "'")}\"\n");
            File.AppendAllText(p, sb.ToString());
        }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] storyteller.csv: {e.Message}", 0x57A11F); }
    }

    public static void WriteTotals()
    {
        if (totals.Count == 0) return;
        try
        {
            lastTotalsWrite = Time.realtimeSinceStartup;
            totalsDirty = false;
            Directory.CreateDirectory(Dir);
            var sb = new StringBuilder("key,calls,totalMs,avgMs,maxMs\n");
            foreach (var kv in totals.OrderByDescending(kv => kv.Value.ticks))
                sb.Append($"\"{kv.Key.Replace("\"", "'")}\",{kv.Value.calls},{Ms(kv.Value.ticks):F1},{Ms(kv.Value.ticks) / kv.Value.calls:F3},{Ms(kv.Value.max):F1}\n");
            File.WriteAllText(Path.Combine(Dir, "storyteller_totals.csv"), sb.ToString());
        }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] storyteller_totals.csv: {e.Message}", 0x57A120); }
    }
}
