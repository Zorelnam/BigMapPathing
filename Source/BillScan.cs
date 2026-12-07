using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.42 bills take ingredients from storage only (off by default). On a 1000x1000 map a bill whose ingredients
/// aren't available made each colonist checking it search every region within the bill's radius (the whole map
/// by default), 25-130 ms each time, again every ~500 ticks. With this on:
///   1. a bill only uses ingredients in storage (stockpile zones and storage buildings such as shelves);
///   2. before the game's search, a quick check over storage alone: if storage can't cover every ingredient
///      (within the bill's radius, not forbidden), the bill fails at once, without walking the map.
/// Surgery (medicine in pawns' inventories, beds) and self-contained workbenches are left alone.
/// Ingredients lying outside storage (chunks, corpses on a battlefield) are used once hauled to storage.
/// </summary>
public static class BillScan
{
    public static long QuickFails, Searches;
    private static readonly Dictionary<IngredientCount, float> have = new(); // bugcheck: ok R1 cleared every call
    private static readonly List<Thing> inner = new();

    private static bool On => BigMapPathingMod.Settings.billsFromStorage;

    public static void Apply(Harmony h)
    {
        var t = typeof(WorkGiver_DoBill);
        h.Patch(AccessTools.Method(t, "TryFindBestBillIngredients"),
            prefix: new HarmonyMethod(typeof(BillScan), nameof(Find_Prefix)));
        h.Patch(AccessTools.Method(t, "IsUsableIngredient"),
            postfix: new HarmonyMethod(typeof(BillScan), nameof(Usable_Postfix)));
    }

    private static bool Applies(Bill bill, Thing billGiver) =>
        On && bill != null && !(bill is Bill_Medical) && !(billGiver is Pawn) && !(billGiver is Building_WorkTableAutonomous);

    // 1. storage only
    public static void Usable_Postfix(Thing t, Bill bill, ref bool __result)
    {
        if (!__result || !On || bill is Bill_Medical || bill?.billStack?.billGiver is Pawn) return;
        if (t.Spawned && !t.IsInAnyStorage()) __result = false;
    }

