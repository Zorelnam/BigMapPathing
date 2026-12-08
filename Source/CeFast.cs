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
        h.Patch(cur, prefix: new HarmonyMethod(typeof(CeFast), nameof(Cur_Prefix)) { priority = Priority.First },
            postfix: new HarmonyMethod(typeof(CeFast), nameof(Check_Postfix)) { priority = Priority.Last });
        h.Patch(sel, prefix: new HarmonyMethod(typeof(CeFast), nameof(Sel_Prefix)) { priority = Priority.First },
            postfix: new HarmonyMethod(typeof(CeFast), nameof(Check_Postfix)) { priority = Priority.Last });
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
        catch { return true; }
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
        catch { return true; }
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
