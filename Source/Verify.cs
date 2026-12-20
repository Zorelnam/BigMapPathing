using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.36 paranoid mode. While it's on, a small random sample of the mod's fast answers (1 in N) is checked
/// against vanilla: the same question is asked again with the fast paths switched off (Vanilla = true) and
/// the two answers are compared. Disagreements go to mismatches.csv (at most 25 rows per check per session)
/// and are counted in the settings. Every 20000 ticks the gas and ice trackers are also checked against
/// the whole map.
/// Cost while off: one static bool read per fast answer. While on: about 1/N of the vanilla cost on top.
/// </summary>
public static class Verify
{
    public static volatile bool On;
    /// <summary>While true (on this thread), the mod's fast paths answer exactly like vanilla.</summary>
    [ThreadStatic] public static bool Vanilla;
    public static int Mask = 1023;
    private const int SelfCheckMask = 4095; // v0.73 self-checks: about 1 call in 4096 while paranoid mode is off
    private static uint state = 2463534242u;

    private sealed class Check { public long checks, mismatches; public int logged; public string last = ""; }
    private static readonly Dictionary<string, Check> checks = new();
    private static readonly ConcurrentQueue<string> rows = new();
    private const int MaxRowsPerCheck = 25;

    public static string FilePath => Path.Combine(Path.GetDirectoryName(Stats.FilePath)!, "mismatches.csv");

    public static void Configure(bool on, int rate)
    {
        On = on;
        int r = 1;
        while (r < rate && r < (1 << 20)) r <<= 1;
        Mask = r - 1;
    }

    /// <summary>v1.0.23 (audit A14): how many AsVanilla calls are running on any thread; while 0 the ThreadStatic
    /// flag needn't be read.</summary>
    private static int vanillaDepth;
    private static int countdown = 1;

    /// <summary>True for about 1 in N calls while paranoid mode is on (main thread only). v1.0.23 (audit A14): a
    /// countdown with random gaps (mean N, xorshift: no game RNG) so most calls are one decrement and a branch; the
    /// thread test and the generator run only when the countdown ends.</summary>
    public static bool Sample()
    {
        if (vanillaDepth != 0 && Vanilla) return false;
        if (!On && BigMapPathingMod.Settings?.selfChecks != true) return false;
        if (--countdown > 0) return false; // a racy decrement off the main thread only skews one gap
        uint x = state; x ^= x << 13; x ^= x >> 17; x ^= x << 5; state = x;
        int n = (On ? Mask : SelfCheckMask) + 1;
        countdown = 1 + (int)(x % (uint)(2 * n - 1)); // uniform 1..2n-1, mean n
        return UnityData.IsInMainThread;
    }

    private static Check Get(string name)
    {
        if (!checks.TryGetValue(name, out var c)) checks[name] = c = new Check();
        return c;
    }

    public static void Ok(string name) { Get(name).checks++; SelfChecks.Ok(name); }

    public static void Bad(string name, string detail)
    {
        var c = Get(name);
        c.checks++;
        c.mismatches++;
        c.last = detail;
        SelfChecks.Bad(name, detail);
        if (c.logged >= MaxRowsPerCheck) return;
        c.logged++;
        int tick = Find.TickManager?.TicksGame ?? -1;
        rows.Enqueue(string.Format(CultureInfo.InvariantCulture, "{0:yyyy-MM-dd HH:mm:ss},{1},\"{2}\",\"{3}\"\n",
            DateTime.Now, tick, name, detail.Replace("\"", "'")));
    }

    /// <summary>Runs the vanilla version of a question (fast paths off) and restores the flag.</summary>
    public static T AsVanilla<T>(Func<T> f)
    {
        bool before = Vanilla;
        Vanilla = true;
        System.Threading.Interlocked.Increment(ref vanillaDepth);
        try { return f(); }
        finally { Vanilla = before; System.Threading.Interlocked.Decrement(ref vanillaDepth); }
    }

    public static string Summary()
    {
        if (checks.Count == 0) return On ? "nothing sampled yet" : "off";
        long total = checks.Values.Sum(c => c.checks), bad = checks.Values.Sum(c => c.mismatches);
        return $"{total:N0} answers double-checked, {bad:N0} mismatches";
    }

    public static IEnumerable<string> Lines() =>
        checks.OrderBy(kv => kv.Key, StringComparer.Ordinal)
              .Select(kv => $"{kv.Key}: {kv.Value.checks:N0} checked, {kv.Value.mismatches:N0} mismatched" + (kv.Value.mismatches > 0 ? $" (last: {kv.Value.last})" : ""));

    // ---------------- whole-map checks (from Map.MapPostTick) ----------------
    public static void MapTick(Map map)
    {
        if (!On && BigMapPathingMod.Settings?.selfChecks != true) return;
        // a full-map scan: ~1/3 game day apart in paranoid mode; v1.0.23 (audit A8): also once a game day with
        // ordinary self-checks, where a mismatch turns the gas or ice speed-up off
        int period = On ? 20000 : 60000;
        if ((Find.TickManager.TicksGame + map.uniqueID * 7) % period != 0) return;
        try
        {
            var (gas, missing, built) = FastGas.Coverage(map);
            if (built && BigMapPathingMod.Settings.fastGas)
            {
                if (missing > 0) Bad("gas tracker", $"map {map.uniqueID}: {missing} of {gas} cells with gas were not tracked");
                else Ok("gas tracker");
            }
        }
        catch (Exception e) { Bad("gas tracker", "check failed: " + e.Message); }
        try
        {
            var (cells, missing, built) = FastIce.Coverage(map, permanentOnly: true);
            if (built && BigMapPathingMod.Settings.freezeWaterOnly)
            {
                if (missing > 0) Bad("ice tracker", $"map {map.uniqueID}: {missing} of {cells} water/ice cells were not tracked");
                else Ok("ice tracker");
            }
        }
        catch (Exception e) { Bad("ice tracker", "check failed: " + e.Message); }
    }

    public static string SummaryPath => Path.Combine(Path.GetDirectoryName(Stats.FilePath)!, "paranoid_summary.csv");
    private static int flushes;

    // Main thread, from Stats.MaybeFlush (~every 5 s). The summary is rewritten about once a minute.
    public static void Flush()
    {
        if (On && checks.Count > 0 && ++flushes % 12 == 0)
        {
            try
            {
                var sum = new StringBuilder("time,check,checked,mismatched,lastMismatch\n");
                string now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                foreach (var kv in checks.OrderBy(k => k.Key, StringComparer.Ordinal))
                    sum.Append(now).Append(",\"").Append(kv.Key).Append("\",").Append(kv.Value.checks).Append(',').Append(kv.Value.mismatches)
                       .Append(",\"").Append(kv.Value.last.Replace("\"", "'")).Append("\"\n");
                Stats.CreateDir();
                File.WriteAllText(SummaryPath, sum.ToString());
            }
            catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] paranoid_summary.csv: {e.Message}", 77140434); }
        }
        if (rows.IsEmpty) return;
        var sb = new StringBuilder();
        while (rows.TryDequeue(out var r)) sb.Append(r);
        try
        {
            Stats.CreateDir();
            if (!File.Exists(FilePath)) File.AppendAllText(FilePath, "time,gameTick,check,detail\n");
            File.AppendAllText(FilePath, sb.ToString());
        }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] mismatches.csv: {e.Message}", 77140430); }
    }
}
