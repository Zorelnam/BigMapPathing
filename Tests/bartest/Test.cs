// v1.0.60 (ADR-0098): the colonist bar kept as triangles, with the built mod on the engine's own ImGuiDrawSnapshot.CopyFrom, without a running game, a
// graphics card or the native ImGui: the list of triangles is made here, in ImGui's own memory layout.
//  1. KeptUi alone: thousands of random pictures, each drawn twice, once with the piece drawn, once with it shown as kept. What the render
//     thread gets must be the same triangles, textures, clip rectangles and order. Textures that get another handle, are thrown away, letters that
//     move, draws with a material, lists too long for 16-bit corners.
//  2. BarPicture on the game's own ColonistBar.ColonistBarOnGUI, with the game's bar and with one like [LFS]'s (drawn from a prefix that then lets
//     the game's code run, which draws no portraits): when it must be drawn, how old it may be, what still runs: the bar's bookkeeping and two
//     hooks of another mod, one that always draws something and one that only does when the bar's code ran.
//  3. The installed [LFS] Colonist Portrait has the method that is hooked, and calls it from its hook on the bar. Args: folders to load DLLs from.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Threading;
using BigMapPathing;
using Brutal.ImGuiApi;
using Brutal.Numerics;
using HarmonyLib;
using RimWorld;
using RimWorldWaylith.Imgui;
using UnityEngine;
using UnityStubs.Gui;
using Verse;
using Waylith.Rendering;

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

namespace UIRethemed.ColonistPortrait { internal static class BarDrawer { [MethodImpl(MethodImplOptions.NoInlining)] public static void OnGUI(ColonistBar bar) => Test.Theirs(); } } // named as in that mod, whose method is far too long to be inlined

static unsafe class Test
{
    static int bad;
    static readonly HashSet<string> told = new HashSet<string>();
    static void Ok(bool b, string n) { if (b) return; bad++; if (told.Add(n) && told.Count < 25) Console.WriteLine("FAIL " + n); }
    static T Raw<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    static void Set(object o, string field, object v) => (AccessTools.Field(o as Type ?? o.GetType(), field) ?? throw new Exception("no field " + field)).SetValue(o is Type ? null : o, v);
    static object Get(object o, string field) => AccessTools.Field(o as Type ?? o.GetType(), field).GetValue(o is Type ? null : o);
    static readonly System.Random rnd = new System.Random(12);

    // ---------------- ImGui's list of triangles, in its memory layout ----------------
    struct V { public int size, room; public void* data; }
    static void Add<T>(void* vector, T item) where T : unmanaged
    {
        var v = (V*)vector;
        if (v->size == v->room) { v->room = Math.Max(256, v->room * 2); v->data = NativeMemory.Realloc(v->data, (nuint)(v->room * sizeof(T))); }
        ((T*)v->data)[v->size++] = item;
    }
    static T* Mem<T>(int n = 1) where T : unmanaged => (T*)NativeMemory.AllocZeroed((nuint)(sizeof(T) * n));
    sealed class DrawList
    {
        public readonly ImDrawList* p = Mem<ImDrawList>(); uint first; // the first corner the running command counts from
        public void Clear() { ((V*)&p->CmdBuffer)->size = ((V*)&p->IdxBuffer)->size = ((V*)&p->VtxBuffer)->size = 0; first = 0; }
        public int Corners => ((V*)&p->VtxBuffer)->size;
        // a rectangle, as ImGui adds it: a new command when texture, clip rectangle or the counting of the corners changes
        public void Quad(ImTextureRef tex, float4 clip, float x, float y, float w, float h, uint col)
        {
            if (Corners - first + 4 > 65535) first = (uint)Corners;
            var cmds = (V*)&p->CmdBuffer; var last = cmds->size > 0 ? (ImDrawCmd*)cmds->data + cmds->size - 1 : null;
            if (last == null || last->VtxOffset != first || last->ClipRect.X != clip.X || last->ClipRect.Y != clip.Y || last->ClipRect.Z != clip.Z || last->ClipRect.W != clip.W
                || last->TexRef._TexID.Value != tex._TexID.Value || ((ImTextureDataPtr)last->TexRef._TexData).Ptr != ((ImTextureDataPtr)tex._TexData).Ptr)
            {
                Add(cmds, new ImDrawCmd { ClipRect = clip, TexRef = tex, VtxOffset = first, IdxOffset = (uint)((V*)&p->IdxBuffer)->size });
                last = (ImDrawCmd*)cmds->data + cmds->size - 1;
            }
            ushort i = (ushort)(Corners - first);
            foreach (int k in new[] { 0, 1, 2, 0, 2, 3 }) Add(&p->IdxBuffer, (ushort)(i + k));
            Add(&p->VtxBuffer, new ImDrawVert { pos = new float2(x, y), uv = new float2(0, 0), col = col }); Add(&p->VtxBuffer, new ImDrawVert { pos = new float2(x + w, y), uv = new float2(1, 0), col = col });
            Add(&p->VtxBuffer, new ImDrawVert { pos = new float2(x + w, y + h), uv = new float2(1, 1), col = col }); Add(&p->VtxBuffer, new ImDrawVert { pos = new float2(x, y + h), uv = new float2(0, 1), col = col });
            last->ElemCount += 6;
        }
    }

