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
        int found = 0;
        foreach (var ci in code)
        {
            if (ci.opcode == OpCodes.Ldc_R4 && ci.operand is float f && Math.Abs(f - VanillaBudget) < 0.01f)
            {
                found++;
                yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(FrameCap), nameof(Budget))).MoveLabelsFrom(ci);
                continue;
            }
            yield return ci;
        }
        Patched = found == 1;
        if (found != 1) Log.Warning($"[BigMapPathing] Steady frame rate: expected one 45 ms frame limit in TickManagerUpdate, found {found}; the option may not work.");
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

    public static void Update_Postfix(TickManager __instance)
    {
        try
        {
            TrackCamera();
            if (!On) { Restore(); return; }
            Enforce();
            float frameMs = 1000f / Fps;
            float dtMs = Time.unscaledDeltaTime * 1000f;
            float tickMs = clockRef != null ? (float)clockRef(__instance).Elapsed.TotalMilliseconds : 0f;
            bool usedAll = __instance.TicksThisFrame > 0 && tickMs >= BudgetMs - 0.5f;
            float late = dtMs - frameMs;
            if (panning)
            {
                // while the camera moves, adapt the smaller panning share on its own; the usual budget is kept for afterwards
                bool usedPan = __instance.TicksThisFrame > 0 && tickMs >= PanBudgetMs - 0.5f;
                if (late > 1.5f && late < 1000f) PanBudgetMs -= Math.Min(late * 0.5f, PanBudgetMs * 0.5f);
                else if (late <= 0.5f && usedPan) PanBudgetMs += 0.25f;
                PanBudgetMs = Mathf.Clamp(PanBudgetMs, 1f, Math.Max(1f, BudgetMs * 0.5f));
                return;
            }
            if (late > 1.5f && late < 1000f) BudgetMs -= Math.Min(late * 0.5f, BudgetMs * 0.5f); // last frame was late: give ticks less
            else if (late <= 0.5f && usedAll) BudgetMs += 0.5f;                                   // on time with ticks starved: give them more
            BudgetMs = Mathf.Clamp(BudgetMs, 1f, frameMs);
        }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Steady frame rate failed: {e}", 0xF2A3E); }
    }

    private static readonly bool Waylith = AccessTools.TypeByName("Waylith.EngineApplication") != null;

    private static void Enforce()
    {
        int fps = Fps;
        if (savedTarget == int.MinValue) { savedTarget = Application.targetFrameRate; savedVsync = QualitySettings.vSyncCount; BudgetMs = 1000f / fps * 0.5f; }
        if (!Waylith && QualitySettings.vSyncCount != 0) QualitySettings.vSyncCount = 0; // with vsync on, the frame cap is ignored (Waylith has no vsync setting: it only logs a warning)
        if (Application.targetFrameRate != fps) Application.targetFrameRate = fps;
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
