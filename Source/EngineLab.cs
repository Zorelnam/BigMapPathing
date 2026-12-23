using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v1.0.56 (ADR-0090) engine settings test (tests menu, nothing runs until it is started). Some things are fixed the moment the
/// game starts: the memory cleaner .NET uses, and how other mods' code is compiled. They can't be compared inside one game, so
/// this plays the same stretch of the copied colony ("BMP-endgame") in a fresh game per setup: 5,000 ticks to warm up, then
/// 20,000 measured, at speed 3, with the storyteller and autosaves held, profilers off and the same random numbers at the
/// start. Every setup runs three times in turns, so a slow drift of the PC cancels out. One more session at the end times the
/// other mods' own code (ModCost). Results: engine_lab.csv, mod_cost.csv and a summary in testday_results.txt. The
/// environment variables live only in the games this test starts; no file of the game is touched.
/// </summary>
public static class EngineLab
{
    public sealed record Setup(string Name, Action<BigMapPathingSettings>? Change, params (string name, string value)[] Env);

    /// <summary>The first is what the others are compared with. Every setup starts from the player's settings with the two options
    /// under test on. Values are hexadecimal, as .NET wants them.</summary>
    public static readonly Setup[] Setups =
    {
        new("normal start from Steam", null, ("DOTNET_gcServer", "0")),
        new("the same without the optimizer for Debug-built mods", s => s.optimizeDebugMods = false, ("DOTNET_gcServer", "0")),
        new("server garbage collector", null, ("DOTNET_gcServer", "1"), ("DOTNET_GCHeapCount", Math.Clamp(Environment.ProcessorCount / 2, 2, 8).ToString("X")), ("DOTNET_GCNoAffinitize", "1")), // as GcTuner sets it
        new("normal start, things in view at the game's own update rate", s => s.fastViewRate = false, ("DOTNET_gcServer", "0")),
    };
    private static readonly Setup timers = new("what the other mods' own code costs (timers on, not comparable)", null, ("DOTNET_gcServer", "0"));

    private static readonly Setup[] order = Setups.Concat(Enumerable.Reverse(Setups)).Concat(Setups).Append(timers).ToArray();

    public static int Sessions => order.Length;
    public static int Minutes => Sessions * 9 / 2;
    public static Setup Of(int session) => order[session];
    public static void ApplySettings(BigMapPathingSettings s, int session)
    {
        s.optimizeDebugMods = s.fastViewRate = true;
        s.speedReadout = false;
        Of(session).Change?.Invoke(s);
    }

    /// <summary>Did this game start with the session's variables? Not if the player had to start it by hand.</summary>
    public static bool Started(int session) => Of(session).Env.All(e => Environment.GetEnvironmentVariable(e.name) == e.value);
    public static string Title(int session) => $"engine settings, session {session + 1} of {Sessions}: {Of(session).Name}";

    /// <summary>For the next game: this test's variables out, then the session's in (null = the test is over).</summary>
    public static void SetEnvironment(ProcessStartInfo psi, int? session)
    {
        foreach (var (name, _) in order.SelectMany(s => s.Env)) psi.Environment.Remove(name);
        if (session is int i) foreach (var (name, value) in Of(i).Env) psi.Environment[name] = value;
    }

    // ---------------- one session ----------------
    private const int WarmTicks = 5000, MeasureTicks = 20000, Seed = 20261222;
    public const int Ticks = WarmTicks + MeasureTicks;
    private static int startTick; // bugcheck: ok R8 one session per launch
    private static bool measuring, hooked;
    private static double real0, pause0, startSeconds;
    private static long sim0, ticks0;
    private static int frames0, gen00, gen10, gen20;
    private static string FilePath => Path.Combine(Path.GetDirectoryName(Stats.FilePath)!, "engine_lab.csv");

    public static void Begin(int session)
    {
        using (var game = Process.GetCurrentProcess()) startSeconds = (DateTime.Now - game.StartTime).TotalSeconds; // from starting the game to playing the colony
        if (Of(session) == timers) ModCost.StartForTest();
        if (!hooked)
        {
            hooked = true;
            new Harmony("gabri.bigmappathing.lab").Patch(AccessTools.Method(typeof(Storyteller), nameof(Storyteller.StorytellerTick)), prefix: new HarmonyMethod(typeof(EngineLab), nameof(Hold_Prefix)) { priority = Priority.First }); // before our own profilers
        }
        measuring = false;
        startTick = Find.TickManager.TicksGame;
        AccessTools.Field(typeof(Rand), "seed").SetValue(null, (uint)Seed); // Rand.Seed itself complains outside a PushState
        AccessTools.Field(typeof(Rand), "iterations").SetValue(null, 0u);
    }

