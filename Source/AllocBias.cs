using System;
using HarmonyLib;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.34: the timers' own allocation, measured and subtracted.
///
/// v0.32 data showed ~96-100 bytes per timed call for everything (doors, chemfuel, every comp type): the timing
/// patch itself, not the game. On first use (in game, main thread) the same patch handlers are put on empty methods
/// of ours and called 2,000 times each, for both kinds of timer pair:
///  - "thing": the thing tick timer's DoTick handlers (int state, Thing instance);
///  - "timer": the struct-state handlers used by every other timer and the comp timers.
/// For each kind: In = bytes the timer itself reports for an empty call; All = bytes one timed call really costs
/// (around the call, minus the same call unpatched). Every timer also counts the timed calls that ran inside it,
/// so a line is corrected by: In x its own calls + All x timed calls nested inside it (+ the outside part for
/// direct child thing ticks). Results are clamped at zero.
/// </summary>
public static class AllocBias
{
    public static double ThingIn = -1, ThingAll, TimerIn, TimerAll;
    private static bool done, running;

    public sealed class CalibThing : Thing
    {
        public void RunThing() { }
        public void RunTimer() { }
        public void RunPlain() { }
    }

    public static string Describe() => ThingIn < 0 ? "not measured yet" :
        $"thing tick {ThingIn:F0} B inside / {ThingAll:F0} B per call, other timers {TimerIn:F0} / {TimerAll:F0} B";

    public static void EnsureMeasured()
    {
        if (done || running || !UnityData.IsInMainThread) return;
        running = true;
        var h = new Harmony("gabri.bigmappathing.allocbias");
        try
        {
            var t = new CalibThing();
            var calib = Stubs.Pair(AccessTools.Method(typeof(ThingProfiler), nameof(ThingProfiler.CompPre)), AccessTools.Method(typeof(ThingProfiler), nameof(ThingProfiler.CompFin)), Stubs.IdOf(AccessTools.Method(typeof(CalibThing), nameof(CalibThing.RunTimer))));
            h.Patch(AccessTools.Method(typeof(CalibThing), nameof(CalibThing.RunThing)),
                prefix: new HarmonyMethod(typeof(ThingProfiler), nameof(ThingProfiler.Pre)), finalizer: new HarmonyMethod(typeof(ThingProfiler), nameof(ThingProfiler.Fin)));
            h.Patch(AccessTools.Method(typeof(CalibThing), nameof(CalibThing.RunTimer)),
                prefix: new HarmonyMethod(calib.pre), finalizer: new HarmonyMethod(calib.fin));
            const int n = 2000;
            for (int i = 0; i < 200; i++) { t.RunThing(); t.RunTimer(); t.RunPlain(); } // JIT warm-up

            long a0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < n; i++) t.RunPlain();
            double plain = (GC.GetAllocatedBytesForCurrentThread() - a0) / (double)n;

            long inSum = 0;
            a0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < n; i++) { t.RunThing(); inSum += ThingProfiler.LastSelfAlloc; }
            ThingAll = Math.Max(0, (GC.GetAllocatedBytesForCurrentThread() - a0) / (double)n - plain);
            ThingIn = Math.Max(0, inSum / (double)n);

            inSum = 0;
            a0 = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < n; i++) { t.RunTimer(); inSum += ThingProfiler.LastCompAlloc; }
            TimerAll = Math.Max(0, (GC.GetAllocatedBytesForCurrentThread() - a0) / (double)n - plain);
            TimerIn = Math.Max(0, inSum / (double)n);

            if (ThingAll < ThingIn) ThingAll = ThingIn;
            if (TimerAll < TimerIn) TimerAll = TimerIn;
            Log.Message($"[BigMapPathing] Timer allocation measured ({Describe()}); subtracted from allocKBPerTick");
        }
        catch (Exception e)
        {
            ThingIn = ThingAll = TimerIn = TimerAll = 0;
            Log.Warning("[BigMapPathing] Timer allocation couldn't be measured (allocation numbers are raw): " + e.Message);
        }
        finally
        {
            try { h.UnpatchAll("gabri.bigmappathing.allocbias"); } catch { }
            done = true; running = false;
        }
    }

    public static long CorrectTimer(long bytes, long calls, long nestedThing, long nestedTimer)
    {
        if (ThingIn < 0) return bytes;
        double c = TimerIn * calls + ThingAll * nestedThing + TimerAll * nestedTimer;
        return Math.Max(0, bytes - (long)c);
    }

    public static long CorrectThing(long bytes, long calls, long nestedThing, long nestedTimer, long childPairs)
    {
        if (ThingIn < 0) return bytes;
        double c = ThingIn * calls + ThingAll * nestedThing + TimerAll * nestedTimer + (ThingAll - ThingIn) * childPairs;
        return Math.Max(0, bytes - (long)c);
    }
}
