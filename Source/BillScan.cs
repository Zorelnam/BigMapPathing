using System.Linq;
using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace BigMapPathing;

/// <summary>
/// Crafting bill ingredient searches. On a 1000x1000 map the game's search walks the map region by region from the
/// workbench, checking every haulable item it passes, 25-130 ms when the ingredients are far away or don't exist.
///
/// v0.55 fail fast (Exact tab, on): every item the bill could ever accept is added up from the game's own per-kind
///   lists and haul sources, ignoring forbidden, reserved and unreachable (a count that can only be too high). If
///   even that can't cover the recipe, the bill fails without the search.
/// v0.56 storage first (Simulation tab, off; replaces v0.42 "storage only"): a bill first looks only in storage
///   (stockpiles, shelves and other storage). Only if storage can't cover it does it look at the rest of the map,
///   and that outside search runs at most once every 2000 ticks per bill.
/// v0.56 search from a list (Simulation tab, off): instead of walking regions, candidates are taken straight from
///   the per-kind lists, checked with the game's own rules (usable, in radius, not forbidden, reservable, reachable
///   from the workbench), nearest first, until there is enough; the game's own chooser then picks from them. If
///   that doesn't work out, the game's search runs as usual, so failures are always decided by the game.
/// Surgery, pawn bills and self-running workbenches are left alone. Everything steps aside if another mod changes
/// the ingredient search.
/// </summary>
public static class BillScan
{
    public static long QuickFails, Searches, MapQuickFails, MapChecks, MapMismatches, OutsideSearches, OutsideWaits, ListHits, ListFallbacks;
    private static readonly Dictionary<IngredientCount, float> have = new(); // bugcheck: ok R1 cleared every call
    private static readonly List<Thing> inner = new();
    private static readonly HashSet<Thing> seen = new();
    private static readonly Dictionary<Bill, int> lastOutside = new();
    internal static void ForgetMap(Map map) // v1.0.23 (audit C1-7): deleted bills and bills of a removed map
    {
        if (map != null) held.Remove(map);
        if (lastOutside.Count == 0) return;
        var gone = new List<Bill>();
        foreach (var b in lastOutside.Keys) if (b.deleted || b.Map == null || (map != null && b.Map == map)) gone.Add(b);
        foreach (var b in gone) lastOutside.Remove(b);
    }
    private static Game? game;
    private static bool bypass, restrict;
    public static string StepAsideReason = "";
    private const int OutsideInterval = 2000;

    private static BigMapPathingSettings S => BigMapPathingMod.Settings;

    private delegate bool UsableFn(Thing t, Bill bill);
    private delegate IntVec3 RootFn(Thing billGiver, Pawn forPawn);
    private delegate bool InSetFn(List<Thing> available, Bill bill, List<ThingCount> chosen, IntVec3 rootCell, bool alreadySorted, List<IngredientCount> missing);
    private static UsableFn? usable;
    private static RootFn? rootCell;
    private static InSetFn? inSet;
    private static System.Reflection.MethodInfo? findMethod;

    public static void Apply(Harmony h)
    {
        var t = typeof(WorkGiver_DoBill);
        findMethod = AccessTools.Method(t, "TryFindBestBillIngredients");
        h.Patch(findMethod, prefix: new HarmonyMethod(typeof(BillScan), nameof(Find_Prefix)), postfix: new HarmonyMethod(typeof(BillScan), nameof(Find_Postfix)));
        SyncUsable();
        try
        {
            usable = AccessTools.MethodDelegate<UsableFn>(AccessTools.Method(t, "IsUsableIngredient"));
            rootCell = AccessTools.MethodDelegate<RootFn>(AccessTools.Method(t, "GetBillGiverRootCell"));
            inSet = AccessTools.MethodDelegate<InSetFn>(AccessTools.Method(t, "TryFindBestBillIngredientsInSet"));
        }
        catch (Exception e) { usable = null; rootCell = null; inSet = null; Log.Warning($"[BigMapPathing] Bill list search unavailable ({e.Message})."); }
    }

    private static bool Eligible(Bill bill, Thing billGiver) =>
        !(bill is Bill_Medical) && !(billGiver is Pawn) && !(billGiver is Building_WorkTableAutonomous);

