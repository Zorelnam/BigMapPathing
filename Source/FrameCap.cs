using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.50 steady frame rate. Vanilla runs ticks each frame until 45 ms have passed (or the speed's tick limit is
/// reached), then draws; when the simulation is busy that gives ~15-20 uneven FPS, and when it is idle the game
/// draws as many frames as the monitor allows. With this on, frames are capped at 15, 20, 30 or 60 FPS and ticks get
/// every millisecond the picture doesn't need. The speed's target TPS is still the upper limit. Nothing in the
/// simulation or the save changes.
/// v1.0.28 (audit E1-E4): vanilla also stops after 2 x speed ticks per frame, which halved Speed 1 at 30 FPS and quartered
/// it at 15; that limit now matches what 60 FPS allows. The time check uses exact time plus one average tick.
/// v1.0.56 (ADR-0088): the engine gives every picture a time to appear before its frame starts (one frame length after
/// the last picture's). Ticks now end so that the frame is finished half a frame length before that time. The controller
/// before this one only saw the engine's reported frame length, which hides a late frame until a whole one is lost: in a
/// simulation of the engine's pacing three of four pictures came late and one or two per second were dropped.
/// </summary>
public static class FrameCap
{
    private const float VanillaBudget = 45.45454f;
    public static float BudgetMs = 15f;
    public static bool Patched;
    private static int savedTarget = int.MinValue, savedVsync = -1;
    private static AccessTools.FieldRef<TickManager, Stopwatch>? clockRef;

    private static bool On => BigMapPathingMod.Settings.steadyFps && Current.ProgramState == ProgramState.Playing;
    private static bool clockReady;
    // v1.0.14: 15 and 20 FPS too (player: drawing took ~16 ms of each 33 ms frame at 30 FPS)
    private static int Chosen => BigMapPathingMod.Settings.steadyFpsTarget switch { >= 60 => 60, >= 30 => 30, >= 20 => 20, _ => 15 };
    private static int Fps => lowered > 0 ? lowered : Chosen;

    public static void Apply(Harmony h)
    {
        clockRef = AccessTools.FieldRefAccess<TickManager, Stopwatch>("clock");
        try { rootPosRef = AccessTools.FieldRefAccess<CameraDriver, Vector3>("rootPos"); } catch { rootPosRef = null; } // zoom is still tracked without it
        var m = AccessTools.Method(typeof(TickManager), nameof(TickManager.TickManagerUpdate));
        h.Patch(m, transpiler: new HarmonyMethod(typeof(FrameCap), nameof(Transpiler)),
            prefix: new HarmonyMethod(typeof(FrameCap), nameof(Update_Prefix)), postfix: new HarmonyMethod(typeof(FrameCap), nameof(Update_Postfix)));
        try { FrameClock.Init(HandedOver, FrameStarts); clockReady = true; }
        catch (Exception e) { Log.Warning($"[BigMapPathing] Steady frame rate: the engine's picture times can't be read ({e.Message}); ticks get a fixed share of each frame."); }
        // v0.56.1: back in the main menu, the player's own frame rate settings return
        var entry = AccessTools.Method(typeof(UIRoot_Entry), nameof(UIRoot_Entry.UIRootOnGUI));
        if (entry != null) h.Patch(entry, postfix: new HarmonyMethod(typeof(FrameCap), nameof(Menu_Postfix)));
    }

    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code)
    {
        var list = new List<CodeInstruction>(code);
        int found = 0, caps = 0;
        bool IsCap(int i) => list[i].opcode == OpCodes.Ldc_R4 && list[i].operand is float two && two == 2f && i + 1 < list.Count && list[i + 1].opcode == OpCodes.Mul;
        int capCandidates = 0;
        for (int i = 0; i < list.Count; i++) if (IsCap(i)) capCandidates++;
        var elapsedMs = AccessTools.PropertyGetter(typeof(Stopwatch), nameof(Stopwatch.ElapsedMilliseconds));
        for (int i = 0; i < list.Count; i++)
        {
            var ci = list[i];
            if (ci.opcode == OpCodes.Ldc_R4 && ci.operand is float f && Math.Abs(f - VanillaBudget) < 0.01f)
            {
                found++;
                // v1.0.28 (audit E4): "clock.ElapsedMilliseconds > 45.45" became "StopValue(clock) > Budget()". Off: the
                // same whole milliseconds as vanilla; on: exact time plus one average tick (don't start a tick that won't fit).
                if (i >= 2 && list[i - 1].opcode == OpCodes.Conv_R4 && list[i - 2].Calls(elapsedMs))
                {
                    list[i - 2] = new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(FrameCap), nameof(StopValue))).MoveLabelsFrom(list[i - 2]);
                    list[i - 1] = new CodeInstruction(OpCodes.Nop).MoveLabelsFrom(list[i - 1]);
                    Exact = true;
                }
                list[i] = new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(FrameCap), nameof(Budget))).MoveLabelsFrom(ci);
                continue;
            }
            // v1.0.28 (audit E1): "ticksThisFrame < tickRateMultiplier * 2" (1.7 IL: ldloc.1; ldc.r4 2; mul; blt)
            if (capCandidates == 1 && IsCap(i))
            {
                caps++;
                list[i] = new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(FrameCap), nameof(TickCapFactor))).MoveLabelsFrom(ci);
            }
        }
        Patched = found == 1;
        CapPatched = caps == 1;
        if (found != 1) Log.Warning($"[BigMapPathing] Steady frame rate: expected one 45 ms frame limit in TickManagerUpdate, found {found}; the option may not work.");
        if (capCandidates != 1) Log.Warning($"[BigMapPathing] Steady frame rate: expected one per-frame tick limit (2 x speed) in TickManagerUpdate, found {capCandidates}; left as it is, so at 15-30 FPS the speed may stay capped.");
        return list;
    }

    public static bool CapPatched, Exact;
    /// <summary>The steady frame length while the cap is applied, else 0.</summary>
    public static float TargetFrameMs => On && savedTarget != int.MinValue ? 1000f / Fps : 0f;
    private static float avgTickMs = 4f;
    public static bool StoppedByBudget;
    private static float lastStop;

    /// <summary>Vanilla stops after 2 x speed ticks per frame: 120 x speed per second at 60 FPS, but half of that at 30,
    /// a quarter at 15. With steady frame rate on, the limit is what 60 FPS would allow; the speed's target still limits.</summary>
    public static float TickCapFactor() => !Patched ? 2f : HandsOff.Active ? 120f / HandsOff.Fps : On ? Math.Max(2f, 120f / Fps) : 2f;

    /// <summary>Did this frame's tick loop end on its time budget (not on the speed target or the per-frame limit)?
    /// Read by Adaptive (audit A7), with or without steady frame rate.</summary>
    public static bool BudgetEnded(TickManager tm) => tm.TicksThisFrame > 0 && !tm.Paused && lastStop > Budget();

    public static float StopValue(Stopwatch clock)
    {
        if (HandsOff.Active) { if (HandsOff.Interrupted()) return lastStop = float.MaxValue; } // the player is back: show it now
        else if (!On) return lastStop = clock.ElapsedMilliseconds; // vanilla: whole milliseconds
        return lastStop = (float)clock.Elapsed.TotalMilliseconds + avgTickMs;
    }

    // v0.51 smooth camera: while the camera pans or zooms (and for a moment after), ticks get 8 ms per frame instead of 45 so the
    // movement stays smooth. v1.0.56 (ADR-0088): only without steady frame rate. With it, ticks used to get 40-50% of their time while the
    // camera moved, which halved TPS whenever the player looked around; its pictures are evenly spaced now with full ticks.
    private static bool panning;
    private static float panUntil;
    private static Vector3 lastCamPos;
    private static float lastCamSize = -1f;
    private const float PanHoldSeconds = 0.3f, PanVanillaMs = 8f;
    public static long PanFrames;
    private static AccessTools.FieldRef<CameraDriver, Vector3>? rootPosRef;

    private static bool PanOn => BigMapPathingMod.Settings.smoothCamera && !BigMapPathingMod.Settings.steadyFps && Current.ProgramState == ProgramState.Playing;

    /// <summary>Milliseconds a frame may spend on ticks (vanilla: 45.45).</summary>
    public static float Budget()
    {
        if (HandsOff.Active) return HandsOff.BudgetMs;
        return On ? BudgetMs : panning ? PanVanillaMs : VanillaBudget;
    }

    private static void TrackCamera()
    {
        if (!PanOn || WorldRendererUtility.WorldSelected || Find.CameraDriver == null) { panning = false; lastCamSize = -1f; return; }
        var cd = Find.CameraDriver;
        Vector3 pos = rootPosRef != null ? rootPosRef(cd) : Vector3.zero;
        float size = cd.RootSize;
        float now = Time.realtimeSinceStartup;
        if (lastCamSize >= 0f && ((pos - lastCamPos).sqrMagnitude > 0.0004f || Math.Abs(size - lastCamSize) > 0.01f)) panUntil = now + PanHoldSeconds;
        lastCamPos = pos; lastCamSize = size;
        panning = now < panUntil;
        if (panning) PanFrames++;
    }

    // Time from the end of the ticks until the main thread hands the picture over (drawing and interface), averaged.
    public static float AfterMs { get; private set; } = 10f;
    private static long ticksEndedAt;
    public static long FramesAdapted, LateFrames, LateSmall, LateBig, NotReady, BudgetFramesStopped, FramesWithTicks;
    public static double BudgetSum;
    public static float BudgetMin = float.MaxValue;
    private static bool loggedDisplay;

    public static void Update_Prefix(TickManager __instance)
    {
        try
        {
            EngineCheck.Frame();
            XRay.Frame(__instance);
            WorkSkip.Frame();
            HandsOff.Frame(__instance);
            ViewRate.Frame(__instance);
            if (!On) { Restore(); return; }
            Step();
            Enforce();
            BudgetMs = Plan(1000f / Fps);
        }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Steady frame rate failed: {e}", 0xF2A3E); }
    }

    private static int lowered;           // the frame rate while it is below the chosen one, else 0
    // when it last changed; share of frames whose ticks ran out of time; ticks and drawing per frame. Averages over about a second, so one slow frame changes nothing
    private static float steppedAt, outOfTime, tickMsAvg, afterAvg = 8f;

    /// <summary>v1.0.58 (ADR-0092, option): drawing can take half of every frame (map zoomed all the way out: 14 ms, hundreds of pawns in view: 20 ms),
    /// and at a fixed frame rate ticks only get the rest. With a lowest frame rate set, the frame rate goes down in steps of 5 until ticks
    /// have 70% of the time (or, when they reach the game speed with less, until they have that), and up again when drawing gets
    /// cheaper; at most one change per second.</summary>
    private static void Step()
    {
        int top = Chosen, low = BigMapPathingMod.Settings.steadyFpsLowest;
        if (low <= 0 || low >= top) { lowered = 0; return; }
        float now = Time.realtimeSinceStartup;
        if (now - steppedAt < 1f) return; // bugcheck: ok R2 real-time seconds
        int cur = Fps;
        float ticks = outOfTime > 0.5f ? 700f : Math.Min(700f, tickMsAvg * cur * 1.15f); // ms per second they should have
        float fits = (1000f - ticks) / Math.Max(1f, afterAvg);                            // frames per second the rest is enough for
        int step = Mathf.Clamp((int)(fits / 5f) * 5, low, top);
        if (step > cur) step = Mathf.Clamp((int)(fits / 5.5f) * 5, cur, top); // up only with a tenth to spare, so it doesn't hop between two steps
        if (step == cur) return;
        lowered = step < top ? step : 0;
        steppedAt = now;
    }

    // How long the main thread stood still before this frame because the render thread or the graphics card was more than one
    // picture behind; what the last frame's ticks took; and how long ticks can take without the picture coming later (0: no such wait).
    private static float waitMs, ticksMs, freeMs;
    private static long handedOverAt;
    private static double waitSum, afterSum;
    private static long drawCalls, keptCalls;
    private static int handed, framesSeen, framesSlowed, framesPaused;

    /// <summary>Milliseconds for this frame's ticks: until half a frame length before the picture is due, less what drawing
    /// usually takes. The engine lets the main thread run up to one frame ahead, so half of one absorbs a slow tick or a
    /// memory cleanup without a late picture, and a frame that ran over is made up for by the next one.
    /// Two things can make the picture late whatever the ticks do, mostly in big fights; giving ticks less time wouldn't help then, it
    /// only starved them (1 tick per frame in the raids of 22 Dec):
    ///  - the render thread or the graphics card can't keep up: the main thread waits for it, and that wait goes to ticks;
    ///  - drawing itself fills the frame: ticks still get up to 44% of the main thread's time, so the frame rate gives way.</summary>
    private static float Plan(float frameMs)
    {
        float due = clockReady ? FrameClock.MsUntilDue() : float.NaN;
        float ms = (float.IsNaN(due) ? frameMs - 2f : due - frameMs * 0.5f) - AfterMs;
        freeMs = StoppedByBudget && waitMs > 2f ? Math.Min(100f, ticksMs + waitMs - 1f) : freeMs * 0.97f - 0.1f; // shrinks slowly until a wait shows again
        if (freeMs < ms) freeMs = 0f;
        float least = AfterMs * 0.8f * Mathf.Clamp(AfterMs / frameMs * 4f - 2f, 0f, 1f); // nothing until drawing takes half the frame, all from three quarters on
        return Math.Max(freeMs, Mathf.Clamp(ms, Math.Max(1f, least), frameMs * 1.5f));
    }

    /// <summary>The engine's event at the start of its work on a frame, after any waiting.</summary>
    private static void FrameStarts()
    {
        if (handedOverAt == 0) return;
        float ms = (Stopwatch.GetTimestamp() - handedOverAt) * 1000f / Stopwatch.Frequency;
        handedOverAt = 0;
        waitMs = ms < 250f ? ms : 0f; // longer: the game was in the background
        waitSum += waitMs;
    }

    /// <summary>The engine's event at the end of the main thread's work on a frame.</summary>
    private static void HandedOver()
    {
        if (ticksEndedAt == 0) return;
        float ms = (Stopwatch.GetTimestamp() - ticksEndedAt) * 1000f / Stopwatch.Frequency;
        ticksEndedAt = 0;
        if (ms < 250f) AfterMs = AfterMs * 0.8f + ms * 0.2f; // longer: a window or a save, not drawing
        afterAvg = afterAvg * 0.95f + Math.Min(ms, 40f) * 0.05f;
        afterSum += ms; handed++; drawCalls += FrameClock.DrawCalls; keptCalls += KeptDrawing.ShownNow;
        if (On && !HandsOff.Active && FrameClock.MsUntilDue() < 0f) NotReady++;
        handedOverAt = Stopwatch.GetTimestamp();
    }

    public static void Update_Postfix(TickManager __instance)
    {
        try
        {
            int n = __instance.TicksThisFrame;
            StoppedByBudget = BudgetEnded(__instance); // before the camera check can change the budget
            framesSeen++;
            if (__instance.Paused) framesPaused++;
            else if (__instance.slower.ForcedNormalSpeed) framesSlowed++;
            TrackCamera();
            if (n > 0)
            {
                float tickMs = ticksMs = clockRef != null ? (float)clockRef(__instance).Elapsed.TotalMilliseconds : 0f;
                FramesWithTicks++;
                if (StoppedByBudget) BudgetFramesStopped++;
                avgTickMs = avgTickMs * 0.8f + tickMs / n * 0.2f;
            }
            outOfTime = outOfTime * 0.95f + (StoppedByBudget ? 0.05f : 0f);
            tickMsAvg = tickMsAvg * 0.95f + (n > 0 ? ticksMs * 0.05f : 0f);
            if (On && !HandsOff.Active)
            {
                // for speed.csv: how much longer than planned the engine reports this frame (a dropped picture is a whole frame)
                float late = Time.unscaledDeltaTime * 1000f - 1000f / Fps;
                if (late > 1.5f) { LateFrames++; if (late > 8f) LateBig++; } else if (late > 0.5f) LateSmall++;
                float b = Budget();
                BudgetSum += b; FramesAdapted++; if (b < BudgetMin) BudgetMin = b;
            }
            ticksEndedAt = Stopwatch.GetTimestamp();
        }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Steady frame rate failed: {e}", 0xF2A3F); }
    }

    /// <summary>For speed.csv (every ~5 s): mean and lowest budget, late-frame counts, pictures not ready in time, hands-off frames, then with or
    /// without steady frame rate: mean time after the ticks, mean wait for the render thread, draw calls per frame, kept pieces shown per frame (v1.0.59), share of frames the game held at speed 1 and share paused. Resets.</summary>
    public static string TakeCsv(System.Globalization.CultureInfo inv)
    {
        string r = FramesAdapted == 0 ? ",,,,," : string.Format(inv, "{0:F1},{1:F1},{2},{3},{4},{5:F0}",
            BudgetSum / FramesAdapted, BudgetMin, LateSmall, LateFrames, LateBig, FramesWithTicks > 0 ? 100.0 * BudgetFramesStopped / FramesWithTicks : 0);
        r += string.Format(inv, ",{0},{1},{2:F1},{3:F1},{4:F0},{5:F0},{6:F0},{7:F0}", NotReady, HandsOff.Frames, handed > 0 ? afterSum / handed : 0, handed > 0 ? waitSum / handed : 0, handed > 0 ? drawCalls / handed : 0, handed > 0 ? keptCalls / handed : 0, framesSeen > 0 ? 100.0 * framesSlowed / framesSeen : 0, framesSeen > 0 ? 100.0 * framesPaused / framesSeen : 0);
        afterSum = waitSum = 0; drawCalls = keptCalls = 0; handed = framesSeen = framesSlowed = framesPaused = 0;
        FramesAdapted = LateFrames = LateSmall = LateBig = NotReady = HandsOff.Frames = BudgetFramesStopped = FramesWithTicks = 0; BudgetSum = 0; BudgetMin = float.MaxValue;
        return r;
    }

    private static readonly bool Waylith = AccessTools.TypeByName("Waylith.EngineApplication") != null;

    private static void Enforce()
    {
        int fps = Fps;
        if (savedTarget == int.MinValue) { savedTarget = Application.targetFrameRate; savedVsync = QualitySettings.vSyncCount; }
        if (!Waylith && QualitySettings.vSyncCount != 0) QualitySettings.vSyncCount = 0; // with vsync on, the frame cap is ignored (Waylith has no vsync setting: it only logs a warning)
        if (Application.targetFrameRate != fps) Application.targetFrameRate = fps;
        if (!loggedDisplay)
        {
            loggedDisplay = true; // v1.0.28 (audit E3): to tell limiter jitter from vsync steps in the late-frame counts
            try { Log.Message($"[BigMapPathing] Steady frame rate: target {Application.targetFrameRate} FPS, vSyncCount {QualitySettings.vSyncCount}, refresh {Screen.currentResolution.refreshRateRatio.value:0.#} Hz{(Waylith ? " (Waylith)" : "")}."); }
            catch (Exception e) { Log.Message("[BigMapPathing] Steady frame rate: display settings unreadable: " + e.Message); }
        }
    }

    public static void Menu_Postfix() { if (savedTarget != int.MinValue) Restore(); XRay.Frame(null); }

    private static void Restore()
    {
        if (savedTarget == int.MinValue) return;
        Application.targetFrameRate = savedTarget;
        if (!Waylith && savedVsync >= 0) QualitySettings.vSyncCount = savedVsync;
        savedTarget = int.MinValue; savedVsync = -1;
    }

    public static string Status => !BigMapPathingMod.Settings.steadyFps ? "off" : !Patched ? "not active (game code changed)"
        : $"{Fps} FPS{(lowered > 0 ? " (lowered from " + Chosen + ": drawing is heavy)" : "")}, ticks get {(On ? Budget() : 0f):0.0} ms per frame";
}

