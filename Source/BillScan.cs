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
        if (!Applies(bill, billGiver) || pawn?.Map == null || FloatMenuMakerMap.makingFor == pawn) return true; // right-click menu: the game's search names what's missing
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
            __result = false;
            return false;
        }
        catch (Exception e)
        {
            Log.ErrorOnce($"[BigMapPathing] Bill storage check failed, using the game's search: {e.Message}", 77140470);
            return true;
        }
    }
}
