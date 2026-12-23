using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.93 refuel wakes up when fuel appears (trim, off by default; on in Balanced and Maximum). Player's request
/// (2026-12-08), modelled on "bills wake up when ingredients appear".
///
/// Every time a colonist looks for work, the refuel work giver asks every building that wants fuel where the nearest
/// usable fuel is. When there is none, the game asks again on the next work search of every colonist: with 9 tents
/// that take wood or chemfuel and no usable fuel, ~120 stutters of 0.16-0.5 s in 2 minutes (2026-12-08).
///
/// With this on, a building whose fuel search found nothing sleeps: colonists' automatic work searches skip it
/// (RefuelWorkGiverUtility.CanRefuel answers "no" at once) until
///  - fuel it accepts appears on its map (spawned, dropped, hauled, unloaded, or a stack of it grows),
///  - fuel it accepts is unforbidden,
///  - a zone changes or an allowed area is painted (who can reach what may have changed),
///  - the building is selected, or someone is ordered to refuel it (an ordered job is never skipped),
///  - or the wait (default 2500 ticks) is up.
/// Not exact: fuel that becomes usable in other ways (a reservation ends, a door opens, a wall is mined) is noticed
/// only when the wait is up.
/// v1.0.63 (audit of v1.0.62): somebody who has an allowed area looks for fuel only inside it, a drone station's drones too. What he doesn't find holds only for those
/// with the same area; what somebody without one doesn't find holds for all. So another area for somebody needs no wake-up any more: he asks anew by himself.
/// Nothing is saved: after loading every building starts awake.
/// </summary>
public static class RefuelWake
{
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    private sealed class Sleep { public Map map = null!; public int until; public ThingFilter filter = null!; public readonly List<Area?> inside = new(1); } // the areas in which there was none; null: everywhere
    private static readonly Dictionary<Thing, Sleep> sleeping = new();
    /// <summary>v1.0.23 (audit C1-7/B10): sleepers of a removed map (a caravan camp's tents) kept that map alive.</summary>
    internal static void ForgetMap(Map map)
    {
        if (sleeping.Count == 0) return;
        var gone = new List<Thing>();
        foreach (var kv in sleeping) if (kv.Value.map == map) gone.Add(kv.Key);
        foreach (var t in gone) sleeping.Remove(t);
    }
    private static readonly HashSet<ThingDef> wakeDefs = new();
    private static readonly List<Thing> buf = new();
    private static bool defsDirty;
    private static Game? game;
    private static Thing? searching;   // the building whose CanRefuel is running (main thread)
    private static bool foundNone;     // its fuel search came back empty
    public static long Slept, Woken, TimedOut, Skipped;
    public static string Counts => $"{sleeping.Count:N0} buildings waiting now, {Slept:N0} times put to wait, {Skipped:N0} checks skipped, {Woken:N0} woken by fuel or changes, {TimedOut:N0} by the wait";

