// Reads an X-ray recording (xray_*.nettrace.gz) and prints where the main thread's time went.
//   dotnet xrayread.dll FILE [-n 40] [-under TEXT] [-not TEXT] [-tree TEXT [-min 0.5]] [-callers TEXT]
// -under: only samples with TEXT somewhere in the chain of calls (e.g. DoSingleTick). -tree: what a method calls, as a tree. -callers: who calls it.
// Shares are of the main thread's samples that are left. A sample is taken where the runtime could stop the thread, so a small method's time often shows
// up in its caller: trust "with everything it calls" and the sums per mod more than "itself".
using System; using System.Collections.Generic; using System.IO; using System.IO.Compression; using System.Linq;
using Microsoft.Diagnostics.Tracing; using Microsoft.Diagnostics.Tracing.Etlx; using Microsoft.Diagnostics.Tracing.Parsers.Clr;

static class Program
{
    static readonly HashSet<string> Game = new(StringComparer.OrdinalIgnoreCase) { "Assembly-CSharp", "UnityStubs", "RimWorld", "Waylith", "Waylith.UnityCompat" };
    static string Arg(string[] a, string name, string or = null) { int i = Array.IndexOf(a, name); return i >= 0 && i + 1 < a.Length ? a[i + 1] : or; }
    static bool System_(string dll) => dll.StartsWith("System", StringComparison.OrdinalIgnoreCase) || dll is "coreclr" or "0Harmony" || dll.StartsWith("Brutal") || dll.StartsWith("Microsoft") || dll == "?";

