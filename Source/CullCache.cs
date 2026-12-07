using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.54 faster "what's on screen" check. Every frame, DynamicDrawManager.ComputeCulledThings prepares a small
/// record for every live-drawn thing on the map (position, on-screen box, a few def flags) before a background job
/// decides what is visible: thousands of virtual calls per frame on a 1000x1000 map (~0.7 ms of ~5.5 ms map drawing).
/// Non-pawn things rarely move, so their record is kept and reused while the thing, its cell and its rotation are the
/// same; every record is also redone once every 30 frames (staggered), in case its picture size changed. Pawns are
/// always redone (they move every frame). The visibility job itself is unchanged.
/// </summary>
public static class CullCache
{
    private struct In { public IntVec3 cell; public CellRect bounds; public float hide; public bool fog, shadows, offscreen; }
    private struct Entry { public Thing? thing; public IntVec3 pos; public Rot4 rot; public int frame; public In input; }
    private static Entry[] entries = new Entry[1024];
    private static DynamicDrawManager? lastManager;
    public static long Hits, Misses;
    // v0.61: frame profiler rows (set by MapProfiler when the frame profiler is on)
    public static Profiler.Slot? SlotLoop, SlotRest, SlotThings;
    private static long tStart, tLoopEnd;
    private static int expectCount;
    private static AccessTools.FieldRef<DynamicDrawManager, List<Thing>>? drawThingsRef;
    public static bool Patched;
    private const int RefreshFrames = 30;
    private static Type? detailsType;
    private static System.Reflection.MethodInfo? detailsMethod;

    public static void Apply(Harmony h)
    {
        detailsType = AccessTools.Inner(typeof(DynamicDrawManager), "ThingCullDetails");
        if (detailsType == null) { Log.Warning("[BigMapPathing] Faster on-screen check: record type not found; left as vanilla."); return; }
        // The record type is private to the game, so the conversion is generated at runtime and the C# side is generic.
        var holder = typeof(Maker<>).MakeGenericType(detailsType);
        holder.GetMethod("Init")!.Invoke(null, null);
        detailsMethod = AccessTools.Method(typeof(CullCache), nameof(Details)).MakeGenericMethod(detailsType);
        h.Patch(AccessTools.Method(typeof(DynamicDrawManager), "ComputeCulledThings"),
            prefix: new HarmonyMethod(typeof(CullCache), nameof(Compute_Prefix)),
            postfix: new HarmonyMethod(typeof(CullCache), nameof(Compute_Postfix)),
            transpiler: new HarmonyMethod(typeof(CullCache), nameof(Transpiler)));
    }

    public static class Maker<T> where T : struct
    {
        public static Func<IntVec3, CellRect, float, bool, bool, bool, T> Make = null!;
        public static void Init()
        {
            var t = typeof(T);
            var dm = new DynamicMethod("BMP_MakeCullDetails", t, new[] { typeof(IntVec3), typeof(CellRect), typeof(float), typeof(bool), typeof(bool), typeof(bool) }, typeof(DynamicDrawManager), true);
            var il = dm.GetILGenerator();
            var loc = il.DeclareLocal(t);
            il.Emit(OpCodes.Ldloca_S, loc); il.Emit(OpCodes.Initobj, t);
            void Set(string field, int arg)
            {
                var f = AccessTools.Field(t, field) ?? throw new MissingFieldException(t.Name, field);
                il.Emit(OpCodes.Ldloca_S, loc); il.Emit(OpCodes.Ldarg, arg); il.Emit(OpCodes.Stfld, f);
            }
            Set("cell", 0); Set("coarseBounds", 1); Set("hideAtSnowOrSandDepth", 2); Set("seeThroughFog", 3); Set("hasSunShadows", 4); Set("drawOffscreen", 5);
            il.Emit(OpCodes.Ldloc, loc); il.Emit(OpCodes.Ret);
            Make = (Func<IntVec3, CellRect, float, bool, bool, bool, T>)dm.CreateDelegate(typeof(Func<IntVec3, CellRect, float, bool, bool, bool, T>));
        }
    }

