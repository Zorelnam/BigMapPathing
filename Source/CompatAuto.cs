using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.87 Compatibility-tab patches switch themselves on or off from the active mod list (ADR-0026).
/// Each patch has a mode: Auto (default), On or Off. Auto = on when the mod it's made for is active and no mod that
/// already does the same job is active; off otherwise. The result is written into the patch's usual setting before
/// any patching happens (mod constructor), and again when the player changes a mode. Trims for specific mods (CE
/// turret beat) are not automatic: trims stay off unless the player or a preset turns them on (ADR-0001). Exception
/// chosen by the player: the Dark Ages ore rocks trim is on Auto (ADR-0038).
/// </summary>
public static class CompatAuto
{
    public const int Auto = 0, On = 1, Off = 2;

    public sealed class Entry
    {
        public string Id = "", Mod = "", Label = "";
        public string[] Needs = Array.Empty<string>();          // packageIds (any one active)
        public (string id, string name)[] Conflicts = Array.Empty<(string, string)>(); // mods that already do this
        public Func<BigMapPathingSettings, bool> Get = _ => false;
        public Action<BigMapPathingSettings, bool> Set = (_, _) => { };
        public string Reason = "";
        public bool Effective;
    }

    public static readonly List<Entry> Entries = new()
    {
        new Entry { Id = "ceDeferMapGen", Mod = "Combat Extended", Label = "Faster new maps", Needs = new[] { "ceteam.combatextended" },
            Get = s => s.ceDeferMapGen, Set = (s, v) => s.ceDeferMapGen = v },
        new Entry { Id = "skipEmptySaveGrids", Mod = "Combat Extended", Label = "Faster saves: skip empty grids", Needs = new[] { "ceteam.combatextended" },
            Get = s => s.skipEmptySaveGrids, Set = (s, v) => s.skipEmptySaveGrids = v },
        new Entry { Id = "ceAmmoProjectile", Mod = "Combat Extended", Label = "Ammo to projectile without garbage", Needs = new[] { "ceteam.combatextended" },
            Conflicts = new[] { ("wowgag.ceperformancepatch", "CE Performance Patch") },
            Get = s => s.ceAmmoProjectile, Set = (s, v) => s.ceAmmoProjectile = v },
        new Entry { Id = "ceLightingStamp", Mod = "Combat Extended", Label = "Cover and light lookups without the whole-map wipe", Needs = new[] { "ceteam.combatextended" },
            Conflicts = new[] { ("wowgag.ceperformancepatch", "CE Performance Patch") },
            Get = s => s.ceLightingStamp, Set = (s, v) => s.ceLightingStamp = v },
        new Entry { Id = "ceRayCastSuppression", Mod = "Combat Extended", Label = "Suppression along a bullet's path without a new set each time", Needs = new[] { "ceteam.combatextended" },
            Conflicts = new[] { ("wowgag.ceperformancepatch", "CE Performance Patch") },
            Get = s => s.ceRayCastSuppression, Set = (s, v) => s.ceRayCastSuppression = v },
        new Entry { Id = "compatCeLoadoutReuse", Mod = "Combat Extended", Label = "Loadout check once per job choice", Needs = new[] { "ceteam.combatextended" },
            Get = s => s.compatCeLoadoutReuse, Set = (s, v) => s.compatCeLoadoutReuse = v },
        new Entry { Id = "compatDbhSewage", Mod = "Dubs Bad Hygiene", Label = "Sewage: no throwaway objects for empty cells", Needs = new[] { "dubwise.dubsbadhygiene" },
            Get = s => s.compatDbhSewage, Set = (s, v) => s.compatDbhSewage = v },
        new Entry { Id = "skipEmptySaveGridsVge", Mod = "Vanilla Gravship Expanded", Label = "Faster saves: skip the empty vacuum-barrier roof grid", Needs = new[] { "vanillaexpanded.gravship" },
            Get = s => s.skipEmptySaveGridsVge, Set = (s, v) => s.skipEmptySaveGridsVge = v },
        // v0.94.5: not speed-ups but corrections, so another mod's version of the same bill search still gets exact results
        new Entry { Id = "compatBillsIgnoreRadius", Mod = "True Levels", Label = "Bills: count ingredients regardless of the search radius", Needs = new[] { "TrueLevels.Mod" },
            Get = s => s.compatBillsIgnoreRadius, Set = (s, v) => s.compatBillsIgnoreRadius = v },
        new Entry { Id = "compatBillsAllMaps", Mod = "Vehicle Map Framework", Label = "Bills: count ingredients on every map", Needs = new[] { "OELS.VehicleMapFramework" },
            Get = s => s.compatBillsAllMaps, Set = (s, v) => s.compatBillsAllMaps = v },
        new Entry { Id = "compatSbcWorkScan", Mod = "Simple Baby Carry", Label = "Work searches look only at pawns the job can be for, alongside its breastfeeding and tending patches", Needs = new[] { "b4ttl3m3ds.simplebabycarry" },
            Get = s => s.compatSbcWorkScan, Set = (s, v) => s.compatSbcWorkScan = v },
        new Entry { Id = "compatVmfCamera", Mod = "Vehicle Map Framework", Label = "Wider zoom range alongside its camera height patch", Needs = new[] { "OELS.VehicleMapFramework" },
            Get = s => s.compatVmfCamera, Set = (s, v) => s.compatVmfCamera = v },
        new Entry { Id = "compatVmfHuntCheck", Mod = "Vehicle Map Framework", Label = "Hunting check stops at the first place to shoot from, alongside its shooting-position patch", Needs = new[] { "OELS.VehicleMapFramework" },
            Get = s => s.compatVmfHuntCheck, Set = (s, v) => s.compatVmfHuntCheck = v },
        new Entry { Id = "compatExosuitGantry", Mod = "Exosuit Framework", Label = "Work searches ask the gantries first", Needs = new[] { "Aoba.Exosuit.Framework" },
            Get = s => s.compatExosuitGantry, Set = (s, v) => s.compatExosuitGantry = v },
        // v1.0.60 (ADR-0098): the colonist bar picture (its own setting, a trim) for a bar that isn't the game's
        new Entry { Id = "compatLfsBar", Mod = "[LFS] UI Rethemed - Colonist Portrait", Label = "The colonist bar picture for its bar", Needs = new[] { "LazyFridayStudio.UIRethemed.ColonistPortrait" },
            Get = s => s.compatLfsBar, Set = (s, v) => s.compatLfsBar = v },
        // v1.0.60 (ADR-0097): a trim on Auto, the player's yes to "the same idea for drone stations"
        new Entry { Id = "compatDroneStations", Mod = "Project RimFactory - Drones", Label = "Stations without work look for it less often (trim)", Needs = new[] { "spdskatr.projectrimfactory.drones", "spdskatr.projectrimfactory" },
            Get = s => s.compatDroneStations, Set = (s, v) => s.compatDroneStations = v },
        // v0.99.1: a trim, but on Auto at the player's request (ADR-0038)
        new Entry { Id = "compatDaRocks", Mod = "Dark Ages: Beasts and Monsters", Label = "Ore rocks that may hide a beetle off the tick list while quiet (trim)", Needs = new[] { "Van.Beasts" },
            Get = s => s.compatDaRocks, Set = (s, v) => s.compatDaRocks = v },
    };

