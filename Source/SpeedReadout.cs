using System;
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.49 on-screen speed readout. A small box in a screen corner: real TPS against the speed's target, ms per tick,
/// frames per second, and where each real second went (wild animals, colonists, other pawns, other ticking things,
/// plants and long ticks, the rest of the tick, map drawing, interface). Timers are patched in only while the
/// readout is on (own Harmony id, removed again when switched off), so it costs nothing when off.
/// Timing every ticking thing costs a little on its own (~2-5% at very high TPS).
/// </summary>
public static class SpeedReadout
{
    private const string Id = "gabri.bigmappathing.readout";
    private static Harmony? harmony;
    public static bool Active => harmony != null;

    // Running sums in Stopwatch ticks for the current window.
    private static long tTick, tNormal, tRare, tLong, tWild, tColony, tOtherPawn, tMap, tUi;
    private static int ticks, frames;
    private static long st0, stList, stThing, stMap, stUi;
    private static float windowStart = -1f;

    // Shown values (updated once per window).
    private static string[] lines = Array.Empty<string>();
    private static AccessTools.FieldRef<TickList, TickerType>? tickTypeRef;

    public static void Sync()
    {
        bool want = BigMapPathingMod.Settings.speedReadout;
        if (want == Active) return;
        try { if (want) Enable(); else Disable(); }
        catch (Exception e) { Log.Error($"[BigMapPathing] Speed readout failed: {e}"); Disable(); }
    }

    private static void Enable()
    {
        harmony = new Harmony(Id);
        tickTypeRef = AccessTools.FieldRefAccess<TickList, TickerType>("tickType");
        void P(System.Reflection.MethodBase? m, string pre, string fin)
        {
            if (m == null) return;
            harmony.Patch(m, prefix: new HarmonyMethod(typeof(SpeedReadout), pre) { priority = Priority.First },
                finalizer: new HarmonyMethod(typeof(SpeedReadout), fin) { priority = Priority.Last });
        }
        P(AccessTools.Method(typeof(TickManager), "DoSingleTick"), nameof(TickPre), nameof(TickFin));
        P(AccessTools.Method(typeof(TickList), nameof(TickList.Tick)), nameof(ListPre), nameof(ListFin));
        P(AccessTools.Method(typeof(Thing), nameof(Thing.DoTick)), nameof(ThingPre), nameof(ThingFin));
        P(AccessTools.Method(typeof(Map), nameof(Map.MapUpdate)), nameof(MapPre), nameof(MapFin));
        P(AccessTools.Method(typeof(UIRoot_Play), nameof(UIRoot_Play.UIRootOnGUI)), nameof(UiPre), nameof(UiFin));
        windowStart = -1f; thingDepth = 0;
        lines = new[] { "Speed: measuring..." };
    }

    private static void Disable()
    {
        try { CloseWindow(); } catch { }
        harmony?.UnpatchAll(Id);
        harmony = null;
    }

    public static void TickPre() => st0 = Stopwatch.GetTimestamp();
    public static Exception? TickFin(Exception? __exception) { tTick += Stopwatch.GetTimestamp() - st0; ticks++; return __exception; }
    public static void ListPre() => stList = Stopwatch.GetTimestamp();
    public static Exception? ListFin(TickList __instance, Exception? __exception)
    {
        long dt = Stopwatch.GetTimestamp() - stList;
        switch (tickTypeRef!(__instance)) { case TickerType.Normal: tNormal += dt; break; case TickerType.Rare: tRare += dt; break; default: tLong += dt; break; }
        return __exception;
    }
    private static int thingDepth;
    // Things a pawn carries tick inside the pawn's own tick: only the outermost thing is timed.
    public static void ThingPre() { if (thingDepth++ == 0) stThing = Stopwatch.GetTimestamp(); }
    public static Exception? ThingFin(Thing __instance, Exception? __exception)
    {
        if (--thingDepth < 0) thingDepth = 0;
        if (thingDepth == 0 && __instance is Pawn p)
        {
            long dt = Stopwatch.GetTimestamp() - stThing;
            var f = p.Faction;
            if (f == null) { if (p.RaceProps.Animal) tWild += dt; else tOtherPawn += dt; }
            else if (f.IsPlayer) tColony += dt;
            else tOtherPawn += dt;
        }
        return __exception;
    }
    public static void MapPre() => stMap = Stopwatch.GetTimestamp();
    public static Exception? MapFin(Exception? __exception) { tMap += Stopwatch.GetTimestamp() - stMap; return __exception; }
    public static void UiPre() => stUi = Stopwatch.GetTimestamp();
    public static Exception? UiFin(Exception? __exception)
    {
        tUi += Stopwatch.GetTimestamp() - stUi;
        try { if (Event.current.type == EventType.Repaint) { frames++; Roll(); } EnsureWindow(); }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Speed readout drawing failed: {e}", 0x5EAD01); }
        return __exception;
    }

