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
        // v0.57.1: totals for functions the slow steps call many times (plants, animals, rock chunks, final setup)
        string[] calls =
        {
            "RimWorld.WildPlantSpawner:CheckSpawnWildPlantAt", "RimWorld.WildPlantSpawner:SaturatedAt", "RimWorld.WildPlantSpawner:CalculatePlantsWhichCanGrowAt",
            "RimWorld.WildPlantSpawner:CalculateDistancesToNearbyClusters", "RimWorld.WildPlantSpawner:PlantChoiceWeight", "RimWorld.WildPlantSpawner:SpawnPlant",
            "RimWorld.WildPlantSpawner:GoodRoofForCavePlant",
            "RimWorld.RCellFinder:RandomAnimalSpawnCell_MapGen", "RimWorld.WildAnimalSpawner:SpawnRandomWildAnimalAt", "Verse.PawnGenerator:GeneratePawn",
            "Verse.Pawn:SpawnSetup", "Verse.CellFinder:RandomClosewalkCellNear", "Verse.CellFinder:TryFindRandomReachableNearbyCell",
            "RimWorld.GenStep_RockChunks:GrowLowRockFormationFrom",
            "Verse.GenSpawn:Spawn", "Verse.ListerThings:Add", "Verse.ThingGrid:Register", "Verse.MapDrawer:MapMeshDirty",
            "Verse.AI.Pathing:RecalculateAllPerceivedPathCosts", "Verse.RegionAndRoomUpdater:RebuildAllRegionsAndRooms", "Verse.AI.AvoidGrid:Regenerate",
            "RimWorld.MapPlantGrowthRateCalculator:BuildFor", "Verse.Thing:PostMapInit", "Verse.ResourceCounter:UpdateResourceCounts",
            "RimWorld.WealthWatcher:ForceRecount", "Verse.AnimalPenManager:RebuildAllPens", "Verse.Game:AddMap", "Verse.RoofGrid:SetRoof",
            "Verse.MapDrawer:RegenerateEverythingNow", "Verse.CellFinderLoose:TryGetRandomCellWith", "Verse.Reachability:CanReach",
            "Verse.RegionAndRoomUpdater:TryRebuildDirtyRegionsAndRooms", "Verse.GenPlace:TryPlaceThing", "Verse.Reachability:CanReachMapEdge",
            "Verse.ReachabilityUtility:CanReach", "RimWorld.RCellFinder:TryFindRandomPawnEntryCell",
            "Verse.RegionDirtyer:Notify_WalkabilityChanged", "Verse.RegionDirtyer:Notify_ThingAffectingRegionsSpawned", "Verse.RegionDirtyer:Notify_ThingAffectingRegionsDespawned",
            "Verse.RegionDirtyer:SetAllDirty", "Verse.RegionDirtyer:SetRegionDirty", "Verse.RegionAndRoomUpdater:RegenerateNewRegionsFromDirtyCells",
            "Verse.RegionAndRoomUpdater:CreateOrUpdateRooms", "Verse.GridsUtility:GetDistrict", "Verse.District:get_TouchesMapEdge",
            "RimWorld.PlantUtility:CanEverPlantAt", "RimWorld.WildPlantSpawner:EnoughLowerOrderPlantsNearby", "Verse.Thing:Destroy", "Verse.Thing:DeSpawn",
            "Verse.GenSpawn:WipeExistingThings", "Verse.ListerThings:Remove", "Verse.Building:SpawnSetup", "RimWorld.Plant:DeSpawn",
            "Verse.ThingGrid:Deregister", "Verse.AI.Pathing:RecalculatePerceivedPathCostAt", "Verse.CoverGrid:Register", "Verse.EdificeGrid:Register",
            "RimWorld.ListerBuildings:Add",
            "Verse.Thing:SpawnSetup", "Verse.ThingWithComps:SpawnSetup", "RimWorld.ListerHaulables:Notify_Spawned", "RimWorld.ListerHaulables:Check",
            "RimWorld.ListerMergeables:Notify_Spawned", "RimWorld.ListerMergeables:Check", "Verse.ThingComp:PostSpawnSetup", "RimWorld.CompForbiddable:PostSpawnSetup",
            "RimWorld.ResourceCounter:Notify_ThingSpawned", "Verse.FilthMaker:TryMakeFilth", "Verse.MapComponentUtility:MapComponentOnGUI",
            "RimWorld.World:NaturalRockTypesIn",
            // v0.61: inside region rebuilds and the plant density check
            "Verse.RegionMaker:TryGenerateRegionFrom", "Verse.RegionAndRoomUpdater:CombineNewRegionsIntoContiguousGroups",
            "Verse.RegionAndRoomUpdater:CreateOrAttachToExistingDistricts", "Verse.RegionAndRoomUpdater:CombineNewAndReusedDistrictsIntoContiguousRooms",
            "Verse.RegionAndRoomUpdater:CreateOrAttachToExistingRooms", "Verse.RegionAndRoomUpdater:NotifyAffectedDistrictsAndRoomsAndUpdateTemperatureVacuum",
            "Verse.RegionLinkDatabase:LinkFrom", "Verse.RegionTraverser:BreadthFirstTraverse",             "Verse.RegionDirtyer:Notify_ThingAffectingRegionsSpawned", "Verse.District:AddRegion", "Verse.Room:AddDistrict",
        };
        foreach (string c in calls)
        {
            int k = c.IndexOf(':');
            var type = AccessTools.TypeByName(c.Substring(0, k));
            if (type == null) continue;
            foreach (var m in AccessTools.GetDeclaredMethods(type))
            {
                if (m.Name != c.Substring(k + 1) || m.IsAbstract || m.IsGenericMethodDefinition) continue;
                try
                {
                    int id = Stubs.IdOf(m);
                    while (aggs.Count <= id) aggs.Add(null);
                    string label = $"{type.Name}.{m.Name}({string.Join(",", Array.ConvertAll(m.GetParameters(), p => p.ParameterType.Name))})";
                    aggs[id] = new Agg { label = label };
                    var (pre, fin) = Stubs.Pair(AccessTools.Method(typeof(MapGenProfiler), nameof(CallPre)), AccessTools.Method(typeof(MapGenProfiler), nameof(CallFin)), id);
                    h.Patch(m, prefix: new HarmonyMethod(pre) { priority = Priority.First }, finalizer: new HarmonyMethod(fin) { priority = Priority.Last });
                }
                catch (Exception e) { Log.Warning($"[BigMapPathing] Map generation timer: can't time {c} ({e.Message})"); }
            }
        }
        Log.Message($"[BigMapPathing] Map generation timer on: {StepsTimed} map generation steps timed; results go to {FilePath} when a new map is made.");
    }

    private sealed class Agg { public string label = ""; public int depth; public long seen; public long[] calls = new long[8], ticks = new long[8]; }
    // v0.59.1: after the first 1000 calls, only 1 in 16 is timed (all are counted) and the time is scaled up, so
    // functions called millions of times don't drown the run in the timer's own overhead.
    private const int SampleAfter = 1000, SampleEvery = 16;
    private static readonly List<Agg?> aggs = new();
    // v0.58: totals per function AND per step it ran in (the step at the bottom of the step stack)
    // v1.0.29 (audit F9): per function, per step index (two array adds per call instead of two string-keyed lookups)
    private static readonly List<string> stepNames = new() { "(outside the steps)" };
    private static int topStep;
    private static int StepIndex(string name) { int i = stepNames.IndexOf(name); if (i < 0) { stepNames.Add(name); i = stepNames.Count - 1; } return i; }

    // Only while a map is being generated; a function calling itself is timed once (outermost call).
    public static void CallPre(int id, out long __state)
    {
        __state = 0;
        // v1.0.29 (audit F10): only the generating thread touches the shared counters
        if (mapDepth == 0 || id >= aggs.Count || Environment.CurrentManagedThreadId != genThread) return;
        if (stackWanted) CaptureStack();
        var a = aggs[id];
        if (a == null || a.depth++ > 0) return;
        long n = ++a.seen;
        __state = n <= SampleAfter || n % SampleEvery == 0 ? Stopwatch.GetTimestamp() : -1;
    }

    public static Exception? CallFin(int id, long __state, Exception? __exception)
    {
        long now = __state > 0 ? Stopwatch.GetTimestamp() : 0; // v1.0.29 (audit F5): before our own bookkeeping
        if (mapDepth != 0 && Environment.CurrentManagedThreadId == genThread && id < aggs.Count && aggs[id] is Agg a && a.depth > 0)
        {
            a.depth--;
            if (__state != 0)
            {
                int st = topStep;
                if (st >= a.calls.Length) { Array.Resize(ref a.calls, Math.Max(st + 1, a.calls.Length * 2)); Array.Resize(ref a.ticks, a.calls.Length); }
                a.calls[st]++;
                if (__state > 0) a.ticks[st] += (now - __state) * (a.seen <= SampleAfter ? 1 : SampleEvery);
            }
        }
        return __exception;
    }

    private static void Named(Harmony h, MethodInfo? m, string prefix)
    {
        if (m == null) return;
        h.Patch(m, prefix: new HarmonyMethod(typeof(MapGenProfiler), prefix) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(MapGenProfiler), nameof(Step_Finalizer)) { priority = Priority.Last });
    }

    private static void Push(string name, string cls, string mod)
    {
        if (mapDepth == 0 || Environment.CurrentManagedThreadId != genThread) return; // v1.0.29 (audit F10)
        if (stack.Count == 0) topStep = StepIndex(name);
        rows.Add(new Row { name = name, cls = cls, mod = mod, depth = stack.Count });
        stack.Push((rows.Count - 1, Stopwatch.GetTimestamp(), 0));
        path.Add($"{name} ({cls}, {mod})");
        curPath = string.Join(" > ", path);
        curStepStart = Stopwatch.GetTimestamp();
    }

    private static void Pop()
    {
        if (mapDepth == 0 || stack.Count == 0 || Environment.CurrentManagedThreadId != genThread) return; // v1.0.29 (audit F10)
        if (path.Count > 0) path.RemoveAt(path.Count - 1);
        curPath = path.Count == 0 ? "(between steps)" : string.Join(" > ", path);
        curStepStart = Stopwatch.GetTimestamp();
        var (row, start, child) = stack.Pop();
        long dt = Stopwatch.GetTimestamp() - start;
        var r = rows[row];
        r.ms = dt * 1000.0 / Stopwatch.Frequency;
        r.ownMs = (dt - child) * 1000.0 / Stopwatch.Frequency;
        rows[row] = r;
        if (stack.Count > 0) { var p = stack.Pop(); stack.Push((p.row, p.start, p.child + dt)); }
        else topStep = 0;
    }

    private static string ModOf(Type t)
    {
        foreach (var m in LoadedModManager.RunningMods)
            if (m.assemblies?.loadedAssemblies != null && m.assemblies.loadedAssemblies.Contains(t.Assembly)) return m.Name;
        return "game";
    }

    private static bool ownersLogged;
    // which mods hook into spawning (logged once, at the first map: by then every mod has patched)
    private static void LogOwners()
    {
        ownersLogged = true;
        try
        {
        foreach (var m in new MethodBase?[] { AccessTools.Method(typeof(GenSpawn), nameof(GenSpawn.Spawn), new[] { typeof(Thing), typeof(IntVec3), typeof(Map), typeof(Rot4), typeof(WipeMode), typeof(bool), typeof(bool) }),
                                                 AccessTools.Method(typeof(Thing), nameof(Thing.SpawnSetup)), AccessTools.Method(typeof(ThingWithComps), nameof(ThingWithComps.SpawnSetup)),
                                                 // v0.61: who else hooks into plants and region building
                                                 AccessTools.Method(typeof(RimWorld.Plant), nameof(RimWorld.Plant.SpawnSetup)),
                                                 AccessTools.Method(typeof(RegionMaker), nameof(RegionMaker.TryGenerateRegionFrom)),
                                                 AccessTools.Method(typeof(RegionAndRoomUpdater), "RegenerateNewRegionsFromDirtyCells"),
                                                 AccessTools.Method(typeof(RegionAndRoomUpdater), "CreateOrUpdateRooms"),
                                                 AccessTools.Method(typeof(RegionAndRoomUpdater), nameof(RegionAndRoomUpdater.TryRebuildDirtyRegionsAndRooms)),
                                                 AccessTools.Method(typeof(RegionAndRoomUpdater), nameof(RegionAndRoomUpdater.RebuildAllRegionsAndRooms)),
                                                 AccessTools.Method(typeof(RegionDirtyer), "SetAllDirty"),
                                                 AccessTools.Method(typeof(RimWorld.WildPlantSpawner), "SaturatedAt"),
                                                 AccessTools.Method(typeof(RimWorld.WildPlantSpawner), nameof(RimWorld.WildPlantSpawner.CheckSpawnWildPlantAt)) })
            {
                var info = m == null ? null : Harmony.GetPatchInfo(m);
                if (info == null) continue;
                var owners = new HashSet<string>();
                foreach (var p in info.Prefixes) owners.Add(p.owner);
                foreach (var p in info.Postfixes) owners.Add(p.owner);
                foreach (var p in info.Transpilers) owners.Add(p.owner);
                foreach (var p in info.Finalizers) owners.Add(p.owner);
                Log.Message($"[BigMapPathing] Map generation timer: {m!.DeclaringType!.Name}.{m.Name} is also patched by: {string.Join(", ", owners)}");
                // v0.59.4: time every other mod's hook on these spawning methods individually
                foreach (var list in new[] { info.Prefixes, info.Postfixes, info.Finalizers })
                    foreach (var p in list)
                        if (!p.owner.StartsWith("gabri.bigmappathing")) TimeMethod(p.PatchMethod, $"[{p.owner}] hook on {m.DeclaringType!.Name}.{m.Name}: ");
            }
        }
        catch (Exception e) { Log.Warning($"[BigMapPathing] Map generation timer: {e.Message}"); }
    }

    private static Harmony? lateHarmony;
    private static void TimeMethod(MethodInfo m, string prefix)
    {
        try
        {
            lateHarmony ??= new Harmony("gabri.bigmappathing.mapgen");
            int id = Stubs.IdOf(m);
            while (aggs.Count <= id) aggs.Add(null);
            if (aggs[id] != null) return;
            aggs[id] = new Agg { label = prefix + m.DeclaringType?.Name + "." + m.Name };
            var (pre, fin) = Stubs.Pair(AccessTools.Method(typeof(MapGenProfiler), nameof(CallPre)), AccessTools.Method(typeof(MapGenProfiler), nameof(CallFin)), id);
            lateHarmony.Patch(m, prefix: new HarmonyMethod(pre) { priority = Priority.First }, finalizer: new HarmonyMethod(fin) { priority = Priority.Last });
        }
        catch (Exception e) { Log.Warning($"[BigMapPathing] Map generation timer: can't time {m.DeclaringType?.Name}.{m.Name} ({e.Message})"); }
    }

    public static void Map_Prefix()
    {
        if (!ownersLogged)
        {
            LogOwners();
            int n = 0;
            foreach (var t in GenTypes.AllSubclassesNonAbstract(typeof(ThingComp)))
            {
                if (t.ContainsGenericParameters) continue;
                var m = t.GetMethod("PostSpawnSetup", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                if (m != null && !m.IsAbstract) { TimeMethod(m, $"[comp, {t.Assembly.GetName().Name}] "); n++; }
            }
            Log.Message($"[BigMapPathing] Map generation timer: also timing {n} component setups and the other mods' spawn hooks.");
        }
        if (mapDepth++ == 0)
        {
            rows.Clear(); stack.Clear(); mapStart = Stopwatch.GetTimestamp(); foreach (var a in aggs) if (a != null) { a.depth = 0; a.seen = 0; Array.Clear(a.calls, 0, a.calls.Length); Array.Clear(a.ticks, 0, a.ticks.Length); } topStep = 0;
            path.Clear(); curPath = "(before the first step)"; curStepStart = mapStart;
            genThread = Environment.CurrentManagedThreadId; stacksTaken = 0; stackWanted = false;
            StartBeat();
        }
    }

    // v0.95.1: progress report while a map is being generated. The timer above writes only when the map is done,
    // so a map that never finishes left nothing. Every 30 s a thread-pool timer reads (never writes) the generator's
    // state: the step path, which timed functions are running right now (depth > 0: a rough call stack) and which
    // were called since the last report. Written to mapgen_progress.txt first, then the log (Verse.Log is
    // thread-safe; the file still gets the line if the log were blocked).
    private const int BeatMs = 30000;
    private static readonly List<string> path = new();
    private static volatile string curPath = "";
    private static long curStepStart;
    private static System.Threading.Timer? beat;
    private static long[] lastSeen = Array.Empty<long>();
    private static int lastGen2;
    // v0.95.2: when a step has run for over a minute, the next timed call on the generating thread writes its full call
    // stack (every hook of every mod shows as a frame), up to 3 per map. Names the code that loops, which counts can't.
    private const int StackAfterMs = 60000, MaxStacks = 3;
    private static volatile bool stackWanted;
    private static int genThread, stacksTaken;

    private static void CaptureStack()
    {
        stackWanted = false;
        stacksTaken++;
        try
        {
            string line = $"[BigMapPathing] Map generation call stack {stacksTaken}/{MaxStacks} (step {curPath}, running for {Secs(Stopwatch.GetTimestamp() - curStepStart)}):\n" + new StackTrace(2, false);
            try { Stats.CreateDir(); File.AppendAllText(ProgressPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " " + line + "\n"); }
            catch { } // bugcheck: ok R3 progress file is best effort; the log line below still goes out
            Log.Message(line);
        }
        catch { } // bugcheck: ok R3 a timer must never break map generation
    }
    public static string ProgressPath => Path.Combine(Path.GetDirectoryName(Stats.FilePath)!, "mapgen_progress.txt");

    private static void StartBeat()
    {
        try
        {
            StopBeat();
            lastSeen = new long[aggs.Count];
            lastGen2 = GC.CollectionCount(2);
            beat = new System.Threading.Timer(_ => Beat(), null, BeatMs, BeatMs);
        }
        catch (Exception e) { Log.Warning($"[BigMapPathing] Map generation progress report: {e.Message}"); }
    }

    private static void StopBeat()
    {
        var b = beat;
        beat = null;
        b?.Dispose();
    }

    private static string Secs(long ticks) { long s = ticks / Stopwatch.Frequency; return $"{s / 60}:{s % 60:00}"; }

    private static void Beat()
    {
        try
        {
            if (beat == null || mapDepth == 0) return;
            long now = Stopwatch.GetTimestamp();
            var running = new List<string>();
            var called = new List<(string label, long n)>();
            for (int i = 0; i < aggs.Count && i < lastSeen.Length; i++)
            {
                var a = aggs[i];
                if (a == null) continue;
                if (a.depth > 0) running.Add(a.label);
                long seen = a.seen, d = seen - lastSeen[i];
                lastSeen[i] = seen;
                if (d > 0) called.Add((a.label, d));
            }
            called.Sort((x, y) => y.n.CompareTo(x.n));
            int gen2 = GC.CollectionCount(2);
            var sb = new StringBuilder();
            sb.Append($"[BigMapPathing] Map generation still running, {Secs(now - mapStart)} in. Step: {curPath}, for {Secs(now - curStepStart)}. ");
            sb.Append(running.Count > 0 ? "Inside (timed functions running now): " + string.Join(", ", running) + ". " : "Inside no timed function. ");
            sb.Append(called.Count > 0
                ? "Last 30 s: " + string.Join(", ", called.GetRange(0, Math.Min(5, called.Count)).ConvertAll(c => $"{c.label} x{c.n:N0}")) + ". "
                : "No timed function was started in the last 30 s (stuck, or busy in code the timer doesn't watch). ");
            sb.Append($"Memory {GC.GetTotalMemory(false) >> 20} MB, full collections +{gen2 - lastGen2}.");
            lastGen2 = gen2;
            if ((now - curStepStart) * 1000 / Stopwatch.Frequency > StackAfterMs && stacksTaken < MaxStacks) stackWanted = true;
            string line = sb.ToString();
            try
            {
                Stats.CreateDir();
                File.AppendAllText(ProgressPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " " + line + "\n");
            }
            catch { /* the log line below still goes out */ } // bugcheck: ok R3 progress file is best effort
            Log.Message(line);
        }
        catch (Exception e) { try { Log.Warning($"[BigMapPathing] Map generation progress report: {e.Message}"); } catch { } } // bugcheck: ok R3 never throw on a pool thread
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
        StopBeat();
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
        var list = new List<KeyValuePair<(int, string), (long calls, long ticks)>>();
        for (int i = 0; i < aggs.Count; i++)
        {
            var ag = aggs[i]; if (ag == null) continue;
            for (int k = 0; k < ag.calls.Length && k < stepNames.Count; k++)
                if (ag.calls[k] > 0) list.Add(new KeyValuePair<(int, string), (long calls, long ticks)>((i, stepNames[k]), (ag.calls[k], ag.ticks[k])));
        }
        list.Sort((x, y) => y.Value.ticks.CompareTo(x.Value.ticks));
        foreach (var kv in list)
        {
            var a = aggs[kv.Key.Item1];
            if (a == null || kv.Value.calls == 0) continue;
            double ms = kv.Value.ticks * 1000.0 / Stopwatch.Frequency;
            sb.AppendLine(string.Format(inv, "{0},{1},{2},{3},{4},{5:F1},{6:F1},{7:F1}", when, size, Q($"[calls in {kv.Key.Item2}] " + a.label + $" x{kv.Value.calls} ({1000.0 * ms / kv.Value.calls:F1} us each)"), 9, Q("inside the steps above"), ms, ms, totalMs > 0 ? 100.0 * ms / totalMs : 0));
        }
        Stats.CreateDir();
        if (!File.Exists(FilePath)) File.AppendAllText(FilePath, "time,mapSize,step,depth,class,ms,ownMs,pctOfWhole\n");
        File.AppendAllText(FilePath, sb.ToString());
        Log.Message($"[BigMapPathing] Map generation timed: {size} in {totalMs / 1000.0:F1} s, {rows.Count} steps → mapgen.csv");
    }
}
