using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace BigMapPathing;

/// <summary>
/// v0.99.7 "can I hunt this animal?" stops at the first place to shoot from (exact; test 2026-12-09 21:42 on the working
/// test base with Combat Extended: a hunter's work search took 310 ms on average and up to 2.26 s, 14 times in 10 min).
///
/// The hunting job check (WorkGiver_HunterHunt.HasJobOnThing) asks CanFindHuntingPosition, which runs the game's full
/// "best place to shoot from" search (CastPositionFinder.TryFindCastPosition) and only uses its yes/no. That search
/// looks at every cell within the gun's range of the animal and, for each that passes the cheap tests, checks the line
/// of sight; with Combat Extended the range is long and the line-of-sight check is expensive, so thousands of checks.
///
/// The search answers "yes" exactly when at least one cell passes all its tests (the first such cell is always taken,
/// later ones only replace it with a better one). So inside CanFindHuntingPosition only, once a cell has been taken the
/// remaining cells are skipped: the same cells are looked at in the same order up to that point, the same answer comes
/// out. The hunt itself (the job driver) still searches for the best spot as before. The line-of-sight checks that are
/// skipped draw no random numbers (vanilla and Combat Extended). Self-check: now and then the full search runs too
/// (random state saved and restored around it) and must give the same answer. Stands aside if another mod patches the
/// hunting check or the position search.
/// </summary>
public static class HuntCheckFast
{
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    public static readonly Guard Guard = MakeGuard();
    public static bool Aside;
    public static string AsideBy = "";
    public static long Checks, CellsSkipped;

    /// <summary>v0.99.10: other mods' patches on the position search that were read and found compatible (Compatibility tab):
    /// owner -> the full names of the patch classes read. Any other patch from that owner still counts.</summary>
    public static readonly Dictionary<string, HashSet<string>> ReviewedSearchPatches = new();

    private static AccessTools.FieldRef<IntVec3>? bestSpot;
    private static MethodInfo? canFind;
    private static bool existenceOnly, stop, fullRun;

    private static Guard MakeGuard()
    {
        var g = Guard.Add("Hunting check stops at the first place to shoot from");
        g.StatusText = () => !S.fastHuntCheck ? "off in settings" : Aside ? "off: " + AsideBy
            : !g.Active ? "turned itself off: " + g.Tripped : S.selfChecks ? $"on, {g.Checks} self-checks passed" : "on (self-checks off)";
        return g;
    }

    public static string Status => Guard.StatusText!() + $", {Checks:N0} hunting checks, {CellsSkipped:N0} cells skipped";

