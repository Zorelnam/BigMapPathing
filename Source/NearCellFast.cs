using System;
using System.Collections.Generic;
using HarmonyLib;
using Verse;
using Verse.AI;

namespace BigMapPathing;

/// <summary>
/// v0.18: CellFinder.TryFindRandomReachableCellNearPosition looks for a random cell within
/// `radius` of targetPos that `root` can reach. Vanilla walks the region graph breadth-first from
/// root and never stops early: with maxRegions = 999999 it visits every region reachable from
/// root (the whole map on 1000x1000), just to collect the few regions near targetPos.
/// Entity swarms (shamblers, other Anomaly swarms) call it every tick, one straggler at a time,
/// so a passing shambler swarm cost ~1.5 ms per tick in lordManager.LordManagerTick.
///
/// Here the regions are collected straight from the cells around targetPos, kept only if they
/// allow the traverse and root can reach them (vanilla's cached reachability check), then the
/// same weighted pick and cell check as vanilla. Only used for small radii with no region
/// validator, where the result set is the same.
/// </summary>
public static class NearCellFast
{
    public static volatile bool Enabled = true;
    public static long FastCalls;
    [ThreadStatic] public static bool Bypass;
    private static readonly List<Region> candidates = new();
    private static readonly HashSet<Region> seen = new();

    public static void Apply(Harmony harmony)
    {
        var m = AccessTools.Method(typeof(CellFinder), nameof(CellFinder.TryFindRandomReachableCellNearPosition));
        harmony.Patch(m, prefix: new HarmonyMethod(typeof(NearCellFast), nameof(Prefix)) { priority = Priority.Last });
    }

    public static bool Prefix(IntVec3 root, IntVec3 targetPos, Map map, float radius, TraverseParms traverseParms,
        Predicate<IntVec3> cellValidator, Predicate<Region> regionValidator, ref IntVec3 result, int maxRegions,
        ref bool __result, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!Enabled || Rewrites.NearCell || !SelfChecks.NearCell.Active || Bypass || map == null || regionValidator != null || radius > 40f || radius < 0f || maxRegions < 2000
            || !UnityData.IsInMainThread)
        {
            return true;
        }
        Region rootRegion = root.GetRegion(map, RegionType.Set_Passable);
        if (rootRegion == null)
        {
            return true; // vanilla handles (returns false)
        }
        __result = Find(root, targetPos, map, radius, traverseParms, cellValidator, out result);
        FastCalls++;
        if (Verify.Sample())
        {
            bool fast = __result;
            bool vanilla;
            Bypass = true;
            Rand.PushState(); // v0.80: the check's own random picks must not shift the game's random sequence
            try { vanilla = CellFinder.TryFindRandomReachableCellNearPosition(root, targetPos, map, radius, traverseParms, cellValidator, null!, out _, maxRegions); }
            finally { Rand.PopState(); Bypass = false; }
            // Vanilla's region walk also lets the search pass through doors a pawn may only end at, so it can
            // succeed where the fast version (real reachability) doesn't; the other way round is a bug.
            if (fast && !vanilla) Verify.Bad("near-cell search", $"{root} -> {targetPos} r{radius}: fast found a cell, vanilla found none");
            else if (!fast && vanilla) Verify.Bad("near-cell search (vanilla found more)", $"{root} -> {targetPos} r{radius}: vanilla found a cell, fast found none");
            else Verify.Ok("near-cell search");
        }
        return false;
    }

    private static bool Find(IntVec3 root, IntVec3 targetPos, Map map, float radius, TraverseParms tp,
        Predicate<IntVec3> cellValidator, out IntVec3 result)
    {
        candidates.Clear();
        seen.Clear();
        try
        {
            float radSq = radius * radius;
            int num = GenRadial.NumCellsInRadius(math_min(radius, GenRadial.MaxRadialPatternRadius));
            Region rootRegion = root.GetRegion(map, RegionType.Set_Passable);
            for (int i = 0; i < num; i++)
            {
                IntVec3 c = targetPos + GenRadial.RadialPattern[i];
                if (!c.InBounds(map)) continue;
                Region r = c.GetRegion(map, RegionType.Set_Passable);
                if (r == null || !seen.Add(r)) continue;
                if (r != rootRegion && !r.Allows(tp, true)) continue;
                if (r != rootRegion && !map.reachability.CanReach(root, r.AnyCell, PathEndMode.OnCell, tp)) continue;
                candidates.Add(r);
            }
            while (candidates.Count > 0)
            {
                Region reg = candidates.RandomElementByWeight(x => x.CellCount);
                if (CellFinder.TryFindRandomCellInRegion(reg, c => (c - targetPos).LengthHorizontalSquared <= radSq && (cellValidator == null || cellValidator(c)), out result))
                {
                    return true;
                }
                candidates.Remove(reg);
            }
            result = IntVec3.Invalid;
            return false;
        }
        finally
        {
            candidates.Clear();
            seen.Clear();
        }
    }

    private static float math_min(float a, float b) => a < b ? a : b;

    /// <summary>Self-test: same success/failure as vanilla, and every result is valid.</summary>
    public static (int same, int tested, int invalid) Compare(Map map, Pawn pawn, System.Random rng)
    {
        int same = 0, tested = 0, invalid = 0;
        var tp = TraverseParms.For(pawn);
        for (int k = 0; k < 40; k++)
        {
            IntVec3 target = CellFinder.RandomCell(map);
            float radius = 3 + rng.Next(10);
            bool v;
            IntVec3 vr;
            Bypass = true;
            try { v = CellFinder.TryFindRandomReachableCellNearPosition(pawn.Position, target, map, radius, tp, null, null, out vr, 999999); }
            finally { Bypass = false; }
            bool f = Find(pawn.Position, target, map, radius, tp, null, out IntVec3 fr);
            tested++;
            if (v == f) same++;
            if (f && ((fr - target).LengthHorizontalSquared > radius * radius || !map.reachability.CanReach(pawn.Position, fr, PathEndMode.OnCell, tp))) invalid++;
        }
        return (same, tested, invalid);
    }
}
