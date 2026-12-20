using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace BigMapPathing;

/// <summary>
/// v1.0.5 stack merging: "is there anything to merge with?" answered from the game's own list of partial stacks
/// (exact, on). Idea seen in Nana's Performance, Portable Performance and WOWGAG's Performance Patch; our own code.
///
/// End-game colony run 2026-12-15: HaulMerge was the most expensive work search (1.4 ms per scan, 99% found nothing).
/// WorkGiver_Merge.JobOnThing(pawn, t) walks every thing held by t's storage (all its cells) and asks each
/// CanStackWith(t) and more. A thing it can merge into must (1.7 IL): be another thing, CanStackWith(t) (same def and
/// stuff in every game override: Thing, ThingWithComps, MinifiedThing; Book never), have stackCount below its limit, not
/// be forbidden to the pawn's faction, and sit in the same storage. ListerMergeables keeps every unforbidden (player)
/// thing in storage whose stackCount isn't its limit, so for a player pawn every possible target is in that list. When
/// the list has no other thing of t's def and stuff in t's storage, the walk can't find one: the method gives the same
/// "no merge target" result without it. Otherwise the game's walk runs unchanged (same target, same job).
/// The list is counted once per tick (and again whenever it changes). Self-check: now and then the walk runs anyway and
/// must find nothing. Stands aside if another mod patches the merge check, CanStackWith or the partial-stack list.
/// v1.0.6: a mod class with its own CanStackWith (9 in the player's list: fridges, conveyors, nuclear fuel...) no longer
/// makes the whole speed-up stand aside: a storage holding a partial stack of such a class, or a stack of such a class
/// looking for a target, is left to the game's walk.
/// v1.0.8: those rules are read (their IL) and recognised by shape, never by mod: "never stacks" (returns false: such a
/// thing is no merge target at all), "the base rule and more" (calls a known CanStackWith first and returns false when
/// it does: same def and stuff still required), "same def first" (returns false unless both things have the same def:
/// counted by def alone, stuff ignored). Only a rule of another shape still sends its storage to the game's walk.
/// </summary>
public static class MergeFast
{
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    public static readonly Guard Guard = MakeGuard();
    public static bool Aside;
    public static string AsideWhy = "";
    public static long Asked, Skipped, Listed, Dropped;
    private static int fullEvery;
    private static Thing? pendingCheck; // bugcheck: ok R8 set and cleared within one JobOnThing call (also in GameReset)

    private static Guard MakeGuard()
    {
        var g = Guard.Add("Stack merging: partial-stack list first");
        g.StatusText = () => !S.fastMerge ? "off in settings" : Aside ? "off: " + AsideWhy
            : !g.Active ? "turned itself off: " + g.Tripped : (S.selfChecks ? $"on, {g.Checks} self-checks passed, {Skipped:N0} of {Asked:N0} storage walks skipped, {Dropped:N0} of {Listed:N0} listed things left out of work searches" : "on (self-checks off)") + (RulesNote.Length > 0 ? "; " + RulesNote : "");
        return g;
    }

    private sealed class Counts
    {
        public int tick = -1, version = -1, groupEpoch = -1;
        public List<Thing>? list;
        public readonly Dictionary<(ThingDef, ThingDef?, ISlotGroup), int> byKey = new();
        public readonly HashSet<Thing> members = new();
        public readonly HashSet<ISlotGroup> custom = new(); // storages holding a partial stack whose class has its own stacking rule
        public List<Thing>? filtered; // the work search's list without things that have nowhere to merge (v1.0.9)
    }
    private static readonly HashSet<Type> customTypes = new(); // bugcheck: ok R1 types only, filled once at startup
    private enum Rule { Base, Never, Restricts, SameDef, Unknown }
    private static readonly Dictionary<Type, Rule> rules = new(); // bugcheck: ok R1 types only, filled once at startup
    public static string RulesNote = "";
    private static readonly ConditionalWeakTable<ListerMergeables, Counts> counts = new();
    private static AccessTools.FieldRef<ListerMergeables, List<Thing>>? listOf;
    private static AccessTools.FieldRef<List<Thing>, int>? versionOf;
    private static MethodBase? target;

