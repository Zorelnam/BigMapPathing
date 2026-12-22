using System;
using System.Linq;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using HarmonyLib;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.11 game speed.
///
/// The game never runs faster than its speed setting: speed 3 targets 6x (360 TPS; 12x = 720 when
/// nothing is happening), dev speed 4 targets 15x (900 TPS). Each frame it runs only as many ticks
/// as real time has passed, at most 2x the multiplier. Once the simulation is faster than that
/// target, the rest of each second goes to drawing extra frames instead of ticks. Raising the
/// multipliers lets a fast colony actually use its speed, and fewer, longer frames mean less time
/// spent rendering per tick.
///
/// speed.csv records whether the game is being held back by the speed cap (simulation busy % well
/// under 100) or by tick cost (busy % near 100), plus FPS and ticks per frame.
/// </summary>
public static class SpeedTrims
{
    private static long simTicks, frames, ticksInFrames, ticksCounted;
    public static long TotalSim, TotalTicks; // since launch (EngineLab)
    private static long lastFlush;
    private static bool header;

    public static string FilePath => Path.Combine(Path.GetDirectoryName(Stats.FilePath)!, "speed.csv");

    public static void Apply(Harmony h)
    {
        h.Patch(AccessTools.PropertyGetter(typeof(TickManager), nameof(TickManager.TickRateMultiplier)),
            postfix: new HarmonyMethod(typeof(SpeedTrims), nameof(Multiplier_Postfix)));
        h.Patch(AccessTools.PropertyGetter(typeof(TimeSlower), nameof(TimeSlower.ForcedNormalSpeed)),
            postfix: new HarmonyMethod(typeof(SpeedTrims), nameof(ForcedNormal_Postfix)));
        h.Patch(AccessTools.Method(typeof(TickManager), nameof(TickManager.DoSingleTick)),
            prefix: new HarmonyMethod(typeof(SpeedTrims), nameof(Tick_Prefix)) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(SpeedTrims), nameof(Tick_Finalizer)) { priority = Priority.Last });
        h.Patch(AccessTools.Method(typeof(TickManager), nameof(TickManager.TickManagerUpdate)),
            postfix: new HarmonyMethod(typeof(SpeedTrims), nameof(Update_Postfix)));
    }

    public static void Multiplier_Postfix(TickManager __instance, ref float __result)
    {
        var s = BigMapPathingMod.Settings;
        switch (__instance.CurTimeSpeed)
        {
            case TimeSpeed.Superfast:
                if (__result == 6f && s.neverSlowDown) __result = 12f; // treat "something is happening" like a quiet moment
                if (__result == 6f) __result = Math.Max(6, s.superfastMultiplier);
                else if (__result == 12f) __result = Math.Max(12, s.superfastMultiplier * 2);
                break;
            case TimeSpeed.Ultrafast:
                if (__result == 15f) __result = Math.Max(15, s.ultrafastMultiplier);
                break;
        }
    }

    /// <summary>Vanilla drops to normal speed for a few seconds when a raid or other threat starts.</summary>
    public static void ForcedNormal_Postfix(ref bool __result)
    {
        if (__result && BigMapPathingMod.Settings.neverSlowDown) __result = false;
    }

    public static void Tick_Prefix(out long __state) => __state = Stopwatch.GetTimestamp();

    public static Exception? Tick_Finalizer(long __state, Exception? __exception)
    {
        long dt = Stopwatch.GetTimestamp() - __state;
        simTicks += dt; TotalSim += dt;
        ticksCounted++; TotalTicks++;
        Hitches.NoteTick(dt);
        Adaptive.NoteTick(dt);
        return __exception;
    }

    public static void Update_Postfix(TickManager __instance)
    {
        frames++;
        ticksInFrames += __instance.TicksThisFrame;
        Adaptive.Frame(__instance);
    }

    // Called from Stats.MaybeFlush (main thread, every ~5 s).
    public static void Flush(double tps)
    {
        long now = Stopwatch.GetTimestamp();
        if (lastFlush == 0) { lastFlush = now; simTicks = frames = ticksInFrames = ticksCounted = 0; return; }
        double wall = (now - lastFlush) / (double)Stopwatch.Frequency;
        lastFlush = now;
        double simMs = simTicks * 1000.0 / Stopwatch.Frequency;
        long f = frames, t = ticksCounted, tf = ticksInFrames;
        simTicks = frames = ticksInFrames = ticksCounted = 0;
        if (!BigMapPathingMod.Settings.writeSpeed || wall <= 0) return; // v0.35: own switch
        try
        {
            var tm = Find.TickManager;
            float mult = tm.TickRateMultiplier;
            var inv = CultureInfo.InvariantCulture;
            var line = string.Format(inv, "{0:yyyy-MM-dd HH:mm:ss},{1},{2:F0},{3:F0},{4:F1},{5:F1},{6:F2},{7:F3},{8:F0},{9:F2},{10},{11}\n",
                DateTime.Now, tm.CurTimeSpeed, mult, mult * 60f, tps, f / wall, f > 0 ? tf / (double)f : 0,
                t > 0 ? simMs / t : 0, 100.0 * simMs / 1000.0 / wall, f > 0 ? (wall * 1000.0 - simMs) / f : 0, FrameCap.TakeCsv(inv), Adaptive.Level);
            Stats.CreateDir();
            if (!header)
            {
                header = true;
                // v1.0.28 (audit E3/E6): frame budget columns; an older file with fewer columns is kept aside
                const string head = "time,speed,multiplier,targetTps,tps,fps,ticksPerFrame,simMsPerTick,simBusyPct,otherMsPerFrame,budgetMsMean,budgetMsMin,lateHalfToOneHalfMs,lateOver1_5Ms,lateOver8Ms,budgetEndedPct,notReady,handsOffFrames,afterTicksMs,waitForPictureMs,drawCalls,keptPieces,forcedSlowPct,pausedPct,adaptiveLevel\n";
                Stats.RotateIfHeaderChanged(FilePath, head.TrimEnd());
                if (!File.Exists(FilePath)) File.AppendAllText(FilePath, head);
            }
            File.AppendAllText(FilePath, line);
        }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] speed.csv: {e.Message}", 77140405); }
    }
}

