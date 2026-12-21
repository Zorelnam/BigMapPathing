using System;
using System.Reflection;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Unity.Collections;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.88: path-cost upkeep, the connectivity part (exact).
///
/// Before path searches run, the game brings its path data up to date for every cell that changed since the last
/// update (PathFinderMapData.GatherData). The update only runs on ticks with path requests, so on a quiet big map
/// thousands of changed cells pile up between updates (snow changing walking cost is enough). The connectivity
/// part recomputes each changed cell's 3x3 block, and before each block it empties a shared set sized for 160,000
/// cells. Emptying that set wipes its whole table every time: ~20 us per changed cell, measured, so 10,000 changed
/// cells cost ~200 ms on one thread while the other path data are long done (2026-12-08: 74 stalls of 0.17-0.45 s).
///
/// The set only removes repeats inside one 3x3 block, where there are none. Here each block's cells are recomputed
/// with the game's own per-cell function, and a cell already recomputed in this update is skipped (it would get the
/// same value: the function only reads the map, which doesn't change during the update). Same grid afterwards.
/// Stands aside if another mod patches the update itself; checks itself against the game now and then.
/// </summary>
public static class ConnectivityFast
{
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    public static long Updates, Cells, Skipped;
    public static bool Aside;
    private static volatile bool mismatch; // set by a failed check (worker thread) until the main thread reports it
    public static readonly Guard Guard = MakeGuard();

    private static Guard MakeGuard()
    {
        var g = Guard.Add("Path-cost upkeep: connectivity");
        g.StatusText = () => !S.fastConnectivity ? "off in settings" : Aside ? "off: another mod patches the code it replaces"
            : !g.Active ? "turned itself off: " + g.Tripped : S.selfChecks ? $"on, {g.Checks} self-checks passed" : "on (self-checks off)";
        return g;
    }

    private static Func<ConnectivitySource, IntVec3, CellConnection>? compute;
    private static AccessTools.FieldRef<SimplePathFinderDataSource<CellConnection>, NativeArray<CellConnection>>? dataRef;
    private static AccessTools.FieldRef<SimplePathFinderDataSource<CellConnection>, Map>? mapRef;

    private sealed class Stamps { public int[] cell = Array.Empty<int>(); public int gen; }
    private static readonly ConditionalWeakTable<ConnectivitySource, Stamps> stamps = new();

    public static void Apply(Harmony h)
    {
        var upd = AccessTools.Method(typeof(ConnectivitySource), nameof(ConnectivitySource.UpdateIncrementally));
        var comp = AccessTools.Method(typeof(ConnectivitySource), "ComputeCellConnectivity");
        var info = upd == null ? null : Harmony.GetPatchInfo(upd);
        var others = info == null ? new List<string>() : info.Owners.Where(x => !x.StartsWith("gabri.bigmappathing")).Distinct().ToList();
        if (upd == null || comp == null || others.Count > 0)
        {
            Aside = true;
            Log.Message("[BigMapPathing] Path-cost upkeep (connectivity) stands aside: " + (others.Count > 0 ? "patched by " + string.Join(", ", others) : "game code not found"));
            return;
        }
        compute = AccessTools.MethodDelegate<Func<ConnectivitySource, IntVec3, CellConnection>>(comp);
        dataRef = AccessTools.FieldRefAccess<SimplePathFinderDataSource<CellConnection>, NativeArray<CellConnection>>("data");
        mapRef = AccessTools.FieldRefAccess<SimplePathFinderDataSource<CellConnection>, Map>("map");
        h.Patch(upd, prefix: new HarmonyMethod(typeof(ConnectivityFast), nameof(Prefix)) { priority = Priority.Last },
            postfix: new HarmonyMethod(typeof(ConnectivityFast), nameof(Postfix)));
        // v0.89.1 (review): mods that patch later (at startup, after this constructor) are seen here
        watched = upd;
        LongEventHandler.ExecuteWhenFinished(CheckOthers);
        LateChecks.Add("path-cost upkeep (connectivity)", CheckOthers); // again at game start: mods with startup classes patch after loading
    }

