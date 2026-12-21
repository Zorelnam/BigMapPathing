using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using RimWorld.Planet;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.50 steady frame rate. Vanilla runs ticks each frame until 45 ms have passed (or the speed's tick limit is
/// reached), then draws; when the simulation is busy that gives ~15-20 uneven FPS, and when it is idle the game
/// draws as many frames as the monitor allows. With this on, frames are capped at 30 or 60 FPS and the time a
/// frame may spend on ticks adapts every frame: if the last frame came late the tick time shrinks, if it was on
/// time and ticks had used all their time it grows. The frame rate holds and every spare millisecond goes to ticks.
/// The speed's target TPS is still the upper limit. Nothing in the simulation or the save changes.
/// v1.0.28 (audit E1-E5, 1.7 checked): vanilla also stops after 2 x speed ticks per frame, which halved Speed 1 at 30 FPS
/// and quartered it at 15; that limit now matches what 60 FPS allows. The time check uses exact time plus one average
/// tick instead of whole milliseconds after the tick; the controller judges each frame by its own numbers, needs two
/// late frames to cut, has no dead band, and ignores frames with no ticks.
/// </summary>
public static class FrameCap
{
    private const float VanillaBudget = 45.45454f;
    public static float BudgetMs = 15f;
    public static bool Patched;
    private static int savedTarget = int.MinValue, savedVsync = -1;
    private static AccessTools.FieldRef<TickManager, Stopwatch>? clockRef;

    private static bool On => BigMapPathingMod.Settings.steadyFps && Current.ProgramState == ProgramState.Playing;
    // v1.0.14: 15 and 20 FPS too (player: drawing took ~16 ms of each 33 ms frame at 30 FPS)
    private static int Fps => BigMapPathingMod.Settings.steadyFpsTarget switch { >= 60 => 60, >= 30 => 30, >= 20 => 20, _ => 15 };

    public static void Apply(Harmony h)
    {
        clockRef = AccessTools.FieldRefAccess<TickManager, Stopwatch>("clock");
        try { rootPosRef = AccessTools.FieldRefAccess<CameraDriver, Vector3>("rootPos"); } catch { rootPosRef = null; } // zoom is still tracked without it
        var m = AccessTools.Method(typeof(TickManager), nameof(TickManager.TickManagerUpdate));
        h.Patch(m, transpiler: new HarmonyMethod(typeof(FrameCap), nameof(Transpiler)),
            postfix: new HarmonyMethod(typeof(FrameCap), nameof(Update_Postfix)));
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
    public static float TickCapFactor() => On && Patched ? Math.Max(2f, 120f / Fps) : 2f;

    /// <summary>Did this frame's tick loop end on its time budget (not on the speed target or the per-frame limit)?
    /// Read by Adaptive (audit A7), with or without steady frame rate.</summary>
    public static bool BudgetEnded(TickManager tm) => tm.TicksThisFrame > 0 && !tm.Paused && lastStop > Budget();

    public static float StopValue(Stopwatch clock)
    {
        if (!On) return lastStop = clock.ElapsedMilliseconds; // vanilla: whole milliseconds
        return lastStop = (float)clock.Elapsed.TotalMilliseconds + avgTickMs;
    }

    // v0.51 smooth camera: while the camera pans or zooms (and for a moment after), ticks get a smaller share of the
    // frame so the movement stays smooth. With steady frame rate on, ticks get 40% of their usual time (adapting on
    // its own while panning); with it off, the 45 ms vanilla limit drops to 8 ms.
    public static float PanBudgetMs = 6f;
    private static bool panning;
    private static float panUntil;
    private static Vector3 lastCamPos;
    private static float lastCamSize = -1f;
    private const float PanHoldSeconds = 0.3f, PanVanillaMs = 8f;
    public static long PanFrames;
    private static AccessTools.FieldRef<CameraDriver, Vector3>? rootPosRef;

    private static bool PanOn => BigMapPathingMod.Settings.smoothCamera && Current.ProgramState == ProgramState.Playing;

    /// <summary>Milliseconds a frame may spend on ticks (vanilla: 45.45).</summary>
    public static float Budget()
    {
        if (panning) return On ? PanBudgetMs : PanVanillaMs;
        return On ? BudgetMs : VanillaBudget;
    }

    private static void TrackCamera()
    {
        bool was = panning;
        if (!PanOn || WorldRendererUtility.WorldSelected || Find.CameraDriver == null) { panning = false; lastCamSize = -1f; return; }
        var cd = Find.CameraDriver;
        Vector3 pos = rootPosRef != null ? rootPosRef(cd) : Vector3.zero;
        float size = cd.RootSize;
        float now = Time.realtimeSinceStartup;
        if (lastCamSize >= 0f && ((pos - lastCamPos).sqrMagnitude > 0.0004f || Math.Abs(size - lastCamSize) > 0.01f)) panUntil = now + PanHoldSeconds;
        lastCamPos = pos; lastCamSize = size;
        panning = now < panUntil;
        if (panning && !was) PanBudgetMs = Math.Max(1f, BudgetMs * 0.4f);
        if (panning) PanFrames++;
    }

    // v1.0.28 (audit E2/E3/E5): judge each frame with its own numbers. Time.unscaledDeltaTime read now is the length of the
    // previous frame, whose ticks ran on the previous budget and took prevTickMs.
    private static float prevTickMs = -1f, prevPanTickMs = -1f;
    private static bool prevUsedAll, prevLate, prevPanUsed;
    public static long FramesAdapted, LateFrames, LateSmall, LateBig, BudgetFramesStopped, FramesWithTicks;
    public static double BudgetSum;
    public static float BudgetMin = float.MaxValue;
    private static bool loggedDisplay;

    public static void Update_Postfix(TickManager __instance)
    {
        try
        {
            int n = __instance.TicksThisFrame;
            float tickMs = clockRef != null && n > 0 ? (float)clockRef(__instance).Elapsed.TotalMilliseconds : 0f;
            StoppedByBudget = BudgetEnded(__instance); // before the camera check can change the budget
            TrackCamera();
            if (n > 0) { FramesWithTicks++; if (StoppedByBudget) BudgetFramesStopped++; avgTickMs = avgTickMs * 0.8f + tickMs / n * 0.2f; }
            if (!On) { Restore(); prevTickMs = -1f; return; }
            Enforce();
            float frameMs = 1000f / Fps;
            float late = Time.unscaledDeltaTime * 1000f - frameMs; // the previous frame's
            BudgetSum += BudgetMs; FramesAdapted++; if (BudgetMs < BudgetMin) BudgetMin = BudgetMs;
            if (late > 1.5f) { LateFrames++; if (late > 8f) LateBig++; } else if (late > 0.5f) LateSmall++;
            bool isLate = late > 1.5f && late < 1000f;
            if (panning)
            {
                // while the camera moves, adapt the smaller panning share on its own; the usual budget is kept for afterwards
                bool usedPan = n > 0 && tickMs >= PanBudgetMs - avgTickMs;
                if (n > 0 && !__instance.Paused && prevPanTickMs >= 0f)
                {
                    if (isLate && (prevLate || late > frameMs * 0.5f)) PanBudgetMs = Math.Min(PanBudgetMs, prevPanTickMs - Math.Min(late, prevPanTickMs * 0.25f));
                    else if (!isLate && prevPanUsed) PanBudgetMs += 0.25f;
                }
                PanBudgetMs = Mathf.Clamp(PanBudgetMs, 1f, Math.Max(1f, BudgetMs * 0.5f));
                prevPanTickMs = n > 0 ? tickMs : -1f; prevPanUsed = usedPan; prevLate = isLate;
                return;
            }
            prevPanTickMs = -1f;
            // frames with no ticks (paused, a heavy window) say nothing about the tick budget (E5)
            if (n > 0 && !__instance.Paused && prevTickMs >= 0f)
            {
                // a cut needs two late frames in a row, or one very late one, and never goes below what the late
                // frame's ticks took minus the lateness (capped at a quarter): one overload, one cut (E2/E3)
                if (isLate && (prevLate || late > frameMs * 0.5f)) BudgetMs = Math.Min(BudgetMs, prevTickMs - Math.Min(late, prevTickMs * 0.25f));
                else if (!isLate && prevUsedAll) BudgetMs += 0.5f; // on time (no dead band) and ticks used their time: give more
            }
            BudgetMs = Mathf.Clamp(BudgetMs, 1f, frameMs);
            prevTickMs = n > 0 && !__instance.Paused ? tickMs : -1f;
            prevUsedAll = StoppedByBudget;
            prevLate = isLate;
        }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Steady frame rate failed: {e}", 0xF2A3E); }
    }

    /// <summary>For speed.csv (every ~5 s): mean and lowest budget, late-frame counts. Resets.</summary>
    public static string TakeCsv(System.Globalization.CultureInfo inv)
    {
        string r = FramesAdapted == 0 ? ",,,,," : string.Format(inv, "{0:F1},{1:F1},{2},{3},{4},{5:F0}",
            BudgetSum / FramesAdapted, BudgetMin, LateSmall, LateFrames, LateBig, FramesWithTicks > 0 ? 100.0 * BudgetFramesStopped / FramesWithTicks : 0);
        FramesAdapted = LateFrames = LateSmall = LateBig = BudgetFramesStopped = FramesWithTicks = 0; BudgetSum = 0; BudgetMin = float.MaxValue;
        return r;
    }

    private static readonly bool Waylith = AccessTools.TypeByName("Waylith.EngineApplication") != null;

    private static void Enforce()
    {
        int fps = Fps;
        if (savedTarget == int.MinValue) { savedTarget = Application.targetFrameRate; savedVsync = QualitySettings.vSyncCount; BudgetMs = 1000f / fps * 0.5f; }
        if (!Waylith && QualitySettings.vSyncCount != 0) QualitySettings.vSyncCount = 0; // with vsync on, the frame cap is ignored (Waylith has no vsync setting: it only logs a warning)
        if (Application.targetFrameRate != fps) Application.targetFrameRate = fps;
        if (!loggedDisplay)
        {
            loggedDisplay = true; // v1.0.28 (audit E3): to tell limiter jitter from vsync steps in the late-frame counts
            try { Log.Message($"[BigMapPathing] Steady frame rate: target {Application.targetFrameRate} FPS, vSyncCount {QualitySettings.vSyncCount}, refresh {Screen.currentResolution.refreshRateRatio.value:0.#} Hz{(Waylith ? " (Waylith)" : "")}."); }
            catch (Exception e) { Log.Message("[BigMapPathing] Steady frame rate: display settings unreadable: " + e.Message); }
        }
    }

    public static void Menu_Postfix() { if (savedTarget != int.MinValue) Restore(); }

    private static void Restore()
    {
        if (savedTarget == int.MinValue) return;
        Application.targetFrameRate = savedTarget;
        if (!Waylith && savedVsync >= 0) QualitySettings.vSyncCount = savedVsync;
        savedTarget = int.MinValue; savedVsync = -1;
    }

    public static string Status => !BigMapPathingMod.Settings.steadyFps ? "off" : !Patched ? "not active (game code changed)"
        : panning ? $"{Fps} FPS, camera moving: ticks get {PanBudgetMs:0.0} ms per frame" : $"{Fps} FPS, ticks get {BudgetMs:0.0} ms per frame";
}
