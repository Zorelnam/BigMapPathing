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
///
/// v1.0.60 (ADR-0097): colonists share "nothing there" (workShareTicks, Maximum speed). Of the 40 dearest kinds of work 24-29 found nothing in a
/// whole session, for every colonist again and again (60-74% of all search time). While the last three different colonists who looked found
/// nothing within the last N ticks, a colonist whose own look found nothing too lets that stand, for up to workShareTicks since his own look.
/// He keeps looking for himself where he found work within the last day (a bill only he may do, work only he has the skill for); a job found
/// by anyone and every order make all of them look again. Never shared: emergencies, doctoring, childcare, prisoners. Also since v1.0.60 a kind of work
/// that is turned down before the search ("no such machine here", up to 2 ms for some mods) is remembered like one that was searched.
/// </summary>
public static class WorkSkip
{
    private static readonly Dictionary<long, int> until = new(); // bugcheck: ok R1 cleared when another game is loaded (lastGame)
    private static Game? lastGame;
    [ThreadStatic] private static List<WorkGiver>? evaluated;
    [ThreadStatic] private static Pawn? searchingPawn;
    public static long Skipped, Remembered;
    // v0.61 "nothing changed" memory: for givers whose candidates come straight from one ListerThings list, a giver
    // that found nothing stays skipped while that list is unchanged (same list, same change counter), up to
    // workSkipKeyedTicks. Orders, forbidding, zones and areas reset it like the normal memory.
    private struct Keyed { public int tick; public List<Thing> list; public int version; }
    private static readonly Dictionary<long, Keyed> keyed = new(); // bugcheck: ok R1 cleared with `until`
    internal static void ForgetMap(Map map) { keyed.Clear(); until.Clear(); lastMapOf.Clear(); nothing.Clear(); foundAt.Clear(); } // v1.0.23 (audit C1-7): `keyed` holds the map's lister lists
    private static readonly Dictionary<WorkGiverDef, bool> listFed = new(); // bugcheck: ok R1 one entry per def
    private static readonly Dictionary<int, int> lastMapOf = new(); // bugcheck: ok R1 pawn id -> map id, ints only, cleared with `until`
    private static readonly List<long> forgetBuf = new();

    private static void ForgetPawn(Pawn p)
    {
        long lo = (long)p.thingIDNumber << 20, hi = lo + (1L << 20);
        forgetBuf.Clear();
        foreach (var k in until.Keys) if (k >= lo && k < hi) forgetBuf.Add(k);
        foreach (var k in keyed.Keys) if (k >= lo && k < hi) forgetBuf.Add(k);
        foreach (var k in forgetBuf) { until.Remove(k); keyed.Remove(k); }
    }
    // v1.0.60: when a kind of work was last looked for in vain on a map (the last three looks), and when a colonist last found work of a kind.
    // Three looks within workSkipTicks are three different colonists: nobody looks for a kind twice in that time.
    private struct Looks { public int first, second, third; }
    private const int Day = 60000;
    private static readonly Dictionary<long, Looks> nothing = new(); // bugcheck: ok R1 map id and giver, cleared with `until`
    private static readonly Dictionary<long, int> foundAt = new(); // bugcheck: ok R1 cleared when another game is loaded
    [ThreadStatic] private static List<WorkGiver>? refused;
    [ThreadStatic] private static WorkGiver? skipping;
    public static long SharedSkipped;

    private static AccessTools.FieldRef<List<Thing>, int>? listVersion;
    public static long KeyedSkipped;

    private static long Key(Pawn p, WorkGiver g) => ((long)p.thingIDNumber << 20) | g.def.index;

    // v1.0.23 (audit C1-11): hooked in only while the memory is on (it sat on every work giver check of every work
    // search, ~50 per search, even when off), with its own Harmony id, like the interface options.
    private const string Id = "gabri.bigmappathing.workskip";
    private static Harmony? harmony;
    public static string Status = "off";

    public static void Apply(Harmony _) => Sync();

    public static void Sync()
    {
        bool want = BigMapPathingMod.Settings.workSkipTicks > 0;
        if (want == (harmony != null)) return;
        if (!want)
        {
            try { harmony!.UnpatchAll(Id); } catch (Exception e) { Log.Warning($"[BigMapPathing] Work search memory: unpatch failed: {e.Message}"); }
            harmony = null; until.Clear(); keyed.Clear(); nothing.Clear(); foundAt.Clear(); Status = "off";
            return;
        }
        var h = harmony = new Harmony(Id);
        try
        {
            Install(h);
            Status = "on";
        }
        catch (Exception e)
        {
            Log.Error($"[BigMapPathing] Work search memory failed to install, off: {e}");
            try { h.UnpatchAll(Id); } catch { }
            harmony = null; Status = "off: failed to install (" + e.Message + ")";
            BigMapPathingMod.Settings.workSkipTicks = 0;
        }
    }

