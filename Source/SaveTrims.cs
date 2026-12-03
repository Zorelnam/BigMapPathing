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
/// default one, which is exactly what was there, so loading gives the same result, with or without this mod.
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
            if (vacGrid?.FieldType == typeof(List<Color>) && vacBase?.FieldType == typeof(Color) && Small(m, 140))
            { h.Patch(m, prefix: new HarmonyMethod(typeof(SaveTrims), nameof(Vac_Prefix))); n++; }
            else Log.Warning("[BigMapPathing] Skip empty save grids: vacuum-barrier grid not patched (mod changed)");
        }

        var light = AccessTools.TypeByName("CombatExtended.LightingTracker");
        var rec = AccessTools.TypeByName("CombatExtended.MuzzleRecord");
        if (light != null && rec != null)
        {
            muzzleGrid = AccessTools.Field(light, "muzzle_grid");
            var m = AccessTools.Method(light, "Expose_MuzzleGrid");
            var created = AccessTools.Field(rec, "createdAt");
            var intensity = AccessTools.Field(rec, "intensity");
            if (muzzleGrid?.FieldType == rec.MakeArrayType() && created?.FieldType == typeof(int) && intensity?.FieldType == typeof(float) && Small(m, 160))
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
            if (dangerArray?.FieldType == typeof(int[]) && Small(m, 130))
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

    private static bool Saving => BigMapPathingMod.Settings.skipEmptySaveGrids && Scribe.mode == LoadSaveMode.Saving;

    public static bool Vac_Prefix(object __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!Saving) return true;
        try
        {
            if (vacGrid!.GetValue(__instance) is not List<Color> grid) return true;
            Color baseColor = (Color)vacBase!.GetValue(null);
            for (int i = 0; i < grid.Count; i++) if (grid[i] != baseColor) return true;
            Skip(805);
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
            Skip(793);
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
            Skip(230);
            return false;
        }
        catch { return true; }
    }

    // Self-test: the flash check on a tiny made-up grid. null detail = that mod isn't installed.
    public static (bool ok, string? detail) Check()
    {
        var rec = AccessTools.TypeByName("CombatExtended.MuzzleRecord");
        if (anyRecentFlash == null || rec == null) return (true, null);
        var created = AccessTools.Field(rec, "createdAt"); var inten = AccessTools.Field(rec, "intensity");
        int now = Find.TickManager.TicksGame;
        Array a = Array.CreateInstance(rec, 3);
        object Make(int c, float i) { object o = Activator.CreateInstance(rec)!; created.SetValue(o, c); inten.SetValue(o, i); return o; }
        bool empty = anyRecentFlash(a, now);
        a.SetValue(Make(now - 600, 1f), 1); bool old = anyRecentFlash(a, now);
        a.SetValue(Make(now - 100, 0f), 2); bool zero = anyRecentFlash(a, now);
        a.SetValue(Make(now - 100, 1f), 0); bool fresh = anyRecentFlash(a, now);
        bool ok = !empty && !old && !zero && fresh;
        return (ok, $"muzzle flashes: empty grid {(empty ? "kept" : "skipped")}, 600-tick-old flash {(old ? "kept" : "skipped")}, zero-strength flash {(zero ? "kept" : "skipped")}, 100-tick-old flash {(fresh ? "kept" : "skipped")} (expected skipped/skipped/skipped/kept)");
    }

    private static void Skip(double ms) { Skipped++; SkippedMsEstimate += ms; }
}
