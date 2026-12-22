using System;
using System.Collections.Generic;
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
        // v1.0.34 (audit K7): per path search the game builds a door and pawn cost grid on a worker thread (every door,
        // every cost provider and every pawn on the map); the lists it walks are gathered once per tick on the main thread
        Profiler.AddAll(h, s, 2, "PathFinder", "EnsureDoorsPawnsCached", "  PathFinder.EnsureDoorsPawnsCached (door/pawn lists, once per tick)");
        doorJobSlot = Profiler.Manual(s, 2, "  PathGridDoorsBlockedJob.Execute (door and pawn costs, per path search, worker threads)");
        var doorJob = AccessTools.Method(typeof(PathGridDoorsBlockedJob), nameof(PathGridDoorsBlockedJob.Execute));
        if (doorJob != null)
            h.Patch(doorJob, prefix: new HarmonyMethod(typeof(MapProfiler), nameof(DoorJob_Prefix)) { priority = Priority.First },
                finalizer: new HarmonyMethod(typeof(MapProfiler), nameof(DoorJob_Finalizer)) { priority = Priority.Last });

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
            Profiler.AddAlways(h, s, 1, "ListerBuildings", lb, "ListerBuildings." + lb + " (anywhere)"); // v1.0.29 (audit F15): it said anywhere but only timed inside map ticks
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
        // v1.0.29 (audit F28): the per-source UpdateIncrementally timers are gone: the sources run in Parallel.ForEach on
        // worker threads, where these timers never record (findings, path data)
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
        s.PerFrame = true; // v1.0.29 (audit F1)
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
        // v1.0.29 (audit F14): other mods' patches are read once loading has finished (mods later in the load order too)
        foreach (var (t, m) in new[] { ("PawnRenderTree", "EnsureInitialized"), ("PawnRenderTree", "SetupDynamicNodes"), ("PawnRenderer", "EnsureGraphicsInitialized"), ("PawnRenderer", "RenderPawnAt"), ("DynamicDrawManager", "DrawDynamicThings"), ("OverlayDrawer", "DrawAllOverlays") })
            Profiler.AddPatchesOf(h, s, 4, AccessTools.Method(AccessTools.TypeByName(t), m), t + "." + m);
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
        // no timer on MapEdgeClipDrawer.DrawClippers: Beyond the Border switches its scenery off when it finds one there (v1.0.54)
        Profiler.AddAll(h, s, 2, "MapDrawer", "RegenerateEverythingNow");
        Profiler.AddAll(h, s, 2, typeof(Section), "RegenerateDirtyLayers", "  Section.RegenerateDirtyLayers (map mesh rebuilds)");
        Profiler.AddPatchesOf(h, s, 1, AccessTools.Method(typeof(Map), nameof(Map.MapUpdate)), "Map.MapUpdate"); // v1.0.29 (audit F14)
        // v1.0.58: the things drawn fresh each frame, by kind (3.2 ms per frame with the map zoomed all the way out), and the engine's own work
        // on the main thread after the game's frame (about 5.5 ms then; one item per draw call)
        drawScope = s;
        h.Patch(AccessTools.Method(typeof(Thing), nameof(Thing.DynamicDrawPhase)), prefix: new HarmonyMethod(typeof(MapProfiler), nameof(Drawn_Prefix)) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(MapProfiler), nameof(Drawn_Finalizer)) { priority = Priority.Last });
        Profiler.AddAlways(h, s, 1, "Waylith.Rendering.FrameRenderer", "CaptureFrame", "engine: the frame put together for the render thread");
        Profiler.AddAlways(h, s, 2, "RimWorldWaylith.Rendering.MapRenderFeature", "CaptureFrame", "  engine: map");
        Profiler.AddAlways(h, s, 3, "Waylith.Rendering.MeshDrawSubmission", "CaptureSnapshot", "    engine: map, draw calls sorted and copied");
        Profiler.AddAlways(h, s, 3, "RimWorldWaylith.Rendering.TransparentDepthOrder", "Compute", "    engine: map, see-through things put in order");
        KeptDrawing.AddTimers(s); // v1.0.59
        Profiler.AddAlways(h, s, 2, "RimWorldWaylith.Rendering.CameraCaptureFeature", "CaptureFrame", "  engine: extra cameras (reflections)");
        Profiler.AddAlways(h, s, 2, "RimWorldWaylith.Imgui.ImGuiRenderFeature", "CaptureFrame", "  engine: interface");
        Profiler.Finish(s);
    }

    private static Profiler.Scope? drawScope;
    private static readonly Dictionary<ThingDef, (Profiler.Slot time, Profiler.Slot calls)> drawn = new(); // bugcheck: ok R1 one timer per kind of thing drawn

    public static void Drawn_Prefix(DrawPhase phase, out (long at, int calls) __state) =>
        __state = phase == DrawPhase.Draw && drawScope!.Enabled() && UnityData.IsInMainThread && Current.Game?.tickManager is { Paused: false } ? (System.Diagnostics.Stopwatch.GetTimestamp(), FrameClock.DrawCalls) : default;

    public static Exception? Drawn_Finalizer(Thing __instance, (long at, int calls) __state, Exception? __exception)
    {
        if (__state.at == 0 || __instance.def == null) return __exception;
        long took = System.Diagnostics.Stopwatch.GetTimestamp() - __state.at;
        if (!drawn.TryGetValue(__instance.def, out var slot))
            drawn[__instance.def] = slot = (Profiler.Manual(drawScope!, 3, $"    drawn: {__instance.def.defName} ({__instance.GetType().Name}) [{__instance.GetType().Assembly.GetName().Name}]"),
                Profiler.Manual(drawScope!, 4, $"      draw calls it made: {__instance.def.defName}")); // v1.0.59: its "calls" are draw calls
        Profiler.Record(slot.time, took);
        slot.calls.Calls += FrameClock.DrawCalls - __state.calls;
        return __exception;
    }

    private static Profiler.Slot? doorJobSlot;
    public static void DoorJob_Prefix(out long __state) =>
        __state = doorJobSlot?.Owner?.Enabled() == true ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
    public static Exception? DoorJob_Finalizer(long __state, Exception? __exception)
    {
        if (__state != 0 && doorJobSlot != null) Profiler.Record(doorJobSlot, System.Diagnostics.Stopwatch.GetTimestamp() - __state); // Record is thread-safe (Interlocked)
        return __exception;
    }
}
