using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.55 bills wake up when ingredients appear (off by default). When a bill fails because its ingredients don't
/// exist (the fail-fast count or the storage-only check said so), vanilla would still retry every 500-600 ticks.
/// With this on, such a bill sleeps instead, and wakes at once when something it could use appears on its map (an
/// item spawns, is dropped or hauled somewhere, or a stack it could use grows), while its bill window is open, or
/// after 2500 ticks at the latest. Bills that failed for other reasons (ingredients forbidden, reserved, unreachable)
/// keep vanilla's retry. The retry time isn't saved by the game, so after loading every bill starts awake.
/// </summary>
public static class BillWake
{
    private const int SafetyTicks = 2500;
    private static readonly List<Bill> pending = new();
    private static readonly Dictionary<Bill, Map> sleeping = new();
    internal static void ForgetMap(Map map) // v1.0.23 (audit C1-7): bills of a removed map
    {
        if (sleeping.Count == 0) return;
        var gone = new List<Bill>();
        foreach (var kv in sleeping) if (kv.Value == map) gone.Add(kv.Key);
        foreach (var b in gone) sleeping.Remove(b);
    }
    private static readonly HashSet<ThingDef> wakeDefs = new();
    private static readonly List<Bill> buf = new();
    private static bool defsDirty;
    private static Game? game;
    public static long Slept, Woken, TimedOut;
    public static string Counts => $"asleep now {sleeping.Count:N0}, slept {Slept:N0}, woken by ingredients {Woken:N0}, timed out {TimedOut:N0}";
    private static AccessTools.FieldRef<Dialog_BillConfig, Bill>? dialogBill;

    private static bool On => BigMapPathingMod.Settings.billWake;

    public static void Apply(Harmony h)
    {
        h.Patch(AccessTools.Method(typeof(WorkGiver_DoBill), "StartOrResumeBillJob"),
            prefix: new HarmonyMethod(typeof(BillWake), nameof(StartOrResume_Prefix)),
            postfix: new HarmonyMethod(typeof(BillWake), nameof(StartOrResume_Postfix)));
        h.Patch(AccessTools.Method(typeof(ListerThings), nameof(ListerThings.Add)),
            postfix: new HarmonyMethod(typeof(BillWake), nameof(ListerAdd_Postfix)));
        h.Patch(AccessTools.Method(typeof(Thing), nameof(Thing.TryAbsorbStack)),
            postfix: new HarmonyMethod(typeof(BillWake), nameof(Absorb_Postfix)));
        dialogBill = AccessTools.FieldRefAccess<Dialog_BillConfig, Bill>("bill");
        h.Patch(AccessTools.Method(typeof(Dialog_BillConfig), nameof(Dialog_BillConfig.DoWindowContents)),
            postfix: new HarmonyMethod(typeof(BillWake), nameof(Dialog_Postfix)));
    }

    /// <summary>Called by the fail-fast and storage checks when a bill's ingredients don't exist.</summary>
    public static void NoteNothingThere(Bill bill)
    {
        if (On && bill != null && pending.Count < 64) pending.Add(bill);
    }

    // Only failures inside this bill loop count (other callers of the ingredient search don't set the retry time).
    public static void StartOrResume_Prefix() { if (pending.Count != 0) pending.Clear(); } // bugcheck: ok R6 the bill loop never runs inside itself; a nested run would only drop pending sleeps (bill keeps the vanilla retry)

    // Right after the game's bill loop: bills it just gave the usual 500-600 tick retry, and that failed because
    // nothing was there, sleep instead.
    public static void StartOrResume_Postfix()
    {
        if (pending.Count == 0) return;
        if (!ReferenceEquals(game, Current.Game)) { sleeping.Clear(); wakeDefs.Clear(); game = Current.Game; }
        int now = Find.TickManager.TicksGame;
        foreach (Bill b in pending)
        {
            if (!On || b.deleted || b.Map == null || b.nextTickToSearchForIngredients <= now || sleeping.ContainsKey(b)) continue;
            b.nextTickToSearchForIngredients = now + SafetyTicks;
            sleeping[b] = b.Map;
            defsDirty = true;
            Slept++;
        }
        pending.Clear();
    }

    private static void RebuildDefs()
    {
        defsDirty = false;
        wakeDefs.Clear();
        int now = Find.TickManager.TicksGame;
        buf.Clear();
        foreach (var kv in sleeping)
        {
            Bill b = kv.Key;
            if (b.deleted || b.nextTickToSearchForIngredients <= now) { buf.Add(b); continue; } // woke by itself
            var ings = b.recipe?.ingredients;
            if (ings == null) continue;
            foreach (var ing in ings)
                foreach (ThingDef d in ing.filter.AllowedThingDefs)
                    if (b.IsFixedOrAllowedIngredient(d)) wakeDefs.Add(d);
        }
        foreach (Bill b in buf) { sleeping.Remove(b); TimedOut++; }
        buf.Clear();
    }

    private static void Wake(Bill b)
    {
        if (!sleeping.Remove(b)) return;
        if (!b.deleted) b.nextTickToSearchForIngredients = 0; // vanilla's "look now"
        defsDirty = true;
        Woken++;
    }

    private static void Seen(Thing t)
    {
        if (sleeping.Count == 0 || t == null) return;
        if (!On) { foreach (var b in new List<Bill>(sleeping.Keys)) Wake(b); return; }
        if (defsDirty) RebuildDefs();
        if (!wakeDefs.Contains(t.GetInnerIfMinified().def)) return;
        Map? map = t.MapHeld;
        buf.Clear();
        foreach (var kv in sleeping)
        {
            if (kv.Value != map && !BigMapPathingMod.Settings.compatBillsAllMaps) continue; // such a bill slept because no map had it
            Bill b = kv.Key;
            var ings = b.recipe?.ingredients;
            if (ings == null || !b.IsFixedOrAllowedIngredient(t)) continue;
            for (int i = 0; i < ings.Count; i++) if (ings[i].filter.Allows(t)) { buf.Add(b); break; }
        }
        foreach (Bill b in buf) Wake(b);
        buf.Clear();
    }

    public static void ListerAdd_Postfix(ListerThings __instance, Thing t)
    {
        if (sleeping.Count == 0 || __instance.use != ListerThingsUse.Global) return; // v1.0.48: not when regions are rebuilt around old things
        try { Seen(t); } catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Bill wake-up: {e.Message}", 77140472); }
    }

    public static void Absorb_Postfix(Thing __instance, bool __result)
    {
        if (!__result || sleeping.Count == 0) return;
        try { Seen(__instance); } catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Bill wake-up: {e.Message}", 77140472); }
    }

    // While the player has a bill's window open (changing its ingredients or radius), it stays awake.
    public static void Dialog_Postfix(Dialog_BillConfig __instance)
    {
        if (sleeping.Count == 0 || dialogBill == null) return;
        Bill b = dialogBill(__instance);
        if (b != null) Wake(b);
    }
}
