using System.Reflection.Emit;
using System.Reflection;
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace BigMapPathing;

/// <summary>
/// v0.72 "Workbench pre-check" (exact, on by default). Before a colonist searches the map's workbenches of one kind
/// for a bill, the game only asks "does any workbench have a bill that should be done now?". When yes, it then
/// looks at every bench of that kind, one by one, and each one turns the colonist down when none of its bills is
/// for them (bill paused for ingredients, colonist not allowed, skill too low, other work type).
///
/// This adds the colonist's part of that answer up front: if no usable bench of this kind has a bill this colonist
/// could start or resume now, a bench that needs refuelling, or a bill the game would delete as impossible, the
/// search is skipped; it would have found nothing. Not used for right-click menus (they show the reasons) or for
/// forced orders, nor when another mod hooks into the bench check itself. A self-check now and then lets the
/// search run anyway and confirms it found nothing.
/// </summary>
public static class BillPrecheck
{
    public static readonly Guard G = Guard.Add("Workbench pre-check");
    private static Func<WorkGiver_DoBill, Thing, bool>? usable;
    private static int safe = -1;
    public static string NotSafeReason = "";
    private static readonly List<string> watched = new();
    private const int WatchChecks = 300;
    public static long Skipped;
    private static Pawn? checkPawn;
    private static WorkGiver? checkGiver;
    private static int checkTick = -1;

    public static string Status()
    {
        if (!BigMapPathingMod.Settings.billPrecheck) return "off in settings";
        if (!G.Active) return "turned itself off: " + G.Tripped;
        if (safe < 0) return "waiting for a colonist to look for work";
        if (safe == 0) return "off: " + NotSafeReason;
        return (BigMapPathingMod.Settings.selfChecks ? $"on, {G.Checks} self-checks passed" : "on (self-checks off)") + $", {Skipped} searches skipped"
            + (watched.Count > 0 ? $"; watched because of {string.Join("; ", watched)}" + (G.Probation > 0 ? $" ({G.Probation} checks to go before it trusts itself)" : "") : "");
    }

    public static void Apply(Harmony h)
    {
        G.StatusText = Status;
        var t = typeof(WorkGiver_DoBill);
        usable = AccessTools.MethodDelegate<Func<WorkGiver_DoBill, Thing, bool>>(AccessTools.Method(t, "ThingIsUsableBillGiver"));
        h.Patch(AccessTools.Method(t, nameof(WorkGiver_DoBill.ShouldSkip)),
            postfix: new HarmonyMethod(typeof(BillPrecheck), nameof(ShouldSkip_Postfix)) { priority = Priority.Last });
        h.Patch(AccessTools.Method(t, nameof(WorkGiver_DoBill.JobOnThing)),
            postfix: new HarmonyMethod(typeof(BillPrecheck), nameof(JobOnThing_Postfix)) { priority = Priority.Last });
    }

    private static bool blockedByWatch;

    private static bool Safe()
    {
        // v1.0.23 (audit C1-16): turned down only because watching or self-checks were off: decide again once both are on
        if (safe == 0 && blockedByWatch && BigMapPathingMod.Settings.watchUnknownHooks && BigMapPathingMod.Settings.selfChecks)
        { safe = -1; blockedByWatch = false; watched.Clear(); }
        if (safe >= 0) return safe == 1;
        safe = 0;
        try
        {
            var t = typeof(WorkGiver_DoBill);
            foreach (var name in new[] { nameof(WorkGiver_DoBill.JobOnThing), "StartOrResumeBillJob", nameof(WorkGiver_DoBill.ShouldSkip) })
            {
                var m = AccessTools.Method(t, name);
                var i = m == null ? null : Harmony.GetPatchInfo(m);
                if (m == null) { NotSafeReason = $"the game's {name} is missing"; return false; }
                if (i == null) continue;
                bool mine(Patch p) => p.owner.StartsWith("gabri.bigmappathing");
                // v0.76: a "before" hook that returns nothing and can't touch the result (VRE Androids sets an android's
                // medical care there) can't make the game find a job; rewrites, "after" hooks and skipping hooks might
                // v0.80: nor any argument taken by reference (it could change the method's own arguments); only __state may be
                bool harmless(Patch p) => p.PatchMethod.ReturnType == typeof(void) && !p.PatchMethod.GetParameters().Any(x => x.Name == "__result" || (x.ParameterType.IsByRef && x.Name != "__state"));
                var risky = i.Transpilers.Where(p => !mine(p)).ToList();
                if (name != nameof(WorkGiver_DoBill.ShouldSkip))
                    risky.AddRange(i.Postfixes.Where(p => !OnlyCancels(p.PatchMethod)).Concat(i.Finalizers).Concat(i.Prefixes.Where(p => !harmless(p))).Where(p => !mine(p)));
                if (risky.Count > 0)
                {
                    var owners = string.Join(", ", risky.Select(p => p.owner).Distinct());
                    if (!BigMapPathingMod.Settings.watchUnknownHooks || !BigMapPathingMod.Settings.selfChecks)
                    { NotSafeReason = $"another mod ({owners}) hooks into {name} (watched mode and self-checks would let it run)"; blockedByWatch = true; return false; }
                    watched.Add($"{owners} on {name}");
                }
            }
            safe = 1;
            if (watched.Count > 0)
            {
                // v0.78: run alongside hooks it can't read, watched: the first 300 skips still let the game search and
                // must find nothing (so nothing is missed meanwhile); one job found turns the pre-check off
                G.Probation = WatchChecks;
                Log.Message($"[BigMapPathing] Workbench pre-check: on, watched (unrecognised hooks: {string.Join("; ", watched)}). The first {WatchChecks} skips are checked against the game's search, so nothing is missed while it proves itself.");
            }
            else Log.Message("[BigMapPathing] Workbench pre-check: on.");
            return true;
        }
        catch (Exception e) { NotSafeReason = e.Message; return false; }
        finally { if (safe == 0) Log.Message($"[BigMapPathing] Workbench pre-check: off ({NotSafeReason})."); }
    }

