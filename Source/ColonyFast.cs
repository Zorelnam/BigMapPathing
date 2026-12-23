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

    public static void Apply(Action<string, Action<Harmony>> tryPatch)
    {
        tryPatch("Thing.Position (region move skip)", h =>
        {
            positionRef = AccessTools.FieldRefAccess<Thing, IntVec3>("positionInt");
            dirtyMesh = AccessTools.MethodDelegate<Action<Thing, Map>>(AccessTools.Method(typeof(Thing), "DirtyMapMesh", new[] { typeof(Map) }));
            h.Patch(AccessTools.PropertySetter(typeof(Thing), nameof(Thing.Position)),
                prefix: new HarmonyMethod(typeof(ColonyFast), nameof(Position_Prefix)) { priority = Priority.Low });
        });
        tryPatch("Cell change tracking", h =>
        {
            thingGridMap = AccessTools.FieldRefAccess<ThingGrid, Map>("map");
            terrainGridMap = AccessTools.FieldRefAccess<TerrainGrid, Map>("map");
            roofGridMap = AccessTools.FieldRefAccess<RoofGrid, Map>("map");
            updaterMap = AccessTools.FieldRefAccess<RegionAndRoomUpdater, Map>("map");
            h.Patch(AccessTools.Method(typeof(ThingGrid), "RegisterInCell"), postfix: new HarmonyMethod(typeof(ColonyFast), nameof(GridCell_Postfix)));
            h.Patch(AccessTools.Method(typeof(ThingGrid), "DeregisterInCell"), postfix: new HarmonyMethod(typeof(ColonyFast), nameof(GridCell_Postfix)));
            h.Patch(AccessTools.Method(typeof(Thing), nameof(Thing.SplitOff)), postfix: new HarmonyMethod(typeof(ColonyFast), nameof(StackChange_Postfix)));
            h.Patch(AccessTools.Method(typeof(Thing), nameof(Thing.TryAbsorbStack)), postfix: new HarmonyMethod(typeof(ColonyFast), nameof(Absorb_Postfix)));
            h.Patch(AccessTools.Method(typeof(TerrainGrid), "DoTerrainChangedEffects"), postfix: new HarmonyMethod(typeof(ColonyFast), nameof(Terrain_Postfix)));
            h.Patch(AccessTools.Method(typeof(RoofGrid), nameof(RoofGrid.SetRoof)), postfix: new HarmonyMethod(typeof(ColonyFast), nameof(Roof_Postfix)));
            h.Patch(AccessTools.Method(typeof(RegionAndRoomUpdater), nameof(RegionAndRoomUpdater.TryRebuildDirtyRegionsAndRooms)), prefix: new HarmonyMethod(typeof(ColonyFast), nameof(Rooms_Prefix)));
            // v1.0.34 (audit K8): everything else that changes what the two memos read, found in the 1.7 code
            pollutionGridMap = AccessTools.FieldRefAccess<PollutionGrid, Map>("map");
            h.Patch(AccessTools.Method(typeof(TerrainGrid), nameof(TerrainGrid.SetUnderTerrain)), postfix: new HarmonyMethod(typeof(ColonyFast), nameof(UnderTerrain_Postfix)));
            h.Patch(AccessTools.Method(typeof(TerrainGrid), nameof(TerrainGrid.RemoveGravshipTerrainUnsafe)), postfix: new HarmonyMethod(typeof(ColonyFast), nameof(GravshipTerrain_Postfix)));
            h.Patch(AccessTools.Method(typeof(TerrainGrid), nameof(TerrainGrid.ResetGrids)), postfix: new HarmonyMethod(typeof(ColonyFast), nameof(TerrainReset_Postfix)));
            h.Patch(AccessTools.Method(typeof(RoofGrid), nameof(RoofGrid.RemoveRoofUnsafe)), postfix: new HarmonyMethod(typeof(ColonyFast), nameof(Roof_Postfix)));
            h.Patch(AccessTools.Method(typeof(PollutionGrid), nameof(PollutionGrid.SetPolluted)), postfix: new HarmonyMethod(typeof(ColonyFast), nameof(Pollution_Postfix)));
            h.Patch(AccessTools.Method(typeof(CompQuality), nameof(CompQuality.SetQuality)), postfix: new HarmonyMethod(typeof(ColonyFast), nameof(Quality_Postfix)));
            h.Patch(AccessTools.Method(typeof(Thing), nameof(Thing.SetStuffDirect)), postfix: new HarmonyMethod(typeof(ColonyFast), nameof(Stuff_Postfix)));
            // stacks on the map that shrink without SplitOff (the game's other "stackCount -=" on spawned things). v1.0.61: counted after the change, as
            // everything else here; a question asked in between kept the old answer as a new one
            h.Patch(AccessTools.Method(typeof(CompDissolution), nameof(CompDissolution.TriggerDissolutionEvent)), finalizer: new HarmonyMethod(typeof(ColonyFast), nameof(Dissolve_Finalizer)));
            h.Patch(AccessTools.Method(typeof(TendUtility), nameof(TendUtility.DoTend)), finalizer: new HarmonyMethod(typeof(ColonyFast), nameof(Tend_Finalizer)));
            h.Patch(AccessTools.Method(typeof(Verse.AI.Group.PsychicRitualToil_InvokeHorax), nameof(Verse.AI.Group.PsychicRitualToil_InvokeHorax.ConsumeRequiredOffering)), finalizer: new HarmonyMethod(typeof(ColonyFast), nameof(Offering_Finalizer)));
            LongEventHandler.ExecuteWhenFinished(CheckBeautyStat); // the stat defs are loaded after this mod's constructor
        });
        tryPatch("BeautyUtility.AverageBeautyPerceptible (beauty cache)", h =>
            h.Patch(AccessTools.Method(typeof(BeautyUtility), nameof(BeautyUtility.AverageBeautyPerceptible)),
                prefix: new HarmonyMethod(typeof(ColonyFast), nameof(Beauty_Prefix)) { priority = Priority.Low }));
        tryPatch("StoreUtility.NoStorageBlockersIn (full storage cells)", h =>
        {
            var m = AccessTools.Method(typeof(StoreUtility), "NoStorageBlockersIn");
            // v1.0.25 (audit C2-4): our "full for every item" uses the game's own rule; a mod that changes that rule or
            // the cell's item limit (deep storage mods) must make us stand aside, not be overruled by our answer
            var limit = AccessTools.Method(typeof(GridsUtility), nameof(GridsUtility.GetMaxItemsAllowedInCell));
            void CheckStore()
            {
                var others = LateChecks.Others(m, limit);
                if (others.Count > 0 && !StoreAside) { StoreAside = true; StoreAsideWhy = "another mod patches it (" + string.Join(", ", others) + ")"; Log.Message("[BigMapPathing] Full storage cells: stands aside, " + StoreAsideWhy); }
            }
            LongEventHandler.ExecuteWhenFinished(CheckStore);
            LateChecks.Add("full storage cells", CheckStore);
            noStorageBlockersIn = AccessTools.MethodDelegate<Func<IntVec3, Map, Thing, bool>>(m);
            h.Patch(m,
                prefix: new HarmonyMethod(typeof(ColonyFast), nameof(Store_Prefix)) { priority = Priority.Low },
                postfix: new HarmonyMethod(typeof(ColonyFast), nameof(Store_Postfix)));
        });
        tryPatch("SituationalThoughtHandler.UpdateAllMoodThoughts (mood lookup)", h =>
        {
            thoughtsDirtyRef = AccessTools.FieldRefAccess<SituationalThoughtHandler, bool>("thoughtsDirty");
            cachedThoughtsRef = AccessTools.FieldRefAccess<SituationalThoughtHandler, List<Thought_Situational>>("cachedThoughts");
            tryCreate = AccessTools.MethodDelegate<Func<SituationalThoughtHandler, ThoughtDef, Thought_Situational>>(AccessTools.Method(typeof(SituationalThoughtHandler), "TryCreateThought"));
            h.Patch(AccessTools.Method(typeof(SituationalThoughtHandler), "UpdateAllMoodThoughts"),
                prefix: new HarmonyMethod(typeof(ColonyFast), nameof(Mood_Prefix)) { priority = Priority.Low });
        });
        tryPatch("GenClosest global searches (validity before reachability)", h =>
        {
            int n = 0;
            foreach (Type nested in typeof(GenClosest).GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public))
                foreach (MethodInfo m in nested.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly))
                    if (m.Name.Contains("ClosestThingReachable>g__GlobalValidator"))
                    {
                        var gv = nested.GetField("validator", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                                 ?? throw new Exception("validator field not found");
                        // v0.37: compiled field read instead of reflection (FieldInfo.GetValue) on every candidate
                        var p = System.Linq.Expressions.Expression.Parameter(typeof(object), "c");
                        gvGet = System.Linq.Expressions.Expression.Lambda<Func<object, Predicate<Thing>?>>(
                            System.Linq.Expressions.Expression.Field(System.Linq.Expressions.Expression.Convert(p, nested), gv), p).Compile();
                        // v1.0.25 (Kaj review #10, checked in 1.7 IL): the old prefix ran the job check, then let the game
                        // run reachability AND the job check again for every valid candidate. Reorder the game's own
                        // code instead (job check, then reachability), like ValidateThing below; the prefix is only the
                        // fallback when the code has another shape. Decided at startup.
                        GlobalReordered = false;
                        if (S.fastWorkScans) h.Patch(m, transpiler: new HarmonyMethod(typeof(ColonyFast), nameof(GlobalValidator_Transpiler)));
                        if (!GlobalReordered) h.Patch(m, prefix: new HarmonyMethod(typeof(ColonyFast), nameof(GlobalValidator_Prefix)));
                        n++;
                    }
            foreach (MethodInfo m in typeof(GenClosest).GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                if (m.Name.Contains("ClosestThing_Global_Reachable>g__ValidateThing"))
                {
                    // v0.37: reorder the game's own code (job check, then reachability) instead of a prefix that
                    // needed every argument packed in an array (a copy of the search's whole closure per candidate).
                    // Decided at startup: the setting needs a restart for this part.
                    n++;
                    if (!S.fastWorkScans) continue;
                    h.Patch(m, transpiler: new HarmonyMethod(typeof(ColonyFast), nameof(ValidateThing_Transpiler)));
                    if (!ValidateThingReordered) Log.Warning("[BigMapPathing] Map-wide work search: the game's check has a different shape; left as vanilla.");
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
        if (!S.fastRegionMoves || Rewrites.Position || !SelfChecks.RegionMoves.Active || t is not Pawn || !t.Spawned || value == t.Position || t.def.AffectsRegions) return true;
        try
        {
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
        catch (System.Exception e) { oldRegions.Clear(); newRegions.Clear(); SelfChecks.RegionMoves.Failed(e); throw; } // v1.0.33 (K5): half done: report it once, never run the game's code on top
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

    public static bool StoreAside;
    public static string StoreAsideWhy = "";

    // ================= Cell change tracking =================
    private sealed class Cells
    {
        public int counter = 1, global, storeGlobal; // global: rooms/roofs (beauty); storeGlobal: v1.0.34 any cell's storage
        public int[] stamp = null!;
        public float[] beauty = null!; public int[] beautyAt = null!, beautyTick = null!;
        public byte[] store = null!; public int[] storeAt = null!, storeTick = null!; // store: 1 = blocked for every item, 2 = not
    }

    private static readonly ConditionalWeakTable<Map, Cells> cellsByMap = new();
    private static AccessTools.FieldRef<ThingGrid, Map> thingGridMap = null!;
    private static AccessTools.FieldRef<TerrainGrid, Map> terrainGridMap = null!;
    private static AccessTools.FieldRef<RoofGrid, Map> roofGridMap = null!;
    private static AccessTools.FieldRef<RegionAndRoomUpdater, Map> updaterMap = null!;
    private static AccessTools.FieldRef<PollutionGrid, Map> pollutionGridMap = null!;

    // v1.0.25 (audit C2-11): the last map's cells, so most calls skip the weak-table lookup
    private static Map? lastCellsMap;
    private static Cells? lastCells;
    internal static void ForgetMap(Map map) { if (ReferenceEquals(lastCellsMap, map)) { lastCellsMap = null; lastCells = null; } }

    private static Cells For(Map map)
    {
        if (ReferenceEquals(map, lastCellsMap) && lastCells!.stamp.Length == map.cellIndices.NumGridCells) return lastCells;
        if (!cellsByMap.TryGetValue(map, out var c) || c.stamp.Length != map.cellIndices.NumGridCells)
        {
            int n = map.cellIndices.NumGridCells;
            c = new Cells { stamp = new int[n], beauty = new float[n], beautyAt = new int[n], beautyTick = new int[n], store = new byte[n], storeAt = new int[n], storeTick = new int[n] };
            cellsByMap.AddOrUpdate(map, c);
        }
        lastCellsMap = map; lastCells = c;
        return c;
    }

    // v1.0.25 (audit C2-11): nothing to track while both caches are off (it allocated ~25 bytes per cell per map)
    private static bool Tracking => S.fastBeauty || S.fastStorageCells;

    // Both caches switched off: drop the map's remembered values once (changes made while off aren't tracked, so they
    // must not look fresh if a cache is switched back on)
    private static void Untrack(Map map)
    {
        if (!cellsByMap.TryGetValue(map, out _)) return;
        cellsByMap.Remove(map);
        if (ReferenceEquals(lastCellsMap, map)) { lastCellsMap = null; lastCells = null; }
    }

    private static void Bump(Map? map, IntVec3 c)
    {
        if (map == null) return;
        if (!Tracking) { Untrack(map); return; }
        if (!c.InBounds(map)) return;
        var cs = For(map);
        if (cs.counter >= int.MaxValue - 1) Restart(cs);
        cs.stamp[map.cellIndices.CellToIndex(c)] = ++cs.counter;
    }

    private static void BumpAll(Map? map, bool storage = false)
    {
        if (map == null) return;
        if (!Tracking) { Untrack(map); return; }
        var cs = For(map);
        if (cs.counter >= int.MaxValue - 1) Restart(cs);
        cs.global = ++cs.counter;
        if (storage) cs.storeGlobal = cs.global;
    }

    private static void BumpHeld(Thing? t)
    {
        if (t == null) return;
        Map? map = t.MapHeld;
        if (map != null) Bump(map, t.PositionHeld);
    }

    /// <summary>v1.0.25 (audit C2-11 / Kaj #8): the change counter would wrap after ~2^31 cell changes (months of play
    /// without a reload), after which every remembered value looks stale forever. Start over instead: nothing is
    /// remembered (every cell recomputes once).</summary>
    private static void Restart(Cells cs)
    {
        Array.Clear(cs.stamp); Array.Clear(cs.beautyAt); Array.Clear(cs.storeAt);
        cs.counter = 1; cs.global = 0; cs.storeGlobal = 0;
    }

    // v1.0.25 (audit C2-3, checked against 1.7): the room/roof stamp (global) matters for beauty only. CellBeauty reads
    // the cell's room (PsychologicallyOutdoors) and roof, so a roof or region change anywhere can change it;
    // NoStorageBlockersIn reads only the things in the cell and the cell's item limit, which bump the cell itself.
    // v1.0.34 (audit K8): exact, no age limit (maxAge 0 = none). The beauty memo keeps its old 500-tick limit only when
    // the Beauty stat has parts or a worker we don't know (BeautyInexact), because those can change a thing's beauty
    // without any change we can see.
    private static bool Fresh(Cells cs, int idx, int at, int tick, int maxAge, int now, bool roomsMatter) =>
        at != 0 && cs.stamp[idx] <= at && (roomsMatter ? cs.global <= at : cs.storeGlobal <= at) && (maxAge == 0 || (uint)(now - tick) < (uint)maxAge);

    // v1.0.48: a pawn stepping in or out changes neither (1.7.5041 CellBeauty skips its category; NoStorageBlockersIn only
    // minds what can be stored, a frame, or something not standable, which a vehicle can be)
    public static void GridCell_Postfix(ThingGrid __instance, Thing t, IntVec3 c)
    {
        if (t is Pawn && t.def.passability == Traversability.Standable && t.def.entityDefToBuild == null) return;
        Bump(thingGridMap(__instance), c);
    }

    // v1.0.25 (audit C2-4): the absorbed stack (other) shrinks too; if it lies in a cell, that cell changed
    public static void Absorb_Postfix(Thing __instance, Thing other)
    {
        if (__instance.Spawned) Bump(__instance.Map, __instance.Position);
        if (other != null && other.Spawned) Bump(other.Map, other.Position);
    }

    public static void StackChange_Postfix(Thing __instance)
    {
        if (__instance.Spawned) Bump(__instance.Map, __instance.Position);
    }

    public static void Terrain_Postfix(TerrainGrid __instance, IntVec3 c) => Bump(terrainGridMap(__instance), c);

    public static void Roof_Postfix(RoofGrid __instance) => BumpAll(roofGridMap(__instance)); // rooms may become (un)roofed

    // v1.0.34 (audit K8): the other ways a cell's beauty or room for items changes, from the 1.7 code
    public static void UnderTerrain_Postfix(TerrainGrid __instance, IntVec3 c) => Bump(terrainGridMap(__instance), c);
    public static void GravshipTerrain_Postfix(TerrainGrid __instance, IntVec3 cell) => Bump(terrainGridMap(__instance), cell);
    public static void TerrainReset_Postfix(TerrainGrid __instance) => BumpAll(terrainGridMap(__instance), storage: true);
    public static void Pollution_Postfix(PollutionGrid __instance, IntVec3 cell) => Bump(pollutionGridMap(__instance), cell);
    public static void Quality_Postfix(CompQuality __instance) => BumpHeld(__instance.parent);
    public static void Stuff_Postfix(Thing __instance) => BumpHeld(__instance);
    public static void Dissolve_Finalizer(ThingComp __instance) => BumpHeld(__instance.parent);
    public static void Tend_Finalizer(Medicine medicine) => BumpHeld(medicine);
    public static void Offering_Finalizer(Verse.AI.Group.PsychicRitual psychicRitual) => BumpAll(psychicRitual?.Map, storage: true);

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
    /// that cell changes (things, stacks, quality, stuff, terrain, pollution) or roofs or rooms change anywhere
    /// (v1.0.34, audit K8: exact; the 500-tick limit only when a mod changed the beauty stat).
    /// Cells holding multi-cell buildings or corpses (shared or changing beauty) are always computed live.
    /// </summary>
    public static bool Beauty_Prefix(IntVec3 root, Map map, ref float __result, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!S.fastBeauty || Rewrites.Beauty || !SelfChecks.Beauty.Active || Verify.Vanilla || map == null || !root.IsValid || !root.InBounds(map)) return true;
        try
        {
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
                if (Fresh(cs, idx, cs.beautyAt[idx], cs.beautyTick[idx], BeautyInexact ? BeautyMaxAge : 0, now, true))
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
            if (Verify.Sample()) CheckBeauty(root, map, __result); // v1.0.25 (audit E9 and an IL scan of every method): a lambda capturing a parameter makes the compiler allocate its closure at the method's start, i.e. on every call; the check is in its own method
            return false;
        }
        catch (System.Exception e) { countedThings.Clear(); return SelfChecks.Beauty.Failed(e); } // v1.0.33 (K5): an error in our code switches it off; the game's code runs
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void CheckBeauty(IntVec3 root, Map map, float fast)
    {
        float vanilla = Verify.AsVanilla(() => BeautyUtility.AverageBeautyPerceptible(root, map));
        // v1.0.34 (audit K8): exact, so any difference is a miss (it turns the memo off); with a mod-changed beauty stat
        // cells may lag up to 500 ticks, and only clear differences are reported
        bool bad = BeautyInexact ? Math.Abs(vanilla - fast) > 0.05f + 0.02f * Math.Abs(vanilla) : vanilla != fast;
        if (bad) Verify.Bad("beauty cache", $"cell {root}: fast {fast:R}, vanilla {vanilla:R}");
        else Verify.Ok("beauty cache");
    }

    private static bool Cacheable(IntVec3 c, Map map)
    {
        List<Thing> list = map.thingGrid.ThingsListAt(c);
        for (int i = 0; i < list.Count; i++)
        {
            Thing t = list[i];
            if (t is Corpse) return false;
            if (t.def.size.x > 1 || t.def.size.z > 1) return false;
            if (!BeautyUtility.BeautyRelevant(t.def.category)) continue;
            if (t is MinifiedThing mt && mt.InnerThing != null && !FixedBeauty(mt.InnerThing)) return false;
            if (!FixedBeauty(t)) return false;
        }
        return true;
    }

    // v1.0.34 (audit K8): a thing's beauty is fixed by its def, stuff and quality (StatWorker.GetValueUnfinalized and
    // the Beauty stat's parts in 1.7), whose changes we hook. Not fixed: containers whose contents add beauty
    // (StatPart_ContentsBeauty), classes with their own GetBeauty, and comps that add stat offsets or factors (linked
    // facilities, weapon traits, any mod's comp): those cells are always computed live.
    private static readonly Dictionary<Type, bool> fixedByType = new();
    private static bool FixedBeauty(Thing t)
    {
        if (t is IBeautyContainer) return false;
        Type type = t.GetType();
        if (!fixedByType.TryGetValue(type, out bool ok))
        {
            ok = AccessTools.Method(type, nameof(Thing.GetBeauty), new[] { typeof(bool) })?.DeclaringType == typeof(Thing);
            fixedByType[type] = ok;
        }
        if (!ok) return false;
        if (t is ThingWithComps twc)
        {
            var comps = twc.AllComps;
            for (int i = 0; i < comps.Count; i++)
            {
                Type ct = comps[i].GetType();
                if (!fixedByType.TryGetValue(ct, out bool cok))
                {
                    cok = AccessTools.Method(ct, nameof(ThingComp.GetStatOffset), new[] { typeof(StatDef) })?.DeclaringType == typeof(ThingComp)
                       && AccessTools.Method(ct, nameof(ThingComp.GetStatFactor), new[] { typeof(StatDef) })?.DeclaringType == typeof(ThingComp);
                    fixedByType[ct] = cok;
                }
                if (!cok) return false;
            }
        }
        return true;
    }

    /// <summary>True when the Beauty stats have parts, factors or a worker beyond the game's own (a mod added one):
    /// then the memo can't see every change and keeps the old 500-tick limit.</summary>
    public static bool BeautyInexact = true; // until the stat defs are loaded and checked
    public static string BeautyInexactWhy = "";
    private static void CheckBeautyStat()
    {
        var why = new List<string>();
        foreach (var st in new[] { StatDefOf.Beauty, StatDefOf.BeautyOutdoors })
        {
            if (st == null) continue;
            if (st.Worker.GetType() != typeof(StatWorker)) why.Add(st.defName + " worker " + st.Worker.GetType().Name);
            if (st.parts != null)
                foreach (var part in st.parts)
                    if (part is not StatPart_Quality && part is not StatPart_ContentsBeauty) why.Add(st.defName + " part " + part.GetType().Name);
            if (!st.statFactors.NullOrEmpty() || !st.postProcessStatFactors.NullOrEmpty()) why.Add(st.defName + " stat factors");
        }
        BeautyInexact = why.Count > 0;
        BeautyInexactWhy = string.Join(", ", why);
        if (BeautyInexact) Log.Message("[BigMapPathing] Beauty memo: the beauty stat was changed by a mod (" + BeautyInexactWhy + "); cached cells are also recomputed every 500 ticks.");
    }

    // ================= Storage cells =================

    private static Func<IntVec3, Map, Thing, bool>? noStorageBlockersIn;

    // Prefix on private StoreUtility.NoStorageBlockersIn(IntVec3 c, Map map, Thing thing).
    public static bool Store_Prefix(IntVec3 c, Map map, Thing thing, ref bool __result, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!S.fastStorageCells || StoreAside || !SelfChecks.Storage.Active || Verify.Vanilla || map == null) return true;
        try
        {
            var cs = For(map);
            int idx = map.cellIndices.CellToIndex(c);
            if (cs.store[idx] == 1 && Fresh(cs, idx, cs.storeAt[idx], cs.storeTick[idx], 0, Find.TickManager.TicksGame, false))
            {
                __result = false; StoreHits++;
                if (noStorageBlockersIn != null && Verify.Sample()) CheckStore(c, map, thing); // v1.0.25 (audit E9 and an IL scan of every method): a lambda capturing a parameter makes the compiler allocate its closure at the method's start, i.e. on every call; the check is in its own method
                return false;
            }
            return true;
        }
        catch (System.Exception e) { return SelfChecks.Storage.Failed(e); } // v1.0.33 (K5): an error in our code switches it off; the game's code runs
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static void CheckStore(IntVec3 c, Map map, Thing thing)
    {
        bool vanilla = Verify.AsVanilla(() => noStorageBlockersIn!(c, map, thing));
        if (vanilla) Verify.Bad("full storage cells", $"cell {c} remembered as full, but {thing} fits there now");
        else Verify.Ok("full storage cells");
    }

    public static void Store_Postfix(IntVec3 c, Map map, bool __result)
    {
        if (__result || !S.fastStorageCells || StoreAside || Verify.Vanilla || map == null) return;
        var cs = For(map);
        int idx = map.cellIndices.CellToIndex(c);
        if (cs.store[idx] != 0 && Fresh(cs, idx, cs.storeAt[idx], cs.storeTick[idx], 0, Find.TickManager.TicksGame, false)) return;
        cs.store[idx] = BlockedForEverything(c, map) ? (byte)1 : (byte)2;
        cs.storeAt[idx] = cs.counter;
        cs.storeTick[idx] = Find.TickManager.TicksGame;
    }

    private static readonly Dictionary<Type, bool> fixedLimit = new();
    private static bool FixedLimit(Building b)
    {
        Type type = b.GetType();
        if (!fixedLimit.TryGetValue(type, out bool ok))
            fixedLimit[type] = ok = AccessTools.PropertyGetter(type, nameof(Building.MaxItemsInCell))?.DeclaringType == typeof(Building);
        return ok;
    }

    /// <summary>True if vanilla NoStorageBlockersIn returns false for any item at all.</summary>
    private static bool BlockedForEverything(IntVec3 c, Map map)
    {
        List<Thing> list = map.thingGrid.ThingsListAt(c);
        // v1.0.34 (audit K8): a building whose item limit is its own code (not the def's) can change it any time
        var edifice = c.GetEdifice(map);
        if (edifice != null && !FixedLimit(edifice)) return false;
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
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<SituationalThoughtHandler, System.Runtime.CompilerServices.StrongBox<int>> moodTurn = new();
    private static int moodDepth; // v0.35.4: a nested call (a thought check updating another pawn) runs vanilla

    /// <summary>Vanilla UpdateAllMoodThoughts with a set lookup instead of rescanning the thought list for every situational thought def.</summary>
    public static bool Mood_Prefix(SituationalThoughtHandler __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!S.fastMood || Rewrites.Mood || moodDepth > 0) return true;
        moodDepth++;
        try { MoodFast(__instance); }
        finally { moodDepth--; }
        return false;
    }

    private static void MoodFast(SituationalThoughtHandler __instance)
    {
        // v1.0.60 (ADR-0097) trim: kinds of thoughts the pawn doesn't have are looked at in turns, a part of them in every update. All of them when
        // the game asked for a fresh start (a new pawn, a change of traits, hediffs or ideology).
        int turns = Math.Max(1, S.moodTurns), turn = thoughtsDirtyRef(__instance) ? -1 : (int)((uint)moodTurn.GetOrCreateValue(__instance).Value++ % (uint)turns);
        thoughtsDirtyRef(__instance) = false;
        var cached = cachedThoughtsRef(__instance);
        foreach (Thought_Situational th in cached) th.RecalculateState();
        haveDefs.Clear();
        for (int i = 0; i < cached.Count; i++) haveDefs.Add(cached[i].def);
        var defs = ThoughtUtility.situationalNonSocialThoughtDefs;
        for (int i = turn < 0 ? 0 : turn; i < defs.Count; i += turn < 0 ? 1 : turns)
        {
            ThoughtDef def = defs[i];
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
    private static Func<object, Predicate<Thing>?> gvGet = null!;
    public static bool ValidateThingReordered;

    // ClosestThingReachable's global fallback: vanilla checks reachability (expensive on big maps) before
    // whether the thing is even a valid job. Check validity first; reachability only for valid ones.
    public static bool GlobalReordered;

    /// <summary>Counts a job check the reordered GlobalValidator turned down first (called from the transpiled code).</summary>
    public static bool JobCheckFirst(Predicate<Thing> validator, Thing t)
    {
        if (validator(t)) return true;
        WorkPrechecksRejected++;
        return false;
    }

    // GenClosest.ClosestThingReachable's local GlobalValidator, 1.7 shape:
    //   A: if (!map.reachability.CanReach(root, t, peMode, traverseParams)) return false;
    //   B: if (validator != null && !validator(t)) return false;
    //   return true;
    // becomes B, A. Same answer (CanReach changes nothing the job check reads). Any other shape: unchanged.
    public static IEnumerable<CodeInstruction> GlobalValidator_Transpiler(IEnumerable<CodeInstruction> instructions, System.Reflection.Emit.ILGenerator il)
    {
        var code = instructions.ToList();
        try
        {
            static bool Is(CodeInstruction c, System.Reflection.Emit.OpCode op) => c.opcode == op;
            static bool BrTrue(CodeInstruction c) => c.opcode == System.Reflection.Emit.OpCodes.Brtrue || c.opcode == System.Reflection.Emit.OpCodes.Brtrue_S;
            static bool BrFalse(CodeInstruction c) => c.opcode == System.Reflection.Emit.OpCodes.Brfalse || c.opcode == System.Reflection.Emit.OpCodes.Brfalse_S;
            var ops = System.Reflection.Emit.OpCodes.Ret;
            int iReach = code.FindIndex(c => c.operand is MethodInfo mi && mi.DeclaringType == typeof(Reachability) && mi.Name == nameof(Reachability.CanReach));
            // A = [0 .. iReach], then brtrue L1; ldc.i4.0; ret
            if (iReach < 1 || iReach + 3 >= code.Count || !BrTrue(code[iReach + 1]) || !Is(code[iReach + 2], System.Reflection.Emit.OpCodes.Ldc_I4_0) || !Is(code[iReach + 3], ops)) return code;
            int b0 = iReach + 4;
            // B = ldarg.0; ldfld validator; brfalse L2; ldarg.0; ldfld validator; ldarg.1; callvirt Invoke; brtrue L2; ldc.i4.0; ret; L2: ldc.i4.1; ret
            if (code.Count != b0 + 12) return code;
            if (!Is(code[b0], System.Reflection.Emit.OpCodes.Ldarg_0) || !(code[b0 + 1].operand is FieldInfo fv && fv.FieldType == typeof(Predicate<Thing>)) || !BrFalse(code[b0 + 2])
                || !Is(code[b0 + 3], System.Reflection.Emit.OpCodes.Ldarg_0) || !(code[b0 + 4].operand is FieldInfo fv2 && fv2 == fv) || !Is(code[b0 + 5], System.Reflection.Emit.OpCodes.Ldarg_1)
                || !(code[b0 + 6].operand is MethodInfo inv && inv.Name == "Invoke") || !BrTrue(code[b0 + 7]) || !Is(code[b0 + 8], System.Reflection.Emit.OpCodes.Ldc_I4_0)
                || !Is(code[b0 + 9], ops) || !Is(code[b0 + 10], System.Reflection.Emit.OpCodes.Ldc_I4_1) || !Is(code[b0 + 11], ops))
                return code;
            // the branches go where the shape says: A's brtrue to B's start, B's two branches to the final "true"
            if (!(code[iReach + 1].operand is System.Reflection.Emit.Label l1) || !code[b0].labels.Contains(l1)
                || !(code[b0 + 2].operand is System.Reflection.Emit.Label l2) || !(code[b0 + 7].operand is System.Reflection.Emit.Label l3) || l2 != l3 || !code[b0 + 10].labels.Contains(l2))
                return code;
            if (code.Take(iReach + 1).Any(c => c.labels.Count > 0 && c != code[0]) || code.Take(iReach + 1).Any(c => c.Branches(out _))) return code;
            var field = (FieldInfo)code[b0 + 1].operand;
            var reach = il.DefineLabel();
            var yes = il.DefineLabel();
            var outCode = new List<CodeInstruction>
            {
                new CodeInstruction(System.Reflection.Emit.OpCodes.Ldarg_0).MoveLabelsFrom(code[0]),
                new CodeInstruction(System.Reflection.Emit.OpCodes.Ldfld, field),
                new CodeInstruction(System.Reflection.Emit.OpCodes.Brfalse, reach),
                new CodeInstruction(System.Reflection.Emit.OpCodes.Ldarg_0),
                new CodeInstruction(System.Reflection.Emit.OpCodes.Ldfld, field),
                new CodeInstruction(System.Reflection.Emit.OpCodes.Ldarg_1),
                new CodeInstruction(System.Reflection.Emit.OpCodes.Call, AccessTools.Method(typeof(ColonyFast), nameof(JobCheckFirst))),
                new CodeInstruction(System.Reflection.Emit.OpCodes.Brtrue, reach),
                new CodeInstruction(System.Reflection.Emit.OpCodes.Ldc_I4_0),
                new CodeInstruction(System.Reflection.Emit.OpCodes.Ret),
            };
            var a = code.GetRange(0, iReach + 1).Select(c => c.Clone()).ToList();
            a[0].labels.Clear();
            a[0].labels.Add(reach);
            outCode.AddRange(a);
            outCode.Add(new CodeInstruction(System.Reflection.Emit.OpCodes.Brtrue, yes));
            outCode.Add(new CodeInstruction(System.Reflection.Emit.OpCodes.Ldc_I4_0));
            outCode.Add(new CodeInstruction(System.Reflection.Emit.OpCodes.Ret));
            outCode.Add(new CodeInstruction(System.Reflection.Emit.OpCodes.Ldc_I4_1) { labels = new List<System.Reflection.Emit.Label> { yes } });
            outCode.Add(new CodeInstruction(System.Reflection.Emit.OpCodes.Ret));
            GlobalReordered = true;
            return outCode;
        }
        catch (Exception e) { Log.Warning("[BigMapPathing] Map-wide work search (global step): left as vanilla: " + e.Message); return code; }
    }

    public static bool GlobalValidator_Prefix(object __instance, Thing t, ref bool __result, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!S.fastWorkScans || !ErrorGuards.WorkScan.Active) return true;
        try
        {
            if (gvGet(__instance) is Predicate<Thing> v && !v(t)) { __result = false; WorkPrechecksRejected++; return false; }
            return true;
        }
        catch (System.Exception e) { return ErrorGuards.WorkScan.Failed(e); } // v1.0.33 (K5): an error in our code switches it off; the game's code runs
    }

    // GenClosest.ClosestThing_Global_Reachable's per-candidate check, vanilla shape:
    //   A: if (!map.reachability.CanReach(center, t, peMode, traverseParams)) return;
    //   B: if (validator != null && !validator(t)) return;
    //   C: priority / distance bookkeeping
    // Rewritten as B, A, C: the job check runs first and only once, reachability only for valid
    // candidates. Same result (CanReach changes nothing the job check reads). Any other shape: unchanged.
    public static IEnumerable<CodeInstruction> ValidateThing_Transpiler(IEnumerable<CodeInstruction> instructions, System.Reflection.Emit.ILGenerator il)
    {
        var code = instructions.ToList();
        ValidateThingReordered = false;
        try
        {
            static bool IsBrTrue(CodeInstruction c) => c.opcode == System.Reflection.Emit.OpCodes.Brtrue || c.opcode == System.Reflection.Emit.OpCodes.Brtrue_S;
            static bool IsBrFalse(CodeInstruction c) => c.opcode == System.Reflection.Emit.OpCodes.Brfalse || c.opcode == System.Reflection.Emit.OpCodes.Brfalse_S;
            var ret = System.Reflection.Emit.OpCodes.Ret;
            int iReach = code.FindIndex(c => c.operand is MethodInfo mi && mi.DeclaringType == typeof(Reachability) && mi.Name == nameof(Reachability.CanReach));
            if (iReach < 0 || iReach + 2 >= code.Count || !IsBrTrue(code[iReach + 1]) || code[iReach + 2].opcode != ret)
                throw new Exception("reachability check not found");
            int bStart = iReach + 3;
            if (bStart + 2 >= code.Count || !(code[bStart + 1].operand is FieldInfo f0 && f0.Name == "validator" && IsBrFalse(code[bStart + 2])))
                throw new Exception("job check not found after it");
            int iInv = code.FindIndex(bStart, c => c.operand is MethodInfo mi && mi.Name == "Invoke" && mi.DeclaringType == typeof(Predicate<Thing>));
            if (iInv < 0 || iInv + 2 >= code.Count || !IsBrTrue(code[iInv + 1]) || code[iInv + 2].opcode != ret)
                throw new Exception("job check call not found");
            int cStart = iInv + 3;
            System.Reflection.Emit.Label toB = (System.Reflection.Emit.Label)code[iReach + 1].operand, toC = (System.Reflection.Emit.Label)code[iInv + 1].operand;
            if (!code[bStart].labels.Contains(toB) || !code[cStart].labels.Contains(toC)) throw new Exception("branch targets differ");
            var A = code.GetRange(0, bStart);
            var B = code.GetRange(bStart, cStart - bStart);
            var C = code.GetRange(cStart, code.Count - cStart);
            for (int i = 0; i < A.Count; i++)
                if (A[i].operand is System.Reflection.Emit.Label && i != iReach + 1) throw new Exception("extra branch in the reachability part");
            foreach (var ins in A.Concat(B)) if (ins.blocks.Count > 0) throw new Exception("exception block");
            // Nothing outside A may jump into A or B except the start (only toB / toC are used, checked above).
            foreach (var ins in C)
                if (ins.operand is System.Reflection.Emit.Label l && (A.Any(x => x.labels.Contains(l)) || B.Any(x => x.labels.Contains(l))))
                    throw new Exception("jump back into the checks");
            foreach (var ins in B)
                if (ins.operand is System.Reflection.Emit.Label l && !code[cStart].labels.Contains(l)) throw new Exception("extra branch in the job part");
            // everything is checked: only now change the code
            System.Reflection.Emit.Label aStart = il.DefineLabel();
            foreach (var ins in B) if (ins.operand is System.Reflection.Emit.Label) ins.operand = aStart;
            code[iReach + 1].operand = toC;            // A passes straight on to C
            B[0].labels.Remove(toB);                   // nothing jumps to B any more
            B[0].labels.AddRange(A[0].labels);         // B is the new start
            A[0].labels.Clear();
            A[0].labels.Add(aStart);
            ValidateThingReordered = true;
            return B.Concat(A).Concat(C).ToList();
        }
        catch (Exception e)
        {
            Log.Warning("[BigMapPathing] Map-wide work search reorder not applied (game code differs): " + e.Message);
            return code;
        }
    }
}
