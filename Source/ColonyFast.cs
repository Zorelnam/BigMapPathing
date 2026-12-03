using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace BigMapPathing;

/// <summary>
/// v0.12 colony-scale optimizations:
/// region move skip, per-cell change tracking with beauty and storage-cell caches,
/// situational mood thought lookup, and validity-before-reachability in map-wide work searches.
/// </summary>
public static class ColonyFast
{
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    public static long RegionMovesSkipped, BeautyHits, BeautyMisses, StoreHits, WorkPrechecksRejected;

    public static void Apply(Harmony h, Action<string, Action> tryPatch)
    {
        tryPatch("Thing.Position (region move skip)", () =>
        {
            positionRef = AccessTools.FieldRefAccess<Thing, IntVec3>("positionInt");
            dirtyMesh = AccessTools.MethodDelegate<Action<Thing, Map>>(AccessTools.Method(typeof(Thing), "DirtyMapMesh", new[] { typeof(Map) }));
            h.Patch(AccessTools.PropertySetter(typeof(Thing), nameof(Thing.Position)),
                prefix: new HarmonyMethod(typeof(ColonyFast), nameof(Position_Prefix)));
        });
        tryPatch("Cell change tracking", () =>
        {
            thingGridMap = AccessTools.FieldRefAccess<ThingGrid, Map>("map");
            terrainGridMap = AccessTools.FieldRefAccess<TerrainGrid, Map>("map");
            roofGridMap = AccessTools.FieldRefAccess<RoofGrid, Map>("map");
            updaterMap = AccessTools.FieldRefAccess<RegionAndRoomUpdater, Map>("map");
            h.Patch(AccessTools.Method(typeof(ThingGrid), "RegisterInCell"), postfix: new HarmonyMethod(typeof(ColonyFast), nameof(GridCell_Postfix)));
            h.Patch(AccessTools.Method(typeof(ThingGrid), "DeregisterInCell"), postfix: new HarmonyMethod(typeof(ColonyFast), nameof(GridCell_Postfix)));
            h.Patch(AccessTools.Method(typeof(Thing), nameof(Thing.SplitOff)), postfix: new HarmonyMethod(typeof(ColonyFast), nameof(StackChange_Postfix)));
            h.Patch(AccessTools.Method(typeof(Thing), nameof(Thing.TryAbsorbStack)), postfix: new HarmonyMethod(typeof(ColonyFast), nameof(StackChange_Postfix)));
            h.Patch(AccessTools.Method(typeof(TerrainGrid), "DoTerrainChangedEffects"), postfix: new HarmonyMethod(typeof(ColonyFast), nameof(Terrain_Postfix)));
            h.Patch(AccessTools.Method(typeof(RoofGrid), nameof(RoofGrid.SetRoof)), postfix: new HarmonyMethod(typeof(ColonyFast), nameof(Roof_Postfix)));
            h.Patch(AccessTools.Method(typeof(RegionAndRoomUpdater), nameof(RegionAndRoomUpdater.TryRebuildDirtyRegionsAndRooms)), prefix: new HarmonyMethod(typeof(ColonyFast), nameof(Rooms_Prefix)));
        });
        tryPatch("BeautyUtility.AverageBeautyPerceptible (beauty cache)", () =>
            h.Patch(AccessTools.Method(typeof(BeautyUtility), nameof(BeautyUtility.AverageBeautyPerceptible)),
                prefix: new HarmonyMethod(typeof(ColonyFast), nameof(Beauty_Prefix))));
        tryPatch("StoreUtility.NoStorageBlockersIn (full storage cells)", () =>
        {
            var m = AccessTools.Method(typeof(StoreUtility), "NoStorageBlockersIn");
            noStorageBlockersIn = AccessTools.MethodDelegate<Func<IntVec3, Map, Thing, bool>>(m);
            h.Patch(m,
                prefix: new HarmonyMethod(typeof(ColonyFast), nameof(Store_Prefix)),
                postfix: new HarmonyMethod(typeof(ColonyFast), nameof(Store_Postfix)));
        });
        tryPatch("SituationalThoughtHandler.UpdateAllMoodThoughts (mood lookup)", () =>
        {
            thoughtsDirtyRef = AccessTools.FieldRefAccess<SituationalThoughtHandler, bool>("thoughtsDirty");
            cachedThoughtsRef = AccessTools.FieldRefAccess<SituationalThoughtHandler, List<Thought_Situational>>("cachedThoughts");
            tryCreate = AccessTools.MethodDelegate<Func<SituationalThoughtHandler, ThoughtDef, Thought_Situational>>(AccessTools.Method(typeof(SituationalThoughtHandler), "TryCreateThought"));
            h.Patch(AccessTools.Method(typeof(SituationalThoughtHandler), "UpdateAllMoodThoughts"),
                prefix: new HarmonyMethod(typeof(ColonyFast), nameof(Mood_Prefix)));
        });
        tryPatch("GenClosest global searches (validity before reachability)", () =>
        {
            int n = 0;
            foreach (Type nested in typeof(GenClosest).GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public))
                foreach (MethodInfo m in nested.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly))
                    if (m.Name.Contains("ClosestThingReachable>g__GlobalValidator"))
                    {
                        gvValidator = nested.GetField("validator", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                                      ?? throw new Exception("validator field not found");
                        h.Patch(m, prefix: new HarmonyMethod(typeof(ColonyFast), nameof(GlobalValidator_Prefix)));
                        n++;
                    }
            foreach (MethodInfo m in typeof(GenClosest).GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                if (m.Name.Contains("ClosestThing_Global_Reachable>g__ValidateThing"))
                {
                    var ps = m.GetParameters();
                    Type closure = ps[ps.Length - 1].ParameterType.IsByRef ? ps[ps.Length - 1].ParameterType.GetElementType()! : ps[ps.Length - 1].ParameterType;
                    vtValidator = closure.GetField("validator", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                                  ?? throw new Exception("validator field not found");
                    vtClosureIndex = ps.Length - 1;
                    h.Patch(m, prefix: new HarmonyMethod(typeof(ColonyFast), nameof(ValidateThing_Prefix)));
                    n++;
                }
            if (n < 2) throw new Exception($"found {n} of 2 local functions");
        });
    }

    // ================= Region move skip =================
    private static AccessTools.FieldRef<Thing, IntVec3> positionRef = null!;
    private static Action<Thing, Map> dirtyMesh = null!;
    private static readonly List<Region> oldRegions = new(), newRegions = new();

    /// <summary>
    /// Vanilla Thing.Position setter, but for a moving pawn it doesn't take the pawn out of every
    /// region list and put it back when it stays in the same regions (most steps). Same final
    /// membership; only the pawn's position inside a region's list stays put instead of moving to the end.
    /// </summary>
    public static bool Position_Prefix(Thing __instance, IntVec3 value, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        var t = __instance;
        if (!S.fastRegionMoves || t is not Pawn || !t.Spawned || value == t.Position || t.def.AffectsRegions) return true;
        Map map = t.Map;
        bool listable = ListerThings.EverListable(t.def, ListerThingsUse.Region);
        dirtyMesh(t, map);
        if (listable) RegionListersUpdater.GetTouchableRegions(t, map, oldRegions, allowAdjacentEvenIfCantTouch: true);
        map.thingGrid.Deregister(t);
        map.coverGrid.DeRegister(t);
        positionRef(t) = value;
        map.thingGrid.Register(t);
        map.coverGrid.Register(t);
        map.gasGrid.Notify_ThingSpawned(t);
        if (listable)
        {
            RegionListersUpdater.GetTouchableRegions(t, map, newRegions);
            for (int i = 0; i < oldRegions.Count; i++)
            {
                Region r = oldRegions[i];
                if (newRegions.Contains(r)) continue;
                var lt = r.ListerThings;
                if (lt.Contains(t)) lt.Remove(t);
            }
            bool same = true;
            for (int i = 0; i < newRegions.Count; i++)
            {
                var lt = newRegions[i].ListerThings;
                if (!lt.Contains(t)) { lt.Add(t); same = false; }
            }
            if (same) RegionMovesSkipped++;
            oldRegions.Clear(); newRegions.Clear();
        }
        dirtyMesh(t, map);
        if (t.def.AffectsReachability) map.reachability.ClearCache();
        if (listable && Verify.Sample()) CheckRegions(t, map);
        return false;
    }

    // Paranoid mode: after a move the pawn must be listed in exactly the regions vanilla would list it in.
    private static readonly List<Region> checkTouch = new(), checkNear = new();
    private static void CheckRegions(Thing t, Map map)
    {
        RegionListersUpdater.GetTouchableRegions(t, map, checkTouch);
        RegionListersUpdater.GetTouchableRegions(t, map, checkNear, allowAdjacentEvenIfCantTouch: true);
        string? problem = null;
        foreach (Region r in checkTouch)
            if (!r.ListerThings.Contains(t)) { problem = $"missing from region {r.id}"; break; }
        if (problem == null)
            foreach (Region r in checkNear)
                if (!checkTouch.Contains(r) && r.ListerThings.Contains(t)) { problem = $"still listed in region {r.id}"; break; }
        checkTouch.Clear(); checkNear.Clear();
        if (problem != null) Verify.Bad("region move skip", $"{t} at {t.Position}: {problem}");
        else Verify.Ok("region move skip");
    }

    // ================= Cell change tracking =================
    private sealed class Cells
    {
        public int counter = 1, global;
        public int[] stamp = null!;
        public float[] beauty = null!; public int[] beautyAt = null!, beautyTick = null!;
        public byte[] store = null!; public int[] storeAt = null!, storeTick = null!; // store: 1 = blocked for every item, 2 = not
    }

    private static readonly ConditionalWeakTable<Map, Cells> cellsByMap = new();
    private static AccessTools.FieldRef<ThingGrid, Map> thingGridMap = null!;
    private static AccessTools.FieldRef<TerrainGrid, Map> terrainGridMap = null!;
    private static AccessTools.FieldRef<RoofGrid, Map> roofGridMap = null!;
    private static AccessTools.FieldRef<RegionAndRoomUpdater, Map> updaterMap = null!;

    private static Cells For(Map map)
    {
        if (cellsByMap.TryGetValue(map, out var c) && c.stamp.Length == map.cellIndices.NumGridCells) return c;
        int n = map.cellIndices.NumGridCells;
        c = new Cells { stamp = new int[n], beauty = new float[n], beautyAt = new int[n], beautyTick = new int[n], store = new byte[n], storeAt = new int[n], storeTick = new int[n] };
        cellsByMap.AddOrUpdate(map, c);
        return c;
    }

    private static void Bump(Map? map, IntVec3 c)
    {
        if (map == null || !c.InBounds(map)) return;
        var cs = For(map);
        cs.stamp[map.cellIndices.CellToIndex(c)] = ++cs.counter;
    }

    private static void BumpAll(Map? map)
    {
        if (map == null) return;
        var cs = For(map);
        cs.global = ++cs.counter;
    }

    private static bool Fresh(Cells cs, int idx, int at, int tick, int maxAge) =>
        at != 0 && cs.stamp[idx] <= at && cs.global <= at && (uint)(Find.TickManager.TicksGame - tick) < (uint)maxAge;

    public static void GridCell_Postfix(ThingGrid __instance, IntVec3 c) => Bump(thingGridMap(__instance), c);

    public static void StackChange_Postfix(Thing __instance)
    {
        if (__instance.Spawned) Bump(__instance.Map, __instance.Position);
    }

    public static void Terrain_Postfix(TerrainGrid __instance, IntVec3 c) => Bump(terrainGridMap(__instance), c);

    public static void Roof_Postfix(RoofGrid __instance) => BumpAll(roofGridMap(__instance)); // rooms may become (un)roofed

    public static void Rooms_Prefix(RegionAndRoomUpdater __instance)
    {
        Map map = updaterMap(__instance);
        if (map?.regionDirtyer != null && map.regionDirtyer.AnyDirty) BumpAll(map);
    }

    // ================= Beauty =================
    private static readonly HashSet<Thing> countedThings = new();
    private const int BeautyMaxAge = 500;

    /// <summary>
    /// Vanilla AverageBeautyPerceptible, but each cell's beauty is remembered until something in
    /// that cell changes (things, stacks, terrain), roofs or rooms change anywhere, or 500 ticks pass.
    /// Cells holding multi-cell buildings or corpses (shared or changing beauty) are always computed live.
    /// </summary>
    public static bool Beauty_Prefix(IntVec3 root, Map map, ref float __result, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!S.fastBeauty || Verify.Vanilla || map == null || !root.IsValid || !root.InBounds(map)) return true;
        var cs = For(map);
        var ci = map.cellIndices;
        int now = Find.TickManager.TicksGame;
        countedThings.Clear(); // bugcheck: ok R6 nothing inside can re-enter the beauty average
        BeautyUtility.FillBeautyRelevantCells(root, map);
        var cells = BeautyUtility.beautyRelevantCells;
        float sum = 0f;
        int n = 0;
        for (int i = 0; i < cells.Count; i++)
        {
            IntVec3 c = cells[i];
            int idx = ci.CellToIndex(c);
            if (Fresh(cs, idx, cs.beautyAt[idx], cs.beautyTick[idx], BeautyMaxAge))
            {
                sum += cs.beauty[idx];
                BeautyHits++;
            }
            else
            {
                float v = BeautyUtility.CellBeauty(c, map, countedThings);
                sum += v;
                BeautyMisses++;
                if (Cacheable(c, map))
                {
                    cs.beauty[idx] = v; cs.beautyAt[idx] = cs.counter; cs.beautyTick[idx] = now;
                }
                else cs.beautyAt[idx] = 0;
            }
            n++;
        }
        countedThings.Clear();
        __result = n == 0 ? 0f : sum / n;
        if (Verify.Sample())
        {
            float fast = __result;
            float vanilla = Verify.AsVanilla(() => BeautyUtility.AverageBeautyPerceptible(root, map));
            // Cached cells may lag up to 500 ticks by design; report clear differences only.
            if (Math.Abs(vanilla - fast) > 0.05f + 0.02f * Math.Abs(vanilla)) Verify.Bad("beauty cache", $"cell {root}: fast {fast:F3}, vanilla {vanilla:F3}");
            else Verify.Ok("beauty cache");
        }
        return false;
    }