    private static void Install(Harmony h)
    {
        h.Patch(AccessTools.Method(typeof(JobGiver_Work), nameof(JobGiver_Work.TryIssueJobPackage)),
            prefix: new HarmonyMethod(typeof(WorkSkip), nameof(Issue_Prefix)) { priority = Priority.High },
            postfix: new HarmonyMethod(typeof(WorkSkip), nameof(Issue_Postfix)),
            finalizer: new HarmonyMethod(typeof(WorkSkip), nameof(Issue_Finalizer)));
        // Player orders (designations, blueprints, bills) should be picked up right away: forget everything.
        var clear = new HarmonyMethod(typeof(WorkSkip), nameof(Clear_Postfix));
        h.Patch(AccessTools.Method(typeof(DesignationManager), nameof(DesignationManager.AddDesignation)), postfix: clear);
        h.Patch(AccessTools.DeclaredMethod(typeof(Blueprint), nameof(Blueprint.SpawnSetup)), postfix: clear);
        h.Patch(AccessTools.Method(typeof(BillStack), nameof(BillStack.AddBill)), postfix: clear);
        h.Patch(AccessTools.Method(typeof(ResearchManager), nameof(ResearchManager.SetCurrentProject)), postfix: clear); // v1.0.60
        // v0.61: forbidding, zones and areas also change what work exists
        try
        {
            // v1.0.23 (audit C1-1): only a real unforbid clears. The game calls SetForbidden on every stack split
            // (CompForbiddable.PostSplitOff), almost always without a change, and forbidding can only remove work.
            h.Patch(AccessTools.Method(typeof(ForbidUtility), nameof(ForbidUtility.SetForbidden), new[] { typeof(Thing), typeof(bool), typeof(bool) }),
                prefix: new HarmonyMethod(typeof(WorkSkip), nameof(Forbid_Prefix)), postfix: new HarmonyMethod(typeof(WorkSkip), nameof(Forbid_Postfix)));
            h.Patch(AccessTools.Method(typeof(Zone), nameof(Zone.AddCell)), postfix: clear);
            h.Patch(AccessTools.Method(typeof(Zone), nameof(Zone.RemoveCell)), postfix: clear);
            // v1.0.23 (audit C1-15): Area.Set (virtual, the real body) instead of the one-line indexer the JIT may inline
            h.Patch(AccessTools.Method(typeof(Area), "Set", new[] { typeof(IntVec3), typeof(bool) }), postfix: new HarmonyMethod(typeof(WorkSkip), nameof(ClearKeyed_Postfix)));
            // v1.0.23 (audit C1-13): a pawn's allowed area, and edits to existing bills, change what work it can do
            h.Patch(AccessTools.PropertySetter(typeof(Pawn_PlayerSettings), nameof(Pawn_PlayerSettings.AreaRestrictionInPawnCurrentMap)), postfix: clear);
            var billConfig = AccessTools.Method(typeof(Dialog_BillConfig), nameof(Dialog_BillConfig.DoWindowContents));
            if (billConfig != null) h.Patch(billConfig, postfix: clear);
            listVersion = AccessTools.FieldRefAccess<List<Thing>, int>("_version");
        }
        catch (Exception e) { Log.Warning($"[BigMapPathing] Work search memory: \"nothing changed\" part off ({e.Message})"); listVersion = null; }
        h.Patch(AccessTools.Method(typeof(JobGiver_Work), "PawnCanUseWorkGiver"),
            prefix: new HarmonyMethod(typeof(WorkSkip), nameof(CanUse_Prefix)),
            postfix: new HarmonyMethod(typeof(WorkSkip), nameof(CanUse_Postfix)));
    }

    public static void Forbid_Prefix(Thing t, bool value, out bool __state) =>
        __state = !value && (until.Count > 0 || keyed.Count > 0) && t is ThingWithComps twc && twc.GetComp<CompForbiddable>() is { Forbidden: true };

    public static void Forbid_Postfix(bool __state) { if (__state) Clear_Postfix(); }

