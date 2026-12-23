// v1.0.60 (ADR-0097): colonists share "nothing there". The built mod's work search memory hooked into the game's own JobGiver_Work, without a
// running game: a made-up colony of 20 looks for work of 60 kinds for some days, with the sharing off and on. How often is each kind really
// looked for, how long does new work wait, and what must never be skipped. Args: folders to load DLLs from.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Threading;
using BigMapPathing;
using HarmonyLib;
using RimWorld;
using Input = UnityEngine.Input;
using Verse;
using Verse.AI;

static class Program
{
    static int Main(string[] a)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            string n = new AssemblyName(e.Name).Name;
            if (n.StartsWith("UnityEngine") || n.StartsWith("Unity.")) n = "UnityStubs"; // as the engine does
            foreach (var d in a) { var p = Path.Combine(d, n + ".dll"); if (File.Exists(p)) return AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(p)); }
            return null;
        };
        return Go();
    }
    [MethodImpl(MethodImplOptions.NoInlining)] static int Go() => Test.Run();
}

static class Test
{
    static int bad;
    static readonly HashSet<string> told = new HashSet<string>();
    static void Ok(bool b, string n) { if (b) return; bad++; if (told.Add(n) && told.Count < 25) Console.WriteLine("FAIL " + n); }
    static T Raw<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    static void Set(object o, string field, object v) => AccessTools.Field(o as Type ?? o.GetType(), field).SetValue(o is Type ? null : o, v);
    static int now; static Map map; static Pawn current;
    public static bool Now(ref int __result) { __result = now; return false; }
    public static bool Yes(ref bool __result) { __result = true; return false; }
    public static bool No(ref bool __result) { __result = false; return false; }
    public static bool MapOf(ref Map __result) { __result = map; return false; }
    static readonly Pawn drone = Raw<Pawn>(), prisoner = Raw<Pawn>(); public static bool Colonist(Pawn __instance, ref bool __result) { __result = __instance != drone && __instance != prisoner; return false; }

    // a kind of work: jobs wait for anybody, or for the one who may do it
    public class Kind : WorkGiver
    {
        public int waiting, since = -1, looks, refusals, quick; public Pawn only; public bool refuses, slowly; public string what;
        public readonly Dictionary<Pawn, int> lookedAt = new Dictionary<Pawn, int>(), didAt = new Dictionary<Pawn, int>();
        public readonly List<int> waits = new List<int>();
        public override bool ShouldSkip(Pawn p, bool forced = false)
        {
            if (!refuses || (only == null ? waiting > 0 : only == p)) return false; // "there is none", or "he isn't the one who can"
            if (slowly) refusals++; else quick++;
            if (spin > 0) Spin(); else Limit() = slowly ? 0 : long.MaxValue; // the days run without a clock: this answer took long, or no time at all
            Seen(p); return true;
        }
        void Spin() { for (long end = Stopwatch.GetTimestamp() + spin; slowly && Stopwatch.GetTimestamp() < end;) { } }
        public int Asks => looks + refusals + quick;
        public readonly Dictionary<Pawn, int> nothing = new Dictionary<Pawn, int>(); // who found nothing, since somebody found something or an order came
        void Seen(Pawn p) { lookedAt[p] = now; nothing[p] = now; }
        public override Job NonScanJob(Pawn p)
        {
            looks++; Seen(p); if (spin > 0) Spin();
            if (waiting == 0 || (only != null && only != p)) return null;
            waits.Add(now - since); waiting--; since = now; didAt[p] = now; nothing.Clear();
            return Raw<Job>();
        }
    }

    static readonly AccessTools.FieldRef<long> Limit = AccessTools.StaticFieldRefAccess<long>(AccessTools.Field(typeof(WorkSkip), "dear")); static long spin;
    static bool click; public static bool Clicked(ref bool __result) { __result = click; return false; }

    static (List<Kind> kinds, int searches, int asks) Play(int share, int days, int seed, int people = 20, int clicks = 0)
    {
        BigMapPathingMod.Settings.workSkipTicks = 600; BigMapPathingMod.Settings.workSkipKeyedTicks = 0; BigMapPathingMod.Settings.workShareTicks = share;
        var game = Raw<Game>(); game.tickManager = Raw<TickManager>(); Set(typeof(Current), "gameInt", game); // another game: nothing remembered
        var rnd = new Random(seed); now = 1000000; int id = 0;
        WorkTypeDef Type(string n) { var t = Raw<WorkTypeDef>(); t.defName = n; return t; }
        var fire = WorkTypeDefOf.Firefighter; var care = Type("Childcare"); var warden = Type("Warden"); var haul = Type("Hauling"); var craft = Type("Crafting");
        var pawns = Enumerable.Range(1, people).Select(i => { var p = Raw<Pawn>(); p.thingIDNumber = i; p.def = Raw<ThingDef>(); p.def.race = Raw<RaceProperties>(); p.def.race.intelligence = Intelligence.Humanlike; p.jobs = Raw<Pawn_JobTracker>(); return p; }).ToList();
        var kinds = new List<Kind>();
        Kind K(string what, WorkTypeDef t, int n, bool refuses = false, Pawn only = null, bool slowly = false) { Kind k = null; for (int i = 0; i < n; i++) { k = new Kind { what = what, refuses = refuses, slowly = slowly, only = only, def = Raw<WorkGiverDef>() }; k.def.index = (ushort)id++; k.def.workType = t; k.def.defName = what + i; k.def.requiredCapacities = new List<PawnCapacityDef>(); kinds.Add(k); } return k; }
        K("fire", fire, 1); K("child", care, 2); K("prisoner", warden, 1); K("never", haul, 30); K("refused", craft, 6, refuses: true, slowly: true); K("quick", craft, 6, refuses: true); K("rare", haul, 8); K("often", haul, 4);
        for (int i = 0; i < 4; i++) K("own" + i, craft, 1, only: pawns[i * people / 4]);
        for (int i = 0; i < 2; i++) K("mechanitor" + i, craft, 1, refuses: true, only: pawns[1 + i * people / 2]); // the others are turned down at once, and that says nothing about the map
        foreach (var p in pawns) { p.workSettings = Raw<Pawn_WorkSettings>(); Set(p.workSettings, "workGiversInOrderNormal", kinds.Cast<WorkGiver>().ToList()); Set(p.workSettings, "workGiversDirty", false); }
        var next = pawns.ToDictionary(p => p, p => now + rnd.Next(300)); var jg = new JobGiver_Work(); int searches = 0;
        int lastOrder = now, end = now + days * 60000;
        while (now < end)
        {
            now++;
            foreach (var k in kinds)
            {
                int chance = k.what == "rare" ? 9000 : k.what == "often" ? 1200 : k.what == "quick" ? 20000 : k.what.StartsWith("own") ? 15000 : k.what.StartsWith("mechanitor") ? 90000 : k.what == "child" || k.what == "prisoner" ? 12000 : k.what == "fire" ? 40000 : 0;
                if (chance > 0 && rnd.Next(chance) == 0) { if (k.waiting++ == 0) k.since = now; }
            }
            if (rnd.Next(20000) == 0)
            {
                WorkSkip.Designation_Postfix(); lastOrder = now; // an order: whoever looks next looks at everything
                var p = pawns[rnd.Next(people)]; foreach (var k in kinds) k.nothing.Clear(); int l = kinds.Sum(k => k.Asks); bool got = jg.TryIssueJobPackage(p, default).Job != null; searches++;
                if (!got) Ok(kinds.Sum(k => k.Asks) - l == kinds.Count, "after an order everything is looked at again");
            }
            if (clicks > 0 && rnd.Next(clicks) == 0) { click = true; WorkSkip.Frame(); click = false; foreach (var k in kinds) k.nothing.Clear(); } // the player does something: from here on three others have to look in vain again
            foreach (var p in pawns)
            {
                if (now < next[p]) continue;
                searches++;
                bool job = jg.TryIssueJobPackage(p, default).Job != null;
                next[p] = now + (job ? 300 + rnd.Next(1500) : 100 + rnd.Next(200));
                if (job) continue;
                // he looked for everything he must: emergencies always, and himself at least this often
                foreach (var k in kinds)
                {
                    int age = k.lookedAt.TryGetValue(p, out int at) ? now - at : int.MaxValue;
                    if (k.what == "fire") Ok(age == 0, "a fire is looked for in every search");
                    else if (k.what == "quick") Ok(age == 0, "a kind that is turned down at once is asked in every search");
                    else if (k.what.StartsWith("mechanitor")) Ok(age < 600, $"work the others are turned down for at once: {age} ticks since the own look of the one who can");
                    else if (k.what is "child" or "prisoner") Ok(age < 600, $"{k.what}: {age} ticks since his own look");
                    else if (k.didAt.TryGetValue(p, out int did) && now - did < 60000) Ok(age < 600, $"{k.what}: {age} ticks since the own look of one who did this within the last day");
                    else
                    {
                        Ok(age < Math.Max(600, share), $"{k.what}: {age} ticks since his own look");
                        Ok(age < 600 || k.nothing.Values.Count(t => now - t < 600) >= 3, $"{k.what}: not looked for himself although fewer than three others found nothing lately");
                    }
                }
            }
        }
        return (kinds, searches, kinds.Sum(k => k.looks + k.refusals));
    }

