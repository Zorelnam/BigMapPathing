using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace BigMapPathing;

/// <summary>
/// v0.89: starving wild animals' whole-map food search.
///
/// The game's "LeaveIfStarving" behaviour (wild animals) gives a starving animal "one last chance to find some food"
/// with a whole-map search before it walks off the map (JobGiver_GetFood with forceScanWholeMap). On a 1000x1000 map
/// that search checks ~390,000 food sources, mostly plants, each with a reachability check and the food checks:
/// 160-470 ms (2026-12-08, snow). Finding nothing, the animal walks to the edge and searches again whenever it
/// rethinks on the way.
///
/// 1. Exact (on): in that search only, a food source that can't be eaten right now (Thing.IngestibleNow false:
///    plants under snow, leafless, too young, burning...) is rejected before the reachability check. The game's
///    food check requires IngestibleNow for every food source except nutrient paste dispensers, so the same things
///    pass and the same one is picked. Corpses, dispensers and thing types that override IngestibleNow outside the
///    game's own code always go to the game's check. Stands aside if another mod patches IngestibleNow.
///    Self-check: now and then the game's search runs alone and every thing rejected early is confirmed rejected.
/// 2. Trim (off; Balanced/Maximum): a starving wild animal whose whole-map search found nothing doesn't repeat the
///    whole-map part for a while (default one in-game hour); its nearby search (30 regions) still runs every time.
///    It keeps heading for the map edge as the game intends. Not exact: food that appears meanwhile farther away is
///    seen later.
/// 3. Exact (on, v0.92): the game's whole-map step checks "can I walk there" first and only then the food check,
///    whose first conditions depend only on the kind of food: preferability within the search's range, the eater
///    will eat that def (FoodUtility.WillEat(ThingDef), the first step of WillEat(Thing)), and it gives nutrition.
///    Those are asked first, once per def per search, with the game's own methods; a def that fails is turned down
///    before the walk check. Dispensers (checked as paste meals) are left to the game. When another mod patches
///    WillEat(Thing) (it could accept what WillEat(ThingDef) refuses), WillEat(Thing) itself is called per food source
///    instead (v0.92.1; v0.92.0 stood aside: VRE Androids and a goblin mod patch it). Self-check like the edible-now one.
/// </summary>
public static class StarvingFoodScan
{
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    public static long Scans, Prechecked, Rejected, MemoSkips;
    public static bool Aside;
    public static readonly Guard Guard = MakeGuard();

    private static Guard MakeGuard()
    {
        var g = Guard.Add("Starving animals' food search: edible-now check first");
        g.StatusText = () => !S.fastStarvingScan ? "off in settings" : Aside ? "off: another mod patches IngestibleNow"
            : !g.Active ? "turned itself off: " + g.Tripped : S.selfChecks ? $"on, {g.Checks} self-checks passed" : "on (self-checks off)";
        return g;
    }

    // context of the current food search (main thread only)
    private static Pawn? ctx;
    private static bool skipGlobal;
    private static readonly Dictionary<int, int> emptyAt = new(); // bugcheck: ok R1 ints only, cleared when the game changes
    private static Game? memoGame;

    private static readonly Dictionary<Type, bool> plainType = new();

    // v0.92: diet check first
    public static long DietRejected;
    public static bool DietAside;
    public static readonly Guard DietGuard = MakeDietGuard();
    private static Guard MakeDietGuard()
    {
        var g = Guard.Add("Starving animals' food search: diet check first");
        g.StatusText = () => !S.fastStarvingDiet ? "off in settings" : DietAside ? "off: the game's WillEat wasn't found" : !g.Active ? "turned itself off: " + g.Tripped
            : (willEatPatched ? "on (per food source: other mods patch WillEat)" : "on") + (S.selfChecks ? $", {g.Checks} self-checks passed" : " (self-checks off)");
        return g;
    }
    private static bool ctxVenerated;
    private static FoodPreferability ctxMinPref, ctxMaxPref;
    private static bool willEatPatched;
    private static Pawn? dietPawn;
    private static int dietTick = -1;
    private static FoodPreferability dietMin, dietMax;
    private static bool dietVen;
    private static readonly Dictionary<ThingDef, bool> dietRejects = new(); // bugcheck: ok R8 defs only, emptied per search and on game change

