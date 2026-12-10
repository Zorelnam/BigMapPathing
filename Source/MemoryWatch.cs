using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v0.99.10 out-of-memory recorder (ADR-0042). Four test runs (Dec 9 21:08, 22:22, 22:35, Dec 10 08:26) logged
/// "OutOfMemoryException: Insufficient memory" in the pathfinder's tick about 0.7 s after the test unpaused a freshly
/// loaded 1000x1000 map; once the game then died ("unknown hard error"). The logged stack ends at the pathfinder's tick,
/// so where the failing allocation was, and how much memory the game and the PC had at that moment, are unknown.
///
/// This records exactly that, nothing else:
///  - the first 5 out-of-memory errors of a session, at the moment they are thrown (any thread, before anything
///    catches them): the full call stack where it happened and the memory numbers, written straight to oom.txt in the
///    data folder (and to the log), so they survive if the game dies right after;
///  - while a test runs, memory.csv every 10 s (process memory, managed heap, the PC's commit charge and free memory),
///    and the same numbers at the start and the end of the test in its summary.
/// The check on every thrown error is a single type test; nothing else runs unless memory actually ran out.
/// </summary>
public static class MemoryWatch
{
    private static int seen;
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Exception, object> recordedErrors = new();
    private static bool hooked, csvHeader;
    private static float nextRow;
    private static string Dir => Path.GetDirectoryName(Stats.FilePath)!;

    public static void Start()
    {
        if (hooked) return;
        hooked = true;
        try { AppDomain.CurrentDomain.FirstChanceException += OnFirstChance; }
        catch (Exception e) { Log.Warning("[BigMapPathing] Out-of-memory recorder unavailable: " + e.Message); }
    }

    private static void OnFirstChance(object? sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs e)
    {
        if (e.Exception is not OutOfMemoryException) return;
        if (Volatile.Read(ref seen) >= 5 || inHandler) return; // v1.0.2 review: nothing more to record; not from inside itself
        inHandler = true;
        try
        {
            // v0.99.11: a rethrow (Harmony finalizers rethrow the same error) is seen again: record each error once.
            // v1.0.2 review: inside the try, so running out of memory here can't throw out of this handler
            lock (recordedErrors) { if (recordedErrors.TryGetValue(e.Exception, out _)) return; recordedErrors.Add(e.Exception, recordedErrors); }
            int n = Interlocked.Increment(ref seen);
            if (n > 5) return;
            string stack;
            try { stack = new StackTrace(1, false).ToString(); } catch { stack = "(the call stack could not be read)"; }
            string text = $"==== {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} out of memory #{n} on thread {Thread.CurrentThread.ManagedThreadId}" +
                $"{(Thread.CurrentThread.Name is { Length: > 0 } tn ? " (" + tn + ")" : "")}, Big Map Pathing v{BigMapPathingMod.ModVersion}\n" +
                $"{e.Exception.GetType().FullName}: {e.Exception.Message}\nMemory: {Line()}\nThrown at:\n{stack}\n";
            try { Directory.CreateDirectory(Dir); File.AppendAllText(Path.Combine(Dir, "oom.txt"), text); } catch { }
            try { Log.Warning("[BigMapPathing] Out of memory recorded (oom.txt): " + text); } catch { }
        }
        catch { }
        finally { inHandler = false; }
    }

    [ThreadStatic] private static bool inHandler;

    // ---------------- memory numbers ----------------

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx m);

    private static bool noWin;

    /// <summary>(commit charge, commit limit, free physical) in MB from Windows, or nulls elsewhere.</summary>
    private static (double? used, double? limit, double? freePhys) System()
    {
        if (noWin) return (null, null, null);
        try
        {
            var m = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
            if (!GlobalMemoryStatusEx(ref m)) return (null, null, null);
            return ((m.ullTotalPageFile - m.ullAvailPageFile) / 1048576.0, m.ullTotalPageFile / 1048576.0, m.ullAvailPhys / 1048576.0);
        }
        catch { noWin = true; return (null, null, null); }
    }

    public struct Snap { public double Private, Working, Heap, Committed, Load; public double? SysUsed, SysLimit, FreePhys; }

    public static Snap Take()
    {
        var s = new Snap();
        try { using var p = Process.GetCurrentProcess(); s.Private = p.PrivateMemorySize64 / 1048576.0; s.Working = p.WorkingSet64 / 1048576.0; } catch { }
        try { var g = GC.GetGCMemoryInfo(); s.Heap = g.HeapSizeBytes / 1048576.0; s.Committed = g.TotalCommittedBytes / 1048576.0; s.Load = g.MemoryLoadBytes / 1048576.0; } catch { }
        (s.SysUsed, s.SysLimit, s.FreePhys) = System();
        return s;
    }

    private static string Mb(double? v) => v.HasValue ? v.Value.ToString("N0", CultureInfo.InvariantCulture) : "?";

    public static string Line()
    {
        var s = Take();
        return $"game process {Mb(s.Private)} MB (in RAM {Mb(s.Working)} MB), managed heap {Mb(s.Heap)} MB (reserved for it {Mb(s.Committed)} MB); " +
               $"whole PC: commit {Mb(s.SysUsed)} of {Mb(s.SysLimit)} MB, free RAM {Mb(s.FreePhys)} MB";
    }

    /// <summary>Main thread, from TestRunner's per-frame driver: one memory.csv row every 10 s of a test.</summary>
    public static void TestFrame(float elapsed, string test)
    {
        if (elapsed < nextRow) return;
        nextRow = elapsed + 10f;
        try
        {
            var s = Take();
            var inv = CultureInfo.InvariantCulture;
            string path = Path.Combine(Dir, "memory.csv");
            string head = !csvHeader && !File.Exists(path) ? "time,test,second,gameTick,processMB,inRamMB,heapMB,heapReservedMB,pcCommitMB,pcCommitLimitMB,pcFreeRamMB\n" : "";
            csvHeader = true;
            File.AppendAllText(path, head + string.Format(inv, "{0:yyyy-MM-dd HH:mm:ss},{1},{2:F0},{3},{4:F0},{5:F0},{6:F0},{7:F0},{8},{9},{10}\n",
                DateTime.Now, test, elapsed, Find.TickManager?.TicksGame ?? -1, s.Private, s.Working, s.Heap, s.Committed,
                s.SysUsed?.ToString("F0", inv) ?? "", s.SysLimit?.ToString("F0", inv) ?? "", s.FreePhys?.ToString("F0", inv) ?? ""));
        }
        catch (Exception e) { Log.ErrorOnce("[BigMapPathing] memory.csv: " + e.Message, 0x3E3A11); }
    }

    public static void TestStarted() => nextRow = 0f;

    public static int Recorded => Math.Min(seen, 5);
}
