using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.IO.Pipes;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Threading;
using RimWorld;
using Verse;

namespace BigMapPathing;

/// <summary>
/// v1.0.60 (ADR-0095) X-ray: records a stretch of play with the sampling profiler that is part of .NET. About a thousand times a second the runtime
/// notes what every thread is doing, with the whole chain of calls: the game, the engine, every mod and every patch. Our own profilers only see the
/// ~1,000 places where they have a timer; what no timer covers was invisible until now.
///
/// Nothing is hooked and nothing has to be set at launch. .NET programs have a diagnostics port (what the dotnet-trace tool connects to); the game
/// connects to its own, asks for a recording and writes what comes back to a file (xray_*.nettrace.gz, with a small .txt about the conditions). Its own
/// thread does all of that. Off, it costs nothing. The files are read by Claude (Tools/xrayread).
/// </summary>
public static class XRay
{
    private const long MostBytes = 1500L << 20; // of recording, before it is packed
    private const int Keep = 8;                 // recordings in the folder

    private sealed class Work
    {
        public string Label = "", File = "", Result = "";
        public int Seconds;
        public volatile int Phase;              // 0 waiting for the game to run, 1 starting, 2 recording, 3 the names of all methods, 4 done
        public volatile bool Failed, Cut;       // Cut: the game was left before the time was up
        public long Bytes;
        public readonly ManualResetEventSlim StopNow = new(false);
        // counted on the main thread while it records
        public int Tick0, Tick1, Frames;
        public long From, To;
        public string Conditions = "";
    }

    private static volatile Work? work;
    private static string last = "";
    public static bool Busy => work != null;
    /// <summary>For tests outside the game: another way to the port than Windows' pipe.</summary>
    public static Func<Stream>? OtherPort;

    public static string Status
    {
        get
        {
            var w = work;
            return w == null ? last : w.Phase switch
            {
                0 => "starts as soon as the game runs (close the windows, unpause)",
                1 => "starting",
                2 => w.From == 0 ? "recording" : $"recording, {Math.Max(0, w.Seconds - (int)((Stopwatch.GetTimestamp() - w.From) / Stopwatch.Frequency))} s left",
                _ => "writing the names of all methods",
            };
        }
    }

    /// <summary>Starts a recording as soon as the game runs. False while one is under way.</summary>
    public static bool Arm(string label, int seconds)
    {
        if (work != null) return false;
        string dir = Path.GetDirectoryName(Stats.FilePath)!;
        work = new Work { Label = label, Seconds = seconds, File = Path.Combine(dir, $"xray_{DateTime.Now:yyyyMMdd-HHmmss}_{label.Replace(' ', '-')}.nettrace.gz") };
        return true;
    }

    /// <summary>From GameReset: what comes now is the menu or a loading screen, not play. One that hasn't started yet still waits for a game to run.</summary>
    public static void GameLeft()
    {
        if (work is { Phase: 1 or 2 } w) { w.Cut = true; w.StopNow.Set(); }
    }

    /// <summary>Once per frame, main thread (FrameCap). In the main menu without a game, so that a recording is finished there too.</summary>
    public static void Frame(TickManager? tm)
    {
        if (work is not { } w) return;
        try { Step(w, tm); }
        catch (Exception e) { work = null; last = "stopped: " + e.Message; Log.Warning("[BigMapPathing] X-ray stopped: " + e); }
    }

    private static void Step(Work w, TickManager? tm)
    {
        switch (w.Phase)
        {
            case 0:
                if (tm == null || tm.Paused || LongEventHandler.AnyEventNowOrWaiting) return;
                w.Phase = 1;
                new Thread(() => Record(w)) { IsBackground = true, Name = "BigMapPathing X-ray" }.Start();
                Messages.Message($"Big Map Pathing: X-ray, recording {w.Seconds} seconds of play. The game runs slower meanwhile.", MessageTypeDefOf.SilentInput, false);
                return;
            case 2:
                if (tm == null || w.Cut) return;
                if (w.Frames++ == 0) { w.Tick0 = tm.TicksGame; w.From = Stopwatch.GetTimestamp(); w.Conditions = Conditions(); }
                w.Tick1 = tm.TicksGame; w.To = Stopwatch.GetTimestamp();
                return;
            case 4:
                work = null;
                Finish(w);
                return;
        }
    }

    private static string Note(string recording) => recording.Replace(".nettrace.gz", ".txt");

    private static string Conditions()
    {
        var map = Find.CurrentMap;
        return string.Format(CultureInfo.InvariantCulture, "map {0}x{1}, zoom {2:F0}, {3} pawns on the map, {4} colonists, {5} selected, speed {6}, preset {7}",
            map?.Size.x, map?.Size.z, Find.CameraDriver?.RootSize ?? 0f, map?.mapPawns.AllPawnsSpawnedCount, map?.mapPawns.FreeColonistsSpawnedCount, Find.Selector?.NumSelected, Find.TickManager.CurTimeSpeed, Presets.Current(BigMapPathingMod.Settings));
    }

