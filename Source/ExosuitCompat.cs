using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace BigMapPathing;

/// <summary>
/// v1.0.52 Compatibility tab, Exosuit Framework (exact, Auto, ADR-0083). Its gantry work givers hand the game their own
/// short list of gantries, but also ask for "any artificial building". The game then first walks up to 30 regions and
/// tests every wall, door and lamp in them ("not a gantry"), and only then looks at the list: 1.4-3.4 ms per search,
/// 46% of all work-search time on the player's colony, with 0 jobs in 10,370 searches (2026-12-22).
/// Here the gantries are asked first, with the game's own test (not forbidden, HasJobOnThing). If none has work for this
/// pawn, the search can't find anything and is skipped; if one has, the game searches as always. Every gantry on the map
/// is asked, not only the mod's list: the region walk also meets gantries of other factions. With a gantry on
/// another map (a vehicle's interior with Vehicle Map Framework) the game always searches.
/// Installed only for givers whose code still opens with "is it a gantry? no: no job" (checked at startup).
/// </summary>
public static class ExosuitCompat
{
    private static readonly string[] GiverTypes = { "Exosuit.WorkGiver_CarryPilotToGantry", "Exosuit.WorkGiver_ForceSeparatePilot",
        "Exosuit.WorkGiver_ModuleAtGantry", "Exosuit.WorkGiver_RepairAtGantry", "Exosuit.CE.WorkGiver_LoadWildcardAmmo" };

    private static bool[] handled = Array.Empty<bool>();                 // by WorkGiverDef.index
    private static ThingDef[] bayDefs = Array.Empty<ThingDef>();
    private static readonly Dictionary<Type, FieldInfo[]> jobFields = new(); // bugcheck: ok R1 one entry per giver class
    private static string why = "Exosuit Framework not loaded";
    public static long Skipped, Searched;
    public static readonly Guard G = MakeGuard();

    private static Guard MakeGuard()
    {
        var g = Guard.Add("Exosuit: gantries asked before the building search");
        g.StatusText = () => why.Length > 0 ? "off: " + why : !BigMapPathingMod.Settings.compatExosuitGantry ? "off in settings"
            : !g.Active ? "turned itself off: " + g.Tripped : $"on, {g.Checks} self-checks passed, {Skipped:N0} searches skipped, {Searched:N0} left to the game";
        return g;
    }

    public static void Apply(Harmony h)
    {
        var bay = AccessTools.TypeByName("Exosuit.Building_MaintenanceBay");
        if (bay == null) return;
        LongEventHandler.ExecuteWhenFinished(() =>
        {
            try { ApplyNow(h, bay); }
            catch (Exception e) { why = "setup failed"; Log.Warning("[BigMapPathing] Exosuit gantry shortcut off: " + e.Message); }
        });
    }

    private static void ApplyNow(Harmony h, Type bay)
    {
        bayDefs = DefDatabase<ThingDef>.AllDefs.Where(d => d.thingClass != null && bay.IsAssignableFrom(d.thingClass)).ToArray();
        handled = new bool[DefDatabase<WorkGiverDef>.DefCount];
        var on = new List<string>(); var left = new List<string>();
        foreach (var d in DefDatabase<WorkGiverDef>.AllDefs)
        {
            if (d.giverClass == null || Array.IndexOf(GiverTypes, d.giverClass.FullName) < 0) continue;
            string? no = d.Worker is not WorkGiver_Scanner sc ? "not a scanner" : !d.scanThings || d.scanCells ? "scans cells"
                : sc.Prioritized || sc.AllowUnreachable || sc.PotentialWorkThingRequest.group != ThingRequestGroup.BuildingArtificial ? "searches another way"
                : AccessTools.Method(d.giverClass, nameof(WorkGiver.NonScanJob))?.DeclaringType != typeof(WorkGiver) ? "has jobs without a target"
                : !OnlyBays(d.giverClass, bay) ? "code changed" : null;
            if (no != null) { left.Add(d.defName + " (" + no + ")"); continue; }
            handled[d.index] = true;
            jobFields[d.giverClass] = AccessTools.GetDeclaredFields(d.giverClass).Where(f => !f.IsStatic && f.FieldType == typeof(Job)).ToArray();
            if (jobFields[d.giverClass].Length > 1) { handled[d.index] = false; left.Add(d.defName + " (code changed)"); continue; }
            on.Add(d.defName);
        }
        if (left.Count > 0) Log.Warning("[BigMapPathing] Exosuit gantry shortcut: left to the game: " + string.Join(", ", left));
        if (on.Count == 0) { why = "no matching work givers found (mod changed)"; return; }
        // first, so the work search memory's own after-hook sees the final answer
        h.Patch(AccessTools.Method(typeof(JobGiver_Work), "PawnCanUseWorkGiver"),
            postfix: new HarmonyMethod(typeof(ExosuitCompat), nameof(CanUse_Postfix)) { priority = Priority.First });
        why = "";
        Log.Message($"[BigMapPathing] Exosuit gantry shortcut: on for {string.Join(", ", on)}; {bayDefs.Length} kinds of gantry");
    }

