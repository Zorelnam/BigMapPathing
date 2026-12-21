using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.65 spread map redraws over frames (Drawing and UI tab, off by default). Every frame the game rebuilds every
/// changed map section on screen; zoomed out on a big map that is ~14 per frame (growing plants mostly), ~4.8 ms.
/// With a limit, at most that many sections on screen are rebuilt per frame and the rest wait for the next frames
/// (a section never waits more than 10 frames). Only the timing of the picture changes: a plant's new growth stage
/// shows a few frames later. Off-screen sections are left to the game (it only marks them).
/// </summary>
public static class SectionSpread
{
    private const int MaxWaitFrames = 10;
    private static int frame = -1, used;
    private static readonly Dictionary<Section, int> waiting = new();
    public static long Deferred, Forced;

    // v0.67: hooked in only while the option is on (the hook sits on a call made ~8,000 times per frame)
    private const string Id = "gabri.bigmappathing.spread";
    private static Harmony? harmony;

    public static void Apply(Harmony h) => Sync();

    public static void Sync()
    {
        bool want = BigMapPathingMod.Settings.sectionsPerFrame > 0;
        if (want == (harmony != null)) return;
        try
        {
            if (want)
            {
                harmony = new Harmony(Id);
                harmony.Patch(AccessTools.Method(typeof(Section), nameof(Section.TryUpdate)), prefix: new HarmonyMethod(typeof(SectionSpread), nameof(Prefix)));
            }
            else { harmony!.UnpatchAll(Id); harmony = null; waiting.Clear(); }
        }
        catch (System.Exception e) { Log.Warning($"[BigMapPathing] Spread map redraws: {e.Message}"); harmony = null; }
    }

    private static Game? game;

    /// <summary>v1.0.23 (audit B10): a removed map's waiting sections would keep that whole map in memory.</summary>
    internal static void ForgetMap(Map map)
    {
        if (waiting.Count == 0) return;
        var gone = new List<Section>();
        foreach (var s in waiting.Keys) if (s.map == map) gone.Add(s);
        foreach (var s in gone) waiting.Remove(s);
    }

    public static bool Prefix(Section __instance, CellRect view, ref bool __result, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        int max = BigMapPathingMod.Settings.sectionsPerFrame;
        if (max <= 0 || !ErrorGuards.Sections.Active || __instance.dirtyFlags == 0 || !__instance.Bounds.Overlaps(view)) return true;
        try
        {
            int f = Time.frameCount;
            if (f != frame)
            {
                frame = f; used = 0;
                // v0.87.1: also forget the sections of a game that was left (they keep its whole map in memory)
                if (waiting.Count > 20000 || !ReferenceEquals(game, Current.Game)) { waiting.Clear(); game = Current.Game; } // bugcheck: ok R6 safety valve, sections just get redrawn on time
            }
            if (waiting.TryGetValue(__instance, out int since))
            {
                if (f - since >= MaxWaitFrames || f < since) { waiting.Remove(__instance); Forced++; used++; return true; } // bugcheck: ok R2 frame counter, a smaller value is handled
            }
            if (used < max) { used++; waiting.Remove(__instance); return true; }
            if (!waiting.ContainsKey(__instance)) waiting[__instance] = f;
            Deferred++;
            __result = false;
            return false;
        }
        catch (System.Exception e) { return ErrorGuards.Sections.Failed(e); } // v1.0.33 (K5): an error in our code switches it off; the game's code runs
    }
}
