using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v1.0.34 (audit K2 + the rest of G6, ADR-0072): a calm A/B speed test inside one running game. The storyteller and
/// autosaves are held (no raids or visitors mid-test), profilers and logs other than the speed log are off, and the
/// game runs at Superfast in blocks of a fixed number of game ticks: one warm-up block, then A B B A A B B A. A = your
/// settings with the Vanilla-safe preset's values (no trims), B = your settings. Each block's first 250 ticks after a
/// switch are not counted. Result: ticks per real second for each block, the medians and the difference, and which
/// blocks ran at the speed's cap (they measure the cap, not the mod). Settings are put back at the end; nothing is
/// written to your settings file. The game is changed (time passed with no events): don't save afterwards.
/// </summary>
public static class CalmAB
{
    public const int BlockTicks = 2500, SettleTicks = 250;
    private static readonly char[] Order = { 'W', 'A', 'B', 'B', 'A', 'A', 'B', 'B', 'A' };
    private sealed class Block { public char who; public int ticks; public double secs; public int frames; public bool interrupted; public float target; }

    private static Harmony? harmony;
    private static BigMapPathingSettings? mine, a, b;
    private static readonly List<Block> blocks = new();
    private static int index = -1, ticksInBlock;
    private static double lastReal;
    private static Game? game;
    public static string Status { get; private set; } = "";
    public static bool Running => index >= 0;

    public static void Start()
    {
        if (Running || TestRunner.Running) return;
        game = Current.Game;
        if (game == null || Find.CurrentMap == null) { Messages.Message("Big Map Pathing: load a save first.", MessageTypeDefOf.RejectInput, false); return; }
        foreach (var w in Find.WindowStack.Windows.ToList()) if (w.forcePause) Find.WindowStack.TryRemove(w, false);
        mine = BigMapPathingMod.Settings.Copy();
        b = Quiet(mine.Copy());
        a = Quiet(Presets.ValuesOn(mine, 0));
        blocks.Clear();
        harmony = new Harmony("gabri.bigmappathing.calmab");
        harmony.Patch(AccessTools.Method(typeof(Storyteller), nameof(Storyteller.StorytellerTick)), prefix: new HarmonyMethod(typeof(CalmAB), nameof(Hold_Prefix)) { priority = Priority.First }); // before our real-time autosave and any other prefix
        harmony.Patch(AccessTools.Method(typeof(Autosaver), nameof(Autosaver.AutosaverTick)), prefix: new HarmonyMethod(typeof(CalmAB), nameof(Hold_Prefix)) { priority = Priority.First }); // before our real-time autosave and any other prefix
        harmony.Patch(AccessTools.Method(typeof(TickManager), nameof(TickManager.DoSingleTick)), postfix: new HarmonyMethod(typeof(CalmAB), nameof(Tick_Postfix)));
        harmony.Patch(AccessTools.Method(typeof(TickManager), nameof(TickManager.TickManagerUpdate)), postfix: new HarmonyMethod(typeof(CalmAB), nameof(Frame_Postfix)));
        index = -1;
        Next();
        Log.Message("[BigMapPathing] Calm A/B test started: A = your settings with Vanilla-safe values, B = your settings; storyteller and autosaves held.");
    }

    // speed log only (ADR-0021: judge speed with profilers off)
    private static BigMapPathingSettings Quiet(BigMapPathingSettings s)
    {
        s.writeStats = s.profilePlants = s.profilePawns = s.profileMap = s.profileStats = s.profileWorld = false;
        s.profileWorkGivers = s.modCost = s.profileFrame = s.profileUi = s.profileMapGen = s.profileCombat = s.pathHeatmaps = false;
        s.profileSpikes = s.profileThings = s.profileEvents = s.profileDiag = s.profileDetail = s.profileStoryteller = s.profileLookups = false;
        s.writeSpeed = true;
        return s;
    }

    public static bool Hold_Prefix(bool __runOriginal) => __runOriginal && !Running;

    private static void Next()
    {
        index++;
        if (index >= Order.Length) { Finish(null); return; }
        char who = Order[index];
        Presets.Use(who == 'A' ? a! : b!);
        blocks.Add(new Block { who = who });
        ticksInBlock = 0;
        lastReal = -1;
        Find.TickManager.CurTimeSpeed = TimeSpeed.Superfast;
    }

