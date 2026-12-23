using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.89.1 (fourth review): when the game is left (back to the menu, or loading another save), RimWorld empties
/// every map and the world (MemoryUtility.ClearAllMapsAndWorld) so the old game can be freed. Several of our
/// classes remember "the game / map / tick manager we last saw" in a static field, to notice a change, and some
/// keep small static lists of things or regions between calls. Those references kept parts of the old game in
/// memory (the old tick manager still lists every ticking thing) until the new game happened to use that code,
/// which for rare paths (a deep drill, a starving animal) could be never. Right after the game's own clean-up,
/// these fields are emptied here. Every class already treats "nothing remembered" as "new game", so behaviour is
/// unchanged. Field names are checked at startup; a missing one is logged (a rename would otherwise go unnoticed).
/// </summary>
public static class GameReset
{
    // (class, static field): reassignable fields are set to null; readonly collections (ours) are emptied.
    private static readonly (Type type, string field)[] Fields =
    {
        (typeof(BillScan), "game"), (typeof(BillScan), "held"), (typeof(BillScan), "inner"), (typeof(BillScan), "seen"), (typeof(BillScan), "cands"), (typeof(BillScan), "pick"),
        (typeof(ItemAccessFast), "haveList"), (typeof(WorkScanFilter), "lists"), (typeof(DaRocks), "parked"),
        (typeof(HerdLod), "game"), (typeof(HerdLod), "off"), (typeof(HerdLod), "lastInterval"), (typeof(HerdLod), "driveBuf"), (typeof(HerdLod), "leaderOf"),
        (typeof(HerdLod), "herdOf"), (typeof(HerdLod), "napUntil"), (typeof(HerdLod), "napRecheck"), (typeof(HerdLod), "napBuf"), (typeof(HerdLod), "candidates"),
        (typeof(HerdLod), "assigned"), (typeof(HerdLod), "leaderBuf"),
        (typeof(IdeoTrims), "builtFor"),
        (typeof(SectionSpread), "game"),
        (typeof(PortraitThrottle), "game"), (typeof(PortraitThrottle), "last"), (typeof(PortraitThrottle), "counts"), (typeof(PortraitThrottle), "pending"), (typeof(PortraitThrottle), "buf"), (typeof(PortraitThrottle), "flashing"),
        (typeof(ApparelFast), "pawn"), (typeof(BillPrecheck), "checkPawn"), (typeof(BillScan), "lastOutside"), (typeof(BillScan), "existsYes"),
        (typeof(BillWake), "pending"), (typeof(BillWake), "buf"), (typeof(HerdLod), "buckets"), (typeof(HerdLod), "bucketPool"),
        (typeof(PawnPrewarm), "failed"), (typeof(WorkSkip), "searchingPawn"), (typeof(WorldPawnTrims), "mothballedAt"),
        (typeof(WanderJump), "game"), (typeof(WanderJump), "trips"),
        (typeof(WorkSkip), "lastGame"),
        (typeof(AutosaveRealTime), "game"),
        (typeof(BillWake), "game"), (typeof(BillWake), "sleeping"),
        (typeof(WorldPawnTrims), "mothGame"),
        (typeof(StarvingFoodScan), "memoGame"), (typeof(StarvingFoodScan), "emptyAt"), (typeof(StarvingFoodScan), "ctx"), (typeof(RefuelWake), "sleeping"), (typeof(PawnListReuse), "cached"), (typeof(ReqApparelFast), "cacheFor"), (typeof(ReqApparelFast), "cache"), (typeof(RefuelWake), "wakeDefs"), (typeof(RefuelWake), "buf"), (typeof(RefuelWake), "game"), (typeof(RefuelWake), "searching"), (typeof(StarvingFoodScan), "dietPawn"), (typeof(StarvingFoodScan), "dietRejects"), (typeof(StarvingFoodScan), "fromMate"), (typeof(StarvingFoodScan), "foundNear"), (typeof(StarvingFoodScan), "nearCheck"), (typeof(TestRunner), "map"), (typeof(TestRunner), "game"), (typeof(CalmAB), "game"),
        (typeof(HerdLod), "mateOf"), (typeof(HerdLod), "mateBuf"),
        (typeof(SmallFast), "memoWorld"), (typeof(SmallFast), "tileHasRock"), (typeof(SmallFast), "haveMemo"),
        (typeof(TurretIdle), "tmSeen"),
        (typeof(MapTrims), "lastTempMap"), (typeof(MapTrims), "lastTempState"),
        (typeof(PawnPrewarm), "lastMap"),
        (typeof(OverlayFast), "map"), (typeof(OverlayFast), "list"),
        (typeof(PlantBfs), "nbMap"), (typeof(PlantBfs), "regs"), (typeof(PlantBfs), "index"), (typeof(PlantBfs), "mine"), (typeof(PlantBfs), "theirs"),
        (typeof(WildlifeLod), "viewMap"), (typeof(WildlifeLod), "playerPos"), (typeof(WildlifeLod), "playerPosAt"),
        (typeof(ColonyFast), "oldRegions"), (typeof(ColonyFast), "newRegions"), (typeof(ColonyFast), "checkTouch"), (typeof(ColonyFast), "checkNear"), (typeof(ColonyFast), "countedThings"),
        (typeof(NearCellFast), "candidates"), (typeof(NearCellFast), "seen"),
        (typeof(SlowPathLog), "requests"),
        // 2026-12-11 review: these kept the old map (or its things and pawns) alive until the next game used them, so
        // the old 1000x1000 map stayed in memory while the next save loaded
        (typeof(NearThings), "current"), (typeof(FastGas), "lastGrid"), (typeof(FastGas), "lastState"), (typeof(DrawFast), "reachFor"),
        (typeof(PathHeatmap), "queue"), (typeof(SectionSpread), "waiting"), (typeof(MergeFast), "pendingCheck"), (typeof(HeldPawnsCache), "walked"), (typeof(StatProfiler), "seen"),
        // 2026-12-19 audit (A5, F19, G10): more statics that kept the left game alive until next used
        (typeof(WorkSkip), "keyed"), (typeof(WorkSkip), "until"), (typeof(IdeoTrims), "live"), 
        (typeof(SlowPathLog), "slow"), (typeof(LowerOrderMemo), "spawner"), (typeof(ReservationIndex), "lastRm"), (typeof(ReservationIndex), "lastIx"), (typeof(WorkScanFilter), "suckleMap"), (typeof(WorkScanFilter), "suckleList"), (typeof(ColonyFast), "lastCellsMap"), (typeof(ColonyFast), "lastCells"),
        (typeof(DroneStations), "slow"), (typeof(Beats), "stretched"), (typeof(WorldTrims), "lastPawn"), // v1.0.27
    };