    // v0.77: an "after" hook whose only writes are "result = null" (Simple Baby Carry cancels some jobs this way) can
    // take jobs away but never add one. Checked in its code: every store through a reference must store null, and it
    // may not overwrite its own arguments.
    private static bool OnlyCancels(MethodInfo m)
    {
        try
        {
            if (m.ReturnType != typeof(void) && m.ReturnType != typeof(Job)) return false;
            var code = PatchProcessor.GetOriginalInstructions(m).Where(c => c.opcode != OpCodes.Nop).ToList();
            // v0.79.4: the result slot may only be read or set to null right where it is loaded (handing it to another
            // method could let that method put a job there)
            var ps = m.GetParameters();
            int res = Array.FindIndex(ps, x => x.Name == "__result");
            if (res >= 0)
            {
                int argNo = res + (m.IsStatic ? 0 : 1);
                for (int k = 0; k < code.Count; k++)
                {
                    var c = code[k];
                    int? n = c.opcode == OpCodes.Ldarg_0 ? 0 : c.opcode == OpCodes.Ldarg_1 ? 1 : c.opcode == OpCodes.Ldarg_2 ? 2 : c.opcode == OpCodes.Ldarg_3 ? 3
                        : (c.opcode == OpCodes.Ldarg_S || c.opcode == OpCodes.Ldarg) ? (c.operand is ParameterInfo pi ? pi.Position + (m.IsStatic ? 0 : 1) : Convert.ToInt32(c.operand)) : (int?)null;
                    if (c.opcode == OpCodes.Ldarga || c.opcode == OpCodes.Ldarga_S) return false;
                    if (n != argNo) continue;
                    bool read = k + 1 < code.Count && code[k + 1].opcode == OpCodes.Ldind_Ref;
                    bool clear = k + 2 < code.Count && code[k + 1].opcode == OpCodes.Ldnull && code[k + 2].opcode == OpCodes.Stind_Ref;
                    if (!read && !clear) return false;
                }
            }
            for (int k = 0; k < code.Count; k++)
            {
                var op = code[k].opcode;
                if (op.Name.StartsWith("starg")) return false;
                if (op.Name.StartsWith("stind") || op == OpCodes.Stobj) { if (k == 0 || code[k - 1].opcode != OpCodes.Ldnull) return false; }
                if (op == OpCodes.Ret && m.ReturnType == typeof(Job)) return false; // a returned Job replaces the result
            }
            return true;
        }
        catch { return false; }
    }

    public static void ShouldSkip_Postfix(WorkGiver_DoBill __instance, Pawn pawn, bool forced, ref bool __result)
    {
        if (__result || forced || !BigMapPathingMod.Settings.billPrecheck || !G.Active || usable == null) return;
        if (FloatMenuMakerMap.makingFor != null || pawn == null || pawn.Map == null) return;
        if (!GameSearch(__instance.GetType())) return; // a mod's own kind of bench search may find jobs differently
        if (!Safe()) return;
        // v0.82: running alongside an unrecognised hook is only allowed while it is watched; if self-checks or watching
        // are switched off later in the session, the game's own search runs again
        if (watched.Count > 0 && !(BigMapPathingMod.Settings.selfChecks && BigMapPathingMod.Settings.watchUnknownHooks)) return;
        try { if (AnyForPawn(__instance, pawn)) return; }
        catch (Exception e) { G.Trip($"error while checking {__instance.def.defName} for {pawn.LabelShort}: {e.Message}"); return; }
        if (G.Due())
        {
            // let the search run and confirm it finds nothing
            checkPawn = pawn; checkGiver = __instance; checkTick = Find.TickManager.TicksGame;
            return;
        }
        Skipped++;
        __result = true;
    }

