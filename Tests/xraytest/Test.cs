// The X-ray recorder (XRay.cs) outside the game: the mod's own code records this program through .NET's diagnostics port (a socket on Linux instead of
// Windows' pipe) while it works on two known loads, and stops on time. Tools/xrayread can read the file this leaves in /tmp.
using System; using System.Diagnostics; using System.IO; using System.IO.Compression; using System.Linq; using System.Net.Sockets; using System.Reflection; using System.Runtime.CompilerServices; using System.Text; using System.Threading; using HarmonyLib; using Verse; using BigMapPathing;
static class XrayTest
{
    static double sink;
    [MethodImpl(MethodImplOptions.NoInlining)] static void Seventy() { double d = sink; for (int i = 0; i < 70000; i++) d = Math.Sqrt(d + i); sink = d; }
    [MethodImpl(MethodImplOptions.NoInlining)] static void Thirty() { double d = sink; for (int i = 0; i < 30000; i++) d = Math.Sqrt(d + i); sink = d; }
    static int bad;
    static void Check(string what, bool ok) { Console.WriteLine((ok ? "  ok   " : "  FAIL ") + what); if (!ok) bad++; }
    static object New(Type t, int seconds, string file)
    {
        object w = Activator.CreateInstance(t, true)!;
        t.GetField("Label")!.SetValue(w, "test"); t.GetField("Seconds")!.SetValue(w, seconds); t.GetField("File")!.SetValue(w, file); return w;
    }
    static int Main(string[] dirs)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) => { string n = new AssemblyName(e.Name).Name + ".dll"; var f = dirs.Select(d => Path.Combine(d, n)).FirstOrDefault(File.Exists); return f == null ? null : Assembly.LoadFrom(f); };
        return Run();
    }
    [MethodImpl(MethodImplOptions.NoInlining)] static int Run()
    {
        var x = typeof(BigMapPathing.XRay); var work = x.GetNestedType("Work", BindingFlags.NonPublic)!; var record = x.GetMethod("Record", BindingFlags.NonPublic | BindingFlags.Static)!;
        BigMapPathing.XRay.OtherPort = () =>
        {
            string file = Directory.GetFiles("/tmp", $"dotnet-diagnostic-{Environment.ProcessId}-*-socket").First();
            var s = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified); s.Connect(new UnixDomainSocketEndPoint(file)); return new NetworkStream(s, true);
        };
        string dir = "/tmp/xraytest"; Directory.CreateDirectory(dir); foreach (var f in Directory.GetFiles(dir)) File.Delete(f);
        for (int i = 0; i < 9; i++) foreach (var kind in new[] { "nettrace.gz", "txt" }) File.WriteAllText($"{dir}/xray_2026010{i}-000000_old.{kind}", "old");
        string path = $"{dir}/xray_20261223-120000_test.nettrace.gz";
        object w = New(work, 3, path); T Get<T>(string f) => (T)work.GetField(f)!.GetValue(w)!;
        var t = new Thread(() => record.Invoke(null, new[] { w })) { IsBackground = true }; var clock = Stopwatch.StartNew(); t.Start();
        while (Get<int>("Phase") < 4 && clock.Elapsed.TotalSeconds < 30) { Seventy(); Thirty(); }
        double secs = clock.Elapsed.TotalSeconds;
        Check($"records and ends by itself (3 s asked, {secs:F1} s with the names of all methods): {Get<string>("Result")}", !Get<bool>("Failed") && secs is > 2.9 and < 15);
        var plain = new MemoryStream(); using (var z = new GZipStream(File.OpenRead(path), CompressionMode.Decompress)) z.CopyTo(plain);
        Check($"the file unpacks to {plain.Length / 1e6:F1} MB and is a recording", plain.Length > 100000 && Encoding.ASCII.GetString(plain.GetBuffer(), 0, 8) == "Nettrace");
        string all = Encoding.Unicode.GetString(plain.GetBuffer(), 0, (int)plain.Length) + Encoding.Unicode.GetString(plain.GetBuffer(), 1, (int)plain.Length - 1);
        Check("the names of our methods are in it", all.Contains("Seventy") && all.Contains("Thirty"));
        int kept = Directory.GetFiles(dir, "*.gz").Length, texts = Directory.GetFiles(dir, "*.txt").Length; Check($"old recordings: {kept} left of 10, with {texts} texts of 9", kept == 8 && texts == 7 && File.Exists(path));
        // ended early, as the size limit does
        w = New(work, 60, $"{dir}/xray_20261223-130000_early.nettrace.gz"); t = new Thread(() => record.Invoke(null, new[] { w })) { IsBackground = true }; clock.Restart(); t.Start();
        while (Get<int>("Phase") < 2) Thread.Sleep(5); Seventy(); ((ManualResetEventSlim)work.GetField("StopNow")!.GetValue(w)!).Set();
        while (Get<int>("Phase") < 4 && clock.Elapsed.TotalSeconds < 30) Thread.Sleep(5);
        Check($"can be ended early ({clock.Elapsed.TotalSeconds:F1} s of 60)", !Get<bool>("Failed") && clock.Elapsed.TotalSeconds < 15);
        Left(work, record, dir);
        // no port, a port that says no, a port that hangs up: an error message, no exception
        BigMapPathing.XRay.OtherPort = () => throw new IOException("no port"); w = New(work, 1, path); record.Invoke(null, new[] { w });
        Check("no port: " + Get<string>("Result"), Get<bool>("Failed") && Get<int>("Phase") == 4);
        BigMapPathing.XRay.OtherPort = () => new Fake(new byte[] { 68, 79, 84, 78, 69, 84, 95, 73, 80, 67, 95, 86, 49, 0, 24, 0, 255, 255, 0, 0, 1, 2, 3, 4 }); w = New(work, 1, path); record.Invoke(null, new[] { w });
        Check("the port says no: " + Get<string>("Result"), Get<bool>("Failed") && Get<int>("Phase") == 4);
        BigMapPathing.XRay.OtherPort = () => new Fake(new byte[5]); w = New(work, 1, path); record.Invoke(null, new[] { w });
        Check("the port hangs up: " + Get<string>("Result"), Get<bool>("Failed") && Get<int>("Phase") == 4);
        Console.WriteLine(bad == 0 ? "xraytest: all good" : $"xraytest: {bad} FAILED"); return bad;
    }
    // ---------------- the game is left while it records ----------------
    static string said = "";
    public static bool Say(string text) { said = text; return false; }
    public static bool Quiet() => false;
    static void Left(Type work, MethodInfo record, string dir)
    {
        var h = new Harmony("test"); void P(MethodBase m, string with) => h.Patch(m, prefix: new HarmonyMethod(typeof(XrayTest), with));
        P(AccessTools.Method(typeof(Messages), "Message", new[] { typeof(string), typeof(MessageTypeDef), typeof(bool) }), nameof(Say)); foreach (var m in new[] { "Message", "Warning", "Error" }) P(AccessTools.Method(typeof(Log), m, new[] { typeof(string) }), nameof(Quiet));
        BigMapPathingMod.Settings = new BigMapPathingSettings(); var now = AccessTools.Field(typeof(XRay), "work"); var next = (TickManager)RuntimeHelpers.GetUninitializedObject(typeof(TickManager)); AccessTools.Field(typeof(TickManager), "ticksGameInt").SetValue(next, 999999);
        void Put(object w, string f, object v) => work.GetField(f).SetValue(w, v); object Of(object w, string f) => work.GetField(f).GetValue(w); bool Stopped(object w) => ((ManualResetEventSlim)Of(w, "StopNow")).IsSet;
        void Played(object w) { Put(w, "Frames", 1200); Put(w, "Tick0", 100); Put(w, "Tick1", 1300); Put(w, "To", Stopwatch.GetTimestamp()); Put(w, "From", Stopwatch.GetTimestamp() - 20 * Stopwatch.Frequency); Put(w, "Conditions", "my colony"); }
        // one that waits goes on waiting (it can be asked for in the main menu); one that is over already isn't called cut short
        foreach (int phase in new[] { 0, 1, 2, 3, 4 })
        {
            var w = New(work, 60, $"{dir}/none.nettrace.gz"); Put(w, "Phase", phase); Played(w); now.SetValue(null, w); GameReset.Postfix(); bool cut = phase is 1 or 2;
            Check($"left in phase {phase}: {(cut ? "ended" : "nothing to end")}", (bool)Of(w, "Cut") == cut && Stopped(w) == cut && XRay.Busy);
            if (phase == 4) continue;
            FrameCap.Menu_Postfix(); if (phase == 2) XRay.Frame(next); Check("  the menu and the next game aren't counted", (int)Of(w, "Tick1") == 1300 && (int)Of(w, "Frames") == 1200 && (int)Of(w, "Phase") == phase && XRay.Busy);
        }
        // a real one
        string path = $"{dir}/xray_20261223-140000_left.nettrace.gz"; var real = New(work, 60, path); now.SetValue(null, real); var clock = Stopwatch.StartNew(); new Thread(() => record.Invoke(null, new[] { real })) { IsBackground = true }.Start();
        while ((int)Of(real, "Phase") < 2) Thread.Sleep(5); Played(real); Seventy(); GameReset.Postfix();
        while (XRay.Busy && clock.Elapsed.TotalSeconds < 30) { FrameCap.Menu_Postfix(); Thread.Sleep(5); }
        string text = File.Exists(path.Replace(".nettrace.gz", ".txt")) ? File.ReadAllText(path.Replace(".nettrace.gz", ".txt")) : "no text file";
        Check($"finished in the main menu ({clock.Elapsed.TotalSeconds:F1} s of 60): {text.Split('\n').Skip(1).FirstOrDefault()}", !XRay.Busy && clock.Elapsed.TotalSeconds < 15 && text.Contains("20 s, cut short because the game was left, 60 TPS, 60.0 FPS, my colony"));
        Check("and says so: " + said, said.Contains("cut short") && said.Contains("data ready"));
        // and one that ran its time says nothing of the kind
        var whole = New(work, 60, path); Played(whole); Put(whole, "Phase", 4); now.SetValue(null, whole); FrameCap.Menu_Postfix(); Check("a whole one isn't called cut short: " + said, !XRay.Busy && said.Contains("done.") && !File.ReadAllText(path.Replace(".nettrace.gz", ".txt")).Contains("cut"));
    }
    sealed class Fake(byte[] answer) : Stream
    {
        int at; public override int Read(byte[] b, int o, int c) { int n = Math.Min(c, answer.Length - at); Array.Copy(answer, at, b, o, n); at += n; return n; }
        public override void Write(byte[] b, int o, int c) { } public override void Flush() { } public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => true; public override long Length => 0; public override long Position { get => 0; set { } }
        public override long Seek(long o, SeekOrigin s) => 0; public override void SetLength(long v) { }
    }
}
