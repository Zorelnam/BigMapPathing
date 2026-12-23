using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v1.0.60 (ADR-0096). The world outside the map takes turns. Every tick the game visits every faction, every place on the world map and
/// everybody dead in the world's list, although nearly all of them have nothing to do (end-game colony: 79 factions, 256 places, 565 dead;
/// 0.2 ms, 10% of a quiet tick). The game's own loops stay; they are handed only those whose turn it is:
///  - a place at the tick its own 15-tick update is due, with the count of ticks the game would have there. Between those updates the game
///    does nothing for it but count. Places of a class or with a part that does work every tick, places that hold things that live, and
///    everything that moves keep every tick, and so does every place while the world map is open. Exact, also in the save;
///  - a faction every 15 ticks; its one counter (50 days until its goodwill drifts) then moves by 15. The player's faction and factions with
///    kidnapped people or a predator after someone keep every tick;
///  - the list of the dead, walked only to log errors, every 250 ticks.
/// Ideologies: IdeoTrims. Where another mod hooks what a faction or a place does per tick, that part stands aside.
/// </summary>
public static class WorldTurns
{
    private const int Every = 15, DeadEvery = 250;
    private static readonly Guard Watch = Guard.ForErrors("The world outside the map takes turns");
    private static AccessTools.FieldRef<Faction, int> goodwillTimer = null!;
    private static AccessTools.FieldRef<Faction, List<PredatorThreat>> threats = null!;
    private static AccessTools.FieldRef<WorldObject, int> counted = null!;
    private static AccessTools.FieldRef<List<WorldObject>, int> version = null!;
    private static string factionsAside = "", placesAside = "";

    public static string Status => !Watch.Active ? "off after an error: " + Watch.Tripped
        : $"last tick: {(factionsAside.Length > 0 ? "all factions (hooked by " + factionsAside + ")" : factionsNow.Count + " of " + factionCount + " factions")}, "
          + (placesAside.Length > 0 ? "all places (hooked by " + placesAside + ")" : placesNow.Count + " of " + places + " places");

    public static void Apply(Harmony h)
    {
        goodwillTimer = AccessTools.FieldRefAccess<Faction, int>("naturalGoodwillTimer");
        threats = AccessTools.FieldRefAccess<Faction, List<PredatorThreat>>("predatorThreats");
        counted = AccessTools.FieldRefAccess<WorldObject, int>("tickDelta");
        version = AccessTools.FieldRefAccess<List<WorldObject>, int>("_version");
        // what these do between turns was read in the checked build
        CopyPins.Require("the world takes turns", FactionMethods.Concat(PlaceMethods).Append(AccessTools.Method(typeof(WorldPawns), nameof(WorldPawns.WorldPawnsTick))).ToArray());
        void Swap(Type t, string method, string transpiler) => h.Patch(AccessTools.Method(t, method), transpiler: new HarmonyMethod(typeof(WorldTurns), transpiler));
        Swap(typeof(FactionManager), nameof(FactionManager.FactionManagerTick), nameof(Factions_Transpiler));
        Swap(typeof(WorldObjectsHolder), nameof(WorldObjectsHolder.WorldObjectsHolderTick), nameof(Places_Transpiler));
        Swap(typeof(WorldPawns), nameof(WorldPawns.WorldPawnsTick), nameof(Dead_Transpiler));
        h.Patch(AccessTools.Method(typeof(WorldObjectsHolder), nameof(WorldObjectsHolder.ExposeData)), prefix: new HarmonyMethod(typeof(WorldTurns), nameof(Save_Prefix)));
        CheckOthers();
        LateChecks.Add("the world takes turns", CheckOthers);
    }

    /// <summary>Switched off: the places get the counts the game would have.</summary>
    public static void Off() { Settle(); Forget(); }

    private static MethodBase[] FactionMethods => new MethodBase[] { AccessTools.Method(typeof(Faction), nameof(Faction.FactionTick)), AccessTools.Method(typeof(Faction), "CheckReachNaturalGoodwill"),
        AccessTools.Method(typeof(KidnappedPawnsTracker), nameof(KidnappedPawnsTracker.KidnappedPawnsTrackerTick)) };
    private static MethodBase[] PlaceMethods => new MethodBase[] { AccessTools.Method(typeof(WorldObject), nameof(WorldObject.DoTick)), AccessTools.Method(typeof(WorldObject), "Tick"),
        AccessTools.PropertyGetter(typeof(WorldObject), "UpdateRateTicks"), AccessTools.PropertyGetter(typeof(WorldObject), "UpdateRateTickOffset"), AccessTools.Method(typeof(WorldObjectComp), nameof(WorldObjectComp.CompTick)) };

