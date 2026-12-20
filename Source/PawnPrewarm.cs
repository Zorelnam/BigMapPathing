using System;
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.40 pawn graphics warm-up. The game builds a pawn's render tree (body, head, apparel, hair graphics)
/// the first time the pawn is drawn. With ~1000 animals, zooming out or a big group coming into view built
/// hundreds at once (2.3 s in one frame in the test). Here, every frame, pawns on the current map whose tree
/// isn't built yet get it built, within about 1 ms per frame, using the game's own call
/// (PawnRenderer.EnsureGraphicsInitialized). When a full pass finds nothing to do, it rests for 60 frames.
/// </summary>
public static class PawnPrewarm
{
    private const double BudgetMs = 1.0;
    private const int RestFrames = 60;

    public static long Prepared;
    private static int cursor, rest;
    private static Map? lastMap;
    internal static void ForgetMap(Map map) { if (ReferenceEquals(lastMap, map)) { lastMap = null; failed.Clear(); } } // v1.0.23 (C2-12)
    private static readonly HashSet<Pawn> failed = new(); // bugcheck: ok R1 cleared when the map changes
    private static readonly long budget = (long)(Stopwatch.Frequency * BudgetMs / 1000.0);

    public static void Apply(Harmony h)
    {
        h.Patch(AccessTools.Method(typeof(Map), nameof(Map.MapUpdate)),
            postfix: new HarmonyMethod(typeof(PawnPrewarm), nameof(MapUpdate_Postfix)));
    }

    private static readonly Predicate<Pawn> Gone = p => p.Destroyed || !p.Spawned || p.Map != lastMap;

    public static void MapUpdate_Postfix(Map __instance)
    {
        if (!BigMapPathingMod.Settings.prewarmPawnGraphics || __instance != Find.CurrentMap) return;
        if (!ReferenceEquals(lastMap, __instance)) { lastMap = __instance; cursor = 0; rest = 0; failed.Clear(); }
        if (rest > 0) { rest--; return; }

        var pawns = __instance.mapPawns.AllPawnsSpawned;
        int n = pawns.Count;
        if (n == 0) { rest = RestFrames; return; }
        long start = Stopwatch.GetTimestamp();
        int checkedCount = 0;
        bool didWork = false;
        while (checkedCount < n)
        {
            if (cursor >= n) cursor = 0;
            Pawn p = pawns[cursor++];
            checkedCount++;
            var r = p.Drawer?.renderer;
            if (r?.renderTree == null || r.renderTree.Resolved || failed.Contains(p) || p.Destroyed) continue;
            try
            {
                r.EnsureGraphicsInitialized(); didWork = true;
                if (r.renderTree.Resolved) Prepared++; else failed.Add(p); // nothing to build for this kind of pawn
            }
            catch (Exception e)
            {
                failed.Add(p);
                Log.Warning($"[BigMapPathing] Pawn graphics warm-up skipped {p.ToStringSafe()}: {e.Message}");
            }
            if (Stopwatch.GetTimestamp() - start > budget) return; // more next frame
        }
        if (!didWork)
        {
            rest = RestFrames; // a full pass with nothing to build
            // v1.0.25 (audit C2-12): forget pawns that are gone (they kept dead or departed wildlife in memory)
            if (failed.Count > 0) failed.RemoveWhere(Gone);
        }
    }
}
