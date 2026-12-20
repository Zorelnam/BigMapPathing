using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace BigMapPathing;

/// <summary>
/// v0.99.0 work searches look only at pawns the job can be for (exact; test 2026-12-09 20:19 on the working test base:
/// work searches 1.25 ms/tick, 0.94 of it in work that never found a job).
///
/// Several of the game's work types list "every pawn on the map that ..." as their candidates, and the work search then
/// checks each candidate: feeding patients ("every hungry pawn": all ~900 pawns on a 1000×1000 map are asked how hungry
/// they are, which reads a stat per pawn, 0.9 ms per search, then each hungry wild animal is checked and turned down
/// because it isn't a person), breastfeeding and bottle-feeding babies (the same hungry list, turned down because they
/// aren't babies), tending ("every pawn with any health condition", turned down because nobody the colony looks after).
///
/// For exactly these game work types (not subclasses from mods), the candidate list is built with the tests that the
/// game's own job check applies first and that depend only on the candidate (person/animal, baby, should be fed /
/// should be tended by the player, can suckle), in the game's order. Every candidate left out would be turned down by
/// the job check anyway, before it does anything else, so the search finds the same job (the same pawn, the nearest
/// first, ties to the earliest in the list). Only inside the colonists' work search (JobGiver_Work), which never forces.
/// Self-check: now and then the game's own list is built too, and every pawn we left out is put to the game's job check.
/// Stands aside per work type if another mod patches its job check or the list.
/// </summary>
public static class WorkScanFilter
{
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    public static readonly Guard Guard = MakeGuard();
    public static long Searches, LeftOut, Kept;
    public static string AsideBy = "";

    private enum Kind { FeedPatient, Suckle, Tend }
    private static readonly Dictionary<Type, Kind> kinds = new();
    private static readonly Dictionary<Type, List<Thing>> lists = new(); // emptied on game reset (GameReset.Fields)
    private static int inWorkSearch;

    private static Guard MakeGuard()
    {
        var g = Guard.Add("Work searches look only at pawns the job can be for");
        g.StatusText = () => !S.workScanFilter ? "off in settings" : !g.Active ? "turned itself off: " + g.Tripped
            : (kinds.Count == 0 ? "no work type recognised" : $"on for {kinds.Count} work types") + (AsideBy.Length > 0 ? "; standing aside: " + AsideBy : "")
              + (S.selfChecks ? $", {g.Checks} self-checks passed" : "");
        return g;
    }

    public static string Status => Guard.StatusText!() + $"; {Searches:N0} searches, {LeftOut:N0} pawns left out, {Kept:N0} kept";

    public static void Apply(Harmony h) => LongEventHandler.ExecuteWhenFinished(() =>
    {
        try { ApplyNow(h); }
        catch (Exception e) { AsideBy = "setup failed: " + e.Message; Log.Warning("[BigMapPathing] Work search pawn filter off: " + e.Message); }
    });

    private static MethodInfo? M(Type t, string name) => AccessTools.DeclaredMethod(t, name);

