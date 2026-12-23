using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using Verse;
using Waylith.Graphics.Meshes;
using Waylith.Rendering;
using EngineMaterial = Waylith.Rendering.Material;
using EngineMatrix = System.Numerics.Matrix4x4;
using EngineMesh = Waylith.Graphics.Meshes.Mesh;
using Graphics = UnityEngine.Graphics;
using Material = UnityEngine.Material;
using Matrix4x4 = UnityEngine.Matrix4x4;

namespace BigMapPathing;

/// <summary>
/// v1.0.59 (ADR-0094) handing the picture over. After the game's frame the engine goes through every draw call on the main thread: sorts them,
/// works out which see-through thing lies above which, and makes an item of each (0.64 us per call on the player's PC, 12 ms per frame with the
/// map zoomed all the way out). Two exact shortcuts:
///  - the calls come in the order they were made, so they are only sorted when they aren't in order already;
///  - see-through things are ranked by their height itself instead of by sorting all heights in view. The game's heights (0 to about 14.6) at
///    the engine's own precision (1/4096) fit its 65,536 ranks. The order is the same, and a rank no longer depends on what else is in view,
///    which KeptDrawing needs.
/// </summary>
public static class DrawOrder
{
    public static readonly Guard G = Guard.Add("Draw calls put in order without sorting");
    public static bool Installed;
    public static long SortsSkipped;

    internal const string Names = "RimWorldWaylith.Rendering.";
    internal delegate MeshBounds BoundsOf(in MeshDrawCommand command, out bool section);
    private static BoundsOf boundsOf = null!;
    private static Type orderType = null!;
    private static AccessTools.FieldRef<object, ushort[]> ranksOf = null!;
    private static AccessTools.FieldRef<object, float[]> keysOf = null!;
    private static AccessTools.FieldRef<object, int[]> indicesOf = null!;
    private static readonly List<(float y, int i)> odd = new();
    private static object? second; // the engine's own class once more, for the self-check
    private static MethodInfo compute = null!;
    private static bool checking;

    static DrawOrder() => G.StatusText = () => !BigMapPathingMod.Settings.fastDrawOrder ? "off in settings" : !G.Active ? "turned itself off: " + G.Tripped : !Installed ? "not installed (see the log)"
        : BigMapPathingMod.Settings.selfChecks ? $"on, {G.Checks} self-checks passed" : "on (self-checks off)";

    public static void Apply(Harmony h)
    {
        orderType = AccessTools.TypeByName(Names + "TransparentDepthOrder");
        compute = AccessTools.Method(orderType, "Compute");
        var capture = AccessTools.Method(typeof(MeshDrawSubmission), nameof(MeshDrawSubmission.CaptureSnapshot));
        CopyPins.Require("Draw calls put in order without sorting", compute, capture);
        boundsOf = (BoundsOf)Delegate.CreateDelegate(typeof(BoundsOf), AccessTools.Method(orderType, "SortBounds"));
        ranksOf = AccessTools.FieldRefAccess<ushort[]>(orderType, "ranks");
        keysOf = AccessTools.FieldRefAccess<float[]>(orderType, "sortKeys");
        indicesOf = AccessTools.FieldRefAccess<int[]>(orderType, "sortIndices");
        second = Activator.CreateInstance(orderType, true);
        h.Patch(capture, transpiler: new HarmonyMethod(typeof(DrawOrder), nameof(Capture_Transpiler)));
        h.Patch(compute, prefix: new HarmonyMethod(typeof(DrawOrder), nameof(Compute_Prefix)) { priority = Priority.Last });
        Installed = true;
    }

    public static void Off() => Installed = false;

