using HarmonyLib;
using UnityEngine;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v1.0.58 (ADR-0093, trim) command buttons collected less often. While something is selected the game collects its command buttons again
/// for every frame: orders, weapons, abilities, every mod's extras, and each designator that fits the thing. On the player's mod list that and the drawing
/// cost ~1.9 ms per frame for one colonist and 10-13 ms for all twenty, with 2 MB of throwaway objects per frame (test day of 22 Dec).
/// With this on, the buttons of the last frames are used again for up to N ms, through the game's own "already collected for this frame and
/// this selection" test. Only their look can be that old: they are collected again at once for a click or a key press, before it is handled
/// and in the frame after it, for every frame while the mouse is on a button, and when the selection changes.
/// </summary>
public static class ButtonRefresh
{
    private static AccessTools.FieldRef<int> collectedFrame = null!; // the game's own mark: the frame its list was collected in
    private static float collectedAt = -1f;
    private static bool reused, hovered;
    public static long Reused, Collected;

    public static void Apply(Harmony h)
    {
        collectedFrame = AccessTools.StaticFieldRefAccess<int>(AccessTools.Field(typeof(GizmoGridDrawer), "cacheFrame"));
        h.Patch(AccessTools.Method(typeof(GizmoGridDrawer), nameof(GizmoGridDrawer.DrawGizmoGridFor)),
            prefix: new HarmonyMethod(typeof(ButtonRefresh), nameof(Prefix)), postfix: new HarmonyMethod(typeof(ButtonRefresh), nameof(Postfix)));
    }

    public static void Prefix(bool __runOriginal)
    {
        if (!__runOriginal || Find.ScreenshotModeHandler.Active) return; // nothing is collected
        int frame = Time.frameCount;
        ref int collected = ref collectedFrame();
        if (IsInput(Event.current.type))
        {
            if (reused) collected = -1;   // old buttons were used earlier in this frame: the click gets new ones
            reused = false;
            collectedAt = -1f;            // and so does the next frame: the click may have changed them
            return;
        }
        if (collected == frame) return;   // the second pass of a frame
        float now = Time.realtimeSinceStartup;
        reused = !hovered && collectedAt >= 0f && now - collectedAt < BigMapPathingMod.Settings.gizmoRefreshMs / 1000f; // bugcheck: ok R2 real-time seconds
        if (reused) { collected = frame; Reused++; } // the game still compares the selection
        else { collectedAt = now; Collected++; }
    }

    private static bool IsInput(EventType t) => t is not (EventType.Layout or EventType.Repaint or EventType.MouseMove or EventType.MouseDrag or EventType.ScrollWheel or EventType.Ignore);

    public static void Postfix(ref Gizmo? mouseoverGizmo, bool __runOriginal)
    {
        if (!__runOriginal || Event.current.type != EventType.Repaint) return; // the other passes don't know what the mouse is on
        hovered = mouseoverGizmo != null;
        if (reused) mouseoverGizmo = null; // what a button shows on the map while the mouse is on it (range rings) waits for the new ones, a frame later
    }

    public static string Status => Reused + Collected == 0 ? "" : $" Collected {Collected:N0} times, used again {Reused:N0} times.";
}
