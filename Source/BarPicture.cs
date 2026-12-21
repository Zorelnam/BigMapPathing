using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v1.0.34 (audit K6, ADR-0071): the game's colonist bar drawn into a picture a few times a second, and that picture
/// shown in between. The bar's clicks, reordering and tooltips keep running every frame (only the drawing is skipped);
/// it is drawn live while the mouse is over it, while something is dragged or highlighted, and redrawn at once when
/// the selection, the map, the screen size or the colonists change. Interface trim: other changes (mood bars, icons)
/// show up to one interval late. Hooked in only while on (UiHooks).
/// </summary>
public static class BarPicture
{
    private static RenderTexture? rt;
    private static RenderTexture? prevActive;
    private static float lastDraw = -1f;
    private static int lastSig;
    private static bool skipDrawing;              // true only inside the bar call on a frame that shows the picture
    public static long Captures, Shown, Live;
    private static long barCalls, ourCalls; // v1.0.36: a mod whose prefix replaces the bar (it returns false first) means ours never runs
    private static AccessTools.FieldRef<ColonistBar, List<Pawn>>? highlightRef;
    private static System.Func<ColonistBar, bool>? visible;

    public static void Apply(Harmony h)
    {
        highlightRef = AccessTools.FieldRefAccess<ColonistBar, List<Pawn>>("colonistsToHighlight");
        var vis = AccessTools.PropertyGetter(typeof(ColonistBar), "Visible");
        visible = vis == null ? null : AccessTools.MethodDelegate<System.Func<ColonistBar, bool>>(vis);
        h.Patch(AccessTools.Method(typeof(ColonistBar), nameof(ColonistBar.ColonistBarOnGUI)),
            prefix: new HarmonyMethod(typeof(BarPicture), nameof(Bar_Prefix)) { priority = Priority.Last },
            finalizer: new HarmonyMethod(typeof(BarPicture), nameof(Bar_Finalizer)) { priority = Priority.First });
        // v1.0.37: a mod that draws the bar its own way (any patch on the bar's drawing) makes this stand aside: its own
        // drawing would run on top of the picture every frame (doubled see-through parts, a stale picture under
        // animations) or replace the game's bar outright. Checked now and again once every mod has patched.
        CheckOthers();
        if (!lateAdded) { lateAdded = true; LateChecks.Add("colonist bar picture", CheckOthers); }
        var skip = new HarmonyMethod(typeof(BarPicture), nameof(Skip_Prefix)) { priority = Priority.Last };
        h.Patch(AccessTools.Method(typeof(ColonistBarColonistDrawer), nameof(ColonistBarColonistDrawer.DrawColonist)), prefix: skip);
        h.Patch(AccessTools.Method(typeof(ColonistBarColonistDrawer), nameof(ColonistBarColonistDrawer.DrawGroupFrame)), prefix: skip);
        // the weapon under a portrait is drawn by the bar itself
        h.Patch(AccessTools.Method(typeof(Widgets), nameof(Widgets.ThingIcon), new[] { typeof(Rect), typeof(Thing), typeof(float), typeof(Rot4?), typeof(bool), typeof(float), typeof(bool) }), prefix: skip);
    }

    public static string Aside = "";
    private static bool lateAdded;
    private static void CheckOthers()
    {
        var others = LateChecks.Others(AccessTools.Method(typeof(ColonistBar), nameof(ColonistBar.ColonistBarOnGUI)),
            AccessTools.Method(typeof(ColonistBarColonistDrawer), nameof(ColonistBarColonistDrawer.DrawColonist)),
            AccessTools.Method(typeof(ColonistBarColonistDrawer), nameof(ColonistBarColonistDrawer.DrawGroupFrame)));
        if (others.Count == 0 || Aside.Length > 0) return;
        Aside = string.Join(", ", others);
        Release();
        Log.Message("[BigMapPathing] Colonist bar as a picture: stands aside, another mod draws the colonist bar its own way (" + Aside + ").");
    }

    public static void Release()
    {
        skipDrawing = false;
        if (rt != null) { rt.Release(); Object.Destroy(rt); rt = null; }
        lastDraw = -1f;
    }

    /// <summary>Another mod draws the colonist bar instead of the game (our hook never gets a turn): nothing to do.</summary>
    public static bool Replaced => barCalls > 300 && ourCalls == 0;

    public static bool Skip_Prefix(bool __runOriginal) => __runOriginal && !skipDrawing;

    // __state: 0 = nothing of ours, 1 = drawing into the picture, 2 = showing the picture
    public static void Bar_Prefix(ColonistBar __instance, bool __runOriginal, out int __state)
    {
        __state = 0;
        ourCalls++;
        skipDrawing = false;
        int ms = BigMapPathingMod.Settings.barPictureMs;
        if (!__runOriginal || ms <= 0 || Aside.Length > 0 || !ErrorGuards.BarPicture.Active || Event.current.type != EventType.Repaint || visible?.Invoke(__instance) == false) return;
        try
        {
            if (DrawLive(__instance)) { lastDraw = -1f; Live++; return; }
            int sig = Signature(__instance);
            float now = Time.realtimeSinceStartup;
            if (rt != null && rt.IsCreated() && rt.width == Screen.width && rt.height == Screen.height && sig == lastSig
                && lastDraw >= 0f && now - lastDraw < ms / 1000f) // bugcheck: ok R2 real-time seconds, a negative age just redraws
            {
                skipDrawing = true; Shown++; __state = 2;
                return;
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
        }
        catch (System.Exception e) { skipDrawing = false; if (__state == 1) RenderTexture.active = prevActive; __state = 0; ErrorGuards.BarPicture.Failed(e); }
    }

    public static System.Exception? Bar_Finalizer(int __state, System.Exception? __exception)
    {
        skipDrawing = false;
        barCalls++;
        if (__state == 0) return __exception;
        if (__state == 1) RenderTexture.active = prevActive;
        prevActive = null;
        if (__exception != null) { lastDraw = -1f; return __exception; }
        try { if (rt != null) GUI.DrawTexture(new Rect(0f, 0f, UI.screenWidth, UI.screenHeight), rt, ScaleMode.StretchToFill, alphaBlend: true); }
        catch (System.Exception e) { ErrorGuards.BarPicture.Failed(e); }
        return null;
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
