using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.25 tick phases (profile_ticks.csv), installed when the hitch catcher is on at startup.
/// Times every top-level part of TickManager.DoSingleTick (the three tick lists, storyteller, quests,
/// world, game components, letters, autosave...) so a slow tick can always be pinned on something,
/// and catches single things (buildings, items, pawns) whose own tick took 2 ms or more, by def.
/// Costs a little on its own (every ticking thing is timed), so it only runs while diagnosing.
/// </summary>
public static class TickPhases
{
    public static Profiler.Scope? Scope;
    private static readonly Dictionary<MethodBase, Profiler.Slot> slots = new();
    private static readonly Profiler.Slot?[] listSlots = new Profiler.Slot?[8];
    private static long slowThingTicks;

    // Slow single-thing ticks in the current frame, read and cleared by the hitch catcher.
    public static readonly List<(string def, double ms)> SlowThings = new();

    public static void Apply(Harmony h)
    {
        var s = Scope = Profiler.NewScope("ticks", "profile_ticks.csv", () => BigMapPathingMod.Settings.hitchMs > 0);
        slowThingTicks = (long)(Stopwatch.Frequency * 0.002);
        tickTypeRef = AccessTools.FieldRefAccess<TickList, TickerType>("tickType");
        foreach (TickerType t in Enum.GetValues(typeof(TickerType)))
        {
            int i = (int)t;
            if (i >= 0 && i < listSlots.Length) listSlots[i] = Profiler.Manual(s, 1, $"TickList.Tick [{t}] (all ticking things)");
        }
        h.Patch(AccessTools.Method(typeof(TickList), nameof(TickList.Tick)),
            prefix: new HarmonyMethod(typeof(TickPhases), nameof(StartA)) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(TickPhases), nameof(List_Finalizer)) { priority = Priority.Last });

        void P(MethodBase? m, string label)
        {
            if (m == null) { Log.Warning($"[BigMapPathing] tick phases: {label} not found"); return; }
            slots[m] = Profiler.Manual(s, 1, label);
            var (pre, fin) = Stubs.Pair(AccessTools.Method(typeof(TickPhases), nameof(StartA)), AccessTools.Method(typeof(TickPhases), nameof(Phase_Finalizer)), Stubs.IdOf(m));
            h.Patch(m, prefix: new HarmonyMethod(pre) { priority = Priority.First }, finalizer: new HarmonyMethod(fin) { priority = Priority.Last });
        }
        P(AccessTools.Method(typeof(DateNotifier), nameof(DateNotifier.DateNotifierTick)), "DateNotifier.DateNotifierTick");
        P(AccessTools.Method(typeof(Scenario), nameof(Scenario.TickScenario)), "Scenario.TickScenario");
        P(AccessTools.Method(typeof(World), nameof(World.WorldTick)), "World.WorldTick");
        P(AccessTools.Method(typeof(World), nameof(World.WorldPostTick)), "World.WorldPostTick");
        P(AccessTools.Method(typeof(StoryWatcher), nameof(StoryWatcher.StoryWatcherTick)), "StoryWatcher.StoryWatcherTick");
        P(AccessTools.Method(typeof(GameEnder), nameof(GameEnder.GameEndTick)), "GameEnder.GameEndTick");
        P(AccessTools.Method(typeof(Storyteller), nameof(Storyteller.StorytellerTick)), "Storyteller.StorytellerTick (incidents)");
        P(AccessTools.Method(typeof(TaleManager), nameof(TaleManager.TaleManagerTick)), "TaleManager.TaleManagerTick");
        P(AccessTools.Method(typeof(QuestManager), nameof(QuestManager.QuestManagerTick)), "QuestManager.QuestManagerTick");
        P(AccessTools.Method(typeof(History), nameof(History.HistoryTick)), "History.HistoryTick");
        P(AccessTools.Method(typeof(GameComponentUtility), nameof(GameComponentUtility.GameComponentTick)), "GameComponentUtility.GameComponentTick (all game components)");
        P(AccessTools.Method(typeof(LetterStack), nameof(LetterStack.LetterStackTick)), "LetterStack.LetterStackTick");
        P(AccessTools.Method(typeof(Autosaver), nameof(Autosaver.AutosaverTick)), "Autosaver.AutosaverTick");
        P(AccessTools.Method(typeof(Map), nameof(Map.MapPreTick)), "Map.MapPreTick");
        P(AccessTools.Method(typeof(Map), nameof(Map.MapPostTick)), "Map.MapPostTick");

