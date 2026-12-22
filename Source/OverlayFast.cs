using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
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
/// v0.99.13: another mod's rewrite of ThingOverlaysOnGUI that only replaces the per-thing call (Thing.DrawGUIOverlay)
/// with its own static method taking the thing (Field Tents does this to hide labels inside closed tents) no longer
/// makes this stand aside: the rewritten code is compared with the game's instruction by instruction, and if that call
/// is the only difference, the short list calls the other mod's method instead (same as NearThings, v0.77). Test
/// 2026-12-10: map labels cost 0.89 ms per frame while standing aside for it.
/// </summary>
public static class OverlayFast
{
    private const int Margin = 12, RefreshFrames = 120;
    private static AccessTools.FieldRef<List<Thing>, int>? version;
    private static List<Thing>? list;
    private static int listVersion = -1, builtFrame = -999999;
    private static Map? map;
    internal static void ForgetMap(Map m) { if (ReferenceEquals(map, m)) { map = null; list = null; } } // v1.0.23 (B10)
    private static CellRect near;
    private static readonly List<int> idx = new();
    public static long Rebuilds, Frames;
    public static int LastChecked, LastTotal;

    public static void Apply(Harmony h)
    {
        version = AccessTools.FieldRefAccess<List<Thing>, int>("_version");
        h.Patch(AccessTools.Method(typeof(ThingOverlays), nameof(ThingOverlays.ThingOverlaysOnGUI)),
            prefix: new HarmonyMethod(typeof(OverlayFast), nameof(Prefix)) { priority = Priority.Low });
    }

    private static bool Inside(CellRect inner, CellRect outer) =>
        inner.minX >= outer.minX && inner.minZ >= outer.minZ && inner.maxX <= outer.maxX && inner.maxZ <= outer.maxZ;

    private static Action<Thing>? swapDraw;
    private static string swapCheckedFor = "";
    private static bool swapOk, swapChecked;
    private static int swapCheckMs;
    public static string SwapNote = "";
    public static string Status => !BigMapPathingMod.Settings.fastOverlays ? "off" : !Rewrites.Overlays ? $"on, {Frames:N0} frames"
        : swapOk ? $"on alongside another mod ({SwapNote}), {Frames:N0} frames" : "standing aside: another mod rewrites the label drawing";

    /// <summary>True when the method has no other mod's rewrite, or one that only swaps the per-thing draw call.</summary>
    private static bool RewriteOk()
    {
        if (!Rewrites.Overlays) { swapDraw = null; return true; }
        // v1.0.55 (own audit): the patch list costs ~30-40 us and ~24 KB of garbage to read, so at most every 10 s, not every GUI event
        if (swapChecked && unchecked(Environment.TickCount - swapCheckMs) < 10000) return swapOk;
        swapChecked = true; swapCheckMs = Environment.TickCount;
        var m = AccessTools.Method(typeof(ThingOverlays), nameof(ThingOverlays.ThingOverlaysOnGUI));
        var info = Harmony.GetPatchInfo(m);
        string sig = info == null ? "" : string.Join(",", info.Transpilers.Select(t => t.owner + "/" + t.PatchMethod.Name));
        if (sig == swapCheckedFor) return swapOk;
        swapCheckedFor = sig; swapOk = false; swapDraw = null;
        try
        {
            var orig = PatchProcessor.GetOriginalInstructions(m);
            var cur = PatchProcessor.GetCurrentInstructions(m);
            if (orig.Count != cur.Count) return false;
            var draw = AccessTools.Method(typeof(Thing), nameof(Thing.DrawGUIOverlay));
            MethodInfo? other = null;
            for (int i = 0; i < orig.Count; i++)
            {
                var a = orig[i]; var b = cur[i];
                if (a.operand is MethodInfo am && am == draw && b.operand is MethodInfo bm && bm != draw)
                {
                    var ps = bm.GetParameters();
                    if (!bm.IsStatic || bm.ReturnType != typeof(void) || ps.Length != 1 || !ps[0].ParameterType.IsAssignableFrom(typeof(Thing))) return false;
                    if (other != null && other != bm) return false;
                    other = bm;
                    continue;
                }
                if (a.opcode != b.opcode) return false;
                if (a.operand is Label || b.operand is Label || a.operand is Label[] || b.operand is Label[]) { if ((a.operand == null) != (b.operand == null)) return false; continue; }
                if (a.operand is LocalBuilder la && b.operand is LocalBuilder lb) { if (la.LocalIndex != lb.LocalIndex) return false; continue; }
                if (!Equals(a.operand, b.operand)) return false;
            }
            if (other == null) return false;
            swapDraw = (Action<Thing>)Delegate.CreateDelegate(typeof(Action<Thing>), other);
            swapOk = true;
            SwapNote = $"another mod's change only replaces the per-thing label call ({other.DeclaringType?.FullName}.{other.Name}); the short list calls it too";
            Log.Message("[BigMapPathing] Faster map labels: " + SwapNote + ", so the speed-up stays on.");
            return true;
        }
        catch { swapDraw = null; return false; }
    }

    public static bool Prefix(bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!BigMapPathingMod.Settings.fastOverlays || version == null || !RewriteOk()) return true;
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
                try { if (swapDraw != null) swapDraw(thing); else thing.DrawGUIOverlay(); }
                catch (Exception ex) { Log.Error("Exception drawing ThingOverlay for " + thing?.ToString() + ": " + ex); }
            }
        }
        return false;
    }
}
