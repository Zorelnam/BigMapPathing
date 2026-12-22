using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v1.0.34 (audit K6, ADR-0071): the game's colonist bar drawn into a picture a few times a second, and that picture
/// shown in between. Drawn live while the mouse is over the bar, while something is dragged or highlighted, and
/// redrawn at once when the selection, the map, the screen size or the colonists change. Interface trim: other changes
/// (mood bars, icons) show up to one interval late. Hooked in only while on (UiHooks).
/// v1.0.38 (ADR-0074): on a picture frame the game's bar code is skipped as a whole (our prefix runs last and returns
/// false) and only its bookkeeping is redone (reorder groups and click areas, the highlight list): so other mods'
/// additions to the portrait drawing are in the picture instead of being drawn again on top of it. The picture is
/// finished and shown from our finalizer, after other mods' postfixes, so what they draw after the bar is in it too.
/// Stands aside when another mod rewrites the bar code (transpiler) or can replace a portrait or group frame (a prefix
/// there that may skip it): such a mod draws the bar its own way.
/// </summary>
public static class BarPicture
{
    private static RenderTexture? rt;
    private static RenderTexture? prevActive;
    private static float lastDraw = -1f;
    private static int lastSig;
    public static long Captures, Shown, Live;
    private static long barCalls, ourCalls; // v1.0.36: a mod whose prefix replaces the bar (it returns false first) means ours never runs
    private static AccessTools.FieldRef<ColonistBar, List<Pawn>>? highlightRef;
    private static AccessTools.FieldRef<ColonistBar, List<int>>? groupsRef;
    private static System.Func<ColonistBar, bool>? visible;

    public static void Apply(Harmony h)
    {
        var onGui = AccessTools.Method(typeof(ColonistBar), nameof(ColonistBar.ColonistBarOnGUI));
        CopyPins.Require("colonist bar picture", onGui); // its bookkeeping is redone here on picture frames
        highlightRef = AccessTools.FieldRefAccess<ColonistBar, List<Pawn>>("colonistsToHighlight");
        groupsRef = AccessTools.FieldRefAccess<ColonistBar, List<int>>("cachedReorderableGroups");
        var vis = AccessTools.PropertyGetter(typeof(ColonistBar), "Visible");
        visible = vis == null ? null : AccessTools.MethodDelegate<System.Func<ColonistBar, bool>>(vis);
        h.Patch(onGui,
            prefix: new HarmonyMethod(typeof(BarPicture), nameof(Bar_Prefix)) { priority = Priority.Last },
            finalizer: new HarmonyMethod(typeof(BarPicture), nameof(Bar_Finalizer)) { priority = Priority.First });
        CheckOthers();
        if (!lateAdded) { lateAdded = true; LateChecks.Add("colonist bar picture", CheckOthers); }
    }

    public static string Aside = "";
    private static bool lateAdded;
    private static void CheckOthers()
    {
        if (Aside.Length > 0) return;
        var why = new List<string>();
        var onGui = AccessTools.Method(typeof(ColonistBar), nameof(ColonistBar.ColonistBarOnGUI));
        foreach (var m in new System.Reflection.MethodBase?[] { onGui,
                     AccessTools.Method(typeof(ColonistBarColonistDrawer), nameof(ColonistBarColonistDrawer.DrawColonist)),
                     AccessTools.Method(typeof(ColonistBarColonistDrawer), nameof(ColonistBarColonistDrawer.DrawGroupFrame)) })
        {
            if (m == null) continue;
            var info = Harmony.GetPatchInfo(m);
            if (info == null) continue;
            foreach (var p in info.Transpilers)
                if (!p.owner.StartsWith("gabri.bigmappathing")) why.Add(p.owner + " (rewrites " + m.Name + ")");
            if (m != onGui) // a prefix on the bar call itself runs before ours, live; if it skips the bar we never run
                foreach (var p in info.Prefixes)
                    if (!p.owner.StartsWith("gabri.bigmappathing") && MaySkip(p.PatchMethod)) why.Add(p.owner + " (replaces " + m.Name + ")");
        }
        if (why.Count == 0) return;
        Aside = string.Join(", ", why);
        Release();
        Log.Message("[BigMapPathing] Colonist bar as a picture: stands aside, another mod draws the colonist bar its own way: " + Aside + ".");
    }

