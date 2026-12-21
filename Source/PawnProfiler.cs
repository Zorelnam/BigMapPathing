using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace BigMapPathing;

/// <summary>
/// Pawn tick profile (scope "pawns" → profile_pawns.csv). Root totals are split by
/// who the pawn is (colonist, wild animal, ...); inner steps are summed over all pawns.
/// Steps follow Pawn.Tick / TickInterval / TickRare in the 1.7 source.
/// </summary>
public static class PawnProfiler
{
    public static Profiler.Scope Scope = null!;
    public static string Status => Scope?.Status ?? "not applied";

    public static string Category(object? o)
    {
        if (o is not Pawn p) return "?";
        var race = p.RaceProps;
        bool player = p.Faction != null && p.Faction.IsPlayer;
        if (race.Humanlike) return player ? "colonist" : (p.Faction == null ? "factionless humanlike" : "other humanlike");
        if (race.Animal) return player ? "colony animal" : (p.Faction == null ? "wild animal" : "other-faction animal");
        if (race.IsMechanoid) return player ? "colony mech" : "other mech";
        return player ? "colony other" : "other";
    }

    public static string TargetName(int t) => t == 1 ? "hostile pawns" : t == 2 ? "all non-colonist pawns" : "colonists";

    private static bool Measured(Pawn p)
    {
        switch (BigMapPathingMod.Settings.detailTarget)
        {
            case 1: { var f = Faction.OfPlayerSilentFail; return f != null && !p.IsColonist && p.HostileTo(f); }
            case 2: return !p.IsColonist;
            default: return p.IsColonist;
        }
    }