/// <summary>v1.0.56 (ADR-0088): when the picture of the frame being made is due. Waylith keeps it in EngineApplication; its own
/// class, so the engine's types are only touched here.</summary>
internal static class FrameClock
{
    private static AccessTools.FieldRef<global::Waylith.EngineApplication, long> due = null!;
    private static AccessTools.FieldRef<global::Waylith.EngineApplication, bool> paced = null!;
    private static System.Collections.ICollection? drawn;

    /// <summary>Draw calls the frame just handed over has (map only; for speed.csv).</summary>
    public static int DrawCalls => drawn?.Count ?? 0;

    public static void Init(Action handedOver, Action frameStarts)
    {
        due = AccessTools.FieldRefAccess<global::Waylith.EngineApplication, long>("_nextPresentAt");
        paced = AccessTools.FieldRefAccess<global::Waylith.EngineApplication, bool>("_pacingPresents");
        MsUntilDue(); // throws here if the engine changed
        drawn = AccessTools.Field(typeof(global::Waylith.Rendering.MeshDrawSubmission), "Commands")?.GetValue(null) as System.Collections.ICollection;
        global::Waylith.EngineApplication.Instance.FrameEnqueued += _ => Safe(handedOver);
        global::Waylith.EngineApplication.Instance.PrePollEvents += _ => Safe(frameStarts);
    }

