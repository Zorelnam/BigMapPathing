using System.Linq.Expressions;
using System.Linq;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.11 ice (Odyssey freezing/melting).
/// TempTerrainManager.Tick visits Area x 0.0006 cells per tick (600 on 1000x1000) in random order and
/// checks temperature and room for each, although only water and cells near ice can ever change.
/// This keeps a bitset of candidate cells (water, freezable terrain, ice, and cells whose 7x7
/// surroundings had ice on the last pass) and visits only those, in vanilla's order. The candidate
/// set is rebuilt in the background, a full pass every ~1000 ticks at any map size (v1.0.58, ADR-0091: 1024 cells per tick was
/// meant for 1000x1000 and cost more than the game's own code on small maps); ice can only form on water or freezable
/// ground, which are always candidates, and terrain that changes joins at once.
/// The scheduled removal of temporary terrain runs exactly as vanilla.
/// </summary>
public static class FastIce
{
    private const int Block = 8;

    private sealed class State
    {
        public GasScan scan = null!;
        public List<IntVec3> list = null!;
        public ulong[] next = null!;
        public bool[] iceBlocks = null!, nextIceBlocks = null!;
        public int bw, bh, cursor;
        public bool built;
    }

    private static readonly ConditionalWeakTable<TempTerrainManager, State> states = new();
    private static AccessTools.FieldRef<TempTerrainManager, Map> mapRef = null!;
    private static AccessTools.FieldRef<TempTerrainManager, FreezeManager> freezeRef = null!;
    private static AccessTools.FieldRef<TempTerrainManager, int> cycleRef = null!;
    private static FieldInfo queueField = null!;
    private static MethodInfo? tryPeek, dequeue, countGetter;
    private static FieldInfo? cellField;
    [ThreadStatic] public static bool InSweep;
    public static long Ticks, Visits, WarmSkips;

    public static void Init()
    {
        mapRef = AccessTools.FieldRefAccess<TempTerrainManager, Map>("map");
        freezeRef = AccessTools.FieldRefAccess<TempTerrainManager, FreezeManager>("freezeManager");
        cycleRef = AccessTools.FieldRefAccess<TempTerrainManager, int>("cycleIndex");
        queueField = AccessTools.Field(typeof(TempTerrainManager), "terrainToRemove");
        Type qt = queueField.FieldType;
        tryPeek = qt.GetMethod("TryPeek");
        dequeue = qt.GetMethod("Dequeue", Type.EmptyTypes);
        countGetter = qt.GetProperty("Count")!.GetGetMethod();
        Type elem = qt.GetGenericArguments()[0];
        cellField = elem.GetField("cell", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (tryPeek == null || dequeue == null || countGetter == null || cellField == null)
            throw new Exception("TempTerrainManager.terrainToRemove queue members not found");
        drain = BuildDrain(qt, elem);
    }

    // v0.75: compiled once instead of four reflection calls (with boxing) every tick.
    // while (q.Count > 0 && q.Peek().tick <= now) grid.RemoveTempTerrain(q.Dequeue().cell, ...defaults)
    private static Action<TempTerrainManager, TerrainGrid, int>? drain;

    private static Action<TempTerrainManager, TerrainGrid, int> BuildDrain(Type qt, Type elem)
    {
        var peek = qt.GetMethod("Peek", Type.EmptyTypes) ?? throw new Exception("queue Peek not found");
        var tickField = elem.GetField("tick", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) ?? throw new Exception("tick field not found");
        var remove = typeof(TerrainGrid).GetMethods().FirstOrDefault(m => m.Name == nameof(TerrainGrid.RemoveTempTerrain) && m.GetParameters().Length >= 1 && m.GetParameters()[0].ParameterType == typeof(IntVec3)
                         && m.GetParameters().Skip(1).All(x => x.HasDefaultValue)) ?? throw new Exception("RemoveTempTerrain not found");
        var tm = Expression.Parameter(typeof(TempTerrainManager), "tm");
        var grid = Expression.Parameter(typeof(TerrainGrid), "grid");
        var now = Expression.Parameter(typeof(int), "now");
        var q = Expression.Variable(qt, "q");
        var brk = Expression.Label("done");
        var args = new List<Expression> { Expression.Field(Expression.Call(q, dequeue!), cellField!) };
        foreach (var p in remove.GetParameters().Skip(1)) args.Add(Expression.Constant(p.DefaultValue, p.ParameterType));
        var body = Expression.Block(new[] { q },
            Expression.Assign(q, Expression.Field(tm, queueField)),
            Expression.Loop(
                Expression.IfThenElse(
                    Expression.AndAlso(Expression.GreaterThan(Expression.Property(q, "Count"), Expression.Constant(0)),
                        Expression.LessThanOrEqual(Expression.Field(Expression.Call(q, peek), tickField), now)),
                    Expression.Call(grid, remove, args),
                    Expression.Break(brk)),
                brk));
        return Expression.Lambda<Action<TempTerrainManager, TerrainGrid, int>>(body, tm, grid, now).Compile();
    }

    public static bool Tick_Prefix(TempTerrainManager __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!BigMapPathingMod.Settings.freezeWaterOnly || Rewrites.Ice || !SelfChecks.Ice.Active) return true;
        try
        {
            var tm = __instance;
            Map map = mapRef(tm);
            if (map == null) return true;
            int area = map.Area;
            int num = Mathf.CeilToInt(area * 0.0006f);
            int cycle = cycleRef(tm);
            FreezeManager? fm = ModsConfig.OdysseyActive ? freezeRef(tm) : null;
            if (fm == null)
            {
                // Vanilla's per-cell step does nothing without Odyssey: advance the cycle like it does. v0.82: and don't build
                // or keep a candidate set that nothing uses (it cost two full-map passes per map and 1024 cells every tick).
                for (int i = 0; i < num; i++) { if (cycle >= area) cycle = 0; cycle++; }
                cycleRef(tm) = cycle;
                drain!(tm, map.terrainGrid, Find.TickManager.TicksGame);
                return false;
            }
            List<IntVec3> list = map.cellsInRandomOrder.GetAll();
            if (list.Count != area) return true;
            var st = Ensure(tm, map, list);
            Ticks++;
            {
                // Water only freezes at -7 C or colder. When it's clearly warmer outdoors, water cells with no ice
                // near them that are warm themselves can't change, so they're skipped (cells with or near ice still
                // melt as usual).
                bool warm = map.mapTemperature.OutdoorTemp > -2f;
                var tg = map.terrainGrid;
                int w = map.Size.x, h = map.Size.z;
                InSweep = true;
                try
                {
                    st.scan.Sweep(ref cycle, num, r =>
                    {
                        IntVec3 c = st.list[r];
                        // v0.35.4: check the cell's own temperature too (water in a cold room can freeze while it's warm outside).
                        if (warm && tg.TempTerrainAt(c) == null && !NearIce(st, c, w, h) && c.GetTemperature(map) > -2f) { WarmSkips++; return; }
                        fm.DoCellSteadyEffects(c);
                        Visits++;
                    });
                }
                finally { InSweep = false; }
            }
            cycleRef(tm) = cycle;

            Rebuild(st, map, area / 1000 + 1);

            // "Temporary Terrain Removal", exactly as vanilla.
            drain!(tm, map.terrainGrid, Find.TickManager.TicksGame); // the game's own loop: remove every queued ice whose time has come
            return false;
        }
        catch (System.Exception e) { InSweep = false; SelfChecks.Ice.Failed(e); throw; } // v1.0.33 (K5): half updated: report it once, never run the game's code on top
    }