    // ---------------- building (audit of v1.0.62): finishing comes before bringing material, and bringing makes the work for it. The three kinds in the game's order, its own
    // classes; the sites and the clock are made up. Every site must be finished at the very tick it is without the memory. ----------------
    class Site { public int needs, brought, toCome; public bool frame, building, done; public int placed, finished; public readonly Frame thing = Raw<Frame>(); }
    static readonly List<Site> sites = new List<Site>(); static Site got; static string what;
    static int asks;
    static Job Take(string w, Func<Site, bool> wants) { asks++; var x = sites.FirstOrDefault(wants); if (x == null) return null; got = x; what = w; return Raw<Job>(); }
    public class Finish : WorkGiver_ConstructFinishFrames { public override Job NonScanJob(Pawn p) => Take("finish", x => x.frame && x.brought == x.needs && !x.building && !x.done); }
    public class ToFrames : WorkGiver_ConstructDeliverResourcesToFrames { public override Job NonScanJob(Pawn p) => Take("bring", x => x.frame && x.brought + x.toCome < x.needs); }
    public class ToBlueprints : WorkGiver_ConstructDeliverResourcesToBlueprints { public override Job NonScanJob(Pawn p) => Take("bring", x => !x.frame && x.toCome == 0); }
    public class Other : WorkGiver { public bool waits; public override Job NonScanJob(Pawn p) { if (!waits) return null; what = "other"; return Raw<Job>(); } }
    static Frame made; public static bool Replace(ref bool __result, out Thing createdThing, out bool jobEnded) { __result = true; createdThing = made; jobEnded = false; return false; }

    public static bool Nowhere(ref Thing __result) { __result = null; return false; }

    // the game's lists of blueprints and frames change when one comes or goes, not when material goes into it
    static void Listed(ThingRequestGroup group, Site s, bool there) { ref var l = ref ((List<Thing>[])AccessTools.Field(typeof(ListerThings), "listsByGroup").GetValue(map.listerThings))[(int)group]; l ??= new List<Thing>(); if (there) l.Add(s.thing); else l.RemoveAt(l.FindIndex(t => ReferenceEquals(t, s.thing))); }
    static List<int> Build(int skip, int keyed, int share, int people, int walls, int materials, bool otherWork, int seed)
    {
        BigMapPathingMod.Settings.workSkipTicks = skip; BigMapPathingMod.Settings.workSkipKeyedTicks = keyed; BigMapPathingMod.Settings.workShareTicks = share;
        var game = Raw<Game>(); game.tickManager = Raw<TickManager>(); Set(typeof(Current), "gameInt", game); now = 1000000; int id = 300; sites.Clear();
        var build = Raw<WorkTypeDef>(); build.defName = "Construction"; var haul = Raw<WorkTypeDef>(); haul.defName = "Hauling";
        WorkGiver K(WorkGiver g, WorkTypeDef t) { g.def = Raw<WorkGiverDef>(); g.def.index = (ushort)id++; g.def.workType = t; g.def.requiredCapacities = new List<PawnCapacityDef>(); g.def.priorityInType = 400 - id; return g; }
        var order = new List<WorkGiver> { K(Raw<Finish>(), build), K(Raw<ToFrames>(), build), K(Raw<ToBlueprints>(), build), K(Raw<ToFrames>(), haul), K(Raw<ToBlueprints>(), haul), K(new Other { waits = otherWork }, haul) };
        foreach (var g in order) g.def.scanThings = g is WorkGiver_Scanner;
        var pawns = Enumerable.Range(1, people).Select(i => { var p = Raw<Pawn>(); p.thingIDNumber = i; p.def = Raw<ThingDef>(); p.def.race = Raw<RaceProperties>(); p.jobs = Raw<Pawn_JobTracker>(); p.workSettings = Raw<Pawn_WorkSettings>(); Set(p.workSettings, "workGiversInOrderNormal", order); Set(p.workSettings, "workGiversDirty", false); return p; }).ToList();
        var rnd = pawns.ToDictionary(p => p, p => new Random(seed * 100 + p.thingIDNumber)); var next = pawns.ToDictionary(p => p, p => now + rnd[p].Next(300)); var job = pawns.ToDictionary(p => p, p => ("", (Site)null)); var jg = new JobGiver_Work(); int start = now + 5000;
        while (sites.Count == 0 || sites.Any(x => !x.done))
        {
            now++; Ok(now < start + 200000, "building goes on"); if (now >= start + 200000) break;
            if (now == start) for (int i = 0; i < walls; i++) { var s = new Site { needs = materials, placed = now }; sites.Add(s); Listed(ThingRequestGroup.Blueprint, s, true); WorkSkip.Blueprint_Postfix(); }
            foreach (var p in pawns)
            {
                if (now < next[p]) continue;
                var (w, x) = job[p];
                if (w == "bring")
                {
                    if (!x.frame) { made = x.thing; Listed(ThingRequestGroup.Blueprint, x, false); Listed(ThingRequestGroup.BuildingFrame, x, true); Raw<Blueprint_Build>().TryReplaceWithSolidThing(p, out _, out _); x.frame = true; } // as JobDriver_HaulToContainer does it
                    x.toCome--; if (x.needs > 0) { x.brought++; map.enrouteManager.ReleaseFor(x.thing, p); } // what costs nothing is only marked out (JobDriver_PlaceNoCostFrame)
                }
                else if (w == "finish") { x.done = true; x.finished = now; Listed(ThingRequestGroup.BuildingFrame, x, false); }
                what = ""; got = null; jg.TryIssueJobPackage(p, default); job[p] = (what, got); var r = rnd[p];
                if (what == "bring") { got.toCome++; next[p] = now + 150 + r.Next(250); } else if (what == "finish") { got.building = true; next[p] = now + 200 + r.Next(300); } else next[p] = now + (what == "other" ? 300 + r.Next(1200) : 100 + r.Next(200));
            }
        }
        return sites.Select(x => x.finished - x.placed).ToList();
    }

