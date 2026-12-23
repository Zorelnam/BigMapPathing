using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using HarmonyLib;
using Verse;
using WaylithClr;

namespace BigMapPathing;

/// <summary>
/// v1.0.56 (ADR-0085): one look at three things no profiler shows, during the first two minutes of play of a session. Then it
/// takes itself out and writes one log message. Leaving the game cuts it short, and the next game gets a new one (v1.0.61).
///  - How the runtime compiled the code that ran, from its own list: the proof that the optimizer switch (DebugBuilds) works,
///    and whether other code is left without the optimizer or never gets the second, faster version.
///  - Errors that some code throws and catches without a word. Each costs time and no log shows them.
///  - How often and how long the runtime stopped the whole game, by reason.
/// </summary>
public static class EngineCheck
{
    private const float Seconds = 120f;
    private static bool asked;
    private static Action? step;

    /// <summary>From Game.FinalizeInit: the first game of the session starts it.</summary>
    public static void Start()
    {
        if (asked) return;
        asked = true;
        try { Look.Start(); }
        catch (Exception e) { step = null; Log.Message("[BigMapPathing] Engine check not available: " + e.Message); }
    }

    /// <summary>Once per frame (FrameCap).</summary>
    public static void Frame() => step?.Invoke();

    /// <summary>From GameReset: nobody would empty the runtime's lists in the main menu.</summary>
    public static void GameLeft()
    {
        if (step == null) return;
        asked = false;
        Look.Cut();
    }

    /// <summary>Its own class, so a runtime without these lists only loses the check.</summary>
    private static class Look
    {
        private static readonly string[] groups = { "mods given the optimizer", "methods with Harmony patches", "other methods", "code made while running" };
        private static readonly SelfProfiler.JitCompilation[] jits = new SelfProfiler.JitCompilation[512];
        private static readonly SelfProfiler.RuntimePause[] pauses = new SelfProfiler.RuntimePause[64];
        private static readonly int[,] levels = new int[4, 16];
        private static readonly int[] stops = new int[16];
        private static readonly double[] stopMs = new double[16];
        private static readonly Dictionary<string, int> slow = new(), errors = new();
        private static readonly HashSet<nint> patched = new();
        private static int errorCount;
        private static long from;
        private static float until;
        [ThreadStatic] private static bool inside;

        public static void Start()
        {
            if (SelfProfiler.CaptureJitCompilations) return; // the engine's own profiler is using these lists
            Array.Clear(levels); Array.Clear(stops); Array.Clear(stopMs); slow.Clear(); errors.Clear(); patched.Clear(); errorCount = 0;
            foreach (var m in Harmony.GetAllPatchedMethods())
                try { patched.Add(m.MethodHandle.Value); } catch { } // bugcheck: ok R3 a method without a handle just isn't in the group
            until = UnityEngine.Time.realtimeSinceStartup + Seconds;
            from = Stopwatch.GetTimestamp();
            SelfProfiler.CaptureJitCompilations = true;
            AppDomain.CurrentDomain.FirstChanceException += OnError;
            step = Step;
        }

        public static void Cut() { until = 0f; Step(); }

        private static void Step()
        {
            string note = until == 0f ? " (cut short: the game was left)" : "";
            inside = true; // errors made by the look itself don't count
            try
            {
                for (int n = jits.Length; n == jits.Length;)
                {
                    n = SelfProfiler.DrainJitCompilations(jits);
                    for (int i = 0; i < n; i++) Note(jits[i]);
                }
                for (int n = pauses.Length; n == pauses.Length;)
                {
                    n = SelfProfiler.DrainRuntimePauses(pauses);
                    for (int i = 0; i < n; i++)
                    {
                        if (pauses[i].StartTimestamp < from) continue;
                        int why = (int)pauses[i].Reason & 15;
                        stops[why]++;
                        stopMs[why] += (pauses[i].EndTimestamp - pauses[i].StartTimestamp) * 1000.0 / Stopwatch.Frequency;
                    }
                }
                if (UnityEngine.Time.realtimeSinceStartup < until) return;
            }
            catch (Exception e) { note = " (stopped early: " + e.Message + ")"; }
            finally { inside = false; }
            step = null;
            SelfProfiler.CaptureJitCompilations = false;
            AppDomain.CurrentDomain.FirstChanceException -= OnError;
            Log.Message($"[BigMapPathing] Engine check, first {Stopwatch.GetElapsedTime(from).TotalSeconds:F0} s of play{note}\n{Report()}");
        }

        private static void Note(in SelfProfiler.JitCompilation c)
        {
            int group = 3;
            if (c.MethodKeepAlive.IsAllocated) c.MethodKeepAlive.Free(); // made while running, not from a DLL; the handle is ours to free
            else
            {
                Assembly? dll = null;
                try { dll = MethodBase.GetMethodFromHandle(RuntimeMethodHandle.FromIntPtr(c.MethodHandle))?.Module.Assembly; }
                catch (ArgumentException) { } // bugcheck: ok R3 a method of a generic type can't be looked up this way
                group = dll != null && DebugBuilds.Switched.Contains(dll) ? 0 : patched.Contains(c.MethodHandle) ? 1 : 2;
                if (c.Tier == SelfProfiler.JitCompilationTier.MinOptJitted) Add(slow, dll?.GetName().Name ?? "generic types");
            }
            levels[group, (int)c.Tier & 15]++;
        }

        // Any thread. The first 3,000 are told apart by where they come from; after that they are only counted.
        private static void OnError(object? sender, FirstChanceExceptionEventArgs e)
        {
            if (inside) return;
            inside = true;
            try
            {
                if (Interlocked.Increment(ref errorCount) > 3000) return;
                var way = new StackTrace(1, false).GetFrames().Select(f => f.GetMethod()).Where(m => m?.DeclaringType != null && m.Module != typeof(object).Module)
                    .Take(3).Select(m => m!.DeclaringType!.Name + "." + m.Name);
                string key = e.Exception.GetType().Name + " in " + string.Join(" < ", way);
                lock (errors) Add(errors, key);
            }
            catch { } // bugcheck: ok R3 an error while noting an error must not get out
            finally { inside = false; }
        }

        private static void Add(Dictionary<string, int> d, string key) => d[key] = d.TryGetValue(key, out int n) ? n + 1 : 1;
        private static string Top(Dictionary<string, int> d, int most) => string.Join("; ", d.OrderByDescending(x => x.Value).Take(most).Select(x => x.Key + " " + x.Value));

        private static string Report()
        {
            var lines = new List<string>();
            for (int g = 0; g < groups.Length; g++)
                lines.Add($"  compiled, {groups[g]}: " + string.Join(", ", Enumerable.Range(0, 16).Where(t => levels[g, t] > 0).Select(t => (SelfProfiler.JitCompilationTier)t + " " + levels[g, t]).DefaultIfEmpty("none")));
            lines.Add("  still compiled without the optimizer: " + (slow.Count == 0 ? "none" : Top(slow, 20)));
            lines.Add("  whole game stopped by the runtime: " + string.Join(", ", Enumerable.Range(0, 16).Where(r => stops[r] > 0).Select(r => $"{(SelfProfiler.RuntimePauseReason)r} {stops[r]} times, {stopMs[r]:F0} ms").DefaultIfEmpty("never")));
            lock (errors) lines.Add($"  errors thrown and caught on the way: {errorCount}" + (errors.Count == 0 ? "" : "; most: " + Top(errors, 5)));
            return string.Join("\n", lines);
        }
    }
}
