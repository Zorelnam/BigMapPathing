using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.48 tidy screen (all off by default, Interface tab). Hide map labels and status icons by kind, and resource
/// categories in the readout on the left. Anything hidden comes back for the thing under the mouse, while the
/// camera is zoomed all the way in (optional), or while the reveal key (Left Alt) is held. Skipping a hidden label
/// or icon also skips its drawing work, so on big maps with hundreds of item stacks the screen gets cheaper too.
/// </summary>
public static class ScreenTidy
{
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    private static int mouseFrame = -1;
    private static IntVec3 mouseCell;
    private static bool revealAll, keyOk = true;
    public static long Hidden;

    private static AccessTools.FieldRef<ResourceReadout, Vector2>? scrollRef;
    private static AccessTools.FieldRef<ResourceReadout, float>? heightRef;
    private static readonly HashSet<ThingCategoryDef> hiddenCats = new();
    private static int hiddenCatsVersion = -1;
    public static int CatsVersion; // bumped by the settings window

    public static void Apply(Harmony h)
    {
        void Pre(Type t, string m, string prefix)
        {
            var mi = AccessTools.Method(t, m);
            if (mi != null) h.Patch(mi, prefix: new HarmonyMethod(typeof(ScreenTidy), prefix) { priority = Priority.High });
        }
        Pre(typeof(Pawn), nameof(Pawn.DrawGUIOverlay), nameof(PawnLabel_Prefix));
        Pre(typeof(Thing), nameof(Thing.DrawGUIOverlay), nameof(ThingLabel_Prefix));
        Pre(typeof(Building_Bed), nameof(Building_Bed.DrawGUIOverlay), nameof(BedLabel_Prefix));
        Pre(typeof(OverlayDrawer), "RenderNeedsPowerOverlay", nameof(PowerIcon_Prefix));
        Pre(typeof(OverlayDrawer), "RenderPowerOffOverlay", nameof(PowerIcon_Prefix));
        Pre(typeof(OverlayDrawer), "RenderOutOfFuelOverlay", nameof(FuelIcon_Prefix));
        Pre(typeof(OverlayDrawer), "RenderForbiddenRefuelOverlay", nameof(FuelIcon_Prefix));
        Pre(typeof(OverlayDrawer), "RenderForbiddenOverlay", nameof(ForbiddenIcon_Prefix));
        Pre(typeof(OverlayDrawer), "RenderForbiddenBigOverlay", nameof(ForbiddenIcon_Prefix));
        scrollRef = AccessTools.FieldRefAccess<ResourceReadout, Vector2>("scrollPosition");
        heightRef = AccessTools.FieldRefAccess<ResourceReadout, float>("lastDrawnHeight");
        Pre(typeof(Listing_ResourceReadout), "DoCategory", nameof(ReadoutCategory_Prefix));
        Pre(typeof(Listing_ResourceReadout), "DoThingDef", nameof(ReadoutThing_Prefix));
        Pre(typeof(ResourceReadout), "DoReadoutSimple", nameof(ReadoutSimple_Prefix));
    }

    // ---------------- reveal rules ----------------
    private static void Refresh()
    {
        if (mouseFrame == Time.frameCount) return;
        mouseFrame = Time.frameCount;
        mouseCell = UI.MouseCell();
        revealAll = S.tidyRevealZoomedIn && Find.CameraDriver != null && Find.CameraDriver.CurrentZoom == CameraZoomRange.Closest;
    }

    // v1.0.0 (player: Left Alt did nothing): the interface event says whether Alt is held (the polled key state may not
    // work on this engine). v1.0.2 review: asked on every call, not once a frame. Status icons are drawn with the map,
    // before the interface, where there is no interface event; the frame's first answer came from there and also
    // decided the labels drawn later in the interface. Outside the interface the last interface event's answer is used.
    private static bool lastAlt;
    private static bool AltHeld()
    {
        if (!S.tidyRevealKey) return false;
        var ev = Event.current;
        if (ev != null) lastAlt = ev.alt;
        if (lastAlt) return true;
        if (!keyOk) return false;
        try { return Input.GetKey(KeyCode.LeftAlt); }
        catch { keyOk = false; return false; } // the engine layer may not support polling keys: then only hover and zoom reveal
    }

    private static bool Show(Thing t)
    {
        Refresh();
        if (revealAll || AltHeld()) return true;
        if (t.Spawned && (t.Position == mouseCell || (t.def.size.x * t.def.size.z > 1 && t.OccupiedRect().Contains(mouseCell)))) return true;
        Hidden++;
        return false;
    }