    static string Building(Harmony h)
    {
        h.Patch(AccessTools.Method(typeof(Blueprint), nameof(Blueprint.TryReplaceWithSolidThing)), prefix: new HarmonyMethod(typeof(Test), nameof(Replace))); map.enrouteManager = new EnrouteManager(map); map.listerThings = new ListerThings(ListerThingsUse.Global); string said = "";
        h.Patch(AccessTools.Method(typeof(GenClosest), nameof(GenClosest.ClosestThingReachable)), prefix: new HarmonyMethod(typeof(Test), nameof(Nowhere))); h.Patch(AccessTools.GetDeclaredMethods(typeof(TraverseParms)).Single(m => m.Name == "For" && m.GetParameters()[0].ParameterType == typeof(Pawn)), prefix: new HarmonyMethod(typeof(Test), nameof(Nothing)));
        foreach (var (people, walls, materials, other, name) in new[] { (1, 1, 1, true, "a wall"), (1, 1, 1, false, "a wall, nothing else to do"), (1, 1, 0, true, "one that costs nothing"), (1, 1, 3, true, "three materials"), (3, 1, 3, true, "three materials, three builders"), (1, 24, 1, true, "24 walls"), (3, 24, 1, true, "24 walls, three builders") })
        {
            var game = new List<int>(); var balanced = new List<int>(); var max = new List<int>();
            for (int seed = 0; seed < 60; seed++) { game.Add(Build(0, 0, 0, people, walls, materials, other, seed).Max()); balanced.Add(Build(600, 0, 0, people, walls, materials, other, seed).Max()); max.Add(Build(600, 1500, 2500, people, walls, materials, other, seed).Max()); }
            string Of(List<int> l) { var o = l.OrderBy(x => x).ToList(); return $"{o[o.Count / 2]}/{o[^1]}"; }
            said += $"\n    {name}: the game {Of(game)}, Balanced {Of(balanced)}, Maximum {Of(max)}";
            Ok(game.SequenceEqual(balanced) && game.SequenceEqual(max), $"{name}: finished later with the memory: the game {Of(game)}, Balanced {Of(balanced)}, Maximum {Of(max)}");
        }
        // and only the building kinds are looked at again
        BigMapPathingMod.Settings.workSkipTicks = 600; sites.Clear(); var one = Raw<Pawn>(); one.thingIDNumber = 9; one.def = Raw<ThingDef>(); one.def.race = Raw<RaceProperties>(); one.jobs = Raw<Pawn_JobTracker>(); one.workSettings = Raw<Pawn_WorkSettings>(); var type = Raw<WorkTypeDef>(); type.defName = "Hauling"; now += 100000;
        var both = new List<WorkGiver> { Raw<ToFrames>(), new Kind { what = "" } }; for (int i = 0; i < 2; i++) { both[i].def = Raw<WorkGiverDef>(); both[i].def.index = (ushort)(320 + i); both[i].def.workType = type; both[i].def.requiredCapacities = new List<PawnCapacityDef>(); }
        Set(one.workSettings, "workGiversInOrderNormal", both); Set(one.workSettings, "workGiversDirty", false); var plain = (Kind)both[1]; asks = 0; void Search() { now += 50; new JobGiver_Work().TryIssueJobPackage(one, default); }
        Search(); Search(); Ok(asks == 1 && plain.looks == 1, "remembered: looked once"); map.enrouteManager.ReleaseFor(Raw<Building_Storage>(), one); Search(); Ok(asks == 1, "something put on a shelf is no building site"); map.enrouteManager.ReleaseFor(Raw<Frame>(), one); Search(); Ok(asks == 2 && plain.looks == 1, $"material for a building site: only the building kinds look again ({asks}, {plain.looks})");
        if (Environment.GetEnvironmentVariable("SAY") != null) Console.WriteLine("  ticks from placing to finished, middle/longest:" + said);
        return "a building is finished as soon as without the memory";
    }