    static readonly DrawList screen = new DrawList(), window = new DrawList();
    static ImGuiGuiBackend backend; static ImGuiVulkanRenderer renderer; static ImTextureData* letters; static IDictionary handles; static nint nextHandle = 9000;
    static readonly List<GpuTextureAllocation> textures = new List<GpuTextureAllocation>();
    static readonly List<ImGuiMaterialDraw> materials = new List<ImGuiMaterialDraw>();
    static readonly ImGuiDrawSnapshot shot = new ImGuiDrawSnapshot();
    static int frame = 100; static float clock = 50f;

    static void Handle(GpuTextureAllocation t)
    {
        var used = Activator.CreateInstance(handles.GetType().GetGenericArguments()[1]); var set = Activator.CreateInstance(AccessTools.Field(used.GetType(), "DescriptorSet").FieldType, (IntPtr)(++nextHandle));
        AccessTools.Field(used.GetType(), "DescriptorSet").SetValue(used, set); handles[t] = used;
    }
    static GpuTextureAllocation Texture() { var t = Raw<GpuTextureAllocation>(); var v = AccessTools.Field(typeof(GpuTextureAllocation), "_imageView"); v.SetValue(t, Activator.CreateInstance(v.FieldType, (IntPtr)77)); Handle(t); return t; }
    static ImTextureRef Ref(GpuTextureAllocation t) { if (!renderer.TryGetTexRef(t, null, out var r)) throw new Exception("texture gone"); return r; }
    static ImTextureRef Text => new ImTextureRef { _TexData = new ImTextureDataPtr(letters) };
    static ImTextureRef Material(GpuTextureAllocation t, object mark) { materials.Add(new ImGuiMaterialDraw(null, null, Ref(t)._TexID.Value, default, default, (MaterialStorageArray[])mark)); return new ImTextureRef { _TexID = (ImTextureID)(nint)(-materials.Count) }; }

    static void Engine()
    {
        letters = Mem<ImTextureData>(); letters->TexID = (ImTextureID)(nint)5000;
        var atlas = Mem<ImFontAtlas>(); atlas->TexData = new ImTextureDataPtr(letters); var io = Mem<ImGuiIO>(); io->Fonts = new ImFontAtlasPtr(atlas);
        renderer = Raw<ImGuiVulkanRenderer>(); var d = AccessTools.Field(typeof(ImGuiVulkanRenderer), "_userTextures"); handles = (IDictionary)Activator.CreateInstance(d.FieldType); d.SetValue(renderer, handles);
        var host = Raw<ImGuiHost>(); Set(host, "io", new ImGuiIOPtr(io)); Set(host, "renderer", renderer);
        backend = Raw<ImGuiGuiBackend>(); Set(backend, "host", host); Set(backend, "drawList", new ImDrawListPtr(screen.p)); Set(backend, "m00", 1f); Set(backend, "m11", 1f);
        GuiBackend.Current = backend;
        for (int i = 0; i < 30; i++) textures.Add(Texture());
    }

