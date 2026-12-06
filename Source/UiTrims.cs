using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.45 interface trims, in the spirit of the colonist bar mods: don't redo the same work every frame.
/// Alert checks: vanilla re-checks 1/24 of all alerts every frame, so the faster frames come, the more often
/// every alert scans the map (with modded alerts looping over every animal or item, ~16% of the non-simulation
/// frame time on a 1000x1000 map). With a limit set, the next batch is only checked once that much real time has
/// passed; the alerts on screen stay as they are in between. The order and the batches are vanilla's.
/// </summary>
public static class UiTrims
{
    private static float lastAlertCheck = -1f;
    public static long AlertBatchesSkipped;

    public static void Apply(Harmony h)
    {
        activeRef = AccessTools.FieldRefAccess<AlertsReadout, System.Collections.Generic.List<Alert>>("activeAlerts");
        h.Patch(AccessTools.Method(typeof(AlertsReadout), nameof(AlertsReadout.AlertsReadoutUpdate)),
            prefix: new HarmonyMethod(typeof(UiTrims), nameof(Alerts_Prefix)));
    }

    private static AccessTools.FieldRef<AlertsReadout, System.Collections.Generic.List<Alert>> activeRef = null!;

    public static bool Alerts_Prefix(AlertsReadout __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        int ms = BigMapPathingMod.Settings.alertCheckMs;
        if (ms <= 0) return true;
        float now = Time.realtimeSinceStartup;
        if (lastAlertCheck >= 0f && now >= lastAlertCheck && now - lastAlertCheck < ms / 1000f) { AlertBatchesSkipped++; KeepActiveAlive(__instance); return false; } // bugcheck: ok R2 real-time seconds, not game ticks; now < last is handled
        lastAlertCheck = now;
        return true;
    }

    /// <summary>
    /// v0.48.2: vanilla's per-frame AlertActiveUpdate must still run on skipped frames. Red (critical) alerts post
    /// "Critical alert: ..." whenever they weren't updated on the previous frame, so skipping it re-posted the
    /// message (e.g. major break risk) after every skipped stretch. Same loop and error handling as vanilla.
    /// </summary>
    private static void KeepActiveAlive(AlertsReadout r)
    {
        var list = activeRef(r);
        if (list == null) return;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            Alert a = list[i];
            try { a.AlertActiveUpdate(); }
            catch (System.Exception ex) { Log.ErrorOnce("Exception updating alert " + a + ": " + ex, 743575); list.RemoveAt(i); }
        }
    }
}