    // ---------------- what counts as an order: areas switched on by hand or by the game; and a click ends the sharing, in its frame and the next ----------------
    public static bool Nothing() => false;
    static string Orders(Harmony h)
    {
        foreach (var m in new[] { AccessTools.Method(typeof(Area), "MarkDirty"), AccessTools.Method(typeof(ListerFilthInHomeArea), "Notify_HomeAreaChanged") }) h.Patch(m, prefix: new HarmonyMethod(typeof(Test), nameof(Nothing)));
        T Get<T>(string f) => (T)AccessTools.Field(typeof(WorkSkip), f).GetValue(null);
        var until = Get<Dictionary<long, int>>("until"); var nothing = Get<System.Collections.IDictionary>("nothing"); var look = Activator.CreateInstance(nothing.GetType().GetGenericArguments()[1]);
        var keyed = Get<System.Collections.IDictionary>("keyed"); var same = Activator.CreateInstance(keyed.GetType().GetGenericArguments()[1]);
        map.cellIndices = new CellIndices(10, 10); map.listerFilthInHomeArea = Raw<ListerFilthInHomeArea>(); var all = Raw<AreaManager>(); all.map = map;
        foreach (var t in new[] { typeof(Area_BuildRoof), typeof(Area_NoRoof), typeof(Area_SnowOrSandClear), typeof(Area_PollutionClear), typeof(Area_Allowed), typeof(Area_Home) })
        {
            var a = (Area)RuntimeHelpers.GetUninitializedObject(t); a.areaManager = all; var g = Raw<BoolGrid>(); Set(g, "arr", new bool[100]); Set(g, "width", 10); Set(g, "height", 10); AccessTools.Field(typeof(Area), "innerGrid").SetValue(a, g);
            bool Resets(bool to)
            {
                bool changes = a[new IntVec3(3, 0, 4)] != to; until[7] = 1; nothing[7L] = look; keyed[7L] = same; a[new IntVec3(3, 0, 4)] = to; bool r = until.Count == 0;
                Ok(a[new IntVec3(3, 0, 4)] == to && r == (nothing.Count == 0), t.Name + ": set, and all or nothing forgotten"); Ok(!changes || keyed.Count == 0, t.Name + ": the memory for unchanged lists ends with every change"); until.Clear(); nothing.Clear(); keyed.Clear(); return r;
            }
            bool order = t != typeof(Area_Home);
            Ok(Resets(true) == order, t.Name + ": a cell switched on"); Ok(!Resets(true), t.Name + ": on already"); Ok(!Resets(false), t.Name + ": switched off"); Ok(Resets(true) == order, t.Name + ": and on again");
        }
        BigMapPathingMod.Settings.workShareTicks = 2500; bool Forgets(bool c) { nothing[7L] = look; until[7] = 1; click = c; WorkSkip.Frame(); click = false; bool r = nothing.Count == 0; Ok(until.Count == 1, "a click leaves each colonist's own memory"); nothing.Clear(); until.Clear(); return r; }
        Forgets(false); Ok(!Forgets(false), "no click"); Ok(Forgets(true) && Forgets(false), "a click: in its frame and the next"); Ok(!Forgets(false), "and no longer");
        return "painted areas are orders";
    }

    // with the real clock: an answer that took 30 us is kept, one that took none isn't
    static void Clock(long real)
    {
        var until = (System.Collections.IDictionary)AccessTools.Field(typeof(WorkSkip), "until").GetValue(null); Limit() = real; spin = Stopwatch.Frequency / 33333;
        var p = Raw<Pawn>(); p.thingIDNumber = 1; p.def = Raw<ThingDef>(); p.def.race = Raw<RaceProperties>(); p.jobs = Raw<Pawn_JobTracker>(); p.workSettings = Raw<Pawn_WorkSettings>(); var t = Raw<WorkTypeDef>(); t.defName = "Hauling"; int slow = 0, quick = 0, others = 0;
        var kinds = new[] { true, false, true, false }.Select((s, i) => { var k = new Kind { refuses = i < 2, slowly = s, what = "", def = Raw<WorkGiverDef>() }; k.def.index = (ushort)(900 + i); k.def.workType = t; k.def.requiredCapacities = new List<PawnCapacityDef>(); return (WorkGiver)k; }).ToList();
        turnedDown = kinds[3]; new Harmony("another.mod").Patch(AccessTools.Method(typeof(JobGiver_Work), "PawnCanUseWorkGiver"), prefix: new HarmonyMethod(typeof(Test), nameof(TurnDown)) { priority = Priority.First }); // right after a kind that was searched for 30 us
        Set(p.workSettings, "workGiversInOrderNormal", kinds); Set(p.workSettings, "workGiversDirty", false); Set(Current.Game, "maps", new List<Map>());
        for (int i = 0; i < 200; i++) { now += 1000; WorkSkip.Designation_Postfix(); new JobGiver_Work().TryIssueJobPackage(p, default); if (until.Contains((1L << 20) + 900)) slow++; if (until.Contains((1L << 20) + 901)) quick++; if (until.Contains((1L << 20) + 903)) others++; Ok(until.Contains((1L << 20) + 902), "a search in vain is kept"); }
        Ok(slow == 200 && quick < 20, $"with the real clock: slow answers kept {slow} of 200 times, quick ones {quick}"); Ok(others == 0, $"another mod's own no is kept: {others} of 200 times"); spin = 0; new Harmony("x").UnpatchAll("another.mod");
    }
    static WorkGiver turnedDown; public static bool TurnDown(WorkGiver giver, ref bool __result) { if (giver != turnedDown) return true; __result = false; return false; }

    // ---------------- sleepers ask less often whether the bed is still theirs ----------------
    static int asked; static bool usable = true;
    public static bool CanUse(ref bool __result) { asked++; __result = usable; return false; }
    public class Sleeper : JobDriver { public override bool TryMakePreToilReservations(bool e) => true; protected override IEnumerable<Toil> MakeNewToils() => null; }
    static string Beds(Harmony mod)
    {
        BigMapPathingMod.Settings.bedCheckTicks = 15; BedCheck.Apply(mod);
        Set(Current.Game, "maps", new List<Map> { map });
        var bed = Raw<Building_Bed>(); Set(bed, "mapIndexOrState", (sbyte)0); var p = Raw<Pawn>(); p.thingIDNumber = 77; Set(p, "mapIndexOrState", (sbyte)0); p.jobs = Raw<Pawn_JobTracker>(); var d = Raw<Sleeper>(); p.jobs.curDriver = d;
        bool Ask() => Toils_Bed.BedNoLongerUsable(p, bed, false);
        d.asleep = true; asked = 0; for (int i = 0; i < 3000; i++) { now++; Ok(!Ask(), "a good bed"); } Ok(asked == 200, "asleep: every 15 ticks, " + asked);
        usable = false; int late = 0; while (!Ask()) { now++; late++; } Ok(late < 15, "a bed taken away is noticed after " + late); usable = true;
        d.asleep = false; asked = 0; for (int i = 0; i < 100; i++) { now++; Ask(); } Ok(asked == 100, "awake: every tick"); d.asleep = true;
        Set(bed, "mapIndexOrState", (sbyte)-1); asked = 0; for (int i = 0; i < 100; i++) { now++; Ask(); } Ok(asked == 100, "a bed that is gone: at once"); Set(bed, "mapIndexOrState", (sbyte)0);
        Set(p, "mapIndexOrState", (sbyte)-1); asked = 0; for (int i = 0; i < 100; i++) { now++; Ask(); } Ok(asked == 100, "carried: every tick");
        return "a sleeper asks about the bed every 15 ticks";
    }

