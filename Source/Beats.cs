using System;
using System.Collections.Generic;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v1.0.27 (audit D1/D12): the game runs needs on a 150-tick beat and hediff givers (hypothermia, heatstroke...) on a
/// 60-tick beat, gated by IsHashIntervalTick(n, delta), which can say yes only once per TickInterval call. Our trims
/// that hand a pawn a long interval (deep wildlife LOD, resting loners, herd release) therefore counted one beat where
/// the game would have counted several: hunger, rest and cold ran slower than the settings text promised.
/// Pawns we stretch are marked; when their TickInterval runs with a delta over 60 the missed beats are run here.
/// Other beat-gated work (illness progress on 200, gas on 50, mood thoughts...) is still counted once per call.
/// </summary>
public static class Beats
{
    private static readonly HashSet<Pawn> stretched = new();
    public static long NeedBeats, GiverBeats;

    public static void Mark(Pawn p) => stretched.Add(p);
    public static void Clear() => stretched.Clear(); // v1.0.33: the catch-up hook was taken out (K13)
    public static void ForgetMap(Map map) { if (stretched.Count != 0) stretched.RemoveWhere(p => p.Destroyed || p.MapHeld == map); }

    // Pawn.TickInterval postfix (installed with the deep wildlife LOD patches).
    public static void TickInterval_Postfix(Pawn __instance, int delta)
    {
        if (stretched.Count == 0 || !stretched.Remove(__instance) || delta <= 60) return;
        try { CatchUp(__instance, delta, needs: true, suspended: __instance.Suspended); }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Beat catch-up failed for {__instance}: {e.Message}", 77140470); }
    }

    /// <summary>Runs the needs/hediff-giver beats in (now - delta, now] beyond the one the game's own call counted.</summary>
    public static void CatchUp(Pawn p, int delta, bool needs, bool suspended)
    {
        if (p.Dead) return;
        int now = Find.TickManager.TicksGame, h = p.thingIDNumber.HashOffset();
        if (needs && p.needs != null)
        {
            int k = Missed(now, h, delta, 150);
            var all = p.needs.AllNeeds;
            for (int j = 0; j < k; j++) { for (int i = 0; i < all.Count; i++) all[i].NeedInterval(); NeedBeats++; }
        }
        if (suspended) return; // the game skips health while suspended
        var sets = p.RaceProps.hediffGiverSets;
        if (sets == null) return;
        int g = Missed(now, h, delta, 60);
        for (int j = 0; j < g; j++)
        {
            for (int a = 0; a < sets.Count; a++)
            {
                var givers = sets[a].hediffGivers;
                for (int b = 0; b < givers.Count; b++) { givers[b].OnIntervalPassed(p, null); if (p.Dead) return; }
            }
            GiverBeats++;
        }
    }

    // Boundaries (t + h) % n == 0 with t in (now - delta, now], minus the one the game counted (delta >= n: always one).
    private static int Missed(int now, int h, int delta, int n)
    {
        if (delta < n) return 0;
        long a = (long)now + h, b = a - delta;
        long k = FloorDiv(a, n) - FloorDiv(b, n);
        return (int)Math.Max(0, k - 1);
    }

    private static long FloorDiv(long x, long n) => x >= 0 ? x / n : -((-x + n - 1) / n);
}
