using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using HarmonyLib;
using Verse;

namespace BigMapPathing;

/// <summary>
/// Reusable scoped profiler. A scope (e.g. "plants", "pawns") has root methods
/// (e.g. Plant.TickLong, Pawn.Tick). While a root runs on a thread, every inner
/// method registered for that scope is timed (inclusive). Roots can split their
/// totals by a category (e.g. wild animal / colonist). Each scope writes its own CSV.
/// </summary>
public static class Profiler
{
    public sealed class Slot
    {
        public string Name = "";
        public long Calls, Ticks;
        public long Alloc; // v0.31: bytes allocated on the main thread inside this timer, this window
        public long NestThing, NestTimer; // v0.34: other timed calls that ran inside this timer (their overhead is subtracted)
        public long NestIdle; // v0.34.1: patched-but-untimed passes inside this timer (they cost the same ~96 B)
        public long Total; // never reset: the hitch catcher diffs it per frame
        public Scope? Owner;
    }

    // Every slot of every scope, for the hitch catcher. Version bumps when a slot is added.
    private static readonly List<Slot> all = new();
    public static int AllVersion;
    private static Slot Reg(Scope scope, Slot s)
    {
        s.Owner = scope;
        lock (all) { all.Add(s); AllVersion++; }
        return s;
    }
    public static Slot[] AllSlots() { lock (all) return all.ToArray(); }

    /// <summary>Called for every slot with calls in a window, before it is reset (cost by mod).</summary>
    public static Action<Scope, string, double>? OnFlushSlot;

    public sealed class Scope
    {
        public int Id;
        public string Name = "";
        public string FileName = "";
        public Func<bool> Enabled = () => true;
        public readonly List<Slot> Slots = new();
        public string Status = "not applied";
        internal int lastGameTick = -1;
        internal bool headerWritten;
        internal readonly List<string> missing = new();
        internal int ok;
        public string FilePath => Path.Combine(Path.GetDirectoryName(Stats.FilePath)!, FileName);
    }

    private sealed class RootInfo
    {
        public Scope Scope = null!;
        public string Label = "";
        public Func<object?, string>? Category;
        public Func<object?, bool>? InnerFilter; // inner timers only run for roots this accepts
        public readonly Dictionary<string, Slot> ByCategory = new();
        public Slot Get(string cat)
        {
            lock (ByCategory)
            {
                if (!ByCategory.TryGetValue(cat, out var s))
                {
                    s = Reg(Scope, new Slot { Name = Label + (cat.Length > 0 ? " [" + cat + "]" : "") });
                    ByCategory[cat] = s;
                    lock (Scope.Slots) Scope.Slots.Insert(0, s);
                }
                return s;
            }
        }
    }

    private static readonly List<Scope> scopes = new();
    private static readonly Dictionary<MethodBase, RootInfo> roots = new();
    private static readonly Dictionary<(MethodBase, int), Slot> inner = new();
    private static readonly HashSet<MethodBase> innerPatched = new();

    [ThreadStatic] private static int activeScope;
    [ThreadStatic] private static int rootDepth;
    [ThreadStatic] private static string? activeCategory;

    public static int ActiveScope => activeScope;
    [ThreadStatic] private static bool innerSuppressed;

    public static Scope NewScope(string name, string fileName, Func<bool> enabled)
    {
        var s = new Scope { Id = scopes.Count + 1, Name = name, FileName = fileName, Enabled = enabled };
        scopes.Add(s);
        return s;
    }

    // ---------- registration ----------

    public static void AddRoot(Harmony h, Scope scope, string label, MethodBase? m, Func<object?, string>? category = null, Func<object?, bool>? innerFilter = null)
    {
        if (m == null) { scope.missing.Add(label); return; }
        try
        {
            roots[m] = new RootInfo { Scope = scope, Label = label, Category = category, InnerFilter = innerFilter };
            var (pre, fin) = Stubs.Pair(AccessTools.Method(typeof(Profiler), nameof(Root_Prefix)), AccessTools.Method(typeof(Profiler), nameof(Root_Finalizer)), Stubs.IdOf(m));
            h.Patch(m, prefix: new HarmonyMethod(pre) { priority = Priority.First }, finalizer: new HarmonyMethod(fin) { priority = Priority.Last });
            scope.ok++;
        }
        catch (Exception e)
        {
            roots.Remove(m);
            scope.missing.Add(label);
            Log.Warning($"[BigMapPathing] Profiler '{scope.Name}': could not patch root {label}: {e.Message}");
        }
    }

