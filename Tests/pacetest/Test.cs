// v1.0.56: the real FrameCap and HandsOff code in real time against a copy of the engine's frame pacing (EngineApplication.NextPresentTime,
// main thread at most one picture ahead, render thread 3 ms per picture), with 2.7 ms ticks, 10 ms of drawing and a slow tick now and then.
// Then as in a big fight: a graphics card that needs 42 ms per picture (the wait must go to ticks), and 28 ms of drawing (ticks keep their share).
// v1.0.58: with a lowest frame rate of 20 set, 14.5 ms of drawing (map zoomed far out) steps the frame rate down and 6 ms steps it up again.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Threading;
using BigMapPathing;
using Verse;
using Waylith;
static class Test
{
    static int bad;
    static readonly Random rnd = new Random(3);
    static double Now() => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;
    static void Busy(double ms) { double e = Now() + ms; while (Now() < e) Thread.SpinWait(5); }
    static void Until(double t) { while (Now() < t - 1.5) Thread.Sleep(1); while (Now() < t) Thread.SpinWait(5); }
    static double G(double m, double s) => m + s * Math.Sqrt(-2 * Math.Log(1 - rnd.NextDouble())) * Math.Cos(6.2831853 * rnd.NextDouble());
    static void Set(string field, object v) => typeof(FrameCap).GetField(field, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static)!.SetValue(null, v);

    static int Main()
    {
        Set("Patched", true);
        Set("clockRef", HarmonyLib.AccessTools.FieldRefAccess<TickManager, Stopwatch>("clock"));
        typeof(FrameCap).Assembly.GetType("BigMapPathing.FrameClock")!.GetMethod("Init")!.Invoke(null, new object[] { typeof(FrameCap).GetMethod("HandedOver", BindingFlags.NonPublic | BindingFlags.Static)!.CreateDelegate(typeof(Action)), typeof(FrameCap).GetMethod("FrameStarts", BindingFlags.NonPublic | BindingFlags.Static)!.CreateDelegate(typeof(Action)) });
        Set("clockReady", true);
        var s = BigMapPathingMod.Settings;
        s.steadyFpsTarget = 30; Run("30 FPS", 4, 30, 30, 0);
        s.steadyFpsTarget = 15; Run("15 FPS", 3, 15, 15, 0);
        s.steadyFpsTarget = 30; Run("slow graphics card", 5, 30, 1000 / 42.0, 0, render: 42, tick: 6, wantTicksMs: 24);
        Run("heavy drawing", 5, 30, 1000 / 47.0, 0, after: 28, tick: 9, wantTicksMs: 17);
        s.steadyFpsLowest = 20; Run("zoomed far out, may drop to 20", 5, 30, 20, 0, after: 14.5, tick: 3.7, wantTicksMs: 32);
        Run("200 pawns in view, may drop to 20", 4, 30, 20, 0, after: 22, tick: 4, wantTicksMs: 24);
        Run("zoomed in again", 6, 30, 30, 0, after: 6, tick: 2.2, wantTicksMs: 24);
        Run("speed 1, ticks not short of time", 4, 30, 30, 0, after: 14.5, tick: 4, tps: 60);
        Run("speed 2 in a fight: only reached at 20 FPS, no hopping", 6, 30, 20, 0, after: 20, tick: 3, tps: 180, wantTicksMs: 24);
        Run("paused: back to 30", 4, 30, 30, 0, after: 20, tps: -1);
        Run("one 200 ms frame now and then: stays at 30", 6, 30, 30, 0, after: 6, tick: 2.7, wantTicksMs: 20, slowFrame: 45);
        s.steadyFpsLowest = 0;
        s.handsOffFps = 5; s.handsOffSeconds = 1; s.steadyFpsTarget = 30; Run("hands-off", 3, 30, 5, 0);
        Run("awake after the mouse moved", 0.9, 30, 30, 0.01);
        Console.WriteLine(bad == 0 ? "pacetest: steady 30 and 15 FPS held without dropped pictures; a slow graphics card or heavy drawing leaves ticks their time; the frame rate steps down to 20 and back when asked; hands-off mode starts and ends" : "pacetest: " + bad + " wrong");
        return bad;
    }

