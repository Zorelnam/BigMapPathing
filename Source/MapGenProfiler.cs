using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.54 map generation timer (mapgen.csv, off by default, installed at startup when switched on). Times the whole
/// MapGenerator.GenerateMap call and, inside it, each map generation step (GenStep, by def and class, with the mod it
/// comes from), map component construction and Map.FinalizeInit. Steps can run inside other steps (a step that
/// generates a sub-area), so nested steps are listed with their depth; "own ms" excludes nested steps.
/// One block of rows per generated map. Writes nothing during normal play.
/// </summary>
public static class MapGenProfiler
{
    private struct Row { public string name, cls, mod; public int depth; public double ms, ownMs; }
    private static readonly List<Row> rows = new();
    private static readonly Stack<(int row, long start, long child)> stack = new();
    private static long mapStart;
    private static int mapDepth;
    public static int StepsTimed;

    public static string FilePath => Path.Combine(Path.GetDirectoryName(Stats.FilePath)!, "mapgen.csv");

    public static void Apply(Harmony h)
    {
        h.Patch(AccessTools.Method(typeof(MapGenerator), nameof(MapGenerator.GenerateMap)),
            prefix: new HarmonyMethod(typeof(MapGenProfiler), nameof(Map_Prefix)) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(MapGenProfiler), nameof(Map_Finalizer)) { priority = Priority.Last });
        foreach (var t in GenTypes.AllSubclassesNonAbstract(typeof(GenStep)))
        {
            var m = t.GetMethod("Generate", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly, null, new[] { typeof(Map), typeof(GenStepParams) }, null);
            if (m == null || m.IsAbstract) continue;
            try
            {
                h.Patch(m, prefix: new HarmonyMethod(typeof(MapGenProfiler), nameof(Step_Prefix)) { priority = Priority.First },
                    finalizer: new HarmonyMethod(typeof(MapGenProfiler), nameof(Step_Finalizer)) { priority = Priority.Last });
                StepsTimed++;
            }
            catch (Exception e) { Log.Warning($"[BigMapPathing] Map generation timer: can't time {t.Name} ({e.Message})"); }
        }
        Named(h, AccessTools.Method(typeof(Map), nameof(Map.ConstructComponents)), nameof(Components_Prefix));
        Named(h, AccessTools.Method(typeof(Map), nameof(Map.FinalizeInit)), nameof(Finalize_Prefix));
        Log.Message($"[BigMapPathing] Map generation timer on: {StepsTimed} map generation steps timed; results go to {FilePath} when a new map is made.");
    }

    private static void Named(Harmony h, MethodInfo? m, string prefix)
    {
        if (m == null) return;
        h.Patch(m, prefix: new HarmonyMethod(typeof(MapGenProfiler), prefix) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(MapGenProfiler), nameof(Step_Finalizer)) { priority = Priority.Last });
    }

    private static void Push(string name, string cls, string mod)
    {
        if (mapDepth == 0) return;
        rows.Add(new Row { name = name, cls = cls, mod = mod, depth = stack.Count });
        stack.Push((rows.Count - 1, Stopwatch.GetTimestamp(), 0));
    }

    private static void Pop()
    {
        if (mapDepth == 0 || stack.Count == 0) return;
        var (row, start, child) = stack.Pop();
        long dt = Stopwatch.GetTimestamp() - start;
        var r = rows[row];
        r.ms = dt * 1000.0 / Stopwatch.Frequency;
        r.ownMs = (dt - child) * 1000.0 / Stopwatch.Frequency;
        rows[row] = r;
        if (stack.Count > 0) { var p = stack.Pop(); stack.Push((p.row, p.start, p.child + dt)); }
    }

    private static string ModOf(Type t)
    {
        foreach (var m in LoadedModManager.RunningMods)
            if (m.assemblies?.loadedAssemblies != null && m.assemblies.loadedAssemblies.Contains(t.Assembly)) return m.Name;
        return "game";
    }

    public static void Map_Prefix()
    {
        if (mapDepth++ == 0) { rows.Clear(); stack.Clear(); mapStart = Stopwatch.GetTimestamp(); }
    }

    public static void Step_Prefix(GenStep __instance)
    {
        if (mapDepth == 0) return;
        var t = __instance.GetType();
        Push(__instance.def?.defName ?? t.Name, t.Name, ModOf(t));
    }

    public static void Components_Prefix() => Push("(map components: construct)", "Map.ConstructComponents", "game");
    public static void Finalize_Prefix() => Push("(map: finalize, regions, rooms, lists)", "Map.FinalizeInit", "game");

    public static Exception? Step_Finalizer(Exception? __exception) { Pop(); return __exception; }

    public static Exception? Map_Finalizer(Map? __result, Exception? __exception)
    {
        if (mapDepth == 0) return __exception;
        if (--mapDepth > 0) return __exception;
        try { Write(__result, (Stopwatch.GetTimestamp() - mapStart) * 1000.0 / Stopwatch.Frequency); }
        catch (Exception e) { Log.Warning($"[BigMapPathing] mapgen.csv: {e.Message}"); }
        rows.Clear(); stack.Clear();
        return __exception;
    }

    private static void Write(Map? map, double totalMs)
    {
        var inv = CultureInfo.InvariantCulture;
        string when = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", inv);
        string size = map != null ? $"{map.Size.x}x{map.Size.z}" : "?";
        double top = 0;
        foreach (var r in rows) if (r.depth == 0) top += r.ms;
        var sb = new StringBuilder();
        string Q(string s) => "\"" + s.Replace("\"", "'") + "\"";
        sb.AppendLine(string.Format(inv, "{0},{1},{2},0,{3},{4:F1},{5:F1},{6:F1}", when, size, Q("(whole map generation)"), Q("MapGenerator.GenerateMap"), Q("game"), totalMs, totalMs - top, 100.0));
        foreach (var r in rows)
            sb.AppendLine(string.Format(inv, "{0},{1},{2},{3},{4},{5:F1},{6:F1},{7:F1}", when, size, Q(new string(' ', 2 * r.depth) + r.name), r.depth, Q(r.cls + " [" + r.mod + "]"), r.ms, r.ownMs, totalMs > 0 ? 100.0 * r.ms / totalMs : 0));
        Stats.CreateDir();
        if (!File.Exists(FilePath)) File.AppendAllText(FilePath, "time,mapSize,step,depth,class,ms,ownMs,pctOfWhole\n");
        File.AppendAllText(FilePath, sb.ToString());
        Log.Message($"[BigMapPathing] Map generation timed: {size} in {totalMs / 1000.0:F1} s, {rows.Count} steps → mapgen.csv");
    }
}