    private static void Finish(Work w)
    {
        double s = Math.Max(0.001, (w.To - w.From) / (double)Stopwatch.Frequency);
        if (w.Failed)
        {
            last = "didn't work: " + w.Result;
            Log.Warning("[BigMapPathing] X-ray " + last);
            Messages.Message("Big Map Pathing: the X-ray didn't work: " + w.Result, MessageTypeDefOf.RejectInput, false);
            return;
        }
        string cut = w.Cut ? ", cut short because the game was left" : "";
        string line = string.Format(CultureInfo.InvariantCulture, "\"{0}\", {1:F0} s{5}, {2:F0} TPS, {3:F1} FPS, {4}", w.Label, s, (w.Tick1 - w.Tick0) / s, w.Frames / s, w.Conditions, cut);
        try { File.WriteAllText(Note(w.File), $"Big Map Pathing v{BigMapPathingMod.ModVersion}, {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n{line}\n{w.Result}\n"); }
        catch (Exception e) { Log.Warning("[BigMapPathing] X-ray: " + e.Message); }
        last = "done: " + line + "; " + w.Result;
        Log.Message("[BigMapPathing] X-ray " + last);
        Messages.Message($"Big Map Pathing: X-ray done{cut}. Tell Claude \"data ready\".", MessageTypeDefOf.TaskCompletion, false);
    }

    // ---------------- its own threads from here on: no game objects ----------------
    private static void Record(Work w)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(w.File)!);
            foreach (var old in new DirectoryInfo(Path.GetDirectoryName(w.File)!).GetFiles("xray_*.nettrace.gz").OrderByDescending(f => f.Name).Skip(Keep - 1)) { old.Delete(); File.Delete(Note(old.FullName)); }
            using var session = Connect();
            Ask(session, 3, Wishes());
            byte[] id = Answer(session, 8);
            w.Phase = 2;
            var stopper = new Thread(() => Stop(w, id)) { IsBackground = true, Name = "BigMapPathing X-ray end" };
            stopper.Start();
            using (var file = File.Create(w.File))
            using (var pack = new GZipStream(file, CompressionLevel.Fastest))
            {
                var buffer = new byte[1 << 17];
                for (int n; (n = session.Read(buffer, 0, buffer.Length)) > 0;)
                {
                    pack.Write(buffer, 0, n);
                    if ((w.Bytes += n) > MostBytes) w.StopNow.Set();
                }
            }
            stopper.Join(10000);
            if (w.Failed) return;
            w.Result = $"{w.Bytes / 1e6:F0} MB, packed {new FileInfo(w.File).Length / 1e6:F0} MB: {Path.GetFileName(w.File)}";
        }
        catch (Exception e) { w.Failed = true; w.Result = e.GetType().Name + ": " + e.Message; }
        finally { w.Phase = 4; }
    }

    private static void Stop(Work w, byte[] id)
    {
        try
        {
            w.StopNow.Wait(w.Seconds * 1000);
            w.Phase = 3;
            using var port = Connect();
            Ask(port, 1, id);
            Answer(port, 8);
        }
        catch (Exception e) { w.Failed = true; w.Result = "couldn't end the recording, " + e.GetType().Name + ": " + e.Message; }
    }

    private static Stream Connect()
    {
        if (OtherPort != null) return OtherPort();
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("only on Windows so far");
        var pipe = new NamedPipeClientStream(".", "dotnet-diagnostic-" + Environment.ProcessId, PipeDirection.InOut, PipeOptions.None, TokenImpersonationLevel.Impersonation);
        pipe.Connect(3000);
        return pipe;
    }

    // The port's language: a header of 20 bytes (magic, length, group 2 = recordings, command, 0), then the command's own bytes.
    // Command 3 starts a recording: the answer is its number, and the recording follows on the same connection until command 1 ends it.
    private static void Ask(Stream to, byte command, byte[] body)
    {
        using var m = new MemoryStream();
        using var w = new BinaryWriter(m);
        w.Write(Encoding.ASCII.GetBytes("DOTNET_IPC_V1\0"));
        w.Write((ushort)(20 + body.Length)); w.Write((byte)2); w.Write(command); w.Write((ushort)0); w.Write(body);
        w.Flush();
        to.Write(m.GetBuffer(), 0, (int)m.Length);
        to.Flush();
    }

    private static byte[] Answer(Stream from, int expected)
    {
        byte[] head = Take(from, 20), body = Take(from, BitConverter.ToUInt16(head, 14) - 20);
        if (head[16] != 0xFF || head[17] != 0) throw new IOException("the runtime said no: " + BitConverter.ToString(body));
        if (body.Length < expected) throw new IOException("unexpected answer of " + body.Length + " bytes");
        return body;
    }

    private static byte[] Take(Stream from, int count)
    {
        var b = new byte[Math.Max(0, count)];
        for (int have = 0, n; have < b.Length; have += n)
            if ((n = from.Read(b, have, b.Length - have)) <= 0) throw new EndOfStreamException("the runtime closed the connection");
        return b;
    }

    private static byte[] Wishes()
    {
        using var m = new MemoryStream();
        using var w = new BinaryWriter(m);
        void Text(string s) { w.Write((uint)s.Length + 1); w.Write(Encoding.Unicode.GetBytes(s)); w.Write((ushort)0); }
        w.Write(256u);  // MB of buffer
        w.Write(1u);    // file format
        w.Write(true);  // names of all methods at the end
        w.Write(2u);    // two sources:
        w.Write(0UL); w.Write(4u); Text("Microsoft-DotNETCore-SampleProfiler"); w.Write(0u);
        // memory cleaning (with a note for every 100 KB made), DLLs, compiled methods, waiting for locks, errors, second versions of methods
        w.Write(0x1UL | 0x8UL | 0x10UL | 0x4000UL | 0x8000UL | 0x1000000000UL); w.Write(5u); Text("Microsoft-Windows-DotNETRuntime"); w.Write(0u);
        w.Flush();
        return m.ToArray();
    }
}