    // v1.0.25 (audit C1-12): the postfix on the game's per-item ingredient test (~36,000 calls per full search on a big
    // map) is only needed for "bills from storage first" (restrict) and the work giver profiler (counts); it is hooked in
    // only while one of them is on, with its own Harmony id.
    private const string UsableId = "gabri.bigmappathing.billusable";
    private static Harmony? usableHarmony;
    public static void SyncUsable()
    {
        bool want = S.billStorageFirst || S.profileWorkGivers;
        if (want == (usableHarmony != null)) return;
        try
        {
            if (want)
            {
                usableHarmony = new Harmony(UsableId);
                usableHarmony.Patch(AccessTools.Method(typeof(WorkGiver_DoBill), "IsUsableIngredient"), postfix: new HarmonyMethod(typeof(BillScan), nameof(Usable_Postfix)));
            }
            else { usableHarmony!.UnpatchAll(UsableId); usableHarmony = null; }
        }
        catch (Exception e) { Log.Warning($"[BigMapPathing] Bills from storage: ingredient hook failed ({e.Message})"); usableHarmony = null; }
    }

    // While the storage pass runs, only items in storage count as usable.
    public static void Usable_Postfix(Thing t, ref bool __result)
    {
        if (slowWatch) { usableCalls++; if (__result) usableYes++; }
        if (!__result || !restrict) return;
        if (t.Spawned && !t.IsInAnyStorage()) __result = false;
    }

