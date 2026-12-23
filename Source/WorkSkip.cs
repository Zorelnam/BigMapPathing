using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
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
/// by anyone and every order end it until three have looked in vain again. Never shared: emergencies, doctoring, childcare, prisoners. Also since v1.0.60
/// a kind of work that is turned down before the search ("no such machine here", up to 2 ms for some mods) is remembered like one that was searched.
/// v1.0.62 (audit of v1.0.61): only when saying no took time. The quick ones ("the roof area is empty", "nothing is damaged", "he is no mechanitor",
/// "he has no gun") cost 1 us per job search all together, often say more about the colonist than about the map, and held new work back for nothing.
/// Roof, snow, pollution and allowed areas count as orders. And after any click or key press nobody relies on what the others found before it.
/// Project RimFactory's drones no longer count as an order once a second: on the player's colony nothing of all this had ever lasted longer than that.
/// v1.0.63 (audit of v1.0.62): now that it lasts, a builder forgot to finish what he had just brought the material for: "finish frames" comes before "bring material", so he
/// had looked and found none. Whatever changes at a building site ends what is remembered about building sites. And settings are orders too (Frame).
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
    [ThreadStatic] private static List<WorkGiver>? refused; // turned down before the search, and that took time
    [ThreadStatic] private static WorkGiver? skipping;
    [ThreadStatic] private static long askedAt;
    private static long dear = Stopwatch.Frequency / 100000; // 10 us; on the player's colony the quick refusals take 0.2-5 us, the others 18-2,000. The test sets its own
    private static bool touched;
    public static long SharedSkipped;
    private static int siteAt = int.MinValue; // when a building site last got material, or a blueprint became one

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
        if (!want || !BigMapPathingMod.Settings.compatDroneStations) DroneStations.Order(); // v1.0.62: the long waits end with the option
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
        h.Patch(AccessTools.Method(typeof(DesignationManager), nameof(DesignationManager.AddDesignation)), postfix: new HarmonyMethod(typeof(WorkSkip), nameof(Designation_Postfix)));
        h.Patch(AccessTools.DeclaredMethod(typeof(Blueprint), nameof(Blueprint.SpawnSetup)), postfix: new HarmonyMethod(typeof(WorkSkip), nameof(Blueprint_Postfix)));
        h.Patch(AccessTools.Method(typeof(BillStack), nameof(BillStack.AddBill)), postfix: new HarmonyMethod(typeof(WorkSkip), nameof(Bill_Postfix)));
        h.Patch(AccessTools.Method(typeof(ResearchManager), nameof(ResearchManager.SetCurrentProject)), postfix: new HarmonyMethod(typeof(WorkSkip), nameof(Research_Postfix))); // v1.0.60
        // v0.61: forbidding, zones and areas also change what work exists
        try
        {
            // v1.0.23 (audit C1-1): only a real unforbid clears. The game calls SetForbidden on every stack split
            // (CompForbiddable.PostSplitOff), almost always without a change, and forbidding can only remove work.
            h.Patch(AccessTools.Method(typeof(ForbidUtility), nameof(ForbidUtility.SetForbidden), new[] { typeof(Thing), typeof(bool), typeof(bool) }),
                prefix: new HarmonyMethod(typeof(WorkSkip), nameof(Forbid_Prefix)), postfix: new HarmonyMethod(typeof(WorkSkip), nameof(Forbid_Postfix)));
            h.Patch(AccessTools.Method(typeof(Zone), nameof(Zone.AddCell)), postfix: new HarmonyMethod(typeof(WorkSkip), nameof(Zone_Postfix)));
            h.Patch(AccessTools.Method(typeof(Zone), nameof(Zone.RemoveCell)), postfix: new HarmonyMethod(typeof(WorkSkip), nameof(Zone_Postfix)));
            // v1.0.23 (audit C1-15): Area.Set (virtual, the real body) instead of the one-line indexer the JIT may inline
            h.Patch(AccessTools.Method(typeof(Area), "Set", new[] { typeof(IntVec3), typeof(bool) }), prefix: new HarmonyMethod(typeof(WorkSkip), nameof(Area_Prefix)), postfix: new HarmonyMethod(typeof(WorkSkip), nameof(Area_Postfix)));
            // v1.0.23 (audit C1-13): a pawn's allowed area, and edits to existing bills, change what work it can do
            h.Patch(AccessTools.PropertySetter(typeof(Pawn_PlayerSettings), nameof(Pawn_PlayerSettings.AreaRestrictionInPawnCurrentMap)),
                prefix: new HarmonyMethod(typeof(WorkSkip), nameof(Allowed_Prefix)), postfix: new HarmonyMethod(typeof(WorkSkip), nameof(Allowed_Postfix)));
            var billConfig = AccessTools.Method(typeof(Dialog_BillConfig), nameof(Dialog_BillConfig.DoWindowContents));
            if (billConfig != null) h.Patch(billConfig, postfix: new HarmonyMethod(typeof(WorkSkip), nameof(Bill_Postfix)));
            listVersion = AccessTools.FieldRefAccess<List<Thing>, int>("_version");
        }
        catch (Exception e) { Log.Warning($"[BigMapPathing] Work search memory: \"nothing changed\" part off ({e.Message})"); listVersion = null; }
        // v1.0.63: one kind of work makes work for another: who brings material makes a frame that wants more, or one that can be finished
        h.Patch(AccessTools.Method(typeof(EnrouteManager), nameof(EnrouteManager.ReleaseFor)), postfix: new HarmonyMethod(typeof(WorkSkip), nameof(Brought_Postfix)));
        h.Patch(AccessTools.Method(typeof(Blueprint), nameof(Blueprint.TryReplaceWithSolidThing)), postfix: new HarmonyMethod(typeof(WorkSkip), nameof(Begun_Postfix)));
        h.Patch(AccessTools.Method(typeof(Command), nameof(Command.ProcessInput)), postfix: new HarmonyMethod(typeof(WorkSkip), nameof(Command_Postfix)));
        h.Patch(AccessTools.Method(typeof(JobGiver_Work), "PawnCanUseWorkGiver"),
            prefix: new HarmonyMethod(typeof(WorkSkip), nameof(CanUse_Prefix)),
            postfix: new HarmonyMethod(typeof(WorkSkip), nameof(CanUse_Postfix)));
    }

    // ---------------- orders ----------------
    // Counted by what they were, for the settings window and the test summary: an "order" that comes by itself all the time leaves nothing of the memory, and nobody
    // notices. That happened twice: every split stack was "allowed" again (until v1.0.25), and drones got their area again (until v1.0.62).
    private static readonly string[] orderNames = { "designations", "blueprints", "bills", "research", "things allowed", "zones", "painted areas", "colonists' areas", "settings" };
    private static readonly int[] orders = new int[orderNames.Length];

    private static void Order(int kind)
    {
        if (kind != Setting) DroneStations.Order(); // a setting: only when it is a station's own (Frame)
        keyed.Clear(); nothing.Clear();
        if (until.Count > 0) { until.Clear(); orders[kind]++; }
    }

    public static string Counts => $"{Skipped + SharedSkipped + KeyedSkipped:N0} looks left out ({Skipped:N0} soon after his own, {SharedSkipped:N0} after three others', {KeyedSkipped:N0} at an unchanged list), {Remembered:N0} looks for nothing; "
        + $"all forgotten {orders.Sum():N0} times" + string.Concat(orderNames.Select((n, i) => orders[i] == 0 ? "" : $", {n} {orders[i]:N0}"));

    public static void Designation_Postfix() => Order(0);
    public static void Blueprint_Postfix() => Order(1);
    public static void Bill_Postfix() => Order(2);
    public static void Research_Postfix() => Order(3);
    public static void Zone_Postfix() => Order(5);

    /// <summary>A colonist gets another allowed area. Only then: Project RimFactory gives every drone its station's area once a second, and to each drone a station makes
    /// to look for work, so with drones on the map nothing was ever remembered for longer than a second.</summary>
    private static bool NewArea(Pawn_PlayerSettings his, Pawn pawn, Area? area) => pawn.IsColonist && !ReferenceEquals(area, his.AreaRestrictionInPawnCurrentMap);
    public static void Allowed_Prefix(Pawn_PlayerSettings __instance, Pawn ___pawn, Area value, out bool __state) => __state = NewArea(__instance, ___pawn, value);
    public static void Allowed_Postfix(bool __state) { if (__state) Order(7); }

    public static void Forbid_Prefix(Thing t, bool value, out bool __state) =>
        __state = !value && (until.Count > 0 || keyed.Count > 0) && t is ThingWithComps twc && twc.GetComp<CompForbiddable>() is { Forbidden: true };

    public static void Forbid_Postfix(bool __state) { if (__state) Order(4); }

    // v1.0.62: a cell switched on is new work, as in a zone. Not in the home area, which grows by itself with every building
    public static void Area_Prefix(Area __instance, IntVec3 c, bool val, out bool __state) =>
        __state = val && __instance is Area_BuildRoof or Area_NoRoof or Area_SnowOrSandClear or Area_PollutionClear or Area_Allowed && !__instance[c];

    public static void Area_Postfix(bool __state) { if (__state) Order(6); else if (keyed.Count > 0) keyed.Clear(); }

    /// <summary>Once per frame, before its ticks (FrameCap). Whatever a click or a key press was, it may have made work for somebody that nobody else can see (a new
    /// attachment for one gun, a bill for one colonist): from here on three others have to look in vain again. In the frame of the click and in the next one, because the
    /// interface acts after the ticks. With a click per second the sharing still saves 45% of the looks instead of 55% (Tests/worktest).
    /// v1.0.63: a click that can change a setting (what a stockpile takes, which crop, what a pod shall load, a bill switched on again) is an order: everything is forgotten in
    /// the frame after it. There are too many such settings, in the game and in mods, to hook each of them.</summary>
    public static void Frame()
    {
        if (harmony == null) return;
        if (set != 0) { if (set == 2 || DroneStations.Selected()) DroneStations.Order(); set = 0; Order(Setting); }
        bool mouse = Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1) || Input.GetMouseButtonUp(0) || Input.GetMouseButtonUp(1), now = mouse || Input.anyKeyDown;
        if (now || touched) nothing.Clear();
        touched = now;
        if (now) set = Sets(mouse);
    }

    private const int Setting = 8;
    private static byte set; // the last frame's click can have changed: 1 a setting, 2 something on the map

    /// <summary>What can the click (or key) of this frame change? A setting, when it is on a dialog, on a table of people, animals or mechs, or on a tab or button of whatever is
    /// selected (a stockpile takes something else, a prisoner may go). Something on the map, while the player places or aims something. Not what he does with free colonists
    /// (their tabs show, their orders are for themselves), nor a click on the map.</summary>
    private static byte Sets(bool mouse)
    {
        var windows = Find.WindowStack;
        if (!mouse) return (byte)((Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Escape)) && windows.NonImmediateDialogWindowOpen ? 1 : 0); // the keys of buttons: Command_Postfix
        if (Find.DesignatorManager.SelectedDesignator != null || Find.Targeter.IsTargeting) return 2;
        var w = windows.GetWindowAt(UI.MousePositionOnUIInverted);
        return (byte)(w is MainTabWindow_PawnTable or ({ layer: WindowLayer.Dialog } and not ImmediateWindow) || (w != null || MapGizmoUtility.LastMouseOverGizmo != null) && OtherSelected() ? 1 : 0);
    }

    private static bool OtherSelected() { foreach (var o in Find.Selector.SelectedObjectsListForReading) if (o is not Pawn { IsFreeNonSlaveColonist: true }) return true; return false; }

    /// <summary>A button of the selected thing, by its key as well.</summary>
    public static void Command_Postfix() { if (set == 0 && Current.ProgramState == ProgramState.Playing && OtherSelected()) set = 1; }

    /// <summary>Material was put into something that waits for it (the game keeps count of who is on the way with what, and takes him off the list here).</summary>
    public static void Brought_Postfix(IHaulEnroute container) { if (container is Frame) siteAt = Find.TickManager.TicksGame; }

    /// <summary>A blueprint became a frame (one that costs nothing can be finished at once).</summary>
    public static void Begun_Postfix(bool __result, Thing createdThing) { if (__result && createdThing is Frame) siteAt = Find.TickManager.TicksGame; }

    private static byte[] sites = Array.Empty<byte>(); // per kind of work: 1 no, 2 looks at building sites
    private static bool AtSites(WorkGiver g)
    {
        int i = g.def.index;
        if (i >= sites.Length) Array.Resize(ref sites, Math.Max(i + 1, DefDatabase<WorkGiverDef>.DefCount));
        if (sites[i] == 0)
        {
            sites[i] = 1;
            try { if (g is WorkGiver_Scanner sc && sc.PotentialWorkThingRequest.group == ThingRequestGroup.BuildingFrame) sites[i] = 2; } catch { } // another mod's kind of work that can't answer now
        }
        return sites[i] == 2;
    }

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
        if (!ReferenceEquals(lastGame, Current.Game)) { lastGame = Current.Game; until.Clear(); keyed.Clear(); lastMapOf.Clear(); nothing.Clear(); foundAt.Clear(); siteAt = int.MinValue; } // bugcheck: ok R6 reset on game change, not per call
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
        // v1.0.60: turned down before the search, after some work (v1.0.62). Not when the colonist himself can't do it at the moment (that says nothing about the map).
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
            int since = siteAt != int.MinValue && AtSites(giver) ? siteAt : int.MinValue; // what was seen up to then no longer counts
            bool looked = until.TryGetValue(key, out int t) && t - own > since; // if he has looked since, so have the three others whose looks count (none older than his)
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
            askedAt = Stopwatch.GetTimestamp();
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
                // ingredients or fuel they need appear elsewhere, so "list unchanged" doesn't mean "nothing changed".
                // v1.0.63: the same for building sites, transport pods and portals, which also get their work without a change of the list
                && g is not (WorkGiver_DoBill or WorkGiver_Refuel or WorkGiver_ConstructFinishFrames or WorkGiver_ConstructDeliverResources or WorkGiver_LoadTransporters or WorkGiver_HaulToPortal);
            listFed[g.def] = ok;
        }
        if (!ok) return null;
        ThingRequest req = sc.PotentialWorkThingRequest;
        if (req.IsUndefined) return null;
        return pawn.Map.listerThings.ThingsMatching(req);
    }

    public static void CanUse_Postfix(Pawn pawn, WorkGiver giver, bool __result)
    {
        bool ours = ReferenceEquals(skipping, giver);
        long asked = askedAt;
        skipping = null; askedAt = 0;
        if (searchingPawn != pawn || ours) return;
        if (__result) evaluated!.Add(giver);
        else if (asked != 0 && Stopwatch.GetTimestamp() - asked >= dear) refused!.Add(giver); // 0: another mod said no before it was our turn
    }

}