    /// <summary>Can this prefix return false (skip the method)? A void prefix can't; a bool one whose every return is a
    /// constant true (directly or through locals only ever set to true) can't either.</summary>
    private static bool MaySkip(System.Reflection.MethodInfo prefix)
    {
        if (prefix.ReturnType != typeof(bool)) return false;
        try
        {
            var code = PatchProcessor.GetOriginalInstructions(prefix);
            var trueLocals = new Dictionary<int, bool>();
            for (int i = 0; i < code.Count; i++)
                if (IsStore(code[i]))
                {
                    int l = Local(code[i]);
                    bool t = i > 0 && code[i - 1].opcode == OpCodes.Ldc_I4_1;
                    trueLocals[l] = (!trueLocals.TryGetValue(l, out bool was) || was) && t;
                }
            for (int i = 0; i < code.Count; i++)
            {
                if (code[i].opcode != OpCodes.Ret) continue;
                if (i == 0) return true;
                var prev = code[i - 1];
                if (prev.opcode == OpCodes.Ldc_I4_1) continue;
                if (IsLoad(prev) && trueLocals.TryGetValue(Local(prev), out bool onlyTrue) && onlyTrue) continue;
                return true;
            }
            return false;
        }
        catch { return true; } // bugcheck: ok R3 unreadable: assume it can skip, stand aside
    }

    private static bool IsStore(CodeInstruction c) => c.opcode == OpCodes.Stloc || c.opcode == OpCodes.Stloc_S || c.opcode == OpCodes.Stloc_0 || c.opcode == OpCodes.Stloc_1 || c.opcode == OpCodes.Stloc_2 || c.opcode == OpCodes.Stloc_3;
    private static bool IsLoad(CodeInstruction c) => c.opcode == OpCodes.Ldloc || c.opcode == OpCodes.Ldloc_S || c.opcode == OpCodes.Ldloc_0 || c.opcode == OpCodes.Ldloc_1 || c.opcode == OpCodes.Ldloc_2 || c.opcode == OpCodes.Ldloc_3;
    private static int Local(CodeInstruction c) =>
        c.opcode == OpCodes.Stloc_0 || c.opcode == OpCodes.Ldloc_0 ? 0 : c.opcode == OpCodes.Stloc_1 || c.opcode == OpCodes.Ldloc_1 ? 1 :
        c.opcode == OpCodes.Stloc_2 || c.opcode == OpCodes.Ldloc_2 ? 2 : c.opcode == OpCodes.Stloc_3 || c.opcode == OpCodes.Ldloc_3 ? 3 :
        c.operand is LocalBuilder lb ? lb.LocalIndex : c.operand is int n ? n : c.operand is byte b ? b : -1;

    public static void Release()
    {
        if (rt != null) { rt.Release(); Object.Destroy(rt); rt = null; }
        lastDraw = -1f;
    }

    /// <summary>Another mod draws the colonist bar instead of the game (our hook never gets a turn): nothing to do.</summary>
    public static bool Replaced => barCalls > 300 && ourCalls == 0;

    // __state: 0 = nothing of ours, 1 = drawing into the picture, 2 = showing the picture
    public static bool Bar_Prefix(ColonistBar __instance, bool __runOriginal, out int __state)
    {
        __state = 0;
        ourCalls++;
        if (!__runOriginal) return false;
        int ms = BigMapPathingMod.Settings.barPictureMs;
        if (ms <= 0 || Aside.Length > 0 || !ErrorGuards.BarPicture.Active || Event.current.type != EventType.Repaint || visible?.Invoke(__instance) == false) return true;
        try
        {
            if (DrawLive(__instance)) { lastDraw = -1f; Live++; return true; }
            int sig = Signature(__instance);
            float now = Time.realtimeSinceStartup;
            if (rt != null && rt.IsCreated() && rt.width == Screen.width && rt.height == Screen.height && sig == lastSig
                && lastDraw >= 0f && now - lastDraw < ms / 1000f) // bugcheck: ok R2 real-time seconds, a negative age just redraws
            {
                Bookkeeping(__instance);
                Shown++; __state = 2;
                return false;
            }
            if (rt == null || rt.width != Screen.width || rt.height != Screen.height)
            {
                Release();
                rt = new RenderTexture(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32) { name = "BigMapPathing colonist bar" };
                rt.Create();
            }
            prevActive = RenderTexture.active;
            RenderTexture.active = rt;
            GL.Clear(false, true, Color.clear);
            lastSig = sig; lastDraw = now; Captures++; __state = 1;
            return true;
        }
        catch (System.Exception e)
        {
            if (__state == 1) RenderTexture.active = prevActive;
            __state = 0;
            return ErrorGuards.BarPicture.Failed(e);
        }
    }

