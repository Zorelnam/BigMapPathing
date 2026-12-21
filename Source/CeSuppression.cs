using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using CombatExtended;
using CEClosest = CombatExtended.Utilities.GenClosest;
using HarmonyLib;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.97 Combat Extended's "bullet passes by → suppress the pawns near its path" without the throwaway set (idea from
/// the CE Performance Patch's "ray-cast suppression", our own code; ADR-0034).
///
/// For every flying bullet, every tick, CE takes the pawns within 3 cells of the bit of path it just flew, minus the
/// pawns within 3 cells of where it started this step, and suppresses each. It does that with LINQ's Except, which
/// builds a brand-new set object (and its inner arrays) on each call. Here one set is kept and reused: it's filled
/// with the same "near the start" pawns from CE's own lookup, then CE's own "near the path" lookup is walked in the
/// same order and each pawn not yet in the set is suppressed, which is exactly what Except does. Same pawns, same order,
/// CE's own suppression code. Self-checked against CE's Except. Only runs when CE's method still looks the way it was
/// checked against (same calls, same 3-cell radius); stands aside if another mod patches it.
/// </summary>
public static class CeSuppression
{
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    public static readonly Guard Guard = MakeGuard();
    public static bool Aside;
    public static string AsideBy = "";
    public static long Calls;

    private static Action<ProjectileCE, Pawn, float>? apply;
    private static float radius = 3f;
    private static readonly HashSet<Thing> near = new(); // bugcheck: ok R8 emptied after every call (finally)
    private static readonly List<Thing> mine = new(); // bugcheck: ok R8 emptied after every call (finally)
    private static bool busy;

    private static Guard MakeGuard()
    {
        var g = Guard.Add("CE: suppression along a bullet's path without a new set each time");
        g.StatusText = () => !S.ceRayCastSuppression ? "off in settings" : Aside ? "off: " + AsideBy
            : !g.Active ? "turned itself off: " + g.Tripped : S.selfChecks ? $"on, {g.Checks} self-checks passed" : "on (self-checks off)";
        return g;
    }

    public static string Status => Guard.StatusText!() + $", {Calls:N0} bullet steps";

    public static void Apply(Harmony h)
    {
        var m = AccessTools.Method(typeof(ProjectileCE), "RayCastSuppression");
        var ap = AccessTools.Method(typeof(ProjectileCE), "ApplySuppression", new[] { typeof(Pawn), typeof(float) });
        string? why = m == null || ap == null ? "CE code not found" : Recognise(m);
        if (why != null)
        {
            Aside = true; AsideBy = why;
            Log.Message("[BigMapPathing] CE suppression speed-up stands aside: " + why);
            return;
        }
        apply = AccessTools.MethodDelegate<Action<ProjectileCE, Pawn, float>>(ap);
        var others = LateChecks.Others(m);
        if (others.Count > 0)
        {
            Aside = true; AsideBy = "another mod patches it (" + string.Join(", ", others) + ")";
            Log.Message("[BigMapPathing] CE suppression speed-up stands aside: patched by " + string.Join(", ", others));
            return;
        }
        CeCompat.Prepare(typeof(CeSuppression), nameof(Prefix));
        h.Patch(m, prefix: new HarmonyMethod(typeof(CeSuppression), nameof(Prefix)) { priority = Priority.First - 1 });
        LateChecks.Add("CE suppression along a bullet's path", () =>
        {
            if (Aside) return;
            var late = LateChecks.Others(m);
            if (late.Count == 0) return;
            Aside = true; AsideBy = "another mod patches it (" + string.Join(", ", late) + ")";
            Log.Message("[BigMapPathing] CE suppression speed-up stands aside (seen at game start): patched by " + string.Join(", ", late));
        });
    }

