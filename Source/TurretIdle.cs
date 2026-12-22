using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.84 turret target searches (trims, off by default; ideas from Hard RimWorld Optimization and the CE Performance
/// Patch, our own code).
///
///  - Idle turrets (any turret, vanilla or Combat Extended): a turret of yours with no forced target, on a map with no
///    danger (the game's own danger rating says no active enemies), that just searched for a target and found none,
///    waits N ticks before the next full search. Raids raise the danger rating at once, and a forced target, or a
///    target found, ends the wait. A turret may notice a newly reachable target up to N ticks later while all is calm.
///  - Combat Extended turrets search every tick while they have no target (vanilla turrets do it every 15 ticks).
///    With the CE option on (Compatibility tab), a CE turret without a target or forced target searches only on its
///    15-tick beat, like a vanilla turret. Turrets that have a target keep deciding every tick, so the rate of fire
///    is unchanged; an idle CE turret may react up to 15 ticks later.
///    v1.0.58 (ADR-0091): off the beat its whole decision is skipped (CeTurretStart), not only the search at the end.
/// </summary>
public static class TurretIdle
{
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    public static long IdleSkips, CeBeatSkips, CeDecisionSkips, Searches;
    private static readonly Dictionary<int, int> lastEmpty = new(); // bugcheck: ok R1 cleared when the TickManager (game) changes
    private static TickManager? tmSeen;
    private static Type? ceTurret;
    public static bool CeTurretPatched;

    public static void Apply(Harmony h)
    {
        try
        {
            var pre = new HarmonyMethod(typeof(TurretIdle), nameof(Prefix)) { priority = Priority.First };
            var post = new HarmonyMethod(typeof(TurretIdle), nameof(Postfix)) { priority = Priority.Last };
            h.Patch(AccessTools.Method(typeof(Building_TurretGun), "TryFindNewTarget"), prefix: pre, postfix: post);
            ceTurret = AccessTools.TypeByName("CombatExtended.Building_TurretGunCE");
            var ce = ceTurret == null ? null : AccessTools.DeclaredMethod(ceTurret, "TryFindNewTarget");
            if (ce != null && ce.ReturnType == typeof(LocalTargetInfo)) { h.Patch(ce, prefix: pre, postfix: post); CeTurretPatched = true; }
        }
        catch (Exception e) { Log.Warning($"[BigMapPathing] Turret search trims off: {e.Message}"); }
    }

    public static bool Prefix(Building_Turret __instance, ref LocalTargetInfo __result, ref bool __state, bool __runOriginal)
    {
        __state = false;
        if (!__runOriginal) return false;
        if (!S.turretIdleScan && !S.ceTurretIdleBeat) return true;
        try
        {
            int why = NoSearch(__instance);
            if (why != 0)
            {
                if (why == 1) CeBeatSkips++; else IdleSkips++;
                __result = LocalTargetInfo.Invalid;
                return false;
            }
        }
        catch { return true; }
        __state = true;
        return true;
    }

    /// <summary>Is "no target" the answer to a search now, without looking? 1: a CE turret off its beat, 2: all is calm, 0: search.</summary>
    private static int NoSearch(Building_Turret t)
    {
        if (t.ForcedTarget.IsValid) return 0;
        var tm = Find.TickManager;
        int now = tm.TicksGame;
        if (tm != tmSeen) { tmSeen = tm; lastEmpty.Clear(); } // bugcheck: ok R6 cleared only when the tick changes; a re-entrant call is in the same tick
        if (!lastEmpty.TryGetValue(t.thingIDNumber, out int last)) return 0; // bugcheck: ok R1 cleared when the TickManager (game) changes
        // v1.0.48: and never longer than 30 ticks, so a CE that starts asking on its own rhythm can't miss ours for good
        if (S.ceTurretIdleBeat && ceTurret != null && ceTurret.IsInstanceOfType(t) && !t.CurrentTarget.IsValid && !t.IsHashIntervalTick(15) && (uint)(now - last) < 30u) return 1;
        // v1.0.25 (audit C2-14): the danger rating is worked out at most every ~101 ticks and only counts targets that
        // affect story danger; also require no hostile target at all (a set count), so a new raid ends the wait at once
        if (S.turretIdleScan && t.Faction == Faction.OfPlayer && t.Map is Map map && map.dangerWatcher.DangerRating == StoryDanger.None
            && map.attackTargetsCache.TargetsHostileToColony.Count == 0 && now - last < Math.Max(15, S.turretIdleTicks) && now >= last) return 2; // bugcheck: ok R2 also checks now >= last
        return 0;
    }

    /// <summary>For CeTurretStart: a CE turret off its beat whose search would be answered "no target" anyway.</summary>
    internal static bool CeOffBeat(Building_Turret t) => S.ceTurretIdleBeat && !t.IsHashIntervalTick(15) && NoSearch(t) != 0;

    public static void Postfix(Building_Turret __instance, LocalTargetInfo __result, bool __state)
    {
        if (!__state) return;
        Searches++;
        try
        {
            if (__result.IsValid) lastEmpty.Remove(__instance.thingIDNumber); // bugcheck: ok R1 cleared when the TickManager (game) changes
            else lastEmpty[__instance.thingIDNumber] = Find.TickManager.TicksGame; // bugcheck: ok R1 cleared when the TickManager (game) changes
        }
        catch { }
    }
}

/// <summary>
/// v1.0.58 (ADR-0091), part of the "idle CE turrets" trim. A Combat Extended turret decides on every tick whether to start shooting. For an
/// idle one that comes down to looking up its loaded projectile twice, a few checks, the search (already skipped off its beat) and forgetting
/// a target it doesn't have: 1.6 us, 6% of a quiet tick for the 78 turrets of the player's colony. Off the beat none of it can change anything,
/// except that a manned turret somebody just unloaded asks for ammo up to 14 ticks later. Only the class itself: turrets with a
/// search of their own (CE's point defence) keep deciding every tick. Compiled against CE; only touched while CE is loaded.
/// </summary>
public static class CeTurretStart
{
    private static bool aside = true;

    public static void Apply(HarmonyLib.Harmony h)
    {
        var m = AccessTools.DeclaredMethod(typeof(CombatExtended.Building_TurretGunCE), nameof(CombatExtended.Building_TurretGunCE.TryStartShootSomething));
        if (!TurretIdle.CeTurretPatched || LateChecks.Others(m).Count > 0) return; // the search alone still keeps the beat
        CeCompat.Prepare(typeof(CeTurretStart), nameof(Prefix));
        h.Patch(m, prefix: new HarmonyMethod(typeof(CeTurretStart), nameof(Prefix)) { priority = Priority.First });
        aside = false;
        LateChecks.Add("CE turret decision", () => aside |= LateChecks.Others(m).Count > 0);
    }

    public static bool Prefix(CombatExtended.Building_TurretGunCE __instance, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        var t = __instance;
        try
        {
            if (aside || t.currentTargetInt.IsValid || t.burstWarmupTicksLeft > 0 || t.globalTargetInfo.IsValid || t.targetingWorldMap
                || t.GetType() != typeof(CombatExtended.Building_TurretGunCE) || !TurretIdle.CeOffBeat(t)) return true;
        }
        catch { return true; }
        TurretIdle.CeDecisionSkips++;
        return false;
    }
}