    // The game's bar code on a repaint, without its drawing (1.7.5041 ColonistBar.ColonistBarOnGUI, pinned by CopyPins):
    // reorder groups and the click areas registered every repaint, then the highlight list cleared.
    private static void Bookkeeping(ColonistBar bar)
    {
        var entries = bar.Entries;
        var locs = bar.DrawLocs;
        var groups = groupsRef!(bar);
        Vector2 size = bar.Size;
        int last = -1, value = -1;
        for (int i = 0; i < locs.Count && i < entries.Count && i < groups.Count; i++)
        {
            var entry = entries[i];
            if (last != entry.group)
                value = ReorderableWidget.NewGroup(entry.reorderAction, ReorderableDirection.Horizontal, new Rect(0f, 0f, UI.screenWidth, UI.screenHeight), bar.SpaceBetweenColonistsHorizontal, entry.extraDraggedItemOnGUI);
            last = entry.group;
            groups[i] = value;
            if (entry.pawn != null) bar.drawer.HandleClicks(new Rect(locs[i].x, locs[i].y, size.x, size.y), entry.pawn, groups[i], out _);
        }
        highlightRef!(bar).Clear();
    }

    // After every postfix: what other mods draw after the bar is in the picture too. On picture frames their postfixes
    // see __runOriginal false (the bar didn't run); one that draws only when the bar ran is then shown from the picture.
    public static System.Exception? Bar_Finalizer(int __state, System.Exception? __exception)
    {
        barCalls++;
        if (__state == 0) return __exception;
        // null means "the screen" and is the normal case. v1.0.38-v1.0.47 only put a non-null target back, so everything
        // drawn after the bar in a redraw frame went into the picture instead of onto the screen (audit 2026-12-22, BUG-1).
        if (__state == 1) { RenderTexture.active = prevActive; prevActive = null; }
        if (__exception != null) { lastDraw = -1f; return __exception; }
        try { if (rt != null) GUI.DrawTexture(new Rect(0f, 0f, UI.screenWidth, UI.screenHeight), rt, ScaleMode.StretchToFill, alphaBlend: true); }
        catch (System.Exception e) { ErrorGuards.BarPicture.Failed(e); }
        return __exception;
    }

    // Live while the player is pointing at or dragging in the bar, or a pawn is highlighted in it
    private static bool DrawLive(ColonistBar bar)
    {
        if (ReorderableWidget.Dragging) return true;
        if (highlightRef != null && highlightRef(bar).Count > 0) return true;
        var locs = bar.DrawLocs;
        if (locs == null || locs.Count == 0) return true;
        Vector2 size = bar.Size;
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        for (int i = 0; i < locs.Count; i++)
        {
            var p = locs[i];
            if (p.x < minX) minX = p.x; if (p.y < minY) minY = p.y;
            if (p.x + size.x > maxX) maxX = p.x + size.x; if (p.y + size.y > maxY) maxY = p.y + size.y;
        }
        // labels and weapons sit below the portraits; group frames a little around them
        var area = new Rect(minX - 12f, minY - 12f, maxX - minX + 24f, maxY - minY + size.y + 24f);
        return Mouse.IsOver(area);
    }

    private static int Signature(ColonistBar bar)
    {
        unchecked
        {
            int h = bar.DrawLocs.Count;
            if (h > 0) { h = h * 31 + (int)bar.DrawLocs[0].x; h = h * 31 + (int)bar.DrawLocs[h % bar.DrawLocs.Count].x; }
            h = h * 31 + Screen.width; h = h * 31 + Screen.height;
            h = h * 31 + (Find.CurrentMap?.uniqueID ?? -1);
            h = h * 31 + (RimWorld.Planet.WorldRendererUtility.WorldSelected ? 1 : 0);
            var sel = Find.Selector?.SelectedObjectsListForReading;
            if (sel != null)
            {
                h = h * 31 + sel.Count;
                for (int i = 0; i < sel.Count && i < 8; i++) h = h * 31 + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(sel[i]); // bugcheck: ok R7 same launch only
            }
            return h;
        }
    }
}
