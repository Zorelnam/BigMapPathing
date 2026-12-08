using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;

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

    public static void Apply(Harmony h)
    {
        var best = AccessTools.Method(typeof(FoodUtility), nameof(FoodUtility.BestFoodSourceOnMap));
        var global = AccessTools.Method(typeof(GenClosest), nameof(GenClosest.ClosestThing_Global));
        if (best == null || global == null) { Aside = true; return; }
        h.Patch(best, prefix: new HarmonyMethod(typeof(StarvingFoodScan), nameof(Best_Prefix)) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(StarvingFoodScan), nameof(Best_Finalizer)) { priority = Priority.Last });
        h.Patch(global, prefix: new HarmonyMethod(typeof(StarvingFoodScan), nameof(Global_Prefix)) { priority = Priority.Last });
        LongEventHandler.ExecuteWhenFinished(() =>
        {
            // another mod changing what "edible now" means could make our early check differ from its version
            var others = new[] { AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.IngestibleNow)), AccessTools.PropertyGetter(typeof(Plant), nameof(Plant.IngestibleNow)) }
                .Where(m => m != null).Select(Harmony.GetPatchInfo).Where(i => i != null)
                .SelectMany(i => i!.Owners).Where(o => !o.StartsWith("gabri.bigmappathing")).Distinct().ToList();
            if (others.Count > 0)
            {
                Aside = true;
                Log.Message("[BigMapPathing] Starving animals' food search: edible-now check stands aside (IngestibleNow patched by " + string.Join(", ", others) + ")");
            }
        });
    }

    public struct Ctx { public Pawn? prev; public bool prevSkip, mine, skipped; }

    public static void Best_Prefix(Pawn getter, Pawn eater, bool forceScanWholeMap, out Ctx __state)
    {
        __state = new Ctx { prev = ctx, prevSkip = skipGlobal };
        ctx = null; skipGlobal = false;
        if (!forceScanWholeMap || getter == null || getter != eater || !UnityData.IsInMainThread) return;
        try { if (getter.RaceProps.Humanlike) return; } catch { return; }
        if (!(S.fastStarvingScan || S.starvingScanMemo)) return;
        ctx = getter; __state.mine = true;
        if (S.starvingScanMemo && getter.Faction == null)
        {
            var game = Current.Game;
            if (game != memoGame) { emptyAt.Clear(); memoGame = game; } // bugcheck: ok R6 cleared only when the game changes, never inside a re-entered call
            int now = Find.TickManager.TicksGame;
            if (emptyAt.TryGetValue(getter.thingIDNumber, out int at) && (uint)(now - at) < (uint)Math.Max(1, S.starvingScanMemoTicks)) // bugcheck: ok R1 cleared on game change
                skipGlobal = __state.skipped = true;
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
                    emptyAt[getter.thingIDNumber] = Find.TickManager.TicksGame; // bugcheck: ok R1 cleared on game change
                    if (emptyAt.Count > 4096) Prune();
                }
            }
        }
        catch { }
        ctx = __state.prev; skipGlobal = __state.prevSkip;
        return __exception;
    }

    private static void Prune()
    {
        int now = Find.TickManager.TicksGame, span = Math.Max(1, S.starvingScanMemoTicks);
        foreach (var k in emptyAt.Where(kv => now - kv.Value >= span || kv.Value > now).Select(kv => kv.Key).ToList()) emptyAt.Remove(k); // bugcheck: ok R2 future entries (kv.Value > now) are pruned too
    }

    // Only acts inside the food search above (ctx set); every other whole-map search is untouched.
    public static bool Global_Prefix(IEnumerable searchSet, ref Predicate<Thing> validator, ref Thing? __result, bool __runOriginal)
    {
        if (!__runOriginal || ctx == null || !UnityData.IsInMainThread) return true;
        // v0.89.1 (review): only the food search's own whole-map list (the map's food sources), never another
        // whole-map search that some other code (e.g. another mod's hook) runs while the food search is going on.
        if (!IsFoodList(searchSet)) return true;
        if (skipGlobal) { MemoSkips++; __result = null; return false; }
        if (!S.fastStarvingScan || Aside || !Guard.Active || validator == null) return true;
        var orig = validator;
        if (Guard.Due())
        {
            // self-check: the game's search runs as is; anything our early check would reject must fail the game's check
            validator = t =>
            {
                bool ok = orig(t);
                if (ok && Rejects(t)) Guard.Trip($"{t} passed the game's food check but isn't edible now");
                return ok;
            };
            return true;
        }
        validator = t =>
        {
            Prechecked++;
            if (Rejects(t)) { Rejected++; return false; }
            return orig(t);
        };
        return true;
    }

    private static bool IsFoodList(IEnumerable searchSet)
    {
        var lister = ctx?.MapHeld?.listerThings;
        if (lister == null) return false;
        return ReferenceEquals(searchSet, lister.ThingsMatching(ThingRequest.ForGroup(ThingRequestGroup.FoodSource)))
            || ReferenceEquals(searchSet, lister.ThingsMatching(ThingRequest.ForGroup(ThingRequestGroup.FoodSourceNotPlantOrTree)));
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
        return plain && !t.IngestibleNow;
    }
}
