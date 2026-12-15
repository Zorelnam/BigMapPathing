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
/// </summary>
public static class MergeFast
{
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    public static readonly Guard Guard = MakeGuard();
    public static bool Aside;
    public static string AsideWhy = "";
    public static long Asked, Skipped;
    private static Thing? pendingCheck; // bugcheck: ok R8 set and cleared within one JobOnThing call (also in GameReset)

    private static Guard MakeGuard()
    {
        var g = Guard.Add("Stack merging: partial-stack list first");
        g.StatusText = () => !S.fastMerge ? "off in settings" : Aside ? "off: " + AsideWhy
            : !g.Active ? "turned itself off: " + g.Tripped : S.selfChecks ? $"on, {g.Checks} self-checks passed, {Skipped:N0} of {Asked:N0} storage walks skipped" : "on (self-checks off)";
        return g;
    }

    private sealed class Counts
    {
        public int tick = -1, version = -1;
        public List<Thing>? list;
        public readonly Dictionary<(ThingDef, ThingDef?, ISlotGroup), int> byKey = new();
        public readonly HashSet<Thing> members = new();
        public readonly HashSet<ISlotGroup> custom = new(); // storages holding a partial stack whose class has its own stacking rule
    }
    private static readonly HashSet<Type> customTypes = new(); // bugcheck: ok R1 types only, filled once at startup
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
        LongEventHandler.ExecuteWhenFinished(CheckOthers);
        LateChecks.Add("stack merging", CheckOthers);
    }

    private static void CheckOthers()
    {
        var methods = new List<MethodBase?> { target, AccessTools.Method(typeof(ListerMergeables), "ShouldBeMergeable"), AccessTools.Method(typeof(ListerMergeables), "Check") };
        var why = new List<string>();
        foreach (var t in new[] { typeof(Thing) }.Concat(GenTypes.AllSubclasses(typeof(Thing))))
        {
            var m = t.GetMethod(nameof(Thing.CanStackWith), BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
            if (m == null) continue;
            methods.Add(m);
            if (t.Assembly != typeof(Thing).Assembly) customTypes.Add(t);
        }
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
        if (k < 1 || fail < 0 || list.FindLastIndex(c => c.Calls(held)) != k || !list[k - 1].IsLdloc()) throw new Exception("the merge check looks different");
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

    private static ISlotGroup? GroupOf(Thing x)
    {
        ISlotGroup? g = x.GetSlotGroup();
        return g == null ? null : g.StorageGroup ?? g;
    }

    /// <summary>False only when no thing t could merge into exists in its storage (then the game's walk finds none).</summary>
    public static bool AnyTarget(Thing t, ISlotGroup group, Pawn pawn)
    {
        pendingCheck = null;
        if (!S.fastMerge || Aside || !Guard.Active || t == null || group == null || pawn == null || !UnityData.IsInMainThread) return true;
        try
        {
            var map = t.MapHeld;
            if (map == null || pawn.Faction == null || pawn.Faction != Faction.OfPlayerSilentFail) return true; // the list is kept for the player's faction
            var lister = map.listerMergeables;
            var list = listOf!(lister);
            if (list == null) return true;
            var c = counts.GetOrCreateValue(lister);
            int tick = Find.TickManager.TicksGame, ver = versionOf!(list);
            if (c.tick != tick || c.version != ver || !ReferenceEquals(c.list, list))
            {
                c.byKey.Clear(); c.members.Clear(); c.custom.Clear();
                c.tick = tick; c.version = ver; c.list = list;
                for (int i = 0; i < list.Count; i++)
                {
                    var x = list[i];
                    if (x == null || x.def == null) continue;
                    var g = GroupOf(x);
                    if (g == null) continue;
                    if (customTypes.Count > 0 && IsCustom(x.GetType())) c.custom.Add(g);
                    var key = (x.def, x.Stuff, g);
                    c.byKey.TryGetValue(key, out int n);
                    c.byKey[key] = n + 1;
                    c.members.Add(x);
                }
            }
            Asked++;
            if (c.custom.Contains(group) || (customTypes.Count > 0 && IsCustom(t.GetType()))) return true; // a mod's own stacking rule: the game's walk
            c.byKey.TryGetValue((t.def, t.Stuff, group), out int count);
            if (c.members.Contains(t) && ReferenceEquals(GroupOf(t), group)) count--;
            if (count > 0) return true;
            if (Guard.Due()) { pendingCheck = t; return true; } // the game's walk runs and must find nothing
            Skipped++;
            return false;
        }
        catch (Exception e) { Guard.Trip("error: " + e.Message); return true; }
    }

    private static bool IsCustom(Type type)
    {
        for (var x = type; x != null && x != typeof(Thing); x = x.BaseType)
            if (customTypes.Contains(x)) return true;
        return false;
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
