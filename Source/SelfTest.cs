using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace BigMapPathing;

/// <summary>
/// v0.12.1 in-game self-test: checks each optimization against vanilla on the live map and writes
/// selftest.txt. Pure checks (no game state changes) except that pawn mood thoughts get recalculated.
/// </summary>
public static class SelfTest
{
    public static string LastSummary = "";
    public static string FilePath => Path.Combine(Path.GetDirectoryName(Stats.FilePath)!, "selftest.txt");

    private sealed class Report
    {
        public readonly StringBuilder sb = new();
        public int pass, fail, info;
        public void Pass(string name, string detail) { pass++; sb.AppendLine($"PASS  {name}: {detail}"); }
        public void Fail(string name, string detail) { fail++; sb.AppendLine($"FAIL  {name}: {detail}"); }
        public void Check(string name, bool ok, string detail) { if (ok) Pass(name, detail); else Fail(name, detail); }
        public void Info(string name, string detail) { info++; sb.AppendLine($"INFO  {name}: {detail}"); }
    }

    public static string Run()
    {
        var r = new Report();
        Map? map = Verse.Find.CurrentMap;
        r.sb.AppendLine($"BigMapPathing self-test {DateTime.Now:yyyy-MM-dd HH:mm:ss}, map {(map == null ? "-" : map.Size.x + "x" + map.Size.z)}, patches: {Patches.Status}");
        if (map == null) { r.Fail("map", "no current map"); return Finish(r); }
        var rng = new System.Random(12345);

        T("Path search (fast reset = vanilla)", () => Paths(map, rng, r));
        T("Reservations", () => Reservations(map, rng, r));
        T("Region membership", () => Regions(map, r));
        T("Beauty cache", () => Beauty(map, r));
        T("Storage cells", () => Storage(map, rng, r));
        T("Mood thoughts", () => Mood(map, r));
        T("Gas grid", () => Gas(map, r));
        T("Ice candidates", () => Ice(map, r));
        T("Text cache", () => TextSizes(r));
        T("Edge-first plants", () => Plants(map, r));
        T("Reachable cell near a spot", () => NearCells(map, rng, r));
        T("Outfit pick odds", () => { var (ok, d) = ApparelFast.Check(); r.Check("Outfit pick odds", ok, d); });
        T("Empty save grid checks", () => { var (ok, d) = SaveTrims.Check(); if (d != null) r.Check("Empty save grid checks", ok, d); });
        T("Counters", () => Counters(r));
        return Finish(r);

        void T(string name, Action a)
        {
            try { a(); }
            catch (Exception e) { r.Fail(name, "threw " + e.GetType().Name + ": " + e.Message); }
        }
    }

    private static string Finish(Report r)
    {
        LastSummary = $"Self-test: {r.pass} passed, {r.fail} failed ({DateTime.Now:HH:mm:ss}). Details: selftest.txt";
        r.sb.AppendLine(LastSummary);
        try { Stats.CreateDir(); File.WriteAllText(FilePath, r.sb.ToString()); } catch { }
        Log.Message("[BigMapPathing] " + LastSummary + "\n" + r.sb);
        return LastSummary;
    }

