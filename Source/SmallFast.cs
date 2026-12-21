using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.84 three small exact speed-ups (ideas from Missile Girl, our own code). Each one stands aside if another mod
/// patches the code it shortcuts, and checks itself against the game now and then (self-checks).
///
///  - Deep drills: "can this drill work now?" is asked every tick while a colonist drills (the job's fail check) and
///    for every drill in work searches. Part of it asks the game for the cell's base resource; on soil that rolls a
///    random rock type of the world tile (random state saved and restored, a LINQ list, the tile's rock types) only
///    to see whether there is one. Whether one exists is fixed per tile, so it is answered from a per-tile memo.
///  - Repair list: every time a building's hit points change or it spawns, the game updates its faction's list of
///    damaged buildings; for an undamaged building that means "remove it", a search through the whole list, even
///    when it isn't there. A building not in the list's set is skipped.
///  - Comfortable temperature: a pawn's comfortable range (two full stat calculations) is asked by the heat and
///    hypothermia checks, safe-temperature checks and others, often several times in the same tick for the same
///    pawn. It is remembered for the rest of the tick, and forgotten at once when any pawn's clothes, equipment,
///    health conditions, genes or traits change.
///  - Fire start on a burning cell: spreading fires, incendiary fuel (Combat Extended) and burning things keep trying
///    to start a fire in cells that already hold one. The game then checks the flammability of everything in the
///    cell before noticing the fire and giving up (chance 0). A cell that already holds a fire is answered "no" at
///    once. (Idea from the CE Performance Patch's incendiary fuel fix; this one helps every fire.)
/// </summary>
public static class SmallFast
{
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    public static long DrillShort, RepairSkips, ComfyHits, ComfyMisses, FireSkips;
    public static bool DrillAside, RepairAside, ComfyAside, FireAside;
    public static readonly Guard DrillGuard = Std("Deep drill check", () => S.fastDeepDrill, () => DrillAside);
    public static readonly Guard RepairGuard = Std("Repair list update", () => S.fastRepairList, () => RepairAside);
    public static readonly Guard ComfyGuard = Std("Comfortable temperature memo", () => S.comfyTempMemo, () => ComfyAside);
    public static readonly Guard FireGuard = Std("No fire start where a fire burns", () => S.fastFireStart, () => FireAside);

    private static Guard Std(string name, Func<bool> setting, Func<bool> aside)
    {
        var g = Guard.Add(name);
        g.StatusText = () => !setting() ? "off in settings" : aside() ? "off: another mod patches the code it shortcuts"
            : !g.Active ? "turned itself off: " + g.Tripped : S.selfChecks ? $"on, {g.Checks} self-checks passed" : "on (self-checks off)";
        return g;
    }

    public static void Apply(Harmony h) => LongEventHandler.ExecuteWhenFinished(() =>
    {
        try { ApplyNow(h); }
        catch (Exception e) { Log.Warning($"[BigMapPathing] Small exact speed-ups (drill/repair/temperature) off: {e.Message}"); }
    });

    private static List<string> Others(System.Reflection.MethodBase? m)
    {
        var info = m == null ? null : Harmony.GetPatchInfo(m);
        return info == null ? new List<string>() : info.Owners.Where(x => !x.StartsWith("gabri.bigmappathing")).Distinct().ToList();
    }

