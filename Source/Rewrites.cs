using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace BigMapPathing;

/// <summary>
/// v0.74 (full review). Several speed-ups replace a game method outright (their prefix returns false). If another mod
/// rewrites one of those methods (a Harmony transpiler), that mod's change would silently never run. Checked once, after
/// every mod has loaded: where another mod rewrites the method, our replacement stands aside and the game's method (with
/// that mod's change) runs as usual. Listed in the log and on the Overview tab.
/// </summary>
public static class Rewrites
{
    public static bool PathSearch, Position, Mood, Beauty, Gas, Ice, NearCell, SpawnedRemove, ListRemove, Reservations, Overlays, Conditions;
    /// <summary>v0.94.4: another mod changes the game's nearest-of-a-list search (GenClosest.ClosestThing_Global or its
    /// local Process function; True Levels measures distance across levels there). Our nearest-first food search stands aside.</summary>
    public static bool NearestList;
    /// <summary>v0.94.4: another mod changes the game's region walk (RegionTraverser; True Levels adds its stair links
    /// there). Our replayed plant-spawn walks stand aside.</summary>
    public static bool RegionWalk;
    /// <summary>v0.94.4: another mod has a prefix or transpiler on Pawn_PathFollower.StartPath (As Above So Below II
    /// reroutes trips between levels there). Wander trips in one jump stand aside.</summary>
    public static bool StartPath;
    public static readonly List<string> Found = new();
    private static string lastLogged = "";

    public static void CheckWhenLoaded()
    {
        LongEventHandler.ExecuteWhenFinished(Run);
        LateChecks.Add("rewritten methods", Run); // again at game start: mods with startup classes patch after loading
    }

    private static void Run()
    {
        try { Check(); }
        catch (System.Exception e) { Log.Warning($"[BigMapPathing] Rewrite check failed (speed-ups unchanged): {e.Message}"); }
    }

    // any patch kinds listed (true = also prefixes; postfixes/finalizers never matter here)
    private static bool A(IEnumerable<MethodBase> ms, string what, bool prefixes)
    {
        var owners = new List<string>();
        foreach (var m in ms)
        {
            var info = Harmony.GetPatchInfo(m);
            if (info == null) continue;
            var ps = prefixes ? info.Transpilers.Concat(info.Prefixes) : info.Transpilers;
            owners.AddRange(ps.Select(p => p.owner).Where(o => !o.StartsWith("gabri.bigmappathing")));
        }
        owners = owners.Distinct().ToList();
        if (owners.Count == 0) return false;
        string line = $"{what} (changed by {string.Join(", ", owners)})";
        if (!Found.Contains(line)) Found.Add(line);
        return true;
    }

    private static bool T(MethodBase? m, string what)
    {
        var info = m == null ? null : Harmony.GetPatchInfo(m);
        if (info == null) return false;
        var owners = info.Transpilers.Where(p => !p.owner.StartsWith("gabri.bigmappathing")).Select(p => p.owner).ToList();
        owners.AddRange(SkippedBehindOurs(info));
        owners = owners.Distinct().ToList();
        if (owners.Count == 0) return false;
        string line = $"{what} (rewritten by {string.Join(", ", owners)})";
        if (!Found.Contains(line)) Found.Add(line);
        return true;
    }

    /// <summary>v1.0.23 (audit A2, A17): other mods' prefixes that Harmony would not run when our replacing prefix
    /// skips the method. This Harmony skips a later prefix entirely once one returned false if it returns bool or
    /// takes a by-ref, out or reference-type argument (MethodCreator.AffectsOriginal, checked in 0Harmony 3.0). Our
    /// replacing prefixes now run at Priority.Low so ordinary prefixes come first; anything sorted after ours that
    /// Harmony would skip makes us stand aside.</summary>
    private static IEnumerable<string> SkippedBehindOurs(HarmonyLib.Patches info)
    {
        Patch? ours = null;
        foreach (var p in info.Prefixes)
            if (p.owner.StartsWith("gabri.bigmappathing") && p.PatchMethod.ReturnType == typeof(bool) && (ours == null || Before(p, ours))) ours = p;
        if (ours == null) yield break;
        foreach (var p in info.Prefixes)
        {
            if (p.owner.StartsWith("gabri.bigmappathing") || !Before(ours, p)) continue;
            if (AffectsOriginal(p.PatchMethod)) yield return p.owner + " (its prefix runs after ours)";
        }
    }

    internal static bool Before(Patch a, Patch b) => a.priority != b.priority ? a.priority > b.priority : a.index < b.index;

