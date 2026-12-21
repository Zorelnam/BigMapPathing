using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.64 camera features for big maps (own Camera tab since v1.0.0, with one switch that unhooks all of them).
///  1. Wider zoom range: the normal map camera may zoom further out and closer in. Everything that depends on the
///     zoom level (labels, sounds, detail) still uses the vanilla zoom steps, and saves only ever store a vanilla
///     zoom (a wider zoom is written as the nearest vanilla one), so saves stay exactly vanilla.
///  2. Zoom toward the mouse: the game's own option (Prefs.ZoomToMouse), switchable from here.
///  3. Pawn markers when zoomed out: a coloured dot per pawn on screen (colonists, colony animals, prisoners and
///     slaves, hostiles, wild animals, others), drawn from the pawns inside the view only. Optionally the pawns
///     themselves are not drawn while the markers show (that is where most of the saving is). Fogged and
///     invisible pawns get no marker.
///  4. Labels when zoomed out: names, stack counts and other map labels are skipped past a zoom level.
/// </summary>
[StaticConstructorOnStartup] // holds a material (made on first use); tells the game its statics are only touched on the main thread
public static class CameraFeatures
{
    private static readonly Dictionary<CameraMapConfig, FloatRange> vanillaRange = new();
    private static readonly Dictionary<CameraMapConfig, float> vanillaMoveScale = new();
    private static AccessTools.FieldRef<CameraDriver, float>? desiredSizeRef, rootSizeRef;
    private static AccessTools.FieldRef<CameraDriver, Vector3>? rootPosRef;
    private static float savedDesired, savedRoot;
    private static Vector3 savedPos;
    private static bool clampedForSave;
    private static FloatRange lastVanilla = new FloatRange(11f, 60f);
    public static bool MarkersNow;
    // v0.99.8 (player: conflicts with Simple Camera Setting / Camera+): the zoom range stands aside when another mod
    // sets the camera's zoom range or hooks the camera, so that mod's zoom range, zoom steps (labels, silhouettes,
    // work bars) and speeds apply unchanged
    public static string ZoomAsideBy = "";
    private static readonly Dictionary<CameraMapConfig, FloatRange> lastWritten = new();
    private static FloatRange? gameDefault;
    private static bool ZoomAside => ZoomAsideBy.Length > 0;
    public static string ZoomStatus => ZoomAside ? "standing aside: " + ZoomAsideBy : "on";
    public static long MarkersDrawn;

    public static void Apply(Harmony h)
    {
        desiredSizeRef = AccessTools.FieldRefAccess<CameraDriver, float>("desiredSize");
        rootSizeRef = AccessTools.FieldRefAccess<CameraDriver, float>("rootSize");
        rootPosRef = AccessTools.FieldRefAccess<CameraDriver, Vector3>("rootPos");
        h.Patch(AccessTools.Method(typeof(CameraDriver), nameof(CameraDriver.Update)), prefix: new HarmonyMethod(typeof(CameraFeatures), nameof(Update_Prefix)));
        h.Patch(AccessTools.Method(typeof(CameraDriver), nameof(CameraDriver.CameraDriverOnGUI)), prefix: new HarmonyMethod(typeof(CameraFeatures), nameof(OnGUI_Prefix)));
        h.Patch(AccessTools.PropertyGetter(typeof(CameraDriver), nameof(CameraDriver.CurrentZoom)), prefix: new HarmonyMethod(typeof(CameraFeatures), nameof(CurrentZoom_Prefix)));
        h.Patch(AccessTools.Method(typeof(CameraDriver), nameof(CameraDriver.Expose)),
            prefix: new HarmonyMethod(typeof(CameraFeatures), nameof(Expose_Prefix)), finalizer: new HarmonyMethod(typeof(CameraFeatures), nameof(Expose_Finalizer)));
        h.Patch(AccessTools.Method(typeof(RememberedCameraPos), nameof(RememberedCameraPos.ExposeData)),
            prefix: new HarmonyMethod(typeof(CameraFeatures), nameof(Remembered_Prefix)), finalizer: new HarmonyMethod(typeof(CameraFeatures), nameof(Remembered_Finalizer)));
        // v1.0.0 label distance: while map labels are drawn, the zoom step reads "Closest" up to the chosen zoom
        var overlays = AccessTools.Method(typeof(ThingOverlays), nameof(ThingOverlays.ThingOverlaysOnGUI));
        h.Patch(overlays, prefix: new HarmonyMethod(typeof(CameraFeatures), nameof(LabelPass_Prefix)) { priority = Priority.First + 1 },
            finalizer: new HarmonyMethod(typeof(CameraFeatures), nameof(LabelPass_Finalizer)));
        VmfCompat.RegisterCamera();
        LongEventHandler.ExecuteWhenFinished(CheckOtherCameraMods);
        if (!lateCheckAdded) { lateCheckAdded = true; LateChecks.Add("camera zoom range", CheckOtherCameraMods); }
    }