    // ---------------- sorted only when needed ----------------
    public static IEnumerable<CodeInstruction> Capture_Transpiler(IEnumerable<CodeInstruction> code)
    {
        int swapped = 0;
        foreach (var c in code)
        {
            if (c.operand is MethodInfo { Name: "Sort", IsGenericMethod: true } m && m.DeclaringType == typeof(MemoryExtensions) && m.GetGenericArguments().Length == 1)
            {
                swapped++;
                yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(DrawOrder), nameof(SortIfNeeded)).MakeGenericMethod(m.GetGenericArguments())).MoveLabelsFrom(c);
            }
            else yield return c;
        }
        // bugcheck: ok R10 the engine's own frame code: no mod rewrites it, and a kept picture without our part in it would miss things
        if (swapped != 1) throw new CopyPinException("the engine sorts its draw calls differently");
    }

    // where the engine keeps a call's place in its private struct (-1: not found, then it is always sorted)
    private static class Place<T>
    {
        public static readonly int Offset = Find();
        private static int Find()
        {
            try // an error here would end the game: this runs in the engine's own loop
            {
                var f = AccessTools.Field(typeof(T), "<Order>k__BackingField");
                if (f == null || f.FieldType != typeof(long)) return -1;
                var dm = new DynamicMethod("PlaceOf", typeof(long), Type.EmptyTypes, typeof(DrawOrder).Module, true);
                var il = dm.GetILGenerator();
                var local = il.DeclareLocal(typeof(T));
                il.Emit(OpCodes.Ldloca, local); il.Emit(OpCodes.Ldflda, f); il.Emit(OpCodes.Conv_U);
                il.Emit(OpCodes.Ldloca, local); il.Emit(OpCodes.Conv_U); il.Emit(OpCodes.Sub); il.Emit(OpCodes.Conv_I8); il.Emit(OpCodes.Ret);
                return (int)(long)dm.Invoke(null, null)!;
            }
            catch (Exception e) { Log.Warning("[BigMapPathing] Draw calls are sorted as before: " + e.Message); return -1; }
        }
    }

    public static void SortIfNeeded<T>(Span<T> calls, Comparison<T> compare)
    {
        if (G.Active && Place<T>.Offset >= 0 && InOrder(calls))
        {
            SortsSkipped++;
            if (!G.Due()) return;
            for (int i = 1; i < calls.Length; i++)
                if (compare(calls[i - 1], calls[i]) > 0) { G.Trip($"draw call {i} of {calls.Length} was out of order"); break; }
            if (G.Active) return;
        }
        calls.Sort(compare);
    }

    private static bool InOrder<T>(Span<T> calls)
    {
        nint at = Place<T>.Offset;
        long last = long.MinValue;
        for (int i = 0; i < calls.Length; i++)
        {
            long place = Unsafe.ReadUnaligned<long>(ref Unsafe.AddByteOffset(ref Unsafe.As<T, byte>(ref calls[i]), at));
            if (place <= last) return false;
            last = place;
        }
        return true;
    }

    // ---------------- see-through things by height ----------------
    private const float Steps = 4096f;                      // the engine's precision
    private const int Zero = 2048, Low = 1024, High = 64512; // the rank of height 0; the ranks under Low and from High up are for heights the game doesn't use

    /// <summary>The rank of a height, or -1 below -0.25 and from 15.25 up.</summary>
    internal static int Rank(float y)
    {
        float r = MathF.Round(y * Steps) + Zero;
        return r >= Low && r < High ? (int)r : -1;
    }

    /// <summary>The height the engine puts a see-through draw call at: the middle of its piece, or the bottom of a map section's.</summary>
    internal static float Height(in MeshDrawCommand c)
    {
        var centre = c.Instancing?.SortCentre;
        if (centre.HasValue) return centre.Value.Y;
        MeshBounds b = boundsOf(in c, out bool section);
        EngineMatrix m = c.Matrix;
        return m.M21 * ((b.MinX + b.MaxX) * 0.5f) + m.M22 * (section ? b.MinY : (b.MinY + b.MaxY) * 0.5f) + m.M23 * ((b.MinZ + b.MaxZ) * 0.5f) + m.M24;
    }

    internal static bool SeeThrough(int queue) => queue > 2500;

    // straight down, from above the ground: the higher, the nearer
    private static bool LooksDown(in EngineMatrix v) => MathF.Abs(v.M31) < 1e-5f && MathF.Abs(v.M33) < 1e-5f && MathF.Abs(MathF.Abs(v.M32) - 1f) < 1e-4f && v.M32 * v.M34 < 0f;

    public static bool Compute_Prefix(object __instance, MeshDrawCommand[] commands, int count, ref EngineMatrix view, bool __runOriginal)
    {
        if (!__runOriginal || checking) return __runOriginal;
        try
        {
            KeptDrawing.StartOrder();
            bool down = LooksDown(in view);
            KeptDrawing.LooksDown = down;
            if (!G.Active || !down) return true;
            if (ranksOf(__instance).Length < count)
            {
                int n = Math.Max(count, ranksOf(__instance).Length * 2);
                ranksOf(__instance) = new ushort[n]; keysOf(__instance) = new float[n]; indicesOf(__instance) = new int[n];
            }
            ushort[] ranks = ranksOf(__instance);
            odd.Clear();
            for (int i = 0; i < count; i++)
            {
                ref MeshDrawCommand c = ref commands[i];
                ranks[i] = 0;
                if (!SeeThrough(c.RenderQueueOverride > 0 ? c.RenderQueueOverride : c.Material.RenderQueue)) continue;
                float y = Height(in c);
                int r = Rank(y);
                if (r >= 0) ranks[i] = (ushort)r;
                else if (float.IsFinite(y)) odd.Add((y, i));
            }
            if (odd.Count > 0) RankOdd(ranks);
            if (G.Due()) Check(ranks, commands, count, ref view);
            return !G.Active;
        }
        catch (Exception e) { return G.Failed(e); }
    }

    // heights outside the game's own range: ranked among themselves, below or above everything else
    private static void RankOdd(ushort[] ranks)
    {
        odd.Sort((a, b) => a.y.CompareTo(b.y));
        int below = 0, above = 0;
        float last = float.NaN;
        foreach (var (y, _) in odd) { float r = MathF.Round(y * Steps); if (r != last) { last = r; if (y < 0f) below++; } }
        int at = Math.Max(0, Low - below) - 1;
        last = float.NaN;
        foreach (var (y, i) in odd)
        {
            float r = MathF.Round(y * Steps);
            if (r != last) { last = r; if (y < 0f) at++; else above++; }
            ranks[i] = (ushort)(y < 0f ? Math.Min(at, Low - 1) : Math.Min(High + above - 1, ushort.MaxValue));
        }
    }

    // The engine's own ranks for the same calls: whatever it puts above something must not be below it here. Two heights less than one step
    // apart may share a rank in one and not in the other (where the steps begin depends on the camera's height).
    private static void Check(ushort[] ranks, MeshDrawCommand[] commands, int count, ref EngineMatrix view)
    {
        checking = true;
        try { compute.Invoke(second, new object[] { commands, count, view }); }
        finally { checking = false; }
        ushort[] theirs = ranksOf(second!);
        float top = -view.M34 / view.M32; // the camera's height; what is above it isn't in the picture
        var see = new List<int>();
        for (int i = 0; i < count; i++)
        {
            ref MeshDrawCommand c = ref commands[i];
            if (SeeThrough(c.RenderQueueOverride > 0 ? c.RenderQueueOverride : c.Material.RenderQueue) && Height(in c) < top) see.Add(i);
        }
        see.Sort((a, b) => theirs[a] != theirs[b] ? theirs[a].CompareTo(theirs[b]) : ranks[a].CompareTo(ranks[b]));
        for (int k = 1; k < see.Count; k++)
        {
            int a = see[k - 1], b = see[k];
            if (theirs[a] == theirs[b] ? ranks[b] - ranks[a] > 1 : ranks[a] > ranks[b])
            { G.Trip($"see-through draw calls {a} and {b} of {count} in another order (engine {theirs[a]}, {theirs[b]}; here {ranks[a]}, {ranks[b]})"); return; }
        }
    }
}

/// <summary>
/// v1.0.59 (ADR-0094) drawing that stays with the engine. The game hands every piece of the map to the engine again for every frame, although
/// almost none of them changed: zoomed all the way out about 5,000 map pieces and, on the player's old battlefield, 12,000 pieces of 475 corpses,
/// 22 of the 27 ms a frame took. The engine can take finished items that stay (its MeshDrawFrame.PersistentDraws, drawn together with the frame's
/// own items in one common order), which the game doesn't use. Here the items of map pieces and corpses are made once and handed over as one
/// ready list.
///  - Map pieces: exact. Every frame each piece in view is compared with what its item was made from (piece, mesh, material, the mesh's buffers on
///    the graphics card, the material's state); a changed one gets a new item. Layers that draw in their own way are left alone, and everything
///    keeps the place it has in the game's order.
///  - Corpses: drawn by the game (and every mod that adds to it) once, noted, and shown from that note until they move, the game marks their
///    look as changed, or a few seconds have passed. A corpse that turns out to look different every time is drawn as before.
/// </summary>
public static class KeptDrawing
{
    public static readonly Guard G = Guard.Add("Unchanged map pieces stay with the engine");
    public static readonly Guard GCorpses = Guard.Add("Corpses' drawing kept for a few seconds");
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;

    // The engine orders equal draw calls by a number of up to 19 bits: the call's place in the frame. The frame's places are spread out so
    // that kept pieces have theirs in between: calls before the map, the map's sections, corpses, everything after.
    private const int MapFrom = 4096, MapRoom = 393216, CorpsesFrom = MapFrom + MapRoom, CorpseRoom = 1024, CorpsePieces = 64, RestFrom = CorpsesFrom + CorpseRoom * CorpsePieces;

    private sealed class MaterialState
    {
        public EngineMaterial material = null!;
        public MaterialBinding? binding;
        public int queue, sortId, changes, uses;
        public bool everyFrame; // its shader reads buffers the engine puts together for each frame
    }

    private class Owner
    {
        public int seen;     // the walk in which its pieces were last shown
        public bool listed;
        public readonly List<Piece> pieces = new();
    }

    private sealed class Piece
    {
        public Owner owner = null!;
        public MeshDrawCommand call;
        public DrawProperty[]? properties;
        public MaterialState material = null!;
        public FinalDrawItem? item;
        public GpuMeshBuffer? buffer;       // what the item was made from
        public int changes; public long data;
        public int order, number;
        public ushort rank;
        public DrawSortKey key;
        public bool on, live, gone, listed, moves;
        public LayerSubMesh? sub; public EngineMesh? mesh; public Material? look; public int layer; public float low, high; // map pieces
    }

    private sealed class LayerState : Owner { public int room; }

    private sealed class SectionState
    {
        public Section section = null!;
        public LayerState[] states = null!;
        public byte[] kinds = null!;
    }

