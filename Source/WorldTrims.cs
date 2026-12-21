using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.8 world-shrinking options and new ideas (all in settings):
///  - Wildlife population (%): scales the wild animal target the spawner aims for (it grows with map area).
///    Optional "remove excess now" button.
///  - Wild plant density (%): scales the wild plant density the regrowth system aims for.
///    Optional gradual thinning of existing wild plants down to the new target.
///  - Old corpse cleanup: wild animal corpses older than N days, off-screen, outside the home area
///    and not reserved by anyone are removed.
///  - Deep wildlife LOD: off-screen wild animals run their slower update (needs, mood, job expiry,
///    think checks) every N ticks instead of 15. These updates take a "delta", so rates stay the same.
/// </summary>
public static class WorldTrims
{
    // v1.0.33 (audit K13): hooked in only while on (UiHooks)
    public static void ApplyPopulation(Harmony h)
    {
        h.Patch(AccessTools.PropertyGetter(typeof(WildAnimalSpawner), "DesiredTotalAnimalWeight"),
            postfix: new HarmonyMethod(typeof(WorldTrims), nameof(DesiredAnimalWeight_Postfix)));
        h.Patch(AccessTools.PropertyGetter(typeof(WildPlantSpawner), nameof(WildPlantSpawner.CurrentPlantDensityFactor)),
            postfix: new HarmonyMethod(typeof(WorldTrims), nameof(PlantDensity_Postfix)));
    }

    public static void ApplyEdgePlants(Harmony h)
    {
        plantSpawnerMapRef = AccessTools.FieldRefAccess<WildPlantSpawner, Map>("map");
        h.Patch(AccessTools.Method(typeof(WildPlantSpawner), "CheckSpawnWildPlantAt"),
            prefix: new HarmonyMethod(typeof(WorldTrims), nameof(CheckSpawn_Prefix)));
    }

    /// <summary>Deep LOD and herd followers: longer update intervals, and the beats they missed caught up.</summary>
    public static void ApplyDeepRate(Harmony h)
    {
        h.Patch(AccessTools.PropertyGetter(typeof(Pawn), nameof(Pawn.UpdateRateTicks)),
            postfix: new HarmonyMethod(typeof(WorldTrims), nameof(UpdateRate_Postfix)));
        h.Patch(AccessTools.PropertyGetter(typeof(Thing), "MaxTickIntervalRate"),
            postfix: new HarmonyMethod(typeof(WorldTrims), nameof(MaxRate_Postfix)));
        h.Patch(AccessTools.Method(typeof(Pawn), "TickInterval", new[] { typeof(int) }), // v1.0.27: audit D1
            postfix: new HarmonyMethod(typeof(Beats), nameof(Beats.TickInterval_Postfix)));
    }

    // ---------------- Wildlife population ----------------
    public static void DesiredAnimalWeight_Postfix(ref float __result)
    {
        int pct = BigMapPathingMod.Settings.wildlifePct;
        if (pct < 100) __result *= pct / 100f;
    }

    private static float Weight(WildAnimalSpawner s, string prop) =>
        (float)(AccessTools.PropertyGetter(typeof(WildAnimalSpawner), prop).Invoke(s, null) ?? 0f);

    /// <summary>Removes off-screen wild animals farthest from the colony until the ecosystem is at its target.</summary>
    public static int RemoveExcessWildlife(Map map)
    {
        var spawner = map.wildAnimalSpawner;
        float desired = Weight(spawner, "DesiredTotalAnimalWeight");
        float current = Weight(spawner, "CurrentTotalAnimalWeight");
        if (current <= desired) return 0;

        var colony = map.mapPawns.FreeColonistsSpawned.Select(p => p.Position).ToList();
        float Dist(Pawn p) => colony.Count == 0 ? 0f : colony.Min(c => (float)(c - p.Position).LengthHorizontalSquared);

        var candidates = map.mapPawns.AllPawnsSpawned
            .Where(p => p.Faction == null && p.RaceProps.Animal && !p.Dead && !p.InMentalState && !WildlifeLod.IsOnScreen(p)
                        && !Find.Selector.IsSelected(p) && !map.reservationManager.IsReservedByAnyoneOf(p, Faction.OfPlayer)
                        && !map.designationManager.HasMapDesignationOn(p)
                        && Verse.AI.Group.LordUtility.GetLord(p) == null && (p.questTags == null || p.questTags.Count == 0)) // v1.0.27 (audit D26a): herd migrations, quest animals
            .OrderByDescending(Dist)
            .ToList();
        int removed = 0;
        foreach (var p in candidates)
        {
            if (current <= desired) break;
            current -= p.kindDef.ecoSystemWeight;
            p.Destroy(DestroyMode.Vanish);
            removed++;
        }
        return removed;
    }

