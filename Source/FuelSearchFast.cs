using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace BigMapPathing;

/// <summary>
/// v0.92.1: the refuel work giver's fuel search (exact).
///
/// When a colonist looks for work, the refuel work giver asks, for every refuelable building that wants fuel, where
/// the nearest usable fuel is (RefuelWorkGiverUtility.FindBestFuel). A building that accepts more than one kind of
/// fuel (wood or chemfuel, as some tent mods' tents do) searches the request group "anything haulable": first 30
/// regions around the colonist, checking each haulable thing for forbidden, reservation and the fuel filter, then,
/// if nothing was found, every haulable thing on the map, each with a can-I-reach-it check first. With no usable
/// fuel around that is the whole map's haulables, for every such building, every time a colonist looks for work
/// (2026-12-08: 9 tents, ~120 stutters of 160-500 ms in 2 minutes, 6-15 ms per tent).
///
/// The search's check ends with the fuel filter, whose first test is the kind of thing (ThingFilter.Allows(Thing)
/// rejects a thing whose def, minified inner def included, isn't allowed, unless the filter only has special
/// filters). Here that test is asked first, in both the nearby and the whole-map step, before the reservation and
/// reach checks. The game rejects those things anyway; the things are visited in the same order, so the same fuel
/// is picked. Acts only on the game's own fuel check (recognised by its method); stands aside if another mod
/// patches ThingFilter.Allows(Thing) or that check; checks itself against the game now and then.
/// </summary>
public static class FuelSearchFast
{
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    public static long Searches, Checked, Rejected;
    public static bool Aside;
    public static string AsideWhy = "";
    public static readonly Guard Guard = MakeGuard();
    private static Guard MakeGuard()
    {
        var g = Guard.Add("Refuel: fuel kind checked first");
        g.StatusText = () => !S.fastFuelSearch ? "off in settings" : Aside ? "off: " + AsideWhy
            : !g.Active ? "turned itself off: " + g.Tripped : S.selfChecks ? $"on, {g.Checks} self-checks passed" : "on (self-checks off)";
        return g;
    }

    private static MethodInfo? fuelCheck;                       // the game's <FindBestFuel>g__Validator|0
    private static AccessTools.FieldRef<object, ThingFilter>? filterOf;
    private static AccessTools.FieldRef<ThingFilter, bool>? onlySpecial;

    // the current fuel search (main thread; nested searches save and restore it)
    private static ThingFilter? cur;              // bugcheck: ok R8 a def filter, restored by the finalizer (null at top level)
    private static IEnumerable? curGlobalList;    // bugcheck: ok R8 restored by the finalizer (null at top level)

