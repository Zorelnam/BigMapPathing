using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using CombatExtended;
using HarmonyLib;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.97 Combat Extended's cover and light lookups without the whole-map wipe (idea from the CE Performance Patch's
/// "light grid stamp", our own code; ADR-0034).
///
/// CE remembers, per map cell, the highest cover and the ground light it looked up this tick (two float arrays with one
/// entry per cell, 1,000,000 each on 1000×1000). The first lookup of each new tick wipes the whole array back to "not
/// looked up yet" (-1): 4 MB written per array, every tick with a flying bullet, a shot being aimed or a raider
/// choosing a target. Usually only a few hundred cells were looked up since the last wipe.
///
/// Here the cells looked up since the last wipe are written down, and a new tick puts back only those to -1. Every
/// other cell is already -1, so the array is exactly what CE's wipe would have left; CE's own code then runs
/// unchanged on it (we don't recompute anything). Before the first wipe we handle, CE's full wipe is done once, so
/// cells filled while we weren't watching are covered. Self-check: now and then, after putting the cells back, the
/// whole array is checked to be all -1; if not, the full wipe is done and the speed-up turns itself off.
/// Stands aside if another mod patches either lookup (the CE Performance Patch does the same job).
/// </summary>
public static class CeLighting
{
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    public static readonly Guard Guard = MakeGuard();
    public static bool Aside;
    public static string AsideBy = "";
    public static long WipesAvoided, CellsReset;

    private static AccessTools.FieldRef<LightingTracker, float[]>? coverCache, glowCache;
    private static AccessTools.FieldRef<LightingTracker, int>? coverTick, glowTick;

    /// <summary>One per array: the cells written since the last wipe, and whether the invariant "every other cell is
    /// -1" holds (primed) under the current epoch.</summary>
    private sealed class Track
    {
        public readonly List<int> Touched = new();
        public bool Primed;
        public int Epoch;
    }
    private sealed class State { public readonly Track Cover = new(), Glow = new(); }
    private static readonly ConditionalWeakTable<LightingTracker, State> states = new();

    // Bumped whenever we may have missed a write (we were off, or a call came from another thread): every array is
    // then wiped in full once more before we take over again.
    private static int epoch;
    private static bool wasReady;

    private static Guard MakeGuard()
    {
        var g = Guard.Add("CE: cover and light lookups without the whole-map wipe");
        g.StatusText = () => !S.ceLightingStamp ? "off in settings" : Aside ? "off: another mod patches it (" + AsideBy + ")"
            : !g.Active ? "turned itself off: " + g.Tripped : S.selfChecks ? $"on, {g.Checks} self-checks passed" : "on (self-checks off)";
        return g;
    }

    public static string Status => Guard.StatusText!() + $", {WipesAvoided:N0} whole-map wipes avoided ({CellsReset:N0} cells put back instead)";

    public static void Apply(Harmony h)
    {
        var t = typeof(LightingTracker);
        var cover = AccessTools.Method(t, "HighestCoverAt");
        var glow = AccessTools.Method(t, "GameGlowAt");
        if (cover == null || glow == null || AccessTools.Field(t, "coverGridCache") == null || AccessTools.Field(t, "glowGridCache") == null
            || AccessTools.Field(t, "lastCoverTick") == null || AccessTools.Field(t, "lastGlowTick") == null)
        {
            Aside = true; AsideBy = "CE code not found";
            Log.Message("[BigMapPathing] CE cover/light lookups speed-up stands aside: CE code not found");
            return;
        }
        string? why = Recognise(t, cover, glow);
        if (why != null)
        {
            Aside = true; AsideBy = why;
            Log.Message("[BigMapPathing] CE cover/light lookups speed-up stands aside: " + why);
            return;
        }
        coverCache = AccessTools.FieldRefAccess<LightingTracker, float[]>("coverGridCache");
        glowCache = AccessTools.FieldRefAccess<LightingTracker, float[]>("glowGridCache");
        coverTick = AccessTools.FieldRefAccess<LightingTracker, int>("lastCoverTick");
        glowTick = AccessTools.FieldRefAccess<LightingTracker, int>("lastGlowTick");
        var others = LateChecks.Others(cover, glow);
        if (others.Count > 0)
        {
            Aside = true; AsideBy = string.Join(", ", others);
            Log.Message("[BigMapPathing] CE cover/light lookups speed-up stands aside: patched by " + AsideBy);
            return;
        }
        CeCompat.Prepare(typeof(CeLighting), nameof(Cover_Prefix), nameof(Glow_Prefix), nameof(Before));
        h.Patch(cover, prefix: new HarmonyMethod(typeof(CeLighting), nameof(Cover_Prefix)) { priority = Priority.First - 1 });
        h.Patch(glow, prefix: new HarmonyMethod(typeof(CeLighting), nameof(Glow_Prefix)) { priority = Priority.First - 1 });
        LateChecks.Add("CE cover/light lookups", () =>
        {
            if (Aside) return;
            var late = LateChecks.Others(cover, glow);
            if (late.Count == 0) return;
            Aside = true; AsideBy = string.Join(", ", late);
            Interlocked.Increment(ref epoch);
            Log.Message("[BigMapPathing] CE cover/light lookups speed-up stands aside (seen at game start): patched by " + AsideBy);
        });
    }