    private static bool lateCheckAdded;

    /// <summary>v1.0.0: other mods' camera patches that were read and found compatible (Compatibility tab): owner ->
    /// full names of the patch classes read.</summary>
    public static readonly Dictionary<string, HashSet<string>> ReviewedPatches = new();

    /// <summary>v1.0.0: the camera switch was turned off (UiHooks unpatched the hooks): the zoom range and pan speed go
    /// back to what the game (or another camera mod) had before we changed them.</summary>
    public static void Restore() => PutBack();

    /// <summary>The zoom range goes back wherever it is still what we wrote (another mod's later change is left alone),
    /// and the pan speed goes back.</summary>
    private static void PutBack()
    {
        foreach (var kv in vanillaRange)
            if (lastWritten.TryGetValue(kv.Key, out var w) && kv.Key.sizeRange == w) kv.Key.sizeRange = kv.Value;
        foreach (var kv in vanillaMoveScale) kv.Key.moveSpeedScale = kv.Value;
        lastWritten.Clear();
    }

    // another mod hooking the camera's update, zoom step or zoom setter: its zoom handling wins
    private static void CheckOtherCameraMods()
    {
        if (ZoomAside) return;
        var watched = new System.Reflection.MethodBase?[] { AccessTools.Method(typeof(CameraDriver), nameof(CameraDriver.Update)),
            AccessTools.PropertyGetter(typeof(CameraDriver), nameof(CameraDriver.CurrentZoom)),
            AccessTools.PropertyGetter(typeof(CameraDriver), nameof(CameraDriver.RootSize)),
            AccessTools.PropertySetter(typeof(CameraDriver), nameof(CameraDriver.RootSize)),
            AccessTools.Method(typeof(CameraDriver), "ApplyPositionToGameObject") };
        var others = LateChecks.Others(watched);
        // v1.0.0: patches read on the Compatibility tab (only from the exact classes reviewed) don't count
        others.RemoveAll(owner => ReviewedPatches.TryGetValue(owner, out var classes) && watched.Where(m => m != null)
            .Select(m => Harmony.GetPatchInfo(m!)).Where(i => i != null)
            .SelectMany(i => i!.Prefixes.Concat(i.Postfixes).Concat(i.Transpilers).Concat(i.Finalizers))
            .Where(p => p.owner == owner).All(p => classes.Contains(p.PatchMethod.DeclaringType?.FullName ?? "")));
        if (others.Count == 0) return;
        StandAside("another mod hooks the camera (" + string.Join(", ", others) + ")");
    }

    private static void StandAside(string why)
    {
        if (ZoomAside) return;
        ZoomAsideBy = why;
        // put back the zoom range and pan speed we wrote; the camera is the other mod's from now on.
        // v1.0.0 fix (player: stack counts gone): the range we had already written was left in place, while the zoom
        // steps went back to the game's formula, which then saw a range starting at 3 and called the camera
        // "Closest" (the only step that shows stack counts and bed owners) only below zoom 4.
        PutBack();
        Log.Message("[BigMapPathing] Wider zoom range stands aside: " + why + ". That mod's zoom settings apply.");
    }