    static void Run(string name, double seconds, int cap, double wantFps, double mouseAt, double render = 3, double after = 10, double tick = 2.7, double wantTicksMs = 0, double tps = 0, int slowFrame = 0)
    {
        var app = EngineApplication.Instance;
        var tm = new TickManager();
        var shown = new List<double>();
        app._nextPresentAt = 0; app._pacingPresents = true;
        double start = Now(), prev = 0, from = start;
        int frames = 0, dropped = 0;
        double ticksMs = 0, debt = 0; // debt: game time not ticked yet, as the game keeps it (tps 0: far from the speed's target; -1: paused)
        bool moved = false, half = false; int lowest = 999;
        while (Now() - start < seconds * 1000)
        {
            if (shown.Count >= 2) Until(shown[^2]);
            app.Begin();
            double now = Now(), interval = 1000.0 / (UnityEngine.Application.targetFrameRate > 0 ? UnityEngine.Application.targetFrameRate : cap);
            long step = (long)(Stopwatch.Frequency * interval / 1000), ts = Stopwatch.GetTimestamp();
            app._nextPresentAt = app._nextPresentAt + step > ts ? app._nextPresentAt + step : ts + step;
            double due = app._nextPresentAt * 1000.0 / Stopwatch.Frequency;
            if (!half && now - start > seconds * 500) { half = true; frames = dropped = 0; ticksMs = 0; from = now; lowest = 999; } // judged on the second half
            else if (prev > 0 && due - prev > interval * 1.4) dropped++;
            UnityEngine.Time.unscaledDeltaTime = (float)((due - prev) / 1000);
            prev = due;
            if (mouseAt > 0 && !moved && now - start > mouseAt * 1000) { moved = true; UnityEngine.Input.mousePosition = new UnityEngine.Vector3(5, (float)now, 0); }
            Busy(0.5);
            FrameCap.Update_Prefix(tm);
            tm.clock.Restart();
            int n = 0;
            debt = tps == 0 ? 1e9 : tps < 0 ? 0 : Math.Min(debt, 0) + interval;
            tm.Paused = tps < 0;
            while (debt > 0 && n < 40 * FrameCap.TickCapFactor())
            {
                Busy(Math.Max(0.4, G(tick, tick * 0.13)) + (rnd.NextDouble() < 0.01 ? 8 : 0));
                n++;
                if (tps > 0) debt -= 1000 / tps;
                if (FrameCap.StopValue(tm.clock) > FrameCap.Budget()) break;
            }
            tm.TicksThisFrame = n;
            ticksMs += tm.clock.Elapsed.TotalMilliseconds;
            FrameCap.Update_Postfix(tm);
            Busy(slowFrame > 0 && frames % slowFrame == slowFrame / 2 ? 200 : Math.Max(3, G(after, after * 0.12)));
            lowest = Math.Min(lowest, UnityEngine.Application.targetFrameRate > 0 ? UnityEngine.Application.targetFrameRate : cap);
            app.Raise();
            shown.Add(Math.Max(Math.Max(Now(), shown.Count > 0 ? shown[^1] : 0) + render, due));
            frames++;
        }
        double fps = frames * 1000.0 / (Now() - from);
        ticksMs /= frames;
        bool ok = (slowFrame > 0 ? lowest == wantFps : Math.Abs(fps - wantFps) <= wantFps * 0.08) && (wantFps < 10 || wantTicksMs > 0 || dropped == 0) && ticksMs >= wantTicksMs;
        if (Environment.GetEnvironmentVariable("SHOW") != null) Console.WriteLine($"{name}: {fps:F1} FPS, {ticksMs:F1} ms of ticks per frame, {dropped} dropped, csv {FrameCap.TakeCsv(CultureInfo.InvariantCulture)}");
        if (!ok) { bad++; Console.WriteLine($"wrong: {name}: {fps:F1} FPS (wanted {wantFps:F1}), {ticksMs:F1} ms of ticks per frame (wanted {wantTicksMs}), {dropped} dropped, csv {FrameCap.TakeCsv(CultureInfo.InvariantCulture)}"); }
    }
}