    private static Map? map; // bugcheck: ok R8 Clear() forgets it when a game is left or the map is removed
    private static SectionState?[] sections = Array.Empty<SectionState?>();
    private static readonly Dictionary<Corpse, CorpseState> corpses = new();
    private static readonly Dictionary<EngineMaterial, MaterialState> materials = new();
    private static readonly List<MaterialState> materialList = new();
    private static readonly List<Piece> fresh = new();
    private static Piece[] list = new Piece[512];
    private static int listed, walk, pieceNumber, walkFrame = -1;
    private static bool open;                 // between the map's walk and the hand-over of the same frame
    private static bool drawingMap;           // inside the walk
    // Both true only once this class's own code has run in the engine's hand-over: without it, kept pieces would never reach the screen.
    public static bool LooksDown;
    private static bool handOver;
    private static string words = "";
    private static readonly List<MeshDrawCommand> noted = new();
    private static readonly DrawPropertyArena scratch = new(256);

    private static ICollection calls = null!;
    private static AccessTools.FieldRef<Section, List<SectionLayer>> layersOf = null!;
    private static AccessTools.FieldRef<Section, bool> anyDirty = null!;
    private static Action<Section> redoDirty = null!;
    private delegate bool BindingOf(EngineMaterial material, string keywords, out MaterialBinding binding);
    private static BindingOf? bindingOf;
    private static DrawItemFactory? bindingFor;

    // for the status line and the profilers
    public static int Shown, ShownCorpses, LiveCorpses;
    public static int ShownNow => walkFrame == Time.frameCount ? Shown : 0;
    public static long Made;
    public static Profiler.Slot? SlotList, SlotMaterials, SlotMade, SlotCorpses, SlotLive; // the last three count, they don't time

    public static void AddTimers(Profiler.Scope s)
    {
        SlotList = Profiler.Manual(s, 3, "    engine: map, kept pieces put in the list");
        SlotMaterials = Profiler.Manual(s, 4, "      their materials refreshed");
        SlotMade = Profiler.Manual(s, 4, "      kept pieces made again");
        SlotCorpses = Profiler.Manual(s, 4, "      corpses shown again");
        SlotLive = Profiler.Manual(s, 4, "      corpses of a changing kind, drawn as before");
    }
    public static string Aside = "";
    private static bool hooked, corpsesHooked;

    static KeptDrawing() { G.StatusText = () => Status(G, S.keepMapPieces); GCorpses.StatusText = () => Status(GCorpses, S.keepCorpses); }

    // ---------------- hooks ----------------
    private static List<MethodBase> watched = new();
    private static string signature = "";
    private static int checkedAt;

    public static void Apply(Harmony h)
    {
        var map = AccessTools.Method(AccessTools.TypeByName(DrawOrder.Names + "MapRenderFeature"), "CaptureFrame");
        var cameras = AccessTools.Method(AccessTools.TypeByName(DrawOrder.Names + "CameraCaptureFeature"), "CaptureFrame");
        var draw = AccessTools.Method(typeof(MapDrawLayer), nameof(MapDrawLayer.DrawLayer));
        CopyPins.Require("Unchanged map pieces stay with the engine", map, cameras, draw, AccessTools.Method(typeof(Section), nameof(Section.DrawSection)),
            AccessTools.Method(typeof(Section), nameof(Section.DrawDynamicSections)), AccessTools.Method(typeof(DrawItemFactory), nameof(DrawItemFactory.TryMake)));
        calls = (ICollection)AccessTools.Field(typeof(MeshDrawSubmission), "Commands").GetValue(null)!;
        layersOf = AccessTools.FieldRefAccess<Section, List<SectionLayer>>("layers");
        anyDirty = AccessTools.FieldRefAccess<Section, bool>("anyLayerDirty");
        redoDirty = AccessTools.MethodDelegate<Action<Section>>(AccessTools.Method(typeof(Section), "RegenerateDirtyLayers"));
        watched = new List<MethodBase> { draw, AccessTools.Method(typeof(Section), nameof(Section.DrawSection)), map, cameras, AccessTools.Method(AccessTools.TypeByName(DrawOrder.Names + "TransparentDepthOrder"), "Compute") };
        h.Patch(map, transpiler: new HarmonyMethod(typeof(KeptDrawing), nameof(Map_Transpiler)));
        h.Patch(cameras, prefix: new HarmonyMethod(typeof(KeptDrawing), nameof(Cameras_Prefix)), finalizer: new HarmonyMethod(typeof(KeptDrawing), nameof(Cameras_Finalizer)),
            transpiler: new HarmonyMethod(typeof(KeptDrawing), nameof(Cameras_Transpiler)));
        h.Patch(draw, prefix: new HarmonyMethod(typeof(KeptDrawing), nameof(Layer_Prefix)) { priority = Priority.Last });
        h.Patch(AccessTools.Method(typeof(MeshDrawSubmission), nameof(MeshDrawSubmission.CopyPendingCommands)), postfix: new HarmonyMethod(typeof(KeptDrawing), nameof(Pending_Postfix)));
        signature = ""; Aside = "";
        LooksDown = handOver = false;
        hooked = true;
    }

