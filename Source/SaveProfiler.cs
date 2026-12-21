using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.27 save breakdown (saves.csv, one block of lines per save). Installed with the rare spike timers.
///
/// Saves take 2.7-3.8 s on this 1000x1000 map, ~3.2 s of it in Map.ExposeData, while writing the file
/// takes under a millisecond. Map.ExposeData saves the compressed grids, then ~40 map parts (grids,
/// managers, zones...), then the map components (mods), then every non-compressible thing. Here each
/// of those Scribe calls is timed: map parts by name, things by def (plus totals per kind: pawns,
/// buildings, items...), each map and world component by type and mod.
/// Nothing is timed while loading; only during a save.
/// </summary>
public static class SaveProfiler
{
    private sealed class Acc { public long ticks; public int count; public string mod = ""; }

    private static readonly Dictionary<string, Acc> acc = new();
    private static int active;
    private static long saveStart;
    private static int saves;
    private static bool header;
    private static MethodInfo? deepDef, collDef;
    private static readonly Dictionary<MethodBase, string> compLabel = new();

    public static void Apply(Harmony h)
    {
        deepDef = typeof(Scribe_Deep).GetMethods(BindingFlags.Public | BindingFlags.Static).FirstOrDefault(m =>
        {
            if (m.Name != "Look" || !m.IsGenericMethodDefinition) return false;
            var p = m.GetParameters();
            return p.Length == 3 && p[0].ParameterType.IsByRef && p[1].ParameterType == typeof(string) && p[2].ParameterType == typeof(object[]);
        });
        collDef = typeof(Scribe_Collections).GetMethods(BindingFlags.Public | BindingFlags.Static).FirstOrDefault(m =>
        {
            if (m.Name != "Look" || !m.IsGenericMethodDefinition || m.GetGenericArguments().Length != 1) return false;
            var p = m.GetParameters();
            return p.Length == 4 && p[0].ParameterType.IsByRef && p[0].ParameterType.GetElementType()!.IsGenericType
                && p[0].ParameterType.GetElementType()!.GetGenericTypeDefinition() == typeof(List<>)
                && p[1].ParameterType == typeof(string) && p[2].ParameterType == typeof(LookMode) && p[3].ParameterType == typeof(object[]);
        });
        if (deepDef == null) { Log.Warning("[BigMapPathing] save breakdown: Scribe_Deep.Look not found"); return; }

        foreach (var m in typeof(GameDataSaveLoader).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly).Where(x => x.Name == "SaveGame"))
            h.Patch(m, prefix: new HarmonyMethod(typeof(SaveProfiler), nameof(SavePre)), finalizer: new HarmonyMethod(typeof(SaveProfiler), nameof(SaveFin)));

        var tr = new HarmonyMethod(typeof(SaveProfiler), nameof(Transpiler));
        h.Patch(AccessTools.Method(typeof(Map), nameof(Map.ExposeData)), transpiler: tr);
        var ec = AccessTools.Method(typeof(Map), "ExposeComponents");
        if (ec != null) h.Patch(ec, transpiler: tr);

        Part(h, AccessTools.Method(typeof(MapFileCompressor), "BuildCompressedString"), "map: compressed grids (build)");
        Part(h, AccessTools.Method(typeof(MapFileCompressor), "ExposeData"), "map: compressed grids (write)");
        Part(h, AccessTools.Method(typeof(World), nameof(World.ExposeData)), "world (total)");
        Part(h, AccessTools.Method(typeof(Map), nameof(Map.ExposeData)), "map (total)");

        int comps = 0;
        foreach (var t in GenTypes.AllTypes)
        {
            string? kind = typeof(MapComponent).IsAssignableFrom(t) ? "map component" : typeof(WorldComponent).IsAssignableFrom(t) ? "world component" : null;
            if (kind == null || t.IsAbstract) continue;
            var m = t.GetMethod("ExposeData", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
            if (m == null || m.IsAbstract || compLabel.ContainsKey(m)) continue;
            try { Part(h, m, $"  {kind}: {t.Name}"); comps++; }
            catch (Exception e) { Log.Warning($"[BigMapPathing] save breakdown: {t.Name}: {e.Message}"); }
        }
        Log.Message($"[BigMapPathing] Save breakdown on (saves.csv, {comps} components timed)");
    }

    private static void Part(Harmony h, MethodBase? m, string label)
    {
        if (m == null) return;
        compLabel[m] = label;
        h.Patch(m, prefix: new HarmonyMethod(typeof(SaveProfiler), nameof(PartPre)), finalizer: new HarmonyMethod(typeof(SaveProfiler), nameof(PartFin)));
    }

    public static void SavePre()
    {
        if (active++ == 0) { acc.Clear(); saveStart = Stopwatch.GetTimestamp(); }
    }