/// <summary>
/// v1.0.56 (ADR-0089) trim, off by default. The game gives everything that ticks a second, heavier update (needs, health,
/// skills, mood, components: Thing.TickInterval) every 15 ticks when it is off-screen, but every 1 to 5 ticks when it is in
/// view, depending on the zoom. That is for smoothness at normal speed. At speed 3 and 4 the picture shows only every 8th
/// to 15th tick, so with this on, things in view get the game's off-screen rate there. It also saves working out "is it in
/// view" for every ticking thing on every tick. Shots in the air and jumping pawns keep their own rate, and so does
/// everything at speed 1 and 2.
/// </summary>
public static class ViewRate
{
    private static bool fast;

    public static void Apply(Harmony h) => h.Patch(AccessTools.Method(typeof(GenTicks), nameof(GenTicks.GetCameraUpdateRate)), prefix: new HarmonyMethod(typeof(ViewRate), nameof(Prefix)) { priority = Priority.Low });

    /// <summary>Once per frame, before its ticks.</summary>
    public static void Frame(TickManager tm) => fast = BigMapPathingMod.Settings.fastViewRate && tm.CurTimeSpeed >= TimeSpeed.Superfast && !tm.slower.ForcedNormalSpeed;

    public static bool Prefix(ref int __result, bool __runOriginal) // bugcheck: ok R9 nothing in it can throw
    {
        if (!fast || !__runOriginal) return __runOriginal;
        __result = GenTicks.MaxTickInterval;
        return false;
    }
}