    public static void ApplyCorpses(Harmony h)
    {
        var m = AccessTools.Method(typeof(Corpse), nameof(Corpse.DynamicDrawPhaseAt));
        h.Patch(m, prefix: new HarmonyMethod(typeof(KeptDrawing), nameof(Corpse_Prefix)) { priority = Priority.Last },
            postfix: new HarmonyMethod(typeof(KeptDrawing), nameof(Corpse_Postfix)) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(KeptDrawing), nameof(Corpse_Finalizer)));
        h.Patch(AccessTools.Method(typeof(PawnRenderer), nameof(PawnRenderer.SetAllGraphicsDirty)), postfix: new HarmonyMethod(typeof(KeptDrawing), nameof(Look_Postfix)));
        h.Patch(AccessTools.Method(typeof(GlobalTextureAtlasManager), nameof(GlobalTextureAtlasManager.TryMarkPawnFrameSetDirty)), postfix: new HarmonyMethod(typeof(KeptDrawing), nameof(Picture_Postfix)));
        corpsesHooked = true;
    }

    public static void Off() { hooked = false; Clear(); }
    public static void CorpsesOff() { corpsesHooked = false; foreach (var c in corpses.Values) Drop(c); corpses.Clear(); }

    /// <summary>Everything kept is let go (another game, a removed map, switched off).</summary>
    public static void Clear()
    {
        open = drawingMap = false; map = null; sections = Array.Empty<SectionState?>(); corpses.Clear(); materials.Clear(); materialList.Clear(); fresh.Clear(); moves.Clear(); used.Clear(); noted.Clear();
        Array.Clear(list, 0, listed); listed = 0; Shown = ShownCorpses = LiveCorpses = 0;
    }

    internal static void ForgetMap(Map m) { if (ReferenceEquals(m, map)) Clear(); }

    private static string Status(Guard g, bool on) => !on ? "off in settings" : !g.Active ? "turned itself off: " + g.Tripped
        : !S.fastMapDraw ? "needs \"Draw only the map near the view\"" : !DrawOrder.Installed || !DrawOrder.G.Active ? "needs \"Draw calls put in order without sorting\"" : !hooked ? "not installed (see the log)"
        : Aside.Length > 0 ? "off: " + Aside : Time.realtimeSinceStartup < quietUntil ? "paused: another mod takes pictures of the map by itself" : S.selfChecks ? $"on, {g.Checks} self-checks passed" : "on (self-checks off)";

    // Another mod's change to one of the methods this copies (or hooks around) turns it off; looked at again every 10 s, like the near-view drawing.
    private static bool Alone()
    {
        if (signature.Length > 0 && unchecked(Environment.TickCount - checkedAt) < 10000) return Aside.Length == 0;
        checkedAt = Environment.TickCount;
        string now = DrawFast.Sig(watched);
        if (now == signature) return Aside.Length == 0;
        signature = now;
        var others = LateChecks.Others(watched.ToArray());
        Aside = others.Count == 0 ? "" : "another mod changes how the map is drawn (" + string.Join(", ", others) + ")";
        if (Aside.Length > 0) Log.Message("[BigMapPathing] Unchanged map pieces stay with the engine: off, " + Aside + ".");
        kindOf.Clear(); Array.Clear(sections, 0, sections.Length);
        return Aside.Length == 0;
    }

    // ---------------- the walk over the map's sections (called from DrawFast) ----------------
    /// <summary>True when this frame's map can be drawn from kept items.</summary>
    internal static bool Begin(Section[,] all)
    {
        if (walkFrame == Time.frameCount) return false; // a second map in the same picture (a vehicle with rooms): what the first keeps stays
        open = false;
        try { return open = Ready(all); }
        catch (Exception e) { G.Failed(e); GCorpses.Failed(e); return false; }
    }

    private static bool Ready(Section[,] all)
    {
        int frame = Time.frameCount;
        bool pieces = S.keepMapPieces && G.Active;
        if (!hooked || !(pieces || S.keepCorpses && corpsesHooked && GCorpses.Active) || (now = Time.realtimeSinceStartup) < quietUntil || !DrawOrder.Installed || !DrawOrder.G.Active || !LooksDown || !handOver) return false;
        Map m = all[0, 0].map;
        if (!ReferenceEquals(m, Find.CurrentMap) || MeshDrawSubmission.IsCapturing || calls.Count > MapFrom || DebugViewSettings.drawSectionEdges
            || WorldComponent_GravshipController.CutsceneInProgress || WorldComponent_GravshipController.GravshipRenderInProgess || !Alone()) return false;
        if (!ReferenceEquals(m, map) || sections.Length != all.Length)
        {
            Clear(); map = m; sections = new SectionState?[all.Length];
            room = new int[all.Length]; firstPlace = new int[all.Length];
            Array.Fill(room, Math.Min(4096, places / 2 / all.Length)); // the other half goes to the sections that turn out to need more
            Share();
        }
        if (full && pieces) // take back what no section uses
        {
            for (int i = 0; i < room.Length; i++) room[i] = sections[i] is { } st ? Needs(st, layersOf(st.section)) : 8;
            Share();
            if (full) { G.Trip($"the map has more pieces than the frame has places ({firstPlace[^1] + room[^1] - MapFrom:N0} of {places:N0})"); return false; }
        }
        walkFrame = frame; walk++;
        zoomNow = Find.CameraDriver.ZoomRootSize;
        viewNow = (int)Find.CameraDriver.CurrentZoom * 2 + (zoomNow > 18f ? 1 : 0); // the game draws people as small pictures beyond 18
        segments = LiveCorpses = ShownCorpses = 0;
        check = (pieces && G.Due()) | (S.keepCorpses && corpsesHooked && GCorpses.Due());
        if (check) checkRound++;
        drawingMap = pieces;
        return true;
    }

    internal static void End()
    {
        if (drawingMap && !told)
        {
            told = true;
            Log.Message($"[BigMapPathing] Unchanged map pieces stay with the engine: on, {kindOf.Count} kinds of map layer; these have drawing code of their own, which still runs: {string.Join(", ", kindOf.Where(k => k.Value == Own).Select(k => k.Key.Name))}.");
        }
        drawingMap = false; Segment(calls.Count, RestFrom);
    }
    private static bool told;

    // v1.0.61: every section has as many places in the frame's order as it needs. Until then all had the same number, 112 on a 1000x1000 map, and a
    // fuller section drew what was left over in any order. One that needs more than it has gets a third on top, before it is drawn; the sections
    // behind it, which come later in the same walk, move up, and their pieces are made anew once.
    private static int[] room = Array.Empty<int>(), firstPlace = Array.Empty<int>();
    private static int places = MapRoom; // the test makes it smaller
    private static bool full; // all places given away: for the rest of this frame the last sections share the last one, before the next Ready makes room

    private static void Share()
    {
        int at = MapFrom;
        for (int i = 0; i < room.Length; i++) { firstPlace[i] = at; at += room[i]; }
        full = at > MapFrom + places;
    }

    // every piece its layers have or ever had, and an eighth more: a layer with drawing code of its own may draw more than ever before
    private static int Needs(SectionState st, List<SectionLayer> layers)
    {
        int n = 8;
        for (int i = 0; i < layers.Count; i++) n += Math.Max(layers[i].subMeshes.Count, st.states[i].room);
        return n + n / 8;
    }

    internal static bool KeepsPieces => drawingMap;
    private static int checkRound;
    private static bool check, compare;
    private static LayerState? current; private static MapDrawLayer? currentLayer;
    private static int next, lastPlace, mark; // the next free place, the section's last one, the frame's calls when the places were last counted

    /// <summary>Section.DrawSection, or for a section out of view its DrawDynamicSections. False after an error: then nothing kept is shown.</summary>
    internal static bool Draw(Section section, int number, CellRect view, bool inView)
    {
        try { Walk(section, number, view, inView); return true; }
        catch (Exception e) { G.Failed(e); Clear(); return false; }
    }

    private static void Walk(Section section, int number, CellRect view, bool inView)
    {
        if (inView && anyDirty(section)) redoDirty(section);
        var st = sections[number];
        var layers = layersOf(section);
        if (st == null || !ReferenceEquals(st.section, section) || st.states.Length != layers.Count) sections[number] = st = NewSection(section, layers);
        int needs = Needs(st, layers);
        if (needs > room[number]) { room[number] = needs + needs / 3; Share(); }
        int at = firstPlace[number];
        lastPlace = Math.Min(at + room[number], MapFrom + places) - 1; // only a layer with drawing code of its own that suddenly draws far more than ever can get there, for one frame
        compare = check && number % 16 == checkRound % 16; // a sixteenth of the sections each time
        for (int i = 0; i < layers.Count; i++)
        {
            SectionLayer layer = layers[i];
            LayerState ls = st.states[i];
            int n = layer.subMeshes.Count, from = at;
            at += Math.Max(n, ls.room); // a layer that isn't drawn now keeps its places, so that the ones after it don't move
            if (n == 0 && st.kinds[i] != Own) continue;
            if (!inView && (layer is not SectionLayer_Dynamic d || !d.ShouldDrawDynamic(view))) continue;
            next = from;
            if (st.kinds[i] == Plain && DrawFast.SlotWalk == null) Pieces(layer, ls);
            else
            {
                // a layer with drawing code of its own: it runs, and only its call of the game's standard drawing is taken over
                Segment(mark = calls.Count, next);
                current = ls; currentLayer = layer;
                try { layer.DrawLayer(); }
                finally { current = null; currentLayer = null; }
                next += calls.Count - mark;
            }
            if (next - from > ls.room) { ls.room = next - from; at = from + Math.Max(n, ls.room); }
        }
    }

    // What a kind of layer does when it has no pieces: nothing (its drawing is the game's standard one, or one of the game's own that only goes
    // through the pieces), or unknown.
    private const byte Plain = 0, PiecesOnly = 1, Own = 2;
    private static readonly Dictionary<Type, byte> kindOf = new(); // bugcheck: ok R1 one entry per kind of layer
    private static readonly HashSet<string> piecesOnly = new() { "SectionLayer_Things", "SectionLayer_ThingsPowerGrid", "SectionLayer_Zones", "SectionLayer_Plans", "SectionLayer_SunShadows", "SectionLayer_Gas", "SectionLayer_Darkness", "SectionLayer_Watergen", "SectionLayer_DebugNoise" };

    private static SectionState NewSection(Section section, List<SectionLayer> layers)
    {
        var st = new SectionState { section = section, states = new LayerState[layers.Count], kinds = new byte[layers.Count] };
        for (int i = 0; i < layers.Count; i++)
        {
            Type t = layers[i].GetType();
            if (!kindOf.TryGetValue(t, out byte kind))
            {
                var m = t.GetMethod(nameof(MapDrawLayer.DrawLayer), Type.EmptyTypes);
                kind = m == null ? Own : m.DeclaringType == typeof(MapDrawLayer) ? Plain
                    : m.DeclaringType!.Assembly == typeof(Section).Assembly && piecesOnly.Contains(m.DeclaringType.Name) && LateChecks.Others(m).Count == 0 ? PiecesOnly : Own;
                kindOf[t] = kind;
            }
            st.states[i] = new LayerState(); st.kinds[i] = kind;
        }
        return st;
    }

    public static bool Layer_Prefix(MapDrawLayer __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (current == null || !ReferenceEquals(__instance, currentLayer) || current.seen == walk || MeshDrawSubmission.IsCapturing) return true; // drawn a second time, or into a list of the mod's own
        next += calls.Count - mark; // what the layer drew itself before
        Pieces(__instance, current);
        Segment(mark = calls.Count, next);
        return false;
    }

    // MapDrawLayer.DrawLayer: every finished piece that isn't switched off
    private static void Pieces(MapDrawLayer layer, LayerState ls)
    {
        if (!layer.Visible) return;
        var subs = layer.subMeshes;
        var pieces = ls.pieces;
        while (pieces.Count > subs.Count) { Gone(pieces[pieces.Count - 1]); pieces.RemoveAt(pieces.Count - 1); }
        for (int k = 0; k < subs.Count; k++)
        {
            LayerSubMesh s = subs[k];
            int order = Math.Min(next++, lastPlace);
            Piece? p = k < pieces.Count ? pieces[k] : null;
            bool on = s.finalized && !s.disabled && !(s.mesh == null) && !(s.material == null);
            if (on)
            {
                EngineMesh mesh = s.mesh!.EngineMesh; // applies what was set on the mesh, as drawing it does
                MeshBounds box = mesh.Bounds; // decides the height the engine sorts it at, and can change alone
                if (p == null || !ReferenceEquals(p.sub, s) || !ReferenceEquals(p.mesh, mesh) || !ReferenceEquals(p.look, s.material) || p.layer != s.renderLayer || p.order != order || !p.low.Equals(box.MinY) || !p.high.Equals(box.MaxY))
                {
                    if (p != null) Gone(p);
                    p = MapPiece(s, mesh, order, ls);
                    if (k < pieces.Count) pieces[k] = p; else pieces.Add(p);
                }
                if (p.live)
                {
                    int before = calls.Count;
                    Segment(before, order);
                    Graphics.DrawMesh(s.mesh, Matrix4x4.identity, s.material, s.renderLayer);
                    next += Math.Max(0, calls.Count - before - 1); // a material with several passes
                }
                else if (compare) Compare(p, s, layer);
            }
            else if (p == null) { p = new Piece { owner = ls, gone = true }; pieces.Add(p); }
            p.on = on && !p.live;
        }
        ls.seen = walk;
        if (!ls.listed) { ls.listed = true; foreach (var p in pieces) Put(p); }
    }

    private static Piece MapPiece(LayerSubMesh s, EngineMesh mesh, int order, Owner owner)
    {
        noted.Clear();
        using (MeshDrawSubmission.BeginCapture(noted)) Graphics.DrawMesh(s.mesh, Matrix4x4.identity, s.material, s.renderLayer);
        var p = new Piece { owner = owner, order = order, number = ++pieceNumber, sub = s, mesh = mesh, look = s.material, layer = s.renderLayer, low = mesh.Bounds.MinY, high = mesh.Bounds.MaxY };
        if (noted.Count == 1) p.call = noted[0];
        p.live = noted.Count != 1 || s.material.passCount != 1 || !p.call.PropertyRange.IsEmpty || !Keepable(p.call);
        if (!p.live) { p.material = StateOf(p.call.Material); Put(p); }
        return p;
    }

    // Draw calls with data in buffers that live for one frame, or that read the picture made so far, go the normal way; so does one at a
    // height that has no rank of its own.
    private static bool Keepable(in MeshDrawCommand c) =>
        c.Instancing == null && c.Storage == null && c.Material.Shader.SceneGrab == null && (!DrawOrder.SeeThrough(Queue(c)) || DrawOrder.Rank(DrawOrder.Height(in c)) >= 0);

    private static int Queue(in MeshDrawCommand c) => c.RenderQueueOverride > 0 ? c.RenderQueueOverride : c.Material.RenderQueue;

    private static void Compare(Piece p, LayerSubMesh s, MapDrawLayer layer)
    {
        noted.Clear();
        using (MeshDrawSubmission.BeginCapture(noted)) Graphics.DrawMesh(s.mesh, Matrix4x4.identity, s.material, s.renderLayer);
        if (noted.Count != 1 || !Same(noted[0], p.call)) G.Trip($"a piece of {layer.GetType().Name} is drawn differently now ({noted.Count} draw calls)");
    }

    private static bool Same(in MeshDrawCommand a, in MeshDrawCommand b) =>
        ReferenceEquals(a.Mesh, b.Mesh) && ReferenceEquals(a.Material, b.Material) && a.SubmeshIndex == b.SubmeshIndex && a.PassId == b.PassId && a.Layer == b.Layer && a.RenderQueueOverride == b.RenderQueueOverride && a.Matrix == b.Matrix;

    // ---------------- places in the frame's order ----------------
    private static readonly List<(int start, int place)> segment = new();
    private static int segments, segmentAt;

    private static void Segment(int start, int place)
    {
        if (segments > 0 && segment[segments - 1].start == start) segments--; // nothing was drawn since
        if (segments == segment.Count) segment.Add(default);
        segment[segments++] = (start, place);
    }

    internal static void StartOrder() { segmentAt = 0; if (walkFrame != Time.frameCount) segments = 0; }

    private static int Place(int i)
    {
        if (segments == 0 || i < segment[0].start) return i;
        while (segmentAt + 1 < segments && i >= segment[segmentAt + 1].start) segmentAt++;
        return Math.Min(segment[segmentAt].place + i - segment[segmentAt].start, 0x7FFFF);
    }

    public static FinalDrawItem? TryMake(DrawItemFactory maker, in MeshDrawCommand command, DrawPropertyArena arena, string keywords, int order, string? prefix, ushort rank) =>
        maker.TryMake(in command, arena, keywords, Place(order), prefix, rank);

    // ---------------- the list handed over ----------------
    private static MaterialState StateOf(EngineMaterial m)
    {
        if (materials.TryGetValue(m, out var st)) return st;
        materials[m] = st = new MaterialState { material = m };
        materialList.Add(st);
        return st;
    }

    private static void Put(Piece p)
    {
        if (p.listed || p.gone || p.live) return;
        p.listed = true;
        p.material = StateOf(p.material.material); // forgotten while nothing with it was in view: looked after again
        p.material.uses++;
        fresh.Add(p);
    }
    private static void Gone(Piece p) { p.gone = true; p.on = false; }
    private static void Drop(Owner o) { foreach (var p in o.pieces) Gone(p); o.pieces.Clear(); o.listed = false; }

    // The engine refreshes a material's data the first time a frame draws with it; materials of kept pieces need that too.
    private static void Materials(string keywords)
    {
        var maker = MeshDrawSubmission.DrawItemMaker!;
        if (!ReferenceEquals(maker, bindingFor))
        {
            object cache = AccessTools.Field(typeof(DrawItemFactory), "bindingCache").GetValue(maker)!;
            bindingOf = (BindingOf)Delegate.CreateDelegate(typeof(BindingOf), cache, AccessTools.Method(cache.GetType(), "TryGetOrCreate"));
            bindingFor = maker;
            foreach (var m in materialList) m.binding = null;
        }
        long globals = GlobalShaderState.Version, registered = GlobalShaderState.RegistrationVersion;
        bool other = keywords != words;
        words = keywords;
        for (int i = materialList.Count - 1; i >= 0; i--)
        {
            var m = materialList[i];
            var b = m.binding;
            if (b != null && !other && !m.everyFrame && m.material.Version == b.MaterialVersion && b.GlobalRegistrationVersion == registered && (!b.UsesGlobals || b.GlobalVersion == globals)
                && b.RenderQueue == m.queue && b.PipelineSortId == m.sortId // one of the frame's own calls may have refreshed it already
                && ReferenceEquals(b.MaterialLayout, m.material.Shader.MaterialLayout)) continue;
            bindingOf!(m.material, keywords, out var now);
            m.everyFrame = now.MaterialLayout.UniformBlocks.Length > 0 || now.MaterialLayout.HasStorageBuffers;
            if (ReferenceEquals(now, b) && now.RenderQueue == m.queue && now.PipelineSortId == m.sortId) continue;
            m.binding = now; m.queue = now.RenderQueue; m.sortId = now.PipelineSortId; m.changes++;
        }
    }

    private static void SetKey(Piece p)
    {
        int queue = p.call.RenderQueueOverride > 0 ? p.call.RenderQueueOverride : p.material.queue;
        bool through = DrawOrder.SeeThrough(queue);
        p.rank = through ? (ushort)Math.Max(0, DrawOrder.Rank(DrawOrder.Height(in p.call))) : (ushort)0;
        p.key = DrawSortKey.Make(queue, through, p.rank, p.material.sortId, p.order);
    }

    private static MeshDrawCommand Call(Piece p, DrawPropertyArena arena)
    {
        var c = p.call;
        return p.properties == null ? c : new MeshDrawCommand(c.Mesh, c.Material, arena.Copy(p.properties), c.Matrix, c.SubmeshIndex, c.PassId, null, c.RenderQueueOverride, c.Layer, null);
    }

    private static void Make(Piece p, string keywords)
    {
        scratch.Clear();
        var c = Call(p, scratch);
        p.buffer = c.Mesh.GpuResource.IndexBuffer;
        p.changes = p.material.changes;
        p.item = MeshDrawSubmission.DrawItemMaker!.TryMake(in c, scratch, keywords, p.order, null, p.rank);
        p.data = p.item == null ? 0 : p.item.Binding.ResolvedDataVersion;
        Made++;
    }

    private static int spare = 256; // how many pieces out of view may stay in the list, besides a third of it

    // Items made again (a material's data changed) or no longer needed go back to the engine's pool eight frames later: the render thread is at
    // most two behind.
    private static readonly Queue<(int walk, FinalDrawItem item)> used = new();
    private static void Leave(Piece p) { if (p.item != null) { used.Enqueue((walk, p.item)); p.item = null; } }

    private static readonly Comparison<Piece> byKey = (a, b) => { int c = a.key.CompareTo(b.key); return c != 0 ? c : a.number.CompareTo(b.number); };

    // new pieces go to their places; pieces that are gone or haven't been in view for a while leave
    private static void Merge(bool clean)
    {
        for (int i = fresh.Count - 1; i >= 0; i--)
        {
            Piece p = fresh[i];
            if (!p.gone) { SetKey(p); continue; }
            p.listed = false; p.material.uses--;
            fresh[i] = fresh[fresh.Count - 1]; fresh.RemoveAt(fresh.Count - 1);
        }
        fresh.Sort(byKey);
        if (list.Length < listed + fresh.Count) Array.Resize(ref list, Math.Max(list.Length * 2, listed + fresh.Count));
        int kept = 0;
        for (int i = 0; i < listed; i++)
        {
            Piece p = list[i];
            if (p.gone || clean && walk - p.owner.seen > 60) { p.listed = false; p.owner.listed = false; p.material.uses--; Leave(p); }
            else list[kept++] = p;
        }
        for (int i = kept; i < listed; i++) list[i] = null!;
        listed = kept + fresh.Count;
        for (int a = kept - 1, b = fresh.Count - 1, to = listed - 1; b >= 0; to--)
            list[to] = a >= 0 && byKey(list[a], fresh[b]) > 0 ? list[a--] : fresh[b--];
        fresh.Clear();
        if (clean) for (int i = materialList.Count - 1; i >= 0; i--)
        {
            var m = materialList[i];
            if (m.uses > 0) continue;
            materials.Remove(m.material);
            materialList[i] = materialList[materialList.Count - 1]; materialList.RemoveAt(materialList.Count - 1);
        }
    }

    private static readonly List<Piece> moves = new();
    private static void Move()
    {
        foreach (var p in moves) p.moves = true;
        int left = 0;
        for (int i = 0; i < listed; i++) if (!list[i].moves) list[left++] = list[i];
        for (int i = left; i < listed; i++) list[i] = null!;
        listed = left;
        foreach (var p in moves) { p.moves = false; fresh.Add(p); }
        moves.Clear();
        Merge(false);
    }

    /// <summary>In place of the engine's sort of the items that stay: it had none until now.</summary>
    public static void Finish(List<FinalDrawItem> items, IComparer<FinalDrawItem> comparer)
    {
        handOver = true;
        if (open && walkFrame == Time.frameCount)
        {
            open = false;
            long t0 = SlotList != null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0, made = Made;
            int others = items.Count;
            try { Fill(items); }
            catch (Exception e) { items.RemoveRange(others, items.Count - others); G.Failed(e); GCorpses.Failed(e); Clear(); }
            if (t0 != 0) { Profiler.Record(SlotList!, System.Diagnostics.Stopwatch.GetTimestamp() - t0); SlotMade!.Calls += Made - made; SlotCorpses!.Calls += ShownCorpses; SlotLive!.Calls += LiveCorpses; }
            if (others == 0) return; // already in order
        }
        items.Sort(comparer);
    }

    private static void Fill(List<FinalDrawItem> items)
    {
        string keywords = UnityEngine.Shader.GlobalKeywordKey;
        long t0 = SlotMaterials != null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        Materials(keywords);
        if (t0 != 0) Profiler.Record(SlotMaterials!, System.Diagnostics.Stopwatch.GetTimestamp() - t0);
        while (used.Count > 0 && walk - used.Peek().walk > 8) FinalDrawItem.Return(used.Dequeue().item);
        if (fresh.Count > 0) Merge(false);
        int first = items.Count, old = 0;
        for (int i = 0; i < listed; i++)
        {
            Piece p = list[i];
            if (p.gone || p.owner.seen != walk) { old++; continue; }
            if (!p.on) continue;
            if (p.item == null || p.changes != p.material.changes || !ReferenceEquals(p.call.Mesh.GpuResource.IndexBuffer, p.buffer) || p.item.HasOverride && p.data != p.material.binding!.ResolvedDataVersion)
            {
                DrawSortKey was = p.key;
                SetKey(p);
                if (p.key != was) moves.Add(p);
                Leave(p);
                Make(p, keywords);
                if (p.item == null) // no mesh on the graphics card: the engine leaves it out too
                {
                    if (p.owner is CorpseState c) c.dirty = true; // its small picture was thrown away: the game has to draw it again
                    continue;
                }
            }
            items.Add(p.item);
        }
        if (moves.Count > 0)
        {
            // a material's queue or a piece's height changed: those pieces go to their new places
            Move();
            items.RemoveRange(first, items.Count - first);
            for (int i = 0; i < listed; i++) if (Showing(list[i]) && list[i].item is { } it) items.Add(it);
        }
        Shown = items.Count;
        if (check) CheckItems(items, keywords);
        if (old > spare + listed / 3) Merge(true);
        if (walk % 512 == 0) ForgetOldCorpses();
    }

    // every kept item against one made now, and the order of the list
    private static void CheckItems(List<FinalDrawItem> items, string keywords)
    {
        for (int i = 1; i < items.Count; i++)
            if (items[i - 1].SortKey.CompareTo(items[i].SortKey) > 0) { G.Trip($"kept items {i - 1} and {i} of {items.Count} are out of order"); return; }
        int step = Math.Max(1, listed / 400);
        for (int i = checkRound % step; i < listed; i += step)
        {
            Piece p = list[i];
            if (!Showing(p) || p.item == null) continue;
            var kept = p.item; var buffer = p.buffer; int changes = p.changes; long data = p.data; DrawSortKey key = p.key;
            SetKey(p); Make(p, keywords); Made--;
            var now = p.item;
            if (now == null || !ReferenceEquals(now.Mesh, kept.Mesh) || !ReferenceEquals(now.Binding, kept.Binding) || now.SortKey != kept.SortKey || now.HasOverride != kept.HasOverride || !now.Uniforms.Equals(kept.Uniforms))
                (p.sub != null ? G : GCorpses).Trip($"a kept {(p.sub != null ? "map piece" : "corpse")} differs from one made now (material {p.call.Material.DebugName})");
            if (now != null) FinalDrawItem.Return(now); // never handed over
            p.item = kept; p.buffer = buffer; p.changes = changes; p.data = data; p.key = key;
        }
    }

    public static IEnumerable<CodeInstruction> Map_Transpiler(IEnumerable<CodeInstruction> code) => Swap(code, true);
    public static IEnumerable<CodeInstruction> Cameras_Transpiler(IEnumerable<CodeInstruction> code) => Swap(code, false);

    private static IEnumerable<CodeInstruction> Swap(IEnumerable<CodeInstruction> code, bool list)
    {
        int made = 0, sorted = 0;
        foreach (var c in code)
        {
            if (c.operand is MethodInfo { Name: nameof(DrawItemFactory.TryMake) } m && m.DeclaringType == typeof(DrawItemFactory)) { made++; c.opcode = OpCodes.Call; c.operand = AccessTools.Method(typeof(KeptDrawing), nameof(TryMake)); }
            else if (list && c.operand is MethodInfo { Name: "Sort" } s && s.DeclaringType == typeof(List<FinalDrawItem>)) { sorted++; c.opcode = OpCodes.Call; c.operand = AccessTools.Method(typeof(KeptDrawing), nameof(Finish)); }
            yield return c;
        }
        // bugcheck: ok R10 as above
        if (made != 1 || sorted != (list ? 1 : 0)) throw new CopyPinException("the engine puts the map's picture together differently");
    }

    // ---------------- extra cameras (reflections, pictures of the map) ----------------
    // They go through the frame's draw calls again, for which kept pieces are missing: while one is on, it gets items of its own for them (an
    // item remembers the graphics card settings of the picture it is drawn in, so the same one can't be used twice).
    private delegate FinalDrawItem Rent(EngineMatrix matrix, byte pass, MeshDrawGeometry mesh, MaterialBinding binding, bool own, in MaterialUniformBytes uniforms, in MaterialTextureResourceSet<Waylith.Rendering.Texture?> textures,
        int order, int queue, InstancedDrawInfo? instances, int layer, ushort rank, InstanceStorageBinding[]? storage);
    private static Rent? rent;
    private static readonly List<Camera> cameras = new();
    private static readonly List<FinalDrawItem> copies = new();
    private static readonly PersistentDrawCallSource source = new();
    private static int waterMask = -1;

    public static void Cameras_Prefix(ref List<PersistentDrawCallSource>? __state)
    {
        __state = null;
        if (open || walkFrame != Time.frameCount || Shown == 0) return;
        try
        {
            if (waterMask == -1) waterMask = UnityEngine.LayerMask.GetMask("WaterDepth");
            cameras.Clear();
            Camera.GetActiveCameras(cameras);
            bool any = false;
            foreach (var c in cameras) any |= c.enabled && !(c.targetTexture == null) && c.cullingMask != waterMask;
            cameras.Clear();
            if (!any) return;
            rent ??= (Rent)Delegate.CreateDelegate(typeof(Rent), AccessTools.Method(typeof(FinalDrawItem), "Rent"));
            source.Reset();
            for (int i = 0; i < listed; i++)
            {
                Piece p = list[i];
                if (!Showing(p) || p.item is not { } it) continue;
                var copy = rent(it.Matrix, it.PassId, it.Mesh, it.Binding, it.HasOverride, in it.Uniforms, in it.Resources, p.order, it.RenderQueue, null, it.Layer, p.rank, null);
                copies.Add(copy); source.Add(copy);
            }
            source.Commit();
            __state = MeshDrawSubmission.CaptureSnapshot().PersistentSources; // the frame's own, made earlier in this hand-over
            __state.Add(source);
        }
        catch (Exception e) { G.Failed(e); GCorpses.Failed(e); }
    }

    public static Exception? Cameras_Finalizer(List<PersistentDrawCallSource>? __state, Exception? __exception)
    {
        __state?.Remove(source);
        foreach (var c in copies) FinalDrawItem.Return(c); // those pictures are finished when the engine's method returns
        copies.Clear();
        return __exception;
    }

    // A mod that takes a picture of its own in the middle of a frame (Camera.Render) gets a copy of what the frame has drawn so far, and kept
    // pieces belong to that. Their places between the others are only worked out at the hand-over, so here they come first, in their own order,
    // and nothing is kept for the next 20 seconds.
    private static float quietUntil, now; // seconds; now: of the last walk
    private static bool Showing(Piece p) => !p.gone && p.on && p.owner.seen == walk;

    public static void Pending_Postfix(List<MeshDrawCommand> into, int layerMask)
    {
        if (layerMask == 0 || walkFrame != Time.frameCount) return; // 0: the game's own pictures of people
        try
        {
            var kept = new List<Piece>();
            for (int i = 0; i < listed; i++) if (Showing(list[i])) kept.Add(list[i]);
            foreach (var p in fresh) if (Showing(p)) { SetKey(p); kept.Add(p); }
            kept.RemoveAll(p => (uint)p.call.Layer >= 32u || (layerMask & 1 << p.call.Layer) == 0);
            if (kept.Count == 0) return;
            kept.Sort(byKey);
            into.InsertRange(0, kept.Select(p => Call(p, MeshDrawSubmission.ActiveArena)));
            quietUntil = now + 20f;
        }
        catch (Exception e) { G.Failed(e); GCorpses.Failed(e); }
    }

    // ---------------- corpses ----------------
    private sealed class CorpseState : Owner
    {
        public Vector3 at;
        public int decided, noted, view, place, odd;
        public float until, wait = FirstWait, zoom; // seconds, so that "5 seconds" holds at any frame rate (v1.0.61; it was 167 frames)
        public bool use, known, dirty, live;
    }

    private const float FirstWait = 0.3f, LongestWait = 5f;
    private static int nextPlace;
    private static IDisposable? capture;
    private static int frameCalls;

    public static bool Corpse_Prefix(Corpse __instance, DrawPhase phase, Vector3 drawLoc, bool __runOriginal, out bool __state)
    {
        __state = false;
        // while someone else takes a picture of its own, or our markers stand for the bodies, the game's code runs
        if (!__runOriginal || !open || MeshDrawSubmission.IsCapturing || CameraFeatures.MarkersNow && S.markersReplacePawns) return __runOriginal;
        CorpseState? st;
        if (phase == DrawPhase.ParallelPreDraw) return !(corpses.TryGetValue(__instance, out st) && st.use && st.decided == walk && st.at == drawLoc); // worker threads: only reads
        try
        {
            if (!corpses.TryGetValue(__instance, out st))
            {
                if (!S.keepCorpses || !GCorpses.Active) return true;
                corpses[__instance] = st = new CorpseState { place = nextPlace++ % CorpseRoom };
            }
            if (st.decided != walk) { st.decided = walk; st.use = Decide(__instance, st, drawLoc); if (st.use) Show(st); }
            if (st.use) return st.at != drawLoc; // drawn in a second place too: the game does that one
            if (phase != DrawPhase.Draw || st.live || st.noted == walk || !GCorpses.Active || !ReferenceEquals(__instance.MapHeld, map)) return true;
        }
        catch (Exception e) { return GCorpses.Failed(e); }
        st.noted = walk;
        noted.Clear();
        frameCalls = calls.Count;
        capture = MeshDrawSubmission.BeginCapture(noted); // the game draws it now; the pieces come to us instead of into the frame
        return __state = true;
    }

    // how far the camera is out can change a look (the game's small pictures, other mods' own limits)
    private static int viewNow; private static float zoomNow;
    private static bool OtherView(CorpseState st) => st.view != viewNow || Math.Abs(st.zoom - zoomNow) > st.zoom * 0.1f;

    private static bool Decide(Corpse c, CorpseState st, Vector3 at)
    {
        if (!S.keepCorpses || !GCorpses.Active || !ReferenceEquals(c.MapHeld, map)) return false;
        if (st.live)
        {
            LiveCorpses++;
            if (now < st.until) return false;
            st.live = st.known = false; st.odd = 0; st.wait = FirstWait;
            return false;
        }
        if (!st.known || st.dirty) return false;
        if (st.at != at) { Live(st, now + 1f); return false; } // on the move: leave it to the game for a second
        if (st.until > now + 0.7f && OtherView(st)) st.until = now + 0.03f * (1 + c.thingIDNumber % 20);
        return now < st.until;
    }

    private static void Live(CorpseState st, float until) { st.live = true; st.until = until; Drop(st); }
    private static void Show(CorpseState st) { ShownCorpses++; st.seen = walk; if (!st.listed) { st.listed = true; foreach (var p in st.pieces) Put(p); } }

    public static void Corpse_Postfix(Corpse __instance, Vector3 drawLoc, bool __state)
    {
        if (!__state || capture == null) return;
        bool whole = MeshDrawSubmission.IsCapturing && calls.Count == frameCalls; // else a mod took a picture of its own half-way, and the rest went into the frame
        capture.Dispose(); capture = null;
        try { Note(__instance, corpses[__instance], drawLoc, whole); }
        catch (Exception e) { GCorpses.Failed(e); }
    }

    public static Exception? Corpse_Finalizer(bool __state, Exception? __exception)
    {
        if (__state && capture != null) { capture.Dispose(); capture = null; foreach (var c in noted) MeshDrawSubmission.Enqueue(in c); } // an error half-way: what was drawn shows, as in the game
        return __exception;
    }

    private static void Note(Corpse c, CorpseState st, Vector3 at, bool whole)
    {
        bool can = whole && noted.Count <= CorpsePieces;
        foreach (var call in noted) can &= Keepable(in call);
        bool same = st.known && st.pieces.Count == noted.Count;
        for (int i = 0; same && i < noted.Count; i++) same = Same(noted[i], st.pieces[i].call) && SameProperties(MeshDrawSubmission.ActiveArena.GetProperties(noted[i].PropertyRange), st.pieces[i].properties);
        if (same) st.odd = 0;
        else if (st.known && !st.dirty && !OtherView(st)) st.odd++; // changed, and nobody said so
        if (!can || st.odd >= 2)
        {
            foreach (var call in noted) MeshDrawSubmission.Enqueue(in call); // into the frame, as the game would have
            Live(st, now + 60f);
            return;
        }
        if (!same)
        {
            Drop(st);
            for (int i = 0; i < noted.Count; i++)
            {
                var properties = MeshDrawSubmission.ActiveArena.GetProperties(noted[i].PropertyRange);
                st.pieces.Add(new Piece { owner = st, call = noted[i], properties = properties.IsEmpty ? null : properties.ToArray(), material = StateOf(noted[i].Material), order = CorpsesFrom + st.place * CorpsePieces + i, number = ++pieceNumber, on = true });
            }
        }
        st.wait = same ? Math.Min(st.wait * 4f, LongestWait) : FirstWait;
        st.until = now + st.wait * (1f - c.thingIDNumber % 16 / 80f); // spread, so that they don't all come in one frame
        st.at = at; st.view = viewNow; st.zoom = zoomNow; st.known = true; st.dirty = false;
        Show(st);
    }

    private static bool SameProperties(ReadOnlySpan<DrawProperty> a, DrawProperty[]? b)
    {
        if (a.Length != (b?.Length ?? 0)) return false;
        for (int i = 0; i < a.Length; i++)
            if (a[i].PropertyId != b![i].PropertyId || a[i].Type != b[i].Type || a[i].FloatValue != b[i].FloatValue || a[i].IntValue != b[i].IntValue || a[i].VectorValue != b[i].VectorValue
                || !ReferenceEquals(a[i].ReferenceValue, b[i].ReferenceValue) || a[i].MatrixValue != b[i].MatrixValue) return false;
        return true;
    }

    public static void Look_Postfix(Pawn ___pawn) => Changed(___pawn);
    public static void Picture_Postfix(Pawn pawn) => Changed(pawn); // wounds, missing parts and conditions only throw the small picture away
    private static void Changed(Pawn p)
    {
        if (corpses.Count > 0 && p is { Dead: true, Corpse: { } c } && corpses.TryGetValue(c, out var st)) st.dirty = true;
    }

    private static void ForgetOldCorpses() // not in view for 600 frames
    {
        foreach (var kv in corpses.Where(kv => walk - kv.Value.decided > 600).ToList()) { Drop(kv.Value); corpses.Remove(kv.Key); }
    }
}
