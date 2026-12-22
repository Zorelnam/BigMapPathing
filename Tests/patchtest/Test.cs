// v1.0.58: the built mod's patches on the real game and Combat Extended code, without a running game. Args: folders to load DLLs from.
//  - command buttons (ADR-0093): GizmoGridDrawer.DrawGizmoGridFor over thousands of frames with clicks, keys, selection changes, the mouse on
//    a button and screenshot mode: a click never meets old buttons, nothing older than the limit is shown, and far fewer are collected;
//  - "does the colony have this building?" (ADR-0091): ListerBuildings with buildings coming and going, against counting them;
//  - idle CE turrets (ADR-0091): which turrets skip their decision, and which never do;
//  - plant sway (ADR-0091): after every frame the plants on the map have the value the game's own tick would have given them, others within
//    60 frames, and the game has its list back even when its tick fails.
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
using UnityEngine;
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
    static void Ok(bool b, string n) { if (b) return; bad++; if (told.Add(n)) Console.WriteLine("FAIL " + n); }
    static T Raw<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    static void Set(object o, string field, object v) => AccessTools.Field(o as Type ?? o.GetType(), field).SetValue(o is Type ? null : o, v);

    static int frame = 100; static float clock = 50f; static EventType pass;
    public static bool Frame(ref int __result) { __result = frame; return false; }
    public static bool Clock(ref float __result) { __result = clock; return false; }
    public static bool Kind(ref EventType __result) { __result = pass; return false; } // the engine's own getter asks its interface first

    public static int Run()
    {
        var h = new Harmony("test");
        h.Patch(AccessTools.PropertyGetter(typeof(Time), "frameCount"), prefix: new HarmonyMethod(typeof(Test), nameof(Frame)));
        h.Patch(AccessTools.PropertyGetter(typeof(Time), "realtimeSinceStartup"), prefix: new HarmonyMethod(typeof(Test), nameof(Clock)));
        h.Patch(AccessTools.PropertyGetter(typeof(Event), "type"), prefix: new HarmonyMethod(typeof(Test), nameof(Kind)));
        Event.current = new Event();
        Set(typeof(UnityData), "mainThreadId", Thread.CurrentThread.ManagedThreadId);
        BigMapPathingMod.Settings = new BigMapPathingSettings();
        var game = Raw<Game>(); game.tickManager = Raw<TickManager>(); Set(typeof(Current), "gameInt", game);
        var mod = new Harmony("gabri.bigmappathing");
        string buttons = Buttons(h, mod), have = Have(mod), turrets = Turrets(mod), sway = Sway(h, mod);
        Console.WriteLine(bad == 0 ? $"patchtest: {buttons}; {have}; {turrets}; {sway}" : "patchtest: " + bad + " wrong");
        return bad == 0 ? 0 : 1;
    }

    // ---------------- command buttons ----------------
    sealed class Button : Gizmo { public int at; public float when; public object owner; public override float GetWidth(float m) => 75f; public override GizmoResult GizmoOnGUI(Vector2 p, float m, GizmoRenderParms r) => default; }
    sealed class Thingy : ISelectable
    {
        public IEnumerable<Gizmo> GetGizmos() { collections++; return new Gizmo[] { new Button { at = frame, when = clock, owner = this } }; }
        public string GetInspectString() => ""; public IEnumerable<InspectTabBase> GetInspectTabs() => null;
    }
    static int collections; static bool mouseOn; static List<Gizmo> shown;
    public static bool Grid(IEnumerable<Gizmo> gizmos, ref Gizmo mouseoverGizmo)
    {
        shown = gizmos.ToList();
        mouseoverGizmo = mouseOn && pass == EventType.Repaint ? shown[0] : null;
        return false;
    }

    static string Buttons(Harmony h, Harmony mod)
    {
        h.Patch(AccessTools.Method(typeof(GizmoGridDrawer), nameof(GizmoGridDrawer.DrawGizmoGrid)), prefix: new HarmonyMethod(typeof(Test), nameof(Grid)));
        var root = Raw<Root_Play>(); var ui = Raw<UIRoot_Play>(); ui.screenshotMode = new ScreenshotModeHandler(); ui.windows = Raw<WindowStack>();
        Set(ui.windows, "windows", new List<Window>());
        root.uiRoot = ui; Set(typeof(Current), "rootInt", root);
        BigMapPathingMod.Settings.gizmoRefreshMs = 200;
        ButtonRefresh.Apply(mod);
        var rnd = new System.Random(5);
        var all = Enumerable.Range(0, 6).Select(_ => (object)new Thingy()).ToArray();
        object[] sel = all.Take(1).ToArray();
        int frames = 0, lastInput = -9, lastHover = -9, drawn = 0;

        void Pass(EventType t)
        {
            shown = null;
            pass = t;
            GizmoGridDrawer.DrawGizmoGridFor(sel, out var over);
            if (ui.screenshotMode.Active) { Ok(shown == null, "nothing drawn in screenshot mode"); return; }
            var list = shown.Cast<Button>().ToList(); drawn++;
            Ok(list.Select(b => b.owner).SequenceEqual(sel), "the buttons of the selection");
            bool input = t == EventType.MouseDown || t == EventType.MouseUp || t == EventType.KeyDown || t == EventType.Used;
            if (input) Ok(list.All(b => b.at == frame), "a click or key gets buttons of its own frame");
            else
            {
                Ok(list.All(b => clock - b.when <= 0.2001f), "never older than the limit");
                if (lastInput == frame - 1) Ok(list.All(b => b.at == frame), "fresh in the frame after a click");
                if (lastHover == frame - 1) Ok(list.All(b => b.at == frame), "fresh while the mouse is on a button");
                if (over != null) Ok(((Button)over).at == frame, "an old button is never the one under the mouse");
            }
            if (input) lastInput = frame;
        }

        void OneFrame(bool busy)
        {
            frame++; frames++; clock += 0.033f;
            if (busy)
            {
                if (rnd.Next(20) == 0) sel = all.OrderBy(_ => rnd.Next()).Take(rnd.Next(1, 5)).ToArray();
                if (rnd.Next(15) == 0) mouseOn = !mouseOn;
                if (rnd.Next(60) == 0) ui.screenshotMode.Active = !ui.screenshotMode.Active;
                if (rnd.Next(12) == 0) Pass(rnd.Next(4) switch { 0 => EventType.MouseDown, 1 => EventType.MouseUp, 2 => EventType.KeyDown, _ => EventType.Used });
                if (rnd.Next(10) == 0) Pass(EventType.MouseDrag);
            }
            Pass(EventType.Layout); Pass(EventType.Repaint);
            if (mouseOn && !ui.screenshotMode.Active) lastHover = frame;
            if (busy && rnd.Next(30) == 0) Pass(EventType.MouseDown); // after the picture, should an engine do that
        }

        for (int i = 0; i < 30000; i++) OneFrame(true);
        mouseOn = ui.screenshotMode.Active = false; sel = all.Take(1).ToArray(); OneFrame(false); OneFrame(false);
        int from = collections; frames = 0;
        for (int i = 0; i < 3000; i++) OneFrame(false);
        int calm = collections - from;
        Ok(calm > 3000 / 8 && calm < 3000 / 5, $"calm: collected {calm} times in 3000 frames");
        BigMapPathingMod.Settings.gizmoRefreshMs = 0; from = collections;
        for (int i = 0; i < 100; i++) OneFrame(false);
        Ok(collections - from == 100, "off: every frame");
        return $"command buttons collected {calm} times in 3000 calm frames, always fresh for a click";
    }

    // ---------------- does the colony have this building? ----------------
    static string Have(Harmony mod)
    {
        AccessTools.Method(typeof(SmallFast), "ApplyNow").Invoke(null, new object[] { mod });
        Ok(!SmallFast.HaveAside, "building question patched");
        var rnd = new System.Random(6);
        ListerBuildings New() { var l = Raw<ListerBuildings>(); Set(l, "allBuildingsColonist", new List<Building>()); return l; }
        var maps = new[] { New(), New() };
        var defs = Enumerable.Range(0, 12).Select(i => { var d = Raw<ThingDef>(); d.defName = "d" + i; return d; }).ToArray();
        for (int i = 0; i < 200000; i++)
        {
            var l = maps[rnd.Next(10) == 0 ? 1 : 0]; var list = l.allBuildingsColonist;
            if (rnd.Next(25) == 0)
            {
                if (list.Count > 0 && rnd.Next(2) == 0) list.RemoveAt(rnd.Next(list.Count));
                else { var b = Raw<Building>(); b.def = defs[rnd.Next(rnd.Next(1, 12))]; list.Add(b); }
            }
            if (i == 100000) maps[0] = New(); // another game
            var d = defs[rnd.Next(12)];
            Ok(l.ColonistsHaveBuilding(d) == list.Any(b => b.def == d), "same answer as counting");
        }
        Ok(SmallFast.HaveGuard.Active && SmallFast.HaveGuard.Checks > 100, "self-check ran and passed: " + SmallFast.HaveGuard.Tripped);
        Ok(SmallFast.HaveReused > 50000, "answered from memory: " + SmallFast.HaveReused);
        // a building that changes its kind in place isn't seen by the list; the self-check must notice
        var last = maps[0]; last.allBuildingsColonist.Clear(); var odd = Raw<Building>(); odd.def = defs[0]; last.allBuildingsColonist.Add(odd);
        last.ColonistsHaveBuilding(defs[1]); odd.def = defs[1];
        for (int i = 0; i < 700 && SmallFast.HaveGuard.Active; i++) last.ColonistsHaveBuilding(defs[1]);
        Ok(!SmallFast.HaveGuard.Active && last.ColonistsHaveBuilding(defs[1]), "a wrong memory is noticed and switched off");
        return $"building question right 200,000 times, {SmallFast.HaveReused:N0} from memory";
    }

    // ---------------- idle CE turrets ----------------
    sealed class Special : CombatExtended.Building_TurretGunCE { }

    static string Turrets(Harmony mod)
    {
        BigMapPathingMod.Settings.ceTurretIdleBeat = true;
        TurretIdle.Apply(mod);
        Ok(TurretIdle.CeTurretPatched, "CE turret search patched");
        CeTurretStart.Apply(mod);
        var tm = Find.TickManager;
        void Tick(int t) => Set(tm, "ticksGameInt", t);
        T Make<T>(int id) where T : CombatExtended.Building_TurretGunCE
        {
            var t = Raw<T>(); t.thingIDNumber = id;
            AccessTools.Field(typeof(Thing), "mapIndexOrState").SetValue(t, (sbyte)-1); // not on a map: CE's decision ends at its first line, by forgetting the target
            AccessTools.Field(typeof(Building_Turret), "forcedTarget").SetValue(t, LocalTargetInfo.Invalid);
            t.currentTargetInt = LocalTargetInfo.Invalid; t.globalTargetInfo = RimWorld.Planet.GlobalTargetInfo.Invalid;
            return t;
        }
        // CE's decision sets the warm-up to 0, a skipped one leaves the mark
        bool Skipped(CombatExtended.Building_TurretGunCE t, int mark = -5) { t.burstWarmupTicksLeft = mark; t.TryStartShootSomething(true); return t.burstWarmupTicksLeft == mark; }
        int skips = 0, runs = 0;
        var turret = Make<CombatExtended.Building_TurretGunCE>(1234);
        int now = 100000; while ((now + turret.HashOffsetTicks() - tm.TicksGame) % 15 != 0) now++; // a tick on its beat
        void Empty(CombatExtended.Building_TurretGunCE t, int at) { Tick(at); TurretIdle.Postfix(t, LocalTargetInfo.Invalid, true); } // searched then, found nothing
        Tick(now + 1); Ok(!Skipped(turret), "never searched: decides");
        for (int k = 0; k < 45; k++)
        {
            Empty(turret, now); Tick(now + k);
            bool want = k % 15 != 0 && k < 30, got = Skipped(turret);
            Ok(got == want, $"{k} ticks after an empty search on the beat");
            if (got) skips++; else runs++;
        }
        Empty(turret, now); Tick(now + 3);
        Ok(Skipped(turret), "off the beat: skipped");
        Ok(!Skipped(turret, 5), "warming up: decides");
        AccessTools.Field(typeof(Building_Turret), "forcedTarget").SetValue(turret, new LocalTargetInfo(new IntVec3(5, 0, 5))); Ok(!Skipped(turret), "forced target: decides");
        AccessTools.Field(typeof(Building_Turret), "forcedTarget").SetValue(turret, LocalTargetInfo.Invalid); Ok(Skipped(turret), "skipped again");
        turret.currentTargetInt = new LocalTargetInfo(new IntVec3(5, 0, 5)); Ok(!Skipped(turret), "has a target: decides");
        Ok(!turret.currentTargetInt.IsValid && Skipped(turret), "target forgotten by CE: skipped again");
        turret.targetingWorldMap = true; Ok(!Skipped(turret), "aims at the world map: decides"); turret.targetingWorldMap = false;
        turret.globalTargetInfo = new RimWorld.Planet.GlobalTargetInfo(new IntVec3(5, 0, 5), null, true); Ok(!Skipped(turret), "world target: decides"); turret.globalTargetInfo = RimWorld.Planet.GlobalTargetInfo.Invalid;
        var special = Make<Special>(1234); Empty(special, now); Tick(now + 3); Ok(!Skipped(special), "a turret with code of its own: decides");
        BigMapPathingMod.Settings.ceTurretIdleBeat = false; Ok(!Skipped(turret), "switched off: decides"); BigMapPathingMod.Settings.ceTurretIdleBeat = true;
        TurretIdle.Postfix(turret, new LocalTargetInfo(new IntVec3(5, 0, 5)), true); Ok(!Skipped(turret), "last search found something: decides");
        return $"idle CE turrets decide on their beat ({runs} of {runs + skips} ticks)";
    }

    // ---------------- plant sway ----------------
    static readonly Dictionary<Material, float> swayOf = new Dictionary<Material, float>(); static long sets;
    public static bool SetFloat(Material __instance, int nameID, float value) { if (nameID == ShaderPropertyIDs.SwayHead) { swayOf[__instance] = value; sets++; } return false; }

    static string Sway(Harmony h, Harmony mod)
    {
        h.Patch(AccessTools.Method(typeof(Material), "SetFloat", new[] { typeof(int), typeof(float) }), prefix: new HarmonyMethod(typeof(Test), nameof(SetFloat)));
        var world = Raw<RimWorld.Planet.World>(); world.gameConditionManager = Raw<GameConditionManager>(); Set(world.gameConditionManager, "activeConditions", new List<GameCondition>());
        var game = Current.Game; Set(game, "worldInt", world);
        var data = Raw<PrefsData>(); data.plantWindSway = true; Set(typeof(Prefs), "data", data);
        var map = Raw<Map>();
        WeatherDef Weather() { var w = Raw<WeatherDef>(); w.windSpeedFactor = 1f; return w; }
        map.weatherManager = Raw<WeatherManager>(); map.weatherManager.curWeather = Weather(); map.weatherManager.lastWeather = Weather();
        map.gameConditionManager = Raw<GameConditionManager>(); map.gameConditionManager.ownerMap = map; Set(map.gameConditionManager, "activeConditions", new List<GameCondition>());
        map.listerThings = new ListerThings(ListerThingsUse.Global);
        WindManager Wind() { var w = new WindManager(map); Set(w, "windNoise", new Verse.Noise.Const(0.37)); return w; }
        Set(game, "maps", new List<Map> { map }); game.currentMapIndex = 0;
        var list = (List<Material>)AccessTools.Field(typeof(WindManager), "plantMaterials").GetValue(null);
        var head = AccessTools.FieldRefAccess<WindManager, float>("plantSwayHead");
        var rnd = new System.Random(7);
        var plants = new List<Material>(); var others = Enumerable.Range(0, 50).Select(_ => Raw<Material>()).ToList();
        void Plant() { var m = Raw<Material>(); plants.Add(m); WindManager.Notify_PlantMaterialCreated(m); }
        for (int i = 0; i < 400; i++) Plant();

        // the game's own code first: the same ticks, once per tick over all materials
        var vanilla = Wind(); map.windManager = vanilla; vanilla.WindManagerTick();
        Ok(sets == plants.Count && plants.All(m => swayOf[m] == head(vanilla)) && head(vanilla) > 0.1f, "the game's own tick sets every plant material");

        Set(typeof(Current), "programStateInt", ProgramState.Entry);
        MapTrims.ApplyWind(mod);
        Set(typeof(Current), "programStateInt", ProgramState.Playing);
        var ours = Wind(); map.windManager = ours;
        var onMap = new HashSet<Material>(); long perFrame = 0; int frames = 0, vanillaSets = 0;
        void Draw(Material m) { new LayerSubMesh(null, m).FinalizeMesh(MeshParts.None); if (plants.Contains(m)) onMap.Add(m); }
        for (int i = 0; i < 60; i++) Draw(plants[i]);
        swayOf.Clear(); sets = 0;
        for (int f = 0; f < 3000; f++)
        {
            int ticks = rnd.Next(6) == 0 ? 0 : rnd.Next(1, 20); long before = sets;
            for (int t = 0; t < ticks; t++) { ours.WindManagerTick(); vanillaSets += plants.Count; }
            Ok(sets == before, "nothing during a tick");
            Ok(AccessTools.Field(typeof(WindManager), "plantMaterials").GetValue(null) == (object)list && list.Count == plants.Count, "the game has its list back");
            if (rnd.Next(40) == 0) Plant();
            if (rnd.Next(30) == 0) Draw(rnd.Next(3) == 0 ? others[rnd.Next(others.Count)] : plants[rnd.Next(plants.Count)]);
            long at = sets; MapTrims.MapUpdate_Postfix(map); perFrame += sets - at; frames++;
            Ok(ticks > 0 || sets == at, "nothing while paused");
            Ok(onMap.All(m => swayOf[m] == head(ours)), "every plant on the map sways as in the game");
        }
        for (int f = 0; f < 60; f++) { ours.WindManagerTick(); MapTrims.MapUpdate_Postfix(map); }
        float old = head(ours) - 60 * 0.37f;
        Ok(plants.All(m => swayOf[m] >= old - 0.01f), "plants drawn another way follow within 60 frames");
        Ok(others.All(m => !swayOf.ContainsKey(m)), "nothing but plants is touched");
        var weather = map.weatherManager; map.weatherManager = null;
        try { ours.WindManagerTick(); Ok(false, "the failing tick fails"); } catch (NullReferenceException) { }
        map.weatherManager = weather;
        Ok(AccessTools.Field(typeof(WindManager), "plantMaterials").GetValue(null) == (object)list, "the game has its list back after an error");
        MapTrims.Wind_Prefix(out var first); MapTrims.Wind_Prefix(out var second); MapTrims.Wind_Finalizer(ours, first); MapTrims.Wind_Finalizer(ours, second);
        Ok(AccessTools.Field(typeof(WindManager), "plantMaterials").GetValue(null) == (object)list, "the game has its list back with two maps ticking at once");
        var away = Raw<Map>(); game.Maps.Add(away); long s0 = sets; MapTrims.MapUpdate_Postfix(away); Ok(sets == s0, "another map sets nothing");
        return $"plant sway right after every frame with {(double)perFrame / frames:F0} instead of {(double)vanillaSets / frames:F0} values set per frame";
    }
}