    public static void JobOnThing_Postfix(WorkGiver_DoBill __instance, Pawn pawn, bool forced, Job __result)
    {
        if (__result == null || checkPawn == null || pawn != checkPawn || __instance != checkGiver) return;
        // v1.0.25 (audit C1-5): a right-click menu (or any forced call) in the same, paused tick isn't the checked work
        // search: the game ignores the bill's ingredient cooldown for the menu's pawn, which the pre-check honours
        if (forced || FloatMenuMakerMap.makingFor != null) return;
        if (Find.TickManager.TicksGame != checkTick) { checkPawn = null; return; }
        G.Trip($"{pawn.LabelShort} got a {__result.def.defName} job from {__instance.def.defName} although no bench had a bill for them");
        checkPawn = null;
    }

    private static readonly Dictionary<Type, bool> gameSearch = new Dictionary<Type, bool>();
    private static bool GameSearch(Type type)
    {
        if (type == typeof(WorkGiver_DoBill)) return true;
        if (gameSearch.TryGetValue(type, out bool ok)) return ok;
        ok = true;
        foreach (var name in new[] { nameof(WorkGiver_DoBill.JobOnThing), nameof(WorkGiver_DoBill.ShouldSkip), nameof(WorkGiver_DoBill.PotentialWorkThingsGlobal),
            nameof(WorkGiver_DoBill.HasJobOnThing), "get_PotentialWorkThingRequest", nameof(WorkGiver_DoBill.NonScanJob), nameof(WorkGiver_DoBill.JobOnCell), nameof(WorkGiver_DoBill.PotentialWorkCellsGlobal) })
        {
            var mine = AccessTools.Method(type, name); var game = AccessTools.Method(typeof(WorkGiver_DoBill), name);
            if (mine?.DeclaringType != game?.DeclaringType) { ok = false; break; }
        }
        gameSearch[type] = ok;
        return ok;
    }

    // Could any usable bench of this kind give this colonist a job now? Mirrors the game's bench check and bill loop.
    private static bool AnyForPawn(WorkGiver_DoBill wg, Pawn pawn)
    {
        // v1.0.25 (audit C1-8): a giver that only works at fixed bench kinds (no "all humanlikes/animals/..." flags) can
        // only use things of those kinds (ThingIsUsableBillGiver), so look at those lists instead of the whole
        // PotentialBillGiver group, which also holds every pawn with surgery recipes. Same yes/no.
        var d = wg.def;
        if (d.fixedBillGiverDefs != null && !d.billGiversAllHumanlikes && !d.billGiversAllMechanoids && !d.billGiversAllAnimals
            && !d.billGiversAllHumanlikesCorpses && !d.billGiversAllMechanoidsCorpses && !d.billGiversAllAnimalsCorpses)
        {
            var defs = d.fixedBillGiverDefs;
            for (int k = 0; k < defs.Count; k++)
            {
                if (defs.IndexOf(defs[k]) != k) continue; // a kind listed twice
                if (AnyIn(wg, pawn, pawn.Map.listerThings.ThingsOfDef(defs[k]))) return true;
            }
            return false;
        }
        return AnyIn(wg, pawn, pawn.Map.listerThings.ThingsInGroup(ThingRequestGroup.PotentialBillGiver));
    }

    private static bool AnyIn(WorkGiver_DoBill wg, Pawn pawn, List<Thing> givers)
    {
        int now = Find.TickManager.TicksGame;
        var workType = wg.def.workType;
        for (int i = 0; i < givers.Count; i++)
        {
            Thing t = givers[i];
            if (!(t is IBillGiver bg) || !usable!(wg, t)) continue;
            var stack = bg.BillStack;
            if (!stack.AnyShouldDoNow) continue;
            var fuel = t.TryGetComp<CompRefuelable>();
            if (fuel != null && !fuel.HasFuel) return true; // the game may give a refuel job here
            for (int b = 0; b < stack.Count; b++)
            {
                Bill bill = stack[b];
                if (!bill.CompletableEver) return true; // the game would delete it here
                if (bill.recipe.requiredGiverWorkType != null && bill.recipe.requiredGiverWorkType != workType) continue;
                if (now <= bill.nextTickToSearchForIngredients) continue;
                // v1.0.25 (audit C1-8): the cheap per-pawn tests first; ShouldDoNow can count products for "do until X"
                if (!bill.PawnAllowedToStartAnew(pawn) || bill.recipe.FirstSkillRequirementPawnDoesntSatisfy(pawn) != null) continue;
                if (!bill.ShouldDoNow()) continue;
                return true;
            }
        }
        return false;
    }
}
