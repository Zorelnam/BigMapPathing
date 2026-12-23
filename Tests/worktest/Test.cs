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
    static readonly Pawn drone = Raw<Pawn>(); public static bool Colonist(Pawn __instance, ref bool __result) { __result = __instance != drone; return false; }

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
        // the same for the buildings that wait for fuel
        RefuelWake.Apply(mod); var waiting = (System.Collections.IDictionary)AccessTools.Field(typeof(RefuelWake), "sleeping").GetValue(null); var sleep = RuntimeHelpers.GetUninitializedObject(waiting.GetType().GetGenericArguments()[1]);
        bool Wakes(Pawn p, Area a, bool isNew = false) { waiting[station] = sleep; Gets(p, a, isNew); bool r = waiting.Count == 0; waiting.Clear(); return r; }
        Ok(!Wakes(drone, area, true) && !Wakes(drone, area) && !Wakes(man, his), "a drone's area, or the same one again, wakes no building"); Ok(Wakes(man, area) && Wakes(man, null), "a colonist's other area does");
        return $"a drone station without work looks {ours} times a day instead of {mods * 60 / 57}";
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
        string rest = Orders(h) + "; " + Beds(mod) + "; " + Moods() + "; " + Pockets(mod) + "; " + Drones(mod, "/mnt/user-data/uploads/294100/2033979700/Assemblies");
        Console.WriteLine($"  waits, middle/longest: alone {Table(a)}; shared {Table(b)}; looks per search {(double)a.asks / a.searches:0.0} -> {(double)b.asks / b.searches:0.0}");
        Console.WriteLine(bad == 0 ? $"worktest: with sharing {less:P0} fewer looks per search, {none:P0} fewer for kinds without work; new work waits at most {Waits(b.kinds, "rare", 1)} ticks (alone {Waits(a.kinds, "rare", 1)}); {rest}" : $"worktest: {bad} wrong");
        return bad == 0 ? 0 : 1;
    }
}