    public static void Apply(Harmony h)
    {
        var s = Scope = Profiler.NewScope("pawns", "profile_pawns.csv", () => BigMapPathingMod.Settings.profilePawns);
        void All(int d, string type, string method, string? label = null) => Profiler.AddAll(h, s, d, type, method, label);

        // Roots, split by pawn category.
        // With detailed profiling on, inner timers measure colonists only (that's what we're looking into).
        // v0.29: which pawns the inner timers measure is switchable in game (colonists / hostiles / all others).
        Func<object?, bool>? colonistsOnly = BigMapPathingMod.Settings.profileDetail ? (o => o is Pawn p && Measured(p)) : null;
        Profiler.AddRoot(h, s, "Pawn.Tick", AccessTools.Method(typeof(Pawn), "Tick"), Category, colonistsOnly);
        Profiler.AddRoot(h, s, "Pawn.TickInterval", AccessTools.Method(typeof(Pawn), "TickInterval"), Category, colonistsOnly);
        Profiler.AddRoot(h, s, "Pawn.TickRare", AccessTools.Method(typeof(Pawn), nameof(Pawn.TickRare)), Category, colonistsOnly);

        WildlifeLod.SlotLight = Profiler.Manual(s, 1, "Wildlife LOD: light ticks (full Pawn.Tick skipped)");
        WildlifeLod.SlotLightMoving = Profiler.Manual(s, 1, "Wildlife LOD: light ticks while walking");
        WildlifeLod.SlotHostile = Profiler.Manual(s, 1, "Hostile LOD: light ticks (far-away hostiles)");
        foreach (WildlifeLod.Reject r in System.Enum.GetValues(typeof(WildlifeLod.Reject)))
            WildlifeLod.RejectSlots[(int)r] = Profiler.Manual(s, 2, "LOD not applied (wild animal): " + r);

        // v0.11: always-on timers for colony-scale systems,
        // to see which of those ideas would pay off on this save. Cheap: each is called a few times per tick.
        All(1, "RegionListersUpdater", "DeregisterInRegions", "[idea] RegionListersUpdater.DeregisterInRegions (pawn moves)");
        All(1, "RegionListersUpdater", "RegisterInRegions", "[idea] RegionListersUpdater.RegisterInRegions (pawn moves)");
        All(1, "ReservationManager", "CanReserve", "[idea] ReservationManager.CanReserve");
        All(1, "ReservationManager", "IsReservedByAnyoneOf", "[idea] ReservationManager.IsReservedByAnyoneOf");
        All(1, "ReservationManager", "FirstRespectedReserver", "[idea] ReservationManager.FirstRespectedReserver");
        All(1, "JobGiver_Work", "TryIssueJobPackage", "[idea] JobGiver_Work.TryIssueJobPackage (work search)");
        All(1, "Need_Beauty", "CurrentInstantBeauty", "[idea] Need_Beauty.CurrentInstantBeauty");
        All(1, "StoreUtility", "TryFindBestBetterStoreCellFor", "[idea] StoreUtility.TryFindBestBetterStoreCellFor (hauling)");
        // v1.0.10: "pawns held in containers" walks every container on the map (~2 ms on the end-game colony); who asks how often
        All(1, "MapPawns", "get_AllPawnsUnspawned", "[idea] MapPawns.AllPawnsUnspawned (walks every container on the map; calls from pawn ticks)");
        // v1.0.11, from the end-game colony and the ideas doc: faction relation lookups walk the faction's relation list
        // (78 factions there), the wealth recount, and the two costliest mod ticks found (a leveling component ~0.3 ms per
        // rare tick, a drone station ~0.26 ms per tick) with the mod methods they call
        All(1, "WealthWatcher", "ForceRecount", "[idea] WealthWatcher.ForceRecount (wealth recount)");
        // v1.0.14: items were ~26 of the recount's ~35-50 ms: valuing them vs finding them (the rest of CalculateWealthItems)
        All(2, "Thing", "get_MarketValue", "Thing.MarketValue (one item valued, any caller inside pawn ticks)"); // v1.0.29 (audit F15): honest label
        // v1.0.18: ideas from the 2026-12-19 mod updates (claude/mod-updates-2026-12-19.md), timed wherever they run
        void Always(int d, string type, string method, string label) => Profiler.AddAlways(h, s, d, type, method, label);
        Always(1, "WealthWatcher", "ForceRecount", "[idea v1.0.18] WealthWatcher.ForceRecount (every recount, wherever it runs)");
        // v1.0.13: the recount took ~40 ms on the end-game colony: which part. v1.0.29 (audit F15): timed wherever the
        // recount runs, so they add up to the line above (they were pawn-tick-only)
        Always(2, "WealthWatcher", "CalculateWealthItems", "WealthWatcher.CalculateWealthItems");
        Always(2, "WealthWatcher", "CalculateWealthFloors", "WealthWatcher.CalculateWealthFloors");
        Always(2, "WealthWatcher", "GetEquipmentApparelAndInventoryWealth", "WealthWatcher.GetEquipmentApparelAndInventoryWealth");
        Always(3, "StatWorker_MarketValue", "GetValueUnfinalized", "StatWorker_MarketValue.GetValueUnfinalized");
        Always(3, "StatWorker_MarketValue", "CalculableRecipe", "StatWorker_MarketValue.CalculableRecipe");
        IdeaProbes.ApplyWealth(h, s);
        Always(1, "WorldObjectsHolder", "WorldObjectsHolderTick", "[idea v1.0.18] WorldObjectsHolder.WorldObjectsHolderTick (world map objects)");
        Always(2, "WorldObject", "DoTick", "  WorldObject.DoTick (one world object: settlements, sites, caravans)");
        Always(1, "QuestManager", "QuestManagerTick", "[idea v1.0.18] QuestManager.QuestManagerTick");
        Always(1, "QuestManager", "IsReservedByAnyQuest", "[idea v1.0.18] QuestManager.IsReservedByAnyQuest");
        Always(1, "QuestUtility", "IsBorrowedByAnyFaction", "[idea v1.0.18] QuestUtility.IsBorrowedByAnyFaction");
        Always(1, "IdeoUtility", "GetStyleDominanceFromCellsCenteredOn", "[idea v1.0.18] IdeoUtility.GetStyleDominanceFromCellsCenteredOn (room style scan)");
        Always(1, "ListerHaulables", "ListerHaulablesTick", "[idea v1.0.18] ListerHaulables.ListerHaulablesTick (haulables upkeep)");
        Always(2, "ListerHaulables", "CellsCheckTick", "  ListerHaulables.CellsCheckTick (storage cells re-checked)");
        Always(1, "WorkGiver_DoBill", "JobOnThing", "[idea v1.0.18] WorkGiver_DoBill.JobOnThing (all calls)");
        IdeaProbes.ApplyBillRepeat(h, s);
        var inside = new System.Collections.Generic.HashSet<MethodBase>();
        foreach (var (typeName, method) in new[] { ("IsekaiComponent", "CompTickRare"), ("Building_DroneStationSpecialGraphics", "Tick") })
        {
            var type = GenTypes.AllTypes.FirstOrDefault(t => t.Name == typeName);
            var m = type == null ? null : AccessTools.Method(type, method);
            if (m?.DeclaringType != null && m.DeclaringType != m.ReflectedType) m = AccessTools.DeclaredMethod(m.DeclaringType, method, Type.EmptyTypes) ?? m; // patch the class that has the body (v1.0.13)
            if (m == null || m.IsAbstract) continue;
            Profiler.Add(h, s, 1, $"[idea] {m.DeclaringType?.Name}.{method} [{m.DeclaringType?.Assembly.GetName().Name}]", m);
            WorldPawnTrims.Callees(h, s, m, 2, inside, 3);
        }
        All(1, "SituationalThoughtHandler", "UpdateAllMoodThoughts", "[idea] SituationalThoughtHandler.UpdateAllMoodThoughts");
        All(1, "RCellFinder", "TryFindBestExitSpot", "[idea] RCellFinder.TryFindBestExitSpot (pawns leaving)");
        All(1, "PawnUtility", "EnemiesAreNearby", "[idea] PawnUtility.EnemiesAreNearby (100-tick enemy scan)");
        All(1, "JobGiver_GetFood", "TryGiveJob", "[idea] JobGiver_GetFood.TryGiveJob (food search)");
        All(1, "WorkGiver_DoBill", "TryFindBestBillIngredients", "[idea] WorkGiver_DoBill.TryFindBestBillIngredients (bill ingredients)");
        All(1, "CellFinder", "TryFindRandomReachableCellNearPosition", "[idea] CellFinder.TryFindRandomReachableCellNearPosition (swarms)");
        // v0.88: inside the wild-animal food search (150-470 ms stalls on Dec 8), named in the hitch log
        All(2, "FoodUtility", "BestFoodSourceOnMap", "  [idea] FoodUtility.BestFoodSourceOnMap");
        All(2, "FoodUtility", "BestPawnToHuntForPredator", "  [idea] FoodUtility.BestPawnToHuntForPredator (predator hunt pick)");
        All(2, "JobGiver_GetFood", "TryFindFishJob", "  [idea] JobGiver_GetFood.TryFindFishJob (fishing)");
        All(3, "GenClosest", "RegionwiseBFSWorker", "    [idea] GenClosest.RegionwiseBFSWorker (nearby regions)");
        All(3, "GenClosest", "ClosestThing_Global", "    [idea] GenClosest.ClosestThing_Global (whole map)");
        All(3, "GenClosest", "EarlyOutSearch", "    [idea] GenClosest.EarlyOutSearch");
        // v0.88.1: other mods' hooks on the food search (the whole-map search inside it isn't vanilla for wild animals)
        Profiler.AddPatchesOf(h, s, 2, AccessTools.Method(typeof(RimWorld.JobGiver_GetFood), "TryGiveJob"), "JobGiver_GetFood.TryGiveJob");
        Profiler.AddPatchesOf(h, s, 2, AccessTools.Method(typeof(RimWorld.FoodUtility), nameof(RimWorld.FoodUtility.BestFoodSourceOnMap)), "FoodUtility.BestFoodSourceOnMap");
        Profiler.AddPatchesOf(h, s, 2, AccessTools.Method(typeof(RimWorld.FoodUtility), nameof(RimWorld.FoodUtility.TryFindBestFoodSourceFor)), "FoodUtility.TryFindBestFoodSourceFor");
        Profiler.AddPatchesOf(h, s, 3, AccessTools.Method(typeof(GenClosest), nameof(GenClosest.ClosestThingReachable)), "GenClosest.ClosestThingReachable");

        if (!BigMapPathingMod.Settings.profileDetail)
        {
            Profiler.Finish(s);
            return; // detailed timers off (the idea timers above stay on with the pawn profiler: see open.md about removing them, audit F27)
        }

        // v0.34: time of the measured pawns' whole Tick / TickInterval split by the job they're doing
        // (sleeping, idle, hauling, fighting...), to see which jobs make colonist ticks expensive.
        jobScope = s;
        h.Patch(AccessTools.Method(typeof(Pawn), "Tick"), prefix: new HarmonyMethod(typeof(PawnProfiler), nameof(Job_Prefix)) { priority = Priority.First - 2 },
            finalizer: new HarmonyMethod(typeof(PawnProfiler), nameof(Job_Finalizer)) { priority = Priority.Last + 2 });
        h.Patch(AccessTools.Method(typeof(Pawn), "TickInterval"), prefix: new HarmonyMethod(typeof(PawnProfiler), nameof(Job_Prefix)) { priority = Priority.First - 2 },
            finalizer: new HarmonyMethod(typeof(PawnProfiler), nameof(JobI_Finalizer)) { priority = Priority.Last + 2 });

        // ---- Pawn.Tick (every tick) ----
        All(1, "ThingWithComps", "Tick", "ThingWithComps.Tick (comps)");
        All(1, "Pawn_PathFollower", "PatherTick");
        All(2, "Pawn_PathFollower", "TryEnterNextPathCell");
        All(2, "Pawn_PathFollower", "SetupMoveIntoNextCell");
        All(2, "Pawn_PathFollower", "NeedNewPath");
        All(2, "Pawn_PathFollower", "TrySetNewPath");
        All(2, "Pawn_PathFollower", "GenerateNewPathRequest");
        All(1, "VerbTracker", "VerbsTick");
        All(1, "Pawn_RopeTracker", "RopingTick");
        All(1, "Pawn_FlightTracker", "FlightTick");
        All(1, "Pawn_NativeVerbs", "NativeVerbsTick");
        All(1, "Pawn_StanceTracker", "StanceTrackerTick");
        All(1, "Pawn_JobTracker", "JobTrackerTick");
        All(2, "JobDriver", "DriverTick");
        All(2, "Pawn_JobTracker", "TryFindAndStartJob");
        All(3, "Pawn_JobTracker", "DetermineNextJob");
        All(2, "Pawn_JobTracker", "CheckForJobOverride");
        All(1, "Pawn_HealthTracker", "HealthTick");
        All(1, "Pawn_EquipmentTracker", "EquipmentTrackerTick");
        All(1, "Pawn_AbilityTracker", "AbilitiesTick");
        All(1, "Pawn_InventoryTracker", "InventoryTrackerTick");
        All(1, "Pawn_GeneTracker", "GeneTrackerTick");
        All(1, "Pawn_MutantTracker", "MutantTrackerTick");
        All(1, "BloodRainUtility", "BloodRainTick");
        All(1, "Sustainer", "Maintain", "Sustainer.Maintain (sounds)");
        All(1, "PawnRenderer", "EffectersTick");
        All(1, "Pawn_DrawTracker", "DrawTrackerTick");
        All(1, "Pawn_RotationTracker", "RotationTrackerTick");
        All(1, "Pawn_CallTracker", "CallTrackerTick");
        All(1, "Pawn_MindState", "MindStateTick");
        All(2, "HediffSet", "DirtyCache");

        // ---- Pawn.TickInterval (every few ticks, animals every 15) ----
        All(1, "ThingWithComps", "TickInterval", "ThingWithComps.TickInterval (comps)");
        All(1, "Pawn_JobTracker", "JobTrackerTickInterval");
        // v0.25: other mods' patches on the pawn tick paths (a 30-47 ms colonist job-tracker tick was untimed).
        Profiler.AddPatchesOf(h, s, 2, AccessTools.Method(typeof(Pawn_JobTracker), nameof(Pawn_JobTracker.JobTrackerTickInterval)), "JobTrackerTickInterval");
        Profiler.AddPatchesOf(h, s, 2, AccessTools.Method(typeof(Pawn_JobTracker), "CheckForJobOverride"), "CheckForJobOverride");
        Profiler.AddPatchesOf(h, s, 1, AccessTools.Method(typeof(Pawn), "TickInterval"), "Pawn.TickInterval");
        Profiler.AddPatchesOf(h, s, 1, AccessTools.Method(typeof(Pawn), "Tick"), "Pawn.Tick");
        All(1, "Pawn_HealthTracker", "HealthTickInterval");
        All(1, "Pawn_MindState", "MindStateTickInterval");
        All(1, "Pawn_CarryTracker", "CarryHandsTickInterval");
        All(1, "Pawn_NeedsTracker", "NeedsTrackerTickInterval");
        All(1, "Pawn_ApparelTracker", "ApparelTrackerTickInterval");
        All(1, "Pawn_InteractionsTracker", "InteractionsTrackerTickInterval");
        All(1, "Pawn_CallTracker", "CallTrackerTickInterval");
        All(1, "Pawn_SkillTracker", "SkillsTickInterval");
        All(1, "Pawn_DraftController", "DraftControllerTickInterval");
        All(1, "Pawn_RelationsTracker", "RelationsTrackerTickInterval");
        All(1, "Pawn_PsychicEntropyTracker", "PsychicEntropyTrackerTickInterval");
        All(1, "Pawn_GuestTracker", "GuestTrackerTickInterval");
        All(1, "Pawn_IdeoTracker", "IdeoTrackerTickInterval");
        All(1, "Pawn_GeneTracker", "GeneTrackerTickInterval");
        All(1, "Pawn_RoyaltyTracker", "RoyaltyTrackerTickInterval");
        All(1, "Pawn_StyleTracker", "StyleTrackerTickInterval");
        All(1, "Pawn_StyleObserverTracker", "StyleObserverTickInterval");
        All(1, "Pawn_SurroundingsTracker", "SurroundingsTrackerTickInterval");
        All(1, "Pawn_LearningTracker", "LearningTickInterval");
        All(1, "PollutionUtility", "PawnPollutionTickInterval");
        All(1, "Pawn_AgeTracker", "AgeTickInterval");
        All(1, "Pawn_RecordsTracker", "RecordsTickInterval");
        All(1, "Pawn_StoryTracker", "StoryTrackerTickInterval");

        // ---- Pawn.TickRare (every 250 ticks) ----
        All(1, "Pawn_ApparelTracker", "ApparelTrackerTickRare");
        All(1, "Pawn_TrainingTracker", "TrainingTrackerTickRare");
        All(1, "GenTemperature", "PushHeat");

        // ---- v0.13 colonist deep dive: every work giver, job giver, need and thought worker override ----
        void Overrides(Type baseType, int depth, params string[] methods)
        {
            foreach (Type t in baseType.AllSubclassesNonAbstract().OrderBy(t => t.FullName))
                foreach (string mn in methods)
                {
                    MethodInfo? m = null;
                    try { m = t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly).FirstOrDefault(x => x.Name == mn && !x.IsAbstract); }
                    catch { }
                    if (m == null) continue;
                    Profiler.Add(h, s, depth, $"{t.Name}.{mn} [{t.Assembly.GetName().Name}]", m);
                }
        }
        Overrides(typeof(RimWorld.WorkGiver_Scanner), 3, "PotentialWorkThingsGlobal", "PotentialWorkCellsGlobal", "HasJobOnThing", "HasJobOnCell", "ShouldSkip");
        Overrides(typeof(Verse.AI.ThinkNode_JobGiver), 3, "TryGiveJob");
        // v1.0.5: job choice scoring (WOWGAG idea: the priority sorter re-scores every candidate after each failure) and
        // the mood total, to size those ideas on the end-game colony
        All(2, "ThinkNode_PrioritySorter", "TryIssueJobPackage", "ThinkNode_PrioritySorter.TryIssueJobPackage (job choice)");
        Overrides(typeof(Verse.AI.ThinkNode), 3, "GetPriority");
        All(2, "ThoughtHandler", "TotalMoodOffset", "ThoughtHandler.TotalMoodOffset (mood total)");
        Overrides(typeof(RimWorld.Need), 2, "NeedInterval");
        Overrides(typeof(RimWorld.ThoughtWorker), 3, "CurrentStateInternal", "CurrentSocialStateInternal");
        All(2, "GenClosest", "ClosestThingReachable");
        All(2, "GenClosest", "ClosestThing_Global_Reachable");
        All(2, "Reachability", "CanReach");
        All(2, "StoreUtility", "TryFindBestBetterStorageFor");
        // v1.0.9: corpse hauling costs ~1 ms per scan with 191 corpses that never get a job: which step refuses them
        All(2, "WorkGiver_HaulCorpses", "JobOnThing", "WorkGiver_HaulCorpses.JobOnThing (corpse hauling check)");
        All(3, "PhysicalInteractionReservationManager", "FirstReserverOf");
        All(3, "HaulAIUtility", "PawnCanAutomaticallyHaulFast");
        All(3, "HaulAIUtility", "HaulToStorageJob");
        All(2, "ForbidUtility", "IsForbidden");
        All(2, "PawnUtility", "PawnBlockingPathAt");
        All(2, "JobUtility", "TryStartErrorRecoverJob");

