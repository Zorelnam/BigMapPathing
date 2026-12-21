using System;
using System.Collections.Generic;
using System.Linq;
using CombatExtended;
using HarmonyLib;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.84 Combat Extended speed-ups, stage 1 (ideas from the CE Performance Patch, our own code). Compiled against
/// Combat Extended; only touched while it is loaded (CeCompat checks that first), and every patched call falls back
/// to CE's own code on any error.
///
///  - Ammo to projectile: "which projectile does the loaded ammo fire?" is asked for every shot, aim check and
///    tooltip. CE answers with a LINQ search that makes a small throwaway object each time and re-reads the current
///    ammo for every ammo type. The same search is done with a plain loop. Same answer, no garbage.
/// Stands aside while another mod patches the same CE code (for example the CE Performance Patch itself).
/// </summary>
public static class CeFast
{
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    public static long AmmoFast;
    public static bool AmmoAside;
    public static string AmmoAsideBy = "";
    public static readonly Guard AmmoGuard = Guard.Add("CE: ammo to projectile");

    public static void Apply(Harmony h)
    {
        AmmoGuard.StatusText = () => !S.ceAmmoProjectile ? "off in settings" : AmmoAside ? "off: another mod patches it (" + AmmoAsideBy + ")"
            : !AmmoGuard.Active ? "turned itself off: " + AmmoGuard.Tripped : S.selfChecks ? $"on, {AmmoGuard.Checks} self-checks passed" : "on (self-checks off)";
        var cur = AccessTools.PropertyGetter(typeof(CompAmmoUser), nameof(CompAmmoUser.CurAmmoProjectile));
        var sel = AccessTools.PropertyGetter(typeof(CompAmmoUser), nameof(CompAmmoUser.SelectedAmmoProjectile));
        var others = new[] { cur, sel }.SelectMany(m => m == null ? Enumerable.Empty<string>() : Harmony.GetPatchInfo(m)?.Owners ?? Enumerable.Empty<string>())
            .Where(o => !o.StartsWith("gabri.bigmappathing")).Distinct().ToList();
        if (cur == null || sel == null || others.Count > 0)
        {
            AmmoAside = true; AmmoAsideBy = string.Join(", ", others);
            Log.Message("[BigMapPathing] CE ammo-to-projectile speed-up stands aside" + (others.Count > 0 ? ": patched by " + AmmoAsideBy : ": CE code not found"));
            return;
        }
        CeCompat.Prepare(typeof(CeFast), nameof(Cur_Prefix), nameof(Sel_Prefix), nameof(Find), nameof(Check_Postfix));
        h.Patch(cur, prefix: new HarmonyMethod(typeof(CeFast), nameof(Cur_Prefix)) { priority = Priority.First },
            postfix: new HarmonyMethod(typeof(CeFast), nameof(Check_Postfix)) { priority = Priority.Last });
        h.Patch(sel, prefix: new HarmonyMethod(typeof(CeFast), nameof(Sel_Prefix)) { priority = Priority.First },
            postfix: new HarmonyMethod(typeof(CeFast), nameof(Check_Postfix)) { priority = Priority.Last });
        // v1.0.27 (audit D22): a mod that patches these later (at game start) is noticed too
        LateChecks.Add("CE ammo to projectile", () =>
        {
            if (AmmoAside) return;
            var late = LateChecks.Others(cur, sel);
            if (late.Count == 0) return;
            AmmoAside = true; AmmoAsideBy = string.Join(", ", late);
            Log.Message("[BigMapPathing] CE ammo-to-projectile speed-up stands aside (seen at game start): patched by " + AmmoAsideBy);
        });
    }

    public struct AmmoState { public bool check; public ThingDef? mine; }

    private static bool Ready => S.ceAmmoProjectile && !AmmoAside && AmmoGuard.Active;

