using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>Plant long-tick profile (scope "plants" → profile_plants.csv).</summary>
public static class PlantProfiler
{
    public static Profiler.Scope Scope = null!;
    public static string Status => Scope?.Status ?? "not applied";
    public static bool Active => Scope != null && Profiler.ActiveScope == Scope.Id;

    public static void Apply(Harmony h)
    {
        var s = Scope = Profiler.NewScope("plants", "profile_plants.csv", () => BigMapPathingMod.Settings.profilePlants);
        MethodBase? Getter(Type t, string prop) => AccessTools.PropertyGetter(t, prop);
        void A(int d, string label, MethodBase? m) => Profiler.Add(h, s, d, label, m);

        Profiler.AddRoot(h, s, "Plant.TickLong (total)", AccessTools.Method(typeof(Plant), nameof(Plant.TickLong)));

        if (!BigMapPathingMod.Settings.profileDetail)
        {
            Profiler.Finish(s);
            return;
        }

        A(1, "CheckMakeLeafless", AccessTools.Method(typeof(Plant), "CheckMakeLeafless"));
        A(1, "ThingWithComps.TickLong (comps)", AccessTools.Method(typeof(ThingWithComps), nameof(ThingWithComps.TickLong)));
        Profiler.AddAll(h, s, 1, typeof(PlantUtility), nameof(PlantUtility.GrowthSeasonNow));
        A(1, "GrowthPerTick", Getter(typeof(Plant), "GrowthPerTick"));
        A(2, "GrowthRate", Getter(typeof(Plant), nameof(Plant.GrowthRate)));
        A(3, "Factor_Fertility", Getter(typeof(Plant), nameof(Plant.GrowthRateFactor_Fertility)));
        A(3, "Factor_Temperature", Getter(typeof(Plant), nameof(Plant.GrowthRateFactor_Temperature)));
        A(3, "Factor_Light", Getter(typeof(Plant), nameof(Plant.GrowthRateFactor_Light)));
        A(3, "Factor_NoxiousHaze", Getter(typeof(Plant), nameof(Plant.GrowthRateFactor_NoxiousHaze)));
        A(3, "Factor_Drought", Getter(typeof(Plant), nameof(Plant.GrowthRateFactor_Drought)));
        A(1, "LifeStage", Getter(typeof(Plant), nameof(Plant.LifeStage)));
        A(1, "CurrentlyCultivated", AccessTools.Method(typeof(Plant), "CurrentlyCultivated"));
        A(1, "HasEnoughLightToGrow", Getter(typeof(Plant), "HasEnoughLightToGrow"));
        A(1, "CurrentDyingDamagePerTick (Dying)", Getter(typeof(Plant), nameof(Plant.CurrentDyingDamagePerTick)));
        A(1, "Thing.TakeDamage (rot)", AccessTools.Method(typeof(Thing), nameof(Thing.TakeDamage)));
        Profiler.AddAll(h, s, 2, typeof(Thing), nameof(Thing.Destroy));
        Profiler.AddAll(h, s, 3, typeof(Thing), nameof(Thing.DeSpawn), "Thing.DeSpawn");
        Profiler.AddAll(h, s, 4, typeof(ThingOwner<Thing>), "Remove", "ThingOwner.Remove (map.spawnedThings)");
        FastSpawnedRemove.SlotSearch = Profiler.Manual(s, 5, "search (LastIndexOf; in unordered mode the whole swap-removal)"); // v1.0.29 (audit F28)
        FastSpawnedRemove.SlotRemoveAt = Profiler.Manual(s, 5, "RemoveAt (shift)");
        FastSpawnedRemove.SlotNotify = Profiler.Manual(s, 5, "NotifyRemoved");
        Profiler.AddAll(h, s, 4, typeof(ListerThings), nameof(ListerThings.Remove), "ListerThings.Remove (all listers)");

        Profiler.Finish(s);
    }
}