    public static void Add(Harmony h, Scope scope, int depth, string label, MethodBase? m)
    {
        if (m == null) { scope.missing.Add(label.Trim()); return; }
        try
        {
            var slot = Reg(scope, new Slot { Name = new string(' ', 2 * (depth - 1)) + label });
            inner[(m, scope.Id)] = slot;
            scope.Slots.Add(slot);
            if (innerPatched.Add(m))
            {
                var (pre, fin) = Stubs.Pair(AccessTools.Method(typeof(Profiler), nameof(Inner_Prefix)), AccessTools.Method(typeof(Profiler), nameof(Inner_Finalizer)), Stubs.IdOf(m));
                h.Patch(m, prefix: new HarmonyMethod(pre) { priority = Priority.First + 1 }, finalizer: new HarmonyMethod(fin) { priority = Priority.Last });
            }
            scope.ok++;
        }
        catch (Exception e)
        {
            scope.missing.Add(label.Trim());
            Log.Warning($"[BigMapPathing] Profiler '{scope.Name}': could not patch {label.Trim()}: {e.Message}");
        }
    }

    /// <summary>Every overload of a method declared on the type (found by type name, any namespace).</summary>
    public static void AddAll(Harmony h, Scope scope, int depth, string typeName, string method, string? label = null)
    {
        Type? type = AccessTools.TypeByName(typeName);
        if (type == null) { scope.missing.Add(typeName + "." + method); return; }
        AddAll(h, scope, depth, type, method, label);
    }

    public static void AddAll(Harmony h, Scope scope, int depth, Type type, string method, string? label = null)
    {
        List<MethodInfo> found;
        try
        {
            found = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(x => x.Name == method && !x.IsAbstract && !x.IsGenericMethodDefinition).ToList();
        }
        catch { found = new List<MethodInfo>(); }
        if (found.Count == 0) { scope.missing.Add(type.Name + "." + method); return; }
        foreach (var m in found)
        {
            string sig = found.Count > 1 ? "(" + string.Join(",", m.GetParameters().Select(p => p.ParameterType.Name)) + ")" : "";
            Add(h, scope, depth, (label ?? (type.Name + "." + method)) + sig, m);
        }
    }

    /// <summary>
    /// v1.0.18: a timer that records whenever its scope is on, also outside the scope's roots (world, quest and
    /// recount code runs outside pawn ticks). Main thread only; a call inside another call of the same method isn't
    /// counted twice. Every overload declared on the type.
    /// </summary>
    public static void AddAlways(Harmony h, Scope scope, int depth, string typeName, string method, string? label = null)
    {
        Type? type = AccessTools.TypeByName(typeName);
        var found = type?.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(x => x.Name == method && !x.IsAbstract && !x.IsGenericMethodDefinition).ToList();
        if (found == null || found.Count == 0) { scope.missing.Add(typeName + "." + method); return; }
        foreach (var m in found)
        {
            string name = (label ?? (typeName + "." + method)) + (found.Count > 1 ? "(" + string.Join(",", m.GetParameters().Select(p => p.ParameterType.Name)) + ")" : "");
            try
            {
                var slot = Manual(scope, depth, name);
                int id = Stubs.IdOf(m);
                lock (always) always[id] = slot;
                var (pre, fin) = Stubs.Pair(AccessTools.Method(typeof(Profiler), nameof(Always_Prefix)), AccessTools.Method(typeof(Profiler), nameof(Always_Finalizer)), id);
                h.Patch(m, prefix: new HarmonyMethod(pre) { priority = Priority.First + 1 }, finalizer: new HarmonyMethod(fin) { priority = Priority.Last });
                scope.ok++;
            }
            catch (Exception e)
            {
                scope.missing.Add(name.Trim());
                Log.Warning($"[BigMapPathing] Profiler '{scope.Name}': could not patch {name.Trim()}: {e.Message}");
            }
        }
    }

    private static readonly Dictionary<int, Slot> always = new(); // bugcheck: ok R1 timer slots by method id, filled at startup
    private static readonly HashSet<int> alwaysBusy = new(); // bugcheck: ok R1 method ids being timed right now (main thread)

    public static void Always_Prefix(int id, out long __state)
    {
        __state = 0;
        if (!UnityData.IsInMainThread || !always.TryGetValue(id, out var slot) || slot.Owner == null || !slot.Owner.Enabled()) return;
        if (!alwaysBusy.Add(id)) return; // already inside this method: the outer call's time covers it
        __state = Stopwatch.GetTimestamp();
    }

    public static Exception? Always_Finalizer(int id, long __state, Exception? __exception)
    {
        if (__state != 0)
        {
            alwaysBusy.Remove(id);
            if (always.TryGetValue(id, out var slot)) Record(slot, Stopwatch.GetTimestamp() - __state);
        }
        return __exception;
    }