    public static void Apply(Harmony h)
    {
        var canRefuel = AccessTools.Method(typeof(RefuelWorkGiverUtility), nameof(RefuelWorkGiverUtility.CanRefuel));
        var findBest = AccessTools.Method(typeof(RefuelWorkGiverUtility), "FindBestFuel");
        if (canRefuel == null || findBest == null) { Log.Warning("[BigMapPathing] Refuel wake-up: the game's refuel check wasn't found, off"); return; }
        void Missing(string what, Exception e) => Log.Warning($"[BigMapPathing] Refuel wake-up: no wake-up on {what} ({e.Message}); the wait still applies");
        h.Patch(canRefuel, prefix: new HarmonyMethod(typeof(RefuelWake), nameof(CanRefuel_Prefix)) { priority = Priority.High },
            finalizer: new HarmonyMethod(typeof(RefuelWake), nameof(CanRefuel_Finalizer)));
        h.Patch(findBest, postfix: new HarmonyMethod(typeof(RefuelWake), nameof(FindBest_Postfix)));
        try { h.Patch(AccessTools.Method(typeof(RefuelWorkGiverUtility), "FindAllFuel"), postfix: new HarmonyMethod(typeof(RefuelWake), nameof(FindAll_Postfix))); } catch (Exception e) { Missing("atomic fuel searches", e); }
        try { h.Patch(AccessTools.Method(typeof(ListerThings), nameof(ListerThings.Add)), postfix: new HarmonyMethod(typeof(RefuelWake), nameof(Seen_Postfix))); } catch (Exception e) { Missing("things appearing", e); }
        try { h.Patch(AccessTools.Method(typeof(Thing), nameof(Thing.TryAbsorbStack)), postfix: new HarmonyMethod(typeof(RefuelWake), nameof(Absorb_Postfix))); } catch (Exception e) { Missing("stacks growing", e); }
        try { h.Patch(AccessTools.Method(typeof(ForbidUtility), nameof(ForbidUtility.SetForbidden), new[] { typeof(Thing), typeof(bool), typeof(bool) }), prefix: new HarmonyMethod(typeof(RefuelWake), nameof(Forbid_Prefix)), postfix: new HarmonyMethod(typeof(RefuelWake), nameof(Forbid_Postfix))); } catch (Exception e) { Missing("unforbidding", e); }
        try { h.Patch(AccessTools.Method(typeof(Zone), nameof(Zone.AddCell)), postfix: new HarmonyMethod(typeof(RefuelWake), nameof(WakeAll_Postfix))); } catch (Exception e) { Missing("zone changes", e); }
        try { h.Patch(AccessTools.Method(typeof(Zone), nameof(Zone.RemoveCell)), postfix: new HarmonyMethod(typeof(RefuelWake), nameof(WakeAll_Postfix))); } catch (Exception e) { Missing("zone changes", e); }
        // v1.0.23 (audit C1-15): Area.Set (virtual, the real body) instead of the one-line indexer the JIT may inline
        try { h.Patch(AccessTools.Method(typeof(Area), "Set", new[] { typeof(IntVec3), typeof(bool) }), postfix: new HarmonyMethod(typeof(RefuelWake), nameof(AreaSet_Postfix))); } catch (Exception e) { Missing("allowed-area painting", e); }
        try { h.Patch(AccessTools.Method(typeof(Selector), nameof(Selector.Select)), postfix: new HarmonyMethod(typeof(RefuelWake), nameof(Select_Postfix))); } catch (Exception e) { Missing("selecting a building", e); }
    }

    public struct St { public Thing? prevSearching; public bool prevNone, mine; }

    /// <summary>The area somebody is kept to, as the game asks for it (ForbidUtility.InAllowedArea: an empty one keeps nobody in).</summary>
    private static Area? AreaOf(Pawn p) => p.playerSettings?.EffectiveAreaRestrictionInPawnCurrentMap is { TrueCount: > 0 } a ? a : null;

    public static bool CanRefuel_Prefix(Pawn __0, Thing __1, bool __2, ref bool __result, bool __runOriginal, out St __state)
    {
        __state = new St { prevSearching = searching, prevNone = foundNone };
        Thing t = __1; bool forced = __2;
        if (!__runOriginal || t == null || !UnityData.IsInMainThread || !ErrorGuards.Refuel.Active) return true; // the sleep list is main-thread only
        try
        {
            if (sleeping.Count != 0 && sleeping.TryGetValue(t, out var sl))
            {
                if (!S.refuelWake || forced || t.Destroyed || !t.Spawned || t.Map != sl.map || !Asleep(sl)) Wake(t, timedOut: S.refuelWake && !forced && !Asleep(sl));
                else if (sl.inside.Contains(null) || sl.inside.Contains(AreaOf(__0))) { Skipped++; __result = false; return false; }
            }
            if (!S.refuelWake || forced) return true;
            searching = t; foundNone = false; __state.mine = true;
            return true;
        }
        catch (System.Exception e) { __state.mine = false; return ErrorGuards.Refuel.Failed(e); } // v1.0.33 (K5): an error in our code switches it off; the game's code runs
    }

    public static Exception? CanRefuel_Finalizer(Pawn __0, Thing __1, bool __result, St __state, Exception? __exception)
    {
        Thing t = __1;
        try
        {
            // the game's check said no because its fuel search found nothing: sleep
            if (__state.mine && __exception == null && !__result && foundNone && t != null && t.Spawned && S.refuelWake)
            {
                var comp = t.TryGetComp<CompRefuelable>();
                var filter = comp?.Props?.fuelFilter;
                if (filter != null)
                {
                    if (!ReferenceEquals(game, Current.Game)) { sleeping.Clear(); wakeDefs.Clear(); game = Current.Game; }
                    Area? area = AreaOf(__0);
                    // somebody without an area found none: for all, from now on. With one: only in there, until the others' wait is over too
                    if (area == null || !sleeping.TryGetValue(t, out var sl))
                    {
                        sleeping[t] = sl = new Sleep { map = t.Map, until = Find.TickManager.TicksGame + Math.Max(60, S.refuelWakeTicks), filter = filter };
                        defsDirty = true;
                    }
                    sl.inside.Add(area);
                    Slept++;
                }
            }
        }
        catch { }
        searching = __state.prevSearching; foundNone = __state.prevNone;
        return __exception;
    }