    // ---------------- Wild plant density ----------------
    public static void PlantDensity_Postfix(ref float __result)
    {
        int pct = BigMapPathingMod.Settings.plantPct;
        if (pct < 100 && !BigMapPathingMod.Settings.plantEdgeFirst) __result *= pct / 100f;
    }

    // ---------------- Edge-first plant layout (v0.11) ----------------
    // Plants keep full vanilla density in a centered square and fade to none toward the map edge.
    // The square is sized so the whole map ends up with plantPct% of vanilla's plants.
    private const float EdgeFade = 0.15f; // fade band, as a fraction of the distance center→edge
    private static int cachedPct = -1;
    private static float coreR = 1f;

    /// <summary>0 = map edge ... 1 = center, as "square rings" (distance to the nearest edge).</summary>
    private static float Ring(IntVec3 c, Map map)
    {
        float hx = (map.Size.x - 1) / 2f, hz = (map.Size.z - 1) / 2f;
        float tx = Math.Abs(c.x - hx) / Math.Max(1f, hx), tz = Math.Abs(c.z - hz) / Math.Max(1f, hz);
        return Math.Max(tx, tz); // 0 at center, 1 at edge
    }

    private static float WeightAtT(float t, float r) =>
        t <= r ? 1f : t >= r + EdgeFade ? 0f : 1f - (t - r) / EdgeFade;

    private static float CoreRadius(int pct)
    {
        if (pct == cachedPct) return coreR;
        float target = pct / 100f, lo = 0f, hi = 1f;
        for (int it = 0; it < 40; it++)
        {
            float r = (lo + hi) / 2f, avg = 0f;
            const int N = 2000; // fraction of cells with ring <= t is t^2 → density 2t dt
            for (int k = 0; k < N; k++) { float t = (k + 0.5f) / N; avg += WeightAtT(t, r) * 2f * t / N; }
            if (avg < target) lo = r; else hi = r;
        }
        cachedPct = pct;
        coreR = (lo + hi) / 2f;
        return coreR;
    }

    /// <summary>Chance (0..1) that a wild plant is allowed at this cell in edge-first mode.</summary>
    public static float EdgeWeight(IntVec3 c, Map map)
    {
        int pct = BigMapPathingMod.Settings.plantPct;
        if (pct >= 100) return 1f;
        return WeightAtT(Ring(c, map), CoreRadius(pct));
    }

    // Prefix on WildPlantSpawner.CheckSpawnWildPlantAt(IntVec3 c, ...): no regrowth near the edges.
    public static bool CheckSpawn_Prefix(WildPlantSpawner __instance, IntVec3 c, ref bool __result, bool __runOriginal)
    {
        if (!__runOriginal) return false;
        var s = BigMapPathingMod.Settings;
        if (!s.plantEdgeFirst || s.plantPct >= 100 || !ErrorGuards.PlantEdge.Active) return true;
        try
        {
            Map? map = plantSpawnerMapRef?.Invoke(__instance);
            if (map == null) return true;
            float w = EdgeWeight(c, map);
            if (w >= 1f || (w > 0f && CellKeep(c) < w)) return true;
            __result = false;
            return false;
        }
        catch (System.Exception e) { return ErrorGuards.PlantEdge.Failed(e); } // v1.0.33 (K5): an error in our code switches it off; the game's code runs
    }

    public static AccessTools.FieldRef<WildPlantSpawner, Map>? plantSpawnerMapRef;