    /// <summary>The arrays and tick fields must be touched only by the constructor and the two lookups, and each lookup
    /// must wipe with -1 (what we put back).</summary>
    private static string? Recognise(System.Type t, System.Reflection.MethodInfo cover, System.Reflection.MethodInfo glow)
    {
        try
        {
            var fields = new[] { "coverGridCache", "glowGridCache", "lastCoverTick", "lastGlowTick" }.Select(n => AccessTools.Field(t, n)).ToList();
            foreach (var m in t.GetMethods(AccessTools.allDeclared).Where(m => !m.IsAbstract && m != cover && m != glow))
            {
                var body = m.GetMethodBody();
                if (body == null) continue;
                if (PatchProcessor.GetOriginalInstructions(m).Any(i => i.operand is System.Reflection.FieldInfo f && fields.Contains(f)))
                    return "CE's " + m.Name + " also uses the lookup caches (not the version this was checked against)";
            }
            foreach (var m in new[] { cover, glow })
            {
                var ins = PatchProcessor.GetOriginalInstructions(m);
                bool fill = ins.Any(i => i.operand is System.Reflection.MethodInfo mi && mi.Name == "Fill" && mi.DeclaringType == typeof(Array));
                bool minus1 = ins.Any(i => i.opcode == System.Reflection.Emit.OpCodes.Ldc_R4 && (float)i.operand == -1f);
                if (!fill || !minus1) return "CE's " + m.Name + " differs from the version this was checked against";
                // v1.0.27 (audit D9): CE must key the cache by the clock we write (TicksAbs); another clock would wipe on every lookup
                bool abs = ins.Any(i => i.operand is System.Reflection.MethodInfo mi && mi.Name == "get_TicksAbs");
                bool other = ins.Any(i => i.operand is System.Reflection.MethodInfo mi && mi.Name == "get_TicksGame");
                if (!abs || other) return "CE's " + m.Name + " keys its cache by another clock";
            }
            return null;
        }
        catch (Exception e) { return "couldn't read CE's code: " + e.Message; }
    }

    private static bool Ready => S.ceLightingStamp && !Aside && Guard.Active;

    public static void Cover_Prefix(LightingTracker __instance, IntVec3 position, bool __runOriginal)
    {
        if (!__runOriginal) return;
        Before(__instance, position, true);
    }

    public static void Glow_Prefix(LightingTracker __instance, IntVec3 source, bool __runOriginal)
    {
        if (!__runOriginal) return;
        Before(__instance, source, false);
    }

    /// <summary>Runs before CE's lookup. Does CE's "new tick → wipe" step our way (CE then sees the tick unchanged and
    /// skips its wipe), and writes down the cell if CE is about to fill it.</summary>
    private static void Before(LightingTracker tracker, IntVec3 cell, bool isCover)
    {
        if (!Ready) { wasReady = false; return; }
        if (!UnityData.IsInMainThread) { Interlocked.Increment(ref epoch); return; }
        try
        {
            if (!wasReady) { wasReady = true; Interlocked.Increment(ref epoch); }
            var st = states.GetValue(tracker, _ => new State());
            var tr = isCover ? st.Cover : st.Glow;
            float[] cache = isCover ? coverCache!(tracker) : glowCache!(tracker);
            ref int last = ref isCover ? ref coverTick!(tracker) : ref glowTick!(tracker);
            int now = Find.TickManager.TicksAbs;
            int ep = Volatile.Read(ref epoch);
            if (tr.Epoch != ep) { tr.Epoch = ep; tr.Primed = false; tr.Touched.Clear(); }
            if (now != last)
            {
                if (tr.Primed)
                {
                    var list = tr.Touched;
                    for (int i = 0; i < list.Count; i++) cache[list[i]] = -1f;
                    CellsReset += list.Count;
                    list.Clear();
                    WipesAvoided++;
                    if (Guard.Due())
                    {
                        for (int i = 0; i < cache.Length; i++)
                            if (cache[i] != -1f)
                            {
                                Guard.Trip($"{(isCover ? "cover" : "light")} cell {i} still held {cache[i]} after the new-tick reset");
                                Array.Fill(cache, -1f);
                                break;
                            }
                    }
                }
                else
                {
                    Array.Fill(cache, -1f); // CE's own wipe, once, so cells filled while we weren't watching are covered
                    tr.Touched.Clear();
                    tr.Primed = true;
                }
                last = now; // CE now sees "same tick" and doesn't wipe again
            }
            int idx = tracker.map.cellIndices.CellToIndex(cell);
            if ((uint)idx < (uint)cache.Length && cache[idx] == -1f) tr.Touched.Add(idx);
        }
        catch (Exception e)
        {
            Interlocked.Increment(ref epoch);
            Guard.Trip("error: " + e.Message);
            // we may have stopped half-way through a reset: make CE do its own full wipe on this lookup
            try { if (isCover) coverTick!(tracker) = int.MinValue; else glowTick!(tracker) = int.MinValue; } catch { }
        }
    }
}
