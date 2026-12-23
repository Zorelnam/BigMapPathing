// v1.0.60 (ADR-0099): people drawn anew in every third picture, with the built mod's hooks on the game's own Pawn.DynamicDrawPhaseAt and the
// engine's own list of draw calls, without a running game or a graphics card. A made-up crowd walks, turns, fights, lies down, gets hit, is
// selected, comes and goes. In every picture every pawn must have all its draw calls, in the game's order, from one drawing that is at most three
// pictures old, at exactly the place where the pawn is now. Args: folders to load DLLs from.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Threading;
using System.Threading.Tasks;
using BigMapPathing;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Waylith.Rendering;
using Waylith.UnityCompat;
using EngineMesh = Waylith.Graphics.Meshes.Mesh;
using EngineMaterial = Waylith.Rendering.Material;
using NMatrix = System.Numerics.Matrix4x4;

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
    static T Raw<T>() { var o = (T)RuntimeHelpers.GetUninitializedObject(typeof(T)); GC.SuppressFinalize(o); return o; }
    static void Set(object o, string field, object v) => (AccessTools.Field(o as Type ?? o.GetType(), field) ?? throw new Exception("no field " + field)).SetValue(o is Type ? null : o, v);
    static readonly System.Random rnd = new System.Random(21);

    static int frame => Time.frameCount; static float dt = 1f / 30f; static readonly HashSet<object> selected = new HashSet<object>();
    static readonly UnityTimeState clock = new UnityTimeState(); static readonly MethodInfo turn = AccessTools.Method(typeof(UnityTimeState), "BeginFrame");
    static void NewFrame() { turn.Invoke(clock, new object[] { dt, 0f }); MeshDrawSubmission.BeginFrame(null, null); }
    public static bool Selected(object obj, ref bool __result) { __result = selected.Contains(obj); return false; }
    public static bool Roped(ref bool __result) { __result = true; return false; } // its class can't be set up without a graphics card
    public static bool TheSelector(ref Selector __result) { __result = selector; return false; }
    static Selector selector;

    public sealed class Vehicle : Pawn { protected override void DrawAt(Vector3 at, bool flip = false) => Emit(this, at, 0); }
    sealed class Man
    {
        public Pawn p; public float x, z, vx, vz, up; public int number, parts; public bool visible, breaks, throws, mirrored, many; public Man carries; public Vector3 At => new Vector3(x, 5f + number * 0.001f + up, z); public float Y => At.y + (number % 9 == 4 ? 2f : 0f); public int drawn = -99; public double time;
    }
    static readonly List<Man> men = new List<Man>(); static readonly Dictionary<Pawn, Man> of = new Dictionary<Pawn, Man>();
    static readonly EngineMesh[] meshes = new EngineMesh[8]; static readonly EngineMaterial[] looks = new EngineMaterial[8]; const int Stamp = 7, Whose = 8;
    static readonly InstancedDrawInfo instances = Raw<InstancedDrawInfo>(); static int prepared; static readonly HashSet<Pawn> ensured = new HashSet<Pawn>();

    // the drawing of one part: which pawn, which part and in which picture it was drawn is written into its properties
    static void Emit(Pawn p, Vector3 at, int part)
    {
        var block = MeshDrawSubmission.ActiveArena; var room = block.Allocate(part % 2 == 0 ? 2 : 3, out var range);
        room[0] = DrawProperty.Int(Stamp, frame); room[1] = DrawProperty.Int(Whose, of[p].number * 100 + part); if (room.Length > 2) room[2] = DrawProperty.Vector(9, new System.Numerics.Vector4(part, 1, 2, 3));
        if (of[p].mirrored) part = 40; var m = NMatrix.Identity; m.M14 = at.x + part * 0.125f; m.M24 = at.y + part * 0.0625f; m.M34 = at.z - part * 0.25f; m.M11 = part + 1;
        MeshDrawSubmission.Enqueue(new MeshDrawCommand(meshes[part % 8], looks[(part + of[p].number) % 8], range, m, part % 2, 1, of[p].many && part == 1 ? instances : null, part, 3));
    }
    public static bool Renderer(PawnRenderer __instance, DrawPhase phase, Vector3 drawLoc)
    {
        var p = (Pawn)AccessTools.Field(typeof(PawnRenderer), "pawn").GetValue(__instance); var man = of[p];
        if (phase == DrawPhase.EnsureInitialized) { ensured.Add(p); return false; }
        if (phase == DrawPhase.ParallelPreDraw) { Interlocked.Increment(ref prepared); return false; }
        for (int i = 1; i < man.parts; i++)
        {
            Emit(p, drawLoc, i);
            if (man.breaks && i == 1) using (MeshDrawSubmission.BeginCapture(new List<MeshDrawCommand>())) { } // its small picture is made half-way
            if (man.carries != null && i == 2) man.carries.p.DynamicDrawPhaseAt(DrawPhase.Draw, drawLoc + new Vector3(0, 0, 0.5f));
            if (man.throws && i == 2) throw new InvalidOperationException("an error while drawing");
        }
        AccessTools.Field(typeof(PawnRenderer), "silhouettePos").SetValue(__instance, drawLoc);
        return false;
    }
    public static bool Parts(Pawn __instance, Vector3 drawLoc) { of[__instance].time += Time.deltaTime; Emit(__instance, drawLoc, 0); return false; } // an aura that moves by the time since the last picture
    static readonly ThingDef kind = Raw<ThingDef>();
    static int before, after; public static void Before() => Interlocked.Increment(ref before); public static void After(Pawn __instance, DrawPhase phase, Vector3 drawLoc, bool __runOriginal) { Interlocked.Increment(ref after); if (!__runOriginal) Interlocked.Increment(ref notRun); if (phase == DrawPhase.Draw && of[__instance].number == 5) Emit(__instance, drawLoc, 50); } // draws something of its own behind number 5
    static int notRun; public static void Lift(Pawn __instance, ref Vector3 drawLoc) { if (of[__instance].number % 9 == 4) drawLoc.y += 2f; } // as a mod does that draws people over its tents

    static Man New(int number, bool vehicle = false)
    {
        Pawn p = vehicle ? Raw<Vehicle>() : Raw<Pawn>(); p.def = kind; p.thingIDNumber = 1000 + number * 7; Set(p, "mapIndexOrState", (sbyte)0);
        var renderer = Raw<PawnRenderer>(); Set(renderer, "pawn", p); Set(renderer, "renderTree", Raw<PawnRenderTree>()); renderer.flasher = Raw<DamageFlasher>(); Set(renderer.flasher, "lastDamageTick", -9999);
        var drawer = Raw<Pawn_DrawTracker>(); drawer.renderer = renderer; Set(p, "drawer", drawer); p.jobs = Raw<Pawn_JobTracker>(); p.stances = Raw<Pawn_StanceTracker>(); p.stances.curStance = new Stance_Mobile();
        var m = new Man { p = p, number = number, x = rnd.Next(100), z = rnd.Next(100), parts = 3 + number % 5, visible = true }; men.Add(m); of[p] = m; return m;
    }

    static readonly System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();
    static MeshDrawSubmissionSnapshot Picture(out List<Man> order)
    {
        NewFrame(); prepared = 0; ensured.Clear();
        var seen = order = men.Where(m => m.visible).ToList(); watch.Start();
        foreach (var m in seen) m.p.DynamicDrawPhaseAt(DrawPhase.EnsureInitialized, m.At);
        Parallel.ForEach(seen, m => m.p.DynamicDrawPhaseAt(DrawPhase.ParallelPreDraw, m.At));
        foreach (var m in seen) try { m.p.DynamicDrawPhaseAt(DrawPhase.Draw, m.At); } catch (InvalidOperationException) { }
        watch.Stop(); Ok(Math.Abs(Time.deltaTime - dt) < 1e-6f, "the length of a picture is put back");
        return MeshDrawSubmission.CaptureSnapshot();
    }
    static int Int(ReadOnlySpan<DrawProperty> ps, int id) { foreach (var p in ps) if (p.PropertyId == id) return p.IntValue; return -1; }

    static void Look(MeshDrawSubmissionSnapshot s, List<Man> order, HashSet<Man> anew, int limit, out int fresh)
    {
        int at = 0; fresh = 0;
        foreach (var m in order)
        {
            int stamp = -1, parts = m.throws ? 3 : m.parts; var seen = new HashSet<int>();
            for (int i = 0; i < parts; i++, at++)
            {
                if (at >= s.CommandCount) { Ok(false, "draw calls are missing"); return; }
                ref readonly var c = ref s.Commands[at]; var ps = s.PropertyArena.GetProperties(c.PropertyRange); int whose = Int(ps, Whose), part = whose % 100, drawn = Int(ps, Stamp);
                Ok(whose / 100 == m.number, "a draw call out of its place"); Ok(seen.Add(part) && (part == i || m.breaks), "a part twice or out of order");
                if (stamp < 0) stamp = drawn; Ok(stamp == drawn, "parts of two drawings in one pawn"); Ok(ps.Length == (part % 2 == 0 ? 2 : 3), "its properties");
                var w = m.At; Ok(Math.Abs(c.Matrix.M14 - (w.x + part * 0.125f)) < 0.001f && Math.Abs(c.Matrix.M24 - (m.Y + part * 0.0625f)) < 0.001f && Math.Abs(c.Matrix.M34 - (w.z - part * 0.25f)) < 0.001f && c.Matrix.M11 == part + 1, "a part not where the pawn is");
                Ok(ReferenceEquals(c.Mesh, meshes[part % 8]) && ReferenceEquals(c.Material, looks[(part + m.number) % 8]) && c.SubmeshIndex == part % 2 && c.RenderQueueOverride == part && c.Layer == 3, "mesh, material, layer");
            }
            if (m.number == 5 && !m.throws) { Ok(at < s.CommandCount && Int(s.PropertyArena.GetProperties(s.Commands[at].PropertyRange), Whose) == 550 && Int(s.PropertyArena.GetProperties(s.Commands[at].PropertyRange), Stamp) == frame, "what another mod's hook draws: in every picture, once"); at++; }
            if (stamp == frame) { fresh++; m.drawn = frame; } else Ok(stamp == m.drawn, "shows a drawing that isn't the last one");
            Ok(frame - stamp < limit, $"a drawing {frame - stamp} pictures old"); if (anew.Contains(m)) Ok(stamp == frame, "not drawn anew after a change");
            var outline = m.p.Drawer.renderer.SilhouettePos; if (!m.throws) Ok((outline - m.At.WithY(m.Y)).magnitude < 0.001f, "the outline isn't where the pawn is");
            Ok(ensured.Contains(m.p) == (stamp == frame), "prepared although shown again, or drawn unprepared");
        }
        Ok(at == s.CommandCount, $"{s.CommandCount - at} draw calls too many"); Ok(prepared == fresh, $"{prepared} prepared by the workers, {fresh} drawn");
    }

    static string Crowd()
    {
        int again = 0, all = 0, worst = 0; var stance = AccessTools.Field(typeof(Stance_Busy), "focusTarg");
        for (int i = 0; i < 90; i++) { var m = New(i, i % 30 == 17); m.many = i == 33; m.vx = (float)rnd.NextDouble() - 0.5f; m.vz = (float)rnd.NextDouble() - 0.5f; }
        for (int round = 0; round < 4000; round++)
        {
            bool calm = round >= 3000; var anew = new HashSet<Man>();
            foreach (var m in men)
            {
                m.x += m.vx; m.z += m.vz; if (rnd.Next(500) == 0) m.x = rnd.Next(100); // walks, sometimes far in one picture
                m.throws = m.breaks = false;
                if (m.many || m.p is Vehicle || m.p.roping != null || m.p.Drawer.renderer.flasher.FlashingNowOrRecently || selected.Contains(m.p) || m.p.Drawer.renderer.HasAnimation) anew.Add(m);
                if (calm) continue;
                if (rnd.Next(60) == 0) { m.p.Rotation = new Rot4((m.p.Rotation.AsInt + 1 + rnd.Next(3)) % 4); anew.Add(m); }
                if (rnd.Next(120) == 0) { m.p.jobs.posture = m.p.jobs.posture == PawnPosture.Standing ? PawnPosture.LayingInBed : PawnPosture.Standing; anew.Add(m); }
                if (rnd.Next(120) == 0) { if (m.p.stances.curStance is Stance_Warmup) m.p.stances.curStance = new Stance_Mobile(); else { var w = Raw<Stance_Warmup>(); w.focusTarg = new LocalTargetInfo(new IntVec3(1, 0, 1)); m.p.stances.curStance = w; } anew.Add(m); }
                if (rnd.Next(200) == 0) { if (!selected.Remove(m.p)) selected.Add(m.p); anew.Add(m); }
                if (rnd.Next(200) == 0) { KeptPeople.Look_Postfix(m.p); anew.Add(m); }
                if (rnd.Next(200) == 0) { KeptPeople.Picture_Postfix(m.p); anew.Add(m); }
                if (rnd.Next(150) == 0) m.visible = !m.visible;
                if (rnd.Next(150) == 0) m.up = rnd.Next(3) * 0.4f; // onto another layer (in bed, in the water)
                if (rnd.Next(200) == 0) { bool hit = m.p.Drawer.renderer.flasher.FlashingNowOrRecently; Set(m.p.Drawer.renderer.flasher, "lastDamageTick", hit ? -9999 : 0); if (!hit) anew.Add(m); }
                if (rnd.Next(300) == 0) { if (m.p.roping != null) m.p.roping = null; else { m.p.roping = Raw<Pawn_RopeTracker>(); anew.Add(m); } }
                if (rnd.Next(300) == 0) { var tree = AccessTools.Field(typeof(PawnRenderer), "renderTree").GetValue(m.p.Drawer.renderer); var f = AccessTools.Field(typeof(PawnRenderTree), "currentAnimation"); f.SetValue(tree, f.GetValue(tree) == null ? Raw<AnimationDef>() : null); anew.Add(m); }
                if (rnd.Next(250) == 0) { m.breaks = m.parts > 2; anew.Add(m); KeptPeople.Look_Postfix(m.p); }
                if (rnd.Next(400) == 0 && m.parts > 3) { m.throws = true; anew.Add(m); KeptPeople.Look_Postfix(m.p); }
            }
            if (round == 3010) { foreach (var m in men) m.time = 0; watch.Reset(); }
            if (round == 3000) { selected.Clear(); foreach (var m in men) { m.visible = true; m.throws = false; m.p.roping = null; Set(m.p.Drawer.renderer.flasher, "lastDamageTick", -9999); AccessTools.Field(typeof(PawnRenderTree), "currentAnimation").SetValue(AccessTools.Field(typeof(PawnRenderer), "renderTree").GetValue(m.p.Drawer.renderer), null); } }
            int b = before, a = after;
            var s = Picture(out var order); Look(s, order, anew, 3, out int fresh);
            Ok(before - b == order.Count * 3 && after - a >= order.Count * 3 - order.Count(m => m.throws), "other mods' hooks run in every picture and phase");
            if (round > 3010) { all += order.Count; again += order.Count - fresh; worst = Math.Max(worst, fresh); }
        }
        foreach (System.Collections.DictionaryEntry e in (System.Collections.IDictionary)AccessTools.Field(typeof(KeptPeople), "states").GetValue(null)) Ok(((Array)AccessTools.Field(e.Value.GetType(), "properties").GetValue(e.Value)).Length <= 64, "the buffers grow without end");
        foreach (var m in men.Where(m => !(m.p is Vehicle))) Ok(Math.Abs(m.time - 990 * dt) < 2.5 * dt, $"effects that go by time: {m.time:0.00} s instead of {990 * dt:0.00}");
        Ok(notRun == 0, $"another mod's hook is told {notRun} times that the pawn wasn't drawn");
        Ok(KeptPeople.Watch.Active, "switched itself off: " + KeptPeople.Watch.Tripped);
        Ok(again > all * 0.62 && worst <= 90 / 3 + 9, $"calm: {again} of {all} shown again, at most {worst} of 90 drawn anew in one picture");
        return $"a crowd of 90: {(double)again / all:P0} shown again, always at the pawn's place; at most {worst} drawn anew in one picture; {watch.Elapsed.TotalMicroseconds / 990 / 90:0.0} us per pawn and picture with the test's drawing";
    }

    static void Others()
    {
        selected.Clear(); var m = men[4]; var one = new HashSet<Man>(); foreach (var o in men) o.visible = o == m; m.throws = m.breaks = false;
        for (int i = 0; i < 9; i++) { var s0 = Picture(out var o0); Look(s0, o0, one, 3, out _); }
        // drawn at a second place in the same picture, with another look (a mirror)
        int again = 0;
        for (int i = 0; i < 9; i++)
        {
            NewFrame(); var there = m.At + new Vector3(30, 0, 0); if (i < 4 || i > 6) m.x += 0.5f; prepared = 0; if (i >= 4 && i <= 6) { m.p.DynamicDrawPhaseAt(DrawPhase.ParallelPreDraw, m.At); Ok(prepared == 1, "asked to prepare before anything was decided"); prepared = 0; }
            foreach (DrawPhase ph in Enum.GetValues(typeof(DrawPhase))) m.p.DynamicDrawPhaseAt(ph, m.At); int first = prepared; m.mirrored = true; m.p.DynamicDrawPhaseAt(DrawPhase.EnsureInitialized, there); m.p.DynamicDrawPhaseAt(DrawPhase.ParallelPreDraw, there); m.p.DynamicDrawPhaseAt(DrawPhase.Draw, there); m.mirrored = false; again += 1 - first; Ok(prepared == first + 1, "the second place is prepared");
            var s = MeshDrawSubmission.CaptureSnapshot(); Ok(s.CommandCount == m.parts * 2, "two places: " + s.CommandCount); Ok(Math.Abs(s.Commands[0].Matrix.M14 - m.x) < 0.001f && s.Commands[0].Matrix.M11 == 1 && s.Commands[m.parts].Matrix.M11 == 41 && Int(s.PropertyArena.GetProperties(s.Commands[m.parts].PropertyRange), Stamp) == frame, "the second place is drawn");
        }
        Ok(again == 6, $"the first place is shown again {again} of 9 times");
        // carrying somebody, who is drawn in the middle of the carrier's drawing
        var child = men[8]; Set(child.p, "mapIndexOrState", (sbyte)-1); m.carries = child; KeptPeople.Look_Postfix(m.p); int both = 0;
        for (int i = 0; i < 9; i++)
        {
            m.x += 0.5f; var s = Picture(out _); Ok(s.CommandCount == m.parts + child.parts, $"carrying: {s.CommandCount} draw calls instead of {m.parts + child.parts}"); int stamp = Int(s.PropertyArena.GetProperties(s.Commands[0].PropertyRange), Stamp); if (stamp != frame) both++;
            for (int c = 0; c < s.CommandCount; c++) { var ps = s.PropertyArena.GetProperties(s.Commands[c].PropertyRange); int whose = Int(ps, Whose), part = whose % 100; Ok(Int(ps, Stamp) == stamp, "carrier and carried from two drawings"); Ok(Math.Abs(s.Commands[c].Matrix.M14 - (m.x + part * 0.125f)) < 0.001f, "carried along"); Ok(c < 3 ? whose / 100 == 4 : c < 3 + child.parts ? whose / 100 == 8 : whose / 100 == 4, "the carried one's place in the order"); }
        }
        Ok(both is 5 or 6, $"carrying: shown again {both} of 9 times"); m.carries = null; Set(child.p, "mapIndexOrState", (sbyte)0); KeptPeople.Look_Postfix(m.p);
        // selected for one picture now and then: the drawing kept before that is out of date
        for (int i = 0; i < 40; i++) { bool sel = i % 4 == 1 || i % 7 == 2; if (sel) selected.Add(m.p); else selected.Clear(); m.drawn = i == 0 ? frame : m.drawn; var s = Picture(out var order); if (i == 0) { m.drawn = Int(s.PropertyArena.GetProperties(s.Commands[0].PropertyRange), Stamp); continue; } Look(s, order, one, 3, out _); }
        selected.Clear();
        // off the map (carried, flying): never kept
        Set(m.p, "mapIndexOrState", (sbyte)-1); for (int i = 0; i < 9; i++) { NewFrame(); m.p.DynamicDrawPhaseAt(DrawPhase.Draw, m.At); var s = MeshDrawSubmission.CaptureSnapshot(); Ok(s.CommandCount == m.parts && Int(s.PropertyArena.GetProperties(s.Commands[0].PropertyRange), Stamp) == frame, "off the map: drawn in every picture"); } Set(m.p, "mapIndexOrState", (sbyte)0);
        // while somebody else collects the draw calls (a picture of its own), the pawn draws for him
        for (int i = 0; i < 6; i++) { NewFrame(); var mine = new List<MeshDrawCommand>(); using (MeshDrawSubmission.BeginCapture(mine)) { m.p.DynamicDrawPhaseAt(DrawPhase.Draw, m.At); } Ok(mine.Count == m.parts && MeshDrawSubmission.CaptureSnapshot().CommandCount == 0, "a picture of its own gets the draw calls: " + mine.Count); }
        // slow pictures: every one is drawn anew; fast ones: about every 100 ms
        foreach (var (step, limit, want) in new[] { (0.2f, 1, 1), (0.05f, 2, 2), (1f / 60f, 6, 6) })
        {
            dt = step; for (int i = 0; i < 80; i++) Look(Picture(out var all), all, one, 12, out _); foreach (var o in men) o.visible = true; int fresh = 0, n = 0; for (int i = 0; i < 60; i++) { var s = Picture(out var order); if (i < 12) { Look(s, order, one, limit, out _); continue; } Look(s, order, one, limit, out int f); fresh += f; n += order.Count; }
            int cars = men.Count(o => o.p is Vehicle || o.many); Ok(Math.Abs((double)(fresh - cars * 48) / (n - cars * 48) - 1.0 / want) < 0.03, $"{1 / step:0} pictures a second: {(double)fresh / n:P0} drawn anew"); foreach (var o in men) o.visible = o == m;
        }
        dt = 1f / 30f;
    }

    public static int Run()
    {
        var h = new Harmony("test"); var other = new Harmony("another.mod");
        void P(MethodBase m, string with) { if (m == null) throw new Exception("not found: for " + with); h.Patch(m, prefix: new HarmonyMethod(typeof(Test), with)); }
        var engine = Raw<UnityRuntime>(); Set(engine, "<Time>k__BackingField", clock); Set(typeof(UnityRuntime), "<Current>k__BackingField", engine); for (int i = 0; i < 100; i++) turn.Invoke(clock, new object[] { dt, 0f });
        selector = Raw<Selector>(); P(AccessTools.PropertyGetter(typeof(Find), "Selector"), nameof(TheSelector)); P(AccessTools.Method(typeof(Selector), "IsSelected"), nameof(Selected));
        P(AccessTools.PropertyGetter(typeof(Pawn_RopeTracker), "HasAnyRope"), nameof(Roped)); P(AccessTools.Method(typeof(PawnRenderer), "DynamicDrawPhaseAt"), nameof(Renderer)); P(AccessTools.Method(typeof(Pawn), "DrawAt"), nameof(Parts));
        Set(typeof(UnityData), "mainThreadId", Thread.CurrentThread.ManagedThreadId); BigMapPathingMod.Settings = new BigMapPathingSettings { keepPeopleMs = 100 };
        kind.size = IntVec2.One; var game = Raw<Game>(); game.tickManager = Raw<TickManager>(); Set(game, "maps", new List<Map> { Raw<Map>() }); Set(typeof(Current), "gameInt", game);
        for (int i = 0; i < 8; i++) { meshes[i] = Raw<EngineMesh>(); looks[i] = Raw<EngineMaterial>(); }
        var draw = AccessTools.Method(typeof(Pawn), nameof(Pawn.DynamicDrawPhaseAt)); other.Patch(draw, prefix: new HarmonyMethod(typeof(Test), nameof(Before)), postfix: new HarmonyMethod(typeof(Test), nameof(After))); other.Patch(draw, prefix: new HarmonyMethod(typeof(Test), nameof(Lift)));
        KeptPeople.Apply(new Harmony("gabri.bigmappathing.t"));
        string crowd = Crowd(); Others();
        Ok(KeptPeople.Watch.Active, "switched itself off: " + KeptPeople.Watch.Tripped);
        Console.WriteLine(bad == 0 ? $"peopletest: {crowd}" : $"peopletest: {bad} wrong");
        return bad == 0 ? 0 : 1;
    }
}