    internal static bool AffectsOriginal(MethodInfo fix)
    {
        if (fix.ReturnType == typeof(bool)) return true;
        foreach (var par in fix.GetParameters())
        {
            if (par.Name == "__instance" || par.Name == "__state" || par.Name == "__originalMethod") continue;
            if (par.IsOut || par.ParameterType.IsByRef || !par.ParameterType.IsValueType) return true;
        }
        return false;
    }

    private static void Check()
    {
        // v1.0.23 (audit A19): flags and reasons only accumulate. The checks now re-run at every load (A6); a flag that
        // went back off could switch a speed-up on mid-session (e.g. list removal with a stale index).
        PathSearch |= T(AccessTools.Method(typeof(PathFinderJob), nameof(PathFinderJob.Execute)), "path search");
        Position |= T(AccessTools.PropertySetter(typeof(Thing), nameof(Thing.Position)), "pawn moves (region move skip)");
        Mood |= T(AccessTools.Method(typeof(SituationalThoughtHandler), "UpdateAllMoodThoughts"), "mood update");
        Beauty |= T(AccessTools.Method(typeof(BeautyUtility), nameof(BeautyUtility.AverageBeautyPerceptible)), "beauty");
        Gas |= T(AccessTools.Method(typeof(GasGrid), nameof(GasGrid.Tick)), "gas grid");
        Ice |= T(AccessTools.Method(typeof(TempTerrainManager), nameof(TempTerrainManager.Tick)), "ice");
        NearCell |= T(AccessTools.Method(typeof(CellFinder), nameof(CellFinder.TryFindRandomReachableCellNearPosition)), "nearby-cell search");
        SpawnedRemove |= T(AccessTools.Method(typeof(ThingOwner<Thing>), "Remove", new[] { typeof(Thing) }), "spawned-things removal");
        ListRemove |= T(AccessTools.Method(typeof(ListerThings), "RemoveSwap"), "thing list removal");
        // v0.80: two more methods an exact speed-up replaces (or skips whole)
        Overlays |= T(AccessTools.Method(typeof(ThingOverlays), nameof(ThingOverlays.ThingOverlaysOnGUI)), "map labels, unless that change only swaps the per-thing label call (checked when labels are first drawn)");
        Conditions |= T(AccessTools.Method(typeof(GameConditionManager), nameof(GameConditionManager.DoSteadyEffects)), "ground visits (game conditions)");
        bool res = false;
        foreach (var name in new[] { nameof(ReservationManager.IsReserved), nameof(ReservationManager.TryGetReserver), nameof(ReservationManager.FirstRespectedReserver),
                     nameof(ReservationManager.IsReservedAndRespected), nameof(ReservationManager.ReservedBy), nameof(ReservationManager.OnlyReservationsForJobDef),
                     nameof(ReservationManager.ReserversOf), nameof(ReservationManager.CanReserve), nameof(ReservationManager.CanReserveStack) })
            foreach (var m in typeof(ReservationManager).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Where(x => x.Name == name))
                res |= T(m, "reservations: " + name);
        Reservations |= res;
        // v0.94.4 (True Levels / As Above So Below II): code our own versions repeat instead of calling the game's.
        // Flags only ever go on: a speed-up that stood aside stays aside for the session.
        var global = AccessTools.Method(typeof(GenClosest), nameof(GenClosest.ClosestThing_Global));
        NearestList |= (global != null && T(global, "nearest-of-a-list search"))
            | A(LateChecks.HelpersOf(typeof(GenClosest), nameof(GenClosest.ClosestThing_Global)), "nearest-of-a-list search, its distance step", true);
        var walk = typeof(RegionTraverser).GetMethods(AccessTools.allDeclared).Where(m => m.Name == nameof(RegionTraverser.BreadthFirstTraverse)).Cast<MethodBase>().ToList();
        foreach (var nested in typeof(RegionTraverser).GetNestedTypes(AccessTools.all))
            walk.AddRange(nested.GetMethods(AccessTools.allDeclared));
        RegionWalk |= A(walk, "region walk", true);
        var start = AccessTools.Method(typeof(Pawn_PathFollower), nameof(Pawn_PathFollower.StartPath));
        StartPath |= start != null && A(new[] { start }, "starting a path", true);
        string now = string.Join("; ", Found);
        if (now == lastLogged) return;
        lastLogged = now;
        Log.Message(Found.Count == 0
            ? "[BigMapPathing] Rewrite check: no other mod rewrites a game method this mod replaces."
            : "[BigMapPathing] Rewrite check: these speed-ups stand aside so other mods' changes run: " + string.Join("; ", Found));
    }

    public static string Status => Found.Count == 0 ? "no other mod rewrites a method this mod replaces" : "standing aside for: " + string.Join("; ", Found);
}
