using System;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.38 plant batching (off by default). Every plant does its slow update (growth, age, dying from cold
/// or darkness) once per 2000 ticks. Wild plants (not crops, not in a growing zone or hydroponics) now do
/// it once every N of those, with N times the growth, age and dying damage, so they end up where they
/// would have been (their comps, like the anima tree's, still run every time). Their turns are spread evenly (by thing id), so the work per tick drops to about 1/N.
/// Visible effect: wild plant growth moves in bigger steps, and leaves fall up to N-1 updates later. Crops and anything the player sowed are untouched.
/// </summary>
public static class PlantBatch
{
    [ThreadStatic] private static int scale;
    public static long Batched, Skipped;
    private static AccessTools.FieldRef<Plant, int>? ageRef, unlitRef;
    private static Func<Plant, bool>? cultivated;

    /// <summary>v1.0.48: a plant has 30 slow updates a day. With 3, 5 or 6 turns a given plant would be updated at the same few
    /// hours every day for life, some mostly by day and some mostly at night (growth needs light): not offered.</summary>
    public static int Allowed(int n) => n == 3 || n == 5 ? 4 : n == 6 ? 7 : n;

    public struct St { public int Age, Unlit, N; }

    public static void Apply(Harmony h)
    {
        ageRef = AccessTools.FieldRefAccess<Plant, int>("ageInt");
        unlitRef = AccessTools.FieldRefAccess<Plant, int>("unlitTicks");
        cultivated = AccessTools.MethodDelegate<Func<Plant, bool>>(AccessTools.Method(typeof(Plant), "CurrentlyCultivated"));
        h.Patch(AccessTools.Method(typeof(Plant), nameof(Plant.TickLong)),
            prefix: new HarmonyMethod(typeof(PlantBatch), nameof(TickLong_Prefix)) { priority = Priority.First + 200 }, // v1.0.29 (audit F7): before the plant timer (800), like wildlife LOD
            finalizer: new HarmonyMethod(typeof(PlantBatch), nameof(TickLong_Finalizer)));
        h.Patch(AccessTools.PropertyGetter(typeof(Plant), "GrowthPerTick"),
            postfix: new HarmonyMethod(typeof(PlantBatch), nameof(Growth_Postfix)));
        h.Patch(AccessTools.PropertyGetter(typeof(Plant), nameof(Plant.CurrentDyingDamagePerTick)),
            postfix: new HarmonyMethod(typeof(PlantBatch), nameof(Damage_Postfix)));
    }

    public static bool TickLong_Prefix(Plant __instance, bool __runOriginal, out St __state)
    {
        __state = default;
        if (!__runOriginal) return false;
        int n = BigMapPathingMod.Settings.plantBatch;
        if (n <= 1 || scale != 0 || ageRef == null || unlitRef == null || cultivated == null) return true;
        Plant p = __instance;
        if (!p.Spawned || p.def.plant == null || p.IsCrop || cultivated(p)) return true;
        // One call per plant every 2000 ticks; TicksGame / 2000 goes up by one between them.
        // id / 2000 (v1.0.50): the game's 2000 buckets go by id % 2000, so without it a whole bucket did its work in one tick.
        int phase = (int)((uint)(Find.TickManager.TicksGame / 2000 + p.thingIDNumber + p.thingIDNumber / 2000) % (uint)n);
        if (phase != n - 1)
        {
            // v1.0.47: the plant's comps keep their normal 2000-tick beat. The anima tree resets its "meditation today" count
            // in the one slow update that falls in the day's first 2000 ticks; batched, half the trees never did.
            var comps = p.AllComps;
            for (int i = 0; i < comps.Count; i++) comps[i].CompTickLong();
            Skipped++;
            return false;
        }
        __state = new St { Age = ageRef(p), Unlit = unlitRef(p), N = n };
        scale = n;
        Batched++;
        return true;
    }

    public static Exception? TickLong_Finalizer(Plant __instance, St __state, Exception? __exception)
    {
        if (__state.N > 1)
        {
            scale = 0;
            if (!__instance.Destroyed && ageRef != null && unlitRef != null)
            {
                int extra = (__state.N - 1) * 2000;
                if (ageRef(__instance) == __state.Age + 2000) ageRef(__instance) += extra;
                if (unlitRef(__instance) == __state.Unlit + 2000) unlitRef(__instance) += extra;
            }
        }
        return __exception;
    }

    // Growth per tick, times N while a batched update runs.
    public static void Growth_Postfix(ref float __result)
    {
        if (scale > 1) __result *= scale;
    }

    // Dying damage: the game deals CeilToInt(rate x 2000) per update, so small rates (pollution, dim light on cave plants)
    // cost a whole hit point each time. N updates cost N times the rounded damage; half a point less, so the game's own
    // rounding lands exactly on it. (Before v1.0.50 the rate was multiplied before the rounding: 2 to 8 times too little.)
    public static void Damage_Postfix(ref float __result)
    {
        if (scale > 1 && __result > 0f) __result = (scale * (float)UnityEngine.Mathf.CeilToInt(__result * 2000f) - 0.5f) / 2000f;
    }
}
