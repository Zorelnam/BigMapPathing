// v1.0.59 (ADR-0094): the picture handed to the engine, with the built mod on the real game and engine DLLs, without a running game or a
// graphics card. A made-up map (sections, layers of every kind, pieces that change, corpses, other things) goes through the engine's own
// MapRenderFeature.CaptureFrame twice for every state: once drawn the game's way with the engine's own ordering, once with the kept pieces.
// What the render thread would draw, in its order, must be the same list: same mesh buffers, material data, place and order.
// Args: folders to load DLLs from.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Threading;
using BigMapPathing;
using Brutal.VulkanApi.Abstractions;
using HarmonyLib;
using UnityEngine;
using Verse;
using Waylith.Graphics.Meshes;
using Waylith.Rendering;
using EngineMesh = Waylith.Graphics.Meshes.Mesh;
using EngineShader = Waylith.Rendering.Shader;
using Graphics = UnityEngine.Graphics;
using Material = UnityEngine.Material;
using MaterialPropertyBlock = UnityEngine.MaterialPropertyBlock;
using Mesh = UnityEngine.Mesh;
using Shader = UnityEngine.Shader;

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
    static void Ok(bool b, string n) { if (b) return; bad++; if (told.Add(n) && told.Count < 30) Console.WriteLine("FAIL " + n); }
    static T Raw<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    static void Set(object o, string field, object v) => AccessTools.Field(o as Type ?? o.GetType(), field).SetValue(o is Type ? null : o, v);
    static object Get(object o, string field) => AccessTools.Field(o as Type ?? o.GetType(), field).GetValue(o is Type ? null : o);

    // ---------------- the world around it ----------------
    static int frame = 100;
    static Map map; static Camera camera; static MeshUploader uploader; static float cameraHeight = 65f; static float zoom = 30f;
    static float seconds = 50f, perFrame = 1f / 30f; // the clock on the wall
    public static bool Frame(ref int __result) { __result = frame; return false; }
    public static bool Seconds(ref float __result) { __result = seconds; return false; }
    public static bool MapNow(ref Map __result) { __result = map; return false; }
    public static bool CameraNow(ref Camera __result) { __result = camera; return false; }
    public static bool Yes(ref bool __result) { __result = true; return false; }
    public static bool No() => false;
    public static bool Uploader(ref MeshUploader __result) { __result = uploader; return false; }
    public static bool NoTexture(ref Waylith.Rendering.Texture __result) { __result = null; return false; }
    public static bool NoLayout(ref MaterialLayout __result) { __result = MaterialLayout.Empty(); return false; }
    public static bool NoInput(ref ShaderVertexInputLayout __result) { __result = new ShaderVertexInputLayout(new ShaderVertexInputSlot[0]); return false; }
    public static bool RootSize(ref float __result) { __result = zoom; return false; }
    public static bool View(Camera cam, ref CameraView __result)
    {
        var v = new System.Numerics.Matrix4x4(1, 0, 0, -50, 0, 0, 1, -50, 0, 1, 0, -cameraHeight, 0, 0, 0, 1); // straight down
        if (cam != null && ReferenceEquals(cam, second) && tilted) { v.M31 = 0.3f; v.M32 = 0.954f; }
        __result = new CameraView(v, System.Numerics.Matrix4x4.Identity, v, -1); return false;
    }

    // a second camera that makes a picture of its own (a reflection)
    static Camera second; static bool tilted, secondOn; static UnityEngine.RenderTexture target; static object features2; static MethodInfo capture2; static List<Drawn> picture;
    public static bool Cameras(List<Camera> results) { results.Add(camera); if (secondOn) results.Add(second); return false; }
    public static bool Target(Camera __instance, ref UnityEngine.RenderTexture __result) { __result = ReferenceEquals(__instance, second) ? target : null; return false; }
    public static bool Picture(IReadOnlyList<FinalDrawItem> __1) { picture = __1.Select(Seen).ToList(); return false; }

    // the graphics card: every upload gives a mesh new buffers, as the engine's uploader does
    static readonly HashSet<EngineMesh> pending = new HashSet<EngineMesh>();
    sealed class Bytes { public byte data; }
    static GpuMeshBuffer Buffer()
    {
        var b = new GpuMeshBuffer(); object box = default(BufferAllocationInfo);
        ref byte r = ref Unsafe.As<Bytes>(box).data; for (int i = 0; i < Unsafe.SizeOf<BufferAllocationInfo>(); i++) Unsafe.Add(ref r, i) = 1;
        AccessTools.Field(typeof(GpuMeshBuffer), "<Allocation>k__BackingField").SetValue(b, box);
        return b;
    }
    public static bool Drain()
    {
        foreach (var m in pending)
            if (m.VertexCount == 0 || m.CpuStorage.SubMeshes.Length == 0) m.GpuResource.SetBuffers(new GpuMeshBuffer[0], null, m.IndexFormat, m.CpuStorage.Layout, m.CpuStorage.SubMeshes.ToArray(), m.Bounds, m.Version);
            else m.GpuResource.SetBuffers(new[] { Buffer() }, Buffer(), m.IndexFormat, m.CpuStorage.Layout, m.CpuStorage.SubMeshes.ToArray(), m.Bounds, m.Version);
        pending.Clear();
        return false;
    }

    static readonly int Color = ShaderPropertyId.GetOrCreate("_Color"), Clock = ShaderPropertyId.GetOrCreate("_TestClock"), Amount = ShaderPropertyId.GetOrCreate("_Amount");
    static EngineShader NewShader(string name, int queue, bool clock)
    {
        var slot = typeof(MaterialUniformSlot).GetConstructors()[0];
        MaterialUniformSlot Slot(int id, MaterialUniformType t, string n, int at) => (MaterialUniformSlot)slot.Invoke(new object[] { at, t, n, id, t == MaterialUniformType.Float ? MaterialUniformValue.FromFloat(0) : MaterialUniformValue.FromVector(t, default), -1, false, false });
        var slots = new List<MaterialUniformSlot> { Slot(Color, MaterialUniformType.Vector4, "_Color", 0), Slot(Amount, MaterialUniformType.Float, "_Amount", 16) };
        if (clock) slots.Add(Slot(Clock, MaterialUniformType.Vector4, "_TestClock", 32));
        var def = new ShaderProgramDefinition { vertexShaderFileName = name, fragmentShaderFileName = name, renderQueue = new RenderQueueValue(queue) };
        return new EngineShader(name, "Map/" + name, def, null, new MaterialLayout(slots.ToArray(), new MaterialTextureSlot[0], 64), null, null, new ShaderVertexInputLayout(new ShaderVertexInputSlot[0]));
    }

    static object feature; static MethodInfo capture; static FieldInfo checking; static Harmony mod;
    static readonly System.Random rnd = new System.Random(11);

    public static int Run()
    {
        var h = new Harmony("test");
        void P(MethodBase m, string with) { if (m == null) throw new Exception("not found: for " + with); h.Patch(m, prefix: new HarmonyMethod(typeof(Test), with)); }
        var game = Assembly.Load("RimWorld");
        P(AccessTools.PropertyGetter(typeof(Time), "frameCount"), nameof(Frame)); P(AccessTools.PropertyGetter(typeof(Time), "realtimeSinceStartup"), nameof(Seconds));
        P(AccessTools.PropertyGetter(typeof(Find), "CurrentMap"), nameof(MapNow));
        P(AccessTools.PropertyGetter(typeof(CameraDriver), "MyCamera"), nameof(CameraNow));
        P(AccessTools.PropertyGetter(typeof(RimWorld.Planet.WorldRendererUtility), "DrawingMap"), nameof(Yes));
        P(AccessTools.Method(typeof(GpuTextureService), "FlushPendingTextureCommands"), nameof(No));
        P(AccessTools.PropertyGetter(typeof(Waylith.Graphics.GraphicsDevice), "MeshUploads"), nameof(Uploader));
        P(AccessTools.Method(typeof(MeshUploader), "DrainPendingUploads"), nameof(Drain));
        P(AccessTools.PropertyGetter(game.GetType("RimWorldWaylith.Rendering.WaterDepthTargets"), "Output"), nameof(NoTexture));
        P(AccessTools.Method(game.GetType("RimWorldWaylith.Rendering.UnityBuiltinGlobals"), "Publish"), nameof(No));
        P(AccessTools.Method(typeof(UnityStubs.Rendering.CameraViewFactory), "GetView"), nameof(View));
        P(AccessTools.Method(typeof(Camera), "GetActiveCameras"), nameof(Cameras));
        P(AccessTools.PropertyGetter(typeof(Camera), "targetTexture"), nameof(Target));
        P(AccessTools.Method(game.GetType("RimWorldWaylith.Rendering.CameraTextureBaker"), "RenderItems"), nameof(Picture));
        P(AccessTools.Method(typeof(ShaderSourceLoader), "CreateMaterialLayout"), nameof(NoLayout));
        P(AccessTools.Method(typeof(ShaderSourceLoader), "CreateVertexInputLayout"), nameof(NoInput));
        P(AccessTools.Method(typeof(EngineShader), "ValidateStageInterfaces"), nameof(No));
        P(AccessTools.Method(typeof(CopyPins), "Require"), nameof(No));
        P(AccessTools.PropertyGetter(typeof(CameraDriver), "ZoomRootSize"), nameof(RootSize));
        P(AccessTools.PropertyGetter(typeof(MapDrawer), "ViewRect"), nameof(ViewRect));
        Set(typeof(UnityData), "mainThreadId", Thread.CurrentThread.ManagedThreadId);
        BigMapPathingMod.Settings = new BigMapPathingSettings { keepMapPieces = true, keepCorpses = true, selfChecks = true };
        EngineMesh.UploadRequested += m => pending.Add(m);
        EngineMesh.ReleaseRequested += m => { pending.Remove(m); m.GpuResource.ClearBuffers(-1); };
        uploader = Raw<MeshUploader>(); camera = Raw<Camera>(); map = Raw<Map>();
        var driver = Raw<CameraDriver>(); Set(driver, "config", new CameraMapConfig_Normal()); Set(typeof(Current), "cameraDriverInt", driver);
        Set(typeof(MeshDrawSubmission), "drawItemMaker", new DrawItemFactory(null));
        var ft = game.GetType("RimWorldWaylith.Rendering.MapRenderFeature");
        feature = RuntimeHelpers.GetUninitializedObject(ft);
        Set(feature, "graphicsDevice", Raw<Waylith.Graphics.GraphicsDevice>());
        Set(feature, "waterDepthTargets", RuntimeHelpers.GetUninitializedObject(game.GetType("RimWorldWaylith.Rendering.WaterDepthTargets")));
        Set(feature, "depthOrder", Activator.CreateInstance(game.GetType("RimWorldWaylith.Rendering.TransparentDepthOrder"), true));
        capture = AccessTools.Method(ft, "CaptureFrame");
        checking = AccessTools.Field(typeof(DrawOrder), "checking");
        second = new Camera { cullingMask = -1 }; target = Raw<UnityEngine.RenderTexture>();
        var ct = game.GetType("RimWorldWaylith.Rendering.CameraCaptureFeature");
        features2 = Activator.CreateInstance(ct, Get(feature, "graphicsDevice"), RuntimeHelpers.GetUninitializedObject(game.GetType("RimWorldWaylith.Rendering.CameraTextureBaker")));
        capture2 = AccessTools.Method(ct, "CaptureFrame");
        mod = new Harmony("gabri.bigmappathing.test");

        string heights = Heights(game), pieces = Pieces(), corpses = Corpses(h), big = Big();
        Console.WriteLine($"drawtest: {heights}; {pieces}; {corpses}; {big}{(bad == 0 ? "" : "; " + bad + " WRONG")}");
        return bad == 0 ? 0 : 1;
    }

    // ---------------- see-through things by height ----------------
    delegate void ComputeDel(MeshDrawCommand[] commands, int count, in System.Numerics.Matrix4x4 view);
    static string Heights(Assembly game)
    {
        DrawOrder.Apply(mod);
        var one = new Waylith.Rendering.Material(NewShader("Sorted", 2450, false), "sorted"); var cube = new EngineMesh(); cube.CpuStorage.SetSubMeshCount(1);
        var waiting = (System.Collections.IList)AccessTools.Field(typeof(MeshDrawSubmission), "Commands").GetValue(null);
        for (int round = 0; round < 300; round++)
        {
            frame++; MeshDrawSubmission.BeginFrame(null, null);
            int n = rnd.Next(1, 200); for (int i = 0; i < n; i++) MeshDrawSubmission.Enqueue(new MeshDrawCommand(cube, one, default, System.Numerics.Matrix4x4.CreateTranslation(i, 0, 0), 0, 1));
            if (round % 2 == 1) for (int k = rnd.Next(1, 4); k > 0; k--) { int x = rnd.Next(n), y = rnd.Next(n); (waiting[x], waiting[y]) = (waiting[y], waiting[x]); } // as when several threads draw
            var snap = MeshDrawSubmission.CaptureSnapshot();
            Ok(snap.CommandCount == n && !snap.Commands.Take(n).Where((c, i) => c.Matrix.M41 != i).Any(), "draw calls in the order they were made");
        }
        Ok(DrawOrder.SortsSkipped >= 150 && DrawOrder.SortsSkipped < 200, "sorted only when needed: " + DrawOrder.SortsSkipped);

        var type = game.GetType("RimWorldWaylith.Rendering.TransparentDepthOrder");
        var through = new Waylith.Rendering.Material(NewShader("HeightThrough", 3000, false), "through"); var solid = new Waylith.Rendering.Material(NewShader("HeightSolid", 2450, false), "solid");
        var flat = new EngineMesh(); flat.CpuStorage.SetSubMeshCount(1);
        cameraHeight = 15;
        float top = 0; bool below = false;
        ushort[] Ranks(MeshDrawCommand[] c, bool theirs)
        {
            object o = Activator.CreateInstance(type, true); CameraView v = default; View(null, ref v); var m = v.View; if (below) m.M34 = 20; // a camera under everything, looking up: the higher, the farther
            checking.SetValue(null, theirs);
            AccessTools.Method(type, "Compute").Invoke(o, new object[] { c, c.Length, m });
            checking.SetValue(null, false);
            return ((ushort[])Get(o, "ranks")).Take(c.Length).ToArray();
        }
        int pairs = 0;
        for (int round = 0; round < 300; round++)
        {
            bool odd = round % 3 == 2; // heights the game doesn't use too
            var c = new MeshDrawCommand[rnd.Next(1, 400)];
            for (int i = 0; i < c.Length; i++)
            {
                float y = odd && rnd.Next(6) == 0 ? (float)(rnd.NextDouble() * 80 - 30) : rnd.Next(3) == 0 ? rnd.Next(40) * 0.36585367f : (float)rnd.NextDouble() * 14.6f;
                if (rnd.Next(3) == 0 && i > 0) y = c[rnd.Next(i)].Matrix.M24; // the same height as another
                y = MathF.Round(y * 4096f) / 4096f;
                var at = System.Numerics.Matrix4x4.Identity; at.M14 = rnd.Next(300); at.M34 = rnd.Next(300); at.M24 = y;
                c[i] = new MeshDrawCommand(flat, rnd.Next(4) == 0 ? solid : through, default, at, 0, 1);
            }
            top = cameraHeight = odd ? 15 + rnd.Next(51) : 15; below = !odd && rnd.Next(5) == 0; if (below) top = 1000;
            var a = Ranks(c, true); var b = Ranks(c, false);
            for (int i = 0; i < c.Length; i++)
                for (int k = 0; k < i; k++)
                {
                    if (c[i].Material != through || c[k].Material != through || c[i].Matrix.M24 >= top || c[k].Matrix.M24 >= top) continue; // above the camera: not in the picture
                    pairs++;
                    Ok(Math.Sign(a[i].CompareTo(a[k])) == Math.Sign(b[i].CompareTo(b[k])), "see-through things above each other as the engine has them");
                }
            for (int i = 0; i < c.Length; i++) if (c[i].Material == solid) Ok(b[i] == 0, "solid things have no rank");
        }
        Ok(DrawOrder.G.Active, "its self-check: " + DrawOrder.G.Tripped);
        return $"{pairs / 1000:N0} thousand pairs of heights in the engine's order";
    }

    // ---------------- the map's pieces ----------------
    static Material[] looks; static Shader[] shaders;
    static bool showCond = true;

    abstract class Layer : SectionLayer
    {
        public Layer(Section s) : base(s) { }
        public Material mine; // a look only this piece of the map has: when it is out of view for long, nothing remembers it
        public override void Regenerate() { Build(this, 1 + rnd.Next(5)); if (mine != null) Shape(GetSubMesh(mine)); }
    }
    sealed class Plain1 : Layer { public Plain1(Section s) : base(s) { } }
    sealed class Plain2 : Layer { public Plain2(Section s) : base(s) { } public override bool Visible => showCond; }
    sealed class Conditional : Layer { public Conditional(Section s) : base(s) { } public override void DrawLayer() { if (showCond) base.DrawLayer(); } }
    sealed class OwnDrawing : Layer
    {
        public OwnDrawing(Section s) : base(s) { }
        static readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        public int before, after;
        public override void DrawLayer()
        {
            for (int i = 0; i < before; i++) { block.SetFloat(Amount, i + 1); Graphics.DrawMesh(shared[i % shared.Length], Matrix4x4.identity, looks[i % looks.Length], 0, null, 0, block); }
            if (ReferenceEquals(this, broken)) throw new InvalidOperationException("broken layer");
            base.DrawLayer();
            for (int i = 0; i < after; i++) Graphics.DrawMesh(shared[i], Matrix4x4.identity, looks[(i + 3) % looks.Length], 0);
        }
    }
    sealed class Twice : Layer { public Twice(Section s) : base(s) { } public override void DrawLayer() { base.DrawLayer(); base.DrawLayer(); } }
    // takes what it draws into a list of its own and changes it before handing it over, as a mod can
    sealed class Moved : Layer
    {
        public Moved(Section s) : base(s) { }
        static readonly List<MeshDrawCommand> mine2 = new List<MeshDrawCommand>();
        public override void DrawLayer()
        {
            mine2.Clear();
            using (MeshDrawSubmission.BeginCapture(mine2)) { base.DrawLayer(); Graphics.DrawMesh(shared[0], Matrix4x4.identity, looks[0], 0); }
            foreach (var c in mine2) MeshDrawSubmission.Enqueue(new MeshDrawCommand(c.Mesh, c.Material, c.PropertyRange, System.Numerics.Matrix4x4.CreateTranslation(0, 0, 0) + c.Matrix, c.SubmeshIndex, c.PassId, null, c.RenderQueueOverride, c.Layer, null));
        }
    }
    sealed class Shadows : SectionLayer_Dynamic
    {
        public Shadows(Section s) : base(s) { }
        public override void Regenerate() => Build(this, 1);
        public override bool ShouldDrawDynamic(CellRect view) => view.ExpandedBy(20).Overlaps(section.CellRect);
        public override void DrawLayer() { RefreshSubMeshBounds(); base.DrawLayer(); }
    }

    static readonly float[] heights = Enumerable.Range(0, 5).Select(i => i * 0.36585367f + 1f).ToArray();
    static void Shape(LayerSubMesh s)
    {
        s.Clear(MeshParts.All);
        float y = heights[rnd.Next(heights.Length)]; int quads = 1 + rnd.Next(3); bool uneven = rnd.Next(3) == 0;
        for (int q = 0; q < quads; q++)
        {
            if (uneven) y = heights[rnd.Next(heights.Length)];
            int at = s.verts.Count; float x = rnd.Next(50), z = rnd.Next(50);
            s.verts.Add(new Vector3(x, y, z)); s.verts.Add(new Vector3(x, y, z + 1)); s.verts.Add(new Vector3(x + 1, y, z + 1)); s.verts.Add(new Vector3(x + 1, y, z));
            foreach (int t in new[] { 0, 1, 2, 0, 2, 3 }) s.tris.Add(at + t);
        }
        s.FinalizeMesh(MeshParts.Verts | MeshParts.Tris);
    }
    static void Build(MapDrawLayer layer, int count)
    {
        for (int i = 0; i < count; i++) { var s = layer.GetSubMesh(looks[rnd.Next(8) == 0 ? 23 : rnd.Next(looks.Length)]); Shape(s); s.renderLayer = rnd.Next(8) == 0 ? 5 : 0; }
        layer.RefreshSubMeshBounds();
    }

    static Section[,] all; static Mesh[] shared;
    static MapDrawer drawer, drawer2; static bool brokenSeen; static OwnDrawing broken; static int vehicle;
    public static bool ViewRect(ref CellRect __result) { __result = view; return false; }
    static readonly AccessTools.FieldRef<Section, List<SectionLayer>> layersOf = AccessTools.FieldRefAccess<Section, List<SectionLayer>>("layers");

    static void MakeMap(int nx, int nz, Func<int, int, int> crowd = null) // crowd: how many pieces a layer of that section gets at most (0: none)
    {
        all = new Section[nx, nz];
        for (int j = 0; j < nx; j++) for (int k = 0; k < nz; k++)
            {
                var s = Raw<Section>(); all[j, k] = s; s.botLeft = new IntVec3(j * 17, 0, k * 17); Set(s, "map", map);
                var rect = new CellRect(j * 17, k * 17, 17, 17); Set(s, "calculatedRect", rect); Set(s, "bounds", rect);
                var layers = new List<SectionLayer> { new Plain1(s), new Shadows(s), new Conditional(s), new OwnDrawing(s), new Plain2(s), new Twice(s), new Moved(s), new Plain1(s) };
                Set(s, "layers", layers); Set(s, "dynamic", layers.OfType<SectionLayer_Dynamic>().ToList());
                ((Layer)layers[0]).mine = new Material(shaders[rnd.Next(5)]) { name = $"only {j} {k}" };
                if (crowd != null) { foreach (var l in layers) for (int n = crowd(j, k); n > 0; n--) Build(l, 1); continue; }
                foreach (var l in layers) if (rnd.Next(4) != 0) l.Regenerate();
            }
        map.info = new Verse.MapInfo { Size = new IntVec3(nx * 17, 1, nz * 17) };
        drawer = new MapDrawer(map); Set(drawer, "sections", all);
        var whole = new WholeMap(map); whole.Regenerate(); Set(drawer, "global", new List<MapDrawLayer> { whole });
        DrawFast.Apply(mod);
        Set(typeof(DrawFast), "drawSafe", 1); Set(typeof(DrawFast), "drawCheckMs", Environment.TickCount); // which layers may be near the view is starttest's business
        Set(typeof(DrawFast), "shadowRect", (Func<Map, CellRect, CellRect>)((m, v) => v.ExpandedBy(20)));
    }
    sealed class WholeMap : MapDrawLayer { public WholeMap(Map m) : base(m) { } public override void Regenerate() => Build(this, 3); }

    struct Drawn
    {
        public object mesh, buffer, binding; public System.Numerics.Matrix4x4 matrix; public int queue, layer, pass, submesh; public bool own; public int data; public ushort rank; public bool through;
        public bool Same(in Drawn o) => ReferenceEquals(buffer, o.buffer) && ReferenceEquals(binding, o.binding) && matrix == o.matrix && queue == o.queue && layer == o.layer && pass == o.pass && submesh == o.submesh && own == o.own && data == o.data;
        public override string ToString() => $"queue {queue} layer {layer} pass {pass} material {((MaterialBinding)binding).DebugName} own data {own} {data} at {matrix.M24} rank {rank} mesh {((MeshDrawGeometry)mesh).MeshId}";
    }

    static Drawn Seen(FinalDrawItem it) => new Drawn { mesh = it.Mesh, buffer = it.Mesh.IndexStream, submesh = it.Mesh.SubmeshIndex, binding = it.Binding, matrix = it.Matrix, queue = it.RenderQueue, layer = it.Layer, pass = it.PassId, own = it.HasOverride, data = it.Uniforms.GetHashCode(), through = it.RenderQueue > 2500, rank = (ushort)(it.SortKey.High >> 34) };

    // what the render thread does with a frame: both lists merged by their order
    static List<Drawn> Order(MeshDrawFrame f, out int kept)
    {
        var a = f.PersistentDraws; var b = new List<FinalDrawItem>(f.Draws); b.Sort(DrawSortKeyComparer.Instance);
        for (int i = 1; i < a.Count; i++) Ok(a[i - 1].SortKey.CompareTo(a[i].SortKey) <= 0, "the kept list is in order");
        var res = new List<Drawn>(a.Count + b.Count); int x = 0, y = 0; kept = a.Count;
        while (x < a.Count || y < b.Count)
        {
            res.Add(Seen(x < a.Count && (y >= b.Count || a[x].SortKey.CompareTo(b[y].SortKey) <= 0) ? a[x++] : b[y++]));
        }
        return res;
    }

    sealed class Other { public Mesh mesh; public Material look; public Matrix4x4 at; public MaterialPropertyBlock block; }
    static List<Other> first = new List<Other>(), others = new List<Other>();
    static CellRect view; static Action corpseDraws;

    static readonly Queue<List<(FinalDrawItem, DrawSortKey, System.Numerics.Matrix4x4, MeshDrawGeometry, MaterialBinding, bool)>> waitingFrames = new Queue<List<(FinalDrawItem, DrawSortKey, System.Numerics.Matrix4x4, MeshDrawGeometry, MaterialBinding, bool)>>();
    static List<Drawn> OneFrame(bool keep, out int kept, out int calls, bool try_ = false)
    {
        frame++; seconds += perFrame; MeshDrawSubmission.BeginFrame(null, null);
        foreach (var o in first) Graphics.DrawMesh(o.mesh, o.at, o.look, 0, null, 0, o.block);
        BigMapPathingMod.Settings.fastMapDraw = keep || try_; // off: the game's own DrawMapMesh runs
        brokenSeen = false;
        if (vehicle == 1) drawer2.DrawMapMesh();
        try { drawer.DrawMapMesh(); } catch (InvalidOperationException e) when (e.Message == "broken layer") { brokenSeen = true; }
        if (vehicle == 2) drawer2.DrawMapMesh();
        if (keep) Ok((bool)Get(typeof(KeptDrawing), "open") != brokenSeen, "kept drawing is ready");
        corpseDraws?.Invoke();
        foreach (var o in others) Graphics.DrawMesh(o.mesh, o.at, o.look, 0, null, 0, o.block);
        if (wantOwn) MeshDrawSubmission.CopyPendingCommands(own = new List<MeshDrawCommand>(), -1);
        if (!keep && !try_) checking.SetValue(null, true); // the engine's own ordering
        var f = (MeshDrawFrame)capture.Invoke(feature, new object[] { default(FrameTiming) });
        calls = f.Draws.Count;
        var res = Order(f, out kept);
        picture = null;
        capture2.Invoke(features2, new object[] { default(FrameTiming) });
        checking.SetValue(null, false);
        // the render thread may still be busy with the frames before this one: nothing in their lists may be used for something else yet
        waitingFrames.Enqueue(f.PersistentDraws.Select(i => (i, i.SortKey, i.Matrix, i.Mesh, i.Binding, i.HasOverride)).ToList());
        if (waitingFrames.Count > 4) foreach (var (i, key, at, mesh, binding, own_) in waitingFrames.Dequeue()) Ok(i.SortKey == key && i.Matrix == at && ReferenceEquals(i.Mesh, mesh) && ReferenceEquals(i.Binding, binding) && i.HasOverride == own_, "a kept item was used again too early");
        f.Dispose();
        return res;
    }
    static string Pieces()
    {
        KeptDrawing.Apply(mod);
        var engine = new[] { NewShader("Cutout", 2450, false), NewShader("Through", 3000, false), NewShader("Terrain", 2000, true), NewShader("ThroughClock", 2900, true), NewShader("Solid", 2450, false) };
        shaders = engine.Select(s => Shader.FromEngineShader(s.Name, s)).ToArray();
        var twoPasses = (Shader)AccessTools.Method(typeof(Shader), "FromEngineShader", new[] { typeof(string), typeof(EngineShader), typeof(EngineShader[]) }).Invoke(null, new object[] { "TwoPasses", engine[1], new[] { engine[3] } });
        looks = Enumerable.Range(0, 24).Select(i => { var m = new Material(i == 23 ? twoPasses : shaders[i % 5]) { name = "look" + i }; m.SetColor("_Color", new Color(i / 24f, 0.5f, 0.25f, 1f)); return m; }).ToArray();
        shared = Enumerable.Range(0, 8).Select(i => { var s = new LayerSubMesh(new Mesh(), looks[0]); Shape(s); return s.mesh; }).ToArray();
        var inside = Raw<Map>(); var here = map; map = inside; MakeMap(2, 2); drawer2 = drawer; map = here; // a second map in the same picture, as a vehicle with rooms has
        MakeMap(5, 4);
        MaterialPropertyBlock Block() { if (rnd.Next(2) == 0) return null; var b = new MaterialPropertyBlock(); b.SetColor("_Color", new Color((float)rnd.NextDouble(), 0, 0)); if (rnd.Next(2) == 0) b.SetFloat("_Amount", rnd.Next(5)); return b; }
        Other Thing(bool ties) => new Other { mesh = shared[rnd.Next(8)], look = looks[rnd.Next(23)], at = Matrix4x4.Translate(new Vector3(rnd.Next(80), ties ? 0f : (float)rnd.NextDouble() * 3f, rnd.Next(80))), block = Block() };
        view = new CellRect(0, 0, 40, 40);
        OneFrame(false, out int before, out _, true); Ok(before == 0, "nothing kept before the hand-over has been seen to work");
        long keptItems = 0, normalCalls = 0, keptCalls = 0; int frames = 4000, pictures = 0, brokenTimes = 0; string turnedOff = "";
        for (int f = 0; f < frames; f++)
        {
            // the map changes: most frames a little, some not at all
            for (int n = rnd.Next(4); n > 0; n--)
            {
                var s = all[rnd.Next(5), rnd.Next(4)]; var layers = layersOf(s); var l = layers[rnd.Next(layers.Count)];
                var sub = l.subMeshes.Count > 0 ? l.subMeshes[rnd.Next(l.subMeshes.Count)] : null;
                switch (rnd.Next(19))
                {
                    case 0: l.Regenerate(); break;
                    case 1: if (sub != null) Shape(sub); break;
                    case 2: if (sub != null) sub.disabled = !sub.disabled; break;
                    case 3: if (sub != null) sub.finalized = !sub.finalized; break;
                    case 4: if (sub != null) sub.material = looks[rnd.Next(looks.Length)]; break;
                    case 5: if (sub != null) { sub.mesh = new Mesh(); Shape(sub); } break;
                    case 6: if (sub != null) sub.renderLayer = rnd.Next(3); break;
                    case 7: if (l.subMeshes.Count > 0) l.subMeshes.RemoveAt(rnd.Next(l.subMeshes.Count)); break;
                    case 8: if (sub != null) { sub.mesh.Clear(); } break; // an empty mesh: nothing on the graphics card
                    case 9: looks[rnd.Next(23)].SetColor("_Color", new Color((float)rnd.NextDouble(), 0, 1f)); break;
                    case 10: { var m = looks[rnd.Next(23)]; m.renderQueue = rnd.Next(3) == 0 ? -1 : 2400 + rnd.Next(700); break; }
                    case 11: looks[rnd.Next(23)].shader = shaders[rnd.Next(5)]; break;
                    case 12: showCond = !showCond; break;
                    case 13: { var o = (OwnDrawing)layers[3]; o.before = rnd.Next(4); o.after = rnd.Next(3); break; }
                    case 14: if (sub != null) UnityEngine.Object.Destroy(sub.mesh); break;
                    case 16: if (sub != null) { if (rnd.Next(2) == 0) l.RefreshSubMeshBounds(); else sub.mesh.bounds = sub.verts.Count == 0 ? default : new Bounds(new Vector3(5, sub.verts[0].y, 5), new Vector3(5, rnd.Next(2), 5)); } break; // only the box around it
                    case 17: ((Layer)layers[0]).mine.SetColor("_Color", new Color((float)rnd.NextDouble(), 0, 1f)); break;
                    case 18: ((Layer)layers[0]).mine.renderQueue = rnd.Next(3) == 0 ? -1 : 2400 + rnd.Next(700); break;
                    case 15: { var kw = looks[rnd.Next(23)]; if (rnd.Next(2) == 0) kw.EnableKeyword("TEST_ON"); else kw.DisableKeyword("TEST_ON"); break; }
                }
            }
            if (rnd.Next(30) == 0) { if (rnd.Next(2) == 0) Shader.EnableKeyword("WORLD_ON"); else Shader.DisableKeyword("WORLD_ON"); }
            GlobalShaderState.SetVector(Clock, new System.Numerics.Vector4(f, 0, 0, 0));
            if (rnd.Next(5) == 0) view = new CellRect(rnd.Next(-10, 70), rnd.Next(-10, 50), 5 + rnd.Next(60), 5 + rnd.Next(60));
            if (rnd.Next(20) == 0) vehicle = rnd.Next(3);
            if (rnd.Next(50) == 0) DrawFast.SlotWalk = rnd.Next(2) == 0 ? null : new Profiler.Slot(); // with the frame profiler on, every layer's own method is called
            if (rnd.Next(3) == 0) first = Enumerable.Range(0, rnd.Next(5)).Select(_ => Thing(true)).ToList();
            if (rnd.Next(3) == 0) others = Enumerable.Range(0, rnd.Next(40)).Select(_ => Thing(rnd.Next(3) == 0)).ToList();
            if (rnd.Next(200) == 0) cameraHeight = 15 + rnd.Next(51);
            if (rnd.Next(300) == 0) KeptDrawing.Clear(); // another map, a removed map
            if (rnd.Next(60) == 0) Set(typeof(KeptDrawing), "spare", rnd.Next(2) == 0 ? 256 : -1000); // sometimes tidied up in every frame
            if (rnd.Next(400) == 0) // a mod's layer fails: the game's own error, at the game's own place, and the shortcut stays off
            {
                broken = (OwnDrawing)layersOf(all[2, 1])[3]; view = new CellRect(0, 0, 60, 60);
                var x = OneFrame(true, out int none1, out _); Ok(brokenSeen && none1 == 0 && !KeptDrawing.G.Active, "an error in a layer turns it off");
                var y = OneFrame(false, out _, out _); Ok(brokenSeen && x.Count >= y.Count && y.All(d => x.Any(e => e.Same(d))), "what the game draws up to the error is there");
                broken = null; KeptDrawing.G.Tripped = ""; brokenTimes++;
            }

            secondOn = rnd.Next(10) == 0; if (secondOn) second.cullingMask = rnd.Next(2) == 0 ? -1 : 1;
            bool keepFirst = rnd.Next(2) == 0; List<Drawn> a = null, b = null, a2 = null, b2 = null; int kept = 0, calls = 0, plain = 0;
            for (int turn = 0; turn < 2; turn++)
                if (turn == 0 == keepFirst) { a = OneFrame(true, out kept, out calls); a2 = picture; } else { b = OneFrame(false, out int none, out plain); b2 = picture; }
            if (secondOn)
            {
                Ok(a2 != null && b2 != null && a2.Count == b2.Count && b2.Count > 0, "a second camera sees as many things");
                for (int i = 0; a2 != null && b2 != null && i < Math.Min(a2.Count, b2.Count); i++) if (!a2[i].Same(b2[i])) { Ok(false, $"frame {f}: a second camera sees thing {i} of {a2.Count} differently: {a2[i]} / {b2[i]}"); break; }
                pictures++;
            }
            else Ok(a2 == null && b2 == null, "no second picture without a second camera");
            keptItems += kept; keptCalls += calls; normalCalls += plain;
            Ok(a.Count == b.Count, "as many things drawn");
            for (int i = 0; i < Math.Min(a.Count, b.Count); i++)
                if (!a[i].Same(b[i])) { Ok(false, $"frame {f}: thing {i} of {a.Count} differs: kept way {a[i]} / game's way {b[i]}"); break; }
            if (turnedOff.Length == 0 && (!KeptDrawing.G.Active || !DrawOrder.G.Active)) { turnedOff = KeptDrawing.G.Tripped + DrawOrder.G.Tripped; Ok(false, "a self-check failed: " + turnedOff); break; }
            if (bad > 5) break;
        }
        Ok(KeptDrawing.G.Checks > 50, "self-checks ran: " + KeptDrawing.G.Checks);
        Ok(keptItems > normalCalls * 0.4, $"most pieces are kept: {keptItems} kept, {keptCalls} handed over again, {normalCalls} without");
        // a second camera that doesn't look straight down has its own order of heights: nothing is kept while it is there
        secondOn = tilted = true; second.cullingMask = -1;
        for (int f = 0; f < 20; f++)
        {
            frame++; var a = OneFrame(f == 0, out int kept, out _, f > 0); var a2 = picture; var b = OneFrame(false, out _, out _); var b2 = picture;
            Ok(f == 0 == kept > 0, "nothing kept with a tilted second camera");
            Ok(a.Count == b.Count && !a.Where((d, i) => !d.Same(b[i])).Any(), "the map is right with a tilted second camera");
            if (f > 0) Ok(a2.Count == b2.Count && !a2.Where((d, i) => !d.Same(b2[i])).Any(), "a tilted second camera's picture is right");
        }
        secondOn = tilted = false; OneFrame(false, out _, out _, true);
        Own();
        Ok(pictures > 200 && brokenTimes > 3, $"pictures by a second camera: {pictures}, broken layers: {brokenTimes}");
        return $"{frames:N0} frames of a changing map in the same order as the game's (and {pictures} pictures by a second camera), {keptItems / (double)frames:F0} of {normalCalls / (double)frames:F0} draw calls kept";
    }

    // a map as big as they get, with sections that have more pieces than an equal share of the places in the frame's order
    static string Big()
    {
        KeptDrawing.Clear(); vehicle = 0; first.Clear(); others.Clear(); cameraHeight = 65; secondOn = tilted = false; DrawFast.SlotWalk = null; Set(typeof(KeptDrawing), "spare", 256);
        MakeMap(59, 59, (j, k) => j is >= 20 and < 26 && k is >= 30 and < 36 ? ((j + k) % 3 == 0 ? 60 : 12) : rnd.Next(12) == 0 ? 2 : 0);
        int most = 0; foreach (var x in all) most = Math.Max(most, layersOf(x).Sum(l => l.subMeshes.Count));
        long wrong = 0, keptItems = 0; const int frames = 500;
        for (int f = 0; f < frames; f++)
        {
            if (f % 25 == 0) view = new CellRect(17 * (17 + rnd.Next(5)), 17 * (28 + rnd.Next(5)), 60 + rnd.Next(60), 40 + rnd.Next(40));
            for (int n = rnd.Next(6); n > 0; n--)
            {
                var ls = layersOf(all[20 + rnd.Next(6), 30 + rnd.Next(6)]); var l = ls[rnd.Next(ls.Count)]; if (l.subMeshes.Count == 0) continue; var sub = l.subMeshes[rnd.Next(l.subMeshes.Count)];
                switch (rnd.Next(5)) { case 0: Shape(sub); break; case 1: sub.disabled = !sub.disabled; break; case 2: sub.mesh = new Mesh(); Shape(sub); break; case 3: sub.renderLayer = rnd.Next(3); break; case 4: looks[rnd.Next(23)].SetColor("_Color", new Color((float)rnd.NextDouble(), 0, 1f)); break; }
            }
            if (f == 250) { view = new CellRect(17 * 19, 17 * 29, 120, 80); ((OwnDrawing)layersOf(all[21, 31])[3]).before = 200; } // far more than ever before, from one frame to the next: that one frame may be off
            GlobalShaderState.SetVector(Clock, new System.Numerics.Vector4(f, 0, 2, 0));
            var a = OneFrame(true, out int kept, out _); var b = OneFrame(false, out _, out _); keptItems += kept; if (f == 250) continue;
            Ok(a.Count == b.Count, "big map: as many things drawn");
            for (int i = 0; i < Math.Min(a.Count, b.Count); i++) if (!a[i].Same(b[i])) { wrong++; Ok(false, $"big map: another order"); break; }
        }
        Ok(KeptDrawing.G.Active, "big map: a self-check failed: " + KeptDrawing.G.Tripped);
        Ok(keptItems > frames * 500, "big map: pieces kept: " + keptItems / frames);
        Tight();
        return $"a map of 59x59 sections with up to {most} pieces in one: {(wrong == 0 ? "the same order" : wrong + " of " + frames + " frames in another order")}";
    }

    // the places run out: first the sections give back what they don't use, and only a map that really has too many pieces is drawn the usual way
    static void Tight()
    {
        KeptDrawing.Clear(); first.Clear(); others.Clear();
        MakeMap(12, 12, (j, k) => rnd.Next(6)); view = new CellRect(0, 0, 204, 204);
        OneFrame(false, out _, out _); OneFrame(true, out _, out _);
        int tight = 0, wide = ((int[])AccessTools.Field(typeof(KeptDrawing), "room").GetValue(null)).Length; var needs = AccessTools.Method(typeof(KeptDrawing), "Needs");
        foreach (var st in (Array)AccessTools.Field(typeof(KeptDrawing), "sections").GetValue(null)) tight += (int)needs.Invoke(null, new[] { st, layersOf((Section)st.GetType().GetField("section").GetValue(st)) });
        Ok(wide == 144 && tight > 144 * 10, $"few places: {wide} sections need {tight}");
        void Room(int n) { Set(typeof(KeptDrawing), "places", n); KeptDrawing.Clear(); }
        int off = 0;
        bool Same(bool on = true) { var a = OneFrame(on, out _, out _, true); var b = OneFrame(false, out _, out _); return a.Count == b.Count && a.Zip(b).All(p => p.First.Same(p.Second)); }
        Room(tight * 21 / 20); // each section's first growth would take 4/3
        for (int f = 0; f < 60; f++)
        {
            var l = layersOf(all[rnd.Next(12), rnd.Next(12)])[0]; if (l.subMeshes.Count > 0) Shape(l.subMeshes[rnd.Next(l.subMeshes.Count)]);
            GlobalShaderState.SetVector(Clock, new System.Numerics.Vector4(f, 0, 2, 0));
            if (!Same()) { off++; Ok(f < 4, "few places: another order in frame " + f); }
        }
        Ok(KeptDrawing.G.Active, "few places: switched off: " + KeptDrawing.G.Tripped); OneFrame(false, out _, out _); OneFrame(true, out int kept, out _); Ok(kept > 500, "few places: pieces kept: " + kept);
        Room(tight * 9 / 10);
        for (int f = 0; f < 6; f++) { bool same = Same(false); Ok(f < 2 || same, "too few places: another order in frame " + f); }
        if (Environment.GetEnvironmentVariable("SAY") != null) Console.WriteLine($"few places: {tight} needed, {off} of 60 frames in another order; then {KeptDrawing.G.Tripped}");
        Ok(KeptDrawing.G.Tripped.Contains("more pieces than the frame has places"), "too few places: " + (KeptDrawing.G.Active ? "still on" : KeptDrawing.G.Tripped));
        Set(typeof(KeptDrawing), "places", 393216); KeptDrawing.G.Tripped = "";
    }

    // a mod's own picture in the middle of a frame has everything drawn so far, and nothing is kept for a while after it
    static List<MeshDrawCommand> own; static bool wantOwn;
    static void Own(int slack = 0)
    {
        wantOwn = true; view = new CellRect(0, 0, 60, 60); perFrame = 1f / 30f;
        OneFrame(true, out int kept, out _); var a = own; OneFrame(false, out _, out _); var b = own; wantOwn = false;
        Ok(kept > 20 && Math.Abs(a.Count - b.Count) <= slack, $"a mod's own picture has everything: {a.Count} of {b.Count}, {kept} kept");
        var left = new List<MeshDrawCommand>(b);
        foreach (var c in a) { int i = left.FindIndex(d => ReferenceEquals(d.Mesh, c.Mesh) && ReferenceEquals(d.Material, c.Material) && d.Matrix == c.Matrix && d.Layer == c.Layer && d.PropertyRange.Count == c.PropertyRange.Count); if (i >= 0) left.RemoveAt(i); }
        Ok(left.Count <= slack, "a mod's own picture has every piece: " + left.Count + " missing");
        OneFrame(false, out kept, out _, true); Ok(kept == 0, "nothing kept after a mod's own picture");
        for (int i = 0; i < 580; i++) OneFrame(false, out _, out _); OneFrame(false, out kept, out _, true); Ok(kept == 0, "nothing kept 19 seconds after it"); for (int i = 0; i < 40; i++) OneFrame(false, out _, out _); // 20 seconds at 30 frames a second
        MeshDrawSubmission.CopyPendingCommands(new List<MeshDrawCommand>(), 0); OneFrame(true, out kept, out _); Ok(kept > 20, "the game's own small pictures don't count");
    }

    // ---------------- corpses ----------------
    sealed class Body { public Vector3 at; public List<Other> look = new List<Other>(); public bool restless, breaks; }
    static readonly Dictionary<Pawn, Body> bodies = new Dictionary<Pawn, Body>(ReferenceEqualityComparer.Instance); static readonly Dictionary<Corpse, Pawn> inner = new Dictionary<Corpse, Pawn>();
    static int drawnByGame, phases, state;
    public static bool Inner(Corpse __instance, ref Pawn __result) { __result = inner[__instance]; return false; }
    public static bool PawnDraw(Pawn __instance, DrawPhase phase, Vector3 drawLoc)
    {
        phases++;
        if (phase != DrawPhase.Draw) return false;
        drawnByGame++;
        var b = bodies[__instance];
        foreach (var o in b.look)
        {
            if (zoom > 18f && !ReferenceEquals(o, b.look[0])) break; // the game's small picture
            if (b.breaks && !ReferenceEquals(o, b.look[0])) using (MeshDrawSubmission.BeginCapture(new List<MeshDrawCommand>())) { } // a mod takes a picture of its own in between
            var at = o.at; at.m03 += drawLoc.x; at.m13 += drawLoc.y; at.m23 += drawLoc.z; if (b.restless) at.m03 += state % 7 * 0.01f;
            Graphics.DrawMesh(o.mesh, at, o.look, 0, null, 0, o.block);
        }
        return false;
    }
    public static bool Tracker(ref Pawn_DrawTracker __result) { __result = tracker; return false; }
    static Pawn_DrawTracker tracker;
    public static bool MapOf(ref Map __result) { __result = map; return false; }

    static string Corpses(Harmony h)
    {
        void P(MethodBase m, string with) { if (m == null) throw new Exception("not found: for " + with); h.Patch(m, prefix: new HarmonyMethod(typeof(Test), with)); }
        P(AccessTools.PropertyGetter(typeof(Corpse), "InnerPawn"), nameof(Inner));
        P(AccessTools.Method(typeof(Pawn), "DynamicDrawPhaseAt"), nameof(PawnDraw));
        P(AccessTools.PropertyGetter(typeof(Pawn), "Drawer"), nameof(Tracker));
        P(AccessTools.PropertyGetter(typeof(Thing), "MapHeld"), nameof(MapOf));
        tracker = Raw<Pawn_DrawTracker>();
        KeptDrawing.ApplyCorpses(mod);
        var corpses = new List<Corpse>();
        float height = 0;
        Mesh Fresh() { var s = new LayerSubMesh(new Mesh(), looks[0]); Shape(s); return s.mesh; }
        Body NewBody() { var b = new Body { at = new Vector3(rnd.Next(80), 7f + (height += 0.02f) % 1f, rnd.Next(80)) }; Dress(b); return b; }
        void Dress(Body b)
        {
            b.look.Clear();
            for (int i = 0, n = 1 + rnd.Next(12); i < n; i++)
            {
                MaterialPropertyBlock block = null;
                if (rnd.Next(2) == 0) { block = new MaterialPropertyBlock(); block.SetColor("_Color", new Color((float)rnd.NextDouble(), 1, 0)); }
                b.look.Add(new Other { mesh = rnd.Next(4) == 0 ? Fresh() : shared[rnd.Next(8)], look = looks[rnd.Next(23)], at = Matrix4x4.Translate(new Vector3(0, i * 0.0004f, 0)), block = block });
            }
        }
        Corpse NewCorpse() { var c = Raw<Corpse>(); c.thingIDNumber = 1000 + inner.Count; var p = Raw<Pawn>(); inner[c] = p; bodies[p] = NewBody(); return c; }
        for (int i = 0; i < 60; i++) corpses.Add(NewCorpse());
        bodies[inner[corpses[7]]].restless = true; bodies[inner[corpses[7]]].at.y = 9.5f; // at a height of its own, to tell its pieces
        bodies[inner[corpses[8]]].breaks = true;
        bool Rests(Drawn d) => d.matrix.M24 < 9.4f || d.matrix.M24 > 9.6f;
        var hidden = new HashSet<Corpse>(); Corpse twice = null;
        corpseDraws = () =>
        {
            var seen = corpses.Where(c => !hidden.Contains(c)).ToList();
            foreach (var phase in new[] { DrawPhase.EnsureInitialized, DrawPhase.ParallelPreDraw, DrawPhase.Draw })
                foreach (var c in seen) c.DynamicDrawPhaseAt(phase, bodies[inner[c]].at);
            if (twice != null && !hidden.Contains(twice) && corpses.Contains(twice))
                foreach (var phase in new[] { DrawPhase.EnsureInitialized, DrawPhase.ParallelPreDraw, DrawPhase.Draw }) twice.DynamicDrawPhaseAt(phase, new Vector3(33, 8.5f, 33));
        };
        view = new CellRect(0, 0, 60, 60);
        float zoomedAt = -100; int stale = 0, calm = 0, oddFrames = 0, frames = 3000; long byGame = 0, total = 0;
        var changedAt = new Dictionary<Corpse, float>();
        // which corpses may still show their old look: a change the game doesn't announce is seen at the next look, 5 seconds later at most, at any frame rate
        for (int f = 0; f < frames; f++)
        {
            state = f; bool broken = false;
            if (f % 500 == 0) perFrame = f % 1000 == 0 ? 1f / 60f : 1f / 10f; // 30 and 5 pictures a second (every one is made twice here)
            if (rnd.Next(50) == 0) { int i = rnd.Next(corpses.Count); twice = rnd.Next(2) == 0 || i == 7 ? null : corpses[i]; }
            if (rnd.Next(60) == 0) // only a colour changes
            {
                var c = corpses[rnd.Next(corpses.Count)]; var part = bodies[inner[c]].look.FirstOrDefault(o => o.block != null);
                if (part != null) { part.block = new MaterialPropertyBlock(); part.block.SetColor("_Color", new Color((float)rnd.NextDouble(), 0, 1)); changedAt[c] = seconds; }
            }
            if (rnd.Next(60) == 0) // a small picture is thrown away and made again: missing for one frame, then drawn by the game again
            {
                var part = bodies[inner[corpses[rnd.Next(corpses.Count)]]].look.FirstOrDefault(o => !shared.Contains(o.mesh));
                if (part != null) { UnityEngine.Object.Destroy(part.mesh); part.mesh = Fresh(); broken = true; }
            }
            if (rnd.Next(60) == 0) { var c = corpses[rnd.Next(corpses.Count)]; Dress(bodies[inner[c]]); if (rnd.Next(2) == 0) KeptDrawing_Look(c); else changedAt[c] = seconds; }
            if (rnd.Next(60) == 0) { int i = rnd.Next(corpses.Count); if (i != 7) bodies[inner[corpses[i]]].at += new Vector3(1, 0, 0); }
            if (rnd.Next(15) == 0) { int i = rnd.Next(corpses.Count); if (i != 7 && !hidden.Remove(corpses[i])) hidden.Add(corpses[i]); }
            if (rnd.Next(80) == 0) { int i = rnd.Next(corpses.Count); if (i != 7 && i != 8) { hidden.Remove(corpses[i]); corpses[i] = NewCorpse(); } }
            if (rnd.Next(100) == 0) { zoom = 11f + rnd.Next(20); zoomedAt = seconds; }
            if (rnd.Next(10) == 0) looks[rnd.Next(23)].SetColor("_Color", new Color((float)rnd.NextDouble(), 0, 1f));
            GlobalShaderState.SetVector(Clock, new System.Numerics.Vector4(f, 0, 1, 0));
            drawnByGame = 0; int kept; var a = OneFrame(true, out kept, out _); byGame += drawnByGame;
            drawnByGame = 0; var b = OneFrame(false, out _, out _); total += drawnByGame;
            // same things; where corpses may lag (or never rest) the count of differing pieces is only bounded
            var left = b.GroupBy(d => (d.buffer, d.binding, d.queue, d.layer, d.own, d.data, d.matrix)).ToDictionary(g => g.Key, g => g.Count());
            int missing = 0, odd = 0;
            foreach (var d in a) { var key = (d.buffer, d.binding, d.queue, d.layer, d.own, d.data, d.matrix); if (left.TryGetValue(key, out int n) && n > 0) left[key] = n - 1; else if (Rests(d)) missing++; else odd++; }
            if (odd > 0) oddFrames++;
            int lagging = changedAt.Count(kv => seconds - kv.Value < 5f + perFrame * 3 && corpses.Contains(kv.Key));
            if (lagging == 0) calm++;
            if (broken) lagging++;
            if (seconds - zoomedAt > 0.65f + 3 * perFrame) // every corpse is looked at again within 0.6 seconds of another zoom
            Ok(missing <= lagging * 12 && a.Count >= b.Count - lagging * 12, $"frame {f}: {missing} pieces the game wouldn't draw now ({a.Count} against {b.Count}), {lagging} corpses may lag");
            if (missing == 0) stale++; 
            for (int i = 1; i < a.Count; i++) if (a[i - 1].through && a[i].through && a[i - 1].queue == a[i].queue) Ok(a[i - 1].rank <= a[i].rank, "see-through pieces from low to high");
            if (!KeptDrawing.GCorpses.Active || !KeptDrawing.G.Active) { Ok(false, "a self-check failed: " + KeptDrawing.GCorpses.Tripped + KeptDrawing.G.Tripped); break; }
            if (bad > 5) break;
        }
        Ok(oddFrames < 200, "the restless one is wrong for a moment only: " + oddFrames + " frames");
        Ok(calm > 100, "frames without a changed look: " + calm);
        Ok(byGame < total * 0.2, $"the game draws few corpses: {byGame} of {total}");
        Ok(KeptDrawing.LiveCorpses >= 1, "the restless one is drawn live");
        Own(24); // two corpses may be behind
        corpseDraws = null;
        return $"corpses drawn by the game {100.0 * byGame / total:F0}% of the time, exactly the same picture in {100.0 * stale / frames:F0}% of the frames";
    }
    static void KeptDrawing_Look(Corpse c)
    {
        var p = inner[c]; var states = (System.Collections.IDictionary)Get(typeof(KeptDrawing), "corpses");
        if (states.Contains(c)) Set(states[c], "dirty", true);
    }
}