    // what the render thread draws, triangle by triangle
    readonly struct Tri : IEquatable<Tri>
    {
        readonly float4 clip; readonly nint tex; readonly object material; readonly ImDrawVert a, b, c;
        public Tri(ImGuiDrawSnapshot s, ref ImGuiDrawCommand cmd, int i)
        {
            clip = cmd.ClipRect; tex = cmd.TexId; material = null;
            if (tex < 0) { var m = s.MaterialDraws[(int)-tex - 1]; if (-tex > s.MaterialDrawCount) throw new Exception("material number too high"); material = m.StorageArrays; tex = -m.FallbackTextureId; }
            a = s.Vertices[Corner(s, ref cmd, i)]; b = s.Vertices[Corner(s, ref cmd, i + 1)]; c = s.Vertices[Corner(s, ref cmd, i + 2)];
        }
        static int Corner(ImGuiDrawSnapshot s, ref ImGuiDrawCommand cmd, int i) { if (i >= s.IndexCount) throw new Exception("index out of range"); int v = cmd.VtxOffset + s.Indices[i]; if (v < 0 || v >= s.VertexCount) throw new Exception("corner out of range"); return v; }
        static bool Same(in ImDrawVert x, in ImDrawVert y) => x.pos.X == y.pos.X && x.pos.Y == y.pos.Y && x.uv.X == y.uv.X && x.uv.Y == y.uv.Y && x.col == y.col;
        public bool Equals(Tri o) => tex == o.tex && ReferenceEquals(material, o.material) && clip.X == o.clip.X && clip.Y == o.clip.Y && clip.Z == o.clip.Z && clip.W == o.clip.W && Same(a, o.a) && Same(b, o.b) && Same(c, o.c);
    }
    static List<Tri> Finish()
    {
        var data = stackalloc ImDrawData[1]; *data = default; int lists = 0;
        foreach (var l in new[] { screen, window }) if (((V*)&l.p->CmdBuffer)->size > 0) { Add(&data->CmdLists, new ImDrawListPtr(l.p)); data->TotalVtxCount += ((V*)&l.p->VtxBuffer)->size; data->TotalIdxCount += ((V*)&l.p->IdxBuffer)->size; lists++; }
        data->CmdListsCount = lists; data->DisplaySize = new float2(1920, 1080); data->FramebufferScale = new float2(1, 1);
        shot.CopyFrom(new ImDrawDataPtr(data), materials);
        NativeMemory.Free(((V*)&data->CmdLists)->data);
        var res = new List<Tri>();
        for (int c = 0; c < shot.CommandCount; c++) { ref var cmd = ref shot.Commands[c]; if (cmd.ElemCount % 3 != 0) throw new Exception("a command cut inside a triangle"); for (int i = 0; i < cmd.ElemCount; i += 3) res.Add(new Tri(shot, ref cmd, cmd.IdxOffset + i)); }
        screen.Clear(); window.Clear(); materials.Clear();
        return res;
    }

    sealed class Shape { public int tex; public float4 clip; public float x, y, w, h; public uint col; public object mark; }
    static List<Shape> Shapes(int n, bool plain = false) => Enumerable.Range(0, n).Select(_ => new Shape
    {
        tex = rnd.Next(4) == 0 ? -1 : !plain && rnd.Next(12) == 0 ? -2 : rnd.Next(30), clip = rnd.Next(3) == 0 ? new float4(rnd.Next(300), rnd.Next(300), 300 + rnd.Next(900), 300 + rnd.Next(500)) : new float4(0, 0, 1920, 1080),
        x = 400 + rnd.Next(400), y = 10 + rnd.Next(80), w = 2 + rnd.Next(60), h = 2 + rnd.Next(60), col = (uint)rnd.Next(), mark = new MaterialStorageArray[1],
    }).ToList();
    static void Draw(List<Shape> shapes, DrawList list = null)
    {
        foreach (var s in shapes) (list ?? screen).Quad(s.tex == -1 ? Text : s.tex == -2 ? Material(textures[3], s.mark) : Ref(textures[s.tex]), s.clip, s.x, s.y, s.w, s.h, s.col);
    }
    static void Same(List<Tri> live, List<Tri> ours, string what)
    {
        if (live.Count != ours.Count) { Ok(false, $"{what}: {live.Count} triangles drawn, {ours.Count} with the kept piece"); return; }
        for (int i = 0; i < live.Count; i++) if (!live[i].Equals(ours[i])) { Ok(false, $"{what}: another triangle"); return; }
    }