    private static void ApplyNow(Harmony h)
    {
        var notes = new List<string>();
        // deep drill: our prefix replaces CanDrillNow, so any other patch on it or on the base-resource lookup -> aside
        var canDrill = AccessTools.Method(typeof(CompDeepDrill), nameof(CompDeepDrill.CanDrillNow));
        var baseRes = AccessTools.Method(typeof(DeepDrillUtility), nameof(DeepDrillUtility.GetBaseResource));
        var drillOthers = Others(canDrill).Concat(Others(baseRes)).Concat(Others(AccessTools.Method(typeof(DeepDrillUtility), nameof(DeepDrillUtility.RockForTerrain)))).Distinct().ToList();
        valuables = AccessTools.MethodDelegate<Func<CompDeepDrill, bool>>(AccessTools.Method(typeof(CompDeepDrill), "ValuableResourcesPresent"));
        powerComp = AccessTools.FieldRefAccess<CompDeepDrill, CompPowerTrader>("powerComp");
        if (canDrill == null || baseRes == null || drillOthers.Count > 0) { DrillAside = true; notes.Add("deep drill check (" + string.Join(", ", drillOthers) + ")"); }
        else h.Patch(canDrill, prefix: new HarmonyMethod(typeof(SmallFast), nameof(CanDrill_Prefix)) { priority = Priority.First });

        var upd = AccessTools.Method(typeof(ListerBuildingsRepairable), "UpdateBuilding");
        var repOthers = Others(upd);
        hashSetFor = AccessTools.MethodDelegate<Func<ListerBuildingsRepairable, Faction, HashSet<Thing>>>(AccessTools.Method(typeof(ListerBuildingsRepairable), "HashSetFor"));
        listFor = AccessTools.MethodDelegate<Func<ListerBuildingsRepairable, Faction, List<Thing>>>(AccessTools.Method(typeof(ListerBuildingsRepairable), "ListFor"));
        if (upd == null || repOthers.Count > 0) { RepairAside = true; notes.Add("repair list (" + string.Join(", ", repOthers) + ")"); }
        else h.Patch(upd, prefix: new HarmonyMethod(typeof(SmallFast), nameof(Repair_Prefix)) { priority = Priority.First });

        var comfy = AccessTools.Method(typeof(GenTemperature), nameof(GenTemperature.ComfortableTemperatureRange), new[] { typeof(Pawn) });
        var comfyOthers = Others(comfy);
        if (comfy == null || comfyOthers.Count > 0) { ComfyAside = true; notes.Add("comfortable temperature (" + string.Join(", ", comfyOthers) + ")"); }
        else
        {
            // anything that can change a pawn's comfortable range forgets every remembered value
            var forget = new HarmonyMethod(typeof(SmallFast), nameof(Forget));
            // v1.0.25 (audit C2-8): every forget hook must be found, or the memo isn't exact: stand aside then, by name
            var forgets = new System.Reflection.MethodBase?[]
                     {
                         AccessTools.Method(typeof(Pawn_ApparelTracker), nameof(Pawn_ApparelTracker.Notify_ApparelChanged)),
                         AccessTools.Method(typeof(HediffSet), nameof(HediffSet.DirtyCache)),
                         AccessTools.Method(typeof(Pawn_GeneTracker), "Notify_GenesChanged"),
                         AccessTools.Method(typeof(TraitSet), nameof(TraitSet.GainTrait)),
                         AccessTools.Method(typeof(TraitSet), nameof(TraitSet.RemoveTrait)),
                         AccessTools.Method(typeof(Pawn_EquipmentTracker), nameof(Pawn_EquipmentTracker.Notify_EquipmentAdded)),
                         AccessTools.Method(typeof(Pawn_EquipmentTracker), nameof(Pawn_EquipmentTracker.Notify_EquipmentRemoved)),
                         AccessTools.Method(typeof(Pawn_AgeTracker), "RecalculateLifeStageIndex"),
                     };
            string[] names = { "Notify_ApparelChanged", "HediffSet.DirtyCache", "Notify_GenesChanged", "GainTrait", "RemoveTrait", "Notify_EquipmentAdded", "Notify_EquipmentRemoved", "RecalculateLifeStageIndex" };
            var missing = names.Where((n, i) => forgets[i] == null).ToList();
            if (missing.Count > 0) { ComfyAside = true; notes.Add("comfortable temperature (the game's " + string.Join(", ", missing) + " wasn't found)"); }
            else
            {
                h.Patch(comfy, prefix: new HarmonyMethod(typeof(SmallFast), nameof(Comfy_Prefix)) { priority = Priority.Last },
                    postfix: new HarmonyMethod(typeof(SmallFast), nameof(Comfy_Postfix)) { priority = Priority.First });
                foreach (var m in forgets) h.Patch(m!, prefix: forget);
            }
        }
        // fire start: our prefix only answers "no" where the game's chance is 0; a rewrite of the method -> aside
        var start = AccessTools.Method(typeof(FireUtility), nameof(FireUtility.TryStartFireIn));
        var startInfo = start == null ? null : Harmony.GetPatchInfo(start);
        var startRewriters = startInfo == null ? new List<string>() : startInfo.Transpilers.Select(t => t.owner).Where(o => !o.StartsWith("gabri.bigmappathing")).Distinct().ToList();
        if (start == null || startRewriters.Count > 0) { FireAside = true; notes.Add("fire start (" + string.Join(", ", startRewriters) + ")"); }
        else h.Patch(start, prefix: new HarmonyMethod(typeof(SmallFast), nameof(FireStart_Prefix)) { priority = Priority.First });

        if (notes.Count > 0) Log.Message("[BigMapPathing] Small exact speed-ups standing aside because other mods patch the same code: " + string.Join("; ", notes));
        LateChecks.Add("small exact speed-ups", Late); // v0.94.4: again at game start, for mods that patch from startup classes
    }