    /// <summary>HasJobOnThing opens with "t is Building_MaintenanceBay", before calling anything.</summary>
    public static bool OnlyBays(Type giver, Type bay)
    {
        var m = giver.GetMethod(nameof(WorkGiver_Scanner.HasJobOnThing), BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        if (m == null) return false;
        var code = PatchProcessor.GetOriginalInstructions(m);
        int i = code.FindIndex(c => c.opcode == OpCodes.Isinst);
        if (i < 1 || !Equals(code[i].operand, bay) || code[i - 1].opcode != OpCodes.Ldarg_2) return false;
        for (int k = 0; k < i; k++) if (code[k].opcode == OpCodes.Call || code[k].opcode == OpCodes.Callvirt || code[k].opcode.FlowControl == FlowControl.Cond_Branch) return false;
        // then straight to "return false" when it isn't one: either "brtrue; ldc.i4.0; ret" or "brfalse" to "ldc.i4.0; ret"
        int b = code.FindIndex(i, c => c.opcode.FlowControl == FlowControl.Cond_Branch);
        if (b < 0 || b - i > 4) return false;
        if (code[b].opcode == OpCodes.Brtrue || code[b].opcode == OpCodes.Brtrue_S) return ReturnsNo(code, b + 1);
        return (code[b].opcode == OpCodes.Brfalse || code[b].opcode == OpCodes.Brfalse_S) && code[b].operand is Label to && ReturnsNo(code, code.FindIndex(c => c.labels.Contains(to)));
    }

    private static bool ReturnsNo(List<CodeInstruction> code, int k) => k > 0 && k + 1 < code.Count && code[k].opcode == OpCodes.Ldc_I4_0 && code[k + 1].opcode == OpCodes.Ret;

    public static void CanUse_Postfix(Pawn pawn, WorkGiver giver, ref bool __result)
    {
        if (!__result) return;
        int i = giver.def.index;
        if (i >= handled.Length || !handled[i] || !BigMapPathingMod.Settings.compatExosuitGantry || !G.Active) return;
        try
        {
            var map = pawn.Map;
            if (map == null || giver is not WorkGiver_Scanner sc) return;
            if (MayHaveWork(sc, pawn, map)) { Searched++; return; }
            if (G.Due() && FullSearch(sc, pawn) is Thing found) { G.Trip($"{giver.def.defName}: the game's search found {found} for {pawn}"); return; }
            Skipped++;
            __result = false;
        }
        catch (Exception e) { G.Failed(e); } // the game's search runs
    }

    private static bool MayHaveWork(WorkGiver_Scanner sc, Pawn pawn, Map map)
    {
        var maps = Find.Maps;
        for (int m = 0; m < maps.Count; m++)
            if (maps[m] != map)
                foreach (var d in bayDefs) if (maps[m].listerThings.ThingsOfDef(d).Count > 0) return true;
        // The repair giver keeps the job it just made for the next question about the same gantry. Asking first must not
        // leave or use up such a job, or the game's own search would see something else.
        var fields = jobFields[sc.GetType()];
        object? kept = fields.Length > 0 ? fields[0].GetValue(sc) : null;
        foreach (var d in bayDefs)
        {
            var bays = map.listerThings.ThingsOfDef(d);
            for (int k = 0; k < bays.Count; k++)
            {
                if (bays[k].IsForbidden(pawn) || !sc.HasJobOnThing(pawn, bays[k])) continue;
                if (fields.Length > 0) fields[0].SetValue(sc, kept);
                return true;
            }
        }
        return false;
    }

    // the call JobGiver_Work makes for these givers
    private static Thing? FullSearch(WorkGiver_Scanner sc, Pawn pawn)
    {
        var list = sc.PotentialWorkThingsGlobal(pawn);
        return GenClosest.ClosestThingReachable(pawn.Position, pawn.Map, sc.PotentialWorkThingRequest, sc.PathEndMode, TraverseParms.For(pawn, sc.MaxPathDanger(pawn)),
            9999f, t => !t.IsForbidden(pawn) && sc.HasJobOnThing(pawn, t), list, 0, sc.MaxRegionsToScanBeforeGlobalSearch, list != null);
    }
}
