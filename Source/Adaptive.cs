using System;
using System.Diagnostics;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.24 TPS-adaptive light updates.
/// Once a second it compares the ticks actually run with the speed target. When the game is clearly
/// behind (under 75% of the target while the simulation is using most of the frame time), the
/// pressure level goes up one step (max 3); when it has caught up again (95% of target, or the
/// simulation has lots of spare time), it goes down one step. v1.0.28: "using most of the frame time" means over half
/// of the frames ended their ticks on the frame's time budget; "spare time" means under a fifth did (audit A7). Each level stretches:
///   - wildlife / hostile / downed light-update interval: x(1 + level)  (e.g. 4 -> 8 -> 12 -> 16 ticks)
///   - deep interval updates of off-screen animals: x(1 + level/2)
/// At normal speed (1x) nothing changes: the target is always reachable there.
/// </summary>
public static class Adaptive
{
    public static int Level;
    public static long Raises, Lowers;
    private static long windowStart, simTicks;
    private static int ticks, tickFrames, budgetFrames;
    public static double LastBudgetShare, LastBusy;

    public static int LodFactor => BigMapPathingMod.Settings.adaptiveLod ? 1 + Level : 1;
    public static float DeepFactor => BigMapPathingMod.Settings.adaptiveLod ? 1f + Level * 0.5f : 1f;

    // From SpeedTrims' DoSingleTick finalizer.
    public static void NoteTick(long t)
    {
        ticks++;
        simTicks += t;
    }

    // From SpeedTrims.Update_Postfix (once per frame).
    public static void Frame(TickManager tm)
    {
        long now = Stopwatch.GetTimestamp();
        if (tm.TicksThisFrame > 0) { tickFrames++; if (FrameCap.BudgetEnded(tm)) budgetFrames++; }
        if (windowStart == 0) { windowStart = now; ticks = 0; simTicks = 0; tickFrames = budgetFrames = 0; return; }
        double wall = (now - windowStart) / (double)Stopwatch.Frequency;
        if (wall < 1.0) return;
        int done = ticks;
        double busy = simTicks / (double)Stopwatch.Frequency / wall;
        // v1.0.28 (audit A7): "the simulation is the limit" = most frames' tick loops ended on their time budget. The old
        // test (busy > 0.80 of wall time) could hardly pass with 10-30 ms of drawing per frame, and steady frame rate
        // limits the tick share on purpose, which pushed it into the "lower" branch.
        double share = tickFrames > 0 ? budgetFrames / (double)tickFrames : 0;
        LastBudgetShare = share; LastBusy = busy;
        windowStart = now; ticks = 0; simTicks = 0; tickFrames = budgetFrames = 0;
        if (!BigMapPathingMod.Settings.adaptiveLod || tm.Paused || tm.CurTimeSpeed <= TimeSpeed.Normal)
        {
            Set(0);
            return;
        }
        double target = tm.TickRateMultiplier * 60.0;
        double tps = done / wall;
        if (tps < 0.75 * target && share > 0.5) Set(Math.Min(3, Level + 1));
        else if (tps >= 0.95 * target || share < 0.2) Set(Math.Max(0, Level - 1));
    }

    private static void Set(int level)
    {
        if (level == Level) return;
        if (level > Level) Raises++; else Lowers++;
        Level = level;
        if (BigMapPathingMod.Settings.profileEvents)
            Events.Add("adaptive", $"light-update pressure level {level} (light updates every {BigMapPathingMod.Settings.lodInterval * (1 + level)} ticks)");
    }
}
