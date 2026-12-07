using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.26 faster outfit picks for newly generated pawns.
///
/// PawnApparelGenerator.GenerateWorkingPossibleApparelSetFor builds an outfit one item at a time. Each
/// pick runs usableApparel.Where(CanUseStuff).TryRandomElementByWeight(Commonality): for every apparel x
/// material pair it re-checks the material, recomputes the commonality (two "derp" checks with list
/// lookups) and draws one random number per pair (reservoir sampling). With big apparel/material mod
/// lists that is ~15 ms per visitor or raider (measured 2026-12-02).
///
/// Here only that pick (the second weighted pick in the method; the required-apparel picks stay vanilla)
/// is replaced: weights (0 when the pawn can't use the material) are computed once per outfit attempt and
/// kept in step with vanilla's list as it shrinks; a pick is one sum and one random number. Every
/// item keeps exactly the same chance; only the random sequence after it differs from vanilla.
/// </summary>
public static class ApparelFast
{
    public static long Picks, Builds;
    private static Func<Pawn, ThingStuffPair, bool>? canUseStuff;
    private static FieldInfo? usableField; // read lazily: touching it at startup runs PawnApparelGenerator's static constructor before defs exist
    private static List<ThingStuffPair>? usable;
    [ThreadStatic] private static Pawn? pawn;
    [ThreadStatic] private static bool built;
    private static readonly List<ThingStuffPair> pairs = new();
    private static readonly List<float> weights = new();

    public static void Apply(Harmony h)
    {
        canUseStuff = AccessTools.MethodDelegate<Func<Pawn, ThingStuffPair, bool>>(AccessTools.Method(typeof(PawnApparelGenerator), "CanUseStuff"));
        usableField = AccessTools.Field(typeof(PawnApparelGenerator), "usableApparel");
        var m = AccessTools.Method(typeof(PawnApparelGenerator), "GenerateWorkingPossibleApparelSetFor");
        h.Patch(m, prefix: new HarmonyMethod(typeof(ApparelFast), nameof(Prefix)),
            transpiler: new HarmonyMethod(typeof(ApparelFast), nameof(Transpiler)));
    }

    public static void Prefix(Pawn pawn)
    {
        ApparelFast.pawn = pawn;
        built = false;
    }

    // Replace the last call to GenCollection.TryRandomElementByWeight<ThingStuffPair> (the main pick loop).
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        var list = instructions.ToList();
        int last = -1;
        for (int i = 0; i < list.Count; i++)
        {
            if ((list[i].opcode == OpCodes.Call || list[i].opcode == OpCodes.Callvirt) && list[i].operand is MethodInfo mi
                && mi.Name == "TryRandomElementByWeight" && mi.IsGenericMethod && mi.GetGenericArguments()[0] == typeof(ThingStuffPair))
                last = i;
        }
        if (last < 0) throw new Exception("pick call not found");
        list[last] = new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(ApparelFast), nameof(Pick))) { labels = list[last].labels, blocks = list[last].blocks };
        return list;
    }

    private static bool Same(in ThingStuffPair a, in ThingStuffPair b) =>
        a.thing == b.thing && a.stuff == b.stuff && a.commonalityMultiplier == b.commonalityMultiplier;

    // Same signature as GenCollection.TryRandomElementByWeight<ThingStuffPair>.
    public static bool Pick(IEnumerable<ThingStuffPair> source, Func<ThingStuffPair, float> weightSelector, out ThingStuffPair result)
    {
        if (BigMapPathingMod.Settings.fastApparelPicks && pawn != null && usableField != null) usable = usableField.GetValue(null) as List<ThingStuffPair>;
        if (!BigMapPathingMod.Settings.fastApparelPicks || pawn == null || usable == null || canUseStuff == null || !UnityData.IsInMainThread)
            return source.TryRandomElementByWeight(weightSelector, out result);

        if (!built)
        {
            // Once per outfit attempt: weight of every usable pair for this pawn.
            pairs.Clear(); weights.Clear();
            for (int i = 0; i < usable.Count; i++)
            {
                var p = usable[i];
                float w = canUseStuff(pawn, p) ? p.Commonality : 0f;
                pairs.Add(p);
                weights.Add(w > 0f ? w : 0f);
            }
            built = true;
            Builds++;
        }
        else
        {
            // Vanilla only removes from its list between picks (same order), so follow it along.
            int k = 0, n = 0;
            for (int i = 0; i < usable.Count; i++)
            {
                var p = usable[i];
                while (k < pairs.Count && !Same(pairs[k], p)) k++;
                if (k >= pairs.Count)
                {
                    // Out of step (another mod changed the list): rebuild from scratch.
                    built = false;
                    return Pick(source, weightSelector, out result);
                }
                pairs[n] = pairs[k]; weights[n] = weights[k]; n++; k++;
            }
            pairs.RemoveRange(n, pairs.Count - n);
            weights.RemoveRange(n, weights.Count - n);
        }

        Picks++;
        int idx = PickIndex(weights, Rand.Value);
        if (idx < 0) { result = default; return false; }
        result = pairs[idx];
        return true;
    }

    /// <summary>Index chosen with probability weight/total for a uniform roll in [0,1); -1 if all zero.</summary>
    public static int PickIndex(List<float> w, float roll)
    {
        double total = 0;
        for (int i = 0; i < w.Count; i++) total += w[i];
        if (total <= 0) return -1;
        double target = roll * total, cum = 0;
        int lastPositive = -1;
        for (int i = 0; i < w.Count; i++)
        {
            if (w[i] <= 0f) continue;
            lastPositive = i;
            cum += w[i];
            if (target < cum) return i;
        }
        return lastPositive; // rounding guard
    }
}
