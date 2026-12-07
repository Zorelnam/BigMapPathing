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
    public static readonly List<string> Found = new();

    public static void CheckWhenLoaded() => LongEventHandler.ExecuteWhenFinished(() =>
    {
        try { Check(); }
        catch (System.Exception e) { Log.Warning($"[BigMapPathing] Rewrite check failed (speed-ups unchanged): {e.Message}"); }
    });

    private static bool T(MethodBase? m, string what)
    {
        var info = m == null ? null : Harmony.GetPatchInfo(m);
        if (info == null) return false;
        var owners = info.Transpilers.Where(p => !p.owner.StartsWith("gabri.bigmappathing")).Select(p => p.owner).Distinct().ToList();
        if (owners.Count == 0) return false;
        Found.Add($"{what} (rewritten by {string.Join(", ", owners)})");
        return true;
    }

    private static void Check()
    {
        Found.Clear();
        PathSearch = T(AccessTools.Method(typeof(PathFinderJob), nameof(PathFinderJob.Execute)), "path search");
        Position = T(AccessTools.PropertySetter(typeof(Thing), nameof(Thing.Position)), "pawn moves (region move skip)");
        Mood = T(AccessTools.Method(typeof(SituationalThoughtHandler), "UpdateAllMoodThoughts"), "mood update");
        Beauty = T(AccessTools.Method(typeof(BeautyUtility), nameof(BeautyUtility.AverageBeautyPerceptible)), "beauty");
        Gas = T(AccessTools.Method(typeof(GasGrid), nameof(GasGrid.Tick)), "gas grid");
        Ice = T(AccessTools.Method(typeof(TempTerrainManager), nameof(TempTerrainManager.Tick)), "ice");
        NearCell = T(AccessTools.Method(typeof(CellFinder), nameof(CellFinder.TryFindRandomReachableCellNearPosition)), "nearby-cell search");
        SpawnedRemove = T(AccessTools.Method(typeof(ThingOwner<Thing>), "Remove", new[] { typeof(Thing) }), "spawned-things removal");
        ListRemove = T(AccessTools.Method(typeof(ListerThings), "RemoveSwap"), "thing list removal");
        // v0.80: two more methods an exact speed-up replaces (or skips whole)
        Overlays = T(AccessTools.Method(typeof(ThingOverlays), nameof(ThingOverlays.ThingOverlaysOnGUI)), "map labels");
        Conditions = T(AccessTools.Method(typeof(GameConditionManager), nameof(GameConditionManager.DoSteadyEffects)), "ground visits (game conditions)");
        bool res = false;
        foreach (var name in new[] { nameof(ReservationManager.IsReserved), nameof(ReservationManager.TryGetReserver), nameof(ReservationManager.FirstRespectedReserver),
                     nameof(ReservationManager.IsReservedAndRespected), nameof(ReservationManager.ReservedBy), nameof(ReservationManager.OnlyReservationsForJobDef),
                     nameof(ReservationManager.ReserversOf), nameof(ReservationManager.CanReserve), nameof(ReservationManager.CanReserveStack) })
            foreach (var m in typeof(ReservationManager).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Where(x => x.Name == name))
                res |= T(m, "reservations: " + name);
        Reservations = res;
        Log.Message(Found.Count == 0
            ? "[BigMapPathing] Rewrite check: no other mod rewrites a game method this mod replaces."
            : "[BigMapPathing] Rewrite check: these speed-ups stand aside so other mods' changes run: " + string.Join("; ", Found));
    }

    public static string Status => Found.Count == 0 ? "no other mod rewrites a method this mod replaces" : "standing aside for: " + string.Join("; ", Found);
}