        Profiler.Finish(s);
    }

    private static Profiler.Scope? jobScope;
    private static readonly System.Collections.Generic.Dictionary<(Verse.JobDef?, bool, int), Profiler.Slot> jobSlots = new(); // bugcheck: ok R1 job defs, filled while profiling

    public static void Job_Prefix(Pawn __instance, bool __runOriginal, out Profiler.St __state)
    {
        __state = default;
        if (!__runOriginal || jobScope == null || !jobScope.Enabled() || !UnityData.IsInMainThread) return;
        // v1.0.29 (audit F13): the pawn root just ran the same filter before its own start stamp; reuse its answer
        if (Profiler.ActiveScope == jobScope.Id) { if (Profiler.InnerSuppressed) return; }
        else { try { if (!Measured(__instance)) return; } catch { return; } }
        __state.O = __instance?.CurJobDef; // the job the tick started with (a new job found in this tick is billed to the old one)
        __state.NT = Profiler.CntThing; __state.NM = Profiler.CntTimer; __state.NI = Profiler.CntIdle; Profiler.CntTimer++;
        __state.A = GC.GetAllocatedBytesForCurrentThread();
        __state.T = System.Diagnostics.Stopwatch.GetTimestamp();
    }

    public static Exception? Job_Finalizer(Pawn __instance, Profiler.St __state, Exception? __exception) => JobRecord(__instance, __state, __exception, "Tick");
    public static Exception? JobI_Finalizer(Pawn __instance, Profiler.St __state, Exception? __exception) => JobRecord(__instance, __state, __exception, "TickInterval");

    private static Exception? JobRecord(Pawn p, Profiler.St st, Exception? ex, string what)
    {
        if (st.T == 0 || jobScope == null) return ex;
        long dt = System.Diagnostics.Stopwatch.GetTimestamp() - st.T;
        long da = GC.GetAllocatedBytesForCurrentThread() - st.A;
        var jd = st.O as Verse.JobDef;
        int target = BigMapPathingMod.Settings.detailTarget;
        var key = (jd, what == "Tick", target); // v1.0.29 (audit F13): no string built per call
        if (!jobSlots.TryGetValue(key, out var slot))
            jobSlots[key] = slot = Profiler.Manual(jobScope, 1, $"by job: Pawn.{what} started while {jd?.defName ?? "(no job)"} [{TargetName(target)}]");
        Profiler.Record(slot, dt);
        Profiler.RecordAlloc(slot, da);
        Profiler.RecordNest(slot, st);
        return ex;
    }
}

