using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v1.0.6 mood total worked out once per thought (exact, on). Idea from WOWGAG's Performance Patch ("Skip duplicate mood
/// total calculations"); our own code.
///
/// End-game colony run 2026-12-15 (detail timers): ThoughtHandler.TotalMoodOffset ~1.35 ms per call. In 1.7 (IL) it
/// collects every mood thought (each memory's MoodOffset is evaluated to drop zero ones, then the active situational
/// thoughts), keeps one thought per group (GetDistinctMoodThoughtGroups), and then for every group collects all mood
/// thoughts again (MoodOffset of every memory once more), keeps those that GroupsWith the group, and sums their
/// MoodOffset. So every memory's MoodOffset runs once per group, plus twice.
/// Here the thoughts are collected once, each thought's MoodOffset is evaluated once, and the same group sums are made
/// in the same order with the same float operations (sum, then / count, then * the stacked multiplier total): same
/// value, bit for bit, as long as MoodOffset and GroupsWith give the same answer when asked again in the same call (in
/// the game's own code they read state only; no random numbers). Self-check: now and then the game's own code runs too
/// and must give the same bits. Stands aside if another mod patches the mood total or the methods it is built from.
/// </summary>
public static class MoodTotalFast
{
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    public static readonly Guard Guard = MakeGuard();
    public static bool Aside;
    public static string AsideWhy = "";
    public static long Calls;
    private static bool inCheck;
    private static int depth; // a thought whose MoodOffset asks another pawn's mood total: that one runs the game's code
    private static readonly List<Thought> all = new(); // bugcheck: ok R8 cleared after every use
    private static readonly List<float> offsets = new();
    private static readonly List<Thought> groups = new(); // bugcheck: ok R8 cleared after every use
    private static AccessTools.FieldRef<ThoughtHandler, MemoryThoughtHandler>? memoriesOf;
    private static AccessTools.FieldRef<ThoughtHandler, SituationalThoughtHandler>? situationalOf;

    private static Guard MakeGuard()
    {
        var g = Guard.Add("Mood total: each thought worked out once");
        g.StatusText = () => !S.fastMoodTotal ? "off in settings" : Aside ? "off: " + AsideWhy
            : !g.Active ? "turned itself off: " + g.Tripped : S.selfChecks ? $"on, {g.Checks} self-checks passed, {Calls:N0} totals" : "on (self-checks off)";
        return g;
    }

    public static void Apply(Harmony h)
    {
        var m = AccessTools.Method(typeof(ThoughtHandler), nameof(ThoughtHandler.TotalMoodOffset));
        memoriesOf = AccessTools.FieldRefAccess<ThoughtHandler, MemoryThoughtHandler>("memories");
        situationalOf = AccessTools.FieldRefAccess<ThoughtHandler, SituationalThoughtHandler>("situational");
        h.Patch(m, prefix: new HarmonyMethod(typeof(MoodTotalFast), nameof(Prefix)) { priority = Priority.Last });
        void Check()
        {
            var others = LateChecks.Others(m, AccessTools.Method(typeof(ThoughtHandler), "GetAllMoodThoughts"), AccessTools.Method(typeof(ThoughtHandler), "GetDistinctMoodThoughtGroups"),
                AccessTools.Method(typeof(ThoughtHandler), "MoodOffsetOfGroup"), AccessTools.Method(typeof(ThoughtHandler), "GetMoodThoughts"),
                AccessTools.Method(typeof(SituationalThoughtHandler), nameof(SituationalThoughtHandler.AppendMoodThoughts), new[] { typeof(List<Thought>) }));
            if (others.Count > 0 && !Aside)
            {
                Aside = true; AsideWhy = "another mod patches the mood total (" + string.Join(", ", others) + ")";
                Log.Message("[BigMapPathing] Mood total, each thought once: stands aside, " + AsideWhy);
            }
        }
        LongEventHandler.ExecuteWhenFinished(Check);
        LateChecks.Add("mood total", Check);
    }

    public static bool Prefix(ThoughtHandler __instance, ref float __result, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (inCheck || depth > 0 || !S.fastMoodTotal || Aside || !Guard.Active || !UnityData.IsInMainThread) return true;
        if (memoriesOf!(__instance)?.Memories == null || situationalOf!(__instance) == null) return true; // odd pawn: the game's code (and its own error, if any)
        try
        {
            float v;
            depth++;
            try { v = Total(__instance); }
            finally { depth--; }
            Calls++;
            if (Guard.Due())
            {
                float game;
                inCheck = true;
                try { game = __instance.TotalMoodOffset(); }
                finally { inCheck = false; }
                if (BitConverter.SingleToInt32Bits(game) != BitConverter.SingleToInt32Bits(v))
                {
                    Guard.Trip($"mood total {v:R} vs the game's {game:R} for {__instance.pawn}");
                    __result = game;
                    return false;
                }
            }
            __result = v;
            return false;
        }
        catch (Exception e)
        {
            all.Clear(); offsets.Clear(); groups.Clear();
            Guard.Trip("error: " + e.Message);
            return true;
        }
    }

    private static float Total(ThoughtHandler th)
    {
        // GetAllMoodThoughts: memories with a non-zero MoodOffset, in order, then the active situational thoughts
        all.Clear(); offsets.Clear(); groups.Clear();
        var mems = memoriesOf!(th).Memories;
        for (int i = 0; i < mems.Count; i++)
        {
            Thought m = mems[i];
            float o = m.MoodOffset();
            if (o != 0f) { all.Add(m); offsets.Add(o); }
        }
        int memCount = all.Count;
        situationalOf!(th).AppendMoodThoughts(all);
        for (int i = memCount; i < all.Count; i++) offsets.Add(float.NaN); // situational: worked out when first summed

        // GetDistinctMoodThoughtGroups: from the end, drop a thought when an earlier one groups with it
        groups.AddRange(all);
        for (int i = groups.Count - 1; i >= 0; i--)
            for (int j = 0; j < i; j++)
                if (groups[j].GroupsWith(groups[i])) { groups.RemoveAt(i); break; }

        float total = 0f;
        for (int g = 0; g < groups.Count; g++)
        {
            Thought group = groups[g];
            // MoodOffsetOfGroup: the thoughts that group with it, in order
            float sum = 0f, mult = 1f, tot = 0f;
            int n = 0;
            for (int i = 0; i < all.Count; i++)
            {
                Thought t = all[i];
                if (!t.GroupsWith(group)) continue;
                float o = offsets[i];
                if (float.IsNaN(o)) { o = t.MoodOffset(); offsets[i] = o; }
                sum += o;
                tot += mult;
                mult *= t.def.stackedEffectMultiplier;
                n++;
            }
            total += n == 0 ? 0f : sum / (float)n * tot;
        }
        all.Clear(); offsets.Clear(); groups.Clear();
        return total;
    }
}