    public static void Compute_Prefix(DynamicDrawManager __instance)
    {
        if (!ReferenceEquals(__instance, lastManager)) { lastManager = __instance; Array.Clear(entries, 0, entries.Length); } // another map: start fresh
        try
        {
            lastView = Find.CameraDriver.CurrentViewRect;
            farRect = lastView.ExpandedBy(FarMargin);
            farOk = !Verse.WorldComponent_GravshipController.GravshipRenderInProgess;
        }
        catch { farOk = false; }
        if (SlotLoop != null)
        {
            drawThingsRef ??= AccessTools.FieldRefAccess<DynamicDrawManager, List<Thing>>("drawThings");
            expectCount = drawThingsRef(__instance).Count;
            tLoopEnd = 0;
            tStart = System.Diagnostics.Stopwatch.GetTimestamp();
        }
    }

    public static void Compute_Postfix()
    {
        if (SlotLoop == null || SlotRest == null || SlotThings == null || tLoopEnd == 0) return;
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        Profiler.Record(SlotLoop, tLoopEnd - tStart);
        Profiler.Record(SlotRest, now - tLoopEnd);
        Profiler.Record(SlotThings, 0);
        System.Threading.Interlocked.Add(ref SlotThings.Calls, expectCount - 1);
        tLoopEnd = 0;
    }

