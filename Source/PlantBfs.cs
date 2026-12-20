using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.62 faster region walks for wild plant spawning. For every cell, three plant checks (saturation, enough
/// lower-order plants, local plant proportions) each walk the regions around the cell: ~9.7 walks per cell,
/// 9.3 million while a 1000x1000 map is made. Their "may I enter this region?" test only depends on the region
/// (its closest cell within the radius), so the regions around a cell are found once (to radius 25 or more) with
/// their neighbours in the game's link order, and each walk is then replayed over that small list: same regions,
/// same order (so the same float sums), same processing code. The list is reused only inside one
/// CheckSpawnWildPlantAt call (nothing spawns until its end); elsewhere it is built fresh. Paranoid mode compares
/// the visiting order with the game's own walk.
/// </summary>
public static class PlantBfs
{
    private static readonly MethodInfo vanillaBfs = AccessTools.Method(typeof(RegionTraverser), nameof(RegionTraverser.BreadthFirstTraverse),
        new[] { typeof(IntVec3), typeof(Map), typeof(RegionEntryPredicate), typeof(RegionProcessor), typeof(int), typeof(RegionType) });
    public static long Walks, Builds, Fallbacks;
    public static bool Patched;

    // the neighbourhood of one cell
    private static readonly List<Region> regs = new();
    private static readonly List<IntVec3> closest = new();
    private static readonly List<int> nStart = new(), nIdx = new();
    private static readonly Dictionary<Region, int> index = new();
    private static IntVec3 nbCell = IntVec3.Invalid;
    private static Map? nbMap;
    internal static void ForgetMap(Map map) { if (ReferenceEquals(nbMap, map)) { nbMap = null; nbGen = -1; regs.Clear(); index.Clear(); } } // v1.0.23 (B10)
    private static RegionType nbTypes;
    private static float nbRadius = -1f;
    private static int nbGen = -1;
    private static int gen, depth;
    private static int[] closed = new int[64];
    private static int[] queue = new int[64];
    private static int stamp;

    public static void Apply(Harmony h)
    {
        if (vanillaBfs == null) { Log.Warning("[BigMapPathing] Fast plant region walks: BreadthFirstTraverse not found; left as vanilla."); return; }
        var tr = new HarmonyMethod(typeof(PlantBfs), nameof(Transpiler));
        int n = 0;
        foreach (string name in new[] { "SaturatedAt", "EnoughLowerOrderPlantsNearby", "LocalPlantProportionsWeightFactor" })
        {
            var m = AccessTools.Method(typeof(WildPlantSpawner), name);
            if (m == null) { Log.Warning($"[BigMapPathing] Fast plant region walks: {name} not found"); continue; }
            h.Patch(m, transpiler: tr);
            n++;
        }
        h.Patch(AccessTools.Method(typeof(WildPlantSpawner), nameof(WildPlantSpawner.CheckSpawnWildPlantAt)),
            prefix: new HarmonyMethod(typeof(PlantBfs), nameof(Check_Prefix)) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(PlantBfs), nameof(Check_Finalizer)) { priority = Priority.Last });
        Patched = n > 0;
    }

    public static void Check_Prefix() { if (depth++ == 0) gen++; }
    public static Exception? Check_Finalizer(Exception? __exception) { if (--depth <= 0) { depth = 0; gen++; } return __exception; }

    // Replaces each call of BreadthFirstTraverse(IntVec3, Map, entry, processor, maxRegions, types) with
    // Traverse(..., radius): the radius is the method's radiusToScan argument, or 20 in SaturatedAt.
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod) // bugcheck: ok R5 transpiler runs once at patch time, not per call
    {
        var code = new List<CodeInstruction>(instructions);
        var ps = __originalMethod.GetParameters();
        int radiusArg = Array.FindIndex(ps, p => p.Name == "radiusToScan");
        var target = AccessTools.Method(typeof(PlantBfs), nameof(Traverse));
        int replaced = 0;
        for (int i = 0; i < code.Count; i++)
        {
            if (!code[i].Calls(vanillaBfs)) continue;
            CodeInstruction load = radiusArg >= 0 ? new CodeInstruction(OpCodes.Ldarg_S, (byte)(radiusArg + 1)) : new CodeInstruction(OpCodes.Ldc_R4, 20f);
            // SaturatedAt is the first check on a cell and the only one for ~30% of cells: it may use the region
            // list if one is already built, but never builds one (building it costs more than its one walk)
            var build = new CodeInstruction(__originalMethod.Name == "SaturatedAt" ? OpCodes.Ldc_I4_0 : OpCodes.Ldc_I4_1);
            // v1.0.23 (audit B11): the call's labels and blocks go on the first inserted instruction (a branch to the
            // call arrives with the walk's arguments already pushed; ours come after them)
            load.labels = code[i].labels; load.blocks = code[i].blocks;
            code.Insert(i, load);
            code.Insert(i + 1, build);
            code[i + 2] = new CodeInstruction(OpCodes.Call, target);
            i += 2;
            replaced++;
        }
        if (replaced != 1) Log.Warning($"[BigMapPathing] Fast plant region walks: {__originalMethod.Name} looks different ({replaced} walks found); left as is where not matched.");
        return code;
    }

    public static void Traverse(IntVec3 c, Map map, RegionEntryPredicate entry, RegionProcessor processor, int maxRegions, RegionType types, float radius, bool mayBuild)
    {
        // v0.94.4: another mod changes the game's region walk (True Levels: stair links between levels): our replay would skip it
        if (!BigMapPathingMod.Settings.fastPlantClusters || !SelfChecks.Plants.Active || map == null || Rewrites.RegionWalk)
        {
            RegionTraverser.BreadthFirstTraverse(c, map, entry, processor, maxRegions, types);
            return;
        }
        Region? root = c.GetRegion(map, types);
        if (root == null) return;
        Walks++;
        if (!(nbGen == gen && depth > 0 && nbCell == c && ReferenceEquals(nbMap, map) && nbTypes == types && nbRadius >= radius && regs.Count > 0 && ReferenceEquals(regs[0], root)))
        {
            if (!mayBuild)
            {
                Walks--; Fallbacks++;
                RegionTraverser.BreadthFirstTraverse(c, map, entry, processor, maxRegions, types);
                return;
            }
            Build(c, map, root, types, Math.Max(radius, 25f));
        }
        if (Verify.Sample()) Check(c, map, entry, types, radius, maxRegions);
        try { Walk(c, radius, maxRegions, processor); }
        catch (Exception ex) { Log.Error("Exception in BreadthFirstTraverse: " + ex.ToString()); }
    }

    private static void Build(IntVec3 c, Map map, Region root, RegionType types, float r)
    {
        Builds++;
        regs.Clear(); closest.Clear(); index.Clear(); nStart.Clear(); nIdx.Clear();
        regs.Add(root); closest.Add(c); index[root] = 0;
        for (int head = 0; head < regs.Count; head++)
        {
            Region reg = regs[head];
            var links = reg.links;
            for (int i = 0; i < links.Count; i++)
                for (int j = 0; j < 2; j++)
                {
                    Region? o = links[i].regions[j];
                    if (o == null || (o.type & types) == 0 || index.ContainsKey(o)) continue;
                    IntVec3 p = o.extentsClose.ClosestCellTo(c);
                    if (!c.InHorDistOf(p, r)) continue;
                    index[o] = regs.Count; regs.Add(o); closest.Add(p);
                }
        }
        for (int k = 0; k < regs.Count; k++)
        {
            nStart.Add(nIdx.Count);
            var links = regs[k].links;
            for (int i = 0; i < links.Count; i++)
                for (int j = 0; j < 2; j++)
                {
                    Region? o = links[i].regions[j];
                    if (o != null && index.TryGetValue(o, out int oi)) nIdx.Add(oi);
                }
        }
        nStart.Add(nIdx.Count);
        if (closed.Length < regs.Count) { closed = new int[regs.Count * 2]; queue = new int[regs.Count * 2]; stamp = 0; }
        nbCell = c; nbMap = map; nbTypes = types; nbRadius = r; nbGen = depth > 0 ? gen : -1;
    }

    // The game's walk (RegionTraverser.BFSWorker) replayed over the neighbourhood: the root first, then each
    // region's linked regions in link order, each region once, entered only if its closest cell is within radius.
    private static void Walk(IntVec3 c, float radius, int maxRegions, RegionProcessor? processor, List<Region>? visit = null)
    {
        if (++stamp == int.MaxValue) { Array.Clear(closed, 0, closed.Length); stamp = 1; }
        int head = 0, tail = 0, processed = 0;
        queue[tail++] = 0; closed[0] = stamp;
        while (head < tail)
        {
            int k = queue[head++];
            Region reg = regs[k];
            if (visit != null) visit.Add(reg);
            else if (processor != null && processor(reg)) return;
            if (RegionTraverser.ShouldCountRegion(reg)) processed++;
            if (processed >= maxRegions) return;
            for (int e = nStart[k]; e < nStart[k + 1]; e++)
            {
                int o = nIdx[e];
                if (closed[o] == stamp || !c.InHorDistOf(closest[o], radius)) continue;
                closed[o] = stamp;
                queue[tail++] = o;
            }
        }
    }

    private static readonly List<Region> mine = new(), theirs = new();
    private static void Check(IntVec3 c, Map map, RegionEntryPredicate entry, RegionType types, float radius, int maxRegions)
    {
        mine.Clear(); theirs.Clear();
        Walk(c, radius, maxRegions, null, mine);
        RegionTraverser.BreadthFirstTraverse(c, map, entry, r => { theirs.Add(r); return false; }, maxRegions, types);
        bool same = mine.Count == theirs.Count;
        for (int i = 0; same && i < mine.Count; i++) same = ReferenceEquals(mine[i], theirs[i]);
        if (same) Verify.Ok("plant region walk");
        else Verify.Bad("plant region walk", $"cell {c}, radius {radius}: ours {mine.Count} regions, game {theirs.Count}");
    }
}