/// <summary>
/// v1.0.18 measurements for the 2026-12-19 ideas (profiler only, off with it).
/// Wealth: inside a recount, how much time the per-(item, material) base price takes and how many different pairs
/// there are (few pairs and many calls = a memo for one recount would pay, as in Performance Overhaul).
/// Bills: how often WorkGiver_DoBill.JobOnThing is asked again for the same pawn and thing in the same tick right after
/// it returned a job (the work search's "has a job?" then "give me the job" pair; RimTurbo reuses the first answer).
/// </summary>
public static class IdeaProbes
{
    private static Profiler.Slot? baseIn, pairsIn, billRepeat;
    private static int recountDepth, baseDepth;
    private static readonly System.Collections.Generic.HashSet<(BuildableDef, ThingDef?)> pairs = new(); // bugcheck: ok R1 defs only, cleared after every recount
    private static int lastPawn = -1, lastThing = -1, lastTick = -1; // bugcheck: ok R8 ids and a tick, compared only within one tick
    private static bool lastGot;

    public static void ApplyWealth(Harmony h, Profiler.Scope s)
    {
        var recount = AccessTools.Method(typeof(WealthWatcher), nameof(WealthWatcher.ForceRecount));
        var baseValue = AccessTools.Method(typeof(StatWorker_MarketValue), nameof(StatWorker_MarketValue.CalculatedBaseMarketValue));
        if (recount == null || baseValue == null) return;
        baseIn = Profiler.Manual(s, 2, "  inside recounts: StatWorker_MarketValue.CalculatedBaseMarketValue (base price, outermost calls)");
        pairsIn = Profiler.Manual(s, 2, "  inside recounts: different (item, material) pairs priced (calls = pairs, summed over recounts)");
        h.Patch(recount, prefix: new HarmonyMethod(typeof(IdeaProbes), nameof(Recount_Prefix)) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(IdeaProbes), nameof(Recount_Finalizer)) { priority = Priority.Last });
        h.Patch(baseValue, prefix: new HarmonyMethod(typeof(IdeaProbes), nameof(Base_Prefix)) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(IdeaProbes), nameof(Base_Finalizer)) { priority = Priority.Last });
    }

    public static void Recount_Prefix(out bool __state)
    {
        __state = UnityData.IsInMainThread && baseIn?.Owner?.Enabled() == true;
        if (__state && recountDepth++ == 0) pairs.Clear();
    }

    public static Exception? Recount_Finalizer(bool __state, Exception? __exception)
    {
        if (__state && --recountDepth <= 0) { recountDepth = 0; pairs.Clear(); }
        return __exception;
    }

    public static void Base_Prefix(BuildableDef def, ThingDef stuffDef, out long __state)
    {
        __state = 0;
        if (recountDepth == 0 || baseDepth > 0 || !UnityData.IsInMainThread || baseIn == null) return;
        baseDepth++;
        if (def != null && pairs.Add((def, stuffDef))) Profiler.Record(pairsIn!, 0);
        __state = System.Diagnostics.Stopwatch.GetTimestamp();
    }

    public static Exception? Base_Finalizer(long __state, Exception? __exception)
    {
        if (__state != 0)
        {
            baseDepth = 0;
            Profiler.Record(baseIn!, System.Diagnostics.Stopwatch.GetTimestamp() - __state);
        }
        return __exception;
    }

    public static void ApplyBillRepeat(Harmony h, Profiler.Scope s)
    {
        var m = AccessTools.Method(typeof(WorkGiver_DoBill), nameof(WorkGiver_DoBill.JobOnThing));
        if (m == null) return;
        billRepeat = Profiler.Manual(s, 2, "  WorkGiver_DoBill.JobOnThing asked again right after it gave a job (same pawn, thing and tick)");
        h.Patch(m, prefix: new HarmonyMethod(typeof(IdeaProbes), nameof(Bill_Prefix)) { priority = Priority.First },
            postfix: new HarmonyMethod(typeof(IdeaProbes), nameof(Bill_Postfix)) { priority = Priority.Last });
    }

    public static void Bill_Prefix(Pawn pawn, Thing thing, out long __state)
    {
        __state = 0;
        if (pawn == null || thing == null || !UnityData.IsInMainThread || billRepeat?.Owner?.Enabled() != true) return;
        int tick = Find.TickManager.TicksGame;
        if (lastGot && lastTick == tick && lastPawn == pawn.thingIDNumber && lastThing == thing.thingIDNumber)
            __state = System.Diagnostics.Stopwatch.GetTimestamp();
    }

    public static void Bill_Postfix(Pawn pawn, Thing thing, Job __result, long __state)
    {
        if (pawn == null || thing == null || !UnityData.IsInMainThread || billRepeat?.Owner?.Enabled() != true) return;
        if (__state != 0) Profiler.Record(billRepeat, System.Diagnostics.Stopwatch.GetTimestamp() - __state);
        lastTick = Find.TickManager.TicksGame; lastPawn = pawn.thingIDNumber; lastThing = thing.thingIDNumber; lastGot = __result != null;
    }
}