    // 2. quick check over storage before the map-wide search
    public static bool Find_Prefix(Bill bill, Pawn pawn, Thing billGiver, List<ThingCount> chosen, ref bool __result, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (bypass || bill == null || pawn?.Map == null || billGiver == null || FloatMenuMakerMap.makingFor == pawn) return true; // right-click menu: the game's search names what's missing
        if (!Applies(bill, billGiver)) return MapPrefix(bill, pawn, billGiver, chosen, ref __result);
        try
        {
            var ings = bill.recipe.ingredients;
            if (ings == null || ings.Count == 0) return true;
            Searches++;
            Map map = pawn.Map;
            float r = bill.ingredientSearchRadius, r2 = r * r;
            IntVec3 at = billGiver.Position;
            var getter = bill.recipe.IngredientValueGetter;
            have.Clear();
            for (int i = 0; i < ings.Count; i++) have[ings[i]] = 0f;
            int satisfied = 0;
            void Count(Thing t)
            {
                if (satisfied >= ings.Count) return;
                if ((t.PositionHeld - at).LengthHorizontalSquared >= r2 || !bill.IsFixedOrAllowedIngredient(t)) return;
                bool forbiddenChecked = false;
                for (int i = 0; i < ings.Count; i++)
                {
                    var ing = ings[i];
                    float need = ing.GetBaseCount();
                    if (have[ing] >= need || !ing.filter.Allows(t)) continue;
                    if (!forbiddenChecked) { if (t.IsForbidden(pawn)) return; forbiddenChecked = true; }
                    float v = have[ing] + t.stackCount * getter.ValuePerUnitOf(t.def);
                    have[ing] = v;
                    if (v >= need) satisfied++;
                }
            }
            var groups = map.haulDestinationManager.AllGroupsListForReading;
            for (int g = 0; g < groups.Count && satisfied < ings.Count; g++)
                foreach (Thing t in groups[g].HeldThings) { Count(t); if (satisfied >= ings.Count) break; }
            // containers the game also searches (haul sources)
            var sources = map.haulDestinationManager.AllHaulSourcesListForReading;
            for (int i = 0; i < sources.Count && satisfied < ings.Count; i++)
            {
                if (!sources[i].HaulSourceEnabled) continue;
                inner.Clear();
                ThingOwnerUtility.GetAllThingsRecursively(sources[i], inner);
                foreach (Thing t in inner) Count(t);
                inner.Clear();
            }
            if (satisfied >= ings.Count) return true; // storage may cover it: the game's search picks the actual items
            chosen.Clear();
            QuickFails++;
            BillWake.NoteNothingThere(bill);
            __result = false;
            return false;
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"[BigMapPathing] Bill storage check failed, using the game's search: {e.Message}", 77140470);
            return true;
        }
    }

    // ---------------- v0.55 fail fast: the ingredients don't exist anywhere ----------------
    // Before the game's map-wide search, add up every item on the map (and in haul sources such as bookcases) that the
    // bill could ever accept, ignoring forbidden, reserved and unreachable: a count that can only be too high. If even
    // that can't cover every ingredient, the game's search would fail too, so the bill fails at once without it.
    public static long MapQuickFails, MapChecks, MapMismatches;
    private static bool bypass;
    private static bool? stepAside;
    public static string StepAsideReason = "";
    private static readonly HashSet<Thing> seen = new();

    private static bool StepAside()
    {
        if (stepAside.HasValue) return stepAside.Value;
        // Mods that add their own ingredient sources (mass storage, conveyor networks) patch the search; then a count
        // of what this mod can see could be too low, so this check stays out of the way.
        var t = typeof(WorkGiver_DoBill);
        foreach (var name in new[] { "TryFindBestBillIngredients", "TryFindBestIngredientsHelper", "TryFindBestBillIngredientsInSet", "TryFindBestBillIngredientsInSet_NoMix", "TryFindBestBillIngredientsInSet_AllowMix", "TryFindBestIngredientsInSet_NoMixHelper" })
        {
            var m = AccessTools.Method(t, name);
            var info = m == null ? null : Harmony.GetPatchInfo(m);
            if (info == null) continue;
            foreach (var p in info.Prefixes) if (p.owner != "gabri.bigmappathing") { StepAsideReason = $"{name} is patched by {p.owner}"; stepAside = true; }
            foreach (var p in info.Postfixes) if (p.owner != "gabri.bigmappathing") { StepAsideReason = $"{name} is patched by {p.owner}"; stepAside = true; }
            foreach (var p in info.Transpilers) if (p.owner != "gabri.bigmappathing") { StepAsideReason = $"{name} is patched by {p.owner}"; stepAside = true; }
        }
        stepAside ??= false;
        if (stepAside.Value) Log.Message($"[BigMapPathing] Bill fail-fast steps aside: {StepAsideReason}.");
        return stepAside.Value;
    }

    private static bool MapPrefix(Bill bill, Pawn pawn, Thing billGiver, List<ThingCount> chosen, ref bool __result)
    {
        if (!BigMapPathingMod.Settings.billFastFail || bill is Bill_Medical || billGiver is Pawn || billGiver is Building_WorkTableAutonomous) return true;
        if (StepAside()) return true;
        try
        {
            var ings = bill.recipe?.ingredients;
            if (ings == null || ings.Count == 0) return true;
            MapChecks++;
            Map map = pawn.Map;
            float r = bill.ingredientSearchRadius + 3f, r2 = r * r; // a little extra: the count must never be too low
            bool limited = bill.ingredientSearchRadius < 999f;
            IntVec3 at = billGiver.Position;
            var getter = bill.recipe.IngredientValueGetter;
            have.Clear();
            for (int i = 0; i < ings.Count; i++) have[ings[i]] = 0f;
            int satisfied = 0;
            void Count(Thing t)
            {
                if (satisfied >= ings.Count) return;
                if (limited && (t.PositionHeld - at).LengthHorizontalSquared >= r2) return;
                if (!bill.IsFixedOrAllowedIngredient(t)) return;
                for (int i = 0; i < ings.Count; i++)
                {
                    var ing = ings[i];
                    float need = ing.GetBaseCount();
                    if (have[ing] >= need || !ing.filter.Allows(t)) continue;
                    float v = have[ing] + t.stackCount * getter.ValuePerUnitOf(t.def);
                    have[ing] = v;
                    if (v >= need) satisfied++;
                }
            }
            seen.Clear();
            for (int i = 0; i < ings.Count && satisfied < ings.Count; i++)
                foreach (ThingDef d in ings[i].filter.AllowedThingDefs)
                {
                    if (!bill.IsFixedOrAllowedIngredient(d)) continue;
                    var list = map.listerThings.ThingsOfDef(d);
                    for (int k = 0; k < list.Count && satisfied < ings.Count; k++) if (seen.Add(list[k])) Count(list[k]);
                    if (satisfied >= ings.Count) break;
                }
            var sources = map.haulDestinationManager.AllHaulSourcesListForReading;
            for (int i = 0; i < sources.Count && satisfied < ings.Count; i++)
            {
                if (!sources[i].HaulSourceEnabled) continue;
                inner.Clear();
                ThingOwnerUtility.GetAllThingsRecursively(sources[i], inner);
                foreach (Thing t in inner) if (seen.Add(t)) Count(t);
                inner.Clear();
            }
            seen.Clear();
            if (satisfied >= ings.Count) return true; // enough may exist: the game's search decides
            if (Verify.Sample()) CheckAgainstGame(bill, pawn, billGiver);
            chosen.Clear();
            MapQuickFails++;
            BillWake.NoteNothingThere(bill);
            __result = false;
            return false;
        }
        catch (Exception e)
        {
            seen.Clear();
            Log.ErrorOnce($"[BigMapPathing] Bill fail-fast check failed, using the game's search: {e.Message}", 77140471);
            return true;
        }
    }

    // Paranoid mode: when this check fails a bill, the game's own search must fail too.
    private static System.Reflection.MethodInfo? findMethod;
    private static void CheckAgainstGame(Bill bill, Pawn pawn, Thing billGiver)
    {
        findMethod ??= AccessTools.Method(typeof(WorkGiver_DoBill), "TryFindBestBillIngredients");
        if (findMethod == null) return;
        bypass = true;
        try
        {
            var tmp = new List<ThingCount>();
            var missing = new List<IngredientCount>();
            bool found = (bool)findMethod.Invoke(null, new object[] { bill, pawn, billGiver, tmp, missing })!;
            if (found) { MapMismatches++; Verify.Bad("bill fail-fast", $"{bill.LabelCap} at {billGiver}: counted too few, but the game found ingredients"); }
            else Verify.Ok("bill fail-fast");
        }
        catch { }
        finally { bypass = false; }
    }
}