    private static void Roll()
    {
        float now = Time.realtimeSinceStartup;
        if (windowStart < 0f || now < windowStart) { windowStart = now; Reset(); return; }
        float span = now - windowStart;
        if (span < 1f) return;
        double ms(long t) => t * 1000.0 / Stopwatch.Frequency / span; // ms per real second
        var tm = Find.TickManager;
        var o = new List<string>(12);
        double tps = ticks / span;
        int target = tm == null ? 0 : Mathf.RoundToInt(tm.TickRateMultiplier * 60f);
        if (tm == null || tm.Paused || ticks == 0) o.Add($"TPS: paused   FPS: {frames / span:0}");
        else o.Add($"TPS: {tps:0} / {target}   FPS: {frames / span:0}");
        if (HandsOff.Active) o.Add($"Hands-off mode: {HandsOff.Fps} FPS until you touch the mouse or keyboard");
        else if (BigMapPathingMod.Settings.steadyFps) o.Add("Steady frame rate: " + FrameCap.Status);
        if (ticks > 0) o.Add($"ms per tick: {tTick * 1000.0 / Stopwatch.Frequency / ticks:0.00}");
        long pawns = tWild + tColony + tOtherPawn;
        long otherThings = Math.Max(0, tNormal + tRare - pawns);
        long restTick = Math.Max(0, tTick - tNormal - tRare - tLong);
        var parts = new List<(string, double)>
        {
            ("Wild animals", ms(tWild)), ("Colonists and colony animals", ms(tColony)), ("Other pawns", ms(tOtherPawn)),
            ("Buildings and items", ms(otherThings)), ("Plants and long ticks", ms(tLong)), ("World, map and other ticking", ms(restTick)),
            ("Map drawing", ms(tMap)), ("Interface", ms(tUi)),
        };
        parts.Sort((a, b) => b.Item2.CompareTo(a.Item2));
        o.Add("Time per real second:");
        foreach (var (name, v) in parts) if (v >= 0.5) o.Add($"  {name}: {v:0} ms ({v / 10.0:0}%)");
        if (ModCost.Active && ModCost.Top.Length > 0) { o.Add("Most expensive mods (ms per real second):"); o.AddRange(ModCost.Top); }
        lines = o.ToArray();
        windowStart = now;
        Reset();
    }

    private static void Reset() { tTick = tNormal = tRare = tLong = tWild = tColony = tOtherPawn = tMap = tUi = 0; ticks = frames = 0; }

    // v0.50.1: the readout is a small game window (no pause, no focus, no input blocking) that can be dragged
    // anywhere; its position is kept in the mod settings.
    private static ReadoutWindow? window;

    private static void EnsureWindow()
    {
        if (Current.ProgramState != ProgramState.Playing || Find.WindowStack == null) return;
        if (window != null && Find.WindowStack.IsOpen(window)) return;
        window = new ReadoutWindow();
        Find.WindowStack.Add(window);
    }

