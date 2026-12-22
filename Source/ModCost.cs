using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.61 cost per mod. While on, every other mod's Harmony prefix, postfix and finalizer, and every tick/update
/// method a mod's own classes add (things, comps, hediffs, map/world/game components), is timed and added up per
/// mod. Time is counted once: when one mod's code runs inside another's, the inner time goes to the inner mod.
/// Transpilers change the game's own code and can't be timed separately. Results: top 3 in the speed readout,
/// all of them in mod_cost.csv every 10 seconds. Installed only while the option is on; switching it on or off
/// takes a few seconds (thousands of methods).
/// </summary>
public static class ModCost
{
    private const string Id = "gabri.bigmappathing.modcost";
    private static Harmony? harmony;
    public static bool Active => harmony != null;
    public static string Status = "off";

    private static readonly List<string> modNames = new();
    private static readonly Dictionary<string, int> modIndex = new();
    private static int[] modOfId = Array.Empty<int>();
    private static string[] labelOfId = Array.Empty<string>();
    private static long[] ticksOfId = Array.Empty<long>(), callsOfId = Array.Empty<long>();
    private static long[] lastModTicks = Array.Empty<long>();
    private static readonly List<int> ids = new();
    [ThreadStatic] private static long[]? child;
    [ThreadStatic] private static int depth;
    private static float windowStart = -1f, lastWrite;
    public static string[] Top = Array.Empty<string>();

    public static void Sync()
    {
        bool want = BigMapPathingMod.Settings.modCost;
        if (want == Active || forTest) return;
        if (want && Current.ProgramState != ProgramState.Playing && Current.ProgramState != ProgramState.Entry) return;
        try { if (want) Enable(); else Disable(); }
        catch (Exception e)
        {
            // v1.0.23 (audit G7): switch the setting off too, or the next settings frame retries (seconds each, an error each time)
            Log.Error($"[BigMapPathing] Cost per mod failed and was switched off: {e}");
            Disable();
            BigMapPathingMod.Settings.modCost = false;
            Status = "off: failed to install (" + e.GetType().Name + ": " + e.Message + ")";
        }
    }

    // v1.0.56: for the engine settings test's last session. Not through the setting: the game restarts afterwards, and taking thousands of timers out again takes minutes on 1.7
    private static bool forTest;
    public static void StartForTest() { if (!Active) Enable(); forTest = true; }
    public static void Restart() { Array.Clear(ticksOfId); Array.Clear(callsOfId); lastModTicks = new long[modNames.Count]; }
    public static string Finish(long ticks)
    {
        Write();
        var t = Totals();
        return string.Join(", ", Enumerable.Range(0, t.Length).OrderByDescending(i => t[i]).Take(10).Select(i => FormattableString.Invariant($"{modNames[i]} {t[i] * 1000.0 / Stopwatch.Frequency / ticks:F3}")));
    }

    private static readonly Dictionary<Assembly, string> modOfAsm = new(); // v1.0.30 (audit G23): one scan per assembly, not per patch

    private static int ModFor(Assembly asm, string fallback)
    {
        if (!modOfAsm.TryGetValue(asm, out string? found))
        {
            found = null;
            foreach (var mod in LoadedModManager.RunningModsListForReading)
                if (mod.assemblies.loadedAssemblies.Contains(asm)) { found = mod.Name; break; }
            modOfAsm[asm] = found!;
        }
        string name = found ?? fallback;
        if (!modIndex.TryGetValue(name, out int i)) { i = modNames.Count; modNames.Add(name); modIndex[name] = i; }
        return i;
    }