    public static void Apply(Harmony h)
    {
        var holder = typeof(RefuelWorkGiverUtility).GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public)
            .FirstOrDefault(t => t.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .Any(m => m.Name.Contains("<FindBestFuel>") && m.ReturnType == typeof(bool)));
        fuelCheck = holder?.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly)
            .FirstOrDefault(m => m.Name.Contains("<FindBestFuel>") && m.ReturnType == typeof(bool));
        var ff = holder?.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).FirstOrDefault(f => f.FieldType == typeof(ThingFilter));
        var os = AccessTools.Field(typeof(ThingFilter), "onlySpecialFilters");
        if (fuelCheck == null || ff == null || os == null)
        {
            Aside = true; AsideWhy = "the game's fuel check wasn't found";
            Log.Message("[BigMapPathing] Refuel fuel search: " + AsideWhy);
            return;
        }
        holderType = holder;
        filterOf = AccessTools.FieldRefAccess<object, ThingFilter>(ff);
        onlySpecial = AccessTools.FieldRefAccess<ThingFilter, bool>(os);
        h.Patch(AccessTools.Method(typeof(GenClosest), nameof(GenClosest.ClosestThingReachable)),
            prefix: new HarmonyMethod(typeof(FuelSearchFast), nameof(Reach_Prefix)) { priority = Priority.Last },
            finalizer: new HarmonyMethod(typeof(FuelSearchFast), nameof(Reach_Finalizer)) { priority = Priority.First });
        h.Patch(AccessTools.Method(typeof(GenClosest), nameof(GenClosest.ClosestThing_Global)),
            prefix: new HarmonyMethod(typeof(FuelSearchFast), nameof(Global_Prefix)) { priority = Priority.Last });
        LongEventHandler.ExecuteWhenFinished(CheckOthers);
        LateChecks.Add("refuel fuel search", CheckOthers); // again at game start: mods with startup classes patch after loading
    }

    private static void CheckOthers()
    {
        var allowsThing = AccessTools.Method(typeof(ThingFilter), nameof(ThingFilter.Allows), new[] { typeof(Thing) });
        var others = new[] { allowsThing, fuelCheck }.Where(m => m != null).Select(Harmony.GetPatchInfo).Where(i => i != null)
            .SelectMany(i => i!.Owners).Where(o => !o.StartsWith("gabri.bigmappathing")).Distinct().ToList();
        if (others.Count > 0 && !Aside)
        {
            Aside = true; AsideWhy = "another mod patches the fuel filter or the fuel check (" + string.Join(", ", others) + ")";
            Log.Message("[BigMapPathing] Refuel fuel search: stands aside, " + AsideWhy);
        }
    }

    public struct St { public ThingFilter? prev; public IEnumerable? prevList; public bool mine; }
    private static Type? holderType;

    public static void Reach_Prefix(Map map, ThingRequest thingReq, ref Predicate<Thing> validator, IEnumerable<Thing> customGlobalSearchSet, out St __state)
    {
        __state = new St { prev = cur, prevList = curGlobalList };
        cur = null; curGlobalList = null;
        // v1.0.25 (audit C1-9): the closure's type first (a type compare, almost always false); Delegate.Method is a
        // reflection lookup on every ClosestThingReachable call in the game. The work, and its lambdas, are in Wrap so
        // this method allocates nothing on the common path (a captured local would allocate its closure at entry).
        if (validator == null || validator.Target?.GetType() != holderType || !S.fastFuelSearch || Aside || !Guard.Active || validator.Method != fuelCheck || !UnityData.IsInMainThread) return;
        Wrap(map, thingReq, ref validator, customGlobalSearchSet, ref __state);
    }

    private static void Wrap(Map map, ThingRequest thingReq, ref Predicate<Thing> validator, IEnumerable<Thing> customGlobalSearchSet, ref St __state)
    {
        ThingFilter? filter;
        try { filter = filterOf!(validator.Target); } catch { return; }
        if (filter == null || onlySpecial!(filter)) return;
        var orig = validator;
        __state.mine = true;
        Searches++;
        if (Guard.Due())
        {
            // self-check: the game's search runs as is; anything we'd turn down first must fail the game's check
            validator = t =>
            {
                bool ok = orig(t);
                if (ok && Rejects(filter, t)) Guard.Trip($"{t} passed the game's fuel check but its kind isn't in the fuel filter");
                return ok;
            };
            return;
        }
        validator = t =>
        {
            Checked++;
            if (Rejects(filter, t)) { Rejected++; return false; }
            return orig(t);
        };
        cur = filter;
        try { curGlobalList = customGlobalSearchSet ?? (IEnumerable)map.listerThings.ThingsMatching(thingReq); } catch { curGlobalList = null; }
    }

    public static Exception? Reach_Finalizer(St __state, Exception? __exception)
    {
        cur = __state.prev; curGlobalList = __state.prevList;
        return __exception;
    }

    // the whole-map step of that same search: its check is the game's reach check + the fuel check; the kind test goes first
    public static void Global_Prefix(IEnumerable searchSet, ref Predicate<Thing> validator, bool __runOriginal)
    {
        if (!__runOriginal || cur == null || validator == null || !ReferenceEquals(searchSet, curGlobalList) || !UnityData.IsInMainThread) return;
        WrapGlobal(ref validator);
    }

    private static void WrapGlobal(ref Predicate<Thing> validator)
    {
        var f = cur!;
        var orig = validator;
        validator = t =>
        {
            Checked++;
            if (Rejects(f, t)) { Rejected++; return false; }
            return orig(t);
        };
        cur = null; // only the search's own whole-map step
    }

    /// <summary>True when ThingFilter.Allows(t) is certainly false: the kind (minified inner kind included) isn't allowed.</summary>
    private static bool Rejects(ThingFilter f, Thing t)
    {
        try { return !f.Allows(t.GetInnerIfMinified().def); } catch { return false; }
    }
}
