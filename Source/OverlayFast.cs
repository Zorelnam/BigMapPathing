using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.61 faster map labels. Every frame ThingOverlays.ThingOverlaysOnGUI walks every thing on the map that has a
/// label or stack count (the HasGUIOverlay list) to find the few inside the view. Here the walk only looks at the
/// things that could be on screen: every pawn (they move), plus the other things within 12 cells of the view,
/// found once and found again whenever that list changes (its change counter), the view leaves that margin, or
/// every 120 frames. The same things are drawn, in the same order, with the same checks.
/// </summary>
public static class OverlayFast
{
    private const int Margin = 12, RefreshFrames = 120;
    private static AccessTools.FieldRef<List<Thing>, int>? version;
    private static List<Thing>? list;
    private static int listVersion = -1, builtFrame = -999999;
    private static Map? map;
    private static CellRect near;
    private static readonly List<int> idx = new();
    public static long Rebuilds, Frames;
    public static int LastChecked, LastTotal;

    public static void Apply(Harmony h)
    {
        version = AccessTools.FieldRefAccess<List<Thing>, int>("_version");
        h.Patch(AccessTools.Method(typeof(ThingOverlays), nameof(ThingOverlays.ThingOverlaysOnGUI)),
            prefix: new HarmonyMethod(typeof(OverlayFast), nameof(Prefix)));
    }

    private static bool Inside(CellRect inner, CellRect outer) =>
        inner.minX >= outer.minX && inner.minZ >= outer.minZ && inner.maxX <= outer.maxX && inner.maxZ <= outer.maxZ;

    public static bool Prefix(bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!BigMapPathingMod.Settings.fastOverlays || Rewrites.Overlays || version == null) return true;
        if (Event.current.type != EventType.Repaint) return false;
        Map? m = Find.CurrentMap;
        if (m == null) return true;
        CellRect view = Find.CameraDriver.CurrentViewRect;
        List<Thing> l = m.listerThings.ThingsInGroup(ThingRequestGroup.HasGUIOverlay);
        int frame = Time.frameCount;
        if (!ReferenceEquals(l, list) || version(l) != listVersion || !ReferenceEquals(m, map) || !Inside(view, near)
            || frame - builtFrame >= RefreshFrames || frame < builtFrame)
        {
            near = view.ExpandedBy(Margin);
            idx.Clear();
            for (int i = 0; i < l.Count; i++)
            {
                Thing t = l[i];
                if (t is Pawn || near.Contains(t.Position)) idx.Add(i);
            }
            list = l; listVersion = version(l); map = m; builtFrame = frame;
            Rebuilds++;
        }
        Frames++;
        LastChecked = idx.Count; LastTotal = l.Count;
        for (int k = 0; k < idx.Count; k++)
        {
            int i = idx[k];
            if (i >= l.Count) break;
            Thing thing = l[i];
            if (view.Contains(thing.Position) && !Find.CurrentMap.fogGrid.IsFogged(thing.Position))
            {
                try { thing.DrawGUIOverlay(); }
                catch (Exception ex) { Log.Error("Exception drawing ThingOverlay for " + thing?.ToString() + ": " + ex); }
            }
        }
        return false;
    }
}
