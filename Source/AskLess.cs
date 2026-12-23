using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v1.0.60 (ADR-0097) trim, off by default. Somebody asleep asks on every tick whether the bed can still be used (owner, prisoner or slave bed,
/// medical, forbidden, burning, vacuum): 7 us, a third of a sleeping colonist's tick (test day 22 Dec). With this on the question comes
/// every N ticks, spread over the sleepers. At once, as before, when the bed is gone, and for everybody awake, on the way to bed or carried.
/// </summary>
public static class BedCheck
{
    public static long Skipped;

    public static void Apply(Harmony h) => h.Patch(AccessTools.Method(typeof(Toils_Bed), nameof(Toils_Bed.BedNoLongerUsable)), prefix: new HarmonyMethod(typeof(BedCheck), nameof(Prefix)));

    public static bool Prefix(Pawn actor, Thing bedThing, ref bool __result, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        try
        {
            if (!actor.Spawned || actor.jobs?.curDriver is not { asleep: true } || bedThing is not { Spawned: true } || actor.IsHashIntervalTick(BigMapPathingMod.Settings.bedCheckTicks)) return true;
            Skipped++;
            __result = false; // still fine; the bed is looked at on this sleeper's next turn
            return false;
        }
        catch (Exception e) { Log.ErrorOnce("[BigMapPathing] Bed check trim: " + e, 0x5eed97); return true; }
    }
}

/// <summary>
/// v1.0.60 (ADR-0097) Compatibility tab, Project RimFactory - Drones (trim, Auto). A drone station looks for work by making a drone (a whole
/// pawn), letting it search, and destroying it when it found nothing: 13-30 ms per try (test day 22 Dec: three stations, 0.09 ms per tick, and a small
/// stutter each time). The station itself waits longer after every failed try, up to 570 ticks. Here the wait goes on growing, up to 2000 ticks.
/// A found job brings back the shortest wait, and every order (what makes the colonists' work memory start afresh, WorkSkip) the mod's own longest.
/// Needs that memory on, for the orders.
/// </summary>
public static class DroneStations
{
    private const int ModsLongest = 510, Longest = 1940; // the station adds 60
    private static AccessTools.FieldRef<object, int>? wait;
    private static readonly List<Thing> slow = new();
    public static long Longer;
    public static string Status = "Project RimFactory - Drones not loaded";

    public static void Apply(Harmony h)
    {
        var station = AccessTools.TypeByName("ProjectRimFactory.Drones.Building_DroneStation");
        if (station == null) return;
        var field = AccessTools.Field(station, "additionJobSearchTickDelay");
        var make = AccessTools.DeclaredMethod(station, "MakeDrone");
        var tick = AccessTools.DeclaredMethod(station, "Tick");
        if (field?.FieldType != typeof(int) || make == null || tick == null || PatchProcessor.GetOriginalInstructions(tick).Count(c => Equals(c.operand, field)) < 4
            || !PatchProcessor.GetOriginalInstructions(tick).Any(c => Equals(c.operand, make))) { Status = "off: the mod's code differs from the version this was checked against"; return; }
        wait = AccessTools.FieldRefAccess<object, int>(field);
        h.Patch(make, prefix: new HarmonyMethod(typeof(DroneStations), nameof(Make_Prefix)));
        Status = "hooked";
    }

    /// <summary>The station makes a drone to look for work. If it finds nothing the wait that counts then is the one set here; if it finds something the station sets it to 0.</summary>
    public static void Make_Prefix(Thing __instance)
    {
        ref int w = ref wait!(__instance);
        if (w < ModsLongest || w >= Longest || !BigMapPathingMod.Settings.compatDroneStations || WorkSkip.Status != "on") return;
        w = Math.Min(Longest, w * 2);
        Longer++;
        if (!slow.Contains(__instance)) slow.Add(__instance);
    }

    /// <summary>An order was given, or a station's own settings changed: the stations look again after the mod's own longest wait at the latest.</summary>
    public static void Order()
    {
        if (slow.Count == 0) return;
        foreach (var s in slow) { ref int w = ref wait!(s); if (w > ModsLongest) w = ModsLongest; }
        slow.Clear();
    }

    /// <summary>v1.0.63: one of them is selected: its tab and its buttons are the only place for its own settings.</summary>
    public static bool Selected() { foreach (var s in slow) if (Find.Selector.IsSelected(s)) return true; return false; }

    public static void ForgetMap(Map map) => slow.RemoveAll(s => s.Map == null || s.Map == map);
}