    static double showCost;
    static string Pieces()
    {
        int shown = 0, kept = 0, refusedLetters = 0, refusedGone = 0;
        var a = new KeptUi(); var b = new KeptUi(); // two pieces in one picture
        List<Shape> inA = null, inB = null;
        for (int round = 0; round < 6000; round++)
        {
            frame++;
            bool big = round % 200 == 7, empty = round % 150 == 11;
            var below = Shapes(big ? 16200 : rnd.Next(30), true); var between = Shapes(rnd.Next(8)); var above = Shapes(rnd.Next(30)); var other = Shapes(rnd.Next(6));
            if (rnd.Next(12) == 0) Handle(textures[rnd.Next(30)]); // the engine let go of a handle and made a new one
            bool newA = inA == null || rnd.Next(5) == 0, newB = inB == null || rnd.Next(5) == 0;
            if (rnd.Next(60) == 0) { letters->TexID = (ImTextureID)(nint)(5000 + round); }
            if (rnd.Next(80) == 0) { int g = rnd.Next(30); Set(textures[g], "_disposed", true); handles.Remove(textures[g]); textures[g] = Texture(); if (inA != null && !newA && inA.Any(s => s.tex == g || s.tex == -2 && g == 3)) { Ok(!a.Show(), "a piece with a texture that is gone is shown"); refusedGone++; newA = true; } if (inB != null && !newB && inB.Any(s => s.tex == g || s.tex == -2 && g == 3)) newB = true; }
            if (newA) inA = Shapes(empty ? 0 : big ? 300 : 1 + rnd.Next(80)); if (newB) inB = Shapes(1 + rnd.Next(40));
            // ours
            void Piece(KeptUi k, List<Shape> content, bool draw, ref int shows)
            {
                if (!draw && k.Show()) { shows++; return; }
                if (!draw && k.Valid) { refusedLetters++; Ok(content.Any(s => s.tex == -1), "refused without a reason: " + k.Why); }
                k.Begin(); Draw(content); k.End(); kept++;
            }
            Draw(below); Piece(a, inA, newA, ref shown); Draw(between); Piece(b, inB, newB, ref shown); Draw(above); Draw(other, window);
            var ours = Finish();
            Ok(a.Valid == inA.Count > 0, "kept: " + a.Why); Ok(b.Valid, "kept: " + b.Why);
            // the same picture, all drawn
            frame++; Draw(below); Draw(inA); Draw(between); Draw(inB); Draw(above); Draw(other, window);
            Same(Finish(), ours, "picture " + (big ? "with many corners" : ""));
        }
        Ok(KeptUi.Watch.Active, "switched itself off: " + KeptUi.Watch.Tripped);
        // a piece drawn while the engine draws into a texture, a picture that never ends, a piece inside a piece
        frame++; var target = Raw<UnityEngine.RenderTexture>(); GC.SuppressFinalize(target); Set(backend, "drawTarget", target); a.Begin(); Draw(inA = Shapes(5)); a.End(); Ok(!a.Show(), "shown inside a texture"); Set(backend, "drawTarget", null); Finish(); Ok(!a.Valid, "kept from inside a texture");
        frame++; a.Begin(); Draw(inA); a.End(); screen.Clear(); materials.Clear(); frame++; Draw(inB); var left = Finish(); Ok(!a.Valid, "kept from a picture that never came");
        frame++; a.Begin(); Draw(inA); b.Begin(); Draw(inB); b.End(); a.End(); Finish(); Ok(a.Valid && !b.Valid, "a piece inside a piece");
        frame++; a.Begin(); Draw(Shapes(16500)); a.End(); Finish(); Ok(!a.Valid && a.Why.StartsWith("too much"), "too many corners for one piece: " + a.Why);
        // what it costs: a bar of 2000 rectangles, drawn (as far as the lists go), kept, shown
        frame++; var many = Shapes(2000, true); a.Begin(); Draw(many); a.End(); Finish(); var watch = System.Diagnostics.Stopwatch.StartNew(); for (int i = 0; i < 500; i++) { frame++; a.Show(); Finish(); } showCost = watch.Elapsed.TotalMilliseconds * 2;
        Ok(shown > 6000 && refusedLetters > 20 && refusedGone > 5, $"seen: {shown} shown, {refusedLetters} letters, {refusedGone} gone");
        return $"{shown} kept pieces in 6000 pictures: the same triangles in the same order (a piece of 2000 rectangles shown and checked in {showCost:0} us)";
    }

