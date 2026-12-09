using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.96.1 "what the player has" counted once (test day 2026-12-09: a trade-request quest froze the game 15.3 s, all in
/// QuestNode_TradeRequest_GetRequestedThing). To choose the requested item the game asks, for every item it could
/// generate, PlayerItemAccessibilityUtility.Accessible and PossiblyAccessible: how many of it the player has (and could
/// get by deconstructing, harvesting, butchering, smelting or crafting). Both answer from one list of every thing on
/// the maps within 5 tiles, rebuilt once per frame, and walk that whole list for each item. On a 1000×1000 map that list
/// has around a million entries (every plant, tree, rock, animal), so hundreds of items × a million entries.
///
/// Here the same list is summed into an item→count table once each time the game rebuilds it (detected by the list's
/// change counter), and each question is one table lookup. Same list, same sums, same answers. Accessible also reads
/// stack sizes, which could change between two calls in the same frame (the game's list stays the same for the whole
/// frame), so its table is also rebuilt when the game tick changes. Self-checked against the game's own loop.
/// Stands aside if another mod patches either method.
/// </summary>
public static class ItemAccessFast
{
    private static BigMapPathingSettings S => BigMapPathingMod.Settings;
    public static readonly Guard Guard = MakeGuard();
    public static bool Aside;
    public static string AsideBy = "";
    public static long Questions, TablesBuilt;

    private static AccessTools.FieldRef<List<Thing>>? things;
    private static AccessTools.FieldRef<List<ThingDefCount>>? possibly;
    private static Action<PlanetTile>? cache;
    private static AccessTools.FieldRef<List<Thing>, int>? thingsVersion;
    private static AccessTools.FieldRef<List<ThingDefCount>, int>? possiblyVersion;

    private static readonly Dictionary<ThingDef, int> haveTable = new(), possiblyTable = new();
    private static List<Thing>? haveList; private static int haveVersion = int.MinValue, haveTick = int.MinValue;
    private static List<ThingDefCount>? possiblyList; private static int possiblyListVersion = int.MinValue;

    private static Guard MakeGuard()
    {
        var g = Guard.Add("Item accessibility counted once");
        g.StatusText = () => !S.fastItemAccess ? "off in settings" : Aside ? "off: another mod patches it (" + AsideBy + ")"
            : !g.Active ? "turned itself off: " + g.Tripped : $"on, {g.Checks} checks";
        return g;
    }

    public static string Status => Guard.StatusText!() + $", {Questions:N0} questions, {TablesBuilt:N0} tables built";

    public static void Apply(Harmony h) => LongEventHandler.ExecuteWhenFinished(() =>
    {
        try
        {
            var t = typeof(PlayerItemAccessibilityUtility);
            var acc = AccessTools.Method(t, nameof(PlayerItemAccessibilityUtility.Accessible));
            var pos = AccessTools.Method(t, nameof(PlayerItemAccessibilityUtility.PossiblyAccessible));
            var cacheM = AccessTools.Method(t, "CacheAccessibleThings");
            if (acc == null || pos == null || cacheM == null) { Aside = true; AsideBy = "the game's methods weren't found"; return; }
            things = AccessTools.StaticFieldRefAccess<List<Thing>>(AccessTools.Field(t, "cachedAccessibleThings"));
            possibly = AccessTools.StaticFieldRefAccess<List<ThingDefCount>>(AccessTools.Field(t, "cachedPossiblyAccessibleThings"));
            cache = AccessTools.MethodDelegate<Action<PlanetTile>>(cacheM);
            thingsVersion = AccessTools.FieldRefAccess<List<Thing>, int>("_version");
            possiblyVersion = AccessTools.FieldRefAccess<List<ThingDefCount>, int>("_version");
            var watched = new[] { acc, pos };
            string Others() => string.Join(", ", watched.SelectMany(m => Harmony.GetPatchInfo(m)?.Owners ?? Enumerable.Empty<string>()).Where(o => !o.StartsWith("gabri.bigmappathing")).Distinct());
            AsideBy = Others();
            if (AsideBy.Length > 0) { Aside = true; Log.Message("[BigMapPathing] Item accessibility counted once stands aside: patched by " + AsideBy); return; }
            h.Patch(acc, prefix: new HarmonyMethod(typeof(ItemAccessFast), nameof(Accessible_Prefix)) { priority = Priority.First - 1 });
            h.Patch(pos, prefix: new HarmonyMethod(typeof(ItemAccessFast), nameof(Possibly_Prefix)) { priority = Priority.First - 1 });
            LateChecks.Add("item accessibility counted once", () =>
            {
                if (Aside) return;
                string late = Others();
                if (late.Length == 0) return;
                Aside = true; AsideBy = late;
                Log.Message("[BigMapPathing] Item accessibility counted once stands aside (seen at game start): patched by " + late);
            });
        }
        catch (Exception e) { Aside = true; AsideBy = "setup failed"; Log.Warning($"[BigMapPathing] Item accessibility counted once off: {e.Message}"); }
    });

    private static bool On => S.fastItemAccess && !Aside && Guard.Active && UnityData.IsInMainThread;

    /// <summary>The game's Accessible: Σ stackCount of the cached things of that def ≥ count.</summary>
    public static bool Accessible_Prefix(ThingDef thing, int count, Map map, ref bool __result, bool __runOriginal)
    {
        if (!__runOriginal || !On) return true;
        try
        {
            __result = Have(thing, map) >= count;
            Questions++;
            if (Guard.Due())
            {
                int slow = 0; var list = things!();
                for (int i = 0; i < list.Count; i++) if (list[i].def == thing) slow += list[i].stackCount;
                if (slow >= count != __result) Guard.Trip($"Accessible({thing.defName}, {count}): table {(__result ? "yes" : "no")}, game {(slow >= count ? "yes" : "no")} ({slow})");
                __result = slow >= count;
            }
            return false;
        }
        catch (Exception e) { Guard.Trip("error: " + e.Message); return true; }
    }

    /// <summary>The game's PossiblyAccessible: Accessible, or Σ Count of the cached possibly-accessible entries of that
    /// def ≥ count.</summary>
    public static bool Possibly_Prefix(ThingDef thing, int count, Map map, ref bool __result, bool __runOriginal)
    {
        if (!__runOriginal || !On) return true;
        try
        {
            if (Have(thing, map) >= count) { __result = true; Questions++; return false; }
            cache!(map.Tile);
            var list = possibly!();
            int v = possiblyVersion!(list);
            if (!ReferenceEquals(list, possiblyList) || v != possiblyListVersion)
            {
                possiblyTable.Clear();
                for (int i = 0; i < list.Count; i++)
                {
                    var e = list[i];
                    if (e.ThingDef == null) continue;
                    possiblyTable.TryGetValue(e.ThingDef, out int n);
                    possiblyTable[e.ThingDef] = unchecked(n + e.Count);
                }
                possiblyList = list; possiblyListVersion = v; TablesBuilt++;
            }
            possiblyTable.TryGetValue(thing, out int have);
            __result = have >= count;
            Questions++;
            if (Guard.Due())
            {
                int slow = 0;
                for (int i = 0; i < list.Count; i++) if (list[i].ThingDef == thing) slow = unchecked(slow + list[i].Count);
                if (slow >= count != __result) Guard.Trip($"PossiblyAccessible({thing.defName}, {count}): table {(__result ? "yes" : "no")}, game {(slow >= count ? "yes" : "no")} ({slow})");
                __result = slow >= count;
            }
            return false;
        }
        catch (Exception e) { Guard.Trip("error: " + e.Message); return true; }
    }

    /// <summary>Σ stackCount by def over the game's cached things (rebuilding the game's cache first, as it does).</summary>
    private static int Have(ThingDef thing, Map map)
    {
        cache!(map.Tile);
        var list = things!();
        int v = thingsVersion!(list), tick = Find.TickManager?.TicksGame ?? -1;
        if (!ReferenceEquals(list, haveList) || v != haveVersion || tick != haveTick)
        {
            haveTable.Clear();
            for (int i = 0; i < list.Count; i++)
            {
                var th = list[i];
                haveTable.TryGetValue(th.def, out int n);
                haveTable[th.def] = unchecked(n + th.stackCount);
            }
            haveList = list; haveVersion = v; haveTick = tick; TablesBuilt++;
        }
        haveTable.TryGetValue(thing, out int have);
        return have;
    }
}