    /// <summary>Fixed pseudo-random 0..1 per cell, so regrowth and thinning agree on which fade-band cells keep plants.</summary>
    private static float CellKeep(IntVec3 c)
    {
        uint hsh = (uint)(c.x * 73856093) ^ (uint)(c.z * 19349663) ^ 0x9E3779B9u;
        hsh ^= hsh >> 16; hsh *= 0x7FEB352Du; hsh ^= hsh >> 15; hsh *= 0x846CA68Bu; hsh ^= hsh >> 16;
        return (hsh & 0xFFFFFF) / 16777216f;
    }

    private sealed class ThinState { public int cursor; public int ring; public int lastCheckTick = -99999; public bool active; public int passRemoved; public int idleUntil; }
    // v0.35.3: keyed by the Map object; map numbers repeat between saves, which carried an old save's
    // schedule (in its tick numbers) into the loaded one and could pause thinning for a long time.
    private static readonly ConditionalWeakTable<Map, ThinState> thin = new();
    public static long PlantsThinned;
    public static string ThinStatus = "idle";

    private static bool IsWildPlant(Plant p, Map map)
    {
        if (p.sown) return false;
        if (map.zoneManager.ZoneAt(p.Position) is Zone_Growing) return false;
        if (map.areaManager.Home[p.Position]) return false;
        // v1.0.27 (audit D6): only plants the game regrows here; special ones (anima tree, Gauranlen, quest plants) never come back
        if (!p.def.plant.cavePlant && map.Biome.CommonalityOfPlant(p.def) <= 0f) return false;
        return true;
    }

    /// <summary>Called once per map tick. Removes a few wild plants per tick while the map is above its plant target.</summary>
    private static void ThinTick(Map map)
    {
        var s = BigMapPathingMod.Settings;
        if (!s.thinExistingPlants || s.plantPct >= 100) return;
        var st = thin.GetValue(map, _ => new ThinState());

        int now = Find.TickManager.TicksGame;
        // v0.25.2: CurrentWholeMapNumDesiredPlants walks every cell of the map (~45 ms on 1000x1000). It ran
        // every 600 ticks (every ~1.5 s at 450 TPS) and was the "50 ms MapPostTick" hitch. Edge-first mode
        // never uses the answer; even-thinning mode now asks every 5000 ticks.
        if (!s.plantEdgeFirst && now - st.lastCheckTick >= 5000) // bugcheck: ok R2 state belongs to this Map object, whose clock only moves forward
        {
            st.lastCheckTick = now;
            float desired = map.wildPlantSpawner.CurrentWholeMapNumDesiredPlants;
            int have = map.listerThings.ThingsInGroup(ThingRequestGroup.Plant).Count;
            st.active = desired > 0 && have > desired * 1.05f;
            ThinStatus = st.active ? $"thinning: {have:N0} plants, target ~{desired:N0}" : $"at target: {have:N0} plants, target ~{desired:N0}";
        }
        if (s.plantEdgeFirst)
        {
            // Edge-first: clear plants that aren't allowed near the edge regardless of the map total
            // (an evenly thinned map can be under target overall and still have a full edge).
            if (now >= st.idleUntil) ThinEdgeFirst(map, st);
            ThinStatus = now < st.idleUntil ? "edges clear, rechecking every ~40 s of game time" : $"clearing edges inward ({st.passRemoved:N0} removed this pass)";
            return;
        }
        if (!st.active) return;

        float removeChance = 1f - s.plantPct / 100f;
        int area = map.Area;
        int removed = 0, budget = s.thinPerTick;
        for (int i = 0; i < 400 && removed < budget; i++)
        {
            if (st.cursor >= area) st.cursor = 0;
            IntVec3 c = map.cellsInRandomOrder.Get(st.cursor++);
            Plant? plant = c.GetPlant(map);
            if (plant == null || !IsWildPlant(plant, map) || WildlifeLod.IsOnScreen(map, c)) continue;
            if (map.reservationManager.IsReservedByAnyoneOf(plant, Faction.OfPlayer) || map.designationManager.HasMapDesignationOn(plant)) continue;
            if (!Rand.Chance(removeChance)) continue;
            plant.Destroy(DestroyMode.Vanish);
            removed++;
        }
        PlantsThinned += removed;
    }