    public static void FindBest_Postfix(Thing __1, Thing __result) { if (__result == null && ReferenceEquals(__1, searching)) foundNone = true; }
    public static void FindAll_Postfix(Thing __1, List<Thing> __result) { if (__result == null && ReferenceEquals(__1, searching)) foundNone = true; }

    private static bool Asleep(Sleep sl) => (uint)(sl.until - Find.TickManager.TicksGame) <= (uint)Math.Max(60, S.refuelWakeTicks);

    private static void Wake(Thing t, bool timedOut = false)
    {
        if (!sleeping.Remove(t)) return;
        defsDirty = true;
        if (timedOut) TimedOut++; else Woken++;
    }

    private static void RebuildDefs()
    {
        defsDirty = false;
        wakeDefs.Clear();
        // v1.0.23 (audit C1-7): drop sleepers that are gone (destroyed, despawned, minified, moved to another map) or
        // whose wait ran out; they kept their building (and its map) referenced until some zone change woke everyone
        buf.Clear();
        foreach (var kv in sleeping)
            if (kv.Key.Destroyed || !kv.Key.Spawned || kv.Key.Map != kv.Value.map || !Asleep(kv.Value)) buf.Add(kv.Key);
        foreach (var t in buf) sleeping.Remove(t);
        buf.Clear();
        foreach (var sl in sleeping.Values)
            foreach (ThingDef d in sl.filter.AllowedThingDefs) wakeDefs.Add(d);
    }

    // fuel showed up (or became usable): wake the sleeping buildings on that map that take it
    private static void Seen(Thing t)
    {
        if (sleeping.Count == 0 || t == null) return;
        if (!S.refuelWake) { WakeAll(); return; }
        if (defsDirty) RebuildDefs();
        Thing inner = t.GetInnerIfMinified();
        if (!wakeDefs.Contains(inner.def)) return;
        Map? map = t.MapHeld;
        buf.Clear();
        foreach (var kv in sleeping)
            if (kv.Value.map == map && kv.Value.filter.Allows(inner.def)) buf.Add(kv.Key);
        foreach (Thing b in buf) Wake(b);
        buf.Clear();
    }

    private static void WakeAll()
    {
        if (sleeping.Count == 0) return;
        Woken += sleeping.Count;
        sleeping.Clear();
        defsDirty = true;
    }

    public static void Seen_Postfix(ListerThings __instance, Thing __0)
    {
        if (sleeping.Count == 0 || __instance.use != ListerThingsUse.Global) return; // v1.0.48: not when regions are rebuilt around old things
        try { Seen(__0); } catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Refuel wake-up: {e.Message}", 77140473); }
    }

    public static void Absorb_Postfix(Thing __instance, bool __result)
    {
        if (!__result || sleeping.Count == 0) return;
        try { Seen(__instance); } catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Refuel wake-up: {e.Message}", 77140473); }
    }

    /// <summary>v1.0.23 (audit C1-1): only a real unforbid wakes (the game calls SetForbidden on every stack split,
    /// almost always without a change).</summary>
    public static void Forbid_Prefix(Thing __0, bool __1, out bool __state) =>
        __state = !__1 && sleeping.Count != 0 && __0 is ThingWithComps twc && twc.GetComp<CompForbiddable>() is { Forbidden: true };

    public static void Forbid_Postfix(Thing __0, bool __state)
    {
        if (!__state || sleeping.Count == 0) return;
        try { Seen(__0); } catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Refuel wake-up: {e.Message}", 77140473); }
    }

    public static void WakeAll_Postfix() { if (sleeping.Count != 0) WakeAll(); }

    // an allowed area was painted (who can reach what may have changed); the home area and others don't matter
    public static void AreaSet_Postfix(Area __instance) { if (sleeping.Count != 0 && __instance is Area_Allowed) WakeAll(); }

    // the player looks at the building (to check or toggle refuelling): it's awake again
    public static void Select_Postfix(object __0) { if (sleeping.Count != 0 && __0 is Thing t) Wake(t); }
}