    // Replaces the block that builds one record (from "initobj ThingCullDetails" up to the copy into the array
    // element) with a call to Details<ThingCullDetails>(thing, index). Anything unexpected: leave the method as it is.
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var code = new List<CodeInstruction>(instructions);
        int init = code.FindIndex(c => c.opcode == OpCodes.Initobj && c.operand is Type t && t == detailsType);
        int isinst = init < 0 ? -1 : code.FindIndex(init, c => c.opcode == OpCodes.Isinst && c.operand is Type t && t == typeof(Pawn));
        int getItem = init < 0 ? -1 : code.FindLastIndex(init, c => (c.opcode == OpCodes.Callvirt || c.opcode == OpCodes.Call) && c.operand is System.Reflection.MethodInfo m && m.Name == "get_Item");
        // the end: "ldloc <record>; stloc <copy>" — the first store whose value is the record local itself
        // (v0.56.2: the earlier version gave up between two field stores and never patched)
        int lastStfld = -1, end = -1;
        object? recordLocal = init > 0 ? code[init - 1].operand : null;
        if (init >= 0)
            for (int i = init + 1; i < code.Count; i++)
            {
                if (code[i].opcode == OpCodes.Stfld && code[i].operand is System.Reflection.FieldInfo f && f.DeclaringType == detailsType) { lastStfld = i; continue; }
                if (lastStfld > 0 && code[i].IsStloc() && code[i - 1].IsLdloc() && Equals(code[i - 1].operand, recordLocal)) { end = i; break; }
                if (i > init + 80) break;
            }
        bool ok = detailsMethod != null && init > 0 && isinst > init && getItem > 0 && getItem < init && end > lastStfld && lastStfld > init
                  && code[init - 1].opcode.Name.StartsWith("ldloca") && code[end - 1].IsLdloc() && code[isinst - 1].IsLdloc() && code[getItem - 1].IsLdloc();
        if (!ok)
        {
            Log.Warning("[BigMapPathing] Faster on-screen check: the game's culling code looks different; left as vanilla.");
            foreach (var c in code) yield return c;
            yield break;
        }
        int start = init - 1;
        var loadThing = new CodeInstruction(code[isinst - 1].opcode, code[isinst - 1].operand);
        var loadIndex = new CodeInstruction(code[getItem - 1].opcode, code[getItem - 1].operand);
        var call = new CodeInstruction(OpCodes.Call, detailsMethod);
        foreach (var ci in code.GetRange(start, end - start)) loadThing.labels.AddRange(ci.labels);
        code.RemoveRange(start, end - start);
        code.InsertRange(start, new[] { loadThing, loadIndex, call });
        Patched = true;
        foreach (var c in code) yield return c;
    }

    /// <summary>The inputs of vanilla's record for one thing, exactly as ComputeCulledThings computes them.</summary>
    private static In Build(Thing t) => new In
    {
        cell = t is Pawn ? t.DrawPos.ToIntVec3() : t.Position,
        bounds = GenAdj.OccupiedDrawRect(t),
        hide = t.def.hideAtSnowOrSandDepth,
        fog = t.def.seeThroughFog,
        shadows = t.def.HasSunShadows,
        offscreen = t.def.drawOffscreen,
    };

    private static T Make<T>(in In x) where T : struct => Maker<T>.Make(x.cell, x.bounds, x.hide, x.fog, x.shadows, x.offscreen);

    public static T Details<T>(Thing t, int index) where T : struct
    {
        T r = DetailsCore<T>(t, index);
        if (SlotLoop != null && index == expectCount - 1) tLoopEnd = System.Diagnostics.Stopwatch.GetTimestamp();
        return r;
    }

    private static T DetailsCore<T>(Thing t, int index) where T : struct
    {
        if (!BigMapPathingMod.Settings.cullCache || !SelfChecks.Cull.Active || index < 0 || NearThings.ShortList) return Make<T>(Build(t)); // v0.75: with the short list (different every frame) remembering by position doesn't work, and far pawns aren't in it anyway
        if (t is Pawn) return PawnDetails<T>(t, index);
        if (index >= entries.Length) Array.Resize(ref entries, Math.Max(index + 1, entries.Length * 2));
        ref Entry e = ref entries[index];
        int frame = Time.frameCount;
        IntVec3 pos = t.Position;
        Rot4 rot = t.Rotation;
        if (ReferenceEquals(e.thing, t) && e.pos == pos && e.rot == rot && frame - e.frame < RefreshFrames && frame >= e.frame)
        {
            Hits++;
            if (Verify.Sample()) Check(t, e.input);
            return Make<T>(e.input);
        }
        Misses++;
        e.thing = t; e.pos = pos; e.rot = rot;
        e.frame = frame - (index % RefreshFrames); // stagger the periodic refreshes over the frames
        e.input = Build(t);
        return Make<T>(e.input);
    }

    // Paranoid mode: a reused record must equal a fresh one.
    // v0.62: pawns far from the view. A pawn's record uses its exact drawing position, so pawns were redone every
    // frame: ~900 wild animals on a 1000x1000 map, ~0.7 us each, all of them off screen. A pawn whose last record
    // put it more than 60 cells outside the view keeps that record for up to 8 frames; no walking pawn gets
    // anywhere near the view in 8 frames, and the record is redone at once when the pawn is close or the view moves.
    private const int FarMargin = 60, PawnFrames = 8;
    private static CellRect farRect;
    private static bool farOk;
    public static long PawnHits;

    private static T PawnDetails<T>(Thing t, int index) where T : struct
    {
        if (index >= entries.Length) Array.Resize(ref entries, Math.Max(index + 1, entries.Length * 2));
        ref Entry e = ref entries[index];
        int frame = Time.frameCount;
        if (farOk && ReferenceEquals(e.thing, t) && frame - e.frame < PawnFrames && frame >= e.frame
            && !e.input.offscreen && !farRect.Contains(e.input.cell))
        {
            PawnHits++;
            if (Verify.Sample()) CheckFar(t);
            return Make<T>(e.input);
        }
        e.thing = t; e.pos = t.Position; e.rot = t.Rotation;
        e.frame = frame - (index % PawnFrames);
        e.input = Build(t);
        return Make<T>(e.input);
    }

    private static void CheckFar(Thing t)
    {
        var f = Build(t);
        if (!lastView.ExpandedBy(10).Contains(f.cell)) Verify.Ok("on-screen check (far pawns)");
        else Verify.Bad("on-screen check (far pawns)", $"{t} at {f.cell} is near the view but kept a far record");
    }

    private static CellRect lastView;

    private static void Check(Thing t, In d)
    {
        var f = Build(t);
        bool same = f.cell == d.cell && f.bounds == d.bounds && f.hide == d.hide && f.fog == d.fog && f.shadows == d.shadows && f.offscreen == d.offscreen;
        if (same) Verify.Ok("on-screen check");
        else Verify.Bad("on-screen check", $"{t} at {t.Position}: kept {d.bounds}, fresh {f.bounds}");
    }
}
