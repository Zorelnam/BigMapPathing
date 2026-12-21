using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.99.0 Compatibility tab, Dark Ages: Beasts and Monsters (Van.Beasts): ore rocks that may hide a beetle stop ticking
/// while nothing can happen (trim, off by default; player's request 2026-12-09 after the "where the time goes" test:
/// 539 "compacted steel" rocks, DA_MineableSteelBeetle, ticked every tick, ~0.16 ms/tick with the profiler on).
///
/// Those rocks tick every tick only for their "emerging animal" part (EmergingAnimals.CompEmergingAnimal). While the
/// beetle isn't emerging and the rock's health is above the emerge threshold (or the beetle chance already failed),
/// that tick does nothing: it checks health every 600 ticks and the game already runs that same check the moment the
/// rock is damaged (mining is damage). Such rocks are taken off the game's tick list ("parked"). A rock goes back on it
/// as soon as it's damaged and starts emerging, when its health is below the threshold for any other reason (checked
/// every 250 ticks), when the setting is switched off, or when anything about it doesn't match the pattern.
///
/// What changes: a rock that starts emerging is ticked from the next tick and at the end of the tick list instead of
/// its old place, so the emergence can come a tick later and its random sound/effect draws come in another order.
/// Hence a trim. Only rocks whose only part is that one, whose thing class doesn't tick by itself, and only while no
/// other mod patches the rock's or that part's tick code. Nothing is saved: after loading, rocks tick again until the
/// next check parks them.
/// </summary>
public static class DaRocks
{
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    public static bool Aside = true;
    public static string AsideBy = "Dark Ages: Beasts and Monsters not loaded";
    public static long ParkedTotal, Unparked;
    private static readonly HashSet<Thing> parked = new(); // emptied on game reset (GameReset.Fields)
    private static readonly List<Thing> buf = new(); // bugcheck: ok R8 emptied after each use
    private static readonly HashSet<ThingDef> defs = new();
    private static Type? compType;
    private static FieldInfo? fEmerging, fNatural, fCanEmerge, fSustainer, fThreshold;
    private static bool wasOn;
    // v1.0.27 (audit D15): compiled field reads (the types exist only at runtime) instead of boxing FieldInfo.GetValue
    private static Func<object, int>? gEmerging, gNatural;
    private static Func<object, bool>? gCanEmerge;
    private static Func<object, object?>? gSustainer;
    private static Func<object, float>? gThreshold;

    private static Func<object, T> Getter<T>(FieldInfo f)
    {
        var o = System.Linq.Expressions.Expression.Parameter(typeof(object));
        var body = System.Linq.Expressions.Expression.Convert(
            System.Linq.Expressions.Expression.Field(System.Linq.Expressions.Expression.Convert(o, f.DeclaringType!), f), typeof(T));
        return System.Linq.Expressions.Expression.Lambda<Func<object, T>>(body, o).Compile();
    }

    public static int ParkedNow => parked.Count;
    public static int LastSeen;
    private static bool loggedOnce;
    public static string Status => Aside ? "off: " + AsideBy : !S.compatDaRocks ? $"off in settings ({defs.Count} rock kinds recognised)"
        : $"on for {defs.Count} rock kinds: {LastSeen:N0} rocks seen on the map at the last check, {parked.Count:N0} parked now, {ParkedTotal:N0} parked and {Unparked:N0} put back so far"
          + (NotQuiet.Count > 0 ? "; not parked: " + string.Join(", ", NotQuiet.Select(kv => kv.Value + " " + kv.Key)) : "");

    public static void Apply(Harmony h) => LongEventHandler.ExecuteWhenFinished(() =>
    {
        try { ApplyNow(h); }
        catch (Exception e) { Aside = true; AsideBy = "setup failed: " + e.Message; }
    });