    // ---------- Pathfinding ----------
    private static void Paths(Map map, System.Random rng, Report r)
    {
        var s = BigMapPathingMod.Settings;
        Pawn? pawn = map.mapPawns.FreeColonistsSpawned.FirstOrDefault();
        if (pawn == null) { r.Info("path", "no colonist to test with"); return; }
        bool oldFast = s.fastReset, oldAware = FastSearch.SpeedAware, oldTerrain = FastSearch.TerrainAware, oldLong = FastSearch.LongTripColonist;
        double tSum = 0; int tN = 0, longN = 0; double longSum = 0, longMax = 0;
        int same = 0, diff = 0, tested = 0;
        double ratioSum = 0; int ratioN = 0;
        try
        {
            for (int k = 0; k < 400 && tested < 25; k++)
            {
                IntVec3 a = pawn.Position;
                IntVec3 b = CellFinder.RandomCell(map);
                if (!b.Standable(map) || !map.reachability.CanReach(a, b, PathEndMode.OnCell, TraverseParms.For(pawn))) continue;
                tested++;
                FastSearch.TerrainAware = false; FastSearch.LongTripColonist = false;
                s.fastReset = false; FastSearch.SpeedAware = false;
                var v = PathOf(map, a, b, pawn);
                s.fastReset = true; FastSearch.SpeedAware = false;
                var f = PathOf(map, a, b, pawn);
                FastSearch.SpeedAware = true;
                var aw = PathOf(map, a, b, pawn);
                FastSearch.TerrainAware = true; FastSearch.LongTripColonist = true;
                var tr = PathOf(map, a, b, pawn);
                if (v.cost > 0 && tr.cost > 0)
                {
                    double q = tr.cost / (double)v.cost;
                    if (Math.Max(Math.Abs(a.x - b.x), Math.Abs(a.z - b.z)) >= FastSearch.LongTripCells) { longSum += q; longN++; longMax = Math.Max(longMax, q); }
                    else { tSum += q; tN++; }
                }
                if (v.cost == f.cost && v.nodes.SequenceEqual(f.nodes)) same++; else diff++;
                if (v.cost > 0 && aw.cost > 0) { ratioSum += aw.cost / (double)v.cost; ratioN++; }
            }
        }
        finally { s.fastReset = oldFast; FastSearch.SpeedAware = oldAware; FastSearch.TerrainAware = oldTerrain; FastSearch.LongTripColonist = oldLong; }
        r.Check("Fast path search reset", diff == 0, $"{same}/{tested} trips identical to vanilla (path and cost)");
        if (ratioN > 0)
            r.Check("Speed-aware estimate (colonist)", ratioSum / ratioN < 1.0001, $"average path cost {ratioSum / ratioN:F4}x vanilla over {ratioN} trips (colonists should stay at 1.0000)");
        if (tN > 0)
            r.Check("Terrain-aware estimate (colonist, under 300 cells)", tSum / tN < 1.0001, $"average path cost {tSum / tN:F4}x vanilla over {tN} trips (should stay at 1.0000)");
        if (longN > 0)
            r.Check("Long-trip estimate (colonist, 300+ cells)", longSum / longN < 1.05, $"average path cost {longSum / longN:F4}x vanilla over {longN} trips, worst {longMax:F4}x (average should stay under 1.05)");
    }

    private static (float cost, List<IntVec3> nodes) PathOf(Map map, IntVec3 a, IntVec3 b, Pawn pawn)
    {
        PawnPath p = map.pathFinder.FindPathNow(a, b, pawn);
        try { return p.Found ? (p.TotalCost, new List<IntVec3>(p.NodesReversed)) : (-1f, new List<IntVec3>()); }
        finally { if (p.Found) p.ReleaseToPool(); }
    }

    // ---------- Reservations ----------
    private static void Reservations(Map map, System.Random rng, Report r)
    {
        var rm = map.reservationManager;
        var all = rm.ReservationsReadOnly;
        var targets = new List<LocalTargetInfo>();
        foreach (var res in all) targets.Add(res.Target);
        var things = map.listerThings.AllThings;
        for (int i = 0; i < 3000 && things.Count > 0; i++) targets.Add(things[rng.Next(things.Count)]);
        for (int i = 0; i < 1000; i++) targets.Add(CellFinder.RandomCell(map));
        Faction player = Faction.OfPlayer;
        int bad = 0;
        foreach (var t in targets)
        {
            bool expReserved = false; Pawn? expReserver = null;
            foreach (var res in all)
            {
                if (res.Target != t) continue;
                expReserved = true;
                if (expReserver == null && res.Claimant.Faction == player) expReserver = res.Claimant;
            }
            bool got = rm.IsReserved(t);
            bool gotR = rm.TryGetReserver(t, player, out Pawn reserver);
            if (got != expReserved || gotR != (expReserver != null) || (gotR && reserver != expReserver)) bad++;
        }
        r.Check("Reservation lookups", bad == 0, $"{targets.Count - bad}/{targets.Count} targets match a full scan ({all.Count} reservations on the map)");
    }

    // ---------- Regions ----------
    private static void Regions(Map map, Report r)
    {
        var touch = new List<Region>();
        var near = new List<Region>();
        int pawns = 0, missing = 0, extra = 0;
        foreach (Pawn p in map.mapPawns.AllPawnsSpawned.ToList())
        {
            if (!ListerThings.EverListable(p.def, ListerThingsUse.Region)) continue;
            pawns++;
            RegionListersUpdater.GetTouchableRegions(p, map, touch);
            RegionListersUpdater.GetTouchableRegions(p, map, near, allowAdjacentEvenIfCantTouch: true);
            foreach (var reg in touch) if (!reg.ListerThings.Contains(p)) missing++;
            foreach (var reg in near) if (!touch.Contains(reg) && reg.ListerThings.Contains(p)) extra++;
        }
        r.Check("Pawns listed in the right regions", missing == 0, $"{pawns} pawns: {missing} missing from a region they touch");
        if (extra == 0) r.Pass("No stale region entries", $"{pawns} pawns: none listed in a neighboring region they can't touch");
        else r.Info("Stale region entries", $"{extra} pawns are also listed in a neighboring region they can't touch (vanilla can leave these too after doors/walls change; harmless)");
    }