    private static readonly List<FieldInfo> resolved = new();
    public static int Resets;

    public static void Apply(Harmony h)
    {
        var missing = new List<string>();
        foreach (var (t, f) in Fields)
        {
            var fi = t.GetField(f, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (fi == null) missing.Add(t.Name + "." + f); else resolved.Add(fi);
        }
        if (missing.Count > 0) Log.Warning("[BigMapPathing] Game reset: fields not found (renamed?): " + string.Join(", ", missing));
        h.Patch(AccessTools.Method(typeof(Verse.Profile.MemoryUtility), nameof(Verse.Profile.MemoryUtility.ClearAllMapsAndWorld)),
            postfix: new HarmonyMethod(typeof(GameReset), nameof(Postfix)));
        // v1.0.23 (audit A5, B10, C1-7, C2-1/D5): a map removed during play (quest site, ambush, camp, pocket map) is
        // not a game reset; caches holding it kept the whole map in memory until the game was left.
        h.Patch(AccessTools.Method(typeof(Game), nameof(Game.DeinitAndRemoveMap)),
            postfix: new HarmonyMethod(typeof(GameReset), nameof(MapRemoved_Postfix)));
    }

    public static int MapsForgotten;

    public static void MapRemoved_Postfix(Map map)
    {
        if (map == null) return;
        void T(string what, Action<Map> a) { try { a(map); } catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Map removal clean-up ({what}): {e.Message}", 77140502); } }
        T("held pawns", HeldPawnsCache.ForgetMap); T("map redraws", SectionSpread.ForgetMap); T("gas", FastGas.ForgetMap);
        T("ice", MapTrims.ForgetMap); T("plant walks", PlantBfs.ForgetMap); T("refuel", RefuelWake.ForgetMap);
        T("bill wake", BillWake.ForgetMap); T("bill search", BillScan.ForgetMap); T("graphics warm-up", PawnPrewarm.ForgetMap);
        T("work memory", WorkSkip.ForgetMap); T("labels", OverlayFast.ForgetMap); T("drawing", DrawFast.ForgetMap);
        T("wildlife", WildlifeLod.ForgetMap); T("near things", NearThings.ForgetMap); T("reservations", ReservationIndex.ForgetMap); T("cell caches", ColonyFast.ForgetMap); T("beat catch-up", Beats.ForgetMap);
        T("building question", _ => SmallFast.ForgetBuildings()); T("kept drawing", KeptDrawing.ForgetMap); T("drone stations", DroneStations.ForgetMap); T("people", _ => KeptPeople.Clear());
        MapsForgotten++;
    }

    public static void Postfix()
    {
        KeptDrawing.Clear(); // v1.0.59
        WorldTurns.Forget(); KeptPeople.Clear(); // v1.0.60
        XRay.GameLeft(); // v1.0.62
        try { EngineCheck.GameLeft(); } catch (Exception e) { Log.Warning("[BigMapPathing] Engine check: " + e.Message); } // v1.0.61
        try { CalmAB.GameLeft(); } catch (Exception e) { Log.Warning("[BigMapPathing] Calm A/B: " + e.Message); } // v1.0.34: puts your settings back
        foreach (var fi in resolved)
        {
            try
            {
                object? v = fi.GetValue(null);
                if (v == null) continue;
                if (fi.FieldType.IsValueType) continue;
                // A field that can be reassigned may point at the game's own object (e.g. one of its lists): only
                // forget it. Our own collections are readonly fields: empty those.
                if (!fi.IsInitOnly) { fi.SetValue(null, null); continue; }
                if (v is IList list) { if (!list.IsFixedSize) list.Clear(); }
                else if (v is IDictionary dict) dict.Clear();
                else if (v.GetType().GetMethod("Clear", Type.EmptyTypes) is MethodInfo clear) clear.Invoke(v, null);
            }
            catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Game reset: {fi.DeclaringType?.Name}.{fi.Name}: {e.Message}", 77140501); }
        }
        // v1.0.29 (audit F20): profiler windows start fresh in the next game (a higher TicksGame gave one window of
        // millions of ticks mixing the old game's tail and the loading)
        try { Profiler.ResetWindows(); ThingProfiler.ResetWindow(); StatProfiler.ResetWindow(); Stats.ResetWindow(); }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Game reset: profiler windows: {e.Message}", 77140503); }
        Resets++;
    }
}