    // Reports once (log + Tools tab) when another mod patches the ingredient search itself. v0.79.3: this used to switch
    // all bill speed-ups off for the session (Fortified here); our own checks (fail-fast, list search "none") verify
    // themselves against the game's search instead, so it only reports. Patches on the chooser
    // (TryFindBestBillIngredientsInSet*) don't count: the list search hands its candidates to that same chooser.
    private static bool reported;
    private static void ReportOtherPatches()
    {
        if (reported) return;
        reported = true;
        var t = typeof(WorkGiver_DoBill);
        foreach (var name in new[] { "TryFindBestBillIngredients", "TryFindBestIngredientsHelper" })
        {
            var m = AccessTools.Method(t, name);
            var info = m == null ? null : Harmony.GetPatchInfo(m);
            if (info == null) continue;
            foreach (var p in info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers))
                if (!p.owner.StartsWith("gabri.bigmappathing")) StepAsideReason = $"{name} is patched by {p.owner}";
        }
        if (StepAsideReason.Length > 0) Log.Message($"[BigMapPathing] Bill search: {StepAsideReason}; the bill speedups stay on and check themselves against the game's search.");
    }

    public static bool Find_Prefix(Bill bill, Pawn pawn, Thing billGiver, List<ThingCount> chosen, List<IngredientCount> missingIngredients, ref bool __result, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (!bypass && S.profileWorkGivers) { slowWatch = true; usableCalls = usableYes = 0; slowStart = System.Diagnostics.Stopwatch.GetTimestamp(); }
        path = "game: our own check";
        if (bypass || bill == null || pawn?.Map == null || billGiver == null || FloatMenuMakerMap.makingFor == pawn) { path = bypass ? "game: our own check" : "game: right-click menu"; return Game(); } // right-click menu: the game's search names what's missing
        if (!Eligible(bill, billGiver) || bill.recipe?.ingredients == null || bill.recipe.ingredients.Count == 0) { path = "game: not handled (medical, pawn or autonomous bench)"; return Game(); }
        if (!S.billFastFail && !S.billStorageFirst && !S.billListSearch) { path = "game: bill speed-ups off"; return Game(); }
        if (!BigMapPathing.SelfChecks.Bills.Active) { path = "game: self-check turned the speed-ups off"; return Game(); }
        ReportOtherPatches();
        if (!ReferenceEquals(game, Current.Game)) { lastOutside.Clear(); game = Current.Game; } // bugcheck: ok R6 cleared only when a different game is loaded
        try
        {
            // 2. fail fast: not enough exists anywhere
            if (S.billFastFail && FailFastBroken.Length == 0 && !Exists(bill, pawn, billGiver, storageOnly: false))
            {
                // v0.57 self-check: every 50th fail-fast (and paranoid samples) also runs the game's search; if the game
                // finds what this count missed, the fail-fast check turns itself off for the session.
                if ((++selfCheck % 50 == 0 || Verify.Sample()) && CheckAgainstGame(bill, pawn, billGiver, chosen, missingIngredients)) { __result = true; return false; }
                MapQuickFails++;
                path = "fail-fast (not enough exists)";
                return Fail(bill, chosen, ref __result, nothingThere: true);
            }
            if (S.billFastFail) existsYes = bill; // for the "why nothing" report below
            // 4. storage first
            if (S.billStorageFirst)
            {
                Searches++;
                if (Exists(bill, pawn, billGiver, storageOnly: true))
                {
                    restrict = true;
                    bool found;
                    try { found = Search(bill, pawn, billGiver, chosen, missingIngredients); }
                    finally { restrict = false; }
                    if (found) { path = "storage first: found"; __result = true; return false; }
                }
                else QuickFails++;
                int now = Find.TickManager.TicksGame;
                // v1.0.2 review: not within the same tick. The work search asks each bench twice in one tick (first
                // "is there a job?", then "give me the job"); waiting on the second ask turned a found job into none
                // ("WorkGiver_DoBill provided target TableButcher but yielded no actual job": corpses lie outside storage)
                if (lastOutside.TryGetValue(bill, out int last) && now > last && now - last < OutsideInterval) // bugcheck: ok R2 now > last handled
                {
                    OutsideWaits++;
                    path = "storage first: waiting before the next outside search";
                    return Fail(bill, chosen, ref __result, nothingThere: false);
                }
                lastOutside[bill] = now;
                if (lastOutside.Count > 256 && (now & 255) == 0) ForgetMap(null!); // v1.0.23 (audit C1-7): drop deleted bills now and then
                OutsideSearches++;
            }
            // 3. the outside (or whole-map) search from a list
            if (S.billListSearch)
            {
                int r = ListSearch(bill, pawn, billGiver, chosen, missingIngredients);
                if (r == Found) { path = "list search: found"; __result = true; return false; }
                if (r == None && NoneIsFinal(bill, pawn, billGiver, chosen, missingIngredients)) { ListNone++; path = "list search: nothing usable"; return Fail(bill, chosen, ref __result, nothingThere: lastNoCandidates); }
                path = r == None ? "game: list search 'none' being checked or not trusted" : "game: list search unavailable";
            }
            else path = "game: list search off";
            return Game(); // the game's own search
        }
        catch (Exception e)
        {
            restrict = false; seen.Clear(); inner.Clear();
            Log.ErrorOnce($"[BigMapPathing] Bill search speedup failed, using the game's search: {e.Message}", 77140470);
            path = "game: error";
            return Game();
        }
    }

    // ---------------- v0.65: why did the search find nothing? (work giver profiler on) ----------------
    // When usable-looking ingredients exist on the map but the game's search still found none, the log says why
    // for each kind of bill (at most once a minute): forbidden, fogged, outside the colonist's allowed area,
    // reserved, unreachable (first 25 checked), or something else (rot, ingredient rules, other mods' rules).
    private static Bill? existsYes;
    // v0.79.1: which way each bill search went (shown in the slow-search log and counted on the Tools tab)
    private static string path = "";
    public static readonly Dictionary<string, long> GamePaths = new(); // bugcheck: ok R1 a handful of fixed reasons
    private static bool Game() { GamePaths[path] = GamePaths.TryGetValue(path, out long n) ? n + 1 : 1; return true; }
    public static string GamePathSummary() => GamePaths.Count == 0 ? "never" : string.Join(", ", GamePaths.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key.Substring(6)} {kv.Value:N0}"));
    private static readonly Dictionary<RecipeDef, float> lastWhy = new(); // bugcheck: ok R1 one entry per recipe

    // v0.66.1: slow searches (work giver profiler on): how long, how many things the game looked at, how far the
    // chosen ingredient was. At most once a minute per kind of bill, only for searches of 10 ms or more.
    private static bool slowWatch;
    private static int usableCalls, usableYes;
    private static long slowStart;
    private static readonly Dictionary<RecipeDef, float> lastSlow = new(); // bugcheck: ok R1 one entry per recipe

    public static void Find_Postfix(Bill bill, Pawn pawn, Thing billGiver, bool __result, List<ThingCount> chosen)
    {
        if (bypass) return;
        if (slowWatch)
        {
            slowWatch = false;
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - slowStart) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            float nowR = UnityEngine.Time.realtimeSinceStartup;
            if (ms >= 10.0 && bill?.recipe != null && pawn != null && billGiver != null
                && !(lastSlow.TryGetValue(bill.recipe, out float ls) && nowR - ls < 60f && nowR >= ls)) // bugcheck: ok R2 real-time clock, a smaller value is handled
            {
                lastSlow[bill.recipe] = nowR;
                string dist = "";
                if (__result && chosen != null && chosen.Count > 0)
                    dist = ", nearest chosen ingredient " + chosen.Where(c => c.Thing != null && c.Thing.Spawned).Select(c => (c.Thing.Position - billGiver.Position).LengthHorizontal).DefaultIfEmpty(-1f).Min().ToString("0") + " cells from the workbench";
                int matching = 0;
                foreach (var ing in bill.recipe.ingredients)
                    foreach (ThingDef d in ing.filter.AllowedThingDefs)
                        if (bill.IsFixedOrAllowedIngredient(d)) matching += pawn.Map.listerThings.ThingsOfDef(d).Count;
                Log.Message($"[BigMapPathing] Slow bill search: \"{bill.LabelCap}\" ({pawn.LabelShort}) took {ms:0.0} ms, {(__result ? "found ingredients" : "found nothing")} (path: {path}); "
                    + $"the game checked {usableCalls} things ({usableYes} usable) out of {matching} of the allowed kinds on the map{dist}; search radius {bill.ingredientSearchRadius:0}.");
            }
        }
        bool mine = ReferenceEquals(existsYes, bill);
        existsYes = null;
        if (!mine || __result || !S.profileWorkGivers || bill?.recipe == null || pawn?.Map == null || billGiver == null) return;
        float now = UnityEngine.Time.realtimeSinceStartup;
        if (lastWhy.TryGetValue(bill.recipe, out float last) && now - last < 60f && now >= last) return; // bugcheck: ok R2 real-time clock, a smaller value is handled
        lastWhy[bill.recipe] = now;
        try { Why(bill, pawn, billGiver); }
        catch (Exception e) { Log.Warning($"[BigMapPathing] Bill report failed: {e.Message}"); }
    }

    private static void Why(Bill bill, Pawn pawn, Thing billGiver)
    {
        Map map = pawn.Map;
        float r = bill.ingredientSearchRadius, r2 = r * r;
        bool limited = r < 999f;
        IntVec3 at = billGiver.Position;
        int total = 0, held = 0, forbidden = 0, fogged = 0, area = 0, reserved = 0, unreachable = 0, reachChecked = 0, other = 0, far = 0;
        var areaRestr = pawn.playerSettings?.EffectiveAreaRestrictionInPawnCurrentMap;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        seen.Clear();
        foreach (var ing in bill.recipe.ingredients)
            foreach (ThingDef d in ing.filter.AllowedThingDefs)
            {
                if (!bill.IsFixedOrAllowedIngredient(d)) continue;
                foreach (Thing t in map.listerThings.ThingsOfDef(d))
                {
                    if (!seen.Add(t) || !bill.IsFixedOrAllowedIngredient(t) || !ing.filter.Allows(t)) continue;
                    total++;
                    if (total > 400) continue;
                    if (!t.Spawned) { held++; continue; }
                    if (limited && (t.Position - at).LengthHorizontalSquared > r2) { far++; continue; }
                    if (t.IsForbidden(pawn)) { forbidden++; continue; }
                    if (t.Position.Fogged(map)) { fogged++; continue; }
                    if (areaRestr != null && !areaRestr[t.Position]) { area++; continue; }
                    if (!pawn.CanReserve(t)) { reserved++; continue; }
                    if (reachChecked < 25)
                    {
                        reachChecked++;
                        if (!pawn.CanReach(t, Verse.AI.PathEndMode.ClosestTouch, Danger.Some)) { unreachable++; continue; }
                    }
                    other++;
                }
            }
        seen.Clear();
        Log.Message($"[BigMapPathing] Bill search found nothing for \"{bill.LabelCap}\" ({pawn.LabelShort}): {total} matching things on the map"
            + (total > 400 ? " (first 400 looked at)" : "") + $": forbidden {forbidden}, fogged {fogged}, outside allowed area {area}, reserved {reserved}, "
            + $"unreachable {unreachable} of {reachChecked} checked, outside the bill's radius {far}, held in something {held}, other reasons {other}. ({sw.ElapsedMilliseconds} ms)");
    }

    private static bool Fail(Bill bill, List<ThingCount> chosen, ref bool __result, bool nothingThere)
    {
        existsYes = null; // our own decision, not the game's search: nothing to report
        chosen.Clear();
        if (nothingThere) BillWake.NoteNothingThere(bill);
        __result = false;
        return false;
    }

    // A search in the current mode: from a list if that's on (falling back to the game's), else the game's own.
    private static bool Search(Bill bill, Pawn pawn, Thing billGiver, List<ThingCount> chosen, List<IngredientCount> missing)
    {
        if (S.billListSearch)
        {
            int r = ListSearch(bill, pawn, billGiver, chosen, missing);
            if (r == Found) return true;
            if (r == None && NoneIsFinal(bill, pawn, billGiver, chosen, missing)) { ListNone++; chosen.Clear(); return false; } // storage-first step: usable() only accepts stored things here, so this is "nothing usable in storage", as the game's storage search would say
        }
        return CallGame(bill, pawn, billGiver, chosen, missing);
    }

    // v0.76 "list search: none" is final. The list search looks at every thing of an allowed kind on the map (and in haul
    // sources), keeps the ones the game's search could use (usable for the bill, in range, not forbidden, reservable,
    // reachable) and tries the game's own picking on all of them. If even that finds no set, the game's search, which
    // can only pick from those same things, finds none either; it used to run anyway (~17 ms, ~36,000 items checked on
    // a 1000x1000 map) just to confirm. Every 50th time (and on paranoid samples) the game's search still runs and must
    // agree; if it ever finds something, "none" is no longer trusted this session.
    public const int Found = 1, None = 0, Unknown = -1;
    public static long ListNone, ListNoneChecks;
    public static string ListNoneBroken = "";
    private static int noneCheck;
    private static bool lastNoCandidates;

    private static bool NoneIsFinal(Bill bill, Pawn pawn, Thing billGiver, List<ThingCount> chosen, List<IngredientCount> missing)
    {
        if (ListNoneBroken.Length > 0) return false;
        if (++noneCheck % 50 != 0 && !Verify.Sample()) return true;
        ListNoneChecks++;
        bool found;
        try { found = CallGame(bill, pawn, billGiver, chosen, missing); }
        catch { return false; }
        if (!found) { Verify.Ok("bill list search: none"); chosen.Clear(); return true; }
        string what = chosen.Count > 0 && chosen[0].Thing != null ? chosen[0].Thing.ToString() : "?";
        ListNoneBroken = $"{bill.LabelCap}: the game found {what}";
        Verify.Bad("bill list search: none", $"{bill.LabelCap} at {billGiver}: list search found no set, the game found {what}");
        Log.Warning($"[BigMapPathing] Bill list search said \"nothing usable\" for {bill.LabelCap} but the game found {what}; it won't be trusted for the rest of this session. Please report it.");
        chosen.Clear();
        return false; // the caller lets the game search (once more; cheap compared with being wrong)
    }

    private static bool CallGame(Bill bill, Pawn pawn, Thing billGiver, List<ThingCount> chosen, List<IngredientCount> missing)
    {
        if (findMethod == null) return false;
        bool was = bypass;
        string outer = path; // the nested call tags itself; keep the caller's route for its own log line
        bypass = true;
        try { return (bool)findMethod.Invoke(null, new object[] { bill, pawn, billGiver, chosen, missing })!; }
        finally { bypass = was; path = outer; }
    }

    // ---------------- counting (fail fast, storage check) ----------------
    // Adds up what could be used, ignoring forbidden, reserved and unreachable for the whole-map count (so it can only
    // be too high); the storage count also skips forbidden items, like v0.42.
    // v0.77.3: the kinds of thing any ingredient of this bill can be. Checked first for every item in storage, haul
    // sources and containers (a set lookup) before the full "usable for this bill" checks; a filter only ever accepts a
    // thing whose kind (of the thing inside, for a packed-up building) it allows, so nothing usable is skipped.
    private static readonly HashSet<ThingDef> allowedKinds = new();
    private static void FillKinds(Bill bill)
    {
        allowedKinds.Clear();
        foreach (var ing in bill.recipe.ingredients)
            foreach (ThingDef d in ing.filter.AllowedThingDefs)
                if (bill.IsFixedOrAllowedIngredient(d)) allowedKinds.Add(d);
    }
    private static bool Kind(Thing t) => allowedKinds.Contains(t.GetInnerIfMinified().def);
    private static bool AnyMinifiable() { foreach (var d in allowedKinds) if (d.Minifiable) return true; return false; }

    /// <summary>v1.0.25 (audit C1-2, C1-19): what an ingredient needs before it counts as covered. The game counts in
    /// whole units and subtracts with a tolerance (0.0001 when mixing, 0.001 otherwise), so a supply that exactly
    /// covers the recipe can add up to a hair under the base count in floats: 0.001 is left for that (it can only
    /// make the check say "maybe" more often). Recipes that take whole stacks accept any allowed stack.</summary>
    private static float Need(IngredientCount ing, bool takeWhole) => takeWhole ? float.Epsilon : Math.Max(ing.GetBaseCount() - 0.001f, 1e-6f);

    // v1.0.55 (own audit): one colonist's work search asks bill after bill in the same tick, and each failing bill walked
    // every container in the colony again (~3 ms per bill, whatever the recipe; 22 Dec bills.csv). The list of held things
    // is now made once per map and tick, and again if anything went into a container or the colony's buildings changed.
    // Stack sizes are read live; a thing taken out meanwhile can only make the count too high ("maybe"), as before.
    private sealed class Held { public int tick = -1, added, buildings; public readonly List<Thing> things = new(); }
    private static readonly Dictionary<Map, Held> held = new(); // bugcheck: ok R1 keyed by the map object; ForgetMap and GameReset empty it
    public static long HeldWalks, HeldReused;

    private static List<Thing> HeldInBuildings(Map m)
    {
        var buildings = m.listerBuildings.allBuildingsColonist;
        int tick = Find.TickManager.TicksGame, added = HeldPawnsCache.ItemsAdded;
        if (!held.TryGetValue(m, out var h)) held[m] = h = new Held();
        if (HeldPawnsCache.CountsAdded && h.tick == tick && h.added == added && h.buildings == buildings.Count) { HeldReused++; return h.things; }
        HeldWalks++;
        h.tick = -1; // stays unusable if a container's own code throws half-way
        h.things.Clear();
        for (int i = 0; i < buildings.Count; i++)
        {
            if (!(buildings[i] is IThingHolder holder)) continue;
            inner.Clear();
            ThingOwnerUtility.GetAllThingsRecursively(holder, inner, allowUnreal: false);
            for (int k = 0; k < inner.Count; k++) if (inner[k] != null && inner[k] != buildings[i]) h.things.Add(inner[k]);
            inner.Clear();
        }
        h.tick = tick; h.added = added; h.buildings = buildings.Count;
        return h.things;
    }

    private static bool Exists(Bill bill, Pawn pawn, Thing billGiver, bool storageOnly)
    {
        FillKinds(bill);
        if (!storageOnly) MapChecks++;
        var ings = bill.recipe.ingredients;
        Map map = pawn.Map;
        float r = bill.ingredientSearchRadius + 3f, r2 = r * r; // a little extra: the count must never be too low
        // v0.94.5 Compatibility tab (both only widen the count, so the check can only say "maybe" more often):
        // the radius is left out where a mod measures it its own way, and every map counts where a mod lets bills use
        // ingredients on other maps
        bool ignoreRadius = !storageOnly && S.compatBillsIgnoreRadius, allMaps = !storageOnly && S.compatBillsAllMaps;
        bool limited = bill.ingredientSearchRadius < 999f && !ignoreRadius;
        IntVec3 at = billGiver.Position;
        var getter = bill.recipe.IngredientValueGetter;
        have.Clear();
        for (int i = 0; i < ings.Count; i++) have[ings[i]] = 0f;
        int satisfied = 0;
        bool takeWhole = bill.recipe.ignoreIngredientCountTakeEntireStacks;
        void Count(Thing t)
        {
            if (satisfied >= ings.Count || !Kind(t)) return;
            if (limited && (!allMaps || ReferenceEquals(t.MapHeld, map)) && (t.PositionHeld - at).LengthHorizontalSquared >= r2) return;
            if (!bill.IsFixedOrAllowedIngredient(t)) return;
            bool forbiddenChecked = !storageOnly;
            for (int i = 0; i < ings.Count; i++)
            {
                var ing = ings[i];
                float need = Need(ing, takeWhole);
                if (have[ing] >= need || !ing.filter.Allows(t)) continue;
                if (!forbiddenChecked) { if (t.IsForbidden(pawn)) return; forbiddenChecked = true; }
                float v = have[ing] + t.stackCount * getter.ValuePerUnitOf(t.def);
                have[ing] = v;
                if (v >= need) satisfied++;
            }
        }
        seen.Clear();
        var maps = allMaps ? Find.Maps : null;
        int mapCount = maps?.Count ?? 1;
        for (int mi = 0; mi < mapCount && satisfied < ings.Count; mi++)
        {
            Map m = maps != null ? maps[mi] : map;
            if (storageOnly)
            {
                var groups = m.haulDestinationManager.AllGroupsListForReading;
                for (int g = 0; g < groups.Count && satisfied < ings.Count; g++)
                    foreach (Thing t in groups[g].HeldThings) { Count(t); if (satisfied >= ings.Count) break; }
            }
            else
            {
                for (int i = 0; i < ings.Count && satisfied < ings.Count; i++)
                    foreach (ThingDef d in ings[i].filter.AllowedThingDefs)
                    {
                        if (!bill.IsFixedOrAllowedIngredient(d)) continue;
                        var list = m.listerThings.ThingsOfDef(d);
                        for (int k = 0; k < list.Count && satisfied < ings.Count; k++) if (seen.Add(list[k])) Count(list[k]);
                        if (satisfied >= ings.Count) break;
                    }
                // v1.0.25 (audit C1-3): packed-up (minified) items are listed under MinifiedThing, never under the inner
                // kind; the game's search finds them (its filters judge the thing inside), so count them too
                if (AnyMinifiable() && satisfied < ings.Count)
                {
                    var minis = m.listerThings.ThingsOfDef(ThingDefOf.MinifiedThing);
                    for (int k = 0; k < minis.Count && satisfied < ings.Count; k++) if (seen.Add(minis[k])) Count(minis[k]);
                }
            }
            var sources = m.haulDestinationManager.AllHaulSourcesListForReading;
            for (int i = 0; i < sources.Count && satisfied < ings.Count; i++)
            {
                if (!sources[i].HaulSourceEnabled) continue;
                inner.Clear();
                ThingOwnerUtility.GetAllThingsRecursively(sources[i], inner);
                foreach (Thing t in inner) if (Kind(t) && seen.Add(t)) Count(t);
                inner.Clear();
            }
            if (!storageOnly && satisfied < ings.Count)
            {
                // v0.57: everything held inside colony buildings (mod storage, hoppers, containers...): counting more can
                // only make this check say "maybe" more often, never fail a bill the game could do.
                var things = HeldInBuildings(m);
                for (int i = 0; i < things.Count && satisfied < ings.Count; i++) if (Kind(things[i]) && seen.Add(things[i])) Count(things[i]);
            }
        }
        seen.Clear();
        return satisfied >= ings.Count;
    }

    // ---------------- 3. search from a list ----------------
    private static readonly List<Thing> cands = new();
    private static readonly List<Thing> pick = new();
    private static readonly List<float> dist = new();

    private static int ListSearch(Bill bill, Pawn pawn, Thing billGiver, List<ThingCount> chosen, List<IngredientCount> missing)
    {
        lastNoCandidates = false;
        if (usable == null || rootCell == null || inSet == null) return Unknown;
        // v0.94.5 Compatibility tab: this list only knows straight-line distance on the colonist's own map
        if ((S.compatBillsIgnoreRadius && bill.ingredientSearchRadius < 999f) || (S.compatBillsAllMaps && Find.Maps.Count > 1)) return Unknown;
        FillKinds(bill);
        Map map = pawn.Map;
        var ings = bill.recipe.ingredients;
        float radiusSq = bill.ingredientSearchRadius * bill.ingredientSearchRadius;
        IntVec3 giverPos = billGiver.Position;
        IntVec3 root = rootCell(billGiver, pawn);
        var tp = TraverseParms.For(pawn);
        // the game's own per-item rules (its base check): spawned, usable, in radius, not forbidden, reservable
        // v1.0.25 (audit C1-4): things of a usable kind in range, before the per-pawn tests (forbidden, reserved, area):
        // only when there are none at all is the bill's "nothing there" true (forbidden or reserved stay vanilla's retry)
        int kindHits = 0;
        bool Valid(Thing t)
        {
            if (!t.Spawned || !usable(t, bill) || (t.Position - giverPos).LengthHorizontalSquared >= radiusSq) return false;
            kindHits++;
            return !t.IsForbidden(pawn) && pawn.CanReserve(t, 1, -1, null, false);
        }
        cands.Clear(); seen.Clear();
        for (int i = 0; i < ings.Count; i++)
            foreach (ThingDef d in ings[i].filter.AllowedThingDefs)
            {
                if (!bill.IsFixedOrAllowedIngredient(d)) continue;
                var list = map.listerThings.ThingsOfDef(d);
                for (int k = 0; k < list.Count; k++) { Thing t = list[k]; if (seen.Add(t) && Valid(t)) cands.Add(t); }
            }
        if (AnyMinifiable()) // v1.0.25 (audit C1-3): packed-up items, listed under MinifiedThing
        {
            var minis = map.listerThings.ThingsOfDef(ThingDefOf.MinifiedThing);
            for (int k = 0; k < minis.Count; k++) { Thing t = minis[k]; if (Kind(t) && seen.Add(t) && Valid(t)) cands.Add(t); }
        }
        // haul sources (bookcases...): the game takes their contents first, by the same rules
        var extra = new List<Thing>();
        var sources = map.haulDestinationManager.AllHaulSourcesListForReading;
        for (int i = 0; i < sources.Count; i++)
        {
            var src = sources[i];
            if (!src.HaulSourceEnabled || !(src is Thing st) || !st.Spawned || !st.Position.InHorDistOf(giverPos, bill.ingredientSearchRadius) || st.IsForbidden(pawn)) continue;
            inner.Clear();
            ThingOwnerUtility.GetAllThingsRecursively(src, inner);
            foreach (Thing t in inner) if (Kind(t) && seen.Add(t) && !t.IsForbidden(pawn) && pawn.CanReserve(t, 1, -1, null, false) && usable(t, bill)) extra.Add(t);
            inner.Clear();
        }
        seen.Clear();
        if (cands.Count == 0 && extra.Count == 0) { cands.Clear(); lastNoCandidates = kindHits == 0; return None; }
        // nearest first, then take reachable ones until the recipe could be covered, and let the game choose from them
        dist.Clear();
        foreach (Thing t in cands) dist.Add((t.Position - root).LengthHorizontalSquared);
        var order = new int[cands.Count];
        for (int i = 0; i < order.Length; i++) order[i] = i;
        Array.Sort(order, (a, b) => dist[a].CompareTo(dist[b]));
        pick.Clear();
        pick.AddRange(extra);
        var getter = bill.recipe.IngredientValueGetter;
        have.Clear();
        for (int i = 0; i < ings.Count; i++) have[ings[i]] = 0f;
        int satisfied = 0;
        bool takeWhole = bill.recipe.ignoreIngredientCountTakeEntireStacks;
        void Add(Thing t)
        {
            for (int i = 0; i < ings.Count; i++)
            {
                var ing = ings[i];
                float need = Need(ing, takeWhole);
                if (have[ing] >= need || !ing.filter.Allows(t)) continue;
                float v = have[ing] + t.stackCount * getter.ValuePerUnitOf(t.def);
                have[ing] = v;
                if (v >= need) satisfied++;
            }
        }
        foreach (Thing t in extra) Add(t);
        bool tried = false;
        int triedWith = -1;
        for (int n = 0; n < order.Length; n++)
        {
            Thing t = cands[order[n]];
            if (!map.reachability.CanReach(root, t, PathEndMode.ClosestTouch, tp)) continue;
            pick.Add(t);
            Add(t);
            // enough on paper: ask the game's chooser (it handles mixing rules); if it can't, keep adding a few more
            if (satisfied >= ings.Count && (!tried || pick.Count % 8 == 0))
            {
                tried = true;
                triedWith = pick.Count;
                chosen.Clear(); missing?.Clear();
                if (inSet(pick, bill, chosen, root, false, missing)) { ListHits++; cands.Clear(); pick.Clear(); return Found; }
            }
        }
        // the last tries above were with every 8th addition; one more with everything usable, so "none" means none
        if (satisfied >= ings.Count && triedWith != pick.Count)
        {
            chosen.Clear(); missing?.Clear();
            if (inSet(pick, bill, chosen, root, false, missing)) { ListHits++; cands.Clear(); pick.Clear(); return Found; }
        }
        cands.Clear(); pick.Clear(); chosen.Clear();
        ListFallbacks++;
        return None; // every usable thing was looked at (counted generously): the game's search can't do better
    }

    private static int selfCheck;
    public static long SelfChecks;
    public static string FailFastBroken = "";

    // The game's own search behind a fail-fast decision. True: the game found ingredients our count missed (its
    // choice is used, and the fail-fast check switches itself off for the rest of the session).
    private static bool CheckAgainstGame(Bill bill, Pawn pawn, Thing billGiver, List<ThingCount> chosen, List<IngredientCount> missing)
    {
        try
        {
            SelfChecks++;
            bool found = CallGame(bill, pawn, billGiver, chosen, missing);
            if (!found) { Verify.Ok("bill fail-fast"); return false; }
            MapMismatches++;
            string what = chosen.Count > 0 && chosen[0].Thing != null ? $"{chosen[0].Thing} ({(chosen[0].Thing.Spawned ? "on the map" : "held by " + chosen[0].Thing.ParentHolder)})" : "?";
            FailFastBroken = $"{bill.LabelCap}: the game found {what}";
            Verify.Bad("bill fail-fast", $"{bill.LabelCap} at {billGiver}: counted too few, but the game found {what}");
            Log.Warning($"[BigMapPathing] Bill fail-fast counted too few for {bill.LabelCap} (the game found {what}); it is off for the rest of this session. Please report which mod holds that item.");
            return true;
        }
        catch { return false; }
    }
}