    private static void Enable()
    {
        var sw = Stopwatch.StartNew();
        harmony = new Harmony(Id);
        modNames.Clear(); modIndex.Clear(); ids.Clear();
        var map = new Dictionary<int, (int mod, string label)>();
        var own = typeof(ModCost).Assembly;
        var game = typeof(Thing).Assembly;
        void Time(MethodInfo m, int mod, string label)
        {
            if (m.IsAbstract || m.IsGenericMethodDefinition || m.DeclaringType == null || m.DeclaringType.ContainsGenericParameters) return;
            if (m.DeclaringType.Assembly == own) return;
            try
            {
                if (m.GetMethodBody() == null) return;
                int id = Stubs.IdOf(m);
                if (map.ContainsKey(id)) return;
                var (pre, fin) = Stubs.Pair(AccessTools.Method(typeof(ModCost), nameof(Pre)), AccessTools.Method(typeof(ModCost), nameof(Fin)), id);
                harmony!.Patch(m, prefix: new HarmonyMethod(pre) { priority = Priority.First }, finalizer: new HarmonyMethod(fin) { priority = Priority.Last });
                map[id] = (mod, label);
            }
            catch { }
        }
        // 1) other mods' Harmony patches
        int patches = 0;
        foreach (var target in Harmony.GetAllPatchedMethods().ToList())
        {
            var info = Harmony.GetPatchInfo(target);
            if (info == null) continue;
            foreach (var p in info.Prefixes.Concat(info.Postfixes).Concat(info.Finalizers))
            {
                if (p.owner.StartsWith("gabri.bigmappathing") || p.PatchMethod.DeclaringType?.Assembly == own) continue;
                var asm = p.PatchMethod.DeclaringType?.Assembly;
                if (asm == null) continue;
                Time(p.PatchMethod, ModFor(asm, p.owner), $"patch on {target.DeclaringType?.Name}.{target.Name}: {p.PatchMethod.DeclaringType?.Name}.{p.PatchMethod.Name}");
                patches++;
            }
        }
        // 2) mods' own ticking and updating code
        (Type b, string[] names)[] bases =
        {
            (typeof(Thing), new[] { "Tick", "TickRare", "TickLong", "TickInterval" }),
            (typeof(ThingComp), new[] { "CompTick", "CompTickRare", "CompTickLong", "CompTickInterval" }),
            (typeof(Hediff), new[] { "Tick", "TickInterval" }),
            (typeof(HediffComp), new[] { "CompPostTick", "CompPostTickInterval" }),
            (typeof(MapComponent), new[] { "MapComponentTick", "MapComponentUpdate", "MapComponentOnGUI" }),
            (typeof(WorldComponent), new[] { "WorldComponentTick", "WorldComponentUpdate" }),
            (typeof(GameComponent), new[] { "GameComponentTick", "GameComponentUpdate", "GameComponentOnGUI" }),
        };
        int own2 = 0;
        foreach (var (b, names) in bases)
            foreach (var t in GenTypes.AllSubclasses(b))
            {
                if (t.Assembly == game || t.Assembly == own || t.ContainsGenericParameters) continue;
                foreach (var n in names)
                    foreach (var m in t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                        if (m.Name == n) { Time(m, ModFor(t.Assembly, t.Assembly.GetName().Name ?? t.Assembly.FullName ?? "?"), $"{t.Name}.{m.Name}"); own2++; }
            }
        int max = Stubs.Methods.Count;
        modOfId = new int[max]; labelOfId = new string[max]; ticksOfId = new long[max]; callsOfId = new long[max];
        for (int i = 0; i < max; i++) modOfId[i] = -1;
        foreach (var kv in map) { modOfId[kv.Key] = kv.Value.mod; labelOfId[kv.Key] = kv.Value.label; ids.Add(kv.Key); }
        lastModTicks = new long[modNames.Count];
        windowStart = -1f;
        harmony.Patch(AccessTools.Method(typeof(UIRoot_Play), nameof(UIRoot_Play.UIRootOnGUI)), postfix: new HarmonyMethod(typeof(ModCost), nameof(Frame_Postfix)));
        Top = new[] { "Mods: measuring..." };
        Status = $"on: {map.Count:N0} methods of {modNames.Count} mods timed ({patches:N0} patches, {own2:N0} tick methods), installed in {sw.ElapsedMilliseconds / 1000.0:0.0} s";
        Log.Message("[BigMapPathing] Cost per mod " + Status);
    }

    private static void Disable()
    {
        try { harmony?.UnpatchAll(Id); } catch (Exception e) { Log.Warning($"[BigMapPathing] Cost per mod: unpatch failed: {e.Message}"); }
        harmony = null;
        Status = "off";
        Top = Array.Empty<string>();
    }

    public static void Pre(int id, out long __state)
    {
        child ??= new long[256];
        if (depth >= 255) { __state = 0; return; }
        child[depth++] = 0;
        __state = Stopwatch.GetTimestamp();
    }

    public static Exception? Fin(int id, long __state, Exception? __exception)
    {
        if (__state == 0 || depth <= 0) return __exception;
        long el = Stopwatch.GetTimestamp() - __state;
        depth--;
        long excl = el - child![depth];
        if (depth > 0) child[depth - 1] += el;
        if (id < ticksOfId.Length)
        {
            Interlocked.Add(ref ticksOfId[id], excl);
            Interlocked.Increment(ref callsOfId[id]);
        }
        return __exception;
    }

    public static void Frame_Postfix()
    {
        try { if (Event.current.type == EventType.Repaint) Roll(); }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Cost per mod: {e}", 0x5A7E03); }
    }

    private static void Roll()
    {
        if (!Active) return;
        float now = Time.realtimeSinceStartup;
        if (windowStart < 0f || now < windowStart) { windowStart = now; Snapshot(); return; }
        float span = now - windowStart;
        if (span < 2f) return;
        var cur = Totals();
        var per = new List<(string, double)>();
        for (int i = 0; i < cur.Length; i++)
        {
            double ms = (cur[i] - (i < lastModTicks.Length ? lastModTicks[i] : 0)) * 1000.0 / Stopwatch.Frequency / span;
            per.Add((modNames[i], ms));
        }
        per.Sort((a, b) => b.Item2.CompareTo(a.Item2));
        Top = per.Take(3).Where(x => x.Item2 >= 0.05).Select(x => $"  {Short(x.Item1)}: {x.Item2:0.0} ms").ToArray();
        lastModTicks = cur;
        windowStart = now;
        if (now - lastWrite >= 10f || now < lastWrite) { lastWrite = now; Write(); } // bugcheck: ok R2 real-time clock, a backwards jump is handled
    }

    private static string Short(string s) => s.Length > 26 ? s.Substring(0, 25) + "…" : s;

    private static void Snapshot() => lastModTicks = Totals();

    private static long[] Totals()
    {
        var t = new long[modNames.Count];
        foreach (int id in ids) t[modOfId[id]] += Interlocked.Read(ref ticksOfId[id]);
        return t;
    }

    // Totals since the option was switched on, per mod and for the 60 most expensive methods.
    private static void Write()
    {
        try
        {
            string path = Path.Combine(Path.GetDirectoryName(Stats.FilePath)!, "mod_cost.csv");
            bool fresh = !File.Exists(path);
            double f = 1000.0 / Stopwatch.Frequency;
            using var w = new StreamWriter(path, append: true);
            if (fresh) w.WriteLine("time,gameTicks,kind,mod,method,msTotal,calls,avgUs");
            string time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            int gt = Find.TickManager?.TicksGame ?? 0;
            var tot = Totals();
            var calls = new long[modNames.Count];
            foreach (int id in ids) calls[modOfId[id]] += Interlocked.Read(ref callsOfId[id]);
            foreach (int i in Enumerable.Range(0, tot.Length).OrderByDescending(i => tot[i]))
                if (tot[i] > 0) w.WriteLine(FormattableString.Invariant($"{time},{gt},mod,\"{modNames[i].Replace("\"", "'")}\",,{tot[i] * f:0.0},{calls[i]},{(calls[i] == 0 ? 0 : tot[i] * f * 1000 / calls[i]):0.00}")); // v1.0.30 (audit G22)
            foreach (int id in ids.OrderByDescending(id => ticksOfId[id]).Take(60))
                if (ticksOfId[id] > 0) w.WriteLine(FormattableString.Invariant($"{time},{gt},method,\"{modNames[modOfId[id]].Replace("\"", "'")}\",\"{labelOfId[id].Replace("\"", "'")}\",{ticksOfId[id] * f:0.0},{callsOfId[id]},{(callsOfId[id] == 0 ? 0 : ticksOfId[id] * f * 1000 / callsOfId[id]):0.00}"));
        }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Cost per mod: writing mod_cost.csv failed: {e.Message}", 0x5A7E02); }
    }
}
