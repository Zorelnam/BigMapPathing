using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v1.0.20 wealth recount: each item type's base price worked out once per recount (exact, on). Idea from Performance
/// Overhaul ("WealthRecountMemo"); our own code.
///
/// End-game colony run 2026-12-19 (v1.0.18 timers): WealthWatcher.ForceRecount ~22 ms every ~2,550 ticks (worst window
/// ~49 ms), of which StatWorker_MarketValue.CalculatedBaseMarketValue ~11 ms (about half): ~2,520 calls per recount for
/// only ~230 different (item, material) pairs. That method reads definitions only (the item's recipe or cost list, the
/// ingredients' and material's base values, work to make or build, all asked of the definitions), and nothing about
/// definitions changes while one recount runs, so each pair's answer is kept for the rest of that recount and thrown
/// away when it ends. Outside a recount nothing changes. Self-check: now and then a kept answer is worked out again and
/// must give the same bits. Stands aside if another mod patches the base price.
/// </summary>
public static class WealthPriceMemo
{
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    public static readonly Guard Guard = MakeGuard();
    public static bool Aside;
    public static string AsideWhy = "";
    public static long Hits, Misses;
    private static int depth;
    private static bool inCheck;
    private static readonly Dictionary<(BuildableDef, ThingDef?), float> prices = new(); // bugcheck: ok R1 definitions only, emptied when every recount ends

    private static Guard MakeGuard()
    {
        var g = Guard.Add("Wealth recount: base prices worked out once");
        g.StatusText = () => !S.fastWealthPrices ? "off in settings" : Aside ? "off: " + AsideWhy
            : !g.Active ? "turned itself off: " + g.Tripped
            : (S.selfChecks ? $"on, {g.Checks} self-checks passed" : "on (self-checks off)") + $", {Hits:N0} prices reused, {Misses:N0} worked out";
        return g;
    }

    public static void Apply(Harmony h)
    {
        var recount = AccessTools.Method(typeof(WealthWatcher), nameof(WealthWatcher.ForceRecount));
        var price = AccessTools.Method(typeof(StatWorker_MarketValue), nameof(StatWorker_MarketValue.CalculatedBaseMarketValue));
        h.Patch(recount, prefix: new HarmonyMethod(typeof(WealthPriceMemo), nameof(Recount_Prefix)) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(WealthPriceMemo), nameof(Recount_Finalizer)) { priority = Priority.Last });
        h.Patch(price, prefix: new HarmonyMethod(typeof(WealthPriceMemo), nameof(Price_Prefix)) { priority = Priority.Last },
            postfix: new HarmonyMethod(typeof(WealthPriceMemo), nameof(Price_Postfix)) { priority = Priority.First });
        void Check()
        {
            var others = LateChecks.Others(price);
            if (others.Count > 0 && !Aside)
            {
                Aside = true; AsideWhy = "another mod patches the base price (" + string.Join(", ", others) + ")";
                Log.Message("[BigMapPathing] Wealth recount base prices: stands aside, " + AsideWhy);
            }
        }
        LongEventHandler.ExecuteWhenFinished(Check);
        LateChecks.Add("wealth base prices", Check);
    }

    public static void Recount_Prefix(out bool __state)
    {
        __state = UnityData.IsInMainThread;
        if (__state && depth++ == 0) prices.Clear();
    }

    public static Exception? Recount_Finalizer(bool __state, Exception? __exception)
    {
        if (__state && --depth <= 0) { depth = 0; prices.Clear(); }
        return __exception;
    }

    public static bool Price_Prefix(BuildableDef def, ThingDef stuffDef, ref float __result, bool __runOriginal, out bool __state)
    {
        __state = false;
        if (!__runOriginal) return false;
        if (depth == 0 || inCheck || def == null || !S.fastWealthPrices || Aside || !Guard.Active || !UnityData.IsInMainThread) return true;
        if (!prices.TryGetValue((def, stuffDef), out float kept)) { __state = true; return true; }
        if (Guard.Due())
        {
            float game;
            inCheck = true;
            try { game = StatWorker_MarketValue.CalculatedBaseMarketValue(def, stuffDef); }
            finally { inCheck = false; }
            if (BitConverter.SingleToInt32Bits(game) != BitConverter.SingleToInt32Bits(kept))
            {
                Guard.Trip($"base price {kept:R} vs the game's {game:R} for {def.defName}" + (stuffDef != null ? " made of " + stuffDef.defName : ""));
                prices.Clear();
                __result = game;
                return false;
            }
        }
        Hits++;
        __result = kept;
        return false;
    }

    public static void Price_Postfix(BuildableDef def, ThingDef stuffDef, float __result, bool __state)
    {
        if (!__state || depth == 0 || def == null) return;
        prices[(def, stuffDef)] = __result;
        Misses++;
    }
}