    private static MethodBase? watched;
    private static void CheckOthers()
    {
        var later = watched == null ? null : Harmony.GetPatchInfo(watched)?.Owners.Where(x => !x.StartsWith("gabri.bigmappathing")).Distinct().ToList();
        if (later != null && later.Count > 0 && !Aside)
        {
            Aside = true;
            Log.Message("[BigMapPathing] Path-cost upkeep (connectivity) stands aside: patched by " + string.Join(", ", later));
        }
    }

    // A failed check is found on a worker thread; it is reported (and the speed-up switched off) from the main thread.
    private static volatile string? pendingTrip;
    public static void ReportTrip()
    {
        var r = pendingTrip;
        if (r != null) { pendingTrip = null; Guard.Trip(r); }
    }

    public struct CheckState { public List<(int idx, CellConnection v)>? ours; }

    // Runs on a worker thread (Parallel.ForEach over the path data sources); touches only this source's own data.
    public static bool Prefix(ConnectivitySource __instance, List<IntVec3> cellDeltas, ref bool __result, ref CheckState __state, bool __runOriginal)
    {
        __state = default;
        if (!__runOriginal || !S.fastConnectivity || Aside || mismatch || !Guard.Active || compute == null || dataRef == null || mapRef == null) return true;
        try
        {
            Map map = mapRef(__instance);
            var data = dataRef(__instance);
            if (map == null || cellDeltas.Count == 0) return true;
            int sx = map.Size.x, sz = map.Size.z, n = sx * sz;
            var st = stamps.GetValue(__instance, _ => new Stamps());
            if (st.cell.Length != n) { st.cell = new int[n]; st.gen = 0; }
            if (++st.gen == int.MaxValue) { Array.Clear(st.cell); st.gen = 1; }
            int gen = st.gen;
            bool check = Guard.Due();
            List<(int, CellConnection)>? ours = check ? new List<(int, CellConnection)>() : null;
            long cells = 0, skipped = 0;
            var cellIndices = map.cellIndices;
            for (int k = 0; k < cellDeltas.Count; k++)
            {
                IntVec3 d = cellDeltas[k];
                int x0 = Math.Max(d.x - 1, 0), x1 = Math.Min(d.x + 1, sx - 1);
                int z0 = Math.Max(d.z - 1, 0), z1 = Math.Min(d.z + 1, sz - 1);
                for (int z = z0; z <= z1; z++)
                    for (int x = x0; x <= x1; x++)
                    {
                        var c = new IntVec3(x, 0, z);
                        int idx = cellIndices.CellToIndex(c);
                        if (st.cell[idx] == gen) { skipped++; continue; }
                        st.cell[idx] = gen;
                        var v = compute(__instance, c);
                        if (check) ours!.Add((idx, v)); else data[idx] = v;
                        cells++;
                    }
            }
            System.Threading.Interlocked.Increment(ref Updates);
            System.Threading.Interlocked.Add(ref Cells, cells);
            System.Threading.Interlocked.Add(ref Skipped, skipped);
            if (check) { __state.ours = ours; return true; } // the game's own update runs too, then they're compared
            __result = false; // the game's update always returns false
            return false;
        }
        catch (System.Exception e) { __state = default; return Guard.Failed(e); } // v1.0.33 (K5): an error in our code switches it off; the game's code runs
    }

    public static void Postfix(ConnectivitySource __instance, CheckState __state)
    {
        if (__state.ours == null || dataRef == null) return;
        var data = dataRef(__instance);
        foreach (var (idx, v) in __state.ours)
            if (data[idx] != v) { mismatch = true; pendingTrip ??= $"cell index {idx}: game {data[idx]}, ours {v}"; return; }
    }
}
