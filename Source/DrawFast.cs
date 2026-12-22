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
    public static long Rebuilds; // every section layer rebuild (for the self-check)
    public static readonly Guard GScan = Guard.Add("Faster changed-map check");
    public static readonly Guard GDraw = Guard.Add("Draw only the map near the view");
    private static AccessTools.FieldRef<Section, List<SectionLayer_Dynamic>>? dynRef;

    /// <summary>One line for the Overview tab's status list.</summary>
    public static string Status(Guard g)
    {
        bool scan = g == GScan;
        if (!(scan ? BigMapPathingMod.Settings.fastSectionScan : BigMapPathingMod.Settings.fastMapDraw)) return "off in settings";
        if (!g.Active) return "turned itself off: " + g.Tripped;
        int st = scan ? safe : drawSafe;
        if (st < 0) return "waiting for a map";
        if (st == 0) return "off: " + (scan ? NotSafeReason : DrawNotSafeReason);
        return BigMapPathingMod.Settings.selfChecks ? $"on, {g.Checks} self-checks passed" : "on (self-checks off)";
    }

    public static void Apply(Harmony h)
    {
        GScan.StatusText = () => Status(GScan); GDraw.StatusText = () => Status(GDraw);
        sectionsRef = AccessTools.FieldRefAccess<MapDrawer, Section[,]>("sections");
        dynRef = AccessTools.FieldRefAccess<Section, List<SectionLayer_Dynamic>>("dynamic");
        globalRef = AccessTools.FieldRefAccess<MapDrawer, List<MapDrawLayer>>("global");
        globalFlagsRef = AccessTools.FieldRefAccess<MapDrawer, ulong>("globalDirtyFlags");
        viewRect = AccessTools.MethodDelegate<Func<MapDrawer, CellRect>>(AccessTools.PropertyGetter(typeof(MapDrawer), "ViewRect"));
        h.Patch(AccessTools.Method(typeof(MapDrawer), nameof(MapDrawer.MapMeshDrawerUpdate_First)),
            prefix: new HarmonyMethod(typeof(DrawFast), nameof(Update_Prefix)) { priority = Priority.Last });
        h.Patch(AccessTools.Method(typeof(MapDrawer), nameof(MapDrawer.DrawMapMesh)),
            prefix: new HarmonyMethod(typeof(DrawFast), nameof(DrawMesh_Prefix)) { priority = Priority.Last });
        // a section's drawing bounds are recomputed whenever its layers are rebuilt: note how far they reach
        var noted = new HarmonyMethod(typeof(DrawFast), nameof(Rebuilt_Postfix));
        foreach (var name in new[] { "RegenerateSingleLayer", "RegenerateAllLayers", "RegenerateDirtyLayers" })
        {
            var m = AccessTools.Method(typeof(Section), name);
            if (m != null) h.Patch(m, postfix: noted);
            else { drawSafe = 0; DrawNotSafeReason = "the game's section rebuild code looks different"; }
        }
        ptvMap = AccessTools.FieldRefAccess<PostTickVisuals, Map>("map");
        h.Patch(AccessTools.Method(typeof(PostTickVisuals), nameof(PostTickVisuals.ProcessPostTickVisuals)),
            prefix: new HarmonyMethod(typeof(DrawFast), nameof(Visuals_Prefix)));
    }

    // ---------------- 1. changed-section check ----------------
    private static int safeCheckMs;
    private static string safeSig = "";
    private static List<MethodBase> safeWatched = new();
    private static bool Safe()
    {
        if (safe == 1 && unchecked(Environment.TickCount - safeCheckMs) > 10000) // v1.0.48: mods that patch during play, like DrawSafe
        {
            safeCheckMs = Environment.TickCount;
            if (Sig(safeWatched) != safeSig) safe = -1;
        }
        if (safe >= 0) return safe == 1;
        safe = 0;
        safeCheckMs = Environment.TickCount;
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
            safeWatched = new List<MethodBase> { update, tryUpdate };
            safeSig = Sig(safeWatched);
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
        if (!BigMapPathingMod.Settings.fastSectionScan || sectionsRef == null || !GScan.Active || !Safe()) return true;
        bool check = GScan.Due(); // this frame, unchanged sections get the game's call too, and must do nothing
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
                if (s.dirtyFlags == 0uL)
                {
                    if (!check) { skipped++; continue; }
                    long before = Rebuilds;
                    bool r = s.TryUpdate(view);
                    if (r || Rebuilds != before) GScan.Trip($"an unchanged section at {s.botLeft} was redrawn by the game's check (a mod changes what it does)");
                    if (r) any = true;
                    NoteUpdated(s);
                    continue;
                }
                if (s.TryUpdate(view)) any = true;
                NoteUpdated(s);
            }
        if (!any)
        {
            for (int j = 0; j < nx; j++)
                for (int k = 0; k < nz; k++)
                {
                    Section s = arr[j, k];
                    if (s.dirtyFlags == 0uL) { skipped++; continue; }
                    bool done = s.TryUpdate(view);
                    NoteUpdated(s);
                    if (done) { SectionCallsSkipped += skipped; return false; }
                }
        }
        SectionCallsSkipped += skipped;
        return false;
    }

    // ---------------- 4. v0.70 draw only the sections near the view (exact) ----------------
    // The game walks every section each frame: sections whose bounds touch the view draw all their layers; every
    // other section asks its "dynamic" layers whether to draw anyway. In vanilla those are the sun and edge
    // shadows, which say yes only if the section touches the shadow view rect (the view stretched toward the sun's
    // shadows). So outside a box around both (the view widened by the largest amount any section's bounds stick
    // out of its own cells, and the shadow view rect) nothing is drawn, and only that box is walked, in the same
    // order. Used only while every dynamic layer is one of those two and no other mod hooks into the walk.
    private static int drawSafe = -1;
    private static readonly Type? sunType = AccessTools.TypeByName("Verse.SectionLayer_SunShadows");
    private static readonly Type? edgeType = AccessTools.TypeByName("Verse.SectionLayer_EdgeShadows");
    private static Func<Map, CellRect, CellRect>? shadowRect;
    public static string DrawNotSafeReason = "";
    public static long SectionsNotVisited;
    public static Profiler.Slot? SlotGlobal, SlotReach, SlotWalk;
    private static int reach, reachFrame = -999999;
    private static MapDrawer? reachFor;
    internal static void ForgetMap(Map map) { if (ReferenceEquals(reachFor, map.mapDrawer)) reachFor = null; } // v1.0.23 (B10)

    // how far a section's drawing bounds reach beyond its own 17x17 cells
    private static int Reach(Section sec)
    {
        CellRect b = sec.Bounds;
        int x = sec.botLeft.x, z = sec.botLeft.z;
        return Math.Max(Math.Max(x - b.minX, b.maxX - (x + Section.Size - 1)), Math.Max(z - b.minZ, b.maxZ - (z + Section.Size - 1)));
    }

    internal static void NoteUpdated(Section sec) { int r = Reach(sec); if (r > reach) reach = r; }
    public static void Rebuilt_Postfix(Section __instance) { Rebuilds++; NoteUpdated(__instance); }

    private static int extraMargin;
    private static bool watched; // a mod layer whose reach couldn't be read: only safe while the self-check watches it

    /// <summary>Recognises an off-screen check that only asks "does my section overlap the view, widened by a fixed
    /// number of cells and stretched toward the sun shadow side like the game's sun shadows?" (for example
    /// <c>view.ExpandedBy(8)</c>, then the GenCelestial light vector, then <c>section.CellRect.Overlaps(rect)</c>).
    /// Returns that number of cells, or -1 when the code does anything else.</summary>
    internal static int NearViewMargin(MethodInfo m)
    {
        try
        {
            var code = PatchProcessor.GetOriginalInstructions(m).Where(c => c.opcode != OpCodes.Nop).ToList();
            int margin = 0, expands = 0, lights = 0, floors = 0, ceils = 0, overlaps = 0;
            for (int i = 0; i < code.Count; i++)
            {
                var c = code[i]; var op = c.opcode;
                if (op == OpCodes.Call || op == OpCodes.Callvirt)
                {
                    if (!(c.operand is MethodInfo mi)) return -1;
                    string name = mi.DeclaringType?.FullName + "::" + mi.Name;
                    switch (name)
                    {
                        case "Verse.MapDrawLayer::get_Map": case "Verse.CellRect::op_Inequality": case "Verse.CellRect::op_Equality":
                        case "Verse.Section::get_CellRect": break;
                        case "Verse.CellRect::ExpandedBy":
                            if (++expands > 1 || i == 0) return -1;
                            int? k = code[i - 1].opcode == OpCodes.Ldc_I4_S || code[i - 1].opcode == OpCodes.Ldc_I4 ? Convert.ToInt32(code[i - 1].operand)
                                : code[i - 1].opcode.Name.StartsWith("ldc.i4.") && code[i - 1].opcode.Name.Length == 8 && char.IsDigit(code[i - 1].opcode.Name[7]) ? code[i - 1].opcode.Name[7] - '0' : (int?)null;
                            if (k == null || k < 0 || k > 64) return -1;
                            margin = k.Value; break;
                        case "RimWorld.GenCelestial::GetLightSourceInfo": if (++lights > 1) return -1; break;
                        case "UnityEngine.Mathf::FloorToInt": if (++floors > 2) return -1; break;
                        case "UnityEngine.Mathf::CeilToInt": if (++ceils > 2) return -1; break;
                        case "Verse.CellRect::Overlaps": if (++overlaps > 1) return -1; break;
                        default: return -1;
                    }
                    continue;
                }
                if (op == OpCodes.Stsfld) { if (!(c.operand is FieldInfo f) || f.DeclaringType != m.DeclaringType) return -1; continue; }
                if (op == OpCodes.Ldsflda) { if (!(c.operand is FieldInfo f) || f.DeclaringType != m.DeclaringType) return -1; continue; }
                string n = op.Name;
                if (n.StartsWith("ldarg") || n.StartsWith("ldloc") || n.StartsWith("stloc") || n.StartsWith("ldc.") || n.StartsWith("b")
                    || n == "ldsfld" || n == "ldfld" || n == "ldflda" || n == "ldind.i4" || n == "stind.i4" || n == "dup" || n == "pop" || n == "sub" || n == "ret")
                {
                    if (n.StartsWith("starg") ) return -1;
                    continue;
                }
                return -1;
            }
            return overlaps == 1 ? margin : -1;
        }
        catch { return -1; }
    }

    // v0.94.6: re-checked every 10 s while on (see NearThings: SmashTools rewrites DrawMapMesh when an extra camera view
    // opens, mid-game). Only the first check logs its findings; a re-check can only turn this off.
    // The full check reads the layers' code (expensive), so the re-check only compares how many patches of each kind the
    // watched methods have, and redoes the full check when that changed.
    private static int drawCheckMs;
    private static bool drawLogged;
    private static string drawSig = "";
    private static readonly List<MethodBase> drawWatched = new();
    private static string DrawSig() => Sig(drawWatched);
    internal static string Sig(List<MethodBase> watched)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var m in watched)
        {
            var i = Harmony.GetPatchInfo(m);
            sb.Append(i == null ? "-" : $"{i.Prefixes.Count},{i.Postfixes.Count},{i.Finalizers.Count},{i.Transpilers.Count}").Append(';');
        }
        return sb.ToString();
    }
    private static bool DrawSafe()
    {
        if (drawSafe == 1 && unchecked(Environment.TickCount - drawCheckMs) > 10000)
        {
            drawCheckMs = Environment.TickCount;
            if (DrawSig() != drawSig) drawSafe = -1;
        }
        if (drawSafe >= 0) return drawSafe == 1;
        drawCheckMs = Environment.TickCount;
        bool quiet = drawLogged;
        drawLogged = true;
        drawSafe = 0;
        drawWatched.Clear();
        try
        {
            bool Foreign(MethodBase? m, bool anyKind)
            {
                var i = m == null ? null : Harmony.GetPatchInfo(m);
                if (i == null) return false;
                var all = anyKind ? i.Prefixes.Concat(i.Postfixes).Concat(i.Finalizers).Concat(i.Transpilers) : i.Transpilers;
                return all.Any(p => !p.owner.StartsWith("gabri.bigmappathing"));
            }
            foreach (var wm in new[] { AccessTools.Method(typeof(MapDrawer), nameof(MapDrawer.DrawMapMesh)), AccessTools.Method(typeof(Section), nameof(Section.DrawDynamicSections)) })
                if (wm != null) drawWatched.Add(wm);
            if (Foreign(AccessTools.Method(typeof(MapDrawer), nameof(MapDrawer.DrawMapMesh)), false)) { DrawNotSafeReason = "another mod rewrites the map drawing"; return false; }
            if (Foreign(AccessTools.Method(typeof(Section), nameof(Section.DrawDynamicSections)), true)) { DrawNotSafeReason = "another mod hooks into off-screen section drawing"; return false; }
            foreach (var t in GenTypes.AllSubclassesNonAbstract(typeof(SectionLayer_Dynamic)))
            {
                var m = t.GetMethod(nameof(SectionLayer_Dynamic.ShouldDrawDynamic), new[] { typeof(CellRect) });
                if (m == null || sunType == null) { DrawNotSafeReason = $"no off-screen check found on {t.Name}"; return false; }
                drawWatched.Add(m);
                if (m.DeclaringType != sunType && m.DeclaringType != edgeType)
                {
                    int n = NearViewMargin(m);
                    if (n >= 0)
                    {
                        if (n > extraMargin) extraMargin = n;
                        if (!quiet) Log.Message($"[BigMapPathing] Near-view drawing: {t.Name} only draws within {n} cells of the view (and its sun shadow side), so it is kept.");
                    }
                    else if (BigMapPathingMod.Settings.selfChecks && BigMapPathingMod.Settings.watchUnknownHooks && (watched = true))
                    {
                        if (!quiet) Log.Message($"[BigMapPathing] Near-view drawing: can't tell from its code where {t.Name} ({t.Assembly.GetName().Name}) draws; the self-check watches it while you play.");
                    }
                    else { DrawNotSafeReason = $"a mod adds its own off-screen drawing layer ({t.Name}) that isn't limited to the area near the view (turn self-checks on to try it anyway)"; return false; }
                }
                if (Foreign(m, true)) { DrawNotSafeReason = $"another mod hooks into {t.Name}"; return false; }
            }
            shadowRect = AccessTools.MethodDelegate<Func<Map, CellRect, CellRect>>(AccessTools.Method(sunType, "GetSunShadowsViewRect"));
            drawSafe = 1;
            drawSig = DrawSig();
            if (!quiet) Log.Message("[BigMapPathing] Draw only the map near the view: on.");
            return true;
        }
        catch (Exception e) { DrawNotSafeReason = e.Message; return false; }
        finally { if (drawSafe == 0) Log.Message($"[BigMapPathing] Draw only the map near the view: off ({DrawNotSafeReason})."); }
    }

    public static bool DrawMesh_Prefix(MapDrawer __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!BigMapPathingMod.Settings.fastMapDraw || sectionsRef == null || !GDraw.Active || !DrawSafe()) return true;
        if (watched && !(BigMapPathingMod.Settings.selfChecks && BigMapPathingMod.Settings.watchUnknownHooks)) return true;
        CellRect view = viewRect!(__instance);
        if (WorldComponent_GravshipController.GravshipRenderInProgess)
            view = view.Encapsulate(WorldComponent_GravshipController.GravshipRenderBounds);
        long t0 = SlotGlobal != null ? Stopwatch.GetTimestamp() : 0;
        // the global layers: exactly as the game does it
        var global = globalRef!(__instance);
        for (int i = 0; i < global.Count; i++)
        {
            MapDrawLayer layer = global[i];
            if (!layer.Visible) continue;
            if (layer.Dirty) { layer.Regenerate(); layer.RefreshSubMeshBounds(); }
            layer.DrawLayer();
        }
        long t1 = SlotGlobal != null ? Stopwatch.GetTimestamp() : 0;
        Section[,] arr = sectionsRef(__instance);
        int nx = arr.GetLength(0), nz = arr.GetLength(1);
        if (nx == 0 || nz == 0) return false;
        Map map = arr[0, 0].map;
        // Bounds only change when a section is updated; the changed-map check reports those. A full measure every
        // 120 frames (and whenever the changed-map check isn't the one doing the updates) keeps it right regardless.
        int frame = UnityEngine.Time.frameCount;
        bool full = !ReferenceEquals(reachFor, __instance) || frame - reachFrame >= 120 || frame < reachFrame
            || !BigMapPathingMod.Settings.fastSectionScan || safe != 1;
        if (full)
        {
            int r = 0;
            for (int j = 0; j < nx; j++)
                for (int k = 0; k < nz; k++) { int m = Reach(arr[j, k]); if (m > r) r = m; }
            reach = r; reachFor = __instance; reachFrame = frame;
        }
        int margin = Math.Max(0, reach);
        long t2 = SlotGlobal != null ? Stopwatch.GetTimestamp() : 0;
        CellRect near = view.ExpandedBy(margin);
        CellRect shadows = shadowRect!(map, view);
        if (extraMargin > 0) shadows = shadows.ExpandedBy(extraMargin + margin); // mod layers that draw a little past the view
        int x0 = Math.Min(near.minX, shadows.minX), x1 = Math.Max(near.maxX, shadows.maxX);
        int z0 = Math.Min(near.minZ, shadows.minZ), z1 = Math.Max(near.maxZ, shadows.maxZ);
        int j0 = Math.Max(0, x0 / Section.Size - 1), j1 = Math.Min(nx - 1, x1 / Section.Size + 1);
        int k0 = Math.Max(0, z0 / Section.Size - 1), k1 = Math.Min(nz - 1, z1 / Section.Size + 1);
        bool ready = KeptDrawing.Begin(arr), kept = ready && KeptDrawing.KeepsPieces; // v1.0.59 (ADR-0094)
        walk:
        for (int j = j0; j <= j1; j++)
            for (int k = k0; k <= k1; k++)
            {
                Section section = arr[j, k];
                if (kept)
                {
                    if (KeptDrawing.Draw(section, j * nz + k, view, view.Overlaps(section.Bounds))) continue;
                    ready = kept = false; // it turned itself off after an error: nothing kept is shown, so all of it is drawn the usual way
                    goto walk;
                }
                if (view.Overlaps(section.Bounds)) section.DrawSection();
                else section.DrawDynamicSections(view);
            }
        if (ready) KeptDrawing.End();
        SectionsNotVisited += (long)nx * nz - (long)(j1 - j0 + 1) * (k1 - k0 + 1);
        if (GDraw.Due()) CheckSkipped(arr, view, j0, j1, k0, k1); // would the game have drawn anything in the sections we skipped?
        if (SlotGlobal != null && SlotReach != null && SlotWalk != null)
        {
            long t3 = Stopwatch.GetTimestamp();
            Profiler.Record(SlotGlobal, t1 - t0); Profiler.Record(SlotReach, t2 - t1); Profiler.Record(SlotWalk, t3 - t2);
        }
        return false;
    }

    // The game's walk for the sections outside the box; anything it would draw there is a failed check (and is drawn now).
    private static void CheckSkipped(Section[,] arr, CellRect view, int j0, int j1, int k0, int k1)
    {
        int nx = arr.GetLength(0), nz = arr.GetLength(1);
        for (int j = 0; j < nx; j++)
            for (int k = 0; k < nz; k++)
            {
                if (j >= j0 && j <= j1 && k >= k0 && k <= k1) continue;
                Section sec = arr[j, k];
                if (view.Overlaps(sec.Bounds))
                {
                    GDraw.Trip($"a section at {sec.botLeft} draws into the view from farther away than measured");
                    sec.DrawSection();
                    continue;
                }
                var dyn = dynRef!(sec);
                for (int i = 0; i < dyn.Count; i++)
                    if (dyn[i].ShouldDrawDynamic(view))
                    {
                        var t = dyn[i].GetType();
                        GDraw.Trip($"{t.Name} ({t.Assembly.GetName().Name}) draws far from the view, at {sec.botLeft}");
                        dyn[i].DrawLayer();
                    }
            }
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
        SlotGlobal = Profiler.Manual(s, 3, "    near-view drawing: whole-map layers");
        SlotReach = Profiler.Manual(s, 3, "    near-view drawing: measuring section reach");
        SlotWalk = Profiler.Manual(s, 3, "    near-view drawing: walking the sections near the view");
        var types = new[] { typeof(MapDrawLayer) }.Concat(GenTypes.AllSubclasses(typeof(MapDrawLayer))).Where(t => !t.ContainsGenericParameters).ToList();
        foreach (var t in types)
            if (!t.IsAbstract) slots[t] = Profiler.Manual(s, 3, $"    draw: {t.Name} [{t.Assembly.GetName().Name}]");
        var pre = new HarmonyMethod(typeof(LayerProbe), nameof(LayerProbe.Draw_Prefix)) { priority = Priority.First };
        var fin = new HarmonyMethod(typeof(LayerProbe), nameof(LayerProbe.Draw_Finalizer)) { priority = Priority.Last };
        foreach (var t in types)
        {
            var m = t.GetMethod(nameof(MapDrawLayer.DrawLayer), BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
            if (m == null || m.IsAbstract) continue;
            try { h.Patch(m, prefix: pre, finalizer: fin); } catch { }
        }
    }

    // v1.0.49: its own class, so the mod update watch sees timers here, not a speed-up (it leaves "Probe" classes alone)
    public static class LayerProbe
    {
        public static void Draw_Prefix(out long __state) { __state = drawDepth++ == 0 ? Stopwatch.GetTimestamp() : 0; }

        public static Exception? Draw_Finalizer(MapDrawLayer __instance, long __state, Exception? __exception)
        {
            drawDepth--;
            if (__state != 0 && slots.TryGetValue(__instance.GetType(), out var slot)) Profiler.Record(slot, Stopwatch.GetTimestamp() - __state);
            return __exception;
        }
    }
}