    /// <summary>CE's method must make exactly the calls we replicate, with one radius for both lookups.</summary>
    private static string? Recognise(MethodInfo m)
    {
        try
        {
            var ins = PatchProcessor.GetOriginalInstructions(m);
            var calls = ins.Where(i => i.operand is MethodInfo).Select(i => ((MethodInfo)i.operand).Name).ToList();
            var expected = new[] { "op_Equality", "get_Map", "PawnsNearSegment", "PawnsInRange", "Except", "GetEnumerator", "get_Current", "ApplySuppression", "MoveNext", "Dispose" };
            if (!calls.SequenceEqual(expected)) return "CE's code differs from the version this was checked against (calls: " + string.Join(", ", calls) + ")";
            var near = ins.Where(i => i.operand is MethodInfo mi && mi.Name == "PawnsNearSegment").Select(i => (MethodInfo)i.operand).First();
            var inRange = ins.Where(i => i.operand is MethodInfo mi && mi.Name == "PawnsInRange").Select(i => (MethodInfo)i.operand).First();
            if (near.DeclaringType != typeof(CEClosest) || inRange.DeclaringType != typeof(CEClosest) || inRange.GetParameters().Length != 3)
                return "CE's lookups differ from the version this was checked against";
            // v1.0.27 (audit D23): our copy passes (radius, behind: false, infront: true); CE must too
            var np = near.GetParameters();
            if (np.Length != 6 || np[3].ParameterType != typeof(float) || np[4].ParameterType != typeof(bool) || np[5].ParameterType != typeof(bool))
                return "CE's segment lookup has other parameters";
            int nAt = ins.FindIndex(i => i.operand is MethodInfo mi && mi.Name == "PawnsNearSegment");
            if (nAt < 2 || ins[nAt - 2].opcode != OpCodes.Ldc_I4_0 || ins[nAt - 1].opcode != OpCodes.Ldc_I4_1)
                return "CE's segment lookup flags differ from the version this was checked against";
            // the float pushed last before each lookup is its radius; the one before ApplySuppression its multiplier
            float? Before(string name)
            {
                int at = ins.FindIndex(i => i.operand is MethodInfo mi && mi.Name == name);
                for (int k = at - 1; k >= 0 && k >= at - 4; k--) if (ins[k].opcode == OpCodes.Ldc_R4) return (float)ins[k].operand;
                return null;
            }
            float? r1 = Before("PawnsNearSegment"), r2 = Before("PawnsInRange"), mult = Before("ApplySuppression");
            if (r1 == null || r1 != r2 || mult != 1f) return "CE's suppression radius or strength differs from the version this was checked against";
            radius = r1.Value;
            return null;
        }
        catch (Exception e) { return "couldn't read CE's code: " + e.Message; }
    }

    private static bool Ready => S.ceRayCastSuppression && !Aside && Guard.Active && !busy && UnityData.IsInMainThread;

    // CE: if (muzzle == destination) return; props = def.projectile as ProjectilePropertiesCE;
    //     if (props.suppressionFactor <= 0f || props.airborneSuppressionFactor <= 0f) return; map ??= Map;
    //     foreach (Pawn p in muzzle.PawnsNearSegment(destination, map, R, false, true).Except(muzzle.PawnsInRange(map, R))) ApplySuppression(p);
    public static bool Prefix(ProjectileCE __instance, IntVec3 muzzle, IntVec3 destination, Map map, bool __runOriginal)
    {
        if (!__runOriginal || !Ready) return true;
        if (muzzle == destination) return false;
        if (__instance.def.projectile is not ProjectilePropertiesCE props) return true; // CE would throw; let it
        if (props.suppressionFactor <= 0f || !(props.airborneSuppressionFactor > 0f)) return false;
        map ??= __instance.Map;
        Calls++;
        busy = true;
        bool applied = false;
        try
        {
            near.Clear(); // bugcheck: ok R6 re-entry is refused by 'busy' (Ready)
            foreach (var p in CEClosest.PawnsInRange(muzzle, map, radius)) near.Add(p);
            if (Guard.Due())
            {
                mine.Clear();
                foreach (var t in CEClosest.PawnsNearSegment(muzzle, destination, map, radius, false, true))
                    if (near.Add(t)) mine.Add(t);
                List<Thing> ce = CEClosest.PawnsNearSegment(muzzle, destination, map, radius, false, true).Except<Thing>(CEClosest.PawnsInRange(muzzle, map, radius)).ToList();
                if (!ce.SequenceEqual(mine))
                    Guard.Trip($"pawns to suppress: ours [{string.Join(", ", mine.Select(t => t?.LabelShort ?? "null"))}], CE [{string.Join(", ", ce.Select(t => t?.LabelShort ?? "null"))}]");
                foreach (var t in ce) { applied = true; apply!(__instance, (Pawn)t, 1f); }
                return false;
            }
            foreach (var t in CEClosest.PawnsNearSegment(muzzle, destination, map, radius, false, true))
                if (near.Add(t)) { applied = true; apply!(__instance, (Pawn)t, 1f); }
            return false;
        }
        catch (Exception e)
        {
            // v1.0.27 (audit D8): turn off once; CE's own pass only if nothing was applied yet (else pawns would get it twice)
            Guard.Trip("error: " + e.Message);
            return !applied;
        }
        finally { busy = false; near.Clear(); mine.Clear(); }
    }
}