    static int Main(string[] a)
    {
        string file = a[0], plain = file.EndsWith(".gz") ? Path.Combine(Path.GetTempPath(), Path.GetFileNameWithoutExtension(file)) : file;
        if (plain != file && (!File.Exists(plain) || File.GetLastWriteTime(plain) < File.GetLastWriteTime(file)))
            using (var i = new GZipStream(File.OpenRead(file), CompressionMode.Decompress)) using (var o = File.Create(plain)) i.CopyTo(o);
        string etlx = plain + ".etlx";
        if (!File.Exists(etlx) || File.GetLastWriteTime(etlx) < File.GetLastWriteTime(plain)) TraceLog.CreateFromEventPipeDataFile(plain, etlx, new TraceLogOptions { ConversionLog = TextWriter.Null, MaxEventCount = int.MaxValue });
        using var log = new TraceLog(etlx);
        int top = int.Parse(Arg(a, "-n", "40")); string under = Arg(a, "-under"), not = Arg(a, "-not"), tree = Arg(a, "-tree"), callers = Arg(a, "-callers"); double min = double.Parse(Arg(a, "-min", "0.5"));

        // chains of calls per thread, outermost first; the main thread is the one that runs the game's ticks (or the most varied one)
        var names = new Dictionary<CodeAddressIndex, (string m, string dll)>();
        (string m, string dll) Name(TraceCodeAddress c)
        {
            if (names.TryGetValue(c.CodeAddressIndex, out var n)) return n;
            string m = c.FullMethodName; int p = m.IndexOf('('); if (p > 0) m = m[..p];
            string dll = string.IsNullOrEmpty(c.ModuleName) ? "?" : c.ModuleName; foreach (var e in new[] { ".dll", ".il", ".ni" }) if (dll.EndsWith(e, StringComparison.OrdinalIgnoreCase)) dll = dll[..^e.Length];
            return names[c.CodeAddressIndex] = (m.Length == 0 ? "[" + dll + "]" : m, dll);
        }
        var perThread = new Dictionary<int, List<(string m, string dll)[]>>(); var ms = new Dictionary<int, List<double>>();
        var gcStart = new Dictionary<int, double>(); int gcs = 0; double stopAt = -1, stopped = 0, longest = 0; var made = new Dictionary<string, long>(); var makers = new Dictionary<string, long>(); long madeAll = 0; int errors = 0, locks = 0; var errorAt = new Dictionary<string, int>();
        var buf = new List<(string, string)>();
        (string m, string dll)[] Chain(TraceEvent e) { buf.Clear(); for (var f = e.CallStack(); f != null; f = f.Caller) buf.Add(Name(f.CodeAddress)); buf.Reverse(); return buf.ToArray(); }
        foreach (var e in log.Events)
        {
            if (e.ProviderName == "Microsoft-DotNETCore-SampleProfiler") { var c = Chain(e); if (c.Length == 0) continue; if (!perThread.TryGetValue(e.ThreadID, out var l)) { perThread[e.ThreadID] = l = new(); ms[e.ThreadID] = new(); } l.Add(c); ms[e.ThreadID].Add(e.TimeStampRelativeMSec); }
            else if (e is GCSuspendEETraceData su) { if (su.Reason == GCSuspendEEReason.SuspendForGC) stopAt = e.TimeStampRelativeMSec; }
            else if (e is GCNoUserDataTraceData && e.EventName == "GC/RestartEEStop") { if (stopAt >= 0) { double d = e.TimeStampRelativeMSec - stopAt; stopped += d; longest = Math.Max(longest, d); gcs++; stopAt = -1; } }
            else if (e is GCAllocationTickTraceData t) { long b = t.AllocationAmount64; madeAll += b; made[t.TypeName] = made.GetValueOrDefault(t.TypeName) + b; var c = Chain(e); string who = c.Reverse().FirstOrDefault(x => !System_(x.dll)).m ?? "?"; makers[who] = makers.GetValueOrDefault(who) + b; }
            else if (e is ExceptionTraceData x) { errors++; var c = Chain(e); string k = x.ExceptionType + " in " + (c.Reverse().FirstOrDefault(y => !System_(y.dll)).m ?? "?"); errorAt[k] = errorAt.GetValueOrDefault(k) + 1; }
            else if (e.EventName == "Contention/Start") locks++;
        }
        if (perThread.Count == 0) { Console.WriteLine("no samples in this file"); return 1; }
        int main = perThread.OrderByDescending(t => t.Value.Count(c => c.Any(f => f.m.EndsWith("TickManager.DoSingleTick")))).ThenByDescending(t => t.Value.Count * Math.Min(4, t.Value.Select(c => c[^1].m).Distinct().Count())).First().Key;
        var all = perThread[main]; double secs = (ms[main][^1] - ms[main][0]) / 1000;
        Console.WriteLine($"{Path.GetFileName(file)}: {secs:F1} s, {perThread.Count} threads, main thread {all.Count} samples ({all.Count / Math.Max(0.1, secs):F0} per second)");
        Console.WriteLine($"memory cleaning: {gcs} stops, {stopped:F0} ms, longest {longest:F0} ms; made {madeAll / 1e6 / Math.Max(0.1, secs):F1} MB per second; errors thrown {errors}; waits for a lock {locks}");
        bool Has((string m, string dll)[] c, string t) => c.Any(f => f.m.Contains(t, StringComparison.OrdinalIgnoreCase) || f.dll.Equals(t, StringComparison.OrdinalIgnoreCase));
        double Share(Func<(string m, string dll)[], bool> f) => 100.0 * all.Count(f) / all.Count;
        Console.WriteLine($"ticks {Share(c => Has(c, "TickManager.DoSingleTick")):F1}%, map drawing {Share(c => Has(c, "Map.MapUpdate")):F1}%, interface {Share(c => Has(c, "Root.OnGUI")):F1}%, engine's picture {Share(c => Has(c, "FrameRenderer.CaptureFrame") && !Has(c, "Root.OnGUI")):F1}%, other {Share(c => !Has(c, "TickManager.DoSingleTick") && !Has(c, "Map.MapUpdate") && !Has(c, "Root.OnGUI") && !Has(c, "FrameRenderer.CaptureFrame")):F1}%");
        var S = all.Where(c => (under == null || Has(c, under)) && (not == null || !Has(c, not))).ToList();
        if (under != null || not != null) Console.WriteLine($"looking at {S.Count} samples ({100.0 * S.Count / all.Count:F1}% of the main thread)" + (under != null ? " under " + under : "") + (not != null ? " without " + not : ""));
        if (S.Count == 0) return 0;
        void Table(string title, Dictionary<string, int> d, int n) { Console.WriteLine("\n" + title); foreach (var k in d.OrderByDescending(k => k.Value).Take(n)) Console.WriteLine($"  {100.0 * k.Value / S.Count,6:F2}%  {k.Key}"); }
        if (tree != null) { Tree(S, tree, min); return 0; }
        if (callers != null) { var d = new Dictionary<string, int>(); foreach (var c in S) { int i = Array.FindLastIndex(c, f => f.m.Contains(callers, StringComparison.OrdinalIgnoreCase)); if (i < 0) continue; Add(d, i == 0 ? "(nobody)" : string.Join(" < ", c[Math.Max(0, i - 3)..i].Reverse().Select(f => f.m))); } Table("who calls " + callers, d, top); return 0; }
        var self = new Dictionary<string, int>(); var incl = new Dictionary<string, int>(); var dllSelf = new Dictionary<string, int>(); var mods = new Dictionary<string, int>(); var entry = new Dictionary<string, int>(); var seen = new HashSet<string>();
        foreach (var c in S)
        {
            Add(self, c[^1].m + "  [" + c[^1].dll + "]"); Add(dllSelf, c.Reverse().Select(f => f.dll).FirstOrDefault(d => !System_(d)) ?? c[^1].dll);
            seen.Clear(); foreach (var f in c) if (seen.Add(f.m)) Add(incl, f.m + (Game.Contains(f.dll) ? "" : "  [" + f.dll + "]"));
            seen.Clear(); string prev = null; foreach (var f in c) { if (!Game.Contains(f.dll) && !System_(f.dll)) { if (seen.Add(f.dll)) Add(mods, f.dll); if (prev != f.dll && seen.Add(f.m)) Add(entry, f.m + "  [" + f.dll + "]"); } prev = f.dll; }
        }
        Table("each mod with everything it calls (a call inside another mod's call counts for both)", mods, top);
        Table("where mods are called from the game, with everything they call", entry, top);
        Table("whose code is running", dllSelf, 25);
        Table("methods with everything they call", incl, top * 2);
        Table("methods themselves", self, top);
        if (under == null) { Console.WriteLine("\nthrowaway objects by who makes them, MB per second"); foreach (var k in makers.OrderByDescending(k => k.Value).Take(15)) Console.WriteLine($"  {k.Value / 1e6 / secs,6:F2}  {k.Key}"); if (errors > 0) { Console.WriteLine("\nerrors thrown"); foreach (var k in errorAt.OrderByDescending(k => k.Value).Take(8)) Console.WriteLine($"  {k.Value,6}  {k.Key}"); } }
        return 0;
    }