    /// <summary>Paranoid mode: water/freezable/ice cells, and how many are missing from the candidate set.</summary>
    /// <param name="permanentOnly">Only water and freezable ground; temporary ice that formed since the last
    /// rebuild pass joins the set on the next pass (a few hundred ticks), so it isn't counted as missing.</param>
    public static (int cells, int missing, bool built) Coverage(Map map, bool permanentOnly = false)
    {
        var tm = map.tempTerrain;
        if (tm == null || !states.TryGetValue(tm, out var st) || !st.built) return (0, 0, false);
        int n = 0, missing = 0;
        var ci = map.cellIndices;
        for (int i = 0; i < st.scan.Area; i++)
        {
            IntVec3 c = ci.IndexToCell(i);
            TerrainDef t = c.GetTerrain(map);
            if (!(t.IsWater || t.canFreeze || (!permanentOnly && map.terrainGrid.TempTerrainAt(c) != null))) continue;
            n++;
            int r = st.scan.Rank[i];
            if ((st.scan.Bits[r >> 6] & (1UL << (r & 63))) == 0) missing++;
        }
        return (n, missing, true);
    }

    private static State Ensure(TempTerrainManager tm, Map map, List<IntVec3> list)
    {
        if (states.TryGetValue(tm, out var s) && ReferenceEquals(s.list, list) && s.scan.Area == list.Count) return s;
        int w = map.Size.x;
        s = new State
        {
            list = list,
            scan = new GasScan(CellRanks.For(list, w)),
            bw = (map.Size.x + Block - 1) / Block,
            bh = (map.Size.z + Block - 1) / Block,
        };
        s.next = new ulong[s.scan.Bits.Length];
        s.iceBlocks = new bool[s.bw * s.bh];
        s.nextIceBlocks = new bool[s.bw * s.bh];
        // One full pass up front finds the ice; v1.0.23 (audit B15): the cells near it are then marked straight from
        // the ice blocks instead of by a second full-map pass (same set: every cell within 3 of an ice block).
        Rebuild(s, map, list.Count);
        int mw = map.Size.x, mh = map.Size.z;
        for (int bz = 0; bz < s.bh; bz++)
            for (int bx = 0; bx < s.bw; bx++)
            {
                if (!s.iceBlocks[bz * s.bw + bx]) continue;
                int x0 = Math.Max(0, bx * Block - 3), x1 = Math.Min(mw - 1, bx * Block + Block - 1 + 3);
                int z0 = Math.Max(0, bz * Block - 3), z1 = Math.Min(mh - 1, bz * Block + Block - 1 + 3);
                for (int z = z0; z <= z1; z++)
                    for (int x = x0; x <= x1; x++)
                    { int r = s.scan.Rank[z * mw + x]; s.scan.Bits[r >> 6] |= 1UL << (r & 63); }
            }
        states.AddOrUpdate(tm, s);
        return s;
    }

