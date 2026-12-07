using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Verse;
using RimWorld;

namespace BigMapPathing;

/// <summary>
/// Map pre/post tick profile (scope "map" → profile_map.csv). Every system called from
/// Map.MapPreTick / Map.MapPostTick (1.7 source), plus every MapComponent subclass that
/// overrides MapComponentTick (that's where mods hook their per-map logic).
/// Cheap: these run once per map per tick.
/// </summary>
public static class MapProfiler
{
    public static Profiler.Scope Scope = null!;
    public static string Status => Scope?.Status ?? "not applied";

    public static void Apply(Harmony h)
    {
        var s = Scope = Profiler.NewScope("map", "profile_map.csv", () => BigMapPathingMod.Settings.profileMap);

        Profiler.AddRoot(h, s, "Map.MapPreTick", AccessTools.Method(typeof(Map), nameof(Map.MapPreTick)));
        Profiler.AddRoot(h, s, "Map.MapPostTick", AccessTools.Method(typeof(Map), nameof(Map.MapPostTick)));

        // Resolve each system through the Map field's actual type, so namespaces don't matter.
        void F(string field, string method)
        {
            var fi = AccessTools.Field(typeof(Map), field);
            if (fi == null) { Profiler.AddAll(h, s, 1, field, method); return; }
            Profiler.AddAll(h, s, 1, fi.FieldType, method, field + "." + method);
        }

        // MapPreTick
        F("itemAvailability", "Tick");
        F("listerHaulables", "ListerHaulablesTick");
        F("autoBuildRoofAreaSetter", "AutoBuildRoofAreaSetterTick_First");
        F("roofCollapseBufferResolver", "CollapseRoofsMarkedToCollapse");
        F("windManager", "WindManagerTick");
        F("mapTemperature", "MapTemperatureTick");
        F("temporaryThingDrawer", "Tick");
        F("pathFinder", "PathFinderTick");

        // MapPostTick
        F("wildAnimalSpawner", "WildAnimalSpawnerTick");
        F("wildPlantSpawner", "WildPlantSpawnerTick");
        F("powerNetManager", "PowerNetsTick");
        F("steadyEnvironmentEffects", "SteadyEnvironmentEffectsTick");
        // v0.61: what a ground weather cell visit costs
        Profiler.AddAll(h, s, 2, "SteadyEnvironmentEffects", "DoCellSteadyEffects", "  SteadyEnvironmentEffects.DoCellSteadyEffects (one cell visit)");
        Profiler.AddAll(h, s, 3, "SteadyEnvironmentEffects", "TryDoDeteriorate", "    SteadyEnvironmentEffects.TryDoDeteriorate");
        Profiler.AddAll(h, s, 3, "SteadyEnvironmentEffects", "AddFallenSnowAt", "    SteadyEnvironmentEffects.AddFallenSnowAt");
        Profiler.AddAll(h, s, 3, "GameConditionManager", "DoSteadyEffects", "    GameConditionManager.DoSteadyEffects (game conditions)");
        Profiler.AddAll(h, s, 3, "GasUtility", "DoSteadyEffects", "    GasUtility.DoSteadyEffects (gas)");
        Profiler.AddAll(h, s, 3, "WeatherBuildupUtility", "AddSnowRadial", "    WeatherBuildupUtility.AddSnowRadial");
        Profiler.AddPatchesOf(h, s, 3, AccessTools.Method(typeof(SteadyEnvironmentEffects), "DoCellSteadyEffects"), "SteadyEnvironmentEffects.DoCellSteadyEffects");
        // v0.61: "colony buildings by kind" lookups (each walks every colony building)
        foreach (var lb in new[] { "ColonistsHaveBuilding", "ColonistsHaveBuildingWithPowerOn", "ColonistsHaveResearchBench", "AllBuildingsColonistOfDef", "AllBuildingsColonistOfGroup" })
            Profiler.AddAll(h, s, 1, "ListerBuildings", lb, "ListerBuildings." + lb + " (anywhere)");
        F("tempTerrain", "Tick");
        F("gasGrid", "Tick");
        F("pollutionGrid", "PollutionTick");
        F("deferredSpawner", "DeferredSpawnerTick");
        F("lordManager", "LordManagerTick");
        F("passingShipManager", "PassingShipManagerTick");
        F("lordsStarter", "VoluntarilyJoinableLordsStarterTick");
        F("gameConditionManager", "GameConditionManagerTick");
        F("weatherManager", "WeatherManagerTick");
        F("resourceCounter", "ResourceCounterTick");
        F("weatherDecider", "WeatherDeciderTick");
        F("fireWatcher", "FireWatcherTick");
        F("waterBodyTracker", "Tick");
        F("flecks", "FleckManagerTick");
        F("effecterMaintainer", "EffecterMaintainerTick");
        Profiler.AddAll(h, s, 1, "MapComponentUtility", "MapComponentTick", "MapComponentUtility.MapComponentTick (all map components)");
        // v0.25: the rest of MapPostTick: tile mutators (map features like glaciers, caves, coasts),
        // the debug drawer, and other mods' patches on the map tick.
        F("debugDrawer", "DebugDrawerTick");
        foreach (Type t in typeof(TileMutatorWorker).AllSubclassesNonAbstract().OrderBy(t => t.FullName))
        {
            MethodInfo? m = null;
            try { m = t.GetMethod("Tick", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly); }
            catch { }
            if (m != null) Profiler.Add(h, s, 1, $"{t.Name}.Tick (tile mutator) [{t.Assembly.GetName().Name}]", m);
        }
        // v0.25: path-cost upkeep per data source (GatherData jumped to 220 ms/s during a shambler fight).
        Profiler.AddAll(h, s, 2, typeof(PathFinderMapData), "GatherData", "  PathFinderMapData.GatherData (path-cost upkeep)");
        foreach (Type t in GenTypes.AllTypes.Where(t => typeof(IPathFinderDataSource).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface && !t.ContainsGenericParameters).OrderBy(t => t.FullName))
        {
            MethodInfo? m = null;
            try { m = t.GetMethod("UpdateIncrementally", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly); }
            catch { }
            if (m != null) Profiler.Add(h, s, 3, $"    {t.Name}.UpdateIncrementally [{t.Assembly.GetName().Name}]", m);
        }
        Profiler.AddPatchesOf(h, s, 1, AccessTools.Method(typeof(Map), nameof(Map.MapPostTick)), "MapPostTick");
        // Our own map-tick work too (it was the hidden 45 ms hitch until v0.25.2).
        Profiler.Add(h, s, 1, "[BigMapPathing] all map-tick trims (MapPostTick postfix)", AccessTools.Method(typeof(WorldTrims), nameof(WorldTrims.MapPostTick_Postfix)));
        Profiler.Add(h, s, 1, "[BigMapPathing]   plant thinning", AccessTools.Method(typeof(WorldTrims), "ThinTick"));
        Profiler.Add(h, s, 1, "[BigMapPathing]   corpse cleanup", AccessTools.Method(typeof(WorldTrims), "CorpseTick"));
        Profiler.Add(h, s, 1, "[BigMapPathing]   herd simulation", AccessTools.Method(typeof(HerdLod), nameof(HerdLod.MapTick)));
        Profiler.Add(h, s, 1, "[BigMapPathing]   wander jumps", AccessTools.Method(typeof(WanderJump), nameof(WanderJump.MapTick)));
        Profiler.AddPatchesOf(h, s, 1, AccessTools.Method(typeof(Map), nameof(Map.MapPreTick)), "MapPreTick");

        // Each map component type that overrides MapComponentTick, vanilla and modded.
        foreach (Type t in typeof(MapComponent).AllSubclassesNonAbstract().OrderBy(t => t.FullName))
        {
            MethodInfo? m = null;
            try { m = t.GetMethod("MapComponentTick", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null); }
            catch { }
            if (m == null) continue;
            string mod = t.Assembly.GetName().Name ?? "?";
            Profiler.Add(h, s, 2, $"{t.Name}.MapComponentTick [{mod}]", m);
        }

        Profiler.Finish(s);
    }

