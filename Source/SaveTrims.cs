using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.28 skip saving empty mod grids. The v0.27 save breakdown showed three mod map components writing a value
/// for every one of the map's 1,000,000 cells on every save, even when every value is "nothing":
///  - a vacuum-barrier roof color grid (805 ms): all cells still the default color.
///  - a muzzle-flash light grid (793 ms): flashes fade to nothing 500 ticks after a shot.
///  - a danger grid (230 ms): each cell holds the tick its danger runs out.
/// When nothing in the grid matters (all default color / no flash in the last 500 ticks / no danger left),
/// the grid isn't written at all. Each mod already handles a missing grid on load by starting a fresh
/// default one, so loading gives the same result, with or without this mod. One difference (ADR-0081, the player's
/// call): CE never clears faded flashes and lights them all up again for 500 ticks after a load; a skipped grid doesn't.
/// If anything in a grid still matters, it is saved exactly as before.
/// Only patched when the method still looks like the version this was checked against (small, known body).
/// </summary>
public static class SaveTrims
{
    public static int Skipped;
    public static double SkippedMsEstimate;

    private static FieldInfo? vacGrid, vacBase, muzzleGrid, dangerArray;
    private static Func<object, int, bool>? anyRecentFlash;

    public static void Apply(Harmony h)
    {
        int n = 0;
        var vge = AccessTools.TypeByName("VanillaGravshipExpanded.MaintenanceAndDeterioration_MapComponent");
        var vacUtil = AccessTools.TypeByName("VanillaGravshipExpanded.VacBarrierRoofUtility");
        if (vge != null && vacUtil != null)
        {
            vacGrid = AccessTools.Field(vge, "vacBarrierColorGrid");
            vacBase = AccessTools.Field(vacUtil, "BaseColor");
            var m = AccessTools.Method(vge, "ExposeData");
            if (vacGrid?.FieldType == typeof(List<Color>) && vacBase?.FieldType == typeof(Color) && Small(m, 140)
                && Known(m!, "vacBarrierColorGrid", vacGrid, "MapComponent.ExposeData", "Array.Empty", "Scribe_Collections.Look", "List`1.get_Count", "CellIndices.get_NumGridCells", "MaintenanceAndDeterioration_MapComponent.GetDefaultList", "List`1.set_Capacity"))
            { h.Patch(m, prefix: new HarmonyMethod(typeof(SaveTrims), nameof(Vac_Prefix))); n++; }
            else Log.Warning("[BigMapPathing] Skip empty save grids: vacuum-barrier grid not patched (mod changed)");
        }

        var light = AccessTools.TypeByName("CombatExtended.LightingTracker");
        if (light != null)
        {
            // v1.0.51: the record type comes from the field. It is nested in LightingTracker, and looking it up by name
            // found nothing, so this grid was never skipped before (ADR-0081).
            muzzleGrid = AccessTools.Field(light, "muzzle_grid");
            var rec = muzzleGrid?.FieldType.GetElementType();
            var m = AccessTools.Method(light, "Expose_MuzzleGrid");
            var created = rec == null ? null : AccessTools.Field(rec, "createdAt");
            var intensity = rec == null ? null : AccessTools.Field(rec, "intensity");
            if (rec != null && muzzleGrid!.FieldType == rec.MakeArrayType() && created?.FieldType == typeof(int) && intensity?.FieldType == typeof(float) && Small(m, 160)
                && Known(m!, "muzzle_grid", muzzleGrid, "Enumerable.ToList", "List`1..ctor", "Array.Empty", "Scribe_Collections.Look", "List`1.get_Count", "LightingTracker.get_NumGridCells", "List`1.ToArray", "List`1.Clear"))
            {
                anyRecentFlash = BuildAnyRecent(rec, created, intensity);
                h.Patch(m, prefix: new HarmonyMethod(typeof(SaveTrims), nameof(Muzzle_Prefix))); n++;
            }
            else Log.Warning("[BigMapPathing] Skip empty save grids: muzzle-flash grid not patched (mod changed)");
        }

        var danger = AccessTools.TypeByName("CombatExtended.DangerTracker");
        if (danger != null)
        {
            dangerArray = AccessTools.Field(danger, "dangerArray");
            var m = AccessTools.Method(danger, "ExposeData");
            if (dangerArray?.FieldType == typeof(int[]) && Small(m, 130)
                && Known(m!, "dangerList", dangerArray, "MapComponent.ExposeData", "Enumerable.ToList", "Array.Empty", "Scribe_Collections.Look", "List`1.get_Count", "CellIndices.get_NumGridCells"))
            { h.Patch(m, prefix: new HarmonyMethod(typeof(SaveTrims), nameof(Danger_Prefix))); n++; }
            else Log.Warning("[BigMapPathing] Skip empty save grids: danger grid not patched (mod changed)");
        }
        if (n > 0) Log.Message($"[BigMapPathing] Skip empty save grids: {n} grids watched");
    }

    private static bool Small(MethodInfo? m, int maxIl)
    {
        if (m == null || m.DeclaringType == null) return false;
        try { var b = m.GetMethodBody()?.GetILAsByteArray(); return b != null && b.Length <= maxIl; }
        catch { return false; }
    }

