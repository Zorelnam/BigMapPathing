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

/// <summary>
/// v0.52 switch off single alerts. A switched-off alert type is never recalculated and is removed from the alerts
/// on screen; every other alert is checked exactly as before.
/// </summary>
public static class AlertToggle
{
    private static readonly System.Collections.Generic.HashSet<System.Type> off = new();
    private static bool built;
    private static AccessTools.FieldRef<AlertsReadout, System.Collections.Generic.List<Alert>> activeRef = null!;
    public static long Skipped;

    public static void Apply(Harmony h)
    {
        activeRef = AccessTools.FieldRefAccess<AlertsReadout, System.Collections.Generic.List<Alert>>("activeAlerts");
        h.Patch(AccessTools.Method(typeof(AlertsReadout), "CheckAddOrRemoveAlert"),
            prefix: new HarmonyMethod(typeof(AlertToggle), nameof(Check_Prefix)) { priority = Priority.First });
    }

    private static void Build()
    {
        built = true;
        off.Clear();
        foreach (string name in BigMapPathingMod.Settings.disabledAlerts)
        {
            var t = GenTypes.GetTypeInAnyAssembly(name);
            if (t != null) off.Add(t);
        }
    }

    public static bool Check_Prefix(AlertsReadout __instance, Alert __0, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!built) Build();
        if (off.Count == 0 || __0 == null || !off.Contains(__0.GetType())) return true;
        Skipped++;
        var list = activeRef(__instance);
        if (list != null) list.Remove(__0);
        return false;
    }

    public static void Set(string key, bool on)
    {
        var l = BigMapPathingMod.Settings.disabledAlerts;
        if (on) l.Remove(key); else if (!l.Contains(key)) l.Add(key);
        built = false;
    }

    public static void EnableAll() { BigMapPathingMod.Settings.disabledAlerts.Clear(); built = false; }

    public struct Entry { public string key, label, mod; }
    private static System.Collections.Generic.List<Entry>? all;
    private static bool allLive;

    public static System.Collections.Generic.List<Entry> AllAlerts()
    {
        if (all != null && (allLive || Current.ProgramState != ProgramState.Playing)) return all;
        // Labels come from the alerts the game already made (only while a game is loaded); no alert is created here.
        var labels = new System.Collections.Generic.Dictionary<System.Type, string>();
        var labelField = AccessTools.Field(typeof(Alert), "defaultLabel");
        var allField = AccessTools.Field(typeof(AlertsReadout), "AllAlerts");
        bool live = false;
        try
        {
            if (Current.ProgramState == ProgramState.Playing && Find.UIRoot is UIRoot_Play ui && ui.alerts != null
                && allField?.GetValue(ui.alerts) is System.Collections.Generic.List<Alert> list)
            {
                live = true;
                foreach (Alert a in list) if (a != null && !labels.ContainsKey(a.GetType())) labels[a.GetType()] = labelField?.GetValue(a) as string ?? "";
            }
        }
        catch { }
        var result = new System.Collections.Generic.List<Entry>();
        foreach (var t in GenTypes.AllSubclassesNonAbstract(typeof(Alert)))
        {
            labels.TryGetValue(t, out string? label);
            if (string.IsNullOrEmpty(label)) label = GenText.SplitCamelCase(t.Name.Replace("Alert_", ""));
            string mod = "game";
            foreach (var m in LoadedModManager.RunningMods)
                if (m.assemblies?.loadedAssemblies != null && m.assemblies.loadedAssemblies.Contains(t.Assembly)) { mod = m.Name; break; }
            result.Add(new Entry { key = t.FullName ?? t.Name, label = label!.CapitalizeFirst(), mod = mod });
        }
        result.Sort((x, y) => string.Compare(x.label, y.label, System.StringComparison.OrdinalIgnoreCase));
        all = result; allLive = live; // built again once a game is loaded, for the real names
        return result;
    }
}