    // ---------------- moods the pawn doesn't have, in turns ----------------
    static readonly Dictionary<ThoughtDef, int> lookedFor = new Dictionary<ThoughtDef, int>(); static readonly HashSet<ThoughtDef> there = new HashSet<ThoughtDef>(); static int recalculated;
    static Thought_Situational Look(SituationalThoughtHandler h, ThoughtDef d) { lookedFor[d] = lookedFor.GetValueOrDefault(d) + 1; if (!there.Contains(d)) return null; var t = Raw<Thought_Situational>(); t.def = d; return t; }
    public static bool Recalculate() { recalculated++; return false; }
    static string Moods()
    {
        BigMapPathingMod.Settings.moodTurns = 3; BigMapPathingMod.Settings.fastMood = true;
        var defs = Enumerable.Range(0, 100).Select(_ => Raw<ThoughtDef>()).ToList(); Set(typeof(ThoughtUtility), "situationalNonSocialThoughtDefs", defs);
        Set(typeof(ColonyFast), "tryCreate", (Func<SituationalThoughtHandler, ThoughtDef, Thought_Situational>)Look);
        Set(typeof(ColonyFast), "thoughtsDirtyRef", AccessTools.FieldRefAccess<SituationalThoughtHandler, bool>("thoughtsDirty")); Set(typeof(ColonyFast), "cachedThoughtsRef", AccessTools.FieldRefAccess<SituationalThoughtHandler, List<Thought_Situational>>("cachedThoughts"));
        var h = new SituationalThoughtHandler(Raw<Pawn>()); void Update() => ColonyFast.Mood_Prefix(h, true); var had = (List<Thought_Situational>)AccessTools.Field(typeof(SituationalThoughtHandler), "cachedThoughts").GetValue(h);
        Update(); Ok(lookedFor.Count == 100, "a new pawn: every kind"); lookedFor.Clear();
        for (int round = 0; round < 40; round++) { lookedFor.Clear(); for (int i = 0; i < 3; i++) { int was = lookedFor.Count; Update(); Ok(lookedFor.Count - was is 33 or 34, "a third at a time"); } Ok(lookedFor.Count == 100 && lookedFor.Values.All(v => v == 1), "every kind within three updates"); }
        there.Add(defs[58]); int n = 0; while (had.Count == 0 && n < 10) { Update(); n++; } Ok(n <= 3 && had.Count == 1, "a new thought after " + n + " updates");
        recalculated = 0; lookedFor.Clear(); for (int i = 0; i < 9; i++) Update(); Ok(recalculated == 9 && !lookedFor.ContainsKey(defs[58]) && had.Count == 1, "a thought he has: worked out in every update, never twice");
        h.Notify_SituationalThoughtsDirty(); lookedFor.Clear(); Update(); Ok(lookedFor.Count == 100 && had.Count == 1, "a fresh start: every kind");
        BigMapPathingMod.Settings.moodTurns = 1; lookedFor.Clear(); Update(); Ok(lookedFor.Count == 99, "off: every kind he doesn't have");
        return "new moods within 3 updates";
    }

    // ---------------- drugs to carry ----------------
    static HashSet<ThingDef> wont, has;
    public static bool Takes(ThingDef __1, ref bool __result) { __result = !wont.Contains(__1); return false; }
    public static bool Holds(ThingDef def, ref bool __result) { __result = has.Contains(def); return false; }
    static string Pockets(Harmony mod)
    {
        var rnd = new Random(8); var p = Raw<Pawn>(); p.drugs = Raw<Pawn_DrugPolicyTracker>(); p.drugs.pawn = p; p.inventory = Raw<Pawn_InventoryTracker>(); p.inventory.innerContainer = Raw<ThingOwner<Thing>>(); var giver = new JobGiver_MoveDrugsToInventory();
        var pockets = AccessTools.Method(typeof(SmallFast), "Drugs_Prefix"); int skipped = 0, yes = 0;
        for (int round = 0; round < 3000; round++)
        {
            var defs = Enumerable.Range(0, rnd.Next(12)).Select(_ => { var d = Raw<ThingDef>(); d.ingestible = Raw<IngestibleProperties>(); d.ingestible.drugCategory = rnd.Next(2) == 0 ? DrugCategory.Medical : DrugCategory.Hard; return d; }).ToList();
            wont = defs.Where(_ => rnd.Next(4) == 0).ToHashSet(); has = defs.Where(_ => rnd.Next(3) == 0).ToHashSet(); int some = rnd.Next(3);
            var policy = Raw<DrugPolicy>(); Set(policy, "entriesInt", defs.Select(d => { var e = Raw<DrugPolicyEntry>(); e.drug = d; e.takeToInventory = some > 0 && rnd.Next(5) == 0 ? 1 : 0; e.allowScheduled = rnd.Next(3) == 0; return e; }).ToList()); Set(p.drugs, "curPolicy", policy);
            float game = giver.GetPriority(p), ours = -1f; var args = new object[] { p, ours, true };
            if (!(bool)pockets.Invoke(null, args)) { skipped++; Ok((float)args[1] == game && game == 0f, "drugs to carry: the game says " + game); }
            if (game > 0f) yes++;
        }
        Ok(SmallFast.DrugGuard.Active && skipped > 1000 && yes > 200, $"drugs to carry: {skipped} skipped, {yes} with something to carry, {SmallFast.DrugGuard.Tripped}");
        return $"{skipped} of 3000 drug policies answered at once, all right";
    }