    /// <summary>v1.0.23 (audit C1-6/A5): an exception inside the search can't leave the search state set.</summary>
    public static Exception? Issue_Finalizer(Exception? __exception)
    {
        if (__exception != null) { searchingPawn = null; evaluated?.Clear(); refused?.Clear(); }
        return __exception;
    }

    private static bool Active(JobGiver_Work jg, Pawn pawn) =>
        BigMapPathingMod.Settings.workSkipTicks > 0 && !jg.emergency && pawn.IsColonist && !pawn.Drafted;

    // v1.0.23 (audit C1-10): worked out once per def (defs don't change), ordinal compare; it was a culture-sensitive
    // StartsWith ~100 times per work search
    private static byte[] kinds = Array.Empty<byte>();
    private const byte Never = 1, Own = 2, Shared = 3; // never remembered; only for the colonist himself (somebody waits for this work); also shared
    private static byte Kind(WorkGiver g)
    {
        int i = g.def.index;
        if (i >= kinds.Length) Array.Resize(ref kinds, Math.Max(i + 1, DefDatabase<WorkGiverDef>.DefCount));
        if (kinds[i] == 0)
        {
            var wt = g.def.workType;
            kinds[i] = g.def.emergency || wt == WorkTypeDefOf.Firefighter || wt == WorkTypeDefOf.Doctor || (wt != null && wt.defName.StartsWith("Patient", StringComparison.Ordinal)) ? Never
                : wt != null && wt.defName is "Childcare" or "Warden" ? Own : Shared;
        }
        return kinds[i];
    }
    private static bool Protected(WorkGiver g) => Kind(g) == Never;

    public static void Issue_Prefix(JobGiver_Work __instance, Pawn pawn)
    {
        if (!ReferenceEquals(lastGame, Current.Game)) { lastGame = Current.Game; until.Clear(); keyed.Clear(); lastMapOf.Clear(); nothing.Clear(); foundAt.Clear(); } // bugcheck: ok R6 reset on game change, not per call
        (evaluated ??= new List<WorkGiver>()).Clear();
        (refused ??= new List<WorkGiver>()).Clear();
        searchingPawn = pawn.Map != null && Active(__instance, pawn) ? pawn : null;
        // v1.0.23 (audit C1-13): a pawn that moved to another map starts with no memory there
        if (searchingPawn != null)
        {
            if (lastMapOf.TryGetValue(pawn.thingIDNumber, out int m) && m != pawn.Map.uniqueID) ForgetPawn(pawn); // bugcheck: ok R1 ints only, cleared on game change and map removal
            lastMapOf[pawn.thingIDNumber] = pawn.Map.uniqueID; // bugcheck: ok R1 ints only, cleared on game change and map removal
        }
    }

    public static void Issue_Postfix(Pawn pawn, ThinkResult __result)
    {
        var ev = evaluated;
        if (searchingPawn != pawn || ev == null || (ev.Count == 0 && refused!.Count == 0)) { searchingPawn = null; return; }
        searchingPawn = null;
        // JobGiver_Work returns from inside the loop as soon as a giver yields a job, so that giver is the
        // last one evaluated; every giver evaluated before it found nothing. With no job, none found anything.
        // v1.0.23 (audit C1-6): also never remember the giver the game wrote on the job (Job.workGiverDef): after a
        // giver's target "yielded no actual job" the game keeps that target, so the job can come from an earlier one.
        var job = __result.Job;
        int n = job != null ? ev.Count - 1 : ev.Count, now = Find.TickManager.TicksGame;
        WorkGiverDef? producer = job == null || ev.Count == 0 ? null : job.workGiverDef ?? ev[n].def;
        if (until.Count > 100000) { until.Clear(); keyed.Clear(); foundAt.Clear(); }
        for (int i = 0; i < n; i++)
        {
            WorkGiver g = ev[i];
            if (Protected(g) || g.def == producer) continue;
            Nothing(pawn, g, now);
            if (BigMapPathingMod.Settings.workSkipKeyedTicks > 0 && SourceList(g, pawn) is List<Thing> l)
                keyed[Key(pawn, g)] = new Keyed { tick = now, list = l, version = listVersion!(l) };
        }
        // v1.0.60: turned down before the search. Not when the colonist himself can't do it at the moment (that says nothing about the map).
        foreach (var g in refused!) if (Kind(g) == Shared && g.MissingRequiredCapacity(pawn) == null) Nothing(pawn, g, now);
        if (producer != null && BigMapPathingMod.Settings.workShareTicks > 0)
        {
            foundAt[((long)pawn.thingIDNumber << 20) | producer.index] = now;
            nothing.Remove(((long)pawn.Map.uniqueID << 20) | producer.index); // bugcheck: ok R1 cleared with `until`
        }
        ev.Clear(); refused.Clear();
    }

