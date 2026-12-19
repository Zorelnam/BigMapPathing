using System;
using System.Reflection;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.44 interface profiler (profile_ui.csv). At Superfast ~14 ms per frame went to things other than the
/// simulation, and the map drawing timers only covered ~3 ms of it. This times the interface: everything drawn
/// in OnGUI (colonist bar, alerts, buttons, open windows, labels over the map, readouts, letters, other mods'
/// overlays) and the per-frame interface updates. Whatever is left of a frame after this and the map drawing
/// is Unity rendering the frame. Only installed when switched on at startup.
/// </summary>
public static class UiProfiler
{
    public static void Apply(Harmony h)
    {
        var s = Profiler.NewScope("ui", "profile_ui.csv", () => BigMapPathingMod.Settings.profileUi);

        // Root.OnGUI wraps the interface; mods (camera, markers) also add their own drawing to it.
        Profiler.AddRoot(h, s, "Root.OnGUI (everything drawn in OnGUI)", AccessTools.Method(typeof(Root), "OnGUI"));
        OtherMods(h, s, typeof(Root), "OnGUI", 1);
        Profiler.AddRoot(h, s, "UIRoot_Play.UIRootOnGUI (whole interface drawing)", AccessTools.Method(typeof(UIRoot_Play), nameof(UIRoot_Play.UIRootOnGUI)));
        Profiler.AddAll(h, s, 1, "ColonistBar", "ColonistBarOnGUI", "ColonistBar.ColonistBarOnGUI (colonist bar, incl. mods replacing it)");
        Profiler.AddAll(h, s, 2, "ColonistBarColonistDrawer", "DrawColonist", "  ColonistBarColonistDrawer.DrawColonist (one portrait box: picture, mood bar, icons)");
        var pp = AccessTools.Inner(typeof(PortraitsCache), "PortraitParams");
        var rp = pp == null ? null : AccessTools.Method(pp, "RenderPortrait");
        if (rp != null) Profiler.Add(h, s, 3, "    PortraitsCache.RenderPortrait (portrait re-rendered: new, changed or flashing)", rp);
        // v1.0.7: our grouped colonist bar's drawing (~1.8 ms per frame in the end-game colony run, mostly not in DrawColonist)
        foreach (var mn in new[] { "OnGUI_Postfix", "DrawMini", "DrawWeapon", "MoodColor", "DrawCollapsedRows" })
        {
            var gm = AccessTools.Method(typeof(GroupBar), mn);
            if (gm != null) Profiler.Add(h, s, 2, $"  [BigMapPathing] grouped bar: GroupBar.{mn}", gm);
        }
        Profiler.AddAll(h, s, 3, "PortraitsCache", "Get", "    PortraitsCache.Get (portrait lookup)");
        Profiler.AddAll(h, s, 3, "Widgets", "ThingIcon", "    Widgets.ThingIcon (item icons, e.g. weapons under portraits)");
        Profiler.AddAll(h, s, 1, "AlertsReadout", "AlertsReadoutOnGUI");
        Profiler.AddAll(h, s, 1, "MainButtonsRoot", "MainButtonsOnGUI");
        Profiler.AddAll(h, s, 1, "WindowStack", "WindowStackOnGUI", "WindowStack.WindowStackOnGUI (open windows, inspect pane)");
        // v1.0.18: an open right-click menu rebuilds all its options every 4th frame (FloatMenuMakerMap.GetOptions)
        Profiler.AddAll(h, s, 2, "FloatMenuMap", "DoWindowContents", "  FloatMenuMap.DoWindowContents (open right-click menu)");
        Profiler.AddAll(h, s, 3, "FloatMenuMakerMap", "GetOptions", "    FloatMenuMakerMap.GetOptions (right-click menu options built)");
        Profiler.AddAll(h, s, 1, "MapInterface", "MapInterfaceOnGUI_BeforeMainTabs", "MapInterface.MapInterfaceOnGUI_BeforeMainTabs (labels and overlays on the map)");
        Profiler.AddAll(h, s, 2, "ThingOverlays", "ThingOverlaysOnGUI", "  ThingOverlays.ThingOverlaysOnGUI");
        // v0.61: the label drawing itself, by thing class (the rest of the row above is the walk over the list)
        foreach (var t in new[] { typeof(Thing) }.Concat(GenTypes.AllSubclasses(typeof(Thing))))
        {
            if (t.ContainsGenericParameters) continue;
            var dm = t.GetMethod("DrawGUIOverlay", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly);
            if (dm != null && !dm.IsAbstract) Profiler.Add(h, s, 3, $"    {t.Name}.DrawGUIOverlay [{t.Assembly.GetName().Name}]", dm);
        }
        // v0.53.2: the rest of MapInterfaceOnGUI_BeforeMainTabs
        Profiler.AddAll(h, s, 2, "Map", "MapOnGUI", "  Map.MapOnGUI (pawn and item labels, map-level drawing)");
        Profiler.AddAll(h, s, 2, "MapComponentUtility", "MapComponentOnGUI", "  MapComponentUtility.MapComponentOnGUI (all map components, incl. mods)");
        try
        {
            foreach (var t in GenTypes.AllSubclassesNonAbstract(typeof(MapComponent)))
            {
                var m = t.GetMethod("MapComponentOnGUI", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                if (m != null && !m.IsAbstract) Profiler.Add(h, s, 3, $"    map component: {t.Name}.MapComponentOnGUI [{t.Assembly.GetName().Name}]", m);
            }
        }
        catch (Exception e) { Log.Warning($"[BigMapPathing] Interface profiler: map components not listed ({e.Message})"); }
        Profiler.AddAll(h, s, 2, "TooltipGiverList", "DispenseAllThingTooltips", "  TooltipGiverList.DispenseAllThingTooltips (tooltips of things under the mouse)");
        Profiler.AddAll(h, s, 2, "Selector", "SelectorOnGUI_BeforeMainTabs", "  Selector.SelectorOnGUI_BeforeMainTabs");
        Profiler.AddAll(h, s, 2, "DesignatorManager", "DesignationManagerOnGUI", "  DesignatorManager.DesignationManagerOnGUI");
        Profiler.AddAll(h, s, 2, "Targeter", "TargeterOnGUI", "  Targeter.TargeterOnGUI");
        Profiler.AddAll(h, s, 2, "DragBox", "DragBoxOnGUI", "  DragBox.DragBoxOnGUI");
        Profiler.AddAll(h, s, 2, "FleckManager", "FleckManagerOnGUI", "  FleckManager.FleckManagerOnGUI");
        Profiler.AddAll(h, s, 2, "BeautyDrawer", "BeautyDrawerOnGUI", "  BeautyDrawer.BeautyDrawerOnGUI");
        Profiler.AddAll(h, s, 2, "MapGizmoUtility", "MapUIOnGUI", "  MapGizmoUtility.MapUIOnGUI");
        Profiler.AddAll(h, s, 2, "GenMapUI", "DrawPawnLabel", "  GenMapUI.DrawPawnLabel (pawn name labels)");
        Profiler.AddAll(h, s, 2, "GenMapUI", "DrawThingLabel", "  GenMapUI.DrawThingLabel (item labels)");
        Profiler.AddAll(h, s, 2, "SelectionDrawer", "DrawSelectionOverlays");
        Profiler.AddAll(h, s, 2, "EnvironmentStatsDrawer", "EnvironmentStatsOnGUI");
        Profiler.AddAll(h, s, 1, "MapInterface", "MapInterfaceOnGUI_AfterMainTabs");
        Profiler.AddAll(h, s, 1, "ResourceReadout", "ResourceReadoutOnGUI");
        Profiler.AddAll(h, s, 1, "GlobalControls", "GlobalControlsOnGUI", "GlobalControls.GlobalControlsOnGUI (date, weather, speed, play settings)");
        Profiler.AddAll(h, s, 1, "LetterStack", "LettersOnGUI");
        Profiler.AddAll(h, s, 1, "MouseoverReadout", "MouseoverReadoutOnGUI");
        Profiler.AddAll(h, s, 1, "WorldInterface", "WorldInterfaceOnGUI");
        Profiler.AddAll(h, s, 1, "ScreenshotModeHandler", "ScreenshotModesOnGUI");
        OtherMods(h, s, typeof(UIRoot_Play), nameof(UIRoot_Play.UIRootOnGUI), 1);
        OtherMods(h, s, typeof(ColonistBar), nameof(ColonistBar.ColonistBarOnGUI), 2);
        OtherMods(h, s, typeof(MapInterface), nameof(MapInterface.MapInterfaceOnGUI_BeforeMainTabs), 2);
        OtherMods(h, s, typeof(MapInterface), nameof(MapInterface.MapInterfaceOnGUI_AfterMainTabs), 2);

        Profiler.AddRoot(h, s, "UIRoot_Play.UIRootUpdate (interface updates)", AccessTools.Method(typeof(UIRoot_Play), nameof(UIRoot_Play.UIRootUpdate)));
        Profiler.AddAll(h, s, 1, "AlertsReadout", "AlertsReadoutUpdate", "AlertsReadout.AlertsReadoutUpdate (alert checks)");
        // v0.44.1: each alert's own check, by alert type and mod (vanilla checks 1/24 of all alerts per frame)
        int alerts = 0;
        foreach (var t in GenTypes.AllSubclassesNonAbstract(typeof(Alert)))
        {
            foreach (string name in new[] { "GetReport", "get_Active" })
            {
                var m = AccessTools.DeclaredMethod(t, name);
                if (m == null || m.IsAbstract) continue;
                string mod = t.Assembly == typeof(Alert).Assembly ? "" : " [" + t.Assembly.GetName().Name + "]";
                Profiler.Add(h, s, 2, $"  alert: {t.Name}.{(name == "get_Active" ? "Active" : name)}{mod}", m);
                alerts++;
            }
        }
        // v1.0.18: RimTurbo recalculates each alert at most once per tick. Vanilla rechecks 1/24 of the alerts per frame,
        // plus quest, precept and scenario alerts every 20th frame: how often is one alert recalculated twice in a frame?
        alertRepeat = Profiler.Manual(s, 2, "  [idea v1.0.18] Alert.Recalculate run again for the same alert in the same frame");
        var recalc = AccessTools.Method(typeof(Alert), nameof(Alert.Recalculate));
        if (recalc != null)
        {
            Profiler.Add(h, s, 2, "  Alert.Recalculate (all alerts)", recalc);
            h.Patch(recalc, prefix: new HarmonyMethod(typeof(UiProfiler), nameof(Recalc_Prefix)) { priority = Priority.First },
                finalizer: new HarmonyMethod(typeof(UiProfiler), nameof(Recalc_Finalizer)) { priority = Priority.Last });
        }
        Profiler.AddAll(h, s, 1, "MapInterface", "MapInterfaceUpdate");
        Profiler.AddAll(h, s, 1, "WorldInterface", "WorldInterfaceUpdate");
        Profiler.AddAll(h, s, 1, "WindowStack", "WindowsUpdate");
        OtherMods(h, s, typeof(UIRoot_Play), nameof(UIRoot_Play.UIRootUpdate), 1);

        Profiler.AddRoot(h, s, "CameraDriver.Update (camera)", AccessTools.Method(typeof(CameraDriver), "Update"));
        Profiler.Finish(s);
    }

    private static Profiler.Slot? alertRepeat;
    private static readonly System.Collections.Generic.HashSet<Alert> recalcSeen = new(); // bugcheck: ok R1 cleared every frame
    private static int recalcFrame = -1;

    public static void Recalc_Prefix(Alert __instance, out long __state)
    {
        __state = 0;
        if (__instance == null || alertRepeat?.Owner?.Enabled() != true || !UnityData.IsInMainThread) return;
        int frame = UnityEngine.Time.frameCount;
        if (frame != recalcFrame) { recalcSeen.Clear(); recalcFrame = frame; }
        if (!recalcSeen.Add(__instance)) __state = System.Diagnostics.Stopwatch.GetTimestamp();
    }

    public static System.Exception? Recalc_Finalizer(long __state, System.Exception? __exception)
    {
        if (__state != 0 && alertRepeat != null) Profiler.Record(alertRepeat, System.Diagnostics.Stopwatch.GetTimestamp() - __state);
        return __exception;
    }

    // Each other mod's patch on these methods gets its own row, named by mod.
    private static void OtherMods(Harmony h, Profiler.Scope s, System.Type type, string method, int depth)
    {
        try
        {
            var info = Harmony.GetPatchInfo(AccessTools.Method(type, method));
            if (info == null) return;
            foreach (var p in info.Prefixes.Concat(info.Postfixes).Concat(info.Finalizers))
            {
                if (p.owner.StartsWith("gabri.bigmappathing")) continue;
                Profiler.Add(h, s, depth, new string(' ', 2 * (depth - 1)) + $"[patch by {p.owner}] {type.Name}.{method}: {p.PatchMethod.DeclaringType?.Name}.{p.PatchMethod.Name}", p.PatchMethod);
            }
        }
        catch { }
    }
}