    // ---------------- drone stations without work ----------------
    static Thing theStation;
    static string Drones(Harmony mod, string dir)
    {
        if (!File.Exists(dir + "/ProjectRimFactory.dll")) return "drone stations not tested (no ProjectRimFactory.dll)";
        Assembly.LoadFrom(dir + "/ProjectRimFactory.dll"); DroneStations.Apply(mod); Ok(DroneStations.Status == "hooked", "drone stations: " + DroneStations.Status);
        var t = AccessTools.TypeByName("ProjectRimFactory.Drones.Building_DroneCultivator"); var station = (Thing)RuntimeHelpers.GetUninitializedObject(t); station.thingIDNumber = 12345; station.def = Raw<ThingDef>(); var wait = AccessTools.Field(t, "additionJobSearchTickDelay");
        BigMapPathingMod.Settings.compatDroneStations = true;
        // a try as in the station's Tick: the drone it makes gets the station's area when it is spawned (and one at work gets it again every 60 ticks)
        var area = Raw<Area_Allowed>(); void Gets(Pawn p, Area a, bool isNew = false) { if (isNew || p.playerSettings == null) { p.playerSettings = Raw<Pawn_PlayerSettings>(); Set(p.playerSettings, "pawn", p); Set(p, "mapIndexOrState", (sbyte)-1); Set(p.playerSettings, "allowedAreas", new Dictionary<Map, Area>()); } p.playerSettings.AreaRestrictionInPawnCurrentMap = a; }
        int Tries(int ticks) { int tries = 0; for (int i = 0; i < ticks; i++) { now++; if (now % 60 == 0) Gets(drone, area); if ((now + station.HashOffset()) % (60 + (int)wait.GetValue(station)) != 0) continue; tries++; DroneStations.Make_Prefix(station); Gets(drone, area, true); int w = (int)wait.GetValue(station); if (w < 300) wait.SetValue(station, (w + 1) * 2); } return tries; }
        BigMapPathingMod.Settings.compatDroneStations = false; Tries(20000); int mods = Tries(57000); Ok((int)wait.GetValue(station) == 510 && mods == 100, "the mod's own rhythm: " + mods);
        BigMapPathingMod.Settings.compatDroneStations = true; Tries(5000); int ours = Tries(60000); Ok((int)wait.GetValue(station) == 1940 && ours == 30, "longer waits: " + ours);
        WorkSkip.Designation_Postfix(); Ok((int)wait.GetValue(station) == 510, "an order brings back the mod's longest wait"); int first = now; while ((now + station.HashOffset()) % (60 + (int)wait.GetValue(station)) != 0) now++; Ok(now - first < 570, "after an order it looks within 570 ticks");
        wait.SetValue(station, 0); DroneStations.Make_Prefix(station); Ok((int)wait.GetValue(station) == 0, "short waits are left alone");
        // switched off at the longest wait, by its own switch or with the whole work memory (as the settings window and the presets do it): the mod's own rhythm from here on
        foreach (bool own in new[] { true, false })
        {
            Tries(20000); Ok((int)wait.GetValue(station) == 1940, "the longest wait again");
            if (own) BigMapPathingMod.Settings.compatDroneStations = false; else BigMapPathingMod.Settings.workSkipTicks = 0;
            WorkSkip.Sync(); Ok((int)wait.GetValue(station) == 510 && Tries(57000) == 100, "switched off: the mod's own rhythm again");
            BigMapPathingMod.Settings.compatDroneStations = true; BigMapPathingMod.Settings.workSkipTicks = 600; WorkSkip.Sync(); Ok(WorkSkip.Status == "on", "the memory is back: " + WorkSkip.Status);
        }
        // whose area is changed: only a colonist who gets another one is an order
        var until = (Dictionary<long, int>)AccessTools.Field(typeof(WorkSkip), "until").GetValue(null); bool Order(Pawn p, Area a, bool isNew = false) { until[7] = 1; Gets(p, a, isNew); bool r = until.Count == 0; until.Clear(); return r; }
        var man = Raw<Pawn>(); Ok(!Order(drone, area, true) && !Order(drone, area), "a drone and its area"); Ok(Order(man, area) && Order(man, null) && Order(man, Raw<Area_Allowed>()), "a colonist gets another area"); var his = man.playerSettings.AreaRestrictionInPawnCurrentMap; Ok(!Order(man, his), "the same area again");
        theStation = station;
        return $"a drone station without work looks {ours} times a day instead of {mods * 60 / 57}";
    }

    // ---------------- clicks: what can change a setting is an order, in the frame after it; whatever else ends only the sharing ----------------
    static readonly WindowStack windows = new WindowStack(); static readonly Selector selector = Raw<Selector>(); static readonly DesignatorManager designators = Raw<DesignatorManager>(); static readonly Targeter targeter = new Targeter(); static UnityEngine.KeyCode pressed; static bool mouseDown;
    public static bool Windows(ref WindowStack __result) { __result = windows; return false; }
    public static bool Selected(ref Selector __result) { __result = selector; return false; }
    public static bool Designators(ref DesignatorManager __result) { __result = designators; return false; }
    public static bool Aim(ref Targeter __result) { __result = targeter; return false; }
    public static bool Mouse(ref UnityEngine.Vector2 __result) { __result = new UnityEngine.Vector2(50f, 50f); return false; }
    public static bool Down(int button, ref bool __result) { __result = mouseDown && button == 0; return false; }
    public static bool Key(UnityEngine.KeyCode key, ref bool __result) { __result = pressed == key; return false; }
    public class Pane : Window { public override void DoWindowContents(UnityEngine.Rect r) { } } // a tab of the inspect pane, a dialog
    static string Settings(Thing station)
    {
        Set(typeof(Current), "programStateInt", ProgramState.Playing);
        var until = (Dictionary<long, int>)AccessTools.Field(typeof(WorkSkip), "until").GetValue(null); var list = new List<object>(); Set(selector, "selected", list); var open = (List<Window>)AccessTools.Field(typeof(WindowStack), "windows").GetValue(windows);
        var building = Raw<Building>(); var person = Raw<Pawn>(); var here = new UnityEngine.Rect(0f, 0f, 100f, 100f); var there = new UnityEngine.Rect(500f, 0f, 100f, 100f);
        Window W(WindowLayer layer, UnityEngine.Rect at, bool immediate = false) { Window w = immediate ? Raw<ImmediateWindow>() : Raw<Pane>(); w.layer = layer; w.windowRect = at; return w; }
        // 0 nothing forgotten in the frames after, 1 everything
        int After(object chosen, Window window, bool mouse = true, UnityEngine.KeyCode key = UnityEngine.KeyCode.None, bool overButton = false, Action act = null)
        {
            list.Clear(); if (chosen != null) list.Add(chosen); open.Clear(); if (window != null) open.Add(window); Set(typeof(MapGizmoUtility), "lastMouseOverGizmo", overButton ? Raw<Command_Action>() : null);
            WorkSkip.Frame(); WorkSkip.Frame(); until[7] = 1; mouseDown = mouse; click = true; pressed = key; WorkSkip.Frame(); Ok(until.Count == 1, "not before the interface has acted"); mouseDown = click = false; pressed = 0; act?.Invoke(); WorkSkip.Frame(); int r = until.Count == 0 ? 1 : 0; until[7] = 1; WorkSkip.Frame(); Ok(until.Count == 1, "only once"); until.Clear(); return r;
        }
        foreach (var share in new[] { 0, 2500 }) // Balanced shares nothing, and settings count there too
        {
            BigMapPathingMod.Settings.workShareTicks = share;
            Ok(After(null, null) == 0, "a click on the map"); Ok(After(building, null) == 0, "a click on the map with a building selected"); Ok(After(person, W(WindowLayer.GameUI, here)) == 0, "a tab of a colonist"); Ok(After(null, W(WindowLayer.GameUI, here)) == 0, "a main tab");
            Window animals = Raw<MainTabWindow_Animals>(); animals.layer = WindowLayer.GameUI; animals.windowRect = here; Ok(After(null, animals) == 1, "the table of animals"); animals.windowRect = there; Ok(After(null, animals) == 0, "beside it");
            Ok(After(prisoner, W(WindowLayer.GameUI, here, true)) == 1, "a prisoner's tab"); Ok(After(prisoner, null, overButton: true) == 1, "a mech's button"); Ok(After(prisoner, null) == 0, "a click on the map with a prisoner selected");
            Ok(After(building, W(WindowLayer.GameUI, here, true)) == 1, "a tab of a building"); Ok(After(Raw<Zone_Stockpile>(), W(WindowLayer.GameUI, here, true)) == 1, "a tab of a stockpile"); Ok(After(building, W(WindowLayer.GameUI, there, true)) == 0, "beside the tab");
            Ok(After(building, W(WindowLayer.Super, here)) == 1, "a menu of a building"); Ok(After(person, W(WindowLayer.Super, here)) == 0, "a menu of a colonist"); Ok(After(null, W(WindowLayer.Dialog, here)) == 1, "a dialog"); Ok(After(null, W(WindowLayer.Dialog, here, true)) == 0, "a label drawn over the map");
            Ok(After(building, null, overButton: true) == 1, "a button of a building"); Ok(After(person, null, overButton: true) == 0, "a button of a colonist");
            Ok(After(null, W(WindowLayer.Dialog, there), mouse: false, key: UnityEngine.KeyCode.Return) == 1, "Enter in a dialog"); Ok(After(null, W(WindowLayer.Dialog, there), mouse: false, key: UnityEngine.KeyCode.W) == 0, "the camera key while a dialog is open"); Ok(After(building, null, mouse: false, key: UnityEngine.KeyCode.Return) == 0, "Enter without a dialog");
            Ok(After(building, null, mouse: false, key: UnityEngine.KeyCode.F, act: () => new Command_Action { action = () => { } }.ProcessInput(null)) == 1, "a button by its key"); Ok(After(person, null, mouse: false, act: () => new Command_Action { action = () => { } }.ProcessInput(null)) == 0, "a colonist's button by its key");
            Set(designators, "selectedDesignator", Raw<Designator_Cancel>()); Ok(After(null, null) == 1, "placing something on the map"); Set(designators, "selectedDesignator", null); Set(targeter, "action", (Action<LocalTargetInfo>)(_ => { })); Ok(After(null, null) == 1, "aiming at something"); Set(targeter, "action", null);
        }
        if (station != null)
        {
            var wait = AccessTools.Field(station.GetType(), "additionJobSearchTickDelay"); int Wait(Func<int> what) { wait.SetValue(station, 1000); DroneStations.Make_Prefix(station); Ok((int)wait.GetValue(station) == 1940, "the longest wait"); Ok(what() == 1, "an order"); return (int)wait.GetValue(station); }
            Ok(Wait(() => After(building, W(WindowLayer.GameUI, here, true))) == 1940, "another building's setting is nothing to a drone station"); Ok(Wait(() => After(station, W(WindowLayer.GameUI, here, true))) == 510, "its own setting"); Ok(Wait(() => After(station, null, overButton: true)) == 510, "its own button");
            Set(designators, "selectedDesignator", Raw<Designator_Cancel>()); Ok(Wait(() => After(null, null)) == 510, "something placed on the map, its area perhaps"); Set(designators, "selectedDesignator", null);
        }
        list.Clear(); open.Clear(); return "a building's settings are orders";
    }