    // an error in one of the engine's own events would end the game
    private static void Safe(Action a)
    {
        try { a(); }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Steady frame rate, frame times: {e}", 0xF2A40); }
    }

    /// <summary>Negative when the time has passed; not a number while the engine isn't timing pictures (no frame rate limit).</summary>
    public static float MsUntilDue()
    {
        var app = global::Waylith.EngineApplication.Instance;
        return paced(app) ? (due(app) - Stopwatch.GetTimestamp()) * 1000f / Stopwatch.Frequency : float.NaN;
    }
}

/// <summary>
/// v1.0.56 (ADR-0086) hands-off mode. Drawing a frame takes 10-13 ms of the main thread whatever the frame rate, so at 30 FPS
/// a quarter to a third of every second isn't ticks. While nobody has touched the mouse or keyboard for a while at speed 3
/// or 4, frames are made long (5 pictures a second by default) and the time goes to ticks. The first input ends the tick loop
/// after the tick it is in, so the game answers at once; a new letter, danger on the map, a pause or a slower speed end it too.
/// Input to other programs doesn't count while the game is in the background. The engine's frame limit isn't touched: a
/// picture appears as soon as its long frame is done. Nothing in the simulation changes; what the game does once per frame
/// (power and light connections after a building changes) comes at the slower rate, as on a slow PC.
/// </summary>
public static class HandsOff
{
    public static bool Active { get; private set; }
    public static long Frames;
    public static float BudgetMs { get; private set; } = 150f;
    public static int Fps => Mathf.Clamp(BigMapPathingMod.Settings.handsOffFps, 2, 15);
    private static float idleSince;
    private static int letters;
    private static uint lastInput;
    private static Vector3 mouse;
    private static bool told;