    // ---------------- the bar ----------------
    static EventType pass; static Vector2 mouse; static bool button, dragging, world; static ColonistBar bar; static List<ColonistBar.Entry> entries; static List<Vector2> locs; static readonly List<object> selected = new List<object>();
    static int drawnBar, otherAfter, groups; static List<Shape> content; static bool replacing;
    public static bool Frame(ref int __result) { __result = frame; return false; }
    public static bool Clock(ref float __result) { __result = clock; return false; }
    public static bool Kind(ref EventType __result) { __result = pass; return false; }
    public static bool MouseAt(ref Vector2 __result) { __result = mouse; return false; }
    public static bool Button(ref bool __result) { __result = button; return false; }
    public static bool Yes(ref bool __result) { __result = true; return false; }
    public static bool No() => false;
    public static bool False(ref bool __result) { __result = false; return false; }
    public static bool Dragging(ref bool __result) { __result = dragging; return false; }
    public static bool World(ref bool __result) { __result = world; return false; }
    public static bool Entries(ColonistBar __instance, ref List<ColonistBar.Entry> __result) { if ((bool)Get(__instance, "entriesDirty")) { Set(__instance, "entriesDirty", false); var all = entries.ToArray(); entries.Clear(); entries.AddRange(all); } __result = entries; return false; } // like the game's, which fills its list again
    public static bool Locs(ref List<Vector2> __result) { __result = locs; return false; }
    public static bool NoMap(ref Map __result) { __result = null; return false; }
    public static bool Chosen(ref List<object> __result) { __result = selected; return false; }
    public static bool Drafted(Pawn __instance, ref bool __result) { __result = __instance.thingIDNumber < 0; return false; }
    public static bool Size1080(ref int __result) { __result = 1080; return false; }
    public static bool NewGroup(ref int __result) { groups++; __result = groups; return false; }
    public static bool Clicks() { groups += 100; return false; }
    // [LFS]'s bar: drawn from a prefix, then the game's code runs
    public static bool Their_Prefix(ColonistBar __instance) { UIRethemed.ColonistPortrait.BarDrawer.OnGUI(__instance); return true; }
    public static void Theirs() { if (pass == EventType.Repaint) { drawnBar++; Draw(content); } }
    // a portrait: the first one draws what the whole bar looks like
    public static bool Portrait(Pawn colonist) { if (!replacing && ReferenceEquals(colonist, entries[0].pawn)) { drawnBar++; Draw(content); } return false; }
    public static void After() { otherAfter++; if (pass == EventType.Repaint) Draw(after); }
    public static void AfterIfRan(bool __runOriginal) { if (pass == EventType.Repaint && __runOriginal) Draw(box); }
    static List<Shape> after = new List<Shape>(), box = new List<Shape>();

