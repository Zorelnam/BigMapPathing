namespace Verse { public static class Log { public static readonly System.Collections.Generic.List<string> said = new(); public static void Message(string s) => said.Add(s); } }
namespace UnityEngine { public static class Time { public static float realtimeSinceStartup; } }
namespace BigMapPathing { public static class DebugBuilds { public static readonly System.Collections.Generic.HashSet<System.Reflection.Assembly> Switched = new(); } }
namespace WaylithClr // the game's own runtime has it
{
    public static class SelfProfiler
    {
        public enum JitCompilationTier { Unknown, MinOptJitted, Optimized }
        public enum RuntimePauseReason { Other, GC }
        public struct JitCompilation { public System.IntPtr MethodHandle; public System.Runtime.InteropServices.GCHandle MethodKeepAlive; public JitCompilationTier Tier; }
        public struct RuntimePause { public long StartTimestamp, EndTimestamp; public RuntimePauseReason Reason; }
        public static bool CaptureJitCompilations; public static int waiting, stops;
        public static int DrainJitCompilations(JitCompilation[] into)
        {
            int n = System.Math.Min(waiting, into.Length); waiting -= n;
            for (int i = 0; i < n; i++) into[i] = new JitCompilation { MethodHandle = typeof(object).GetMethod("ToString").MethodHandle.Value, Tier = JitCompilationTier.Optimized };
            return n;
        }
        public static int DrainRuntimePauses(RuntimePause[] into)
        {
            int n = System.Math.Min(stops, into.Length); stops -= n; long now = System.Diagnostics.Stopwatch.GetTimestamp();
            for (int i = 0; i < n; i++) into[i] = new RuntimePause { StartTimestamp = now, EndTimestamp = now + System.Diagnostics.Stopwatch.Frequency / 100, Reason = RuntimePauseReason.GC };
            return n;
        }
    }
}