    public static void Apply(Harmony h) => LongEventHandler.ExecuteWhenFinished(() =>
    {
        try
        {
            VmfCompat.Register();
            canFind = AccessTools.Method(typeof(WorkGiver_HunterHunt), "CanFindHuntingPosition");
            var tryFind = AccessTools.Method(typeof(CastPositionFinder), nameof(CastPositionFinder.TryFindCastPosition));
            var eval = AccessTools.Method(typeof(CastPositionFinder), "EvaluateCell");
            var pref = AccessTools.Method(typeof(CastPositionFinder), "CastPositionPreference");
            var bs = AccessTools.Field(typeof(CastPositionFinder), "bestSpot");
            if (canFind == null || tryFind == null || eval == null || bs == null) { Aside = true; AsideBy = "the game's code wasn't found"; return; }
            bestSpot = AccessTools.StaticFieldRefAccess<IntVec3>(bs);
            // the search itself may have other mods' prefixes that can't skip it (they only change the request, e.g.
            // Vanilla Expanded Framework widening the range for melee-range weapons): the first-cell stop is exact for
            // any request (v0.99.8)
            var watched = new MethodBase?[] { canFind, eval, pref };
            List<string> Foreign() => LateChecks.Others(watched).Concat(SearchOthers(tryFind)).Distinct().ToList();
            var others = Foreign();
            if (others.Count > 0) { Aside = true; AsideBy = "another mod patches it (" + string.Join(", ", others) + ")"; Log.Message("[BigMapPathing] Hunting check speed-up stands aside: " + AsideBy); return; }
            h.Patch(canFind, prefix: new HarmonyMethod(typeof(HuntCheckFast), nameof(Can_Prefix)) { priority = Priority.First },
                postfix: new HarmonyMethod(typeof(HuntCheckFast), nameof(Can_Postfix)) { priority = Priority.Last },
                finalizer: new HarmonyMethod(typeof(HuntCheckFast), nameof(Can_Finalizer)));
            h.Patch(eval, prefix: new HarmonyMethod(typeof(HuntCheckFast), nameof(Eval_Prefix)) { priority = Priority.First },
                postfix: new HarmonyMethod(typeof(HuntCheckFast), nameof(Eval_Postfix)) { priority = Priority.Last });
            LateChecks.Add("hunting check", () =>
            {
                if (Aside) return;
                var late = Foreign();
                if (late.Count == 0) return;
                Aside = true; AsideBy = "another mod patches it (" + string.Join(", ", late) + ")";
                Log.Message("[BigMapPathing] Hunting check speed-up stands aside (seen at game start): " + AsideBy);
            });
        }
        catch (Exception e) { Aside = true; AsideBy = "setup failed: " + e.Message; }
    });

    /// <summary>Owners of patches on the position search that could change how it works, leaving out prefixes that only
    /// change the request and the reviewed ones (prefixes only, from the exact class that was read).</summary>
    private static IEnumerable<string> SearchOthers(MethodBase tryFind)
    {
        var info = Harmony.GetPatchInfo(tryFind);
        foreach (var owner in LateChecks.OthersBeyondInputPrefixes(tryFind))
        {
            if (info != null && ReviewedSearchPatches.TryGetValue(owner, out var classes)
                && !info.Postfixes.Concat(info.Transpilers).Concat(info.Finalizers).Any(p => p.owner == owner)
                && info.Prefixes.Where(p => p.owner == owner).All(p => classes.Contains(p.PatchMethod.DeclaringType?.FullName ?? "")))
                continue;
            yield return owner;
        }
    }

    private static bool On => S.fastHuntCheck && !Aside && Guard.Active && UnityData.IsInMainThread;

    public static void Can_Prefix(bool __runOriginal)
    {
        if (!__runOriginal || fullRun || !On) return;
        existenceOnly = true; stop = false;
        Checks++;
    }

    public static void Can_Postfix(WorkGiver_HunterHunt __instance, Pawn hunter, Pawn animal, ref bool __result)
    {
        if (fullRun || !existenceOnly) return;
        existenceOnly = false; stop = false;
        if (!Guard.Due()) return;
        // self-check: the full search, with the random state put back afterwards
        bool full;
        Rand.PushState();
        fullRun = true;
        try { full = (bool)canFind!.Invoke(__instance, new object[] { hunter, animal }); }
        catch (Exception e) { Guard.Trip("self-check failed to run: " + (e.InnerException ?? e).Message); return; }
        finally { fullRun = false; Rand.PopState(); }
        if (full != __result)
        {
            Guard.Trip($"hunting check: stopped early said {(__result ? "yes" : "no")}, the full search {(full ? "yes" : "no")}");
            __result = full;
        }
    }

    public static Exception? Can_Finalizer(Exception? __exception)
    {
        if (!fullRun) { existenceOnly = false; stop = false; }
        return __exception;
    }

    public static bool Eval_Prefix(bool __runOriginal)
    {
        if (!__runOriginal) return false;
        if (existenceOnly && stop && !fullRun) { CellsSkipped++; return false; }
        return true;
    }

    public static void Eval_Postfix()
    {
        if (existenceOnly && !stop && !fullRun && bestSpot!().IsValid) stop = true;
    }
}