    /// <summary>
    /// Walks square rings from the map edge inward and removes wild plants that the edge-first
    /// layout doesn't allow there (all of them in the outer band, some in the fade band). When it
    /// reaches the full-density core it starts again at the edge.
    /// </summary>
    private static void ThinEdgeFirst(Map map, ThinState st)
    {
        var s = BigMapPathingMod.Settings;
        int w = map.Size.x, h = map.Size.z;
        int maxRing = (Math.Min(w, h) - 1) / 2;
        float r = CoreRadius(s.plantPct);
        int removed = 0, budget = s.thinPerTick;
        for (int visited = 0; visited < 1500 && removed < budget; visited++)
        {
            if (st.ring > maxRing)
            {
                // v0.35.4: walked every ring without reaching full density: that pass is done too.
                if (st.passRemoved == 0) st.idleUntil = Find.TickManager.TicksGame + 2500;
                st.passRemoved = 0; st.ring = 0; st.cursor = 0;
                break;
            }
            int k = st.ring;
            int x0 = k, z0 = k, x1 = w - 1 - k, z1 = h - 1 - k;
            int rw = x1 - x0, rh = z1 - z0;
            int perimeter = (rw <= 0 || rh <= 0) ? Math.Max(1, (rw + 1) * (rh + 1)) : 2 * (rw + rh);
            if (st.cursor >= perimeter) { st.ring++; st.cursor = 0; continue; }
            IntVec3 c = RingCell(x0, z0, rw, rh, st.cursor++);
            float wt = WeightAtT(Ring(c, map), r);
            if (wt >= 1f)
            {
                // Reached the full-density core: one pass done.
                if (st.passRemoved == 0) st.idleUntil = Find.TickManager.TicksGame + 2500;
                st.passRemoved = 0; st.ring = 0; st.cursor = 0;
                break;
            }
            Plant? plant = c.GetPlant(map);
            if (plant == null || !IsWildPlant(plant, map) || WildlifeLod.IsOnScreen(map, c)) continue;
            if (map.reservationManager.IsReservedByAnyoneOf(plant, Faction.OfPlayer) || map.designationManager.HasMapDesignationOn(plant)) continue;
            if (wt > 0f && CellKeep(c) < wt) continue;
            plant.Destroy(DestroyMode.Vanish);
            removed++;
            st.passRemoved++;
        }
        PlantsThinned += removed;
        ThinRing = st.ring;
    }

    public static int ThinRing;

    private static IntVec3 RingCell(int x0, int z0, int rw, int rh, int i)
    {
        if (rw <= 0 || rh <= 0) return new IntVec3(x0 + (rw <= 0 ? 0 : i), 0, z0 + (rw <= 0 ? i : 0));
        if (i < rw) return new IntVec3(x0 + i, 0, z0);                 // bottom, left→right
        i -= rw;
        if (i < rh) return new IntVec3(x0 + rw, 0, z0 + i);            // right, bottom→top
        i -= rh;
        if (i < rw) return new IntVec3(x0 + rw - i, 0, z0 + rh);       // top, right→left
        i -= rw;
        return new IntVec3(x0, 0, z0 + rh - i);                         // left, top→bottom
    }

    // ---------------- Old corpse cleanup ----------------
    public static long CorpsesRemoved;

    private static void CorpseTick(Map map)
    {
        int days = BigMapPathingMod.Settings.corpseCleanupDays;
        if (days <= 0) return;
        if ((Find.TickManager.TicksGame + map.uniqueID) % 2500 != 0) return;
        int minAge = days * GenDate.TicksPerDay;
        var corpses = map.listerThings.ThingsInGroup(ThingRequestGroup.Corpse);
        var doomed = new List<Thing>();
        for (int i = 0; i < corpses.Count; i++)
        {
            if (corpses[i] is not Corpse corpse || !corpse.Spawned) continue;
            Pawn inner = corpse.InnerPawn;
            if (inner == null || !inner.RaceProps.Animal || inner.Faction != null) continue;
            if (corpse.Age < minAge) continue;
            if (map.areaManager.Home[corpse.Position] || WildlifeLod.IsOnScreen(map, corpse.Position)) continue;
            if (map.reservationManager.IsReservedByAnyoneOf(corpse, Faction.OfPlayer) || map.designationManager.HasMapDesignationOn(corpse)) continue;
            if (corpse.holdingOwner != null && corpse.ParentHolder is not Map) continue;
            if (corpse.IsInAnyStorage()) continue; // v0.35.4: hunted animals kept in a stockpile or freezer outside the home area
            doomed.Add(corpse);
        }
        foreach (var t in doomed) t.Destroy(DestroyMode.Vanish);
        CorpsesRemoved += doomed.Count;
    }