    private static void Nothing(Pawn pawn, WorkGiver g, int now)
    {
        until[Key(pawn, g)] = now + BigMapPathingMod.Settings.workSkipTicks;
        Remembered++;
        if (BigMapPathingMod.Settings.workShareTicks <= 0 || Kind(g) != Shared) return;
        long k = MapKey(pawn, g);
        nothing.TryGetValue(k, out var looks);
        nothing[k] = new Looks { first = looks.second, second = looks.third, third = now };
    }

    private static long MapKey(Pawn pawn, WorkGiver g) => ((long)pawn.Map.uniqueID << 20) | g.def.index; // bugcheck: ok R1 cleared with `until`

    public static bool CanUse_Prefix(Pawn pawn, WorkGiver giver, ref bool __result, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (searchingPawn != pawn || !ErrorGuards.WorkSkip.Active || Protected(giver)) return true;
        try
        {
            int now = Find.TickManager.TicksGame, own = BigMapPathingMod.Settings.workSkipTicks;
            long key = Key(pawn, giver);
            bool looked = until.TryGetValue(key, out int t);
            if (looked && now < t && t - now <= own)
            {
                __result = false;
                Skipped++;
                skipping = giver;
                return false;
            }
            int share = BigMapPathingMod.Settings.workShareTicks;
            if (looked && share > 0 && now - t + own < share && Kind(giver) == Shared && nothing.TryGetValue(MapKey(pawn, giver), out var looks) && looks.first > 0 && now - looks.first < own // bugcheck: ok R2 cleared when another game is loaded
                && !(foundAt.TryGetValue(key, out int found) && now - found < Day)) // bugcheck: ok R2 cleared when another game is loaded
            {
                __result = false;
                SharedSkipped++;
                skipping = giver;
                return false;
            }
            int max = BigMapPathingMod.Settings.workSkipKeyedTicks;
            if (max > 0 && keyed.TryGetValue(key, out var k) && now - k.tick >= 0 && now - k.tick < max // bugcheck: ok R2 cleared on game change, negative age rejected
                && SourceList(giver, pawn) is List<Thing> l && ReferenceEquals(l, k.list) && listVersion!(l) == k.version)
            {
                __result = false;
                KeyedSkipped++;
                skipping = giver;
                return false;
            }
            return true;
        }
        catch (System.Exception e) { return ErrorGuards.WorkSkip.Failed(e); } // v1.0.33 (K5): an error in our code switches it off; the game's code runs
    }

    /// <summary>The ListerThings list a scanner's candidates come from, or null when they come from anywhere else.</summary>
    private static List<Thing>? SourceList(WorkGiver g, Pawn pawn)
    {
        if (listVersion == null || g is not WorkGiver_Scanner sc || pawn.Map == null) return null;
        if (!listFed.TryGetValue(g.def, out bool ok))
        {
            // candidates come from the lister only if the giver scans things, not cells, and doesn't supply its own set
            var m = AccessTools.Method(g.GetType(), nameof(WorkGiver_Scanner.PotentialWorkThingsGlobal));
            ok = g.def.scanThings && !g.def.scanCells && m != null && m.DeclaringType == typeof(WorkGiver_Scanner)
                // v1.0.23 (audit C1-13): their candidate lists (bill givers, refuelables) don't change when the
                // ingredients or fuel they need appear elsewhere, so "list unchanged" doesn't mean "nothing changed"
                && g is not WorkGiver_DoBill && g is not WorkGiver_Refuel;
            listFed[g.def] = ok;
        }
        if (!ok) return null;
        ThingRequest req = sc.PotentialWorkThingRequest;
        if (req.IsUndefined) return null;
        return pawn.Map.listerThings.ThingsMatching(req);
    }

    public static void ClearKeyed_Postfix() { if (keyed.Count > 0) keyed.Clear(); }

    public static void CanUse_Postfix(Pawn pawn, WorkGiver giver, bool __result)
    {
        bool ours = ReferenceEquals(skipping, giver);
        skipping = null;
        if (searchingPawn != pawn || ours) return;
        if (__result) evaluated!.Add(giver); else refused!.Add(giver);
    }

    public static void Clear_Postfix() { DroneStations.Order(); keyed.Clear(); nothing.Clear(); if (until.Count > 0) { until.Clear(); Clears++; } }
    public static long Clears;
}