    // CE: Props.ammoSet?.ammoTypes?.FirstOrDefault(x => x.ammo == CurrentAmmo)?.projectile ?? parent.def.Verbs.FirstOrDefault().defaultProjectile
    public static bool Cur_Prefix(CompAmmoUser __instance, ref ThingDef __result, ref AmmoState __state, bool __runOriginal)
    {
        __state = default;
        if (!__runOriginal || !Ready) return true;
        try
        {
            var r = Find(__instance, __instance.CurrentAmmo, nullSafeVerbs: false);
            if (r == null) return true; // no verbs: let CE throw/handle it exactly as before
            if (AmmoGuard.Due()) { __state.check = true; __state.mine = r; return true; }
            AmmoFast++;
            __result = r;
            return false;
        }
        catch (Exception e) { AmmoGuard.Trip("error: " + e.Message); return true; } // v1.0.27 (audit D8): once, not on every call
    }

    // CE: Props.ammoSet?.ammoTypes?.FirstOrDefault(x => x.ammo == SelectedAmmo)?.projectile ?? parent.def.Verbs.FirstOrDefault()?.defaultProjectile
    public static bool Sel_Prefix(CompAmmoUser __instance, ref ThingDef __result, ref AmmoState __state, bool __runOriginal)
    {
        __state = default;
        if (!__runOriginal || !Ready) return true;
        try
        {
            var r = Find(__instance, __instance.SelectedAmmo, nullSafeVerbs: true);
            if (r == null) return true; // rare (no projectile at all): CE's own code
            if (AmmoGuard.Due()) { __state.check = true; __state.mine = r; return true; }
            AmmoFast++;
            __result = r;
            return false;
        }
        catch (Exception e) { AmmoGuard.Trip("error: " + e.Message); return true; }
    }

    private static ThingDef? Find(CompAmmoUser comp, AmmoDef? ammo, bool nullSafeVerbs)
    {
        var types = comp.Props.ammoSet?.ammoTypes;
        if (types != null)
        {
            for (int i = 0; i < types.Count; i++)
            {
                var link = types[i];
                if (link.ammo == ammo) { if (link.projectile != null) return link.projectile; break; }
            }
        }
        var verbs = comp.parent.def.Verbs;
        if (verbs == null || verbs.Count == 0) return null;
        return verbs[0].defaultProjectile;
    }

    public static void Check_Postfix(CompAmmoUser __instance, ThingDef __result, AmmoState __state)
    {
        if (!__state.check) return;
        if (__result != __state.mine) AmmoGuard.Trip($"{__instance.parent}: CE {__result?.defName ?? "null"}, ours {__state.mine?.defName ?? "null"}");
    }
}

/// <summary>
/// v1.0.7 Combat Extended loadout check, once per job choice (Compatibility tab, Auto; player's request 2026-12-15).
///
/// End-game colony run (detail timers): CE's JobGiver_UpdateLoadout.GetPriority took ~1.8 ms per call (it looks for
/// loadout items to pick up across the map) and ran ~2.3 times per job choice. The game's ThinkNode_PrioritySorter
/// scores every remaining option, tries the best, and when that one gives no job scores all the remaining options again
/// (1.7 IL: GetPriority inside the retry loop). Within one choice, CE's score is reused for the same pawn and node
/// instead of being worked out again. Its inputs are the pawn's inventory, loadout, timetable, CE's own throttle (only
/// written when this option itself is tried, after which the sorter drops it) and the items on the map; the options
/// tried in between gave no job, so they changed none of those. No random numbers are drawn there (CE IL). Self-check:
/// now and then the score is worked out again anyway and must match. Stands aside if another mod patches the CE check.
/// </summary>
public static class CeLoadoutReuse
{
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    public static readonly Guard Guard = Guard.Add("CE: loadout check once per job choice");
    public static bool Aside;
    public static string AsideBy = "";
    public static long Reused, Worked;
    private static int depth;
    private static long pick, nextPick;
    private static readonly Stack<long> picks = new();
    private static readonly Dictionary<(JobGiver_UpdateLoadout, Pawn, long), float> scores = new(); // bugcheck: ok R8 emptied when the outermost job choice ends (finalizer), so nothing outlives a choice; not in GameReset because that would load this CE-typed class without CE