    /// <summary>
    /// v0.25: time other mods' Harmony patches (prefixes/postfixes/finalizers) on a method. Runs once the
    /// game has finished loading, so patches applied after this mod loaded are included.
    /// </summary>
    public static void AddPatchesOf(Harmony h, Scope scope, int depth, MethodBase? target, string what)
    {
        if (target == null) return;
        LongEventHandler.ExecuteWhenFinished(() =>
        {
            try
            {
                var info = Harmony.GetPatchInfo(target);
                if (info == null) return;
                foreach (var p in info.Prefixes.Concat(info.Postfixes).Concat(info.Finalizers))
                {
                    if (p.owner.StartsWith("gabri.bigmappathing") || p.PatchMethod.DeclaringType?.Assembly == typeof(Profiler).Assembly) continue;
                    if (innerPatched.Contains(p.PatchMethod)) continue;
                    Add(h, scope, depth, $"[patch on {what} by {p.owner}] {p.PatchMethod.DeclaringType?.Name}.{p.PatchMethod.Name}", p.PatchMethod);
                }
            }
            catch (Exception e) { Log.Warning($"[BigMapPathing] Profiler: could not time patches on {what}: {e.Message}"); }
        });
    }

    public static Slot Manual(Scope scope, int depth, string label)
    {
        var slot = Reg(scope, new Slot { Name = new string(' ', 2 * (depth - 1)) + label });
        scope.Slots.Add(slot);
        return slot;
    }

    // v0.31: Harmony keeps one __state per patch; time and allocation start travel together.
    public struct St { public long T, A, NT, NM, NI; }

    // v0.34: counts of timed calls so far (main thread): thing-tick pairs and every other timer pair.
    [ThreadStatic] public static long CntThing, CntTimer, CntIdle;

    public static void RecordNest(Slot s, in St st)
    {
        long nt = CntThing - st.NT, nm = CntTimer - st.NM - 1, ni = CntIdle - st.NI;
        if (nt > 0) Interlocked.Add(ref s.NestThing, nt);
        if (nm > 0) Interlocked.Add(ref s.NestTimer, nm);
        if (ni > 0) Interlocked.Add(ref s.NestIdle, ni);
    }

    public static void RecordAlloc(Slot s, long bytes)
    {
        if (bytes > 0) Interlocked.Add(ref s.Alloc, bytes);
    }

    public static void Record(Slot s, long ticks)
    {
        Interlocked.Add(ref s.Ticks, ticks);
        Interlocked.Add(ref s.Total, ticks);
        Interlocked.Increment(ref s.Calls);
    }

    public static void Finish(Scope scope)
    {
        scope.Status = scope.missing.Count == 0 ? $"{scope.ok} timers OK" : $"{scope.ok} timers OK, not found: {string.Join(", ", scope.missing)}";
        Log.Message($"[BigMapPathing] Profiler '{scope.Name}': {scope.Status}. Output: {scope.FilePath}");
    }

    // ---------- Harmony handlers ----------

    public static void Root_Prefix(int id, object? __instance, bool __runOriginal, out St __state)
    {
        MethodBase __originalMethod = Stubs.Methods[id]; // v0.35: id from a generated forwarder (no allocation)
        __state = default;
        if (!__runOriginal) return; // skipped by an earlier prefix (e.g. wildlife LOD): not a real tick
        if (!roots.TryGetValue(__originalMethod, out var r)) return;
        if (activeScope == 0)
        {
            if (!r.Scope.Enabled()) return;
            activeScope = r.Scope.Id;
            rootDepth = 0;
            string cat = "";
            if (r.Category != null) { try { cat = r.Category(__instance); } catch { cat = "?"; } }
            activeCategory = cat;
            innerSuppressed = false;
            if (r.InnerFilter != null) { try { innerSuppressed = !r.InnerFilter(__instance); } catch { innerSuppressed = true; } }
        }
        else if (activeScope != r.Scope.Id)
        {
            return; // a root of another scope running inside this one: not ours
        }
        rootDepth++;
        __state.NT = CntThing; __state.NM = CntTimer; __state.NI = CntIdle; CntTimer++;
        __state.A = GC.GetAllocatedBytesForCurrentThread();
        __state.T = Stopwatch.GetTimestamp();
    }

    public static Exception? Root_Finalizer(int id, St __state, Exception? __exception)
    {
        MethodBase __originalMethod = Stubs.Methods[id];
        if (__state.T != 0 && roots.TryGetValue(__originalMethod, out var r))
        {
            var slot = r.Get(activeCategory ?? "");
            Record(slot, Stopwatch.GetTimestamp() - __state.T);
            RecordAlloc(slot, GC.GetAllocatedBytesForCurrentThread() - __state.A);
            RecordNest(slot, __state);
            if (--rootDepth <= 0)
            {
                rootDepth = 0;
                activeScope = 0;
                activeCategory = null;
            }
        }
        return __exception;
    }