    private static void ApplyNow(Harmony h)
    {
        compType = AccessTools.TypeByName("EmergingAnimals.CompEmergingAnimal");
        if (compType == null) return; // mod not loaded: nothing to do
        var propsType = AccessTools.TypeByName("EmergingAnimals.CompProperties_EmergingAnimal");
        fEmerging = AccessTools.Field(compType, "emergingTicks");
        fNatural = AccessTools.Field(compType, "naturalEmergeDelay");
        fCanEmerge = AccessTools.Field(compType, "canEmerge");
        fSustainer = AccessTools.Field(compType, "sustainer");
        fThreshold = propsType == null ? null : AccessTools.Field(propsType, "emergeAtHealthThreshold");
        var tick = AccessTools.DeclaredMethod(compType, "CompTick");
        var interval = AccessTools.DeclaredMethod(compType, "CompTickInterval");
        var damage = AccessTools.DeclaredMethod(compType, "PostPostApplyDamage");
        if (fEmerging == null || fNatural == null || fCanEmerge == null || fSustainer == null || fThreshold == null || tick == null || interval == null || damage == null)
        { AsideBy = "the mod's code differs from the version this was checked against"; return; }
        if (fEmerging.FieldType != typeof(int) || fNatural.FieldType != typeof(int) || fCanEmerge.FieldType != typeof(bool) || fThreshold.FieldType != typeof(float))
        { AsideBy = "the mod's field types differ from the version this was checked against"; return; }
        gEmerging = Getter<int>(fEmerging); gNatural = Getter<int>(fNatural); gCanEmerge = Getter<bool>(fCanEmerge);
        gSustainer = Getter<object>(fSustainer); gThreshold = Getter<float>(fThreshold);
        // the rock's own tick: ThingWithComps.Tick/TickInterval → its one part
        var watched = new MethodBase?[] { tick, interval, AccessTools.DeclaredMethod(compType, "DamageCheck"),
            AccessTools.DeclaredMethod(typeof(ThingWithComps), "Tick"), AccessTools.DeclaredMethod(typeof(ThingWithComps), "TickInterval") };
        string Others() => string.Join(", ", LateChecks.Others(watched));
        AsideBy = Others();
        if (AsideBy.Length > 0) { AsideBy = "another mod patches the rock's tick (" + AsideBy + ")"; return; }
        foreach (var d in DefDatabase<ThingDef>.AllDefsListForReading)
        {
            if (d.tickerType != TickerType.Normal || d.comps == null || !d.comps.Any(c => c.compClass == compType)) continue;
            if (!typeof(RimWorld.Mineable).IsAssignableFrom(d.thingClass)) continue;
            // the thing class must not tick by itself (Mineable, Building and ThingWithComps only pass the tick to parts)
            bool ownTick = false;
            for (var c = d.thingClass; c != null && c != typeof(ThingWithComps); c = c.BaseType)
                if (AccessTools.DeclaredMethod(c, "Tick") != null || AccessTools.DeclaredMethod(c, "TickInterval") != null) ownTick = true;
            if (!ownTick) defs.Add(d);
        }
        if (defs.Count == 0) { AsideBy = "no rock kind matches"; return; }
        Aside = false; AsideBy = "";
        h.Patch(damage, postfix: new HarmonyMethod(typeof(DaRocks), nameof(Damage_Postfix)) { priority = Priority.Last });
        LateChecks.Add("Dark Ages rocks", () =>
        {
            string late = Others();
            if (late.Length == 0) return;
            Aside = true; AsideBy = "another mod patches the rock's tick (" + late + ")";
            Log.Message("[BigMapPathing] Dark Ages rocks stand aside (seen at game start): " + late);
        });
        Log.Message($"[BigMapPathing] Dark Ages rocks: {defs.Count} rock kinds recognised ({string.Join(", ", defs.Select(d => d.defName))})");
    }

    /// <summary>Nothing in the rock's tick can do anything: not emerging, no countdown, no sound, and the health check
    /// would find nothing (chance already failed, or health at or above the threshold).</summary>
    private static bool Quiet(Thing t) => Why(t) == null;

