using System;
using System.Collections.Generic;
using HarmonyLib;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.81 interface options are hooked into the game only while they are switched on (like "spread map redraws"
/// since v0.67): colonist bar groups, tidy screen, pawn markers, hiding labels when zoomed out, switched-off alerts,
/// the portrait redraw limit and the alert check limit. Switched off, none of their code sits on the game's calls.
/// Checked when the game starts, while the settings window is open and when a preset is applied.
/// </summary>
public static class UiHooks
{
    private sealed class Option
    {
        public string id = "", name = "";
        public Func<bool> want = null!;
        public Action<Harmony> apply = null!;
        public Action? off;
        public Harmony? harmony;
        public bool failed;
    }

    private static readonly List<Option> options = new();
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;

    private static void Add(string id, string name, Func<bool> want, Action<Harmony> apply, Action? off = null) =>
        options.Add(new Option { id = "gabri.bigmappathing.ui." + id, name = name, want = want, apply = apply, off = off });

    private static void Trim(string id, string name, Func<bool> want, Action<Harmony> apply, Action? off = null) =>
        options.Add(new Option { id = "gabri.bigmappathing.trim." + id, name = name, want = want, apply = apply, off = off });

    public static void Register()
    {
        Add("alertlimit", "Alert check limit", () => S.alertCheckMs > 0, UiTrims.Apply);
        Add("alertsoff", "Switch off single alerts", () => S.disabledAlerts.Count > 0, AlertToggle.Apply);
        Add("floatmenu", "Right-click menu refresh limit", () => S.floatMenuRefreshMs > 0 || FloatMenuLimit.TestMs >= 0, FloatMenuLimit.Apply);
        Add("buttons", "Command buttons collected less often", () => S.gizmoRefreshMs > 0, ButtonRefresh.Apply); // v1.0.58 (ADR-0093)
        Add("portraits", "Portrait redraw limit", () => S.portraitLimit || S.profileUi, PortraitThrottle.Apply, PortraitThrottle.ReleaseAll);
        // v1.0.0: the camera's zoom range is hooked in only while the camera switch is on (its own tab)
        Add("camera", "Camera zoom range", () => S.cameraFeatures, CameraFeatures.Apply, CameraFeatures.Restore);
        Add("markers", "Pawn markers", () => S.cameraFeatures && S.pawnMarkers, CameraFeatures.ApplyMarkers, () => CameraFeatures.MarkersNow = false);
        Add("labels", "Hide labels when zoomed out", () => S.cameraFeatures && S.zoomHideLabels, CameraFeatures.ApplyLabels);
        Add("tidy", "Tidy screen", () => S.tidyOn, ScreenTidy.Apply);
        Add("barpicture", "Colonist bar as a picture", () => S.barPictureMs > 0 && !S.compatLfsBar, BarPicture.Apply, BarPicture.Release); // v1.0.34 (audit K6)
        Add("lfsbarpicture", "[LFS] colonist bar as a picture", () => S.barPictureMs > 0 && S.compatLfsBar, BarPicture.ApplyTheirs, BarPicture.Release); // v1.0.60 (ADR-0098)
        // v1.0.59 (ADR-0094): in this order, the second and third need the first
        Add("draworder", "Draw calls put in order without sorting", () => S.fastDrawOrder, DrawOrder.Apply, DrawOrder.Off);
        Add("keptdrawing", "Unchanged map pieces stay with the engine", () => S.fastDrawOrder && (S.keepMapPieces || S.keepCorpses), KeptDrawing.Apply, KeptDrawing.Off);
        Add("keptcorpses", "Corpses' drawing kept for a few seconds", () => S.fastDrawOrder && S.keepCorpses, KeptDrawing.ApplyCorpses, KeptDrawing.CorpsesOff);
        Add("keptpeople", "People drawn anew less often", () => S.keepPeopleMs > 0, KeptPeople.Apply, KeptPeople.Clear); // v1.0.60 (ADR-0099)
        // v1.0.33 (audit K13): trims too. A switched-off trim then costs nothing at all (its hook isn't in the game's
        // code) and doesn't show up in other mods' compatibility checks. "Any" terms keep a hook until the state it
        // looks after is gone (herd followers released).
        Trim("lighttick", "Light updates (wildlife, hostiles, prisoners, herds)", () => S.wildlifeLod || S.lodPrisoners || S.herdLod || S.lonerLod || HerdLod.Any, WildlifeLod.ApplyTick);
        Trim("deeprate", "Long update intervals (deep LOD, herds)", () => S.deepWildInterval > 15 || S.herdLod || S.lonerLod || HerdLod.Any, WorldTrims.ApplyDeepRate, Beats.Clear);
        Add("sway", "Plant sway once per frame", () => S.fastWind, MapTrims.ApplyWind);
        Trim("ground", "Ground weather in bigger steps", () => S.groundWeatherFactor > 1, MapTrims.ApplyGround);
        Trim("fish", "Fewer fish shadows", () => S.fewerFishShadows, MapTrims.ApplyFish);
        Trim("clippers", "Edge shading off-screen", () => S.skipEdgeClippers && !MapTrims.ClippersAside, MapTrims.ApplyClippers);
        LateChecks.Add("edge shading off-screen", MapTrims.LateClippers);
        Trim("haul", "Stored item re-check every N ticks", () => S.haulRecheckInterval > 1, MapTrims.ApplyHaulables);
        Trim("population", "Wildlife and plant population", () => S.wildlifePct < 100 || S.plantPct < 100, WorldTrims.ApplyPopulation);
        Trim("edgeplants", "Wild plants from the edges first", () => S.plantEdgeFirst && S.plantPct < 100, WorldTrims.ApplyEdgePlants);
        Trim("snow", "Skip full snow", () => S.skipFullSnow, WinterTrims.Apply);
        Trim("flecks", "Off-screen particles", () => S.skipOffscreenFlecks, WinterTrims.ApplyFlecks);
        Trim("ideo", "Idle ideologies", () => S.idleIdeoSkip, IdeoTrims.Apply);
        Add("worldturns", "The world outside the map takes turns", () => S.worldTurns, WorldTurns.Apply, WorldTurns.Off); // v1.0.60 (ADR-0096)
        Trim("viewrate", "Things in view at the off-screen update rate at speed 3 and 4", () => S.fastViewRate, ViewRate.Apply);
        Trim("meditate", "Meditation stop check every N ticks", () => S.meditateCheckTicks > 1, MeditateTrim.Apply, () => MeditateTrim.Status = "not hooked (off)");
        Trim("bedcheck", "Sleepers' bed check every N ticks", () => S.bedCheckTicks > 1, BedCheck.Apply); // v1.0.60 (ADR-0097)
        Sync();
    }

    public static void Sync()
    {
        for (int i = 0; i < options.Count; i++)
        {
            var o = options[i];
            bool want;
            try { want = o.want(); } catch { continue; }
            if (want == (o.harmony != null) || (want && o.failed)) continue;
            try
            {
                if (want)
                {
                    o.harmony = new Harmony(o.id);
                    o.apply(o.harmony);
                }
                else
                {
                    o.harmony!.UnpatchAll(o.id);
                    o.harmony = null;
                    o.off?.Invoke();
                }
            }
            catch (Exception e)
            {
                if (e is CopyPinException) Log.Warning($"[BigMapPathing] {o.name}: not installed on this game build ({e.Message}).");
                else Log.Error($"[BigMapPathing] {o.name} failed (other options unaffected): {e}");
                try { o.harmony?.UnpatchAll(o.id); } catch { }
                o.harmony = null;
                o.failed = true; // not retried every frame; a restart tries again
            }
        }
    }
}
