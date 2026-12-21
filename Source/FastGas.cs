using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.10 exact gas grid. While any gas exists anywhere on the map (rot stink from one rotting
/// corpse is enough), vanilla GasGrid.Tick visits Area/64 + Area/32 cells per tick in the map's
/// random cell order: ~47,000 random memory reads per tick on a 1000x1000 map (~1 ms/tick
/// measured), even if only a few dozen cells hold gas. This replacement visits the exact same
/// cells in the same order, but skips cells that hold no gas (where vanilla does nothing), using
/// a bitset kept up to date from every GasGrid.SetDirect write. Same gas, same random numbers.
/// </summary>
public static class FastGas
{
    private sealed class State { public GasScan scan = null!; public List<IntVec3> list = null!; }

    private static readonly ConditionalWeakTable<GasGrid, State> states = new();
    private static GasGrid? lastGrid;
    private static State? lastState;

    private static AccessTools.FieldRef<GasGrid, uint[]> densityRef = null!;
    private static AccessTools.FieldRef<GasGrid, Map> mapRef = null!;
    private static AccessTools.FieldRef<GasGrid, int> cycleDisRef = null!;
    private static AccessTools.FieldRef<GasGrid, int> cycleDifRef = null!;
    private static AccessTools.FieldRef<GasGrid, List<IntVec3>> listRef = null!;
    private static Action<GasGrid, int> dissipate = null!;
    private static Action<GasGrid, IntVec3> diffuse = null!;

    public static long Ticks, Visits;
    private static int stepAside = -1;
    public static string Owner = "";

    /// <summary>If another mod already replaces the gas grid tick (a skipping prefix), leave it to that mod.</summary>
    private static bool StepAside()
    {
        if (stepAside >= 0) return stepAside == 1;
        stepAside = 0;
        try
        {
            var info = Harmony.GetPatchInfo(AccessTools.Method(typeof(GasGrid), nameof(GasGrid.Tick)));
            if (info != null)
                foreach (var p in info.Prefixes)
                    if (!p.owner.StartsWith("gabri.bigmappathing") && p.PatchMethod.ReturnType == typeof(bool))
                    {
                        stepAside = 1;
                        Owner = p.owner;
                        Log.Message($"[BigMapPathing] Fast gas grid: {p.owner} already replaces the gas grid update, so BigMapPathing's version is standing aside.");
                    }
        }
        catch { }
        return stepAside == 1;
    }

    public static void Init()
    {
        densityRef = AccessTools.FieldRefAccess<GasGrid, uint[]>("gasDensity");
        mapRef = AccessTools.FieldRefAccess<GasGrid, Map>("map");
        cycleDisRef = AccessTools.FieldRefAccess<GasGrid, int>("cycleIndexDissipation");
        cycleDifRef = AccessTools.FieldRefAccess<GasGrid, int>("cycleIndexDiffusion");
        listRef = AccessTools.FieldRefAccess<GasGrid, List<IntVec3>>("cellsInRandomOrder");
        dissipate = AccessTools.MethodDelegate<Action<GasGrid, int>>(AccessTools.Method(typeof(GasGrid), "TryDissipateGases", new[] { typeof(int) }));
        diffuse = AccessTools.MethodDelegate<Action<GasGrid, IntVec3>>(AccessTools.Method(typeof(GasGrid), "TryDiffuseGases", new[] { typeof(IntVec3) }));
    }

    internal static void ForgetMap(Map map) { if (lastGrid != null && ReferenceEquals(mapRef(lastGrid), map)) { lastGrid = null; lastState = null; } } // v1.0.23 (B10)

    private static State? Get(GasGrid g)
    {
        if (ReferenceEquals(g, lastGrid)) return lastState;
        states.TryGetValue(g, out var s);
        lastGrid = g; lastState = s;
        return s;
    }

    private static State Ensure(GasGrid g, Map map, List<IntVec3> list)
    {
        var s = Get(g);
        if (s != null && ReferenceEquals(s.list, list) && s.scan.Area == list.Count) return s;
        int w = map.Size.x;
        var scan = new GasScan(CellRanks.For(list, w));
        scan.Rebuild(densityRef(g));
        s = new State { scan = scan, list = list };
        states.AddOrUpdate(g, s);
        lastGrid = g; lastState = s;
        return s;
    }

    // Postfix on both GasGrid.SetDirect(int index, ...) overloads (the IntVec3 overloads call these).
    public static void SetDirect_Postfix(GasGrid __instance, int index)
    {
        var s = Get(__instance);
        if (s == null) return; // built (from the whole array) on the next tick
        if ((uint)index < (uint)s.scan.Area && densityRef(__instance)[index] != 0) s.scan.Mark(index);
    }

    /// <summary>Paranoid mode: cells holding gas, and how many of them the bitset is missing.</summary>
    public static (int gasCells, int missing, bool built) Coverage(Map map)
    {
        var g = map.gasGrid;
        uint[] d = densityRef(g);
        int gas = 0, missing = 0;
        states.TryGetValue(g, out var st);
        for (int i = 0; i < d.Length; i++)
        {
            if (d[i] == 0) continue;
            gas++;
            if (st != null) { int r = st.scan.Rank[i]; if ((st.scan.Bits[r >> 6] & (1UL << (r & 63))) == 0) missing++; }
        }
        return (gas, missing, st != null);
    }

    public static bool Tick_Prefix(GasGrid __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false; // another mod already replaced this call
        if (!BigMapPathingMod.Settings.fastGas || Rewrites.Gas || !SelfChecks.Gas.Active || StepAside()) return true;
        try
        {
            var g = __instance;
            if (!g.CalculateGasEffects) return false;
            Map map = mapRef(g);
            int area = map.Area;
            List<IntVec3> list = map.cellsInRandomOrder.GetAll();
            listRef(g) = list;
            if (list.Count != area) return true; // unexpected; let vanilla handle it
            var s = Ensure(g, map, list);
            var scan = s.scan;
            uint[] density = densityRef(g);
            int w = map.Size.x;
            Ticks++;

            int num = Mathf.CeilToInt(area * (1f / 64f));
            int cycle = cycleDisRef(g);
            scan.Sweep(ref cycle, num, r =>
            {
                int idx = CellIndicesUtility.CellToIndex(list[r], w);
                dissipate(g, idx);
                Visits++;
                if (density[idx] == 0) scan.ClearRank(r);
            });
            cycleDisRef(g) = cycle;

            num = Mathf.CeilToInt(area * (1f / 32f));
            cycle = cycleDifRef(g);
            scan.Sweep(ref cycle, num, r =>
            {
                IntVec3 c = list[r];
                diffuse(g, c);
                Visits++;
                if (density[CellIndicesUtility.CellToIndex(c, w)] == 0) scan.ClearRank(r);
            });
            cycleDifRef(g) = cycle;

            if (map.IsHashIntervalTick(600))
            {
                g.RecalculateEverHadGas();
                scan.Rebuild(density); // self-heal in case anything wrote gas without SetDirect
            }
            return false;
        }
        catch (System.Exception e) { SelfChecks.Gas.Failed(e); throw; } // v1.0.33 (K5): the grid may be half updated: report it once, never run the game's code on top
    }
}

/// <summary>
/// v0.82: the gas grid and the ice tracker both visit the map's cells in the game's fixed random order and need, for
/// each cell, its position in that order (4 MB on a 1000x1000 map). Built once per order and shared, keyed by the
/// game's list (a new list means a new map or a new order).
/// </summary>
public static class CellRanks
{
    private static readonly ConditionalWeakTable<List<IntVec3>, int[]> ranks = new();

    public static int[] For(List<IntVec3> cellsInRandomOrder, int mapWidth)
    {
        var list = cellsInRandomOrder;
        if (ranks.TryGetValue(list, out var rank) && rank.Length == list.Count) return rank;
        rank = new int[list.Count];
        for (int r = 0; r < rank.Length; r++) rank[CellIndicesUtility.CellToIndex(list[r], mapWidth)] = r;
        ranks.AddOrUpdate(list, rank);
        return rank;
    }
}