    // ---------- Beauty ----------
    private static void Beauty(Map map, Report r)
    {
        var s = BigMapPathingMod.Settings;
        bool old = s.fastBeauty;
        int n = 0, bad = 0; double maxDiff = 0;
        try
        {
            foreach (Pawn p in map.mapPawns.FreeColonistsSpawned.ToList())
            {
                s.fastBeauty = true;
                float a = BeautyUtility.AverageBeautyPerceptible(p.Position, map);
                float a2 = BeautyUtility.AverageBeautyPerceptible(p.Position, map); // second call uses the cache
                s.fastBeauty = false;
                float v = BeautyUtility.AverageBeautyPerceptible(p.Position, map);
                double d = Math.Max(Math.Abs(a - v), Math.Abs(a2 - v));
                maxDiff = Math.Max(maxDiff, d);
                n++;
                if (d > 1e-3) bad++;
            }
        }
        finally { s.fastBeauty = old; }
        r.Check("Beauty", bad == 0, $"{n} colonists, largest difference to vanilla {maxDiff:F5}");
    }

    // ---------- Storage ----------
    private static void Storage(Map map, System.Random rng, Report r)
    {
        var s = BigMapPathingMod.Settings;
        var method = AccessTools.Method(typeof(StoreUtility), "NoStorageBlockersIn");
        var items = map.listerThings.ThingsInGroup(ThingRequestGroup.HaulableEver);
        var cells = new List<IntVec3>();
        foreach (var sg in map.haulDestinationManager.AllGroupsListForReading) cells.AddRange(sg.CellsList);
        if (cells.Count == 0 || items.Count == 0) { r.Info("storage", "no stockpiles or items"); return; }
        bool old = s.fastStorageCells;
        int tested = 0, bad = 0;
        try
        {
            for (int i = 0; i < 2000; i++)
            {
                IntVec3 c = cells[rng.Next(cells.Count)];
                Thing t = items[rng.Next(items.Count)];
                s.fastStorageCells = true;
                bool fast = (bool)method.Invoke(null, new object[] { c, map, t })!;
                s.fastStorageCells = false;
                bool van = (bool)method.Invoke(null, new object[] { c, map, t })!;
                tested++;
                if (fast != van) bad++;
            }
        }
        finally { s.fastStorageCells = old; }
        r.Check("Storage cell checks", bad == 0, $"{tested - bad}/{tested} cell/item pairs match vanilla ({cells.Count} storage cells)");
    }

    // ---------- Mood ----------
    private static void Mood(Map map, Report r)
    {
        var s = BigMapPathingMod.Settings;
        var update = AccessTools.Method(typeof(SituationalThoughtHandler), "UpdateAllMoodThoughts");
        var cachedRef = AccessTools.FieldRefAccess<SituationalThoughtHandler, List<Thought_Situational>>("cachedThoughts");
        bool old = s.fastMood;
        int n = 0, bad = 0;
        try
        {
            foreach (Pawn p in map.mapPawns.FreeColonistsSpawned.ToList())
            {
                var h = p.needs?.mood?.thoughts?.situational;
                if (h == null) continue;
                s.fastMood = true; update.Invoke(h, null);
                int afterFast = cachedRef(h).Count;
                s.fastMood = false; update.Invoke(h, null);
                int afterVanilla = cachedRef(h).Count;
                n++;
                if (afterVanilla != afterFast) bad++; // vanilla found a thought the fast version missed
            }
        }
        finally { s.fastMood = old; }
        r.Check("Situational mood thoughts", bad == 0, $"{n} colonists: vanilla found nothing the fast update missed");
    }

    // ---------- Gas / ice ----------
    private static void Gas(Map map, Report r)
    {
        var (gasCells, missing, built) = FastGas.Coverage(map);
        if (!built) { r.Info("Gas grid", $"not active yet on this map ({gasCells} cells with gas)"); return; }
        r.Check("Gas grid", missing == 0, $"{gasCells} cells with gas, {missing} not tracked");
    }

    private static void Ice(Map map, Report r)
    {
        var (cand, missing, built) = FastIce.Coverage(map);
        if (!built) { r.Info("Ice", "not active yet on this map"); return; }
        r.Check("Ice candidates", missing == 0, $"{cand} water/ice cells, {missing} not in the candidate list");
    }