    private static void CheckOthers()
    {
        string Who(MethodBase[] ms) => string.Join(", ", LateChecks.Others(ms));
        string f = Who(FactionMethods), p = Who(PlaceMethods);
        if ((f != factionsAside && f.Length > 0) || (p != placesAside && p.Length > 0)) Log.Message($"[BigMapPathing] The world takes turns: {(f.Length > 0 ? "factions tick as always, hooked by " + f + ". " : "")}{(p.Length > 0 ? "Places tick as always, hooked by " + p + "." : "")}");
        factionsAside = f; placesAside = p;
    }

    public static IEnumerable<CodeInstruction> Factions_Transpiler(IEnumerable<CodeInstruction> code) => After(code, typeof(WorldTurns), "allFactions", nameof(Factions), 2);
    public static IEnumerable<CodeInstruction> Places_Transpiler(IEnumerable<CodeInstruction> code) => After(code, typeof(WorldTurns), "worldObjects", nameof(Places), 1);
    public static IEnumerable<CodeInstruction> Dead_Transpiler(IEnumerable<CodeInstruction> code) => After(code, typeof(WorldTurns), "pawnsDead", nameof(Dead), 1, "GetEnumerator");

    /// <summary>Puts a call to ours behind every load of that field (followed by a call of <paramref name="next"/>), so the loop walks what ours returns.</summary>
    internal static IEnumerable<CodeInstruction> After(IEnumerable<CodeInstruction> code, Type ours, string field, string call, int want, string? next = null)
    {
        var list = code.ToList();
        var at = Enumerable.Range(0, list.Count).Where(i => list[i].opcode == OpCodes.Ldfld && list[i].operand is FieldInfo f && f.Name == field
            && (next == null || (i + 1 < list.Count && list[i + 1].operand is MethodBase m && m.Name == next))).ToList();
        if (at.Count != want) Log.Warning($"[BigMapPathing] {ours.Name}: the game's own loop runs ({field} is used {at.Count} times in it, {want} expected)");
        else foreach (int i in Enumerable.Reverse(at)) list.Insert(i + 1, new CodeInstruction(OpCodes.Call, AccessTools.Method(ours, call)));
        return list;
    }

    // ---------------- the dead ----------------
    private static readonly HashSet<Pawn> nobody = new(); // bugcheck: ok R8 always empty

    public static HashSet<Pawn> Dead(HashSet<Pawn> dead) => Find.TickManager.TicksGame % DeadEvery == 0 ? dead : nobody;

    // ---------------- factions ----------------
    private static List<Faction>? factionsOf; // bugcheck: ok R8 Forget
    private static int factionsAt = -1, factionCount;
    private static bool[] always = new bool[128];
    private static readonly List<Faction> factionsNow = new(); // bugcheck: ok R8 Forget

    /// <summary>Asked by the loop's condition and its body: worked out once per tick.</summary>
    public static List<Faction> Factions(List<Faction> all)
    {
        int now = Find.TickManager.TicksGame;
        if (now == factionsAt && ReferenceEquals(all, factionsOf)) return factionsNow;
        if (factionsAside.Length > 0 || !Watch.Active) return all;
        try
        {
            int n = all.Count;
            if (now % Every == 0 || n != factionCount || !ReferenceEquals(all, factionsOf))
            {
                if (always.Length < n) always = new bool[n * 2];
                for (int i = 0; i < n; i++) always[i] = all[i].IsPlayer || threats(all[i]).Count > 0 || all[i].kidnapped.KidnappedPawnsListForReading.Count > 0;
                factionCount = n;
            }
            factionsNow.Clear();
            for (int i = 0; i < n; i++)
            {
                if (!always[i])
                {
                    if ((now + i) % Every != 0) continue;
                    if (all[i].HasGoodwill && !all[i].def.permanentEnemy) goodwillTimer(all[i]) += Every - 1; // its own tick adds the last one
                }
                factionsNow.Add(all[i]);
            }
            factionsOf = all; factionsAt = now;
            return factionsNow;
        }
        catch (Exception e) { Watch.Failed(e); return all; }
    }

    // ---------------- places on the world map ----------------
    private struct Place
    {
        public WorldObject o;
        public int offset;   // the game's: its update is due when (tick + offset) can be divided by 15
        public int zero;     // the tick its count of passed ticks was last 0 (only while it takes turns)
        public int comps;
        public bool every;   // ticks every tick: by its kind, or while it holds something that ticks
        public bool holds;
    }

