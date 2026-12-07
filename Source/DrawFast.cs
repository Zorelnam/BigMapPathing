using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.69 map drawing.
///  1. Faster changed-section check (exact, on by default): every frame the game asks all ~4,000 map sections of a
///     1000x1000 map "did you change?", twice, through a method call each (and through every mod hook on it). Here
///     a section that hasn't changed (no change flags) is skipped without the call, which is what that call does
///     for it anyway. Only used when every other mod's hook on that call also does nothing for unchanged sections
///     (checked in their code at the first frame), and when no other mod rewrites the per-frame update itself.
///  2. Layer draw timers (frame profiler): time spent drawing each kind of map layer.
///  3. Off-screen pawn facing (trim, off by default): pawns far outside the view don't recalculate which way
///     they face after each tick; it is recalculated as soon as they come within 10 cells of the view.
/// </summary>
public static class DrawFast
{
    private static AccessTools.FieldRef<MapDrawer, Section[,]>? sectionsRef;
    private static AccessTools.FieldRef<MapDrawer, List<MapDrawLayer>>? globalRef;
    private static AccessTools.FieldRef<MapDrawer, ulong>? globalFlagsRef;
    private static Func<MapDrawer, CellRect>? viewRect;
    private static AccessTools.FieldRef<PostTickVisuals, Map>? ptvMap;
    private static int safe = -1; // -1 unknown, 0 no, 1 yes
    public static string NotSafeReason = "";
    public static long SectionCallsSkipped, FacingSkipped;

    public static void Apply(Harmony h)
    {
        sectionsRef = AccessTools.FieldRefAccess<MapDrawer, Section[,]>("sections");
        globalRef = AccessTools.FieldRefAccess<MapDrawer, List<MapDrawLayer>>("global");
        globalFlagsRef = AccessTools.FieldRefAccess<MapDrawer, ulong>("globalDirtyFlags");
        viewRect = AccessTools.MethodDelegate<Func<MapDrawer, CellRect>>(AccessTools.PropertyGetter(typeof(MapDrawer), "ViewRect"));
        h.Patch(AccessTools.Method(typeof(MapDrawer), nameof(MapDrawer.MapMeshDrawerUpdate_First)),
            prefix: new HarmonyMethod(typeof(DrawFast), nameof(Update_Prefix)) { priority = Priority.Last });
        ptvMap = AccessTools.FieldRefAccess<PostTickVisuals, Map>("map");
        h.Patch(AccessTools.Method(typeof(PostTickVisuals), nameof(PostTickVisuals.ProcessPostTickVisuals)),
            prefix: new HarmonyMethod(typeof(DrawFast), nameof(Visuals_Prefix)));
    }

    // ---------------- 1. changed-section check ----------------
    private static bool Safe()
    {
        if (safe >= 0) return safe == 1;
        safe = 0;
        try
        {
            var update = AccessTools.Method(typeof(MapDrawer), nameof(MapDrawer.MapMeshDrawerUpdate_First));
            var ui = Harmony.GetPatchInfo(update);
            if (ui != null && ui.Transpilers.Any(p => !p.owner.StartsWith("gabri.bigmappathing")))
            { NotSafeReason = "another mod rewrites the per-frame map update"; return false; }
            var tryUpdate = AccessTools.Method(typeof(Section), nameof(Section.TryUpdate));
            var info = Harmony.GetPatchInfo(tryUpdate);
            if (info != null)
            {
                if (info.Postfixes.Concat(info.Finalizers).Concat(info.Transpilers).Any(p => !p.owner.StartsWith("gabri.bigmappathing")))
                { NotSafeReason = "another mod adds code after or inside the section check"; return false; }
                foreach (var p in info.Prefixes)
                    if (!p.owner.StartsWith("gabri.bigmappathing") && !SkipsUnchanged(p.PatchMethod))
                    { NotSafeReason = $"another mod's hook on the section check ({p.owner}) may act on unchanged sections"; return false; }
            }
            safe = 1;
            return true;
        }
        catch (Exception e) { NotSafeReason = e.Message; return false; }
    }