    // v0.99.5: why a rock isn't parked (the v0.99.2 test parked none; this is counted and shown in the status)
    public static readonly Dictionary<string, int> NotQuiet = new();
    private static readonly Dictionary<Type, bool> ticks = new();

    /// <summary>Any other part on the rock must not do anything when ticked (no CompTick/CompTickInterval/Rare/Long of
    /// its own below ThingComp).</summary>
    private static bool Ticks(Type t)
    {
        if (ticks.TryGetValue(t, out bool v)) return v;
        v = false;
        for (var c = t; c != null && c != typeof(ThingComp); c = c.BaseType)
            foreach (var n in new[] { "CompTick", "CompTickInterval", "CompTickRare", "CompTickLong" })
                if (AccessTools.DeclaredMethod(c, n) != null) v = true;
        ticks[t] = v;
        return v;
    }

    private static string? Why(Thing t)
    {
        if (!t.Spawned || t.Destroyed) return "not spawned";
        if (!defs.Contains(t.def) || t is not ThingWithComps tw) return "not a recognised rock";
        ThingComp? comp = null;
        foreach (var c in tw.AllComps)
        {
            if (c.GetType() == compType) { comp = c; continue; }
            if (Ticks(c.GetType())) return "another part that ticks: " + c.GetType().Name;
        }
        if (comp == null) return "no emerging-animal part";
        if (gEmerging!(comp) > 0) return "emerging";
        if (gNatural!(comp) > 0) return "natural emergence countdown";
        if (gSustainer!(comp) != null) return "sound playing";
        if (!gCanEmerge!(comp)) return null;
        float threshold = gThreshold!(comp.props);
        return (float)t.HitPoints / t.MaxHitPoints < threshold ? "health below the emerge threshold" : null; // the game's own test
    }

    private static void Unpark(Thing t)
    {
        if (!parked.Remove(t)) return;
        Unparked++;
        if (t.Spawned) Find.TickManager.RegisterAllTickabilityFor(t);
    }

    public static void Damage_Postfix(ThingComp __instance)
    {
        try { var t = __instance.parent; if (t != null && parked.Contains(t) && !Quiet(t)) Unpark(t); }
        catch (Exception e) { Log.ErrorOnce("[BigMapPathing] Dark Ages rocks: " + e.Message, 77140501); }
    }

    /// <summary>From our MapPostTick postfix: every 250 ticks (offset by map) check parked rocks and park quiet ones.</summary>
    public static void MapTick(Map map)
    {
        bool on = S.compatDaRocks && !Aside; // v1.0.27 (audit D26c): standing aside later also gives the rocks their ticks back
        if (!on)
        {
            if (wasOn) { buf.AddRange(parked); foreach (var t in buf) Unpark(t); buf.Clear(); wasOn = false; }
            return;
        }
        wasOn = true;
        if ((Find.TickManager.TicksGame + map.uniqueID * 37) % 250 != 0) return;
        // parked rocks of this map that need ticking again (or left the map)
        foreach (var t in parked) if (t.MapHeld == map || !t.Spawned) buf.Add(t);
        foreach (var t in buf) if (!t.Spawned) parked.Remove(t); else if (!Quiet(t)) Unpark(t);
        buf.Clear();
        NotQuiet.Clear();
        int seen = 0;
        foreach (var d in defs)
            foreach (var t in map.listerThings.ThingsOfDef(d))
            {
                seen++;
                if (parked.Contains(t)) continue;
                string? why = Why(t);
                if (why != null) { NotQuiet.TryGetValue(why, out int n); NotQuiet[why] = n + 1; continue; }
                Find.TickManager.DeRegisterAllTickabilityFor(t);
                parked.Add(t); ParkedTotal++;
            }
        LastSeen = seen;
        if (!loggedOnce) { loggedOnce = true; Log.Message($"[BigMapPathing] Dark Ages rocks, first check: {seen} rocks on the map, {parked.Count} parked" + (NotQuiet.Count > 0 ? "; not parked: " + string.Join(", ", NotQuiet.Select(kv => kv.Value + " " + kv.Key)) : "")); }
    }
}