    // ---------------- fuel: what somebody with an allowed area doesn't find holds only in there ----------------
    static Pawn asker; static readonly HashSet<Area> fuelIn = new HashSet<Area>(); static bool fuelOutside; static int looked;
    public static bool Fuel(Pawn __0, ref Thing __result) { looked++; var a = (Area)AccessTools.Method(typeof(RefuelWake), "AreaOf").Invoke(null, new object[] { __0 }); __result = (a == null ? fuelOutside || fuelIn.Count > 0 : fuelIn.Contains(a)) ? Raw<Thing>() : null; return false; }
    static readonly MethodInfo find = AccessTools.Method(typeof(RefuelWorkGiverUtility), "FindBestFuel");
    public static bool Ask(Pawn __0, Thing __1, ref bool __result) { __result = find.Invoke(null, new object[] { __0, __1 }) != null; return false; } // of the game's question only its last part: is there fuel for him?
    static string Refuelling(Harmony h, Harmony mod)
    {
        RefuelWake.Apply(mod); h.Patch(find, prefix: new HarmonyMethod(typeof(Test), nameof(Fuel))); h.Patch(AccessTools.Method(typeof(RefuelWorkGiverUtility), "CanRefuel"), prefix: new HarmonyMethod(typeof(Test), nameof(Ask)) { priority = Priority.Last }); 
        BigMapPathingMod.Settings.refuelWake = true; BigMapPathingMod.Settings.refuelWakeTicks = 2500; var waiting = (System.Collections.IDictionary)AccessTools.Field(typeof(RefuelWake), "sleeping").GetValue(null);
        var stove = Raw<ThingWithComps>(); stove.def = Raw<ThingDef>(); stove.thingIDNumber = 4711; Set(stove, "mapIndexOrState", (sbyte)0); var comp = new CompRefuelable { parent = stove, props = new CompProperties_Refuelable { fuelFilter = new ThingFilter() } }; Set(stove, "comps", new List<ThingComp> { comp });
        Area A(int cells = 1) { var a = Raw<Area_Allowed>(); var g = Raw<BoolGrid>(); Set(g, "arr", new bool[100]); Set(g, "trueCountInt", cells); AccessTools.Field(typeof(Area), "innerGrid").SetValue(a, g); return a; }
        Pawn P(Area a) { var p = Raw<Pawn>(); p.playerSettings = Raw<Pawn_PlayerSettings>(); Set(p.playerSettings, "pawn", p); Set(p.playerSettings, "allowedAreas", new Dictionary<Map, Area> { [map] = a }); return p; }
        bool Can(Pawn p, bool forced = false) => RefuelWorkGiverUtility.CanRefuel(p, stove, forced); bool Looks(Pawn p) { int was = looked; Can(p); return looked > was; }
        Area north = A(), south = A(), empty = A(0); Pawn anna = P(null), ben = P(north), cleo = P(north), dora = P(south), emil = P(empty);
        fuelOutside = true; Ok(!Can(ben) && !Looks(ben) && !Looks(cleo), "no fuel in the north: nobody kept there looks again"); Ok(Can(anna) && Can(emil), "somebody who may go everywhere fetches it, also with an area that has no cells");
        Ok(Looks(dora) && !Looks(dora) && !Looks(cleo) && Can(anna), "in the south there is none either, and Anna still finds it"); fuelIn.Add(south); Set(dora.playerSettings, "allowedAreas", new Dictionary<Map, Area> { [map] = null }); Ok(Can(dora), "another area for somebody: he looks anew by himself");
        fuelOutside = false; fuelIn.Clear(); now += 1000; Ok(!Can(anna) && !Looks(ben) && !Looks(P(A())) && !Looks(emil), "none anywhere: nobody looks again"); now += 2400; Ok(!Looks(ben) && !Looks(anna), "the wait counts from there"); now += 200; Ok(Looks(anna), "and ends");
        waiting.Clear(); Can(ben); now += 2000; Can(dora = P(south)); now += 600; Ok(Looks(ben), "a second area doesn't make the first one's wait longer"); waiting.Clear(); fuelIn.Add(north); Can(dora); Ok(Can(ben) && waiting.Count == 1, "found in the north, still none in the south"); Ok(!Looks(dora), "nobody of the south looks again");
        Can(dora, true); Ok(waiting.Count == 0, "ordered: awake for everybody"); waiting.Clear(); BigMapPathingMod.Settings.refuelWake = false;
        Ok(ErrorGuards.Refuel.Active, "refuelling switched itself off: " + ErrorGuards.Refuel.Tripped); return "no fuel in one allowed area is not no fuel anywhere";
    }

