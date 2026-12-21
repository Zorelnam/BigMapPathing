using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.98.0 a small working base for the test colony (player, 2026-12-09: "in every automated test ... the colonists just
/// idle in place, why don't you try building them a little base and giving them jobs too?"). Built once by the test
/// day's first step, from a fixed random seed, on the same plain tile every time, then saved; every test loads that
/// save, so all tests start from the same base and the same pending work.
///
/// Finished: a barracks (15 beds) and a kitchen/workshop (fueled stove, butcher table, simple research bench), both
/// roofed, a stockpile with building materials, food and medicine. Pending work, so colonists do what a real colony
/// does: wood floor blueprints in both rooms and a storage hall in blueprints (construction and hauling), three growing
/// zones (sowing, later harvest), trees cut around the base, rock mined nearby, a few animals hunted (then butchered),
/// stove and butcher bills, a research project. Everything is placed relative to the first colonist with checks, and
/// anything that can't be placed is left out and counted in the summary line.
/// </summary>
public static class TestBase
{
    private const int Size = 44;

    public static string Build(Map map, IntVec3 start)
    {
        ammoGiven = false; // v1.0.30 (audit G15)
        var notes = new List<string>();
        int skipped = 0;
        var skippedWhat = new List<string>();
        void Skip(string what) { skipped++; if (!skippedWhat.Contains(what)) skippedWhat.Add(what); }
        IntVec3 o = FindSite(map, start, out int good);
        notes.Add($"site at {o.x},{o.z} ({good}/{Size * Size} buildable)");

        ThingDef wood = ThingDefOf.WoodLog;
        var placed = new HashSet<IntVec3>();

        bool Free(CellRect r) => r.Cells.All(c => c.InBounds(map) && c.Standable(map) && !placed.Contains(c)
            && c.GetEdifice(map) == null && (map.terrainGrid.TerrainAt(c)?.affordances?.Contains(TerrainAffordanceDefOf.Heavy) ?? false));

        Thing? Spawn(ThingDef? def, IntVec3 c, Rot4 rot, ThingDef? stuff = null)
        {
            if (def == null) { Skip("a missing building kind"); return null; }
            var r = GenAdj.OccupiedRect(c, rot, def.size);
            // plants and rock chunks under it go first, as a player would cut and haul them (v0.99.6: a well on a
            // tree cell was skipped)
            if (r.Cells.All(x => x.InBounds(map) && !placed.Contains(x) && x.GetEdifice(map) == null))
                foreach (var x in r.Cells)
                    foreach (var old in x.GetThingList(map).ToList())
                        if (old is Plant || (old.def.category == ThingCategory.Item && old.def.thingCategories?.Contains(ThingCategoryDefOf.Chunks) == true)) old.Destroy(DestroyMode.Vanish);
            if (!Free(r)) { Skip(def.defName); return null; }
            Thing t = ThingMaker.MakeThing(def, def.MadeFromStuff ? stuff ?? GenStuff.DefaultStuffFor(def) : null);
            t.SetFactionDirect(Faction.OfPlayer);
            GenSpawn.Spawn(t, c, map, rot, WipeMode.Vanish);
            foreach (var x in r) placed.Add(x);
            return t;
        }

        void Blueprint(BuildableDef? def, IntVec3 c, Rot4 rot, ThingDef? stuff = null)
        {
            if (def == null) { Skip("a missing blueprint kind"); return; }
            if (!GenConstruct.CanPlaceBlueprintAt(def, c, rot, map, false, null, null, stuff).Accepted) { Skip(def.defName + " blueprint"); return; }
            GenConstruct.PlaceBlueprintForBuild(def, c, map, rot, Faction.OfPlayer, stuff);
            if (def is ThingDef td) foreach (var x in GenAdj.OccupiedRect(c, rot, td.size)) placed.Add(x);
        }

        // walls (spawned or as blueprints) around a rectangle, a door in the middle of the south side; the cell inside
        // the door is kept free so nothing blocks the way in (v0.99.3)
        void Room(CellRect r, bool built)
        {
            var door = new IntVec3(r.minX + r.Width / 2, 0, r.minZ);
            placed.Add(door + IntVec3.North);
            // plants and rock chunks on a built room's cells are cleared first, as a player would have (v0.99.3: walls
            // on tree cells used to be skipped, leaving gaps)
            if (built)
                foreach (var c in r.Cells)
                {
                    if (!c.InBounds(map)) continue;
                    foreach (var t in c.GetThingList(map).ToList())
                        if (t is Plant || (t.def.category == ThingCategory.Item && t.def.thingCategories?.Contains(ThingCategoryDefOf.Chunks) == true)) t.Destroy(DestroyMode.Vanish);
                }
            foreach (var c in r.EdgeCells)
            {
                bool isDoor = c == door;
                ThingDef def = isDoor ? ThingDefOf.Door : ThingDefOf.Wall;
                if (built) Spawn(def, c, Rot4.North, wood); else Blueprint(def, c, Rot4.North, wood);
            }
            if (built)
                foreach (var c in r.Cells)
                    if (c.InBounds(map)) map.roofGrid.SetRoof(c, RoofDefOf.RoofConstructed);
        }

        CellRect Rect(int x, int z, int w, int h) => new CellRect(o.x + x, o.z + z, w, h);

        // barracks: 17×13 outside, 15 beds along the north wall
        var barracks = Rect(1, 1, 17, 13);
        Room(barracks, true);
        int beds = 0;
        for (int i = 0; i < 15; i++)
            if (Spawn(ThingDefOf.Bed, new IntVec3(barracks.minX + 1 + i, 0, barracks.maxZ - 2), Rot4.North, wood) != null) beds++;
        // kitchen and workshop: 13×11 outside
        var kitchen = Rect(20, 1, 13, 11);
        Room(kitchen, true);
        // v0.99.3 workbenches (player: they faced the wall, so nobody could use them): each goes where its whole
        // footprint and its work spot are inside the room, the work spot free and kept free, trying spots along the
        // walls first and every rotation; the work spot faces into the room
        // Put: anything with its footprint (and work spot, if it has one) inside a room's floor
        Thing? Put(string defName, CellRect inner, ThingDef? stuff, bool optional = false)
        {
            var def = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
            if (def == null && optional) return null;
            if (def == null) { Skip(defName); return null; }
            foreach (var c in inner.Cells.OrderBy(c => Math.Min(Math.Min(c.x - inner.minX, inner.maxX - c.x), Math.Min(c.z - inner.minZ, inner.maxZ - c.z))).ThenByDescending(c => c.z).ThenBy(c => c.x))
                foreach (var rot in new[] { Rot4.North, Rot4.East, Rot4.West, Rot4.South })
                {
                    var r = GenAdj.OccupiedRect(c, rot, def.size);
                    if (!r.Cells.All(inner.Contains) || !Free(r)) continue;
                    if (def.hasInteractionCell)
                    {
                        var spot = ThingUtility.InteractionCellWhenAt(def, c, rot, map);
                        if (!inner.Contains(spot) || r.Contains(spot) || placed.Contains(spot) || !spot.Standable(map)) continue;
                        var t = Spawn(def, c, rot, stuff);
                        if (t == null) continue;
                        placed.Add(spot); // nothing else goes on a work spot
                        return t;
                    }
                    var t2 = Spawn(def, c, rot, stuff);
                    if (t2 != null) return t2;
                }
            Skip(defName);
            return null;
        }
        var stove = Put("FueledStove", kitchen.ContractedBy(1), null);
        var butcher = Put("TableButcher", kitchen.ContractedBy(1), wood);
        var bench = Put("SimpleResearchBench", kitchen.ContractedBy(1), wood);

        // v0.99.4 (player: constant tantrums: no recreation, no toilets, no water): a dining table with chairs and a chess
        // table in the barracks, horseshoes outside; with Dubs Bad Hygiene a washroom (pit latrines, wash buckets) and
        // two primitive wells next to it
        int comforts = 0;
        void Chairs(Thing? table)
        {
            if (table == null) return;
            var tr = table.OccupiedRect();
            var chair = DefDatabase<ThingDef>.GetNamedSilentFail("DiningChair") ?? DefDatabase<ThingDef>.GetNamedSilentFail("Stool");
            if (chair == null) { Skip("a chair kind"); return; }
            for (int x = tr.minX; x <= tr.maxX; x++)
            {
                if (Spawn(chair, new IntVec3(x, 0, tr.minZ - 1), Rot4.North, wood) != null) comforts++;
                if (Spawn(chair, new IntVec3(x, 0, tr.maxZ + 1), Rot4.South, wood) != null) comforts++;
            }
        }
        // the barracks floor below the beds (beds take the two top rows)
        var lounge = new CellRect(barracks.minX + 2, barracks.minZ + 2, barracks.Width - 4, barracks.Height - 6);
        var dining = Put("Table2x2c", lounge, wood);
        if (dining != null) { comforts++; Chairs(dining); }
        var chess = Put("ChessTable", lounge, wood, optional: true);
        if (chess != null) { comforts++; Chairs(chess); }
        foreach (var at in new[] { (o + new IntVec3(36, 0, 31)), (o + new IntVec3(40, 0, 31)) })
            if (Spawn(DefDatabase<ThingDef>.GetNamedSilentFail("HorseshoesPin"), at, Rot4.North, wood) != null) comforts++;
        int hygiene = 0;
        if (DefDatabase<ThingDef>.GetNamedSilentFail("PitLatrine") != null)
        {
            var washroom = Rect(34, 15, 9, 7);
            Room(washroom, true);
            for (int i = 0; i < 3; i++) if (Put("PitLatrine", washroom.ContractedBy(1), wood) != null) hygiene++;
            for (int i = 0; i < 2; i++) if (Put("WashBucket", washroom.ContractedBy(1), wood) != null) hygiene++;
            foreach (var at in new[] { (o + new IntVec3(35, 0, 24)), (o + new IntVec3(41, 0, 24)) })
                if (Spawn(DefDatabase<ThingDef>.GetNamedSilentFail("PrimitiveWell"), at, Rot4.North, wood) != null) hygiene++;
        }
        // pending: wood floors in both rooms, a storage hall in blueprints
        var floor = DefDatabase<TerrainDef>.GetNamedSilentFail("WoodPlankFloor");
        int floors = 0;
        foreach (var r in new[] { barracks.ContractedBy(1), kitchen.ContractedBy(1) })
            foreach (var c in r.Cells)
                if (floor != null && GenConstruct.CanPlaceBlueprintAt(floor, c, Rot4.North, map).Accepted) { GenConstruct.PlaceBlueprintForBuild(floor, c, map, Rot4.North, Faction.OfPlayer, null); floors++; }
        Room(Rect(34, 1, 9, 12), false);

        // stockpile (v0.99.3: cells allowed by the game's own stockpile rules: in bounds, not fogged, passable terrain,
        // nothing that can't share a cell with a zone, no other zone); materials, food and medicine are dropped where
        // the colonists landed, so they haul them in
        var stockRect = Rect(1, 16, 17, 11);
        var stock = new Zone_Stockpile(StorageSettingsPreset.DefaultStockpile, map.zoneManager);
        map.zoneManager.RegisterZone(stock);
        foreach (var c in stockRect.Cells)
            if (c.InBounds(map) && !c.Fogged(map) && !c.InNoZoneEdgeArea(map) && !placed.Contains(c) && map.zoneManager.ZoneAt(c) == null
                && map.terrainGrid.TerrainAt(c).passability != Traversability.Impassable && c.GetThingList(map).All(t => t.def.CanOverlapZones))
                stock.AddCell(c);
        int stockCells = stock.Cells.Count;
        if (stockCells == 0) { stock.Delete(); Skip("stockpile (no allowed cells)"); }
        IntVec3 drop = start;
        void Give(ThingDef? def, int count)
        {
            if (def == null) { Skip("a missing item kind"); return; }
            for (int left = count; left > 0;)
            {
                Thing t = ThingMaker.MakeThing(def);
                t.stackCount = Math.Min(left, def.stackLimit);
                left -= t.stackCount;
                GenPlace.TryPlaceThing(t, drop, map, ThingPlaceMode.Near);
            }
        }
        Give(ThingDefOf.WoodLog, 1500);
        Give(ThingDefOf.Steel, 600);
        Give(ThingDefOf.ComponentIndustrial, 40);
        Give(ThingDefOf.MedicineHerbal, 30);

        // growing zones (fertile cells only)
        int zones = 0;
        void Grow(CellRect r, string plant)
        {
            var def = DefDatabase<ThingDef>.GetNamedSilentFail(plant);
            if (def == null) { Skip(plant); return; }
            var z = new Zone_Growing(map.zoneManager);
            map.zoneManager.RegisterZone(z);
            z.SetPlantDefToGrow(def);
            foreach (var c in r.Cells)
                if (c.InBounds(map) && !placed.Contains(c) && c.GetEdifice(map) == null && map.zoneManager.ZoneAt(c) == null && map.fertilityGrid.FertilityAt(c) >= def.plant.fertilityMin)
                    z.AddCell(c);
            if (z.Cells.Count == 0) { z.Delete(); Skip(plant + " zone (no fertile cells)"); } else zones++;
        }
        Grow(Rect(20, 14, 12, 12), "Plant_Potato");
        Grow(Rect(20, 28, 12, 12), "Plant_Rice");
        Grow(Rect(1, 29, 17, 12), "Plant_Corn");

        // trees around the base cut, rock nearby mined, a few animals hunted
        var dm = map.designationManager;
        var area = new CellRect(o.x - 10, o.z - 10, Size + 20, Size + 20).ClipInsideMap(map);
        int trees = 0;
        foreach (var c in area.Cells)
            foreach (var t in c.GetThingList(map))
                if (t is Plant p && p.def.plant.IsTree && dm.DesignationOn(p, DesignationDefOf.CutPlant) == null && trees < 60) { dm.AddDesignation(new Designation(p, DesignationDefOf.CutPlant)); trees++; }
        int mined = 0;
        foreach (var c in GenRadial.RadialCellsAround(o + new IntVec3(Size / 2, 0, Size / 2), 56f, true))
        {
            if (mined >= 80) break;
            if (!c.InBounds(map) || c.Fogged(map) || c.GetFirstMineable(map) == null || dm.DesignationAt(c, DesignationDefOf.Mine) != null) continue;
            dm.AddDesignation(new Designation(c, DesignationDefOf.Mine)); mined++;
        }
        int hunted = 0;
        foreach (var a in map.mapPawns.AllPawnsSpawned.Where(p => p.Faction == null && p.RaceProps.Animal && !p.RaceProps.predator && p.RaceProps.baseBodySize <= 1.2f)
                     .OrderBy(p => p.Position.DistanceToSquared(start)).ThenBy(p => p.thingIDNumber).Take(4))
        { dm.AddDesignation(new Designation(a, DesignationDefOf.Hunt)); hunted++; }

        // v0.99.2 hunters get a rifle and ammunition (player: "the hunters in your test have no guns"): the 4 best shooters
        // who can do violence and hunting; a melee weapon they carry goes into their inventory
        int armed = 0;
        var gunDef = DefDatabase<ThingDef>.GetNamedSilentFail("Gun_BoltActionRifle") ?? DefDatabase<ThingDef>.GetNamedSilentFail("Gun_Revolver");
        if (gunDef == null) Skip("a hunting rifle kind");
        else
            foreach (var p in map.mapPawns.FreeColonistsSpawned
                         .Where(p => p.equipment != null && p.inventory != null && !p.WorkTagIsDisabled(WorkTags.Violent) && !p.WorkTypeIsDisabled(WorkTypeDefOf.Hunting))
                         .OrderByDescending(p => p.skills?.GetSkill(SkillDefOf.Shooting)?.Level ?? 0).ThenBy(p => p.thingIDNumber).Take(4).ToList())
            {
                var have = p.equipment.Primary;
                if (have != null && have.def.IsRangedWeapon) { GiveAmmo(p, have); armed++; continue; }
                if (have != null) p.equipment.TryTransferEquipmentToContainer(have, p.inventory.innerContainer);
                var gun = (ThingWithComps)ThingMaker.MakeThing(gunDef, gunDef.MadeFromStuff ? GenStuff.DefaultStuffFor(gunDef) : null);
                p.equipment.AddEquipment(gun);
                GiveAmmo(p, gun);
                armed++;
            }

        // bills and research
        int bills = 0;
        void AddBill(Thing? table, string recipe, int target)
        {
            var def = DefDatabase<RecipeDef>.GetNamedSilentFail(recipe);
            if (table is not IBillGiver giver || def == null) { Skip(recipe + " bill"); return; }
            var bill = def.MakeNewBill();
            if (bill is Bill_Production bp && target > 0) { bp.repeatMode = BillRepeatModeDefOf.TargetCount; bp.targetCount = target; }
            giver.BillStack.AddBill(bill); bills++;
        }
        AddBill(stove, "CookMealSimple", 30);
        AddBill(butcher, "ButcherCorpseFlesh", 0);
        if (stove != null) { var fuel = stove.TryGetComp<CompRefuelable>(); fuel?.Refuel(fuel.Props.fuelCapacity / 2f); }
        // a game research project (not a mod's), the cheapest available one
        var project = DefDatabase<ResearchProjectDef>.AllDefsListForReading.Where(r => r.CanStartNow && !r.IsFinished && (r.modContentPack?.IsOfficialMod ?? false))
            .OrderBy(r => r.baseCost).ThenBy(r => r.defName).FirstOrDefault();
        if (project != null) Find.ResearchManager.SetCurrentProject(project);

        notes.Add($"stockpile {stockCells} cells");
        notes.Add($"{comforts} table/chair/recreation pieces, {hygiene} toilets, wash buckets and wells");
        notes.Add($"{beds} beds, stove {(stove != null ? "yes" : "no")}, butcher table {(butcher != null ? "yes" : "no")}, research bench {(bench != null ? "yes" : "no")}");
        notes.Add($"{armed} hunters armed with {gunDef?.label ?? "nothing"}{(ammoGiven ? " and ammunition" : "")}");
        notes.Add($"pending: {floors} floor blueprints, storage hall blueprints, {zones} growing zones, {trees} trees to cut, {mined} rock cells to mine, {hunted} animals to hunt, {bills} bills, research {project?.defName ?? "none"}");
        if (skipped > 0) notes.Add($"{skipped} pieces couldn't be placed ({string.Join(", ", skippedWhat)})");
        return string.Join("; ", notes);
    }

    private static bool ammoGiven;

    /// <summary>Combat Extended guns need ammunition: 150 of the gun's first ammo kind into the pawn's inventory and the
    /// magazine filled (read through reflection, so this works without Combat Extended too).</summary>
    private static void GiveAmmo(Pawn p, ThingWithComps gun)
    {
        try
        {
            var comp = gun.AllComps.FirstOrDefault(c => c.GetType().Name == "CompAmmoUser");
            if (comp == null) return;
            var ammoSet = HarmonyLib.Traverse.Create(comp.props).Field("ammoSet").GetValue();
            if (ammoSet == null) return;
            var types = HarmonyLib.Traverse.Create(ammoSet).Field("ammoTypes").GetValue() as System.Collections.IList;
            if (types == null || types.Count == 0) return;
            var ammo = HarmonyLib.Traverse.Create(types[0]).Field("ammo").GetValue() as ThingDef;
            if (ammo == null) return;
            for (int left = 150; left > 0;)
            {
                Thing t = ThingMaker.MakeThing(ammo);
                t.stackCount = Math.Min(left, ammo.stackLimit);
                left -= t.stackCount;
                p.inventory.innerContainer.TryAdd(t);
            }
            var reset = HarmonyLib.AccessTools.Method(comp.GetType(), "ResetAmmoCount");
            if (reset != null && reset.GetParameters().Length == 1) reset.Invoke(comp, new object[] { ammo });
            ammoGiven = true;
        }
        catch (Exception e) { Log.Warning("[BigMapPathing] Test base: ammunition not given: " + e.Message); }
    }

    /// <summary>The nearest 44×44 square (searched outwards from the first colonist in 4-cell steps) whose cells are
    /// mostly buildable ground: standable, heavy-building terrain, no rock, no roof.</summary>
    // v0.99.6 every cell a wall, building or well goes on (relative to the site's corner) must be buildable, or the
    // site isn't taken (the 21:37 base lost a wall to a bad cell and so had a hole)
    private static readonly CellRect[] Structures =
    {
        new CellRect(1, 1, 17, 13), new CellRect(20, 1, 13, 11), new CellRect(34, 1, 9, 12), new CellRect(34, 15, 9, 7),
        new CellRect(35, 24, 1, 1), new CellRect(41, 24, 1, 1), new CellRect(36, 31, 1, 1), new CellRect(40, 31, 1, 1),
    };

    /// <summary>A cell a player could build on after cutting plants and hauling chunks away.</summary>
    private static bool Buildable(Map map, IntVec3 c)
    {
        if (!c.InBounds(map) || c.Fogged(map) || c.GetEdifice(map) != null || c.Roofed(map)) return false;
        if (!(map.terrainGrid.TerrainAt(c)?.affordances?.Contains(TerrainAffordanceDefOf.Heavy) ?? false)) return false;
        if (!c.Walkable(map)) return false;
        foreach (var t in c.GetThingList(map))
            if (!(t is Plant || t.def.category == ThingCategory.Item || t.def.category == ThingCategory.Filth)) return false;
        return true;
    }

    private static IntVec3 FindSite(Map map, IntVec3 start, out int bestGood)
    {
        IntVec3 best = start - new IntVec3(Size / 2, 0, Size / 2);
        bestGood = -1;
        int bestStructBad = int.MaxValue;
        for (int ring = 0; ring <= 30; ring++)
        {
            for (int dx = -ring; dx <= ring; dx++)
                for (int dz = -ring; dz <= ring; dz++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != ring) continue;
                    var o = new IntVec3(start.x - Size / 2 + dx * 4, 0, start.z - Size / 2 + dz * 4);
                    var r = new CellRect(o.x, o.z, Size, Size);
                    if (!r.InBounds(map)) continue;
                    int structBad = 0;
                    foreach (var sr in Structures)
                        foreach (var c in sr.Cells)
                            if (!Buildable(map, o + c)) structBad++;
                    int good = 0;
                    foreach (var c in r.Cells) if (Buildable(map, c)) good++;
                    if (structBad < bestStructBad || (structBad == bestStructBad && good > bestGood)) { bestStructBad = structBad; bestGood = good; best = o; }
                    if (structBad == 0 && good >= Size * Size * 90 / 100) return o;
                }
        }
        return best;
    }
}