    public static void Apply(Harmony h)
    {
        var best = AccessTools.Method(typeof(FoodUtility), nameof(FoodUtility.BestFoodSourceOnMap));
        var global = AccessTools.Method(typeof(GenClosest), nameof(GenClosest.ClosestThing_Global));
        if (best == null || global == null) { Aside = true; return; }
        h.Patch(best, prefix: new HarmonyMethod(typeof(StarvingFoodScan), nameof(Best_Prefix)) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(StarvingFoodScan), nameof(Best_Finalizer)) { priority = Priority.Last });
        h.Patch(global, prefix: new HarmonyMethod(typeof(StarvingFoodScan), nameof(Global_Prefix)) { priority = Priority.Last },
            finalizer: new HarmonyMethod(typeof(StarvingFoodScan), nameof(Global_Finalizer)) { priority = Priority.First });
        LongEventHandler.ExecuteWhenFinished(CheckOthers);
        LateChecks.Add("starving animals' food search", CheckOthers);
    }

    // another mod changing what "edible now" means could make our early check differ from its version (run at load and at game start)
    private static void CheckOthers()
    {
        var others = new[] { AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.IngestibleNow)), AccessTools.PropertyGetter(typeof(Plant), nameof(Plant.IngestibleNow)) }
            .Where(m => m != null).Select(Harmony.GetPatchInfo).Where(i => i != null)
            .SelectMany(i => i!.Owners).Where(o => !o.StartsWith("gabri.bigmappathing")).Distinct().ToList();
        if (others.Count > 0 && !Aside)
        {
            Aside = true;
            Log.Message("[BigMapPathing] Starving animals' food search: edible-now check stands aside (IngestibleNow patched by " + string.Join(", ", others) + ")");
        }
        var willEat = AccessTools.Method(typeof(FoodUtility), nameof(FoodUtility.WillEat), new[] { typeof(Pawn), typeof(Thing), typeof(Pawn), typeof(bool), typeof(bool) });
        var weOwners = willEat == null ? null : Harmony.GetPatchInfo(willEat)?.Owners.Where(o => !o.StartsWith("gabri.bigmappathing")).Distinct().ToList();
        if (willEat == null && !DietAside)
        {
            DietAside = true;
            Log.Message("[BigMapPathing] Starving animals' food search: diet check off (the game's WillEat(Pawn, Thing, ...) not found)");
        }
        else if (willEat != null && weOwners?.Count > 0 && !willEatPatched)
        {
            willEatPatched = true;
            Log.Message("[BigMapPathing] Starving animals' food search: diet check asks WillEat per food source (patched by " + string.Join(", ", weOwners!) + ")");
        }
    }

    public struct Ctx { public Pawn? prev; public bool prevSkip, mine, skipped, prevVen; public FoodPreferability prevMin, prevMax; }

    public static void Best_Prefix(Pawn getter, Pawn eater, bool forceScanWholeMap, FoodPreferability maxPref, FoodPreferability minPrefOverride, bool allowVenerated, out Ctx __state)
    {
        __state = new Ctx { prev = ctx, prevSkip = skipGlobal, prevVen = ctxVenerated, prevMin = ctxMinPref, prevMax = ctxMaxPref };
        ctx = null; skipGlobal = false;
        if (!forceScanWholeMap || getter == null || getter != eater || !UnityData.IsInMainThread) return;
        try { if (getter.RaceProps.Humanlike) return; } catch { return; }
        if (!(S.fastStarvingScan || S.starvingScanMemo || S.fastStarvingNearest || S.fastStarvingDiet)) return;
        ctx = getter; __state.mine = true;
        // the game's own minPref for a non-humanlike eater (BestFoodSourceOnMap): NeverForNutrition unless overridden
        ctxVenerated = allowVenerated; ctxMaxPref = maxPref;
        ctxMinPref = minPrefOverride == FoodPreferability.Undefined ? FoodPreferability.NeverForNutrition : minPrefOverride;
        if (Current.Game != memoGame) { emptyAt.Clear(); fromMate.Clear(); foundNear.Clear(); dietRejects.Clear(); dietPawn = null; memoGame = Current.Game; } // bugcheck: ok R6 cleared only when the game changes
        if (S.starvingScanMemo && getter.Faction == null)
        {
            int now = Find.TickManager.TicksGame;
            if (emptyAt.TryGetValue(getter.thingIDNumber, out int at) && (uint)(now - at) < (uint)Math.Max(1, S.starvingScanMemoTicks)) // bugcheck: ok R1 cleared on game change
            {
                skipGlobal = __state.skipped = true;
                if (fromMate.Contains(getter.thingIDNumber)) MateSkips++; // bugcheck: ok R1 cleared on game change
            }
        }
        Scans++;
    }

    public static Exception? Best_Finalizer(Thing? __result, Pawn getter, Ctx __state, Exception? __exception)
    {
        try
        {
            if (__state.mine && __exception == null && S.starvingScanMemo && getter != null && getter.Faction == null && Current.Game == memoGame)
            {
                if (__result != null) emptyAt.Remove(getter.thingIDNumber); // bugcheck: ok R1 cleared on game change
                else if (!__state.skipped)
                {
                    int now = Find.TickManager.TicksGame;
                    emptyAt[getter.thingIDNumber] = now; // bugcheck: ok R1 cleared on game change
                    fromMate.Remove(getter.thingIDNumber); // bugcheck: ok R1 cleared on game change
                    if (S.starvingScanShareHerd) ShareWithMates(getter, now);
                    if (emptyAt.Count > 4096) Prune();
                }
            }
        }
        catch { }
        ctx = __state.prev; skipGlobal = __state.prevSkip;
        ctxVenerated = __state.prevVen; ctxMinPref = __state.prevMin; ctxMaxPref = __state.prevMax;
        return __exception;
    }

    // v0.90: the empty result is shared with herd-mates of the same species that can walk to where it was found.
    public static long SharedTo, MateSkips;
    private static readonly HashSet<int> fromMate = new(); // bugcheck: ok R1 cleared on game change
    private static void ShareWithMates(Pawn getter, int now)
    {
        var mates = HerdLod.MatesOf(getter, now);
        if (mates == null) return;
        Map map = getter.Map;
        IntVec3 at = getter.Position;
        foreach (Pawn m in mates)
        {
            if (m == getter || m.Destroyed || !m.Spawned || m.Dead || m.Map != map || m.Faction != null || m.def != getter.def) continue;
            if (emptyAt.TryGetValue(m.thingIDNumber, out int had) && had == now) continue; // bugcheck: ok R1 cleared on game change
            try { if (!map.reachability.CanReach(m.Position, at, Verse.AI.PathEndMode.OnCell, TraverseParms.For(m))) continue; } catch { continue; }
            emptyAt[m.thingIDNumber] = now; // bugcheck: ok R1 cleared on game change
            fromMate.Add(m.thingIDNumber);
            SharedTo++;
        }
    }

    private static void Prune()
    {
        int now = Find.TickManager.TicksGame, span = Math.Max(1, S.starvingScanMemoTicks);
        foreach (var k in emptyAt.Where(kv => now - kv.Value >= span || kv.Value > now).Select(kv => kv.Key).ToList()) emptyAt.Remove(k); // bugcheck: ok R2 future entries (kv.Value > now) are pruned too
    }

    // Only acts inside the food search above (ctx set); every other whole-map search is untouched.
    public static bool Global_Prefix(IntVec3 center, IEnumerable searchSet, float maxDistance, Func<Thing, float> priorityGetter, bool lookInHaulSources,
        ref Predicate<Thing> validator, ref Thing? __result, bool __runOriginal, out long __state)
    {
        __state = 0;
        if (!__runOriginal || ctx == null || !UnityData.IsInMainThread) return true;
        // v0.89.1 (review): only the food search's own whole-map list (the map's food sources), never another
        // whole-map search that some other code (e.g. another mod's hook) runs while the food search is going on.
        if (!IsFoodList(searchSet)) return true;
        // v1.0.25: the work (and its lambdas) in a separate method: locals captured by a lambda make the compiler
        // allocate their closure object at the start of the method, i.e. on every ClosestThing_Global call in the game
        return Global_Body(center, searchSet, maxDistance, priorityGetter, lookInHaulSources, ref validator, ref __result, ref __state);
    }

    private static bool Global_Body(IntVec3 center, IEnumerable searchSet, float maxDistance, Func<Thing, float> priorityGetter, bool lookInHaulSources,
        ref Predicate<Thing> validator, ref Thing? __result, ref long __state)
    {
        // review 2026-12-08: the nearest-first self-check state is set and cleared only by the food search's own
        // whole-map step, so another whole-map search run inside its checks can't clear it
        nearChecking = false; nearCheck = null;
        if (skipGlobal) { MemoSkips++; __result = null; return false; }
        __state = System.Diagnostics.Stopwatch.GetTimestamp(); basePre = Prechecked; baseRej = Rejected; baseDiet = DietRejected; baseQuick = QuickPlant;

        // 1. exact: edible-now (v0.89) and diet (v0.92) checks before the expensive ones
        bool preSelfCheck = false;
        bool edible = S.fastStarvingScan && !Aside && Guard.Active;
        bool diet = S.fastStarvingDiet && !DietAside && DietGuard.Active;
        if ((edible || diet) && validator != null)
        {
            var orig = validator;
            if (diet) StartDiet(ctx);
            bool dueE = edible && Guard.Due(), dueD = diet && DietGuard.Due();
            if (dueE || dueD)
            {
                // self-check: the game's search runs as is; anything our early checks would reject must fail the game's check
                validator = t =>
                {
                    bool ok = orig(t);
                    if (ok && edible && Rejects(t)) Guard.Trip($"{t} passed the game's food check but isn't edible now");
                    if (ok && diet && (DietRejects(t) || ThingDietRejects(t))) DietGuard.Trip($"{t} passed the game's food check but its kind of food was turned down");
                    return ok;
                };
                preSelfCheck = true;
            }
            else
                validator = t =>
                {
                    Prechecked++;
                    if (diet && DietRejects(t)) { DietRejected++; return false; }
                    if (edible && Rejects(t)) { Rejected++; return false; }
                    if (diet && ThingDietRejects(t)) { DietRejected++; return false; }
                    return orig(t);
                };
        }
        // 2026-12-11 review: the nearest-first search keeps its candidates in shared arrays; a second one started from
        // inside its food check (only possible through another mod's hook) uses the game's search instead
        if (priorityGetter != null || lookInHaulSources || validator == null || inNearest || !(searchSet is IList<Thing> list)) return true;
        var v = validator;

        // 2. trim: a herd-mate found food a moment ago: look near that spot first (v0.91)
        (IntVec3 cell, int tick) hint = default;
        bool haveHint = S.starvingScanShareFind && !preSelfCheck && !Rewrites.NearestList && foundNear.TryGetValue(ctx.thingIDNumber, out hint); // bugcheck: ok R1 cleared on game change
        if (haveHint && (uint)(Find.TickManager.TicksGame - hint.tick) < (uint)Math.Max(1, S.starvingScanMemoTicks))
        {
            var near = NearestFirst(center, list, maxDistance, v, hint.cell, HintRadius * HintRadius);
            if (near != null) { HintHits++; __result = near; return false; }
            HintMisses++;
        }

        // 3. exact: nearest first, stop at the first food that passes (v0.91)
        // v0.94.4: another mod changes how the game's list search measures distance (True Levels: across levels): leave it the order
        if (!S.fastStarvingNearest || !NearGuard.Active || preSelfCheck || Rewrites.NearestList) return true;
        if (NearGuard.Due()) { nearCheck = NearestFirst(center, list, maxDistance, v, null, 0); nearChecking = true; return true; }
        __result = NearestFirst(center, list, maxDistance, v, null, 0);
        NearSearches++;
        return false;
    }

    // ---------------- nearest first (v0.91) ----------------
    public static long NearSearches, HintHits, HintMisses, FindsShared;
    public const int HintRadius = 30;
    public static readonly Guard NearGuard = MakeNearGuard();
    private static Guard MakeNearGuard()
    {
        var g = Guard.Add("Starving animals' food search: nearest first");
        g.StatusText = () => !S.fastStarvingNearest ? "off in settings"
            : Rewrites.NearestList ? "off: another mod changes the game's nearest-of-a-list search (see the log)"
            : !g.Active ? "turned itself off: " + g.Tripped
            : S.selfChecks ? $"on, {g.Checks} self-checks passed" : "on (self-checks off)";
        return g;
    }
    private static Thing? nearCheck;
    private static bool nearChecking;
    private static Thing[] cand = Array.Empty<Thing>(); // bugcheck: ok R8 emptied after every search
    private static int[] candD2 = Array.Empty<int>();

    /// <summary>The same pick as GenClosest.ClosestThing_Global (no priority, no haul sources): the nearest thing
    /// that passes, ties to the earliest in the list; checked nearest first. With a hint, only things within the
    /// radius of the hint cell are candidates (the herd-mate trim).</summary>
    private static Thing? NearestFirst(IntVec3 center, IList<Thing> list, float maxDistance, Predicate<Thing> v, IntVec3? hint, int hintR2)
    {
        int n = list.Count;
        if (cand.Length < n) { cand = new Thing[n * 5 / 4 + 16]; candD2 = new int[cand.Length]; }
        float maxSq = maxDistance * maxDistance;
        int m = 0;
        inNearest = true;
        try
        {
            for (int i = 0; i < n; i++)
            {
                Thing t = list[i];
                if (!(t.Spawned || HaulAIUtility.IsInHaulableInventory(t))) continue;
                IntVec3 p = t.PositionHeld;
                float num = (center - p).LengthHorizontalSquared;
                if (num > maxSq || !(num < 2.1474836E+09f)) continue; // same tests as the game's search
                if (hint.HasValue && (p - hint.Value).LengthHorizontalSquared > hintR2) continue;
                cand[m] = t; candD2[m] = (int)num; m++;
            }
            var arr = cand;
            int idx = NearestOrder.First(candD2, m, i => v(arr[i]));
            return idx < 0 ? null : cand[idx];
        }
        finally { Array.Clear(cand, 0, m); inNearest = false; }
    }
    private static bool inNearest;

    // herd-mates: where food was found (cell, tick), by animal
    private static readonly Dictionary<int, (IntVec3 cell, int tick)> foundNear = new(); // bugcheck: ok R1 cleared on game change
    private static void ShareFind(Pawn getter, Thing food, int now)
    {
        var mates = HerdLod.MatesOf(getter, now);
        if (mates == null) return;
        IntVec3 at = food.PositionHeld;
        foreach (Pawn m in mates)
        {
            if (m == getter || m.Destroyed || !m.Spawned || m.Map != getter.Map || m.Faction != null || m.def != getter.def) continue;
            foundNear[m.thingIDNumber] = (at, now); // bugcheck: ok R1 cleared on game change
            FindsShared++;
        }
    }

    // v0.89.2: how much each whole-map food search costs and how much the early check turned down, written to the
    // log every ~2 real minutes while anything happened (the 2026-12-08 run showed no clear gain: measure it).
    private static long sumTicks, sumThings, sumCalls, sumPre, sumRej, sumDiet, sumQuick, basePre, baseRej, baseDiet, baseQuick, lastReport;
    public static Exception? Global_Finalizer(IEnumerable searchSet, Thing? __result, Exception? __exception, long __state)
    {
        if (__state != 0)
        {
            try { Account(System.Diagnostics.Stopwatch.GetTimestamp() - __state, searchSet is ICollection c ? c.Count : -1, Prechecked - basePre, Rejected - baseRej, DietRejected - baseDiet, QuickPlant - baseQuick); } catch { }
            if (nearChecking && __exception == null && !ReferenceEquals(nearCheck, __result))
                NearGuard.Trip($"game picked {__result?.ToString() ?? "nothing"}, nearest-first picked {nearCheck?.ToString() ?? "nothing"}");
            try
            {
                if (__result != null && ctx != null && S.starvingScanShareFind && S.starvingScanShareHerd && ctx.Faction == null)
                    ShareFind(ctx, __result, Find.TickManager.TicksGame);
            }
            catch { }
            nearChecking = false; nearCheck = null;
        }
        return __exception;
    }

    private static void Account(long ticks, int things, long pre, long rej, long dietRej, long quick)
    {
        sumTicks += ticks; sumThings += Math.Max(0, things); sumCalls++; sumPre += pre; sumRej += rej; sumDiet += dietRej; sumQuick += quick;
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (lastReport == 0) lastReport = now;
        if (now - lastReport < 120 * System.Diagnostics.Stopwatch.Frequency || BigMapPathingMod.Settings.hitchMs <= 0) return; // only while measuring
        lastReport = now;
        Log.Message($"[BigMapPathing] Starving animals' whole-map food searches (last ~2 min): {sumCalls} searches, avg {sumTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / Math.Max(1, sumCalls):F0} ms over avg {sumThings / Math.Max(1, sumCalls):N0} food sources; checked {sumPre:N0}, turned down by diet {sumDiet:N0} ({(sumPre > 0 ? 100.0 * sumDiet / sumPre : 0):F0}%), not edible now {sumRej:N0} ({(sumPre > 0 ? 100.0 * sumRej / sumPre : 0):F0}%; of them by the quick plant tests {sumQuick:N0}), left for the walk check {sumPre - sumDiet - sumRej:N0}; skipped by the no-repeat option so far: {MemoSkips:N0}, of them thanks to a herd-mate's search: {MateSkips:N0} (empty results shared with {SharedTo:N0} herd-mates); nearest-first searches {NearSearches:N0}; herd-mate food spots shared {FindsShared:N0}, food found near them {HintHits:N0}, not found {HintMisses:N0}");
        sumTicks = sumThings = sumCalls = sumPre = sumRej = sumDiet = sumQuick = 0;
    }

    private static bool IsFoodList(IEnumerable searchSet)
    {
        var lister = ctx?.MapHeld?.listerThings;
        if (lister == null) return false;
        return ReferenceEquals(searchSet, lister.ThingsMatching(ThingRequest.ForGroup(ThingRequestGroup.FoodSource)))
            || ReferenceEquals(searchSet, lister.ThingsMatching(ThingRequest.ForGroup(ThingRequestGroup.FoodSourceNotPlantOrTree)));
    }

    private static void StartDiet(Pawn p)
    {
        int now = Find.TickManager.TicksGame;
        // same eater, tick and search settings (a repeat search): same answers (bugcheck 2026-12-08: the settings were
        // not part of the key, so a second search with another preference range could reuse wrong answers)
        if (p == dietPawn && now == dietTick && dietMin == ctxMinPref && dietMax == ctxMaxPref && dietVen == ctxVenerated) return;
        dietRejects.Clear(); dietPawn = p; dietTick = now; dietMin = ctxMinPref; dietMax = ctxMaxPref; dietVen = ctxVenerated; // bugcheck: ok R6 per-search cache, same key reuses it
    }

    /// <summary>True when the game's food check (BestFoodSourceOnMap's foodValidator) would certainly reject t for a
    /// reason that depends only on t.def: its preferability is outside the search's range, the eater won't eat that
    /// def (WillEat(ThingDef), which WillEat(Thing) calls first) or it gives no nutrition. Dispensers are left to the game.</summary>
    private static bool DietRejects(Thing t)
    {
        if (t is Building_NutrientPasteDispenser) return false;
        ThingDef d = t.def;
        if (d?.ingestible == null || dietPawn == null) return false;
        if (!dietRejects.TryGetValue(d, out bool no))
        {
            try
            {
                int pref = (int)d.ingestible.preferability;
                no = pref < (int)ctxMinPref || pref > (int)ctxMaxPref || !d.IsNutritionGivingIngestible
                    || (!willEatPatched && !dietPawn.WillEat(d, dietPawn, true, ctxVenerated));
            }
            catch { no = false; }
            dietRejects[d] = no;
        }
        return no;
    }

    /// <summary>Only when other mods patch WillEat(Thing): asks exactly what the game will ask later (same pawn,
    /// getter and flags), per food source. Called after the cheap checks (bugcheck 2026-12-08: before the edible-now
    /// check it ran on ~300,000 food sources per search).</summary>
    private static bool ThingDietRejects(Thing t)
    {
        if (!willEatPatched || dietPawn == null || t is Building_NutrientPasteDispenser || t.def?.ingestible == null) return false;
        try { return !dietPawn.WillEat(t, dietPawn, true, ctxVenerated); } catch { return false; }
    }

    /// <summary>True when the game's food check would certainly reject t: not edible now, for a thing type whose
    /// "edible now" is the game's own Thing/Plant code. Dispensers and corpses are always left to the game.</summary>
    private static bool Rejects(Thing t)
    {
        if (t is Building_NutrientPasteDispenser || t is Corpse) return false;
        Type ty = t.GetType();
        if (!plainType.TryGetValue(ty, out bool plain))
        {
            var getter = AccessTools.PropertyGetter(ty, nameof(Thing.IngestibleNow));
            var decl = getter?.DeclaringType;
            plain = decl == typeof(Thing) || decl == typeof(Plant);
            plainType[ty] = plain;
        }
        if (!plain) return false;
        // v0.93.2: Plant.IngestibleNow first runs Thing.IngestibleNow (FireUtility.IsBurning: a look through the cell's
        // things) and only then its cheap tests. A non-tree plant failing a cheap test is never edible now, burning or
        // not, so those are asked first, with the game's own values and comparisons (1.7 IL, NaN behaves the same).
        if (t is Plant p && growthOf != null)
        {
            try
            {
                var pp = p.def.plant;
                if (pp != null && !pp.IsTree)
                {
                    float g = growthOf(p);
                    if (g < pp.harvestMinGrowth || g < 0.1f || p.LeaflessNow) { QuickPlant++; return true; }
                    if (p.Spawned)
                    {
                        Map m = p.Map; IntVec3 c = p.Position;
                        if (Math.Max(c.GetSnowDepth(m), c.GetSandDepth(m)) > p.def.hideAtSnowOrSandDepth) { QuickPlant++; return true; }
                    }
                }
            }
            catch { }
        }
        return !t.IngestibleNow;
    }
    public static long QuickPlant;
    private static readonly AccessTools.FieldRef<Plant, float>? growthOf = MakeGrowth();
    private static AccessTools.FieldRef<Plant, float>? MakeGrowth()
    {
        try { return AccessTools.FieldRefAccess<Plant, float>("growthInt"); } catch { return null; }
    }
}
