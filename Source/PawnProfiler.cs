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

    public static string TargetName(int t) => t == 1 ? "hostile pawns" : t == 2 ? "all non-colonist pawns" : t == 3 ? "colony mechanoids" : "colonists";

    private static bool Measured(Pawn p)
    {
        switch (BigMapPathingMod.Settings.detailTarget)
        {
            case 1: { var f = Faction.OfPlayerSilentFail; return f != null && !p.IsColonist && p.HostileTo(f); }
            case 2: return !p.IsColonist;
            case 3: return p.RaceProps.IsMechanoid && p.Faction != null && p.Faction.IsPlayer; // v1.0.34 (audit K7)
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

        // v1.0.34 (audit K7): colony mechanoids ticked ~36 per tick on the end-game colony (0.42 ms): the overseer check
        // every tick per mech (feral risk and its effect), wherever it runs. Their work searches: detailed timers on
        // "colony mechanoids".
        Profiler.AddAlways(h, s, 1, "RimWorld.CompOverseerSubject", "CompTick", "Colony mechs: CompOverseerSubject.CompTick (feral check, every tick per mech)");
        Profiler.AddAlways(h, s, 2, "MechanitorUtility", "IsColonyMechRequiringMechanitor", "  MechanitorUtility.IsColonyMechRequiringMechanitor");

        // v1.0.33 (audit F27, rule 6): the [idea] timers of v0.11-v1.0.18 are gone; each question they asked is answered
        // (findings 2026-12-07..2026-12-19), and they cost time in every run with the pawn profiler on.

        if (!BigMapPathingMod.Settings.profileDetail)
        {
            Profiler.Finish(s);
            return; // detailed timers off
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
        All(2, "Pawn_PathFollower", "TrySetNewPathRequest");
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
        // v1.0.41: meditating (0.31 ms/tick) and waiting in position (0.22 ms/tick) were the costliest colonist jobs on
        // 2026-12-21: what inside them. Meditation's per-tick action is a lambda (with the anima-tree cell loop in it).
        All(3, "RimWorld.JobDriver_Meditate", "MeditationTick", "    Meditate: MeditationTick");
        All(4, "RimWorld.MeditationUtility", "PsyfocusGainPerTick", "      Meditate: psyfocus gain per tick (two stat values)");
        All(4, "RimWorld.CompMeditationFocus", "Used", "      Meditate: focus object marked used");
        All(4, "RimWorld.JoyUtility", "JoyTickCheckEnd", "      Meditate: joy tick");
        All(4, "RimWorld.PawnUtility", "GainComfortFromCellIfPossible", "      comfort from the cell");
        All(4, "RimWorld.Pawn_SkillTracker", "Learn", "      skill learned (any job)");
        All(3, "RimWorld.MeditationUtility", "CanMeditateNow", "    Meditate: can meditate now (checked every tick)");
        All(3, "RimWorld.MeditationUtility", "SafeEnvironmentalConditions", "    Meditate: safe conditions (checked every tick)");
        All(3, "RimWorld.MeditationFocusDef", "CanPawnUse", "    Meditate: can use natural focus (anima tree cell loop follows)");
        foreach (var lm in LateChecks.HelpersOf(typeof(JobDriver_Meditate), "MakeNewToils"))
            Profiler.Add(h, s, 3, "    Meditate toil step " + lm.Name, lm);
        // v1.0.58: a sleeping colonist's tick costs twice an idle one's (21 us, 6-7 asleep on 22 Dec): what inside it
        All(3, "RimWorld.Toils_Bed", "BedNoLongerUsable", "    Sleep: can this bed still be used (asked every tick)");
        All(3, "RimWorld.RestUtility", "ShouldWakeUp", "    Sleep: time to wake up (asked every tick)");
        All(3, "RimWorld.Toils_LayDown", "ApplyBedRelatedEffects", "    Sleep: rest, comfort and bed thoughts");
        foreach (var lm in LateChecks.HelpersOf(typeof(Toils_LayDown), "LayDown"))
            Profiler.Add(h, s, 3, "    Sleep toil step " + lm.Name, lm);
        All(3, "Verse.AI.JobDriver_Wait", "CheckForAutoAttack", "    Wait: check for something to attack or a fire to beat");
        foreach (var lm in LateChecks.HelpersOf(typeof(JobDriver_Wait), "MakeNewToils"))
            Profiler.Add(h, s, 3, "    Wait toil step " + lm.Name, lm);
        All(1, "Pawn_HealthTracker", "HealthTick");
        All(1, "Pawn_EquipmentTracker", "EquipmentTrackerTick");
        All(1, "Pawn_AbilityTracker", "AbilitiesTick");
        All(1, "Pawn_InventoryTracker", "InventoryTrackerTick");
        All(1, "Pawn_GeneTracker", "GeneTrackerTick");
        All(1, "Pawn_MutantTracker", "MutantTrackerTick");
        All(1, "BloodRainUtility", "BloodRainTick");
        All(1, "Sustainer", "Maintain", "Sustainer.Maintain (sounds)");
        All(1, "PawnRenderer", "EffectersTick");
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