    public static void Tick_Postfix()
    {
        if (!Running) return;
        if (!ReferenceEquals(Current.Game, game)) { Finish("the game was left"); return; }
        ticksInBlock++;
        var blk = blocks[blocks.Count - 1];
        if (ticksInBlock == SettleTicks) lastReal = Time.realtimeSinceStartupAsDouble; // count from here
        else if (ticksInBlock > SettleTicks) blk.ticks++;
        if (ticksInBlock >= BlockTicks) Next();
    }

    public static void Frame_Postfix(TickManager __instance)
    {
        if (!Running || blocks.Count == 0) return;
        var blk = blocks[blocks.Count - 1];
        double now = Time.realtimeSinceStartupAsDouble;
        if (lastReal >= 0)
        {
            if (__instance.Paused || __instance.CurTimeSpeed != TimeSpeed.Superfast) { blk.interrupted = true; if (!__instance.Paused) __instance.CurTimeSpeed = TimeSpeed.Superfast; }
            else { blk.secs += now - lastReal; blk.frames++; blk.target = __instance.TickRateMultiplier * 60f; }
            lastReal = now;
        }
        Status = $"running: block {index + 1}/{Order.Length} ({(Order[index] == 'W' ? "warm-up" : Order[index].ToString())}), {ticksInBlock}/{BlockTicks} ticks";
    }

    public static void Stop() => Finish("stopped by you");
    public static void GameLeft() => Finish("the game was left");

    private static void Finish(string? why)
    {
        if (!Running) return;
        index = -1;
        try { harmony?.UnpatchAll(harmony.Id); } catch { } // bugcheck: ok R3 best effort, the hooks check Running anyway
        harmony = null;
        if (mine != null) Presets.Use(mine);
        game = null;
        var sb = new StringBuilder();
        sb.AppendLine($"Calm A/B test, {DateTime.Now:yyyy-MM-dd HH:mm}, Big Map Pathing v{BigMapPathingMod.ModVersion}{(why != null ? " (ended early: " + why + ")" : "")}");
        sb.AppendLine("A = your settings with the Vanilla-safe preset's values (no trims); B = your settings. Profilers off, storyteller and autosaves held.");
        sb.AppendLine($"Blocks of {BlockTicks} game ticks at Superfast, first {SettleTicks} after each switch not counted; W = warm-up (not compared).");
        var tpsA = new List<double>(); var tpsB = new List<double>();
        foreach (var blk in blocks)
        {
            if (blk.secs <= 0) continue;
            double tps = blk.ticks / blk.secs;
            bool capped = blk.target > 0 && tps >= 0.95 * blk.target;
            sb.AppendLine($"  {blk.who}: {tps:F1} TPS ({blk.ticks} ticks in {blk.secs:F1} s, {blk.frames / blk.secs:F1} FPS){(capped ? " AT THE SPEED CAP" : "")}{(blk.interrupted ? " (paused or slowed meanwhile)" : "")}");
            if (blk.who == 'A' && blk.ticks >= BlockTicks - SettleTicks) tpsA.Add(tps);
            if (blk.who == 'B' && blk.ticks >= BlockTicks - SettleTicks) tpsB.Add(tps);
        }
        if (tpsA.Count > 0 && tpsB.Count > 0)
        {
            double ma = Median(tpsA), mb = Median(tpsB);
            sb.AppendLine($"Median TPS: A {ma:F1}, B {mb:F1}: B is {(mb - ma) / ma * 100.0:+0.0;-0.0}% vs A ({tpsA.Count} and {tpsB.Count} full blocks).");
        }
        else sb.AppendLine("Not enough full blocks to compare.");
        string text = sb.ToString();
        Status = tpsA.Count > 0 && tpsB.Count > 0 ? text.Split('\n').First(l => l.StartsWith("Median")) : "ended: " + (why ?? "done");
        try { File.AppendAllText(Path.Combine(Path.GetDirectoryName(Stats.FilePath)!, "calm_ab.txt"), text + "\n"); } catch (Exception e) { Log.Warning("[BigMapPathing] Calm A/B: could not write calm_ab.txt: " + e.Message); }
        Log.Message("[BigMapPathing] " + text);
        try { Find.TickManager.CurTimeSpeed = TimeSpeed.Paused; } catch { } // bugcheck: ok R3 no game left
        if (why == null) Messages.Message("Big Map Pathing: calm A/B test finished (calm_ab.txt). Don't save this game.", MessageTypeDefOf.NeutralEvent, false);
    }

    private static double Median(List<double> v) { v.Sort(); int n = v.Count; return n % 2 == 1 ? v[n / 2] : (v[n / 2 - 1] + v[n / 2]) / 2; }
}