    /// <summary>
    /// Per-frame map update (scope "frame" → profile_frame.csv). Runs once per rendered frame, not
    /// per tick; msPerTick is the frame cost spread over the ticks simulated, i.e. what it takes
    /// away from TPS. Includes the lighting (glow grid) update.
    /// </summary>
    public static void ApplyFrame(Harmony h)
    {
        var s = Profiler.NewScope("frame", "profile_frame.csv", () => BigMapPathingMod.Settings.profileFrame);
        Profiler.AddRoot(h, s, "Map.MapUpdate (per frame)", AccessTools.Method(typeof(Map), nameof(Map.MapUpdate)));
        void F(string field, string method)
        {
            var fi = AccessTools.Field(typeof(Map), field);
            if (fi == null) { s.missing.Add(field + "." + method); return; }
            Profiler.AddAll(h, s, 1, fi.FieldType, method, field + "." + method);
        }
        F("skyManager", "SkyManagerUpdate");
        F("powerNetManager", "UpdatePowerNetsAndConnections_First");
        F("regionGrid", "UpdateClean");
        F("regionAndRoomUpdater", "TryRebuildDirtyRegionsAndRooms");
        F("glowGrid", "GlowGridUpdate_First");
        F("lordManager", "LordManagerUpdate");
        F("postTickVisuals", "ProcessPostTickVisuals");
        F("mapDrawer", "MapMeshDrawerUpdate_First");
        F("mapDrawer", "DrawMapMesh");
        F("dynamicDrawManager", "DrawDynamicThings");
        // v0.29: inside DrawDynamicThings (1.43 s frame when 101 shamblers arrived): first-time graphics setup per pawn.
        Profiler.AddAll(h, s, 2, "DynamicDrawManager", "PreDrawVisibleThings", "  DynamicDrawManager.PreDrawVisibleThings");
        Profiler.AddAll(h, s, 2, "DynamicDrawManager", "ComputeCulledThings", "  DynamicDrawManager.ComputeCulledThings");
        // v0.61: inside it: the record loop (where the on-screen cache works), the visibility job and the rest, and how many things
        CullCache.SlotLoop = Profiler.Manual(s, 3, "    record loop (one record per live-drawn thing)");
        CullCache.SlotRest = Profiler.Manual(s, 3, "    visibility job (all records) + rest");
        CullCache.SlotThings = Profiler.Manual(s, 3, "    live-drawn things checked (calls = things)");
        // v0.69: time spent drawing each kind of map layer
        DrawFast.AddLayerTimers(h, s);
        // v0.64.2: the zoomed-out pawn markers
        Profiler.Add(h, s, 2, "  [BigMapPathing] pawn markers (zoomed out)", AccessTools.Method(typeof(CameraFeatures), nameof(CameraFeatures.Draw_Postfix)));
        // v0.61: every map section layer rebuild, by layer kind (the game rebuilds only sections on screen)
        foreach (var t in GenTypes.AllSubclasses(typeof(SectionLayer)))
        {
            var rm = t.GetMethod("Regenerate", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly);
            if (rm != null && !t.ContainsGenericParameters) Profiler.Add(h, s, 3, $"    section rebuild: {t.Name} [{t.Assembly.GetName().Name}]", rm);
        }
        Profiler.AddAll(h, s, 2, "DynamicDrawManager", "DrawSilhouettes", "  DynamicDrawManager.DrawSilhouettes");
        Profiler.AddAll(h, s, 3, "PawnRenderTree", "EnsureInitialized", "    PawnRenderTree.EnsureInitialized (first-time pawn graphics)");
        Profiler.AddAll(h, s, 3, "PawnRenderTree", "SetupDynamicNodes", "    PawnRenderTree.SetupDynamicNodes");
        Profiler.AddAll(h, s, 3, "PawnRenderer", "EnsureGraphicsInitialized", "    PawnRenderer.EnsureGraphicsInitialized");
        Profiler.AddAll(h, s, 3, "PawnRenderer", "RenderPawnAt", "    PawnRenderer.RenderPawnAt");
        Profiler.AddAll(h, s, 3, "PawnRenderer", "RenderCache", "    PawnRenderer.RenderCache (portraits/cached renders)");
        try
        {
            foreach (var (t, m) in new[] { ("PawnRenderTree", "EnsureInitialized"), ("PawnRenderTree", "SetupDynamicNodes"), ("PawnRenderer", "EnsureGraphicsInitialized"), ("PawnRenderer", "RenderPawnAt"), ("DynamicDrawManager", "DrawDynamicThings"), ("OverlayDrawer", "DrawAllOverlays") })
            {
                var mi = AccessTools.Method(AccessTools.TypeByName(t), m);
                var info = mi == null ? null : Harmony.GetPatchInfo(mi);
                if (info == null) continue;
                foreach (var p in info.Prefixes.Concat(info.Postfixes).Concat(info.Finalizers))
                {
                    if (p.owner == "gabri.bigmappathing") continue;
                    Profiler.Add(h, s, 4, $"      [patch by {p.owner}] {t}.{m}: {p.PatchMethod.DeclaringType?.Name}.{p.PatchMethod.Name}", p.PatchMethod);
                }
            }
        }
        catch { }
        F("designationManager", "DrawDesignations");
        F("overlayDrawer", "DrawAllOverlays");
        F("flecks", "FleckManagerDraw");
        F("areaManager", "AreaManagerUpdate");
        F("weatherManager", "WeatherManagerUpdate");
        F("flecks", "FleckManagerUpdate");
        Profiler.AddAll(h, s, 1, "MapComponentUtility", "MapComponentUpdate", "MapComponentUtility.MapComponentUpdate (all map components)");
        // v0.16: the rest of MapUpdate, plus other mods' patches on it
        F("gameConditionManager", "GameConditionManagerDraw");
        F("temporaryThingDrawer", "Draw");
        F("waterInfo", "SetTextures");
        F("avoidGrid", "DebugDrawOnMap");
        Profiler.AddAll(h, s, 1, "GlobalRendererUtility", "UpdateGlobalShadersParams");
        Profiler.AddAll(h, s, 1, "PlantFallColors", "SetFallShaderGlobals");
        Profiler.AddAll(h, s, 1, "MapEdgeClipDrawer", "DrawClippers");
        Profiler.AddAll(h, s, 2, "MapDrawer", "RegenerateEverythingNow");
        Profiler.AddAll(h, s, 2, "Section", "RegenerateDirtyLayers", "  Section.RegenerateDirtyLayers (map mesh rebuilds)");
        try
        {
            var info = Harmony.GetPatchInfo(AccessTools.Method(typeof(Map), nameof(Map.MapUpdate)));
            if (info != null)
                foreach (var p in info.Prefixes.Concat(info.Postfixes).Concat(info.Finalizers))
                {
                    if (p.owner == "gabri.bigmappathing") continue;
                    Profiler.Add(h, s, 1, $"[patch by {p.owner}] {p.PatchMethod.DeclaringType?.Name}.{p.PatchMethod.Name}", p.PatchMethod);
                }
        }
        catch { }
        Profiler.Finish(s);
    }
}