    // v1.0.27 (audit D7): the size check alone would accept one more Scribe line (15-25 bytes). The method must call
    // nothing outside the list checked against (2026-12-20: VGE 1.7, CE), exactly one Scribe call (the grid's), use
    // only the grid's save key and store only into the grid field. Anything else: not patched, the grid is saved.
    private static bool Known(MethodInfo m, string key, FieldInfo? grid, params string[] allowed)
    {
        try
        {
            int scribes = 0;
            foreach (var ci in PatchProcessor.GetOriginalInstructions(m))
            {
                if (ci.operand is MethodBase mb)
                {
                    string name = $"{mb.DeclaringType?.Name}.{mb.Name}";
                    if (Array.IndexOf(allowed, name) < 0) return Reject(m, "calls " + name);
                    if (mb.DeclaringType != null && mb.DeclaringType.Name.StartsWith("Scribe")) scribes++;
                }
                else if (ci.operand is string str && str != key) return Reject(m, "uses the key " + str);
                else if (ci.opcode == System.Reflection.Emit.OpCodes.Stfld && !(ci.operand is FieldInfo f && grid != null && f.Name == grid.Name && f.DeclaringType == grid.DeclaringType)) return Reject(m, "stores " + ci.operand);
            }
            return scribes == 1 || Reject(m, scribes + " Scribe calls");
        }
        catch (Exception e) { return Reject(m, e.Message); }
    }

    private static bool Reject(MethodInfo m, string why)
    {
        Log.Warning($"[BigMapPathing] Skip empty save grids: {m.DeclaringType?.Name}.{m.Name} changed ({why}); that grid is saved as usual.");
        return false;
    }

    // (object array, int now) => any record with intensity > 0, createdAt >= 0 and now - createdAt <= 500
    // (MuzzleRecord: intensity fades to zero over 500 ticks).
    private static Func<object, int, bool> BuildAnyRecent(Type rec, FieldInfo created, FieldInfo intensity)
    {
        var obj = Expression.Parameter(typeof(object), "obj");
        var now = Expression.Parameter(typeof(int), "now");
        var arr = Expression.Variable(rec.MakeArrayType(), "arr");
        var i = Expression.Variable(typeof(int), "i");
        var e = Expression.Variable(rec, "e");
        var brk = Expression.Label(typeof(bool), "done");
        Expression recent = Expression.AndAlso(
            Expression.GreaterThan(Expression.Field(e, intensity), Expression.Constant(0f)),
            Expression.AndAlso(
                Expression.GreaterThanOrEqual(Expression.Field(e, created), Expression.Constant(0)),
                Expression.LessThanOrEqual(Expression.Subtract(now, Expression.Field(e, created)), Expression.Constant(500))));
        if (!rec.IsValueType) recent = Expression.AndAlso(Expression.NotEqual(e, Expression.Constant(null, rec)), recent);
        var body = Expression.Block(typeof(bool), new[] { arr, i, e },
            Expression.Assign(arr, Expression.Convert(obj, rec.MakeArrayType())),
            Expression.Assign(i, Expression.Constant(0)),
            Expression.Loop(
                Expression.IfThenElse(
                    Expression.GreaterThanOrEqual(i, Expression.ArrayLength(arr)),
                    Expression.Break(brk, Expression.Constant(false)),
                    Expression.Block(
                        Expression.Assign(e, Expression.ArrayIndex(arr, i)),
                        Expression.IfThen(recent, Expression.Break(brk, Expression.Constant(true))),
                        Expression.PostIncrementAssign(i))),
                brk));
        return Expression.Lambda<Func<object, int, bool>>(body, obj, now).Compile();
    }

    private static bool Saving => BigMapPathingMod.Settings.skipEmptySaveGrids && Scribe.mode == LoadSaveMode.Saving;   // Combat Extended
    private static bool SavingVge => BigMapPathingMod.Settings.skipEmptySaveGridsVge && Scribe.mode == LoadSaveMode.Saving; // v0.81

    public static bool Vac_Prefix(object __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!SavingVge) return true;
        try
        {
            if (vacGrid!.GetValue(__instance) is not List<Color> grid) return true;
            Color baseColor = (Color)vacBase!.GetValue(null);
            for (int i = 0; i < grid.Count; i++) if (grid[i] != baseColor) return true;
            Skip(805, grid.Count);
            return false;
        }
        catch { return true; }
    }

    public static bool Muzzle_Prefix(object __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!Saving || anyRecentFlash == null) return true;
        try
        {
            object? grid = muzzleGrid!.GetValue(__instance);
            if (grid != null && anyRecentFlash(grid, Find.TickManager.TicksGame)) return true;
            Skip(793, (grid as Array)?.Length ?? 0);
            return false;
        }
        catch { return true; }
    }

    public static bool Danger_Prefix(object __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!Saving) return true;
        try
        {
            if (dangerArray!.GetValue(__instance) is not int[] a) return true;
            int now = Find.TickManager.TicksGame;
            for (int i = 0; i < a.Length; i++) if (a[i] > now) return true;
            Skip(230, a.Length);
            return false;
        }
        catch { return true; }
    }

    // ms: measured on 1,000,000 cells
    private static void Skip(double ms, int cells) { Skipped++; SkippedMsEstimate += ms * cells / 1e6; }
}