    // v0.81: hooked in only while switched on (UiHooks); the zoom range above is always hooked (it restores vanilla's range itself)
    public static void ApplyMarkers(Harmony h)
    {
        h.Patch(AccessTools.Method(typeof(DynamicDrawManager), nameof(DynamicDrawManager.DrawDynamicThings)),
            prefix: new HarmonyMethod(typeof(CameraFeatures), nameof(Draw_Prefix)), postfix: new HarmonyMethod(typeof(CameraFeatures), nameof(Draw_Postfix)));
        h.Patch(AccessTools.Method(typeof(Pawn), nameof(Pawn.DynamicDrawPhaseAt)), prefix: new HarmonyMethod(typeof(CameraFeatures), nameof(PawnDraw_Prefix)) { priority = Priority.First });
    }

    public static void ApplyLabels(Harmony h) =>
        h.Patch(AccessTools.Method(typeof(ThingOverlays), nameof(ThingOverlays.ThingOverlaysOnGUI)), prefix: new HarmonyMethod(typeof(CameraFeatures), nameof(Labels_Prefix)) { priority = Priority.First });

    // ---------------- 1. zoom range ----------------
    private static bool Widened(BigMapPathingSettings s) => !ZoomAside && (s.zoomOutMax > 60 || s.zoomInMin < 11);

    // v1.0.28 (audit E20): the GUI pass runs once per GUI event (several per frame); the work is needed again only if the
    // camera's config changed since this frame's Update did it
    private static int doneFrame = -1;
    private static object? doneCfg;

    public static void OnGUI_Prefix(CameraDriver __instance)
    {
        if (doneFrame == Time.frameCount && ReferenceEquals(doneCfg, __instance.config)) return;
        Update_Prefix(__instance);
    }

    public static void Update_Prefix(CameraDriver __instance)
    {
        doneFrame = Time.frameCount; doneCfg = __instance.config;
        var cfg = __instance.config;
        if (cfg is not CameraMapConfig_Normal || ZoomAside) return;
        // someone else set the zoom range: at first sight it isn't the game's own default, or later it isn't what we
        // last wrote
        gameDefault ??= new CameraMapConfig_Normal().sizeRange;
        if (lastWritten.TryGetValue(cfg, out var mine) ? cfg.sizeRange != mine : !vanillaRange.ContainsKey(cfg) && cfg.sizeRange != gameDefault.Value)
        {
            StandAside($"another mod sets the camera's zoom range ({cfg.sizeRange.min:0.#}-{cfg.sizeRange.max:0.#})");
            return;
        }
        if (!vanillaRange.TryGetValue(cfg, out var v))
        {
            // each loaded game brings a new camera config; keep only the current one's entries (audit E notes)
            if (vanillaRange.Count >= 4) { vanillaRange.Clear(); vanillaMoveScale.Clear(); foreach (var k in new List<CameraMapConfig>(lastWritten.Keys)) if (k != cfg) lastWritten.Remove(k); }
            v = cfg.sizeRange; vanillaRange[cfg] = v;
        }
        lastVanilla = v;
        var s = BigMapPathingMod.Settings;
        if (!vanillaMoveScale.TryGetValue(cfg, out float ms)) { ms = cfg.moveSpeedScale; vanillaMoveScale[cfg] = ms; }
        if (!Widened(s)) { cfg.sizeRange = v; lastWritten[cfg] = v; cfg.moveSpeedScale = ms; return; }
        var w = new FloatRange(Math.Min(v.min, s.zoomInMin), Math.Max(v.max, s.zoomOutMax));
        cfg.sizeRange = w;
        lastWritten[cfg] = w;
        // The game pans at (size - min) / (max - min) * 0.7 + 0.3 of full speed. With the wider range that share is
        // smaller at the same zoom, so scale the speed back to what the vanilla range would give (and keep growing
        // past the vanilla furthest zoom, as the vanilla formula would).
        float size = __instance.RootSize;
        float vanillaShare = Math.Max(0.3f, (size - v.min) / (v.max - v.min) * 0.7f + 0.3f);
        float wideShare = Math.Max(0.05f, (size - w.min) / (w.max - w.min) * 0.7f + 0.3f);
        cfg.moveSpeedScale = ms * vanillaShare / wideShare;
    }