    private static bool Cacheable(IntVec3 c, Map map)
    {
        List<Thing> list = map.thingGrid.ThingsListAt(c);
        for (int i = 0; i < list.Count; i++)
        {
            Thing t = list[i];
            if (t is Corpse) return false;
            if (t.def.size.x > 1 || t.def.size.z > 1) return false;
        }
        return true;
    }

    // ================= Storage cells =================
    private const int StoreMaxAge = 250;

    private static Func<IntVec3, Map, Thing, bool>? noStorageBlockersIn;

    // Prefix on private StoreUtility.NoStorageBlockersIn(IntVec3 c, Map map, Thing thing).
    public static bool Store_Prefix(IntVec3 c, Map map, Thing thing, ref bool __result, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!S.fastStorageCells || Verify.Vanilla || map == null) return true;
        var cs = For(map);
        int idx = map.cellIndices.CellToIndex(c);
        if (cs.store[idx] == 1 && Fresh(cs, idx, cs.storeAt[idx], cs.storeTick[idx], StoreMaxAge))
        {
            __result = false; StoreHits++;
            if (noStorageBlockersIn != null && Verify.Sample())
            {
                bool vanilla = Verify.AsVanilla(() => noStorageBlockersIn(c, map, thing));
                if (vanilla) Verify.Bad("full storage cells", $"cell {c} remembered as full, but {thing} fits there now");
                else Verify.Ok("full storage cells");
            }
            return false;
        }
        return true;
    }

    public static void Store_Postfix(IntVec3 c, Map map, bool __result)
    {
        if (__result || !S.fastStorageCells || Verify.Vanilla || map == null) return;
        var cs = For(map);
        int idx = map.cellIndices.CellToIndex(c);
        if (cs.store[idx] != 0 && Fresh(cs, idx, cs.storeAt[idx], cs.storeTick[idx], StoreMaxAge)) return;
        cs.store[idx] = BlockedForEverything(c, map) ? (byte)1 : (byte)2;
        cs.storeAt[idx] = cs.counter;
        cs.storeTick[idx] = Find.TickManager.TicksGame;
    }

    /// <summary>True if vanilla NoStorageBlockersIn returns false for any item at all.</summary>
    private static bool BlockedForEverything(IntVec3 c, Map map)
    {
        List<Thing> list = map.thingGrid.ThingsListAt(c);
        int maxItems = c.GetMaxItemsAllowedInCell(map);
        bool anyRoom = false;
        for (int i = 0; i < list.Count; i++)
        {
            Thing t2 = list[i];
            if (t2.def.EverStorable(willMinifyIfPossible: false) && t2.stackCount < t2.def.stackLimit) anyRoom = true;
            if (t2.def.entityDefToBuild != null && t2.def.entityDefToBuild.passability != Traversability.Standable) return true;
            if (t2.def.surfaceType == SurfaceType.None && t2.def.passability != Traversability.Standable && (maxItems <= 1 || t2.def.category != ThingCategory.Item)) return true;
        }
        return !anyRoom && c.GetItemCount(map) >= maxItems;
    }

    // ================= Mood =================
    private static AccessTools.FieldRef<SituationalThoughtHandler, bool> thoughtsDirtyRef = null!;
    private static AccessTools.FieldRef<SituationalThoughtHandler, List<Thought_Situational>> cachedThoughtsRef = null!;
    private static Func<SituationalThoughtHandler, ThoughtDef, Thought_Situational> tryCreate = null!;
    private static readonly HashSet<ThoughtDef> haveDefs = new();
    private static int moodDepth; // v0.35.4: a nested call (a thought check updating another pawn) runs vanilla

    /// <summary>Vanilla UpdateAllMoodThoughts with a set lookup instead of rescanning the thought list for every situational thought def.</summary>
    public static bool Mood_Prefix(SituationalThoughtHandler __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!S.fastMood || moodDepth > 0) return true;
        moodDepth++;
        try { MoodFast(__instance); }
        finally { moodDepth--; }
        return false;
    }

    private static void MoodFast(SituationalThoughtHandler __instance)
    {
        thoughtsDirtyRef(__instance) = false;
        var cached = cachedThoughtsRef(__instance);
        foreach (Thought_Situational th in cached) th.RecalculateState();
        haveDefs.Clear();
        for (int i = 0; i < cached.Count; i++) haveDefs.Add(cached[i].def);
        foreach (ThoughtDef def in ThoughtUtility.situationalNonSocialThoughtDefs)
        {
            if (haveDefs.Contains(def)) continue;
            Thought_Situational created = tryCreate(__instance, def);
            if (created != null) { cached.Add(created); haveDefs.Add(def); }
        }
        haveDefs.Clear();
        Pawn pawn = __instance.pawn;
        if (!ModsConfig.IdeologyActive || pawn.Ideo == null) return;
        foreach (Precept precept in pawn.Ideo.PreceptsListForReading)
            foreach (Thought_Situational th in precept.SituationThoughtsToAdd(pawn, cached))
                cached.Add(th);
    }

    // ================= Work searches =================
    private static FieldInfo gvValidator = null!, vtValidator = null!;
    private static int vtClosureIndex;

    // ClosestThingReachable's global fallback: vanilla checks reachability (expensive on big maps) before
    // whether the thing is even a valid job. Check validity first; reachability only for valid ones.
    public static bool GlobalValidator_Prefix(object __instance, Thing t, ref bool __result, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!S.fastWorkScans) return true;
        if (gvValidator.GetValue(__instance) is Predicate<Thing> v && !v(t)) { __result = false; WorkPrechecksRejected++; return false; }
        return true;
    }

    // bugcheck: ok R3 the last parameter is a compiler-generated closure struct that can't be named here
    public static bool ValidateThing_Prefix(Thing t, object[] __args, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!S.fastWorkScans || t == null) return true;
        if (vtValidator.GetValue(__args[vtClosureIndex]) is Predicate<Thing> v && !v(t)) { WorkPrechecksRejected++; return false; }
        return true;
    }
}