    public static Entry? Find(string id) => Entries.FirstOrDefault(e => e.Id == id);

    public static bool Active(string packageId)
    {
        try
        {
            // v1.0.23 (audit A16): the exact id, with or without the game's "_steam"/"_copy" suffixes (a prefix match
            // also matched other mods whose id merely starts the same, e.g. an addon)
            return ModsConfig.ActiveModsInLoadOrder.Any(m => string.Equals(m.PackageIdPlayerFacing, packageId, StringComparison.OrdinalIgnoreCase)
                || string.Equals(m.PackageIdNonUnique, packageId, StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }

    public static int ModeOf(BigMapPathingSettings s, string id) => s.compatModes != null && s.compatModes.TryGetValue(id, out int m) ? m : Auto;

    public static void SetMode(BigMapPathingSettings s, string id, int mode)
    {
        s.compatModes ??= new Dictionary<string, int>();
        if (mode == Auto) s.compatModes.Remove(id); else s.compatModes[id] = mode;
        Resolve(s);
    }

    /// <summary>Works out every entry's on/off and writes it into the usual settings.</summary>
    public static void Resolve(BigMapPathingSettings s)
    {
        foreach (var e in Entries)
        {
            bool present = e.Needs.Any(Active);
            var conflict = e.Conflicts.FirstOrDefault(c => Active(c.id));
            int mode = ModeOf(s, e.Id);
            bool auto = present && conflict.id == null;
            e.Effective = mode == Auto ? auto : mode == On;
            e.Reason = mode == On ? (present ? "on (you set it)" : $"on (you set it), but {e.Mod} isn't loaded: does nothing")
                : mode == Off ? "off (you set it)"
                : !present ? $"auto: off, {e.Mod} isn't loaded"
                : conflict.id != null ? $"auto: off, {conflict.name} already does this"
                : $"auto: on, {e.Mod} is loaded";
            e.Set(s, e.Effective);
        }
    }

    /// <summary>v0.87 migration: an option the player had switched off stays off (mode Off); everything else is Auto.</summary>
    public static void Migrate(BigMapPathingSettings s)
    {
        s.compatModes ??= new Dictionary<string, int>();
        foreach (var e in Entries)
            if (Array.IndexOf(V087Ids, e.Id) >= 0 && !e.Get(s)) s.compatModes[e.Id] = Off;
    }

    /// <summary>v1.0.23 (audit A1): the entries that existed when the v0.87 migration was written. Entries added later
    /// with an off default (the two bill corrections) were wrongly marked "Off (you set it)" on a fresh install.</summary>
    private static readonly string[] V087Ids = { "ceDeferMapGen", "skipEmptySaveGrids", "ceAmmoProjectile", "compatDbhSewage", "skipEmptySaveGridsVge" };

    /// <summary>v1.0.23 (audit A1): undo the wrong Off on the two bill corrections once. They are corrections, not
    /// speed-ups, so Auto is the safe side even if a player had really chosen Off.</summary>
    public static void MigrateBillCorrections(BigMapPathingSettings s)
    {
        if (s.compatModes == null) return;
        if (ModeOf(s, "compatBillsIgnoreRadius") == Off) s.compatModes.Remove("compatBillsIgnoreRadius");
        if (ModeOf(s, "compatBillsAllMaps") == Off) s.compatModes.Remove("compatBillsAllMaps");
    }

    public static string Summary() => string.Join("; ", Entries.Select(e => $"{e.Label} [{e.Mod}]: {e.Reason}"));

    /// <summary>One row on the Compatibility tab: label on the left, a button cycling Auto / On / Off on the right.</summary>
    public static void Row(Listing_Standard l, BigMapPathingSettings s, string id, string tip)
    {
        var e = Find(id);
        if (e == null) return;
        int mode = ModeOf(s, id);
        Rect r = l.GetRect(Text.LineHeight + 4f);
        Rect left = r.LeftPart(0.62f), right = r.RightPart(0.36f);
        Widgets.Label(left, e.Label + (e.Effective ? "  [on]" : "  [off]"));
        string btn = mode == Auto ? "Auto: " + (e.Effective ? "on" : "off") : mode == On ? "On (forced)" : "Off (forced)";
        if (Widgets.ButtonText(right, btn))
        {
            SetMode(s, id, mode == Auto ? On : mode == On ? Off : Auto);
            s.Write();
        }
        TooltipHandler.TipRegion(r, tip + "\n\nNow: " + e.Reason + ". Click the button to cycle Auto → On → Off. Auto switches this on when " + e.Mod
            + " is active" + (e.Conflicts.Length > 0 ? " and " + string.Join(", ", e.Conflicts.Select(c => c.name)) + " isn't" : "") + ". Most of these take effect after a restart.");
        l.Gap(2f);
    }
}