    static string Bars(bool lfs)
    {
        replacing = lfs; frame += 10; var h = new Harmony("theirs"); var other = new Harmony("another.mod"); var mod = new Harmony("gabri.bigmappathing.bar" + lfs);
        var gui = AccessTools.Method(typeof(ColonistBar), "ColonistBarOnGUI");
        if (lfs) h.Patch(gui, prefix: new HarmonyMethod(typeof(Test), nameof(Their_Prefix)) { priority = 800 });
        other.Patch(gui, postfix: new HarmonyMethod(typeof(Test), nameof(After))); other.Patch(gui, postfix: new HarmonyMethod(typeof(Test), nameof(AfterIfRan)));
        BigMapPathingMod.Settings.barPictureMs = 500;
        if (lfs) BarPicture.ApplyTheirs(mod); else BarPicture.Apply(mod);
        Ok(BarPicture.Aside == "", "stands aside: " + BarPicture.Aside);
        bar = Raw<ColonistBar>(); bar.drawer = Raw<ColonistBarColonistDrawer>(); var highlight = new List<Pawn>(); Set(bar, "colonistsToHighlight", highlight); Set(bar, "cachedReorderableGroups", new List<int>(new int[40])); void Places() { locs = entries.Select((_, i) => new Vector2(400 + 50 * i, 20)).ToList(); Set(bar, "cachedDrawLocs", locs); }
        var kind = Raw<ThingDef>(); kind.defName = "Human"; kind.category = ThingCategory.Pawn; var pawns = Enumerable.Range(1, 12).Select(i => { var p = Raw<Pawn>(); p.thingIDNumber = i; p.def = kind; return p; }).ToList();
        entries = pawns.Take(9).Select(p => new ColonistBar.Entry(p, null, 0)).ToList(); Places();
        int live = 0, shown = 0; float lastDrawn = -9, lastReason = -9, oldest = 0; List<Shape> onScreen = null; float limit = lfs ? 0.25f : 0.5f;
        mouse = new Vector2(1500, 900); button = dragging = world = false; selected.Clear();
        void Picture(bool busy)
        {
            frame++; clock += 0.033f;
            content = Shapes(40 + rnd.Next(20)); // what the bar looks like changes all the time: moods, pulses
            bool mustDraw = false;
            if (busy)
            {
                if (rnd.Next(80) == 0) mouse = rnd.Next(2) == 0 ? new Vector2(500 + rnd.Next(100), 40) : new Vector2(1000 + rnd.Next(500), 600);
                if (rnd.Next(150) == 0) { button = !button; if (lfs) mustDraw = true; }
                if (rnd.Next(300) == 0) dragging = !dragging;
                if (rnd.Next(100) == 0) { selected.Clear(); for (int i = rnd.Next(4); i > 0; i--) selected.Add(pawns[rnd.Next(12)]); }
                if (rnd.Next(150) == 0) { var p = pawns[rnd.Next(9)]; p.thingIDNumber = -p.thingIDNumber; if (entries.Any(e => e.pawn == p)) mustDraw = true; }
                if (rnd.Next(200) == 0) { Set(bar, "entriesDirty", true); mustDraw = true; }
                if (rnd.Next(300) == 0) { entries = pawns.OrderBy(_ => rnd.Next()).Take(7 + rnd.Next(5)).Select(p => new ColonistBar.Entry(p, null, 0)).ToList(); Places(); Set(bar, "entriesDirty", true); mustDraw = true; }
                if (rnd.Next(300) == 0) { world = !world; mustDraw = true; }
                if (rnd.Next(300) == 0) { highlight.Add(pawns[0]); mustDraw = true; }
                if (rnd.Next(400) == 0) letters->TexID = (ImTextureID)(nint)(6000 + frame);
                if (rnd.Next(10) == 0) { pass = rnd.Next(2) == 0 ? EventType.MouseDown : EventType.KeyDown; int wasAfter = otherAfter; groups = 0; bar.ColonistBarOnGUI(); Ok(groups == entries.Count * 100 && otherAfter == wasAfter + 1, "clicks and keys reach the bar"); }
            }
            string sel = string.Join(",", selected.Select(o => ((Pawn)o).thingIDNumber)); if (sel != lastSel) { mustDraw = true; lastSel = sel; }
            var below = Shapes(10); var above = Shapes(10); after = Shapes(3); box = Shapes(2); int drawn = drawnBar, afters = otherAfter; groups = 0;
            pass = EventType.Layout; bar.ColonistBarOnGUI(); pass = EventType.Repaint;
            Draw(below); bar.ColonistBarOnGUI(); Draw(above);
            var ours = Finish(); bool now = drawnBar > drawn; Ok(otherAfter == afters + 2, "another mod's postfix runs in every pass");
            if (now) { onScreen = content; lastDrawn = clock; live++; } else shown++;
            Ok(highlight.Count == 0, "the highlight list is emptied in every picture");
            Ok(groups == entries.Count * 100 + 1, $"the bar's bookkeeping: {groups} for {entries.Count}, drawn {now}"); Ok(((List<int>)Get(bar, "cachedReorderableGroups")).Take(entries.Count).All(g => g == 1), "the bar's groups");
            bool over = mouse.y < 100, reason = over || dragging || (lfs && button);
            if (reason) lastReason = clock;
            if (reason && onScreen != null && pictures > 0) Ok(now, "live under the mouse, while dragging" + (lfs ? " and while a button is down" : ""));
            if (lfs && clock - lastReason < 1.99f) Ok(now, "live for two seconds after");
            if (mustDraw) Ok(now, "drawn at once after a change");
            oldest = Math.Max(oldest, clock - lastDrawn); Ok(clock - lastDrawn < limit + 0.0001f, "older than the limit");
            frame++; Draw(below); Draw(onScreen); Draw(after); Draw(box); Draw(above); Same(Finish(), ours, "the picture with the bar"); pictures++;
        }
        for (int i = 0; i < 12000; i++) Picture(true);
        // 1000 ms from an older settings file: the game reuses a portrait nobody asked for in a second, so 700 at the most
        BigMapPathingMod.Settings.barPictureMs = 1000; limit = lfs ? 0.25f : 0.7f; oldest = 0;
        mouse = new Vector2(1500, 900); button = dragging = false; for (int i = 0; i < 100; i++) Picture(false);
        live = shown = 0; for (int i = 0; i < 3000; i++) Picture(false);
        Ok(oldest > limit - 0.034f, $"the setting counts up to its limit: {oldest * 1000:0} ms");
        Ok(shown > 3000 * (lfs ? 0.85 : 0.92), $"calm: shown {shown} of 3000 times");
        // a bar that hides itself draws nothing: it is asked in every picture
        var hidden = new List<Shape>(); int asked = drawnBar; for (int i = 0; i < 300; i++) { frame++; clock += 0.033f; content = hidden; pass = EventType.Repaint; bar.ColonistBarOnGUI(); Draw(Shapes(3)); Finish(); }
        Ok(drawnBar - asked >= 298 - (int)(limit / 0.033f), "a hidden bar is asked in every picture: " + (drawnBar - asked));
        Ok(ErrorGuards.BarPicture.Active && KeptUi.Watch.Active, "switched itself off: " + ErrorGuards.BarPicture.Tripped + KeptUi.Watch.Tripped);
        h.UnpatchAll(h.Id); other.UnpatchAll(other.Id); mod.UnpatchAll(mod.Id); BarPicture.Release();
        return $"{(lfs ? "[LFS]'s bar" : "the game's bar")} shown {shown} of 3000 calm times, at most {oldest * 1000:0} ms old";
    }
    static int pictures; static string lastSel = "";

