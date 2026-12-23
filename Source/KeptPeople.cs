using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Waylith.Rendering;
using Waylith.UnityCompat;

namespace BigMapPathing;

/// <summary>
/// v1.0.60 (ADR-0099) trim, off by default. People and animals in view are drawn anew about ten times a second instead of in every picture. Drawing
/// one costs 33-52 us per picture, 118-129 in a fight, with everything mods add to it; a crowd of 200 took 10-12.5 of the 20-24 ms per picture that
/// aren't ticks (22 Dec). In the pictures between, the draw calls of the last drawing are handed to the engine again, at the pawn's place in the
/// order and moved by as much as the pawn has moved, so walking stays as smooth as before. What changes on the body itself (arms, weapons, faces, fades)
/// shows up to 100 ms later.
/// Drawn anew at once: when the pawn turns, lies down or gets up, starts or stops aiming, or its look changes (clothes, wounds). Drawn in every picture as
/// always: whoever is selected (aim lines and circles), being hit (the red flash), roped or in an animation; a pawn that isn't on the map itself
/// (carried, flying, in a container), dead bodies (KeptDrawing), and everybody while the markers stand for them.
/// What an effect moves by "the time since the last picture" (auras of mods) keeps its speed: a new drawing gets the time of the pictures left out too.
/// The check sits at the top of the game's method, so every other mod's hook on it runs in every picture and sees that the method ran.
/// The turns are spread by pawn number: at 30 pictures a second a third of them is drawn anew in each picture.
/// </summary>
public static class KeptPeople
{
    private struct Kept { public MeshDrawCommand call; public int from, properties; }
    private sealed class State
    {
        public Kept[] calls = new Kept[16];
        public DrawProperty[] properties = new DrawProperty[16];
        public int count, propertyCount, drawnIn, decidedIn = -1; // the last two are pictures
        public bool keeps, again;
        public Vector3 at, now, silhouette; // where it was drawn, where it is in this picture
        public Rot4 facing; public PawnPosture posture; public bool aiming;
        public float leftOut; // seconds of the pictures it wasn't drawn anew in
    }

    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    private static readonly Dictionary<Pawn, State> states = new(new SamePawn()); // bugcheck: ok R8 Clear, called by GameReset
    private sealed class SamePawn : IEqualityComparer<Pawn> { public bool Equals(Pawn? a, Pawn? b) => ReferenceEquals(a, b); public int GetHashCode(Pawn p) => p.thingIDNumber; }
    private static readonly Dictionary<Type, bool> plain = new(); // bugcheck: ok R1 one entry per class
    private static readonly List<MeshDrawCommand> noted = new();
    private static readonly List<Pawn> old = new(); // bugcheck: ok R8 emptied after each use
    private static AccessTools.FieldRef<PawnRenderer, Vector3> silhouette = null!;
    private static AccessTools.FieldRef<UnityTimeState, float> step = null!; // Time.deltaTime
    private static Pawn? drawing; // the one the game is drawing into our list right now // bugcheck: ok R8 null between drawings
    private static IDisposable? capture;
    private static float stepWas;
    private static int picture = -1, every = 3, cleaned;
    private static float seconds = 0.033f; // per picture, smoothed
    public static long Anew, Again;
    public static readonly Guard Watch = Guard.ForErrors("People drawn anew less often");

    public static string Status => !Watch.Active ? "turned itself off after an error: " + Watch.Tripped : $"in every {every}. picture at the moment; {Anew:N0} drawn anew, {Again:N0} shown again";

    public static void Apply(Harmony h)
    {
        silhouette = AccessTools.FieldRefAccess<PawnRenderer, Vector3>("silhouettePos");
        step = AccessTools.FieldRefAccess<UnityTimeState, float>("<DeltaTime>k__BackingField");
        h.Patch(AccessTools.Method(typeof(Pawn), nameof(Pawn.DynamicDrawPhaseAt)),
            transpiler: new HarmonyMethod(typeof(KeptPeople), nameof(Draw_Transpiler)) { priority = Priority.Last },
            postfix: new HarmonyMethod(typeof(KeptPeople), nameof(Draw_Postfix)) { priority = int.MaxValue }, // what other mods draw before and after the pawn stays in every picture
            finalizer: new HarmonyMethod(typeof(KeptPeople), nameof(Draw_Finalizer)));
        h.Patch(AccessTools.Method(typeof(PawnRenderer), nameof(PawnRenderer.SetAllGraphicsDirty)), postfix: new HarmonyMethod(typeof(KeptPeople), nameof(Look_Postfix)));
        h.Patch(AccessTools.Method(typeof(GlobalTextureAtlasManager), nameof(GlobalTextureAtlasManager.TryMarkPawnFrameSetDirty)), postfix: new HarmonyMethod(typeof(KeptPeople), nameof(Picture_Postfix)));
    }

