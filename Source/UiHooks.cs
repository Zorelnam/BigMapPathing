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

    public static void Register()
    {
        Add("alertlimit", "Alert check limit", () => S.alertCheckMs > 0, UiTrims.Apply);
        Add("alertsoff", "Switch off single alerts", () => S.disabledAlerts.Count > 0, AlertToggle.Apply);
        Add("floatmenu", "Right-click menu refresh limit", () => S.floatMenuRefreshMs > 0 || FloatMenuLimit.TestMs >= 0, FloatMenuLimit.Apply);
        Add("portraits", "Portrait redraw limit", () => S.portraitLimit || S.profileUi, PortraitThrottle.Apply, PortraitThrottle.ReleaseAll);
        // v1.0.0: the camera's zoom range is hooked in only while the camera switch is on (its own tab)
        Add("camera", "Camera zoom range", () => S.cameraFeatures, CameraFeatures.Apply, CameraFeatures.Restore);
        Add("markers", "Pawn markers", () => S.cameraFeatures && S.pawnMarkers, CameraFeatures.ApplyMarkers, () => CameraFeatures.MarkersNow = false);
        Add("labels", "Hide labels when zoomed out", () => S.cameraFeatures && S.zoomHideLabels, CameraFeatures.ApplyLabels);
        Add("groups", "Colonist bar groups", () => S.groupedBar, GroupBar.Apply, GroupBar.MarkDirty);
        Add("tidy", "Tidy screen", () => S.tidyOn, ScreenTidy.Apply);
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
                Log.Error($"[BigMapPathing] {o.name} failed (other options unaffected): {e}");
                try { o.harmony?.UnpatchAll(o.id); } catch { }
                o.harmony = null;
                o.failed = true; // not retried every frame; a restart tries again
            }
        }
    }
}