    static string Installed()
    {
        const string dll = "/mnt/user-data/uploads/294100/3847790828/Versions/1.7/Assemblies/UIRethemedColonistPortrait.dll";
        if (!File.Exists(dll)) return "[LFS]'s DLL not at hand";
        var a = AssemblyLoadContext.Default.LoadFromAssemblyPath(dll);
        var draw = a.GetType("UIRethemed.ColonistPortrait.BarDrawer", true).GetMethod("OnGUI", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(ColonistBar) }, null);
        var hook = a.GetType("UIRethemed.ColonistPortrait.Patch_ColonistBar_ColonistBarOnGUI", true).GetMethod("Prefix", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        Ok(draw != null && draw.ReturnType == typeof(void), "[LFS]'s drawing method is not there"); if (draw == null) return "";
        var il = hook.GetMethodBody().GetILAsByteArray(); bool calls = false; for (int i = 0; i + 4 < il.Length; i++) calls |= il[i] == 0x28 && BitConverter.ToInt32(il, i + 1) == draw.MetadataToken;
        Ok(calls, "[LFS]'s hook on the bar doesn't call it"); Ok(draw.GetMethodBody().GetILAsByteArray().Length > 200, "[LFS]'s drawing method could be inlined");
        return "the installed [LFS] has the method";
    }