    private static void CloseWindow()
    {
        if (window != null && Find.WindowStack != null && Find.WindowStack.IsOpen(window)) window.Close(false);
        window = null;
    }

    public static void ResetPosition()
    {
        var s = BigMapPathingMod.Settings;
        s.speedReadoutX = s.speedReadoutY = -1f;
        if (window != null) window.Place();
    }

    public static string[] Lines => lines;

    private sealed class ReadoutWindow : Window
    {
        private const float W = 250f, LineH = 16f;
        private Vector2 saved;

        public ReadoutWindow()
        {
            forcePause = false; absorbInputAroundWindow = false; closeOnClickedOutside = false; closeOnCancel = false;
            closeOnAccept = false; doCloseX = false; doCloseButton = false; draggable = true; resizeable = false;
            drawShadow = false; preventCameraMotion = false; onlyOneOfTypeAllowed = true; drawInScreenshotMode = false;
            doWindowBackground = false; focusWhenOpened = false; layer = WindowLayer.GameUI;
            soundAppear = null; soundClose = null;
        }

        protected override float Margin => 0f;
        public override Vector2 InitialSize => new Vector2(W, Height());

        private static float Height() => Math.Max(1, lines.Length) * LineH + 8f;

        public override void PostOpen() { base.PostOpen(); Place(); }

        public void Place()
        {
            var st = BigMapPathingMod.Settings;
            float h = Height();
            float x, y;
            if (st.speedReadoutX >= 0f && st.speedReadoutY >= 0f) { x = st.speedReadoutX; y = st.speedReadoutY; }
            else
            {
                int corner = st.speedReadoutCorner;
                x = (corner == 1 || corner == 3) ? UI.screenWidth - W - 10f : 10f;
                y = corner >= 2 ? UI.screenHeight - h - 80f : 120f;
            }
            x = Mathf.Clamp(x, 0f, Math.Max(0f, UI.screenWidth - W));
            y = Mathf.Clamp(y, 0f, Math.Max(0f, UI.screenHeight - h));
            windowRect = new Rect(x, y, W, h);
            saved = windowRect.position;
        }

        private Vector2 lastPos;
        private float movedAt;

        public override void DoWindowContents(Rect inRect)
        {
            if (!BigMapPathingMod.Settings.speedReadout) { Close(false); return; }
            float h = Height();
            if (Math.Abs(windowRect.height - h) > 0.5f) windowRect.height = h;
            // remember where it was dragged to once it has stayed put for half a second (v1.0.28, audit E19: polling the
            // mouse button may not work on every engine, and if it always said "up" the settings were written every frame)
            float now = Time.realtimeSinceStartup;
            if ((windowRect.position - lastPos).sqrMagnitude > 0.25f) { lastPos = windowRect.position; movedAt = now; }
            if ((windowRect.position - saved).sqrMagnitude > 0.25f && now - movedAt > 0.5f) // bugcheck: ok R2 real-time seconds, not game ticks
            {
                saved = windowRect.position;
                var st = BigMapPathingMod.Settings;
                st.speedReadoutX = saved.x; st.speedReadoutY = saved.y;
                st.Write();
            }
            var oldFont = Text.Font; var oldAnchor = Text.Anchor;
            Text.Font = GameFont.Tiny; Text.Anchor = TextAnchor.UpperLeft;
            Rect r = new Rect(0f, 0f, W, h);
            Widgets.DrawBoxSolid(r, new Color(0f, 0f, 0f, 0.55f));
            if (Mouse.IsOver(r)) TooltipHandler.TipRegion(r, "Drag to move. Position is kept; reset it in the mod settings (Overview tab).");
            var ls = lines;
            for (int i = 0; i < ls.Length; i++) Widgets.Label(new Rect(6f, 4f + i * LineH, W - 8f, LineH + 4f), ls[i]);
            Text.Font = oldFont; Text.Anchor = oldAnchor;
        }
    }
}
