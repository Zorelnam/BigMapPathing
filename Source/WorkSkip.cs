using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace BigMapPathing;

/// <summary>
/// v0.14 work search memory (trim). The colonist profile showed one work search costs ~4 ms on a
/// 1000x1000 map: ~50 work givers each run a region/map search, and most of them find nothing.
/// After a search, every work giver that was checked and found nothing is remembered for that pawn
/// for N ticks and skipped in the pawn's next searches. The giver that produced the job, and
/// emergency work (firefighting, doctoring, rescue) are never skipped.
/// Effect: a colonist may notice brand-new work of a kind it just found none of up to N ticks later.
/// </summary>
public static class WorkSkip
{
    private static readonly Dictionary<long, int> until = new(); // bugcheck: ok R1 cleared when another game is loaded (lastGame)
    private static Game? lastGame;
    [ThreadStatic] private static List<WorkGiver>? evaluated;
    [ThreadStatic] private static Pawn? searchingPawn;
    public static long Skipped, Remembered;

    private static long Key(Pawn p, WorkGiver g) => ((long)p.thingIDNumber << 20) | g.def.index;

    public static void Apply(Harmony h)
    {
        h.Patch(AccessTools.Method(typeof(JobGiver_Work), nameof(JobGiver_Work.TryIssueJobPackage)),
            prefix: new HarmonyMethod(typeof(WorkSkip), nameof(Issue_Prefix)) { priority = Priority.High },
            postfix: new HarmonyMethod(typeof(WorkSkip), nameof(Issue_Postfix)));
        // Player orders (designations, blueprints, bills) should be picked up right away: forget everything.
        var clear = new HarmonyMethod(typeof(WorkSkip), nameof(Clear_Postfix));
        h.Patch(AccessTools.Method(typeof(DesignationManager), nameof(DesignationManager.AddDesignation)), postfix: clear);
        h.Patch(AccessTools.DeclaredMethod(typeof(Blueprint), nameof(Blueprint.SpawnSetup)), postfix: clear);
        h.Patch(AccessTools.Method(typeof(BillStack), nameof(BillStack.AddBill)), postfix: clear);
        h.Patch(AccessTools.Method(typeof(JobGiver_Work), "PawnCanUseWorkGiver"),
            prefix: new HarmonyMethod(typeof(WorkSkip), nameof(CanUse_Prefix)),
            postfix: new HarmonyMethod(typeof(WorkSkip), nameof(CanUse_Postfix)));
    }

    private static bool Active(JobGiver_Work jg, Pawn pawn) =>
        BigMapPathingMod.Settings.workSkipTicks > 0 && !jg.emergency && pawn.IsColonist && !pawn.Drafted;

    private static bool Protected(WorkGiver g)
    {
        if (g.def.emergency) return true;
        var wt = g.def.workType;
        return wt == WorkTypeDefOf.Firefighter || wt == WorkTypeDefOf.Doctor || (wt != null && wt.defName.StartsWith("Patient"));
    }

    public static void Issue_Prefix(JobGiver_Work __instance, Pawn pawn)
    {
        if (!ReferenceEquals(lastGame, Current.Game)) { lastGame = Current.Game; until.Clear(); } // bugcheck: ok R6 reset on game change, not per call
        (evaluated ??= new List<WorkGiver>()).Clear();
        searchingPawn = Active(__instance, pawn) ? pawn : null;
    }

    public static void Issue_Postfix(Pawn pawn, ThinkResult __result)
    {
        var ev = evaluated;
        if (searchingPawn != pawn || ev == null || ev.Count == 0) { searchingPawn = null; return; }
        searchingPawn = null;
        // JobGiver_Work returns from inside the loop as soon as a giver yields a job, so that giver is the
        // last one evaluated; every giver evaluated before it found nothing. With no job, none found anything.
        int n = __result.Job != null ? ev.Count - 1 : ev.Count;
        int expire = Find.TickManager.TicksGame + BigMapPathingMod.Settings.workSkipTicks;
        if (until.Count > 100000) until.Clear();
        for (int i = 0; i < n; i++)
        {
            WorkGiver g = ev[i];
            if (Protected(g)) continue;
            until[Key(pawn, g)] = expire;
            Remembered++;
        }
        ev.Clear();
    }

    public static bool CanUse_Prefix(Pawn pawn, WorkGiver giver, ref bool __result, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (searchingPawn != pawn || Protected(giver)) return true;
        int now = Find.TickManager.TicksGame;
        if (until.TryGetValue(Key(pawn, giver), out int t) && now < t && t - now <= BigMapPathingMod.Settings.workSkipTicks)
        {
            __result = false;
            Skipped++;
            return false;
        }
        return true;
    }

    public static void CanUse_Postfix(Pawn pawn, WorkGiver giver, bool __result)
    {
        if (__result && searchingPawn == pawn) evaluated?.Add(giver);
    }

    public static void Clear_Postfix() { if (until.Count > 0) { until.Clear(); Clears++; } }
    public static long Clears;
}