    public static void Apply(Harmony h)
    {
        target = AccessTools.Method(typeof(WorkGiver_Merge), nameof(WorkGiver_Merge.JobOnThing));
        listOf = AccessTools.FieldRefAccess<ListerMergeables, List<Thing>>("mergeables");
        versionOf = AccessTools.FieldRefAccess<List<Thing>, int>("_version");
        if (target == null) { Aside = true; AsideWhy = "the game's code looks different"; return; }
        h.Patch(target, transpiler: new HarmonyMethod(typeof(MergeFast), nameof(Transpiler)),
            postfix: new HarmonyMethod(typeof(MergeFast), nameof(Postfix)) { priority = Priority.Last });
        var potential = AccessTools.Method(typeof(WorkGiver_Merge), nameof(WorkGiver_Merge.PotentialWorkThingsGlobal));
        if (potential != null) h.Patch(potential, postfix: new HarmonyMethod(typeof(MergeFast), nameof(Potential_Postfix)) { priority = Priority.Last });
        // v1.0.25 (audit C2-10): a thing's storage group can change without the mergeable list changing (a zone grown or
        // merged, shelves linked or unlinked); the counts are keyed by group, so these force a recount
        var regroup = new HarmonyMethod(typeof(MergeFast), nameof(Regroup));
        foreach (var m in new MethodBase?[] { AccessTools.Method(typeof(ListerMergeables), nameof(ListerMergeables.Notify_SlotGroupChanged)),
                     AccessTools.Method(typeof(StorageGroup), nameof(StorageGroup.InitFrom)), AccessTools.Method(typeof(StorageGroup), nameof(StorageGroup.RemoveMember)),
                     AccessTools.Method(typeof(Zone), nameof(Zone.AddCell)), AccessTools.Method(typeof(Zone), nameof(Zone.RemoveCell)) })
            if (m != null) h.Patch(m, postfix: regroup);
        LongEventHandler.ExecuteWhenFinished(CheckOthers);
        LateChecks.Add("stack merging", CheckOthers);
    }

