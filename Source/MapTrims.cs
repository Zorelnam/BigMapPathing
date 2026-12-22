using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.8 map-system trims (all toggleable in settings):
///  - Plant sway: handed to the plant materials once per frame instead of on every tick (exact, v1.0.58).
///  - Ground weather (SteadyEnvironmentEffects): visits cells 1/k as often, with snow/sand/melt,
///    terrain heat, item deterioration, fire chances, rain on filth and game-condition effects scaled ×k
///    per visit so the average rates stay the same; deadlife dust keeps vanilla's visit rate (v0.35.4).
///  - Freezing (Odyssey FreezeManager): skips dry land cells that can't affect any water or ice.
///  - Fish shadows: visual only, run every 4th tick.
/// </summary>
public static class MapTrims
{
    // v1.0.33 (audit K13): each trim is hooked in only while it is on (UiHooks), so a switched-off trim costs nothing
    // and doesn't show up in other mods' compatibility checks. Installed by UiHooks.Sync with its own Harmony id.
    public static void ApplyWind(Harmony h)
    {
        windMap = AccessTools.FieldRefAccess<WindManager, Map>("map");
        swayHead = AccessTools.FieldRefAccess<WindManager, float>("plantSwayHead");
        plants = AccessTools.StaticFieldRefAccess<List<Material>>(AccessTools.Field(typeof(WindManager), "plantMaterials"));
        swayAll = Current.ProgramState != ProgramState.Entry; // switched on in a running game: its map sections were built unseen
        h.Patch(AccessTools.Method(typeof(LayerSubMesh), nameof(LayerSubMesh.FinalizeMesh)),
            postfix: new HarmonyMethod(typeof(MapTrims), nameof(FinalizeMesh_Postfix)));
        h.Patch(AccessTools.Method(typeof(Map), nameof(Map.MapUpdate)),
            postfix: new HarmonyMethod(typeof(MapTrims), nameof(MapUpdate_Postfix)));
        h.Patch(AccessTools.Method(typeof(WindManager), nameof(WindManager.WindManagerTick)), // last: it relies on the other two
            prefix: new HarmonyMethod(typeof(MapTrims), nameof(Wind_Prefix)) { priority = Priority.Last }, finalizer: new HarmonyMethod(typeof(MapTrims), nameof(Wind_Finalizer)) { priority = Priority.First });
    }