    public static void MapPostTick_Postfix(Map __instance)
    {
        try { ThinTick(__instance); }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Plant thinning failed: {e}", 77140301); }
        try { CorpseTick(__instance); }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Corpse cleanup failed: {e}", 77140302); }
        if (Verify.On || BigMapPathingMod.Settings.selfChecks) Verify.MapTick(__instance); // v1.0.23: also with self-checks (audit A8)
        try { HerdLod.MapTick(__instance); }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Herd simulation failed, herds released: {e}", 77140441); HerdLod.ReleaseAll(); }
        try { DaRocks.MapTick(__instance); }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Dark Ages rocks failed: {e}", 77140502); }
        try { WanderJump.MapTick(__instance); }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] Wander jumps failed, trips handed back: {e}", 77140463); try { WanderJump.FinishAll(); } catch { } }
    }

    // ---------------- Deep wildlife LOD (slower TickInterval off-screen) ----------------
    private static bool DeepEligible(Pawn p)
    {
        if (!p.Spawned || p.InMentalState || p.Downed) return false;
        var s = BigMapPathingMod.Settings;
        var f = p.Faction;
        if (f == null)
        {
            if (!p.RaceProps.Animal) return false;
        }
        else if (f.IsPlayer)
        {
            // Colony animals (opt-in). Never colonists, mechs or anything drafted.
            if (!s.deepColonyAnimals || !p.RaceProps.Animal || p.Drafted) return false;
        }
        else
        {
            // Visitors, traders, allied/neutral factions (opt-in). Never anyone hostile to the player.
            if (!s.deepOthers || f.HostileTo(Faction.OfPlayer) || p.IsPrisoner || p.HostFaction != null) return false;
        }
        return !WildlifeLod.IsOnScreen(p);
    }

    // Pawn.UpdateRateTicks (animals: 15) decides how often TickInterval runs; MaxTickIntervalRate caps it (15).
    // Thing.DoTick reads both every tick, one right after the other: v1.0.27 (audit D14) works the answer out once.
    private static Pawn? lastPawn;
    private static int lastTick = -1, lastDeep;

    private static int Deep(Pawn p)
    {
        int now = Find.TickManager.TicksGame;
        if (ReferenceEquals(p, lastPawn) && now == lastTick) return lastDeep;
        int baseInterval = BigMapPathingMod.Settings.deepWildInterval;
        int deep = baseInterval <= 15 ? 0 : (int)(baseInterval * Adaptive.DeepFactor);
        if (deep != 0 && !DeepEligible(p)) deep = 0;
        if (deep > 60) Beats.Mark(p); // v1.0.27 (audit D1): its long interval update also runs the need/hediff-giver beats it missed
        lastPawn = p; lastTick = now; lastDeep = deep;
        return deep;
    }

    public static void UpdateRate_Postfix(Pawn __instance, ref int __result)
    {
        if (HerdLod.Any && HerdLod.IsFollower(__instance)) { if (__result < HerdLod.FollowerInterval) __result = HerdLod.FollowerInterval; return; }
        if (BigMapPathingMod.Settings.deepWildInterval <= 15) return;
        int deep = Deep(__instance);
        if (deep > __result) __result = deep;
    }

    public static void MaxRate_Postfix(Thing __instance, ref int __result)
    {
        if (HerdLod.Any && __instance is Pawn hp && HerdLod.IsFollower(hp)) { if (__result < HerdLod.FollowerInterval) __result = HerdLod.FollowerInterval; return; }
        if (BigMapPathingMod.Settings.deepWildInterval <= 15) return;
        if (__instance is Pawn p) { int deep = Deep(p); if (deep > __result) __result = deep; }
    }
}