    private static List<WorldObject>? placesOf; // bugcheck: ok R8 Forget
    private static int placesVersion, placesAt, places;
    private static Place[] place = new Place[256];
    private static readonly List<WorldObject> placesNow = new(); // bugcheck: ok R8 Forget
    private static readonly List<IThingHolder> holders = new(); // bugcheck: ok R8 cleared after each use
    private static readonly Dictionary<Type, bool> onlyCounts = new();

    public static List<WorldObject> Places(List<WorldObject> all)
    {
        if (placesAside.Length > 0 || !Watch.Active) return all;
        try
        {
            if (WorldRendererUtility.WorldSelected) { Settle(); placesOf = null; return all; } // every place updates on every tick then
            int now = Find.TickManager.TicksGame;
            if (!ReferenceEquals(all, placesOf) || version(all) != placesVersion || now != placesAt + 1)
            {
                Settle();
                Look(all, now);
            }
            placesAt = now;
            placesNow.Clear();
            for (int i = 0; i < places; i++)
            {
                ref var p = ref place[i];
                bool due = (now + p.offset) % Every == 0;
                if (p.every)
                {
                    placesNow.Add(p.o);
                    if (p.holds && due && !Holds(p.o)) { p.every = p.holds = false; p.zero = now; } // its update now sets the count to 0
                    continue;
                }
                int passed = now - p.zero;
                if (!due && passed <= Every) continue;
                counted(p.o) = passed - 1; // its tick adds the last one
                p.zero = now;
                placesNow.Add(p.o);
                if (p.comps != p.o.AllComps.Count) { p.comps = p.o.AllComps.Count; p.every = !OnlyCounts(p.o); }
                if (!p.every && Holds(p.o)) p.every = p.holds = true;
            }
            return placesNow;
        }
        catch (Exception e) { Watch.Failed(e); return all; }
    }

    private static void Look(List<WorldObject> all, int now)
    {
        int n = all.Count;
        if (place.Length < n) Array.Resize(ref place, n + 64);
        for (int i = 0; i < n; i++)
        {
            var o = all[i];
            bool only = OnlyCounts(o), holds = only && Holds(o);
            place[i] = new Place { o = o, offset = o.HashOffset(), zero = now - 1 - counted(o), comps = o.AllComps.Count, every = !only || holds, holds = holds };
        }
        for (int i = n; i < places; i++) place[i] = default;
        places = n; placesOf = all; placesVersion = version(all);
    }

    /// <summary>Every place gets the count of passed ticks the game would have after the last tick.</summary>
    private static void Settle()
    {
        if (placesOf == null) return;
        for (int i = 0; i < places; i++) if (!place[i].every) counted(place[i].o) = placesAt - place[i].zero;
    }

    public static void Save_Prefix() { if (Scribe.mode == LoadSaveMode.Saving) Settle(); }

    /// <summary>The game was left (GameReset).</summary>
    public static void Forget() { Array.Clear(place, 0, place.Length); places = 0; placesOf = null; factionsOf = null; factionsAt = -1; placesNow.Clear(); factionsNow.Clear(); }

    /// <summary>Between its 15-tick updates the game only counts for it: neither its class nor one of its parts has a per-tick method, and it doesn't move.</summary>
    private static bool OnlyCounts(WorldObject o)
    {
        if (o.def.useDynamicDrawer || !Of(o.GetType())) return false;
        foreach (var c in o.AllComps) if (!Of(c.GetType())) return false;
        return true;

        static bool Of(Type t)
        {
            if (onlyCounts.TryGetValue(t, out bool b)) return b;
            b = typeof(WorldObjectComp).IsAssignableFrom(t) ? AccessTools.Method(t, nameof(WorldObjectComp.CompTick))?.DeclaringType == typeof(WorldObjectComp)
                : AccessTools.Method(t, "Tick")?.DeclaringType == typeof(WorldObject) && AccessTools.PropertyGetter(t, "UpdateRateTicks")?.DeclaringType == typeof(WorldObject)
                  && AccessTools.PropertyGetter(t, "UpdateRateTickOffset")?.DeclaringType == typeof(WorldObject);
            return onlyCounts[t] = b;
        }
    }

    /// <summary>It holds things that tick with it (the same walk as the game's own at the end of WorldObject.DoTick).</summary>
    private static bool Holds(WorldObject o)
    {
        if (o is not IThingHolder h || (o is IThingHolderTickable t && !t.ShouldTickContents)) return false;
        holders.Add(h);
        h.GetChildHolders(holders);
        bool yes = false;
        for (int i = 0; i < holders.Count && !yes; i++)
        {
            var things = holders[i].GetDirectlyHeldThings();
            yes = things != null && things.Count > 0 && !things.dontTickContents && things.Owner is not Map and not Caravan;
        }
        holders.Clear();
        return yes;
    }
}
