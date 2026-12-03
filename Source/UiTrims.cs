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
        h.Patch(AccessTools.Method(typeof(AlertsReadout), nameof(AlertsReadout.AlertsReadoutUpdate)),
            prefix: new HarmonyMethod(typeof(UiTrims), nameof(Alerts_Prefix)));
    }

    public static bool Alerts_Prefix(bool __runOriginal)
    {
        if (!__runOriginal) return false;
        int ms = BigMapPathingMod.Settings.alertCheckMs;
        if (ms <= 0) return true;
        float now = Time.realtimeSinceStartup;
        if (lastAlertCheck >= 0f && now >= lastAlertCheck && now - lastAlertCheck < ms / 1000f) { AlertBatchesSkipped++; return false; } // bugcheck: ok R2 real-time seconds, not game ticks; now < last is handled
        lastAlertCheck = now;
        return true;
    }
}
