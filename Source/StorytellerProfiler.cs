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
using Verse.AI.Group;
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
    private static readonly Stack<Agg> aggPool = new(); // v1.0.29 (audit F21): tickAggs is emptied every window; its Agg objects are reused
    private static void ClearTickAggs() { foreach (var a in tickAggs.Values) { a.calls = 0; a.ticks = 0; a.max = 0; aggPool.Push(a); } tickAggs.Clear(); }
    private static readonly Dictionary<Def, string> checkKey = new(), runKey = new(), runOutside = new(), questKey = new(); // bugcheck: ok R1 defs, built once each
    private static string KeyFor(Dictionary<Def, string> cache, Def? d, string prefix)
    {
        if (d == null) return prefix + "?";
        if (!cache.TryGetValue(d, out var k)) cache[d] = k = prefix + d.defName;
        return k;
    }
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
                Time(AccessTools.Method(typeof(QuestManager), nameof(QuestManager.QuestManagerTick)), nameof(QuestManager_Prefix), nameof(End));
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
                // v0.85: what running an arriving group costs (visitors, traders, caravans took 0.4-1.4 s on 2026-12-08)
                void Keyed(MethodBase? m, string key)
                {
                    if (m == null || m.IsAbstract) return;
                    try
                    {
                        int id = Stubs.IdOf(m);
                        keyById[id] = key;
                        var (pre, fin) = Stubs.Pair(AccessTools.Method(t, nameof(Keyed_Prefix)), AccessTools.Method(t, nameof(End)), id);
                        harmony!.Patch(m, prefix: new HarmonyMethod(pre) { priority = Priority.First }, finalizer: new HarmonyMethod(fin) { priority = Priority.Last });
                    }
                    catch (Exception e) { Log.Warning($"[BigMapPathing] Storyteller profiler: couldn't time {m.DeclaringType?.Name}.{m.Name}: {e.Message}"); }
                }
                IEnumerable<MethodBase> All(Type type, string name) => type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                    .Where(x => x.Name == name && !x.IsAbstract && !x.IsGenericMethodDefinition);
                var hooked = new List<(MethodBase m, string what)>();
                void Inner(Type type, string name, string key)
                {
                    foreach (var m in All(type, name))
                    {
                        // v0.87.1: a lazy list (iterator) does its work in MoveNext, not when it's called
                        var work = m.GetCustomAttributes(typeof(System.Runtime.CompilerServices.IteratorStateMachineAttribute), false).Length > 0 && m is MethodInfo mi
                            ? AccessTools.EnumeratorMoveNext(mi) ?? m : m;
                        Keyed(work, key);
                        hooked.Add((m, type.Name + "." + name));
                    }
                }
                Inner(typeof(PawnGroupMakerUtility), nameof(PawnGroupMakerUtility.GeneratePawns), "group of pawns made (PawnGroupMakerUtility.GeneratePawns)");
                Keyed(AccessTools.Method(typeof(PawnGenerator), nameof(PawnGenerator.GeneratePawn), new[] { typeof(PawnGenerationRequest) }), "new pawn (PawnGenerator.GeneratePawn)");
                hooked.Add((AccessTools.Method(typeof(PawnGenerator), nameof(PawnGenerator.GeneratePawn), new[] { typeof(PawnGenerationRequest) }), "PawnGenerator.GeneratePawn"));
                Inner(typeof(PawnApparelGenerator), "GenerateStartingApparelFor", "new pawn: outfit");
                // v0.93.3: inside the outfit (2026-12-08: 986 ms for 5 travelers, 568 ms for 24 caravan pawns; the game's own
                // code, not a mod's hook). Every method of the apparel generator and its nested types (the possible-set
                // class, lambdas) on its own row; inclusive times, so nested rows overlap.
                int outfitParts = 0;
                foreach (Type ot in new[] { typeof(PawnApparelGenerator) }.Concat(typeof(PawnApparelGenerator).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)))
                {
                    if (ot.ContainsGenericParameters) continue;
                    foreach (string mn in ot.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                        .Where(x => !x.IsAbstract && !x.IsGenericMethodDefinition && x.Name != "GenerateStartingApparelFor" && !x.Name.StartsWith("<>"))
                        .Select(x => x.Name).Distinct().ToList())
                    {
                        string tn = ot == typeof(PawnApparelGenerator) ? "" : (ot.Name.StartsWith("<") ? "(inner)." : ot.Name + ".");
                        Inner(ot, mn, "outfit: " + tn + mn);
                        outfitParts++;
                    }
                }
                Log.Message($"[BigMapPathing] Storyteller profiler: {outfitParts} parts of the outfit generator timed.");
                Inner(typeof(PawnWeaponGenerator), "TryGenerateWeaponFor", "new pawn: weapon");
                // v0.94.1: spawning, names, relations and retries (ideas from Faster raid loading: per spawned pawn the
                // game removes "died" memories about it from every living pawn and checks for game over)
                Inner(typeof(Pawn), nameof(Pawn.SpawnSetup), "spawn: Pawn.SpawnSetup");
                Inner(typeof(PawnDiedOrDownedThoughtsUtility), "RemoveDiedThoughts", "spawn: died-thought cleanup");
                Inner(typeof(GameEnder), "CheckOrUpdateGameOver", "spawn: game-over check");
                Inner(typeof(NameUseChecker), "NameWordIsUsed", "names: word used?");
                Inner(typeof(NameUseChecker), "NameSingleIsUsed", "names: single name used?");
                Inner(typeof(NameUseChecker), "XenotypeNameIsUsed", "names: xenotype name used?");
                Inner(typeof(PawnBioAndNameGenerator), "GeneratePawnName", "names: pawn name");
                Inner(typeof(PawnGenerator), "GeneratePawnRelations", "relations: GeneratePawnRelations");
                Inner(typeof(PawnGenerator), "TryGenerateNewPawnInternal", "generation attempts (TryGenerateNewPawnInternal)");
                Inner(typeof(PawnInventoryGenerator), "GenerateInventoryFor", "new pawn: inventory");
                Inner(typeof(ThingSetMaker), nameof(ThingSetMaker.Generate), "trade stock / items (ThingSetMaker.Generate)");
                Inner(typeof(GenSpawn), nameof(GenSpawn.Spawn), "spawning (GenSpawn.Spawn)");
                Inner(typeof(LordMaker), nameof(LordMaker.MakeNewLord), "AI group (LordMaker.MakeNewLord)");
                Inner(typeof(LetterStack), nameof(LetterStack.ReceiveLetter), "letter");
                hooked.Add((AccessTools.Method(typeof(IncidentWorker), nameof(IncidentWorker.TryExecute)), "IncidentWorker.TryExecute"));
                // v0.88.3: inside quest generation. Every quest step (QuestNode) on its own row, test runs and real runs
                // apart, and the world pathfinding some steps use (a trade request asks for the caravan travel time).
                // The 2026-12-08 "Supplies for ..." trade request froze the storyteller for 17.7 s.
                int steps = 0;
                foreach (Type qt in typeof(RimWorld.QuestGen.QuestNode).AllSubclassesNonAbstract())
                    foreach (var (mn, tag) in new[] { ("TestRunInt", "test"), ("RunInt", "run") })
                    {
                        var qm = qt.GetMethod(mn, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                        if (qm == null || qm.IsAbstract) continue;
                        Keyed(qm, $"quest step {qt.Name} ({tag})" + (qt.Assembly == typeof(Pawn).Assembly ? "" : $" [{qt.Assembly.GetName().Name}]"));
                        steps++;
                    }
                foreach (var wm in All(typeof(RimWorld.Planet.WorldPathing), "FindPath")) Keyed(wm, "world path (WorldPathing.FindPath)");
                foreach (var wm in All(typeof(RimWorld.Planet.CaravanArrivalTimeEstimator), "EstimatedTicksToArrive")) Keyed(wm, "caravan travel time (CaravanArrivalTimeEstimator)");
                foreach (var wm in All(typeof(RimWorld.Planet.WorldReachability), "CanReach")) Keyed(wm, "world reachability (WorldReachability.CanReach)");
                // v0.96.1: what the colony has (items asked for or offered); the list of every thing within 5 tiles is
                // built once per frame, the questions were a walk over it each (test day 2026-12-09: 15 s trade request)
                foreach (var wm in All(typeof(PlayerItemAccessibilityUtility), "CacheAccessibleThings")) Keyed(wm, "what the colony has: list of every thing built (PlayerItemAccessibilityUtility.CacheAccessibleThings)");
                foreach (var wm in All(typeof(PlayerItemAccessibilityUtility), "Accessible")) Keyed(wm, "what the colony has: Accessible");
                foreach (var wm in All(typeof(PlayerItemAccessibilityUtility), "PossiblyAccessible")) Keyed(wm, "what the colony has: PossiblyAccessible");
                Log.Message($"[BigMapPathing] Storyteller profiler: {steps} quest steps timed.");
                // every other mod's hook on those, each on its own row
                int hooks = 0;
                foreach (var (m, what) in hooked)
                {
                    var info = m == null ? null : Harmony.GetPatchInfo(m);
                    if (info == null) continue;
                    foreach (var p in info.Prefixes.Concat(info.Postfixes).Concat(info.Finalizers))
                    {
                        if (p.owner.StartsWith("gabri.bigmappathing") || p.PatchMethod == null) continue;
                        Keyed(p.PatchMethod, $"hook by {p.owner}: {p.PatchMethod.DeclaringType?.Name}.{p.PatchMethod.Name} (on {what})");
                        hooks++;
                    }
                }
                ClearTickAggs(); nesting.Clear(); inTick = 0;
                Log.Message($"[BigMapPathing] Storyteller profiler on: {partNames.Count} storyteller parts and {hooks} other mods' hooks on pawn generation and spawning timed; slow ticks go to storyteller.csv");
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
        if (inTick++ == 0) { tickStart = Stopwatch.GetTimestamp(); ClearTickAggs(); nesting.Clear(); firedThisTick.Clear(); } // bugcheck: ok R6 depth counter: only the outermost call clears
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
    public struct State { public long t; public string? key; public bool opened, nested; }
    public static long OutsideWindows;

    // v0.94.1: an incident run, a quest generated or the quest manager's tick outside a storyteller update (dev mode,
    // quest parts firing, quests made by hand) opens its own measured window, written to storyteller.csv like a slow
    // storyteller update and labelled "outside the storyteller: ...".
    private static void OpenOutside(ref State st, string label)
    {
        st.opened = false;
        if (inTick != 0 || !UnityData.IsInMainThread) return;
        inTick = 1; tickStart = Stopwatch.GetTimestamp(); ClearTickAggs(); nesting.Clear(); firedThisTick.Clear(); // bugcheck: ok R6 only when no window is open
        firedThisTick.Add(label); // v1.0.29 (audit F21): callers pass the full, cached label
        st.opened = true;
    }

    private static void CloseOutside()
    {
        if (inTick != 1 || !UnityData.IsInMainThread) { inTick = 0; return; }
        inTick = 0;
        try
        {
            float ms = (float)((Stopwatch.GetTimestamp() - tickStart) * 1000.0 / Stopwatch.Frequency);
            if (ms >= Math.Max(10, S.storytellerSpikeMs)) { OutsideWindows++; SlowTicks++; WriteSlow(ms); }
        }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Storyteller profiler: {e.Message}", 0x57A121); }
    }
    public static void QuestManager_Prefix(ref State __state) { OpenOutside(ref __state, "outside the storyteller: quest manager"); Begin(ref __state, "quest manager tick"); }

    private static void Begin(ref State st, string key)
    {
        st.key = null;
        if (inTick == 0 || !UnityData.IsInMainThread) return;
        nesting.TryGetValue(key, out int n);
        nesting[key] = n + 1;
        if (n > 0) { st.key = key; st.nested = true; return; } // nested in itself: only undo the nesting count (v1.0.27: a flag, no string)
        st.key = key;
        st.t = Stopwatch.GetTimestamp();
    }

    public static Exception? End(Exception? __exception, State __state)
    {
        try { EndKey(__state); } catch { }
        if (__state.opened) CloseOutside();
        return __exception;
    }

    private static void EndKey(State __state)
    {
        var key = __state.key;
        if (key == null) return;
        try
        {
            bool nested = __state.nested;
            if (nesting.TryGetValue(key, out int n)) { if (n <= 1) nesting.Remove(key); else nesting[key] = n - 1; }
            if (nested) return;
            long d = Stopwatch.GetTimestamp() - __state.t;
            Add(tickAggs, key, d);
            Add(totals, key, d);
            totalsDirty = true;
        }
        catch { }
    }

    private static void Add(Dictionary<string, Agg> map, string key, long d)
    {
        if (!map.TryGetValue(key, out var a)) map[key] = a = map == tickAggs && aggPool.Count > 0 ? aggPool.Pop() : new Agg();
        a.calls++; a.ticks += d; if (d > a.max) a.max = d;
    }

    private static readonly Dictionary<int, string> keyById = new(); // bugcheck: ok R1 keyed by our own Stubs method id, not a map or thing id
    public static void Keyed_Prefix(int id, ref State __state)
    {
        __state = default;
        if (inTick == 0) return;
        if (keyById.TryGetValue(id, out var key)) Begin(ref __state, key);
    }

    // v1.0.29 (audit F21): keys are built only inside a window, once per def
    public static void Check_Prefix(IncidentWorker __instance, ref State __state)
    {
        __state = default;
        if (inTick == 0 || !UnityData.IsInMainThread) return;
        Begin(ref __state, KeyFor(checkKey, __instance.def, "check "));
    }
    public static void Run_Prefix(IncidentWorker __instance, ref State __state)
    {
        __state = default;
        if (!UnityData.IsInMainThread) return;
        OpenOutside(ref __state, KeyFor(runOutside, __instance.def, "outside the storyteller: run "));
        if (inTick == 0) return;
        if (!__state.opened && firedThisTick.Count < 20) firedThisTick.Add(__instance.def?.defName ?? "?");
        Begin(ref __state, KeyFor(runKey, __instance.def, "run "));
    }
    public static void QuestTest_Prefix(QuestScriptDef __instance, ref State __state)
    {
        __state = default;
        if (inTick == 0 || !UnityData.IsInMainThread) return;
        Begin(ref __state, KeyFor(questKey, __instance, "quest test run "));
    }
    public static void QuestPick_Prefix(ref State __state) => Begin(ref __state, "random quest pick");
    public static void QuestGen_Prefix(ref State __state) { OpenOutside(ref __state, "outside the storyteller: quest generation"); Begin(ref __state, "quest generation"); }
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
            var top = tickAggs.OrderByDescending(kv => kv.Value.ticks).Take(40)
                .Select(kv => FormattableString.Invariant($"{kv.Key}={Ms(kv.Value.ticks):F1} x{kv.Value.calls}")); // v1.0.29 (audit F23)
            sb.Append(FormattableString.Invariant($"{DateTime.Now:yyyy-MM-dd HH:mm:ss},{Find.TickManager?.TicksGame ?? 0},{ms:F1},{parts:F1},\"{string.Join(" ", firedThisTick)}\",\"{string.Join("; ", top).Replace("\"", "'")}\"\n"));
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
                sb.Append(FormattableString.Invariant($"\"{kv.Key.Replace("\"", "'")}\",{kv.Value.calls},{Ms(kv.Value.ticks):F1},{Ms(kv.Value.ticks) / kv.Value.calls:F3},{Ms(kv.Value.max):F1}\n"));
            File.WriteAllText(Path.Combine(Dir, "storyteller_totals.csv"), sb.ToString());
        }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] storyteller_totals.csv: {e.Message}", 0x57A120); }
    }
}