    private static void ApplyNow(Harmony h)
    {
        SbcCompat.Register();
        var scanner = typeof(WorkGiver_Scanner);
        var hungry = AccessTools.PropertyGetter(typeof(MapPawns), nameof(MapPawns.SpawnedHungryPawns));
        var scanHas = M(scanner, nameof(WorkGiver_Scanner.HasJobOnThing));
        // what each recognised work type's job check runs through (any other mod's patch there → that type stands aside)
        var watch = new List<(Type type, Kind kind, MethodBase?[] methods)>
        {
            (typeof(WorkGiver_FeedPatient), Kind.FeedPatient, new MethodBase?[] { M(typeof(WorkGiver_FeedPatient), "HasJobOnThing"), M(typeof(WorkGiver_FeedPatient), "PotentialWorkThingsGlobal"), hungry }),
            (typeof(WorkGiver_Breastfeed), Kind.Suckle, new MethodBase?[] { scanHas, M(typeof(WorkGiver_Breastfeed), "JobOnThing"), M(typeof(WorkGiver_Breastfeed), "PotentialWorkThingsGlobal"), hungry,
                M(typeof(ChildcareUtility), "CanMomAutoBreastfeedBabyNow"), M(typeof(ChildcareUtility), "CanMomBreastfeedBabyNow"), M(typeof(ChildcareUtility), "CanSuckleNow") }),
            (typeof(WorkGiver_BottleFeedBaby), Kind.Suckle, new MethodBase?[] { scanHas, M(typeof(WorkGiver_BottleFeedBaby), "JobOnThing"), M(typeof(WorkGiver_FeedBabyManually), "PotentialWorkThingsGlobal"), hungry,
                M(typeof(WorkGiver_FeedBabyManually), "CanCreateManualFeedingJob") }),
            (typeof(WorkGiver_TendOther), Kind.Tend, new MethodBase?[] { M(typeof(WorkGiver_Tend), "HasJobOnThing"), M(typeof(WorkGiver_TendOther), "HasJobOnThing"), M(typeof(WorkGiver_Tend), "PotentialWorkThingsGlobal") }),
            (typeof(WorkGiver_TendOtherUrgent), Kind.Tend, new MethodBase?[] { M(typeof(WorkGiver_Tend), "HasJobOnThing"), M(typeof(WorkGiver_TendOther), "HasJobOnThing"), M(typeof(WorkGiver_TendOtherUrgent), "HasJobOnThing"), M(typeof(WorkGiver_Tend), "PotentialWorkThingsGlobal") }),
            (typeof(WorkGiver_TendOther_Humanlike), Kind.Tend, new MethodBase?[] { M(typeof(WorkGiver_Tend), "HasJobOnThing"), M(typeof(WorkGiver_TendOther), "HasJobOnThing"), M(typeof(WorkGiver_TendOther_Humanlike), "HasJobOnThing"), M(typeof(WorkGiver_TendOther_Humanlike), "PotentialWorkThingsGlobal") }),
            (typeof(WorkGiver_TendOther_Animal), Kind.Tend, new MethodBase?[] { M(typeof(WorkGiver_Tend), "HasJobOnThing"), M(typeof(WorkGiver_TendOther), "HasJobOnThing"), M(typeof(WorkGiver_TendOther_Animal), "HasJobOnThing"), M(typeof(WorkGiver_TendOther_Animal), "PotentialWorkThingsGlobal") }),
        };
        var aside = new List<string>();
        foreach (var (type, kind, methods) in watch)
        {
            if (methods.Any(m => m == null)) { aside.Add(type.Name + " (game code not found)"); continue; }
            var others = Foreign(type, methods);
            if (others.Count > 0) { aside.Add(type.Name + " (patched by " + string.Join(", ", others) + ")"); continue; }
            kinds[type] = kind;
        }
        AsideBy = string.Join("; ", aside);
        if (kinds.Count == 0) return;
        h.Patch(AccessTools.Method(typeof(JobGiver_Work), nameof(JobGiver_Work.TryIssueJobPackage)),
            prefix: new HarmonyMethod(typeof(WorkScanFilter), nameof(Work_Prefix)) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(WorkScanFilter), nameof(Work_Finalizer)));
        var hungryPre = new HarmonyMethod(typeof(WorkScanFilter), nameof(Hungry_Prefix)) { priority = Priority.First - 1 };
        h.Patch(M(typeof(WorkGiver_FeedPatient), "PotentialWorkThingsGlobal"), prefix: hungryPre);
        h.Patch(M(typeof(WorkGiver_Breastfeed), "PotentialWorkThingsGlobal"), prefix: hungryPre);
        h.Patch(M(typeof(WorkGiver_FeedBabyManually), "PotentialWorkThingsGlobal"), prefix: hungryPre);
        var tendPost = new HarmonyMethod(typeof(WorkScanFilter), nameof(Tend_Postfix)) { priority = Priority.Last };
        h.Patch(M(typeof(WorkGiver_Tend), "PotentialWorkThingsGlobal"), postfix: tendPost);
        h.Patch(M(typeof(WorkGiver_TendOther_Humanlike), "PotentialWorkThingsGlobal"), postfix: tendPost);
        h.Patch(M(typeof(WorkGiver_TendOther_Animal), "PotentialWorkThingsGlobal"), postfix: tendPost);
        LateChecks.Add("work search pawn filter", () =>
        {
            var late = new List<string>();
            foreach (var (type, _, methods) in watch)
            {
                if (!kinds.ContainsKey(type)) continue;
                var others = Foreign(type, methods);
                if (others.Count == 0) continue;
                kinds.Remove(type);
                late.Add(type.Name + " (patched by " + string.Join(", ", others) + ")");
            }
            if (late.Count == 0) return;
            AsideBy = string.Join("; ", new[] { AsideBy }.Concat(late).Where(x => x.Length > 0));
            Log.Message("[BigMapPathing] Work search pawn filter stands aside (seen at game start) for: " + string.Join("; ", late));
        });
        Log.Message($"[BigMapPathing] Work search pawn filter: {kinds.Count} work types" + (AsideBy.Length > 0 ? "; standing aside: " + AsideBy : ""));
    }

    /// <summary>v0.99.5: other mods' patches that a Compatibility-tab entry has checked and found compatible with this
    /// filter, per work type (each only restricts the job check or adds candidates after our list is built, and the
    /// self-check still compares with the patched job check). Filled by the compatibility code, never by mod name here.</summary>
    public static readonly Dictionary<Type, HashSet<string>> ReviewedOwners = new();

    private static List<string> Foreign(Type type, MethodBase?[] methods)
    {
        var others = LateChecks.Others(methods);
        if (ReviewedOwners.TryGetValue(type, out var ok)) others.RemoveAll(ok.Contains);
        return others;
    }

    public static void Work_Prefix() { if (UnityData.IsInMainThread) { inWorkSearch++; searchSerial++; } }
    // v1.0.25 (audit C1-17): breastfeeding and bottle feeding filter the same candidates the same way (the suckle test
    // depends only on the baby); within one work search the second reuses the first's result. Nothing the two filters
    // read changes between them: the givers in between only search.
    private static int searchSerial, suckleSerial = -1;
    private static Map? suckleMap;
    private static readonly List<Thing> suckleList = new();
    public static Exception? Work_Finalizer(Exception? __exception) { if (UnityData.IsInMainThread && inWorkSearch > 0) inWorkSearch--; return __exception; }

    private static bool On(WorkGiver_Scanner w, out Kind kind)
    {
        kind = default;
        return inWorkSearch > 0 && S.workScanFilter && Guard.Active && UnityData.IsInMainThread && kinds.TryGetValue(w.GetType(), out kind);
    }

    /// <summary>The candidate tests the game's job check applies first, depending only on the candidate.</summary>
    private static bool MayHaveJob(WorkGiver_Scanner w, Kind kind, Pawn p)
    {
        switch (kind)
        {
            case Kind.FeedPatient:
                // WorkGiver_FeedPatient.HasJobOnThing: humanlikes/animals only (per def), not a baby, hungry, should be fed
                if (w.def.feedHumanlikesOnly && !p.RaceProps.Humanlike) return false;
                if (w.def.feedAnimalsOnly && !p.IsAnimal) return false;
                if (p.DevelopmentalStage.Baby()) return false;
                return FeedPatientUtility.ShouldBeFed(p);
            case Kind.Suckle:
                // Breastfeed: JobOnThing → CanMomAutoBreastfeedBabyNow → CanMomBreastfeedBabyNow → CanSuckleNow → CanSuckle;
                // bottle-feed: JobOnThing → CanCreateManualFeedingJob → CanSuckle first
                return ChildcareUtility.CanSuckle(p, out _);
            default:
                // WorkGiver_Tend.HasJobOnThing: ... && ShouldBeTendedNowByPlayer(p) && ...
                return HealthAIUtility.ShouldBeTendedNowByPlayer(p);
        }
    }

    /// <summary>FeedPatient / Breastfeed / bottle-feed: the game returns map.mapPawns.SpawnedHungryPawns (every spawned
    /// pawn, in order, that IsHungry). Same order, only the pawns that also pass the job check's first tests.</summary>
    public static bool Hungry_Prefix(WorkGiver_Scanner __instance, Pawn pawn, ref IEnumerable<Thing> __result, bool __runOriginal)
    {
        if (!__runOriginal || !On(__instance, out Kind kind)) return true;
        try
        {
            var all = pawn.Map.mapPawns.AllPawnsSpawned;
            var mine = ListFor(__instance);
            if (kind == Kind.Suckle && suckleSerial == searchSerial && ReferenceEquals(suckleMap, pawn.Map)) mine.AddRange(suckleList);
            else
            {
                for (int i = 0; i < all.Count; i++)
                {
                    Pawn p = all[i];
                    if (MayHaveJob(__instance, kind, p) && FeedPatientUtility.IsHungry(p)) mine.Add(p);
                }
                if (kind == Kind.Suckle) { suckleList.Clear(); suckleList.AddRange(mine); suckleSerial = searchSerial; suckleMap = pawn.Map; }
            }
            Searches++; Kept += mine.Count; LeftOut += all.Count - mine.Count;
            if (Guard.Due() && !Check(__instance, pawn, pawn.Map.mapPawns.SpawnedHungryPawns, mine))
            {
                __result = pawn.Map.mapPawns.SpawnedHungryPawns;
                return false;
            }
            __result = mine;
            return false;
        }
        catch (Exception e) { Guard.Trip("error: " + e.Message); return true; }
    }

    /// <summary>Tend: the game's list of pawns with any health condition, filtered the same way (order kept).</summary>
    public static void Tend_Postfix(WorkGiver_Scanner __instance, Pawn pawn, ref IEnumerable<Thing> __result)
    {
        if (__result == null || !On(__instance, out Kind kind)) return;
        try
        {
            var mine = ListFor(__instance);
            int n = 0;
            if (__result is List<Pawn> lp) // v1.0.25 (audit C1-17): no boxed enumerator for the game's usual list
            {
                n = lp.Count;
                for (int i = 0; i < lp.Count; i++) if (MayHaveJob(__instance, kind, lp[i])) mine.Add(lp[i]);
            }
            else
                foreach (var t in __result)
                {
                    n++;
                    if (t is Pawn p && MayHaveJob(__instance, kind, p)) mine.Add(p);
                    else if (t is not Pawn) mine.Add(t);
                }
            Searches++; Kept += mine.Count; LeftOut += n - mine.Count;
            if (Guard.Due() && !Check(__instance, pawn, __result, mine)) return;
            __result = mine;
        }
        catch (Exception e) { Guard.Trip("error: " + e.Message); }
    }

    private static List<Thing> ListFor(WorkGiver_Scanner w)
    {
        var t = w.GetType();
        if (!lists.TryGetValue(t, out var l)) lists[t] = l = new List<Thing>();
        l.Clear();
        return l;
    }

    /// <summary>Ours must be the game's list in order minus pawns the game's own job check turns down.</summary>
    private static bool Check(WorkGiver_Scanner w, Pawn worker, IEnumerable<Thing> game, List<Thing> mine)
    {
        int j = 0;
        foreach (var t in game)
        {
            if (j < mine.Count && ReferenceEquals(mine[j], t)) { j++; continue; }
            if (w.HasJobOnThing(worker, t, false))
            {
                Guard.Trip($"{w.def.defName}: left out {t.LabelShort} but the game's job check accepts it for {worker.LabelShort}");
                return false;
            }
        }
        if (j != mine.Count)
        {
            Guard.Trip($"{w.def.defName}: our list has {mine.Count - j} pawns that aren't in the game's list (or out of order)");
            return false;
        }
        return true;
    }
}