    public static void Inner_Prefix(out St __state)
    {
        __state = default;
        if (activeScope != 0 && !innerSuppressed && UnityData.IsInMainThread) // v0.29: drawing timers may also run on worker threads
        {
            __state.NT = CntThing; __state.NM = CntTimer; __state.NI = CntIdle; CntTimer++;
            __state.A = GC.GetAllocatedBytesForCurrentThread();
            __state.T = Stopwatch.GetTimestamp();
        }
        else CntIdle++; // v0.34.1: Harmony still passes __originalMethod to the finalizer (~96 B)
    }

    public static Exception? Inner_Finalizer(int id, St __state, Exception? __exception)
    {
        MethodBase __originalMethod = Stubs.Methods[id];
        if (__state.T != 0 && activeScope != 0 && inner.TryGetValue((__originalMethod, activeScope), out var slot))
        {
            Record(slot, Stopwatch.GetTimestamp() - __state.T);
            RecordAlloc(slot, GC.GetAllocatedBytesForCurrentThread() - __state.A);
            RecordNest(slot, __state);
        }
        return __exception;
    }

    // ---------- output ----------

    public static void FlushAll(int gameTick)
    {
        foreach (var s in scopes) Flush(s, gameTick);
    }

    private static void Flush(Scope scope, int gameTick)
    {
        if (scope.lastGameTick < 0 || gameTick <= scope.lastGameTick)
        {
            scope.lastGameTick = gameTick;
            Reset(scope);
            return;
        }
        int ticks = gameTick - scope.lastGameTick;
        scope.lastGameTick = gameTick;
        if (!scope.Enabled()) { Reset(scope); return; }

        AllocBias.EnsureMeasured();
        var inv = CultureInfo.InvariantCulture;
        string now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", inv);
        var sb = new StringBuilder();
        List<Slot> snapshot;
        lock (scope.Slots) snapshot = scope.Slots.ToList();
        foreach (var s in snapshot)
        {
            long calls = Interlocked.Exchange(ref s.Calls, 0);
            long t = Interlocked.Exchange(ref s.Ticks, 0);
            long alloc = Interlocked.Exchange(ref s.Alloc, 0);
            if (calls == 0) continue;
            long nT = Interlocked.Exchange(ref s.NestThing, 0), nM = Interlocked.Exchange(ref s.NestTimer, 0) + Interlocked.Exchange(ref s.NestIdle, 0);
            alloc = AllocBias.CorrectTimer(alloc, calls, nT, nM); // v0.34: minus the timers' own allocation
            double ms = t * 1000.0 / Stopwatch.Frequency;
            try { OnFlushSlot?.Invoke(scope, s.Name, ms / ticks); } catch { }
            sb.Append(string.Format(inv, "{0},{1},\"{2}\",{3:F2},{4:F2},{5:F4},{6:F2}\n",
                now, ticks, s.Name.Replace("\"", "'"), calls / (double)ticks, ms * 1000.0 / calls, ms / ticks, alloc / 1024.0 / ticks));
        }
        try
        {
            Stats.CreateDir();
            if (!scope.headerWritten)
            {
                scope.headerWritten = true;
                const string header = "time,gameTicks,step,callsPerTick,avgUs,msPerTick,allocKBPerTick";
                Stats.RotateIfHeaderChanged(scope.FilePath, header);
                if (!File.Exists(scope.FilePath))
                    File.AppendAllText(scope.FilePath, header + "\n");
                File.AppendAllText(scope.FilePath, $"# session start {now}\n# allocKBPerTick: timers' own allocation subtracted ({AllocBias.Describe()})\n");
            }
            File.AppendAllText(scope.FilePath, sb.ToString());
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"[BigMapPathing] Could not write {scope.FileName}: {e.Message}", scope.FileName.GetHashCode());
        }
    }

    private static void Reset(Scope scope)
    {
        lock (scope.Slots)
        {
            foreach (var s in scope.Slots)
            {
                Interlocked.Exchange(ref s.Calls, 0); Interlocked.Exchange(ref s.Ticks, 0); Interlocked.Exchange(ref s.Alloc, 0);
                Interlocked.Exchange(ref s.NestThing, 0); Interlocked.Exchange(ref s.NestTimer, 0); Interlocked.Exchange(ref s.NestIdle, 0);
            }
        }
    }
}
