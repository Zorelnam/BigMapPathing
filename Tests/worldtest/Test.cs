// v1.0.60 (ADR-0096): the world outside the map takes turns, with the built mod on the real game code, without a running game. The same made-up
// world (places of several kinds that come, go, fill up and empty, with the world map opened now and then; factions; ideologies; the dead) is played
// twice, first as the game does it, then with the mod's hooks. Every update of every place must happen at the same tick with the same count, in the
// same order, and so must the counts in a save; a faction's goodwill step may be 14 ticks late. Args: folders to load DLLs from.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Threading;
using BigMapPathing;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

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
    public static void Ok(bool b, string n) { if (b) return; bad++; if (told.Add(n) && told.Count < 25) Console.WriteLine("FAIL " + n); }
    public static T Raw<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    public static void Set(object o, string field, object v) => AccessTools.Field(o as Type ?? o.GetType(), field).SetValue(o is Type ? null : o, v);
    public static object Get(object o, string field) => AccessTools.Field(o as Type ?? o.GetType(), field).GetValue(o is Type ? null : o);

    public static List<string> log; // what happened, in order
    public static int now;
    static bool open;
    public static bool WorldOpen(ref bool __result) { __result = open; return false; }
    public static bool Now(ref int __result) { __result = now; return false; }

    // ---------------- places ----------------
    public class Place : MapParent { protected override void TickInterval(int d) { base.TickInterval(d); log.Add($"{now} {ID} update {d}"); } }
    public class Outpost : Settlement { protected override void TickInterval(int d) { base.TickInterval(d); log.Add($"{now} {ID} settlement {d}"); } }
    public class Busy : MapParent { protected override void Tick() { base.Tick(); log.Add($"{now} {ID} busy"); } protected override void TickInterval(int d) { base.TickInterval(d); log.Add($"{now} {ID} busyupdate {d}"); } }
    public class Fast : WorldObject { protected override int UpdateRateTicks => 4; protected override void TickInterval(int d) { base.TickInterval(d); log.Add($"{now} {ID} fast {d}"); } }
    public class Quiet15 : WorldObjectComp { public override void CompTickInterval(int d) { log.Add($"{now} {parent.ID} part {d}"); } }
    public class EachTick : WorldObjectComp { public override void CompTick() { log.Add($"{now} {parent.ID} parttick"); } }
    public class Live : Thing { public override int UpdateRateTicks => 15; protected override void TickInterval(int d) { } protected override void Tick() { log.Add($"{now} {thingIDNumber} thing"); } }
    public class Box : MapParent, IThingHolder
    {
        public ThingOwner<Thing> things;
        ThingOwner IThingHolder.GetDirectlyHeldThings() => things;
        void IThingHolder.GetChildHolders(List<IThingHolder> l) { }
        protected override void TickInterval(int d) { base.TickInterval(d); log.Add($"{now} {ID} box {d}"); }
    }

    static WorldObjectDef def;
    static T New<T>(int id, params WorldObjectComp[] comps) where T : WorldObject
    {
        var o = Raw<T>(); o.def = def; o.ID = id; var l = comps.ToList(); foreach (var c in l) c.parent = o; Set(o, "comps", l); return o;
    }
    static ThingOwner<Thing> Owner(object holder, bool dont, params int[] ids)
    {
        var t = Raw<ThingOwner<Thing>>(); var inner = new List<Thing>();
        foreach (int id in ids) { var th = Raw<Live>(); th.thingIDNumber = id; Set(th, "mapIndexOrState", (sbyte)-1); th.def = thing; inner.Add(th); }
        Set(t, "innerList", inner); Set(t, "owner", holder); t.dontTickContents = dont; return t;
    }
    static ThingDef thing;

    static (List<string> log, List<string> saves) PlayPlaces(int seed, int ticks)
    {
        var rnd = new Random(seed); log = new List<string>(); var saves = new List<string>();
        var holder = Raw<WorldObjectsHolder>(); var all = new List<WorldObject>(); Set(holder, "worldObjects", all);
        int nextId = seed * 1000;
        WorldObject Make()
        {
            int id = rnd.Next(3) == 0 ? rnd.Next(int.MaxValue) : nextId++; // some with an offset where the clock runs over
            switch (rnd.Next(9))
            {
                case 0: return New<Busy>(id);
                case 1: return New<Fast>(id);
                case 2: return New<Place>(id, new Quiet15());
                case 3: return New<Place>(id, new EachTick());
                case 4: { var b = New<Box>(id); b.things = Owner(b, false); return b; }
                case 5: { var s = New<Outpost>(id); var tr = new Settlement_TraderTracker(s); s.trader = tr; if (rnd.Next(2) == 0) { Set(tr, "stock", Owner(tr, true, 70000000 + id % 1000)); Set(tr, "lastStockGenerationTicks", now); } return s; }
                default: return New<Place>(id);
            }
        }
        now = 26000000 + rnd.Next(1000); open = false;
        for (int i = 0; i < 120; i++) { var o = Make(); Set(o, "tickDelta", rnd.Next(16)); all.Add(o); }
        for (int t = 0; t < ticks; t++)
        {
            now++;
            if (rnd.Next(100) == 0) all.Add(Make());
            if (rnd.Next(100) == 0) all.RemoveAt(rnd.Next(all.Count));
            if (rnd.Next(400) == 0) { int i = rnd.Next(all.Count - 1); var x = all[i]; all[i] = all[i + 1]; all[i + 1] = x; }
            if (rnd.Next(300) == 0) open = !open;
            if (rnd.Next(500) == 0) now += rnd.Next(40); // the clock is moved
            holder.WorldObjectsHolderTick();
            if (rnd.Next(60) == 0)
            {
                WorldTurns.Save_Prefix(); // the hook of a save, called by hand (Scribe.mode is set)
                saves.Add(now + ": " + string.Join(" ", all.Select(o => (int)Get(o, "tickDelta"))));
            }
        }
        return (log, saves);
    }

    static int HeldThings(Harmony mod)
    {
        // a place that starts to hold something: it ticks every tick from its next turn at the latest, and stops as late once it is empty
        var holder = Raw<WorldObjectsHolder>(); var all = new List<WorldObject>(); Set(holder, "worldObjects", all);
        var boxes = Enumerable.Range(0, 40).Select(i => { var b = New<Box>(500 + i); b.things = Owner(b, false); all.Add(b); return b; }).ToList();
        log = new List<string>(); int late = 0, ticks = 0; var rnd = new Random(3); open = false;
        for (int round = 0; round < 60; round++)
        {
            foreach (var b in boxes) b.things = Owner(b, false, round % 2 == 0 ? new[] { b.ID } : new int[0]);
            int from = now + 1;
            for (int t = 0; t < 40 + rnd.Next(20); t++)
            {
                now++; log.Clear(); holder.WorldObjectsHolderTick();
                if (++ticks > 15) foreach (var l in log) if (l.Contains(" box ")) Ok(l.EndsWith(" 15"), "update of a box that filled up or emptied: " + l.Substring(l.IndexOf(" box ")));
                foreach (var b in boxes)
                {
                    bool ticked = log.Contains($"{now} {b.ID} thing");
                    if (round % 2 == 1) Ok(!ticked, "an empty box ticks something");
                    else if (!ticked) { late = Math.Max(late, now - from + 1); Ok(now - from < 15, "what a place holds waits more than its next update"); }
                }
            }
        }
        return late;
    }

    // ---------------- factions ----------------
    static Dictionary<Faction, int> goodwill; static Faction player;
    public static bool Base(Faction __instance, ref int __result) { __result = goodwill[__instance]; return false; }
    public static bool Natural(ref int __result) { __result = 0; return false; }
    public static bool Player(ref Faction __result) { __result = player; return false; }
    public static bool Affect(Faction __instance, int goodwillChange, ref bool __result) { log.Add($"{now} {__instance.loadID} goodwill {goodwillChange}"); goodwill[__instance] += goodwillChange; __result = true; return false; }
    public static bool No() => false;
    public static bool False(ref bool __result) { __result = false; return false; }
    public static bool Kidnapped(KidnappedPawnsTracker __instance) { if (__instance.KidnappedPawnsListForReading.Count > 0) log.Add($"{now} kidnapped"); return false; }

    static (List<string> log, int[] timers) PlayFactions(int ticks)
    {
        var rnd = new Random(9); log = new List<string>(); goodwill = new Dictionary<Faction, int>();
        var m = Raw<FactionManager>(); var all = new List<Faction>(); Set(m, "allFactions", all); Set(m, "toRemove", new List<Faction>()); m.goodwillSituationManager = Raw<GoodwillSituationManager>();
        now = 26000000; var fdef = Raw<FactionDef>(); var enemy = Raw<FactionDef>(); enemy.permanentEnemy = true;
        for (int i = 0; i < 79; i++)
        {
            var f = Raw<Faction>(); f.loadID = i; f.def = i % 9 == 4 ? enemy : fdef; f.temporary = i % 13 == 5;
            f.kidnapped = new KidnappedPawnsTracker(f); Set(f, "predatorThreats", new List<PredatorThreat>());
            if (i == 7) ((List<Pawn>)Get(f.kidnapped, "kidnappedPawns")).Add(Raw<Pawn>());
            goodwill[f] = i % 5 == 0 ? 20 : i % 2 == 0 ? 80 : -75; Set(f, "naturalGoodwillTimer", 3000000 - rnd.Next(4000)); all.Add(f);
        }
        player = all[3];
        for (int t = 0; t < ticks; t++) { now++; m.FactionManagerTick(); }
        return (log, all.Select(f => (int)Get(f, "naturalGoodwillTimer")).ToArray());
    }

    // ---------------- ideologies, the dead ----------------
    static int ideoTicks; public static bool IdeoTick() { ideoTicks++; return false; }
    static int walked; public static void Removed() => walked++;

    public static int Run()
    {
        var h = new Harmony("test");
        void P(MethodBase m, string with) { if (m == null) throw new Exception("not found: for " + with); h.Patch(m, prefix: new HarmonyMethod(typeof(Test), with)); }
        P(AccessTools.PropertyGetter(typeof(WorldRendererUtility), "WorldSelected"), nameof(WorldOpen));
        P(AccessTools.PropertyGetter(typeof(TickManager), "TicksGame"), nameof(Now));
        P(AccessTools.Method(typeof(Game), "FindMap", new[] { typeof(MapParent) }), nameof(NoMap));
        Set(typeof(UnityData), "mainThreadId", Thread.CurrentThread.ManagedThreadId);
        BigMapPathingMod.Settings = new BigMapPathingSettings();
        var game = Raw<Game>(); game.tickManager = Raw<TickManager>(); Set(typeof(Current), "gameInt", game);
        def = Raw<WorldObjectDef>(); def.comps = new List<WorldObjectCompProperties>(); thing = Raw<ThingDef>(); thing.comps = new List<CompProperties>(); thing.tickerType = TickerType.Normal;
        P(AccessTools.PropertyGetter(typeof(Faction), "NaturalGoodwill"), nameof(Natural)); P(AccessTools.Method(typeof(Faction), "BaseGoodwillWith"), nameof(Base)); P(AccessTools.PropertyGetter(typeof(Faction), "OfPlayer"), nameof(Player));
        P(AccessTools.PropertyGetter(typeof(Faction), "ShouldHaveLeader"), nameof(False));
        P(AccessTools.Method(typeof(Faction), "TryAffectGoodwillWith"), nameof(Affect)); P(AccessTools.Method(typeof(GoodwillSituationManager), "GoodwillManagerTick"), nameof(No));
        P(AccessTools.Method(typeof(SettlementProximityGoodwillUtility), "CheckSettlementProximityGoodwillChange"), nameof(No));
        P(AccessTools.Method(typeof(KidnappedPawnsTracker), "KidnappedPawnsTrackerTick"), nameof(Kidnapped));
        P(AccessTools.PropertyGetter(typeof(Faction), "IsPlayer"), nameof(IsPlayer)); P(AccessTools.PropertyGetter(typeof(Faction), "HasGoodwill"), nameof(HasGoodwill));
        P(AccessTools.Method(typeof(NamePlayerFactionAndSettlementUtility), "CanNameFactionNow"), nameof(False));
        P(AccessTools.PropertyGetter(typeof(Find), "WorldObjects"), nameof(NoPlaces));
        P(AccessTools.Method(typeof(SettlementDefeatUtility), "CheckDefeated"), nameof(No));
        P(AccessTools.Method(typeof(CopyPins), "Require"), nameof(No));
        Scribe.mode = LoadSaveMode.Saving; // for the save hook; nothing here saves or loads
        const int seeds = 12, ticks = 6000;
        var game1 = Enumerable.Range(1, seeds).Select(s => PlayPlaces(s, ticks)).ToList();
        var f1 = PlayFactions(9000);

        var mod = new Harmony("gabri.bigmappathing.t");
        BigMapPathingMod.Settings.worldTurns = true;
        // the test's own stubs hook what a faction does; the mod stands aside for other mods' hooks there, so they count as ours here
        WorldTurns.Apply(mod);
        Set(typeof(WorldTurns), "factionsAside", ""); Ok((string)Get(typeof(WorldTurns), "placesAside") == "", "places stand aside: " + Get(typeof(WorldTurns), "placesAside"));
        int updates = 0;
        for (int s = 1; s <= seeds; s++)
        {
            var b = PlayPlaces(s, ticks); var a = game1[s - 1];
            int d = Enumerable.Range(0, Math.Min(a.log.Count, b.log.Count)).FirstOrDefault(i => a.log[i] != b.log[i], -1);
            Ok(a.log.Count == b.log.Count && d < 0, $"world {s}: {a.log.Count} things happen in the game, {b.log.Count} with turns; first difference: {(d < 0 ? "-" : a.log[d] + " / " + b.log[d])}");
            int e = Enumerable.Range(0, Math.Min(a.saves.Count, b.saves.Count)).FirstOrDefault(i => a.saves[i] != b.saves[i], -1);
            Ok(e < 0, $"world {s}: counts in a save: {(e < 0 ? "-" : a.saves[e] + "\n / " + b.saves[e])}");
            updates += a.log.Count;
        }
        Scribe.mode = LoadSaveMode.Inactive;
        int late = HeldThings(mod);
        var g = Get(typeof(WorldTurns), "Watch") as Guard; Ok(g.Active, "switched itself off: " + g.Tripped);

        var f2 = PlayFactions(9000);
        Ok(g.Active, "switched itself off: " + g.Tripped);
        string Kind(string l) => l.Substring(l.IndexOf(' ') + 1); int At(string l) => int.Parse(l.Substring(0, l.IndexOf(' ')));
        var kid1 = f1.log.Where(l => l.EndsWith("kidnapped")).ToList(); var kid2 = f2.log.Where(l => l.EndsWith("kidnapped")).ToList();
        var g1 = f1.log.Where(l => l.Contains("goodwill")).OrderBy(Kind).ThenBy(At).ToList(); var g2 = f2.log.Where(l => l.Contains("goodwill")).OrderBy(Kind).ThenBy(At).ToList();
        Ok(kid1.SequenceEqual(kid2) && kid1.Count == 9000, "a faction with a kidnapped person ticks every tick");
        Ok(g1.Count == g2.Count && g1.Count > 30, $"goodwill steps: {g1.Count} / {g2.Count}");
        for (int i = 0; i < Math.Min(g1.Count, g2.Count); i++) Ok(Kind(g1[i]) == Kind(g2[i]) && Math.Abs(At(g1[i]) - At(g2[i])) <= 14, $"goodwill step: {g1[i]} / {g2[i]}");
        for (int i = 0; i < f1.timers.Length; i++) Ok(Math.Abs(f1.timers[i] - f2.timers[i]) <= 28, $"counter of faction {i}: {f1.timers[i]} / {f2.timers[i]}");
        int visits = 0; { var m = Raw<FactionManager>(); var all = goodwill.Keys.OrderBy(f => f.loadID).ToList(); for (int t = 0; t < 1500; t++) { now++; visits += WorldTurns.Factions(all).Count; } }

        // ideologies: only the ones in use, all of them every 2000 ticks, the game's order
        P(AccessTools.Method(typeof(Ideo), "IdeoTick"), nameof(IdeoTick));
        BigMapPathing.IdeoTrims.Apply(mod); Set(typeof(IdeoTrims), "aside", "");
        var im = Raw<IdeoManager>(); var ideos = Enumerable.Range(0, 52).Select(_ => Raw<Ideo>()).ToList(); Set(im, "ideos", ideos); Set(im, "toRemove", new List<Ideo>());
        Set(typeof(IdeoTrims), "builtFor", ideos); Set(typeof(IdeoTrims), "builtCount", 52); var live = (List<Ideo>)Get(typeof(IdeoTrims), "live"); live.Add(ideos[4]); live.Add(ideos[30]);
        now = 26000100; Set(typeof(IdeoTrims), "builtAt", now); for (int t = 0; t < 200; t++) { now++; im.IdeoManagerTick(); }
        Ok(ideoTicks == 400, $"ideologies in use tick every tick: {ideoTicks}");
        now = 26002000; ideoTicks = 0; im.IdeoManagerTick(); Ok(ideoTicks == 52, $"all ideologies every 2000 ticks: {ideoTicks}");

        // the dead
        var dead = new HashSet<Pawn> { Raw<Pawn>() }; int seen = 0;
        for (now = 26000000; now < 26001000; now++) if (WorldTurns.Dead(dead).Count == 1) seen++;
        Ok(seen == 4, "the dead are walked every 250 ticks");
        Console.WriteLine(bad == 0 ? $"worldtest: {seeds} worlds, {updates} updates of places at the same tick with the same count, saves equal; held things at most {late} ticks later; factions {visits / 1500f:0.#} of 79 per tick, {g1.Count} goodwill steps within 14 ticks" : $"worldtest: {bad} wrong");
        return bad == 0 ? 0 : 1;
    }
    public static bool NoMap(ref Map __result) { __result = null; return false; }
    public static bool IsPlayer(Faction __instance, ref bool __result) { __result = __instance.loadID == 3; return false; }
    public static bool HasGoodwill(Faction __instance, ref bool __result) { __result = !__instance.temporary; return false; }
    public static bool NoPlaces(ref WorldObjectsHolder __result) { var w = Raw<WorldObjectsHolder>(); Set(w, "settlements", new List<Settlement>()); __result = w; return false; }
}
