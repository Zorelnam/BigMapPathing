using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using HarmonyLib;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.85 garbage collection details (gc_events.csv, with Diagnostics on). The 2026-12-08 test showed small cleanups
/// at 16 MB per heap cost ~15 ms each, but full (gen 2) cleanups of the ~9 GB heap still froze the game for ~1.2 s,
/// and with SustainedLowLatency full cleanups are supposed to run in the background. This records, for every
/// gen 1/gen 2 cleanup and every cleanup that paused the game 50 ms or more: why the runtime started it (allocation,
/// low memory, or "induced" = some code asked for it), whether it was blocking or in the background, the pause, and
/// the heap before/after. If code asks for a cleanup (GC.Collect), the first call from each place is logged with
/// the calling methods, so a mod forcing full cleanups can be named. Listening is only on while Diagnostics is on.
/// </summary>
public sealed class GcEvents : EventListener
{
    private static GcEvents? instance;
    private static readonly object gate = new();
    private static readonly List<string> pending = new();
    private static readonly Dictionary<long, (int depth, int reason, int type, DateTime ts)> starts = new(); // bugcheck: ok R1 keyed by the runtime GC index, not a map or thing id
    private static readonly HashSet<string> callersSeen = new();
    private static bool header, collectHooked;
    public static long Induced, FullBlocking, Recorded;

    private static readonly string[] Reasons = { "small allocations", "induced (GC.Collect)", "low memory", "empty", "large allocations",
        "out of space (small heap)", "out of space (large heap)", "induced, not forced", "stress", "low memory (induced)", "induced compacting",
        "low memory (host)", "PM full GC", "low memory (host, blocking)", "big heap", "BGC tuning", "PM induced" };
    private static readonly string[] Types = { "blocking", "background", "blocking during background" };

    private static string Dir => Path.GetDirectoryName(Stats.FilePath)!;

    public static void Start(Harmony h)
    {
        try { instance ??= new GcEvents(); }
        catch (Exception e) { Log.Warning($"[BigMapPathing] GC events unavailable on this runtime: {e.Message}"); }
        if (collectHooked) return;
        collectHooked = true;
        // who asks for cleanups: every GC.Collect overload (best effort; the runtime's own calls aren't seen here)
        foreach (var m in typeof(GC).GetMethods().Where(m => m.Name == nameof(GC.Collect)))
        {
            try { h.Patch(m, prefix: new HarmonyMethod(typeof(GcEvents), nameof(Collect_Prefix))); }
            catch { }
        }
    }

    private static EventSource? runtimeSource;
    private static volatile bool streamOff;

    protected override void OnEventSourceCreated(EventSource source)
    {
        if (source.Name == "Microsoft-Windows-DotNETRuntime")
        {
            runtimeSource = source;
            EnableEvents(source, EventLevel.Informational, (EventKeywords)0x1); // GC keyword
        }
    }

    /// <summary>v1.0.27 (audit E12): with Diagnostics switched off the runtime's GC event stream is turned off too (it
    /// kept decoding 10-20 events per collection on its own thread); switched on again, the stream comes back.</summary>
    public static void SyncStream()
    {
        var src = runtimeSource;
        if (instance == null || src == null) return;
        bool want = BigMapPathingMod.Settings.profileDiag;
        if (want == !streamOff) return;
        try
        {
            if (want) instance.EnableEvents(src, EventLevel.Informational, (EventKeywords)0x1); else instance.DisableEvents(src);
            streamOff = !want;
        }
        catch (Exception e) { Log.WarningOnce("[BigMapPathing] GC events: " + e.Message, 77140471); }
    }