    public static void Frame(TickManager tm)
    {
        var s = BigMapPathingMod.Settings;
        if (s.handsOffFps <= 0) { Active = false; return; }
        float now = Time.realtimeSinceStartup;
        int n = Find.LetterStack.LettersListForReading.Count;
        if (Touched() || n > letters || tm.Paused || tm.CurTimeSpeed < TimeSpeed.Superfast || tm.slower.ForcedNormalSpeed || idleSince == 0f
            || (Find.CurrentMap is { } map && map.dangerWatcher.DangerRating != StoryDanger.None) || TestRunner.Running || CalmAB.Running) idleSince = now; // tests compare normal play
        letters = n;
        Active = now - idleSince >= s.handsOffSeconds; // bugcheck: ok R2 real-time seconds
        if (!Active) return;
        Frames++;
        BudgetMs = 1000f / Fps - FrameCap.AfterMs - 1f;
        if (told) return;
        told = true; // once per session, so a choppy picture explains itself
        Messages.Message($"Big Map Pathing: hands-off mode, {Fps} pictures a second until you touch the mouse or keyboard.", MessageTypeDefOf.SilentInput, false);
    }

    /// <summary>Asked after every tick while the mode is on.</summary>
    public static bool Interrupted() => windows && Application.isFocused && InputTime() != lastInput;

    private static bool Touched()
    {
        if (windows)
        {
            uint t = InputTime();
            bool touched = Application.isFocused && t != lastInput;
            lastInput = t;
            return touched;
        }
        Vector3 at = Input.mousePosition;
        bool moved = at != mouse;
        mouse = at;
        return moved || Input.anyKey || Input.anyKeyDown || Input.mouseScrollDelta != Vector2.zero;
    }

    // Windows notes the time of the last mouse or keyboard input; reading it doesn't touch the game's own input handling.
    private static bool windows = OperatingSystem.IsWindows();
    [StructLayout(LayoutKind.Sequential)] private struct LastInput { public uint size, time; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput info);

    private static uint InputTime()
    {
        var i = new LastInput { size = 8 };
        try { if (GetLastInputInfo(ref i)) return i.time; }
        catch (Exception e) { windows = false; Log.Message("[BigMapPathing] Hands-off mode: input time not available (" + e.Message + "); the game's own input is used."); }
        return lastInput;
    }
}