    public static void ApplyGround(Harmony h)
    {
        InitGround();
        h.Patch(AccessTools.Method(typeof(SteadyEnvironmentEffects), nameof(SteadyEnvironmentEffects.SteadyEnvironmentEffectsTick)),
            prefix: new HarmonyMethod(typeof(MapTrims), nameof(Steady_Prefix)),
            finalizer: new HarmonyMethod(typeof(MapTrims), nameof(Steady_Finalizer)));
        var snowM = AccessTools.Method(typeof(SnowGrid), nameof(SnowGrid.AddDepth));
        var sandM = AccessTools.Method(typeof(SandGrid), nameof(SandGrid.AddDepth));
        h.Patch(snowM, prefix: new HarmonyMethod(typeof(MapTrims), nameof(SnowAddDepth_Prefix)));
        h.Patch(sandM, prefix: new HarmonyMethod(typeof(MapTrims), nameof(SandAddDepth_Prefix)));
        snowAdd = AccessTools.MethodDelegate<Action<SnowGrid, IntVec3, float>>(snowM);
        sandAdd = AccessTools.MethodDelegate<Action<SandGrid, IntVec3, float>>(sandM);
        h.Patch(AccessTools.Method(typeof(GenTemperature), nameof(GenTemperature.PushHeat), new[] { typeof(IntVec3), typeof(Map), typeof(float) }),
            prefix: new HarmonyMethod(typeof(MapTrims), nameof(PushHeat_Prefix)));
        h.Patch(AccessTools.Method(typeof(SteadyEnvironmentEffects), "TryDoDeteriorate"),
            prefix: new HarmonyMethod(typeof(MapTrims), nameof(Deteriorate_Prefix)), postfix: new HarmonyMethod(typeof(MapTrims), nameof(Deteriorate_Postfix)));
        // fires, rain on filth, game conditions, deadlife dust
        fireOddsFound = false;
        h.Patch(AccessTools.Method(typeof(SteadyEnvironmentEffects), "DoCellSteadyEffects"), transpiler: new HarmonyMethod(typeof(MapTrims), nameof(FireOdds_Transpiler)));
        if (!fireOddsFound) // another build or another mod's rewrite: the old way, too few fires in things that burn easily
            h.Patch(AccessTools.Method(typeof(FireUtility), nameof(FireUtility.ChanceToStartFireIn)),
                postfix: new HarmonyMethod(typeof(MapTrims), nameof(FireChance_Postfix)));
        CopyPins.Require("ground weather", AccessTools.Method(typeof(GameConditionManager), nameof(GameConditionManager.DoSteadyEffects)));
        h.Patch(AccessTools.Method(typeof(GameConditionManager), nameof(GameConditionManager.DoSteadyEffects)),
            prefix: new HarmonyMethod(typeof(MapTrims), nameof(Conditions_Prefix)));
        h.Patch(AccessTools.Method(typeof(Filth), nameof(Filth.ThinFilth)),
            prefix: new HarmonyMethod(typeof(MapTrims), nameof(ThinFilth_Prefix)));
        h.Patch(AccessTools.Method(typeof(GasUtility), nameof(GasUtility.DoSteadyEffects)),
            prefix: new HarmonyMethod(typeof(MapTrims), nameof(Gas_Prefix)));
    }

    public static void ApplyFish(Harmony h) => h.Patch(AccessTools.Method(typeof(FishShadowComponent), nameof(FishShadowComponent.MapComponentTick)),
        prefix: new HarmonyMethod(typeof(MapTrims), nameof(Fish_Prefix)));

    public static void ApplyClippers(Harmony h) => h.Patch(AccessTools.Method(typeof(MapEdgeClipDrawer), nameof(MapEdgeClipDrawer.DrawClippers)),
        prefix: new HarmonyMethod(typeof(MapTrims), nameof(Clippers_Prefix)));

    public static void ApplyHaulables(Harmony h) => h.Patch(AccessTools.Method(typeof(ListerHaulables), nameof(ListerHaulables.ListerHaulablesTick)),
        prefix: new HarmonyMethod(typeof(MapTrims), nameof(Haulables_Prefix)));