        // v0.86: name slow game/map/world components (a ~0.4-0.6 s spike in GameComponentTick recurs every few minutes)
        foreach (var (baseType, method) in new[] { (typeof(GameComponent), nameof(GameComponent.GameComponentTick)), (typeof(MapComponent), nameof(MapComponent.MapComponentTick)), (typeof(RimWorld.Planet.WorldComponent), nameof(RimWorld.Planet.WorldComponent.WorldComponentTick)) })
        {
            foreach (var t in GenTypes.AllSubclassesNonAbstract(baseType))
            {
                var m = AccessTools.DeclaredMethod(t, method);
                if (m == null || m.IsAbstract || !compNames.TryAdd(Stubs.IdOf(m), t.Name + " [" + OwnerOf(t) + "]")) continue;
                try
                {
                    var (pre, fin) = Stubs.Pair(AccessTools.Method(typeof(TickPhases), nameof(Start)), AccessTools.Method(typeof(TickPhases), nameof(Component_Finalizer)), Stubs.IdOf(m));
                    h.Patch(m, prefix: new HarmonyMethod(pre) { priority = Priority.First }, finalizer: new HarmonyMethod(fin) { priority = Priority.Last });
                }
                catch { }
            }
        }
        h.Patch(AccessTools.Method(typeof(Thing), nameof(Thing.DoTick)),
            prefix: new HarmonyMethod(typeof(TickPhases), nameof(Start)) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(TickPhases), nameof(Thing_Finalizer)) { priority = Priority.Last });
        Profiler.Finish(s);
    }

    public static void Start(out long __state) => __state = Collecting ? Stopwatch.GetTimestamp() : 0; // v1.0.29 (audit F24): nothing while the hitch catcher is off
    // v0.31: phases and tick lists also count allocations (main thread).
    public static void StartA(out Profiler.St __state) { __state = default; __state.NT = Profiler.CntThing; __state.NM = Profiler.CntTimer; __state.NI = Profiler.CntIdle; Profiler.CntTimer++; __state.A = GC.GetAllocatedBytesForCurrentThread(); __state.T = Stopwatch.GetTimestamp(); }

    private static AccessTools.FieldRef<TickList, TickerType>? tickTypeRef;

    public static Exception? List_Finalizer(TickList __instance, Profiler.St __state, Exception? __exception)
    {
        int i = tickTypeRef != null ? (int)tickTypeRef(__instance) : 0;
        if (i >= 0 && i < listSlots.Length && listSlots[i] != null)
        {
            Profiler.Record(listSlots[i]!, Stopwatch.GetTimestamp() - __state.T);
            Profiler.RecordAlloc(listSlots[i]!, GC.GetAllocatedBytesForCurrentThread() - __state.A);
            Profiler.RecordNest(listSlots[i]!, __state);
        }
        return __exception;
    }

    public static Exception? Phase_Finalizer(int id, Profiler.St __state, Exception? __exception)
    {
        MethodBase __originalMethod = Stubs.Methods[id];
        if (__state.T != 0 && slots.TryGetValue(__originalMethod, out var slot))
        {
            Profiler.Record(slot, Stopwatch.GetTimestamp() - __state.T);
            Profiler.RecordAlloc(slot, GC.GetAllocatedBytesForCurrentThread() - __state.A);
            Profiler.RecordNest(slot, __state);
        }
        return __exception;
    }

    private static readonly Dictionary<int, string> compNames = new(); // bugcheck: ok R1 keyed by our Stubs method id

    private static string OwnerOf(Type t)
    {
        var asm = t.Assembly;
        if (asm == typeof(Pawn).Assembly) return "RimWorld";
        foreach (var mod in LoadedModManager.RunningModsListForReading)
            if (mod.assemblies.loadedAssemblies.Contains(asm)) return mod.Name;
        return asm.GetName().Name ?? "?";
    }

    /// <summary>v0.88: lets other code name a slow part of this frame (main thread, only while the hitch catcher is on).</summary>
    public static void NoteSlow(string what, long ticks)
    {
        if (Scope == null || BigMapPathingMod.Settings.hitchMs <= 0 || ticks < slowThingTicks || SlowThings.Count >= 50 || !UnityData.IsInMainThread) return;
        SlowThings.Add((what, ticks * 1000.0 / Stopwatch.Frequency));
    }

    /// <summary>v0.89.1: would NoteSlow keep this? (check before building a name)</summary>
    public static bool IsSlow(long ticks) => ticks >= slowThingTicks;

    /// <summary>v0.88: true while slow parts are being collected (time them only then).</summary>
    public static bool Collecting => Scope != null && BigMapPathingMod.Settings.hitchMs > 0;

    public static Exception? Component_Finalizer(int id, long __state, Exception? __exception)
    {
        if (__state == 0) return __exception;
        long dt = Stopwatch.GetTimestamp() - __state;
        if (dt >= slowThingTicks && SlowThings.Count < 50 && compNames.TryGetValue(id, out var name))
            SlowThings.Add(("component " + name, dt * 1000.0 / Stopwatch.Frequency));
        return __exception;
    }

    public static Exception? Thing_Finalizer(Thing __instance, long __state, Exception? __exception)
    {
        if (__state == 0) return __exception;
        long dt = Stopwatch.GetTimestamp() - __state;
        if (dt >= slowThingTicks && SlowThings.Count < 50)
        {
            string name;
            try { name = __instance.def?.defName ?? __instance.GetType().Name; } catch { name = "?"; }
            SlowThings.Add((name, dt * 1000.0 / Stopwatch.Frequency));
        }
        return __exception;
    }
}