    public static void Apply(Harmony h)
    {
        Guard.StatusText = () => !S.compatCeLoadoutReuse ? "off in settings" : Aside ? "off: another mod patches it (" + AsideBy + ")"
            : !Guard.Active ? "turned itself off: " + Guard.Tripped : S.selfChecks ? $"on, {Guard.Checks} self-checks passed, {Reused:N0} reused of {Reused + Worked:N0}" : "on (self-checks off)";
        var gp = AccessTools.Method(typeof(JobGiver_UpdateLoadout), nameof(JobGiver_UpdateLoadout.GetPriority));
        var sorter = AccessTools.Method(typeof(Verse.AI.ThinkNode_PrioritySorter), nameof(Verse.AI.ThinkNode_PrioritySorter.TryIssueJobPackage));
        if (gp == null || sorter == null) { Aside = true; AsideBy = "CE code not found"; return; }
        CeCompat.Prepare(typeof(CeLoadoutReuse), nameof(Prefix), nameof(Postfix));
        h.Patch(sorter, prefix: new HarmonyMethod(typeof(CeLoadoutReuse), nameof(Sorter_Prefix)) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(CeLoadoutReuse), nameof(Sorter_Finalizer)) { priority = Priority.Last });
        h.Patch(gp, prefix: new HarmonyMethod(typeof(CeLoadoutReuse), nameof(Prefix)) { priority = Priority.Last },
            postfix: new HarmonyMethod(typeof(CeLoadoutReuse), nameof(Postfix)) { priority = Priority.First });
        void Check()
        {
            var o = LateChecks.Others(gp);
            if (o.Count > 0 && !Aside) { Aside = true; AsideBy = string.Join(", ", o); Log.Message("[BigMapPathing] CE loadout check once per job choice: stands aside, patched by " + AsideBy); }
        }
        Check();
        LateChecks.Add("CE loadout check once per job choice", Check);
    }

    private static bool Ready => S.compatCeLoadoutReuse && !Aside && Guard.Active;

    public static void Sorter_Prefix(out bool __state)
    {
        __state = UnityData.IsInMainThread;
        if (!__state) return;
        picks.Push(pick);
        pick = ++nextPick;
        depth++;
    }

    public static Exception? Sorter_Finalizer(bool __state, Exception? __exception)
    {
        if (__state)
        {
            depth--;
            pick = picks.Count > 0 ? picks.Pop() : 0;
            if (depth <= 0) { depth = 0; scores.Clear(); }
        }
        return __exception;
    }

    public struct St { public bool store, check; public float had; }

    public static bool Prefix(JobGiver_UpdateLoadout __instance, Pawn pawn, ref float __result, out St __state, bool __runOriginal)
    {
        __state = default;
        if (!__runOriginal) return false;
        if (depth <= 0 || pawn == null || !Ready || !Guard.Active || !UnityData.IsInMainThread) return true;
        try
        {
            if (scores.TryGetValue((__instance, pawn, pick), out float v))
            {
                if (Guard.Due()) { __state.check = true; __state.had = v; return true; }
                Reused++;
                __result = v;
                return false;
            }
            __state.store = true;
            return true;
        }
        catch (System.Exception e) { __state = default; return Guard.Failed(e); } // v1.0.33 (K5): an error in our code switches it off; the game's code runs
    }

    public static void Postfix(JobGiver_UpdateLoadout __instance, Pawn pawn, float __result, St __state)
    {
        if (__state.check)
        {
            if (BitConverter.SingleToInt32Bits(__result) != BitConverter.SingleToInt32Bits(__state.had))
                Guard.Trip($"CE's loadout score changed within one job choice ({__state.had} then {__result}) for {pawn}");
            return;
        }
        if (!__state.store) return;
        Worked++;
        scores[(__instance, pawn, pick)] = __result;
    }
}