    // ---------- Text ----------
    private static void TextSizes(Report r)
    {
        var s = BigMapPathingMod.Settings;
        bool old = s.guiTextCache;
        int bad = 0, n = 0;
        var oldFont = Text.Font;
        try
        {
            foreach (GameFont f in new[] { GameFont.Tiny, GameFont.Small, GameFont.Medium })
            {
                Text.Font = f;
                foreach (string str in new[] { "Big Map Pathing", "<b>Bold</b> label with tags", "A longer line of text that will need to wrap when it is measured in a narrow box" })
                {
                    s.guiTextCache = true;
                    var a = Text.CalcSize(str); var a2 = Text.CalcSize(str);
                    float h = Text.CalcHeight(str, 120f), h2 = Text.CalcHeight(str, 120f);
                    s.guiTextCache = false;
                    var v = Text.CalcSize(str); float hv = Text.CalcHeight(str, 120f);
                    n++;
                    if (a != v || a2 != v || h != hv || h2 != hv) bad++;
                }
            }
        }
        finally { s.guiTextCache = old; Text.Font = oldFont; }
        r.Check("Text measurement cache", bad == 0, $"{n - bad}/{n} strings measure the same as vanilla");
    }

    // ---------- Plants ----------
    private static void Plants(Map map, Report r)
    {
        var s = BigMapPathingMod.Settings;
        if (!s.plantEdgeFirst || s.plantPct >= 100) { r.Info("Edge-first plants", "off"); return; }
        int sx = map.Size.x, sz = map.Size.z;
        float center = WorldTrims.EdgeWeight(new IntVec3(sx / 2, 0, sz / 2), map);
        float edge = WorldTrims.EdgeWeight(new IntVec3(0, 0, sz / 2), map);
        // Density of wild plants in the outer 5% band vs the middle 20%.
        int outerCells = 0, outerPlants = 0, midCells = 0, midPlants = 0;
        var rng = new System.Random(7);
        for (int i = 0; i < 40000; i++)
        {
            var c = new IntVec3(rng.Next(sx), 0, rng.Next(sz));
            float tx = Math.Abs(c.x - (sx - 1) / 2f) / ((sx - 1) / 2f), tz = Math.Abs(c.z - (sz - 1) / 2f) / ((sz - 1) / 2f);
            float t = Math.Max(tx, tz);
            bool plant = c.GetPlant(map) is Plant p && !p.sown;
            if (t > 0.95f) { outerCells++; if (plant) outerPlants++; }
            else if (t < 0.2f) { midCells++; if (plant) midPlants++; }
        }
        r.Check("Edge-first layout", center == 1f && edge == 0f, $"allowed density center {center:P0}, edge {edge:P0}");
        r.Info("Plants now", $"wild plants on {(midCells == 0 ? 0 : midPlants * 100.0 / midCells):F1}% of middle cells vs {(outerCells == 0 ? 0 : outerPlants * 100.0 / outerCells):F1}% of the outer edge band; thinning: {WorldTrims.ThinStatus}");
    }

    private static void NearCells(Map map, System.Random rng, Report r)
    {
        Pawn? pawn = map.mapPawns.FreeColonistsSpawned.FirstOrDefault();
        if (pawn == null) { r.Info("near cell", "no colonist to test with"); return; }
        var (same, tested, invalid) = NearCellFast.Compare(map, pawn, rng);
        r.Check("Reachable cell near a spot", same == tested && invalid == 0, $"{same}/{tested} spots found/not found same as vanilla, {invalid} invalid results");
    }

    private static void Counters(Report r)
    {
        r.Info("Counters", $"wildlife light ticks {WildlifeLod.LightTicks + WildlifeLod.LightTicksMoving:N0}, hostile light ticks {WildlifeLod.HostileLightTicks:N0}, downed-animal light ticks {WildlifeLod.DownedLightTicks:N0}, path searches {Stats.LifetimeSearches:N0} (fast {Stats.LifetimeFast:N0}), " +
            $"reservations answered fast {ReservationIndex.FastAnswers:N0}, region moves skipped {ColonyFast.RegionMovesSkipped:N0}, beauty cached {ColonyFast.BeautyHits:N0}/{ColonyFast.BeautyMisses:N0}, " +
            $"full storage cells skipped {ColonyFast.StoreHits:N0}, work candidates rejected early {ColonyFast.WorkPrechecksRejected:N0}, text cached {TextCache.Hits:N0}/{TextCache.Misses:N0}, " +
            $"gas ticks {FastGas.Ticks:N0}, ice ticks {FastIce.Ticks:N0}, plants thinned {WorldTrims.PlantsThinned:N0}, corpses removed {WorldTrims.CorpsesRemoved:N0}, spawned removals {FastSpawnedRemove.FastRemovals:N0}, near-cell searches {NearCellFast.FastCalls:N0}, outfit picks {ApparelFast.Picks:N0}, idle ideology ticks skipped {IdeoTrims.Skipped:N0}, empty save grids skipped {SaveTrims.Skipped:N0}, full-snow skips {WinterTrims.SnowSkips:N0}, off-screen particles skipped {WinterTrims.FleckSkips:N0}");
    }
}