    public static int Run()
    {
        var h = new Harmony("test");
        void P(MethodBase m, string with) { if (m == null) throw new Exception("not found: for " + with); h.Patch(m, prefix: new HarmonyMethod(typeof(Test), with)); }
        P(AccessTools.PropertyGetter(typeof(Time), "frameCount"), nameof(Frame)); P(AccessTools.PropertyGetter(typeof(Time), "realtimeSinceStartup"), nameof(Clock));
        P(AccessTools.PropertyGetter(typeof(Event), "type"), nameof(Kind)); P(AccessTools.PropertyGetter(typeof(Event), "mousePosition"), nameof(MouseAt)); Event.current = new Event();
        foreach (var m in new[] { "GetMouseButton", "GetMouseButtonDown", "GetMouseButtonUp" }) P(AccessTools.Method(typeof(Input), m), nameof(Button));
        P(AccessTools.PropertyGetter(typeof(ColonistBar), "Visible"), nameof(Yes)); P(AccessTools.PropertyGetter(typeof(ColonistBar), "Entries"), nameof(Entries)); P(AccessTools.PropertyGetter(typeof(ColonistBar), "DrawLocs"), nameof(Locs));
        P(AccessTools.PropertyGetter(typeof(ColonistBar), "ShowGroupFrames"), nameof(False)); P(AccessTools.PropertyGetter(typeof(Prefs), "ShowWeaponsUnderPortraitMode"), nameof(No));
        new Harmony("gabri.bigmappathing.portraits").Patch(AccessTools.Method(typeof(ColonistBarColonistDrawer), "DrawColonist"), prefix: new HarmonyMethod(typeof(Test), nameof(Portrait)));
        P(AccessTools.PropertyGetter(typeof(ColonistBar), "Size"), nameof(No)); P(AccessTools.PropertyGetter(typeof(ColonistBar), "SpaceBetweenColonistsHorizontal"), nameof(No));
        P(AccessTools.PropertyGetter(typeof(ReorderableWidget), "Dragging"), nameof(Dragging)); P(AccessTools.PropertyGetter(typeof(RimWorld.Planet.WorldRendererUtility), "WorldSelected"), nameof(World));
        P(AccessTools.PropertyGetter(typeof(Find), "CurrentMap"), nameof(NoMap)); var selector = Raw<Selector>(); P(AccessTools.PropertyGetter(typeof(Selector), "SelectedObjectsListForReading"), nameof(Chosen)); theSelector = selector; P(AccessTools.PropertyGetter(typeof(Find), "Selector"), nameof(TheSelector));
        P(AccessTools.PropertyGetter(typeof(Pawn), "Drafted"), nameof(Drafted)); P(AccessTools.PropertyGetter(typeof(Screen), "width"), nameof(Size1080)); P(AccessTools.PropertyGetter(typeof(Screen), "height"), nameof(Size1080));
        P(AccessTools.Method(typeof(ReorderableWidget), "NewGroup"), nameof(NewGroup)); P(AccessTools.Method(typeof(ColonistBarColonistDrawer), "HandleClicks"), nameof(Clicks)); P(AccessTools.Method(typeof(CopyPins), "Require"), nameof(No));
        Set(typeof(UnityData), "mainThreadId", Thread.CurrentThread.ManagedThreadId); BigMapPathingMod.Settings = new BigMapPathingSettings();
        Engine();
        KeptUi.Apply(new Harmony("gabri.bigmappathing.pieces"));
        string pieces = Pieces(); new Harmony("x").UnpatchAll("gabri.bigmappathing.pieces");
        string theirs = Bars(true), game = Bars(false), installed = Installed();
        Console.WriteLine(bad == 0 ? $"bartest: {pieces}; {theirs}; {game}; {installed}" : $"bartest: {bad} wrong");
        return bad == 0 ? 0 : 1;
    }
    static Selector theSelector; public static bool TheSelector(ref Selector __result) { __result = theSelector; return false; }
}