    private static void Rebuild(State s, Map map, int budget)
    {
        int area = s.scan.Area, w = map.Size.x, h = map.Size.z;
        var tg = map.terrainGrid;
        var ci = map.cellIndices;
        while (budget-- > 0)
        {
            int i = s.cursor;
            IntVec3 c = ci.IndexToCell(i);
            bool ice = tg.TempTerrainAt(c) != null;
            if (ice) s.nextIceBlocks[(c.z / Block) * s.bw + c.x / Block] = true;
            bool cand = ice;
            if (!cand)
            {
                TerrainDef t = c.GetTerrain(map);
                cand = t.IsWater || t.canFreeze || NearIce(s, c, w, h);
            }
            if (cand) { int r = s.scan.Rank[i]; s.next[r >> 6] |= 1UL << (r & 63); }
            if (++s.cursor >= area)
            {
                s.cursor = 0;
                Array.Copy(s.next, s.scan.Bits, s.next.Length);
                Array.Clear(s.next);
                (s.iceBlocks, s.nextIceBlocks) = (s.nextIceBlocks, s.iceBlocks);
                Array.Clear(s.nextIceBlocks);
                s.built = true;
            }
        }
    }

    private static AccessTools.FieldRef<TerrainGrid, Map>? terrainMapRef;
    public static long TerrainMarks;

    /// <summary>v1.0.23 (audit B1): postfix on TerrainGrid.DoTerrainChangedEffects (every terrain, temp-terrain and
    /// foundation change goes through it). New ice marks its 8x8 block and every cell within 3 of that block at once,
    /// instead of up to ~3 background passes later (vanilla visits each cell every ~1,670 ticks; the stale set could
    /// skip a dry neighbour's melt roll for ~2,900). New water or freezable ground joins the set at once too. Ice that
    /// melts can stay lazy: an extra candidate only costs a visit.</summary>
    public static void TerrainChanged_Postfix(TerrainGrid __instance, IntVec3 c)
    {
        if (!BigMapPathingMod.Settings.freezeWaterOnly) return;
        terrainMapRef ??= AccessTools.FieldRefAccess<TerrainGrid, Map>("map");
        Map map = terrainMapRef(__instance);
        if (map == null || !c.InBounds(map)) return;
        if (__instance.TempTerrainAt(c) != null) MapTrims.NoteIce(map); // the fallback path's "any ice on the map?" memo
        var tm = map.tempTerrain;
        if (tm == null || !states.TryGetValue(tm, out var s)) return;
        int w = map.Size.x, h = map.Size.z;
        if (__instance.TempTerrainAt(c) != null)
        {
            int bx = c.x / Block, bz = c.z / Block;
            s.iceBlocks[bz * s.bw + bx] = true;
            s.nextIceBlocks[bz * s.bw + bx] = true;
            int x0 = Math.Max(0, bx * Block - 3), x1 = Math.Min(w - 1, bx * Block + Block - 1 + 3);
            int z0 = Math.Max(0, bz * Block - 3), z1 = Math.Min(h - 1, bz * Block + Block - 1 + 3);
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                    MarkBoth(s, z * w + x);
            TerrainMarks++;
            return;
        }
        TerrainDef t = c.GetTerrain(map);
        if (t.IsWater || t.canFreeze) { MarkBoth(s, c.z * w + c.x); TerrainMarks++; }
    }

    private static void MarkBoth(State s, int cellIndex)
    {
        int r = s.scan.Rank[cellIndex];
        s.scan.Bits[r >> 6] |= 1UL << (r & 63);
        s.next[r >> 6] |= 1UL << (r & 63);
    }

    private static bool NearIce(State s, IntVec3 c, int w, int h)
    {
        int x0 = Math.Max(0, c.x - 3) / Block, x1 = Math.Min(w - 1, c.x + 3) / Block;
        int z0 = Math.Max(0, c.z - 3) / Block, z1 = Math.Min(h - 1, c.z + 3) / Block;
        for (int bz = z0; bz <= z1; bz++)
            for (int bx = x0; bx <= x1; bx++)
                if (s.iceBlocks[bz * s.bw + bx]) return true;
        return false;
    }
}