    // A hook that starts with "if (section.dirtyFlags == 0) return;" (or "return true;") does nothing for unchanged sections.
    private static bool SkipsUnchanged(MethodInfo m)
    {
        var code = PatchProcessor.GetOriginalInstructions(m).Where(c => c.opcode != OpCodes.Nop).ToList();
        var field = AccessTools.Field(typeof(Section), nameof(Section.dirtyFlags));
        if (code.Count < 4 || code[0].opcode != OpCodes.Ldarg_0 || !(code[1].opcode == OpCodes.Ldfld && Equals(code[1].operand, field))) return false;
        if (code[2].opcode != OpCodes.Brtrue && code[2].opcode != OpCodes.Brtrue_S) return false;
        if (m.ReturnType == typeof(void)) return code[3].opcode == OpCodes.Ret;
        if (m.ReturnType == typeof(bool)) return code[3].opcode == OpCodes.Ldc_I4_1 && code.Count > 4 && code[4].opcode == OpCodes.Ret;
        return false;
    }

    public static bool Update_Prefix(MapDrawer __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!BigMapPathingMod.Settings.fastSectionScan || sectionsRef == null || !Safe()) return true;
        // the global layers: exactly as the game does it
        if (globalFlagsRef!(__instance) != 0uL)
        {
            ulong flags = globalFlagsRef(__instance);
            var global = globalRef!(__instance);
            for (int i = 0; i < global.Count; i++)
            {
                MapDrawLayer layer = global[i];
                layer.Dirty = layer.Dirty || (flags & layer.relevantChangeTypes) != 0;
                if (layer.Dirty) layer.Regenerate();
            }
        }
        CellRect view = viewRect!(__instance);
        Section[,] arr = sectionsRef(__instance);
        int nx = arr.GetLength(0), nz = arr.GetLength(1);
        bool any = false;
        long skipped = 0;
        for (int j = 0; j < nx; j++)
            for (int k = 0; k < nz; k++)
            {
                Section s = arr[j, k];
                if (s.dirtyFlags == 0uL) { skipped++; continue; }
                if (s.TryUpdate(view)) any = true;
            }
        if (!any)
        {
            for (int j = 0; j < nx; j++)
                for (int k = 0; k < nz; k++)
                {
                    Section s = arr[j, k];
                    if (s.dirtyFlags == 0uL) { skipped++; continue; }
                    if (s.TryUpdate(view)) { SectionCallsSkipped += skipped; return false; }
                }
        }
        SectionCallsSkipped += skipped;
        return false;
    }

    // ---------------- 3. off-screen pawn facing ----------------
    public static bool Visuals_Prefix(PostTickVisuals __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!BigMapPathingMod.Settings.offscreenFacing || ptvMap == null) return true;
        int ticks = Find.TickManager.TicksThisFrame;
        if (ticks <= 0) return false;
        Map map = ptvMap(__instance);
        CellRect view = Find.CameraDriver.CurrentViewRect.ExpandedBy(3);
        bool current = map == Find.CurrentMap;
        CellRect near = view.ExpandedBy(10);
        var pawns = map.mapPawns.AllPawnsSpawned;
        for (int i = 0; i < pawns.Count; i++)
        {
            Pawn p = pawns[i];
            if (current && near.Contains(p.Position)) p.ProcessPostTickVisuals(ticks, view);
            else FacingSkipped++;
        }
        return false;
    }

    // ---------------- 2. layer draw timers (frame profiler) ----------------
    private static readonly Dictionary<Type, Profiler.Slot> slots = new(); // bugcheck: ok R1 one entry per layer kind
    private static int drawDepth;

    public static void AddLayerTimers(Harmony h, Profiler.Scope s)
    {
        var types = new[] { typeof(MapDrawLayer) }.Concat(GenTypes.AllSubclasses(typeof(MapDrawLayer))).Where(t => !t.ContainsGenericParameters).ToList();
        foreach (var t in types)
            if (!t.IsAbstract) slots[t] = Profiler.Manual(s, 3, $"    draw: {t.Name} [{t.Assembly.GetName().Name}]");
        var pre = new HarmonyMethod(typeof(DrawFast), nameof(Draw_Prefix)) { priority = Priority.First };
        var fin = new HarmonyMethod(typeof(DrawFast), nameof(Draw_Finalizer)) { priority = Priority.Last };
        foreach (var t in types)
        {
            var m = t.GetMethod(nameof(MapDrawLayer.DrawLayer), BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
            if (m == null || m.IsAbstract) continue;
            try { h.Patch(m, prefix: pre, finalizer: fin); } catch { }
        }
    }

    public static void Draw_Prefix(out long __state) { __state = drawDepth++ == 0 ? Stopwatch.GetTimestamp() : 0; }

    public static Exception? Draw_Finalizer(MapDrawLayer __instance, long __state, Exception? __exception)
    {
        drawDepth--;
        if (__state != 0 && slots.TryGetValue(__instance.GetType(), out var slot)) Profiler.Record(slot, Stopwatch.GetTimestamp() - __state);
        return __exception;
    }
}