    private static void CheckOthers()
    {
        var methods = new List<MethodBase?> { target, AccessTools.Method(typeof(ListerMergeables), "ShouldBeMergeable"), AccessTools.Method(typeof(ListerMergeables), "Check") }; // a mod changing the work list is fine: only the game's own list is filtered
        var why = new List<string>();
        foreach (var t in new[] { typeof(Thing) }.Concat(GenTypes.AllSubclasses(typeof(Thing))))
        {
            var m = t.GetMethod(nameof(Thing.CanStackWith), BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
            if (m == null) continue;
            methods.Add(m);
            if (t.Assembly != typeof(Thing).Assembly) customTypes.Add(t);
        }
        rules.Clear();
        var counts = new Dictionary<Rule, int>();
        foreach (var ct in customTypes) { var r = RuleOf(ct); counts.TryGetValue(r, out int n); counts[r] = n + 1; }
        RulesNote = customTypes.Count == 0 ? "" : $"{customTypes.Count} mod stacking rules read: " + string.Join(", ", counts.Select(kv => $"{kv.Value} {Describe(kv.Key)}"));
        var others = LateChecks.Others(methods.ToArray());
        if (others.Count > 0) why.Add("patched by " + string.Join(", ", others));
        if (why.Count > 0 && !Aside)
        {
            Aside = true; AsideWhy = string.Join("; ", why);
            Log.Message("[BigMapPathing] Stack merging, partial-stack list first: stands aside, " + AsideWhy);
        }
    }

    // Before `ldloc.0; callvirt ISlotGroup.get_HeldThings` (the walk): if (!AnyTarget(t, group, pawn)) goto "NoMergeTarget".
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator il)
    {
        var list = instructions.ToList();
        var held = AccessTools.PropertyGetter(typeof(ISlotGroup), nameof(ISlotGroup.HeldThings));
        int k = list.FindIndex(c => c.Calls(held));
        int fail = list.FindIndex(c => c.opcode == OpCodes.Ldstr && c.operand as string == "NoMergeTarget");
        if (k < 1 || fail < 0 || list.FindLastIndex(c => c.Calls(held)) != k || !list[k - 1].IsLdloc())
        {
            // v1.0.25 (audit C2-2): never throw here. Harmony runs every transpiler again whenever any mod patches
            // this method, and a throw would make that other mod's patch fail. Stand aside, leave the code as it is.
            if (!Aside) { Aside = true; AsideWhy = "the merge check looks different (changed by the game or another mod)"; Log.Message("[BigMapPathing] Stack merging, partial-stack list first: stands aside, " + AsideWhy); }
            return list;
        }
        var failLabel = il.DefineLabel();
        list[fail].labels.Add(failLabel);
        var first = new CodeInstruction(OpCodes.Ldarg_2);
        first.MoveLabelsFrom(list[k - 1]);
        first.MoveBlocksFrom(list[k - 1]);
        list.InsertRange(k - 1, new[]
        {
            first,
            list[k - 1].Clone(),
            new CodeInstruction(OpCodes.Ldarg_1),
            new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(MergeFast), nameof(AnyTarget))),
            new CodeInstruction(OpCodes.Brfalse, failLabel),
        });
        return list;
    }

    private static int groupEpoch;
    public static void Regroup() => groupEpoch++;

    private static ISlotGroup? GroupOf(Thing x)
    {
        ISlotGroup? g = x.GetSlotGroup();
        return g == null ? null : g.StorageGroup ?? g;
    }

    // The per-tick partial-stack counts of one map's mergeable list (rebuilt when the tick or the list changes).
    private static Counts? CountsFor(ListerMergeables lister)
    {
        var list = listOf!(lister);
        if (list == null) return null;
        var c = counts.GetOrCreateValue(lister);
        int tick = Find.TickManager.TicksGame, ver = versionOf!(list);
        if (c.tick != tick || c.version != ver || c.groupEpoch != groupEpoch || !ReferenceEquals(c.list, list))
        {
            c.byKey.Clear(); c.members.Clear(); c.custom.Clear(); c.filtered = null;
            c.tick = tick; c.version = ver; c.groupEpoch = groupEpoch; c.list = list;
            for (int i = 0; i < list.Count; i++)
            {
                var x = list[i];
                if (x == null || x.def == null) continue;
                var g = GroupOf(x);
                if (g == null) continue;
                var rule = customTypes.Count > 0 ? RuleOf(x.GetType()) : Rule.Base;
                if (rule == Rule.Never) continue; // never a merge target
                if (rule == Rule.Unknown) c.custom.Add(g);
                var key = (x.def, rule == Rule.SameDef ? null : x.Stuff, g);
                c.byKey.TryGetValue(key, out int n);
                c.byKey[key] = n + 1;
                c.members.Add(x);
            }
        }
        return c;
    }

    // True unless the counts prove no thing t could merge into exists in its storage group.
    private static bool HasCandidate(Counts c, Thing t, ISlotGroup group)
    {
        var trule = customTypes.Count > 0 ? RuleOf(t.GetType()) : Rule.Base;
        if (c.custom.Contains(group) || trule == Rule.Unknown) return true; // a mod's stacking rule we can't read: the game's walk
        // same def means same thing class, so candidates for t follow t's class rule
        c.byKey.TryGetValue((t.def, trule == Rule.SameDef ? null : t.Stuff, group), out int count);
        if (c.members.Contains(t) && ReferenceEquals(GroupOf(t), group)) count--;
        return count > 0;
    }

    private static bool Applies(Pawn pawn, Map? map) =>
        S.fastMerge && !Aside && Guard.Active && UnityData.IsInMainThread && map != null
        && pawn.Faction != null && pawn.Faction == Faction.OfPlayerSilentFail; // the list is kept for the player's faction

    /// <summary>False only when no thing t could merge into exists in its storage (then the game's walk finds none).</summary>
    public static bool AnyTarget(Thing t, ISlotGroup group, Pawn pawn)
    {
        pendingCheck = null;
        if (t == null || group == null || pawn == null) return true;
        try
        {
            var map = t.MapHeld;
            if (!Applies(pawn, map)) return true;
            var c = CountsFor(map!.listerMergeables);
            if (c == null) return true;
            Asked++;
            if (HasCandidate(c, t, group)) return true;
            if (Guard.Due()) { pendingCheck = t; return true; } // the game's walk runs and must find nothing
            Skipped++;
            return false;
        }
        catch (Exception e) { Guard.Trip("error: " + e.Message); return true; }
    }

    /// <summary>v1.0.9: the work search's list of things to merge, without those AnyTarget proves have nowhere to go
    /// (their merge check returns no job, so the search's answer is the same). Every 32nd search gets the full list,
    /// so the storage-walk self-checks above keep running.</summary>
    public static void Potential_Postfix(Pawn pawn, ref IEnumerable<Thing> __result)
    {
        if (pawn == null || __result is not List<Thing> list) return;
        try
        {
            var map = pawn.Map;
            if (!Applies(pawn, map) || !ReferenceEquals(list, listOf!(map!.listerMergeables))) return;
            if (S.selfChecks && ++fullEvery >= 32) { fullEvery = 0; return; }
            var c = CountsFor(map.listerMergeables);
            if (c == null) return;
            if (c.filtered == null)
            {
                c.filtered = new List<Thing>(list.Count);
                for (int i = 0; i < list.Count; i++)
                {
                    var t = list[i];
                    var g = t == null || t.def == null || t.stackCount == t.def.stackLimit ? null : GroupOf(t);
                    if (g == null || HasCandidate(c, t!, g)) c.filtered.Add(t!); // full stacks and odd cases: the game decides
                }
            }
            Listed += list.Count; Dropped += list.Count - c.filtered.Count;
            __result = c.filtered;
        }
        catch (Exception e) { Guard.Trip("error: " + e.Message); }
    }

    private static string Describe(Rule r) => r switch
    {
        Rule.Never => "never stack", Rule.Restricts => "add conditions to the game's rule", Rule.SameDef => "need the same item first",
        Rule.Unknown => "left to the game", _ => "use the game's rule",
    };

    /// <summary>The stacking rule of a thing class: the nearest CanStackWith it inherits, classified by its IL.</summary>
    private static Rule RuleOf(Type type)
    {
        if (rules.TryGetValue(type, out var r)) return r;
        r = Rule.Base;
        for (var x = type; x != null && x != typeof(Thing); x = x.BaseType)
            if (customTypes.Contains(x)) { r = Classify(x); break; }
        rules[type] = r;
        return r;
    }

    private static Rule Classify(Type type)
    {
        try
        {
            var m = type.GetMethod(nameof(Thing.CanStackWith), BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
            if (m == null) return Rule.Unknown;
            var code = PatchProcessor.GetOriginalInstructions(m).Where(c => c.opcode != OpCodes.Nop).ToList();
            if (code.Count == 2 && IsLdcZero(code[0]) && code[1].opcode == OpCodes.Ret) return Rule.Never;
            if (code.Count >= 4 && code[0].opcode == OpCodes.Ldarg_0 && code[1].opcode == OpCodes.Ldarg_1
                && code[2].operand is MethodInfo bm && bm.Name == nameof(Thing.CanStackWith) && (code[2].opcode == OpCodes.Call || code[2].opcode == OpCodes.Callvirt)
                && bm.DeclaringType != null && type.IsSubclassOf(bm.DeclaringType) && IsFalseBranch(code, 3))
            {
                // the base rule first: known when it is the game's own, or another readable rule that keeps same def and stuff
                if (bm.DeclaringType.Assembly == typeof(Thing).Assembly) return Rule.Restricts;
                var br = RuleOf(bm.DeclaringType);
                return br == Rule.Base || br == Rule.Restricts ? Rule.Restricts : br == Rule.Never ? Rule.Never : Rule.Unknown;
            }
            if (code.Count >= 5 && IsDefLoad(code[0], code[1]) && IsDefLoad(code[2], code[3])
                && code[0].opcode != code[2].opcode && (code[4].opcode == OpCodes.Bne_Un || code[4].opcode == OpCodes.Bne_Un_S)
                && (BranchToFalse(code, 4) || BranchToBaseRule(code, 4, type)))
                return Rule.SameDef;
        }
        catch (Exception e) { Log.Warning($"[BigMapPathing] Stack merging: {type.Name}'s stacking rule not readable ({e.Message}); left to the game"); }
        return Rule.Unknown;
    }

    private static bool IsLdcZero(CodeInstruction c) => c.opcode == OpCodes.Ldc_I4_0 || (c.opcode == OpCodes.Ldc_I4_S && Convert.ToInt32(c.operand) == 0) || (c.opcode == OpCodes.Ldc_I4 && Convert.ToInt32(c.operand) == 0);
    private static bool IsDefLoad(CodeInstruction a, CodeInstruction b) =>
        (a.opcode == OpCodes.Ldarg_0 || a.opcode == OpCodes.Ldarg_1) && b.opcode == OpCodes.Ldfld && b.operand is FieldInfo f && f.Name == "def" && f.DeclaringType == typeof(Thing);
    // `brfalse` right after the base call, jumping to code that loads 0 (the result: false)
    private static bool IsFalseBranch(List<CodeInstruction> code, int i) =>
        (code[i].opcode == OpCodes.Brfalse || code[i].opcode == OpCodes.Brfalse_S) && BranchToFalse(code, i);
    // a jump to `return base.CanStackWith(other)` with a readable base rule: that rule needs the same def too
    private static bool BranchToBaseRule(List<CodeInstruction> code, int i, Type type)
    {
        if (code[i].operand is not System.Reflection.Emit.Label l) return false;
        int k = code.FindIndex(c => c.labels.Contains(l));
        if (k < 0 || k + 3 >= code.Count || code[k].opcode != OpCodes.Ldarg_0 || code[k + 1].opcode != OpCodes.Ldarg_1 || code[k + 3].opcode != OpCodes.Ret) return false;
        if (code[k + 2].operand is not MethodInfo bm || bm.Name != nameof(Thing.CanStackWith) || bm.DeclaringType == null || !type.IsSubclassOf(bm.DeclaringType)) return false;
        if (bm.DeclaringType.Assembly == typeof(Thing).Assembly) return true;
        var br = RuleOf(bm.DeclaringType);
        return br == Rule.Base || br == Rule.Restricts || br == Rule.Never || br == Rule.SameDef;
    }

    private static bool BranchToFalse(List<CodeInstruction> code, int i)
    {
        if (code[i].operand is not System.Reflection.Emit.Label l) return false;
        int k = code.FindIndex(c => c.labels.Contains(l));
        return k >= 0 && IsLdcZero(code[k]) && k + 1 < code.Count && (code[k + 1].opcode == OpCodes.Ret || code[k + 1].IsStloc());
    }

    public static void Postfix(Thing t, Job __result)
    {
        if (pendingCheck == null) return;
        var p = pendingCheck;
        pendingCheck = null;
        if (ReferenceEquals(p, t) && __result != null)
            Guard.Trip($"the game found a stack to merge {t} into ({__result.targetB}) that the partial-stack list didn't have");
    }
}
