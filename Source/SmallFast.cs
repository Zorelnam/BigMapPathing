using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.84 small exact speed-ups (the first three: ideas from Missile Girl, our own code; the comfortable temperature memo was removed in v1.0.52, ADR-0082). Each one stands aside if another mod
/// patches the code it shortcuts, and checks itself against the game now and then (self-checks).
///
///  - Deep drills: "can this drill work now?" is asked every tick while a colonist drills (the job's fail check) and
///    for every drill in work searches. Part of it asks the game for the cell's base resource; on soil that rolls a
///    random rock type of the world tile (random state saved and restored, a LINQ list, the tile's rock types) only
///    to see whether there is one. Whether one exists is fixed per tile, so it is answered from a per-tile memo.
///  - Repair list: every time a building's hit points change or it spawns, the game updates its faction's list of
///    damaged buildings; for an undamaged building that means "remove it", a search through the whole list, even
///    when it isn't there. A building not in the list's set is skipped.
///  - Fire start on a burning cell: spreading fires, incendiary fuel (Combat Extended) and burning things keep trying
///    to start a fire in cells that already hold one. The game then checks the flammability of everything in the
///    cell before noticing the fire and giving up (chance 0). A cell that already holds a fire is answered "no" at
///    once. (Idea from the CE Performance Patch's incendiary fuel fix; this one helps every fire.)
///  - "Does the colony have a building of this kind?" (v1.0.58, ADR-0091): the game walks every building of the colony for each
///    answer (15 us on the player's colony, asked by mods twice per tick; the build menu asks it many times per frame). The answer is
///    kept until a building is added to or taken from that list, which the list itself counts.
///  - "Should I put drugs in my pocket?" (v1.0.60): every colonist choosing a job asks for every drug in his policy whether he may take it, and each
///    answer walks the whole policy again (113 us with this mod list's drugs, 1% of a quiet tick). With nothing in the policy to carry, no drug
///    can pass, so that is looked at first.
/// </summary>
public static class SmallFast
{
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    public static long DrillShort, RepairSkips, FireSkips, HaveReused, DrugSkips;
    public static bool DrillAside, RepairAside, FireAside, HaveAside, DrugAside;
    public static readonly Guard DrillGuard = Std("Deep drill check", () => S.fastDeepDrill, () => DrillAside);
    public static readonly Guard RepairGuard = Std("Repair list update", () => S.fastRepairList, () => RepairAside);
    public static readonly Guard FireGuard = Std("No fire start where a fire burns", () => S.fastFireStart, () => FireAside);
    public static readonly Guard HaveGuard = Std("Does the colony have this building", () => S.fastHaveBuilding, () => HaveAside);

    public static readonly Guard DrugGuard = Std("Drugs to carry: is there any in the policy", () => S.fastDrugCheck, () => DrugAside);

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
        catch (Exception e) { Log.Warning($"[BigMapPathing] Small exact speed-ups (drill/repair/fire) off: {e.Message}"); }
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

        // fire start: our prefix only answers "no" where the game's chance is 0; a rewrite of the method -> aside
        var start = AccessTools.Method(typeof(FireUtility), nameof(FireUtility.TryStartFireIn));
        var startInfo = start == null ? null : Harmony.GetPatchInfo(start);
        var startRewriters = startInfo == null ? new List<string>() : startInfo.Transpilers.Select(t => t.owner).Where(o => !o.StartsWith("gabri.bigmappathing")).Distinct().ToList();
        if (start == null || startRewriters.Count > 0) { FireAside = true; notes.Add("fire start (" + string.Join(", ", startRewriters) + ")"); }
        else h.Patch(start, prefix: new HarmonyMethod(typeof(SmallFast), nameof(FireStart_Prefix)) { priority = Priority.First });

        var have = AccessTools.Method(typeof(ListerBuildings), nameof(ListerBuildings.ColonistsHaveBuilding), new[] { typeof(ThingDef) });
        var haveOthers = Others(have);
        listVersion = AccessTools.FieldRefAccess<List<Building>, int>("_version");
        if (have == null || haveOthers.Count > 0) { HaveAside = true; notes.Add("does the colony have this building (" + string.Join(", ", haveOthers) + ")"); }
        else h.Patch(have, prefix: new HarmonyMethod(typeof(SmallFast), nameof(Have_Prefix)) { priority = Priority.First }, postfix: new HarmonyMethod(typeof(SmallFast), nameof(Have_Postfix)) { priority = Priority.Last });

