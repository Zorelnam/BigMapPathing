using System;
using System.Globalization;
using System.IO;
using HarmonyLib;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.36 rate log. The trims that check things less often scale their effects up to keep the same
/// rates. This counts the real outcomes per game day (snow, rain washing filth, fires, game-condition
/// effects, shamblers raised, eggs, wild plants) and writes one line per
/// game day to rates.csv, with the settings in effect. Play a few days with an option on and a few with
/// it off: the per-day numbers should match (within normal randomness).
/// Installed only when switched on at startup; each counter is one addition.
/// </summary>
public static class RateLog
{
    [ThreadStatic] private static bool inSteady;
    private static long cells, filth, fires, conditions, shamblers, wildEggs, tameEggs, plants;
    private static double snowAdded, snowMelted;
    private static int startTick = -1, lastDay = -1;
    private static long thinnedAtStart;
    public static bool Installed;

    public static string FilePath => Path.Combine(Path.GetDirectoryName(Stats.FilePath)!, "rates.csv");
    private const string Header = "time,gameTick,ticks,groundWeatherFactor,wildlifeLod,lodInterval,cellVisits,snowAddedPerDay,snowMeltedPerDay,filthWashedPerDay,firesPerDay,conditionEffectsPerDay,shamblersRaisedPerDay,wildEggsPerDay,tameEggsPerDay,wildPlantsGrownPerDay,plantsThinnedPerDay,plantPct,thinExistingPlants,plantBatch,skipFullSnow,herdLod";

