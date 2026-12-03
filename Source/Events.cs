using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Text;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI.Group;

namespace BigMapPathing;

/// <summary>
/// v0.23 event timeline (events.csv): letters, incidents, game conditions (cold snap, toxic fallout...),
/// weather changes and new AI groups (raids, caravans, visitors, swarms), with real time and game tick,
/// so a TPS drop in speed.csv can be matched to what was happening.
/// </summary>
public static class Events
{
    private static readonly ConcurrentQueue<string> lines = new();
    public static long Logged;
    public static string FilePath => Path.Combine(Path.GetDirectoryName(Stats.FilePath)!, "events.csv");

    public static void Apply(Harmony h)
    {
        void P(System.Reflection.MethodBase? m, string postfix)
        {
            if (m == null) { Log.Warning($"[BigMapPathing] events: method for {postfix} not found"); return; }
            h.Patch(m, postfix: new HarmonyMethod(typeof(Events), postfix));
        }
        P(AccessTools.Method(typeof(LetterStack), nameof(LetterStack.ReceiveLetter), new[] { typeof(Letter), typeof(string), typeof(int), typeof(bool) }), nameof(Letter_Postfix));
        P(AccessTools.Method(typeof(IncidentWorker), nameof(IncidentWorker.TryExecute)), nameof(Incident_Postfix));
        P(AccessTools.Method(typeof(GameConditionManager), nameof(GameConditionManager.RegisterCondition)), nameof(Condition_Postfix));
        P(AccessTools.Method(typeof(WeatherManager), nameof(WeatherManager.TransitionTo)), nameof(Weather_Postfix));
        P(AccessTools.Method(typeof(LordMaker), nameof(LordMaker.MakeNewLord)), nameof(Lord_Postfix));
    }

    public static void Add(string type, string detail)
    {
        if (lines.Count > 5000) return;
        int tick = Find.TickManager?.TicksGame ?? -1;
        lines.Enqueue(string.Format(CultureInfo.InvariantCulture, "{0:yyyy-MM-dd HH:mm:ss},{1},{2},\"{3}\"\n",
            DateTime.Now, tick, type, detail.Replace("\"", "'").Replace("\n", " ")));
        Logged++;
    }

    public static void Letter_Postfix(Letter let)
    {
        try { Add("letter", $"{let.Label.ToString()} ({let.def?.defName})"); } catch { }
    }

    public static void Incident_Postfix(IncidentWorker __instance, IncidentParms parms, bool __result)
    {
        try
        {
            string where = parms?.target is Map m ? $"map {m.uniqueID}" : parms?.target?.ToString() ?? "-";
            Add("incident", $"{__instance.def?.defName}{(__result ? "" : " (failed)")}, points {parms?.points:F0}, {where}");
        }
        catch { }
    }

    public static void Condition_Postfix(GameCondition cond)
    {
        try { Add("condition", $"{cond.def?.defName}, {cond.Duration / 60000f:F1} days"); } catch { }
    }

    public static void Weather_Postfix(WeatherDef newWeather)
    {
        try { Add("weather", newWeather?.defName ?? "?"); } catch { }
    }

    public static void Lord_Postfix(Lord __result)
    {
        try
        {
            if (__result == null) return;
            Add("group", $"{__result.LordJob?.GetType().Name}, {__result.faction?.Name ?? "no faction"}, {__result.ownedPawns.Count} pawns at start");
        }
        catch { }
    }

    // Main thread, from Stats.MaybeFlush.
    public static void Flush()
    {
        if (lines.IsEmpty) return;
        var sb = new StringBuilder();
        while (lines.TryDequeue(out var l)) sb.Append(l);
        try
        {
            Stats.CreateDir();
            if (!File.Exists(FilePath)) File.AppendAllText(FilePath, "time,gameTick,type,detail\n");
            File.AppendAllText(FilePath, sb.ToString());
        }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] events.csv: {e.Message}", 77140412); }
    }
}