    // ---------------- labels ----------------
    public static bool PawnLabel_Prefix(Pawn __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!S.tidyOn) return true;
        Pawn p = __instance;
        bool hide;
        Faction? player = Faction.OfPlayerSilentFail;
        if (p.IsPrisonerOfColony || p.IsSlaveOfColony) hide = S.tidyHidePrisoners;
        else if (p.Faction != null && p.Faction == player) hide = p.RaceProps.Animal ? S.tidyHideColonyAnimals : S.tidyHideColonists;
        else if (player != null && p.HostileTo(player)) hide = S.tidyHideHostiles;
        else hide = S.tidyHideVisitors;
        return !hide || Show(p);
    }

    public static bool ThingLabel_Prefix(Thing __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!S.tidyOn || !S.tidyHideItemLabels || __instance.def.category != ThingCategory.Item) return true;
        return Show(__instance);
    }

    public static bool BedLabel_Prefix(Thing __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!S.tidyOn || !S.tidyHideBedLabels) return true;
        return Show(__instance);
    }

    // ---------------- status icons ----------------
    public static bool PowerIcon_Prefix(Thing t, bool __runOriginal) => __runOriginal && (!S.tidyOn || !S.tidyHidePowerIcons || Show(t));
    public static bool FuelIcon_Prefix(Thing t, bool __runOriginal) => __runOriginal && (!S.tidyOn || !S.tidyHideFuelIcons || Show(t));
    public static bool ForbiddenIcon_Prefix(Thing t, bool __runOriginal) => __runOriginal && (!S.tidyOn || !S.tidyHideForbiddenIcons || Show(t));

    // ---------------- resource readout ----------------
    private static void SyncCats()
    {
        if (hiddenCatsVersion == CatsVersion) return;
        hiddenCatsVersion = CatsVersion;
        hiddenCats.Clear();
        foreach (string n in S.tidyHiddenCats)
        {
            var d = DefDatabase<ThingCategoryDef>.GetNamedSilentFail(n);
            if (d != null) hiddenCats.Add(d);
        }
    }

    private static bool CatHidden(ThingCategoryDef? c)
    {
        for (int guard = 0; c != null && guard < 20; guard++, c = c.parent)
            if (hiddenCats.Contains(c)) return true;
        return false;
    }

    private static bool ThingHidden(ThingDef d)
    {
        var cats = d.thingCategories;
        if (cats == null || cats.Count == 0) return false;
        for (int i = 0; i < cats.Count; i++) if (!CatHidden(cats[i])) return false; // shown if any of its categories is shown
        return true;
    }

    public static bool ReadoutCategory_Prefix(TreeNode_ThingCategory node, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!S.tidyOn || S.tidyHiddenCats.Count == 0) return true;
        SyncCats();
        return !hiddenCats.Contains(node.catDef);
    }

    public static bool ReadoutThing_Prefix(ThingDef thingDef, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!S.tidyOn || S.tidyHiddenCats.Count == 0) return true;
        SyncCats();
        return !ThingHidden(thingDef);
    }

    // The simple (uncategorized) readout lists every counted resource; hidden ones are left out without gaps.
    public static bool ReadoutSimple_Prefix(ResourceReadout __instance, Rect rect, float outRectHeight, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!S.tidyOn || S.tidyHiddenCats.Count == 0 || scrollRef == null || heightRef == null || Find.CurrentMap == null) return true;
        SyncCats();
        Vector2 scroll = scrollRef(__instance);
        Widgets.BeginGroup(rect);
        Text.Anchor = TextAnchor.MiddleLeft;
        float y = 0f;
        foreach (var kv in Find.CurrentMap.resourceCounter.AllCountedAmounts)
        {
            if ((kv.Value <= 0 && !kv.Key.resourceReadoutAlwaysShow) || ThingHidden(kv.Key)) continue;
            Rect row = new Rect(0f, y, 999f, 24f);
            if (row.yMax >= scroll.y && row.y <= scroll.y + outRectHeight) __instance.DrawResourceSimple(row, kv.Key);
            y += 24f;
        }
        Text.Anchor = TextAnchor.UpperLeft;
        heightRef(__instance) = y;
        Widgets.EndGroup();
        return false;
    }

    /// <summary>Categories shown in the settings: the readout's roots and their sub-categories.</summary>
    public static IEnumerable<(ThingCategoryDef cat, int depth)> ReadoutCategories()
    {
        foreach (var root in DefDatabase<ThingCategoryDef>.AllDefs)
        {
            if (!root.resourceReadoutRoot) continue;
            foreach (var x in Walk(root, 0)) yield return x;
        }
    }

    private static IEnumerable<(ThingCategoryDef, int)> Walk(ThingCategoryDef c, int depth)
    {
        yield return (c, depth);
        if (depth >= 2 || c.childCategories == null) yield break;
        foreach (var ch in c.childCategories)
            foreach (var x in Walk(ch, depth + 1)) yield return x;
    }
}