    static void Add(Dictionary<string, int> d, string k) => d[k] = d.GetValueOrDefault(k) + 1;

    sealed class Node { public int n, self; public Dictionary<string, Node> kids = new(); }
    static void Tree(List<(string m, string dll)[]> S, string root, double min)
    {
        var r = new Node();
        foreach (var c in S)
        {
            int i = Array.FindIndex(c, f => f.m.Contains(root, StringComparison.OrdinalIgnoreCase)); if (i < 0) continue;
            var at = r; at.n++;
            for (; i < c.Length; i++) { string k = c[i].m + (Game.Contains(c[i].dll) || System_(c[i].dll) ? "" : "  [" + c[i].dll + "]"); if (!at.kids.TryGetValue(k, out var kid)) at.kids[k] = kid = new Node(); at = kid; at.n++; }
            at.self++;
        }
        void Print(Node x, int depth) { foreach (var k in x.kids.OrderByDescending(k => k.Value.n)) { double p = 100.0 * k.Value.n / S.Count; if (p < min) break; Console.WriteLine($"{p,6:F2}% {100.0 * k.Value.self / S.Count,6:F2}% {new string(' ', depth)}{k.Key}"); Print(k.Value, depth + 1); } }
        Console.WriteLine("  with   itself"); Print(r, 0);
    }
}