    // Same rules as above, for patches added after loading. Only turns speed-ups off; nothing is patched here.
    private static void Late()
    {
        var notes = new List<string>();
        if (!DrillAside)
        {
            var o = Others(AccessTools.Method(typeof(CompDeepDrill), nameof(CompDeepDrill.CanDrillNow)))
                .Concat(Others(AccessTools.Method(typeof(DeepDrillUtility), nameof(DeepDrillUtility.GetBaseResource))))
                .Concat(Others(AccessTools.Method(typeof(DeepDrillUtility), nameof(DeepDrillUtility.RockForTerrain)))).Distinct().ToList();
            if (o.Count > 0) { DrillAside = true; notes.Add("deep drill check (" + string.Join(", ", o) + ")"); }
        }
        if (!RepairAside)
        {
            var o = Others(AccessTools.Method(typeof(ListerBuildingsRepairable), "UpdateBuilding"));
            if (o.Count > 0) { RepairAside = true; notes.Add("repair list (" + string.Join(", ", o) + ")"); }
        }
        if (!ComfyAside)
        {
            var o = Others(AccessTools.Method(typeof(GenTemperature), nameof(GenTemperature.ComfortableTemperatureRange), new[] { typeof(Pawn) }));
            if (o.Count > 0) { ComfyAside = true; notes.Add("comfortable temperature (" + string.Join(", ", o) + ")"); }
        }
        if (!FireAside)
        {
            var start = AccessTools.Method(typeof(FireUtility), nameof(FireUtility.TryStartFireIn));
            var info = start == null ? null : Harmony.GetPatchInfo(start);
            var o = info == null ? new List<string>() : info.Transpilers.Select(t => t.owner).Where(x => !x.StartsWith("gabri.bigmappathing")).Distinct().ToList();
            if (o.Count > 0) { FireAside = true; notes.Add("fire start (" + string.Join(", ", o) + ")"); }
        }
        if (notes.Count > 0) Log.Message("[BigMapPathing] Small exact speed-ups standing aside (seen at game start) because other mods patch the same code: " + string.Join("; ", notes));
    }

    // ---------------- deep drill ----------------
    private static Func<CompDeepDrill, bool>? valuables;
    private static AccessTools.FieldRef<CompDeepDrill, CompPowerTrader>? powerComp;
    private static readonly Dictionary<PlanetTile, bool> tileHasRock = new();
    private static World? memoWorld;

    /// <summary>Does GetBaseResource(map, cell) return something? Same answer, without the random roll when it can be
    /// decided for sure; otherwise null (ask the game).</summary>
    private static bool? HasBaseResource(Map map, IntVec3 cell)
    {
        if (!map.Biome.hasBedrock) return false;
        var rock = DeepDrillUtility.RockForTerrain(map.terrainGrid.BaseTerrainAt(cell));
        if (rock != null) return rock.building.mineableThing != null;
        var tile = map.Tile;
        if (memoWorld != Find.World) { memoWorld = Find.World; tileHasRock.Clear(); }
        if (!tileHasRock.TryGetValue(tile, out bool sure))
        {
            // the game picks one of the tile's rock types at random: sure to be non-null if every one has a resource
            var rocks = Find.World.NaturalRockTypesIn(tile);
            sure = rocks != null && rocks.Any() && rocks.All(r => r?.building?.mineableThing != null);
            tileHasRock[tile] = sure;
        }
        return sure ? true : null;
    }

    public static bool CanDrill_Prefix(CompDeepDrill __instance, ref bool __result, bool __runOriginal)
    {
        if (!__runOriginal || !S.fastDeepDrill || DrillAside || !DrillGuard.Active || valuables == null || powerComp == null) return true;
        try
        {
            var power = powerComp(__instance);
            if (power != null && !power.PowerOn) { __result = false; return false; }
            var parent = __instance.parent;
            var has = HasBaseResource(parent.Map, parent.Position);
            if (has == null) return true;
            if (DrillGuard.Due())
            {
                bool game = DeepDrillUtility.GetBaseResource(parent.Map, parent.Position) != null;
                if (game != has.Value) { DrillGuard.Trip($"base resource at {parent.Position}: game {game}, memo {has.Value}"); return true; }
            }
            DrillShort++;
            __result = has.Value || valuables(__instance);
            return false;
        }
        catch { return true; }
    }