    public static void Clear() { states.Clear(); noted.Clear(); }

    public static void Look_Postfix(Pawn ___pawn) => Changed(___pawn);
    public static void Picture_Postfix(Pawn pawn) => Changed(pawn);
    private static void Changed(Pawn p) { if (UnityData.IsInMainThread && states.TryGetValue(p, out var s)) s.keeps = false; }

    /// <summary>At the top of the game's method: if (Skip(this, phase, drawLoc)) return;</summary>
    public static IEnumerable<CodeInstruction> Draw_Transpiler(IEnumerable<CodeInstruction> code, ILGenerator il)
    {
        var list = code.ToList();
        var go = il.DefineLabel();
        list[0].labels.Add(go);
        list.InsertRange(0, new[] { new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldarg_1), new CodeInstruction(OpCodes.Ldarg_2),
            new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(KeptPeople), nameof(Skip))), new CodeInstruction(OpCodes.Brfalse, go), new CodeInstruction(OpCodes.Ret) });
        return list;
    }

    /// <summary>True: this step isn't needed, the last drawing is shown. False: the game goes on (and what it draws is kept, while `drawing` is set).</summary>
    public static bool Skip(Pawn pawn, DrawPhase phase, Vector3 drawLoc)
    {
        if (!Watch.Active) return false;
        State? s;
        if (phase == DrawPhase.ParallelPreDraw) return states.TryGetValue(pawn, out s) && s.again && s.decidedIn == Time.frameCount && s.now == drawLoc; // worker threads: only reads
        if (!pawn.Spawned || !UnityData.IsInMainThread) return false;
        try
        {
            if (picture != Time.frameCount) NewPicture();
            if (!states.TryGetValue(pawn, out s)) { if (phase != DrawPhase.Draw) return false; states[pawn] = s = new State(); }
            if (s.decidedIn != picture)
            {
                s.decidedIn = picture; s.now = drawLoc;
                s.again = s.keeps && picture - s.drawnIn < every && (picture + pawn.thingIDNumber) % every != 0 && Unchanged(pawn, s);
            }
            if (s.again && s.now == drawLoc)
            {
                if (phase == DrawPhase.Draw) Show(pawn, s, drawLoc);
                return true;
            }
            if (phase != DrawPhase.Draw || s.again || s.drawnIn == picture) return false; // drawn at a second place too, perhaps with another look: left to the game
            if (every <= 1 || MeshDrawSubmission.IsCapturing || !Plain(pawn.GetType()) || Busy(pawn)) { s.keeps = false; s.leftOut = 0f; return false; } // the kept drawing is no longer the last one
        }
        catch (Exception e) { Watch.Failed(e); return false; }
        noted.Clear();
        ref float dt = ref step(UnityRuntime.Current!.Time);
        stepWas = dt; dt += s.leftOut; s.leftOut = 0f;
        drawing = pawn;
        capture = MeshDrawSubmission.BeginCapture(noted); // the game draws it now, into our list
        return false;
    }

    public static void Draw_Postfix(Pawn __instance, Vector3 drawLoc)
    {
        if (!ReferenceEquals(drawing, __instance)) return;
        bool whole = MeshDrawSubmission.IsCapturing; // else a picture was taken half-way (its small picture, an animation of a mod) and the rest went straight into the frame
        End();
        var s = states[__instance];
        try { Keep(__instance, s, drawLoc, whole); }
        catch (Exception e) { s.keeps = false; Watch.Failed(e); }
        foreach (var c in noted) MeshDrawSubmission.Enqueue(in c);
    }

    public static Exception? Draw_Finalizer(Pawn __instance, Exception? __exception)
    {
        if (__exception != null && ReferenceEquals(drawing, __instance)) // an error half-way: what was drawn shows, as in the game
        {
            End(); states[__instance].keeps = false;
            foreach (var c in noted) MeshDrawSubmission.Enqueue(in c);
        }
        return __exception;
    }

    private static void End() { drawing = null; capture!.Dispose(); capture = null; step(UnityRuntime.Current!.Time) = stepWas; }

    private static void NewPicture()
    {
        picture = Time.frameCount;
        seconds += (Mathf.Clamp(Time.unscaledDeltaTime, 0.001f, 1f) - seconds) * 0.1f;
        float want = S.keepPeopleMs / 1000f / seconds;
        if (Mathf.Abs(want - every) > 0.6f) every = Mathf.Clamp(Mathf.RoundToInt(want), 1, 12);
        if (picture - cleaned < 600 && picture >= cleaned) return;
        cleaned = picture;
        foreach (var kv in states) if (picture - kv.Value.decidedIn > 300) old.Add(kv.Key);
        foreach (var p in old) states.Remove(p);
        old.Clear();
    }

    private static bool Unchanged(Pawn p, State s) => p.Rotation == s.facing && (p.jobs?.posture ?? default) == s.posture && Aiming(p) == s.aiming && !Busy(p);
    private static bool Aiming(Pawn p) => p.stances?.curStance is Stance_Busy { focusTarg.IsValid: true };

    private static bool Busy(Pawn p)
    {
        var r = p.Drawer.renderer;
        return r.HasAnimation || r.flasher.FlashingNowOrRecently || p.roping is { HasAnyRope: true } || Find.Selector.IsSelected(p);
    }

    // a class of its own that draws in its own way (vehicles) is left to it
    private static bool Plain(Type t)
    {
        if (!plain.TryGetValue(t, out bool b))
            plain[t] = b = AccessTools.Method(t, nameof(Pawn.DynamicDrawPhaseAt))?.DeclaringType == typeof(Pawn) && AccessTools.Method(t, "DrawAt")?.DeclaringType == typeof(Pawn);
        return b;
    }

    private static void Keep(Pawn p, State s, Vector3 at, bool whole)
    {
        Anew++;
        s.drawnIn = picture;
        s.keeps = whole;
        s.count = s.propertyCount = 0;
        foreach (var c in noted) if (c.Instancing != null || c.Storage != null) s.keeps = false; // their data lies in the engine's buffers for this picture only
        if (!s.keeps) return;
        if (s.calls.Length < noted.Count) s.calls = new Kept[noted.Count * 3 / 2];
        foreach (var c in noted)
        {
            var properties = MeshDrawSubmission.ActiveArena.GetProperties(c.PropertyRange);
            if (s.properties.Length < s.propertyCount + properties.Length) Array.Resize(ref s.properties, (s.propertyCount + properties.Length) * 2);
            properties.CopyTo(s.properties.AsSpan(s.propertyCount));
            s.calls[s.count++] = new Kept { call = c, from = s.propertyCount, properties = properties.Length };
            s.propertyCount += properties.Length;
        }
        s.at = at; s.facing = p.Rotation; s.posture = p.jobs?.posture ?? default; s.aiming = Aiming(p); s.silhouette = silhouette(p.Drawer.renderer);
    }

    private static void Show(Pawn p, State s, Vector3 at)
    {
        Again++;
        s.leftOut += Time.deltaTime;
        var by = at - s.at;
        var arena = MeshDrawSubmission.ActiveArena;
        for (int i = 0; i < s.count; i++)
        {
            ref var k = ref s.calls[i];
            var c = k.call;
            var m = c.Matrix;
            m.M14 += by.x; m.M24 += by.y; m.M34 += by.z;
            MeshDrawSubmission.Enqueue(new MeshDrawCommand(c.Mesh, c.Material, arena.Copy(s.properties.AsSpan(k.from, k.properties)), m, c.SubmeshIndex, c.PassId, null, c.RenderQueueOverride, c.Layer, null));
        }
        silhouette(p.Drawer.renderer) = s.silhouette + by; // the outline shown when zoomed out
    }
}
