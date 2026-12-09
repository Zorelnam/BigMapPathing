using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.62 faster ground weather cell visits (exact). The map profiler showed most of a cell visit going to two
/// calls that usually can't do anything:
///  - GameConditionManager.DoSteadyEffects asks every active game condition (map and world) to act on the cell,
///    but only some kinds of condition (e.g. toxic fallout) have anything to do there. When none of the active
///    conditions has its own per-cell effect, the call is skipped.
///  - TryDoDeteriorate is called for every thing in the cell, plants included. A thing whose kind can never
///    deteriorate (and isn't a corpse, whose worn clothes can) gets a rate of 0 and no random roll, so the call
///    is skipped.
/// Both step aside if another mod patches the per-cell condition effect or the deterioration rate.
/// </summary>
public static class GroundFast
{
    private static readonly Dictionary<Type, bool> acts = new();
    public static long ConditionSkips, DeteriorateSkips;
    private static bool conditionsOk, deteriorateOk;

    // Patched once loading has finished, so the check for other mods' patches sees all of them.
    public static void Apply(Harmony h) => LongEventHandler.ExecuteWhenFinished(() =>
    {
        try { ApplyNow(h); }
        catch (Exception e) { Log.Warning($"[BigMapPathing] Faster ground weather visits off: {e.Message}"); }
    });

    private static void ApplyNow(Harmony h)
    {
        var owners = new List<string>();
        bool Others(System.Reflection.MethodBase? m)
        {
            var info = m == null ? null : Harmony.GetPatchInfo(m);
            var o = info == null ? new List<string>() : info.Owners.Where(x => !x.StartsWith("gabri.bigmappathing")).ToList();
            owners.AddRange(o);
            return o.Count > 0;
        }
        var baseCell = AccessTools.Method(typeof(GameCondition), nameof(GameCondition.DoCellSteadyEffects));
        var finalRate = AccessTools.Method(typeof(SteadyEnvironmentEffects), nameof(SteadyEnvironmentEffects.FinalDeteriorationRate),
            new[] { typeof(Thing), typeof(bool), typeof(bool), typeof(TerrainDef), typeof(List<string>) });
        var tryDet = AccessTools.Method(typeof(SteadyEnvironmentEffects), "TryDoDeteriorate");
        conditionsOk = baseCell != null && !Others(baseCell);
        deteriorateOk = finalRate != null && tryDet != null && !Others(finalRate) && !Others(tryDet);
        if (conditionsOk)
            h.Patch(AccessTools.Method(typeof(GameConditionManager), nameof(GameConditionManager.DoSteadyEffects)),
                prefix: new HarmonyMethod(typeof(GroundFast), nameof(Conditions_Prefix)) { priority = Priority.First });
        if (deteriorateOk)
            h.Patch(tryDet, prefix: new HarmonyMethod(typeof(GroundFast), nameof(Deteriorate_Prefix)) { priority = Priority.First });
        // v0.94.4: again at game start, for mods that patch from startup classes (only turns parts off)
        LateChecks.Add("faster ground weather visits", () =>
        {
            owners.Clear();
            bool c = conditionsOk && Others(baseCell), d = deteriorateOk && (Others(finalRate) || Others(tryDet));
            if (c) conditionsOk = false;
            if (d) deteriorateOk = false;
            if (c || d) Log.Message($"[BigMapPathing] Faster ground weather visits (seen at game start): {(c ? "conditions" : "")}{(c && d ? " and " : "")}{(d ? "deterioration" : "")} left to the game, patched by {string.Join(", ", owners.Distinct())}");
        });
        if (!conditionsOk || !deteriorateOk)
            Log.Message($"[BigMapPathing] Faster ground weather visits: conditions {(conditionsOk ? "on" : "left to the game (another mod patches them)")}, deterioration {(deteriorateOk ? "on" : "left to the game (another mod patches it)")}. Patched by: {string.Join(", ", owners.Distinct())}");
    }

    private static bool Acts(GameCondition gc)
    {
        var t = gc.GetType();
        if (!acts.TryGetValue(t, out bool a))
        {
            var m = t.GetMethod(nameof(GameCondition.DoCellSteadyEffects), new[] { typeof(IntVec3), typeof(Map) });
            a = m == null || m.DeclaringType != typeof(GameCondition);
            acts[t] = a;
        }
        return a;
    }

    public static bool Conditions_Prefix(GameConditionManager __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!BigMapPathingMod.Settings.fastGroundVisits || Rewrites.Conditions || !conditionsOk) return true;
        for (var m = __instance; m != null; m = m.Parent)
        {
            var list = m.ActiveConditions;
            for (int i = 0; i < list.Count; i++)
                if (Acts(list[i])) return true;
        }
        ConditionSkips++;
        return false;
    }

    public static bool Deteriorate_Prefix(Thing t, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!BigMapPathingMod.Settings.fastGroundVisits || !deteriorateOk || t is Corpse || t.def.CanEverDeteriorate) return true;
        DeteriorateSkips++;
        return false;
    }
}