        var drugOthers = Others(DrugPriority).Concat(Others(DrugAllowed)).Distinct().ToList();
        if (DrugPriority == null || DrugAllowed == null || drugOthers.Count > 0) { DrugAside = true; notes.Add("drugs to carry (" + string.Join(", ", drugOthers) + ")"); }
        else h.Patch(DrugPriority, prefix: new HarmonyMethod(typeof(SmallFast), nameof(Drugs_Prefix)) { priority = Priority.First });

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
        if (!FireAside)
        {
            var start = AccessTools.Method(typeof(FireUtility), nameof(FireUtility.TryStartFireIn));
            var info = start == null ? null : Harmony.GetPatchInfo(start);
            var o = info == null ? new List<string>() : info.Transpilers.Select(t => t.owner).Where(x => !x.StartsWith("gabri.bigmappathing")).Distinct().ToList();
            if (o.Count > 0) { FireAside = true; notes.Add("fire start (" + string.Join(", ", o) + ")"); }
        }
        if (!HaveAside)
        {
            var o = Others(AccessTools.Method(typeof(ListerBuildings), nameof(ListerBuildings.ColonistsHaveBuilding), new[] { typeof(ThingDef) }));
            if (o.Count > 0) { HaveAside = true; notes.Add("does the colony have this building (" + string.Join(", ", o) + ")"); }
        }
        if (!DrugAside)
        {
            var o = Others(DrugPriority).Concat(Others(DrugAllowed)).Distinct().ToList();
            if (o.Count > 0) { DrugAside = true; notes.Add("drugs to carry (" + string.Join(", ", o) + ")"); }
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

    // ---------------- drugs to carry ----------------
    private static System.Reflection.MethodInfo? DrugPriority => AccessTools.DeclaredMethod(typeof(JobGiver_MoveDrugsToInventory), nameof(JobGiver_MoveDrugsToInventory.GetPriority));
    private static System.Reflection.MethodInfo? DrugAllowed => AccessTools.Method(typeof(Pawn_DrugPolicyTracker), nameof(Pawn_DrugPolicyTracker.AllowedToTakeToInventory));

    /// <summary>The game's answer needs one drug that is to be carried and isn't taken on a schedule; without one it is 0.</summary>
    public static bool Drugs_Prefix(Pawn pawn, ref float __result, bool __runOriginal)
    {
        if (!__runOriginal || !S.fastDrugCheck || DrugAside || !DrugGuard.Active) return true;
        try
        {
            var policy = pawn.drugs?.CurrentPolicy;
            if (policy == null) return true;
            for (int i = 0; i < policy.Count; i++) { var e = policy[i]; if (e.takeToInventory > 0 && !e.allowScheduled) return true; }
            if (DrugGuard.Due())
                for (int i = 0; i < policy.Count; i++)
                    if (pawn.drugs!.AllowedToTakeToInventory(policy[i].drug)) { DrugGuard.Trip($"{pawn} may carry {policy[i].drug}"); return true; }
            DrugSkips++;
            __result = 0f;
            return false;
        }
        catch (Exception e) { DrugGuard.Failed(e); return true; }
    }

    // ---------------- does the colony have a building of this kind? ----------------
    private static AccessTools.FieldRef<List<Building>, int>? listVersion;
    private static readonly Dictionary<(List<Building>, ThingDef), (int version, bool have)> haveMemo = new(); // bugcheck: ok R1 one entry per map (its list) and building kind asked for
    internal static void ForgetBuildings() => haveMemo.Clear();

    // __state: 0 answered from memory (or not ours), 1 the game answers and it is kept, 2 the game answers and is compared
    public static bool Have_Prefix(ListerBuildings __instance, ThingDef def, ref bool __result, out int __state, bool __runOriginal)
    {
        __state = 0;
        if (!__runOriginal || !S.fastHaveBuilding || HaveAside || !HaveGuard.Active || def == null || !UnityData.IsInMainThread) return true;
        try
        {
            var list = __instance.allBuildingsColonist;
            if (!haveMemo.TryGetValue((list, def), out var m) || m.version != listVersion!(list)) { __state = 1; return true; }
            if (HaveGuard.Due()) { __state = 2; return true; }
            HaveReused++;
            __result = m.have;
            return false;
        }
        catch (Exception e) { HaveGuard.Failed(e); return true; }
    }

    public static void Have_Postfix(ListerBuildings __instance, ThingDef def, bool __result, int __state)
    {
        if (__state == 0) return;
        var list = __instance.allBuildingsColonist;
        if (__state == 2 && haveMemo.TryGetValue((list, def), out var m) && m.have != __result) HaveGuard.Trip($"{def.defName}: game {__result}, remembered {m.have}");
        haveMemo[(list, def)] = (listVersion!(list), __result);
    }
}