    public static Exception? SaveFin(Exception? __exception)
    {
        if (--active == 0) try { Write(Stopwatch.GetTimestamp() - saveStart); } catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] save breakdown: {e.Message}", 77140421); }
        if (active < 0) active = 0;
        return __exception;
    }

    private static bool On => active > 0 && Scribe.mode == LoadSaveMode.Saving && UnityData.IsInMainThread;

    public static void PartPre(out long __state) => __state = On ? Stopwatch.GetTimestamp() : 0;

    // bugcheck: ok R5 runs only while saving, with the save breakdown on
    public static Exception? PartFin(MethodBase __originalMethod, long __state, Exception? __exception)
    {
        if (__state != 0 && compLabel.TryGetValue(__originalMethod, out var label))
            Add(label, Stopwatch.GetTimestamp() - __state, ModOf(__originalMethod.DeclaringType));
        return __exception;
    }

    private static void Add(string key, long ticks, string mod = "")
    {
        if (!acc.TryGetValue(key, out var a)) acc[key] = a = new Acc { mod = mod };
        a.ticks += ticks;
        a.count++;
    }

    private static string ModOf(Type? t)
    {
        string asm = t?.Assembly.GetName().Name ?? "?";
        return asm == "Assembly-CSharp" ? "" : asm;
    }

    // Swap Scribe_Deep.Look<T>(ref T, string, object[]) and Scribe_Collections.Look<T>(ref List<T>, string, LookMode, object[])
    // for timed copies that call the same method.
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var deep = AccessTools.Method(typeof(SaveProfiler), nameof(Deep));
        var coll = AccessTools.Method(typeof(SaveProfiler), nameof(Coll));
        foreach (var ci in instructions)
        {
            if (ci.opcode == OpCodes.Call && ci.operand is MethodInfo mi && mi.IsGenericMethod)
            {
                var g = mi.GetGenericMethodDefinition();
                if (g == deepDef) ci.operand = deep.MakeGenericMethod(mi.GetGenericArguments());
                else if (collDef != null && g == collDef) ci.operand = coll.MakeGenericMethod(mi.GetGenericArguments());
            }
            yield return ci;
        }
    }

    private static readonly Dictionary<ThingDef, (string kind, string def, string mod)> defKeys = new(); // bugcheck: ok R1 defs, built once each

    public static void Deep<T>(ref T target, string label, params object[] ctorArgs)
    {
        if (!On) { Scribe_Deep.Look(ref target, label, ctorArgs); return; }
        long t0 = Stopwatch.GetTimestamp();
        Scribe_Deep.Look(ref target, label, ctorArgs);
        long dt = Stopwatch.GetTimestamp() - t0;
        if (target is Thing th && th.def != null)
        {
            // v1.0.29 (audit F22): the two keys are made once per def, not per saved thing
            if (!defKeys.TryGetValue(th.def, out var k))
            {
                string kind = th is Pawn p ? (p.RaceProps.Humanlike ? "humanlike pawns" : p.RaceProps.Animal ? "animals" : "other pawns") : th.def.category.ToString().ToLowerInvariant();
                defKeys[th.def] = k = ($"things: {kind} (all)", $"  thing: {th.def.defName}", th.def.modContentPack?.Name ?? "");
            }
            Add(k.kind, dt);
            Add(k.def, dt, k.mod);
        }
        else Add($"map: {label}", dt);
    }

    public static void Coll<T>(ref List<T> list, string label, LookMode lookMode, params object[] ctorArgs)
    {
        if (!On) { Scribe_Collections.Look(ref list, label, lookMode, ctorArgs); return; }
        long t0 = Stopwatch.GetTimestamp();
        Scribe_Collections.Look(ref list, label, lookMode, ctorArgs);
        Add($"map: {label}", Stopwatch.GetTimestamp() - t0);
    }

    private static void Write(long total)
    {
        if (acc.Count == 0) return;
        saves++;
        var inv = CultureInfo.InvariantCulture;
        double f = 1000.0 / Stopwatch.Frequency;
        string time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", inv);
        int tick = Find.TickManager?.TicksGame ?? 0;
        string path = Path.Combine(Path.GetDirectoryName(Stats.FilePath)!, "saves.csv");
        var sb = new StringBuilder();
        if (!header) { header = true; if (!File.Exists(path)) sb.Append("time,gameTicks,save,part,mod,count,ms,avgMs\n"); }
        sb.Append(string.Format(inv, "{0},{1},{2},\"(whole save)\",,1,{3:F1},{3:F1}\n", time, tick, saves, total * f));
        // Totals and map parts first, then the 40 most expensive thing kinds, then components.
        var rows = acc.OrderByDescending(x => x.Value.ticks).ToList();
        int things = 0;
        long restT = 0; int restN = 0;
        foreach (var kv in rows)
        {
            if (kv.Key.StartsWith("  thing: ") && ++things > 40) { restT += kv.Value.ticks; restN += kv.Value.count; continue; }
            var a = kv.Value;
            if (a.ticks * f < 0.05 && !kv.Key.StartsWith("map (") && !kv.Key.StartsWith("world (")) continue;
            sb.Append(string.Format(inv, "{0},{1},{2},\"{3}\",\"{4}\",{5},{6:F1},{7:F3}\n",
                time, tick, saves, kv.Key.Replace("\"", "'"), a.mod.Replace("\"", "'"), a.count, a.ticks * f, a.ticks * f / Math.Max(1, a.count)));
        }
        if (restN > 0) sb.Append(string.Format(inv, "{0},{1},{2},\"  thing: (other kinds)\",,{3},{4:F1},{5:F3}\n", time, tick, saves, restN, restT * f, restT * f / restN));
        Stats.CreateDir();
        File.AppendAllText(path, sb.ToString());
        acc.Clear();
    }
}