    // ---------------- fire start ----------------
    public static bool FireStart_Prefix(IntVec3 c, Map map, SimpleCurve flammabilityChanceCurve, ref bool __result, bool __runOriginal)
    {
        if (!__runOriginal || !S.fastFireStart || FireAside || !FireGuard.Active || map == null) return true;
        try
        {
            if (!c.InBounds(map)) return true;
            var list = c.GetThingList(map);
            bool burning = false;
            for (int i = 0; i < list.Count; i++) if (list[i] is Fire) { burning = true; break; }
            if (!burning) return true;
            if (FireGuard.Due())
            {
                float chance = FireUtility.ChanceToStartFireIn(c, map, flammabilityChanceCurve);
                if (chance > 0f) { FireGuard.Trip($"chance {chance} at a burning cell {c}"); return true; }
            }
            FireSkips++;
            __result = false;
            return false;
        }
        catch { return true; }
    }

    // ---------------- repair list ----------------
    private static Func<ListerBuildingsRepairable, Faction, HashSet<Thing>>? hashSetFor;
    private static Func<ListerBuildingsRepairable, Faction, List<Thing>>? listFor;

    public static bool Repair_Prefix(ListerBuildingsRepairable __instance, Building b, bool __runOriginal)
    {
        if (!__runOriginal || !S.fastRepairList || RepairAside || !RepairGuard.Active || hashSetFor == null || listFor == null) return true;
        try
        {
            var f = b.Faction;
            if (f == null || b.def.building == null || !b.def.building.repairable) return true; // the game returns at once
            var set = hashSetFor(__instance, f);
            if (b.HitPoints < b.MaxHitPoints)
            {
                // damaged: the game adds it with list.Contains (a scan of every damaged building, on every hit in a
                // raid). v1.0.25 (audit C2-17): already in the set (the game keeps list and set together) = already
                // listed: nothing to do.
                if (!set.Contains(b)) return true;
                if (RepairGuard.Due() && !listFor(__instance, f).Contains(b)) { RepairGuard.Trip($"{b} was in the set but not in the list"); return true; }
                RepairSkips++;
                return false;
            }
            if (set.Contains(b)) return true;                                                  // listed: the game removes it
            if (RepairGuard.Due() && listFor(__instance, f).Contains(b)) { RepairGuard.Trip($"{b} was in the list but not in its set"); return true; }
            RepairSkips++;
            return false;
        }
        catch { return true; }
    }

    // ---------------- comfortable temperature ----------------
    // v1.0.25 (Kaj review #9): keyed by the pawn object, not its id number (a temporary or copied pawn can carry the same
    // id within a tick; the one self-check failure seen, Dec 8, fits that); still emptied every tick and on game reset
    private static readonly Dictionary<Pawn, FloatRange> comfy = new(ReferenceEqualityComparer.Instance);
    private static int comfyTick = -1;
    private static TickManager? comfyTm;

    public static void Forget() { comfy.Clear(); }

    public struct ComfyState { public bool store, check; public FloatRange cached; }

    public static bool Comfy_Prefix(Pawn p, ref FloatRange __result, ref ComfyState __state, bool __runOriginal)
    {
        __state = default;
        if (!__runOriginal || !S.comfyTempMemo || ComfyAside || !ComfyGuard.Active || p == null || !UnityData.IsInMainThread) return true;
        try
        {
            var tm = Find.TickManager;
            if (tm == null) return true;
            int now = tm.TicksGame;
            if (now != comfyTick || tm != comfyTm) { comfyTick = now; comfyTm = tm; comfy.Clear(); } // bugcheck: ok R6 cleared only when the tick changes; a re-entrant call is in the same tick
            if (comfy.TryGetValue(p, out var r))
            {
                if (ComfyGuard.Due()) { __state.check = true; __state.cached = r; return true; }
                ComfyHits++;
                __result = r;
                return false;
            }
            ComfyMisses++;
            __state.store = true;
            return true;
        }
        catch (System.Exception e) { __state = default; return ComfyGuard.Failed(e); } // v1.0.33 (K5): an error in our code switches it off; the game's code runs
    }

    public static void Comfy_Postfix(Pawn p, FloatRange __result, ComfyState __state)
    {
        if (__state.check)
        {
            if (!__result.min.Equals(__state.cached.min) || !__result.max.Equals(__state.cached.max))
            {
                ComfyGuard.Trip($"{p}: game {__result}, remembered {__state.cached}");
                comfy.Clear();
            }
            return;
        }
        if (__state.store && p != null && Find.TickManager == comfyTm && comfyTm?.TicksGame == comfyTick) comfy[p] = __result;
    }
}