    public static bool Hold_Prefix(bool __runOriginal) => __runOriginal && !TestRunner.Running;

    /// <summary>Every frame while the session runs; true when it is done, with its result line.</summary>
    public static bool Done(string run, int session, out string line)
    {
        line = "";
        int t = Find.TickManager.TicksGame - startTick;
        if (!measuring)
        {
            if (t < WarmTicks) return false;
            measuring = true;
            if (Of(session) == timers) ModCost.Restart();
            real0 = Time.realtimeSinceStartupAsDouble; sim0 = SpeedTrims.TotalSim; ticks0 = SpeedTrims.TotalTicks; frames0 = Time.frameCount;
            gen00 = GC.CollectionCount(0); gen10 = GC.CollectionCount(1); gen20 = GC.CollectionCount(2); pause0 = GC.GetTotalPauseDuration().TotalMilliseconds;
            return false;
        }
        long ticks = SpeedTrims.TotalTicks - ticks0;
        if (ticks < MeasureTicks) return false;
        double secs = Time.realtimeSinceStartupAsDouble - real0, simMs = (SpeedTrims.TotalSim - sim0) * 1000.0 / Stopwatch.Frequency;
        int frames = Math.Max(1, Time.frameCount - frames0);
        var inv = CultureInfo.InvariantCulture;
        line = string.Format(inv, "{0:F1} TPS, {1:F3} ms per tick, {2:F2} ms per frame outside ticks, {3:F1} FPS, memory cleanups {4}/{5}/{6} stopping the game {7:F0} ms in {8:F0} s, {9} MB",
            ticks / secs, simMs / ticks, (secs * 1000 - simMs) / frames, frames / secs, GC.CollectionCount(0) - gen00, GC.CollectionCount(1) - gen10, GC.CollectionCount(2) - gen20,
            GC.GetTotalPauseDuration().TotalMilliseconds - pause0, secs, Environment.WorkingSet / 1048576);
        const string head = "run,session,setup,version,time,tps,simMsPerTick,otherMsPerFrame,fps,ticks,seconds,gen0,gen1,gen2,gcPauseMs,workingSetMB,serverGC,heaps,startSeconds";
        Stats.CreateDir();
        Stats.RotateIfHeaderChanged(FilePath, head);
        if (!File.Exists(FilePath)) File.AppendAllText(FilePath, head + "\n");
        File.AppendAllText(FilePath, string.Format(inv, "{0},{1},\"{2}\",{3},{4:yyyy-MM-dd HH:mm:ss},{5:F2},{6:F4},{7:F3},{8:F2},{9},{10:F2},{11},{12},{13},{14:F1},{15},{16},{17},{18:F0}\n",
            run, session + 1, Of(session).Name, BigMapPathingMod.ModVersion, DateTime.Now, ticks / secs, simMs / ticks, (secs * 1000 - simMs) / frames, frames / secs, ticks, secs,
            GC.CollectionCount(0) - gen00, GC.CollectionCount(1) - gen10, GC.CollectionCount(2) - gen20, GC.GetTotalPauseDuration().TotalMilliseconds - pause0, Environment.WorkingSet / 1048576,
            System.Runtime.GCSettings.IsServerGC, GcTuner.HeapCount(), startSeconds));
        if (Of(session) == timers) line += "\n  ms per tick: " + ModCost.Finish(ticks);
        return true;
    }

    /// <summary>One line per setup: its sessions' TPS, and the mean against the first setup's.</summary>
    public static IEnumerable<string> Summary(string run)
    {
        if (!File.Exists(FilePath)) yield break;
        var rows = File.ReadLines(FilePath).Where(x => x.StartsWith(run + ",")).ToList();
        double first = 0;
        foreach (var s in Setups)
        {
            var tps = rows.Where(x => x.Contains(",\"" + s.Name + "\",")).Select(x => double.Parse(x.Split(new[] { "\"," }, StringSplitOptions.None)[1].Split(',')[2], CultureInfo.InvariantCulture)).ToList();
            if (tps.Count == 0) { yield return $"  {s.Name}: no result (the game didn't start or finish with it)"; continue; }
            double mean = tps.Average();
            if (first == 0) first = mean;
            yield return $"  {s.Name}: {string.Join(", ", tps.Select(x => x.ToString("F0")))} TPS{(s == Setups[0] ? "" : $", mean {(mean / first - 1) * 100:+0.0;-0.0}%")}";
        }
    }
}