    private static bool inLabelPass;

    public static void LabelPass_Prefix() => inLabelPass = BigMapPathingMod.Settings.labelShowZoom > 12 && UnityData.IsInMainThread;

    public static Exception? LabelPass_Finalizer(Exception? __exception) { inLabelPass = false; return __exception; }

    // Zoom steps (used for labels, sounds, detail) keep the vanilla thresholds; anything wider is "Furthest" or "Closest".
    public static bool CurrentZoom_Prefix(CameraDriver __instance, ref CameraZoomRange __result, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!ErrorGuards.Zoom.Active) return true;
        try
        {
            // v1.0.0: inside the map-label pass only, stack counts and bed owners (drawn at "Closest" only) show further out
            if (inLabelPass && __instance.RootSize < BigMapPathingMod.Settings.labelShowZoom) { __result = CameraZoomRange.Closest; return false; }
            if (!Widened(BigMapPathingMod.Settings)) return true;
            float size = __instance.RootSize, min = lastVanilla.min, max = lastVanilla.max;
            __result = size < min + 1f ? CameraZoomRange.Closest : size < max * 0.23f ? CameraZoomRange.Close : size < max * 0.7f ? CameraZoomRange.Middle
                : size < max * 0.95f ? CameraZoomRange.Far : CameraZoomRange.Furthest;
            return false;
        }
        catch (System.Exception e) { return ErrorGuards.Zoom.Failed(e); } // v1.0.33 (K5): an error in our code switches it off; the game's code runs
    }

    // Saves only ever hold a vanilla zoom.
    public static void Expose_Prefix(CameraDriver __instance)
    {
        clampedForSave = false;
        // only our own wider range is clamped (review 2026-12-10: while standing aside for a camera mod, its zoom must
        // be saved as it is)
        if (Scribe.mode != LoadSaveMode.Saving || desiredSizeRef == null || rootSizeRef == null || !Widened(BigMapPathingMod.Settings)) return;
        savedDesired = desiredSizeRef(__instance); savedRoot = rootSizeRef(__instance);
        if (rootPosRef != null) savedPos = rootPosRef(__instance);
        float c = Mathf.Clamp(savedDesired, lastVanilla.min, lastVanilla.max);
        if (c == savedDesired) return;
        desiredSizeRef(__instance) = c;
        clampedForSave = true;
    }

    public static Exception? Expose_Finalizer(CameraDriver __instance, Exception? __exception)
    {
        if (clampedForSave && desiredSizeRef != null && rootSizeRef != null)
        {
            desiredSizeRef(__instance) = savedDesired;
            rootSizeRef(__instance) = savedRoot;
            // the game's zoom setter (with zoom toward the mouse) moved the camera while it was saving: put it back
            if (rootPosRef != null) rootPosRef(__instance) = savedPos;
            clampedForSave = false;
        }
        return __exception;
    }

    public static void Remembered_Prefix(RememberedCameraPos __instance, out float __state)
    {
        __state = float.NaN;
        if (Scribe.mode != LoadSaveMode.Saving || !Widened(BigMapPathingMod.Settings)) return;
        float c = Mathf.Clamp(__instance.rootSize, lastVanilla.min, lastVanilla.max);
        if (c == __instance.rootSize) return;
        __state = __instance.rootSize;
        __instance.rootSize = c;
    }

    public static Exception? Remembered_Finalizer(RememberedCameraPos __instance, float __state, Exception? __exception)
    {
        if (!float.IsNaN(__state)) __instance.rootSize = __state;
        return __exception;
    }

    // ---------------- 3. pawn markers ----------------
    public static void Draw_Prefix()
    {
        var s = BigMapPathingMod.Settings;
        MarkersNow = s.pawnMarkers && Find.CameraDriver != null && Find.CameraDriver.RootSize >= s.markerZoom && Find.CurrentMap != null;
    }

    public static bool PawnDraw_Prefix(bool __runOriginal) => __runOriginal && !(MarkersNow && BigMapPathingMod.Settings.markersReplacePawns);

    private static Material? baseMat;
    private static readonly Dictionary<int, Material> mats = new(); // bugcheck: ok R1 at most ~14 colours
    private static Material Mat(Color c)
    {
        int key = ((int)(c.r * 255) << 24) | ((int)(c.g * 255) << 16) | ((int)(c.b * 255) << 8) | (int)(c.a * 255);
        if (mats.TryGetValue(key, out var m)) return m;
        if (baseMat == null)
        {
            Texture2D tex;
            try { tex = Circle(); }
            catch { tex = BaseContent.WhiteTex; }
            baseMat = MaterialPool.MatFrom(new MaterialRequest(tex, ShaderDatabase.Transparent, Color.white));
        }
        m = MaterialPool.MatFrom(new MaterialRequest(baseMat.mainTexture as Texture2D ?? BaseContent.WhiteTex, ShaderDatabase.Transparent, c));
        mats[key] = m;
        return m;
    }

    // a white dot with a dark rim and soft edge
    private static Texture2D Circle()
    {
        const int n = 64;
        var t = new Texture2D(n, n, TextureFormat.RGBA32, false);
        var px = new Color32[n * n];
        float r = n / 2f - 1f;
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float d = Mathf.Sqrt((x + 0.5f - n / 2f) * (x + 0.5f - n / 2f) + (y + 0.5f - n / 2f) * (y + 0.5f - n / 2f));
                float a = Mathf.Clamp01(r - d + 0.5f);
                byte v = d > r - 6f ? (byte)30 : (byte)255; // rim
                px[y * n + x] = new Color32(v, v, v, (byte)(a * 255));
            }
        t.SetPixels32(px);
        t.Apply(false, true);
        return t;
    }

    private static Color ColorOf(Pawn p)
    {
        var player = Faction.OfPlayer;
        if (p.IsPrisonerOfColony || p.IsSlaveOfColony) return new Color(1f, 0.6f, 0.2f);
        var f = p.Faction;
        if (f == player)
        {
            if (p.RaceProps.Humanlike) return new Color(0.35f, 0.8f, 1f);
            if (p.RaceProps.IsMechanoid) return new Color(0.6f, 0.6f, 1f);
            return new Color(0.4f, 1f, 0.45f);
        }
        if (p.HostileTo(player)) return new Color(1f, 0.25f, 0.25f);
        if (f == null && p.RaceProps.Animal) return new Color(0.95f, 0.85f, 0.45f);
        return new Color(0.9f, 0.9f, 0.9f);
    }

    public static void Draw_Postfix()
    {
        if (!MarkersNow) return;
        try
        {
            var map = Find.CurrentMap;
            var cam = Find.CameraDriver;
            CellRect view = cam.CurrentViewRect.ExpandedBy(1);
            float cell = cam.CellSizePixels;
            if (cell <= 0f) return;
            float size = BigMapPathingMod.Settings.markerSize / cell; // constant size on screen
            float alt = AltitudeLayer.MetaOverlays.AltitudeFor();
            var fog = map.fogGrid;
            var pawns = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn p = pawns[i];
                IntVec3 c = p.Position;
                if (!view.Contains(c) || fog.IsFogged(c) || p.IsPsychologicallyInvisible()) continue;
                Color col = ColorOf(p);
                float sz = size;
                if (p.Downed) { col.a = 0.55f; sz *= 0.8f; }
                Vector3 pos = p.DrawPos; pos.y = alt;
                Graphics.DrawMesh(MeshPool.plane10, Matrix4x4.TRS(pos, Quaternion.identity, new Vector3(sz, 1f, sz)), Mat(col), 0);
                MarkersDrawn++;
            }
        }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Pawn markers failed: {e}", 0x5A7E10); }
    }

    // ---------------- 4. labels when zoomed out ----------------
    public static bool Labels_Prefix(bool __runOriginal)
    {
        if (!__runOriginal) return false;
        var s = BigMapPathingMod.Settings;
        return !(s.zoomHideLabels && Find.CameraDriver != null && Find.CameraDriver.RootSize >= s.labelHideZoom);
    }
}