    // v0.16.1: the dark "outside the map" planes only matter when the camera can see a map edge.
    // Measured at ~4.7 ms per frame in winter; on a 1000x1000 map the edge is almost never in view.
    public static long ClipperSkips;
    // v1.0.54: not hooked while another mod patches the map edge (ADR-0007). Beyond the Border draws its scenery there, skips
    // the edge itself when it isn't in view, and switches its scenery off when it finds anyone else's patch on this
    // method, once, at the first drawn frame. The late check runs before that.
    public static bool ClippersAside;
    public static void LateClippers()
    {
        if (ClippersAside) return;
        var others = LateChecks.Others(AccessTools.Method(typeof(MapEdgeClipDrawer), nameof(MapEdgeClipDrawer.DrawClippers)));
        if (others.Count == 0) return;
        ClippersAside = true;
        UiHooks.Sync(); // takes our hook out
        Log.Message("[BigMapPathing] Map-edge shading: left to the mod that draws the map edge (" + string.Join(", ", others) + ")");
    }
    public static bool Clippers_Prefix(Map map, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!BigMapPathingMod.Settings.skipEdgeClippers || map == null) return true;
        CellRect view = Find.CameraDriver.CurrentViewRect.ExpandedBy(3);
        if (view.minX <= 0 || view.minZ <= 0 || view.maxX >= map.Size.x - 1 || view.maxZ >= map.Size.z - 1) return true;
        ClipperSkips++;
        return false;
    }

    // v0.15: ListerHaulables' rolling "is this stored item in its best storage?" re-check, every N ticks.
    public static bool Haulables_Prefix(bool __runOriginal)
    {
        if (!__runOriginal) return false;
        int n = BigMapPathingMod.Settings.haulRecheckInterval;
        return n <= 1 || Find.TickManager.TicksGame % n == 0;
    }

    // ---------------- Plant sway (v1.0.58, ADR-0091: exact; replaced "recalculate the wind every N ticks") ----------------
    // On every tick the game works out the wind (cheap), then hands the plants' sway to every plant material there is: ~0.3 ms with
    // the few thousand of them plant mods bring, although only the last value before a frame is ever drawn. During the tick that loop
    // finds an empty list here. It runs once per frame instead, over the plant materials some map section was built with; every
    // 60th frame over all of them, for plants drawn another way (a tree being carried).
    private static AccessTools.FieldRef<WindManager, Map> windMap = null!;
    private static AccessTools.FieldRef<WindManager, float> swayHead = null!;
    private static AccessTools.FieldRef<List<Material>> plants = null!;
    private static readonly List<Material> none = new(), onMap = new();
    private static readonly HashSet<Material> seen = new(); // bugcheck: ok R1 the game keeps its materials for the whole session
    private static bool swayPending, swayAll;
    private static int swayFrames;
    private static float swayNow;

    public static void Wind_Prefix(out List<Material>? __state)
    {
        __state = plants();
        if (__state == none) __state = null; // two maps ticking at once (a multithreading mod): the first one puts the list back
        else plants() = none;
    }

    public static void Wind_Finalizer(WindManager __instance, List<Material>? __state)
    {
        if (__state == null) return;
        plants() = __state;
        if (Find.CurrentMap == windMap(__instance)) swayPending = true; // the game's own condition
    }

    // Once per rendered frame, before the engine reads the materials.
    public static void MapUpdate_Postfix(Map __instance)
    {
        if (!swayPending || Find.CurrentMap != __instance) return;
        swayPending = false;
        swayNow = swayHead(__instance.windManager);
        var list = swayAll || ++swayFrames % 60 == 0 ? plants() : onMap;
        for (int k = 0; k < list.Count; k++) list[k].SetFloat(ShaderPropertyIDs.SwayHead, swayNow);
    }

    // The game draws a part of the map mesh only after this ran for it.
    public static void FinalizeMesh_Postfix(LayerSubMesh __instance)
    {
        if (!UnityData.IsInMainThread) { swayAll = true; return; } // not seen in the game's code; then all of them, as before
        var m = __instance.material;
        if (m == null || !seen.Add(m) || !plants().Contains(m)) return;
        onMap.Add(m);
        m.SetFloat(ShaderPropertyIDs.SwayHead, swayNow);
    }

    public static string SwayStatus => plants == null ? "" : swayAll ? $" Now: all {plants().Count:N0} plant materials (switched on in a running game)." : $" Now: {onMap.Count:N0} of {plants().Count:N0} plant materials have been on a map.";

    // ---------------- Ground weather ----------------
    private static AccessTools.FieldRef<SteadyEnvironmentEffects, Map>? steadyMapRef;
    private static Action<SteadyEnvironmentEffects>? rollForRainFire;
    private static Action<SteadyEnvironmentEffects, Thing, bool, bool, TerrainDef>? tryDoDeteriorate;
    [ThreadStatic] private static int groundScale;      // >1 while a scaled steady-effects pass runs
    [ThreadStatic] private static bool inDeteriorateRepeat;

    public static void InitGround()
    {
        steadyMapRef = AccessTools.FieldRefAccess<SteadyEnvironmentEffects, Map>("map");
        rollForRainFire = AccessTools.MethodDelegate<Action<SteadyEnvironmentEffects>>(AccessTools.Method(typeof(SteadyEnvironmentEffects), "RollForRainFire"));
        tryDoDeteriorate = AccessTools.MethodDelegate<Action<SteadyEnvironmentEffects, Thing, bool, bool, TerrainDef>>(AccessTools.Method(typeof(SteadyEnvironmentEffects), "TryDoDeteriorate"));
    }

    public static bool Steady_Prefix(SteadyEnvironmentEffects __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false; // another mod already replaced this call
        int k = BigMapPathingMod.Settings.groundWeatherFactor;
        if (k <= 1 || steadyMapRef == null) return true;
        Map map = steadyMapRef(__instance);
        int now = Find.TickManager.TicksGame;
        GasSweep(map); // v0.35.4: deadlife dust keeps vanilla's visit rate (see GasSweep)
        if ((now + map.uniqueID) % k == 0)
        {
            groundScale = k;   // this pass covers k ticks' worth of cells' time: scale effects ×k
            return true;
        }
        // Skipped pass: keep the rain-fire roll on its exact schedule (vanilla: every 97 ticks, 2%).
        if ((float)now % 97f == 0f && Rand.Chance(0.02f)) rollForRainFire!(__instance);
        return false;
    }

    public static Exception? Steady_Finalizer(Exception? __exception)
    {
        groundScale = 0;
        inDeteriorateRepeat = false;
        return __exception;
    }

    // ---- v0.35.4: the other per-visit effects of a cell visit ----
    // A scaled pass visits each cell k times less often, so every per-visit chance must be k times as
    // likely. Before v0.35.4 only snow, sand, terrain heat and deterioration were scaled; these were not:
    //  - fires from very hot rooms and from igniting terrain (a chance per visit),
    //  - rain washing filth (a chance per visit),
    //  - game-condition cell effects (toxic fallout: plants dying, corpses rotting),
    //  - deadlife dust raising corpses (happens on a visit while the dust is there, so it needs
    //    vanilla's visit rate, not a bigger effect: it gets its own full-rate sweep below).
    [ThreadStatic] private static bool inConditionRepeat, inFilthRepeat, inGasSweep;
    private sealed class GasCursor { public int index; }
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Map, GasCursor> gasCursors = new();

    // v1.0.50: a fire needs two rolls: an outer one (3% next to igniting terrain, up to 70% in a very hot room) and the
    // cell's flammability. Only the outer one has room for k: flammability is often 1 already, and scaling that did nothing.
    private static bool fireOddsFound;
    public static float FireOdds(float chance) => groundScale > 1 ? chance * groundScale : chance;

    public static IEnumerable<CodeInstruction> FireOdds_Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        bool Is(CodeInstruction c, float v) => c.opcode == System.Reflection.Emit.OpCodes.Ldc_R4 && c.operand is float f && f == v;
        fireOddsFound = code.Count(c => Is(c, 0.7f)) == 1 && code.Count(c => Is(c, 0.03f)) == 1;
        foreach (var c in code)
        {
            yield return c;
            if (fireOddsFound && (Is(c, 0.7f) || Is(c, 0.03f))) yield return new CodeInstruction(System.Reflection.Emit.OpCodes.Call, AccessTools.Method(typeof(MapTrims), nameof(FireOdds)));
        }
    }

    public static void FireChance_Postfix(ref float __result)
    {
        if (groundScale > 1 && __result > 0f) __result = Mathf.Min(1f, __result * groundScale);
    }

    // The map's condition manager passes each visit on to its parent (the world's manager), which is the
    // same patched method. v0.36.1: the outermost call runs the whole chain k times and skips the original;
    // nested calls (the k runs and their parent calls) run once each. Before, the world-level conditions
    // ran 7 times per visit instead of 4 (found by the rate log).
    public static bool Conditions_Prefix(GameConditionManager __instance, IntVec3 c, Map map, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (groundScale <= 1 || inConditionRepeat) return true;
        inConditionRepeat = true;
        try { for (int i = 0; i < groundScale; i++) __instance.DoSteadyEffects(c, map); }
        finally { inConditionRepeat = false; }
        return false;
    }

    public static bool ThinFilth_Prefix(Filth __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (groundScale <= 1 || inFilthRepeat) return true;
        inFilthRepeat = true;
        try { for (int i = 0; i < groundScale && !__instance.Destroyed; i++) __instance.ThinFilth(); }
        finally { inFilthRepeat = false; }
        return false;
    }

    // Inside a scaled pass the gas effects are left to GasSweep, which runs at vanilla's rate.
    public static bool Gas_Prefix(bool __runOriginal) => __runOriginal && (groundScale <= 1 || inGasSweep);

    private static void GasSweep(Map map)
    {
        if (!ModsConfig.AnomalyActive || map.gasGrid == null || !map.gasGrid.CalculateGasEffects) return;
        var cur = gasCursors.GetValue(map, _ => new GasCursor());
        int area = map.Area;
        int num = Mathf.CeilToInt(area * 0.0006f);
        inGasSweep = true;
        try
        {
            for (int i = 0; i < num; i++)
            {
                if (cur.index >= area) cur.index = 0;
                GasUtility.DoSteadyEffects(map.cellsInRandomOrder.Get(cur.index), map);
                cur.index++;
            }
        }
        finally { inGasSweep = false; }
    }

    // Snow and sand: fall, melt and radial melt all go through AddDepth.
    // v0.16: apply the k ticks' worth as k vanilla-sized steps instead of one k-times-bigger step.
    // SnowGrid only redraws a map section for a change bigger than 0.15 (otherwise with a 1.25%
    // chance); one big step crossed that every time and made winter redraw the map ~20x as often.
    [ThreadStatic] private static bool inDepthRepeat;
    public static Action<SnowGrid, IntVec3, float>? snowAdd;
    public static Action<SandGrid, IntVec3, float>? sandAdd;

    public static bool SnowAddDepth_Prefix(SnowGrid __instance, IntVec3 c, float depthToAdd, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (groundScale <= 1 || inDepthRepeat || snowAdd == null) return true;
        inDepthRepeat = true;
        try { for (int i = 0; i < groundScale; i++) snowAdd(__instance, c, depthToAdd); }
        finally { inDepthRepeat = false; }
        return false;
    }

    public static bool SandAddDepth_Prefix(SandGrid __instance, IntVec3 c, float depthToAdd, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (groundScale <= 1 || inDepthRepeat || sandAdd == null) return true;
        inDepthRepeat = true;
        try { for (int i = 0; i < groundScale; i++) sandAdd(__instance, c, depthToAdd); }
        finally { inDepthRepeat = false; }
        return false;
    }

    // Terrain heat (vanilla pushes heatPerTick × visit interval per visit).
    public static void PushHeat_Prefix(ref float energy)
    {
        if (groundScale > 1) energy *= groundScale;
    }

    // Deterioration is a per-visit chance: roll it k times (k-1 here, then the original). For a corpse the game's method
    // calls itself for each worn item, so the flag stays set through the original's run too (cleared in the postfix, or by
    // Steady_Finalizer after an error). Before v1.0.46 it was cleared first and clothes on corpses got 2k-1 rolls.
    public static bool Deteriorate_Prefix(SteadyEnvironmentEffects __instance, Thing t, bool roofed, bool roomUsesOutdoorTemperature, TerrainDef terrain, bool __runOriginal, out bool __state)
    {
        __state = false;
        if (!__runOriginal) return false; // another mod already replaced this call
        if (groundScale <= 1 || inDeteriorateRepeat || tryDoDeteriorate == null) return true;
        inDeteriorateRepeat = __state = true;
        for (int i = 1; i < groundScale && !t.Destroyed; i++) tryDoDeteriorate(__instance, t, roofed, roomUsesOutdoorTemperature, terrain);
        return !t.Destroyed;
    }

    public static void Deteriorate_Postfix(bool __state)
    {
        if (__state) inDeteriorateRepeat = false;
    }

    // ---------------- Freezing ----------------
    private static AccessTools.FieldRef<FreezeManager, Map>? freezeMapRef;
    // v0.35.3: keyed by the Map object (map numbers repeat between saves) with an unsigned age check
    // (loading an older save moves the clock backwards). The last map is remembered for the hot path.
    private sealed class TempTerrainState { public bool valid; public int tick; public bool any; }
    private static readonly ConditionalWeakTable<Map, TempTerrainState> anyTempTerrain = new();
    private static Map? lastTempMap;
    internal static void ForgetMap(Map map) { if (ReferenceEquals(lastTempMap, map)) { lastTempMap = null; lastTempState = null; } } // v1.0.23 (B10)
    private static TempTerrainState? lastTempState;

    public static void InitFreeze()
    {
        freezeMapRef = AccessTools.FieldRefAccess<FreezeManager, Map>("map");
    }

    /// <summary>v1.0.23 (audit B17): new ice on a map whose "no temp terrain" answer is remembered for 2,500 ticks
    /// makes it "some" at once (called from the terrain-change postfix).</summary>
    internal static void NoteIce(Map map)
    {
        if (anyTempTerrain.TryGetValue(map, out var e) && e.valid) e.any = true;
    }

    private static bool MapHasTempTerrain(Map map)
    {
        int now = Find.TickManager.TicksGame;
        TempTerrainState e;
        if (ReferenceEquals(map, lastTempMap) && lastTempState != null) e = lastTempState;
        else { e = anyTempTerrain.GetValue(map, _ => new TempTerrainState()); lastTempMap = map; lastTempState = e; }
        if (e.valid && (uint)(now - e.tick) < 2500u) return e.any;
        bool any = false;
        var tg = map.terrainGrid;
        int n = map.cellIndices.NumGridCells;
        for (int i = 0; i < n; i++)
        {
            if (tg.TempTerrainAt(i) != null) { any = true; break; }
        }
        e.valid = true; e.tick = now; e.any = any;
        return any;
    }

    // Vanilla checks temperature and room for every visited cell. Freezing needs water; melting
    // needs ice within 2.9 cells. Dry land with no temp terrain nearby can never do either.
    public static bool Freeze_Prefix(FreezeManager __instance, IntVec3 c, bool __runOriginal)
    {
        if (!__runOriginal) return false; // another mod already replaced this call
        if (FastIce.InSweep || !BigMapPathingMod.Settings.freezeWaterOnly || freezeMapRef == null) return true;
        Map map = freezeMapRef(__instance);
        if (map == null) return true;
        var terrain = c.GetTerrain(map);
        if (terrain.IsWater || terrain.canFreeze) return true; // v0.80: the game freezes by canFreeze (FreezeManager.CanEverFreeze), not by IsWater
        var tg = map.terrainGrid;
        if (tg.TempTerrainAt(c) != null) return true;
        if (!MapHasTempTerrain(map)) return false;
        for (int dx = -3; dx <= 3; dx++)
        for (int dz = -3; dz <= 3; dz++)
        {
            var o = new IntVec3(c.x + dx, 0, c.z + dz);
            if (o.InBounds(map) && tg.TempTerrainAt(o) != null) return true;
        }
        return false;
    }

    // ---------------- Fish shadows ----------------
    public static bool Fish_Prefix(bool __runOriginal)
    {
        if (!__runOriginal) return false; // another mod already replaced this call
        // A quarter of the ticks, picked by a mixed tick number. "Every 4th tick" lined up with the lakes' own intervals
        // (450 ticks for a small one): half the lakes never got a shadow, the rest got twice the share (fixed v1.0.47).
        return !BigMapPathingMod.Settings.fewerFishShadows || (uint)Find.TickManager.TicksGame * 2654435761u >> 30 == 0;
    }
}