    public static void Apply(Harmony h)
    {
        var steady = AccessTools.Method(typeof(SteadyEnvironmentEffects), nameof(SteadyEnvironmentEffects.SteadyEnvironmentEffectsTick));
        h.Patch(steady, prefix: new HarmonyMethod(typeof(RateLog), nameof(Steady_Prefix)) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(RateLog), nameof(Steady_Finalizer)) { priority = Priority.Last });
        h.Patch(AccessTools.Method(typeof(SteadyEnvironmentEffects), "DoCellSteadyEffects"), postfix: new HarmonyMethod(typeof(RateLog), nameof(Cell_Postfix)));
        h.Patch(AccessTools.Method(typeof(SnowGrid), nameof(SnowGrid.AddDepth)),
            prefix: new HarmonyMethod(typeof(RateLog), nameof(Snow_Prefix)) { priority = Priority.First },
            finalizer: new HarmonyMethod(typeof(RateLog), nameof(Snow_Finalizer)) { priority = Priority.Last });
        h.Patch(AccessTools.Method(typeof(Filth), nameof(Filth.ThinFilth)), postfix: new HarmonyMethod(typeof(RateLog), nameof(Filth_Postfix)));
        h.Patch(AccessTools.Method(typeof(FireUtility), nameof(FireUtility.TryStartFireIn)), postfix: new HarmonyMethod(typeof(RateLog), nameof(Fire_Postfix)));
        h.Patch(AccessTools.Method(typeof(GameConditionManager), nameof(GameConditionManager.DoSteadyEffects)), postfix: new HarmonyMethod(typeof(RateLog), nameof(Condition_Postfix)));
        h.Patch(AccessTools.Method(typeof(CompEggLayer), nameof(CompEggLayer.ProduceEgg)), postfix: new HarmonyMethod(typeof(RateLog), nameof(Egg_Postfix)));
        h.Patch(AccessTools.Method(typeof(WildPlantSpawner), nameof(WildPlantSpawner.CheckSpawnWildPlantAt)), postfix: new HarmonyMethod(typeof(RateLog), nameof(Plant_Postfix)));
        var shambler = AccessTools.Method(typeof(MutantUtility), nameof(MutantUtility.ResurrectAsShambler));
        if (shambler != null) h.Patch(shambler, postfix: new HarmonyMethod(typeof(RateLog), nameof(Shambler_Postfix)));
        Installed = true;
        Stats.RotateIfHeaderChanged(FilePath, Header);
    }

    public static void Steady_Prefix() => inSteady = true;
    public static Exception? Steady_Finalizer(Exception? __exception) { inSteady = false; return __exception; }
    public static void Cell_Postfix() => cells++;

    // The ground-weather option repeats AddDepth from inside AddDepth; only the outermost call measures.
    [ThreadStatic] private static int snowDepth;
    public static void Snow_Prefix(SnowGrid __instance, IntVec3 c, out float __state)
    {
        snowDepth++;
        __state = inSteady ? __instance.GetDepth(c) : 0f;
    }
    public static Exception? Snow_Finalizer(SnowGrid __instance, IntVec3 c, float __state, Exception? __exception)
    {
        if (--snowDepth > 0 || !inSteady) { if (snowDepth < 0) snowDepth = 0; return __exception; }
        float d = __instance.GetDepth(c) - __state;
        if (d > 0f) snowAdded += d; else snowMelted -= d;
        return __exception;
    }

    // __runOriginal: the ground-weather option runs the repeats itself and skips the outer call; count real runs only.
    public static void Filth_Postfix(bool __runOriginal) { if (inSteady && __runOriginal) filth++; }
    public static void Fire_Postfix(bool __result) { if (inSteady && __result) fires++; }
    public static void Condition_Postfix(bool __runOriginal) { if (inSteady && __runOriginal) conditions++; }
    public static void Shambler_Postfix() => shamblers++;
    public static void Egg_Postfix(CompEggLayer __instance) { if (__instance.parent?.Faction == null) wildEggs++; else tameEggs++; }
    public static void Plant_Postfix(bool __result) { if (__result) plants++; }

    // Main thread, from Stats.MaybeFlush. One line per game day.
    public static void MaybeWrite(int gameTick)
    {
        if (!Installed) return;
        if (startTick < 0 || gameTick < startTick) { Reset(gameTick); return; }
        int day = gameTick / GenDate.TicksPerDay;
        if (lastDay < 0) lastDay = day;
        if (day == lastDay) return;
        lastDay = day;
        int ticks = gameTick - startTick;
        if (ticks <= 0) { Reset(gameTick); return; }
        if (!BigMapPathingMod.Settings.rateLog) { Reset(gameTick); return; }
        // v1.0.30 (audit G18): a day whose settings changed part-way mixes two rates; it is skipped
        if (Snapshot() != settingsAtStart) { Reset(gameTick); return; }
        double f = (double)GenDate.TicksPerDay / ticks;
        var s = BigMapPathingMod.Settings;
        var inv = CultureInfo.InvariantCulture;
        string line = string.Format(inv, "{0:yyyy-MM-dd HH:mm:ss},{1},{2},{3},{4},{5},{6},{7:F1},{8:F1},{9:F1},{10:F2},{11:F1},{12:F2},{13:F2},{14:F2},{15:F1},{16:F1},{17},{18},{19},{20},{21}\n",
            DateTime.Now, gameTick, ticks, s.groundWeatherFactor, s.wildlifeLod, s.lodInterval, cells,
            snowAdded * f, snowMelted * f, filth * f, fires * f, conditions * f, shamblers * f, wildEggs * f, tameEggs * f, plants * f,
            (WorldTrims.PlantsThinned - thinnedAtStart) * f, s.plantPct, s.thinExistingPlants, s.plantBatch, s.skipFullSnow, s.herdLod);
        try
        {
            Stats.CreateDir();
            if (!File.Exists(FilePath)) File.AppendAllText(FilePath, Header + "\n");
            File.AppendAllText(FilePath, line);
        }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] rates.csv: {e.Message}", 77140431); }
        Reset(gameTick);
    }

    private static void Reset(int gameTick)
    {
        startTick = gameTick;
        lastDay = gameTick / GenDate.TicksPerDay;
        cells = filth = fires = conditions = shamblers = wildEggs = tameEggs = plants = 0;
        snowAdded = snowMelted = 0;
        thinnedAtStart = WorldTrims.PlantsThinned;
        settingsAtStart = Snapshot();
    }

    private static string settingsAtStart = "";
    private static string Snapshot()
    {
        var s = BigMapPathingMod.Settings;
        return string.Join("|", s.groundWeatherFactor, s.wildlifeLod, s.lodInterval, s.plantPct, s.thinExistingPlants, s.plantBatch, s.skipFullSnow, s.herdLod);
    }
}