    protected override void OnEventWritten(EventWrittenEventArgs e)
    {
        try
        {
            if (!BigMapPathingMod.Settings.profileDiag) return; // the stream is switched off from the main thread (SyncStream)
            if (e.EventName != null && e.EventName.StartsWith("GCStart"))
            {
                long count = Convert.ToInt64(e.Payload![0]);
                int depth = Convert.ToInt32(e.Payload[1]), reason = Convert.ToInt32(e.Payload[2]), type = Convert.ToInt32(e.Payload[3]);
                lock (gate) starts[count] = (depth, reason, type, e.TimeStamp); // v0.87.1: the event's own time (events arrive late, in batches)
                if (reason == 1 || reason == 7 || reason == 10) Induced++;
            }
            else if (e.EventName != null && e.EventName.StartsWith("GCEnd"))
            {
                long count = Convert.ToInt64(e.Payload![0]);
                (int depth, int reason, int type, DateTime ts) st;
                lock (gate) { if (!starts.TryGetValue(count, out st)) return; starts.Remove(count); }
                var info = GC.GetGCMemoryInfo(GCKind.Any);
                double pause = info.PauseDurations.Length > 0 ? info.PauseDurations.ToArray().Sum(p => p.TotalMilliseconds) : -1;
                if (info.Index != count) pause = -1; // a newer cleanup already finished: pause unknown
                if (st.depth < 1 && pause < 50) return;
                if (st.depth == 2 && st.type == 0) FullBlocking++;
                double wall = (e.TimeStamp - st.ts).TotalMilliseconds;
                var inv = CultureInfo.InvariantCulture;
                string line = string.Format(inv, "{0},{1},{2},{3},{4},{5:F1},{6:F1},{7},{8},{9:F0},{10:F0},{11:F0},{12}\n",
                    st.ts.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff", inv), count, st.depth,
                    st.reason >= 0 && st.reason < Reasons.Length ? Reasons[st.reason] : st.reason.ToString(inv),
                    st.type >= 0 && st.type < Types.Length ? Types[st.type] : st.type.ToString(inv),
                    pause, wall, info.Compacted ? 1 : 0, info.Concurrent ? 1 : 0,
                    info.HeapSizeBytes / 1048576.0, info.PromotedBytes / 1048576.0, info.FragmentedBytes / 1048576.0, "");
                lock (gate) pending.Add(line);
                Recorded++;
            }
        }
        catch { }
    }

    public static void Collect_Prefix()
    {
        try
        {
            if (!BigMapPathingMod.Settings.profileDiag) return;
            var frames = new StackTrace(1, false).GetFrames();
            var who = frames.Select(f => f.GetMethod()).Where(m => m != null && m.DeclaringType != null && m.DeclaringType.Assembly != typeof(GC).Assembly)
                .Take(4).Select(m => m!.DeclaringType!.FullName + "." + m.Name + " [" + m.DeclaringType.Assembly.GetName().Name + "]").ToList();
            string key = who.Count > 0 ? who[0] : "?";
            lock (gate)
            {
                if (!callersSeen.Add(key)) return;
                pending.Add(string.Format(CultureInfo.InvariantCulture, "{0},,,GC.Collect called by,\"{1}\",,,,,,,,\n",
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture), string.Join(" <- ", who).Replace("\"", "'")));
            }
        }
        catch { }
    }

    /// <summary>Main thread, from Diagnostics.Flush.</summary>
    public static void Flush()
    {
        SyncStream();
        string[] lines;
        lock (gate) { if (pending.Count == 0) return; lines = pending.ToArray(); pending.Clear(); }
        try
        {
            var p = Path.Combine(Dir, "gc_events.csv");
            var sb = new StringBuilder();
            if (!header) { header = true; if (!File.Exists(p)) sb.Append("time,gcIndex,generation,reason,kind,pauseMs,startToEndMs,compacted,concurrent,heapAfterMB,promotedMB,fragmentedMB,note\n"); }
            foreach (var l in lines) sb.Append(l);
            File.AppendAllText(p, sb.ToString());
        }
        catch (Exception e) { Log.ErrorOnce($"[BigMapPathing] gc_events.csv: {e.Message}", 0x6CE7E5); }
    }
}