    public static int Run()
    {
        var h = new Harmony("test");
        void P(MethodBase m, string with) { if (m == null) throw new Exception("not found: for " + with); h.Patch(m, prefix: new HarmonyMethod(typeof(Test), with)); }
        P(AccessTools.PropertyGetter(typeof(TickManager), "TicksGame"), nameof(Now)); P(AccessTools.PropertyGetter(typeof(Thing), "Map"), nameof(MapOf));
        P(AccessTools.PropertyGetter(typeof(Thing), "MapHeld"), nameof(MapOf)); P(AccessTools.PropertyGetter(typeof(Pawn), "IsColonist"), nameof(Colonist)); P(AccessTools.PropertyGetter(typeof(Pawn), "Drafted"), nameof(No));
        P(AccessTools.PropertyGetter(typeof(RaceProperties), "IsMechanoid"), nameof(No)); P(AccessTools.Method(typeof(Pawn), "WorkTagIsDisabled"), nameof(No)); P(AccessTools.Method(typeof(Pawn), "WorkTypeIsDisabled"), nameof(No));
        P(AccessTools.PropertyGetter(typeof(RaceProperties), "Humanlike"), nameof(No)); // skips the labour check
        Set(typeof(UnityData), "mainThreadId", Thread.CurrentThread.ManagedThreadId);
        map = Raw<Map>(); map.uniqueID = 3;
        var f = Raw<WorkTypeDef>(); f.defName = "Firefighter"; WorkTypeDefOf.Firefighter = f; var d = Raw<WorkTypeDef>(); d.defName = "Doctor"; WorkTypeDefOf.Doctor = d;
        BigMapPathingMod.Settings = new BigMapPathingSettings { workSkipTicks = 600 };
        P(AccessTools.PropertyGetter(typeof(Input), "anyKeyDown"), nameof(Clicked)); P(AccessTools.Method(typeof(Input), "GetMouseButtonUp"), nameof(No));
        // before anything that asks for them is compiled: the interface, and who keeps to his area
        foreach (var (name, with) in new[] { ("WindowStack", nameof(Windows)), ("Selector", nameof(Selected)), ("DesignatorManager", nameof(Designators)), ("Targeter", nameof(Aim)) }) P(AccessTools.PropertyGetter(typeof(Find), name), with);
        P(AccessTools.PropertyGetter(typeof(UI), "MousePositionOnUIInverted"), nameof(Mouse)); P(AccessTools.Method(typeof(Input), "GetMouseButtonDown"), nameof(Down)); P(AccessTools.Method(typeof(Input), "GetKeyDown", new[] { typeof(UnityEngine.KeyCode) }), nameof(Key)); P(AccessTools.PropertyGetter(typeof(Pawn_PlayerSettings), "RespectsAllowedArea"), nameof(Yes));
        long real = Limit(); WorkSkip.Sync(); Ok(WorkSkip.Status == "on", "hooked: " + WorkSkip.Status);
        var a = Play(0, 8, 4); var b = Play(2500, 8, 4);
        Ok(ErrorGuards.WorkSkip.Active, "switched itself off: " + ErrorGuards.WorkSkip.Tripped);
        int Waits(List<Kind> ks, string what, double part) { var w = ks.Where(k => k.what.StartsWith(what)).SelectMany(k => k.waits).OrderBy(x => x).ToList(); return w.Count == 0 ? -1 : w[(int)((w.Count - 1) * part)]; }
        string Table((List<Kind> kinds, int searches, int asks) r) => string.Join(", ", new[] { "rare", "often", "own", "child", "fire" }.Select(w => $"{w} {Waits(r.kinds, w, 0.5)}/{Waits(r.kinds, w, 1)}"));
        Ok(Waits(b.kinds, "rare", 1) <= 600 + 2100, "rare work waits " + Waits(b.kinds, "rare", 1));
        Ok(Waits(b.kinds, "own", 1) <= 2500 + 2100, "work only one can do waits " + Waits(b.kinds, "own", 1));
        var few = Play(2500, 8, 5, 5); Ok(Waits(few.kinds, "rare", 1) <= 600 + 2100, "five colonists: rare work waits " + Waits(few.kinds, "rare", 1));
        var busy = Play(2500, 8, 4, clicks: 1600); Ok((double)busy.asks / busy.searches < 0.6 * a.asks / a.searches, "with a click every 1600 ticks: looks per search " + (double)busy.asks / busy.searches);
        Clock(real);
        double less = 1 - (double)b.asks / b.searches / ((double)a.asks / a.searches);
        double none = 1 - (double)b.kinds.Where(k => k.what is "never" or "refused").Sum(k => k.looks + k.refusals) / b.searches / ((double)a.kinds.Where(k => k.what is "never" or "refused").Sum(k => k.looks + k.refusals) / a.searches);
        Ok(less > 0.4 && none > 0.6, $"looks saved per search: {less:P0}, kinds without work {none:P0}");
        P(AccessTools.Method(typeof(RestUtility), "CanUseBedNow"), nameof(CanUse)); P(AccessTools.Method(typeof(Thought_Situational), "RecalculateState"), nameof(Recalculate)); P(AccessTools.PropertyGetter(typeof(ModsConfig), "IdeologyActive"), nameof(No));
        var mod = new Harmony("gabri.bigmappathing.t"); P(AccessTools.Method(typeof(PawnUtility), "CanTakeDrug"), nameof(Takes)); P(AccessTools.Method(typeof(ThingOwner), "Contains", new[] { typeof(ThingDef) }), nameof(Holds));
        string rest = Orders(h) + "; " + Building(h) + "; " + Beds(mod) + "; " + Moods() + "; " + Pockets(mod) + "; " + Drones(mod, "/mnt/user-data/uploads/294100/2033979700/Assemblies") + "; " + Settings(theStation) + "; " + Refuelling(h, mod);
        Console.WriteLine($"  waits, middle/longest: alone {Table(a)}; shared {Table(b)}; looks per search {(double)a.asks / a.searches:0.0} -> {(double)b.asks / b.searches:0.0}");
        Console.WriteLine(bad == 0 ? $"worktest: with sharing {less:P0} fewer looks per search, {none:P0} fewer for kinds without work; new work waits at most {Waits(b.kinds, "rare", 1)} ticks (alone {Waits(a.kinds, "rare", 1)}); {rest}" : $"worktest: {bad} wrong");
        return bad == 0 ? 0 : 1;
    }
}
